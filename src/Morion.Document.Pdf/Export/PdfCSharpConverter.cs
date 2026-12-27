using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Morion.Document.Pdf;

namespace Morion.Document.Export;

internal static class PdfCSharpConverter
{
    public static DocumentCSharpExportResult Convert(byte[] pdfBytes, DocumentCSharpExportOptions options)
    {
        var readOptions = string.IsNullOrEmpty(options.PdfPassword)
            ? null
            : new PdfReadOptions { Password = options.PdfPassword };

        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes, readOptions);
        var layouts = new List<PdfPageLayout>(reader.PageCount);
        for (int i = 0; i < reader.PageCount; i++)
        {
            layouts.Add(PdfPageLayoutExtractor.Extract(reader, reader.Pages[i]));
        }

        IReadOnlyList<PdfFormFieldDefinition> formFields = PdfAcroFormParser.Parse(reader);
        IReadOnlyList<PdfOptionalLayerInfo> allLayers = PdfOptionalContentOperations.ReadLayers(reader);
        var referencedLayers = FilterReferencedLayers(reader, allLayers);

        var assets = new List<DocumentCSharpAsset>();
        var warnings = new List<string>();
        var extraUsings = new SortedSet<string>(StringComparer.Ordinal) { "Morion.Document.Pdf" };
        bool usesFileIo = false;

        var sb = new StringBuilder(4096);
        sb.AppendLine("var pdf = MorionDocument.CreatePdf();");
        if (reader.PdfVersion.StartsWith("2.", StringComparison.Ordinal))
        {
            sb.AppendLine("pdf.WithPdfVersion(PdfVersion.Pdf20);");
        }

        CSharpCodeFormattingHelper.EmitMetadataChain(
            sb, "pdf", options,
            reader.Metadata.Title,
            reader.Metadata.Author,
            reader.Metadata.Subject,
            reader.Metadata.Keywords);

        bool allSameSize = AreAllPagesUniformSize(layouts);
        PdfPageSize firstSize = layouts.Count > 0
            ? new PdfPageSize(layouts[0].WidthPt, layouts[0].HeightPt)
            : PdfPageSize.A4Portrait;
        sb.AppendLine(CultureInfo.InvariantCulture, $"pdf.WithPageSize({FormatPageSizeExpr(firstSize)});");

        int lineCount = 0;
        int tableCount = 0;
        int imageCount = 0;

        var ocgLayerIdByObjNum = new Dictionary<int, string>(referencedLayers.Count);
        for (int i = 0; i < referencedLayers.Count; i++)
        {
            ocgLayerIdByObjNum[referencedLayers[i].ObjectNumber] = $"layer_{i + 1}";
        }

        var bodySb = new StringBuilder(4096);
        bool useComposable = allSameSize && formFields.Count == 0 && layouts.Count > 0;
        if (useComposable)
        {
            EmitComposablePages(
                bodySb, layouts, ocgLayerIdByObjNum, options, assets, warnings,
                ref usesFileIo, ref lineCount, ref tableCount, ref imageCount);
        }
        else
        {
            EmitPerPageFlow(
                bodySb, layouts, formFields, options, assets, warnings,
                ref usesFileIo, ref lineCount, ref tableCount, ref imageCount);
        }

        string bodyCode = bodySb.ToString();
        int emittedLayerCount = 0;
        for (int i = 0; i < referencedLayers.Count; i++)
        {
            PdfOptionalLayerInfo layer = referencedLayers[i];
            string layerId = $"layer_{i + 1}";
            string escapedId = CSharpCodeFormattingHelper.EscapeString(layerId);
            if (!bodyCode.Contains($".OptionalLayer({escapedId})", StringComparison.Ordinal))
                continue;
            string safeLayerName = string.IsNullOrWhiteSpace(layer.Name) ? layerId : layer.Name;
            sb.AppendLine(CultureInfo.InvariantCulture, $"pdf.DefineLayer({escapedId}, {CSharpCodeFormattingHelper.EscapeString(safeLayerName)}, visibleByDefault: {(layer.IsVisibleByDefault ? "true" : "false")});");
            emittedLayerCount++;
        }
        sb.Append(bodyCode);

        string code = CSharpCodeFormattingHelper.WrapDocumentCode(
            options,
            DocumentCSharpSourceKind.Pdf,
            extraUsings,
            usesFileIo,
            sb.ToString(),
            "pdf",
            "generated_document.pdf");

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pages"] = CSharpCodeFormattingHelper.FormatInt(layouts.Count),
            ["lines"] = CSharpCodeFormattingHelper.FormatInt(lineCount),
            ["tables"] = CSharpCodeFormattingHelper.FormatInt(tableCount),
            ["images"] = CSharpCodeFormattingHelper.FormatInt(imageCount),
            ["formFields"] = CSharpCodeFormattingHelper.FormatInt(formFields.Count),
            ["layers"] = CSharpCodeFormattingHelper.FormatInt(emittedLayerCount),
            ["mode"] = useComposable ? "Composable" : "PerPage"
        };

        return new DocumentCSharpExportResult(
            code,
            DocumentCSharpSourceKind.Pdf,
            options.CodeStyle,
            options.ImageMode,
            assets,
            stats,
            warnings);
    }

    private static void EmitComposablePages(
        StringBuilder sb,
        List<PdfPageLayout> layouts,
        Dictionary<int, string> ocgLayerIdByObjNum,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        ref bool usesFileIo,
        ref int lineCount,
        ref int tableCount,
        ref int imageCount)
    {
        string WithLayerPrefix(string baseTarget, int? ocgObjNum)
        {
            if (ocgObjNum.HasValue && ocgLayerIdByObjNum.TryGetValue(ocgObjNum.Value, out string? layerId))
                return $"{baseTarget}.OptionalLayer({CSharpCodeFormattingHelper.EscapeString(layerId)})";
            return baseTarget;
        }

        sb.AppendLine("pdf.Compose(root =>");
        sb.AppendLine("{");
        sb.AppendLine("    root.Column(col =>");
        sb.AppendLine("    {");

        for (int p = 0; p < layouts.Count; p++)
        {
            if (p > 0)
            {
                sb.AppendLine("        col.Item().PageBreak();");
            }

            if (options.IncludeComments)
            {
                sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"        // Page {p + 1}"));
            }

            PdfPageLayout layout = layouts[p];
            var consumedLines = new HashSet<int>();
            List<PdfDetectedGridTable> tables = PdfLayoutGeometryHelper.DetectGridTables(layout, consumedLines);

            var items = new List<(double TopPt, int Seq, string Code)>();
            int seq = 0;

            foreach (PdfDetectedGridTable table in tables)
            {
                string tableCode = BuildComposableTableStatement("        col.Item()", table);
                items.Add((table.TopPt, seq++, tableCode));
                tableCount++;
            }

            foreach (PdfLayoutRule rule in layout.Rules)
            {
                if (!rule.IsHorizontal || rule.LengthPt < layout.WidthPt * 0.25) continue;
                string colorHex = NormalizeHashHex(rule.ColorHex, "CBD5E1");
                string target = WithLayerPrefix("        col.Item()", rule.OcgObjectNumber);
                string stmt = $"{target}.LineHorizontal({CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.5, rule.WidthPt))}, {CSharpCodeFormattingHelper.EscapeString(colorHex)});";
                items.Add((rule.TopPt, seq++, stmt));
            }

            foreach (PdfLayoutImage img in layout.Images)
            {
                imageCount++;
                bool reg = CSharpCodeFormattingHelper.RegisterImageAsset(
                    assets, img.EncodedBytes, options, out string? expr, out string? comment, out bool fileIo, warnings);
                if (fileIo) usesFileIo = true;

                string target = WithLayerPrefix("        col.Item()", img.OcgObjectNumber);
                string stmt = reg
                    ? string.Create(CultureInfo.InvariantCulture,
                        $"{target}.Image({expr}, maxWidthPt: {CSharpCodeFormattingHelper.FormatDouble(Math.Max(24.0, img.WidthPt))}, maxHeightPt: {CSharpCodeFormattingHelper.FormatDouble(Math.Max(24.0, img.HeightPt))});")
                    : $"        {comment}";
                items.Add((img.TopPt, seq++, stmt));
            }

            var handledLineIndices = new HashSet<int>(consumedLines);
            for (int rIdx = 0; rIdx < layout.Rectangles.Count; rIdx++)
            {
                PdfLayoutRect rect = layout.Rectangles[rIdx];
                bool isStyledCard = rect.CornerRadiusPt >= 2.0 || (!string.IsNullOrEmpty(rect.FillColorHex) && rect.WidthPt >= layout.WidthPt * 0.25 && rect.HeightPt >= 22.0);
                if (!isStyledCard) continue;

                var cardLines = new List<PdfLayoutLine>();
                for (int lIdx = 0; lIdx < layout.Lines.Count; lIdx++)
                {
                    if (handledLineIndices.Contains(lIdx)) continue;
                    PdfLayoutLine ln = layout.Lines[lIdx];
                    if (ln.ContainerRectIndex == rIdx || rect.ContainsPoint(ln.CenterXPt, ln.CenterYPt))
                    {
                        cardLines.Add(ln);
                        handledLineIndices.Add(lIdx);
                    }
                }

                if (cardLines.Count == 0) continue;
                lineCount += cardLines.Count;

                int? cardOcg = rect.OcgObjectNumber ?? cardLines[0].OcgObjectNumber;
                var cardChain = new StringBuilder(WithLayerPrefix("        col.Item()", cardOcg));
                if (!string.IsNullOrEmpty(rect.FillColorHex))
                {
                    cardChain.Append(CultureInfo.InvariantCulture, $".Background({CSharpCodeFormattingHelper.EscapeString(NormalizeHashHex(rect.FillColorHex, "F8FAFC"))})");
                }
                if (!string.IsNullOrEmpty(rect.StrokeColorHex))
                {
                    cardChain.Append(CultureInfo.InvariantCulture, $".Border({CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.5, rect.StrokeWidthPt))}, {CSharpCodeFormattingHelper.EscapeString(NormalizeHashHex(rect.StrokeColorHex, "CBD5E1"))})");
                }
                if (rect.CornerRadiusPt > 0.5)
                {
                    cardChain.Append(CultureInfo.InvariantCulture, $".CornerRadius({CSharpCodeFormattingHelper.FormatDouble(rect.CornerRadiusPt)})");
                }
                cardChain.Append(".Padding(8).Column(card =>\n        {\n");
                foreach (PdfLayoutLine cl in cardLines)
                {
                    cardChain.Append(BuildComposableTextStatement("            card.Item()", cl)).Append('\n');
                }
                cardChain.Append("        });");
                items.Add((rect.TopPt, seq++, cardChain.ToString()));
            }

            for (int lIdx = 0; lIdx < layout.Lines.Count; lIdx++)
            {
                if (handledLineIndices.Contains(lIdx)) continue;
                PdfLayoutLine ln = layout.Lines[lIdx];
                if (string.IsNullOrWhiteSpace(ln.Text)) continue;
                if (ln.Runs.Count > 0 && ln.Runs.All(r => r.IsLikelyWatermark)) continue;

                lineCount++;
                string target = WithLayerPrefix("        col.Item()", ln.OcgObjectNumber);
                items.Add((ln.TopPt, seq++, BuildComposableTextStatement(target, ln)));
            }

            foreach (var item in items.OrderBy(i => i.TopPt).ThenBy(i => i.Seq))
            {
                sb.AppendLine(item.Code);
            }
        }

        sb.AppendLine("    });");
        sb.AppendLine("});");
    }

    private static void EmitPerPageFlow(
        StringBuilder sb,
        List<PdfPageLayout> layouts,
        IReadOnlyList<PdfFormFieldDefinition> formFields,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        ref bool usesFileIo,
        ref int lineCount,
        ref int tableCount,
        ref int imageCount)
    {
        for (int p = 0; p < layouts.Count; p++)
        {
            PdfPageLayout layout = layouts[p];
            var size = new PdfPageSize(layout.WidthPt, layout.HeightPt);
            sb.AppendLine(CultureInfo.InvariantCulture, $"pdf.AddPage({FormatPageSizeExpr(size)}, page =>");
            sb.AppendLine("{");

            var consumedLines = new HashSet<int>();
            List<PdfDetectedGridTable> tables = PdfLayoutGeometryHelper.DetectGridTables(layout, consumedLines);
            var items = new List<(double TopPt, int Seq, string Code)>();
            int seq = 0;

            foreach (PdfDetectedGridTable table in tables)
            {
                items.Add((table.TopPt, seq++, BuildPageTableStatement(table)));
                tableCount++;
            }

            foreach (PdfLayoutRule rule in layout.Rules)
            {
                if (!rule.IsHorizontal || rule.LengthPt < layout.WidthPt * 0.25) continue;
                string colorHex = NormalizeHashHex(rule.ColorHex, "CBD5E1");
                items.Add((rule.TopPt, seq++, $"    page.AddHorizontalRule({CSharpCodeFormattingHelper.EscapeString(colorHex)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(0.5, rule.WidthPt))});"));
            }

            foreach (PdfLayoutImage img in layout.Images)
            {
                imageCount++;
                bool reg = CSharpCodeFormattingHelper.RegisterImageAsset(
                    assets, img.EncodedBytes, options, out string? expr, out string? comment, out bool fileIo, warnings);
                if (fileIo) usesFileIo = true;

                string stmt = reg
                    ? string.Create(CultureInfo.InvariantCulture,
                        $"    page.AddImage({expr}, maxWidthPt: {CSharpCodeFormattingHelper.FormatDouble(Math.Max(24.0, img.WidthPt))}, maxHeightPt: {CSharpCodeFormattingHelper.FormatDouble(Math.Max(24.0, img.HeightPt))});")
                    : $"    {comment}";
                items.Add((img.TopPt, seq++, stmt));
            }

            for (int lIdx = 0; lIdx < layout.Lines.Count; lIdx++)
            {
                if (consumedLines.Contains(lIdx)) continue;
                PdfLayoutLine ln = layout.Lines[lIdx];
                if (string.IsNullOrWhiteSpace(ln.Text)) continue;
                if (ln.Runs.Count > 0 && ln.Runs.All(r => r.IsLikelyWatermark)) continue;

                lineCount++;
                string colorHex = NormalizeHashHex(ln.ColorHex, "1E293B");
                string stmt = $"    page.AddParagraph({CSharpCodeFormattingHelper.EscapeString(ln.Text)}, {CSharpCodeFormattingHelper.FormatDouble(Math.Max(6.0, ln.FontSizePt), 1)}, {(ln.IsBold ? "true" : "false")}, {CSharpCodeFormattingHelper.EscapeString(colorHex)}, TextAlignment.{ln.Alignment}, {(ln.IsMonospace ? "true" : "false")});";
                items.Add((ln.TopPt, seq++, stmt));
            }

            foreach (var item in items.OrderBy(i => i.TopPt).ThenBy(i => i.Seq))
            {
                sb.AppendLine(item.Code);
            }

            foreach (PdfFormFieldDefinition field in formFields.Where(f => f.PageIndex == p))
            {
                EmitFormField(sb, field);
            }

            sb.AppendLine("});");
        }
    }

    private static string BuildComposableTextStatement(string targetPrefix, PdfLayoutLine line)
    {
        if (line.Runs.Count <= 1)
        {
            string hex = NormalizeHashHex(line.ColorHex, "1E293B");
            var calls = new StringBuilder();
            calls.Append(CultureInfo.InvariantCulture, $".FontSize({CSharpCodeFormattingHelper.FormatDouble(Math.Max(6.0, line.FontSizePt), 1)})");
            if (line.IsBold) calls.Append(".Bold()");
            if (line.IsItalic) calls.Append(".Italic()");
            if (line.IsMonospace) calls.Append(".Monospace()");
            calls.Append(CultureInfo.InvariantCulture, $".Color({CSharpCodeFormattingHelper.EscapeString(hex)})");
            return $"{targetPrefix}.Text({CSharpCodeFormattingHelper.EscapeString(line.Text)}){calls};";
        }

        var sb = new StringBuilder();
        sb.Append(targetPrefix).AppendLine(".Text(text =>");
        sb.Append(targetPrefix.StartsWith("            ", StringComparison.Ordinal) ? "            " : "        ").AppendLine("{");
        string innerIndent = targetPrefix.StartsWith("            ", StringComparison.Ordinal) ? "                " : "            ";
        foreach (PdfLayoutTextRun run in line.Runs)
        {
            if (string.IsNullOrEmpty(run.Text)) continue;
            string hex = NormalizeHashHex(run.ColorHex, "1E293B");
            var calls = new StringBuilder();
            calls.Append(CultureInfo.InvariantCulture, $".FontSize({CSharpCodeFormattingHelper.FormatDouble(Math.Max(6.0, run.FontSizePt), 1)})");
            if (run.IsBold) calls.Append(".Bold()");
            if (run.IsItalic) calls.Append(".Italic()");
            if (run.IsMonospace) calls.Append(".Monospace()");
            calls.Append(CultureInfo.InvariantCulture, $".Color({CSharpCodeFormattingHelper.EscapeString(hex)})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"{innerIndent}text.Span({CSharpCodeFormattingHelper.EscapeString(run.Text)}){calls};");
        }
        sb.Append(targetPrefix.StartsWith("            ", StringComparison.Ordinal) ? "            " : "        ").Append("});");
        return sb.ToString();
    }

    private static string BuildComposableTableStatement(string targetPrefix, PdfDetectedGridTable table)
    {
        var sb = new StringBuilder();
        sb.Append(targetPrefix).AppendLine(".Table(t =>");
        sb.AppendLine("        {");
        AppendTableRows(sb, table, "            ");
        sb.Append("        });");
        return sb.ToString();
    }

    private static string BuildPageTableStatement(PdfDetectedGridTable table)
    {
        var sb = new StringBuilder();
        sb.AppendLine("    page.AddTable(t =>");
        sb.AppendLine("    {");
        AppendTableRows(sb, table, "        ");
        sb.Append("    });");
        return sb.ToString();
    }

    private static void AppendTableRows(StringBuilder sb, PdfDetectedGridTable table, string indent)
    {
        for (int r = 0; r < table.RowCount; r++)
        {
            string rowMethod = (r == 0 && table.FirstRowIsHeader) ? "AddHeaderRow" : "AddRow";
            sb.Append(indent).Append("t.").Append(rowMethod).AppendLine("(r =>");
            sb.Append(indent).AppendLine("{");
            for (int c = 0; c < table.ColumnCount; c++)
            {
                PdfDetectedGridCell cell = table.Cells[r, c];
                if (cell.IsMergedContinuation) continue;
                var calls = new List<string>();
                if (cell.ColSpan > 1) calls.Add($".ColSpan({CSharpCodeFormattingHelper.FormatInt(cell.ColSpan)})");
                if (cell.RowSpan > 1) calls.Add($".RowSpan({CSharpCodeFormattingHelper.FormatInt(cell.RowSpan)})");
                if (!string.IsNullOrEmpty(cell.FillColorHex)) calls.Add($".Shading({CSharpCodeFormattingHelper.EscapeString(NormalizeHashHex(cell.FillColorHex, "FFFFFF"))})");
                if (cell.IsBold) calls.Add(".Bold()");
                if (!string.IsNullOrEmpty(cell.TextColorHex)) calls.Add($".Color({CSharpCodeFormattingHelper.EscapeString(NormalizeHashHex(cell.TextColorHex, "1E293B"))})");
                if (cell.Alignment != TextAlignment.Left) calls.Add($".Align(TextAlignment.{cell.Alignment})");

                string escText = CSharpCodeFormattingHelper.EscapeString(cell.Text);
                if (calls.Count == 0)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    r.AddCell({escText});");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"{indent}    r.AddCell({escText}, c => c{string.Concat(calls)});");
                }
            }
            sb.Append(indent).AppendLine("});");
        }
    }

    private static void EmitFormField(StringBuilder sb, PdfFormFieldDefinition f)
    {
        if (string.IsNullOrWhiteSpace(f.FullName)) return;
        string name = CSharpCodeFormattingHelper.EscapeString(f.FullName);
        string defVal = CSharpCodeFormattingHelper.EscapeString(f.Value ?? f.DefaultValue);
        switch (f.Kind)
        {
            case PdfFormFieldKind.MultilineText:
                sb.AppendLine(CultureInfo.InvariantCulture, $"    page.AddMultilineTextField({name}, defaultValue: {defVal});");
                break;
            case PdfFormFieldKind.Checkbox:
                bool checkedFlag = string.Equals(f.Value ?? f.DefaultValue, f.OnStateName, StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(f.Value ?? f.DefaultValue, "Yes", StringComparison.OrdinalIgnoreCase);
                sb.AppendLine(CultureInfo.InvariantCulture, $"    page.AddCheckBox({name}, isChecked: {(checkedFlag ? "true" : "false")});");
                break;
            case PdfFormFieldKind.ComboBox:
            case PdfFormFieldKind.ListBox:
                string[] labels = f.Options.Count > 0 ? f.Options.Select(o => CSharpCodeFormattingHelper.EscapeString(o.Value)).ToArray() : ["\"Option 1\""];
                string method = f.Kind == PdfFormFieldKind.ComboBox ? "AddComboBox" : "AddListBox";
                sb.AppendLine(CultureInfo.InvariantCulture, $"    page.{method}({name}, null, new[] {{ {string.Join(", ", labels)} }}, {defVal});");
                break;
            case PdfFormFieldKind.RadioGroup:
                string[] radioOpts = f.Options.Count > 0
                    ? f.Options.Select(o => $"new PdfFormOption({CSharpCodeFormattingHelper.EscapeString(o.Value)}, {CSharpCodeFormattingHelper.EscapeString(o.DisplayLabel)})").ToArray()
                    : (f.RadioOptions.Count > 0
                        ? f.RadioOptions.Select(o => $"new PdfFormOption({CSharpCodeFormattingHelper.EscapeString(o.Value)}, {CSharpCodeFormattingHelper.EscapeString(o.DisplayLabel)})").ToArray()
                        : ["new PdfFormOption(\"A\", \"Option A\")"]);
                sb.AppendLine(CultureInfo.InvariantCulture, $"    page.AddRadioGroup({name}, null, new[] {{ {string.Join(", ", radioOpts)} }}, {defVal});");
                break;
            case PdfFormFieldKind.PushButton:
                sb.AppendLine(CultureInfo.InvariantCulture, $"    page.AddPushButton({name}, {CSharpCodeFormattingHelper.EscapeString(f.Value ?? "Submit")});");
                break;
            case PdfFormFieldKind.Signature:
                sb.AppendLine(CultureInfo.InvariantCulture, $"    page.AddSignatureField({name});");
                break;
            default:
                sb.AppendLine(CultureInfo.InvariantCulture, $"    page.AddTextField({name}, defaultValue: {defVal});");
                break;
        }
    }

    private static bool AreAllPagesUniformSize(List<PdfPageLayout> layouts)
    {
        if (layouts.Count <= 1) return true;
        double w0 = layouts[0].WidthPt;
        double h0 = layouts[0].HeightPt;
        for (int i = 1; i < layouts.Count; i++)
        {
            if (Math.Abs(layouts[i].WidthPt - w0) > 2.0 || Math.Abs(layouts[i].HeightPt - h0) > 2.0)
            {
                return false;
            }
        }
        return true;
    }

    private static string FormatPageSizeExpr(PdfPageSize size)
    {
        if (ApproxEqual(size, PdfPageSize.A4Portrait)) return "PdfPageSize.A4Portrait";
        if (ApproxEqual(size, PdfPageSize.A4Landscape)) return "PdfPageSize.A4Landscape";
        if (ApproxEqual(size, PdfPageSize.LetterPortrait)) return "PdfPageSize.LetterPortrait";
        if (ApproxEqual(size, PdfPageSize.LetterLandscape)) return "PdfPageSize.LetterLandscape";
        if (ApproxEqual(size, PdfPageSize.Slide16x9)) return "PdfPageSize.Slide16x9";
        if (ApproxEqual(size, PdfPageSize.Slide4x3)) return "PdfPageSize.Slide4x3";
        return $"new PdfPageSize({CSharpCodeFormattingHelper.FormatDouble(size.WidthPt)}, {CSharpCodeFormattingHelper.FormatDouble(size.HeightPt)})";
    }

    private static bool ApproxEqual(PdfPageSize a, PdfPageSize b) =>
        Math.Abs(a.WidthPt - b.WidthPt) <= 2.5 && Math.Abs(a.HeightPt - b.HeightPt) <= 2.5;

    private static List<PdfOptionalLayerInfo> FilterReferencedLayers(
        PdfReaderDocument reader,
        IReadOnlyList<PdfOptionalLayerInfo> layers)
    {
        if (layers.Count == 0) return [];
        var referencedObjIds = new HashSet<int>();
        for (int p = 0; p < reader.Pages.Count; p++)
        {
            PdfReaderPage page = reader.Pages[p];
            if (!page.EffectiveResources.TryGet("Properties", out PdfObject? rawProps) ||
                reader.ResolveDict(rawProps) is not { } propsDict)
            {
                continue;
            }
            string contentText = ReadMergedPageContentText(reader, page.PageDict);
            if (!contentText.Contains("/OC ", StringComparison.Ordinal))
                continue;

            foreach (KeyValuePair<string, PdfObject> kvp in propsDict.Entries)
            {
                if (kvp.Value is PdfIndirectRef rf &&
                    contentText.Contains($"/{kvp.Key} BDC", StringComparison.Ordinal))
                {
                    referencedObjIds.Add(rf.ObjectNumber);
                }
            }
        }

        var used = new List<PdfOptionalLayerInfo>(layers.Count);
        foreach (PdfOptionalLayerInfo layer in layers)
        {
            if (referencedObjIds.Contains(layer.ObjectNumber))
                used.Add(layer);
        }
        return used;
    }

    private static string ReadMergedPageContentText(PdfReaderDocument reader, PdfDict pageDict)
    {
        if (!pageDict.TryGet("Contents", out PdfObject? rawContents))
            return string.Empty;
        PdfObject? resolved = reader.Resolve(rawContents);
        if (resolved is PdfStream single)
            return Encoding.Latin1.GetString(reader.GetStreamBytes(single));
        if (resolved is PdfArray arr)
        {
            var sb = new StringBuilder();
            foreach (PdfObject item in arr.Items)
            {
                if (reader.Resolve(item) is PdfStream part)
                {
                    byte[] decoded = reader.GetStreamBytes(part);
                    if (decoded.Length > 0)
                        sb.Append(Encoding.Latin1.GetString(decoded)).Append('\n');
                }
            }
            return sb.ToString();
        }
        return string.Empty;
    }

    private static string NormalizeHashHex(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "#" + fallback;
        return DocumentColor.TryNormalizeHex(raw, out string norm) ? "#" + norm : "#" + fallback;
    }
}
