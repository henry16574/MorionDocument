using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Styling;

namespace Morion.Document.Pdf;

internal static partial class PdfAcroFormWriter
{
    internal static string BuildFieldAppearanceContent(PdfFormFieldDefinition field, string? value)
    {
        double w = Math.Max(4.0, field.Rect.Width);
        double h = Math.Max(4.0, field.Rect.Height);
        return field.Kind switch
        {
            PdfFormFieldKind.Checkbox => BuildCheckboxAppearance(field, IsCheckboxTruthy(value, field.OnStateName)),
            PdfFormFieldKind.MultilineText => BuildMultilineTextAppearance(field, value ?? string.Empty, w, h),
            PdfFormFieldKind.ComboBox => BuildComboBoxAppearance(field, value ?? string.Empty, w, h),
            PdfFormFieldKind.ListBox => BuildListBoxAppearance(field, value ?? string.Empty, w, h),
            PdfFormFieldKind.PushButton => BuildPushButtonAppearance(field, value ?? field.Name, w, h),
            PdfFormFieldKind.Signature => BuildSignatureAppearance(field, value, w, h),
            _ => BuildSingleLineTextAppearance(field, value ?? string.Empty, w, h)
        };
    }

    internal static string BuildCheckboxAppearance(PdfFormFieldDefinition field, bool isChecked)
    {
        double w = Math.Max(6.0, field.Rect.Width);
        double h = Math.Max(6.0, field.Rect.Height);
        var sb = new StringBuilder();
        string fillHex = isChecked ? DocumentFluentPalette.BrandPrimary : field.BackgroundHex;
        string borderHex = isChecked ? DocumentFluentPalette.BrandPrimary : field.BorderHex;
        sb.Append(CultureInfo.InvariantCulture,
            $"q {PdfWriterEngine.FormatColorOp(fillHex, false)} {PdfWriterEngine.FormatColorOp(borderHex, true)} 0.9 w 0.5 0.5 {PdfWriterEngine.FormatNum(w - 1.0)} {PdfWriterEngine.FormatNum(h - 1.0)} re B Q\n");
        if (isChecked)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"q 1 J 1 j {PdfWriterEngine.FormatNum(Math.Max(1.2, Math.Min(w, h) * 0.13))} w 1 1 1 RG {PdfWriterEngine.FormatNum(w * 0.22)} {PdfWriterEngine.FormatNum(h * 0.48)} m {PdfWriterEngine.FormatNum(w * 0.42)} {PdfWriterEngine.FormatNum(h * 0.25)} l {PdfWriterEngine.FormatNum(w * 0.78)} {PdfWriterEngine.FormatNum(h * 0.74)} l S Q\n");
        }
        return sb.ToString();
    }

    internal static string BuildRadioAppearance(PdfFormFieldDefinition field, PdfRect rect, bool isSelected)
    {
        double w = Math.Max(6.0, rect.Width);
        double h = Math.Max(6.0, rect.Height);
        double cx = w * 0.5, cy = h * 0.5, r = Math.Min(w, h) * 0.5 - 0.8;
        var sb = new StringBuilder();
        string strokeHex = isSelected ? DocumentFluentPalette.BrandPrimary : field.BorderHex;
        PdfWriterEngine.DrawCircleTopDown(sb, h, cx, cy, r, field.BackgroundHex, strokeHex);
        if (isSelected)
            PdfWriterEngine.DrawCircleTopDown(sb, h, cx, cy, r * 0.52, DocumentFluentPalette.BrandPrimary, null);
        return sb.ToString();
    }

    private static string BuildSingleLineTextAppearance(PdfFormFieldDefinition field, string text, double w, double h)
    {
        if (field.MaxLength is > 0 && text.Length > field.MaxLength.Value)
            text = text[..field.MaxLength.Value];
        double fs = Math.Clamp(field.FontSizePt, 6.0, Math.Max(6.0, h - 4.0));
        var sb = new StringBuilder();
        AppendBoxFrame(sb, w, h, field.BackgroundHex, field.BorderHex);
        sb.Append(CultureInfo.InvariantCulture, $"/Tx BMC\nq 2 2 {PdfWriterEngine.FormatNum(Math.Max(1.0, w - 4.0))} {PdfWriterEngine.FormatNum(Math.Max(1.0, h - 4.0))} re W n\n");
        if (!string.IsNullOrEmpty(text))
        {
            double baselineY = Math.Max(2.5, (h - fs) * 0.5 + fs * 0.18);
            sb.Append(CultureInfo.InvariantCulture, $"BT {PdfWriterEngine.FormatColorOp(field.TextColorHex, false)} 1 0 0 1 4 {PdfWriterEngine.FormatNum(baselineY)} Tm\n");
            PdfWriterEngine.AppendSegmentedTextOperators(sb, text, fs, PdfFontFamily.Sans);
            sb.Append("ET\n");
        }
        sb.Append("Q\nEMC\n");
        return sb.ToString();
    }

    private static string BuildMultilineTextAppearance(PdfFormFieldDefinition field, string text, double w, double h)
    {
        if (field.MaxLength is > 0 && text.Length > field.MaxLength.Value)
            text = text[..field.MaxLength.Value];
        double fs = Math.Clamp(field.FontSizePt, 6.0, 24.0);
        double lh = fs * 1.28;
        var sb = new StringBuilder();
        AppendBoxFrame(sb, w, h, field.BackgroundHex, field.BorderHex);
        sb.Append(CultureInfo.InvariantCulture, $"/Tx BMC\nq 2 2 {PdfWriterEngine.FormatNum(Math.Max(1.0, w - 4.0))} {PdfWriterEngine.FormatNum(Math.Max(1.0, h - 4.0))} re W n\n");
        if (!string.IsNullOrEmpty(text))
        {
            List<string> lines = PdfWriterEngine.WrapText(text, Math.Max(12.0, w - 8.0), fs, PdfFontFamily.Sans);
            double curY = h - 4.0 - fs * 0.9;
            foreach (string line in lines)
            {
                if (curY < 2.0) break;
                if (!string.IsNullOrEmpty(line))
                {
                    sb.Append(CultureInfo.InvariantCulture, $"BT {PdfWriterEngine.FormatColorOp(field.TextColorHex, false)} 1 0 0 1 4 {PdfWriterEngine.FormatNum(curY)} Tm\n");
                    PdfWriterEngine.AppendSegmentedTextOperators(sb, line, fs, PdfFontFamily.Sans);
                    sb.Append("ET\n");
                }
                curY -= lh;
            }
        }
        sb.Append("Q\nEMC\n");
        return sb.ToString();
    }

    private static string BuildComboBoxAppearance(PdfFormFieldDefinition field, string value, double w, double h)
    {
        string display = ResolveOptionLabel(field.Options, value);
        double fs = Math.Clamp(field.FontSizePt, 6.0, Math.Max(6.0, h - 4.0));
        double btnW = Math.Min(16.0, w * 0.25);
        var sb = new StringBuilder();
        AppendBoxFrame(sb, w, h, field.BackgroundHex, field.BorderHex);
        sb.Append(CultureInfo.InvariantCulture,
            $"q {PdfWriterEngine.FormatColorOp(DocumentFluentPalette.SurfaceSubtle, false)} {PdfWriterEngine.FormatNum(w - btnW)} 0.75 {PdfWriterEngine.FormatNum(btnW - 0.75)} {PdfWriterEngine.FormatNum(h - 1.5)} re f Q\n");
        double cx = w - btnW * 0.5, cy = h * 0.5;
        sb.Append(CultureInfo.InvariantCulture,
            $"q {PdfWriterEngine.FormatColorOp(DocumentFluentPalette.TextSecondary, false)} {PdfWriterEngine.FormatNum(cx - 3.0)} {PdfWriterEngine.FormatNum(cy + 1.8)} m {PdfWriterEngine.FormatNum(cx + 3.0)} {PdfWriterEngine.FormatNum(cy + 1.8)} l {PdfWriterEngine.FormatNum(cx)} {PdfWriterEngine.FormatNum(cy - 2.2)} l h f Q\n");
        if (!string.IsNullOrEmpty(display))
        {
            double baselineY = Math.Max(2.5, (h - fs) * 0.5 + fs * 0.18);
            sb.Append(CultureInfo.InvariantCulture, $"/Tx BMC\nq 2 2 {PdfWriterEngine.FormatNum(Math.Max(1.0, w - btnW - 4.0))} {PdfWriterEngine.FormatNum(Math.Max(1.0, h - 4.0))} re W n\nBT {PdfWriterEngine.FormatColorOp(field.TextColorHex, false)} 1 0 0 1 4 {PdfWriterEngine.FormatNum(baselineY)} Tm\n");
            PdfWriterEngine.AppendSegmentedTextOperators(sb, display, fs, PdfFontFamily.Sans);
            sb.Append("ET\nQ\nEMC\n");
        }
        return sb.ToString();
    }

    private static string BuildListBoxAppearance(PdfFormFieldDefinition field, string selectedValue, double w, double h)
    {
        double fs = Math.Clamp(field.FontSizePt, 6.0, 18.0);
        double rowH = fs * 1.4;
        var sb = new StringBuilder();
        AppendBoxFrame(sb, w, h, field.BackgroundHex, field.BorderHex);
        sb.Append(CultureInfo.InvariantCulture, $"/Tx BMC\nq 1 1 {PdfWriterEngine.FormatNum(Math.Max(1.0, w - 2.0))} {PdfWriterEngine.FormatNum(Math.Max(1.0, h - 2.0))} re W n\n");
        double topY = h - 2.0;
        foreach (PdfFormOption opt in field.Options)
        {
            double rowBottom = topY - rowH;
            if (topY < 1.0) break;
            bool sel = !string.IsNullOrEmpty(selectedValue) &&
                       (string.Equals(opt.Value, selectedValue, StringComparison.Ordinal) ||
                        string.Equals(opt.DisplayLabel, selectedValue, StringComparison.Ordinal));
            if (sel)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"q {PdfWriterEngine.FormatColorOp(DocumentFluentPalette.BrandPrimaryTint, false)} 1 {PdfWriterEngine.FormatNum(Math.Max(1.0, rowBottom))} {PdfWriterEngine.FormatNum(Math.Max(1.0, w - 2.0))} {PdfWriterEngine.FormatNum(rowH)} re f Q\n");
            }
            sb.Append(CultureInfo.InvariantCulture,
                $"BT {PdfWriterEngine.FormatColorOp(sel ? DocumentFluentPalette.BrandPrimary : field.TextColorHex, false)} 1 0 0 1 4 {PdfWriterEngine.FormatNum(rowBottom + fs * 0.32)} Tm\n");
            PdfWriterEngine.AppendSegmentedTextOperators(sb, opt.DisplayLabel, fs, sel ? PdfFontFamily.Bold : PdfFontFamily.Sans);
            sb.Append("ET\n");
            topY = rowBottom;
        }
        sb.Append("Q\nEMC\n");
        return sb.ToString();
    }

    private static string BuildPushButtonAppearance(PdfFormFieldDefinition field, string caption, double w, double h)
    {
        double fs = Math.Clamp(field.FontSizePt, 7.0, Math.Max(7.0, h - 6.0));
        string fillHex = string.Equals(field.BackgroundHex, "FFFFFF", StringComparison.OrdinalIgnoreCase)
            ? DocumentFluentPalette.BrandPrimary : field.BackgroundHex;
        string textHex = string.Equals(fillHex, DocumentFluentPalette.BrandPrimary, StringComparison.OrdinalIgnoreCase)
            ? DocumentFluentPalette.TextOnBrand : field.TextColorHex;
        var sb = new StringBuilder();
        AppendBoxFrame(sb, w, h, fillHex, fillHex);
        double textW = PdfWriterEngine.MeasureTextWidthPt(caption, fs, PdfFontFamily.Bold);
        double x = Math.Max(4.0, (w - textW) * 0.5);
        double y = Math.Max(3.0, (h - fs) * 0.5 + fs * 0.18);
        sb.Append(CultureInfo.InvariantCulture, $"BT {PdfWriterEngine.FormatColorOp(textHex, false)} 1 0 0 1 {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(y)} Tm\n");
        PdfWriterEngine.AppendSegmentedTextOperators(sb, caption, fs, PdfFontFamily.Bold);
        sb.Append("ET\n");
        return sb.ToString();
    }

    private static string BuildSignatureAppearance(PdfFormFieldDefinition field, string? value, double w, double h)
    {
        var sb = new StringBuilder();
        AppendBoxFrame(sb, w, h, DocumentFluentPalette.SurfaceSubtle, field.BorderHex);
        double lineY = Math.Max(10.0, h * 0.28);
        sb.Append(CultureInfo.InvariantCulture,
            $"q 0.6 w [3 2] 0 d {PdfWriterEngine.FormatColorOp(field.BorderHex, true)} 8 {PdfWriterEngine.FormatNum(lineY)} m {PdfWriterEngine.FormatNum(w - 8.0)} {PdfWriterEngine.FormatNum(lineY)} l S Q\n");
        string label = string.IsNullOrWhiteSpace(value) ? "Signature" : value;
        double fs = Math.Clamp(field.FontSizePt, 7.5, 13.0);
        sb.Append(CultureInfo.InvariantCulture,
            $"BT {PdfWriterEngine.FormatColorOp(string.IsNullOrWhiteSpace(value) ? DocumentFluentPalette.TextMuted : field.TextColorHex, false)} 1 0 0 1 10 {PdfWriterEngine.FormatNum(lineY + 5.0)} Tm\n");
        PdfWriterEngine.AppendSegmentedTextOperators(sb, label, fs, PdfFontFamily.Sans);
        sb.Append("ET\n");
        return sb.ToString();
    }

    private static void AppendBoxFrame(StringBuilder sb, double w, double h, string fillHex, string borderHex) =>
        sb.Append(CultureInfo.InvariantCulture,
            $"q {PdfWriterEngine.FormatColorOp(fillHex, false)} {PdfWriterEngine.FormatColorOp(borderHex, true)} 0.75 w 0.375 0.375 {PdfWriterEngine.FormatNum(Math.Max(0.5, w - 0.75))} {PdfWriterEngine.FormatNum(Math.Max(0.5, h - 0.75))} re B Q\n");

    private static string ResolveOptionLabel(IReadOnlyList<PdfFormOption> options, string value)
    {
        foreach (PdfFormOption opt in options)
        {
            if (string.Equals(opt.Value, value, StringComparison.Ordinal) ||
                string.Equals(opt.DisplayLabel, value, StringComparison.Ordinal))
                return opt.DisplayLabel;
        }
        return value;
    }
}
