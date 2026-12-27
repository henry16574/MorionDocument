using System.Collections.Generic;

namespace Morion.Document.Pdf.Html;

/// <summary>
/// Options controlling pure-managed HTML5 + CSS3 to PDF conversion via <c>MorionDocument</c>.
/// </summary>
public sealed class HtmlToPdfOptions
{
    /// <summary>Optional page size override (defaults to A4 portrait unless overridden by CSS <c>@page { size: ... }</c>).</summary>
    public PdfPageSize? PageSize { get; set; }

    /// <summary>Optional page margins override (defaults to 48 pt unless overridden by CSS <c>@page { margin: ... }</c>).</summary>
    public PdfMargins? Margins { get; set; }

    /// <summary>Optional PDF document title metadata (falls back to HTML <c>&lt;title&gt;</c> if unset).</summary>
    public string? Title { get; set; }

    /// <summary>Optional PDF document author metadata.</summary>
    public string? Author { get; set; }

    /// <summary>Optional PDF document subject metadata.</summary>
    public string? Subject { get; set; }

    /// <summary>Optional HTML snippet rendered as a repeating header band on every page (supports <c>{PageNumber}</c> and <c>{TotalPages}</c>).</summary>
    public string? HeaderHtml { get; set; }

    /// <summary>Optional HTML snippet rendered as a repeating footer band on every page (supports <c>{PageNumber}</c> and <c>{TotalPages}</c>).</summary>
    public string? FooterHtml { get; set; }

    /// <summary>Optional user stylesheet injected before document <c>&lt;style&gt;</c> tags.</summary>
    public string? BaseCss { get; set; }

    /// <summary>Base directory used to resolve relative image paths when <see cref="AllowLocalFileImages"/> is <see langword="true"/>.</summary>
    public string? BaseDirectory { get; set; }

    /// <summary>
    /// Security guard controlling whether <c>&lt;img src="..."&gt;</c> may load local files from disk
    /// (defaults to <see langword="false"/> to prevent unintended path traversal).
    /// </summary>
    public bool AllowLocalFileImages { get; set; }

    /// <summary>Generates PDF document outline bookmarks from <c>&lt;h1&gt;..&lt;h6&gt;</c> headings (defaults to <see langword="true"/>).</summary>
    public bool AutoBookmarksFromHeadings { get; set; } = true;

    /// <summary>Target output PDF specification version.</summary>
    public PdfVersion PdfVersion { get; set; } = PdfVersion.Pdf17;

    /// <summary>Optional PDF/A archival conformance level applied to the generated PDF.</summary>
    public PdfAConformanceLevel PdfAConformance { get; set; } = PdfAConformanceLevel.None;

    /// <summary>Optional PDF/UA universal accessibility conformance level applied to the generated PDF.</summary>
    public PdfUaConformanceLevel PdfUaConformance { get; set; } = PdfUaConformanceLevel.None;

    /// <summary>BCP-47 document language tag used for Tagged PDF / PDF/UA output (defaults to <c>en-US</c>).</summary>
    public string LanguageTag { get; set; } = "en-US";

    /// <summary>Enables ISO 32000-1 Annex F linearization (Fast Web View) on the generated PDF.</summary>
    public bool Linearization { get; set; }

    /// <summary>Default font family name applied to body text.</summary>
    public string? DefaultFontFamily { get; set; }

    /// <summary>Base document font size in points (defaults to <c>10.5</c> pt).</summary>
    public double DefaultFontSizePt { get; set; } = 10.5;

    /// <summary>Optional primary TrueType/OpenType font bytes embedded into the PDF.</summary>
    public byte[]? DefaultEmbeddedFontBytes { get; set; }

    /// <summary>Optional custom font faces registered for CSS <c>font-family</c> matching.</summary>
    public IList<(string Family, byte[] Bytes, bool Bold, bool Italic)> RegisteredFonts { get; } = [];
}
