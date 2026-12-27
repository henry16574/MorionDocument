using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed lossless PDF 1.4–2.0 annotation overlay engine rendering vector freehand ink strokes
/// and rotated translucent stamps (with Latin/CJK TrueType subsetting + <c>/ToUnicode</c> CMaps)
/// via isolated Form XObject overlays while preserving original vectors, images, and <c>/AcroForm</c> fields.
/// </summary>
internal static class PdfAnnotationOverlayWriter
{
    private sealed record PageOverlayPayload(string ContentOps, List<(string Name, double Opacity)> ExtGStates);

    public static byte[] Apply(
        byte[] pdfBytes,
        IReadOnlyList<PdfInkStroke>? inkStrokes,
        IReadOnlyList<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        if (pdfBytes.Length == 0)
            throw new ArgumentException("Source PDF byte array cannot be empty.", nameof(pdfBytes));

        PdfAnnotationOptions opts = options ?? new PdfAnnotationOptions();
        ValidateOptions(opts);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, opts.ReadOptions);
        if (doc.PageCount == 0)
            throw new InvalidDataException("Source PDF contains zero pages.");

        int strokeCount = inkStrokes?.Count ?? 0;
        int stampCount = stamps?.Count ?? 0;
        if (strokeCount == 0 && stampCount == 0)
            return (byte[])pdfBytes.Clone();

        var strokesByPage = new SortedDictionary<int, List<PdfInkStroke>>();
        var stampsByPage = new SortedDictionary<int, List<PdfStampAnnotation>>();
        var touchedPages = new SortedSet<int>();

        if (inkStrokes is not null)
        {
            ValidateAndGroupInkStrokes(inkStrokes, doc.PageCount, strokesByPage, touchedPages);
        }

        if (stamps is not null)
        {
            ValidateAndGroupStamps(stamps, doc.PageCount, stampsByPage, touchedPages);
        }

        PdfFontFamilyRegistry fontRegistry = PdfOverlaySupport.CreateFontRegistry(
            opts.AutoDiscoverSystemCjkFont,
            opts.FallbackCjkFontBytes,
            opts.FallbackCjkFontPath,
            opts.FallbackCjkFontFaceIndex,
            opts.CustomFontFamily,
            opts.CustomFontBytes,
            opts.CustomFontPath,
            opts.CustomFontFaceIndex,
            out bool hasDefaultCustomFont);

        var renderedPages = new Dictionary<int, PageOverlayPayload>(touchedPages.Count);
        bool usedF1 = false, usedF2 = false, usedF3 = false, usedF4 = false;

        foreach (int pageNum in touchedPages)
        {
            PdfReaderPage page = doc.GetPage(pageNum);
            strokesByPage.TryGetValue(pageNum, out List<PdfInkStroke>? pageStrokes);
            stampsByPage.TryGetValue(pageNum, out List<PdfStampAnnotation>? pageStamps);

            PageOverlayPayload payload = RenderPageAnnotations(
                page, pageStrokes, pageStamps, opts, fontRegistry, hasDefaultCustomFont);
            renderedPages[pageNum] = payload;

            if (!usedF1 && payload.ContentOps.Contains("/F1 ", StringComparison.Ordinal)) usedF1 = true;
            if (!usedF2 && payload.ContentOps.Contains("/F2 ", StringComparison.Ordinal)) usedF2 = true;
            if (!usedF3 && payload.ContentOps.Contains("/F3 ", StringComparison.Ordinal)) usedF3 = true;
            if (!usedF4 && payload.ContentOps.Contains("/F4 ", StringComparison.Ordinal)) usedF4 = true;
        }

        bool canUseIncremental = !doc.IsEncrypted &&
                                 doc.HasValidXref &&
                                 doc.LastXrefOffset > 0 &&
                                 PdfOverlaySupport.AllPagesHaveObjectNumbers(doc, touchedPages);

        if (canUseIncremental)
        {
            var updates = new SortedDictionary<int, byte[]>();
            int nextId = Math.Max(1, Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0));
            string? fontResDict = PdfOverlaySupport.EmitOverlayFontResources(
                fontRegistry, usedF1, usedF2, usedF3, usedF4, updates, ref nextId);
            EmitPageOverlayUpdates(doc, renderedPages, fontResDict, updates, ref nextId);
            return PdfOverlaySupport.AppendIncrementalSection(doc, updates, nextId);
        }

        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(doc, out int rewriteNextId);
        string? rewriteFontRes = PdfOverlaySupport.EmitOverlayFontResources(
            fontRegistry, usedF1, usedF2, usedF3, usedF4, objects, ref rewriteNextId);
        EmitPageOverlayUpdates(doc, renderedPages, rewriteFontRes, objects, ref rewriteNextId);
        return PdfOverlaySupport.FinalizeFullRewrite(doc, objects, ref rewriteNextId, preserveClassicXref: false);
    }

    private static void ValidateOptions(PdfAnnotationOptions opts)
    {
        if (opts.FallbackCjkFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.FallbackCjkFontFaceIndex, "FallbackCjkFontFaceIndex cannot be negative.");
        if (opts.CustomFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.CustomFontFaceIndex, "CustomFontFaceIndex cannot be negative.");
    }

    private static void ValidateAndGroupInkStrokes(
        IReadOnlyList<PdfInkStroke> strokes,
        int pageCount,
        SortedDictionary<int, List<PdfInkStroke>> grouped,
        SortedSet<int> touchedPages)
    {
        for (int i = 0; i < strokes.Count; i++)
        {
            PdfInkStroke? stroke = strokes[i];
            if (stroke is null)
                throw new ArgumentException($"Ink stroke at index {i} cannot be null.", nameof(strokes));
            if (stroke.PageNumber < 1 || stroke.PageNumber > pageCount)
                throw new ArgumentOutOfRangeException(nameof(strokes), stroke.PageNumber, $"Ink stroke page {stroke.PageNumber} is outside 1..{pageCount}.");
            if (stroke.Points is null || stroke.Points.Count == 0)
                throw new ArgumentException($"Ink stroke at index {i} must contain at least one point.", nameof(strokes));
            if (!double.IsFinite(stroke.StrokeWidthPt) || stroke.StrokeWidthPt <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(strokes), stroke.StrokeWidthPt, "StrokeWidthPt must be finite and positive.");
            if (!double.IsFinite(stroke.Opacity) || stroke.Opacity < 0.0 || stroke.Opacity > 1.0)
                throw new ArgumentOutOfRangeException(nameof(strokes), stroke.Opacity, "Opacity must be finite and within [0, 1].");

            _ = DocumentColor.NormalizeHex(stroke.ColorHex, "D13438");

            for (int p = 0; p < stroke.Points.Count; p++)
            {
                PdfInkPoint? pt = stroke.Points[p];
                if (pt is null)
                    throw new ArgumentException($"Ink stroke at index {i} contains a null point at index {p}.", nameof(strokes));
                if (!double.IsFinite(pt.NormalizedX) || pt.NormalizedX < 0.0 || pt.NormalizedX > 1.0)
                    throw new ArgumentOutOfRangeException(nameof(strokes), pt.NormalizedX, "NormalizedX must be within [0, 1].");
                if (!double.IsFinite(pt.NormalizedY) || pt.NormalizedY < 0.0 || pt.NormalizedY > 1.0)
                    throw new ArgumentOutOfRangeException(nameof(strokes), pt.NormalizedY, "NormalizedY must be within [0, 1].");
            }

            if (!grouped.TryGetValue(stroke.PageNumber, out List<PdfInkStroke>? list))
            {
                list = [];
                grouped[stroke.PageNumber] = list;
            }
            list.Add(stroke);
            touchedPages.Add(stroke.PageNumber);
        }
    }

    private static void ValidateAndGroupStamps(
        IReadOnlyList<PdfStampAnnotation> stamps,
        int pageCount,
        SortedDictionary<int, List<PdfStampAnnotation>> grouped,
        SortedSet<int> touchedPages)
    {
        for (int i = 0; i < stamps.Count; i++)
        {
            PdfStampAnnotation? stamp = stamps[i];
            if (stamp is null)
                throw new ArgumentException($"Stamp annotation at index {i} cannot be null.", nameof(stamps));
            if (stamp.PageNumber < 1 || stamp.PageNumber > pageCount)
                throw new ArgumentOutOfRangeException(nameof(stamps), stamp.PageNumber, $"Stamp page {stamp.PageNumber} is outside 1..{pageCount}.");
            if (!double.IsFinite(stamp.NormalizedLeft) || stamp.NormalizedLeft < 0.0 || stamp.NormalizedLeft > 1.0)
                throw new ArgumentOutOfRangeException(nameof(stamps), stamp.NormalizedLeft, "NormalizedLeft must be within [0, 1].");
            if (!double.IsFinite(stamp.NormalizedTop) || stamp.NormalizedTop < 0.0 || stamp.NormalizedTop > 1.0)
                throw new ArgumentOutOfRangeException(nameof(stamps), stamp.NormalizedTop, "NormalizedTop must be within [0, 1].");
            if (!double.IsFinite(stamp.NormalizedWidth) || stamp.NormalizedWidth <= 0.0 || stamp.NormalizedWidth > 1.0)
                throw new ArgumentOutOfRangeException(nameof(stamps), stamp.NormalizedWidth, "NormalizedWidth must be within (0, 1].");
            if (!double.IsFinite(stamp.NormalizedHeight) || stamp.NormalizedHeight <= 0.0 || stamp.NormalizedHeight > 1.0)
                throw new ArgumentOutOfRangeException(nameof(stamps), stamp.NormalizedHeight, "NormalizedHeight must be within (0, 1].");
            if (string.IsNullOrWhiteSpace(stamp.Text))
                throw new ArgumentException($"Stamp annotation at index {i} must specify non-empty Text.", nameof(stamps));
            if (!double.IsFinite(stamp.Opacity) || stamp.Opacity < 0.0 || stamp.Opacity > 1.0)
                throw new ArgumentOutOfRangeException(nameof(stamps), stamp.Opacity, "Opacity must be finite and within [0, 1].");
            if (!double.IsFinite(stamp.RotationDegrees))
                throw new ArgumentOutOfRangeException(nameof(stamps), stamp.RotationDegrees, "RotationDegrees must be finite.");

            _ = DocumentColor.NormalizeHex(stamp.ColorHex, "C42B1C");

            if (!grouped.TryGetValue(stamp.PageNumber, out List<PdfStampAnnotation>? list))
            {
                list = [];
                grouped[stamp.PageNumber] = list;
            }
            list.Add(stamp);
            touchedPages.Add(stamp.PageNumber);
        }
    }

    private static PageOverlayPayload RenderPageAnnotations(
        PdfReaderPage page,
        List<PdfInkStroke>? strokes,
        List<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions opts,
        PdfFontFamilyRegistry fontRegistry,
        bool hasDefaultCustomFont)
    {
        double pageW = Math.Max(1.0, page.WidthPt);
        double pageH = Math.Max(1.0, page.HeightPt);
        var sb = new StringBuilder(256);
        var extGStates = new List<(string Name, double Opacity)>();
        var gsLookup = new Dictionary<int, string>();

        string? RegisterOpacity(double opacity)
        {
            double clamped = Math.Clamp(opacity, 0.0, 1.0);
            if (clamped >= 0.9995) return null;
            int key = (int)Math.Round(clamped * 1000.0);
            if (gsLookup.TryGetValue(key, out string? existing)) return existing;
            string name = string.Create(CultureInfo.InvariantCulture, $"GSAnnot{extGStates.Count + 1}");
            extGStates.Add((name, clamped));
            gsLookup[key] = name;
            return name;
        }

        if (strokes is not null)
        {
            foreach (PdfInkStroke stroke in strokes)
            {
                AppendInkStrokeOperators(sb, stroke, pageW, pageH, RegisterOpacity);
            }
        }

        if (stamps is not null)
        {
            string? resolvedFamily = hasDefaultCustomFont
                ? PdfOverlaySupport.DefaultCustomFamilyKey
                : opts.CustomFontFamily;
            foreach (PdfStampAnnotation stamp in stamps)
            {
                AppendStampOperators(sb, stamp, pageW, pageH, resolvedFamily, fontRegistry, RegisterOpacity);
            }
        }

        return new PageOverlayPayload(sb.ToString(), extGStates);
    }

    private static void AppendInkStrokeOperators(
        StringBuilder sb,
        PdfInkStroke stroke,
        double pageW,
        double pageH,
        Func<double, string?> registerOpacity)
    {
        string colorHex = DocumentColor.NormalizeHex(stroke.ColorHex, "D13438");
        string? gsName = registerOpacity(stroke.Opacity);
        string gsOp = gsName is not null ? $"/{gsName} gs " : string.Empty;

        sb.Append("/MorionInk BMC\nq ");
        sb.Append(gsOp);

        if (stroke.Points.Count == 1)
        {
            double cx = stroke.Points[0].NormalizedX * pageW;
            double cy = pageH - stroke.Points[0].NormalizedY * pageH;
            double r = Math.Max(0.5, stroke.StrokeWidthPt * 0.5);
            double k = r * 0.5523;
            sb.Append(PdfWriterEngine.FormatColorOp(colorHex, stroke: false)).Append(' ');
            sb.Append(CultureInfo.InvariantCulture,
                $"{PdfWriterEngine.FormatNum(cx + r)} {PdfWriterEngine.FormatNum(cy)} m ")
              .Append(CultureInfo.InvariantCulture,
                $"{PdfWriterEngine.FormatNum(cx + r)} {PdfWriterEngine.FormatNum(cy + k)} {PdfWriterEngine.FormatNum(cx + k)} {PdfWriterEngine.FormatNum(cy + r)} {PdfWriterEngine.FormatNum(cx)} {PdfWriterEngine.FormatNum(cy + r)} c ")
              .Append(CultureInfo.InvariantCulture,
                $"{PdfWriterEngine.FormatNum(cx - k)} {PdfWriterEngine.FormatNum(cy + r)} {PdfWriterEngine.FormatNum(cx - r)} {PdfWriterEngine.FormatNum(cy + k)} {PdfWriterEngine.FormatNum(cx - r)} {PdfWriterEngine.FormatNum(cy)} c ")
              .Append(CultureInfo.InvariantCulture,
                $"{PdfWriterEngine.FormatNum(cx - r)} {PdfWriterEngine.FormatNum(cy - k)} {PdfWriterEngine.FormatNum(cx - k)} {PdfWriterEngine.FormatNum(cy - r)} {PdfWriterEngine.FormatNum(cx)} {PdfWriterEngine.FormatNum(cy - r)} c ")
              .Append(CultureInfo.InvariantCulture,
                $"{PdfWriterEngine.FormatNum(cx + k)} {PdfWriterEngine.FormatNum(cy - r)} {PdfWriterEngine.FormatNum(cx + r)} {PdfWriterEngine.FormatNum(cy - k)} {PdfWriterEngine.FormatNum(cx + r)} {PdfWriterEngine.FormatNum(cy)} c f Q\nEMC\n");
            return;
        }

        sb.Append(CultureInfo.InvariantCulture,
            $"1 J 1 j {PdfWriterEngine.FormatNum(stroke.StrokeWidthPt)} w {PdfWriterEngine.FormatColorOp(colorHex, stroke: true)} ");

        PdfInkPoint first = stroke.Points[0];
        sb.Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(first.NormalizedX * pageW)} {PdfWriterEngine.FormatNum(pageH - first.NormalizedY * pageH)} m");

        for (int i = 1; i < stroke.Points.Count; i++)
        {
            PdfInkPoint pt = stroke.Points[i];
            sb.Append(CultureInfo.InvariantCulture,
                $" {PdfWriterEngine.FormatNum(pt.NormalizedX * pageW)} {PdfWriterEngine.FormatNum(pageH - pt.NormalizedY * pageH)} l");
        }

        sb.Append(" S Q\nEMC\n");
    }

    private static void AppendStampOperators(
        StringBuilder sb,
        PdfStampAnnotation stamp,
        double pageW,
        double pageH,
        string? fontFamily,
        PdfFontFamilyRegistry fontRegistry,
        Func<double, string?> registerOpacity)
    {
        double boxX = stamp.NormalizedLeft * pageW;
        double boxTop = stamp.NormalizedTop * pageH;
        double boxW = Math.Max(4.0, stamp.NormalizedWidth * pageW);
        double boxH = Math.Max(4.0, stamp.NormalizedHeight * pageH);
        double boxY = pageH - boxTop - boxH;

        double cx = boxX + boxW * 0.5;
        double cy = boxY + boxH * 0.5;
        double halfW = boxW * 0.5;
        double halfH = boxH * 0.5;

        // Top-down clockwise RotationDegrees maps to bottom-up counter-clockwise PDF angle (-RotationDegrees).
        double rad = -stamp.RotationDegrees * (Math.PI / 180.0);
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);

        string colorHex = DocumentColor.NormalizeHex(stamp.ColorHex, "C42B1C");
        string? gsName = registerOpacity(stamp.Opacity);
        string gsOp = gsName is not null ? $"/{gsName} gs " : string.Empty;

        sb.Append("/MorionStamp BMC\nq ");
        sb.Append(gsOp);
        sb.Append(CultureInfo.InvariantCulture,
            $"1 0 0 1 {PdfWriterEngine.FormatNum(cx)} {PdfWriterEngine.FormatNum(cy)} cm ");
        sb.Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(cos)} {PdfWriterEngine.FormatNum(sin)} {PdfWriterEngine.FormatNum(-sin)} {PdfWriterEngine.FormatNum(cos)} 0 0 cm\n");

        if (stamp.DrawBorder)
        {
            double borderW = Math.Clamp(Math.Min(boxW, boxH) * 0.045, 1.2, 3.0);
            double radius = Math.Min(6.0, Math.Min(boxW, boxH) * 0.16);
            AppendRoundedRectStroke(sb, -halfW, -halfH, boxW, boxH, radius, borderW, colorHex);
            if (boxW > 30.0 && boxH > 18.0)
            {
                double inset = borderW + 2.0;
                AppendRoundedRectStroke(sb, -halfW + inset, -halfH + inset, boxW - inset * 2.0, boxH - inset * 2.0,
                    Math.Max(0.0, radius - inset * 0.5), Math.Max(0.5, borderW * 0.4), colorHex);
            }
        }

        string mainText = stamp.Text.Trim();
        bool hasSub = !string.IsNullOrWhiteSpace(stamp.SubText);
        string? subText = hasSub ? stamp.SubText!.Trim() : null;

        double maxTextW = boxW * 0.84;
        double mainFontPt = Math.Clamp(boxH * (hasSub ? 0.36 : 0.48), 6.0, 36.0);
        double mainW = fontRegistry.MeasureStyledTextWidthPt(mainText, mainFontPt, fontFamily, bold: true, italic: false, monospace: false);
        if (mainW > maxTextW && mainW > 0.1)
        {
            mainFontPt = Math.Max(5.0, mainFontPt * (maxTextW / mainW));
            mainW = fontRegistry.MeasureStyledTextWidthPt(mainText, mainFontPt, fontFamily, bold: true, italic: false, monospace: false);
        }

        sb.Append(PdfWriterEngine.FormatColorOp(colorHex, stroke: false)).Append('\n');

        if (!hasSub)
        {
            double mainBaseline = -mainFontPt * 0.34;
            sb.Append(CultureInfo.InvariantCulture,
                $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(-mainW * 0.5)} {PdfWriterEngine.FormatNum(mainBaseline)} Tm\n");
            fontRegistry.AppendStyledTextOperators(sb, mainText, mainFontPt, fontFamily, bold: true, italic: false, monospace: false);
            sb.Append("ET\n");
        }
        else
        {
            double subFontPt = Math.Clamp(mainFontPt * 0.52, 5.0, 18.0);
            double subW = fontRegistry.MeasureStyledTextWidthPt(subText!, subFontPt, fontFamily, bold: false, italic: false, monospace: false);
            if (subW > maxTextW && subW > 0.1)
            {
                subFontPt = Math.Max(4.5, subFontPt * (maxTextW / subW));
                subW = fontRegistry.MeasureStyledTextWidthPt(subText!, subFontPt, fontFamily, bold: false, italic: false, monospace: false);
            }

            double mainBaseline = subFontPt * 0.32;
            double subBaseline = -mainFontPt * 0.68;

            sb.Append(CultureInfo.InvariantCulture,
                $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(-mainW * 0.5)} {PdfWriterEngine.FormatNum(mainBaseline)} Tm\n");
            fontRegistry.AppendStyledTextOperators(sb, mainText, mainFontPt, fontFamily, bold: true, italic: false, monospace: false);
            sb.Append("ET\n");

            sb.Append(CultureInfo.InvariantCulture,
                $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(-subW * 0.5)} {PdfWriterEngine.FormatNum(subBaseline)} Tm\n");
            fontRegistry.AppendStyledTextOperators(sb, subText!, subFontPt, fontFamily, bold: false, italic: false, monospace: false);
            sb.Append("ET\n");
        }

        sb.Append("Q\nEMC\n");
    }

    private static void AppendRoundedRectStroke(
        StringBuilder sb, double x, double y, double w, double h, double radius, double lineW, string colorHex)
    {
        sb.Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(lineW)} w {PdfWriterEngine.FormatColorOp(colorHex, stroke: true)} ");
        if (radius <= 0.5)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(y)} {PdfWriterEngine.FormatNum(w)} {PdfWriterEngine.FormatNum(h)} re S\n");
            return;
        }

        double r = Math.Min(radius, Math.Min(w, h) * 0.45);
        double k = r * 0.5523;
        sb.Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x + r)} {PdfWriterEngine.FormatNum(y)} m {PdfWriterEngine.FormatNum(x + w - r)} {PdfWriterEngine.FormatNum(y)} l ")
          .Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x + w - r + k)} {PdfWriterEngine.FormatNum(y)} {PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(y + r - k)} {PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(y + r)} c ")
          .Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(y + h - r)} l ")
          .Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(y + h - r + k)} {PdfWriterEngine.FormatNum(x + w - r + k)} {PdfWriterEngine.FormatNum(y + h)} {PdfWriterEngine.FormatNum(x + w - r)} {PdfWriterEngine.FormatNum(y + h)} c ")
          .Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x + r)} {PdfWriterEngine.FormatNum(y + h)} l ")
          .Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x + r - k)} {PdfWriterEngine.FormatNum(y + h)} {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(y + h - r + k)} {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(y + h - r)} c ")
          .Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(y + r)} l ")
          .Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(y + r - k)} {PdfWriterEngine.FormatNum(x + r - k)} {PdfWriterEngine.FormatNum(y)} {PdfWriterEngine.FormatNum(x + r)} {PdfWriterEngine.FormatNum(y)} c S\n");
    }

    private static void EmitPageOverlayUpdates(
        PdfReaderDocument doc,
        Dictionary<int, PageOverlayPayload> renderedPages,
        string? fontResDict,
        SortedDictionary<int, byte[]> targetObjects,
        ref int nextId)
    {
        int? qPushStreamId = null;

        foreach (KeyValuePair<int, PageOverlayPayload> kvp in renderedPages)
        {
            PdfReaderPage page = doc.GetPage(kvp.Key);
            if (page.ObjectNumber <= 0)
                throw new InvalidDataException($"Page {kvp.Key} does not reference a valid indirect page object.");

            int formObjId = PdfOverlaySupport.EmitPageOverlayFormXObject(
                page, kvp.Value.ContentOps, fontResDict, kvp.Value.ExtGStates, targetObjects, ref nextId);

            var pageEntries = new Dictionary<string, PdfObject>(page.PageDict.Entries, StringComparer.Ordinal);
            var resEntries = new Dictionary<string, PdfObject>(page.EffectiveResources.Entries, StringComparer.Ordinal);
            var xObjEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
            if (resEntries.TryGetValue("XObject", out PdfObject? rawXo) && doc.ResolveDict(rawXo) is { } existingXo)
            {
                foreach (KeyValuePair<string, PdfObject> entry in existingXo.Entries)
                    xObjEntries[entry.Key] = entry.Value;
            }

            string overlayName = PdfOverlaySupport.PickUniqueKey(xObjEntries, "MorionAnnot");
            xObjEntries[overlayName] = new PdfIndirectRef(formObjId);
            resEntries["XObject"] = new PdfDict(xObjEntries);
            pageEntries["Resources"] = new PdfDict(resEntries);

            var existingContentRefs = new List<PdfObject>();
            if (pageEntries.TryGetValue("Contents", out PdfObject? origContents) && origContents is not PdfNull)
            {
                if (origContents is PdfArray inlineArr)
                {
                    existingContentRefs.AddRange(inlineArr.Items);
                }
                else if (origContents is PdfIndirectRef contentRef)
                {
                    if (doc.ResolveObject(contentRef.ObjectNumber) is PdfArray indirectArr)
                        existingContentRefs.AddRange(indirectArr.Items);
                    else
                        existingContentRefs.Add(contentRef);
                }
            }

            if (existingContentRefs.Count > 0)
            {
                if (!qPushStreamId.HasValue)
                {
                    byte[] qPushCompressed = PdfWriterEngine.CompressZlib("q\n"u8.ToArray());
                    qPushStreamId = nextId++;
                    targetObjects[qPushStreamId.Value] = PdfWriterEngine.BuildStreamObject(
                        string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {qPushCompressed.Length} >>"),
                        qPushCompressed);
                }

                string invokeOps = string.Create(CultureInfo.InvariantCulture, $"Q\nq /{overlayName} Do Q\n");
                byte[] invokeCompressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(invokeOps));
                int invokeStreamId = nextId++;
                targetObjects[invokeStreamId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {invokeCompressed.Length} >>"),
                    invokeCompressed);

                var combined = new List<PdfObject>(existingContentRefs.Count + 2) { new PdfIndirectRef(qPushStreamId.Value) };
                combined.AddRange(existingContentRefs);
                combined.Add(new PdfIndirectRef(invokeStreamId));
                pageEntries["Contents"] = new PdfArray(combined);
            }
            else
            {
                string invokeOps = string.Create(CultureInfo.InvariantCulture, $"q /{overlayName} Do Q\n");
                byte[] invokeCompressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(invokeOps));
                int invokeStreamId = nextId++;
                targetObjects[invokeStreamId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {invokeCompressed.Length} >>"),
                    invokeCompressed);
                pageEntries["Contents"] = new PdfIndirectRef(invokeStreamId);
            }

            targetObjects[page.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
        }
    }
}
