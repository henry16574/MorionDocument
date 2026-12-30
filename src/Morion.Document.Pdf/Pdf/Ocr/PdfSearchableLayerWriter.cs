using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Ocr;

/// <summary>
/// 利用 <see cref="IPdfOcrEngine"/> 辨識掃描 PDF 頁面影像，並透過 PDF 文字繪製模式 <c>3 Tr</c>（Invisible Text）
/// 在保留原始畫面結構與影像的前提下注入對齊原座標的可選取、可搜尋隱形文字圖層。
/// </summary>
internal static class PdfSearchableLayerWriter
{
    private const string CustomOcrFontFamily = "MorionOcrCustom";

    public static async Task<byte[]> MakeSearchableAsync(
        byte[] pdfBytes,
        IPdfOcrEngine ocrEngine,
        PdfOcrSearchableOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(ocrEngine);
        PdfOcrSearchableOptions opts = options ?? new PdfOcrSearchableOptions();
        ValidateOptions(opts);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        HashSet<int>? targetSet = opts.PageNumbers is { Count: > 0 }
            ? new HashSet<int>(opts.PageNumbers)
            : null;

        bool hasCustomFont = opts.CustomFontBytes is { Length: > 0 } || !string.IsNullOrWhiteSpace(opts.CustomFontPath);
        PdfFontFamilyRegistry fontRegistry = PdfOverlaySupport.CreateFontRegistry(
            autoDiscoverSystemCjkFont: !hasCustomFont,
            fallbackCjkFontBytes: null,
            fallbackCjkFontPath: null,
            fallbackCjkFontFaceIndex: 0,
            customFontFamily: hasCustomFont ? CustomOcrFontFamily : null,
            customFontBytes: opts.CustomFontBytes,
            customFontPath: opts.CustomFontPath,
            customFontFaceIndex: 0,
            out _);

        string? activeFontFamily = hasCustomFont ? CustomOcrFontFamily : null;
        var pageOverlays = new SortedDictionary<int, string>();
        var touchedPages = new SortedSet<int>();
        bool usedF1 = false, usedF2 = false, usedF3 = false, usedF4 = false;

        for (int p = 1; p <= doc.PageCount; p++)
        {
            ct.ThrowIfCancellationRequested();
            if (targetSet is not null && !targetSet.Contains(p))
                continue;

            PdfReaderPage page = doc.GetPage(p);
            string existingText = page.ExtractText();
            if (opts.SkipPagesWithExistingText && !string.IsNullOrWhiteSpace(existingText))
                continue;

            PdfOcrPageInput pageInput = BuildPageInput(page, existingText, opts.LanguageHint);
            PdfOcrPageResult ocrResult = await ocrEngine.RecognizePageAsync(pageInput, ct).ConfigureAwait(false);
            string? contentOps = BuildInvisibleOcrStream(
                page, ocrResult.Words, opts.MinimumConfidence, fontRegistry, activeFontFamily);

            if (string.IsNullOrEmpty(contentOps))
                continue;

            pageOverlays[p] = contentOps;
            touchedPages.Add(p);
            if (!usedF1 && contentOps.Contains("/F1 ", StringComparison.Ordinal)) usedF1 = true;
            if (!usedF2 && contentOps.Contains("/F2 ", StringComparison.Ordinal)) usedF2 = true;
            if (!usedF3 && contentOps.Contains("/F3 ", StringComparison.Ordinal)) usedF3 = true;
            if (!usedF4 && contentOps.Contains("/F4 ", StringComparison.Ordinal)) usedF4 = true;
        }

        if (pageOverlays.Count == 0)
            return [.. pdfBytes];

        bool canUseIncremental = opts.UseIncrementalUpdate &&
                                 !doc.IsEncrypted &&
                                 doc.HasValidXref &&
                                 doc.LastXrefOffset > 0 &&
                                 PdfOverlaySupport.AllPagesHaveObjectNumbers(doc, touchedPages);

        if (canUseIncremental)
        {
            var updates = new SortedDictionary<int, byte[]>();
            int nextId = Math.Max(1, Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0));
            string? fontResDict = PdfOverlaySupport.EmitOverlayFontResources(
                fontRegistry, usedF1, usedF2, usedF3, usedF4, updates, ref nextId);
            EmitOcrOverlayUpdates(doc, pageOverlays, fontResDict, updates, ref nextId);
            return PdfOverlaySupport.AppendIncrementalSection(doc, updates, nextId);
        }

        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(doc, out int rewriteNextId);
        string? rewriteFontRes = PdfOverlaySupport.EmitOverlayFontResources(
            fontRegistry, usedF1, usedF2, usedF3, usedF4, objects, ref rewriteNextId);
        EmitOcrOverlayUpdates(doc, pageOverlays, rewriteFontRes, objects, ref rewriteNextId);
        return PdfOverlaySupport.FinalizeFullRewrite(doc, objects, ref rewriteNextId, preserveClassicXref: false);
    }

    public static async Task<PdfOcrTextExtractionResult> ExtractTextWithOcrAsync(
        byte[] pdfBytes,
        IPdfOcrEngine ocrEngine,
        PdfOcrSearchableOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(ocrEngine);
        PdfOcrSearchableOptions opts = options ?? new PdfOcrSearchableOptions();
        ValidateOptions(opts);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        HashSet<int>? targetSet = opts.PageNumbers is { Count: > 0 }
            ? new HashSet<int>(opts.PageNumbers)
            : null;

        var pageResults = new List<PdfOcrPageText>(doc.PageCount);
        var fullSb = new StringBuilder();

        for (int p = 1; p <= doc.PageCount; p++)
        {
            ct.ThrowIfCancellationRequested();
            if (targetSet is not null && !targetSet.Contains(p))
                continue;

            PdfReaderPage page = doc.GetPage(p);
            string existing = page.ExtractText();
            if (opts.SkipPagesWithExistingText && !string.IsNullOrWhiteSpace(existing))
            {
                pageResults.Add(new PdfOcrPageText(p, existing, UsedOcr: false));
                if (fullSb.Length > 0) fullSb.AppendLine();
                fullSb.Append(existing);
                continue;
            }

            PdfOcrPageInput input = BuildPageInput(page, existing, opts.LanguageHint);
            PdfOcrPageResult recognized = await ocrEngine.RecognizePageAsync(input, ct).ConfigureAwait(false);
            string ocrText = string.Join(" ", recognized.Words
                .Where(w => !string.IsNullOrWhiteSpace(w.Text) && double.IsFinite(w.Confidence) && w.Confidence >= opts.MinimumConfidence)
                .Select(w => w.Text.Trim()));

            pageResults.Add(new PdfOcrPageText(p, ocrText, UsedOcr: true));
            if (!string.IsNullOrEmpty(ocrText))
            {
                if (fullSb.Length > 0) fullSb.AppendLine();
                fullSb.Append(ocrText);
            }
        }

        return new PdfOcrTextExtractionResult(fullSb.ToString(), pageResults);
    }

    private static void ValidateOptions(PdfOcrSearchableOptions opts)
    {
        if (!double.IsFinite(opts.MinimumConfidence) || opts.MinimumConfidence is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(nameof(opts), opts.MinimumConfidence, "MinimumConfidence must be a finite number between 0.0 and 1.0.");
    }

    private static PdfOcrPageInput BuildPageInput(PdfReaderPage page, string existingText, string? languageHint)
    {
        IReadOnlyList<PdfExtractedImage> rawImages = page.GetImages();
        var ocrImages = new List<PdfOcrImageInput>(rawImages.Count);
        foreach (PdfExtractedImage img in rawImages)
        {
            if (img.TryGetPngBytes(out byte[] pngBytes))
            {
                ocrImages.Add(new PdfOcrImageInput(
                    pngBytes, "image/png", img.WidthPx, img.HeightPx, img.BoundingBox));
            }
            else
            {
                string hint = string.Equals(img.Filter, "DCTDecode", StringComparison.OrdinalIgnoreCase)
                    ? "image/jpeg"
                    : (img.Filter ?? "application/octet-stream");
                ocrImages.Add(new PdfOcrImageInput(
                    img.RawBytes, hint, img.WidthPx, img.HeightPx, img.BoundingBox));
            }
        }

        string effectiveLang = string.IsNullOrWhiteSpace(languageHint) ? "eng" : languageHint.Trim();
        return new PdfOcrPageInput(
            page.PageNumber,
            Math.Max(1.0, page.WidthPt),
            Math.Max(1.0, page.HeightPt),
            existingText,
            ocrImages,
            effectiveLang,
            page.RotationDegrees);
    }

    private static string? BuildInvisibleOcrStream(
        PdfReaderPage page,
        IReadOnlyList<PdfOcrWord> words,
        double minConfidence,
        PdfFontFamilyRegistry fontRegistry,
        string? customFontFamily)
    {
        if (words.Count == 0)
            return null;

        double pageW = double.IsFinite(page.WidthPt) && page.WidthPt > 1.0 ? page.WidthPt : 1.0;
        double pageH = double.IsFinite(page.HeightPt) && page.HeightPt > 1.0 ? page.HeightPt : 1.0;
        var sb = new StringBuilder(words.Count * 96);
        int emittedCount = 0;

        sb.Append("q BT 3 Tr\n");

        foreach (PdfOcrWord word in words)
        {
            if (string.IsNullOrWhiteSpace(word.Text) ||
                !double.IsFinite(word.Confidence) ||
                word.Confidence < minConfidence ||
                !double.IsFinite(word.NormalizedX) ||
                !double.IsFinite(word.NormalizedY) ||
                !double.IsFinite(word.NormalizedWidth) ||
                !double.IsFinite(word.NormalizedHeight))
            {
                continue;
            }

            string token = word.Text.Trim();
            double nx = Math.Clamp(word.NormalizedX, 0.0, 1.0);
            double ny = Math.Clamp(word.NormalizedY, 0.0, 1.0);
            double nw = Math.Clamp(word.NormalizedWidth, 0.002, 1.0);
            double nh = Math.Clamp(word.NormalizedHeight, 0.002, 1.0);

            double xPt = nx * pageW;
            double boxHeightPt = Math.Max(4.0, nh * pageH);
            double fontSizePt = Math.Max(4.0, boxHeightPt * 0.85);
            double yBaselinePt = Math.Max(0.5, pageH - (ny + nh) * pageH + boxHeightPt * 0.15);

            double targetWidthPt = Math.Max(2.0, nw * pageW);
            double naturalWidthPt = fontRegistry.MeasureStyledTextWidthPt(
                token, fontSizePt, customFontFamily, bold: false, italic: false, monospace: false);
            double tzPercent = naturalWidthPt > 0.1
                ? Math.Clamp((targetWidthPt / naturalWidthPt) * 100.0, 25.0, 400.0)
                : 100.0;

            sb.Append(CultureInfo.InvariantCulture,
                $"1 0 0 1 {PdfWriterEngine.FormatNum(xPt)} {PdfWriterEngine.FormatNum(yBaselinePt)} Tm {PdfWriterEngine.FormatNum(tzPercent)} Tz\n");
            fontRegistry.AppendStyledTextOperators(
                sb, token, fontSizePt, customFontFamily, bold: false, italic: false, monospace: false);
            emittedCount++;
        }

        if (emittedCount == 0)
            return null;

        sb.Append("100 Tz 0 Tr ET Q\n");
        return sb.ToString();
    }

    private static void EmitOcrOverlayUpdates(
        PdfReaderDocument doc,
        SortedDictionary<int, string> renderedPages,
        string? fontResDict,
        SortedDictionary<int, byte[]> targetObjects,
        ref int nextId)
    {
        int? qPushStreamId = null;
        foreach (KeyValuePair<int, string> kvp in renderedPages)
        {
            PdfReaderPage page = doc.GetPage(kvp.Key);
            int formObjId = PdfOverlaySupport.EmitPageOverlayFormXObject(
                page, kvp.Value, fontResDict, extGStates: null, targetObjects, ref nextId);

            var pageEntries = new Dictionary<string, PdfObject>(page.PageDict.Entries, StringComparer.Ordinal);
            var resEntries = new Dictionary<string, PdfObject>(page.EffectiveResources.Entries, StringComparer.Ordinal);
            var xObjEntries = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
            if (resEntries.TryGetValue("XObject", out PdfObject? rawXo) && doc.ResolveDict(rawXo) is { } existingXo)
            {
                foreach (KeyValuePair<string, PdfObject> entry in existingXo.Entries)
                    xObjEntries[entry.Key] = entry.Value;
            }

            string overlayName = PdfOverlaySupport.PickUniqueKey(xObjEntries, "MorionOcr");
            xObjEntries[overlayName] = new PdfIndirectRef(formObjId);
            resEntries["XObject"] = new PdfDict(xObjEntries);
            pageEntries["Resources"] = new PdfDict(resEntries);

            var existingContentRefs = new List<PdfObject>();
            if (pageEntries.TryGetValue("Contents", out PdfObject? origContents) && origContents is not PdfNull)
            {
                if (origContents is PdfArray inlineArr) existingContentRefs.AddRange(inlineArr.Items);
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
                    byte[] qPush = PdfWriterEngine.CompressZlib("q\n"u8.ToArray());
                    qPushStreamId = nextId++;
                    targetObjects[qPushStreamId.Value] = PdfWriterEngine.BuildStreamObject(
                        string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {qPush.Length} >>"), qPush);
                }

                string invokeOps = string.Create(CultureInfo.InvariantCulture, $"Q\nq /{overlayName} Do Q\n");
                byte[] invokeComp = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(invokeOps));
                int invokeId = nextId++;
                targetObjects[invokeId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {invokeComp.Length} >>"), invokeComp);

                var combined = new List<PdfObject>(existingContentRefs.Count + 2) { new PdfIndirectRef(qPushStreamId.Value) };
                combined.AddRange(existingContentRefs);
                combined.Add(new PdfIndirectRef(invokeId));
                pageEntries["Contents"] = new PdfArray(combined);
            }
            else
            {
                string invokeOps = string.Create(CultureInfo.InvariantCulture, $"q /{overlayName} Do Q\n");
                byte[] invokeComp = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(invokeOps));
                int invokeId = nextId++;
                targetObjects[invokeId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {invokeComp.Length} >>"), invokeComp);
                pageEntries["Contents"] = new PdfIndirectRef(invokeId);
            }

            targetObjects[page.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
        }
    }
}
