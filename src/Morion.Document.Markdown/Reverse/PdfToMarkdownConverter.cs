using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Morion.Document.Equations;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Markdown.Reverse;

/// <summary>將 PDF 文件（透過版面場景萃取之表格、粗斜體／等寬樣式、清單、任務清單、超連結、多欄順序、內嵌圖片、中繼資料與公式 metadata）轉換為 Markdown。</summary>
internal static partial class PdfToMarkdownConverter
{
    private static readonly List<PdfEquationAnnotation> EmptyPageEquations = [];

    private enum FlowItemKind : byte
    {
        Table = 0,
        Equation = 1,
        ListItem = 2,
        Heading = 3,
        Paragraph = 4
    }

    private readonly record struct FlowItem(
        int ColumnIndex,
        double TopPt,
        int Order,
        FlowItemKind Kind,
        int IndexOrLevel,
        string? Prefix,
        string? Text,
        bool AppendTrailingBlankLine);

    private readonly record struct EquationBoxPt(double Left, double Top, double Right, double Bottom);
    [GeneratedRegex(@"^\[(?<chk>[ xX])\]\s+")]
    private static partial Regex PlainTaskPrefixRegex();

    [GeneratedRegex(@"^(?:\*{1,3}|_{1,3})?\[(?<chk>[ xX])\](?:\*{1,3}|_{1,3})?\s+")]
    private static partial Regex FormattedTaskPrefixRegex();

    [GeneratedRegex(@"^[\u2022\u25CF\u25E6\u25AA\u2023\-\*]\s+")]
    private static partial Regex BulletPrefixRegex();

    [GeneratedRegex(@"^(?:\*{1,3}|_{1,3})?[\u2022\u25CF\u25E6\u25AA\u2023\-\*](?:\*{1,3}|_{1,3})?\s+")]
    private static partial Regex FormattedBulletPrefixRegex();

    [GeneratedRegex(@"^(?<num>\d{1,3})[\.\)]\s+")]
    private static partial Regex NumberedPrefixRegex();

    [GeneratedRegex(@"^(?:\*{1,3}|_{1,3})?(?<num>\d{1,3})[\.\)](?:\*{1,3}|_{1,3})?\s+")]
    private static partial Regex FormattedNumberedPrefixRegex();

    private sealed record VisualLine(
        List<PdfRenderTextRun> Runs,
        string PlainText,
        string FormattedText,
        double LeftPt,
        double TopPt,
        double RightPt,
        double BottomPt,
        double BaselinePt,
        double AvgFontSizePt,
        int ColumnIndex = 0);

    private sealed record DetectedTable(
        double LeftPt,
        double RightPt,
        double TopPt,
        double BottomPt,
        List<List<string>> Rows);

    public static DocumentToMarkdownResult Convert(byte[] pdfBytes, DocumentToMarkdownOptions options)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);

        var readOpts = string.IsNullOrEmpty(options.PdfPassword) ? null : new PdfReadOptions { Password = options.PdfPassword };
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOpts);

        IReadOnlyList<PdfPageRenderScene> scenes = doc.ExtractPageRenderScenes();
        IReadOnlyList<PdfEquationAnnotation> equations = doc.ExtractEquationMetadata();
        IReadOnlyList<PdfFormFieldDefinition> formFields = doc.GetFormFields();
        Dictionary<int, List<PdfPageLinkBox>> linksByPage = ExtractPageLinkAnnotations(doc, pdfBytes, scenes);

        Dictionary<int, List<PdfEquationAnnotation>>? equationsByPage = null;
        if (equations.Count > 0)
        {
            equationsByPage = new Dictionary<int, List<PdfEquationAnnotation>>();
            for (int i = 0; i < equations.Count; i++)
            {
                PdfEquationAnnotation eq = equations[i];
                if (string.IsNullOrWhiteSpace(eq.Latex)) continue;
                if (!equationsByPage.TryGetValue(eq.PageNumber, out List<PdfEquationAnnotation>? eqList))
                {
                    eqList = [];
                    equationsByPage[eq.PageNumber] = eqList;
                }
                eqList.Add(eq);
            }
        }

        var assets = new List<MarkdownDocumentAsset>();
        var warnings = new List<string>();
        var sb = new StringBuilder(Math.Max(2048, doc.PageCount * 1024));

        if (options.IncludeYamlFrontMatter &&
            (!string.IsNullOrWhiteSpace(doc.Metadata.Title) ||
             !string.IsNullOrWhiteSpace(doc.Metadata.Author) ||
             !string.IsNullOrWhiteSpace(doc.Metadata.Subject)))
        {
            sb.AppendLine("---");
            if (!string.IsNullOrWhiteSpace(doc.Metadata.Title)) sb.Append("title: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(doc.Metadata.Title!));
            if (!string.IsNullOrWhiteSpace(doc.Metadata.Author)) sb.Append("author: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(doc.Metadata.Author!));
            if (!string.IsNullOrWhiteSpace(doc.Metadata.Subject)) sb.Append("subject: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(doc.Metadata.Subject!));
            sb.AppendLine("---").AppendLine();
        }

        int lineCount = 0;
        int tableCount = 0;
        for (int p = 0; p < doc.Pages.Count; p++)
        {
            if (p > 0)
            {
                sb.AppendLine("---").AppendLine();
            }

            PdfReaderPage page = doc.Pages[p];
            PdfPageRenderScene? scene = p < scenes.Count ? scenes[p] : null;
            List<PdfEquationAnnotation> pageEquations =
                equationsByPage is not null && equationsByPage.TryGetValue(page.PageNumber, out List<PdfEquationAnnotation>? foundEqs)
                    ? foundEqs
                    : EmptyPageEquations;
            linksByPage.TryGetValue(page.PageNumber, out List<PdfPageLinkBox>? pageLinks);
            bool hasSceneImages = scene is not null && (scene.Images.Count > 0 || scene.BackgroundImage is { EncodedBytes.Length: > 0 });

            if (scene is not null && scene.TextRuns.Count > 0)
            {
                EmitSceneContent(scene, pageEquations, pageLinks, sb, ref lineCount, ref tableCount);
            }
            else
            {
                string raw = page.ExtractText();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    foreach (string line in raw.Split('\n'))
                    {
                        string trimmed = line.Trim();
                        if (!string.IsNullOrEmpty(trimmed))
                        {
                            lineCount++;
                            sb.AppendLine(trimmed).AppendLine();
                        }
                    }
                }
                else if (pageEquations.Count == 0 && !hasSceneImages)
                {
                    warnings.Add(string.Create(CultureInfo.InvariantCulture,
                        $"Page {page.PageNumber} contains no extractable text layer."));
                }
                else if (hasSceneImages)
                {
                    warnings.Add(string.Create(CultureInfo.InvariantCulture,
                        $"Page {page.PageNumber} has images but no searchable text layer (consider OCR)."));
                }

                foreach (PdfEquationAnnotation eq in pageEquations)
                {
                    sb.AppendLine("$$").AppendLine(eq.Latex.Trim()).AppendLine("$$").AppendLine();
                }
            }

            EmitPageImages(page, scene, options, assets, warnings, sb);
        }

        if (formFields.Count > 0)
        {
            sb.AppendLine("## Interactive Form Fields").AppendLine();
            sb.AppendLine("| Field | Value |");
            sb.AppendLine("| :--- | :--- |");
            foreach (PdfFormFieldDefinition field in formFields)
            {
                sb.Append("| ").Append(SanitizeTableCell(field.Name))
                  .Append(" | ").Append(SanitizeTableCell(field.Value ?? string.Empty))
                  .AppendLine(" |");
            }
            sb.AppendLine();
        }

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pages"] = doc.PageCount.ToString(CultureInfo.InvariantCulture),
            ["lines"] = lineCount.ToString(CultureInfo.InvariantCulture),
            ["tables"] = tableCount.ToString(CultureInfo.InvariantCulture),
            ["equations"] = equations.Count.ToString(CultureInfo.InvariantCulture),
            ["images"] = assets.Count.ToString(CultureInfo.InvariantCulture),
            ["formFields"] = formFields.Count.ToString(CultureInfo.InvariantCulture)
        };

        return new DocumentToMarkdownResult(sb.ToString().TrimEnd() + "\n", MarkdownSourceDocumentKind.Pdf, assets, stats, warnings);
    }

    private static void EmitPageImages(
        PdfReaderPage page,
        PdfPageRenderScene? scene,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        StringBuilder sb)
    {
        if (scene is not null && (scene.Images.Count > 0 || scene.BackgroundImage is { EncodedBytes.Length: > 0 }))
        {
            if (scene.BackgroundImage is { EncodedBytes.Length: > 0 } bgImg)
            {
                EmitSingleSceneImage(bgImg, options, assets, sb);
            }

            foreach (PdfRenderImage img in scene.Images)
            {
                if (img.EncodedBytes.Length == 0) continue;
                EmitSingleSceneImage(img, options, assets, sb);
            }

            return;
        }

        IReadOnlyList<PdfExtractedImage> images = page.GetImages();
        foreach (PdfExtractedImage img in images)
        {
            byte[]? encoded = null;
            string? extHint = null;
            if (string.Equals(img.Filter, "DCTDecode", StringComparison.OrdinalIgnoreCase) && img.RawBytes is { Length: > 0 })
            {
                encoded = img.RawBytes;
                extHint = ".jpg";
            }
            else if (img.TryGetPngBytes(out byte[] pngBytes) && pngBytes.Length > 0)
            {
                encoded = pngBytes;
                extHint = ".png";
            }
            else
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture,
                    $"Page {page.PageNumber}: skipped undecodable image ({img.WidthPx}x{img.HeightPx}, filter '{img.Filter ?? "Raw"}')."));
            }

            if (encoded is { Length: > 0 })
            {
                var imgSb = new StringBuilder();
                WordToMarkdownConverter.EmitImageToken(encoded, extHint, options, assets, imgSb);
                if (imgSb.Length > 0)
                {
                    sb.AppendLine(imgSb.ToString()).AppendLine();
                }
            }
        }
    }

    private static void EmitSingleSceneImage(
        PdfRenderImage img,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        StringBuilder sb)
    {
        string extHint = img.MimeType switch
        {
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            "image/svg+xml" => ".svg",
            "image/gif" => ".gif",
            "image/bmp" => ".bmp",
            _ => ".png"
        };
        var imgSb = new StringBuilder();
        WordToMarkdownConverter.EmitImageToken(img.EncodedBytes, extHint, options, assets, imgSb);
        if (imgSb.Length > 0)
        {
            sb.AppendLine(imgSb.ToString()).AppendLine();
        }
    }

    private static string SanitizeTableCell(string value)
    {
        if (value.Length == 0 || value.AsSpan().IndexOfAny('|', '\r', '\n') < 0)
            return value;

        return value.Replace("|", "\\|", StringComparison.Ordinal)
                    .Replace("\r\n", " ", StringComparison.Ordinal)
                    .Replace("\r", " ", StringComparison.Ordinal)
                    .Replace("\n", " ", StringComparison.Ordinal);
    }

    private static void EmitSceneContent(
        PdfPageRenderScene scene,
        List<PdfEquationAnnotation> pageEquations,
        List<PdfPageLinkBox>? pageLinks,
        StringBuilder sb,
        ref int lineCount,
        ref int tableCount)
    {
        EquationBoxPt[]? eqBoxes = null;
        if (pageEquations.Count > 0 && scene.WidthPt > 0.0 && scene.HeightPt > 0.0)
        {
            eqBoxes = new EquationBoxPt[pageEquations.Count];
            for (int e = 0; e < pageEquations.Count; e++)
            {
                PdfEquationAnnotation eq = pageEquations[e];
                eqBoxes[e] = new EquationBoxPt(
                    eq.NormalizedLeft * scene.WidthPt - 4.0,
                    eq.NormalizedTop * scene.HeightPt - 4.0,
                    (eq.NormalizedLeft + eq.NormalizedWidth) * scene.WidthPt + 4.0,
                    (eq.NormalizedTop + eq.NormalizedHeight) * scene.HeightPt + 4.0);
            }
        }

        var activeRuns = new List<PdfRenderTextRun>(scene.TextRuns.Count);
        for (int i = 0; i < scene.TextRuns.Count; i++)
        {
            PdfRenderTextRun run = scene.TextRuns[i];
            if (string.IsNullOrWhiteSpace(run.Text)) continue;
            if (run.Opacity < 0.45 && Math.Abs(run.RotationDegrees) > 15.0) continue;
            if (eqBoxes is not null && OverlapsAnyEquationBox(run, eqBoxes)) continue;
            activeRuns.Add(run);
        }

        bool[] consumedRuns = activeRuns.Count > 0 ? new bool[activeRuns.Count] : [];
        List<DetectedTable> tables = DetectGridTables(scene, activeRuns, pageLinks, consumedRuns);
        tableCount += tables.Count;

        var freeRuns = new List<PdfRenderTextRun>(activeRuns.Count);
        for (int i = 0; i < activeRuns.Count; i++)
        {
            if (!consumedRuns[i])
            {
                freeRuns.Add(activeRuns[i]);
            }
        }

        List<VisualLine> lines = AssembleVisualLines(freeRuns, scene.WidthPt, pageLinks, out bool isTwoColumn);
        double bodySize = EstimateBodyFontSize(lines);
        double midX = scene.WidthPt * 0.5;

        var flow = new List<FlowItem>(tables.Count + pageEquations.Count + lines.Count);
        int order = 0;

        for (int t = 0; t < tables.Count; t++)
        {
            DetectedTable tbl = tables[t];
            int tableCol = isTwoColumn && (tbl.LeftPt + tbl.RightPt) * 0.5 >= midX ? 1 : 0;
            flow.Add(new FlowItem(tableCol, tbl.TopPt, order++, FlowItemKind.Table, t, null, null, false));
        }

        for (int e = 0; e < pageEquations.Count; e++)
        {
            PdfEquationAnnotation eq = pageEquations[e];
            double eqTopPt = eq.NormalizedTop * scene.HeightPt;
            int eqCol = isTwoColumn && (eq.NormalizedLeft + eq.NormalizedWidth * 0.5) >= 0.5 ? 1 : 0;
            flow.Add(new FlowItem(eqCol, eqTopPt, order++, FlowItemKind.Equation, e, null, eq.Latex.Trim(), true));
        }

        int iLine = 0;
        while (iLine < lines.Count)
        {
            VisualLine line = lines[iLine];
            string plain = line.PlainText;
            if (string.IsNullOrWhiteSpace(plain))
            {
                iLine++;
                continue;
            }

            lineCount++;
            char leadChar = plain[0];
            bool nextSameColumn = iLine + 1 < lines.Count && lines[iLine + 1].ColumnIndex == line.ColumnIndex;

            if (leadChar == '[')
            {
                Match taskMatch = PlainTaskPrefixRegex().Match(plain);
                if (taskMatch.Success)
                {
                    bool isChecked = taskMatch.Groups["chk"].Value is "x" or "X";
                    string itemText = FormattedTaskPrefixRegex().Replace(line.FormattedText, string.Empty, count: 1).Trim();
                    bool nextIsList = nextSameColumn && IsAnyListLine(lines[iLine + 1].PlainText);
                    string prefix = isChecked ? "- [x] " : "- [ ] ";
                    flow.Add(new FlowItem(line.ColumnIndex, line.TopPt, order++, FlowItemKind.ListItem, 0, prefix, itemText, !nextIsList));
                    iLine++;
                    continue;
                }
            }

            if (IsBulletLeadChar(leadChar) && BulletPrefixRegex().IsMatch(plain))
            {
                string itemText = FormattedBulletPrefixRegex().Replace(line.FormattedText, string.Empty, count: 1).Trim();
                bool nextIsList = nextSameColumn && IsAnyListLine(lines[iLine + 1].PlainText);
                flow.Add(new FlowItem(line.ColumnIndex, line.TopPt, order++, FlowItemKind.ListItem, 0, "- ", itemText, !nextIsList));
                iLine++;
                continue;
            }

            if (char.IsAsciiDigit(leadChar))
            {
                Match numMatch = NumberedPrefixRegex().Match(plain);
                if (numMatch.Success)
                {
                    string numPrefix = $"{numMatch.Groups["num"].Value}. ";
                    string itemText = FormattedNumberedPrefixRegex().Replace(line.FormattedText, string.Empty, count: 1).Trim();
                    bool nextIsNum = nextSameColumn && IsNumberedListLine(lines[iLine + 1].PlainText);
                    flow.Add(new FlowItem(line.ColumnIndex, line.TopPt, order++, FlowItemKind.ListItem, 0, numPrefix, itemText, !nextIsNum));
                    iLine++;
                    continue;
                }
            }

            int headingLevel = InferHeadingLevel(line, bodySize);
            if (headingLevel > 0)
            {
                flow.Add(new FlowItem(line.ColumnIndex, line.TopPt, order++, FlowItemKind.Heading, headingLevel, null, plain, true));
                iLine++;
                continue;
            }

            flow.Add(new FlowItem(line.ColumnIndex, line.TopPt, order++, FlowItemKind.Paragraph, 0, null, line.FormattedText, true));
            iLine++;
        }

        flow.Sort(static (a, b) =>
        {
            int colCmp = a.ColumnIndex.CompareTo(b.ColumnIndex);
            if (colCmp != 0) return colCmp;
            int cmp = a.TopPt.CompareTo(b.TopPt);
            return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
        });

        for (int i = 0; i < flow.Count; i++)
        {
            FlowItem item = flow[i];
            switch (item.Kind)
            {
                case FlowItemKind.Table:
                    EmitMarkdownTable(tables[item.IndexOrLevel], sb);
                    break;
                case FlowItemKind.Equation:
                    sb.AppendLine("$$").AppendLine(item.Text).AppendLine("$$").AppendLine();
                    break;
                case FlowItemKind.ListItem:
                    sb.Append(item.Prefix).AppendLine(item.Text);
                    if (item.AppendTrailingBlankLine) sb.AppendLine();
                    break;
                case FlowItemKind.Heading:
                    sb.Append('#', item.IndexOrLevel).Append(' ').AppendLine(item.Text).AppendLine();
                    break;
                case FlowItemKind.Paragraph:
                    sb.AppendLine(item.Text).AppendLine();
                    break;
            }
        }
    }

    private static bool IsBulletLeadChar(char c) =>
        c is '-' or '*' or '\u2022' or '\u25CF' or '\u25E6' or '\u25AA' or '\u2023';

    private static bool IsAnyListLine(string plain) =>
        plain.Length > 1 &&
        ((plain[0] == '[' && PlainTaskPrefixRegex().IsMatch(plain)) ||
         (IsBulletLeadChar(plain[0]) && BulletPrefixRegex().IsMatch(plain)));

    private static bool IsNumberedListLine(string plain) =>
        plain.Length > 2 && char.IsAsciiDigit(plain[0]) && NumberedPrefixRegex().IsMatch(plain);

    private static bool OverlapsAnyEquationBox(PdfRenderTextRun run, EquationBoxPt[] eqBoxes)
    {
        double cx = (run.LeftPt + run.RightPt) * 0.5;
        double cy = (run.TopPt + run.BottomPt) * 0.5;
        for (int i = 0; i < eqBoxes.Length; i++)
        {
            EquationBoxPt b = eqBoxes[i];
            if (cx >= b.Left && cx <= b.Right && cy >= b.Top && cy <= b.Bottom)
                return true;
        }
        return false;
    }
}
