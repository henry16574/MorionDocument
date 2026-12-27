using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// High-performance structured DOM reader for SpreadsheetML (<c>.xlsx</c> / <c>.xltx</c>) workbooks.
/// Resolves shared strings, inline strings, formulas, merged ranges, booleans, errors, and Excel date serials.
/// </summary>
public static partial class WorkbookReader
{
    private const string RelTypeWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string StrictRelTypeWorksheet = "http://purl.oclc.org/ooxml/officeDocument/relationships/worksheet";

    internal sealed class ZipEntryBudget
    {
        public long TotalReadBytes;
    }

    private sealed class BoundedOpcReadStream(Stream inner, string partName, ZipEntryBudget budget) : Stream
    {
        private long _entryBytes;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            RecordRead(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer);
            RecordRead(read);
            return read;
        }

        private void RecordRead(int read)
        {
            if (read <= 0) return;
            _entryBytes += read;
            budget.TotalReadBytes += read;
            if (_entryBytes > OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes)
            {
                throw new InvalidDataException(
                    $"OPC part '{partName}' exceeds maximum uncompressed entry limit ({OoxmlXmlSecurity.DefaultMaxUncompressedEntryBytes} bytes).");
            }
            if (budget.TotalReadBytes > OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes)
            {
                throw new InvalidDataException(
                    $"OPC archive exceeds maximum cumulative uncompressed size limit ({OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes} bytes).");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    internal static Stream OpenBoundedEntryStream(ZipArchiveEntry entry, ZipEntryBudget? budget) =>
        budget is null ? entry.Open() : new BoundedOpcReadStream(entry.Open(), entry.FullName, budget);

    internal static Stream UnwrapFlatOpcStreamIfNeeded(Stream stream, bool leaveOpen, out bool ownsReturnedStream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek)
        {
            long total = 0;
            byte[] raw = OoxmlXmlSecurity.ReadBoundedBytes(stream, ref total, "workbook");
            if (!leaveOpen) stream.Dispose();
            byte[] unwrapped = FlatOpcXmlConverter.UnwrapIfFlatOpc(raw);
            ownsReturnedStream = true;
            return new MemoryStream(unwrapped, writable: false);
        }

        long pos = stream.Position;
        Span<byte> header = stackalloc byte[8192];
        int headerLen = 0;
        while (headerLen < header.Length)
        {
            int r = stream.Read(header[headerLen..]);
            if (r == 0) break;
            headerLen += r;
        }
        stream.Position = pos;

        if (FlatOpcXmlConverter.IsFlatOpcXml(header[..headerLen]))
        {
            byte[] opcBytes = FlatOpcXmlConverter.FromFlatOpcXml(stream);
            if (!leaveOpen) stream.Dispose();
            ownsReturnedStream = true;
            return new MemoryStream(opcBytes, writable: false);
        }

        ownsReturnedStream = false;
        return stream;
    }

    /// <summary>Reads an Excel workbook from a file path into a strongly typed <see cref="WorkbookReadData"/> DOM.</summary>
    public static WorkbookReadData Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return Read(fs);
    }

    /// <summary>Reads an Excel workbook from a byte array into a strongly typed <see cref="WorkbookReadData"/> DOM.</summary>
    public static WorkbookReadData Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] opcBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        using var ms = new MemoryStream(opcBytes, writable: false);
        return Read(ms);
    }

    /// <summary>Reads an Excel workbook from a stream into a strongly typed <see cref="WorkbookReadData"/> DOM.</summary>
    public static WorkbookReadData Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Stream zipSource = UnwrapFlatOpcStreamIfNeeded(stream, leaveOpen: true, out bool ownsZipSource);
        var budget = new ZipEntryBudget();

        try
        {
            using var archive = new ZipArchive(zipSource, ZipArchiveMode.Read, leaveOpen: true);
            Dictionary<string, ZipArchiveEntry> entryMap = BuildEntryMapAndCheckMacros(archive, budget);

            WorkbookReadMetadata metadata = entryMap.TryGetValue("docProps/core.xml", out ZipArchiveEntry? coreEntry)
                ? ParseCoreMetadata(coreEntry, budget)
                : WorkbookReadMetadata.Empty;
            IReadOnlyList<DocumentCustomProperty> customProps = ParseCustomProperties(entryMap, budget);
            DocumentExtendedProperties? extendedProps = ParseExtendedProperties(entryMap, budget);
            byte[]? thumbnailBytes = Core.OoxmlThumbnailCodec.ReadThumbnail(archive);

            (bool isDate1904,
                List<(string Name, string PartPath, WorksheetVisibility Visibility)> sheetDefs,
                List<(string Name, int SheetIndex, string PartPath, WorksheetVisibility Visibility)> chartSheetDefs,
                List<string> externalLinkParts,
                IReadOnlyList<SpreadsheetDefinedName> definedNames,
                ExcelWorkbookProtectionReadInfo? workbookProtection,
                ExcelCalcPropertiesReadInfo? calcProperties,
                ExcelWorkbookPropertiesReadInfo? workbookProperties,
                ExcelWorkbookViewReadInfo? workbookView,
                ExcelSmartTagReadInfo? smartTags) =
                ResolveWorkbookStructureFull(entryMap, budget);
            (string[] sharedStrings, string?[] sharedPhonetics, IReadOnlyList<ExcelRichTextRun>?[] sharedRichTexts) =
                entryMap.TryGetValue("xl/sharedStrings.xml", out ZipArchiveEntry? sstEntry)
                    ? ParseSharedStringsFull(sstEntry, budget)
                    : (Array.Empty<string>(), Array.Empty<string?>(), Array.Empty<IReadOnlyList<ExcelRichTextRun>?>());
            ExcelStyleLookup styles = entryMap.TryGetValue("xl/styles.xml", out ZipArchiveEntry? stylesEntry)
                ? ExcelStyleLookup.Parse(stylesEntry, budget)
                : ExcelStyleLookup.Empty;
            Dictionary<string, string> personDisplayNames = ParseWorkbookPersons(entryMap, budget);
            WorkbookExtendedLookupContext cacheContext = ParseWorkbookSlicerAndTimelineCaches(entryMap, budget);
            WorkbookMetadataReadLookup metadataLookup = ParseWorkbookMetadataPart(entryMap, budget);
            ExcelRichDataReadInfo? richData = ParseWorkbookRichData(entryMap, metadataLookup, budget);
            ExcelXmlMappingsReadInfo? xmlMaps = ParseWorkbookXmlMaps(entryMap, budget);
            ExcelVolatileDependenciesReadInfo? volatileDependencies = ParseWorkbookVolatileDependencies(entryMap, budget);

            var sheets = new List<WorksheetReadData>(sheetDefs.Count);
            var worksheetTableRelIds = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sheetDefs.Count; i++)
            {
                (string name, string partPath, WorksheetVisibility visibility) = sheetDefs[i];
                if (!entryMap.TryGetValue(partPath, out ZipArchiveEntry? sheetEntry))
                {
                    sheets.Add(new WorksheetReadData(
                        name, i, partPath, Array.Empty<SpreadsheetRowData>(), Array.Empty<string>(),
                        new Dictionary<(int, int), SpreadsheetCellData>(),
                        FrozenDictionary<string, SpreadsheetCellData>.Empty,
                        extras: new WorksheetReadExtras { Visibility = visibility }));
                    continue;
                }

                var tableRelIds = new List<string>();
                sheets.Add(ParseWorksheet(
                    name, i, partPath, sheetEntry, sharedStrings, styles, isDate1904,
                    tableRelIds, sharedPhonetics, budget, sharedRichTexts, visibility, entryMap,
                    personDisplayNames, cacheContext, metadataLookup));
                if (tableRelIds.Count > 0)
                {
                    worksheetTableRelIds[partPath] = tableRelIds;
                }
            }

            IReadOnlyList<SpreadsheetTableMetadata> tables = ParseWorkbookTables(entryMap, sheets, worksheetTableRelIds, budget);
            IReadOnlyList<ExcelPivotTableReadInfo> pivotTables = ParseWorkbookPivotTables(entryMap, sheets, budget);
            IReadOnlyList<ExcelChartSheetReadInfo> chartSheets = ParseChartSheets(chartSheetDefs, entryMap, budget);
            IReadOnlyList<ExcelExternalLinkReadInfo> externalLinks = ParseWorkbookExternalLinks(externalLinkParts, entryMap, isDate1904, budget);
            IReadOnlyList<ExcelConnectionReadInfo> connections = ParseWorkbookConnections(entryMap, budget);

            var workbookExtras = new WorkbookReadExtras
            {
                PivotTables = pivotTables,
                ChartSheets = chartSheets,
                ExternalLinks = externalLinks,
                Connections = connections,
                CustomProperties = customProps,
                ExtendedProperties = extendedProps,
                RichData = richData,
                XmlMaps = xmlMaps,
                VolatileDependencies = volatileDependencies,
                ThumbnailBytes = thumbnailBytes,
                CalcProperties = calcProperties,
                WorkbookProperties = workbookProperties,
                WorkbookView = workbookView,
                SmartTags = smartTags,
                NamedCellStyles = styles.NamedCellStyles,
                CustomTableStyles = styles.CustomTableStyles,
                DefaultTableStyle = styles.DefaultTableStyle,
                DefaultPivotStyle = styles.DefaultPivotStyle
            };
            return new WorkbookReadData(metadata, isDate1904, sheets, definedNames, tables, workbookProtection, workbookExtras);
        }
        finally
        {
            if (ownsZipSource) zipSource.Dispose();
        }
    }

    internal static Dictionary<string, ZipArchiveEntry> BuildEntryMapAndCheckMacros(ZipArchive archive, ZipEntryBudget? budget = null)
    {
        var entryMap = new Dictionary<string, ZipArchiveEntry>(archive.Entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.FullName)) continue;
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (!string.IsNullOrEmpty(norm) && !norm.EndsWith('/'))
            {
                entryMap[norm] = entry;
            }
        }

        XDocument? ctDoc = null;
        if (entryMap.TryGetValue("[Content_Types].xml", out ZipArchiveEntry? ctEntry))
        {
            using Stream ctStream = OpenBoundedEntryStream(ctEntry, budget);
            ctDoc = OoxmlXmlSecurity.LoadSecureXDocument(ctStream);
        }

        if (OoxmlFormatCatalog.HasMacroParts(entryMap.Keys, ctDoc))
        {
            throw new NotSupportedException("Macro-enabled OOXML workbooks are strictly prohibited.");
        }

        return entryMap;
    }

    internal static WorkbookReadMetadata ParseCoreMetadata(ZipArchiveEntry coreEntry, ZipEntryBudget? budget = null)
    {
        using Stream s = OpenBoundedEntryStream(coreEntry, budget);
        XElement? root = OoxmlXmlSecurity.LoadSecureXDocument(s).Root;
        if (root is null) return WorkbookReadMetadata.Empty;

        string? title = null, author = null, subject = null, keywords = null, description = null, category = null;
        DateTime? createdUtc = null, modifiedUtc = null;

        foreach (XElement el in root.Elements())
        {
            switch (el.Name.LocalName)
            {
                case "title": title = el.Value; break;
                case "creator": author = el.Value; break;
                case "subject": subject = el.Value; break;
                case "keywords": keywords = el.Value; break;
                case "description": description = el.Value; break;
                case "category": category = el.Value; break;
                case "created":
                    if (TryParseIsoUtc(el.Value, out DateTime c)) createdUtc = c;
                    break;
                case "modified":
                    if (TryParseIsoUtc(el.Value, out DateTime m)) modifiedUtc = m;
                    break;
            }
        }

        return new WorkbookReadMetadata(title, author, subject, keywords, description, category, createdUtc, modifiedUtc);
    }

    internal static (bool IsDate1904, List<(string Name, string PartPath)> Sheets) ResolveWorkbookSheets(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget = null)
    {
        (bool isDate1904, List<(string Name, string PartPath)> sheets, _) = ResolveWorkbookSheetsWithMetadata(entryMap, budget);
        return (isDate1904, sheets);
    }

    internal static (bool IsDate1904, List<(string Name, string PartPath)> Sheets, IReadOnlyList<SpreadsheetDefinedName> DefinedNames) ResolveWorkbookSheetsWithMetadata(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget = null)
    {
        (bool isDate1904, List<(string Name, string PartPath, WorksheetVisibility Visibility)> fullSheets, IReadOnlyList<SpreadsheetDefinedName> definedNames, _) =
            ResolveWorkbookSheetsFull(entryMap, budget);
        var simple = new List<(string Name, string PartPath)>(fullSheets.Count);
        for (int i = 0; i < fullSheets.Count; i++) simple.Add((fullSheets[i].Name, fullSheets[i].PartPath));
        return (isDate1904, simple, definedNames);
    }

    internal static (
        bool IsDate1904,
        List<(string Name, string PartPath, WorksheetVisibility Visibility)> Sheets,
        IReadOnlyList<SpreadsheetDefinedName> DefinedNames,
        ExcelWorkbookProtectionReadInfo? WorkbookProtection) ResolveWorkbookSheetsFull(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget = null)
    {
        (bool isDate1904, var sheets, _, _, var definedNames, var protection, _, _, _, _) = ResolveWorkbookStructureFull(entryMap, budget);
        return (isDate1904, sheets, definedNames, protection);
    }

    internal static (
        bool IsDate1904,
        List<(string Name, string PartPath, WorksheetVisibility Visibility)> Sheets,
        List<(string Name, int SheetIndex, string PartPath, WorksheetVisibility Visibility)> ChartSheets,
        List<string> ExternalLinkParts,
        IReadOnlyList<SpreadsheetDefinedName> DefinedNames,
        ExcelWorkbookProtectionReadInfo? WorkbookProtection,
        ExcelCalcPropertiesReadInfo? CalcProperties,
        ExcelWorkbookPropertiesReadInfo? WorkbookProperties,
        ExcelWorkbookViewReadInfo? WorkbookView,
        ExcelSmartTagReadInfo? SmartTags) ResolveWorkbookStructureFull(
        Dictionary<string, ZipArchiveEntry> entryMap,
        ZipEntryBudget? budget = null)
    {
        if (!entryMap.TryGetValue("xl/workbook.xml", out ZipArchiveEntry? wbEntry))
        {
            throw new InvalidDataException("Excel package is missing required 'xl/workbook.xml' part.");
        }

        XDocument wbDoc;
        using (Stream wbStream = OpenBoundedEntryStream(wbEntry, budget))
        {
            wbDoc = OoxmlXmlSecurity.LoadSecureXDocument(wbStream);
        }

        var worksheetRelTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        var chartsheetRelTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        var externalLinkRelTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (entryMap.TryGetValue("xl/_rels/workbook.xml.rels", out ZipArchiveEntry? relsEntry))
        {
            using Stream rs = OpenBoundedEntryStream(relsEntry, budget);
            XDocument relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(rs);
            foreach (XElement rel in relsDoc.Descendants())
            {
                if (rel.Name.LocalName != "Relationship") continue;
                string? id = (string?)rel.Attribute("Id");
                string? target = (string?)rel.Attribute("Target");
                string? type = (string?)rel.Attribute("Type");
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(target)) continue;

                string resolvedTarget = OoxmlPackageValidator.ResolveTargetPath("xl", target);
                if (type is not null && type.EndsWith("/chartsheet", StringComparison.OrdinalIgnoreCase))
                {
                    chartsheetRelTargets[id] = resolvedTarget;
                }
                else if (type is not null && type.EndsWith("/externalLink", StringComparison.OrdinalIgnoreCase))
                {
                    externalLinkRelTargets[id] = resolvedTarget;
                }
                else if (type is null or RelTypeWorksheet or StrictRelTypeWorksheet ||
                         type.EndsWith("/worksheet", StringComparison.OrdinalIgnoreCase))
                {
                    worksheetRelTargets[id] = resolvedTarget;
                }
            }
        }

        XElement? wbPr = wbDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "workbookPr");
        string? d1904 = (string?)wbPr?.Attribute("date1904");
        bool isDate1904 = string.Equals(d1904, "1", StringComparison.Ordinal) ||
                          string.Equals(d1904, "true", StringComparison.OrdinalIgnoreCase);

        var sheets = new List<(string Name, string PartPath, WorksheetVisibility Visibility)>();
        var chartSheets = new List<(string Name, int SheetIndex, string PartPath, WorksheetVisibility Visibility)>();
        int fallbackIdx = 1;
        int tabIdx = 0;
        foreach (XElement sheetEl in wbDoc.Descendants())
        {
            if (sheetEl.Name.LocalName != "sheet") continue;
            string name = (string?)sheetEl.Attribute("name") ?? $"Sheet{fallbackIdx}";
            WorksheetVisibility visibility = ParseSheetVisibility((string?)sheetEl.Attribute("state"));
            string? rId = null;
            foreach (XAttribute attr in sheetEl.Attributes())
            {
                if (attr.Name.LocalName == "id") { rId = attr.Value; break; }
            }

            if (!string.IsNullOrEmpty(rId) && chartsheetRelTargets.TryGetValue(rId, out string? csPartPath))
            {
                chartSheets.Add((name, tabIdx, csPartPath, visibility));
            }
            else
            {
                string partPath = !string.IsNullOrEmpty(rId) && worksheetRelTargets.TryGetValue(rId, out string? resolved)
                    ? resolved
                    : $"xl/worksheets/sheet{fallbackIdx}.xml";
                sheets.Add((name, partPath, visibility));
                fallbackIdx++;
            }

            tabIdx++;
        }

        var externalLinkParts = new List<string>();
        XElement? extRefsEl = wbDoc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "externalReferences");
        if (extRefsEl is not null)
        {
            foreach (XElement er in extRefsEl.Elements().Where(e => e.Name.LocalName == "externalReference"))
            {
                string? erRid = GetRelIdAttr(er);
                if (!string.IsNullOrEmpty(erRid) && externalLinkRelTargets.TryGetValue(erRid, out string? extPart))
                {
                    externalLinkParts.Add(extPart);
                }
            }
        }

        IReadOnlyList<SpreadsheetDefinedName> definedNames = ParseWorkbookDefinedNames(wbDoc);
        ExcelWorkbookProtectionReadInfo? protection = ParseWorkbookProtection(wbDoc);
        (ExcelCalcPropertiesReadInfo? calcProps,
            ExcelWorkbookPropertiesReadInfo? wbProps,
            ExcelWorkbookViewReadInfo? wbView,
            ExcelSmartTagReadInfo? smartTags) = ParseWorkbookCoreMetadataElements(wbDoc);
        return (isDate1904, sheets, chartSheets, externalLinkParts, definedNames, protection, calcProps, wbProps, wbView, smartTags);
    }

    internal static string[] ParseSharedStrings(ZipArchiveEntry sstEntry, ZipEntryBudget? budget = null) =>
        ParseSharedStringsWithPhonetics(sstEntry, budget).Strings;

    internal static (string[] Strings, string?[] Phonetics) ParseSharedStringsWithPhonetics(
        ZipArchiveEntry sstEntry,
        ZipEntryBudget? budget = null)
    {
        using Stream stream = OpenBoundedEntryStream(sstEntry, budget);
        using var reader = XmlReader.Create(stream, CreateStreamingXmlReaderSettings());

        var list = new List<string>();
        var phonetics = new List<string?>();
        var sb = new StringBuilder(64);
        var phSb = new StringBuilder(32);
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "si")
            {
                phSb.Clear();
                list.Add(ReadRichTextContainer(reader, "si", sb, phSb));
                phonetics.Add(phSb.Length > 0 ? phSb.ToString() : null);
            }
        }

        return (list.ToArray(), phonetics.ToArray());
    }

    internal static XmlReaderSettings CreateStreamingXmlReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        MaxCharactersFromEntities = 1024,
        MaxCharactersInDocument = OoxmlXmlSecurity.DefaultMaxCharactersInDocument
    };

    internal static bool TryParseCellAddress(ReadOnlySpan<char> a1Ref, out int row1Based, out int col1Based)
    {
        row1Based = 0;
        col1Based = 0;
        if (a1Ref.IsEmpty) return false;

        int i = a1Ref[0] == '$' ? 1 : 0;
        int colAcc = 0;
        int colDigits = 0;
        while (i < a1Ref.Length)
        {
            char c = a1Ref[i];
            if (c is >= 'a' and <= 'z') c = (char)(c - 32);
            if (c is < 'A' or > 'Z') break;
            colAcc = (colAcc * 26) + (c - 'A' + 1);
            colDigits++;
            i++;
        }

        if (colDigits is < 1 or > 3 || colAcc is < 1 or > A1CellAddress.MaxColumn) return false;
        if (i < a1Ref.Length && a1Ref[i] == '$') i++;
        if (i >= a1Ref.Length || a1Ref[i] == '0') return false;

        int rowAcc = 0;
        int rowDigits = 0;
        while (i < a1Ref.Length)
        {
            char c = a1Ref[i];
            if (c is < '0' or > '9') return false;
            rowAcc = (rowAcc * 10) + (c - '0');
            if (rowAcc > A1CellAddress.MaxRow) return false;
            rowDigits++;
            i++;
        }

        if (rowDigits == 0 || rowAcc < 1) return false;
        col1Based = colAcc;
        row1Based = rowAcc;
        return true;
    }

    internal static SpreadsheetCellData BuildCellData(
        int row1Based,
        int col1Based,
        string? cellType,
        int? styleIndex,
        string? rawValue,
        string? inlineText,
        string? formulaText,
        string[] sharedStrings,
        ExcelStyleLookup styles,
        bool isDate1904,
        string?[]? sharedPhonetics = null,
        string? inlinePhoneticText = null,
        string? arrayFormulaRef = null,
        IReadOnlyList<ExcelRichTextRun>?[]? sharedRichTexts = null,
        IReadOnlyList<ExcelRichTextRun>? inlineRichTextRuns = null,
        int? cellMetadataIndex = null,
        int? valueMetadataIndex = null,
        bool isDynamicArray = false,
        int? richValueIndex = null)
    {
        ExcelStyleInfo styleInfo = styleIndex.HasValue ? styles.GetStyle(styleIndex.Value) : ExcelStyleInfo.Default;
        int? numFmtId = styleIndex.HasValue ? styleInfo.NumFmtId : null;
        string? numFmtCode = styleInfo.FormatCode;
        bool isLocked = styleIndex.HasValue ? styleInfo.IsLocked : true;
        bool isFormulaHidden = styleIndex.HasValue && styleInfo.IsFormulaHidden;
        string? hAlign = styleIndex.HasValue ? styleInfo.HorizontalAlignment : null;
        ExcelCellStyleInfo? fullStyle = styleIndex.HasValue ? styleInfo.FullStyle : null;
        string? formula = NormalizeFormula(formulaText);

        switch (cellType)
        {
            case "s":
                bool validSharedIdx = int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sIdx) &&
                                      (uint)sIdx < (uint)sharedStrings.Length;
                string sharedText = validSharedIdx ? sharedStrings[sIdx] : (rawValue ?? string.Empty);
                string? sharedPh = validSharedIdx && sharedPhonetics is not null && (uint)sIdx < (uint)sharedPhonetics.Length
                    ? sharedPhonetics[sIdx]
                    : null;
                IReadOnlyList<ExcelRichTextRun>? sharedRt = validSharedIdx && sharedRichTexts is not null && (uint)sIdx < (uint)sharedRichTexts.Length
                    ? sharedRichTexts[sIdx]
                    : null;
                return new SpreadsheetCellData(
                    row1Based, col1Based, SpreadsheetReadValueType.Text, sharedText,
                    formula, styleIndex, numFmtId, numFmtCode, isDate1904: isDate1904,
                    phoneticText: sharedPh, isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                    isFormulaHidden: isFormulaHidden, style: fullStyle, richTextRuns: sharedRt,
                    cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                    isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);

            case "inlineStr":
                return new SpreadsheetCellData(
                    row1Based, col1Based, SpreadsheetReadValueType.Text, inlineText ?? string.Empty,
                    formula, styleIndex, numFmtId, numFmtCode, isDate1904: isDate1904,
                    phoneticText: inlinePhoneticText, isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                    isFormulaHidden: isFormulaHidden, style: fullStyle, richTextRuns: inlineRichTextRuns,
                    cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                    isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);

            case "str":
                return new SpreadsheetCellData(
                    row1Based, col1Based, SpreadsheetReadValueType.Text, rawValue ?? string.Empty,
                    formula, styleIndex, numFmtId, numFmtCode, isDate1904: isDate1904,
                    isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                    isFormulaHidden: isFormulaHidden, style: fullStyle,
                    cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                    isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);

            case "b":
                bool boolVal = string.Equals(rawValue, "1", StringComparison.Ordinal) ||
                               string.Equals(rawValue, "true", StringComparison.OrdinalIgnoreCase);
                return new SpreadsheetCellData(
                    row1Based, col1Based, SpreadsheetReadValueType.Boolean, boolVal ? "TRUE" : "FALSE",
                    formula, styleIndex, numFmtId, numFmtCode, boolValue: boolVal, isDate1904: isDate1904,
                    isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                    isFormulaHidden: isFormulaHidden, style: fullStyle,
                    cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                    isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);

            case "e":
                return new SpreadsheetCellData(
                    row1Based, col1Based, SpreadsheetReadValueType.Error, rawValue ?? "#VALUE!",
                    formula, styleIndex, numFmtId, numFmtCode, isDate1904: isDate1904,
                    isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                    isFormulaHidden: isFormulaHidden, style: fullStyle,
                    cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                    isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);

            case "d":
                if (!string.IsNullOrWhiteSpace(rawValue) &&
                    DateTime.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime isoDate))
                {
                    return new SpreadsheetCellData(
                        row1Based, col1Based, SpreadsheetReadValueType.Date, rawValue,
                        formula, styleIndex, numFmtId, numFmtCode,
                        numericValue: ExcelDateHelper.ToExcelSerial(isoDate, isDate1904),
                        dateValue: isoDate, isDate1904: isDate1904,
                        isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                        isFormulaHidden: isFormulaHidden, style: fullStyle,
                        cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                        isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);
                }

                return new SpreadsheetCellData(
                    row1Based, col1Based, SpreadsheetReadValueType.Text, rawValue ?? string.Empty,
                    formula, styleIndex, numFmtId, numFmtCode, isDate1904: isDate1904,
                    isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                    isFormulaHidden: isFormulaHidden, style: fullStyle,
                    cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                    isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);

            default:
                if (string.IsNullOrWhiteSpace(rawValue))
                {
                    return new SpreadsheetCellData(
                        row1Based, col1Based, SpreadsheetReadValueType.Empty, null,
                        formula, styleIndex, numFmtId, numFmtCode, isDate1904: isDate1904,
                        isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                        isFormulaHidden: isFormulaHidden, style: fullStyle,
                        cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                        isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);
                }

                if (double.TryParse(rawValue.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double num))
                {
                    if (styleInfo.IsDate && ExcelDateHelper.TryFromExcelSerial(num, isDate1904, out DateTime serialDate))
                    {
                        return new SpreadsheetCellData(
                            row1Based, col1Based, SpreadsheetReadValueType.Date, rawValue,
                            formula, styleIndex, numFmtId, numFmtCode,
                            numericValue: num, dateValue: serialDate, isDate1904: isDate1904,
                            isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                            isFormulaHidden: isFormulaHidden, style: fullStyle,
                            cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                            isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);
                    }

                    return new SpreadsheetCellData(
                        row1Based, col1Based, SpreadsheetReadValueType.Number, rawValue,
                        formula, styleIndex, numFmtId, numFmtCode,
                        numericValue: num, isDate1904: isDate1904,
                        isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                        isFormulaHidden: isFormulaHidden, style: fullStyle,
                        cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                        isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);
                }

                return new SpreadsheetCellData(
                    row1Based, col1Based, SpreadsheetReadValueType.Text, rawValue,
                    formula, styleIndex, numFmtId, numFmtCode, isDate1904: isDate1904,
                    isLocked: isLocked, horizontalAlignment: hAlign, arrayFormulaRef: arrayFormulaRef,
                    isFormulaHidden: isFormulaHidden, style: fullStyle,
                    cellMetadataIndex: cellMetadataIndex, valueMetadataIndex: valueMetadataIndex,
                    isDynamicArray: isDynamicArray, richValueIndex: richValueIndex);
        }
    }

    internal static SpreadsheetRowData BuildRowData(
        int rowNumber,
        List<SpreadsheetCellData> cells,
        FrozenDictionary<string, int>? headers = null)
    {
        if (cells.Count == 0)
        {
            return new SpreadsheetRowData(rowNumber, Array.Empty<SpreadsheetCellData>(), isDenseFromCol1: true, headers);
        }

        bool isSorted = true;
        bool isDense = cells[0].Column1Based == 1;
        for (int i = 1; i < cells.Count; i++)
        {
            int prev = cells[i - 1].Column1Based;
            int curr = cells[i].Column1Based;
            if (curr < prev) { isSorted = false; isDense = false; break; }
            if (curr != prev + 1) isDense = false;
        }

        SpreadsheetCellData[] arr = cells.ToArray();
        if (!isSorted)
        {
            Array.Sort(arr, static (a, b) => a.Column1Based.CompareTo(b.Column1Based));
            isDense = arr[0].Column1Based == 1;
            for (int i = 1; i < arr.Length && isDense; i++)
            {
                if (arr[i].Column1Based != arr[i - 1].Column1Based + 1) isDense = false;
            }
        }

        return new SpreadsheetRowData(rowNumber, arr, isDense, headers);
    }

    internal static FrozenDictionary<string, int> BuildHeaderMap(SpreadsheetRowData headerRow)
    {
        var map = new Dictionary<string, int>(headerRow.CellCount, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headerRow.Cells.Count; i++)
        {
            SpreadsheetCellData cell = headerRow.Cells[i];
            string header = cell.AsString().Trim();
            if (header.Length > 0) map.TryAdd(header, cell.Column1Based);
        }

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

}
