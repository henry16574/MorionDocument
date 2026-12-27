using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal sealed class WorksheetReadExtras
{
    public WorksheetVisibility Visibility { get; init; } = WorksheetVisibility.Visible;
    public IReadOnlySet<int>? HiddenColumns { get; init; }
    public IReadOnlyDictionary<int, int>? ColumnOutlineLevels { get; init; }
    public IReadOnlyDictionary<int, int>? RowOutlineLevels { get; init; }
    public IReadOnlyList<ExcelHyperlinkReadInfo>? Hyperlinks { get; init; }
    public IReadOnlyList<ExcelDataValidationReadInfo>? DataValidations { get; init; }
    public ExcelAutoFilterReadInfo? AutoFilter { get; init; }
    public ExcelSortStateReadInfo? SortState { get; init; }
    public ExcelSheetViewReadInfo? SheetView { get; init; }
    public ExcelPageSetupReadInfo? PageSetup { get; init; }
    public ExcelSheetProtectionReadInfo? Protection { get; init; }
    public IReadOnlyList<ExcelProtectedRangeReadInfo>? ProtectedRanges { get; init; }
    public IReadOnlyList<ExcelLegacyCommentInfo>? Comments { get; init; }
    public IReadOnlyList<ExcelThreadedCommentInfo>? ThreadedComments { get; init; }
    public IReadOnlyList<ExcelSparklineGroupReadInfo>? SparklineGroups { get; init; }
    public IReadOnlyList<ExcelSlicerReadInfo>? Slicers { get; init; }
    public IReadOnlyList<ExcelTimelineReadInfo>? Timelines { get; init; }
    public IReadOnlyList<SpreadsheetDrawingReadItem>? Drawings { get; init; }
    public IReadOnlyList<Charts.OoxmlChartReadData>? Charts { get; init; }
    public IReadOnlyList<Charts.ExtendedChartReadData>? ExtendedCharts { get; init; }
    public IReadOnlyList<ExcelQueryTableReadInfo>? QueryTables { get; init; }
    public string? TabColorHex { get; init; }
    public bool? OutlineSummaryBelow { get; init; }
    public bool? OutlineSummaryRight { get; init; }
    public bool FitToPage { get; init; }
    public ExcelSheetFormatPropertiesReadInfo? SheetFormatProperties { get; init; }
    public ExcelSheetCalcPropertiesReadInfo? SheetCalcProperties { get; init; }
    public IReadOnlyList<ExcelIgnoredErrorReadInfo>? IgnoredErrors { get; init; }
    public ExcelScenariosReadInfo? Scenarios { get; init; }
    public IReadOnlyList<ExcelCustomSheetViewReadInfo>? CustomSheetViews { get; init; }
    public ExcelDataConsolidateReadInfo? DataConsolidate { get; init; }
    public ExcelPhoneticPropertiesReadInfo? PhoneticProperties { get; init; }
    public IReadOnlyList<string>? CellWatches { get; init; }
    public IReadOnlyList<ExcelOleObjectReadInfo>? OleObjects { get; init; }
    public IReadOnlyList<ExcelSingleCellTableEntryReadInfo>? SingleCellTables { get; init; }
    public ExcelWorksheetSortMapReadInfo? SortMap { get; init; }
    public IReadOnlyList<ExcelNamedSheetViewReadInfo>? NamedSheetViews { get; init; }
    public byte[]? PrinterSettingsBytes { get; init; }
    public IReadOnlyList<ExcelSmartArtReadInfo>? SmartArtDiagrams { get; init; }
    public IReadOnlyList<Charts.ChartUserShapeModel>? ChartUserShapes { get; init; }
    public byte[]? BackgroundImageBytes { get; init; }
    public IReadOnlyList<string>? DynamicArrayCells { get; init; }
    public IReadOnlyDictionary<string, int>? RichValueCells { get; init; }
}

public static partial class WorkbookReader
{
    internal static (string[] Strings, string?[] Phonetics, IReadOnlyList<ExcelRichTextRun>?[] RichTexts) ParseSharedStringsFull(
        ZipArchiveEntry sstEntry,
        ZipEntryBudget? budget = null)
    {
        using Stream stream = OpenBoundedEntryStream(sstEntry, budget);
        using var reader = XmlReader.Create(stream, CreateStreamingXmlReaderSettings());

        var list = new List<string>();
        var phonetics = new List<string?>();
        var richTexts = new List<IReadOnlyList<ExcelRichTextRun>?>();
        var sb = new StringBuilder(64);
        var phSb = new StringBuilder(32);

        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "si")
            {
                phSb.Clear();
                StringBuilder? phRef = phSb;
                string plain = ReadRichTextContainerWithRuns(reader, "si", sb, ref phRef, out List<ExcelRichTextRun>? runs);
                list.Add(plain);
                phonetics.Add(phSb.Length > 0 ? phSb.ToString() : null);
                richTexts.Add(runs);
            }
        }

        return (list.ToArray(), phonetics.ToArray(), richTexts.ToArray());
    }

    internal static string ReadRichTextContainerWithRuns(
        XmlReader reader,
        string containerName,
        StringBuilder sb,
        ref StringBuilder? phoneticSb,
        out List<ExcelRichTextRun>? runs)
    {
        runs = null;
        if (reader.IsEmptyElement) return string.Empty;

        string? singleText = null;
        bool useBuilder = false;
        int depth = reader.Depth;
        bool moved = reader.Read();
        while (moved)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth && reader.LocalName == containerName)
            {
                break;
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.LocalName == "rPh")
                {
                    if (!reader.IsEmptyElement)
                    {
                        phoneticSb ??= new StringBuilder(32);
                        int rphDepth = reader.Depth;
                        bool phMoved = reader.Read();
                        while (phMoved)
                        {
                            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rphDepth && reader.LocalName == "rPh")
                                break;
                            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t")
                            {
                                phoneticSb.Append(reader.ReadElementContentAsString());
                                phMoved = !reader.EOF;
                                continue;
                            }
                            phMoved = reader.Read();
                        }
                    }

                    moved = reader.Read();
                    continue;
                }

                if (reader.LocalName == "r")
                {
                    ExcelRichTextRun run = ReadRichTextRunElement(reader);
                    (runs ??= new List<ExcelRichTextRun>(4)).Add(run);
                    AppendPiece(ref singleText, ref useBuilder, sb, run.Text);
                    moved = !reader.EOF;
                    continue;
                }

                if (reader.LocalName == "t")
                {
                    AppendPiece(ref singleText, ref useBuilder, sb, reader.ReadElementContentAsString());
                    moved = !reader.EOF;
                    continue;
                }
            }

            moved = reader.Read();
        }

        return useBuilder ? sb.ToString() : (singleText ?? string.Empty);

        static void AppendPiece(ref string? first, ref bool usingSb, StringBuilder builder, string piece)
        {
            if (piece.Length == 0) return;
            if (usingSb)
            {
                builder.Append(piece);
            }
            else if (first is null)
            {
                first = piece;
            }
            else
            {
                builder.Clear();
                builder.Append(first).Append(piece);
                usingSb = true;
            }
        }
    }

    private static ExcelRichTextRun ReadRichTextRunElement(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            reader.Read();
            return new ExcelRichTextRun(string.Empty);
        }

        string? fontName = null;
        double? fontSizePt = null;
        bool bold = false;
        bool italic = false;
        bool strike = false;
        string? underline = null;
        string? colorHex = null;
        string? vertAlign = null;
        string text = string.Empty;

        int rDepth = reader.Depth;
        bool moved = reader.Read();
        while (moved)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rDepth && reader.LocalName == "r")
            {
                reader.Read();
                break;
            }

            if (reader.NodeType == XmlNodeType.Element)
            {
                switch (reader.LocalName)
                {
                    case "t":
                        text = reader.ReadElementContentAsString();
                        moved = !reader.EOF;
                        continue;
                    case "rFont":
                    case "name":
                        fontName = reader.GetAttribute("val");
                        break;
                    case "sz":
                        if (double.TryParse(reader.GetAttribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz))
                            fontSizePt = sz;
                        break;
                    case "b":
                        bold = ParseXmlFlagAttribute(reader.GetAttribute("val"));
                        break;
                    case "i":
                        italic = ParseXmlFlagAttribute(reader.GetAttribute("val"));
                        break;
                    case "strike":
                        strike = ParseXmlFlagAttribute(reader.GetAttribute("val"));
                        break;
                    case "u":
                        string? uVal = reader.GetAttribute("val");
                        underline = string.IsNullOrWhiteSpace(uVal) ? "single" : (string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase) ? null : uVal);
                        break;
                    case "color":
                        colorHex = ExcelStyleLookup.NormalizeOptionalRgbHex(reader.GetAttribute("rgb"));
                        break;
                    case "vertAlign":
                        vertAlign = reader.GetAttribute("val");
                        break;
                }
            }

            moved = reader.Read();
        }

        return new ExcelRichTextRun(text, fontName, fontSizePt, bold, italic, strike, underline, colorHex, vertAlign);
    }

    internal static WorksheetVisibility ParseSheetVisibility(string? stateAttr) => stateAttr switch
    {
        "hidden" => WorksheetVisibility.Hidden,
        "veryHidden" => WorksheetVisibility.VeryHidden,
        _ => WorksheetVisibility.Visible
    };

    internal static ExcelWorkbookProtectionReadInfo? ParseWorkbookProtection(XDocument wbDoc)
    {
        XElement? el = wbDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "workbookProtection");
        if (el is null) return null;

        return new ExcelWorkbookProtectionReadInfo(
            LockStructure: IsXmlTrue((string?)el.Attribute("lockStructure")),
            LockWindows: IsXmlTrue((string?)el.Attribute("lockWindows")),
            LockRevision: IsXmlTrue((string?)el.Attribute("lockRevision")),
            AlgorithmName: (string?)el.Attribute("workbookAlgorithmName"),
            HashValue: (string?)el.Attribute("workbookHashValue"),
            SaltValue: (string?)el.Attribute("workbookSaltValue"),
            SpinCount: TryParseInt((string?)el.Attribute("workbookSpinCount")));
    }

    internal static Dictionary<string, string> ParseWorkbookPersons(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, ZipArchiveEntry> kvp in entryMap)
        {
            if (!kvp.Key.StartsWith("xl/persons/", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using Stream s = OpenBoundedEntryStream(kvp.Value, budget);
            XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
            foreach (XElement person in doc.Descendants().Where(e => e.Name.LocalName == "person"))
            {
                string? id = (string?)person.Attribute("id");
                string? display = (string?)person.Attribute("displayName");
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(display))
                {
                    map[id.Trim()] = display;
                }
            }
        }

        return map;
    }

    internal static (
        IReadOnlyList<ExcelHyperlinkReadInfo> Hyperlinks,
        IReadOnlyList<ExcelLegacyCommentInfo> Comments,
        IReadOnlyList<ExcelThreadedCommentInfo> ThreadedComments)
        ResolveWorksheetRelationshipExtras(
            string sheetPartPath,
            Dictionary<string, ZipArchiveEntry> entryMap,
            List<(string CellRef, string? RelId, string? Location, string? Tooltip, string? Display)> rawHyperlinks,
            Dictionary<string, string> personDisplayNames,
            ZipEntryBudget? budget)
    {
        string relsPath = BuildPartRelsPath(sheetPartPath);
        string sheetDir = GetPartDirectory(sheetPartPath);
        var relById = new Dictionary<string, (string Type, string Target, bool IsExternal)>(StringComparer.Ordinal);

        if (entryMap.TryGetValue(relsPath, out ZipArchiveEntry? relsEntry))
        {
            using Stream rs = OpenBoundedEntryStream(relsEntry, budget);
            XDocument relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(rs);
            foreach (XElement rel in relsDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? id = (string?)rel.Attribute("Id");
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                bool isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                {
                    relById[id] = (type ?? string.Empty, target, isExternal);
                }
            }
        }

        var hyperlinks = new List<ExcelHyperlinkReadInfo>(rawHyperlinks.Count);
        for (int i = 0; i < rawHyperlinks.Count; i++)
        {
            var raw = rawHyperlinks[i];
            string? url = null;
            if (!string.IsNullOrEmpty(raw.RelId) && relById.TryGetValue(raw.RelId, out var relInfo))
            {
                url = relInfo.Target;
            }
            hyperlinks.Add(new ExcelHyperlinkReadInfo(raw.CellRef, url, raw.Location, raw.Tooltip, raw.Display));
        }

        List<ExcelLegacyCommentInfo>? legacyComments = null;
        List<ExcelThreadedCommentInfo>? threadedComments = null;

        foreach ((string type, string target, bool isExternal) in relById.Values)
        {
            if (isExternal) continue;
            string resolvedPart = OoxmlPackageValidator.ResolveTargetPath(sheetDir, target);
            if (!entryMap.TryGetValue(resolvedPart, out ZipArchiveEntry? partEntry)) continue;

            if (type.EndsWith("/comments", StringComparison.OrdinalIgnoreCase))
            {
                legacyComments ??= new List<ExcelLegacyCommentInfo>();
                ParseLegacyCommentsPart(partEntry, legacyComments, budget);
            }
            else if (type.EndsWith("/threadedComment", StringComparison.OrdinalIgnoreCase))
            {
                threadedComments ??= new List<ExcelThreadedCommentInfo>();
                ParseThreadedCommentsPart(partEntry, personDisplayNames, threadedComments, budget);
            }
        }

        return (
            hyperlinks,
            legacyComments is not null ? legacyComments : Array.Empty<ExcelLegacyCommentInfo>(),
            threadedComments is not null ? threadedComments : Array.Empty<ExcelThreadedCommentInfo>());
    }

    private static void ParseLegacyCommentsPart(
        ZipArchiveEntry entry,
        List<ExcelLegacyCommentInfo> target,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        XElement? root = doc.Root;
        if (root is null) return;

        var authors = new List<string>();
        XElement? authorsEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "authors");
        if (authorsEl is not null)
        {
            foreach (XElement a in authorsEl.Elements().Where(e => e.Name.LocalName == "author"))
            {
                authors.Add(a.Value);
            }
        }

        XElement? commentList = root.Elements().FirstOrDefault(e => e.Name.LocalName == "commentList");
        if (commentList is null) return;

        foreach (XElement cm in commentList.Elements().Where(e => e.Name.LocalName == "comment"))
        {
            string cellRef = ((string?)cm.Attribute("ref") ?? string.Empty).Trim();
            int authorId = TryParseInt((string?)cm.Attribute("authorId")) ?? 0;
            string author = (uint)authorId < (uint)authors.Count ? authors[authorId] : string.Empty;

            XElement? textEl = cm.Elements().FirstOrDefault(e => e.Name.LocalName == "text");
            if (textEl is null)
            {
                target.Add(new ExcelLegacyCommentInfo(cellRef, author, string.Empty));
                continue;
            }

            List<XElement> runEls = textEl.Elements().Where(e => e.Name.LocalName == "r").ToList();
            if (runEls.Count > 0)
            {
                var runs = new List<ExcelRichTextRun>(runEls.Count);
                var plainSb = new StringBuilder();
                foreach (XElement rEl in runEls)
                {
                    ExcelRichTextRun run = ParseRichTextRunFromXElement(rEl);
                    runs.Add(run);
                    plainSb.Append(run.Text);
                }
                target.Add(new ExcelLegacyCommentInfo(cellRef, author, plainSb.ToString(), runs));
            }
            else
            {
                string plain = string.Concat(textEl.Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value));
                target.Add(new ExcelLegacyCommentInfo(cellRef, author, plain));
            }
        }
    }

    private static ExcelRichTextRun ParseRichTextRunFromXElement(XElement rEl)
    {
        XElement? rPr = rEl.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr");
        string? fontName = null;
        double? fontSize = null;
        bool bold = false, italic = false, strike = false;
        string? underline = null, colorHex = null, vertAlign = null;

        if (rPr is not null)
        {
            foreach (XElement child in rPr.Elements())
            {
                switch (child.Name.LocalName)
                {
                    case "rFont":
                    case "name":
                        fontName = (string?)child.Attribute("val");
                        break;
                    case "sz":
                        if (double.TryParse((string?)child.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz))
                            fontSize = sz;
                        break;
                    case "b": bold = ParseXmlFlagAttribute((string?)child.Attribute("val")); break;
                    case "i": italic = ParseXmlFlagAttribute((string?)child.Attribute("val")); break;
                    case "strike": strike = ParseXmlFlagAttribute((string?)child.Attribute("val")); break;
                    case "u":
                        string? uv = (string?)child.Attribute("val");
                        underline = string.IsNullOrWhiteSpace(uv) ? "single" : (string.Equals(uv, "none", StringComparison.OrdinalIgnoreCase) ? null : uv);
                        break;
                    case "color": colorHex = ExcelStyleLookup.NormalizeOptionalRgbHex((string?)child.Attribute("rgb")); break;
                    case "vertAlign": vertAlign = (string?)child.Attribute("val"); break;
                }
            }
        }

        string text = rEl.Elements().FirstOrDefault(e => e.Name.LocalName == "t")?.Value ?? string.Empty;
        return new ExcelRichTextRun(text, fontName, fontSize, bold, italic, strike, underline, colorHex, vertAlign);
    }

    private static void ParseThreadedCommentsPart(
        ZipArchiveEntry entry,
        Dictionary<string, string> personDisplayNames,
        List<ExcelThreadedCommentInfo> target,
        ZipEntryBudget? budget)
    {
        using Stream s = OpenBoundedEntryStream(entry, budget);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        foreach (XElement tc in doc.Descendants().Where(e => e.Name.LocalName == "threadedComment"))
        {
            string id = ((string?)tc.Attribute("id") ?? string.Empty).Trim();
            string cellRef = ((string?)tc.Attribute("ref") ?? string.Empty).Trim();
            string personId = ((string?)tc.Attribute("personId") ?? string.Empty).Trim();
            string? parentId = (string?)tc.Attribute("parentId");
            bool isDone = IsXmlTrue((string?)tc.Attribute("done"));
            DateTime? ts = TryParseIsoUtc((string?)tc.Attribute("dT"), out DateTime parsedDt) ? parsedDt : null;
            string authorDisplay = personDisplayNames.TryGetValue(personId, out string? name) ? name : string.Empty;
            string text = tc.Elements().FirstOrDefault(e => e.Name.LocalName == "text")?.Value ?? string.Empty;

            target.Add(new ExcelThreadedCommentInfo(id, cellRef, personId, authorDisplay, text, ts, parentId, isDone));
        }
    }

    internal static ExcelSheetViewReadInfo ParseSheetViewElement(XElement sheetView)
    {
        bool showGridLines = !string.Equals((string?)sheetView.Attribute("showGridLines"), "0", StringComparison.Ordinal) &&
                             !string.Equals((string?)sheetView.Attribute("showGridLines"), "false", StringComparison.OrdinalIgnoreCase);
        bool rtl = IsXmlTrue((string?)sheetView.Attribute("rightToLeft"));
        int? zoom = TryParseInt((string?)sheetView.Attribute("zoomScale"));
        bool tabSelected = IsXmlTrue((string?)sheetView.Attribute("tabSelected"));

        XElement? pane = sheetView.Elements().FirstOrDefault(e => e.Name.LocalName == "pane");
        string? paneState = (string?)pane?.Attribute("state");
        double? xSplit = TryParseDouble((string?)pane?.Attribute("xSplit"));
        double? ySplit = TryParseDouble((string?)pane?.Attribute("ySplit"));
        string? topLeft = (string?)pane?.Attribute("topLeftCell");
        string? activePane = (string?)pane?.Attribute("activePane");

        return new ExcelSheetViewReadInfo(showGridLines, rtl, zoom, paneState, xSplit, ySplit, topLeft, activePane, tabSelected);
    }

    internal static ExcelAutoFilterReadInfo ParseAutoFilterElement(XElement afEl)
    {
        string afRef = ((string?)afEl.Attribute("ref") ?? string.Empty).Trim();
        var cols = new List<ExcelFilterColumnReadInfo>();

        foreach (XElement fc in afEl.Elements().Where(e => e.Name.LocalName == "filterColumn"))
        {
            int colId = TryParseInt((string?)fc.Attribute("colId")) ?? 0;
            bool hiddenBtn = IsXmlTrue((string?)fc.Attribute("hiddenButton"));
            bool showBtn = !string.Equals((string?)fc.Attribute("showButton"), "0", StringComparison.Ordinal);

            var values = new List<string>();
            bool includeBlanks = false;
            if (fc.Elements().FirstOrDefault(e => e.Name.LocalName == "filters") is { } filtersEl)
            {
                includeBlanks = IsXmlTrue((string?)filtersEl.Attribute("blank"));
                foreach (XElement f in filtersEl.Elements().Where(e => e.Name.LocalName == "filter"))
                {
                    if ((string?)f.Attribute("val") is { } v) values.Add(v);
                }
            }

            bool customAnd = false;
            var customCriteria = new List<ExcelCustomFilterCriterion>();
            if (fc.Elements().FirstOrDefault(e => e.Name.LocalName == "customFilters") is { } cfEl)
            {
                customAnd = IsXmlTrue((string?)cfEl.Attribute("and"));
                foreach (XElement c in cfEl.Elements().Where(e => e.Name.LocalName == "customFilter"))
                {
                    customCriteria.Add(new ExcelCustomFilterCriterion((string?)c.Attribute("operator"), (string?)c.Attribute("val")));
                }
            }

            string? dynType = null;
            double? dynVal = null;
            if (fc.Elements().FirstOrDefault(e => e.Name.LocalName == "dynamicFilter") is { } dynEl)
            {
                dynType = (string?)dynEl.Attribute("type");
                dynVal = TryParseDouble((string?)dynEl.Attribute("val"));
            }

            bool? top10Top = null, top10Percent = null;
            double? top10Val = null;
            if (fc.Elements().FirstOrDefault(e => e.Name.LocalName == "top10") is { } t10)
            {
                top10Top = !string.Equals((string?)t10.Attribute("top"), "0", StringComparison.Ordinal);
                top10Percent = IsXmlTrue((string?)t10.Attribute("percent"));
                top10Val = TryParseDouble((string?)t10.Attribute("val"));
            }

            cols.Add(new ExcelFilterColumnReadInfo(
                colId, hiddenBtn, showBtn, values, includeBlanks,
                customAnd, customCriteria, dynType, dynVal,
                top10Top, top10Percent, top10Val));
        }

        ExcelSortStateReadInfo? sortState = afEl.Elements().FirstOrDefault(e => e.Name.LocalName == "sortState") is { } ss
            ? ParseSortStateElement(ss)
            : null;

        return new ExcelAutoFilterReadInfo(afRef, cols, sortState);
    }

    internal static ExcelSortStateReadInfo ParseSortStateElement(XElement ssEl)
    {
        string ssRef = ((string?)ssEl.Attribute("ref") ?? string.Empty).Trim();
        bool caseSensitive = IsXmlTrue((string?)ssEl.Attribute("caseSensitive"));
        bool columnSort = IsXmlTrue((string?)ssEl.Attribute("columnSort"));
        var conditions = new List<ExcelSortConditionReadInfo>();
        foreach (XElement sc in ssEl.Elements().Where(e => e.Name.LocalName == "sortCondition"))
        {
            conditions.Add(new ExcelSortConditionReadInfo(
                ((string?)sc.Attribute("ref") ?? string.Empty).Trim(),
                IsXmlTrue((string?)sc.Attribute("descending")),
                (string?)sc.Attribute("sortBy"),
                (string?)sc.Attribute("customList")));
        }

        return new ExcelSortStateReadInfo(ssRef, caseSensitive, columnSort, conditions);
    }

    internal static ExcelDataValidationReadInfo ParseDataValidationElement(XElement dvEl, bool isX14)
    {
        string sqref = isX14
            ? (dvEl.Elements().FirstOrDefault(e => e.Name.LocalName == "sqref")?.Value.Trim() ?? string.Empty)
            : ((string?)dvEl.Attribute("sqref") ?? string.Empty).Trim();

        string? f1 = isX14
            ? dvEl.Elements().FirstOrDefault(e => e.Name.LocalName == "formula1")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "f")?.Value
            : dvEl.Elements().FirstOrDefault(e => e.Name.LocalName == "formula1")?.Value;
        string? f2 = isX14
            ? dvEl.Elements().FirstOrDefault(e => e.Name.LocalName == "formula2")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "f")?.Value
            : dvEl.Elements().FirstOrDefault(e => e.Name.LocalName == "formula2")?.Value;

        return new ExcelDataValidationReadInfo(
            Sqref: sqref,
            Type: (string?)dvEl.Attribute("type") ?? "none",
            Operator: (string?)dvEl.Attribute("operator"),
            Formula1: f1,
            Formula2: f2,
            AllowBlank: IsXmlTrue((string?)dvEl.Attribute("allowBlank")),
            HideDropDown: IsXmlTrue((string?)dvEl.Attribute("showDropDown")),
            PromptTitle: (string?)dvEl.Attribute("promptTitle"),
            PromptMessage: (string?)dvEl.Attribute("prompt"),
            ErrorTitle: (string?)dvEl.Attribute("errorTitle"),
            ErrorMessage: (string?)dvEl.Attribute("error"),
            ErrorStyle: (string?)dvEl.Attribute("errorStyle"),
            IsExtendedX14: isX14);
    }

    internal static ExcelSheetProtectionReadInfo ParseSheetProtectionElement(XElement el)
    {
        return new ExcelSheetProtectionReadInfo(
            IsProtected: IsXmlTrue((string?)el.Attribute("sheet")),
            ProtectObjects: IsXmlTrue((string?)el.Attribute("objects")),
            ProtectScenarios: IsXmlTrue((string?)el.Attribute("scenarios")),
            AllowFormatCells: IsXmlExplicitFalse((string?)el.Attribute("formatCells")),
            AllowFormatColumns: IsXmlExplicitFalse((string?)el.Attribute("formatColumns")),
            AllowFormatRows: IsXmlExplicitFalse((string?)el.Attribute("formatRows")),
            AllowInsertColumns: IsXmlExplicitFalse((string?)el.Attribute("insertColumns")),
            AllowInsertRows: IsXmlExplicitFalse((string?)el.Attribute("insertRows")),
            AllowInsertHyperlinks: IsXmlExplicitFalse((string?)el.Attribute("insertHyperlinks")),
            AllowDeleteColumns: IsXmlExplicitFalse((string?)el.Attribute("deleteColumns")),
            AllowDeleteRows: IsXmlExplicitFalse((string?)el.Attribute("deleteRows")),
            AllowSelectLockedCells: !IsXmlTrue((string?)el.Attribute("selectLockedCells")),
            AllowSelectUnlockedCells: !IsXmlTrue((string?)el.Attribute("selectUnlockedCells")),
            AllowSort: IsXmlExplicitFalse((string?)el.Attribute("sort")),
            AllowAutoFilter: IsXmlExplicitFalse((string?)el.Attribute("autoFilter")),
            AllowPivotTables: IsXmlExplicitFalse((string?)el.Attribute("pivotTables")),
            AlgorithmName: (string?)el.Attribute("algorithmName"),
            HashValue: (string?)el.Attribute("hashValue"),
            SaltValue: (string?)el.Attribute("saltValue"),
            SpinCount: TryParseInt((string?)el.Attribute("spinCount")),
            LegacyPasswordHash: (string?)el.Attribute("password"));
    }

    internal static ExcelProtectedRangeReadInfo ParseProtectedRangeElement(XElement el) =>
        new(
            Name: (string?)el.Attribute("name") ?? string.Empty,
            Sqref: (string?)el.Attribute("sqref") ?? string.Empty,
            AlgorithmName: (string?)el.Attribute("algorithmName"),
            HashValue: (string?)el.Attribute("hashValue"),
            SaltValue: (string?)el.Attribute("saltValue"),
            SpinCount: TryParseInt((string?)el.Attribute("spinCount")));

    private static bool ParseXmlFlagAttribute(string? val) =>
        val is null || (!string.Equals(val, "0", StringComparison.Ordinal) && !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase));

    private static bool IsXmlTrue(string? raw) =>
        string.Equals(raw, "1", StringComparison.Ordinal) ||
        string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);

    private static bool IsXmlExplicitFalse(string? raw) =>
        string.Equals(raw, "0", StringComparison.Ordinal) ||
        string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);

    private static int? TryParseInt(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    private static double? TryParseDouble(string? raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
}
