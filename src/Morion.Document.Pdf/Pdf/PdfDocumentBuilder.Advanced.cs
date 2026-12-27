using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf;

public sealed partial class PdfDocumentBuilder
{
    private readonly List<PdfRegisteredFontFace> _registeredFonts = [];
    private readonly List<PdfBookmarkItem> _bookmarks = [];
    private readonly List<PdfLinkAnnotationDefinition> _explicitLinks = [];
    private readonly List<PdfFileAttachment> _attachments = [];
    internal List<(string SectionName, string Title, int Level)> ComposedSectionBookmarks { get; } = [];

    internal Action<PdfLayoutContainer>? ComposeAction { get; private set; }
    internal Action<PdfLayoutContainer>? HeaderComposeAction { get; private set; }
    internal bool HeaderFirstPageDifferent { get; private set; }
    internal Action<PdfLayoutContainer>? HeaderFirstPageComposeAction { get; private set; }
    internal Action<PdfLayoutContainer>? FooterComposeAction { get; private set; }
    internal bool FooterFirstPageDifferent { get; private set; }
    internal Action<PdfLayoutContainer>? FooterFirstPageComposeAction { get; private set; }

    internal IReadOnlyList<PdfRegisteredFontFace> RegisteredFonts => _registeredFonts;
    internal IReadOnlyList<PdfBookmarkItem> ExplicitBookmarks => _bookmarks;
    internal IReadOnlyList<PdfLinkAnnotationDefinition> ExplicitLinks => _explicitLinks;
    internal IReadOnlyList<PdfFileAttachment> Attachments => _attachments;
    internal bool AutoBookmarksFromHeadingsEnabled { get; private set; }
    internal PdfEncryptionOptions? EncryptionOptions { get; private set; }
    internal PdfAConformanceLevel PdfAConformanceLevel { get; private set; } = PdfAConformanceLevel.None;
    internal bool PdfAConformanceEnabled => PdfAConformanceLevel != PdfAConformanceLevel.None;
    internal bool ContinuousPageMode { get; private set; }
    internal double ContinuousWidthPt { get; private set; }
    internal double ContinuousMaxHeightPt { get; private set; } = 14400.0;
    internal bool TaggedPdfEnabled { get; private set; }
    internal PdfUaConformanceLevel PdfUaConformanceLevelValue { get; private set; } = PdfUaConformanceLevel.None;
    internal bool PdfUaConformanceEnabled => PdfUaConformanceLevelValue != PdfUaConformanceLevel.None;
    internal string? DocumentLanguageTag { get; private set; }
    internal PdfFacturXMetadata? FacturXMetadata { get; private set; }
    internal bool LinearizationEnabled { get; private set; }
    internal PdfImageCompressionOptions? ImageCompressionOptions { get; private set; }
    internal Action<PdfTextSpanBuilder>? DefaultTextStyleAction { get; private set; }
    internal bool IsTaggedPdfEffective =>
        TaggedPdfEnabled || PdfUaConformanceEnabled ||
        PdfAConformanceLevel is PdfAConformanceLevel.PdfA1a or PdfAConformanceLevel.PdfA2a or PdfAConformanceLevel.PdfA3a;

    /// <summary>
    /// Configures a QuestPDF-style composable, auto-paginating document body using constraint-based containers
    /// (<c>Column</c>, <c>Row</c>, <c>Grid</c>, <c>Layers</c>, <c>KeepTogether</c>, <c>EnsureSpace</c>, <c>ShowOnce</c>).
    /// </summary>
    public PdfDocumentBuilder Compose(Action<PdfLayoutContainer> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ComposeAction = configure;
        return this;
    }

    /// <summary>
    /// Configures a composable multi-element PDF page header rendered automatically on every flow/composed page.
    /// Dynamic tokens <c>{PageNumber}</c> and <c>{TotalPages}</c> inside header text are resolved per page.
    /// </summary>
    /// <param name="configure">Header layout builder applied to standard pages (and page 1 unless <paramref name="firstPageDifferent"/> is <see langword="true"/>).</param>
    /// <param name="firstPageDifferent">When <see langword="true"/>, page 1 uses <paramref name="firstPageConfigure"/> (or omits the header if <see langword="null"/>).</param>
    /// <param name="firstPageConfigure">Optional dedicated header layout builder for page 1 when <paramref name="firstPageDifferent"/> is <see langword="true"/>.</param>
    public PdfDocumentBuilder WithHeader(
        Action<PdfLayoutContainer> configure,
        bool firstPageDifferent = false,
        Action<PdfLayoutContainer>? firstPageConfigure = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        HeaderComposeAction = configure;
        HeaderFirstPageDifferent = firstPageDifferent;
        HeaderFirstPageComposeAction = firstPageConfigure;
        return this;
    }

    /// <summary>
    /// Configures a composable multi-element PDF page footer rendered automatically on every flow/composed page.
    /// Dynamic tokens <c>{PageNumber}</c> and <c>{TotalPages}</c> inside footer text are resolved per page.
    /// </summary>
    /// <param name="configure">Footer layout builder applied to standard pages (and page 1 unless <paramref name="firstPageDifferent"/> is <see langword="true"/>).</param>
    /// <param name="firstPageDifferent">When <see langword="true"/>, page 1 uses <paramref name="firstPageConfigure"/> (or omits the footer if <see langword="null"/>).</param>
    /// <param name="firstPageConfigure">Optional dedicated footer layout builder for page 1 when <paramref name="firstPageDifferent"/> is <see langword="true"/>.</param>
    public PdfDocumentBuilder WithFooter(
        Action<PdfLayoutContainer> configure,
        bool firstPageDifferent = false,
        Action<PdfLayoutContainer>? firstPageConfigure = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        FooterComposeAction = configure;
        FooterFirstPageDifferent = firstPageDifferent;
        FooterFirstPageComposeAction = firstPageConfigure;
        return this;
    }

    /// <summary>
    /// Registers a named TrueType (<c>.ttf</c> / <c>.ttc</c>) font face from memory for use in rich text spans
    /// via <see cref="PdfTextSpanBuilder.FontFamily"/>, with independent TrueType subsetting per face while
    /// preserving automatic CJK fallback for missing glyphs.
    /// </summary>
    public PdfDocumentBuilder RegisterFont(
        string familyName,
        byte[] ttfBytes,
        bool bold = false,
        bool italic = false,
        int faceIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        ArgumentNullException.ThrowIfNull(ttfBytes);
        if (ttfBytes.Length == 0)
            throw new ArgumentException("Font bytes cannot be empty.", nameof(ttfBytes));

        _registeredFonts.Add(new PdfRegisteredFontFace(familyName.Trim(), ttfBytes, bold, italic, faceIndex));
        return this;
    }

    /// <summary>
    /// Registers a named TrueType (<c>.ttf</c> / <c>.ttc</c>) font face loaded from disk for use in rich text spans
    /// via <see cref="PdfTextSpanBuilder.FontFamily"/>, with independent TrueType subsetting per face.
    /// </summary>
    public PdfDocumentBuilder RegisterFont(
        string familyName,
        string ttfPath,
        bool bold = false,
        bool italic = false,
        int faceIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ttfPath);
        return RegisterFont(familyName, File.ReadAllBytes(ttfPath), bold, italic, faceIndex);
    }

    /// <summary>
    /// Enables ISO 32000 write-time encryption (<c>AES-256 V=5/R=6</c>, <c>AES-256 V=5/R=5</c>, or <c>AES-128 V=4/R=4</c>)
    /// with user/owner passwords and standard PDF permission flags.
    /// </summary>
    public PdfDocumentBuilder WithEncryption(
        string? userPassword,
        string ownerPassword,
        PdfPermissions permissions = PdfPermissions.All,
        PdfEncryptionAlgorithm algorithm = PdfEncryptionAlgorithm.Aes256,
        bool encryptMetadata = true)
    {
        ArgumentNullException.ThrowIfNull(ownerPassword);
        EncryptionOptions = new PdfEncryptionOptions
        {
            UserPassword = userPassword,
            OwnerPassword = ownerPassword,
            Permissions = permissions,
            Algorithm = algorithm,
            EncryptMetadata = encryptMetadata
        };
        return this;
    }

    /// <summary>
    /// Adds an explicit document outline (bookmark) entry pointing to a 1-based page number.
    /// </summary>
    public PdfDocumentBuilder AddBookmark(string title, int page1Based, int level = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page1Based);
        _bookmarks.Add(new PdfBookmarkItem(title.Trim(), page1Based, Math.Clamp(level, 1, 6)));
        return this;
    }

    /// <summary>
    /// Enables automatic generation of PDF document outlines (<c>/Outlines</c>) from headings added via <c>AddHeading</c>.
    /// </summary>
    public PdfDocumentBuilder WithAutoBookmarksFromHeadings(bool enable = true)
    {
        AutoBookmarksFromHeadingsEnabled = enable;
        return this;
    }

    /// <summary>
    /// Adds an explicit external clickable URI link annotation (<c>/Subtype /Link</c>, <c>/S /URI</c>) on the given 1-based page.
    /// </summary>
    public PdfDocumentBuilder AddLinkAnnotation(int page1Based, PdfRect rect, string uri)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page1Based);
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        _explicitLinks.Add(new PdfLinkAnnotationDefinition(page1Based, rect.Normalized(), Uri: uri.Trim()));
        return this;
    }

    /// <summary>
    /// Adds an explicit internal page-jump link annotation (<c>/Subtype /Link</c>, <c>/Dest</c>) targeting <paramref name="targetPage1Based"/>.
    /// </summary>
    public PdfDocumentBuilder AddInternalLinkAnnotation(int page1Based, PdfRect rect, int targetPage1Based)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page1Based);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetPage1Based);
        _explicitLinks.Add(new PdfLinkAnnotationDefinition(page1Based, rect.Normalized(), TargetPageNumber1Based: targetPage1Based));
        return this;
    }

    /// <summary>
    /// Enables PDF/A-2b archival conformance metadata (<c>pdfaid:part=2</c>, <c>pdfaid:conformance=B</c>),
    /// sRGB <c>/OutputIntents</c> with an embedded ICC profile stream, and ensures embedded font output.
    /// </summary>
    public PdfDocumentBuilder WithPdfAConformance(bool enable = true) =>
        WithPdfAConformance(enable ? PdfAConformanceLevel.PdfA2b : PdfAConformanceLevel.None);

    /// <summary>
    /// Sets the target PDF/A archival conformance level (PDF/A-1b/1a, 2b/2u/2a, 3b/3u/3a, or 4/4f/4e).
    /// Enables full TrueType font embedding (including ASCII runs), emits an sRGB <c>/OutputIntents</c> profile,
    /// and aligns the output PDF specification version when required (<c>1.4</c> for PDF/A-1, <c>2.0</c> for PDF/A-4).
    /// </summary>
    public PdfDocumentBuilder WithPdfAConformance(PdfAConformanceLevel level)
    {
        PdfAConformanceLevel = level;
        if (level != PdfAConformanceLevel.None)
            AutoSystemFontEmbedding = true;

        if (level is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a)
        {
            PdfVersionValue = PdfVersion.Pdf14;
            UseXrefStreamValue = false;
            UseObjectStreamsValue = false;
        }
        else if (level is PdfAConformanceLevel.PdfA4 or PdfAConformanceLevel.PdfA4f or PdfAConformanceLevel.PdfA4e)
        {
            PdfVersionValue = PdfVersion.Pdf20;
            UseXrefStreamValue = true;
        }
        return this;
    }

    /// <summary>
    /// Renders <see cref="Compose"/> content onto a single continuous vertical scroll page fitted tightly
    /// to measured content height up to <paramref name="maxHeightPt"/> points.
    /// </summary>
    public PdfDocumentBuilder WithContinuousPageHeight(double widthPt, double maxHeightPt = 14400.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPt);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHeightPt, 72.0);
        ContinuousPageMode = true;
        ContinuousWidthPt = widthPt;
        ContinuousMaxHeightPt = Math.Min(14400.0, maxHeightPt);
        return this;
    }

    /// <summary>
    /// Embeds a file attachment into the generated PDF (<c>/Names /EmbeddedFiles</c> and <c>/AF</c> under PDF/A-3b).
    /// </summary>
    public PdfDocumentBuilder AttachFile(
        string fileName,
        byte[] data,
        string mimeType = "application/octet-stream",
        string? description = null,
        PdfAttachmentRelationship relationship = PdfAttachmentRelationship.Data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(data);
        _attachments.Add(new PdfFileAttachment(
            fileName.Trim(),
            data,
            string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType.Trim(),
            description,
            relationship));
        return this;
    }

    /// <summary>
    /// Enables ISO 14289-1 (PDF/UA-1) accessibility conformance with full Tagged PDF (<c>/StructTreeRoot</c>,
    /// <c>/MarkInfo /Marked true</c>, <c>/Lang</c>, XMP <c>pdfuaid:part=1</c>, and embedded TrueType fonts).
    /// </summary>
    public PdfDocumentBuilder WithPdfUaConformance(string languageTag = "en-US", bool enable = true) =>
        WithPdfUaConformance(enable ? PdfUaConformanceLevel.PdfUa1 : PdfUaConformanceLevel.None, languageTag);

    /// <summary>
    /// Configures ISO 14289 accessibility conformance (<see cref="PdfUaConformanceLevel.PdfUa1"/> or
    /// <see cref="PdfUaConformanceLevel.PdfUa2"/> with PDF 2.0 standard structure namespace).
    /// </summary>
    public PdfDocumentBuilder WithPdfUaConformance(PdfUaConformanceLevel level, string languageTag = "en-US")
    {
        if (level != PdfUaConformanceLevel.None)
            ArgumentException.ThrowIfNullOrWhiteSpace(languageTag);

        PdfUaConformanceLevelValue = level;
        if (level != PdfUaConformanceLevel.None)
        {
            TaggedPdfEnabled = true;
            DocumentLanguageTag = languageTag.Trim();
            AutoSystemFontEmbedding = true;
            if (level == PdfUaConformanceLevel.PdfUa2)
            {
                PdfVersionValue = PdfVersion.Pdf20;
                UseXrefStreamValue = true;
            }
        }
        return this;
    }

    /// <summary>Enables Tagged PDF structure tree generation (<c>/StructTreeRoot</c>) with optional document language tag.</summary>
    public PdfDocumentBuilder WithTaggedPdf(bool enable = true, string? languageTag = null)
    {
        TaggedPdfEnabled = enable;
        if (!string.IsNullOrWhiteSpace(languageTag))
            DocumentLanguageTag = languageTag.Trim();
        return this;
    }

    /// <summary>
    /// Attaches a ZUGFeRD / Factur-X electronic invoice XML payload as an Associated File (<c>/AFRelationship /Alternative</c>),
    /// automatically configuring PDF/A-3 conformance and Factur-X XMP extension metadata.
    /// </summary>
    public PdfDocumentBuilder WithFacturXInvoice(
        string xmlContent,
        PdfFacturXProfile profile = PdfFacturXProfile.En16931,
        string fileName = "factur-x.xml",
        string? description = "Factur-X / ZUGFeRD Electronic Invoice XML")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xmlContent);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        string cleanName = fileName.Trim();
        byte[] xmlBytes = System.Text.Encoding.UTF8.GetBytes(xmlContent);
        _attachments.Add(new PdfFileAttachment(
            cleanName, xmlBytes, "text/xml", description, PdfAttachmentRelationship.Alternative));
        FacturXMetadata = new PdfFacturXMetadata(cleanName, profile);
        if (PdfAConformanceLevel is not (PdfAConformanceLevel.PdfA3b or PdfAConformanceLevel.PdfA3u or PdfAConformanceLevel.PdfA3a))
            PdfAConformanceLevel = PdfAConformanceLevel.PdfA3u;
        AutoSystemFontEmbedding = true;
        return this;
    }

    /// <summary>Alias for <see cref="WithFacturXInvoice"/> targeting German/European ZUGFeRD electronic invoices.</summary>
    public PdfDocumentBuilder WithZugferdInvoice(
        string xmlContent,
        PdfFacturXProfile profile = PdfFacturXProfile.En16931,
        string fileName = "zugferd-invoice.xml",
        string? description = "ZUGFeRD Electronic Invoice XML") =>
        WithFacturXInvoice(xmlContent, profile, fileName, description);

    /// <summary>Enables ISO 32000-1 Annex F Fast Web View (<c>/Linearized 1</c>) PDF output optimization.</summary>
    public PdfDocumentBuilder WithLinearization(bool enable = true)
    {
        LinearizationEnabled = enable;
        return this;
    }

    /// <summary>Configures target DPI downsampling and dimension caps applied to raster images during PDF emission.</summary>
    public PdfDocumentBuilder WithImageCompression(PdfImageCompressionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ImageCompressionOptions = options;
        return this;
    }

    /// <summary>Configures an inherited default text span style applied to all composed text inside this document.</summary>
    public PdfDocumentBuilder WithDefaultTextStyle(Action<PdfTextSpanBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        DefaultTextStyleAction = configure;
        return this;
    }

    /// <summary>Renders each page of this builder into a standalone pure-managed vector SVG string.</summary>
    public IReadOnlyList<string> ToSvgPages() => PdfSvgPageExporter.ExportPages(ToBytes());
}
