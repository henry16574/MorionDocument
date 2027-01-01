using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Styling;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

/// <summary>Standard PDF page size and orientation presets.</summary>
public enum PdfPagePreset
{
    /// <summary>ISO A4 portrait (595 × 842 pt).</summary>
    A4Portrait = 0,
    /// <summary>ISO A4 landscape (842 × 595 pt).</summary>
    A4Landscape = 1,
    /// <summary>US Letter portrait (612 × 792 pt).</summary>
    LetterPortrait = 2,
    /// <summary>US Letter landscape (792 × 612 pt).</summary>
    LetterLandscape = 3,
    /// <summary>Widescreen 16:9 presentation slide (960 × 540 pt).</summary>
    Slide16x9 = 4,
    /// <summary>Standard 4:3 presentation slide (720 × 540 pt).</summary>
    Slide4x3 = 5
}

/// <summary>Built-in PDF font family roles paired automatically with CJK Type0 fallback for non-ASCII text.</summary>
public enum PdfFontFamily
{
    /// <summary>Regular sans-serif font role.</summary>
    Sans = 0,
    /// <summary>Bold sans-serif font role.</summary>
    Bold = 1,
    /// <summary>Monospace font role.</summary>
    Mono = 2
}

/// <summary>Document-wide writing direction for PDF flow pagination.</summary>
public enum PdfWritingDirection
{
    /// <summary>Horizontal lines progressing left-to-right, top-to-bottom.</summary>
    HorizontalLeftToRight = 0,

    /// <summary>Horizontal lines aligned/flowing right-to-left, top-to-bottom.</summary>
    HorizontalRightToLeft = 1,

    /// <summary>Traditional vertical top-to-bottom columns advancing right-to-left.</summary>
    VerticalRightToLeft = 2,

    /// <summary>Vertical top-to-bottom columns advancing left-to-right.</summary>
    VerticalLeftToRight = 3
}

/// <summary>Immutable page dimensions in PDF points (1 inch = 72 pt).</summary>
public readonly record struct PdfPageSize
{
    /// <summary>Gets the page width in PDF points.</summary>
    public double WidthPt { get; init; }

    /// <summary>Gets the page height in PDF points.</summary>
    public double HeightPt { get; init; }

    /// <summary>Initializes a new <see cref="PdfPageSize"/> with finite positive point dimensions.</summary>
    public PdfPageSize(double WidthPt, double HeightPt)
    {
        DocumentNumericGuard.ThrowIfNegativeOrZero(WidthPt);
        DocumentNumericGuard.ThrowIfNegativeOrZero(HeightPt);
        this.WidthPt = WidthPt;
        this.HeightPt = HeightPt;
    }

    /// <summary>Deconstructs page dimensions in PDF points.</summary>
    public void Deconstruct(out double WidthPt, out double HeightPt)
    {
        WidthPt = this.WidthPt;
        HeightPt = this.HeightPt;
    }

    /// <summary>Gets or sets the a4.</summary>
    public static PdfPageSize A4 => new(595.28, 841.89);
    /// <summary>Gets or sets the a4 portrait.</summary>
    public static PdfPageSize A4Portrait => A4;
    /// <summary>Gets or sets the a4 landscape.</summary>
    public static PdfPageSize A4Landscape => new(841.89, 595.28);
    /// <summary>Gets or sets the letter.</summary>
    public static PdfPageSize Letter => new(612.0, 792.0);
    /// <summary>Gets or sets the letter portrait.</summary>
    public static PdfPageSize LetterPortrait => Letter;
    /// <summary>Gets or sets the letter landscape.</summary>
    public static PdfPageSize LetterLandscape => new(792.0, 612.0);
    /// <summary>Gets or sets the slide16x9.</summary>
    public static PdfPageSize Slide16x9 => new(960.0, 540.0);
    /// <summary>Gets or sets the slide4x3.</summary>
    public static PdfPageSize Slide4x3 => new(720.0, 540.0);

    /// <summary>Performs the from inches operation.</summary>
    public static PdfPageSize FromInches(double widthInches, double heightInches)
    {
        DocumentNumericGuard.ThrowIfNegativeOrZero(widthInches);
        DocumentNumericGuard.ThrowIfNegativeOrZero(heightInches);
        return new PdfPageSize(widthInches * 72.0, heightInches * 72.0);
    }

    /// <summary>Performs the from preset operation.</summary>
    public static PdfPageSize FromPreset(PdfPagePreset preset) => preset switch
    {
        PdfPagePreset.A4Portrait => A4Portrait,
        PdfPagePreset.A4Landscape => A4Landscape,
        PdfPagePreset.LetterPortrait => LetterPortrait,
        PdfPagePreset.LetterLandscape => LetterLandscape,
        PdfPagePreset.Slide16x9 => Slide16x9,
        PdfPagePreset.Slide4x3 => Slide4x3,
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported PDF page preset.")
    };
}

/// <summary>Margins in PDF points for flow-layout pages.</summary>
public sealed class PdfMargins
{
    /// <summary>Gets or sets the top pt.</summary>
    public double TopPt { get; private set; } = 54.0;
    /// <summary>Gets or sets the right pt.</summary>
    public double RightPt { get; private set; } = 54.0;
    /// <summary>Gets or sets the bottom pt.</summary>
    public double BottomPt { get; private set; } = 54.0;
    /// <summary>Gets or sets the left pt.</summary>
    public double LeftPt { get; private set; } = 54.0;

    /// <summary>Performs the all operation.</summary>
    public PdfMargins All(double pt) => Set(pt, pt, pt, pt);
    /// <summary>Performs the symmetric operation.</summary>
    public PdfMargins Symmetric(double verticalPt, double horizontalPt) => Set(verticalPt, horizontalPt, verticalPt, horizontalPt);

    /// <summary>Performs the set operation.</summary>
    public PdfMargins Set(double topPt, double rightPt, double bottomPt, double leftPt)
    {
        DocumentNumericGuard.ThrowIfNegative(topPt);
        DocumentNumericGuard.ThrowIfNegative(rightPt);
        DocumentNumericGuard.ThrowIfNegative(bottomPt);
        DocumentNumericGuard.ThrowIfNegative(leftPt);
        TopPt = topPt; RightPt = rightPt; BottomPt = bottomPt; LeftPt = leftPt;
        return this;
    }
}

/// <summary>Options controlling OOXML (<c>.docx</c>, <c>.pptx</c>, <c>.xlsx</c>) to PDF conversion.</summary>
public sealed class OoxmlPdfExportOptions
{
    /// <summary>Gets or sets the page size override.</summary>
    public PdfPageSize? PageSizeOverride { get; set; }
    /// <summary>Gets or sets the include speaker notes.</summary>
    public bool IncludeSpeakerNotes { get; set; } = true;
    /// <summary>Gets or sets the include comments and footnotes.</summary>
    public bool IncludeCommentsAndFootnotes { get; set; } = true;
    /// <summary>Gets or sets the include charts.</summary>
    public bool IncludeCharts { get; set; } = true;
    /// <summary>Gets or sets the include images.</summary>
    public bool IncludeImages { get; set; } = true;
    /// <summary>Gets or sets the include watermarks.</summary>
    public bool IncludeWatermarks { get; set; } = true;
    /// <summary>Gets or sets the include backgrounds.</summary>
    public bool IncludeBackgrounds { get; set; } = true;
    /// <summary>Gets or sets the title override.</summary>
    public string? TitleOverride { get; set; }
    /// <summary>Gets or sets the author override.</summary>
    public string? AuthorOverride { get; set; }
    /// <summary>Gets or sets the watermark text override.</summary>
    public string? WatermarkTextOverride { get; set; }
    /// <summary>Gets or sets the max spreadsheet rows per sheet.</summary>
    public int? MaxSpreadsheetRowsPerSheet { get; set; }
    /// <summary>Gets or sets the pdf version.</summary>
    public PdfVersion PdfVersion { get; set; } = PdfVersion.Pdf17;
}

/// <summary>Structural and metadata inspection report for a PDF binary document.</summary>
public sealed record PdfInspectionReport(
    bool IsValid, string PdfVersion, int PageCount, int ObjectCount, int StreamCount,
    int FontCount, int ImageCount, string? Title, string? Author, string? Subject,
    string? Creator, string? Producer, bool HasXrefTable, bool HasEofMarker,
    IReadOnlyList<string> Issues, IReadOnlyList<string> ExtractedTextSnippets);

/// <summary>Fluent configuration for a PDF paragraph block.</summary>
public sealed class PdfParagraphBlock
{
    /// <summary>Gets or sets the content.</summary>
    public string Content { get; private set; } = string.Empty;
    /// <summary>Gets or sets the font size pt.</summary>
    public double FontSizePt { get; private set; } = 10.5;
    /// <summary>Gets or sets the is bold.</summary>
    public bool IsBold { get; private set; }
    /// <summary>Gets or sets the is monospace.</summary>
    public bool IsMonospace { get; private set; }
    /// <summary>Gets or sets the color hex.</summary>
    public string ColorHex { get; private set; } = DocumentFluentPalette.TextPrimary;
    /// <summary>Gets or sets the alignment.</summary>
    public TextAlignment Alignment { get; private set; } = TextAlignment.Left;
    /// <summary>Gets or sets the space before pt.</summary>
    public double SpaceBeforePt { get; private set; }
    /// <summary>Gets or sets the space after pt.</summary>
    public double SpaceAfterPt { get; private set; } = 6.0;
    /// <summary>Gets or sets the line height multiplier.</summary>
    public double LineHeightMultiplier { get; private set; } = 1.35;
    /// <summary>Gets or sets the left indent pt.</summary>
    public double LeftIndentPt { get; private set; }
    /// <summary>Gets or sets the right indent pt.</summary>
    public double RightIndentPt { get; private set; }
    /// <summary>Gets or sets the first line indent pt.</summary>
    public double FirstLineIndentPt { get; private set; }
    /// <summary>Gets or sets the keep with next.</summary>
    public bool KeepWithNext { get; private set; }
    /// <summary>Gets or sets the keep lines together.</summary>
    public bool KeepLinesTogether { get; private set; }
    /// <summary>Gets or sets the is right to left.</summary>
    public bool IsRightToLeft { get; private set; }
    internal bool HasExplicitAlignment { get; private set; }
    internal List<PdfParagraphRun>? RichRuns { get; private set; }

    /// <summary>Performs the text operation.</summary>
    public PdfParagraphBlock Text(string text) { Content = text ?? string.Empty; return this; }
    internal PdfParagraphBlock AddRichRun(
        string text,
        double fontSizePt,
        bool isBold,
        bool isItalic,
        bool isMonospace,
        string colorHex,
        bool isUnderline = false,
        bool isStrikethrough = false)
    {
        if (string.IsNullOrEmpty(text)) return this;
        RichRuns ??= [];
        RichRuns.Add(new PdfParagraphRun(text, fontSizePt, isBold, isItalic, isMonospace, colorHex, isUnderline, isStrikethrough));
        return this;
    }
    /// <summary>Performs the font size operation.</summary>
    public PdfParagraphBlock FontSize(double pt) { DocumentNumericGuard.ThrowIfNegativeOrZero(pt); FontSizePt = pt; return this; }
    /// <summary>Performs the bold operation.</summary>
    public PdfParagraphBlock Bold(bool bold = true) { IsBold = bold; return this; }
    /// <summary>Performs the monospace operation.</summary>
    public PdfParagraphBlock Monospace(bool mono = true) { IsMonospace = mono; return this; }
    /// <summary>Performs the color operation.</summary>
    public PdfParagraphBlock Color(string hex) { ColorHex = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the align operation.</summary>
    public PdfParagraphBlock Align(TextAlignment alignment) { Alignment = alignment; HasExplicitAlignment = true; return this; }
    /// <summary>Performs the right to left operation.</summary>
    public PdfParagraphBlock RightToLeft(bool rightToLeft = true) { IsRightToLeft = rightToLeft; return this; }
    /// <summary>Performs the space before operation.</summary>
    public PdfParagraphBlock SpaceBefore(double pt) { DocumentNumericGuard.ThrowIfNegative(pt); SpaceBeforePt = pt; return this; }
    /// <summary>Performs the space after operation.</summary>
    public PdfParagraphBlock SpaceAfter(double pt) { DocumentNumericGuard.ThrowIfNegative(pt); SpaceAfterPt = pt; return this; }
    /// <summary>Performs the line height operation.</summary>
    public PdfParagraphBlock LineHeight(double multiplier) { DocumentNumericGuard.ThrowIfNegativeOrZero(multiplier); LineHeightMultiplier = multiplier; return this; }
    /// <summary>Performs the indent operation.</summary>
    public PdfParagraphBlock Indent(double leftPt = 0.0, double rightPt = 0.0, double firstLinePt = 0.0)
    {
        LeftIndentPt = Math.Max(0.0, leftPt);
        RightIndentPt = Math.Max(0.0, rightPt);
        FirstLineIndentPt = firstLinePt;
        return this;
    }
    /// <summary>Performs the keep next operation.</summary>
    public PdfParagraphBlock KeepNext(bool enable = true) { KeepWithNext = enable; return this; }
    /// <summary>Performs the keep lines operation.</summary>
    public PdfParagraphBlock KeepLines(bool enable = true) { KeepLinesTogether = enable; return this; }
}

internal sealed record PdfParagraphRun(
    string Text,
    double FontSizePt,
    bool IsBold,
    bool IsItalic,
    bool IsMonospace,
    string ColorHex,
    bool IsUnderline,
    bool IsStrikethrough);

internal abstract record PdfBlock;
internal sealed record PdfHeadingBlock(string Text, int Level, string ColorHex, bool RightToLeft = false) : PdfBlock;
internal sealed record PdfTocRenderEntry(int HeadingLevel, string Title, int PageNumber, string SummaryContent = "");
internal sealed record PdfTocBlock(
    string Title,
    int MaxLevel,
    bool ShowPageNumbers,
    bool UseDottedLeader,
    WordTocDisplayMode DisplayMode,
    IReadOnlyList<PdfTocRenderEntry> StaticEntries) : PdfBlock;
internal sealed record PdfParagraphItemBlock(PdfParagraphBlock Paragraph) : PdfBlock;
internal sealed record PdfCalloutBlock(string Title, string Text, string AccentHex, string FillHex) : PdfBlock;
internal sealed record PdfBulletListBlock(IReadOnlyList<string> Items, double FontSizePt) : PdfBlock;
internal sealed record PdfTableBlock(PdfTableBuilder Table, PdfTableMergeMetadata? MergeMetadata = null) : PdfBlock;
internal sealed record PdfImageBlock(byte[] ImageBytes, OoxmlImageInfo ImageInfo, double? MaxWidthPt, double? MaxHeightPt, TextAlignment Alignment, double Opacity = 1.0) : PdfBlock;
internal sealed record PdfChartBlock(ChartBuilder Chart, double WidthPt, double HeightPt) : PdfBlock;
internal sealed record PdfHorizontalRuleBlock(string ColorHex, double ThicknessPt) : PdfBlock;
internal sealed record PdfSpacerBlock(double HeightPt) : PdfBlock;
internal sealed record PdfPageBreakBlock : PdfBlock;
internal sealed record PdfEquationBlock(string Latex, MathEquationOptions Options) : PdfBlock;

internal sealed record PdfPositionedBoxItem(double XPt, double YPt, double WidthPt, double HeightPt, string? FillHex, string? BorderHex, double BorderWidthPt, double CornerRadiusPt, double Opacity);
internal sealed record PdfPositionedLineItem(double X1Pt, double Y1Pt, double X2Pt, double Y2Pt, string ColorHex, double WidthPt, bool EndArrow);
internal sealed record PdfRichRun(string Text, double FontSizePt, bool Bold, string ColorHex);
internal sealed record PdfRichParagraph(IReadOnlyList<PdfRichRun> Runs, TextAlignment Alignment, string? BulletChar, string? BulletColorHex, double SpaceAfterPt, double LineSpacingMultiple, double HangingIndentPt);
internal sealed record PdfPositionedRichTextItem(double XPt, double YPt, double WidthPt, double HeightPt, IReadOnlyList<PdfRichParagraph> Paragraphs, VerticalAlignment VerticalAlignment, double PadLeftPt, double PadRightPt, double PadTopPt, double PadBottomPt, double FontScale);
internal sealed record PdfPositionedTextItem(double XPt, double YPt, double WidthPt, double HeightPt, string Text, double FontSizePt, bool Bold, string ColorHex, TextAlignment Alignment, VerticalAlignment VerticalAlignment, string? FillHex, string? BorderHex);
internal sealed record PdfPositionedImageItem(double XPt, double YPt, double WidthPt, double HeightPt, byte[] ImageBytes, OoxmlImageInfo ImageInfo, double Opacity);
internal sealed record PdfPositionedChartItem(double XPt, double YPt, double WidthPt, double HeightPt, ChartBuilder Chart);
internal sealed record PdfPositionedTableItem(double XPt, double YPt, double WidthPt, double HeightPt, PdfTableBuilder Table, double[]? ExplicitRowHeightsPt = null);
internal sealed record PdfPositionedEquationItem(double XPt, double YPt, double WidthPt, double HeightPt, string Latex, MathEquationOptions Options);

/// <summary>Fluent builder for an explicit page section or fixed-layout slide page in a PDF document.</summary>
public sealed class PdfPageBuilder
{
    internal PdfPageSize? PageSizeOverride { get; }
    internal OoxmlTheme? Theme { get; set; }
    internal PdfMargins? MarginsOverride { get; private set; }
    internal DocumentBackgroundOptions? BackgroundOptions { get; private set; }
    internal double? BackgroundMaxHeightPt { get; set; }
    internal DocumentWatermarkOptions? WatermarkOptions { get; private set; }
    internal List<PdfBlock> Blocks { get; } = [];
    internal List<PdfPositionedBoxItem> PositionedBoxes { get; } = [];
    internal List<PdfPositionedLineItem> PositionedLines { get; } = [];
    internal List<PdfPositionedTextItem> PositionedTexts { get; } = [];
    internal List<PdfPositionedRichTextItem> PositionedRichTexts { get; } = [];
    internal List<PdfPositionedImageItem> PositionedImages { get; } = [];
    internal List<PdfPositionedChartItem> PositionedCharts { get; } = [];
    internal List<PdfPositionedTableItem> PositionedTables { get; } = [];
    internal List<PdfPositionedEquationItem> PositionedEquations { get; } = [];
    internal List<PdfPositionedFormFieldItem> PositionedFormFields { get; } = [];

    internal PdfPageBuilder(PdfPageSize? pageSizeOverride) => PageSizeOverride = pageSizeOverride;

    /// <summary>Performs the margins operation.</summary>
    public PdfPageBuilder Margins(double topPt, double rightPt, double bottomPt, double leftPt) { MarginsOverride = new PdfMargins().Set(topPt, rightPt, bottomPt, leftPt); return this; }
    /// <summary>Performs the background color operation.</summary>
    public PdfPageBuilder BackgroundColor(string hex) { BackgroundOptions = new DocumentBackgroundOptions { ColorHex = DocumentColor.NormalizeHex(hex) }; return this; }
    /// <summary>Performs the background gradient operation.</summary>
    public PdfPageBuilder BackgroundGradient(string startHex, string endHex, double angleDegrees = 135.0) { BackgroundOptions = DocumentBackgroundOptions.CreateGradient(startHex, endHex, angleDegrees); return this; }
    /// <summary>Performs the background image operation.</summary>
    public PdfPageBuilder BackgroundImage(byte[] imageBytes, double opacity = 1.0) { BackgroundOptions = DocumentBackgroundOptions.CreateImage(imageBytes, opacity); return this; }
    /// <summary>Performs the watermark operation.</summary>
    public PdfPageBuilder Watermark(string text, Action<DocumentWatermarkOptions>? configure = null) { WatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure); return this; }
    /// <summary>Performs the image watermark operation.</summary>
    public PdfPageBuilder ImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null) { WatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure); return this; }

    /// <summary>Performs the add heading operation.</summary>
    public PdfPageBuilder AddHeading(string text, int level = 1, string? colorHex = null, bool rightToLeft = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        int clamped = Math.Clamp(level, 1, 6);
        string defaultPrimary = Theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary;
        string defaultText = Theme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary;
        string hex = string.IsNullOrWhiteSpace(colorHex) ? (clamped == 1 ? defaultPrimary : defaultText) : DocumentColor.NormalizeHex(colorHex);
        Blocks.Add(new PdfHeadingBlock(text, clamped, hex, rightToLeft));
        return this;
    }

    internal PdfPageBuilder AddTocBlock(PdfTocBlock block)
    {
        Blocks.Add(block);
        return this;
    }

    /// <summary>Performs the add paragraph operation.</summary>
    public PdfPageBuilder AddParagraph(string text) =>
        AddParagraphCore(text, Theme?.Typography.BodySizePt ?? 10.5, bold: false, colorHex: null, alignment: null, monospace: false);

    /// <summary>Performs the add paragraph operation.</summary>
    public PdfPageBuilder AddParagraph(string text, double fontSizePt = 10.5, bool bold = false, string? colorHex = null, TextAlignment alignment = TextAlignment.Left, bool monospace = false) =>
        AddParagraphCore(text, fontSizePt, bold, colorHex, alignment, monospace);

    private PdfPageBuilder AddParagraphCore(string text, double fontSizePt, bool bold, string? colorHex, TextAlignment? alignment, bool monospace)
    {
        var p = new PdfParagraphBlock().Text(text ?? string.Empty).FontSize(fontSizePt).Bold(bold).Monospace(monospace);
        if (alignment.HasValue) p.Align(alignment.Value);
        string? effectiveColor = !string.IsNullOrWhiteSpace(colorHex) ? colorHex : Theme?.Colors.TextPrimary;
        if (!string.IsNullOrWhiteSpace(effectiveColor)) p.Color(effectiveColor);
        Blocks.Add(new PdfParagraphItemBlock(p));
        return this;
    }

    /// <summary>Performs the add paragraph operation.</summary>
    public PdfPageBuilder AddParagraph(Action<PdfParagraphBlock> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new PdfParagraphBlock();
        if (Theme is not null)
        {
            p.FontSize(Theme.Typography.BodySizePt).Color(Theme.Colors.TextPrimary);
        }
        configure(p);
        Blocks.Add(new PdfParagraphItemBlock(p));
        return this;
    }

    /// <summary>Performs the add callout operation.</summary>
    public PdfPageBuilder AddCallout(string title, string text, string? accentHex = null, string? fillHex = null)
    {
        Blocks.Add(new PdfCalloutBlock(
            title ?? string.Empty,
            text ?? string.Empty,
            string.IsNullOrWhiteSpace(accentHex) ? (Theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary) : DocumentColor.NormalizeHex(accentHex),
            string.IsNullOrWhiteSpace(fillHex) ? (Theme?.Colors.PrimaryTint ?? DocumentFluentPalette.BrandPrimaryTint) : DocumentColor.NormalizeHex(fillHex)));
        return this;
    }

    /// <summary>Performs the add bullet list operation.</summary>
    public PdfPageBuilder AddBulletList(IEnumerable<string> items) =>
        AddBulletList(items, Theme?.Typography.BodySizePt ?? 10.5);

    /// <summary>Performs the add bullet list operation.</summary>
    public PdfPageBuilder AddBulletList(IEnumerable<string> items, double fontSizePt = 10.5)
    {
        ArgumentNullException.ThrowIfNull(items);
        DocumentNumericGuard.ThrowIfNegativeOrZero(fontSizePt);
        var list = new List<string>();
        foreach (string item in items) list.Add(item ?? string.Empty);
        if (list.Count > 0) Blocks.Add(new PdfBulletListBlock(list, fontSizePt));
        return this;
    }

    /// <summary>Adds a configured pure-PDF flow table to this page.</summary>
    public PdfPageBuilder AddFlowTable(Action<PdfTableBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var tbl = new PdfTableBuilder();
        if (Theme is not null) tbl.Style(Theme.Styles.WordTablePreset);
        configure(tbl);
        return AddFlowTable(tbl);
    }

    /// <summary>Adds a pre-built pure-PDF flow table to this page.</summary>
    public PdfPageBuilder AddFlowTable(PdfTableBuilder table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (Theme is not null) ApplyThemeToPdfTable(table, Theme);
        if (table.Rows.Count > 0) Blocks.Add(new PdfTableBlock(table));
        return this;
    }

    internal PdfPageBuilder AddTableWithMetadata(PdfTableBuilder table, PdfTableMergeMetadata? metadata)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (Theme is not null) ApplyThemeToPdfTable(table, Theme);
        if (table.Rows.Count > 0) Blocks.Add(new PdfTableBlock(table, metadata));
        return this;
    }

    /// <summary>Performs the add table operation.</summary>
    public PdfPageBuilder AddTable(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows) =>
        AddTable(headers, rows, Theme?.Styles.WordTablePreset ?? WordTablePreset.FluentCard);

    /// <summary>Performs the add table operation.</summary>
    public PdfPageBuilder AddTable(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, WordTablePreset preset = WordTablePreset.FluentCard)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        return AddFlowTable(tbl =>
        {
            tbl.Style(preset);
            if (headers.Count > 0) tbl.AddHeaderRow([.. headers]);
            foreach (IReadOnlyList<string> row in rows) tbl.AddRow([.. row]);
        });
    }

    /// <summary>Adds an image from raw bytes scaled proportionally within optional bounds.</summary>
    public PdfPageBuilder AddImage(byte[] imageBytes, double? maxWidthPt = null, double? maxHeightPt = null, TextAlignment alignment = TextAlignment.Left) =>
        AddImage(imageBytes, maxWidthPt, maxHeightPt, alignment, effects: null);

    /// <summary>Adds an image from raw bytes with optional blending and visual effects.</summary>
    public PdfPageBuilder AddImage(byte[] imageBytes, double? maxWidthPt, double? maxHeightPt, TextAlignment alignment, DocumentImageEffectOptions? effects)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        (byte[] finalBytes, OoxmlImageInfo info, double opacity) = PreparePdfImagePayload(imageBytes, effects);
        Blocks.Add(new PdfImageBlock(finalBytes, info, maxWidthPt, maxHeightPt, alignment, opacity));
        return this;
    }

    /// <summary>Adds an image loaded from disk scaled proportionally within optional bounds.</summary>
    public PdfPageBuilder AddImage(string imagePath, double? maxWidthPt = null, double? maxHeightPt = null, TextAlignment alignment = TextAlignment.Left) =>
        AddImage(imagePath, maxWidthPt, maxHeightPt, alignment, effects: null);

    /// <summary>Adds an image loaded from disk with optional blending and visual effects.</summary>
    public PdfPageBuilder AddImage(string imagePath, double? maxWidthPt, double? maxHeightPt, TextAlignment alignment, DocumentImageEffectOptions? effects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return AddImage(File.ReadAllBytes(imagePath), maxWidthPt, maxHeightPt, alignment, effects);
    }

    /// <summary>Performs the add chart operation.</summary>
    public PdfPageBuilder AddChart(Action<ChartBuilder> configure, double widthPt = 460.0, double heightPt = 230.0)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var chart = new ChartBuilder();
        if (Theme is not null) chart.WithTheme(Theme);
        configure(chart);
        return AddChart(chart, widthPt, heightPt);
    }

    /// <summary>Performs the add chart operation.</summary>
    public PdfPageBuilder AddChart(ChartBuilder chart, double widthPt = 460.0, double heightPt = 230.0)
    {
        ArgumentNullException.ThrowIfNull(chart);
        DocumentNumericGuard.ThrowIfNegativeOrZero(widthPt);
        DocumentNumericGuard.ThrowIfNegativeOrZero(heightPt);
        if (Theme is not null && !chart.HasExplicitPalette) chart.WithTheme(Theme);
        Blocks.Add(new PdfChartBlock(chart, widthPt, heightPt));
        return this;
    }

    /// <summary>Performs the add horizontal rule operation.</summary>
    public PdfPageBuilder AddHorizontalRule(string? colorHex = null, double thicknessPt = 0.75)
    {
        DocumentNumericGuard.ThrowIfNegativeOrZero(thicknessPt);
        string fallback = Theme?.Colors.StrokeSubtle ?? DocumentFluentPalette.StrokeSubtle;
        Blocks.Add(new PdfHorizontalRuleBlock(string.IsNullOrWhiteSpace(colorHex) ? fallback : DocumentColor.NormalizeHex(colorHex), thicknessPt));
        return this;
    }

    /// <summary>Performs the add spacer operation.</summary>
    public PdfPageBuilder AddSpacer(double heightPt = 10.0) { DocumentNumericGuard.ThrowIfNegative(heightPt); Blocks.Add(new PdfSpacerBlock(heightPt)); return this; }
    /// <summary>Performs the add page break operation.</summary>
    public PdfPageBuilder AddPageBreak() { Blocks.Add(new PdfPageBreakBlock()); return this; }

    /// <summary>Appends a vector 2D mathematical equation rendered natively into the PDF flow body.</summary>
    public PdfPageBuilder AddEquation(string latex, Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        var builder = new MathEquationOptionsBuilder();
        if (Theme is not null) builder.Color(Theme.Colors.TextPrimary);
        configure?.Invoke(builder);
        Blocks.Add(new PdfEquationBlock(latex.Trim(), builder.Build()));
        return this;
    }

    /// <summary>Adds a vector 2D mathematical equation inside an explicit top-down bounding rectangle (in PDF points).</summary>
    public PdfPageBuilder AddPositionedEquation(double xPt, double yPt, double widthPt, double heightPt, string latex, Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        var builder = new MathEquationOptionsBuilder();
        if (Theme is not null) builder.Color(Theme.Colors.TextPrimary);
        configure?.Invoke(builder);
        PositionedEquations.Add(new PdfPositionedEquationItem(xPt, yPt, widthPt, heightPt, latex.Trim(), builder.Build()));
        return this;
    }

    /// <summary>Performs the add positioned box operation.</summary>
    public PdfPageBuilder AddPositionedBox(double xPt, double yPt, double widthPt, double heightPt, string? fillHex = null, string? borderHex = null, double borderWidthPt = 0.75, double cornerRadiusPt = 0.0, double opacity = 1.0)
    {
        PositionedBoxes.Add(new PdfPositionedBoxItem(xPt, yPt, widthPt, heightPt,
            string.IsNullOrWhiteSpace(fillHex) ? null : DocumentColor.NormalizeHex(fillHex),
            string.IsNullOrWhiteSpace(borderHex) ? null : DocumentColor.NormalizeHex(borderHex),
            Math.Max(0.0, borderWidthPt), Math.Max(0.0, cornerRadiusPt), Math.Clamp(opacity, 0.05, 1.0)));
        return this;
    }

    /// <summary>Performs the add positioned line operation.</summary>
    public PdfPageBuilder AddPositionedLine(double x1Pt, double y1Pt, double x2Pt, double y2Pt, string? colorHex = null, double widthPt = 1.5, bool endArrow = false)
    {
        string resolved = string.IsNullOrWhiteSpace(colorHex)
            ? (Theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary)
            : DocumentColor.NormalizeHex(colorHex);
        PositionedLines.Add(new PdfPositionedLineItem(x1Pt, y1Pt, x2Pt, y2Pt, resolved, Math.Max(0.25, widthPt), endArrow));
        return this;
    }

    internal PdfPageBuilder AddPositionedRichText(
        double xPt, double yPt, double widthPt, double heightPt,
        IReadOnlyList<PdfRichParagraph> paragraphs,
        VerticalAlignment verticalAlignment = VerticalAlignment.Top,
        double padLeftPt = 4.0, double padRightPt = 4.0, double padTopPt = 3.0, double padBottomPt = 3.0,
        double fontScale = 1.0)
    {
        if (paragraphs.Count > 0)
        {
            PositionedRichTexts.Add(new PdfPositionedRichTextItem(
                xPt, yPt, widthPt, heightPt, paragraphs, verticalAlignment,
                Math.Max(0.0, padLeftPt), Math.Max(0.0, padRightPt),
                Math.Max(0.0, padTopPt), Math.Max(0.0, padBottomPt),
                Math.Clamp(fontScale, 0.35, 1.0)));
        }

        return this;
    }

    /// <summary>Performs the add positioned text operation.</summary>
    public PdfPageBuilder AddPositionedText(double xPt, double yPt, double widthPt, double heightPt, string text, double fontSizePt = 12.0, bool bold = false, string? colorHex = null, TextAlignment alignment = TextAlignment.Left, VerticalAlignment verticalAlignment = VerticalAlignment.Top, string? fillHex = null, string? borderHex = null)
    {
        string defaultText = Theme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary;
        PositionedTexts.Add(new PdfPositionedTextItem(xPt, yPt, widthPt, heightPt, text ?? string.Empty, Math.Max(4.0, fontSizePt), bold,
            string.IsNullOrWhiteSpace(colorHex) ? defaultText : DocumentColor.NormalizeHex(colorHex),
            alignment, verticalAlignment,
            string.IsNullOrWhiteSpace(fillHex) ? null : DocumentColor.NormalizeHex(fillHex),
            string.IsNullOrWhiteSpace(borderHex) ? null : DocumentColor.NormalizeHex(borderHex)));
        return this;
    }

    /// <summary>Adds an explicitly positioned image to this page.</summary>
    public PdfPageBuilder AddPositionedImage(double xPt, double yPt, double widthPt, double heightPt, byte[] imageBytes, double opacity = 1.0) =>
        AddPositionedImage(xPt, yPt, widthPt, heightPt, imageBytes, opacity, effects: null);

    /// <summary>Adds an explicitly positioned image with optional blending and visual effects to this page.</summary>
    public PdfPageBuilder AddPositionedImage(double xPt, double yPt, double widthPt, double heightPt, byte[] imageBytes, double opacity, DocumentImageEffectOptions? effects)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        (byte[] finalBytes, OoxmlImageInfo info, double effOpacity) = PreparePdfImagePayload(imageBytes, effects);
        double combinedOpacity = Math.Clamp(opacity * effOpacity, 0.05, 1.0);
        PositionedImages.Add(new PdfPositionedImageItem(xPt, yPt, widthPt, heightPt, finalBytes, info, combinedOpacity));
        return this;
    }

    internal static (byte[] Bytes, OoxmlImageInfo Info, double Opacity) PreparePdfImagePayload(byte[] rawBytes, DocumentImageEffectOptions? effects)
    {
        byte[] finalBytes = rawBytes;
        double opacity = 1.0;
        if (effects is { HasAnyEffect: true })
        {
            DocumentImageEffectOptions eff = effects.ResolveEffective();
            bool rasterProcessed = DocumentImageEffectProcessor.IsRasterEffectProcessed(rawBytes, eff);
            if (rasterProcessed)
            {
                finalBytes = DocumentImageEffectProcessor.Apply(rawBytes, eff);
            }
            else if (eff.Opacity < 0.9999)
            {
                opacity = eff.Opacity;
            }
        }

        return (finalBytes, OoxmlImageHelper.Inspect(finalBytes), opacity);
    }

    /// <summary>Performs the add positioned chart operation.</summary>
    public PdfPageBuilder AddPositionedChart(double xPt, double yPt, double widthPt, double heightPt, ChartBuilder chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        PositionedCharts.Add(new PdfPositionedChartItem(xPt, yPt, widthPt, heightPt, chart));
        return this;
    }

    /// <summary>Adds an explicitly positioned pure-PDF flow table to this page.</summary>
    public PdfPageBuilder AddPositionedFlowTable(double xPt, double yPt, double widthPt, double heightPt, PdfTableBuilder table)
    {
        ArgumentNullException.ThrowIfNull(table);
        PositionedTables.Add(new PdfPositionedTableItem(xPt, yPt, widthPt, heightPt, table));
        return this;
    }

    internal PdfPageBuilder AddPositionedTableWithRowHeights(double xPt, double yPt, double widthPt, double heightPt, PdfTableBuilder table, double[]? explicitRowHeightsPt)
    {
        ArgumentNullException.ThrowIfNull(table);
        PositionedTables.Add(new PdfPositionedTableItem(xPt, yPt, widthPt, heightPt, table, explicitRowHeightsPt));
        return this;
    }

    /// <summary>Performs the add text field operation.</summary>
    public PdfPageBuilder AddTextField(string name, string? label = null, string? defaultValue = null, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.Text, label, defaultValue, 220.0, 22.0, null, configure)); return this; }

    /// <summary>Performs the add text field operation.</summary>
    public PdfPageBuilder AddTextField(string name, double xPt, double yPt, double widthPt, double heightPt, string? defaultValue = null, Action<PdfFormFieldBuilder>? configure = null)
    { PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.Text, xPt, yPt, widthPt, heightPt, defaultValue, null, null, configure)); return this; }

    /// <summary>Performs the add multiline text field operation.</summary>
    public PdfPageBuilder AddMultilineTextField(string name, string? label = null, string? defaultValue = null, double heightPt = 72.0, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.MultilineText, label, defaultValue, 300.0, heightPt, null, configure)); return this; }

    /// <summary>Performs the add multiline text field operation.</summary>
    public PdfPageBuilder AddMultilineTextField(string name, double xPt, double yPt, double widthPt, double heightPt, string? defaultValue = null, Action<PdfFormFieldBuilder>? configure = null)
    { PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.MultilineText, xPt, yPt, widthPt, heightPt, defaultValue, null, null, configure)); return this; }

    /// <summary>Performs the add check box operation.</summary>
    public PdfPageBuilder AddCheckBox(string name, string? label = null, bool isChecked = false, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.Checkbox, label, isChecked ? "Yes" : "Off", 14.0, 14.0, null, configure)); return this; }

    /// <summary>Performs the add check box operation.</summary>
    public PdfPageBuilder AddCheckBox(string name, double xPt, double yPt, double sizePt = 14.0, bool isChecked = false, Action<PdfFormFieldBuilder>? configure = null)
    { PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.Checkbox, xPt, yPt, sizePt, sizePt, isChecked ? "Yes" : "Off", null, null, configure)); return this; }

    /// <summary>Performs the add radio group operation.</summary>
    public PdfPageBuilder AddRadioGroup(string name, string? label, IEnumerable<PdfFormOption> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.RadioGroup, label, selectedValue, 260.0, 20.0, PdfFormFieldFactory.CopyOptions(options), configure)); return this; }

    /// <summary>Performs the add radio group operation.</summary>
    public PdfPageBuilder AddRadioGroup(string name, IEnumerable<PdfRadioOptionPlacement> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<PdfRadioOptionPlacement> list = [.. options];
        List<PdfFormOption> opts = [];
        foreach (PdfRadioOptionPlacement p in list) opts.Add(new PdfFormOption(p.Value, p.DisplayLabel));
        PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.RadioGroup, 0, 0, 14, 14, selectedValue, opts, list, configure));
        return this;
    }

    /// <summary>Performs the add combo box operation.</summary>
    public PdfPageBuilder AddComboBox(string name, string? label, IEnumerable<PdfFormOption> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.ComboBox, label, selectedValue, 220.0, 22.0, PdfFormFieldFactory.CopyOptions(options), configure)); return this; }

    /// <summary>Performs the add combo box operation.</summary>
    public PdfPageBuilder AddComboBox(string name, string? label, IEnumerable<string> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null) =>
        AddComboBox(name, label, PdfFormFieldFactory.ToOptions(options), selectedValue, configure);

    /// <summary>Performs the add combo box operation.</summary>
    public PdfPageBuilder AddComboBox(string name, double xPt, double yPt, double widthPt, double heightPt, IEnumerable<PdfFormOption> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null)
    { PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.ComboBox, xPt, yPt, widthPt, heightPt, selectedValue, PdfFormFieldFactory.CopyOptions(options), null, configure)); return this; }

    /// <summary>Performs the add list box operation.</summary>
    public PdfPageBuilder AddListBox(string name, string? label, IEnumerable<PdfFormOption> options, string? selectedValue = null, double heightPt = 64.0, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.ListBox, label, selectedValue, 220.0, heightPt, PdfFormFieldFactory.CopyOptions(options), configure)); return this; }

    /// <summary>Performs the add list box operation.</summary>
    public PdfPageBuilder AddListBox(string name, string? label, IEnumerable<string> options, string? selectedValue = null, double heightPt = 64.0, Action<PdfFormFieldBuilder>? configure = null) =>
        AddListBox(name, label, PdfFormFieldFactory.ToOptions(options), selectedValue, heightPt, configure);

    /// <summary>Performs the add list box operation.</summary>
    public PdfPageBuilder AddListBox(string name, double xPt, double yPt, double widthPt, double heightPt, IEnumerable<PdfFormOption> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null)
    { PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.ListBox, xPt, yPt, widthPt, heightPt, selectedValue, PdfFormFieldFactory.CopyOptions(options), null, configure)); return this; }

    /// <summary>Performs the add push button operation.</summary>
    public PdfPageBuilder AddPushButton(string name, string caption, double widthPt = 110.0, double heightPt = 24.0, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.PushButton, null, caption, widthPt, heightPt, null, configure)); return this; }

    /// <summary>Performs the add push button operation.</summary>
    public PdfPageBuilder AddPushButton(string name, double xPt, double yPt, double widthPt, double heightPt, string caption, Action<PdfFormFieldBuilder>? configure = null)
    { PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.PushButton, xPt, yPt, widthPt, heightPt, caption, null, null, configure)); return this; }

    /// <summary>Performs the add signature field operation.</summary>
    public PdfPageBuilder AddSignatureField(string name, string? label = null, double widthPt = 200.0, double heightPt = 48.0, Action<PdfFormFieldBuilder>? configure = null)
    { Blocks.Add(PdfFormFieldFactory.CreateFlow(name, PdfFormFieldKind.Signature, label, null, widthPt, heightPt, null, configure)); return this; }

    /// <summary>Performs the add signature field operation.</summary>
    public PdfPageBuilder AddSignatureField(string name, double xPt, double yPt, double widthPt, double heightPt, Action<PdfFormFieldBuilder>? configure = null)
    { PositionedFormFields.Add(PdfFormFieldFactory.CreatePositioned(name, PdfFormFieldKind.Signature, xPt, yPt, widthPt, heightPt, null, null, null, configure)); return this; }

    private static void ApplyThemeToPdfTable(PdfTableBuilder tbl, OoxmlTheme theme)
    {
        OoxmlThemeColors c = theme.Colors;
        for (int r = 0; r < tbl.Rows.Count; r++)
        {
            PdfTableRowBuilder row = tbl.Rows[r];
            string? defaultFill = tbl.Preset switch
            {
                WordTablePreset.HeaderAccent => row.IsHeader ? c.Primary : (r % 2 == 1 ? c.Subtle : null),
                WordTablePreset.FluentCard => row.IsHeader ? c.PrimaryTint : (r % 2 == 0 ? c.Card : c.Subtle),
                WordTablePreset.Striped => row.IsHeader ? c.CodeBackground : (r % 2 == 1 ? c.Subtle : null),
                _ => row.IsHeader ? c.CodeBackground : null
            };
            string defaultText = row.IsHeader && tbl.Preset == WordTablePreset.HeaderAccent ? c.TextOnPrimary : c.TextPrimary;
            foreach (PdfTableCellBuilder cell in row.Cells)
            {
                if (cell.ShadingHex is null && row.RowShadingHex is null && defaultFill is not null) cell.Shading(defaultFill);
                if (cell.TextColorHex is null) cell.Color(defaultText);
                if (cell.BorderColorHex is null) cell.Borders(c.StrokeSubtle);
            }
        }
    }
}
