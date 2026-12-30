using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Pdf.Layout;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed exporter that converts OOXML packages (<c>.docx</c>, <c>.pptx</c>, <c>.xlsx</c>)
/// directly to PDF 1.7 / 2.0 binary documents without external dependencies.
/// </summary>
public static partial class OoxmlPdfExporter
{
    private const string RelHeader = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/header";
    private const string RelFooter = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer";

    /// <summary>Converts an OOXML document file (<c>.docx</c>, <c>.pptx</c>, <c>.xlsx</c>) on disk to PDF bytes.</summary>
    public static byte[] ConvertToPdf(string path, OoxmlPdfExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return ConvertToPdf(fs, options);
    }

    /// <summary>Converts an OOXML package byte array to PDF bytes.</summary>
    public static byte[] ConvertToPdf(byte[] bytes, OoxmlPdfExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        return ConvertToPdf(ms, options);
    }

    /// <summary>Converts an OOXML package stream to PDF bytes.</summary>
    public static byte[] ConvertToPdf(Stream stream, OoxmlPdfExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= new OoxmlPdfExportOptions();

        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        var xmlDocs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        var binParts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long totalUncompressed = 0;
        using (var ms = new MemoryStream(rawBytes, writable: false))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
                if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;
                using Stream es = entry.Open();
                if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                    xmlDocs[norm] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(es, ref totalUncompressed, norm);
                else
                    binParts[norm] = OoxmlXmlSecurity.ReadBoundedBytes(es, ref totalUncompressed, norm);
            }
        }

        if (OoxmlFormatCatalog.HasMacroParts(xmlDocs.Keys.Concat(binParts.Keys), xmlDocs.GetValueOrDefault("[Content_Types].xml")))
            throw new NotSupportedException("Macro-enabled OOXML packages cannot be exported to PDF.");

        OoxmlDocumentKind kind = OoxmlPackageValidator.DetectDocumentKind(xmlDocs);
        if (kind == OoxmlDocumentKind.PresentationSlide)
        {
            if (!MorionDocumentFeatureSwitches.EnablePresentation)
                throw new NotSupportedException("Presentation PDF export is disabled in this build.");
            return ConvertToPdf(Presentation.SingleSlidePackageCodec.ConvertSldxToPptx(rawBytes), options);
        }

        var pdf = new PdfDocumentBuilder().WithPdfVersion(options.PdfVersion);
        pdf.WithMetadata(m =>
        {
            if (xmlDocs.TryGetValue("docProps/core.xml", out XDocument? core) && core.Root is not null)
                m.Title(Desc(core.Root, "title")?.Value).Author(Desc(core.Root, "creator")?.Value).Subject(Desc(core.Root, "subject")?.Value);
            if (!string.IsNullOrWhiteSpace(options.TitleOverride)) m.Title(options.TitleOverride);
            if (!string.IsNullOrWhiteSpace(options.AuthorOverride)) m.Author(options.AuthorOverride);
        });

        switch (kind)
        {
            case OoxmlDocumentKind.Word when MorionDocumentFeatureSwitches.EnableWord:
                ExportWord(pdf, xmlDocs, binParts, options);
                break;
            case OoxmlDocumentKind.Presentation when MorionDocumentFeatureSwitches.EnablePresentation:
                OoxmlPresentationPdfExporter.Export(pdf, xmlDocs, binParts, options);
                break;
            case OoxmlDocumentKind.Spreadsheet when MorionDocumentFeatureSwitches.EnableSpreadsheet:
                OoxmlSpreadsheetPdfHelper.ExportWorkbook(pdf, xmlDocs, binParts, options);
                break;
            case OoxmlDocumentKind.Word or OoxmlDocumentKind.Presentation or OoxmlDocumentKind.Spreadsheet:
                throw new NotSupportedException($"PDF export for '{kind}' is disabled in this build.");
            default: throw new InvalidDataException("Unsupported or corrupted OOXML package for PDF export.");
        }

        if (!string.IsNullOrWhiteSpace(options.WatermarkTextOverride)) pdf.WithWatermark(options.WatermarkTextOverride);
        return pdf.ToBytes();
    }

    /// <summary>Converts an OOXML file on disk and writes the resulting PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void SaveAsPdf(string inputPath, string outputPdfPath, OoxmlPdfExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        byte[] pdfBytes = ConvertToPdf(inputPath, options);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(outputPdfPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.GetFullPath(outputPdfPath), pdfBytes);
    }

    private static void ExportWord(PdfDocumentBuilder pdf, Dictionary<string, XDocument> xmlDocs, Dictionary<string, byte[]> binParts, OoxmlPdfExportOptions options)
    {
        XDocument doc = xmlDocs["word/document.xml"];
        XElement body = El(doc.Root, "body") ?? throw new InvalidDataException("word/document.xml is missing <w:body>.");
        XElement? sectPr = El(body, "sectPr")
            ?? Els(body, "p").Select(p => El(El(p, "pPr"), "sectPr")).LastOrDefault(static s => s is not null);
        double printableWidthPt = ConfigureWordPageSetup(pdf, sectPr, options);

        if (options.IncludeBackgrounds)
        {
            string? bgHex = Attr(El(doc.Root, "background"), "color");
            if (!string.IsNullOrWhiteSpace(bgHex) && !string.Equals(bgHex, "auto", StringComparison.OrdinalIgnoreCase))
                pdf.WithBackgroundColor(bgHex);
        }

        Dictionary<string, (string Type, string Target)> docRels = LoadPartRels(xmlDocs, "word/document.xml");
        ApplyWordHeaderAndFooter(pdf, sectPr, xmlDocs, binParts, docRels, options);

        var bullets = new List<string>();
        List<XElement> bodyElements = body.Elements().ToList();
        for (int ei = 0; ei < bodyElements.Count; ei++)
        {
            XElement child = bodyElements[ei];
            if (child.Name.LocalName == "sdt")
            {
                if (TryExportWordSdt(pdf, child, xmlDocs, binParts, docRels, options, printableWidthPt, bullets))
                {
                    continue;
                }
            }
            else if (child.Name.LocalName == "p")
            {
                if (TryExportBareWordTocSequence(pdf, bodyElements, ref ei, bullets))
                {
                    continue;
                }
                if (HasActiveWordListNumbering(child))
                {
                    string bt = ExtractWordParagraphText(child);
                    if (!string.IsNullOrWhiteSpace(bt)) bullets.Add(bt);
                    continue;
                }
                FlushBullets(pdf, bullets);
                ExportWordParagraph(pdf, child, xmlDocs, binParts, docRels, options, printableWidthPt);
            }
            else if (child.Name.LocalName == "tbl")
            {
                FlushBullets(pdf, bullets);
                WordTableBuilder tbl = ParseWordTable(child, printableWidthPt);
                if (tbl.Rows.Count > 0)
                {
                    pdf.AddTable(t =>
                    {
                        t.Style(tbl.Preset).WidthPercent(tbl.WidthPercentValue);
                        if (tbl.ColumnPercents is { Length: > 0 } pcts) t.ColumnWidthsPercent(pcts);
                        t.Rows.AddRange(tbl.Rows);
                    });
                }
            }
        }
        FlushBullets(pdf, bullets);
        pdf.WithAutoBookmarksFromHeadings(true);
        if (options.IncludeCommentsAndFootnotes) AppendWordAnnotations(pdf, xmlDocs);
    }

    private static double ConfigureWordPageSetup(PdfDocumentBuilder pdf, XElement? sectPr, OoxmlPdfExportOptions options)
    {
        double pageW = PdfPageSize.A4Portrait.WidthPt;
        double leftMar = 54.0, rightMar = 54.0;

        if (options.PageSizeOverride is { } ov)
        {
            pdf.WithPageSize(ov);
            pageW = ov.WidthPt;
        }
        else if (sectPr is not null)
        {
            XElement? pgSz = El(sectPr, "pgSz");
            if (TryAttrDouble(pgSz, "w", out double w) && TryAttrDouble(pgSz, "h", out double h) && w > 0 && h > 0)
            {
                double wPt = w / 20.0, hPt = h / 20.0;
                bool orientLandscape = string.Equals(Attr(pgSz, "orient"), "landscape", StringComparison.OrdinalIgnoreCase);
                if (orientLandscape && hPt > wPt) (wPt, hPt) = (hPt, wPt);
                pdf.WithPageSize(new PdfPageSize(wPt, hPt));
                pageW = wPt;
            }
        }

        XElement? pgMar = El(sectPr, "pgMar");
        if (pgMar is not null)
        {
            double topMar = Math.Max(14.0, TryAttrDouble(pgMar, "top", out double t) ? t / 20.0 : 54.0);
            rightMar = Math.Max(14.0, TryAttrDouble(pgMar, "right", out double r) ? r / 20.0 : 54.0);
            double bottomMar = Math.Max(14.0, TryAttrDouble(pgMar, "bottom", out double b) ? b / 20.0 : 54.0);
            leftMar = Math.Max(14.0, TryAttrDouble(pgMar, "left", out double l) ? l / 20.0 : 54.0);
            pdf.WithMargins(topMar, rightMar, bottomMar, leftMar);
        }

        if (sectPr is not null)
        {
            XElement? textDirEl = El(sectPr, "textDirection");
            XElement? bidiEl = El(sectPr, "bidi");
            bool bidiOn = bidiEl is not null && !string.Equals(Attr(bidiEl, "val"), "0", StringComparison.Ordinal) &&
                          !string.Equals(Attr(bidiEl, "val"), "false", StringComparison.OrdinalIgnoreCase);
            WordWritingDirection wDir = WordWritingDirectionHelper.FromOoxml(Attr(textDirEl, "val"), bidiOn);
            pdf.WithWritingDirection(wDir switch
            {
                WordWritingDirection.HorizontalRightToLeft => PdfWritingDirection.HorizontalRightToLeft,
                WordWritingDirection.VerticalRightToLeft => PdfWritingDirection.VerticalRightToLeft,
                WordWritingDirection.VerticalLeftToRight => PdfWritingDirection.VerticalLeftToRight,
                _ => PdfWritingDirection.HorizontalLeftToRight
            });
        }

        return Math.Max(72.0, pageW - leftMar - rightMar);
    }

    private static void ApplyWordHeaderAndFooter(
        PdfDocumentBuilder pdf,
        XElement? sectPr,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        Dictionary<string, (string Type, string Target)> docRels,
        OoxmlPdfExportOptions options)
    {
        bool titlePg = El(sectPr, "titlePg") is not null;
        string? defaultHeaderTarget = null, firstHeaderTarget = null;
        string? defaultFooterTarget = null, firstFooterTarget = null;

        if (sectPr is not null)
        {
            foreach (XElement hr in Els(sectPr, "headerReference"))
            {
                string? rid = Attr(hr, "id");
                if (string.IsNullOrEmpty(rid) || !docRels.TryGetValue(rid, out var rel)) continue;
                string? refType = Attr(hr, "type");
                if (string.Equals(refType, "first", StringComparison.OrdinalIgnoreCase)) firstHeaderTarget = rel.Target;
                else if (string.IsNullOrEmpty(refType) || string.Equals(refType, "default", StringComparison.OrdinalIgnoreCase)) defaultHeaderTarget = rel.Target;
            }

            foreach (XElement fr in Els(sectPr, "footerReference"))
            {
                string? rid = Attr(fr, "id");
                if (string.IsNullOrEmpty(rid) || !docRels.TryGetValue(rid, out var rel)) continue;
                string? refType = Attr(fr, "type");
                if (string.Equals(refType, "first", StringComparison.OrdinalIgnoreCase)) firstFooterTarget = rel.Target;
                else if (string.IsNullOrEmpty(refType) || string.Equals(refType, "default", StringComparison.OrdinalIgnoreCase)) defaultFooterTarget = rel.Target;
            }
        }

        // Process all header parts for watermarks/background images even if referenced via rels fallback
        foreach ((string type, string target) in docRels.Values)
        {
            if (type == RelHeader && xmlDocs.TryGetValue(target, out XDocument? hdr) && hdr.Root is not null)
            {
                defaultHeaderTarget ??= target;
                ExtractHeaderVisuals(pdf, hdr.Root, target, xmlDocs, binParts, options);
            }
            else if (type == RelFooter && xmlDocs.TryGetValue(target, out _))
            {
                defaultFooterTarget ??= target;
            }
        }

        (string? defHdrText, TextAlignment defHdrAlign, (string Left, string Center, string Right)? defHdrZones) = ReadHeaderFooterZones(xmlDocs, defaultHeaderTarget);
        (string? firstHdrText, TextAlignment firstHdrAlign, (string Left, string Center, string Right)? firstHdrZones) = ReadHeaderFooterZones(xmlDocs, firstHeaderTarget);

        if (titlePg && (defHdrZones.HasValue || firstHdrZones.HasValue || !string.IsNullOrWhiteSpace(defHdrText) || !string.IsNullOrWhiteSpace(firstHdrText)))
        {
            pdf.WithHeader(
                BuildHeaderFooterComposer(defHdrText, defHdrAlign, defHdrZones),
                firstPageDifferent: true,
                firstPageConfigure: (firstHdrZones.HasValue || !string.IsNullOrWhiteSpace(firstHdrText))
                    ? BuildHeaderFooterComposer(firstHdrText, firstHdrAlign, firstHdrZones)
                    : null);
        }
        else if (defHdrZones.HasValue)
        {
            pdf.WithHeader(BuildHeaderFooterComposer(defHdrText, defHdrAlign, defHdrZones));
        }
        else if (!string.IsNullOrWhiteSpace(defHdrText))
        {
            pdf.WithHeader(defHdrText, defHdrAlign);
        }

        (string? defFtrText, TextAlignment defFtrAlign, (string Left, string Center, string Right)? defFtrZones) = ReadHeaderFooterZones(xmlDocs, defaultFooterTarget);
        (string? firstFtrText, TextAlignment firstFtrAlign, (string Left, string Center, string Right)? firstFtrZones) = ReadHeaderFooterZones(xmlDocs, firstFooterTarget);

        if (titlePg && (defFtrZones.HasValue || firstFtrZones.HasValue || !string.IsNullOrWhiteSpace(defFtrText) || !string.IsNullOrWhiteSpace(firstFtrText)))
        {
            pdf.WithFooter(
                BuildHeaderFooterComposer(defFtrText, defFtrAlign, defFtrZones),
                firstPageDifferent: true,
                firstPageConfigure: (firstFtrZones.HasValue || !string.IsNullOrWhiteSpace(firstFtrText))
                    ? BuildHeaderFooterComposer(firstFtrText, firstFtrAlign, firstFtrZones)
                    : null);
        }
        else if (defFtrZones.HasValue)
        {
            pdf.WithFooter(BuildHeaderFooterComposer(defFtrText, defFtrAlign, defFtrZones));
        }
        else if (!string.IsNullOrWhiteSpace(defFtrText))
        {
            bool hasExplicitPageToken = defFtrText.Contains("{PageNumber}", StringComparison.Ordinal);
            pdf.WithFooter(defFtrText, defFtrAlign, includePageNumbers: !hasExplicitPageToken);
        }
    }

    private static Action<PdfLayoutContainer> BuildHeaderFooterComposer(
        string? text,
        TextAlignment align,
        (string Left, string Center, string Right)? zones)
    {
        if (zones is { } z)
        {
            return c => c.Row(row =>
            {
                row.RelativeItem(1).Text(t => t.Align(TextAlignment.Left).FontSize(8.5).Color(DocumentFluentPalette.TextMuted).Span(z.Left));
                row.RelativeItem(1).Text(t => t.Align(TextAlignment.Center).FontSize(8.5).Color(DocumentFluentPalette.TextMuted).Span(z.Center));
                row.RelativeItem(1).Text(t => t.Align(TextAlignment.Right).FontSize(8.5).Color(DocumentFluentPalette.TextMuted).Span(z.Right));
            });
        }

        return c =>
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                c.Text(t => t.Align(align).FontSize(8.5).Color(DocumentFluentPalette.TextMuted).Span(text));
            }
        };
    }

    private static (string? Text, TextAlignment Alignment, (string Left, string Center, string Right)? Zones) ReadHeaderFooterZones(
        Dictionary<string, XDocument> xmlDocs, string? partPath)
    {
        if (string.IsNullOrEmpty(partPath) || !xmlDocs.TryGetValue(partPath, out XDocument? doc) || doc.Root is null)
            return (null, TextAlignment.Center, null);

        var lines = new List<string>();
        TextAlignment align = TextAlignment.Right;
        bool hasAlign = false;
        string leftZone = string.Empty, centerZone = string.Empty, rightZone = string.Empty;
        int activeZoneCount = 0;

        foreach (XElement p in Els(doc.Root, "p"))
        {
            if (Desc(p, "shape") is not null) continue;
            if (p.Descendants().Any(e => e.Name.LocalName == "anchor" && (string?)e.Attribute("behindDoc") == "1")) continue;
            string tabbed = ExtractWordParagraphTextWithFields(p, preserveTabs: true);
            if (tabbed.Contains('\t', StringComparison.Ordinal))
            {
                string[] parts = tabbed.Split('\t');
                XElement? pPr = El(p, "pPr");
                var tabStops = Els(El(pPr, "tabs"), "tab")
                    .Select(t => Attr(t, "val")?.ToLowerInvariant() ?? string.Empty)
                    .ToList();
                string l = parts.Length > 0 ? parts[0].Trim() : string.Empty;
                string c = string.Empty, r = string.Empty;
                for (int i = 1; i < parts.Length; i++)
                {
                    string seg = parts[i].Trim();
                    if (string.IsNullOrEmpty(seg)) continue;
                    string stopKind = i - 1 < tabStops.Count ? tabStops[i - 1] : (i == 1 ? "center" : "right");
                    if (stopKind == "center") c = string.IsNullOrEmpty(c) ? seg : $"{c}  {seg}";
                    else if (stopKind == "left") l = string.IsNullOrEmpty(l) ? seg : $"{l}  {seg}";
                    else r = string.IsNullOrEmpty(r) ? seg : $"{r}  {seg}";
                }

                int populated = (string.IsNullOrEmpty(l) ? 0 : 1) + (string.IsNullOrEmpty(c) ? 0 : 1) + (string.IsNullOrEmpty(r) ? 0 : 1);
                if (populated >= 2)
                {
                    leftZone = string.IsNullOrEmpty(leftZone) ? l : $"{leftZone}  {l}".Trim();
                    centerZone = string.IsNullOrEmpty(centerZone) ? c : $"{centerZone}  {c}".Trim();
                    rightZone = string.IsNullOrEmpty(rightZone) ? r : $"{rightZone}  {r}".Trim();
                    activeZoneCount = Math.Max(activeZoneCount, populated);
                }
            }

            string line = ExtractWordParagraphTextWithFields(p).Trim();
            if (string.IsNullOrEmpty(line)) continue;
            if (!hasAlign)
            {
                align = ParseParagraphAlignment(El(p, "pPr"));
                hasAlign = true;
            }
            lines.Add(line);
        }

        if (activeZoneCount >= 2)
        {
            string joined = string.Join("  ", new[] { leftZone, centerZone, rightZone }.Where(s => !string.IsNullOrEmpty(s)));
            return (joined, align, (leftZone, centerZone, rightZone));
        }

        return lines.Count > 0 ? (string.Join("  ", lines), align, null) : (null, TextAlignment.Center, null);
    }

}
