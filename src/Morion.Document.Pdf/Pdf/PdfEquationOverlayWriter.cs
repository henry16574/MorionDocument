using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Equations;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed lossless PDF 1.4–2.0 overlay writer rendering 2D vector mathematical equations
/// via isolated Form XObjects while embedding machine-readable <c>% MORION_EQ_V1:</c> round-trip markers.
/// </summary>
internal static class PdfEquationOverlayWriter
{
    private const string MetadataPrefix = "% MORION_EQ_V1:";
    private sealed record PageOverlayPayload(string ContentOps, List<(string Name, double Opacity)> ExtGStates);

    public static byte[] Apply(
        byte[] pdfBytes,
        IReadOnlyList<PdfEquationAnnotation>? equations,
        PdfAnnotationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        if (pdfBytes.Length == 0)
            throw new ArgumentException("Source PDF byte array cannot be empty.", nameof(pdfBytes));

        if (equations is null || equations.Count == 0)
            return (byte[])pdfBytes.Clone();

        PdfAnnotationOptions opts = options ?? new PdfAnnotationOptions();
        if (opts.FallbackCjkFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(options), opts.FallbackCjkFontFaceIndex, "FallbackCjkFontFaceIndex cannot be negative.");
        if (opts.CustomFontFaceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(options), opts.CustomFontFaceIndex, "CustomFontFaceIndex cannot be negative.");

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, opts.ReadOptions);
        if (doc.PageCount == 0)
            throw new InvalidDataException("Source PDF contains zero pages.");

        var byPage = new SortedDictionary<int, List<PdfEquationAnnotation>>();
        var touchedPages = new SortedSet<int>();
        foreach (PdfEquationAnnotation eq in equations)
        {
            if (eq.PageNumber < 1 || eq.PageNumber > doc.PageCount)
                throw new ArgumentOutOfRangeException(nameof(equations), eq.PageNumber, $"Equation PageNumber {eq.PageNumber} outside [1, {doc.PageCount}].");
            if (!byPage.TryGetValue(eq.PageNumber, out List<PdfEquationAnnotation>? list))
            {
                list = [];
                byPage[eq.PageNumber] = list;
            }
            list.Add(eq);
            touchedPages.Add(eq.PageNumber);
        }

        PdfFontFamilyRegistry fontRegistry = PdfOverlaySupport.CreateFontRegistry(
            opts.AutoDiscoverSystemCjkFont, opts.FallbackCjkFontBytes, opts.FallbackCjkFontPath, opts.FallbackCjkFontFaceIndex,
            opts.CustomFontFamily, opts.CustomFontBytes, opts.CustomFontPath, opts.CustomFontFaceIndex, out bool hasDefaultCustomFont);
        string? customFamily = hasDefaultCustomFont ? PdfOverlaySupport.DefaultCustomFamilyKey : opts.CustomFontFamily;

        var renderedPages = new Dictionary<int, PageOverlayPayload>(touchedPages.Count);
        bool usedF1 = false, usedF2 = false, usedF3 = false, usedF4 = false;

        foreach (int pageNum in touchedPages)
        {
            PdfReaderPage page = doc.GetPage(pageNum);
            PageOverlayPayload payload = RenderPageEquations(page, byPage[pageNum], fontRegistry, customFamily);
            renderedPages[pageNum] = payload;
            if (payload.ContentOps.Contains("/F1 ", StringComparison.Ordinal)) usedF1 = true;
            if (payload.ContentOps.Contains("/F2 ", StringComparison.Ordinal)) usedF2 = true;
            if (payload.ContentOps.Contains("/F3 ", StringComparison.Ordinal)) usedF3 = true;
            if (payload.ContentOps.Contains("/F4 ", StringComparison.Ordinal)) usedF4 = true;
        }

        bool canUseIncremental = !doc.IsEncrypted && doc.HasValidXref && doc.LastXrefOffset > 0 &&
                                 PdfOverlaySupport.AllPagesHaveObjectNumbers(doc, touchedPages);

        if (canUseIncremental)
        {
            var updates = new SortedDictionary<int, byte[]>();
            int nextId = Math.Max(1, Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 0));
            string? fontRes = PdfOverlaySupport.EmitOverlayFontResources(fontRegistry, usedF1, usedF2, usedF3, usedF4, updates, ref nextId);
            EmitUpdates(doc, renderedPages, fontRes, updates, ref nextId);
            return PdfOverlaySupport.AppendIncrementalSection(doc, updates, nextId);
        }

        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(doc, out int rewriteNextId);
        string? rewriteFontRes = PdfOverlaySupport.EmitOverlayFontResources(fontRegistry, usedF1, usedF2, usedF3, usedF4, objects, ref rewriteNextId);
        EmitUpdates(doc, renderedPages, rewriteFontRes, objects, ref rewriteNextId);
        return PdfOverlaySupport.FinalizeFullRewrite(doc, objects, ref rewriteNextId, preserveClassicXref: false);
    }

    /// <summary>Extracts previously persisted <see cref="PdfEquationAnnotation"/> markers from a PDF byte array.</summary>
    public static List<PdfEquationAnnotation> ExtractMetadata(byte[] pdfBytes, PdfReadOptions? readOptions = null)
    {
        if (pdfBytes is null || pdfBytes.Length == 0) return [];
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        return ExtractMetadata(doc);
    }

    /// <summary>Extracts previously persisted <see cref="PdfEquationAnnotation"/> markers from an opened <see cref="PdfReaderDocument"/>.</summary>
    public static List<PdfEquationAnnotation> ExtractMetadata(PdfReaderDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var results = new List<PdfEquationAnnotation>();
        var seenStreams = new HashSet<int>();
        for (int p = 1; p <= doc.PageCount; p++)
        {
            PdfReaderPage page = doc.GetPage(p);
            page.PageDict.TryGet("Contents", out PdfObject? rawContents);
            ExtractFromContainer(doc, rawContents, page.EffectiveResources, seenStreams, results);
        }
        return results;
    }

    private static void ExtractFromContainer(
        PdfReaderDocument doc,
        PdfObject? contents,
        PdfDict? resources,
        HashSet<int> visitedObjIds,
        List<PdfEquationAnnotation> results)
    {
        if (contents is PdfIndirectRef iref && visitedObjIds.Add(iref.ObjectNumber))
        {
            PdfObject? resolved = doc.ResolveObject(iref.ObjectNumber);
            if (resolved is PdfStream stream)
            {
                ScanStreamForMetadata(doc.GetStreamBytes(stream), results);
            }
            else if (resolved is PdfArray arr)
            {
                foreach (PdfObject item in arr.Items) ExtractFromContainer(doc, item, null, visitedObjIds, results);
            }
        }
        else if (contents is PdfArray directArr)
        {
            foreach (PdfObject item in directArr.Items) ExtractFromContainer(doc, item, null, visitedObjIds, results);
        }

        if (resources is not null && resources.TryGet("XObject", out PdfObject? rawXo) && doc.ResolveDict(rawXo) is { } xoDict)
        {
            foreach (PdfObject xoRef in xoDict.Entries.Values)
            {
                if (xoRef is PdfIndirectRef xIref && visitedObjIds.Add(xIref.ObjectNumber) &&
                    doc.ResolveObject(xIref.ObjectNumber) is PdfStream xoStream &&
                    string.Equals(xoStream.Dict.GetName("Subtype"), "Form", StringComparison.Ordinal))
                {
                    ScanStreamForMetadata(doc.GetStreamBytes(xoStream), results);
                }
            }
        }
    }

    private static void ScanStreamForMetadata(byte[] decoded, List<PdfEquationAnnotation> results)
    {
        if (decoded.Length < 16 || decoded.AsSpan().IndexOf("% MORION_EQ_V1:"u8) < 0) return;
        string text = Encoding.UTF8.GetString(decoded);
        int idx = 0;
        while ((idx = text.IndexOf(MetadataPrefix, idx, StringComparison.Ordinal)) >= 0)
        {
            int start = idx + MetadataPrefix.Length;
            int end = text.IndexOfAny(['\r', '\n'], start);
            string b64 = (end >= 0 ? text[start..end] : text[start..]).Trim();
            idx = end >= 0 ? end : text.Length;

            try
            {
                string payload = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                string[] parts = payload.Split('|');
                if (parts.Length >= 10 &&
                    int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pageNum) &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double nx) &&
                    double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double ny) &&
                    double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double nw) &&
                    double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double nh) &&
                    double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double fontPt) &&
                    double.TryParse(parts[8], NumberStyles.Float, CultureInfo.InvariantCulture, out double opacity))
                {
                    string latex = Encoding.UTF8.GetString(Convert.FromBase64String(parts[9]));
                    string? eqNum = parts.Length >= 11 ? string.Join("|", parts, 10, parts.Length - 10) : null;
                    if (string.IsNullOrEmpty(eqNum)) eqNum = null;
                    string? bgHex = string.IsNullOrEmpty(parts[7]) ? null : parts[7];
                    bool drawBg = bgHex is not null;
                    results.Add(new PdfEquationAnnotation(
                        pageNum, nx, ny, nw, nh, latex, fontPt, parts[6], bgHex, drawBg, opacity, eqNum));
                }
            }
            catch (FormatException)
            {
                // Ignore corrupted base64 metadata line cleanly.
            }
        }
    }

    private static PageOverlayPayload RenderPageEquations(
        PdfReaderPage page,
        List<PdfEquationAnnotation> equations,
        PdfFontFamilyRegistry fontRegistry,
        string? customFontFamily)
    {
        double pageW = Math.Max(1.0, page.WidthPt);
        double pageH = Math.Max(1.0, page.HeightPt);
        var sb = new StringBuilder(512);
        var extGStates = new List<(string Name, double Opacity)>();
        var gsLookup = new Dictionary<int, string>();

        foreach (PdfEquationAnnotation eq in equations)
        {
            double boxX = eq.NormalizedLeft * pageW;
            double boxTop = eq.NormalizedTop * pageH;
            double boxW = Math.Max(16.0, eq.NormalizedWidth * pageW);
            double boxH = Math.Max(14.0, eq.NormalizedHeight * pageH);
            double boxY = pageH - boxTop - boxH;

            string colorHex = DocumentColor.NormalizeHex(eq.ColorHex, "111111");
            string? bgHex = !string.IsNullOrWhiteSpace(eq.BackgroundHex) ? DocumentColor.NormalizeHex(eq.BackgroundHex) : null;
            string sanitizedEqNum = string.IsNullOrEmpty(eq.EquationNumber)
                ? string.Empty
                : eq.EquationNumber.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
            string metaRaw = string.Create(CultureInfo.InvariantCulture,
                $"{eq.PageNumber}|{eq.NormalizedLeft:F5}|{eq.NormalizedTop:F5}|{eq.NormalizedWidth:F5}|{eq.NormalizedHeight:F5}|{eq.FontSizePt:F2}|#{colorHex}|{(eq.DrawBackground && bgHex is not null ? "#" + bgHex : string.Empty)}|{eq.Opacity:F3}|{Convert.ToBase64String(Encoding.UTF8.GetBytes(eq.Latex ?? string.Empty))}|{sanitizedEqNum}");
            sb.Append(MetadataPrefix).Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(metaRaw))).Append('\n');
            sb.Append("/MorionEq BMC\nq ");

            double clampedOp = Math.Clamp(eq.Opacity, 0.0, 1.0);
            if (clampedOp < 0.9995)
            {
                int key = (int)Math.Round(clampedOp * 1000.0);
                if (!gsLookup.TryGetValue(key, out string? gsName))
                {
                    gsName = string.Create(CultureInfo.InvariantCulture, $"GSEq{extGStates.Count + 1}");
                    extGStates.Add((gsName, clampedOp));
                    gsLookup[key] = gsName;
                }
                sb.Append('/').Append(gsName).Append(" gs ");
            }

            if (eq.DrawBackground && bgHex is not null)
            {
                sb.Append(PdfWriterEngine.FormatColorOp(bgHex, stroke: false)).Append(' ')
                  .Append(CultureInfo.InvariantCulture,
                      $"{PdfWriterEngine.FormatNum(boxX)} {PdfWriterEngine.FormatNum(boxY)} {PdfWriterEngine.FormatNum(boxW)} {PdfWriterEngine.FormatNum(boxH)} re f\n");
            }

            MathRowNode ast = MathLatexParser.Parse(eq.Latex);
            PdfMathVectorRenderer.AppendEquationInRect(
                sb, ast, boxX, boxY, boxW, boxH, eq.FontSizePt, colorHex,
                TextAlignment.Center, eq.EquationNumber, fontRegistry, customFontFamily);

            sb.Append("Q\nEMC\n");
        }

        return new PageOverlayPayload(sb.ToString(), extGStates);
    }

    private static void EmitUpdates(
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

            string overlayName = PdfOverlaySupport.PickUniqueKey(xObjEntries, "MorionEq");
            xObjEntries[overlayName] = new PdfIndirectRef(formObjId);
            resEntries["XObject"] = new PdfDict(xObjEntries);
            pageEntries["Resources"] = new PdfDict(resEntries);

            var existingContentRefs = new List<PdfObject>();
            if (pageEntries.TryGetValue("Contents", out PdfObject? origContents) && origContents is not PdfNull)
            {
                if (origContents is PdfArray inlineArr) existingContentRefs.AddRange(inlineArr.Items);
                else if (origContents is PdfIndirectRef contentRef)
                {
                    if (doc.ResolveObject(contentRef.ObjectNumber) is PdfArray indirectArr) existingContentRefs.AddRange(indirectArr.Items);
                    else existingContentRefs.Add(contentRef);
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
                byte[] invokeComp = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(string.Create(CultureInfo.InvariantCulture, $"q /{overlayName} Do Q\n")));
                int invokeId = nextId++;
                targetObjects[invokeId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {invokeComp.Length} >>"), invokeComp);
                pageEntries["Contents"] = new PdfIndirectRef(invokeId);
            }

            targetObjects[page.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pageEntries));
        }
    }
}
