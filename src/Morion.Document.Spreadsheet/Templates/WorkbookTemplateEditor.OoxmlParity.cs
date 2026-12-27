using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private const string RelPivotTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotTable";
    private const string RelPivotCacheDef = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheDefinition";
    private const string RelPivotCacheRecords = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/pivotCacheRecords";
    private const string PivotTableContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotTable+xml";
    private const string PivotCacheDefContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheDefinition+xml";
    private const string PivotCacheRecordsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.pivotCacheRecords+xml";

    private static readonly string[] HeaderFooterChildOrder =
    {
        "oddHeader", "oddFooter", "evenHeader", "evenFooter", "firstHeader", "firstFooter"
    };

    /// <summary>Sets a formatted rich-text value (<c>&lt;si&gt;&lt;r&gt;&lt;rPr&gt;...&lt;/rPr&gt;&lt;t&gt;...&lt;/t&gt;&lt;/r&gt;&lt;/si&gt;</c>) on a cell.</summary>
    public WorkbookTemplateEditor SetCellRichText(string sheetName, string cellRef, IReadOnlyList<ExcelRichTextRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        if (runs.Count == 0)
        {
            return SetCellValue(sheetName, cellRef, string.Empty);
        }

        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        (int row1Based, int col1Based) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        XElement cell = GetOrCreateCell(wsDoc, row1Based, col1Based);

        MaterializeSharedFormulaSlavesIfMaster(wsDoc, cell);
        ClearCellContent(cell);
        int sstIdx = AddRichSharedString(runs);
        cell.SetAttributeValue("t", "s");
        cell.Add(new XElement(S + "v", sstIdx.ToString(CultureInfo.InvariantCulture)));
        UpdateWorksheetDimension(wsDoc.Root!, row1Based, col1Based);
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Adds or updates a legacy cell comment/note (<c>xl/comments*.xml</c> + <c>xl/drawings/vmlDrawing*.vml</c>).</summary>
    public WorkbookTemplateEditor AddComment(string sheetName, string cellRef, string text, string author = "Author")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        (int row1, int col1) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string normRef = SpreadsheetReferenceHelper.ToCellRef(row1, col1);
        string authorClean = string.IsNullOrWhiteSpace(author) ? "Author" : OoxmlXmlSecurity.StripInvalidXmlChars(author.Trim());

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        string commentsPart = EnsureSheetCommentsPart(sheetPart);
        XDocument cmDoc = _package.GetRequiredXml(commentsPart);
        XElement cmRoot = cmDoc.Root!;
        XElement authorsEl = cmRoot.Element(S + "authors") ?? CreateAndAddFirst(cmRoot, new XElement(S + "authors"));
        XElement commentList = cmRoot.Element(S + "commentList") ?? CreateAndAdd(cmRoot, new XElement(S + "commentList"));

        List<XElement> authorList = authorsEl.Elements(S + "author").ToList();
        int authorId = authorList.FindIndex(a => string.Equals(a.Value, authorClean, StringComparison.Ordinal));
        if (authorId < 0)
        {
            authorId = authorList.Count;
            authorsEl.Add(new XElement(S + "author", authorClean));
        }

        commentList.Elements(S + "comment")
            .Where(c => string.Equals((string?)c.Attribute("ref"), normRef, StringComparison.OrdinalIgnoreCase))
            .Remove();

        var tEl = new XElement(S + "t");
        TemplateXmlHelpers.SetTextPreservingWhitespace(tEl, text ?? string.Empty);
        commentList.Add(new XElement(S + "comment",
            new XAttribute("ref", normRef),
            new XAttribute("authorId", authorId.ToString(CultureInfo.InvariantCulture)),
            new XElement(S + "text", tEl)));

        RebuildVmlDrawingForSheetComments(wsRoot, sheetPart, commentList);
        return this;
    }

    /// <summary>Removes a legacy cell comment/note at <paramref name="cellRef"/> if present.</summary>
    public WorkbookTemplateEditor RemoveComment(string sheetName, string cellRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        (int row1, int col1) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string normRef = SpreadsheetReferenceHelper.ToCellRef(row1, col1);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        string? commentsPart = FindLinkedSheetPartByRelSuffix(sheetPart, "/comments");
        if (commentsPart is null || !_package.XmlParts.TryGetValue(commentsPart, out XDocument? cmDoc) || cmDoc.Root?.Element(S + "commentList") is not { } cmList)
        {
            return this;
        }

        cmList.Elements(S + "comment")
            .Where(c => string.Equals((string?)c.Attribute("ref"), normRef, StringComparison.OrdinalIgnoreCase))
            .Remove();
        RebuildVmlDrawingForSheetComments(wsRoot, sheetPart, cmList);
        return this;
    }

    /// <summary>
    /// Adds an Excel 365 modern threaded comment (<c>xl/threadedComments/threadedComment*.xml</c> + <c>xl/persons/person.xml</c>)
    /// and returns the editor for chaining.
    /// </summary>
    public WorkbookTemplateEditor AddThreadedComment(
        string sheetName,
        string cellRef,
        string text,
        string authorDisplayName,
        string? parentCommentId = null,
        bool isDone = false,
        DateTime? timestampUtc = null,
        string? commentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorDisplayName);
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string normRef = SpreadsheetReferenceHelper.ToCellRef(r, c);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        string personId = EnsureWorkbookPerson(authorDisplayName.Trim());
        string tcPart = EnsureSheetThreadedCommentsPart(sheetPart);
        XDocument tcDoc = _package.GetRequiredXml(tcPart);

        XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
        int existingCount = tcDoc.Root!.Elements(xltc + "threadedComment").Count();
        string id = string.IsNullOrWhiteSpace(commentId)
            ? SpreadsheetCommentsXmlWriter.CreateDeterministicBracedGuid($"tc-edit:{sheetName}:{normRef}:{existingCount + 1}:{text}")
            : SpreadsheetCommentsXmlWriter.NormalizeBracedGuid(commentId);
        DateTime dt = (timestampUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).ToUniversalTime();

        var el = new XElement(xltc + "threadedComment",
            new XAttribute("ref", normRef),
            new XAttribute("dT", dt.ToString("yyyy-MM-ddTHH:mm:ss.ff", CultureInfo.InvariantCulture)),
            new XAttribute("personId", personId),
            new XAttribute("id", id));
        if (!string.IsNullOrWhiteSpace(parentCommentId))
            el.Add(new XAttribute("parentId", SpreadsheetCommentsXmlWriter.NormalizeBracedGuid(parentCommentId)));
        if (isDone)
            el.Add(new XAttribute("done", "1"));
        el.Add(new XElement(xltc + "text", OoxmlXmlSecurity.StripInvalidXmlChars(text ?? string.Empty)));

        tcDoc.Root.Add(el);
        return this;
    }

    /// <summary>Marks a threaded comment on <paramref name="sheetName"/> as resolved (<c>done="1"</c>) or active (<c>done="0"</c>).</summary>
    public WorkbookTemplateEditor ResolveThreadedComment(string sheetName, string commentId, bool isDone = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commentId);
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        string? tcPart = FindLinkedSheetPartByRelSuffix(sheetPart, "/threadedComment");
        if (tcPart is null || !_package.XmlParts.TryGetValue(tcPart, out XDocument? tcDoc) || tcDoc.Root is null)
        {
            return this;
        }

        string normId = SpreadsheetCommentsXmlWriter.NormalizeBracedGuid(commentId);
        foreach (XElement tc in tcDoc.Root.Elements().Where(e => e.Name.LocalName == "threadedComment"))
        {
            if (string.Equals((string?)tc.Attribute("id"), normId, StringComparison.OrdinalIgnoreCase))
            {
                tc.SetAttributeValue("done", isDone ? "1" : "0");
            }
        }

        return this;
    }

    /// <summary>Enables or updates worksheet protection (<c>&lt;sheetProtection&gt;</c>) with SHA-512 hashing.</summary>
    public WorkbookTemplateEditor ProtectSheet(string sheetName, Action<WorksheetProtectionOptions>? configure = null)
    {
        var opts = new WorksheetProtectionOptions();
        configure?.Invoke(opts);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        wsRoot.Element(S + "sheetProtection")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, ExcelProtectionHelper.BuildSheetProtectionElement(opts, S), WorksheetChildOrder);
        return this;
    }

    /// <summary>Enables or updates workbook protection (<c>&lt;workbookProtection&gt;</c>) with SHA-512 hashing.</summary>
    public WorkbookTemplateEditor ProtectWorkbook(Action<WorkbookProtectionOptions>? configure = null)
    {
        var opts = new WorkbookProtectionOptions();
        configure?.Invoke(opts);
        XElement wbRoot = _package.GetRequiredXml(MainPartPath).Root ?? throw new InvalidDataException("xl/workbook.xml is missing root element.");
        wbRoot.Element(S + "workbookProtection")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, ExcelProtectionHelper.BuildWorkbookProtectionElement(opts, S), WorkbookChildOrder);
        return this;
    }

    /// <summary>Adds an editable protected range (<c>&lt;protectedRanges&gt;&lt;protectedRange/&gt;</c>) to <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddProtectedRange(string sheetName, string name, string sqref, string? password = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(sqref);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? container = wsRoot.Element(S + "protectedRanges");
        if (container is null)
        {
            container = new XElement(S + "protectedRanges");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, container, WorksheetChildOrder);
        }

        container.Add(ExcelProtectionHelper.BuildProtectedRangeElement(
            new ProtectedRangeOptions { Name = name.Trim(), Sqref = sqref.Trim(), Password = password }, S));
        return this;
    }

    /// <summary>Updates worksheet headers and footers (<c>&lt;headerFooter&gt;</c>) non-destructively.</summary>
    public WorkbookTemplateEditor SetHeaderFooter(string sheetName, Action<ExcelHeaderFooterOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelHeaderFooterOptions();
        configure(opts);

        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? hf = wsRoot.Element(S + "headerFooter");
        if (hf is null)
        {
            hf = new XElement(S + "headerFooter");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, hf, WorksheetChildOrder);
        }

        UpsertHeaderFooterChild(hf, "oddHeader", opts.OddHeader);
        UpsertHeaderFooterChild(hf, "oddFooter", opts.OddFooter);
        UpsertHeaderFooterChild(hf, "evenHeader", opts.EvenHeader);
        UpsertHeaderFooterChild(hf, "evenFooter", opts.EvenFooter);
        UpsertHeaderFooterChild(hf, "firstHeader", opts.FirstHeader);
        UpsertHeaderFooterChild(hf, "firstFooter", opts.FirstFooter);

        if (opts.DifferentOddEven || hf.Element(S + "evenHeader") is not null || hf.Element(S + "evenFooter") is not null)
            hf.SetAttributeValue("differentOddEven", "1");
        if (opts.DifferentFirst || hf.Element(S + "firstHeader") is not null || hf.Element(S + "firstFooter") is not null)
            hf.SetAttributeValue("differentFirst", "1");
        return this;
    }

    /// <summary>Configures worksheet print options (<c>&lt;printOptions&gt;</c>).</summary>
    public WorkbookTemplateEditor SetPrintOptions(
        string sheetName,
        bool gridLines = false,
        bool headings = false,
        bool horizontalCentered = false,
        bool verticalCentered = false)
    {
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        wsRoot.Element(S + "printOptions")?.Remove();
        var el = new XElement(S + "printOptions");
        if (horizontalCentered) el.Add(new XAttribute("horizontalCentered", "1"));
        if (verticalCentered) el.Add(new XAttribute("verticalCentered", "1"));
        if (headings) el.Add(new XAttribute("headings", "1"));
        if (gridLines) el.Add(new XAttribute("gridLines", "1"));
        TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, el, WorksheetChildOrder);
        return this;
    }

    /// <summary>Adds a manual horizontal page break after 1-based <paramref name="afterRow1Based"/> (<c>&lt;rowBreaks&gt;</c>).</summary>
    public WorkbookTemplateEditor AddRowBreak(string sheetName, int afterRow1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(afterRow1Based, 1);
        AddWorksheetBreak(sheetName, "rowBreaks", afterRow1Based, 16383);
        return this;
    }

    /// <summary>Adds a manual vertical page break after 1-based <paramref name="afterCol1Based"/> (<c>&lt;colBreaks&gt;</c>).</summary>
    public WorkbookTemplateEditor AddColumnBreak(string sheetName, int afterCol1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(afterCol1Based, 1);
        AddWorksheetBreak(sheetName, "colBreaks", afterCol1Based, 1048575);
        return this;
    }

    /// <summary>Sets worksheet tab visibility (<c>sheet/@state</c>).</summary>
    public WorkbookTemplateEditor SetSheetVisibility(string sheetName, WorksheetVisibility visibility)
    {
        if (!Enum.IsDefined(visibility)) throw new ArgumentOutOfRangeException(nameof(visibility));
        XDocument wbDoc = _package.GetRequiredXml(MainPartPath);
        XElement target = FindSheetElement(wbDoc.Descendants(S + "sheet").ToList(), sheetName)
            ?? throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");
        if (visibility == WorksheetVisibility.Visible) target.Attribute("state")?.Remove();
        else target.SetAttributeValue("state", visibility == WorksheetVisibility.Hidden ? "hidden" : "veryHidden");
        return this;
    }

    /// <summary>Sets the <c>hidden</c> attribute on 1-based <paramref name="row1Based"/>.</summary>
    public WorkbookTemplateEditor SetRowHidden(string sheetName, int row1Based, bool hidden = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row1Based, 1);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement rowEl = GetOrCreateRowElement(wsRoot, row1Based);
        if (hidden) rowEl.SetAttributeValue("hidden", "1");
        else rowEl.Attribute("hidden")?.Remove();
        return this;
    }

    /// <summary>Sets outline grouping level (<c>1..7</c>) and optional collapsed state on a 1-based row range.</summary>
    public WorkbookTemplateEditor SetRowOutline(string sheetName, int startRow1Based, int endRow1Based, int outlineLevel, bool collapsed = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startRow1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(endRow1Based, startRow1Based);
        ArgumentOutOfRangeException.ThrowIfLessThan(outlineLevel, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(outlineLevel, 7);

        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        for (int r = startRow1Based; r <= endRow1Based; r++)
        {
            XElement rowEl = GetOrCreateRowElement(wsRoot, r);
            if (outlineLevel > 0) rowEl.SetAttributeValue("outlineLevel", outlineLevel.ToString(CultureInfo.InvariantCulture));
            else rowEl.Attribute("outlineLevel")?.Remove();
            if (collapsed) rowEl.SetAttributeValue("hidden", "1");
        }

        if (outlineLevel > 0)
        {
            XElement? sfp = wsRoot.Element(S + "sheetFormatPr");
            if (sfp is not null)
            {
                int currentMax = ParseIntAttr(sfp, "outlineLevelRow", 0);
                if (outlineLevel > currentMax) sfp.SetAttributeValue("outlineLevelRow", outlineLevel.ToString(CultureInfo.InvariantCulture));
            }
        }
        return this;
    }

    /// <summary>Sets the <c>hidden</c> attribute on a column letter (such as <c>"C"</c>) or column range (such as <c>"B:D"</c>).</summary>
    public WorkbookTemplateEditor SetColumnHidden(string sheetName, string colLetterOrRange, bool hidden = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(colLetterOrRange);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        MutateColumnRange(wsRoot, colLetterOrRange, colEl =>
        {
            if (hidden) colEl.SetAttributeValue("hidden", "1");
            else colEl.Attribute("hidden")?.Remove();
        });
        return this;
    }

    /// <summary>Sets outline grouping level (<c>0..7</c>) and optional collapsed/hidden state on a column letter or column range.</summary>
    public WorkbookTemplateEditor SetColumnOutline(string sheetName, string colLetterOrRange, int outlineLevel, bool collapsed = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(colLetterOrRange);
        ArgumentOutOfRangeException.ThrowIfLessThan(outlineLevel, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(outlineLevel, 7);

        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        MutateColumnRange(wsRoot, colLetterOrRange, colEl =>
        {
            if (outlineLevel > 0) colEl.SetAttributeValue("outlineLevel", outlineLevel.ToString(CultureInfo.InvariantCulture));
            else colEl.Attribute("outlineLevel")?.Remove();
            if (collapsed) colEl.SetAttributeValue("hidden", "1");
        });

        if (outlineLevel > 0 && wsRoot.Element(S + "sheetFormatPr") is { } sfp)
        {
            int currentMax = ParseIntAttr(sfp, "outlineLevelCol", 0);
            if (outlineLevel > currentMax) sfp.SetAttributeValue("outlineLevelCol", outlineLevel.ToString(CultureInfo.InvariantCulture));
        }

        return this;
    }

    /// <summary>Configures or updates the sheet-scoped print area (<c>_xlnm.Print_Area</c>) for <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor SetPrintArea(string sheetName, string a1Range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(a1Range);
        A1Range parsed = A1Range.Parse(a1Range);
        string c1 = A1Notation.ColumnIndexToName(parsed.Start.Column);
        string c2 = A1Notation.ColumnIndexToName(parsed.End.Column);
        string absRange = parsed.IsSingleCell
            ? string.Create(CultureInfo.InvariantCulture, $"${c1}${parsed.Start.Row}")
            : string.Create(CultureInfo.InvariantCulture, $"${c1}${parsed.Start.Row}:${c2}${parsed.End.Row}");

        (int sheetIdx, string actualName) = ResolveSheetIndexAndName(sheetName);
        UpsertSheetDefinedName("_xlnm.Print_Area", sheetIdx, $"{A1Notation.FormatSheetPrefix(actualName)}{absRange}");
        return this;
    }

    /// <summary>Configures or updates repeating print title rows and/or columns (<c>_xlnm.Print_Titles</c>) for <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor SetPrintTitles(string sheetName, string? repeatRows = null, string? repeatColumns = null)
    {
        if (string.IsNullOrWhiteSpace(repeatRows) && string.IsNullOrWhiteSpace(repeatColumns))
        {
            throw new ArgumentException("At least one of repeatRows or repeatColumns must be specified.");
        }

        (int sheetIdx, string actualName) = ResolveSheetIndexAndName(sheetName);
        string prefix = A1Notation.FormatSheetPrefix(actualName);
        string? colsExpr = null;
        string? rowsExpr = null;

        if (!string.IsNullOrWhiteSpace(repeatColumns))
        {
            A1Range parsedCols = A1Range.Parse(repeatColumns.Trim());
            string c1 = A1Notation.ColumnIndexToName(parsedCols.Start.Column);
            string c2 = A1Notation.ColumnIndexToName(parsedCols.End.Column);
            colsExpr = $"{prefix}${c1}:${c2}";
        }

        if (!string.IsNullOrWhiteSpace(repeatRows))
        {
            A1Range parsedRows = A1Range.Parse(repeatRows.Trim());
            rowsExpr = string.Create(CultureInfo.InvariantCulture, $"{prefix}${parsedRows.Start.Row}:${parsedRows.End.Row}");
        }

        string formula = colsExpr is not null && rowsExpr is not null
            ? $"{colsExpr},{rowsExpr}"
            : (colsExpr ?? rowsExpr!);
        UpsertSheetDefinedName("_xlnm.Print_Titles", sheetIdx, formula);
        return this;
    }

    private (int SheetIndex, string ActualName) ResolveSheetIndexAndName(string sheetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        XDocument wbDoc = _package.GetRequiredXml(MainPartPath);
        List<XElement> sheets = wbDoc.Descendants(S + "sheet").ToList();
        XElement target = FindSheetElement(sheets, sheetName)
            ?? throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");
        return (sheets.IndexOf(target), (string?)target.Attribute("name") ?? sheetName);
    }

    private void UpsertSheetDefinedName(string definedName, int localSheetId, string formula)
    {
        XElement wbRoot = _package.GetRequiredXml(MainPartPath).Root
            ?? throw new InvalidDataException("xl/workbook.xml is missing root element.");
        XElement? definedNames = wbRoot.Element(S + "definedNames");
        if (definedNames is null)
        {
            definedNames = new XElement(S + "definedNames");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, definedNames, WorkbookChildOrder);
        }

        string idStr = localSheetId.ToString(CultureInfo.InvariantCulture);
        definedNames.Elements(S + "definedName")
            .Where(dn => string.Equals((string?)dn.Attribute("name"), definedName, StringComparison.OrdinalIgnoreCase) &&
                         string.Equals((string?)dn.Attribute("localSheetId"), idStr, StringComparison.Ordinal))
            .Remove();

        definedNames.Add(new XElement(S + "definedName",
            new XAttribute("name", definedName),
            new XAttribute("localSheetId", idStr),
            formula));
    }

    private void MutateColumnRange(XElement wsRoot, string colLetterOrRange, Action<XElement> mutateCol)
    {
        string trimmed = colLetterOrRange.Trim();
        int colon = trimmed.IndexOf(':');
        int colStart = colon >= 0 ? A1Notation.ColumnNameToIndex(trimmed[..colon]) : A1Notation.ColumnNameToIndex(trimmed);
        int colEnd = colon >= 0 ? A1Notation.ColumnNameToIndex(trimmed[(colon + 1)..]) : colStart;
        if (colEnd < colStart) (colStart, colEnd) = (colEnd, colStart);

        XElement cols = wsRoot.Element(S + "cols") ?? CreateColsContainer(wsRoot);
        var rebuilt = new List<XElement>();
        var coveredByExisting = new Dictionary<int, XElement>();

        foreach (XElement existing in cols.Elements(S + "col").ToList())
        {
            int eMin = ParseIntAttr(existing, "min", 0);
            int eMax = ParseIntAttr(existing, "max", 0);
            existing.Remove();
            if (eMin < 1 || eMax < eMin) continue;

            if (eMax < colStart || eMin > colEnd)
            {
                rebuilt.Add(existing);
                continue;
            }

            if (eMin < colStart)
            {
                var leftPart = new XElement(existing);
                leftPart.SetAttributeValue("min", eMin.ToString(CultureInfo.InvariantCulture));
                leftPart.SetAttributeValue("max", (colStart - 1).ToString(CultureInfo.InvariantCulture));
                rebuilt.Add(leftPart);
            }

            int overlapStart = Math.Max(eMin, colStart);
            int overlapEnd = Math.Min(eMax, colEnd);
            for (int c = overlapStart; c <= overlapEnd; c++)
            {
                var clone = new XElement(existing);
                clone.SetAttributeValue("min", c.ToString(CultureInfo.InvariantCulture));
                clone.SetAttributeValue("max", c.ToString(CultureInfo.InvariantCulture));
                coveredByExisting[c] = clone;
            }

            if (eMax > colEnd)
            {
                var rightPart = new XElement(existing);
                rightPart.SetAttributeValue("min", (colEnd + 1).ToString(CultureInfo.InvariantCulture));
                rightPart.SetAttributeValue("max", eMax.ToString(CultureInfo.InvariantCulture));
                rebuilt.Add(rightPart);
            }
        }

        for (int c = colStart; c <= colEnd; c++)
        {
            if (!coveredByExisting.TryGetValue(c, out XElement? colEl))
            {
                colEl = new XElement(S + "col",
                    new XAttribute("min", c.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("max", c.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("width", "10.71"));
            }

            mutateCol(colEl);
            rebuilt.Add(colEl);
        }

        rebuilt.Sort(static (a, b) => ParseIntAttr(a, "min", 0).CompareTo(ParseIntAttr(b, "min", 0)));
        foreach (XElement colEl in rebuilt) cols.Add(colEl);
    }

    private int AddSharedStringElement(XElement srcSi)
    {
        if (srcSi.Element(S + "r") is null)
        {
            string plain = string.Concat(srcSi.Descendants(S + "t").Select(t => t.Value));
            return GetOrAddSharedString(plain);
        }

        XDocument sstDoc = GetOrCreateSharedStringsDoc();
        XElement sst = sstDoc.Root!;
        int existingCount = sst.Elements(S + "si").Count();
        sst.Add(new XElement(srcSi));
        long currentCount = long.TryParse((string?)sst.Attribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long c) ? c : existingCount;
        int newUnique = existingCount + 1;
        sst.SetAttributeValue("count", Math.Max(currentCount + 1, newUnique).ToString(CultureInfo.InvariantCulture));
        sst.SetAttributeValue("uniqueCount", newUnique.ToString(CultureInfo.InvariantCulture));
        return existingCount;
    }

    private string CopyCommentsDependency(TemplatePackage tempPkg, string srcCommentsPart, string newSheetPart)
    {
        int num = FindNextUnusedPartNumber("xl/comments", ".xml");
        string dstPart = $"xl/comments{num.ToString(CultureInfo.InvariantCulture)}.xml";
        _package.XmlParts[dstPart] = new XDocument(tempPkg.GetRequiredXml(srcCommentsPart));
        _package.SetOverrideContentType(dstPart, SpreadsheetCommentsXmlWriter.CtComments);
        return _package.AddRelationship(newSheetPart, SpreadsheetCommentsXmlWriter.RelComments, $"../comments{num.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private string CopyVmlDependency(TemplatePackage tempPkg, string srcVmlPart, string newSheetPart)
    {
        int num = 1;
        while (_package.BinaryParts.ContainsKey($"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml") ||
               _package.XmlParts.ContainsKey($"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml"))
        {
            num++;
        }

        string dstPart = $"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml";
        if (tempPkg.BinaryParts.TryGetValue(srcVmlPart, out byte[]? bytes))
            _package.BinaryParts[dstPart] = (byte[])bytes.Clone();
        else if (tempPkg.XmlParts.TryGetValue(srcVmlPart, out XDocument? vmlDoc))
            _package.BinaryParts[dstPart] = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(vmlDoc);

        _package.EnsureDefaultContentType("vml", SpreadsheetCommentsXmlWriter.CtVmlDrawing);
        return _package.AddRelationship(newSheetPart, SpreadsheetCommentsXmlWriter.RelVmlDrawing, $"../drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml");
    }

    private string CopyThreadedCommentsDependency(TemplatePackage tempPkg, string srcTcPart, string newSheetPart)
    {
        MergeTempPersons(tempPkg);
        int num = FindNextUnusedPartNumber("xl/threadedComments/threadedComment", ".xml");
        string dstPart = $"xl/threadedComments/threadedComment{num.ToString(CultureInfo.InvariantCulture)}.xml";
        _package.XmlParts[dstPart] = new XDocument(tempPkg.GetRequiredXml(srcTcPart));
        _package.SetOverrideContentType(dstPart, SpreadsheetCommentsXmlWriter.CtThreadedComments);
        return _package.AddRelationship(newSheetPart, SpreadsheetCommentsXmlWriter.RelThreadedComments, $"../threadedComments/threadedComment{num.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private void AddWorksheetBreak(string sheetName, string containerName, int id, int maxCoord)
    {
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? container = wsRoot.Element(S + containerName);
        if (container is null)
        {
            container = new XElement(S + containerName);
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, container, WorksheetChildOrder);
        }

        string idStr = id.ToString(CultureInfo.InvariantCulture);
        if (!container.Elements(S + "brk").Any(b => string.Equals((string?)b.Attribute("id"), idStr, StringComparison.Ordinal)))
        {
            container.Add(new XElement(S + "brk",
                new XAttribute("id", idStr),
                new XAttribute("max", maxCoord.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("man", "1")));
        }

        int total = container.Elements(S + "brk").Count();
        container.SetAttributeValue("count", total.ToString(CultureInfo.InvariantCulture));
        container.SetAttributeValue("manualBreakCount", total.ToString(CultureInfo.InvariantCulture));
    }

    private static void UpsertHeaderFooterChild(XElement hf, string localName, string? value)
    {
        if (value is null) return;
        hf.Element(S + localName)?.Remove();
        if (value.Length > 0)
        {
            TemplateXmlHelpers.InsertElementInSchemaOrder(
                hf,
                new XElement(S + localName, OoxmlXmlSecurity.StripInvalidXmlChars(value)),
                HeaderFooterChildOrder);
        }
    }

    private int AddRichSharedString(IReadOnlyList<ExcelRichTextRun> runs)
    {
        XDocument sstDoc = GetOrCreateSharedStringsDoc();
        XElement sst = sstDoc.Root!;
        int existingCount = sst.Elements(S + "si").Count();
        var si = new XElement(S + "si");
        SpreadsheetCommentsXmlWriter.AppendRichTextRuns(si, runs, S);
        sst.Add(si);

        long currentCount = long.TryParse((string?)sst.Attribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long c) ? c : existingCount;
        int newUnique = existingCount + 1;
        sst.SetAttributeValue("count", Math.Max(currentCount + 1, newUnique).ToString(CultureInfo.InvariantCulture));
        sst.SetAttributeValue("uniqueCount", newUnique.ToString(CultureInfo.InvariantCulture));
        return existingCount;
    }

    private string? FindLinkedSheetPartByRelSuffix(string sheetPart, string suffix)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sheetPart);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return null;
        string sheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(type) && type.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(target))
            {
                return OoxmlPackageValidator.ResolveTargetPath(sheetDir, target);
            }
        }
        return null;
    }

    private string EnsureSheetCommentsPart(string sheetPart)
    {
        string? existing = FindLinkedSheetPartByRelSuffix(sheetPart, "/comments");
        if (existing is not null && _package.XmlParts.ContainsKey(existing)) return existing;

        int num = FindNextUnusedPartNumber("xl/comments", ".xml");
        string part = $"xl/comments{num.ToString(CultureInfo.InvariantCulture)}.xml";
        _package.XmlParts[part] = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(S + "comments", new XElement(S + "authors"), new XElement(S + "commentList")));
        _package.SetOverrideContentType(part, SpreadsheetCommentsXmlWriter.CtComments);
        _package.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelComments, TemplatePackage.BuildRelativeTarget("xl/worksheets", part));
        return part;
    }

    private void RebuildVmlDrawingForSheetComments(XElement wsRoot, string sheetPart, XElement commentList)
    {
        var items = new List<ExcelLegacyCommentInfo>();
        foreach (XElement cm in commentList.Elements(S + "comment"))
        {
            string? r = (string?)cm.Attribute("ref");
            if (!string.IsNullOrWhiteSpace(r))
            {
                items.Add(new ExcelLegacyCommentInfo(r.Trim(), string.Empty, string.Empty));
            }
        }

        string? existingVml = FindLinkedSheetPartByRelSuffix(sheetPart, "/vmlDrawing");
        if (items.Count == 0)
        {
            wsRoot.Element(S + "legacyDrawing")?.Remove();
            return;
        }

        string vmlPart;
        if (existingVml is not null)
        {
            vmlPart = existingVml;
        }
        else
        {
            int num = 1;
            while (_package.BinaryParts.ContainsKey($"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml") ||
                   _package.XmlParts.ContainsKey($"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml"))
            {
                num++;
            }
            vmlPart = $"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml";
            string rid = _package.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelVmlDrawing, TemplatePackage.BuildRelativeTarget("xl/worksheets", vmlPart));
            wsRoot.Element(S + "legacyDrawing")?.Remove();
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, new XElement(S + "legacyDrawing", new XAttribute(R + "id", rid)), WorksheetChildOrder);
        }

        _package.BinaryParts[vmlPart] = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(
            SpreadsheetCommentsXmlWriter.BuildVmlDrawingXml(items, 1));
        _package.EnsureDefaultContentType("vml", SpreadsheetCommentsXmlWriter.CtVmlDrawing);
    }

    private string EnsureWorkbookPerson(string displayName)
    {
        const string personPart = "xl/persons/person.xml";
        XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
        if (!_package.XmlParts.TryGetValue(personPart, out XDocument? personDoc) || personDoc.Root is null)
        {
            personDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(xltc + "personList", new XAttribute(XNamespace.Xmlns + "xltc", xltc.NamespaceName)));
            _package.XmlParts[personPart] = personDoc;
            _package.SetOverrideContentType(personPart, SpreadsheetCommentsXmlWriter.CtPersons);
            XDocument wbRels = _package.GetOrCreateRels(MainPartPath);
            if (!wbRels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
                string.Equals((string?)e.Attribute("Type"), SpreadsheetCommentsXmlWriter.RelPersons, StringComparison.OrdinalIgnoreCase)))
            {
                _package.AddRelationship(MainPartPath, SpreadsheetCommentsXmlWriter.RelPersons, "persons/person.xml");
            }
        }

        foreach (XElement p in personDoc.Root!.Elements().Where(e => e.Name.LocalName == "person"))
        {
            if (string.Equals((string?)p.Attribute("displayName"), displayName, StringComparison.OrdinalIgnoreCase) &&
                (string?)p.Attribute("id") is { Length: > 0 } existingId)
            {
                return existingId;
            }
        }

        string newId = SpreadsheetCommentsXmlWriter.CreateDeterministicBracedGuid($"person:{displayName}");
        personDoc.Root.Add(new XElement(xltc + "person",
            new XAttribute("displayName", OoxmlXmlSecurity.StripInvalidXmlChars(displayName)),
            new XAttribute("id", newId),
            new XAttribute("userId", OoxmlXmlSecurity.StripInvalidXmlChars(displayName)),
            new XAttribute("providerId", "None")));
        return newId;
    }

    private string EnsureSheetThreadedCommentsPart(string sheetPart)
    {
        string? existing = FindLinkedSheetPartByRelSuffix(sheetPart, "/threadedComment");
        if (existing is not null && _package.XmlParts.ContainsKey(existing)) return existing;

        int num = FindNextUnusedPartNumber("xl/threadedComments/threadedComment", ".xml");
        string part = $"xl/threadedComments/threadedComment{num.ToString(CultureInfo.InvariantCulture)}.xml";
        XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
        _package.XmlParts[part] = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(xltc + "ThreadedComments", new XAttribute(XNamespace.Xmlns + "xltc", xltc.NamespaceName)));
        _package.SetOverrideContentType(part, SpreadsheetCommentsXmlWriter.CtThreadedComments);
        _package.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelThreadedComments, TemplatePackage.BuildRelativeTarget("xl/worksheets", part));
        return part;
    }

    private string CopyPivotTableDependency(TemplatePackage tempPkg, string srcPivotPart, string newSheetPart)
    {
        int ptNum = FindNextUnusedPartNumber("xl/pivotTables/pivotTable", ".xml");
        string dstPivotPart = $"xl/pivotTables/pivotTable{ptNum.ToString(CultureInfo.InvariantCulture)}.xml";
        XDocument ptDoc = new(tempPkg.GetRequiredXml(srcPivotPart));

        int newCacheId = FindMaxExistingPivotCacheId() + 1;
        ptDoc.Root?.SetAttributeValue("cacheId", newCacheId.ToString(CultureInfo.InvariantCulture));

        string srcPtRelsPath = TemplatePackage.BuildRelsPath(srcPivotPart);
        if (tempPkg.XmlParts.TryGetValue(srcPtRelsPath, out XDocument? srcPtRels) && srcPtRels.Root is not null)
        {
            string srcPtDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcPtRelsPath);
            foreach (XElement rel in srcPtRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (!string.Equals(type, RelPivotCacheDef, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(target))
                {
                    continue;
                }

                string srcCacheDefPart = OoxmlPackageValidator.ResolveTargetPath(srcPtDir, target);
                int cacheNum = FindNextUnusedPartNumber("xl/pivotCache/pivotCacheDefinition", ".xml");
                string dstCacheDefPart = $"xl/pivotCache/pivotCacheDefinition{cacheNum.ToString(CultureInfo.InvariantCulture)}.xml";
                XDocument cacheDefDoc = new(tempPkg.GetRequiredXml(srcCacheDefPart));

                string srcCacheRelsPath = TemplatePackage.BuildRelsPath(srcCacheDefPart);
                if (tempPkg.XmlParts.TryGetValue(srcCacheRelsPath, out XDocument? srcCacheRels) && srcCacheRels.Root is not null)
                {
                    var cacheRidMap = new Dictionary<string, string>(StringComparer.Ordinal);
                    string srcCacheDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcCacheRelsPath);
                    foreach (XElement cRel in srcCacheRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
                    {
                        string? cType = (string?)cRel.Attribute("Type");
                        string? cTarget = (string?)cRel.Attribute("Target");
                        string? oldCid = (string?)cRel.Attribute("Id");
                        if (!string.Equals(cType, RelPivotCacheRecords, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(cTarget))
                            continue;

                        string srcRecPart = OoxmlPackageValidator.ResolveTargetPath(srcCacheDir, cTarget);
                        int recNum = FindNextUnusedPartNumber("xl/pivotCache/pivotCacheRecords", ".xml");
                        string dstRecPart = $"xl/pivotCache/pivotCacheRecords{recNum.ToString(CultureInfo.InvariantCulture)}.xml";
                        _package.XmlParts[dstRecPart] = new XDocument(tempPkg.GetRequiredXml(srcRecPart));
                        _package.SetOverrideContentType(dstRecPart, PivotCacheRecordsContentType);
                        string newRecRid = _package.AddRelationship(dstCacheDefPart, RelPivotCacheRecords, $"pivotCacheRecords{recNum.ToString(CultureInfo.InvariantCulture)}.xml");
                        if (!string.IsNullOrEmpty(oldCid)) cacheRidMap[oldCid] = newRecRid;
                    }

                    if (cacheRidMap.Count > 0 && cacheDefDoc.Root is not null)
                        RemapRidAttrsSinglePass(cacheDefDoc.Root, cacheRidMap);
                }

                _package.XmlParts[dstCacheDefPart] = cacheDefDoc;
                _package.SetOverrideContentType(dstCacheDefPart, PivotCacheDefContentType);
                _package.AddRelationship(dstPivotPart, RelPivotCacheDef, $"../pivotCache/pivotCacheDefinition{cacheNum.ToString(CultureInfo.InvariantCulture)}.xml");

                string wbCacheRid = _package.AddRelationship(MainPartPath, RelPivotCacheDef, $"pivotCache/pivotCacheDefinition{cacheNum.ToString(CultureInfo.InvariantCulture)}.xml");
                XElement wbRoot = _package.GetRequiredXml(MainPartPath).Root!;
                XElement? pivotCaches = wbRoot.Element(S + "pivotCaches");
                if (pivotCaches is null)
                {
                    pivotCaches = new XElement(S + "pivotCaches");
                    TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, pivotCaches, WorkbookChildOrder);
                }
                pivotCaches.Add(new XElement(S + "pivotCache",
                    new XAttribute("cacheId", newCacheId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(R + "id", wbCacheRid)));
            }
        }

        _package.XmlParts[dstPivotPart] = ptDoc;
        _package.SetOverrideContentType(dstPivotPart, PivotTableContentType);
        return _package.AddRelationship(newSheetPart, RelPivotTable, $"../pivotTables/pivotTable{ptNum.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private int FindMaxExistingPivotCacheId()
    {
        int maxId = 0;
        XElement? wbRoot = _package.GetRequiredXml(MainPartPath).Root;
        foreach (XElement pc in wbRoot?.Element(S + "pivotCaches")?.Elements(S + "pivotCache") ?? Enumerable.Empty<XElement>())
        {
            int id = ParseIntAttr(pc, "cacheId", 0);
            if (id > maxId) maxId = id;
        }
        return maxId;
    }

    private void PruneOrphanedPivotCaches()
    {
        XElement? wbRoot = _package.GetRequiredXml(MainPartPath).Root;
        XElement? pivotCaches = wbRoot?.Element(S + "pivotCaches");
        if (pivotCaches is null) return;

        var liveCacheIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (kvp.Key.StartsWith("xl/pivotTables/pivotTable", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                (string?)kvp.Value.Root?.Attribute("cacheId") is { Length: > 0 } cid)
            {
                liveCacheIds.Add(cid);
            }
        }

        XDocument wbRels = _package.GetOrCreateRels(MainPartPath);
        foreach (XElement pc in pivotCaches.Elements(S + "pivotCache").ToList())
        {
            string? cacheId = (string?)pc.Attribute("cacheId");
            if (!string.IsNullOrEmpty(cacheId) && liveCacheIds.Contains(cacheId))
            {
                continue;
            }

            string? rid = (string?)pc.Attribute(R + "id");
            pc.Remove();
            if (!string.IsNullOrEmpty(rid))
            {
                XElement? rel = wbRels.Root?.Elements().FirstOrDefault(e =>
                    e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), rid, StringComparison.Ordinal));
                string? target = (string?)rel?.Attribute("Target");
                rel?.Remove();
                if (!string.IsNullOrEmpty(target))
                {
                    string cachePart = OoxmlPackageValidator.ResolveTargetPath("xl", target);
                    RemoveExclusivePartGraphIfUnreferenced(cachePart);
                }
            }
        }

        if (!pivotCaches.HasElements)
        {
            pivotCaches.Remove();
        }
    }

    private void MergeTempPersons(TemplatePackage tempPkg)
    {
        const string personPart = "xl/persons/person.xml";
        if (!tempPkg.XmlParts.TryGetValue(personPart, out XDocument? srcPersons) || srcPersons.Root is null) return;

        foreach (XElement p in srcPersons.Root.Elements().Where(e => e.Name.LocalName == "person"))
        {
            string? id = (string?)p.Attribute("id");
            string? display = (string?)p.Attribute("displayName");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(display)) continue;

            XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
            if (!_package.XmlParts.TryGetValue(personPart, out XDocument? dstPersons) || dstPersons.Root is null)
            {
                dstPersons = new XDocument(
                    new XDeclaration("1.0", "utf-8", "yes"),
                    new XElement(xltc + "personList", new XAttribute(XNamespace.Xmlns + "xltc", xltc.NamespaceName)));
                _package.XmlParts[personPart] = dstPersons;
                _package.SetOverrideContentType(personPart, SpreadsheetCommentsXmlWriter.CtPersons);
                _package.AddRelationship(MainPartPath, SpreadsheetCommentsXmlWriter.RelPersons, "persons/person.xml");
            }

            if (!dstPersons.Root!.Elements().Any(e => e.Name.LocalName == "person" && string.Equals((string?)e.Attribute("id"), id, StringComparison.OrdinalIgnoreCase)))
            {
                dstPersons.Root.Add(new XElement(p));
            }
        }
    }

    private static XElement CreateAndAddFirst(XElement parent, XElement child)
    {
        parent.AddFirst(child);
        return child;
    }

    private static XElement CreateAndAdd(XElement parent, XElement child)
    {
        parent.Add(child);
        return child;
    }
}
