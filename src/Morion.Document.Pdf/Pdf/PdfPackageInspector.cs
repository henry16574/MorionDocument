using System;
using System.Collections.Generic;
using System.IO;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed structural inspector and metadata reader for PDF 1.0–2.0 binary documents,
/// backed by <see cref="PdfReaderDocument"/> (supporting classic xref, XRef streams, Object Streams,
/// incremental updates, stream filters, and ToUnicode CMaps).
/// </summary>
public static class PdfPackageInspector
{
    /// <summary>Performs the inspect operation.</summary>
    public static PdfInspectionReport Inspect(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Inspect(File.ReadAllBytes(path));
    }

    /// <summary>Performs the inspect operation.</summary>
    public static PdfInspectionReport Inspect(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Inspect(ms.ToArray());
    }

    /// <summary>Performs the inspect operation.</summary>
    public static PdfInspectionReport Inspect(byte[] bytes) => Inspect(bytes, null);

    /// <summary>Performs the inspect operation.</summary>
    public static PdfInspectionReport Inspect(byte[] bytes, PdfReadOptions? options)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var issues = new List<string>();
        if (bytes.Length < 16)
        {
            issues.Add("PDF payload is too short.");
            return new PdfInspectionReport(false, string.Empty, 0, 0, 0, 0, 0, null, null, null, null, null, false, false, issues, []);
        }

        PdfReaderDocument doc;
        try
        {
            doc = PdfReaderDocument.Open(bytes, options);
        }
        catch (PdfEncryptionException ex)
        {
            issues.Add($"Encrypted PDF could not be opened: {ex.Message}");
            return new PdfInspectionReport(false, string.Empty, 0, 0, 0, 0, 0, null, null, null, null, null, false, false, issues, []);
        }

        using (doc)
        {
            string version = doc.PdfVersion;
            if (string.IsNullOrEmpty(version)) issues.Add("Missing %PDF- header.");
            if (!doc.HasEofMarker) issues.Add("Missing %%EOF trailer marker.");
            if (!doc.HasValidXref) issues.Add("Missing or invalid cross-reference (xref) offset.");

            int objectCount = doc.ObjectCount;
            int pageCount = doc.PageCount;
            if (objectCount == 0) issues.Add("No indirect PDF objects found.");
            if (pageCount == 0) issues.Add("No PDF pages found.");

            int streamCount = 0;
            int fontCount = 0;
            int imageCount = 0;

            foreach (int objId in doc.KnownObjectNumbers)
            {
                PdfObject? obj = doc.ResolveObject(objId);
                if (obj is PdfStream stm)
                {
                    streamCount++;
                    if (string.Equals(stm.Dict.GetName("Subtype"), "Image", StringComparison.Ordinal))
                        imageCount++;
                }
                else if (obj is PdfDict dict)
                {
                    if (string.Equals(dict.GetName("Type"), "Font", StringComparison.Ordinal))
                        fontCount++;
                }
            }

            var snippets = new List<string>();
            foreach (PdfReaderPage page in doc.Pages)
            {
                if (snippets.Count >= 128) break;
                foreach (PdfExtractedWord word in page.GetWords())
                {
                    if (!string.IsNullOrWhiteSpace(word.Text))
                    {
                        snippets.Add(word.Text);
                        if (snippets.Count >= 128) break;
                    }
                }
            }

            bool isValid = issues.Count == 0 && !string.IsNullOrEmpty(version) &&
                           doc.HasValidXref && doc.HasEofMarker && pageCount > 0 && objectCount > 0;

            return new PdfInspectionReport(
                IsValid: isValid,
                PdfVersion: version,
                PageCount: pageCount,
                ObjectCount: objectCount,
                StreamCount: streamCount,
                FontCount: fontCount,
                ImageCount: imageCount,
                Title: doc.Metadata.Title,
                Author: doc.Metadata.Author,
                Subject: doc.Metadata.Subject,
                Creator: doc.Metadata.Creator,
                Producer: doc.Metadata.Producer,
                HasXrefTable: doc.HasValidXref,
                HasEofMarker: doc.HasEofMarker,
                Issues: issues,
                ExtractedTextSnippets: snippets);
        }
    }
}
