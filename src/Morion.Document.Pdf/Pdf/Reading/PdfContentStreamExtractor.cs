using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed PDF content stream interpreter extracting reading-order text, positioned words with
/// bounding boxes, and embedded Image XObjects (including nested Form XObjects).
/// </summary>
internal static class PdfContentStreamExtractor
{
    private const int MaxFormXObjectDepth = 8;
    private static readonly Dictionary<string, PdfFontDecoder> EmptyFonts = new(StringComparer.Ordinal);

    private readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
    {
        public static Matrix2D Identity => new(1, 0, 0, 1, 0, 0);

        public static Matrix2D Multiply(Matrix2D m1, Matrix2D m2) => new(
            m1.A * m2.A + m1.B * m2.C,
            m1.A * m2.B + m1.B * m2.D,
            m1.C * m2.A + m1.D * m2.C,
            m1.C * m2.B + m1.D * m2.D,
            m1.E * m2.A + m1.F * m2.C + m2.E,
            m1.E * m2.B + m1.F * m2.D + m2.F);

        public (double X, double Y) TransformPoint(double x, double y) =>
            (A * x + C * y + E, B * x + D * y + F);
    }

    private struct GraphicsState
    {
        public Matrix2D Ctm;
        public string FontKey;
        public double FontSize;
        public double CharSpacing;
        public double WordSpacing;
        public double HorizontalScale;
        public double Leading;
        public double TextRise;

        public static GraphicsState CreateDefault() => new()
        {
            Ctm = Matrix2D.Identity,
            FontKey = string.Empty,
            FontSize = 12.0,
            CharSpacing = 0.0,
            WordSpacing = 0.0,
            HorizontalScale = 1.0,
            Leading = 0.0,
            TextRise = 0.0
        };
    }

    private readonly record struct TextFragment(string Text, double Left, double Bottom, double Right, double Top, double FontSize, int Epoch);

    private readonly record struct CoverOcclusion(PdfRect Rect, int MaxOccludedEpoch);

    public static (string FullText, List<PdfExtractedWord> Words, List<PdfExtractedImage> Images) ExtractPageContent(
        PdfReaderDocument doc,
        int pageNumber,
        PdfDict pageDict,
        PdfDict resources)
    {
        byte[] contentBytes = ReadPageContentBytes(doc, pageDict);
        var fragments = new List<TextFragment>(Math.Max(16, contentBytes.Length / 48));
        var covers = new List<CoverOcclusion>();
        var images = new List<PdfExtractedImage>();
        int epoch = 0;

        if (contentBytes.Length > 0)
        {
            InterpretStream(doc, pageNumber, contentBytes, resources, Matrix2D.Identity, fragments, covers, images, ref epoch, 0);
        }

        List<PdfExtractedWord> words = BuildWords(fragments, covers);
        string fullText = BuildReadingOrderText(words);
        return (fullText, words, images);
    }

    internal static (string FullText, List<PdfExtractedWord> Words) ExtractStandaloneStream(byte[] streamBytes)
    {
        var fragments = new List<TextFragment>();
        var covers = new List<CoverOcclusion>();
        var images = new List<PdfExtractedImage>();
        int epoch = 0;
        InterpretStream(null, 1, streamBytes, PdfDict.Empty, Matrix2D.Identity, fragments, covers, images, ref epoch, 0);
        List<PdfExtractedWord> words = BuildWords(fragments, covers);
        return (BuildReadingOrderText(words), words);
    }

    private static byte[] ReadPageContentBytes(PdfReaderDocument doc, PdfDict pageDict)
    {
        if (!pageDict.TryGet("Contents", out PdfObject? rawContents))
            return [];

        PdfObject? resolved = doc.Resolve(rawContents);
        if (resolved is PdfStream singleStream)
            return doc.GetStreamBytes(singleStream);

        if (resolved is PdfArray arr)
        {
            var chunks = new List<byte[]>(arr.Count);
            int total = 0;
            foreach (PdfObject item in arr.Items)
            {
                if (doc.Resolve(item) is PdfStream partStream)
                {
                    byte[] decoded = doc.GetStreamBytes(partStream);
                    if (decoded.Length > 0) { chunks.Add(decoded); total += decoded.Length + 1; }
                }
            }

            if (total == 0) return [];
            byte[] merged = new byte[total];
            int offset = 0;
            foreach (byte[] c in chunks)
            {
                Buffer.BlockCopy(c, 0, merged, offset, c.Length);
                offset += c.Length;
                merged[offset++] = (byte)'\n';
            }
            return merged;
        }

        return [];
    }

    private static void InterpretStream(
        PdfReaderDocument? doc,
        int pageNumber,
        byte[] streamBytes,
        PdfDict resources,
        Matrix2D initialCtm,
        List<TextFragment> fragments,
        List<CoverOcclusion> covers,
        List<PdfExtractedImage> images,
        ref int currentEpoch,
        int depth)
    {
        if (depth > MaxFormXObjectDepth || streamBytes.Length == 0) return;

        Dictionary<string, PdfFontDecoder> fonts = LoadFonts(doc, resources);
        PdfDict xObjects = doc?.ResolveDict(resources.TryGet("XObject", out PdfObject? xo) ? xo : null) ?? PdfDict.Empty;

        var stateStack = new Stack<GraphicsState>();
        GraphicsState state = GraphicsState.CreateDefault();
        state.Ctm = initialCtm;

        Matrix2D tm = Matrix2D.Identity;
        Matrix2D tlm = Matrix2D.Identity;
        bool inPatchCover = false;
        PdfRect? pendingCoverRect = null;
        var operands = new List<PdfObject>(16);
        var tok = new PdfTokenizer(streamBytes, 0);

        while (tok.ReadNextContentToken(out PdfObject? operand, out string? op))
        {
            if (operand is not null)
            {
                operands.Add(operand);
                continue;
            }

            if (op is null) continue;
            switch (op)
            {
                case "q":
                    stateStack.Push(state);
                    break;
                case "Q":
                    if (stateStack.Count > 0) state = stateStack.Pop();
                    break;
                case "cm":
                    if (operands.Count >= 6)
                    {
                        var m = new Matrix2D(Num(operands, 0), Num(operands, 1), Num(operands, 2), Num(operands, 3), Num(operands, 4), Num(operands, 5));
                        state.Ctm = Matrix2D.Multiply(m, state.Ctm);
                    }
                    break;
                case "BMC":
                case "BDC":
                    if (operands.Count >= 1 && operands[0] is PdfName mcTag &&
                        string.Equals(mcTag.Name, "MorionPatchCover", StringComparison.Ordinal))
                    {
                        inPatchCover = true;
                        pendingCoverRect = null;
                    }
                    break;
                case "EMC":
                    inPatchCover = false;
                    pendingCoverRect = null;
                    break;
                case "re":
                    if (inPatchCover && operands.Count >= 4)
                    {
                        double rx = Num(operands, 0), ry = Num(operands, 1), rw = Num(operands, 2), rh = Num(operands, 3);
                        (double c0x, double c0y) = state.Ctm.TransformPoint(rx, ry);
                        (double c1x, double c1y) = state.Ctm.TransformPoint(rx + rw, ry);
                        (double c2x, double c2y) = state.Ctm.TransformPoint(rx, ry + rh);
                        (double c3x, double c3y) = state.Ctm.TransformPoint(rx + rw, ry + rh);
                        pendingCoverRect = new PdfRect(
                            Math.Min(Math.Min(c0x, c1x), Math.Min(c2x, c3x)),
                            Math.Min(Math.Min(c0y, c1y), Math.Min(c2y, c3y)),
                            Math.Max(Math.Max(c0x, c1x), Math.Max(c2x, c3x)),
                            Math.Max(Math.Max(c0y, c1y), Math.Max(c2y, c3y)));
                    }
                    break;
                case "f":
                case "F":
                case "f*":
                case "B":
                case "B*":
                case "b":
                case "b*":
                    if (inPatchCover && pendingCoverRect is { } coverRect)
                    {
                        covers.Add(new CoverOcclusion(coverRect, currentEpoch));
                        currentEpoch++;
                        pendingCoverRect = null;
                    }
                    break;
                case "n":
                case "S":
                case "s":
                    pendingCoverRect = null;
                    break;
                case "BT":
                    tm = Matrix2D.Identity;
                    tlm = Matrix2D.Identity;
                    break;
                case "ET":
                    break;
                case "Tf":
                    if (operands.Count >= 2 && operands[0] is PdfName fn)
                    {
                        state.FontKey = fn.Name;
                        state.FontSize = Math.Abs(Num(operands, 1));
                        if (state.FontSize <= 0.01) state.FontSize = 12.0;
                    }
                    break;
                case "Tc":
                    if (operands.Count >= 1) state.CharSpacing = Num(operands, 0);
                    break;
                case "Tw":
                    if (operands.Count >= 1) state.WordSpacing = Num(operands, 0);
                    break;
                case "Tz":
                    if (operands.Count >= 1) state.HorizontalScale = Math.Max(0.01, Num(operands, 0) / 100.0);
                    break;
                case "TL":
                    if (operands.Count >= 1) state.Leading = Num(operands, 0);
                    break;
                case "Ts":
                    if (operands.Count >= 1) state.TextRise = Num(operands, 0);
                    break;
                case "Tm":
                    if (operands.Count >= 6)
                    {
                        tm = new Matrix2D(Num(operands, 0), Num(operands, 1), Num(operands, 2), Num(operands, 3), Num(operands, 4), Num(operands, 5));
                        tlm = tm;
                    }
                    break;
                case "Td":
                    if (operands.Count >= 2)
                    {
                        tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, Num(operands, 0), Num(operands, 1)), tlm);
                        tm = tlm;
                    }
                    break;
                case "TD":
                    if (operands.Count >= 2)
                    {
                        double ty = Num(operands, 1);
                        state.Leading = -ty;
                        tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, Num(operands, 0), ty), tlm);
                        tm = tlm;
                    }
                    break;
                case "T*":
                    tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                    tm = tlm;
                    break;
                case "Tj":
                    if (operands.Count >= 1 && operands[^1] is PdfString sTj)
                        EmitTextRun(sTj.RawBytes, fonts, state, ref tm, fragments, currentEpoch);
                    break;
                case "'":
                    tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                    tm = tlm;
                    if (operands.Count >= 1 && operands[^1] is PdfString sQuote)
                        EmitTextRun(sQuote.RawBytes, fonts, state, ref tm, fragments, currentEpoch);
                    break;
                case "\"":
                    if (operands.Count >= 3 && operands[^1] is PdfString sDQuote)
                    {
                        state.WordSpacing = Num(operands, 0);
                        state.CharSpacing = Num(operands, 1);
                        tlm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, 0, -state.Leading), tlm);
                        tm = tlm;
                        EmitTextRun(sDQuote.RawBytes, fonts, state, ref tm, fragments, currentEpoch);
                    }
                    break;
                case "TJ":
                    if (operands.Count >= 1 && operands[^1] is PdfArray arrTj)
                        EmitTjArray(arrTj, fonts, state, ref tm, fragments, currentEpoch);
                    break;
                case "Do":
                    if (doc is not null && operands.Count >= 1 && operands[^1] is PdfName xName)
                        HandleDoOperator(doc, pageNumber, xName.Name, xObjects, resources, state.Ctm, fragments, covers, images, ref currentEpoch, depth);
                    break;
            }

            operands.Clear();
        }
    }

    private static void EmitTjArray(
        PdfArray arr,
        Dictionary<string, PdfFontDecoder> fonts,
        GraphicsState state,
        ref Matrix2D tm,
        List<TextFragment> fragments,
        int currentEpoch)
    {
        foreach (PdfObject item in arr.Items)
        {
            if (item is PdfString str)
            {
                EmitTextRun(str.RawBytes, fonts, state, ref tm, fragments, currentEpoch);
            }
            else if (item is PdfNumber adj)
            {
                double dx = -(adj.Value / 1000.0) * state.FontSize * state.HorizontalScale;
                tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, dx, 0), tm);
            }
        }
    }

    private static void EmitTextRun(
        byte[] rawBytes,
        Dictionary<string, PdfFontDecoder> fonts,
        GraphicsState state,
        ref Matrix2D tm,
        List<TextFragment> fragments,
        int currentEpoch)
    {
        PdfFontDecoder font = fonts.TryGetValue(state.FontKey, out PdfFontDecoder? f) ? f : PdfFontDecoder.Default;
        (string decoded, double widthEm) = font.DecodeString(rawBytes);

        int glyphCount = font.IsTwoByte ? Math.Max(1, rawBytes.Length / 2) : rawBytes.Length;
        double advancePt = ((widthEm / 1000.0) * state.FontSize + state.CharSpacing * glyphCount) * state.HorizontalScale;
        if (!string.IsNullOrEmpty(decoded))
        {
            int spaces = 0;
            foreach (char c in decoded) if (c == ' ') spaces++;
            advancePt += spaces * state.WordSpacing * state.HorizontalScale;
        }

        if (!string.IsNullOrEmpty(decoded))
        {
            Matrix2D trm = Matrix2D.Multiply(tm, state.Ctm);
            double scaleY = Math.Sqrt(trm.C * trm.C + trm.D * trm.D);
            double effFontSize = Math.Max(1.0, state.FontSize * (scaleY > 0.001 ? scaleY : 1.0));

            (double x0, double y0) = trm.TransformPoint(0, state.TextRise);
            (double x1, double y1) = trm.TransformPoint(Math.Max(0.5, advancePt), state.TextRise + state.FontSize * 0.85);
            double left = Math.Min(x0, x1);
            double right = Math.Max(x0, x1);
            double bottom = Math.Min(y0, y1);
            double top = Math.Max(y0, y1);
            if (top - bottom < effFontSize * 0.4) top = bottom + effFontSize * 0.85;

            fragments.Add(new TextFragment(decoded, left, bottom, right, top, effFontSize, currentEpoch));
        }

        tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, advancePt, 0), tm);
    }

    private static void HandleDoOperator(
        PdfReaderDocument doc,
        int pageNumber,
        string xObjName,
        PdfDict xObjects,
        PdfDict parentResources,
        Matrix2D ctm,
        List<TextFragment> fragments,
        List<CoverOcclusion> covers,
        List<PdfExtractedImage> images,
        ref int currentEpoch,
        int depth)
    {
        if (!xObjects.TryGet(xObjName, out PdfObject? rawObj)) return;
        if (doc.Resolve(rawObj) is not PdfStream xStream) return;

        string? subtype = xStream.Dict.GetName("Subtype");
        if (string.Equals(subtype, "Form", StringComparison.Ordinal))
        {
            Matrix2D formMat = Matrix2D.Identity;
            if (xStream.Dict.GetArray("Matrix") is { Count: >= 6 } ma)
            {
                formMat = new Matrix2D(
                    Num(ma.Items, 0), Num(ma.Items, 1), Num(ma.Items, 2),
                    Num(ma.Items, 3), Num(ma.Items, 4), Num(ma.Items, 5));
            }
            // ISO 32000-1 §8.10.2: Form XObjects inherit parent page/stream /Resources when omitted or partial.
            PdfDict? ownRes = xStream.Dict.TryGet("Resources", out PdfObject? fr) ? doc.ResolveDict(fr) : null;
            PdfDict formRes = MergeFormResources(doc, parentResources, ownRes);
            byte[] formBytes = doc.GetStreamBytes(xStream);
            InterpretStream(doc, pageNumber, formBytes, formRes, Matrix2D.Multiply(formMat, ctm), fragments, covers, images, ref currentEpoch, depth + 1);
            return;
        }

        if (string.Equals(subtype, "Image", StringComparison.Ordinal))
        {
            int w = xStream.Dict.GetInt("Width") ?? 0;
            int h = xStream.Dict.GetInt("Height") ?? 0;
            if (w <= 0 || h <= 0) return;

            (double x0, double y0) = ctm.TransformPoint(0, 0);
            (double x1, double y1) = ctm.TransformPoint(1, 0);
            (double x2, double y2) = ctm.TransformPoint(0, 1);
            (double x3, double y3) = ctm.TransformPoint(1, 1);
            double minX = Math.Min(Math.Min(x0, x1), Math.Min(x2, x3));
            double maxX = Math.Max(Math.Max(x0, x1), Math.Max(x2, x3));
            double minY = Math.Min(Math.Min(y0, y1), Math.Min(y2, y3));
            double maxY = Math.Max(Math.Max(y0, y1), Math.Max(y2, y3));
            var bbox = new PdfRect(minX, minY, maxX, maxY).Normalized();

            string colorSpace = ResolveColorSpaceName(doc, xStream.Dict);
            int bpc = xStream.Dict.GetInt("BitsPerComponent") ?? 8;
            string? filter = ResolvePrimaryFilterName(doc, xStream.Dict);
            byte[] imgBytes = doc.GetStreamBytes(xStream);

            byte[]? smaskBytes = null;
            int? smaskW = null, smaskH = null;
            if (xStream.Dict.TryGet("SMask", out PdfObject? rawSmask) && doc.Resolve(rawSmask) is PdfStream smaskStream)
            {
                smaskW = smaskStream.Dict.GetInt("Width");
                smaskH = smaskStream.Dict.GetInt("Height");
                smaskBytes = doc.GetStreamBytes(smaskStream);
            }

            images.Add(new PdfExtractedImage(
                pageNumber, w, h, bbox, colorSpace, bpc, filter, imgBytes, smaskBytes, smaskW, smaskH));
        }
    }

    private static PdfDict MergeFormResources(PdfReaderDocument doc, PdfDict parentResources, PdfDict? ownResources)
    {
        if (ownResources is null || ownResources.Entries.Count == 0)
            return parentResources;
        if (parentResources.Entries.Count == 0)
            return ownResources;

        var merged = new Dictionary<string, PdfObject>(parentResources.Entries, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in ownResources.Entries)
        {
            if ((kvp.Key is "Font" or "XObject" or "ExtGState") &&
                merged.TryGetValue(kvp.Key, out PdfObject? parentVal) &&
                doc.ResolveDict(parentVal) is { } parentSub &&
                doc.ResolveDict(kvp.Value) is { } ownSub)
            {
                var subMerged = new Dictionary<string, PdfObject>(parentSub.Entries, StringComparer.Ordinal);
                foreach (KeyValuePair<string, PdfObject> subEntry in ownSub.Entries)
                    subMerged[subEntry.Key] = subEntry.Value;
                merged[kvp.Key] = new PdfDict(subMerged);
            }
            else
            {
                merged[kvp.Key] = kvp.Value;
            }
        }
        return new PdfDict(merged);
    }

    private static string ResolveColorSpaceName(PdfReaderDocument doc, PdfDict imgDict)
    {
        if (!imgDict.TryGet("ColorSpace", out PdfObject? rawCs)) return "DeviceRGB";
        PdfObject? cs = doc.Resolve(rawCs);
        if (cs is PdfName n) return n.Name;
        if (cs is PdfArray arr && arr.Count > 0 && doc.Resolve(arr[0]) is PdfName kind)
        {
            if (kind.Name == "ICCBased" && arr.Count > 1 && doc.Resolve(arr[1]) is PdfStream icc)
            {
                return (icc.Dict.GetInt("N") ?? 3) switch { 1 => "DeviceGray", 4 => "DeviceCMYK", _ => "DeviceRGB" };
            }
            return kind.Name;
        }
        return "DeviceRGB";
    }

    private static string? ResolvePrimaryFilterName(PdfReaderDocument doc, PdfDict dict)
    {
        if (!dict.TryGet("Filter", out PdfObject? rawF)) return null;
        PdfObject? f = doc.Resolve(rawF);
        if (f is PdfName n) return n.Name;
        if (f is PdfArray arr && arr.Count > 0 && doc.Resolve(arr[^1]) is PdfName last) return last.Name;
        return null;
    }

    private static Dictionary<string, PdfFontDecoder> LoadFonts(PdfReaderDocument? doc, PdfDict resources) =>
        doc is not null ? doc.GetResourceFonts(resources) : EmptyFonts;

    private static List<PdfExtractedWord> BuildWords(List<TextFragment> fragments, List<CoverOcclusion> covers)
    {
        if (fragments.Count == 0) return [];

        // First coalesce adjacent fragments on the same baseline with tiny horizontal gap (never across cover epochs)
        var coalesced = new List<TextFragment>(fragments.Count);
        foreach (TextFragment frag in fragments)
        {
            if (coalesced.Count > 0)
            {
                TextFragment prev = coalesced[^1];
                double yTol = Math.Max(2.0, prev.FontSize * 0.35);
                double gap = frag.Left - prev.Right;
                double spaceThresh = Math.Max(1.5, prev.FontSize * 0.22);
                if (prev.Epoch == frag.Epoch &&
                    Math.Abs(prev.Bottom - frag.Bottom) <= yTol &&
                    gap >= -prev.FontSize * 0.25 &&
                    gap <= spaceThresh)
                {
                    coalesced[^1] = new TextFragment(
                        prev.Text + frag.Text,
                        Math.Min(prev.Left, frag.Left),
                        Math.Min(prev.Bottom, frag.Bottom),
                        Math.Max(prev.Right, frag.Right),
                        Math.Max(prev.Top, frag.Top),
                        Math.Max(prev.FontSize, frag.FontSize),
                        prev.Epoch);
                    continue;
                }
            }
            coalesced.Add(frag);
        }

        // Split each coalesced run on ASCII/Unicode whitespace with proportional horizontal interpolation
        var words = new List<PdfExtractedWord>(coalesced.Count * 2);
        foreach (TextFragment run in coalesced)
        {
            string text = run.Text;
            double totalWidth = Math.Max(0.5, run.Right - run.Left);
            int totalLen = Math.Max(1, text.Length);
            int i = 0;
            while (i < text.Length)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i >= text.Length) break;
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;

                string wordText = text[start..i];
                double wLeft = run.Left + totalWidth * ((double)start / totalLen);
                double wRight = run.Left + totalWidth * ((double)i / totalLen);
                if (wRight <= wLeft) wRight = wLeft + Math.Max(2.0, run.FontSize * 0.5);
                PdfRect wordBox = new PdfRect(wLeft, run.Bottom, wRight, run.Top).Normalized();
                if (IsOccludedByAnyCover(wordBox, run.Epoch, covers))
                    continue;

                words.Add(new PdfExtractedWord(wordText, wordBox, run.FontSize));
            }
        }

        return words;
    }

    private static bool IsOccludedByAnyCover(PdfRect wordBox, int wordEpoch, List<CoverOcclusion> covers)
    {
        for (int i = 0; i < covers.Count; i++)
        {
            CoverOcclusion cover = covers[i];
            if (wordEpoch > cover.MaxOccludedEpoch) continue;

            PdfRect c = cover.Rect;
            double interLeft = Math.Max(wordBox.Left, c.Left);
            double interBottom = Math.Max(wordBox.Bottom, c.Bottom);
            double interRight = Math.Min(wordBox.Right, c.Right);
            double interTop = Math.Min(wordBox.Top, c.Top);
            if (interRight <= interLeft || interTop <= interBottom) continue;

            double wordW = Math.Max(0.5, wordBox.Width);
            double wordH = Math.Max(0.5, wordBox.Height);
            if ((interRight - interLeft) / wordW >= 0.45 && (interTop - interBottom) / wordH >= 0.45)
                return true;

            double cx = (wordBox.Left + wordBox.Right) * 0.5;
            double cy = (wordBox.Bottom + wordBox.Top) * 0.5;
            if (cx >= c.Left && cx <= c.Right && cy >= c.Bottom && cy <= c.Top)
                return true;
        }

        return false;
    }

    private static string BuildReadingOrderText(List<PdfExtractedWord> words)
    {
        if (words.Count == 0) return string.Empty;

        var lines = new List<List<PdfExtractedWord>>();
        foreach (PdfExtractedWord w in words)
        {
            double tol = Math.Max(2.5, w.FontSizePt * 0.4);
            List<PdfExtractedWord>? targetLine = null;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if (Math.Abs(lines[i][0].BoundingBox.Bottom - w.BoundingBox.Bottom) <= tol)
                {
                    targetLine = lines[i];
                    break;
                }
            }
            if (targetLine is null) lines.Add([w]);
            else targetLine.Add(w);
        }

        var lineOrder = new (double Bottom, int Index)[lines.Count];
        for (int i = 0; i < lines.Count; i++)
            lineOrder[i] = (lines[i][0].BoundingBox.Bottom, i);

        Array.Sort(lineOrder, static (a, b) =>
        {
            int cmp = b.Bottom.CompareTo(a.Bottom);
            return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
        });

        var sb = new StringBuilder(words.Count * 8);
        for (int li = 0; li < lineOrder.Length; li++)
        {
            List<PdfExtractedWord> line = lines[lineOrder[li].Index];
            if (line.Count > 1)
                line.Sort(static (a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
            if (sb.Length > 0) sb.Append('\n');
            for (int i = 0; i < line.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(line[i].Text);
            }
        }
        return sb.ToString();
    }

    private static double Num(IReadOnlyList<PdfObject> list, int index) =>
        index >= 0 && index < list.Count && list[index] is PdfNumber n ? n.Value : 0.0;
}
