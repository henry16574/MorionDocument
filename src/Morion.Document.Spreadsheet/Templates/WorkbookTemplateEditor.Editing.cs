using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Media;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    private const string RelTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";

    private const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string StylesContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";
    private const string DrawingContentType = "application/vnd.openxmlformats-officedocument.drawing+xml";
    private const string ChartContentType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
    private const string TableContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml";

    private static readonly string[] StylesChildOrder =
    {
        "numFmts", "fonts", "fills", "borders", "cellStyleXfs", "cellXfs", "cellStyles", "dxfs", "tableStyles", "extLst"
    };

    private static readonly string[] SheetPrChildOrder = { "tabColor", "outlinePr", "pageSetUpPr" };

    /// <summary>Performs the set metadata operation.</summary>
    public WorkbookTemplateEditor SetMetadata(Action<DocumentMetadata> configure)
    {
        TemplateEditingHelpers.ApplyMetadata(_package, configure);
        return this;
    }

    /// <summary>Performs the add sheet operation.</summary>
    public WorkbookTemplateEditor AddSheet(string name, Action<WorksheetBuilder>? configure = null)
    {
        var usedNames = new HashSet<string>(SheetNames, StringComparer.OrdinalIgnoreCase);
        string safeName = SpreadsheetReferenceHelper.SanitizeSheetName(name, usedNames, usedNames.Count + 1);

        var tempWb = new WorkbookBuilder();
        if (IsDate1904Workbook()) tempWb.UseDate1904(true);
        tempWb.AddSheet(safeName, ws => configure?.Invoke(ws));
        TemplatePackage tempPkg = TemplatePackage.Open(tempWb.ToBytes(), MainPartPath);

        int nextSheetNum = FindNextUnusedPartNumber("xl/worksheets/sheet", ".xml");
        string nextSheetStr = nextSheetNum.ToString(CultureInfo.InvariantCulture);
        string newSheetPart = $"xl/worksheets/sheet{nextSheetStr}.xml";
        XDocument newSheetDoc = new(tempPkg.GetRequiredXml("xl/worksheets/sheet1.xml"));
        newSheetDoc.Root?.Element(S + "sheetViews")?.Element(S + "sheetView")?.Attribute("tabSelected")?.Remove();

        XElement wbRoot = _package.GetRequiredXml(MainPartPath).Root
            ?? throw new InvalidDataException("xl/workbook.xml is missing root element.");
        XElement sheetsEl = wbRoot.Element(S + "sheets")
            ?? throw new InvalidDataException("xl/workbook.xml is missing <sheets>.");
        int newSheetIndex0Based = sheetsEl.Elements(S + "sheet").Count();
        int maxSheetId = 0;
        foreach (XElement sh in sheetsEl.Elements(S + "sheet"))
            if (int.TryParse((string?)sh.Attribute("sheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > maxSheetId) maxSheetId = id;
        int newSheetId = maxSheetId + 1;

        (Dictionary<int, int> xfMap, Dictionary<int, int> dxfMap) = MergeStylesFrom(tempPkg);
        RemapSharedStringsAndStyles(newSheetDoc, tempPkg, xfMap, dxfMap);
        Dictionary<string, string> tableRenameMap = CopySheetDependencies(tempPkg, newSheetDoc, newSheetPart, newSheetId);

        if (tempPkg.XmlParts.ContainsKey(ExcelFormulaXmlCompatibility.MetadataPartPath))
        {
            int cm = ExcelFormulaXmlCompatibility.EnsureDynamicArrayMetadataPart(_package);
            if (cm != 1 && newSheetDoc.Root is not null)
            {
                string cmStr = cm.ToString(CultureInfo.InvariantCulture);
                foreach (XElement c in newSheetDoc.Root.Descendants(S + "c"))
                {
                    if (string.Equals((string?)c.Attribute("cm"), "1", StringComparison.Ordinal))
                    {
                        c.SetAttributeValue("cm", cmStr);
                    }
                }
            }
        }

        _package.XmlParts[newSheetPart] = newSheetDoc;
        _package.SetOverrideContentType(newSheetPart, WorksheetContentType);

        XElement? tempWbRoot = tempPkg.GetRequiredXml(MainPartPath).Root;
        string? sheetState = (string?)tempWbRoot?.Element(S + "sheets")?.Element(S + "sheet")?.Attribute("state");

        string sheetRelId = _package.AddRelationship(MainPartPath, RelWorksheet, $"worksheets/sheet{nextSheetStr}.xml");
        var newSheetEl = new XElement(S + "sheet",
            new XAttribute("name", safeName),
            new XAttribute("sheetId", newSheetId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(R + "id", sheetRelId));
        if (!string.IsNullOrEmpty(sheetState))
        {
            newSheetEl.SetAttributeValue("state", sheetState);
        }
        sheetsEl.Add(newSheetEl);

        if (tempWbRoot?.Element(S + "definedNames") is { HasElements: true } tempDefinedNames)
        {
            XElement? dstDefinedNames = wbRoot.Element(S + "definedNames");
            foreach (XElement srcDn in tempDefinedNames.Elements(S + "definedName"))
            {
                if (!int.TryParse((string?)srcDn.Attribute("localSheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int srcLocalIdx) ||
                    srcLocalIdx != 0)
                {
                    continue;
                }

                var clonedDn = new XElement(srcDn);
                clonedDn.SetAttributeValue("localSheetId", newSheetIndex0Based.ToString(CultureInfo.InvariantCulture));
                if (tableRenameMap.Count > 0 && !string.IsNullOrWhiteSpace(clonedDn.Value))
                {
                    clonedDn.Value = A1FormulaReferenceRewriter.RenameTables(clonedDn.Value, tableRenameMap);
                }

                if (dstDefinedNames is null)
                {
                    dstDefinedNames = new XElement(S + "definedNames");
                    TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, dstDefinedNames, WorkbookChildOrder);
                }

                dstDefinedNames.Add(clonedDn);
            }
        }

        InvalidateCalcChain();
        return this;
    }

    /// <summary>Performs the rename sheet operation.</summary>
    public WorkbookTemplateEditor RenameSheet(string oldName, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oldName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);

        XDocument wbDoc = _package.GetRequiredXml(MainPartPath);
        List<XElement> sheets = wbDoc.Descendants(S + "sheet").ToList();
        XElement target = FindSheetElement(sheets, oldName)
            ?? throw new KeyNotFoundException($"Worksheet '{oldName}' was not found in workbook.");

        string actualOldName = (string?)target.Attribute("name") ?? oldName;
        var otherNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement sh in sheets)
        {
            if (!ReferenceEquals(sh, target) && (string?)sh.Attribute("name") is { Length: > 0 } existing)
                otherNames.Add(existing);
        }

        string sanitizedNewName = SpreadsheetReferenceHelper.SanitizeSheetName(newName, otherNames, 1);
        target.SetAttributeValue("name", sanitizedNewName);

        if (!string.Equals(actualOldName, sanitizedNewName, StringComparison.OrdinalIgnoreCase))
        {
            bool anyUpdated = false;
            XNamespace xm = SpreadsheetX14XmlWriter.Xm;
            XNamespace cx = ExtendedChartXmlWriter.ChartExNamespace;

            foreach (XDocument wsDoc in GetWorksheetDocuments())
            {
                foreach (XElement fEl in wsDoc.Descendants(S + "f"))
                {
                    if (string.IsNullOrWhiteSpace(fEl.Value)) continue;
                    string updated = A1FormulaReferenceRewriter.RenameSheet(fEl.Value, actualOldName, sanitizedNewName);
                    if (!string.Equals(updated, fEl.Value, StringComparison.Ordinal))
                    {
                        fEl.Value = updated;
                        fEl.Parent?.Element(S + "v")?.Remove();
                        anyUpdated = true;
                    }
                }

                foreach (XElement cfFormula in wsDoc.Descendants(S + "cfRule").Elements(S + "formula"))
                {
                    if (string.IsNullOrWhiteSpace(cfFormula.Value)) continue;
                    string updated = A1FormulaReferenceRewriter.RenameSheet(cfFormula.Value, actualOldName, sanitizedNewName);
                    if (!string.Equals(updated, cfFormula.Value, StringComparison.Ordinal))
                    {
                        cfFormula.Value = updated;
                        anyUpdated = true;
                    }
                }

                foreach (XElement dv in wsDoc.Descendants(S + "dataValidation"))
                {
                    anyUpdated |= RewriteDataValidationSheetRefs(dv, actualOldName, sanitizedNewName);
                }

                // Rewrite x14:dataValidation, x14:sparklineGroups, and x14:conditionalFormatting (<xm:f>).
                foreach (XElement xmFormula in wsDoc.Descendants(xm + "f"))
                {
                    if (string.IsNullOrWhiteSpace(xmFormula.Value)) continue;
                    string updated = A1FormulaReferenceRewriter.RenameSheet(xmFormula.Value, actualOldName, sanitizedNewName);
                    if (!string.Equals(updated, xmFormula.Value, StringComparison.Ordinal))
                    {
                        xmFormula.Value = updated;
                        anyUpdated = true;
                    }
                }

                foreach (XElement hl in wsDoc.Descendants(S + "hyperlink"))
                {
                    if ((string?)hl.Attribute("location") is not { Length: > 0 } loc) continue;
                    string updatedLoc = A1FormulaReferenceRewriter.RewriteHyperlinkLocation(loc, actualOldName, sanitizedNewName);
                    if (!string.Equals(updatedLoc, loc, StringComparison.Ordinal))
                    {
                        hl.SetAttributeValue("location", updatedLoc);
                    }
                }
            }

            if (wbDoc.Root?.Element(S + "definedNames") is { } definedNames)
            {
                foreach (XElement dn in definedNames.Elements(S + "definedName"))
                {
                    if (string.IsNullOrWhiteSpace(dn.Value)) continue;
                    string updated = A1FormulaReferenceRewriter.RenameSheet(dn.Value, actualOldName, sanitizedNewName);
                    if (!string.Equals(updated, dn.Value, StringComparison.Ordinal))
                    {
                        dn.Value = updated;
                        anyUpdated = true;
                    }
                }
            }

            foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
            {
                if (kvp.Key.StartsWith("xl/charts/", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (XElement cf in kvp.Value.Descendants().Where(e => e.Name == C + "f" || e.Name == cx + "f"))
                    {
                        if (string.IsNullOrWhiteSpace(cf.Value)) continue;
                        string updated = A1FormulaReferenceRewriter.RenameSheet(cf.Value, actualOldName, sanitizedNewName);
                        if (!string.Equals(updated, cf.Value, StringComparison.Ordinal))
                        {
                            cf.Value = updated;
                            anyUpdated = true;
                        }
                    }
                }
                else if (kvp.Key.StartsWith("xl/pivotCache/", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (XElement wsSrc in kvp.Value.Descendants(S + "worksheetSource"))
                    {
                        if (string.Equals((string?)wsSrc.Attribute("sheet"), actualOldName, StringComparison.OrdinalIgnoreCase))
                        {
                            wsSrc.SetAttributeValue("sheet", sanitizedNewName);
                            anyUpdated = true;
                        }
                    }
                }
            }

            if (anyUpdated) SetFullCalcOnLoad(true);
            InvalidateCalcChain();
        }

        return this;
    }

    private static bool RewriteDataValidationSheetRefs(XElement dv, string oldSheetName, string newSheetName)
    {
        bool changed = false;
        foreach (string childName in new[] { "formula1", "formula2" })
        {
            if (dv.Element(S + childName) is not { } fEl || string.IsNullOrWhiteSpace(fEl.Value)) continue;
            string updated = A1FormulaReferenceRewriter.RenameSheet(fEl.Value, oldSheetName, newSheetName);
            if (!string.Equals(updated, fEl.Value, StringComparison.Ordinal))
            {
                fEl.Value = updated;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Performs the delete sheet operation.</summary>
    public WorkbookTemplateEditor DeleteSheet(string sheetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        XDocument wbDoc = _package.GetRequiredXml(MainPartPath);
        List<XElement> sheets = wbDoc.Descendants(S + "sheet").ToList();
        if (sheets.Count <= 1) throw new InvalidOperationException("Cannot delete the only remaining sheet in the workbook.");

        XElement target = FindSheetElement(sheets, sheetName)
            ?? throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");

        int deletedIndex = sheets.IndexOf(target);
        string relId = (string?)target.Attribute(R + "id") ?? throw new InvalidDataException($"Worksheet '{sheetName}' is missing r:id attribute.");
        string sheetPart = ResolveSheetPartPath(relId);
        List<string> candidateSubParts = CollectInternalRelationshipTargets(sheetPart);

        target.Remove();
        _package.GetOrCreateRels(MainPartPath).Descendants().FirstOrDefault(e =>
            e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal))?.Remove();

        _package.XmlParts.Remove(sheetPart);
        _package.XmlParts.Remove(TemplatePackage.BuildRelsPath(sheetPart));
        _package.RemoveOverrideContentType(sheetPart);

        foreach (string subPart in candidateSubParts)
        {
            RemoveExclusivePartGraphIfUnreferenced(subPart);
        }

        if (wbDoc.Root?.Element(S + "definedNames") is { } definedNames)
        {
            foreach (XElement dn in definedNames.Elements(S + "definedName").ToList())
            {
                if (int.TryParse((string?)dn.Attribute("localSheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int localId))
                {
                    if (localId == deletedIndex) dn.Remove();
                    else if (localId > deletedIndex) dn.SetAttributeValue("localSheetId", (localId - 1).ToString(CultureInfo.InvariantCulture));
                }
            }
            if (!definedNames.HasElements) definedNames.Remove();
        }
        PruneOrphanedPivotCaches();
        InvalidateCalcChain();
        return this;
    }

    private List<string> CollectInternalRelationshipTargets(string ownerPartPath)
    {
        var targets = new List<string>();
        string relsPath = TemplatePackage.BuildRelsPath(ownerPartPath);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            return targets;
        }

        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                continue;
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrWhiteSpace(target))
            {
                targets.Add(OoxmlPackageValidator.ResolveTargetPath(sourceDir, target));
            }
        }

        return targets;
    }

    private void RemoveExclusivePartGraphIfUnreferenced(string partPath)
    {
        if (IsPartReferencedInAnyRels(partPath))
        {
            return;
        }

        List<string> childTargets = CollectInternalRelationshipTargets(partPath);
        _package.XmlParts.Remove(partPath);
        _package.BinaryParts.Remove(partPath);
        _package.XmlParts.Remove(TemplatePackage.BuildRelsPath(partPath));
        _package.RemoveOverrideContentType(partPath);

        foreach (string child in childTargets)
        {
            RemoveExclusivePartGraphIfUnreferenced(child);
        }
    }

    private bool IsPartReferencedInAnyRels(string targetPartPath)
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (!kvp.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) || kvp.Value.Root is null)
                continue;
            string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(kvp.Key);
            foreach (XElement rel in kvp.Value.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                    continue;
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrWhiteSpace(target) &&
                    string.Equals(OoxmlPackageValidator.ResolveTargetPath(sourceDir, target), targetPartPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Deletes a single 1-based row and shifts cells, merged regions, hyperlinks, and formulas upward.</summary>
    public WorkbookTemplateEditor DeleteRow(string sheetName, int row1Based) =>
        DeleteRow(sheetName, row1Based, count: 1, shiftFormulas: true);

    /// <summary>Performs the set sheet tab color operation.</summary>
    public WorkbookTemplateEditor SetSheetTabColor(string sheetName, string hex)
    {
        string argb = DocumentColor.NormalizeArgbHex(hex);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? sheetPr = wsRoot.Element(S + "sheetPr");
        if (sheetPr is null)
        {
            sheetPr = new XElement(S + "sheetPr");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, sheetPr, WorksheetChildOrder);
        }

        sheetPr.Element(S + "tabColor")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(sheetPr, new XElement(S + "tabColor", new XAttribute("rgb", argb)), SheetPrChildOrder);
        return this;
    }

    /// <summary>Performs the set sheet background image operation.</summary>
    public WorkbookTemplateEditor SetSheetBackgroundImage(string sheetName, byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(imageBytes);
        if (info.Format == OoxmlImageFormat.Svg)
        {
            imageBytes = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(imageBytes, info.WidthPx, info.HeightPx);
            info = OoxmlImageHelper.Inspect(imageBytes);
        }
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
        string mediaNumStr = mediaNum.ToString(CultureInfo.InvariantCulture);
        _package.BinaryParts[$"xl/media/image{mediaNumStr}.{info.Extension}"] = imageBytes;
        _package.EnsureDefaultContentType(info.Extension, info.ContentType);
        string rid = _package.AddRelationship(sheetPart, RelImage, $"../media/image{mediaNumStr}.{info.Extension}");

        wsRoot.Element(S + "picture")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, new XElement(S + "picture", new XAttribute(R + "id", rid)), WorksheetChildOrder);
        return this;
    }

    /// <summary>
    /// Adds an image anchored at the specified 1-based cell on <paramref name="sheetName"/>,
    /// optionally applying pure-managed RGBA blending and DrawingML visual effects.
    /// </summary>
    public WorkbookTemplateEditor AddImageToSheet(
        string sheetName,
        byte[] imageBytes,
        int fromCol1Based,
        int fromRow1Based,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromCol1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromRow1Based, 1);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        OoxmlImageInfo rawInfo = OoxmlImageHelper.Inspect(imageBytes);
        int wPx = widthPx > 0 ? widthPx : rawInfo.WidthPx;
        int hPx = heightPx > 0 ? heightPx : rawInfo.HeightPx;
        DocumentImageEffectOptions? eff = effects is { HasAnyEffect: true } ? effects.ResolveEffective() : null;

        string mediaPath;
        string? svgMediaPath = null;
        bool rasterProcessed = false;

        if (rawInfo.Format == OoxmlImageFormat.Svg)
        {
            int svgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
            svgMediaPath = string.Create(CultureInfo.InvariantCulture, $"xl/media/image{svgNum}.svg");
            _package.BinaryParts[svgMediaPath] = imageBytes;
            _package.EnsureDefaultContentType("svg", "image/svg+xml");

            byte[] pngBytes = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(imageBytes, wPx, hPx);
            if (eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(pngBytes, eff))
            {
                pngBytes = DocumentImageEffectProcessor.Apply(pngBytes, eff);
                rasterProcessed = true;
            }

            int pngNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
            mediaPath = string.Create(CultureInfo.InvariantCulture, $"xl/media/image{pngNum}.png");
            _package.BinaryParts[mediaPath] = pngBytes;
            _package.EnsureDefaultContentType("png", "image/png");
        }
        else
        {
            byte[] finalBytes = imageBytes;
            rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(finalBytes, eff);
            if (rasterProcessed)
            {
                finalBytes = DocumentImageEffectProcessor.Apply(finalBytes, eff);
            }

            OoxmlImageInfo info = OoxmlImageHelper.Inspect(finalBytes);
            int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
            mediaPath = string.Create(CultureInfo.InvariantCulture, $"xl/media/image{mediaNum}.{info.Extension}");
            _package.BinaryParts[mediaPath] = finalBytes;
            _package.EnsureDefaultContentType(info.Extension, info.ContentType);
        }

        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";

        string drawingPart;
        XDocument drawingDoc;
        XElement? existingDrawingRef = wsRoot.Element(S + "drawing");
        if (existingDrawingRef is not null && (string?)existingDrawingRef.Attribute(R + "id") is { Length: > 0 } drwRid)
        {
            string? drwTarget = _package.GetOrCreateRels(sheetPart).Descendants()
                .Where(e => e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), drwRid, StringComparison.Ordinal))
                .Select(e => (string?)e.Attribute("Target"))
                .FirstOrDefault();
            drawingPart = !string.IsNullOrEmpty(drwTarget)
                ? OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", drwTarget)
                : throw new InvalidDataException($"Drawing relationship '{drwRid}' was not found.");
            drawingDoc = _package.GetRequiredXml(drawingPart);
        }
        else
        {
            int drwNum = FindNextUnusedPartNumber("xl/drawings/drawing", ".xml");
            drawingPart = string.Create(CultureInfo.InvariantCulture, $"xl/drawings/drawing{drwNum}.xml");
            drawingDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(xdr + "wsDr",
                    new XAttribute(XNamespace.Xmlns + "xdr", xdr.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "a", a.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName)));
            _package.XmlParts[drawingPart] = drawingDoc;
            _package.SetOverrideContentType(drawingPart, DrawingContentType);
            string newDrwRid = _package.AddRelationship(sheetPart, RelDrawing, TemplatePackage.BuildRelativeTarget("xl/worksheets", drawingPart));
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, new XElement(S + "drawing", new XAttribute(R + "id", newDrwRid)), WorksheetChildOrder);
        }

        uint maxId = 0;
        foreach (XElement cNvPr in drawingDoc.Descendants().Where(e => e.Name.LocalName == "cNvPr"))
        {
            if (uint.TryParse((string?)cNvPr.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) && id > maxId)
            {
                maxId = id;
            }
        }

        string imgRid = _package.AddRelationship(drawingPart, RelImage, TemplatePackage.BuildRelativeTarget("xl/drawings", mediaPath));
        string? svgRid = svgMediaPath is not null
            ? _package.AddRelationship(drawingPart, RelImage, TemplatePackage.BuildRelativeTarget("xl/drawings", svgMediaPath))
            : null;
        long cx = OoxmlUnits.PixelsToEmu(wPx);
        long cy = OoxmlUnits.PixelsToEmu(hPx);
        string idStr = (maxId + 1).ToString(CultureInfo.InvariantCulture);

        drawingDoc.Root!.Add(SpreadsheetXmlWriter.BuildOneCellAnchorElement(fromCol1Based, fromRow1Based, cx, cy, idStr, imgRid, eff, rasterProcessed, svgRid));
        return this;
    }

    /// <summary>
    /// Adds an image loaded from disk anchored at the specified 1-based cell on <paramref name="sheetName"/>,
    /// optionally applying pure-managed RGBA blending and DrawingML visual effects.
    /// </summary>
    public WorkbookTemplateEditor AddImageToSheet(
        string sheetName,
        string imagePath,
        int fromCol1Based,
        int fromRow1Based,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return AddImageToSheet(sheetName, File.ReadAllBytes(imagePath), fromCol1Based, fromRow1Based, widthPx, heightPx, effects);
    }

    /// <summary>Performs the set watermark operation.</summary>
    public WorkbookTemplateEditor SetWatermark(string sheetName, string text, Action<DocumentWatermarkOptions>? configure = null)
    {
        DocumentWatermarkOptions? wm = new WorksheetBuilder(sheetName).WithWatermark(text, configure).WatermarkOptions;
        if (wm is null || string.IsNullOrWhiteSpace(wm.Text)) return this;
        return SetHeaderFooter(sheetName, hf => hf.OddHeader = SpreadsheetVisualsXmlWriter.FormatWatermarkHeaderText(wm));
    }

    /// <summary>Performs the extract images operation.</summary>
    public IReadOnlyList<OoxmlExtractedImage> ExtractImages() => OoxmlImageExtractor.Extract(_package.ToBytes());

    /// <summary>Performs the compress images operation.</summary>
    public OoxmlImageCompressionReport CompressImages(OoxmlImageCompressionOptions? options = null) =>
        OoxmlImageCompressor.CompressPackageInPlace(_package, options);

    /// <summary>Performs the to template bytes operation.</summary>
    public byte[] ToTemplateBytes() =>
        BuildEvaluatedPackageBytes(OoxmlThemeApplierShared.XltxMainContentType);

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        byte[] bytes = ToTemplateBytes();
        OoxmlThemeApplierShared.WriteBinaryFile(path, bytes);
    }

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToTemplateBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Performs the apply theme operation.</summary>
    public WorkbookTemplateEditor ApplyTheme(OoxmlTheme theme)
    {
        WorkbookThemeApplier.ApplyToWorkbook(_package, theme);
        return this;
    }

    /// <summary>Performs the apply theme operation.</summary>
    public WorkbookTemplateEditor ApplyTheme(string presetNameOrPath) =>
        ApplyTheme(OoxmlThemeApplierShared.ResolveTheme(presetNameOrPath));

    /// <summary>Performs the extract theme operation.</summary>
    public OoxmlTheme ExtractTheme() =>
        OoxmlThemeXmlCodec.ExtractThemeFromPackage(_package.ToBytes());

    private string ResolveWorksheetPartPath(string sheetName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sheetName);
        XElement match = FindSheetElement(_package.GetRequiredXml(MainPartPath).Descendants(S + "sheet").ToList(), sheetName)
            ?? throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");
        return ResolveSheetPartPath((string?)match.Attribute(R + "id")
            ?? throw new InvalidDataException($"Worksheet '{sheetName}' is missing r:id attribute."));
    }

    private string ResolveSheetPartPath(string relId)
    {
        string? target = _package.GetRequiredXml(TemplatePackage.BuildRelsPath(MainPartPath)).Descendants()
            .Where(e => e.Name.LocalName == "Relationship")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal))?.Attribute("Target")?.Value;
        return string.IsNullOrEmpty(target)
            ? throw new InvalidDataException($"Worksheet relationship '{relId}' was not found.")
            : OoxmlPackageValidator.ResolveTargetPath("xl", target);
    }

    private static XElement? FindSheetElement(List<XElement> sheets, string name) =>
        sheets.FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), name, StringComparison.Ordinal))
        ?? sheets.FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));

    private int FindNextUnusedPartNumber(string prefix, string suffix)
    {
        int num = 1;
        while (_package.XmlParts.ContainsKey($"{prefix}{num.ToString(CultureInfo.InvariantCulture)}{suffix}") ||
               _package.BinaryParts.ContainsKey($"{prefix}{num.ToString(CultureInfo.InvariantCulture)}{suffix}"))
        {
            num++;
        }
        return num;
    }
}
