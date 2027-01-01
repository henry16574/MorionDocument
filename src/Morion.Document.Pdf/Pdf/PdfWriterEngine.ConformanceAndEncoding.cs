using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Media;

namespace Morion.Document.Pdf;

internal static partial class PdfWriterEngine
{
    /// <summary>
    /// Formats a PDF text string as ASCII escaped literal <c>(...)</c> when pure ASCII or
    /// UTF-16BE with BOM (<c>&lt;FEFF...&gt;</c>) when Unicode code points are present.
    /// </summary>
    internal static string FormatPdfLiteralString(string text)
    {
        if (string.IsNullOrEmpty(text)) return "()";
        bool asciiOnly = true;
        foreach (char c in text)
        {
            if (c < 0x20 || c > 0x7E)
            {
                asciiOnly = false;
                break;
            }
        }

        if (asciiOnly)
            return "(" + EscapePdfLiteral(text) + ")";

        byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(text);
        return "<FEFF" + Convert.ToHexString(utf16) + ">";
    }

    internal static void ValidateConformanceDocumentConstraints(PdfDocumentBuilder document)
    {
        if (document.PdfUaConformanceEnabled)
        {
            if (string.IsNullOrWhiteSpace(document.Metadata.TitleValue))
                throw new InvalidOperationException("PDF/UA conformance requires a non-empty document Title.");
            if (string.IsNullOrWhiteSpace(document.DocumentLanguageTag))
                throw new InvalidOperationException("PDF/UA conformance requires a non-empty BCP-47 DocumentLanguageTag (e.g. \"zh-TW\" or \"en-US\").");
            if (document.PdfUaConformanceLevelValue == PdfUaConformanceLevel.PdfUa2 &&
                document.PdfAConformanceLevel is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a)
            {
                throw new InvalidOperationException("PDF/UA-2 (ISO 14289-2, PDF 2.0) cannot be combined with PDF/A-1 (ISO 19005-1, PDF 1.4).");
            }
        }

        if (document.LinearizationEnabled && document.EncryptionOptions is not null)
            throw new InvalidOperationException("PDF Linearization (Fast Web View) cannot be combined with PDF encryption in the same pass; encrypt separately if required.");

        ValidatePdfAConformance(document);
    }

    private static void ValidatePdfAConformance(PdfDocumentBuilder document)
    {
        if (!document.PdfAConformanceEnabled) return;
        if (document.EncryptionOptions is not null)
            throw new InvalidOperationException("PDF/A archival conformance (ISO 19005) prohibits PDF encryption.");

        if (document.PdfAConformanceLevel is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a)
        {
            if (document.Attachments.Count > 0)
            {
                throw new InvalidOperationException(
                    "PDF/A-1 (ISO 19005-1) prohibits embedded file attachments. Use PDF/A-2 (PDF only) or PDF/A-3 / PDF/A-4f instead.");
            }
            return;
        }

        if (document.PdfAConformanceLevel is PdfAConformanceLevel.PdfA2b or PdfAConformanceLevel.PdfA2u or PdfAConformanceLevel.PdfA2a or PdfAConformanceLevel.PdfA4)
        {
            foreach (PdfFileAttachment att in document.Attachments)
            {
                bool isPdf = string.Equals(att.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase) ||
                             att.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
                if (!isPdf)
                {
                    throw new InvalidOperationException(
                        $"{document.PdfAConformanceLevel} restricts attachments to PDF documents ('{att.FileName}' has MIME '{att.MimeType}'). Use PdfA3* or PdfA4f/PdfA4e for arbitrary file attachments.");
                }
            }
        }
    }

    internal static int EmitImageXObjectsWithOptions(
        byte[] bytes,
        OoxmlImageInfo info,
        PdfImageCompressionOptions? options,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        bool flattenAlphaToWhite = false)
    {
        byte[] activeBytes = bytes;
        OoxmlImageInfo activeInfo = info;

        if (options is not null)
        {
            if (options.StripMetadata)
            {
                if (activeInfo.Format == OoxmlImageFormat.Png)
                    activeBytes = PureManagedImageCodec.StripPngAncillaryChunks(activeBytes);
                else if (activeInfo.Format == OoxmlImageFormat.Jpeg)
                    activeBytes = PureManagedImageCodec.StripJpegMetadata(activeBytes);
            }

            int maxDim = ResolveMaxPixelDimension(options);
            if (maxDim > 0 &&
                activeInfo.Format is OoxmlImageFormat.Png or OoxmlImageFormat.Bmp or OoxmlImageFormat.Gif or OoxmlImageFormat.WebP &&
                PureManagedImageCodec.TryDecodePngOrBmp(activeBytes, out DecodedRgbaImage? decoded) &&
                (decoded.Width > maxDim || decoded.Height > maxDim))
            {
                double scale = Math.Min((double)maxDim / decoded.Width, (double)maxDim / decoded.Height);
                int nw = Math.Max(1, (int)Math.Round(decoded.Width * scale));
                int nh = Math.Max(1, (int)Math.Round(decoded.Height * scale));
                DecodedRgbaImage resized = PureManagedImageCodec.ResizeBilinear(decoded, nw, nh);
                return EmitDecodedRgbaImageXObjects(resized, objects, ref nextId, flattenAlphaToWhite);
            }
        }

        if ((flattenAlphaToWhite && activeInfo.Format is OoxmlImageFormat.Png or OoxmlImageFormat.Bmp or OoxmlImageFormat.Gif or OoxmlImageFormat.WebP) ||
            activeInfo.Format is OoxmlImageFormat.Gif or OoxmlImageFormat.WebP)
        {
            if (PureManagedImageCodec.TryDecodePngOrBmp(activeBytes, out DecodedRgbaImage? rasterDecoded))
                return EmitDecodedRgbaImageXObjects(rasterDecoded, objects, ref nextId, flattenAlphaToWhite);
        }

        return EmitImageXObjects(activeBytes, activeInfo, objects, ref nextId);
    }

    private static int EmitDecodedRgbaImageXObjects(
        DecodedRgbaImage decoded,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        bool flattenAlphaToWhite = false)
    {
        long totalPixels = (long)decoded.Width * decoded.Height;
        if (decoded.Width <= 0 || decoded.Height <= 0 || totalPixels * 4L > decoded.RgbaPixels.Length)
            throw new InvalidDataException("Decoded RGBA image buffer is smaller than width * height * 4.");
        int pixelCount = (int)totalPixels;
        byte[] rgb = new byte[pixelCount * 3], rgba = decoded.RgbaPixels;
        for (int p = 0; p < pixelCount; p++)
        {
            int si = p * 4, di = p * 3;
            if (flattenAlphaToWhite && rgba[si + 3] < 255)
            {
                int a = rgba[si + 3];
                int inv = 255 - a;
                rgb[di] = (byte)((rgba[si] * a + 255 * inv + 127) / 255);
                rgb[di + 1] = (byte)((rgba[si + 1] * a + 255 * inv + 127) / 255);
                rgb[di + 2] = (byte)((rgba[si + 2] * a + 255 * inv + 127) / 255);
            }
            else
            {
                rgb[di] = rgba[si];
                rgb[di + 1] = rgba[si + 1];
                rgb[di + 2] = rgba[si + 2];
            }
        }

        byte[] rgbZlib = CompressZlib(rgb);
        string smaskRef = string.Empty;
        if (decoded.HasNonOpaqueAlpha && !flattenAlphaToWhite)
        {
            byte[] alpha = new byte[pixelCount];
            for (int p = 0; p < pixelCount; p++) alpha[p] = rgba[p * 4 + 3];
            byte[] alphaZlib = CompressZlib(alpha);
            int smaskId = nextId++;
            objects[smaskId] = BuildStreamObject(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /XObject /Subtype /Image /Width {decoded.Width} /Height {decoded.Height} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {alphaZlib.Length} >>"), alphaZlib);
            smaskRef = string.Create(CultureInfo.InvariantCulture, $" /SMask {smaskId} 0 R");
        }

        int imgId = nextId++;
        objects[imgId] = BuildStreamObject(string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /XObject /Subtype /Image /Width {decoded.Width} /Height {decoded.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode{smaskRef} /Length {rgbZlib.Length} >>"), rgbZlib);
        return imgId;
    }

    private static int ResolveMaxPixelDimension(PdfImageCompressionOptions options)
    {
        int cap = options.MaxImageDimensionPx > 0 ? options.MaxImageDimensionPx : int.MaxValue;
        if (options.TargetDpi is > 0 and < 300)
        {
            // Reference A4 max print box ~ 8.5in -> compute reasonable downsampled pixel ceiling from TargetDpi
            int dpiCap = Math.Max(64, (int)Math.Round(options.TargetDpi.Value * 8.5));
            cap = Math.Min(cap, dpiCap);
        }
        return cap == int.MaxValue ? 0 : cap;
    }
}
