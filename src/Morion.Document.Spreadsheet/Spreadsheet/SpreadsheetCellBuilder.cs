using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

internal enum SpreadsheetCellValueKind
{
    Empty = 0,
    Text = 1,
    Number = 2,
    Boolean = 3,
    Formula = 4,
    RichText = 5
}

/// <summary>
/// Fluent builder for an individual worksheet cell's value, formula, and formatting.
/// </summary>
public sealed class SpreadsheetCellBuilder
{
    private bool _hasNonBorderStyle;

    internal SpreadsheetCellValueKind ValueKind { get; private set; } = SpreadsheetCellValueKind.Empty;
    internal string? StringValue { get; private set; }
    internal double NumericValue { get; private set; }
    internal long ExactInt64Value { get; private set; }
    internal bool HasExactInt64 { get; private set; }
    internal string? ExactNumericText { get; private set; }
    internal bool BoolValue { get; private set; }
    internal string? FormulaText { get; private set; }
    internal bool IsDynamicArrayFormula { get; private set; }
    internal IReadOnlyList<ExcelRichTextRun>? RichTextRuns { get; private set; }
    internal DateTime? RawDateValue { get; private set; }

    internal bool? IsBold { get; private set; }
    internal bool? IsItalic { get; private set; }
    internal bool? IsStrike { get; private set; }
    internal bool? IsUnderline { get; private set; }
    internal double? FontSizePtValue { get; private set; }
    internal string? FontNameValue { get; private set; }
    internal string? FontColorHex { get; private set; }
    internal ExcelFontVerticalAlign? FontVerticalAlignValue { get; private set; }
    internal ExcelFontScheme? FontSchemeValue { get; private set; }
    internal string? FillColorHex { get; private set; }
    internal ExcelPatternFillType? FillPatternTypeValue { get; private set; }
    internal string? FillBackgroundColorHex { get; private set; }
    internal ExcelGradientFillOptions? GradientFillValue { get; private set; }
    internal TextAlignment? HAlignment { get; private set; }
    internal VerticalAlignment? VAlignment { get; private set; }
    internal bool? WrapTextValue { get; private set; }
    internal int? TextRotationValue { get; private set; }
    internal int? IndentValue { get; private set; }
    internal bool? ShrinkToFitValue { get; private set; }
    internal ExcelReadingOrder? ReadingOrderValue { get; private set; }
    internal bool? IsLockedValue { get; private set; }
    internal bool? IsFormulaHiddenValue { get; private set; }
    internal string? NumberFormatCode { get; private set; }
    internal string? NamedStyleNameValue { get; private set; }
    internal int? RichValueMetadataIndex { get; private set; }

    internal ExcelBorderStyle TopBorderStyle { get; private set; }
    internal string TopBorderColorHex { get; private set; } = DocumentFluentPalette.StrokeStrong;
    internal ExcelBorderStyle BottomBorderStyle { get; private set; }
    internal string BottomBorderColorHex { get; private set; } = DocumentFluentPalette.StrokeStrong;
    internal ExcelBorderStyle LeftBorderStyle { get; private set; }
    internal string LeftBorderColorHex { get; private set; } = DocumentFluentPalette.StrokeStrong;
    internal ExcelBorderStyle RightBorderStyle { get; private set; }
    internal string RightBorderColorHex { get; private set; } = DocumentFluentPalette.StrokeStrong;
    internal ExcelBorderStyle DiagonalBorderStyle { get; private set; }
    internal string DiagonalBorderColorHex { get; private set; } = DocumentFluentPalette.StrokeStrong;
    internal bool DiagonalUpValue { get; private set; }
    internal bool DiagonalDownValue { get; private set; }

    internal bool IsUniformThinBorderOnly =>
        !_hasNonBorderStyle &&
        NumberFormatCode is null &&
        TopBorderStyle == ExcelBorderStyle.Thin &&
        BottomBorderStyle == ExcelBorderStyle.Thin &&
        LeftBorderStyle == ExcelBorderStyle.Thin &&
        RightBorderStyle == ExcelBorderStyle.Thin &&
        DiagonalBorderStyle == ExcelBorderStyle.None &&
        string.Equals(TopBorderColorHex, BottomBorderColorHex, StringComparison.Ordinal) &&
        string.Equals(TopBorderColorHex, LeftBorderColorHex, StringComparison.Ordinal) &&
        string.Equals(TopBorderColorHex, RightBorderColorHex, StringComparison.Ordinal);

    internal string? ResolveExactNumericText() =>
        ExactNumericText ?? (HasExactInt64 ? ExactInt64Value.ToString(CultureInfo.InvariantCulture) : null);

    /// <summary>Performs the text operation.</summary>
    public SpreadsheetCellBuilder Text(string? value)
    {
        ValueKind = SpreadsheetCellValueKind.Text;
        StringValue = value ?? string.Empty;
        HasExactInt64 = false;
        ExactNumericText = null;
        RawDateValue = null;
        return this;
    }

    /// <summary>Performs the number operation.</summary>
    public SpreadsheetCellBuilder Number(double value)
    {
        ValueKind = SpreadsheetCellValueKind.Number;
        NumericValue = value;
        HasExactInt64 = false;
        ExactNumericText = null;
        RawDateValue = null;
        return this;
    }

    /// <summary>Performs the integer operation.</summary>
    public SpreadsheetCellBuilder Integer(long value)
    {
        ValueKind = SpreadsheetCellValueKind.Number;
        NumericValue = value;
        ExactInt64Value = value;
        HasExactInt64 = true;
        ExactNumericText = null;
        RawDateValue = null;
        return this;
    }

    /// <summary>Performs the boolean operation.</summary>
    public SpreadsheetCellBuilder Boolean(bool value)
    {
        ValueKind = SpreadsheetCellValueKind.Boolean;
        BoolValue = value;
        HasExactInt64 = false;
        ExactNumericText = null;
        RawDateValue = null;
        return this;
    }

    /// <summary>Performs the date operation.</summary>
    public SpreadsheetCellBuilder Date(DateTime value)
    {
        ValueKind = SpreadsheetCellValueKind.Number;
        RawDateValue = value;
        NumericValue = ExcelDateHelper.ToExcelSerial(value);
        HasExactInt64 = false;
        ExactNumericText = null;
        if (string.IsNullOrEmpty(NumberFormatCode))
        {
            NumberFormatCode = "yyyy-mm-dd";
        }
        return this;
    }

    /// <summary>Sets formatted rich-text runs emitted as <c>&lt;si&gt;&lt;r&gt;&lt;rPr&gt;...&lt;/rPr&gt;&lt;t&gt;...&lt;/t&gt;&lt;/r&gt;&lt;/si&gt;</c>.</summary>
    public SpreadsheetCellBuilder RichText(IReadOnlyList<ExcelRichTextRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        if (runs.Count == 0)
        {
            return Text(string.Empty);
        }

        ValueKind = SpreadsheetCellValueKind.RichText;
        RichTextRuns = runs;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < runs.Count; i++) sb.Append(runs[i].Text);
        StringValue = sb.ToString();
        HasExactInt64 = false;
        ExactNumericText = null;
        RawDateValue = null;
        return this;
    }

    /// <summary>Sets formatted rich-text runs emitted as <c>&lt;si&gt;&lt;r&gt;</c> elements.</summary>
    public SpreadsheetCellBuilder RichText(params ExcelRichTextRun[] runs) =>
        RichText((IReadOnlyList<ExcelRichTextRun>)runs);

    /// <summary>Performs the formula operation.</summary>
    public SpreadsheetCellBuilder Formula(string formula)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formula);
        string cleaned = formula.Trim();
        if (cleaned.StartsWith('='))
        {
            cleaned = cleaned[1..].TrimStart();
        }

        ValueKind = SpreadsheetCellValueKind.Formula;
        FormulaText = cleaned;
        HasExactInt64 = false;
        ExactNumericText = null;
        RawDateValue = null;
        return this;
    }

    /// <summary>Marks this formula cell as an Excel 365 dynamic array formula (<c>cm="1"</c> + <c>xl/metadata.xml</c>).</summary>
    public SpreadsheetCellBuilder DynamicArray(bool isDynamicArray = true)
    {
        IsDynamicArrayFormula = isDynamicArray;
        return this;
    }

    /// <summary>Performs the bold operation.</summary>
    public SpreadsheetCellBuilder Bold(bool bold = true) { IsBold = bold; _hasNonBorderStyle = true; return this; }
    /// <summary>Performs the italic operation.</summary>
    public SpreadsheetCellBuilder Italic(bool italic = true) { IsItalic = italic; _hasNonBorderStyle = true; return this; }
    /// <summary>Enables or disables strikethrough font styling (<c>&lt;strike/&gt;</c>).</summary>
    public SpreadsheetCellBuilder Strike(bool strike = true) { IsStrike = strike; _hasNonBorderStyle = true; return this; }
    /// <summary>Enables or disables single underline font styling (<c>&lt;u/&gt;</c>).</summary>
    public SpreadsheetCellBuilder Underline(bool underline = true) { IsUnderline = underline; _hasNonBorderStyle = true; return this; }
    /// <summary>Performs the font size operation.</summary>
    public SpreadsheetCellBuilder FontSize(double pt) { FontSizePtValue = pt; _hasNonBorderStyle = true; return this; }
    /// <summary>Performs the font name operation.</summary>
    public SpreadsheetCellBuilder FontName(string name) { FontNameValue = name; _hasNonBorderStyle = true; return this; }
    /// <summary>Performs the font color operation.</summary>
    public SpreadsheetCellBuilder FontColor(string hex) { FontColorHex = NormalizeHexFast(hex); _hasNonBorderStyle = true; return this; }
    /// <summary>Sets font vertical text alignment (<c>baseline</c>, <c>superscript</c>, or <c>subscript</c>).</summary>
    public SpreadsheetCellBuilder FontVerticalAlign(ExcelFontVerticalAlign vertAlign)
    {
        if (!Enum.IsDefined(vertAlign)) throw new ArgumentOutOfRangeException(nameof(vertAlign));
        FontVerticalAlignValue = vertAlign;
        _hasNonBorderStyle = true;
        return this;
    }
    /// <summary>Marks cell text as superscript (<c>&lt;vertAlign val="superscript"/&gt;</c>).</summary>
    public SpreadsheetCellBuilder Superscript() => FontVerticalAlign(ExcelFontVerticalAlign.Superscript);
    /// <summary>Marks cell text as subscript (<c>&lt;vertAlign val="subscript"/&gt;</c>).</summary>
    public SpreadsheetCellBuilder Subscript() => FontVerticalAlign(ExcelFontVerticalAlign.Subscript);
    /// <summary>Sets the font theme scheme (<c>none</c>, <c>major</c>, or <c>minor</c>).</summary>
    public SpreadsheetCellBuilder FontScheme(ExcelFontScheme scheme)
    {
        if (!Enum.IsDefined(scheme)) throw new ArgumentOutOfRangeException(nameof(scheme));
        FontSchemeValue = scheme;
        _hasNonBorderStyle = true;
        return this;
    }
    /// <summary>Performs the fill operation.</summary>
    public SpreadsheetCellBuilder Fill(string hex)
    {
        FillColorHex = NormalizeHexFast(hex);
        FillPatternTypeValue = ExcelPatternFillType.Solid;
        GradientFillValue = null;
        _hasNonBorderStyle = true;
        return this;
    }
    /// <summary>Sets an ECMA-376 <c>&lt;patternFill&gt;</c> with foreground and optional background colors.</summary>
    public SpreadsheetCellBuilder PatternFill(ExcelPatternFillType patternType, string? foregroundHex = null, string? backgroundHex = null)
    {
        if (!Enum.IsDefined(patternType)) throw new ArgumentOutOfRangeException(nameof(patternType));
        FillPatternTypeValue = patternType;
        FillColorHex = string.IsNullOrWhiteSpace(foregroundHex) ? null : NormalizeHexFast(foregroundHex);
        FillBackgroundColorHex = string.IsNullOrWhiteSpace(backgroundHex) ? null : NormalizeHexFast(backgroundHex);
        GradientFillValue = null;
        _hasNonBorderStyle = true;
        return this;
    }
    /// <summary>Sets an ECMA-376 <c>&lt;gradientFill&gt;</c> (linear or path gradient with stops).</summary>
    public SpreadsheetCellBuilder GradientFill(ExcelGradientFillOptions gradient)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        if (gradient.Stops.Count < 2)
            throw new ArgumentException("Gradient fill must specify at least two color stops.", nameof(gradient));
        GradientFillValue = gradient;
        FillPatternTypeValue = null;
        FillColorHex = null;
        FillBackgroundColorHex = null;
        _hasNonBorderStyle = true;
        return this;
    }
    /// <summary>Performs the align operation.</summary>
    public SpreadsheetCellBuilder Align(TextAlignment align) { HAlignment = align; _hasNonBorderStyle = true; return this; }
    /// <summary>Performs the v align operation.</summary>
    public SpreadsheetCellBuilder VAlign(VerticalAlignment valign) { VAlignment = valign; _hasNonBorderStyle = true; return this; }
    /// <summary>Performs the wrap text operation.</summary>
    public SpreadsheetCellBuilder WrapText(bool wrap = true) { WrapTextValue = wrap; _hasNonBorderStyle = true; return this; }
    /// <summary>Sets cell text rotation angle (<c>0..180</c> degrees or <c>255</c> for stacked vertical text).</summary>
    public SpreadsheetCellBuilder TextRotation(int rotation) { TextRotationValue = rotation; _hasNonBorderStyle = true; return this; }
    /// <summary>Sets horizontal cell text indentation level (<c>&gt;= 0</c>).</summary>
    public SpreadsheetCellBuilder Indent(int indent) { IndentValue = Math.Max(0, indent); _hasNonBorderStyle = true; return this; }
    /// <summary>Enables or disables shrink-to-fit alignment (<c>shrinkToFit="1"</c>).</summary>
    public SpreadsheetCellBuilder ShrinkToFit(bool shrink = true) { ShrinkToFitValue = shrink; _hasNonBorderStyle = true; return this; }
    /// <summary>Sets bidirectional reading order (<c>alignment/@readingOrder</c>).</summary>
    public SpreadsheetCellBuilder ReadingOrder(ExcelReadingOrder readingOrder)
    {
        if (!Enum.IsDefined(readingOrder)) throw new ArgumentOutOfRangeException(nameof(readingOrder));
        ReadingOrderValue = readingOrder;
        _hasNonBorderStyle = true;
        return this;
    }
    /// <summary>Sets cell protection <c>locked</c> flag (<c>&lt;protection locked="..."/&gt;</c>).</summary>
    public SpreadsheetCellBuilder Locked(bool locked = true) { IsLockedValue = locked; _hasNonBorderStyle = true; return this; }
    /// <summary>Sets cell protection <c>hidden</c> flag to hide formulas when sheet protection is active.</summary>
    public SpreadsheetCellBuilder HiddenFormula(bool hidden = true) { IsFormulaHiddenValue = hidden; _hasNonBorderStyle = true; return this; }
    /// <summary>Performs the number format operation.</summary>
    public SpreadsheetCellBuilder NumberFormat(string formatCode) { NumberFormatCode = formatCode; _hasNonBorderStyle = true; return this; }
    /// <summary>Associates this cell with a named workbook cell style registered via <see cref="WorkbookBuilder.AddCellStyle(ExcelNamedCellStyleOptions)"/>.</summary>
    public SpreadsheetCellBuilder NamedStyle(string styleName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleName);
        NamedStyleNameValue = styleName.Trim();
        _hasNonBorderStyle = true;
        return this;
    }
    /// <summary>Binds this cell to a 1-based Excel Rich Data value metadata record (<c>c/@vm</c> + <c>xl/metadata.xml</c> <c>XLRICHVALUE</c>).</summary>
    public SpreadsheetCellBuilder WithRichValue(int valueMetadataIndex1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(valueMetadataIndex1Based, 1);
        RichValueMetadataIndex = valueMetadataIndex1Based;
        return this;
    }

    /// <summary>Performs the border operation.</summary>
    public SpreadsheetCellBuilder Border(SpreadsheetBorderStyle style = SpreadsheetBorderStyle.Thin, string? colorHex = null) =>
        Border((ExcelBorderStyle)style, colorHex);

    /// <summary>Sets all four outer edges using any of the 13 ECMA-376 <see cref="ExcelBorderStyle"/> values.</summary>
    public SpreadsheetCellBuilder Border(ExcelBorderStyle style, string? colorHex = null)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
        string color = NormalizeHexFast(colorHex, DocumentFluentPalette.StrokeStrong);
        SetBorderPreNormalized(style, color);
        return this;
    }

    internal void SetBorderPreNormalized(SpreadsheetBorderStyle style, string normalizedColorHex) =>
        SetBorderPreNormalized((ExcelBorderStyle)style, normalizedColorHex);

    internal void SetBorderPreNormalized(ExcelBorderStyle style, string normalizedColorHex)
    {
        TopBorderStyle = style;
        BottomBorderStyle = style;
        LeftBorderStyle = style;
        RightBorderStyle = style;
        TopBorderColorHex = normalizedColorHex;
        BottomBorderColorHex = normalizedColorHex;
        LeftBorderColorHex = normalizedColorHex;
        RightBorderColorHex = normalizedColorHex;
    }

    /// <summary>Performs the top border operation.</summary>
    public SpreadsheetCellBuilder TopBorder(SpreadsheetBorderStyle style, string? colorHex = null) =>
        TopBorder((ExcelBorderStyle)style, colorHex);

    /// <summary>Sets the top border edge using any <see cref="ExcelBorderStyle"/>.</summary>
    public SpreadsheetCellBuilder TopBorder(ExcelBorderStyle style, string? colorHex = null)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
        TopBorderStyle = style;
        TopBorderColorHex = NormalizeHexFast(colorHex, DocumentFluentPalette.StrokeStrong);
        return this;
    }

    /// <summary>Performs the bottom border operation.</summary>
    public SpreadsheetCellBuilder BottomBorder(SpreadsheetBorderStyle style, string? colorHex = null) =>
        BottomBorder((ExcelBorderStyle)style, colorHex);

    /// <summary>Sets the bottom border edge using any <see cref="ExcelBorderStyle"/>.</summary>
    public SpreadsheetCellBuilder BottomBorder(ExcelBorderStyle style, string? colorHex = null)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
        BottomBorderStyle = style;
        BottomBorderColorHex = NormalizeHexFast(colorHex, DocumentFluentPalette.StrokeStrong);
        return this;
    }

    /// <summary>Performs the left border operation.</summary>
    public SpreadsheetCellBuilder LeftBorder(SpreadsheetBorderStyle style, string? colorHex = null) =>
        LeftBorder((ExcelBorderStyle)style, colorHex);

    /// <summary>Sets the left border edge using any <see cref="ExcelBorderStyle"/>.</summary>
    public SpreadsheetCellBuilder LeftBorder(ExcelBorderStyle style, string? colorHex = null)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
        LeftBorderStyle = style;
        LeftBorderColorHex = NormalizeHexFast(colorHex, DocumentFluentPalette.StrokeStrong);
        return this;
    }

    /// <summary>Performs the right border operation.</summary>
    public SpreadsheetCellBuilder RightBorder(SpreadsheetBorderStyle style, string? colorHex = null) =>
        RightBorder((ExcelBorderStyle)style, colorHex);

    /// <summary>Sets the right border edge using any <see cref="ExcelBorderStyle"/>.</summary>
    public SpreadsheetCellBuilder RightBorder(ExcelBorderStyle style, string? colorHex = null)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
        RightBorderStyle = style;
        RightBorderColorHex = NormalizeHexFast(colorHex, DocumentFluentPalette.StrokeStrong);
        return this;
    }

    /// <summary>Sets diagonal border styling (<c>border/@diagonalUp</c>, <c>border/@diagonalDown</c>, <c>&lt;diagonal&gt;</c>).</summary>
    public SpreadsheetCellBuilder DiagonalBorder(
        ExcelBorderStyle style,
        string? colorHex = null,
        bool diagonalUp = true,
        bool diagonalDown = false)
    {
        if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
        DiagonalBorderStyle = style;
        DiagonalBorderColorHex = NormalizeHexFast(colorHex, DocumentFluentPalette.StrokeStrong);
        DiagonalUpValue = style != ExcelBorderStyle.None && diagonalUp;
        DiagonalDownValue = style != ExcelBorderStyle.None && diagonalDown;
        return this;
    }

    internal int EstimateDisplayLength()
    {
        return ValueKind switch
        {
            SpreadsheetCellValueKind.Text or SpreadsheetCellValueKind.RichText => StringValue?.Length ?? 0,
            SpreadsheetCellValueKind.Number => ExactNumericText?.Length ?? (HasExactInt64 ? CountInt64Chars(ExactInt64Value) : 10),
            SpreadsheetCellValueKind.Boolean => 5,
            SpreadsheetCellValueKind.Formula => 12,
            _ => 0
        };
    }

    internal static int CountInt64Chars(long value)
    {
        if (value == 0) return 1;
        if (value == long.MinValue) return 20;
        int extra = value < 0 ? 1 : 0;
        ulong mag = value < 0 ? (ulong)(-value) : (ulong)value;
        int digits = 0;
        while (mag > 0)
        {
            digits++;
            mag /= 10;
        }
        return digits + extra;
    }

    internal void SetExactNumberWithText(double numericApprox, string exactText)
    {
        ValueKind = SpreadsheetCellValueKind.Number;
        NumericValue = numericApprox;
        HasExactInt64 = false;
        ExactNumericText = exactText;
        RawDateValue = null;
    }

    internal void SetObjectValue(object? value)
    {
        switch (value)
        {
            case null:
                Text(string.Empty);
                break;
            case string s:
                Text(s);
                break;
            case int i32:
                Integer(i32);
                break;
            case long i64:
                Integer(i64);
                break;
            case double d:
                Number(d);
                break;
            case float f:
                Number(f);
                break;
            case bool b:
                Boolean(b);
                break;
            case byte u8:
                Integer(u8);
                break;
            case sbyte s8:
                Integer(s8);
                break;
            case short i16:
                Integer(i16);
                break;
            case ushort u16:
                Integer(u16);
                break;
            case uint u32:
                Integer(u32);
                break;
            case ulong ul:
                SetExactNumberWithText(ul, ul.ToString(CultureInfo.InvariantCulture));
                break;
            case decimal dec:
                SetExactNumberWithText((double)dec, dec.ToString(CultureInfo.InvariantCulture));
                break;
            case DateTime dt:
                Date(dt);
                break;
            case DateTimeOffset dto:
                Date(dto.UtcDateTime);
                break;
            default:
                Text(value.ToString());
                break;
        }
    }

    internal static string NormalizeHexFast(string? hex, string fallback = "000000")
    {
        if (string.IsNullOrEmpty(hex))
        {
            return fallback;
        }

        if (hex.Length == 6 && IsAllUpperHex(hex))
        {
            return hex;
        }

        return DocumentColor.NormalizeHex(hex, fallback);
    }

    internal static string NormalizeArgbHexFast(string? hex, string fallback = "FF000000")
    {
        if (string.IsNullOrEmpty(hex))
        {
            return fallback;
        }

        if (hex.Length == 6)
        {
            switch (hex)
            {
                case DocumentFluentPalette.BrandPrimary: return "FF0F6CBD";
                case DocumentFluentPalette.BrandPrimaryDark: return "FF115EA3";
                case DocumentFluentPalette.BrandPrimaryTint: return "FFEBF3FC";
                case DocumentFluentPalette.StrokeSubtle: return "FFE0E0E0";
                case DocumentFluentPalette.StrokeStrong: return "FFD1D1D1";
                case DocumentFluentPalette.TextOnBrand: return "FFFFFFFF";
                case DocumentFluentPalette.TextPrimary: return "FF242424";
                case "000000": return "FF000000";
            }

            if (IsAllUpperHex(hex))
            {
                return string.Concat("FF", hex);
            }
        }
        else if (hex.Length == 8 && IsAllUpperHex(hex))
        {
            return hex;
        }

        return DocumentColor.NormalizeArgbHex(hex, fallback);
    }

    private static bool IsAllUpperHex(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')))
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>
/// Page print setup options for an Excel worksheet.
/// </summary>
public sealed class SpreadsheetPageSetup
{
    internal PageOrientation Orientation { get; private set; } = PageOrientation.Portrait;
    internal int PaperSizeCode { get; private set; } = 9; // A4
    internal int? ScalePercent { get; private set; }
    internal int? FitToWidthPages { get; private set; }
    internal int? FitToHeightPages { get; private set; }
    internal double MarginTopInches { get; private set; } = 0.75;
    internal double MarginRightInches { get; private set; } = 0.7;
    internal double MarginBottomInches { get; private set; } = 0.75;
    internal double MarginLeftInches { get; private set; } = 0.7;
    internal double MarginHeaderInches { get; private set; } = 0.3;
    internal double MarginFooterInches { get; private set; } = 0.3;
    internal bool PrintGridLinesValue { get; private set; }
    internal bool PrintHeadingsValue { get; private set; }
    internal bool HorizontalCenteredValue { get; private set; }
    internal bool VerticalCenteredValue { get; private set; }
    internal ExcelPageOrder? PageOrderValue { get; private set; }
    internal bool BlackAndWhiteValue { get; private set; }
    internal bool DraftValue { get; private set; }
    internal ExcelPrintCellComments? CellCommentsValue { get; private set; }
    internal ExcelPrintErrors? PrintErrorsValue { get; private set; }
    internal int? CopiesValue { get; private set; }
    internal int? FirstPageNumberValue { get; private set; }
    internal int? HorizontalDpiValue { get; private set; }
    internal int? VerticalDpiValue { get; private set; }
    internal byte[]? PrinterSettingsBytes { get; private set; }
    internal ExcelHeaderFooterOptions? HeaderFooterConfig { get; private set; }

    internal bool HasExtendedPrintOptions =>
        ScalePercent.HasValue ||
        PrintGridLinesValue ||
        PrintHeadingsValue ||
        HorizontalCenteredValue ||
        VerticalCenteredValue ||
        PageOrderValue.HasValue ||
        BlackAndWhiteValue ||
        DraftValue ||
        CellCommentsValue.HasValue ||
        PrintErrorsValue.HasValue ||
        CopiesValue.HasValue ||
        FirstPageNumberValue.HasValue ||
        HorizontalDpiValue.HasValue ||
        VerticalDpiValue.HasValue ||
        (PrinterSettingsBytes is { Length: > 0 }) ||
        MarginHeaderInches != 0.3 ||
        MarginFooterInches != 0.3 ||
        (HeaderFooterConfig is { HasAnyContent: true });

    /// <summary>Performs the portrait operation.</summary>
    public SpreadsheetPageSetup Portrait() { Orientation = PageOrientation.Portrait; return this; }
    /// <summary>Performs the landscape operation.</summary>
    public SpreadsheetPageSetup Landscape() { Orientation = PageOrientation.Landscape; return this; }
    /// <summary>Performs the a4 operation.</summary>
    public SpreadsheetPageSetup A4() { PaperSizeCode = 9; return this; }
    /// <summary>Performs the letter operation.</summary>
    public SpreadsheetPageSetup Letter() { PaperSizeCode = 1; return this; }

    /// <summary>Sets print scaling percentage (<c>10..400</c>) on <c>&lt;pageSetup scale="..."/&gt;</c>.</summary>
    public SpreadsheetPageSetup Scale(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(percent, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 400);
        ScalePercent = percent;
        return this;
    }

    /// <summary>Performs the fit to width operation.</summary>
    public SpreadsheetPageSetup FitToWidth(int pages = 1, int heightPages = 0)
    {
        FitToWidthPages = pages;
        FitToHeightPages = heightPages;
        return this;
    }

    /// <summary>Performs the margins inches operation.</summary>
    public SpreadsheetPageSetup MarginsInches(double top, double right, double bottom, double left)
    {
        MarginTopInches = top;
        MarginRightInches = right;
        MarginBottomInches = bottom;
        MarginLeftInches = left;
        return this;
    }

    /// <summary>Sets header and footer print margins in inches (<c>pageMargins/@header</c> and <c>@footer</c>).</summary>
    public SpreadsheetPageSetup HeaderFooterMarginsInches(double header, double footer)
    {
        MarginHeaderInches = Math.Max(0.0, header);
        MarginFooterInches = Math.Max(0.0, footer);
        return this;
    }

    /// <summary>Enables or disables printing cell gridlines (<c>&lt;printOptions gridLines="1"/&gt;</c>).</summary>
    public SpreadsheetPageSetup PrintGridLines(bool show = true) { PrintGridLinesValue = show; return this; }

    /// <summary>Enables or disables printing row and column headings (<c>&lt;printOptions headings="1"/&gt;</c>).</summary>
    public SpreadsheetPageSetup PrintHeadings(bool show = true) { PrintHeadingsValue = show; return this; }

    /// <summary>Centers printed output horizontally on the page (<c>&lt;printOptions horizontalCentered="1"/&gt;</c>).</summary>
    public SpreadsheetPageSetup CenterHorizontally(bool center = true) { HorizontalCenteredValue = center; return this; }

    /// <summary>Centers printed output vertically on the page (<c>&lt;printOptions verticalCentered="1"/&gt;</c>).</summary>
    public SpreadsheetPageSetup CenterVertically(bool center = true) { VerticalCenteredValue = center; return this; }

    /// <summary>Configures odd, even, and first page headers and footers (<c>&lt;headerFooter&gt;</c>).</summary>
    public SpreadsheetPageSetup HeaderFooter(Action<ExcelHeaderFooterOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        HeaderFooterConfig ??= new ExcelHeaderFooterOptions();
        configure(HeaderFooterConfig);
        return this;
    }

    /// <summary>Sets page print ordering (<c>pageSetup/@pageOrder</c>).</summary>
    public SpreadsheetPageSetup PageOrder(ExcelPageOrder order)
    {
        if (!Enum.IsDefined(order)) throw new ArgumentOutOfRangeException(nameof(order));
        PageOrderValue = order;
        return this;
    }

    /// <summary>Enables or disables monochrome printing (<c>pageSetup/@blackAndWhite="1"</c>).</summary>
    public SpreadsheetPageSetup BlackAndWhite(bool enabled = true) { BlackAndWhiteValue = enabled; return this; }

    /// <summary>Enables or disables draft quality printing (<c>pageSetup/@draft="1"</c>).</summary>
    public SpreadsheetPageSetup Draft(bool enabled = true) { DraftValue = enabled; return this; }

    /// <summary>Sets how cell comments are printed (<c>pageSetup/@cellComments</c>).</summary>
    public SpreadsheetPageSetup CellComments(ExcelPrintCellComments mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        CellCommentsValue = mode;
        return this;
    }

    /// <summary>Sets how cell formula errors are displayed when printing (<c>pageSetup/@errors</c>).</summary>
    public SpreadsheetPageSetup PrintErrors(ExcelPrintErrors mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        PrintErrorsValue = mode;
        return this;
    }

    /// <summary>Sets the number of printed copies (<c>pageSetup/@copies</c>, <c>&gt;= 1</c>).</summary>
    public SpreadsheetPageSetup Copies(int copies)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(copies, 1);
        CopiesValue = copies;
        return this;
    }

    /// <summary>Sets an explicit starting page number (<c>pageSetup/@firstPageNumber</c> + <c>useFirstPageNumber="1"</c>).</summary>
    public SpreadsheetPageSetup FirstPageNumber(int pageNumber)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        FirstPageNumberValue = pageNumber;
        return this;
    }

    /// <summary>Sets horizontal and vertical printer resolution in DPI (<c>horizontalDpi</c>/<c>verticalDpi</c>).</summary>
    public SpreadsheetPageSetup Dpi(int horizontalDpi, int verticalDpi)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(horizontalDpi, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(verticalDpi, 1);
        HorizontalDpiValue = horizontalDpi;
        VerticalDpiValue = verticalDpi;
        return this;
    }

    /// <summary>Attaches binary printer settings (<c>xl/printerSettings/printerSettingsN.bin</c>) linked via <c>pageSetup/@r:id</c>.</summary>
    public SpreadsheetPageSetup PrinterSettings(byte[] devModeBytes)
    {
        ArgumentNullException.ThrowIfNull(devModeBytes);
        if (devModeBytes.Length == 0)
            throw new ArgumentException("Printer settings binary payload cannot be empty.", nameof(devModeBytes));
        PrinterSettingsBytes = devModeBytes;
        return this;
    }
}
