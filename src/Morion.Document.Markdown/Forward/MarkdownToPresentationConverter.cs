using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Presentation;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Mermaid.Parsing;
using Morion.Document.Markdown.Core.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Forward;

/// <summary>將 Markdown AST 轉換為 PowerPoint (<c>.pptx</c>) 位元組。</summary>
internal static class MarkdownToPresentationConverter
{
    private const double ContentStartY = 1.45;
    private const double MaxContentBottomY = 6.95;

    private enum SlideItemKind { Bullets, Table, Equation, Code, Image, Callout }

    private readonly record struct RichBulletSpan(
        string Text,
        bool Bold = false,
        bool Italic = false,
        bool Monospace = false,
        string? HyperlinkUrl = null);

    private sealed record RichBulletLine(
        string PlainText,
        IReadOnlyList<RichBulletSpan> Spans,
        bool HasRichRuns);

    private sealed record SlideItem(
        SlideItemKind Kind,
        List<RichBulletLine>? Bullets = null,
        MarkdownTableBlock? Table = null,
        string? Text = null,
        byte[]? ImageBytes = null,
        string? AccentHex = null,
        string? FillHex = null);

    private sealed class SlideDraft
    {
        public string Title { get; set; } = string.Empty;
        public List<SlideItem> Items { get; } = [];
        public List<string> Notes { get; } = [];

        public void AddBullet(string text)
        {
            AddRichBullet(new RichBulletLine(text, [new RichBulletSpan(text)], HasRichRuns: false));
        }

        public void AddRichBullet(RichBulletLine line)
        {
            if (Items.Count > 0 && Items[^1].Kind == SlideItemKind.Bullets && Items[^1].Bullets is { } lastBullets)
            {
                lastBullets.Add(line);
                return;
            }
            Items.Add(new SlideItem(SlideItemKind.Bullets, Bullets: [line]));
        }

        public bool HasAnyContent =>
            !string.IsNullOrWhiteSpace(Title) || Items.Count > 0 || Notes.Count > 0;
    }

    public static byte[] Convert(string markdown, MarkdownToPresentationOptions? options = null)
    {
        options ??= MarkdownToPresentationOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        MarkdownDocument ast = MorionMarkdown.Parse(markdown ?? string.Empty, MarkdownParseOptions.Default);
        PresentationBuilder builder = MorionDocument.CreatePresentation()
            .WithSlideSize(options.SlideSize)
            .WithTheme(options.ThemePreset);

        string? yamlTitle = null;
        if (!string.IsNullOrWhiteSpace(ast.YamlFrontMatter))
        {
            Dictionary<string, string> yaml = MarkdownOutlineAndStatsHelper.ParseYamlKeyValues(ast.YamlFrontMatter);
            yaml.TryGetValue("title", out yamlTitle);
            builder.WithMetadata(m =>
            {
                if (!string.IsNullOrEmpty(yamlTitle)) m.Title(yamlTitle);
                if (yaml.TryGetValue("author", out string? a)) m.Author(a);
            });
        }

        List<SlideDraft> slides = PartitionSlides(ast.Blocks, options.SplitMode, options.BaseDirectory);
        if (slides.Count == 0)
        {
            slides.Add(new SlideDraft
            {
                Title = !string.IsNullOrEmpty(yamlTitle) ? yamlTitle : "Markdown Deck"
            });
        }

        if (ast.FootnoteDefinitions.Count > 0)
        {
            SlideDraft lastSlide = slides[^1];
            foreach (KeyValuePair<string, MarkdownFootnoteDefinition> pair in ast.FootnoteDefinitions)
            {
                string fnBody = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(pair.Value.Blocks).Trim();
                if (!string.IsNullOrEmpty(fnBody))
                {
                    lastSlide.Notes.Add($"[^{pair.Key}]: {fnBody}");
                }
            }
        }

        double slideWidth = options.SlideSize == SlideSizePreset.Standard4x3 ? 8.8 : 11.8;
        for (int i = 0; i < slides.Count; i++)
        {
            EmitDraftSlides(builder, slides[i], i + 1, slideWidth);
        }

        return builder.ToBytes();
    }

    private static void EmitDraftSlides(PresentationBuilder builder, SlideDraft draft, int slideNum, double slideWidth)
    {
        string baseTitle = string.IsNullOrWhiteSpace(draft.Title) ? $"Slide {slideNum}" : draft.Title;
        string contTitle = baseTitle + " (cont.)";

        PresentationSlideBuilder? activeSlide = null;
        double nextTop = ContentStartY;
        bool attachedNotes = false;

        PresentationSlideBuilder StartSlide(bool isContinuation)
        {
            PresentationSlideBuilder? created = null;
            builder.AddSlide(s =>
            {
                created = s;
                s.Title(isContinuation ? contTitle : baseTitle);
                if (!attachedNotes && draft.Notes.Count > 0)
                {
                    s.WithSpeakerNotes(string.Join(Environment.NewLine, draft.Notes));
                    attachedNotes = true;
                }
            });
            activeSlide = created!;
            nextTop = ContentStartY;
            return activeSlide;
        }

        PresentationSlideBuilder EnsureSlide(double requiredHeight)
        {
            if (activeSlide is null)
            {
                return StartSlide(isContinuation: false);
            }

            if (nextTop > ContentStartY + 0.01 && nextTop + requiredHeight > MaxContentBottomY)
            {
                return StartSlide(isContinuation: true);
            }

            return activeSlide;
        }

        for (int itemIdx = 0; itemIdx < draft.Items.Count; itemIdx++)
        {
            SlideItem item = draft.Items[itemIdx];
            switch (item.Kind)
            {
                case SlideItemKind.Bullets when item.Bullets is { Count: > 0 } bullets:
                {
                    byte[]? pairedImg = null;
                    if (itemIdx + 1 < draft.Items.Count &&
                        draft.Items[itemIdx + 1].Kind == SlideItemKind.Image &&
                        draft.Items[itemIdx + 1].ImageBytes is { Length: > 0 } nextImg &&
                        bullets.Count <= 10)
                    {
                        pairedImg = nextImg;
                        itemIdx++;
                    }

                    int bulletIdx = 0;
                    bool firstChunk = true;
                    while (bulletIdx < bullets.Count)
                    {
                        const int maxBulletsPerSlide = 10;
                        int take = Math.Min(maxBulletsPerSlide, bullets.Count - bulletIdx);
                        List<RichBulletLine> slice = bullets.GetRange(bulletIdx, take);
                        double bulletH = Math.Min(4.8, 0.5 + slice.Count * 0.42);
                        bool sideBySideImg = firstChunk && pairedImg is not null;
                        double reqH = sideBySideImg ? Math.Max(bulletH, 3.6) : bulletH;
                        PresentationSlideBuilder s = EnsureSlide(reqH);
                        double bulletsW = sideBySideImg ? slideWidth * 0.56 : slideWidth;

                        if (slice.Exists(static b => b.HasRichRuns))
                        {
                            List<RichBulletLine> capturedSlice = slice;
                            s.AddRichTextBox(0.75, nextTop, bulletsW, bulletH, rt =>
                            {
                                rt.DefaultFontSize(16.0);
                                for (int bi = 0; bi < capturedSlice.Count; bi++)
                                {
                                    RichBulletLine line = capturedSlice[bi];
                                    rt.AddParagraph(p =>
                                    {
                                        p.Bullet().SpaceAfterPt(8.0).LineSpacing(1.24);
                                        for (int si = 0; si < line.Spans.Count; si++)
                                        {
                                            RichBulletSpan span = line.Spans[si];
                                            if (span.Text.Length == 0) continue;
                                            p.AddRun(span.Text, r =>
                                            {
                                                if (span.Bold) r.Bold();
                                                if (span.Italic) r.Italic();
                                                if (span.Monospace) r.FontFamily("Consolas");
                                                if (!string.IsNullOrEmpty(span.HyperlinkUrl)) r.Hyperlink(span.HyperlinkUrl);
                                            });
                                        }
                                    });
                                }
                            });
                        }
                        else
                        {
                            var plainBullets = new List<string>(slice.Count);
                            for (int bi = 0; bi < slice.Count; bi++)
                            {
                                plainBullets.Add(slice[bi].PlainText);
                            }
                            s.AddBullets(plainBullets, xInches: 0.75, yInches: nextTop, wInches: bulletsW, hInches: bulletH);
                        }

                        if (sideBySideImg && pairedImg is not null)
                        {
                            double imgX = slideWidth * 0.62 + 0.5;
                            s.AddImage(pairedImg, imgX, nextTop, Math.Max(2.5, slideWidth - (slideWidth * 0.62) + 0.25), 3.6);
                            nextTop += reqH + 0.18;
                        }
                        else
                        {
                            nextTop += bulletH + 0.18;
                        }

                        bulletIdx += take;
                        firstChunk = false;
                    }
                    break;
                }

                case SlideItemKind.Table when item.Table is { Headers.Count: > 0 } tbl:
                {
                    string[] headers = tbl.Headers.Select(h => MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(h.Inlines)).ToArray();
                    int rowIdx = 0;
                    do
                    {
                        double availH = MaxContentBottomY - nextTop;
                        int maxRowsFit = Math.Max(0, (int)Math.Floor((availH - 0.50) / 0.42));
                        if (maxRowsFit < 2 && nextTop > ContentStartY + 0.01)
                        {
                            StartSlide(isContinuation: true);
                            availH = MaxContentBottomY - nextTop;
                            maxRowsFit = Math.Max(1, (int)Math.Floor((availH - 0.50) / 0.42));
                        }
                        else if (maxRowsFit < 1)
                        {
                            maxRowsFit = 1;
                        }

                        int remaining = tbl.Rows.Count - rowIdx;
                        int take = remaining == 0 ? 0 : Math.Min(remaining, Math.Min(maxRowsFit, 10));
                        double tblH = Math.Min(MaxContentBottomY - ContentStartY, 0.45 * (take + 1));
                        PresentationSlideBuilder s = EnsureSlide(tblH);

                        int chunkStart = rowIdx;
                        s.AddTable(0.75, nextTop, slideWidth * 0.96, tblH, tb =>
                        {
                            tb.AddHeaderRow(headers);
                            for (int r = 0; r < take; r++)
                            {
                                IReadOnlyList<MarkdownTableCell> srcRow = tbl.Rows[chunkStart + r];
                                string[] cells = new string[tbl.Headers.Count];
                                for (int c = 0; c < tbl.Headers.Count; c++)
                                {
                                    cells[c] = c < srcRow.Count
                                        ? MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(srcRow[c].Inlines)
                                        : string.Empty;
                                }
                                tb.AddRow(cells);
                            }
                        });

                        nextTop += tblH + 0.20;
                        rowIdx += take;
                    }
                    while (rowIdx < tbl.Rows.Count);
                    break;
                }

                case SlideItemKind.Equation when !string.IsNullOrWhiteSpace(item.Text):
                {
                    PresentationSlideBuilder s = EnsureSlide(0.95);
                    s.AddEquation(item.Text, xInches: 0.75, yInches: nextTop, wInches: Math.Min(slideWidth, 9.0), hInches: 0.85);
                    nextTop += 1.00;
                    break;
                }

                case SlideItemKind.Code when item.Text is not null:
                {
                    int lineCount = CountLines(item.Text.AsSpan());
                    double codeH = Math.Clamp(0.45 + lineCount * 0.24, 0.95, 4.8);
                    PresentationSlideBuilder s = EnsureSlide(codeH);
                    double clampedH = Math.Min(codeH, MaxContentBottomY - nextTop);
                    s.AddTextBox(item.Text, 0.75, nextTop, slideWidth * 0.96, Math.Max(0.85, clampedH), tb =>
                        tb.FontFamily("Consolas").FontSize(12).Color("#0F172A").Fill("#F1F5F9"));
                    nextTop += clampedH + 0.20;
                    break;
                }

                case SlideItemKind.Callout when !string.IsNullOrWhiteSpace(item.Text):
                {
                    int lineCount = Math.Max(1, CountLines(item.Text.AsSpan()));
                    double calloutH = Math.Clamp(0.55 + lineCount * 0.30, 0.75, 2.2);
                    PresentationSlideBuilder s = EnsureSlide(calloutH);
                    double clampedH = Math.Min(calloutH, MaxContentBottomY - nextTop);
                    string fg = item.AccentHex ?? "#0F6CBD";
                    string bg = item.FillHex ?? "#F0F6FC";
                    s.AddTextBox(item.Text, 0.75, nextTop, slideWidth * 0.96, Math.Max(0.65, clampedH), tb =>
                        tb.FontSize(13).Color(fg).Fill(bg));
                    nextTop += clampedH + 0.18;
                    break;
                }

                case SlideItemKind.Image when item.ImageBytes is { Length: > 0 }:
                {
                    const double imgH = 3.8;
                    PresentationSlideBuilder s = EnsureSlide(imgH);
                    double maxH = Math.Max(2.0, Math.Min(4.8, MaxContentBottomY - nextTop));
                    s.AddImage(item.ImageBytes, 0.75, nextTop, slideWidth * 0.92, maxH);
                    nextTop += Math.Min(imgH, maxH) + 0.20;
                    break;
                }
            }
        }

        if (activeSlide is null)
        {
            StartSlide(isContinuation: false);
        }
    }

    private static List<SlideDraft> PartitionSlides(
        IReadOnlyList<MarkdownBlock> blocks,
        MarkdownSlideSplitMode splitMode,
        string? baseDirectory)
    {
        var slides = new List<SlideDraft>();
        SlideDraft? current = null;

        SlideDraft EnsureCurrent() => current ??= new SlideDraft();

        void Flush()
        {
            if (current is not null)
            {
                slides.Add(current);
                current = null;
            }
        }

        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownThematicBreakBlock:
                    Flush();
                    break;

                case MarkdownHeadingBlock heading:
                    string headingText = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(heading.Inlines);
                    bool startsNewSlide = splitMode switch
                    {
                        MarkdownSlideSplitMode.HorizontalRuleOnly => false,
                        MarkdownSlideSplitMode.TopLevelHeadings => heading.Level == 1,
                        _ => heading.Level <= 2
                    };

                    if (startsNewSlide && current is not null && current.HasAnyContent)
                    {
                        Flush();
                    }

                    SlideDraft active = EnsureCurrent();
                    if (string.IsNullOrWhiteSpace(active.Title))
                    {
                        active.Title = headingText;
                    }
                    else if (TryBuildRichBulletLine(string.Empty, heading.Inlines, out RichBulletLine? headingBullet))
                    {
                        active.AddRichBullet(headingBullet!);
                    }
                    break;

                case MarkdownParagraphBlock para:
                    if (!HasAnyImageInline(para.Inlines))
                    {
                        if (TryBuildRichBulletLine(string.Empty, para.Inlines, out RichBulletLine? fastParaLine))
                        {
                            EnsureCurrent().AddRichBullet(fastParaLine!);
                        }
                        break;
                    }

                    if (para.Inlines.Count == 1 && para.Inlines[0] is MarkdownImageInline soleImg)
                    {
                        byte[]? img = MarkdownOutlineAndStatsHelper.TryResolveImageBytes(soleImg.Url, baseDirectory);
                        if (img is not null)
                        {
                            EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Image, ImageBytes: img));
                            break;
                        }
                    }

                    var inlineImages = new List<byte[]>();
                    var nonImageInlines = new List<MarkdownInline>(para.Inlines.Count);
                    for (int ii = 0; ii < para.Inlines.Count; ii++)
                    {
                        if (para.Inlines[ii] is MarkdownImageInline pImg)
                        {
                            byte[]? resolvedImg = MarkdownOutlineAndStatsHelper.TryResolveImageBytes(pImg.Url, baseDirectory);
                            if (resolvedImg is not null)
                            {
                                inlineImages.Add(resolvedImg);
                                continue;
                            }
                        }
                        nonImageInlines.Add(para.Inlines[ii]);
                    }

                    if (TryBuildRichBulletLine(string.Empty, nonImageInlines, out RichBulletLine? paraLine))
                    {
                        EnsureCurrent().AddRichBullet(paraLine!);
                    }
                    for (int ii = 0; ii < inlineImages.Count; ii++)
                    {
                        EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Image, ImageBytes: inlineImages[ii]));
                    }
                    break;

                case MarkdownListBlock list:
                    SlideDraft listTarget = EnsureCurrent();
                    var listBullets = new List<RichBulletLine>();
                    AppendListBullets(list, listBullets, depth: 0);
                    for (int bi = 0; bi < listBullets.Count; bi++)
                    {
                        listTarget.AddRichBullet(listBullets[bi]);
                    }
                    break;

                case MarkdownDefinitionListBlock defList:
                    SlideDraft defTarget = EnsureCurrent();
                    foreach (MarkdownDefinitionItem item in defList.Items)
                    {
                        if (TryBuildRichBulletLine(string.Empty, item.Term, out RichBulletLine? termLine))
                        {
                            defTarget.AddRichBullet(termLine!);
                        }

                        foreach (IReadOnlyList<MarkdownBlock> defBlocks in item.Definitions)
                        {
                            if (TryBuildRichBulletLineFromBlocks("  - ", defBlocks, out RichBulletLine? defLine))
                            {
                                defTarget.AddRichBullet(defLine!);
                            }
                        }
                    }
                    break;

                case MarkdownTableBlock table:
                    EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Table, Table: table));
                    break;

                case MarkdownFencedCodeBlock fenced:
                    EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Code, Text: fenced.Code));
                    break;

                case MarkdownIndentedCodeBlock indented:
                    EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Code, Text: indented.Code));
                    break;

                case MarkdownDiagramBlock diagram:
                    MermaidDiagramDocument parsed = diagram.ParsedDiagram ?? MermaidParser.Parse(diagram.SourceCode);
                    if (parsed.Kind != MermaidDiagramKind.Unknown)
                    {
                        try
                        {
                            MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(parsed, MermaidLayoutOptions.Default);
                            byte[] svgBytes = MermaidDirectSvgWriter.RenderStaticSvgUtf8Bytes(layout);
                            EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Image, ImageBytes: svgBytes));
                            break;
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            string kind = ex switch
                            {
                                FormatException => "FormatException",
                                ArgumentException => "ArgumentException",
                                InvalidOperationException => "InvalidOperationException",
                                NotSupportedException => "NotSupportedException",
                                _ => "RenderError"
                            };
                            string fallback = $"// Mermaid render fallback ({kind}):\n{diagram.SourceCode}";
                            EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Code, Text: fallback));
                            break;
                        }
                    }

                    EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Code, Text: diagram.SourceCode));
                    break;

                case MarkdownMathBlock math:
                    if (!string.IsNullOrWhiteSpace(math.Latex))
                    {
                        EnsureCurrent().Items.Add(new SlideItem(SlideItemKind.Equation, Text: math.Latex));
                    }
                    break;

                case MarkdownAlertBlock alert:
                    string alertBody = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(alert.Blocks).Trim();
                    if (!string.IsNullOrEmpty(alertBody))
                    {
                        (string accent, string fill) = alert.Kind switch
                        {
                            MarkdownAlertKind.Tip => ("#107C10", "#F3FBF3"),
                            MarkdownAlertKind.Important => ("#8764B8", "#F7F3FC"),
                            MarkdownAlertKind.Warning => ("#9D5D00", "#FFF9F0"),
                            MarkdownAlertKind.Caution => ("#C42B1C", "#FDF3F2"),
                            _ => ("#0F6CBD", "#F0F6FC")
                        };
                        string calloutText = $"[{alert.Kind}] {alertBody}";
                        SlideDraft target = EnsureCurrent();
                        target.Items.Add(new SlideItem(SlideItemKind.Callout, Text: calloutText, AccentHex: accent, FillHex: fill));
                        string noteEntry = alert.Kind == MarkdownAlertKind.Note
                            ? StripSpeakerNotesPrefix(alertBody)
                            : calloutText;
                        if (!string.IsNullOrEmpty(noteEntry))
                        {
                            target.Notes.Add(noteEntry);
                        }
                    }
                    break;

                case MarkdownQuoteBlock quote:
                    string note = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(quote.Blocks).Trim();
                    if (!string.IsNullOrEmpty(note))
                    {
                        EnsureCurrent().Notes.Add(note);
                    }
                    break;
            }
        }

        Flush();
        return slides;
    }

    private static string StripSpeakerNotesPrefix(string text)
    {
        const string prefix = "Speaker Notes:";
        if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return text[prefix.Length..].TrimStart();
        }

        return text;
    }

    private static int CountLines(ReadOnlySpan<char> text) =>
        text.IsEmpty ? 1 : text.Count('\n') + 1;

    private static bool HasAnyImageInline(IReadOnlyList<MarkdownInline> inlines)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            if (inlines[i] is MarkdownImageInline)
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendListBullets(MarkdownListBlock list, List<RichBulletLine> target, int depth)
    {
        string indent = depth > 0 ? new string(' ', depth * 2) : string.Empty;
        for (int j = 0; j < list.Items.Count; j++)
        {
            MarkdownListItemBlock item = list.Items[j];
            string prefix = item.IsTask
                ? (item.IsChecked == true ? "[x] " : "[ ] ")
                : (list.IsOrdered ? string.Create(CultureInfo.InvariantCulture, $"{list.StartNumber + j}. ") : string.Empty);
            string fullPrefix = indent.Length == 0 ? prefix : indent + prefix;

            if (item.Blocks.Count == 1 && item.Blocks[0] is MarkdownParagraphBlock singlePara)
            {
                if (TryBuildRichBulletLine(fullPrefix, singlePara.Inlines, out RichBulletLine? singleLine))
                {
                    target.Add(singleLine!);
                }
                continue;
            }

            var nonList = new List<MarkdownBlock>();
            var nested = new List<MarkdownListBlock>();
            for (int b = 0; b < item.Blocks.Count; b++)
            {
                if (item.Blocks[b] is MarkdownListBlock nl) nested.Add(nl);
                else nonList.Add(item.Blocks[b]);
            }

            if (TryBuildRichBulletLineFromBlocks(fullPrefix, nonList, out RichBulletLine? line))
            {
                target.Add(line!);
            }

            for (int n = 0; n < nested.Count; n++)
            {
                AppendListBullets(nested[n], target, depth + 1);
            }
        }
    }

    private static bool TryBuildRichBulletLineFromBlocks(
        string prefix,
        IReadOnlyList<MarkdownBlock> blocks,
        out RichBulletLine? line)
    {
        var spans = new List<RichBulletSpan>();
        for (int i = 0; i < blocks.Count; i++)
        {
            int beforeCount = spans.Count;
            switch (blocks[i])
            {
                case MarkdownParagraphBlock p:
                    CollectRichInlineSpans(p.Inlines, bold: false, italic: false, monospace: false, hyperlinkUrl: null, spans);
                    break;
                case MarkdownHeadingBlock h:
                    CollectRichInlineSpans(h.Inlines, bold: true, italic: false, monospace: false, hyperlinkUrl: null, spans);
                    break;
                default:
                    string plain = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText([blocks[i]]).Trim();
                    if (!string.IsNullOrEmpty(plain))
                    {
                        spans.Add(new RichBulletSpan(plain));
                    }
                    break;
            }

            if (spans.Count > beforeCount && i + 1 < blocks.Count)
            {
                spans.Add(new RichBulletSpan(" "));
            }
        }

        return FinalizeRichBulletLine(prefix, spans, out line);
    }

    private static bool TryBuildRichBulletLine(
        string prefix,
        IReadOnlyList<MarkdownInline> inlines,
        out RichBulletLine? line)
    {
        var spans = new List<RichBulletSpan>(inlines.Count);
        CollectRichInlineSpans(inlines, bold: false, italic: false, monospace: false, hyperlinkUrl: null, spans);
        return FinalizeRichBulletLine(prefix, spans, out line);
    }

    private static bool FinalizeRichBulletLine(
        string prefix,
        List<RichBulletSpan> rawSpans,
        out RichBulletLine? line)
    {
        line = null;
        while (rawSpans.Count > 0 && string.IsNullOrWhiteSpace(rawSpans[0].Text))
        {
            rawSpans.RemoveAt(0);
        }
        while (rawSpans.Count > 0 && string.IsNullOrWhiteSpace(rawSpans[^1].Text))
        {
            rawSpans.RemoveAt(rawSpans.Count - 1);
        }

        if (rawSpans.Count == 0)
        {
            return false;
        }

        rawSpans[0] = rawSpans[0] with { Text = rawSpans[0].Text.TrimStart() };
        rawSpans[^1] = rawSpans[^1] with { Text = rawSpans[^1].Text.TrimEnd() };

        if (!string.IsNullOrEmpty(prefix))
        {
            rawSpans.Insert(0, new RichBulletSpan(prefix));
        }

        if (rawSpans.Count == 1)
        {
            RichBulletSpan sole = rawSpans[0];
            bool soleHasRich = sole.Bold || sole.Italic || sole.Monospace || !string.IsNullOrEmpty(sole.HyperlinkUrl);
            if (string.IsNullOrWhiteSpace(sole.Text))
            {
                return false;
            }

            line = new RichBulletLine(sole.Text, rawSpans, soleHasRich);
            return true;
        }

        var plainSb = new StringBuilder();
        bool hasRich = false;
        for (int i = 0; i < rawSpans.Count; i++)
        {
            RichBulletSpan s = rawSpans[i];
            plainSb.Append(s.Text);
            if (s.Bold || s.Italic || s.Monospace || !string.IsNullOrEmpty(s.HyperlinkUrl))
            {
                hasRich = true;
            }
        }

        string plainText = plainSb.ToString();
        if (string.IsNullOrWhiteSpace(plainText))
        {
            return false;
        }

        line = new RichBulletLine(plainText, rawSpans, hasRich);
        return true;
    }

    private static void CollectRichInlineSpans(
        IReadOnlyList<MarkdownInline> inlines,
        bool bold,
        bool italic,
        bool monospace,
        string? hyperlinkUrl,
        List<RichBulletSpan> spans)
    {
        for (int i = 0; i < inlines.Count; i++)
        {
            switch (inlines[i])
            {
                case MarkdownTextInline t when !string.IsNullOrEmpty(t.Text):
                    spans.Add(new RichBulletSpan(t.Text, bold, italic, monospace, hyperlinkUrl));
                    break;

                case MarkdownCodeInline c when !string.IsNullOrEmpty(c.Code):
                    spans.Add(new RichBulletSpan(c.Code, bold, italic, Monospace: true, hyperlinkUrl));
                    break;

                case MarkdownEmphasisInline em:
                    CollectRichInlineSpans(
                        em.Children,
                        bold || em.Kind == MarkdownEmphasisKind.Strong,
                        italic || em.Kind == MarkdownEmphasisKind.Emphasis,
                        monospace,
                        hyperlinkUrl,
                        spans);
                    break;

                case MarkdownLinkInline link:
                    string? safeUrl = ResolveSafeSlideHyperlink(link.Url) ?? hyperlinkUrl;
                    if (link.Children.Count > 0)
                    {
                        CollectRichInlineSpans(link.Children, bold, italic, monospace, safeUrl, spans);
                    }
                    else if (!string.IsNullOrWhiteSpace(link.Url))
                    {
                        spans.Add(new RichBulletSpan(link.Url, bold, italic, monospace, safeUrl));
                    }
                    break;

                case MarkdownMathInline math when !string.IsNullOrWhiteSpace(math.Latex):
                    string display = MorionDocument.LatexToUnicodeLinear(math.Latex);
                    spans.Add(new RichBulletSpan(
                        string.IsNullOrWhiteSpace(display) ? math.Latex : display,
                        bold,
                        Italic: true,
                        monospace,
                        hyperlinkUrl));
                    break;

                case MarkdownImageInline img:
                    string alt = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(img.AltInlines).Trim();
                    if (!string.IsNullOrEmpty(alt))
                    {
                        spans.Add(new RichBulletSpan(alt, bold, italic, monospace, hyperlinkUrl));
                    }
                    break;

                case MarkdownLineBreakInline:
                    spans.Add(new RichBulletSpan(" ", bold, italic, monospace, hyperlinkUrl));
                    break;

                case MarkdownFootnoteReferenceInline fn:
                    string fnText = string.Create(CultureInfo.InvariantCulture, $"[{(fn.Index > 0 ? fn.Index : 1)}]");
                    spans.Add(new RichBulletSpan(fnText, bold, italic, monospace, hyperlinkUrl));
                    break;
            }
        }
    }

    private static string? ResolveSafeSlideHyperlink(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || MarkdownHtmlRenderer.IsDangerousUrl(rawUrl))
        {
            return null;
        }

        string trimmed = rawUrl.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return null;
    }
}
