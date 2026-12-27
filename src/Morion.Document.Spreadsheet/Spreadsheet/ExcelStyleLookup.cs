using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal readonly record struct ExcelStyleInfo(
    int NumFmtId,
    string? FormatCode,
    bool IsDate,
    bool IsLocked = true,
    string? HorizontalAlignment = null,
    bool IsFormulaHidden = false,
    ExcelCellStyleInfo? FullStyle = null)
{
    public static ExcelStyleInfo Default => new(0, null, false, IsLocked: true, null, IsFormulaHidden: false, FullStyle: null);
}

internal readonly record struct ExcelDxfStyleInfo(string? FillColorHex, string? FontColorHex);

internal sealed class ExcelStyleLookup
{
    private static readonly FrozenSet<int> BuiltInDateNumFmtIds = FrozenSet.ToFrozenSet(
    [
        14, 15, 16, 17, 18, 19, 20, 21, 22,
        27, 28, 29, 30, 31, 32, 33, 34, 35, 36,
        45, 46, 47,
        50, 51, 52, 53, 54, 55, 56, 57, 58
    ]);

    private static readonly SearchValues<char> DateFormatChars = SearchValues.Create("yYmMdDhHsS");

    public static ExcelStyleLookup Empty { get; } = new(
        Array.Empty<ExcelStyleInfo>(),
        Array.Empty<ExcelDxfStyleInfo>(),
        Array.Empty<ExcelNamedCellStyleReadInfo>(),
        Array.Empty<ExcelCustomTableStyleReadInfo>(),
        null,
        null);

    private readonly ExcelStyleInfo[] _cellXfs;
    private readonly ExcelDxfStyleInfo[] _dxfs;

    private ExcelStyleLookup(
        ExcelStyleInfo[] cellXfs,
        ExcelDxfStyleInfo[] dxfs,
        IReadOnlyList<ExcelNamedCellStyleReadInfo> namedCellStyles,
        IReadOnlyList<ExcelCustomTableStyleReadInfo> customTableStyles,
        string? defaultTableStyle,
        string? defaultPivotStyle)
    {
        _cellXfs = cellXfs;
        _dxfs = dxfs;
        NamedCellStyles = namedCellStyles;
        CustomTableStyles = customTableStyles;
        DefaultTableStyle = defaultTableStyle;
        DefaultPivotStyle = defaultPivotStyle;
    }

    public IReadOnlyList<ExcelNamedCellStyleReadInfo> NamedCellStyles { get; }
    public IReadOnlyList<ExcelCustomTableStyleReadInfo> CustomTableStyles { get; }
    public string? DefaultTableStyle { get; }
    public string? DefaultPivotStyle { get; }

    public ExcelStyleInfo GetStyle(int styleIndex) =>
        (uint)styleIndex < (uint)_cellXfs.Length ? _cellXfs[styleIndex] : ExcelStyleInfo.Default;

    public ExcelDxfStyleInfo GetDxf(int dxfIndex) =>
        (uint)dxfIndex < (uint)_dxfs.Length ? _dxfs[dxfIndex] : default;

    public static ExcelStyleLookup Parse(ZipArchiveEntry stylesEntry, WorkbookReader.ZipEntryBudget? budget = null)
    {
        using Stream s = WorkbookReader.OpenBoundedEntryStream(stylesEntry, budget);
        XElement? root = OoxmlXmlSecurity.LoadSecureXDocument(s).Root;
        if (root is null) return Empty;

        var customFormats = new Dictionary<int, string>();
        XElement? numFmts = root.Elements().FirstOrDefault(e => e.Name.LocalName == "numFmts");
        if (numFmts is not null)
        {
            foreach (XElement nf in numFmts.Elements())
            {
                if (nf.Name.LocalName == "numFmt" &&
                    int.TryParse((string?)nf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) &&
                    (string?)nf.Attribute("formatCode") is { } code)
                {
                    customFormats[id] = code;
                }
            }
        }

        List<ExcelFontStyleInfo> fonts = ParseFonts(root.Elements().FirstOrDefault(e => e.Name.LocalName == "fonts"));
        List<ExcelFillStyleInfo> fills = ParseFills(root.Elements().FirstOrDefault(e => e.Name.LocalName == "fills"));
        List<ExcelBorderStyleInfo> borders = ParseBorders(root.Elements().FirstOrDefault(e => e.Name.LocalName == "borders"));

        var xfList = new List<ExcelStyleInfo>();
        XElement? cellXfs = root.Elements().FirstOrDefault(e => e.Name.LocalName == "cellXfs");
        if (cellXfs is not null)
        {
            int xfIndex = 0;
            foreach (XElement xf in cellXfs.Elements())
            {
                if (xf.Name.LocalName != "xf") continue;
                int numFmtId = ParseIntAttr(xf, "numFmtId", 0);
                int fontId = ParseIntAttr(xf, "fontId", -1);
                int fillId = ParseIntAttr(xf, "fillId", -1);
                int borderId = ParseIntAttr(xf, "borderId", -1);

                customFormats.TryGetValue(numFmtId, out string? code);
                bool isDate = code is not null ? IsDateFormatCode(code) : BuiltInDateNumFmtIds.Contains(numFmtId);

                XElement? protectionEl = xf.Elements().FirstOrDefault(e => e.Name.LocalName == "protection");
                bool isLocked = true;
                bool isFormulaHidden = false;
                if (protectionEl is not null)
                {
                    string? lockedAttr = (string?)protectionEl.Attribute("locked");
                    if (string.Equals(lockedAttr, "0", StringComparison.Ordinal) ||
                        string.Equals(lockedAttr, "false", StringComparison.OrdinalIgnoreCase))
                    {
                        isLocked = false;
                    }

                    isFormulaHidden = IsXmlBoolTrue((string?)protectionEl.Attribute("hidden"));
                }

                ExcelAlignmentStyleInfo? alignInfo = ParseAlignment(xf.Elements().FirstOrDefault(e => e.Name.LocalName == "alignment"));
                ExcelFontStyleInfo? fontInfo = (uint)fontId < (uint)fonts.Count ? fonts[fontId] : null;
                ExcelFillStyleInfo? fillInfo = (uint)fillId < (uint)fills.Count ? fills[fillId] : null;
                ExcelBorderStyleInfo? borderInfo = (uint)borderId < (uint)borders.Count ? borders[borderId] : null;

                var fullStyle = new ExcelCellStyleInfo(
                    xfIndex,
                    numFmtId,
                    code,
                    isDate,
                    isLocked,
                    isFormulaHidden,
                    fontInfo,
                    fillInfo,
                    borderInfo,
                    alignInfo);

                xfList.Add(new ExcelStyleInfo(
                    numFmtId,
                    code,
                    isDate,
                    isLocked,
                    alignInfo?.Horizontal,
                    isFormulaHidden,
                    fullStyle));
                xfIndex++;
            }
        }

        var dxfList = new List<ExcelDxfStyleInfo>();
        XElement? dxfsEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "dxfs");
        if (dxfsEl is not null)
        {
            foreach (XElement dxf in dxfsEl.Elements())
            {
                if (dxf.Name.LocalName != "dxf") continue;
                XElement? fontColorEl = dxf.Elements().FirstOrDefault(e => e.Name.LocalName == "font")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "color");
                string? fontHex = NormalizeOptionalRgbHex((string?)fontColorEl?.Attribute("rgb"));

                XElement? patternFill = dxf.Elements().FirstOrDefault(e => e.Name.LocalName == "fill")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "patternFill");
                string? fillHex = NormalizeOptionalRgbHex(
                    (string?)patternFill?.Elements().FirstOrDefault(e => e.Name.LocalName == "fgColor")?.Attribute("rgb"))
                    ?? NormalizeOptionalRgbHex(
                        (string?)patternFill?.Elements().FirstOrDefault(e => e.Name.LocalName == "bgColor")?.Attribute("rgb"));

                dxfList.Add(new ExcelDxfStyleInfo(fillHex, fontHex));
            }
        }

        ExcelDxfStyleInfo[] dxfArray = dxfList.ToArray();
        List<ExcelNamedCellStyleReadInfo> namedCellStyles = ParseNamedCellStyles(root.Elements().FirstOrDefault(e => e.Name.LocalName == "cellStyles"));
        (List<ExcelCustomTableStyleReadInfo> customTableStyles, string? defaultTableStyle, string? defaultPivotStyle) =
            ParseTableStyles(root.Elements().FirstOrDefault(e => e.Name.LocalName == "tableStyles"), dxfArray);

        return new ExcelStyleLookup(xfList.ToArray(), dxfArray, namedCellStyles, customTableStyles, defaultTableStyle, defaultPivotStyle);
    }

    private static List<ExcelNamedCellStyleReadInfo> ParseNamedCellStyles(XElement? cellStylesEl)
    {
        var list = new List<ExcelNamedCellStyleReadInfo>();
        if (cellStylesEl is null) return list;
        foreach (XElement cs in cellStylesEl.Elements().Where(e => e.Name.LocalName == "cellStyle"))
        {
            string name = ((string?)cs.Attribute("name") ?? string.Empty).Trim();
            int xfId = ParseIntAttr(cs, "xfId", 0);
            int? builtinId = TryParseNullableInt((string?)cs.Attribute("builtinId"));
            int? iLevel = TryParseNullableInt((string?)cs.Attribute("iLevel"));
            bool hidden = IsXmlBoolTrue((string?)cs.Attribute("hidden"));
            bool customBuiltin = IsXmlBoolTrue((string?)cs.Attribute("customBuiltin"));
            list.Add(new ExcelNamedCellStyleReadInfo(name, xfId, builtinId, iLevel, hidden, customBuiltin));
        }
        return list;
    }

    private static (List<ExcelCustomTableStyleReadInfo> Styles, string? DefaultTableStyle, string? DefaultPivotStyle)
        ParseTableStyles(XElement? tableStylesEl, ExcelDxfStyleInfo[] dxfs)
    {
        var list = new List<ExcelCustomTableStyleReadInfo>();
        if (tableStylesEl is null) return (list, null, null);

        string? defaultTable = (string?)tableStylesEl.Attribute("defaultTableStyle");
        string? defaultPivot = (string?)tableStylesEl.Attribute("defaultPivotStyle");

        foreach (XElement ts in tableStylesEl.Elements().Where(e => e.Name.LocalName == "tableStyle"))
        {
            string name = ((string?)ts.Attribute("name") ?? string.Empty).Trim();
            bool table = !string.Equals((string?)ts.Attribute("table"), "0", StringComparison.Ordinal);
            bool pivot = !string.Equals((string?)ts.Attribute("pivot"), "0", StringComparison.Ordinal);
            var elems = new List<ExcelCustomTableStyleElementReadInfo>();
            foreach (XElement tse in ts.Elements().Where(e => e.Name.LocalName == "tableStyleElement"))
            {
                string type = ((string?)tse.Attribute("type") ?? string.Empty).Trim();
                int? size = TryParseNullableInt((string?)tse.Attribute("size"));
                int? dxfId = TryParseNullableInt((string?)tse.Attribute("dxfId"));
                ExcelDxfStyleInfo dxf = dxfId.HasValue && (uint)dxfId.Value < (uint)dxfs.Length ? dxfs[dxfId.Value] : default;
                elems.Add(new ExcelCustomTableStyleElementReadInfo(type, size, dxfId, dxf.FillColorHex, dxf.FontColorHex));
            }
            list.Add(new ExcelCustomTableStyleReadInfo(name, table, pivot, elems));
        }

        return (list, defaultTable, defaultPivot);
    }

    private static List<ExcelFontStyleInfo> ParseFonts(XElement? fontsEl)
    {
        var list = new List<ExcelFontStyleInfo>();
        if (fontsEl is null) return list;

        foreach (XElement f in fontsEl.Elements())
        {
            if (f.Name.LocalName != "font") continue;
            string? name = null;
            double? sizePt = null;
            bool bold = false;
            bool italic = false;
            string? underline = null;
            bool strike = false;
            string? vertAlign = null;
            string? scheme = null;
            ExcelColorInfo? color = null;

            foreach (XElement child in f.Elements())
            {
                switch (child.Name.LocalName)
                {
                    case "name":
                        name = (string?)child.Attribute("val");
                        break;
                    case "sz":
                        if (double.TryParse((string?)child.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double sz))
                            sizePt = sz;
                        break;
                    case "b":
                        bold = ParseFlagElement(child);
                        break;
                    case "i":
                        italic = ParseFlagElement(child);
                        break;
                    case "strike":
                        strike = ParseFlagElement(child);
                        break;
                    case "u":
                        string? uVal = (string?)child.Attribute("val");
                        underline = string.IsNullOrWhiteSpace(uVal) ? "single" : (string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase) ? null : uVal);
                        break;
                    case "vertAlign":
                        vertAlign = (string?)child.Attribute("val");
                        break;
                    case "scheme":
                        scheme = (string?)child.Attribute("val");
                        break;
                    case "color":
                        color = ParseColorElement(child);
                        break;
                }
            }

            list.Add(new ExcelFontStyleInfo(name, sizePt, bold, italic, underline, strike, vertAlign, color, scheme));
        }

        return list;
    }

    private static List<ExcelFillStyleInfo> ParseFills(XElement? fillsEl)
    {
        var list = new List<ExcelFillStyleInfo>();
        if (fillsEl is null) return list;

        foreach (XElement fill in fillsEl.Elements())
        {
            if (fill.Name.LocalName != "fill") continue;
            XElement? pf = fill.Elements().FirstOrDefault(e => e.Name.LocalName == "patternFill");
            if (pf is not null)
            {
                string? patternType = (string?)pf.Attribute("patternType");
                ExcelColorInfo? fg = ParseColorElement(pf.Elements().FirstOrDefault(e => e.Name.LocalName == "fgColor"));
                ExcelColorInfo? bg = ParseColorElement(pf.Elements().FirstOrDefault(e => e.Name.LocalName == "bgColor"));
                list.Add(new ExcelFillStyleInfo(patternType, fg, bg));
            }
            else if (fill.Elements().FirstOrDefault(e => e.Name.LocalName == "gradientFill") is { } gf)
            {
                string gradType = (string?)gf.Attribute("type") ?? "linear";
                double? degree = TryParseNullableDouble((string?)gf.Attribute("degree"));
                double? left = TryParseNullableDouble((string?)gf.Attribute("left"));
                double? right = TryParseNullableDouble((string?)gf.Attribute("right"));
                double? top = TryParseNullableDouble((string?)gf.Attribute("top"));
                double? bottom = TryParseNullableDouble((string?)gf.Attribute("bottom"));
                List<XElement> stopEls = gf.Elements().Where(e => e.Name.LocalName == "stop").ToList();
                var parsedStops = new List<ExcelGradientStopReadInfo>(stopEls.Count);
                for (int sIdx = 0; sIdx < stopEls.Count; sIdx++)
                {
                    double pos = TryParseNullableDouble((string?)stopEls[sIdx].Attribute("position")) ?? 0.0;
                    ExcelColorInfo? stopColor = ParseColorElement(stopEls[sIdx].Elements().FirstOrDefault(e => e.Name.LocalName == "color"));
                    parsedStops.Add(new ExcelGradientStopReadInfo(pos, stopColor));
                }
                ExcelColorInfo? c1 = parsedStops.Count > 0 ? parsedStops[0].Color : null;
                ExcelColorInfo? c2 = parsedStops.Count > 1 ? parsedStops[^1].Color : null;
                var gradInfo = new ExcelGradientFillReadInfo(gradType, degree, left, right, top, bottom, parsedStops);
                list.Add(new ExcelFillStyleInfo("gradient:" + gradType, c1, c2, gradInfo));
            }
            else
            {
                list.Add(new ExcelFillStyleInfo(null, null, null));
            }
        }

        return list;
    }

    private static List<ExcelBorderStyleInfo> ParseBorders(XElement? bordersEl)
    {
        var list = new List<ExcelBorderStyleInfo>();
        if (bordersEl is null) return list;

        foreach (XElement b in bordersEl.Elements())
        {
            if (b.Name.LocalName != "border") continue;
            ExcelBorderEdgeInfo? left = ParseBorderEdge(b.Elements().FirstOrDefault(e => e.Name.LocalName == "left"));
            ExcelBorderEdgeInfo? right = ParseBorderEdge(b.Elements().FirstOrDefault(e => e.Name.LocalName == "right"));
            ExcelBorderEdgeInfo? top = ParseBorderEdge(b.Elements().FirstOrDefault(e => e.Name.LocalName == "top"));
            ExcelBorderEdgeInfo? bottom = ParseBorderEdge(b.Elements().FirstOrDefault(e => e.Name.LocalName == "bottom"));
            ExcelBorderEdgeInfo? diagonal = ParseBorderEdge(b.Elements().FirstOrDefault(e => e.Name.LocalName == "diagonal"));
            bool diagUp = IsXmlBoolTrue((string?)b.Attribute("diagonalUp"));
            bool diagDown = IsXmlBoolTrue((string?)b.Attribute("diagonalDown"));
            list.Add(new ExcelBorderStyleInfo(left, right, top, bottom, diagonal, diagUp, diagDown));
        }

        return list;
    }

    private static ExcelBorderEdgeInfo? ParseBorderEdge(XElement? edgeEl)
    {
        if (edgeEl is null) return null;
        string? style = (string?)edgeEl.Attribute("style");
        ExcelColorInfo? color = ParseColorElement(edgeEl.Elements().FirstOrDefault(e => e.Name.LocalName == "color"));
        if (string.IsNullOrEmpty(style) && color is null) return null;
        return new ExcelBorderEdgeInfo(style, color);
    }

    private static ExcelAlignmentStyleInfo? ParseAlignment(XElement? alignEl)
    {
        if (alignEl is null) return null;
        string? horizontal = (string?)alignEl.Attribute("horizontal");
        string? vertical = (string?)alignEl.Attribute("vertical");
        bool wrapText = IsXmlBoolTrue((string?)alignEl.Attribute("wrapText"));
        int? textRotation = TryParseNullableInt((string?)alignEl.Attribute("textRotation"));
        int? indent = TryParseNullableInt((string?)alignEl.Attribute("indent"));
        bool shrinkToFit = IsXmlBoolTrue((string?)alignEl.Attribute("shrinkToFit"));
        int? readingOrder = TryParseNullableInt((string?)alignEl.Attribute("readingOrder"));
        return new ExcelAlignmentStyleInfo(horizontal, vertical, wrapText, textRotation, indent, shrinkToFit, readingOrder);
    }

    internal static ExcelColorInfo? ParseColorElement(XElement? colorEl)
    {
        if (colorEl is null) return null;
        string? rgbHex = NormalizeOptionalRgbHex((string?)colorEl.Attribute("rgb"));
        int? theme = TryParseNullableInt((string?)colorEl.Attribute("theme"));
        double? tint = double.TryParse((string?)colorEl.Attribute("tint"), NumberStyles.Float, CultureInfo.InvariantCulture, out double t)
            ? t
            : null;
        int? indexed = TryParseNullableInt((string?)colorEl.Attribute("indexed"));
        bool auto = IsXmlBoolTrue((string?)colorEl.Attribute("auto"));
        if (rgbHex is null && !theme.HasValue && !indexed.HasValue && !auto)
        {
            return null;
        }
        return new ExcelColorInfo(rgbHex, theme, tint, indexed, auto);
    }

    private static bool ParseFlagElement(XElement el)
    {
        string? val = (string?)el.Attribute("val");
        if (val is null) return true;
        return !string.Equals(val, "0", StringComparison.Ordinal) &&
               !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsXmlBoolTrue(string? raw) =>
        string.Equals(raw, "1", StringComparison.Ordinal) ||
        string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);

    private static int ParseIntAttr(XElement el, string name, int fallback) =>
        int.TryParse((string?)el.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    private static int? TryParseNullableInt(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    private static double? TryParseNullableDouble(string? raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;

    internal static string? NormalizeOptionalRgbHex(string? rawRgb)
    {
        if (string.IsNullOrWhiteSpace(rawRgb)) return null;
        string trimmed = rawRgb.Trim().TrimStart('#');
        if (trimmed.Length == 8) trimmed = trimmed[2..];
        return DocumentColor.TryNormalizeHex(trimmed, out string normalized) ? "#" + normalized : null;
    }

    internal static bool IsDateFormatCode(string? formatCode)
    {
        if (string.IsNullOrWhiteSpace(formatCode)) return false;

        ReadOnlySpan<char> span = formatCode.AsSpan();
        int semi = span.IndexOf(';');
        if (semi >= 0) span = span[..semi];

        Span<char> buffer = span.Length <= 256 ? stackalloc char[span.Length] : new char[span.Length];
        int written = 0;
        bool inQuotes = false;

        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (inQuotes) continue;
            if (c is '\\' or '_' or '*') { i++; continue; }
            if (c == '[')
            {
                int close = span[i..].IndexOf(']');
                if (close < 0) break;
                ReadOnlySpan<char> inner = span.Slice(i + 1, close - 1);
                if (inner.Length > 0 && IsElapsedTimeBracket(inner)) return true;
                i += close;
                continue;
            }
            buffer[written++] = c;
        }

        return written > 0 && buffer[..written].IndexOfAny(DateFormatChars) >= 0;
    }

    private static bool IsElapsedTimeBracket(ReadOnlySpan<char> inner)
    {
        char first = char.ToLowerInvariant(inner[0]);
        if (first is not ('h' or 'm' or 's')) return false;
        for (int i = 1; i < inner.Length; i++)
        {
            if (char.ToLowerInvariant(inner[i]) != first) return false;
        }
        return true;
    }
}
