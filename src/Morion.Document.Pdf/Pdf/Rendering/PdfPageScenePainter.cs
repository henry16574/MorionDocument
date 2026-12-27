using System;
using System.Collections.Generic;
using Morion.Document.Media;

namespace Morion.Document.Pdf.Rendering;

/// <summary>
/// 將抽取出的 <see cref="PdfPageRenderScene"/> 依嚴格繪製 Z-order 順序重放至任何
/// <see cref="IPdfRenderCanvas"/>（例如 SkiaSharp 或 <c>Morion.Graphics</c>）之無狀態場景繪製器。
/// </summary>
public static class PdfPageScenePainter
{
    private const int KindRect = 0;
    private const int KindPath = 1;
    private const int KindImage = 2;
    private const int KindRule = 3;
    private const int KindText = 4;

    /// <summary>
    /// 將 <paramref name="scene"/> 依背景、背景漸層／背景圖，以及依 <c>DrawOrder</c> 排序的向量圖形、圖片、線段與文字繪製至 <paramref name="canvas"/>。
    /// </summary>
    public static void Paint(
        PdfPageRenderScene scene,
        IPdfRenderCanvas canvas,
        PdfRasterizationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(canvas);

        string bgHex = NormalizeHex(scene.BackgroundColorHex)
            ?? NormalizeHex(options?.BackgroundColorHex)
            ?? "#FFFFFF";

        canvas.Clear(bgHex);

        if (!string.IsNullOrWhiteSpace(scene.BackgroundGradientEndHex))
        {
            string endHex = NormalizeHex(scene.BackgroundGradientEndHex) ?? bgHex;
            canvas.FillLinearGradientRect(
                0.0, 0.0, scene.WidthPt, scene.HeightPt, bgHex, endHex, scene.BackgroundGradientAngle);
        }

        if (scene.BackgroundImage is { EncodedBytes.Length: > 0 } bgImg)
        {
            canvas.DrawImage(
                bgImg.EncodedBytes, bgImg.MimeType, bgImg.LeftPt, bgImg.TopPt,
                bgImg.WidthPt, bgImg.HeightPt, bgImg.Opacity);
        }

        IReadOnlyList<PdfRenderPath> paths = scene.Paths ?? [];
        int totalItems = scene.Rectangles.Count + paths.Count + scene.Images.Count + scene.Rules.Count + scene.TextRuns.Count;
        if (totalItems == 0)
            return;

        var drawList = new List<(int DrawOrder, int KindOrder, int Seq, int Index)>(totalItems);
        int seq = 0;

        for (int i = 0; i < scene.Rectangles.Count; i++)
            drawList.Add((scene.Rectangles[i].DrawOrder, KindRect, seq++, i));
        for (int i = 0; i < paths.Count; i++)
            drawList.Add((paths[i].DrawOrder, KindPath, seq++, i));
        for (int i = 0; i < scene.Images.Count; i++)
            drawList.Add((scene.Images[i].DrawOrder, KindImage, seq++, i));
        for (int i = 0; i < scene.Rules.Count; i++)
            drawList.Add((scene.Rules[i].DrawOrder, KindRule, seq++, i));
        for (int i = 0; i < scene.TextRuns.Count; i++)
            drawList.Add((scene.TextRuns[i].DrawOrder, KindText, seq++, i));

        drawList.Sort(static (a, b) =>
        {
            int cmp = a.DrawOrder.CompareTo(b.DrawOrder);
            if (cmp != 0) return cmp;
            cmp = a.KindOrder.CompareTo(b.KindOrder);
            return cmp != 0 ? cmp : a.Seq.CompareTo(b.Seq);
        });

        for (int i = 0; i < drawList.Count; i++)
        {
            (_, int kind, _, int idx) = drawList[i];
            switch (kind)
            {
                case KindRect:
                {
                    PdfRenderRect r = scene.Rectangles[idx];
                    canvas.DrawRectangle(
                        r.LeftPt, r.TopPt, r.WidthPt, r.HeightPt, r.CornerRadiusPt,
                        NormalizeHex(r.FillColorHex), NormalizeHex(r.StrokeColorHex),
                        r.StrokeWidthPt, r.Opacity);
                    break;
                }
                case KindPath:
                {
                    PdfRenderPath p = paths[idx];
                    if (p.Segments.Count >= 2)
                    {
                        canvas.DrawPath(p);
                    }
                    break;
                }
                case KindImage:
                {
                    PdfRenderImage img = scene.Images[idx];
                    if (img.EncodedBytes.Length > 0)
                    {
                        canvas.DrawImage(
                            img.EncodedBytes, img.MimeType,
                            img.LeftPt, img.TopPt, img.WidthPt, img.HeightPt, img.Opacity);
                    }
                    break;
                }
                case KindRule:
                {
                    PdfRenderRule rule = scene.Rules[idx];
                    canvas.DrawLine(
                        rule.X1Pt, rule.Y1Pt, rule.X2Pt, rule.Y2Pt,
                        NormalizeHex(rule.ColorHex) ?? "#1F2937", rule.WidthPt, rule.HasArrowHead);
                    break;
                }
                case KindText:
                {
                    PdfRenderTextRun run = scene.TextRuns[idx];
                    if (!string.IsNullOrEmpty(run.Text))
                        canvas.DrawText(run);
                    break;
                }
            }
        }
    }

    internal static PdfPageRenderScene ToRenderScene(PdfPageLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        PdfRenderImage? bgImg = layout.BackgroundImage is { } b ? MapImage(b) : null;

        var rects = new PdfRenderRect[layout.Rectangles.Count];
        for (int i = 0; i < layout.Rectangles.Count; i++)
        {
            PdfLayoutRect r = layout.Rectangles[i];
            rects[i] = new PdfRenderRect(
                r.LeftPt, r.TopPt, r.WidthPt, r.HeightPt,
                NormalizeHex(r.FillColorHex), NormalizeHex(r.StrokeColorHex),
                r.StrokeWidthPt, r.CornerRadiusPt, r.Opacity, r.DrawOrder);
        }

        var images = new PdfRenderImage[layout.Images.Count];
        for (int i = 0; i < layout.Images.Count; i++)
            images[i] = MapImage(layout.Images[i]);

        var rules = new PdfRenderRule[layout.Rules.Count];
        for (int i = 0; i < layout.Rules.Count; i++)
        {
            PdfLayoutRule rl = layout.Rules[i];
            rules[i] = new PdfRenderRule(
                rl.X1Pt, rl.Y1Pt, rl.X2Pt, rl.Y2Pt,
                NormalizeHex(rl.ColorHex) ?? "#1F2937", rl.WidthPt, rl.HasArrowHead, rl.DrawOrder);
        }

        var runList = new List<PdfRenderTextRun>(layout.TextRuns.Count);
        for (int i = 0; i < layout.TextRuns.Count; i++)
        {
            PdfLayoutTextRun t = layout.TextRuns[i];
            // ISO 32000-1 §9.3.6: Text rendering mode 3 (invisible) must not be rasterized visibly.
            if (t.TextRenderMode == 3)
                continue;

            runList.Add(new PdfRenderTextRun(
                t.Text, t.LeftPt, t.TopPt, t.RightPt, t.BottomPt, t.BaselineTopDownPt,
                t.FontSizePt, t.IsBold, t.IsItalic, t.IsMonospace,
                NormalizeHex(t.ColorHex) ?? "#111827", t.FontName, t.Opacity, t.RotationDegrees, t.DrawOrder));
        }

        IReadOnlyList<PdfLayoutPath> layoutPaths = layout.Paths ?? [];
        PdfRenderPath[] renderPaths = layoutPaths.Count == 0 ? [] : new PdfRenderPath[layoutPaths.Count];
        for (int i = 0; i < layoutPaths.Count; i++)
        {
            PdfLayoutPath p = layoutPaths[i];
            renderPaths[i] = new PdfRenderPath(
                p.Segments,
                NormalizeHex(p.FillColorHex),
                NormalizeHex(p.StrokeColorHex),
                p.StrokeWidthPt,
                p.EvenOddFill,
                p.FillOpacity,
                p.StrokeOpacity,
                p.DrawOrder);
        }

        return new PdfPageRenderScene(
            layout.PageNumber,
            layout.WidthPt,
            layout.HeightPt,
            NormalizeHex(layout.BackgroundColorHex),
            NormalizeHex(layout.BackgroundGradientEndHex),
            layout.BackgroundGradientAngle,
            bgImg,
            runList,
            rects,
            rules,
            images,
            renderPaths);
    }

    private static PdfRenderImage MapImage(PdfLayoutImage img) =>
        new(
            img.EncodedBytes,
            ToMimeType(img.ImageInfo.Format),
            img.ImageInfo.WidthPx,
            img.ImageInfo.HeightPx,
            img.LeftPt,
            img.TopPt,
            img.WidthPt,
            img.HeightPt,
            img.Opacity,
            img.DrawOrder);

    private static string ToMimeType(OoxmlImageFormat format) => format switch
    {
        OoxmlImageFormat.Jpeg => "image/jpeg",
        OoxmlImageFormat.Gif => "image/gif",
        OoxmlImageFormat.Bmp => "image/bmp",
        OoxmlImageFormat.WebP => "image/webp",
        OoxmlImageFormat.Svg => "image/svg+xml",
        _ => "image/png"
    };

    private static string? NormalizeHex(string? hex)
    {
        if (string.IsNullOrEmpty(hex))
            return null;

        if (hex.Length == 6 && !char.IsWhiteSpace(hex[0]) && !char.IsWhiteSpace(hex[5]))
        {
            return hex switch
            {
                "000000" => "#000000",
                "FFFFFF" => "#FFFFFF",
                "111827" => "#111827",
                "1E293B" => "#1E293B",
                "1F2937" => "#1F2937",
                "242424" => "#242424",
                "475569" => "#475569",
                "047857" => "#047857",
                "059669" => "#059669",
                "10B981" => "#10B981",
                "CBD5E1" => "#CBD5E1",
                "E2E8F0" => "#E2E8F0",
                "F0FDF4" => "#F0FDF4",
                "F8FAFC" => "#F8FAFC",
                "ECFDF5" => "#ECFDF5",
                "D1FAE5" => "#D1FAE5",
                _ => hex[0] == '#' ? hex : "#" + hex
            };
        }

        if (hex[0] == '#' && !char.IsWhiteSpace(hex[^1]))
            return hex;

        if (string.IsNullOrWhiteSpace(hex))
            return null;

        string trimmed = hex.Trim();
        if (trimmed.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            return "transparent";

        return trimmed.StartsWith('#') ? trimmed : "#" + trimmed;
    }
}
