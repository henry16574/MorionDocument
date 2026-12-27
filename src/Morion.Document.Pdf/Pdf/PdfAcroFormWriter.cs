using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Styling;

namespace Morion.Document.Pdf;

/// <summary>
/// Emits PDF 1.7 / 2.0 interactive AcroForm dictionaries, widget annotations, parent-child RadioGroup kids,
/// and complete /AP /N Form XObject appearance streams (without deprecated /NeedAppearances).
/// </summary>
internal static partial class PdfAcroFormWriter
{
    internal const int FlagReadOnly = 1 << 0;
    internal const int FlagRequired = 1 << 1;
    internal const int FlagMultiline = 1 << 12;
    internal const int FlagNoToggleToOff = 1 << 14;
    internal const int FlagRadio = 1 << 15;
    internal const int FlagPushButton = 1 << 16;
    internal const int FlagCombo = 1 << 17;

    internal sealed record AcroFormEmitResult(int AcroFormObjectId, Dictionary<int, List<int>> PageAnnotObjectIds);

    public static AcroFormEmitResult? EmitAcroForm(
        IReadOnlyList<RenderedPdfPage> pages,
        IReadOnlyList<int> pageObjectIds,
        int f1Id,
        int f2Id,
        int f3Id,
        int f4Id,
        int? f5Id,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        bool requireEmbeddedFonts = false)
    {
        var rootFieldIds = new List<int>();
        var pageAnnots = new Dictionary<int, List<int>>();

        for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
        {
            RenderedPdfPage page = pages[pageIdx];
            if (page.FormFields.Count == 0) continue;

            int pageObjId = pageObjectIds[pageIdx];
            if (!pageAnnots.TryGetValue(pageIdx, out List<int>? annots))
            {
                annots = [];
                pageAnnots[pageIdx] = annots;
            }

            foreach (PdfFormFieldDefinition field in page.FormFields)
            {
                if (field.Kind == PdfFormFieldKind.RadioGroup)
                {
                    int parentId = EmitRadioGroupField(field, pageObjId, f1Id, f2Id, f3Id, f4Id, f5Id, objects, ref nextId, annots, requireEmbeddedFonts);
                    rootFieldIds.Add(parentId);
                }
                else
                {
                    int widgetId = EmitSingleWidgetField(field, pageObjId, f1Id, f2Id, f3Id, f4Id, f5Id, objects, ref nextId, requireEmbeddedFonts);
                    rootFieldIds.Add(widgetId);
                    annots.Add(widgetId);
                }
            }
        }

        if (rootFieldIds.Count == 0) return null;

        int acroFormId = nextId++;
        var fieldsSb = new StringBuilder();
        for (int i = 0; i < rootFieldIds.Count; i++)
        {
            if (i > 0) fieldsSb.Append(' ');
            fieldsSb.Append(rootFieldIds[i].ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
        }

        string fontDict = BuildFontResourceDict(f1Id, f2Id, f3Id, f4Id, f5Id, requireEmbeddedFonts);
        string daFont = requireEmbeddedFonts && f5Id.HasValue ? "/F5" : "/F1";
        string acroDict = string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Fields [ {fieldsSb} ] /DR << /Font {fontDict} >> /DA ({daFont} 10.5 Tf {PdfWriterEngine.FormatColorOp(DocumentFluentPalette.TextPrimary, false)}) >>");
        objects[acroFormId] = Encoding.ASCII.GetBytes(acroDict);
        return new AcroFormEmitResult(acroFormId, pageAnnots);
    }

    public static double RenderFlowFormFieldBlock(
        StringBuilder stream,
        double pageHeightPt,
        double leftPt,
        double contentWidthPt,
        double cursorY,
        PdfFormFieldBlock block,
        int pageIndex,
        List<PdfFormFieldDefinition> pageFormFields,
        PdfStructureTreeBuilder? structTree = null)
    {
        PdfFormFieldDefinition f = block.Field;
        double fieldW = Math.Min(block.FieldWidthPt, contentWidthPt);
        double fieldH = block.FieldHeightPt;

        if (f.Kind == PdfFormFieldKind.Checkbox)
        {
            double size = Math.Clamp(fieldH, 10.0, 22.0);
            PdfRect rect = PdfRect.FromTopDown(leftPt, cursorY + 2.0, size, size, pageHeightPt);
            if (!string.IsNullOrWhiteSpace(block.Label))
            {
                if (structTree is not null) structTree.BeginLeafMcid(stream, pageIndex, "P");
                PdfWriterEngine.DrawAlignedLineTopDown(
                    stream, pageHeightPt, block.Label, leftPt + size + 8.0,
                    Math.Max(40.0, contentWidthPt - size - 8.0), cursorY + size * 0.85 + 1.0,
                    f.FontSizePt, PdfFontFamily.Sans, f.TextColorHex, TextAlignment.Left);
                if (structTree is not null) PdfStructureTreeBuilder.EndMarkedContent(stream);
            }

            pageFormFields.Add(f with { PageIndex = pageIndex, Rect = rect });
            return cursorY + Math.Max(size + 8.0, f.FontSizePt * 1.6);
        }

        if (f.Kind == PdfFormFieldKind.RadioGroup)
        {
            double curY = cursorY;
            if (!string.IsNullOrWhiteSpace(block.Label))
            {
                if (structTree is not null) structTree.BeginLeafMcid(stream, pageIndex, "P");
                PdfWriterEngine.DrawAlignedLineTopDown(
                    stream, pageHeightPt, block.Label, leftPt, contentWidthPt,
                    curY + f.FontSizePt * 0.85, f.FontSizePt, PdfFontFamily.Bold, f.TextColorHex, TextAlignment.Left);
                if (structTree is not null) PdfStructureTreeBuilder.EndMarkedContent(stream);
                curY += f.FontSizePt * 1.45;
            }

            var radioOpts = new List<PdfRadioOption>();
            double optX = leftPt;
            const double radioSize = 13.0;
            IReadOnlyList<PdfFormOption> sourceOpts = f.Options.Count > 0 ? f.Options : [new("Option1", "Option 1")];
            foreach (PdfFormOption opt in sourceOpts)
            {
                double labelW = PdfWriterEngine.MeasureTextWidthPt(opt.DisplayLabel, f.FontSizePt, PdfFontFamily.Sans);
                double slotW = radioSize + 6.0 + labelW + 16.0;
                if (optX > leftPt && optX + slotW > leftPt + contentWidthPt)
                {
                    optX = leftPt;
                    curY += 20.0;
                }

                PdfRect optRect = PdfRect.FromTopDown(optX, curY + 2.0, radioSize, radioSize, pageHeightPt);
                radioOpts.Add(new PdfRadioOption(opt.Value, opt.DisplayLabel, optRect, pageIndex));
                if (structTree is not null) structTree.BeginLeafMcid(stream, pageIndex, "Span");
                PdfWriterEngine.DrawAlignedLineTopDown(
                    stream, pageHeightPt, opt.DisplayLabel, optX + radioSize + 5.0, labelW + 8.0,
                    curY + radioSize * 0.85 + 1.0, f.FontSizePt, PdfFontFamily.Sans, f.TextColorHex, TextAlignment.Left);
                if (structTree is not null) PdfStructureTreeBuilder.EndMarkedContent(stream);
                optX += slotW;
            }

            PdfRect groupBounds = ComputeUnionRect(radioOpts);
            pageFormFields.Add(f with { PageIndex = pageIndex, Rect = groupBounds, RadioOptions = radioOpts });
            return curY + 24.0;
        }

        double widgetX = leftPt;
        double widgetW = fieldW;
        if (!string.IsNullOrWhiteSpace(block.Label) && f.Kind != PdfFormFieldKind.PushButton)
        {
            double labelW = Math.Min(block.LabelWidthPt, contentWidthPt * 0.45);
            if (structTree is not null) structTree.BeginLeafMcid(stream, pageIndex, "P");
            PdfWriterEngine.DrawAlignedLineTopDown(
                stream, pageHeightPt, block.Label, leftPt, labelW,
                cursorY + Math.Min(fieldH * 0.68, f.FontSizePt * 1.15),
                f.FontSizePt, PdfFontFamily.Sans, f.TextColorHex, TextAlignment.Left);
            if (structTree is not null) PdfStructureTreeBuilder.EndMarkedContent(stream);
            widgetX = leftPt + labelW + 8.0;
            widgetW = Math.Min(fieldW, Math.Max(60.0, contentWidthPt - labelW - 8.0));
        }

        PdfRect fieldRect = PdfRect.FromTopDown(widgetX, cursorY, widgetW, fieldH, pageHeightPt);
        pageFormFields.Add(f with { PageIndex = pageIndex, Rect = fieldRect });
        return cursorY + fieldH + 10.0;
    }

    public static void ResolvePositionedFormField(
        StringBuilder stream,
        double pageHeightPt,
        PdfPositionedFormFieldItem item,
        int pageIndex,
        List<PdfFormFieldDefinition> pageFormFields,
        PdfStructureTreeBuilder? structTree = null)
    {
        if (item.Field.Kind == PdfFormFieldKind.RadioGroup && item.RadioPlacements is { Count: > 0 } placements)
        {
            var radioOpts = new List<PdfRadioOption>(placements.Count);
            foreach (PdfRadioOptionPlacement p in placements)
            {
                PdfRect r = PdfRect.FromTopDown(p.XPt, p.YPt, p.SizePt, p.SizePt, pageHeightPt);
                radioOpts.Add(new PdfRadioOption(p.Value, p.DisplayLabel, r, pageIndex));
                if (!string.IsNullOrWhiteSpace(p.DisplayLabel))
                {
                    if (structTree is not null) structTree.BeginLeafMcid(stream, pageIndex, "Span");
                    PdfWriterEngine.DrawAlignedLineTopDown(
                        stream, pageHeightPt, p.DisplayLabel, p.XPt + p.SizePt + 5.0, 180.0,
                        p.YPt + p.SizePt * 0.85, item.Field.FontSizePt, PdfFontFamily.Sans,
                        item.Field.TextColorHex, TextAlignment.Left);
                    if (structTree is not null) PdfStructureTreeBuilder.EndMarkedContent(stream);
                }
            }

            pageFormFields.Add(item.Field with
            {
                PageIndex = pageIndex,
                Rect = ComputeUnionRect(radioOpts),
                RadioOptions = radioOpts
            });
            return;
        }

        PdfRect rect = PdfRect.FromTopDown(item.XPt, item.YPt, item.WidthPt, item.HeightPt, pageHeightPt);
        pageFormFields.Add(item.Field with { PageIndex = pageIndex, Rect = rect });
    }

    private static int EmitSingleWidgetField(
        PdfFormFieldDefinition field,
        int pageObjId,
        int f1Id, int f2Id, int f3Id, int f4Id, int? f5Id,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        bool requireEmbeddedFonts = false)
    {
        string fontRes = BuildFontResourceDict(f1Id, f2Id, f3Id, f4Id, f5Id, requireEmbeddedFonts);
        string daFont = requireEmbeddedFonts && f5Id.HasValue ? "/F5" : "/F1";
        int flags = ComputeFieldFlags(field);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<< /Type /Annot /Subtype /Widget /P {pageObjId} 0 R /F 4 /Rect {field.Rect.ToPdfArrayString()} /T {PdfWriterEngine.FormatPdfMetadataString(field.Name)}");

        if (!string.IsNullOrWhiteSpace(field.Tooltip))
            sb.Append(" /TU ").Append(PdfWriterEngine.FormatPdfMetadataString(field.Tooltip));

        string ft = field.Kind switch
        {
            PdfFormFieldKind.Checkbox or PdfFormFieldKind.PushButton => "/Btn",
            PdfFormFieldKind.ComboBox or PdfFormFieldKind.ListBox => "/Ch",
            PdfFormFieldKind.Signature => "/Sig",
            _ => "/Tx"
        };
        sb.Append(" /FT ").Append(ft);
        if (flags != 0) sb.Append(CultureInfo.InvariantCulture, $" /Ff {flags}");

        if (field.Kind == PdfFormFieldKind.Checkbox)
        {
            string onState = string.IsNullOrEmpty(field.OnStateName) ? "Yes" : field.OnStateName;
            string onName = FormatPdfName(onState);
            bool isChecked = IsCheckboxTruthy(field.Value, onState);
            string state = isChecked ? onName : "/Off";
            int onApId = EmitFormXObject(field.Rect, BuildCheckboxAppearance(field, true), fontRes, objects, ref nextId);
            int offApId = EmitFormXObject(field.Rect, BuildCheckboxAppearance(field, false), fontRes, objects, ref nextId);
            sb.Append(CultureInfo.InvariantCulture,
                $" /V {state} /DV {state} /AS {state} /AP << /N << {onName} {onApId} 0 R /Off {offApId} 0 R >> >>");
        }
        else
        {
            if (field.Kind is PdfFormFieldKind.Text or PdfFormFieldKind.MultilineText && field.MaxLength is > 0)
                sb.Append(CultureInfo.InvariantCulture, $" /MaxLen {field.MaxLength.Value}");

            if (field.Kind is PdfFormFieldKind.ComboBox or PdfFormFieldKind.ListBox && field.Options.Count > 0)
            {
                sb.Append(" /Opt [");
                foreach (PdfFormOption opt in field.Options)
                {
                    if (string.Equals(opt.Value, opt.DisplayLabel, StringComparison.Ordinal))
                        sb.Append(' ').Append(PdfWriterEngine.FormatPdfMetadataString(opt.Value));
                    else
                        sb.Append(" [ ").Append(PdfWriterEngine.FormatPdfMetadataString(opt.Value))
                          .Append(' ').Append(PdfWriterEngine.FormatPdfMetadataString(opt.DisplayLabel)).Append(" ]");
                }
                sb.Append(" ]");
            }

            if (field.Kind == PdfFormFieldKind.PushButton)
            {
                string caption = field.Value ?? field.Name;
                sb.Append(" /MK << /CA ").Append(PdfWriterEngine.FormatPdfMetadataString(caption))
                  .Append(" /BG ").Append(FormatColorArray(field.BackgroundHex))
                  .Append(" /BC ").Append(FormatColorArray(field.BorderHex)).Append(" >>");
            }
            else if (field.Kind != PdfFormFieldKind.Signature)
            {
                string da = string.Create(CultureInfo.InvariantCulture,
                    $"({daFont} {PdfWriterEngine.FormatNum(field.FontSizePt)} Tf {PdfWriterEngine.FormatColorOp(field.TextColorHex, false)})");
                sb.Append(" /DA ").Append(da);
                if (!string.IsNullOrEmpty(field.Value))
                    sb.Append(" /V ").Append(PdfWriterEngine.FormatPdfMetadataString(field.Value));
                if (!string.IsNullOrEmpty(field.DefaultValue))
                    sb.Append(" /DV ").Append(PdfWriterEngine.FormatPdfMetadataString(field.DefaultValue));
            }

            string apContent = BuildFieldAppearanceContent(field, field.Value);
            int apId = EmitFormXObject(field.Rect, apContent, fontRes, objects, ref nextId);
            sb.Append(CultureInfo.InvariantCulture, $" /AP << /N {apId} 0 R >>");
        }

        sb.Append(" >>");
        int widgetId = nextId++;
        objects[widgetId] = Encoding.ASCII.GetBytes(sb.ToString());
        return widgetId;
    }

    private static int EmitRadioGroupField(
        PdfFormFieldDefinition field,
        int pageObjId,
        int f1Id, int f2Id, int f3Id, int f4Id, int? f5Id,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        List<int> pageAnnots,
        bool requireEmbeddedFonts = false)
    {
        int parentId = nextId++;
        string fontRes = BuildFontResourceDict(f1Id, f2Id, f3Id, f4Id, f5Id, requireEmbeddedFonts);
        int flags = ComputeFieldFlags(field);
        var kidIds = new List<int>();

        IReadOnlyList<PdfRadioOption> radioOpts = field.RadioOptions.Count > 0
            ? field.RadioOptions
            : [new PdfRadioOption("Option1", "Option 1", field.Rect, field.PageIndex)];

        string? selected = field.Value;
        foreach (PdfRadioOption opt in radioOpts)
        {
            string optState = string.IsNullOrEmpty(opt.Value) ? "Off" : opt.Value;
            string optName = FormatPdfName(optState);
            bool isSelected = !string.IsNullOrEmpty(selected) && string.Equals(selected, opt.Value, StringComparison.Ordinal);
            string asName = isSelected ? optName : "/Off";
            int onApId = EmitFormXObject(opt.Rect, BuildRadioAppearance(field, opt.Rect, true), fontRes, objects, ref nextId);
            int offApId = EmitFormXObject(opt.Rect, BuildRadioAppearance(field, opt.Rect, false), fontRes, objects, ref nextId);

            int kidId = nextId++;
            objects[kidId] = Encoding.ASCII.GetBytes(string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /Annot /Subtype /Widget /Parent {parentId} 0 R /P {pageObjId} 0 R /F 4 /Rect {opt.Rect.ToPdfArrayString()} /AS {asName} /AP << /N << {optName} {onApId} 0 R /Off {offApId} 0 R >> >> >>"));
            kidIds.Add(kidId);
            pageAnnots.Add(kidId);
        }

        var kidsSb = new StringBuilder();
        for (int i = 0; i < kidIds.Count; i++)
        {
            if (i > 0) kidsSb.Append(' ');
            kidsSb.Append(kidIds[i].ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
        }

        string vName = string.IsNullOrEmpty(selected) ? "/Off" : FormatPdfName(selected);
        string dvName = string.IsNullOrEmpty(field.DefaultValue) ? vName : FormatPdfName(field.DefaultValue);
        var parentSb = new StringBuilder();
        parentSb.Append(CultureInfo.InvariantCulture,
            $"<< /FT /Btn /Ff {flags} /T {PdfWriterEngine.FormatPdfMetadataString(field.Name)} /V {vName} /DV {dvName}");
        if (!string.IsNullOrWhiteSpace(field.Tooltip))
            parentSb.Append(" /TU ").Append(PdfWriterEngine.FormatPdfMetadataString(field.Tooltip));
        if (field.Options.Count > 0)
        {
            parentSb.Append(" /Opt [");
            foreach (PdfFormOption opt in field.Options)
                parentSb.Append(' ').Append(PdfWriterEngine.FormatPdfMetadataString(opt.DisplayLabel));
            parentSb.Append(" ]");
        }
        parentSb.Append(CultureInfo.InvariantCulture, $" /Kids [ {kidsSb} ] >>");
        objects[parentId] = Encoding.ASCII.GetBytes(parentSb.ToString());
        return parentId;
    }

    internal static int EmitFormXObject(
        PdfRect rect, string contentOps, string fontResourceDict,
        SortedDictionary<int, byte[]> objects, ref int nextId)
    {
        double w = Math.Max(4.0, rect.Width), h = Math.Max(4.0, rect.Height);
        byte[] compressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(contentOps));
        int objId = nextId++;
        string dict = string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /XObject /Subtype /Form /FormType 1 /BBox [ 0 0 {PdfWriterEngine.FormatNum(w)} {PdfWriterEngine.FormatNum(h)} ] /Resources << /Font {fontResourceDict} >> /Filter /FlateDecode /Length {compressed.Length} >>");
        objects[objId] = PdfWriterEngine.BuildStreamObject(dict, compressed);
        return objId;
    }

    internal static string BuildFontResourceDict(int f1Id, int f2Id, int f3Id, int f4Id, int? f5Id, bool requireEmbeddedFonts = false)
    {
        if (requireEmbeddedFonts && f5Id.HasValue)
            return string.Create(CultureInfo.InvariantCulture, $"<< /F5 {f5Id.Value} 0 R >>");

        return f5Id.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"<< /F1 {f1Id} 0 R /F2 {f2Id} 0 R /F3 {f3Id} 0 R /F4 {f4Id} 0 R /F5 {f5Id.Value} 0 R >>")
            : string.Create(CultureInfo.InvariantCulture, $"<< /F1 {f1Id} 0 R /F2 {f2Id} 0 R /F3 {f3Id} 0 R /F4 {f4Id} 0 R >>");
    }

    internal static bool IsCheckboxTruthy(string? value, string onStateName)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string v = value.Trim();
        return string.Equals(v, onStateName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(v, "on", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(v, "1", StringComparison.Ordinal);
    }

    internal static string FormatPdfName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "/";
        string cleaned = raw.StartsWith('/') ? raw[1..] : raw;
        var sb = new StringBuilder(cleaned.Length + 4);
        sb.Append('/');
        foreach (byte b in Encoding.UTF8.GetBytes(cleaned))
        {
            if (b is <= 0x20 or >= 0x7F or (byte)'#' or (byte)'/' or (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'%')
                sb.Append('#').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            else
                sb.Append((char)b);
        }
        return sb.ToString();
    }

    private static int ComputeFieldFlags(PdfFormFieldDefinition field)
    {
        int flags = field.Kind switch
        {
            PdfFormFieldKind.MultilineText => FlagMultiline,
            PdfFormFieldKind.RadioGroup => FlagRadio | FlagNoToggleToOff,
            PdfFormFieldKind.ComboBox => FlagCombo,
            PdfFormFieldKind.PushButton => FlagPushButton,
            _ => 0
        };
        if (field.IsReadOnly) flags |= FlagReadOnly;
        if (field.IsRequired) flags |= FlagRequired;
        return flags;
    }

    private static string FormatColorArray(string hex)
    {
        string n = DocumentColor.NormalizeHex(hex);
        return string.Create(CultureInfo.InvariantCulture,
            $"[ {PdfWriterEngine.FormatNum(Convert.ToInt32(n[..2], 16) / 255.0)} {PdfWriterEngine.FormatNum(Convert.ToInt32(n.Substring(2, 2), 16) / 255.0)} {PdfWriterEngine.FormatNum(Convert.ToInt32(n.Substring(4, 2), 16) / 255.0)} ]");
    }

    private static PdfRect ComputeUnionRect(List<PdfRadioOption> options)
    {
        if (options.Count == 0) return default;
        double l = double.MaxValue, b = double.MaxValue, r = double.MinValue, t = double.MinValue;
        foreach (PdfRadioOption opt in options)
        {
            l = Math.Min(l, opt.Rect.Left);
            b = Math.Min(b, opt.Rect.Bottom);
            r = Math.Max(r, opt.Rect.Right);
            t = Math.Max(t, opt.Rect.Top);
        }
        return new PdfRect(l, b, r, t);
    }
}
