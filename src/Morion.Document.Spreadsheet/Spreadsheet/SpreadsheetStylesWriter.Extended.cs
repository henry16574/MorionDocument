using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal sealed partial class SpreadsheetStylesRegistry
{
    private readonly record struct FillKey(
        bool IsGradient,
        ExcelPatternFillType PatternType,
        string? FgColorHex,
        string? BgColorHex,
        string? GradientSignature);

    private sealed record FillEntry(
        ExcelPatternFillType PatternType,
        string? FgColorHex,
        string? BgColorHex,
        ExcelGradientFillOptions? Gradient);

    private sealed record NamedCellStyleEntry(
        string Name,
        int StyleXfId,
        int? BuiltinId,
        int? OutlineLevel,
        bool Hidden,
        bool CustomBuiltin,
        int NumFmtId,
        int FontId,
        int FillId,
        int BorderId);

    private sealed record RegisteredTableStyleElement(
        ExcelTableStyleElementType Type,
        int? Size,
        int? DxfId);

    private sealed record RegisteredTableStyle(
        string Name,
        bool AppliesToTables,
        bool AppliesToPivotTables,
        List<RegisteredTableStyleElement> Elements);

    private List<NamedCellStyleEntry>? _namedCellStyles;
    private Dictionary<string, int>? _namedCellStyleXfLookup;
    private List<RegisteredTableStyle>? _customTableStyles;

    public void RegisterNamedCellStyles(IReadOnlyList<ExcelNamedCellStyleOptions> styles)
    {
        if (styles.Count == 0) return;

        _namedCellStyles ??= new List<NamedCellStyleEntry>(styles.Count);
        _namedCellStyleXfLookup ??= new Dictionary<string, int>(styles.Count, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < styles.Count; i++)
        {
            ExcelNamedCellStyleOptions opt = styles[i];
            if (string.IsNullOrWhiteSpace(opt.Name)) continue;
            string name = OoxmlXmlSecurity.StripInvalidXmlChars(opt.Name.Trim());
            if (string.Equals(name, "Normal", StringComparison.OrdinalIgnoreCase)) continue;
            if (_namedCellStyleXfLookup.ContainsKey(name)) continue;

            int numFmtId = ResolveNumFmtId(opt.NumberFormatCode);
            int fontId = RegisterFont(new FontKey(
                string.IsNullOrWhiteSpace(opt.FontName) ? _defaultFontName : opt.FontName.Trim(),
                opt.FontSizePt ?? _defaultFontSizePt,
                opt.Bold,
                opt.Italic,
                false,
                string.IsNullOrWhiteSpace(opt.FontColorHex) ? null : SpreadsheetCellBuilder.NormalizeHexFast(opt.FontColorHex),
                false,
                null,
                opt.FontScheme));
            int fillId = string.IsNullOrWhiteSpace(opt.FillColorHex)
                ? 0
                : RegisterSolidFill(SpreadsheetCellBuilder.NormalizeHexFast(opt.FillColorHex));
            string borderColor = string.IsNullOrWhiteSpace(opt.BorderColorHex)
                ? DocumentFluentPalette.StrokeStrong
                : SpreadsheetCellBuilder.NormalizeHexFast(opt.BorderColorHex);
            int borderId = opt.BorderStyle == ExcelBorderStyle.None
                ? 0
                : RegisterBorder(new BorderKey(
                    opt.BorderStyle, borderColor,
                    opt.BorderStyle, borderColor,
                    opt.BorderStyle, borderColor,
                    opt.BorderStyle, borderColor));

            int styleXfId = 1 + _namedCellStyles.Count;
            _namedCellStyles.Add(new NamedCellStyleEntry(
                name, styleXfId, opt.BuiltinId, opt.OutlineLevel, opt.Hidden, opt.CustomBuiltin,
                numFmtId, fontId, fillId, borderId));
            _namedCellStyleXfLookup[name] = styleXfId;
        }
    }

    public void RegisterCustomTableStyles(IReadOnlyList<ExcelCustomTableStyleOptions> tableStyles)
    {
        if (tableStyles.Count == 0) return;

        _customTableStyles ??= new List<RegisteredTableStyle>(tableStyles.Count);
        for (int i = 0; i < tableStyles.Count; i++)
        {
            ExcelCustomTableStyleOptions opt = tableStyles[i];
            if (string.IsNullOrWhiteSpace(opt.Name)) continue;

            var elems = new List<RegisteredTableStyleElement>(opt.Elements.Count);
            for (int e = 0; e < opt.Elements.Count; e++)
            {
                ExcelCustomTableStyleElementOptions el = opt.Elements[e];
                int? dxfId = null;
                if (!string.IsNullOrWhiteSpace(el.FillColorHex) ||
                    !string.IsNullOrWhiteSpace(el.FontColorHex) ||
                    el.Bold || el.Italic)
                {
                    dxfId = RegisterDxf(new DxfStyleDefinition(el.FillColorHex, el.FontColorHex, el.Bold, el.Italic));
                }

                elems.Add(new RegisteredTableStyleElement(el.Type, el.Size, dxfId));
            }

            _customTableStyles.Add(new RegisteredTableStyle(
                OoxmlXmlSecurity.StripInvalidXmlChars(opt.Name.Trim()),
                opt.AppliesToTables,
                opt.AppliesToPivotTables,
                elems));
        }
    }

    private NamedCellStyleEntry? ResolveNamedStyleEntry(string? styleName)
    {
        if (string.IsNullOrWhiteSpace(styleName) || _namedCellStyleXfLookup is null || _namedCellStyles is null)
            return null;
        if (_namedCellStyleXfLookup.TryGetValue(styleName.Trim(), out int xfId))
        {
            int idx = xfId - 1;
            if ((uint)idx < (uint)_namedCellStyles.Count)
            {
                return _namedCellStyles[idx];
            }
        }
        return null;
    }

    private int ResolveCellFillId(SpreadsheetCellBuilder cell)
    {
        if (cell.GradientFillValue is { Stops.Count: >= 2 } grad)
        {
            return RegisterGradientFill(grad);
        }

        if (cell.FillPatternTypeValue.HasValue)
        {
            ExcelPatternFillType pt = cell.FillPatternTypeValue.Value;
            if (pt == ExcelPatternFillType.None) return 0;
            if (pt == ExcelPatternFillType.Gray125 && string.IsNullOrEmpty(cell.FillColorHex) && string.IsNullOrEmpty(cell.FillBackgroundColorHex))
                return 1;
            return RegisterPatternFill(pt, cell.FillColorHex, cell.FillBackgroundColorHex);
        }

        return string.IsNullOrEmpty(cell.FillColorHex)
            ? 0
            : RegisterSolidFill(cell.FillColorHex!);
    }

    private int RegisterPatternFill(ExcelPatternFillType patternType, string? fgHex, string? bgHex)
    {
        string? normFg = string.IsNullOrWhiteSpace(fgHex) ? null : SpreadsheetCellBuilder.NormalizeHexFast(fgHex);
        string? normBg = string.IsNullOrWhiteSpace(bgHex) ? null : SpreadsheetCellBuilder.NormalizeHexFast(bgHex);
        var key = new FillKey(false, patternType, normFg, normBg, null);
        if (!_fillIds.TryGetValue(key, out int id))
        {
            id = 2 + _fills.Count;
            _fills.Add(new FillEntry(patternType, normFg, normBg, null));
            _fillIds[key] = id;
        }
        return id;
    }

    private int RegisterGradientFill(ExcelGradientFillOptions grad)
    {
        var sigSb = new StringBuilder(64);
        sigSb.Append((int)grad.Type).Append('|')
            .Append(grad.Degree.ToString("G17", CultureInfo.InvariantCulture)).Append('|')
            .Append(grad.Left?.ToString("G17", CultureInfo.InvariantCulture)).Append('|')
            .Append(grad.Right?.ToString("G17", CultureInfo.InvariantCulture)).Append('|')
            .Append(grad.Top?.ToString("G17", CultureInfo.InvariantCulture)).Append('|')
            .Append(grad.Bottom?.ToString("G17", CultureInfo.InvariantCulture));
        for (int i = 0; i < grad.Stops.Count; i++)
        {
            sigSb.Append(';').Append(grad.Stops[i].Position.ToString("G17", CultureInfo.InvariantCulture))
                .Append(':').Append(grad.Stops[i].ColorHex);
        }

        var key = new FillKey(true, ExcelPatternFillType.None, null, null, sigSb.ToString());
        if (!_fillIds.TryGetValue(key, out int id))
        {
            id = 2 + _fills.Count;
            _fills.Add(new FillEntry(ExcelPatternFillType.None, null, null, grad));
            _fillIds[key] = id;
        }
        return id;
    }

    private static void WriteFillEntryUtf8(ref SpreadsheetUtf8BufferWriter w, FillEntry fill)
    {
        if (fill.Gradient is { } g)
        {
            w.WriteRaw("<fill><gradientFill type=\""u8);
            w.WriteRaw(g.Type == ExcelGradientType.Path ? "path"u8 : "linear"u8);
            w.WriteByte((byte)'"');
            if (g.Type == ExcelGradientType.Linear)
            {
                w.WriteRaw(" degree=\""u8);
                w.WriteDoubleGeneral(g.Degree);
                w.WriteByte((byte)'"');
            }
            else
            {
                if (g.Left.HasValue) { w.WriteRaw(" left=\""u8); w.WriteDoubleGeneral(g.Left.Value); w.WriteByte((byte)'"'); }
                if (g.Right.HasValue) { w.WriteRaw(" right=\""u8); w.WriteDoubleGeneral(g.Right.Value); w.WriteByte((byte)'"'); }
                if (g.Top.HasValue) { w.WriteRaw(" top=\""u8); w.WriteDoubleGeneral(g.Top.Value); w.WriteByte((byte)'"'); }
                if (g.Bottom.HasValue) { w.WriteRaw(" bottom=\""u8); w.WriteDoubleGeneral(g.Bottom.Value); w.WriteByte((byte)'"'); }
            }
            w.WriteByte((byte)'>');
            for (int i = 0; i < g.Stops.Count; i++)
            {
                ExcelGradientStop stop = g.Stops[i];
                w.WriteRaw("<stop position=\""u8);
                w.WriteDoubleGeneral(stop.Position);
                w.WriteRaw("\"><color rgb=\""u8);
                w.WriteXmlEscapedAttr(SpreadsheetCellBuilder.NormalizeArgbHexFast(stop.ColorHex).AsSpan());
                w.WriteRaw("\"/></stop>"u8);
            }
            w.WriteRaw("</gradientFill></fill>"u8);
            return;
        }

        w.WriteRaw("<fill><patternFill patternType=\""u8);
        w.WriteRaw(GetPatternTypeUtf8(fill.PatternType));
        w.WriteRaw("\">"u8);
        if (!string.IsNullOrEmpty(fill.FgColorHex))
        {
            w.WriteRaw("<fgColor rgb=\""u8);
            w.WriteXmlEscapedAttr(SpreadsheetCellBuilder.NormalizeArgbHexFast(fill.FgColorHex).AsSpan());
            w.WriteRaw("\"/>"u8);
        }
        if (!string.IsNullOrEmpty(fill.BgColorHex))
        {
            w.WriteRaw("<bgColor rgb=\""u8);
            w.WriteXmlEscapedAttr(SpreadsheetCellBuilder.NormalizeArgbHexFast(fill.BgColorHex).AsSpan());
            w.WriteRaw("\"/>"u8);
        }
        else if (fill.PatternType == ExcelPatternFillType.Solid)
        {
            w.WriteRaw("<bgColor indexed=\"64\"/>"u8);
        }
        w.WriteRaw("</patternFill></fill>"u8);
    }

    private static XElement BuildFillEntryElement(FillEntry fill)
    {
        if (fill.Gradient is { } g)
        {
            var gf = new XElement(S + "gradientFill",
                new XAttribute("type", g.Type == ExcelGradientType.Path ? "path" : "linear"));
            if (g.Type == ExcelGradientType.Linear)
            {
                gf.Add(new XAttribute("degree", g.Degree.ToString("G", CultureInfo.InvariantCulture)));
            }
            else
            {
                if (g.Left.HasValue) gf.Add(new XAttribute("left", g.Left.Value.ToString("G", CultureInfo.InvariantCulture)));
                if (g.Right.HasValue) gf.Add(new XAttribute("right", g.Right.Value.ToString("G", CultureInfo.InvariantCulture)));
                if (g.Top.HasValue) gf.Add(new XAttribute("top", g.Top.Value.ToString("G", CultureInfo.InvariantCulture)));
                if (g.Bottom.HasValue) gf.Add(new XAttribute("bottom", g.Bottom.Value.ToString("G", CultureInfo.InvariantCulture)));
            }

            for (int i = 0; i < g.Stops.Count; i++)
            {
                ExcelGradientStop stop = g.Stops[i];
                gf.Add(new XElement(S + "stop",
                    new XAttribute("position", stop.Position.ToString("G", CultureInfo.InvariantCulture)),
                    new XElement(S + "color", new XAttribute("rgb", SpreadsheetCellBuilder.NormalizeArgbHexFast(stop.ColorHex)))));
            }
            return new XElement(S + "fill", gf);
        }

        var pf = new XElement(S + "patternFill", new XAttribute("patternType", GetPatternTypeString(fill.PatternType)));
        if (!string.IsNullOrEmpty(fill.FgColorHex))
            pf.Add(new XElement(S + "fgColor", new XAttribute("rgb", SpreadsheetCellBuilder.NormalizeArgbHexFast(fill.FgColorHex))));
        if (!string.IsNullOrEmpty(fill.BgColorHex))
            pf.Add(new XElement(S + "bgColor", new XAttribute("rgb", SpreadsheetCellBuilder.NormalizeArgbHexFast(fill.BgColorHex))));
        else if (fill.PatternType == ExcelPatternFillType.Solid)
            pf.Add(new XElement(S + "bgColor", new XAttribute("indexed", "64")));
        return new XElement(S + "fill", pf);
    }

    private void WriteCellStyleXfsUtf8(ref SpreadsheetUtf8BufferWriter w)
    {
        int extra = _namedCellStyles?.Count ?? 0;
        w.WriteRaw("<cellStyleXfs count=\""u8);
        w.WriteInt32(1 + extra);
        w.WriteRaw("\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/>"u8);
        if (_namedCellStyles is not null)
        {
            for (int i = 0; i < _namedCellStyles.Count; i++)
            {
                NamedCellStyleEntry st = _namedCellStyles[i];
                w.WriteRaw("<xf numFmtId=\""u8);
                w.WriteInt32(st.NumFmtId);
                w.WriteRaw("\" fontId=\""u8);
                w.WriteInt32(st.FontId);
                w.WriteRaw("\" fillId=\""u8);
                w.WriteInt32(st.FillId);
                w.WriteRaw("\" borderId=\""u8);
                w.WriteInt32(st.BorderId);
                w.WriteRaw("\"/>"u8);
            }
        }
        w.WriteRaw("</cellStyleXfs>"u8);
    }

    private XElement BuildCellStyleXfsElement()
    {
        int extra = _namedCellStyles?.Count ?? 0;
        var el = new XElement(S + "cellStyleXfs",
            new XAttribute("count", (1 + extra).ToString(CultureInfo.InvariantCulture)),
            new XElement(S + "xf",
                new XAttribute("numFmtId", "0"),
                new XAttribute("fontId", "0"),
                new XAttribute("fillId", "0"),
                new XAttribute("borderId", "0")));
        if (_namedCellStyles is not null)
        {
            for (int i = 0; i < _namedCellStyles.Count; i++)
            {
                NamedCellStyleEntry st = _namedCellStyles[i];
                el.Add(new XElement(S + "xf",
                    new XAttribute("numFmtId", st.NumFmtId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("fontId", st.FontId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("fillId", st.FillId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("borderId", st.BorderId.ToString(CultureInfo.InvariantCulture))));
            }
        }
        return el;
    }

    private void WriteCellStylesUtf8(ref SpreadsheetUtf8BufferWriter w)
    {
        int extra = _namedCellStyles?.Count ?? 0;
        w.WriteRaw("<cellStyles count=\""u8);
        w.WriteInt32(1 + extra);
        w.WriteRaw("\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/>"u8);
        if (_namedCellStyles is not null)
        {
            for (int i = 0; i < _namedCellStyles.Count; i++)
            {
                NamedCellStyleEntry st = _namedCellStyles[i];
                w.WriteRaw("<cellStyle name=\""u8);
                w.WriteXmlEscapedAttr(st.Name.AsSpan());
                w.WriteRaw("\" xfId=\""u8);
                w.WriteInt32(st.StyleXfId);
                w.WriteByte((byte)'"');
                if (st.BuiltinId.HasValue) { w.WriteRaw(" builtinId=\""u8); w.WriteInt32(st.BuiltinId.Value); w.WriteByte((byte)'"'); }
                if (st.OutlineLevel.HasValue) { w.WriteRaw(" iLevel=\""u8); w.WriteInt32(st.OutlineLevel.Value); w.WriteByte((byte)'"'); }
                if (st.Hidden) w.WriteRaw(" hidden=\"1\""u8);
                if (st.CustomBuiltin) w.WriteRaw(" customBuiltin=\"1\""u8);
                w.WriteRaw("/>"u8);
            }
        }
        w.WriteRaw("</cellStyles>"u8);
    }

    private XElement BuildCellStylesElement()
    {
        int extra = _namedCellStyles?.Count ?? 0;
        var el = new XElement(S + "cellStyles",
            new XAttribute("count", (1 + extra).ToString(CultureInfo.InvariantCulture)),
            new XElement(S + "cellStyle",
                new XAttribute("name", "Normal"),
                new XAttribute("xfId", "0"),
                new XAttribute("builtinId", "0")));
        if (_namedCellStyles is not null)
        {
            for (int i = 0; i < _namedCellStyles.Count; i++)
            {
                NamedCellStyleEntry st = _namedCellStyles[i];
                var cs = new XElement(S + "cellStyle",
                    new XAttribute("name", st.Name),
                    new XAttribute("xfId", st.StyleXfId.ToString(CultureInfo.InvariantCulture)));
                if (st.BuiltinId.HasValue) cs.Add(new XAttribute("builtinId", st.BuiltinId.Value.ToString(CultureInfo.InvariantCulture)));
                if (st.OutlineLevel.HasValue) cs.Add(new XAttribute("iLevel", st.OutlineLevel.Value.ToString(CultureInfo.InvariantCulture)));
                if (st.Hidden) cs.Add(new XAttribute("hidden", "1"));
                if (st.CustomBuiltin) cs.Add(new XAttribute("customBuiltin", "1"));
                el.Add(cs);
            }
        }
        return el;
    }

    private void WriteTableStylesUtf8(ref SpreadsheetUtf8BufferWriter w, string defaultTableStyle, string defaultPivotStyle)
    {
        int count = _customTableStyles?.Count ?? 0;
        w.WriteRaw("<tableStyles count=\""u8);
        w.WriteInt32(count);
        w.WriteRaw("\" defaultTableStyle=\""u8);
        w.WriteXmlEscapedAttr(defaultTableStyle.AsSpan());
        w.WriteRaw("\" defaultPivotStyle=\""u8);
        w.WriteXmlEscapedAttr(defaultPivotStyle.AsSpan());
        if (count == 0)
        {
            w.WriteRaw("\"/>"u8);
            return;
        }

        w.WriteRaw("\">"u8);
        for (int i = 0; i < _customTableStyles!.Count; i++)
        {
            RegisteredTableStyle ts = _customTableStyles[i];
            w.WriteRaw("<tableStyle name=\""u8);
            w.WriteXmlEscapedAttr(ts.Name.AsSpan());
            w.WriteRaw("\" pivot=\""u8);
            w.WriteByte(ts.AppliesToPivotTables ? (byte)'1' : (byte)'0');
            w.WriteRaw("\" table=\""u8);
            w.WriteByte(ts.AppliesToTables ? (byte)'1' : (byte)'0');
            w.WriteRaw("\" count=\""u8);
            w.WriteInt32(ts.Elements.Count);
            w.WriteRaw("\">"u8);
            for (int e = 0; e < ts.Elements.Count; e++)
            {
                RegisteredTableStyleElement el = ts.Elements[e];
                w.WriteRaw("<tableStyleElement type=\""u8);
                w.WriteXmlEscapedAttr(MapTableStyleElementType(el.Type).AsSpan());
                w.WriteByte((byte)'"');
                if (el.Size.HasValue && el.Size.Value > 0)
                {
                    w.WriteRaw(" size=\""u8);
                    w.WriteInt32(el.Size.Value);
                    w.WriteByte((byte)'"');
                }
                if (el.DxfId.HasValue)
                {
                    w.WriteRaw(" dxfId=\""u8);
                    w.WriteInt32(el.DxfId.Value);
                    w.WriteByte((byte)'"');
                }
                w.WriteRaw("/>"u8);
            }
            w.WriteRaw("</tableStyle>"u8);
        }
        w.WriteRaw("</tableStyles>"u8);
    }

    private XElement BuildTableStylesElement(string defaultTableStyle, string defaultPivotStyle)
    {
        int count = _customTableStyles?.Count ?? 0;
        var root = new XElement(S + "tableStyles",
            new XAttribute("count", count.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("defaultTableStyle", defaultTableStyle),
            new XAttribute("defaultPivotStyle", defaultPivotStyle));
        if (_customTableStyles is not null)
        {
            for (int i = 0; i < _customTableStyles.Count; i++)
            {
                RegisteredTableStyle ts = _customTableStyles[i];
                var tsEl = new XElement(S + "tableStyle",
                    new XAttribute("name", ts.Name),
                    new XAttribute("pivot", ts.AppliesToPivotTables ? "1" : "0"),
                    new XAttribute("table", ts.AppliesToTables ? "1" : "0"),
                    new XAttribute("count", ts.Elements.Count.ToString(CultureInfo.InvariantCulture)));
                for (int e = 0; e < ts.Elements.Count; e++)
                {
                    RegisteredTableStyleElement el = ts.Elements[e];
                    var item = new XElement(S + "tableStyleElement",
                        new XAttribute("type", MapTableStyleElementType(el.Type)));
                    if (el.Size.HasValue && el.Size.Value > 0)
                        item.Add(new XAttribute("size", el.Size.Value.ToString(CultureInfo.InvariantCulture)));
                    if (el.DxfId.HasValue)
                        item.Add(new XAttribute("dxfId", el.DxfId.Value.ToString(CultureInfo.InvariantCulture)));
                    tsEl.Add(item);
                }
                root.Add(tsEl);
            }
        }
        return root;
    }

    private static ReadOnlySpan<byte> GetBorderStyleUtf8(ExcelBorderStyle style) => style switch
    {
        ExcelBorderStyle.Medium => "medium"u8,
        ExcelBorderStyle.Thick => "thick"u8,
        ExcelBorderStyle.Dashed => "dashed"u8,
        ExcelBorderStyle.Double => "double"u8,
        ExcelBorderStyle.Dotted => "dotted"u8,
        ExcelBorderStyle.Hair => "hair"u8,
        ExcelBorderStyle.MediumDashed => "mediumDashed"u8,
        ExcelBorderStyle.DashDot => "dashDot"u8,
        ExcelBorderStyle.MediumDashDot => "mediumDashDot"u8,
        ExcelBorderStyle.DashDotDot => "dashDotDot"u8,
        ExcelBorderStyle.MediumDashDotDot => "mediumDashDotDot"u8,
        ExcelBorderStyle.SlantDashDot => "slantDashDot"u8,
        _ => "thin"u8
    };

    private static string GetBorderStyleString(ExcelBorderStyle style) => style switch
    {
        ExcelBorderStyle.Medium => "medium",
        ExcelBorderStyle.Thick => "thick",
        ExcelBorderStyle.Dashed => "dashed",
        ExcelBorderStyle.Double => "double",
        ExcelBorderStyle.Dotted => "dotted",
        ExcelBorderStyle.Hair => "hair",
        ExcelBorderStyle.MediumDashed => "mediumDashed",
        ExcelBorderStyle.DashDot => "dashDot",
        ExcelBorderStyle.MediumDashDot => "mediumDashDot",
        ExcelBorderStyle.DashDotDot => "dashDotDot",
        ExcelBorderStyle.MediumDashDotDot => "mediumDashDotDot",
        ExcelBorderStyle.SlantDashDot => "slantDashDot",
        _ => "thin"
    };

    private static ReadOnlySpan<byte> GetPatternTypeUtf8(ExcelPatternFillType pt) => pt switch
    {
        ExcelPatternFillType.None => "none"u8,
        ExcelPatternFillType.Solid => "solid"u8,
        ExcelPatternFillType.MediumGray => "mediumGray"u8,
        ExcelPatternFillType.DarkGray => "darkGray"u8,
        ExcelPatternFillType.LightGray => "lightGray"u8,
        ExcelPatternFillType.DarkHorizontal => "darkHorizontal"u8,
        ExcelPatternFillType.DarkVertical => "darkVertical"u8,
        ExcelPatternFillType.DarkDown => "darkDown"u8,
        ExcelPatternFillType.DarkUp => "darkUp"u8,
        ExcelPatternFillType.DarkGrid => "darkGrid"u8,
        ExcelPatternFillType.DarkTrellis => "darkTrellis"u8,
        ExcelPatternFillType.LightHorizontal => "lightHorizontal"u8,
        ExcelPatternFillType.LightVertical => "lightVertical"u8,
        ExcelPatternFillType.LightDown => "lightDown"u8,
        ExcelPatternFillType.LightUp => "lightUp"u8,
        ExcelPatternFillType.LightGrid => "lightGrid"u8,
        ExcelPatternFillType.LightTrellis => "lightTrellis"u8,
        ExcelPatternFillType.Gray125 => "gray125"u8,
        ExcelPatternFillType.Gray0625 => "gray0625"u8,
        _ => "solid"u8
    };

    private static string GetPatternTypeString(ExcelPatternFillType pt) => pt switch
    {
        ExcelPatternFillType.None => "none",
        ExcelPatternFillType.Solid => "solid",
        ExcelPatternFillType.MediumGray => "mediumGray",
        ExcelPatternFillType.DarkGray => "darkGray",
        ExcelPatternFillType.LightGray => "lightGray",
        ExcelPatternFillType.DarkHorizontal => "darkHorizontal",
        ExcelPatternFillType.DarkVertical => "darkVertical",
        ExcelPatternFillType.DarkDown => "darkDown",
        ExcelPatternFillType.DarkUp => "darkUp",
        ExcelPatternFillType.DarkGrid => "darkGrid",
        ExcelPatternFillType.DarkTrellis => "darkTrellis",
        ExcelPatternFillType.LightHorizontal => "lightHorizontal",
        ExcelPatternFillType.LightVertical => "lightVertical",
        ExcelPatternFillType.LightDown => "lightDown",
        ExcelPatternFillType.LightUp => "lightUp",
        ExcelPatternFillType.LightGrid => "lightGrid",
        ExcelPatternFillType.LightTrellis => "lightTrellis",
        ExcelPatternFillType.Gray125 => "gray125",
        ExcelPatternFillType.Gray0625 => "gray0625",
        _ => "solid"
    };

    private static ReadOnlySpan<byte> GetFontVerticalAlignUtf8(ExcelFontVerticalAlign va) => va switch
    {
        ExcelFontVerticalAlign.Superscript => "superscript"u8,
        ExcelFontVerticalAlign.Subscript => "subscript"u8,
        _ => "baseline"u8
    };

    private static string GetFontVerticalAlignString(ExcelFontVerticalAlign va) => va switch
    {
        ExcelFontVerticalAlign.Superscript => "superscript",
        ExcelFontVerticalAlign.Subscript => "subscript",
        _ => "baseline"
    };

    private static ReadOnlySpan<byte> GetFontSchemeUtf8(ExcelFontScheme sc) => sc switch
    {
        ExcelFontScheme.Major => "major"u8,
        ExcelFontScheme.Minor => "minor"u8,
        _ => "none"u8
    };

    private static string GetFontSchemeString(ExcelFontScheme sc) => sc switch
    {
        ExcelFontScheme.Major => "major",
        ExcelFontScheme.Minor => "minor",
        _ => "none"
    };

    private static string MapTableStyleElementType(ExcelTableStyleElementType type) => type switch
    {
        ExcelTableStyleElementType.WholeTable => "wholeTable",
        ExcelTableStyleElementType.HeaderRow => "headerRow",
        ExcelTableStyleElementType.TotalRow => "totalRow",
        ExcelTableStyleElementType.FirstColumn => "firstColumn",
        ExcelTableStyleElementType.LastColumn => "lastColumn",
        ExcelTableStyleElementType.FirstRowStripe => "firstRowStripe",
        ExcelTableStyleElementType.SecondRowStripe => "secondRowStripe",
        ExcelTableStyleElementType.FirstColumnStripe => "firstColumnStripe",
        ExcelTableStyleElementType.SecondColumnStripe => "secondColumnStripe",
        ExcelTableStyleElementType.FirstHeaderCell => "firstHeaderCell",
        ExcelTableStyleElementType.LastHeaderCell => "lastHeaderCell",
        ExcelTableStyleElementType.FirstTotalCell => "firstTotalCell",
        ExcelTableStyleElementType.LastTotalCell => "lastTotalCell",
        ExcelTableStyleElementType.FirstSubtotalColumn => "firstSubtotalColumn",
        ExcelTableStyleElementType.SecondSubtotalColumn => "secondSubtotalColumn",
        ExcelTableStyleElementType.ThirdSubtotalColumn => "thirdSubtotalColumn",
        ExcelTableStyleElementType.FirstSubtotalRow => "firstSubtotalRow",
        ExcelTableStyleElementType.SecondSubtotalRow => "secondSubtotalRow",
        ExcelTableStyleElementType.ThirdSubtotalRow => "thirdSubtotalRow",
        ExcelTableStyleElementType.BlankRow => "blankRow",
        ExcelTableStyleElementType.FirstColumnSubheading => "firstColumnSubheading",
        ExcelTableStyleElementType.SecondColumnSubheading => "secondColumnSubheading",
        ExcelTableStyleElementType.ThirdColumnSubheading => "thirdColumnSubheading",
        ExcelTableStyleElementType.FirstRowSubheading => "firstRowSubheading",
        ExcelTableStyleElementType.SecondRowSubheading => "secondRowSubheading",
        ExcelTableStyleElementType.ThirdRowSubheading => "thirdRowSubheading",
        ExcelTableStyleElementType.PageFieldLabels => "pageFieldLabels",
        ExcelTableStyleElementType.PageFieldValues => "pageFieldValues",
        _ => "wholeTable"
    };
}
