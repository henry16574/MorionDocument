using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Morion.Document.Presentation;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed, zero-dependency, NativeAOT-compatible PDF to editable PowerPoint (<c>.pptx</c>) converter.
/// Preserves slide dimensions, full-page backgrounds, vector shapes/cards, divider lines/connectors,
/// positioned images, and editable positioned text boxes mapped accurately from bottom-left PDF points
/// to top-left PowerPoint inches.
/// </summary>
public static class PdfToPresentationConverter
{
    private const double PtPerInch = 72.0;
    private const double MinShapeExtentIn = 0.05;

    private sealed class SlideTextBlock(PdfLayoutLine first)
    {
        public List<PdfLayoutLine> Lines { get; } = [first];
        public double MinLeftPt { get; private set; } = first.LeftPt;
        public double MinTopPt { get; private set; } = first.TopPt;
        public double MaxRightPt { get; private set; } = first.RightPt;
        public double MaxBottomPt { get; private set; } = first.BottomPt;
        public int ContainerRectIndex { get; } = first.ContainerRectIndex;
        public double CenterXPt => (MinLeftPt + MaxRightPt) * 0.5;

        public void AddLine(PdfLayoutLine line)
        {
            Lines.Add(line);
            if (line.LeftPt < MinLeftPt) MinLeftPt = line.LeftPt;
            if (line.TopPt < MinTopPt) MinTopPt = line.TopPt;
            if (line.RightPt > MaxRightPt) MaxRightPt = line.RightPt;
            if (line.BottomPt > MaxBottomPt) MaxBottomPt = line.BottomPt;
        }
    }

    /// <summary>
    /// Converts a PDF file on disk into an editable PowerPoint (<c>.pptx</c>) deck in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.pptx</c> package bytes.</returns>
    public static byte[] Convert(string pdfPath, PdfToPresentationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        options ??= new PdfToPresentationOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfPath, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts an in-memory PDF byte array into an editable PowerPoint (<c>.pptx</c>) deck.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.pptx</c> package bytes.</returns>
    public static byte[] Convert(byte[] pdfBytes, PdfToPresentationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        options ??= new PdfToPresentationOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts a readable PDF stream into an editable PowerPoint (<c>.pptx</c>) deck.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.pptx</c> package bytes.</returns>
    public static byte[] Convert(Stream pdfStream, PdfToPresentationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);
        options ??= new PdfToPresentationOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfStream, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts an already opened <see cref="PdfReaderDocument"/> into an editable PowerPoint (<c>.pptx</c>) deck.
    /// </summary>
    /// <param name="document">Opened PDF document reader instance.</param>
    /// <param name="options">Optional conversion settings.</param>
    /// <returns>The generated <c>.pptx</c> package bytes.</returns>
    public static byte[] Convert(PdfReaderDocument document, PdfToPresentationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return BuildPresentation(document, options ?? new PdfToPresentationOptions()).ToBytes();
    }

    /// <summary>
    /// Converts a PDF file on disk and saves the resulting editable PowerPoint presentation
    /// (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, or <c>.sldx</c>) to <paramref name="outputPptxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputPptxPath">Destination presentation file path.</param>
    /// <param name="options">Optional conversion settings.</param>
    public static void SaveAsPresentation(string inputPdfPath, string outputPptxPath, PdfToPresentationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPptxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPptxPath);

        options ??= new PdfToPresentationOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(inputPdfPath, options.ResolveReadOptions());
        BuildPresentation(doc, options).Save(outputPptxPath);
    }

    private static PresentationBuilder BuildPresentation(PdfReaderDocument document, PdfToPresentationOptions options)
    {
        (int startIdx, int endIdx) = options.ResolvePageRange(document.PageCount);
        var layouts = new List<PdfPageLayout>(Math.Max(0, endIdx - startIdx + 1));
        for (int i = startIdx; i <= endIdx; i++)
        {
            layouts.Add(PdfPageLayoutExtractor.Extract(document, document.Pages[i]));
        }

        var pres = new PresentationBuilder();
        pres.WithMetadata(m => PdfLayoutGeometryHelper.CopyMetadata(document, m, options));
        pres.WithTheme(t =>
        {
            if (!string.IsNullOrWhiteSpace(options.LatinFont))
            {
                t.HeadingFont(options.LatinFont).BodyFont(options.LatinFont);
            }
            if (!string.IsNullOrWhiteSpace(options.EastAsiaFont))
            {
                t.EastAsiaFont(options.EastAsiaFont);
            }
        });

        (double slideWIn, double slideHIn) = ConfigureSlideDimensions(pres, layouts);

        foreach (PdfPageLayout layout in layouts)
        {
            PdfPageLayout captured = layout;
            pres.AddSlide(slide => PopulateSlide(slide, captured, slideWIn, slideHIn, options));
        }

        return pres;
    }

    private static (double SlideWIn, double SlideHIn) ConfigureSlideDimensions(
        PresentationBuilder pres,
        List<PdfPageLayout> layouts)
    {
        if (layouts.Count == 0)
        {
            pres.WithSlideSize(SlideSizePreset.Widescreen16x9);
            return (13.333333, 7.5);
        }

        double wIn = layouts[0].WidthPt / PtPerInch;
        double hIn = layouts[0].HeightPt / PtPerInch;

        if (Math.Abs(wIn - (960.0 / PtPerInch)) <= 0.08 && Math.Abs(hIn - 7.5) <= 0.08)
        {
            pres.WithSlideSize(SlideSizePreset.Widescreen16x9);
            return (13.333333, 7.5);
        }

        if (Math.Abs(wIn - 10.0) <= 0.08 && Math.Abs(hIn - 7.5) <= 0.08)
        {
            pres.WithSlideSize(SlideSizePreset.Standard4x3);
            return (10.0, 7.5);
        }

        double clampedW = Math.Clamp(wIn, 1.0, 56.0);
        double clampedH = Math.Clamp(hIn, 1.0, 56.0);
        pres.WithSlideSizeInches(clampedW, clampedH);
        return (clampedW, clampedH);
    }

    private static void PopulateSlide(
        PresentationSlideBuilder slide,
        PdfPageLayout layout,
        double slideWIn,
        double slideHIn,
        PdfToPresentationOptions options)
    {
        double pageWIn = Math.Max(0.1, layout.WidthPt / PtPerInch);
        double pageHIn = Math.Max(0.1, layout.HeightPt / PtPerInch);
        double scaleX = slideWIn / pageWIn;
        double scaleY = slideHIn / pageHIn;
        double avgScale = (scaleX + scaleY) * 0.5;

        // Layer 1: Full-page background (image, gradient, or solid fill)
        string effectiveBgHex = "FFFFFF";
        if (options.PreserveBackgrounds)
        {
            if (layout.BackgroundImage is { } bgImg)
            {
                slide.BackgroundImage(bgImg.EncodedBytes, bgImg.Opacity);
            }
            else if (!string.IsNullOrEmpty(layout.BackgroundColorHex) && !string.IsNullOrEmpty(layout.BackgroundGradientEndHex))
            {
                effectiveBgHex = layout.BackgroundColorHex;
                slide.BackgroundGradient(layout.BackgroundColorHex, layout.BackgroundGradientEndHex, layout.BackgroundGradientAngle);
            }
            else if (!string.IsNullOrEmpty(layout.BackgroundColorHex))
            {
                effectiveBgHex = layout.BackgroundColorHex;
                slide.BackgroundColor(layout.BackgroundColorHex);
            }
        }

        // Layer 2: Vector cards / rectangles
        if (options.PreserveShapes)
        {
            foreach (PdfLayoutRect rect in layout.Rectangles)
            {
                if (rect.Opacity < 0.12) continue;
                if (rect.WidthPt < 6.0 && rect.HeightPt < 6.0) continue;
                if (rect.StrokeColorHex is null &&
                    string.Equals(rect.FillColorHex, effectiveBgHex, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                (double x, double y, double w, double h) = MapAndClampBox(
                    rect.LeftPt, rect.TopPt, rect.WidthPt, rect.HeightPt, scaleX, scaleY, slideWIn, slideHIn);

                if (rect.FillColorHex is not null)
                {
                    ShapeKind kind = rect.CornerRadiusPt > 0.5 ? ShapeKind.RoundedRectangle : ShapeKind.Rectangle;
                    slide.AddShape(kind, x, y, w, h, sh =>
                    {
                        sh.Fill(rect.FillColorHex);
                        if (rect.StrokeColorHex is not null)
                            sh.Border(rect.StrokeColorHex, Math.Clamp(rect.StrokeWidthPt, 0.4, 6.0));
                        if (rect.CornerRadiusPt > 0.5)
                            sh.CornerRadiusPt(rect.CornerRadiusPt);
                    });
                }
                else if (rect.StrokeColorHex is not null)
                {
                    // Border-only transparent rectangle (SlideShapeBuilder defaults to solid fill)
                    slide.AddTextBox(string.Empty, x, y, w, h, tb =>
                    {
                        tb.Border(rect.StrokeColorHex, Math.Clamp(rect.StrokeWidthPt, 0.4, 6.0));
                        if (rect.CornerRadiusPt > 0.5)
                            tb.CornerRadiusPt(rect.CornerRadiusPt);
                        tb.AutoFit(false);
                    });
                }
            }

            // Layer 3: Divider lines & connectors
            foreach (PdfLayoutRule rule in layout.Rules)
            {
                if (rule.LengthPt < 5.0) continue;
                double x1 = Math.Clamp((rule.X1Pt / PtPerInch) * scaleX, 0.0, slideWIn);
                double y1 = Math.Clamp((rule.Y1Pt / PtPerInch) * scaleY, 0.0, slideHIn);
                double x2 = Math.Clamp((rule.X2Pt / PtPerInch) * scaleX, 0.0, slideWIn);
                double y2 = Math.Clamp((rule.Y2Pt / PtPerInch) * scaleY, 0.0, slideHIn);
                if (double.Hypot(x2 - x1, y2 - y1) < 0.04) continue;

                slide.AddConnector(x1, y1, x2, y2, rule.ColorHex, Math.Clamp(rule.WidthPt, 0.5, 6.0), endArrow: rule.HasArrowHead);
            }
        }

        // Layer 4: Embedded raster images
        if (options.IncludeImages)
        {
            for (int idx = 0; idx < layout.Images.Count; idx++)
            {
                PdfLayoutImage img = layout.Images[idx];
                double x, y, w, h;
                if (img.HasExplicitPlacement)
                {
                    (x, y, w, h) = MapAndClampBox(
                        img.LeftPt, img.TopPt, img.WidthPt, img.HeightPt, scaleX, scaleY, slideWIn, slideHIn);
                }
                else
                {
                    double availW = Math.Max(1.0, slideWIn - 1.6);
                    double availH = Math.Max(1.0, slideHIn - 2.0);
                    double aspect = img.ImageInfo.WidthPx / (double)Math.Max(1, img.ImageInfo.HeightPx);
                    w = Math.Min(availW, availH * aspect);
                    h = Math.Max(0.3, w / Math.Max(0.1, aspect));
                    x = Math.Clamp((slideWIn - w) * 0.5, 0.0, Math.Max(0.0, slideWIn - MinShapeExtentIn));
                    y = Math.Clamp(1.0 + idx * 0.25, 0.0, Math.Max(0.0, slideHIn - h));
                }

                slide.AddImage(img.EncodedBytes, x, y, w, h);
            }
        }

        // Layer 5: Editable positioned text boxes
        List<SlideTextBlock> blocks = BuildTextBlocks(layout.Lines, options.MergeAdjacentTextLines);
        foreach (SlideTextBlock block in CollectionsMarshal.AsSpan(blocks))
        {
            EmitSlideTextBlock(slide, block, layout, scaleX, scaleY, avgScale, slideWIn, slideHIn, options);
        }
    }

    private static List<SlideTextBlock> BuildTextBlocks(IReadOnlyList<PdfLayoutLine> lines, bool mergeAdjacent)
    {
        var blocks = new List<SlideTextBlock>(lines.Count);
        if (lines.Count == 0) return blocks;

        if (!mergeAdjacent)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                blocks.Add(new SlideTextBlock(lines[i]));
            }
            return blocks;
        }

        for (int i = 0; i < lines.Count; i++)
        {
            PdfLayoutLine line = lines[i];
            SlideTextBlock? bestMatch = null;
            double bestGap = double.MaxValue;

            for (int b = blocks.Count - 1; b >= 0; b--)
            {
                SlideTextBlock cand = blocks[b];
                if (!CanAppendLineToBlock(cand, line, out double vGap)) continue;
                if (vGap < bestGap)
                {
                    bestGap = vGap;
                    bestMatch = cand;
                }
            }

            if (bestMatch is not null) bestMatch.AddLine(line);
            else blocks.Add(new SlideTextBlock(line));
        }

        return blocks;
    }

    private static bool CanAppendLineToBlock(SlideTextBlock block, PdfLayoutLine line, out double vGap)
    {
        PdfLayoutLine prev = block.Lines[^1];
        vGap = line.TopPt - prev.BottomPt;

        if (line.ContainerRectIndex != block.ContainerRectIndex) return false;
        double maxGap = Math.Max(6.5, prev.FontSizePt * 0.85);
        if (vGap < -prev.FontSizePt * 0.35 || vGap > maxGap) return false;

        if (Math.Abs(line.FontSizePt - prev.FontSizePt) > Math.Max(1.8, prev.FontSizePt * 0.16)) return false;
        if (line.IsBold != prev.IsBold) return false;
        if (!string.Equals(line.ColorHex, prev.ColorHex, StringComparison.OrdinalIgnoreCase)) return false;

        double leftDiff = Math.Abs(line.LeftPt - block.MinLeftPt);
        double centerDiff = Math.Abs(line.CenterXPt - block.CenterXPt);
        double horizOverlap = Math.Min(block.MaxRightPt, line.RightPt) - Math.Max(block.MinLeftPt, line.LeftPt);
        double minWidth = Math.Max(1.0, Math.Min(block.MaxRightPt - block.MinLeftPt, line.WidthPt));

        double alignTol = Math.Max(18.0, prev.FontSizePt * 1.5);
        return leftDiff <= alignTol || centerDiff <= alignTol || (horizOverlap / minWidth) >= 0.25;
    }

    private static void EmitSlideTextBlock(
        PresentationSlideBuilder slide,
        SlideTextBlock block,
        PdfPageLayout layout,
        double scaleX,
        double scaleY,
        double avgScale,
        double slideWIn,
        double slideHIn,
        PdfToPresentationOptions options)
    {
        const double padHIn = 0.05;
        const double padVIn = 0.03;

        PdfLayoutLine lead = block.Lines[0];
        double fontPt = Math.Clamp(lead.FontSizePt * avgScale, options.MinimumFontSizePt, options.MaximumFontSizePt);
        TextAlignment alignment = ResolveBlockAlignment(block, layout);

        double rawXIn = (block.MinLeftPt / PtPerInch) * scaleX - padHIn;
        double rawYIn = (block.MinTopPt / PtPerInch) * scaleY - padVIn;
        double extraWIn = alignment == TextAlignment.Left ? 0.22 : 0.16;
        double rawWIn = ((block.MaxRightPt - block.MinLeftPt) / PtPerInch) * scaleX + padHIn * 2.0 + extraWIn;
        double minHeightIn = (fontPt * 1.32 * block.Lines.Count) / PtPerInch + padVIn * 2.0;
        double rawHIn = Math.Max(((block.MaxBottomPt - block.MinTopPt) / PtPerInch) * scaleY + padVIn * 2.0 + 0.06, minHeightIn);

        // If inside a card rectangle, keep text box neatly within the card's horizontal bounds
        if (block.ContainerRectIndex >= 0 && block.ContainerRectIndex < layout.Rectangles.Count)
        {
            PdfLayoutRect c = layout.Rectangles[block.ContainerRectIndex];
            double cardLeftIn = (c.LeftPt / PtPerInch) * scaleX;
            double cardRightIn = (c.RightPt / PtPerInch) * scaleX;
            if (rawXIn < cardLeftIn) rawXIn = cardLeftIn;
            double maxRightIn = Math.Max(cardLeftIn + MinShapeExtentIn, cardRightIn - 0.04);
            if (rawXIn + rawWIn > maxRightIn)
            {
                rawWIn = Math.Max(MinShapeExtentIn, maxRightIn - rawXIn);
            }
        }

        double x = Math.Clamp(rawXIn, 0.0, Math.Max(0.0, slideWIn - MinShapeExtentIn));
        double y = Math.Clamp(rawYIn, 0.0, Math.Max(0.0, slideHIn - MinShapeExtentIn));
        double w = Math.Clamp(rawWIn, MinShapeExtentIn, Math.Max(MinShapeExtentIn, slideWIn - x));
        double h = Math.Clamp(rawHIn, MinShapeExtentIn, Math.Max(MinShapeExtentIn, slideHIn - y));

        if (HasMixedInlineRunStyles(block))
        {
            EmitRichTextBox(slide, block, alignment, x, y, w, h, padHIn, padVIn, fontPt, avgScale, options);
            return;
        }

        string text = JoinBlockLines(block.Lines);
        if (string.IsNullOrEmpty(text)) return;

        slide.AddTextBox(text, x, y, w, h, tb =>
        {
            tb.FontSize(fontPt)
              .Bold(lead.IsBold)
              .Italic(lead.IsItalic)
              .Color(lead.ColorHex)
              .Align(alignment)
              .VerticalAlign(VerticalAlignment.Top)
              .PaddingInches(padHIn, padVIn)
              .AutoFit(true);

            if (!string.IsNullOrWhiteSpace(options.LatinFont))
            {
                tb.FontFamily(options.LatinFont);
            }
        });
    }

    private static TextAlignment ResolveBlockAlignment(SlideTextBlock block, PdfPageLayout layout)
    {
        if (block.Lines.Count == 1)
        {
            return block.Lines[0].Alignment;
        }

        double minLeft = double.MaxValue, maxLeft = double.MinValue;
        double minRight = double.MaxValue, maxRight = double.MinValue;
        double minCenter = double.MaxValue, maxCenter = double.MinValue;
        double minW = double.MaxValue, maxW = double.MinValue;

        foreach (PdfLayoutLine line in CollectionsMarshal.AsSpan(block.Lines))
        {
            if (line.LeftPt < minLeft) minLeft = line.LeftPt;
            if (line.LeftPt > maxLeft) maxLeft = line.LeftPt;
            if (line.RightPt < minRight) minRight = line.RightPt;
            if (line.RightPt > maxRight) maxRight = line.RightPt;
            if (line.CenterXPt < minCenter) minCenter = line.CenterXPt;
            if (line.CenterXPt > maxCenter) maxCenter = line.CenterXPt;
            if (line.WidthPt < minW) minW = line.WidthPt;
            if (line.WidthPt > maxW) maxW = line.WidthPt;
        }

        double leftSpread = maxLeft - minLeft;
        double centerSpread = maxCenter - minCenter;
        double rightSpread = maxRight - minRight;
        double widthVariance = maxW - minW;

        // Multi-line paragraphs sharing a consistent left margin are left-aligned
        if (leftSpread <= 6.0 && (widthVariance > 10.0 || leftSpread <= centerSpread + 2.0))
        {
            return TextAlignment.Left;
        }

        if (widthVariance > 10.0 && centerSpread <= 6.0 && leftSpread > 8.0)
        {
            return TextAlignment.Center;
        }

        if (widthVariance > 10.0 && rightSpread <= 6.0 && leftSpread > 8.0)
        {
            return TextAlignment.Right;
        }

        // Inside a card, default multi-line text to Left unless every line is explicitly narrow & centered
        if (block.ContainerRectIndex >= 0 && block.ContainerRectIndex < layout.Rectangles.Count)
        {
            PdfLayoutRect c = layout.Rectangles[block.ContainerRectIndex];
            if (maxW >= c.WidthPt * 0.72)
            {
                return TextAlignment.Left;
            }
        }

        return block.Lines[0].Alignment;
    }

    private static bool HasMixedInlineRunStyles(SlideTextBlock block)
    {
        PdfLayoutLine lead = block.Lines[0];
        foreach (PdfLayoutLine line in CollectionsMarshal.AsSpan(block.Lines))
        {
            if (line.Runs.Count <= 1) continue;
            foreach (PdfLayoutTextRun run in line.Runs)
            {
                if (string.IsNullOrWhiteSpace(run.Text)) continue;
                if (!string.Equals(run.ColorHex, lead.ColorHex, StringComparison.OrdinalIgnoreCase)) return true;
                if (Math.Abs(run.FontSizePt - lead.FontSizePt) > 1.5) return true;
                if (run.IsBold != lead.IsBold) return true;
                if (run.IsItalic != lead.IsItalic) return true;
            }
        }
        return false;
    }

    private static void EmitRichTextBox(
        PresentationSlideBuilder slide,
        SlideTextBlock block,
        TextAlignment blockAlignment,
        double x,
        double y,
        double w,
        double h,
        double padHIn,
        double padVIn,
        double defaultFontPt,
        double avgScale,
        PdfToPresentationOptions options)
    {
        slide.AddRichTextBox(x, y, w, h, rt =>
        {
            rt.DefaultFontSize(defaultFontPt)
              .DefaultColor(block.Lines[0].ColorHex)
              .PaddingInches(padHIn, padVIn)
              .VerticalAlign(VerticalAlignment.Top)
              .AutoFit(true);

            if (!string.IsNullOrWhiteSpace(options.LatinFont))
            {
                rt.DefaultFontFamily(options.LatinFont);
            }

            foreach (PdfLayoutLine line in block.Lines)
            {
                rt.AddParagraph(p =>
                {
                    p.Align(blockAlignment);
                    PdfLayoutTextRun? prevRun = null;
                    char lastChar = '\0';
                    foreach (PdfLayoutTextRun run in line.Runs)
                    {
                        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(run.Text);
                        if (clean.Length == 0) continue;

                        if (prevRun is not null && lastChar != '\0' && !char.IsWhiteSpace(lastChar) && !char.IsWhiteSpace(clean[0]))
                        {
                            double gap = run.LeftPt - prevRun.RightPt;
                            double minFs = Math.Max(4.0, Math.Min(prevRun.FontSizePt, run.FontSizePt));
                            bool bothCjk = PdfLayoutGeometryHelper.IsWideCjkChar(lastChar) &&
                                           PdfLayoutGeometryHelper.IsWideCjkChar(clean[0]);
                            if (gap > (bothCjk ? minFs * 0.45 : Math.Max(1.5, minFs * 0.18)))
                            {
                                clean = " " + clean;
                            }
                        }

                        double runPt = Math.Clamp(run.FontSizePt * avgScale, options.MinimumFontSizePt, options.MaximumFontSizePt);
                        p.AddRun(clean, r =>
                        {
                            r.FontSize(runPt).Bold(run.IsBold).Italic(run.IsItalic).Color(run.ColorHex);
                        });
                        lastChar = clean[^1];
                        prevRun = run;
                    }
                });
            }
        });
    }

    private static string JoinBlockLines(List<PdfLayoutLine> lines)
    {
        if (lines.Count == 1) return OoxmlXmlSecurity.StripInvalidXmlChars(lines[0].Text);
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(OoxmlXmlSecurity.StripInvalidXmlChars(lines[i].Text));
        }
        return sb.ToString();
    }

    private static (double X, double Y, double W, double H) MapAndClampBox(
        double leftPt,
        double topPt,
        double widthPt,
        double heightPt,
        double scaleX,
        double scaleY,
        double slideWIn,
        double slideHIn)
    {
        double rawX = (leftPt / PtPerInch) * scaleX;
        double rawY = (topPt / PtPerInch) * scaleY;
        double rawW = (widthPt / PtPerInch) * scaleX;
        double rawH = (heightPt / PtPerInch) * scaleY;

        double x = Math.Clamp(rawX, 0.0, Math.Max(0.0, slideWIn - MinShapeExtentIn));
        double y = Math.Clamp(rawY, 0.0, Math.Max(0.0, slideHIn - MinShapeExtentIn));
        double w = Math.Clamp(rawW, MinShapeExtentIn, Math.Max(MinShapeExtentIn, slideWIn - x));
        double h = Math.Clamp(rawH, MinShapeExtentIn, Math.Max(MinShapeExtentIn, slideHIn - y));
        return (x, y, w, h);
    }
}
