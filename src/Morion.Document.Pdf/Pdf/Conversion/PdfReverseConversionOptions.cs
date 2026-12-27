using System;

namespace Morion.Document.Pdf;

/// <summary>
/// Shared configuration options for reverse-converting PDF documents into editable OOXML formats
/// (<c>.docx</c>, <c>.pptx</c>, or <c>.xlsx</c>).
/// </summary>
public abstract class PdfReverseConversionOptions
{
    /// <summary>
    /// Gets or sets optional PDF reader settings, including decryption credentials for password-protected PDFs.
    /// </summary>
    public PdfReadOptions? ReadOptions { get; set; }

    /// <summary>
    /// Gets or sets a shorthand decryption password used when <see cref="ReadOptions"/> is not explicitly supplied.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Gets or sets the optional 1-based inclusive starting page number to convert.
    /// When <see langword="null"/>, conversion begins at page 1.
    /// </summary>
    public int? StartPage { get; set; }

    /// <summary>
    /// Gets or sets the optional 1-based inclusive ending page number to convert.
    /// When <see langword="null"/>, conversion continues through the final page.
    /// </summary>
    public int? EndPage { get; set; }

    /// <summary>
    /// Gets or sets an optional document title override. When <see langword="null"/>, the source PDF title is preserved.
    /// </summary>
    public string? TitleOverride { get; set; }

    /// <summary>
    /// Gets or sets an optional document author override. When <see langword="null"/>, the source PDF author is preserved.
    /// </summary>
    public string? AuthorOverride { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether embedded raster images extracted from the PDF are preserved in the output.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool IncludeImages { get; set; } = true;

    internal PdfReadOptions? ResolveReadOptions() =>
        ReadOptions ?? (!string.IsNullOrEmpty(Password) ? new PdfReadOptions(Password) : null);

    internal (int FirstIndex0Based, int LastIndexInclusive0Based) ResolvePageRange(int totalPages)
    {
        if (totalPages <= 0)
        {
            return (0, -1);
        }

        int start = StartPage.HasValue ? Math.Clamp(StartPage.Value, 1, totalPages) : 1;
        int end = EndPage.HasValue ? Math.Clamp(EndPage.Value, 1, totalPages) : totalPages;
        return end < start ? (0, -1) : (start - 1, end - 1);
    }
}

/// <summary>
/// Options controlling PDF to editable Word (<c>.docx</c>) reverse conversion.
/// </summary>
public sealed class PdfToWordOptions : PdfReverseConversionOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether explicit Word page breaks are inserted between source PDF pages.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool InsertPageBreaks { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether multi-column tabular grids and bordered tables are reconstructed as editable Word tables.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool DetectTables { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether headings (<c>Heading1</c>–<c>Heading3</c>) are inferred from relative font size and boldness.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool DetectHeadings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Word page size, orientation, and estimated margins mirror the source PDF.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool PreservePageSetup { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional fallback default body font size in points.
    /// When <see langword="null"/>, the median font size of the PDF document is detected automatically.
    /// </summary>
    public double? DefaultFontSizePt { get; set; }

    /// <summary>
    /// Gets or sets the default ASCII / Latin font family applied to reconstructed Word paragraphs.
    /// Defaults to <c>Segoe UI</c>.
    /// </summary>
    public string AsciiFont { get; set; } = "Segoe UI";

    /// <summary>
    /// Gets or sets the default East Asian (CJK) font family applied to reconstructed Word paragraphs.
    /// Defaults to <c>Microsoft JhengHei</c>.
    /// </summary>
    public string EastAsiaFont { get; set; } = "Microsoft JhengHei";
}

/// <summary>
/// Options controlling PDF to editable PowerPoint (<c>.pptx</c>) reverse conversion.
/// </summary>
public sealed class PdfToPresentationOptions : PdfReverseConversionOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether full-page background colors, gradients, and background images are reconstructed on each slide.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool PreserveBackgrounds { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether vector cards, rectangles, and divider lines/connectors are reconstructed as slide shapes.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool PreserveShapes { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether vertically adjacent text lines sharing a container and typography are grouped into multi-line text boxes.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool MergeAdjacentTextLines { get; set; } = true;

    /// <summary>
    /// Gets or sets the minimum clamped font size in points for reconstructed slide text boxes.
    /// Defaults to <c>6.0</c>.
    /// </summary>
    public double MinimumFontSizePt { get; set; } = 6.0;

    /// <summary>
    /// Gets or sets the maximum clamped font size in points for reconstructed slide text boxes.
    /// Defaults to <c>72.0</c>.
    /// </summary>
    public double MaximumFontSizePt { get; set; } = 72.0;

    /// <summary>
    /// Gets or sets the default Latin typeface assigned to reconstructed slide text boxes.
    /// Defaults to <c>Segoe UI</c>.
    /// </summary>
    public string LatinFont { get; set; } = "Segoe UI";

    /// <summary>
    /// Gets or sets the default East Asian (CJK) typeface assigned to reconstructed slide text boxes.
    /// Defaults to <c>Microsoft JhengHei</c>.
    /// </summary>
    public string EastAsiaFont { get; set; } = "Microsoft JhengHei";
}

/// <summary>
/// Options controlling PDF to editable Excel (<c>.xlsx</c>) reverse conversion.
/// </summary>
public sealed class PdfToWorkbookOptions : PdfReverseConversionOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether each PDF page is placed on its own worksheet (<see langword="true"/>)
    /// or merged sequentially onto a single worksheet (<see langword="false"/>).
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool OneSheetPerPage { get; set; } = true;

    /// <summary>
    /// Gets or sets the worksheet name prefix for per-page sheets (e.g., <c>"Page "</c> produces <c>"Page 1"</c>, <c>"Page 2"</c>)
    /// or the single worksheet name when <see cref="OneSheetPerPage"/> is <see langword="false"/>.
    /// Defaults to <c>"Page "</c>.
    /// </summary>
    public string SheetNamePrefix { get; set; } = "Page ";

    /// <summary>
    /// Gets or sets a value indicating whether extracted text cells are automatically parsed into typed Excel numbers,
    /// percentages, booleans, and dates. Defaults to <see langword="true"/>.
    /// </summary>
    public bool AutoDetectDataTypes { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether subtle header styling (bold text, tint fill, bottom border) is applied to the detected header row.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool StyleHeaderRow { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether column widths are calculated automatically so cell values are not truncated.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool AutoFitColumns { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the detected header row is frozen when it sits at row 1.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool FreezeHeaderRow { get; set; } = true;

    /// <summary>
    /// Gets or sets the Y-baseline grouping tolerance multiplier relative to row font size.
    /// Defaults to <c>0.55</c>.
    /// </summary>
    public double RowToleranceMultiplier { get; set; } = 0.55;
}
