using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal sealed record DxfStyleDefinition(
    string? FillColorHex,
    string? FontColorHex,
    bool Bold = false,
    bool Italic = false);

internal sealed partial class SpreadsheetStylesRegistry
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private readonly string _defaultFontName;
    private readonly double _defaultFontSizePt;

    private readonly Dictionary<string, int> _customNumFmtIds = new(StringComparer.Ordinal);
    private readonly List<(int Id, string Code)> _customNumFmts = new();
    private int _nextNumFmtId = 164;

    private readonly Dictionary<FontKey, int> _fontIds = new(8);
    private readonly List<FontKey> _fonts = new(8);

    private readonly Dictionary<FillKey, int> _fillIds = new(4);
    private readonly List<FillEntry> _fills = new(4);

    private readonly Dictionary<BorderKey, int> _borderIds = new(4);
    private readonly List<BorderKey> _borders = new(4);

    private readonly Dictionary<XfKey, int> _xfIds = new(8);
    private readonly List<XfKey> _xfs = new(8);

    private readonly Dictionary<DxfStyleDefinition, int> _dxfIds = new();
    private readonly List<DxfStyleDefinition> _dxfs = new();

    private string? _cachedThinBorderHex;
    private int _cachedThinBorderXfId = -1;

    public SpreadsheetStylesRegistry(string defaultFontName, double defaultFontSizePt)
    {
        _defaultFontName = defaultFontName;
        _defaultFontSizePt = defaultFontSizePt;

        RegisterFont(new FontKey(_defaultFontName, _defaultFontSizePt, false, false, false, null));
        RegisterBorder(new BorderKey(
            ExcelBorderStyle.None, DocumentFluentPalette.StrokeStrong,
            ExcelBorderStyle.None, DocumentFluentPalette.StrokeStrong,
            ExcelBorderStyle.None, DocumentFluentPalette.StrokeStrong,
            ExcelBorderStyle.None, DocumentFluentPalette.StrokeStrong));

        // xf 0 = default Normal style
        RegisterXf(new XfKey(0, 0, 0, 0, null, null, false));
    }

    public int ResolveHeaderPresetStyleIndex(string fillHex, string fontHex, string borderHex, string? columnNumberFormat)
    {
        int numFmtId = ResolveNumFmtId(columnNumberFormat);
        int fontId = RegisterFont(new FontKey(_defaultFontName, _defaultFontSizePt, true, false, false, fontHex));
        int fillId = RegisterSolidFill(fillHex);
        int borderId = RegisterBorder(new BorderKey(
            ExcelBorderStyle.Thin, borderHex,
            ExcelBorderStyle.Thin, borderHex,
            ExcelBorderStyle.Thin, borderHex,
            ExcelBorderStyle.Thin, borderHex));
        return RegisterXf(new XfKey(numFmtId, fontId, fillId, borderId, null, VerticalAlignment.Middle, false));
    }

    public int ResolveDataRowPresetStyleIndex(string borderHex, string? numberFormat)
    {
        if (numberFormat is null && _cachedThinBorderXfId >= 0 &&
            string.Equals(_cachedThinBorderHex, borderHex, StringComparison.Ordinal))
        {
            return _cachedThinBorderXfId;
        }

        int numFmtId = ResolveNumFmtId(numberFormat);
        int borderId = RegisterBorder(new BorderKey(
            ExcelBorderStyle.Thin, borderHex,
            ExcelBorderStyle.Thin, borderHex,
            ExcelBorderStyle.Thin, borderHex,
            ExcelBorderStyle.Thin, borderHex));
        int xfId = RegisterXf(new XfKey(numFmtId, 0, 0, borderId, null, null, false));
        if (numberFormat is null)
        {
            _cachedThinBorderHex = borderHex;
            _cachedThinBorderXfId = xfId;
        }
        return xfId;
    }

    public int ResolveStyleIndex(SpreadsheetCellBuilder cell, string? columnNumberFormat, bool underline = false)
    {
        if (columnNumberFormat is null && !underline && cell.IsUniformThinBorderOnly)
        {
            return ResolveDataRowPresetStyleIndex(cell.TopBorderColorHex, null);
        }

        NamedCellStyleEntry? namedStyle = ResolveNamedStyleEntry(cell.NamedStyleNameValue);
        int styleXfId = namedStyle?.StyleXfId ?? 0;

        int numFmtId;
        if (cell.NumberFormatCode is not null)
        {
            numFmtId = ResolveNumFmtId(cell.NumberFormatCode);
        }
        else if (namedStyle is not null && namedStyle.NumFmtId != 0)
        {
            numFmtId = namedStyle.NumFmtId;
        }
        else
        {
            numFmtId = ResolveNumFmtId(columnNumberFormat);
        }

        bool hasCellFontOverride =
            underline ||
            !string.IsNullOrWhiteSpace(cell.FontNameValue) ||
            cell.FontSizePtValue.HasValue ||
            cell.IsBold.HasValue ||
            cell.IsItalic.HasValue ||
            cell.IsUnderline.HasValue ||
            !string.IsNullOrEmpty(cell.FontColorHex) ||
            cell.IsStrike.HasValue ||
            cell.FontVerticalAlignValue.HasValue ||
            cell.FontSchemeValue.HasValue;

        int fontId;
        if (!hasCellFontOverride && namedStyle is not null)
        {
            fontId = namedStyle.FontId;
        }
        else
        {
            FontKey baseFont = namedStyle is not null ? _fonts[namedStyle.FontId] : default;
            string fontName = !string.IsNullOrWhiteSpace(cell.FontNameValue)
                ? cell.FontNameValue!
                : (namedStyle is not null ? baseFont.Name : _defaultFontName);
            double fontSize = cell.FontSizePtValue ?? (namedStyle is not null ? baseFont.SizePt : _defaultFontSizePt);
            fontId = RegisterFont(new FontKey(
                fontName,
                fontSize,
                cell.IsBold ?? (namedStyle is not null && baseFont.Bold),
                cell.IsItalic ?? (namedStyle is not null && baseFont.Italic),
                underline || (cell.IsUnderline ?? (namedStyle is not null && baseFont.Underline)),
                !string.IsNullOrEmpty(cell.FontColorHex) ? cell.FontColorHex : (namedStyle is not null ? baseFont.ColorHex : null),
                cell.IsStrike ?? (namedStyle is not null && baseFont.Strike),
                cell.FontVerticalAlignValue ?? (namedStyle is not null ? baseFont.VerticalAlign : null),
                cell.FontSchemeValue ?? (namedStyle is not null ? baseFont.Scheme : null)));
        }

        bool hasCellFillOverride =
            cell.GradientFillValue is { Stops.Count: >= 2 } ||
            cell.FillPatternTypeValue.HasValue ||
            !string.IsNullOrEmpty(cell.FillColorHex);

        int fillId = hasCellFillOverride
            ? ResolveCellFillId(cell)
            : (namedStyle?.FillId ?? 0);

        bool hasCellBorderOverride =
            cell.LeftBorderStyle != ExcelBorderStyle.None ||
            cell.RightBorderStyle != ExcelBorderStyle.None ||
            cell.TopBorderStyle != ExcelBorderStyle.None ||
            cell.BottomBorderStyle != ExcelBorderStyle.None ||
            cell.DiagonalBorderStyle != ExcelBorderStyle.None;

        int borderId = !hasCellBorderOverride && namedStyle is not null
            ? namedStyle.BorderId
            : RegisterBorder(new BorderKey(
                cell.LeftBorderStyle, cell.LeftBorderStyle == ExcelBorderStyle.None ? DocumentFluentPalette.StrokeStrong : cell.LeftBorderColorHex,
                cell.RightBorderStyle, cell.RightBorderStyle == ExcelBorderStyle.None ? DocumentFluentPalette.StrokeStrong : cell.RightBorderColorHex,
                cell.TopBorderStyle, cell.TopBorderStyle == ExcelBorderStyle.None ? DocumentFluentPalette.StrokeStrong : cell.TopBorderColorHex,
                cell.BottomBorderStyle, cell.BottomBorderStyle == ExcelBorderStyle.None ? DocumentFluentPalette.StrokeStrong : cell.BottomBorderColorHex,
                cell.DiagonalBorderStyle, cell.DiagonalBorderStyle == ExcelBorderStyle.None ? string.Empty : cell.DiagonalBorderColorHex,
                cell.DiagonalUpValue, cell.DiagonalDownValue));

        var key = new XfKey(
            numFmtId,
            fontId,
            fillId,
            borderId,
            cell.HAlignment,
            cell.VAlignment,
            cell.WrapTextValue ?? false,
            cell.TextRotationValue,
            cell.IndentValue,
            cell.ShrinkToFitValue ?? false,
            cell.IsLockedValue,
            cell.IsFormulaHiddenValue,
            cell.ReadingOrderValue,
            styleXfId);

        return RegisterXf(key);
    }

    internal void WriteStylesXmlUtf8(
        ref SpreadsheetUtf8BufferWriter w,
        string defaultTableStyle = "TableStyleMedium2",
        string defaultPivotStyle = "PivotStyleLight16")
    {
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"u8);

        if (_customNumFmts.Count > 0)
        {
            w.WriteRaw("<numFmts count=\""u8);
            w.WriteInt32(_customNumFmts.Count);
            w.WriteRaw("\">"u8);
            for (int i = 0; i < _customNumFmts.Count; i++)
            {
                (int id, string code) = _customNumFmts[i];
                w.WriteRaw("<numFmt numFmtId=\""u8);
                w.WriteInt32(id);
                w.WriteRaw("\" formatCode=\""u8);
                w.WriteXmlEscapedAttr(code.AsSpan());
                w.WriteRaw("\"/>"u8);
            }
            w.WriteRaw("</numFmts>"u8);
        }

        w.WriteRaw("<fonts count=\""u8);
        w.WriteInt32(_fonts.Count);
        w.WriteRaw("\">"u8);
        for (int i = 0; i < _fonts.Count; i++)
        {
            FontKey f = _fonts[i];
            w.WriteRaw("<font>"u8);
            if (f.Bold) w.WriteRaw("<b/>"u8);
            if (f.Italic) w.WriteRaw("<i/>"u8);
            if (f.Strike) w.WriteRaw("<strike/>"u8);
            if (f.Underline) w.WriteRaw("<u/>"u8);
            if (f.VerticalAlign.HasValue)
            {
                w.WriteRaw("<vertAlign val=\""u8);
                w.WriteRaw(GetFontVerticalAlignUtf8(f.VerticalAlign.Value));
                w.WriteRaw("\"/>"u8);
            }
            w.WriteRaw("<sz val=\""u8);
            w.WriteDoubleGeneral(f.SizePt);
            w.WriteRaw("\"/>"u8);
            if (!string.IsNullOrEmpty(f.ColorHex))
            {
                w.WriteRaw("<color rgb=\""u8);
                w.WriteXmlEscapedAttr(SpreadsheetCellBuilder.NormalizeArgbHexFast(f.ColorHex).AsSpan());
                w.WriteRaw("\"/>"u8);
            }
            else
            {
                w.WriteRaw("<color theme=\"1\"/>"u8);
            }
            w.WriteRaw("<name val=\""u8);
            w.WriteXmlEscapedAttr(f.Name.AsSpan());
            w.WriteRaw("\"/>"u8);
            if (f.Scheme.HasValue)
            {
                w.WriteRaw("<scheme val=\""u8);
                w.WriteRaw(GetFontSchemeUtf8(f.Scheme.Value));
                w.WriteRaw("\"/>"u8);
            }
            w.WriteRaw("</font>"u8);
        }
        w.WriteRaw("</fonts>"u8);

        w.WriteRaw("<fills count=\""u8);
        w.WriteInt32(2 + _fills.Count);
        w.WriteRaw("\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>"u8);
        for (int i = 0; i < _fills.Count; i++)
        {
            WriteFillEntryUtf8(ref w, _fills[i]);
        }
        w.WriteRaw("</fills>"u8);

        w.WriteRaw("<borders count=\""u8);
        w.WriteInt32(_borders.Count);
        w.WriteRaw("\">"u8);
        for (int i = 0; i < _borders.Count; i++)
        {
            BorderKey b = _borders[i];
            w.WriteRaw("<border"u8);
            if (b.DiagonalUp) w.WriteRaw(" diagonalUp=\"1\""u8);
            if (b.DiagonalDown) w.WriteRaw(" diagonalDown=\"1\""u8);
            w.WriteByte((byte)'>');
            WriteBorderEdgeUtf8(ref w, "left"u8, b.LeftStyle, b.LeftColor);
            WriteBorderEdgeUtf8(ref w, "right"u8, b.RightStyle, b.RightColor);
            WriteBorderEdgeUtf8(ref w, "top"u8, b.TopStyle, b.TopColor);
            WriteBorderEdgeUtf8(ref w, "bottom"u8, b.BottomStyle, b.BottomColor);
            WriteBorderEdgeUtf8(ref w, "diagonal"u8, b.DiagonalStyle, b.DiagonalColor);
            w.WriteRaw("</border>"u8);
        }
        w.WriteRaw("</borders>"u8);

        WriteCellStyleXfsUtf8(ref w);

        w.WriteRaw("<cellXfs count=\""u8);
        w.WriteInt32(_xfs.Count);
        w.WriteRaw("\">"u8);
        for (int i = 0; i < _xfs.Count; i++)
        {
            XfKey xf = _xfs[i];
            w.WriteRaw("<xf numFmtId=\""u8);
            w.WriteInt32(xf.NumFmtId);
            w.WriteRaw("\" fontId=\""u8);
            w.WriteInt32(xf.FontId);
            w.WriteRaw("\" fillId=\""u8);
            w.WriteInt32(xf.FillId);
            w.WriteRaw("\" borderId=\""u8);
            w.WriteInt32(xf.BorderId);
            w.WriteRaw("\" xfId=\""u8);
            w.WriteInt32(xf.StyleXfId);
            w.WriteByte((byte)'"');

            if (xf.NumFmtId != 0) w.WriteRaw(" applyNumberFormat=\"1\""u8);
            if (xf.FontId != 0) w.WriteRaw(" applyFont=\"1\""u8);
            if (xf.FillId != 0) w.WriteRaw(" applyFill=\"1\""u8);
            if (xf.BorderId != 0) w.WriteRaw(" applyBorder=\"1\""u8);

            bool hasAlign = xf.HAlign.HasValue || xf.VAlign.HasValue || xf.WrapText ||
                            xf.TextRotation.HasValue || xf.Indent.HasValue || xf.ShrinkToFit || xf.ReadingOrder.HasValue;
            bool hasProt = xf.Locked.HasValue || xf.HiddenFormula.HasValue;

            if (hasAlign) w.WriteRaw(" applyAlignment=\"1\""u8);
            if (hasProt) w.WriteRaw(" applyProtection=\"1\""u8);

            if (hasAlign || hasProt)
            {
                w.WriteRaw(">"u8);
                if (hasAlign)
                {
                    w.WriteRaw("<alignment"u8);
                    if (xf.HAlign.HasValue)
                    {
                        w.WriteRaw(xf.HAlign.Value switch
                        {
                            TextAlignment.Center => " horizontal=\"center\""u8,
                            TextAlignment.Right => " horizontal=\"right\""u8,
                            TextAlignment.Justify => " horizontal=\"justify\""u8,
                            _ => " horizontal=\"left\""u8
                        });
                    }
                    if (xf.VAlign.HasValue)
                    {
                        w.WriteRaw(xf.VAlign.Value switch
                        {
                            VerticalAlignment.Middle => " vertical=\"center\""u8,
                            VerticalAlignment.Bottom => " vertical=\"bottom\""u8,
                            _ => " vertical=\"top\""u8
                        });
                    }
                    if (xf.TextRotation.HasValue)
                    {
                        w.WriteRaw(" textRotation=\""u8);
                        w.WriteInt32(xf.TextRotation.Value);
                        w.WriteByte((byte)'"');
                    }
                    if (xf.WrapText) w.WriteRaw(" wrapText=\"1\""u8);
                    if (xf.Indent.HasValue)
                    {
                        w.WriteRaw(" indent=\""u8);
                        w.WriteInt32(xf.Indent.Value);
                        w.WriteByte((byte)'"');
                    }
                    if (xf.ShrinkToFit) w.WriteRaw(" shrinkToFit=\"1\""u8);
                    if (xf.ReadingOrder.HasValue)
                    {
                        w.WriteRaw(" readingOrder=\""u8);
                        w.WriteInt32((int)xf.ReadingOrder.Value);
                        w.WriteByte((byte)'"');
                    }
                    w.WriteRaw("/>"u8);
                }

                if (hasProt)
                {
                    w.WriteRaw("<protection"u8);
                    if (xf.Locked.HasValue)
                    {
                        w.WriteRaw(xf.Locked.Value ? " locked=\"1\""u8 : " locked=\"0\""u8);
                    }
                    if (xf.HiddenFormula.HasValue)
                    {
                        w.WriteRaw(xf.HiddenFormula.Value ? " hidden=\"1\""u8 : " hidden=\"0\""u8);
                    }
                    w.WriteRaw("/>"u8);
                }

                w.WriteRaw("</xf>"u8);
            }
            else
            {
                w.WriteRaw("/>"u8);
            }
        }
        w.WriteRaw("</cellXfs>"u8);

        WriteCellStylesUtf8(ref w);

        if (_dxfs.Count == 0)
        {
            w.WriteRaw("<dxfs count=\"0\"/>"u8);
        }
        else
        {
            w.WriteRaw("<dxfs count=\""u8);
            w.WriteInt32(_dxfs.Count);
            w.WriteRaw("\">"u8);
            for (int i = 0; i < _dxfs.Count; i++)
            {
                DxfStyleDefinition d = _dxfs[i];
                w.WriteRaw("<dxf>"u8);
                if (d.Bold || d.Italic || !string.IsNullOrEmpty(d.FontColorHex))
                {
                    w.WriteRaw("<font>"u8);
                    if (d.Bold) w.WriteRaw("<b/>"u8);
                    if (d.Italic) w.WriteRaw("<i/>"u8);
                    if (!string.IsNullOrEmpty(d.FontColorHex))
                    {
                        w.WriteRaw("<color rgb=\""u8);
                        w.WriteXmlEscapedAttr(d.FontColorHex.AsSpan());
                        w.WriteRaw("\"/>"u8);
                    }
                    w.WriteRaw("</font>"u8);
                }
                if (!string.IsNullOrEmpty(d.FillColorHex))
                {
                    w.WriteRaw("<fill><patternFill patternType=\"solid\"><fgColor rgb=\""u8);
                    w.WriteXmlEscapedAttr(d.FillColorHex.AsSpan());
                    w.WriteRaw("\"/><bgColor rgb=\""u8);
                    w.WriteXmlEscapedAttr(d.FillColorHex.AsSpan());
                    w.WriteRaw("\"/></patternFill></fill>"u8);
                }
                w.WriteRaw("</dxf>"u8);
            }
            w.WriteRaw("</dxfs>"u8);
        }

        WriteTableStylesUtf8(ref w, defaultTableStyle, defaultPivotStyle);
        w.WriteRaw("</styleSheet>"u8);
    }

    private static void WriteBorderEdgeUtf8(
        ref SpreadsheetUtf8BufferWriter w,
        ReadOnlySpan<byte> nameUtf8,
        ExcelBorderStyle style,
        string colorHex)
    {
        if (style == ExcelBorderStyle.None)
        {
            w.WriteByte((byte)'<');
            w.WriteRaw(nameUtf8);
            w.WriteRaw("/>"u8);
            return;
        }

        w.WriteByte((byte)'<');
        w.WriteRaw(nameUtf8);
        w.WriteRaw(" style=\""u8);
        w.WriteRaw(GetBorderStyleUtf8(style));
        w.WriteRaw("\"><color rgb=\""u8);
        w.WriteXmlEscapedAttr(SpreadsheetCellBuilder.NormalizeArgbHexFast(colorHex).AsSpan());
        w.WriteRaw("\"/></"u8);
        w.WriteRaw(nameUtf8);
        w.WriteByte((byte)'>');
    }

    public XDocument BuildStylesXml()
    {
        var root = new XElement(S + "styleSheet",
            new XAttribute(XNamespace.Xmlns + "x", S.NamespaceName));

        if (_customNumFmts.Count > 0)
        {
            var numFmts = new XElement(S + "numFmts",
                new XAttribute("count", _customNumFmts.Count.ToString(CultureInfo.InvariantCulture)));
            foreach ((int id, string code) in _customNumFmts)
            {
                numFmts.Add(new XElement(S + "numFmt",
                    new XAttribute("numFmtId", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("formatCode", code)));
            }
            root.Add(numFmts);
        }

        var fonts = new XElement(S + "fonts",
            new XAttribute("count", _fonts.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (FontKey f in _fonts)
        {
            var fe = new XElement(S + "font");
            if (f.Bold) fe.Add(new XElement(S + "b"));
            if (f.Italic) fe.Add(new XElement(S + "i"));
            if (f.Strike) fe.Add(new XElement(S + "strike"));
            if (f.Underline) fe.Add(new XElement(S + "u"));
            if (f.VerticalAlign.HasValue) fe.Add(new XElement(S + "vertAlign", new XAttribute("val", GetFontVerticalAlignString(f.VerticalAlign.Value))));
            fe.Add(new XElement(S + "sz", new XAttribute("val", f.SizePt.ToString("G", CultureInfo.InvariantCulture))));
            if (!string.IsNullOrEmpty(f.ColorHex))
            {
                fe.Add(new XElement(S + "color", new XAttribute("rgb", SpreadsheetCellBuilder.NormalizeArgbHexFast(f.ColorHex))));
            }
            else
            {
                fe.Add(new XElement(S + "color", new XAttribute("theme", "1")));
            }
            fe.Add(new XElement(S + "name", new XAttribute("val", f.Name)));
            if (f.Scheme.HasValue) fe.Add(new XElement(S + "scheme", new XAttribute("val", GetFontSchemeString(f.Scheme.Value))));
            fonts.Add(fe);
        }
        root.Add(fonts);

        // ECMA-376 requires fills[0]=none and fills[1]=gray125; custom fills start at index 2.
        var fills = new XElement(S + "fills",
            new XAttribute("count", (2 + _fills.Count).ToString(CultureInfo.InvariantCulture)),
            new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "none"))),
            new XElement(S + "fill", new XElement(S + "patternFill", new XAttribute("patternType", "gray125"))));
        foreach (FillEntry fill in _fills)
        {
            fills.Add(BuildFillEntryElement(fill));
        }
        root.Add(fills);

        var borders = new XElement(S + "borders",
            new XAttribute("count", _borders.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (BorderKey b in _borders)
        {
            var bEl = new XElement(S + "border");
            if (b.DiagonalUp) bEl.Add(new XAttribute("diagonalUp", "1"));
            if (b.DiagonalDown) bEl.Add(new XAttribute("diagonalDown", "1"));
            bEl.Add(
                BuildBorderEdge("left", b.LeftStyle, b.LeftColor),
                BuildBorderEdge("right", b.RightStyle, b.RightColor),
                BuildBorderEdge("top", b.TopStyle, b.TopColor),
                BuildBorderEdge("bottom", b.BottomStyle, b.BottomColor),
                BuildBorderEdge("diagonal", b.DiagonalStyle, b.DiagonalColor));
            borders.Add(bEl);
        }
        root.Add(borders);

        root.Add(BuildCellStyleXfsElement());

        var cellXfs = new XElement(S + "cellXfs",
            new XAttribute("count", _xfs.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (XfKey xf in _xfs)
        {
            var xe = new XElement(S + "xf",
                new XAttribute("numFmtId", xf.NumFmtId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("fontId", xf.FontId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("fillId", xf.FillId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("borderId", xf.BorderId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("xfId", xf.StyleXfId.ToString(CultureInfo.InvariantCulture)));

            if (xf.NumFmtId != 0) xe.Add(new XAttribute("applyNumberFormat", "1"));
            if (xf.FontId != 0) xe.Add(new XAttribute("applyFont", "1"));
            if (xf.FillId != 0) xe.Add(new XAttribute("applyFill", "1"));
            if (xf.BorderId != 0) xe.Add(new XAttribute("applyBorder", "1"));

            bool hasAlign = xf.HAlign.HasValue || xf.VAlign.HasValue || xf.WrapText ||
                            xf.TextRotation.HasValue || xf.Indent.HasValue || xf.ShrinkToFit || xf.ReadingOrder.HasValue;
            bool hasProt = xf.Locked.HasValue || xf.HiddenFormula.HasValue;

            if (hasAlign)
            {
                xe.Add(new XAttribute("applyAlignment", "1"));
                var align = new XElement(S + "alignment");
                if (xf.HAlign.HasValue)
                {
                    align.Add(new XAttribute("horizontal", xf.HAlign.Value switch
                    {
                        TextAlignment.Center => "center",
                        TextAlignment.Right => "right",
                        TextAlignment.Justify => "justify",
                        _ => "left"
                    }));
                }
                if (xf.VAlign.HasValue)
                {
                    align.Add(new XAttribute("vertical", xf.VAlign.Value switch
                    {
                        VerticalAlignment.Middle => "center",
                        VerticalAlignment.Bottom => "bottom",
                        _ => "top"
                    }));
                }
                if (xf.TextRotation.HasValue)
                {
                    align.Add(new XAttribute("textRotation", xf.TextRotation.Value.ToString(CultureInfo.InvariantCulture)));
                }
                if (xf.WrapText)
                {
                    align.Add(new XAttribute("wrapText", "1"));
                }
                if (xf.Indent.HasValue)
                {
                    align.Add(new XAttribute("indent", xf.Indent.Value.ToString(CultureInfo.InvariantCulture)));
                }
                if (xf.ShrinkToFit)
                {
                    align.Add(new XAttribute("shrinkToFit", "1"));
                }
                if (xf.ReadingOrder.HasValue)
                {
                    align.Add(new XAttribute("readingOrder", ((int)xf.ReadingOrder.Value).ToString(CultureInfo.InvariantCulture)));
                }
                xe.Add(align);
            }

            if (hasProt)
            {
                xe.Add(new XAttribute("applyProtection", "1"));
                var prot = new XElement(S + "protection");
                if (xf.Locked.HasValue) prot.Add(new XAttribute("locked", xf.Locked.Value ? "1" : "0"));
                if (xf.HiddenFormula.HasValue) prot.Add(new XAttribute("hidden", xf.HiddenFormula.Value ? "1" : "0"));
                xe.Add(prot);
            }

            cellXfs.Add(xe);
        }
        root.Add(cellXfs);

        root.Add(BuildCellStylesElement());
        root.Add(BuildDxfsElement());
        root.Add(BuildTableStylesElement("TableStyleMedium2", "PivotStyleLight16"));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal int ResolveNumFmtId(string? formatCode)
    {
        if (string.IsNullOrWhiteSpace(formatCode) || string.Equals(formatCode, "General", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        int? builtin = formatCode switch
        {
            "0" => 1,
            "0.00" => 2,
            "#,##0" => 3,
            "#,##0.00" => 4,
            "0%" => 9,
            "0.00%" => 10,
            _ => null
        };
        if (builtin.HasValue)
        {
            return builtin.Value;
        }

        formatCode = NormalizeExcelFormatCode(formatCode);

        if (!_customNumFmtIds.TryGetValue(formatCode, out int id))
        {
            id = _nextNumFmtId++;
            _customNumFmtIds[formatCode] = id;
            _customNumFmts.Add((id, formatCode));
        }
        return id;
    }

    internal static string NormalizeExcelFormatCode(string formatCode)
    {
        if (string.IsNullOrEmpty(formatCode))
        {
            return formatCode;
        }

        var sb = new StringBuilder(formatCode.Length + 8);
        int i = 0;
        int len = formatCode.Length;

        while (i < len)
        {
            char c = formatCode[i];

            if (c == '"')
            {
                int start = i++;
                while (i < len && formatCode[i] != '"')
                {
                    i++;
                }
                if (i < len)
                {
                    i++;
                }
                sb.Append(formatCode, start, i - start);
                continue;
            }

            if (c == '[')
            {
                int start = i++;
                while (i < len && formatCode[i] != ']')
                {
                    i++;
                }
                if (i < len)
                {
                    i++;
                }
                sb.Append(formatCode, start, i - start);
                continue;
            }

            if (c is '\\' or '_' or '*')
            {
                sb.Append(c);
                i++;
                if (i < len)
                {
                    sb.Append(formatCode[i]);
                    i++;
                }
                continue;
            }

            if (char.IsLetter(c) && !char.IsAsciiLetter(c))
            {
                int start = i++;
                while (i < len && char.IsLetter(formatCode[i]) && !char.IsAsciiLetter(formatCode[i]))
                {
                    i++;
                }
                if (i < len && IsExtraCurrencySymbol(formatCode[i]))
                {
                    i++;
                }
                AppendQuotedToken(sb, formatCode.AsSpan(start, i - start));
                continue;
            }

            if (char.IsAsciiLetter(c))
            {
                int start = i++;
                while (i < len && char.IsAsciiLetter(formatCode[i]))
                {
                    i++;
                }

                bool hasTrailingCurrency = false;
                if (i < len && IsExtraCurrencySymbol(formatCode[i]))
                {
                    hasTrailingCurrency = true;
                    i++;
                }

                ReadOnlySpan<char> token = formatCode.AsSpan(start, i - start);
                if (IsValidUnquotedExcelToken(formatCode, start, i, token, hasTrailingCurrency))
                {
                    sb.Append(token);
                }
                else
                {
                    AppendQuotedToken(sb, token);
                }
                continue;
            }

            if (c is '¥' or '€' or '£' or '₩')
            {
                AppendQuotedToken(sb, formatCode.AsSpan(i, 1));
                i++;
                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    private static bool IsExtraCurrencySymbol(char c) => c is '$' or '¥' or '€' or '£' or '₩';

    private static bool IsValidUnquotedExcelToken(
        string full,
        int start,
        int end,
        ReadOnlySpan<char> token,
        bool hasTrailingCurrency)
    {
        if (hasTrailingCurrency)
        {
            return false;
        }

        if (token.Equals("General", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if ((token.Equals("AM", StringComparison.OrdinalIgnoreCase) ||
             token.Equals("PM", StringComparison.OrdinalIgnoreCase) ||
             token.Equals("A", StringComparison.OrdinalIgnoreCase) ||
             token.Equals("P", StringComparison.OrdinalIgnoreCase)) &&
            ((start > 0 && full[start - 1] == '/') || (end < full.Length && full[end] == '/')))
        {
            return true;
        }

        if (token.Equals("E", StringComparison.OrdinalIgnoreCase) &&
            end < full.Length &&
            full[end] is '+' or '-')
        {
            return true;
        }

        for (int k = 0; k < token.Length; k++)
        {
            char lower = char.ToLowerInvariant(token[k]);
            if (lower is not ('y' or 'm' or 'd' or 'h' or 's' or 'e' or 'g'))
            {
                return false;
            }
        }

        return true;
    }

    private static void AppendQuotedToken(StringBuilder sb, ReadOnlySpan<char> token)
    {
        sb.Append('"').Append(token).Append('"');
    }

    private int RegisterFont(FontKey key)
    {
        if (!_fontIds.TryGetValue(key, out int id))
        {
            id = _fonts.Count;
            _fonts.Add(key);
            _fontIds[key] = id;
        }
        return id;
    }

    private int RegisterSolidFill(string hex) =>
        RegisterPatternFill(ExcelPatternFillType.Solid, hex, null);

    private int RegisterBorder(BorderKey key)
    {
        if (!_borderIds.TryGetValue(key, out int id))
        {
            id = _borders.Count;
            _borders.Add(key);
            _borderIds[key] = id;
        }
        return id;
    }

    private int RegisterXf(XfKey key)
    {
        if (!_xfIds.TryGetValue(key, out int id))
        {
            id = _xfs.Count;
            _xfs.Add(key);
            _xfIds[key] = id;
        }
        return id;
    }

    private static XElement BuildBorderEdge(string name, ExcelBorderStyle style, string colorHex)
    {
        var edge = new XElement(S + name);
        if (style == ExcelBorderStyle.None)
        {
            return edge;
        }

        edge.Add(new XAttribute("style", GetBorderStyleString(style)));
        edge.Add(new XElement(S + "color", new XAttribute("rgb", SpreadsheetCellBuilder.NormalizeArgbHexFast(colorHex))));
        return edge;
    }

    public int RegisterDxf(DxfStyleDefinition dxf)
    {
        var normalized = new DxfStyleDefinition(
            string.IsNullOrWhiteSpace(dxf.FillColorHex) ? null : SpreadsheetCellBuilder.NormalizeArgbHexFast(dxf.FillColorHex),
            string.IsNullOrWhiteSpace(dxf.FontColorHex) ? null : SpreadsheetCellBuilder.NormalizeArgbHexFast(dxf.FontColorHex),
            dxf.Bold,
            dxf.Italic);
        if (!_dxfIds.TryGetValue(normalized, out int id))
        {
            id = _dxfs.Count;
            _dxfs.Add(normalized);
            _dxfIds[normalized] = id;
        }
        return id;
    }

    private XElement BuildDxfsElement()
    {
        var dxfsEl = new XElement(S + "dxfs",
            new XAttribute("count", _dxfs.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (DxfStyleDefinition d in _dxfs)
        {
            var dxfEl = new XElement(S + "dxf");
            if (d.Bold || d.Italic || !string.IsNullOrEmpty(d.FontColorHex))
            {
                var fontEl = new XElement(S + "font");
                if (d.Bold) fontEl.Add(new XElement(S + "b"));
                if (d.Italic) fontEl.Add(new XElement(S + "i"));
                if (!string.IsNullOrEmpty(d.FontColorHex))
                {
                    fontEl.Add(new XElement(S + "color", new XAttribute("rgb", d.FontColorHex)));
                }
                dxfEl.Add(fontEl);
            }

            if (!string.IsNullOrEmpty(d.FillColorHex))
            {
                dxfEl.Add(new XElement(S + "fill",
                    new XElement(S + "patternFill",
                        new XAttribute("patternType", "solid"),
                        new XElement(S + "fgColor", new XAttribute("rgb", d.FillColorHex)),
                        new XElement(S + "bgColor", new XAttribute("rgb", d.FillColorHex)))));
            }

            dxfsEl.Add(dxfEl);
        }
        return dxfsEl;
    }

    private readonly record struct FontKey(
        string Name,
        double SizePt,
        bool Bold,
        bool Italic,
        bool Underline,
        string? ColorHex,
        bool Strike = false,
        ExcelFontVerticalAlign? VerticalAlign = null,
        ExcelFontScheme? Scheme = null);

    private readonly record struct BorderKey(
        ExcelBorderStyle LeftStyle, string LeftColor,
        ExcelBorderStyle RightStyle, string RightColor,
        ExcelBorderStyle TopStyle, string TopColor,
        ExcelBorderStyle BottomStyle, string BottomColor,
        ExcelBorderStyle DiagonalStyle = ExcelBorderStyle.None, string DiagonalColor = "",
        bool DiagonalUp = false, bool DiagonalDown = false);

    private readonly record struct XfKey(
        int NumFmtId,
        int FontId,
        int FillId,
        int BorderId,
        TextAlignment? HAlign,
        VerticalAlignment? VAlign,
        bool WrapText,
        int? TextRotation = null,
        int? Indent = null,
        bool ShrinkToFit = false,
        bool? Locked = null,
        bool? HiddenFormula = null,
        ExcelReadingOrder? ReadingOrder = null,
        int StyleXfId = 0);
}
