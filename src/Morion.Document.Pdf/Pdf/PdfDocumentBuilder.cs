using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Styling;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed fluent PDF 1.7 / 2.0 document builder with TrueType subset font embedding,
/// CJK UTF-16BE + WinAnsi fonts, interactive AcroForms, XRef/Object streams, images, charts, tables, and watermarks.
/// </summary>
public sealed partial class PdfDocumentBuilder
{
    private readonly List<PdfPageBuilder> _pages = [];
    private PdfPageBuilder? _defaultFlowPage;

    internal PdfVersion PdfVersionValue { get; private set; } = PdfVersion.Pdf17;
    internal bool UseXrefStreamValue { get; private set; } = true;
    internal bool UseObjectStreamsValue { get; private set; } = true;
    internal byte[]? EmbeddedFontBytes { get; private set; }
    internal bool AutoSystemFontEmbedding { get; private set; } = true;
    internal OoxmlTheme? Theme { get; private set; }
    internal OoxmlThemeColors? ThemeColors => Theme?.Colors;
    internal DocumentMetadata Metadata { get; } = new();
    internal PdfPageSize DefaultPageSize { get; private set; } = PdfPageSize.A4Portrait;
    internal PdfMargins DefaultMargins { get; } = new();
    internal DocumentWatermarkOptions? DefaultWatermarkOptions { get; private set; }
    internal DocumentBackgroundOptions? DefaultBackgroundOptions { get; private set; }
    internal string? HeaderText { get; private set; }
    internal TextAlignment HeaderAlignment { get; private set; } = TextAlignment.Right;
    internal string? FooterText { get; private set; }
    internal TextAlignment FooterAlignment { get; private set; } = TextAlignment.Center;
    internal bool FooterIncludePageNumbers { get; private set; } = true;
    internal PdfWritingDirection WritingDirectionValue { get; private set; } = PdfWritingDirection.HorizontalLeftToRight;
    internal IReadOnlyList<PdfPageBuilder> Pages => _pages;

    /// <summary>Applies a built-in preset name or external JSON theme file to the PDF builder.</summary>
    public PdfDocumentBuilder WithTheme(string presetNameOrFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetNameOrFilePath);
        OoxmlTheme theme;
        if (OoxmlThemePresets.TryGetByName(presetNameOrFilePath, out OoxmlTheme? preset))
        {
            theme = preset;
        }
        else if (File.Exists(presetNameOrFilePath))
        {
            string ext = Path.GetExtension(presetNameOrFilePath);
            if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
            {
                theme = OoxmlTheme.FromJson(File.ReadAllText(presetNameOrFilePath));
            }
            else if (OoxmlTheme.PackageCodec is { } codec)
            {
                theme = codec.Load(presetNameOrFilePath);
            }
            else
            {
                throw new NotSupportedException(
                    $"Loading non-JSON theme file '{presetNameOrFilePath}' requires Morion.Document.OoxmlCommon. Call WithTheme(OoxmlTheme.Load(path)) or OoxmlThemePackageExtensions.EnsureRegistered() before loading non-JSON theme files.");
            }
        }
        else
        {
            theme = OoxmlTheme.FromPreset(presetNameOrFilePath);
        }
        return WithTheme(theme);
    }

    /// <summary>Applies a strongly-typed <see cref="OoxmlTheme"/> to the PDF builder.</summary>
    public PdfDocumentBuilder WithTheme(OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        Theme = theme;
        if (_defaultFlowPage is not null) _defaultFlowPage.Theme = theme;
        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultPageBackgroundHex) && DefaultBackgroundOptions is null)
            WithBackgroundColor(theme.Styles.DefaultPageBackgroundHex);
        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultWatermarkText) && DefaultWatermarkOptions is null)
            WithWatermark(theme.Styles.DefaultWatermarkText, w => w
                .Color(theme.Styles.DefaultWatermarkColorHex)
                .Font(theme.Typography.EastAsiaFont)
                .Opacity(theme.Styles.DefaultWatermarkOpacity)
                .Rotation(theme.Styles.DefaultWatermarkRotation));
        return this;
    }

    /// <summary>Sets the output PDF specification version.</summary>
    public PdfDocumentBuilder WithPdfVersion(PdfVersion version)
    {
        PdfVersionValue = version;
        if (version == PdfVersion.Pdf20)
        {
            UseXrefStreamValue = true;
        }
        else if (version == PdfVersion.Pdf14)
        {
            UseXrefStreamValue = false;
            UseObjectStreamsValue = false;
        }
        return this;
    }
    /// <summary>Enables or disables compressed cross-reference streams.</summary>
    public PdfDocumentBuilder UseXrefStream(bool enable = true) { UseXrefStreamValue = PdfVersionValue == PdfVersion.Pdf20 || enable; return this; }
    /// <summary>Enables or disables compressed object streams.</summary>
    public PdfDocumentBuilder UseObjectStreams(bool enable = true) { UseObjectStreamsValue = enable; return this; }
    /// <summary>Embeds a TrueType or OpenType font file from disk into the PDF.</summary>
    public PdfDocumentBuilder WithEmbeddedFont(string path) { ArgumentException.ThrowIfNullOrWhiteSpace(path); EmbeddedFontBytes = File.ReadAllBytes(path); return this; }
    /// <summary>Embeds a TrueType or OpenType font byte payload into the PDF.</summary>
    public PdfDocumentBuilder WithEmbeddedFont(byte[] ttfBytes) { ArgumentNullException.ThrowIfNull(ttfBytes); if (ttfBytes.Length == 0) throw new ArgumentException("Font bytes cannot be empty.", nameof(ttfBytes)); EmbeddedFontBytes = ttfBytes; return this; }
    /// <summary>Enables or disables automatic system font fallback embedding for Unicode glyphs.</summary>
    public PdfDocumentBuilder WithAutoSystemFontEmbedding(bool enable = true) { AutoSystemFontEmbedding = enable; return this; }
    /// <summary>Configures document metadata properties.</summary>
    public PdfDocumentBuilder WithMetadata(Action<DocumentMetadata> configure) { ArgumentNullException.ThrowIfNull(configure); configure(Metadata); return this; }
    /// <summary>Sets the default page size for flow pages.</summary>
    public PdfDocumentBuilder WithPageSize(PdfPageSize size) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.WidthPt); ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.HeightPt); DefaultPageSize = size; return this; }
    /// <summary>Sets the default page size using a standard preset.</summary>
    public PdfDocumentBuilder WithPageSize(PdfPagePreset preset) => WithPageSize(PdfPageSize.FromPreset(preset));
    /// <summary>Sets uniform page margins in PDF points.</summary>
    public PdfDocumentBuilder WithMargins(double allPt) { DefaultMargins.All(allPt); return this; }
    /// <summary>Sets individual top, right, bottom, and left page margins in PDF points.</summary>
    public PdfDocumentBuilder WithMargins(double topPt, double rightPt, double bottomPt, double leftPt) { DefaultMargins.Set(topPt, rightPt, bottomPt, leftPt); return this; }
    /// <summary>Configures a text watermark across generated pages.</summary>
    public PdfDocumentBuilder WithWatermark(string text, Action<DocumentWatermarkOptions>? configure = null) { DefaultWatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure); return this; }
    /// <summary>Configures an image watermark across generated pages.</summary>
    public PdfDocumentBuilder WithImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null) { DefaultWatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure); return this; }
    /// <summary>Sets a solid page background color.</summary>
    public PdfDocumentBuilder WithBackgroundColor(string hex) { DefaultBackgroundOptions = new DocumentBackgroundOptions { ColorHex = DocumentColor.NormalizeHex(hex) }; return this; }
    /// <summary>Sets a linear gradient page background.</summary>
    public PdfDocumentBuilder WithBackgroundGradient(string startHex, string endHex, double angleDegrees = 135.0) { DefaultBackgroundOptions = DocumentBackgroundOptions.CreateGradient(startHex, endHex, angleDegrees); return this; }
    /// <summary>Sets an image page background.</summary>
    public PdfDocumentBuilder WithBackgroundImage(byte[] imageBytes, double opacity = 1.0) { DefaultBackgroundOptions = DocumentBackgroundOptions.CreateImage(imageBytes, opacity); return this; }
    /// <summary>Configures the running header text and alignment.</summary>
    public PdfDocumentBuilder WithHeader(string text, TextAlignment alignment = TextAlignment.Right) { HeaderText = text ?? string.Empty; HeaderAlignment = alignment; return this; }
    /// <summary>Configures the running footer text, alignment, and automatic page numbering.</summary>
    public PdfDocumentBuilder WithFooter(string text, TextAlignment alignment = TextAlignment.Center, bool includePageNumbers = true) { FooterText = text ?? string.Empty; FooterAlignment = alignment; FooterIncludePageNumbers = includePageNumbers; return this; }
    /// <summary>Sets the document-wide flow writing direction.</summary>
    public PdfDocumentBuilder WithWritingDirection(PdfWritingDirection direction) { WritingDirectionValue = direction; return this; }

    /// <summary>Adds an explicit page to the PDF document and invokes the configuration callback.</summary>
    public PdfDocumentBuilder AddPage(PdfPageSize? pageSize = null, Action<PdfPageBuilder>? configure = null)
    {
        var page = new PdfPageBuilder(pageSize) { Theme = Theme };
        configure?.Invoke(page);
        _pages.Add(page);
        _defaultFlowPage = page;
        return this;
    }

    /// <summary>Adds a heading block to the active flow page.</summary>
    public PdfDocumentBuilder AddHeading(string text, int level = 1, string? colorHex = null) { EnsureFlowPage().AddHeading(text, level, colorHex); return this; }
    /// <summary>Adds a heading block with explicit right-to-left ordering to the active flow page.</summary>
    public PdfDocumentBuilder AddHeading(string text, int level, string? colorHex, bool rightToLeft) { EnsureFlowPage().AddHeading(text, level, colorHex, rightToLeft); return this; }
    internal PdfDocumentBuilder AddTocBlock(PdfTocBlock block) { EnsureFlowPage().AddTocBlock(block); return this; }
    /// <summary>Adds a plain text paragraph to the active flow page.</summary>
    public PdfDocumentBuilder AddParagraph(string text) { EnsureFlowPage().AddParagraph(text); return this; }
    /// <summary>Adds a styled text paragraph to the active flow page.</summary>
    public PdfDocumentBuilder AddParagraph(string text, double fontSizePt = 10.5, bool bold = false, string? colorHex = null, TextAlignment alignment = TextAlignment.Left, bool monospace = false) { EnsureFlowPage().AddParagraph(text, fontSizePt, bold, colorHex, alignment, monospace); return this; }
    /// <summary>Adds a configured rich paragraph block to the active flow page.</summary>
    public PdfDocumentBuilder AddParagraph(Action<PdfParagraphBlock> configure) { EnsureFlowPage().AddParagraph(configure); return this; }
    /// <summary>Adds a themed callout box to the active flow page.</summary>
    public PdfDocumentBuilder AddCallout(string title, string text, string? accentHex = null, string? fillHex = null) { EnsureFlowPage().AddCallout(title, text, accentHex, fillHex); return this; }
    /// <summary>Adds a bullet list with default font sizing.</summary>
    public PdfDocumentBuilder AddBulletList(IEnumerable<string> items) { EnsureFlowPage().AddBulletList(items); return this; }
    /// <summary>Adds a bullet list with custom font size in points.</summary>
    public PdfDocumentBuilder AddBulletList(IEnumerable<string> items, double fontSizePt = 10.5) { EnsureFlowPage().AddBulletList(items, fontSizePt); return this; }
    /// <summary>Adds a configured pure-PDF flow table to the active flow page.</summary>
    public PdfDocumentBuilder AddFlowTable(Action<PdfTableBuilder> configure) { EnsureFlowPage().AddFlowTable(configure); return this; }
    /// <summary>Adds a pre-built pure-PDF flow table to the active flow page.</summary>
    public PdfDocumentBuilder AddFlowTable(PdfTableBuilder table) { EnsureFlowPage().AddFlowTable(table); return this; }
    /// <summary>Adds a table from headers and rows.</summary>
    public PdfDocumentBuilder AddTable(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows) { EnsureFlowPage().AddTable(headers, rows); return this; }
    /// <summary>Adds a themed table from headers, rows, and preset.</summary>
    public PdfDocumentBuilder AddTable(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, WordTablePreset preset = WordTablePreset.FluentCard) { EnsureFlowPage().AddTable(headers, rows, preset); return this; }
    /// <summary>Adds an image from raw bytes to the flow page.</summary>
    public PdfDocumentBuilder AddImage(byte[] imageBytes, double? maxWidthPt = null, double? maxHeightPt = null, TextAlignment alignment = TextAlignment.Left) { EnsureFlowPage().AddImage(imageBytes, maxWidthPt, maxHeightPt, alignment); return this; }

    /// <summary>Adds an image from raw bytes with optional blending and visual effects to the flow page.</summary>
    public PdfDocumentBuilder AddImage(byte[] imageBytes, double? maxWidthPt, double? maxHeightPt, TextAlignment alignment, DocumentImageEffectOptions? effects) { EnsureFlowPage().AddImage(imageBytes, maxWidthPt, maxHeightPt, alignment, effects); return this; }

    /// <summary>Adds an image loaded from disk to the flow page.</summary>
    public PdfDocumentBuilder AddImage(string imagePath, double? maxWidthPt = null, double? maxHeightPt = null, TextAlignment alignment = TextAlignment.Left) { EnsureFlowPage().AddImage(imagePath, maxWidthPt, maxHeightPt, alignment); return this; }

    /// <summary>Adds an image loaded from disk with optional blending and visual effects to the flow page.</summary>
    public PdfDocumentBuilder AddImage(string imagePath, double? maxWidthPt, double? maxHeightPt, TextAlignment alignment, DocumentImageEffectOptions? effects) { EnsureFlowPage().AddImage(imagePath, maxWidthPt, maxHeightPt, alignment, effects); return this; }
    /// <summary>Adds a vector chart to the flow page.</summary>
    public PdfDocumentBuilder AddChart(Action<ChartBuilder> configure, double widthPt = 460.0, double heightPt = 230.0) { EnsureFlowPage().AddChart(configure, widthPt, heightPt); return this; }
    /// <summary>Adds a pre-configured vector chart to the flow page.</summary>
    public PdfDocumentBuilder AddChart(ChartBuilder chart, double widthPt = 460.0, double heightPt = 230.0) { EnsureFlowPage().AddChart(chart, widthPt, heightPt); return this; }
    /// <summary>Adds a horizontal divider rule.</summary>
    public PdfDocumentBuilder AddHorizontalRule(string? colorHex = null, double thicknessPt = 0.75) { EnsureFlowPage().AddHorizontalRule(colorHex, thicknessPt); return this; }
    /// <summary>Adds vertical spacing in points.</summary>
    public PdfDocumentBuilder AddSpacer(double heightPt = 10.0) { EnsureFlowPage().AddSpacer(heightPt); return this; }
    /// <summary>Inserts a hard page break.</summary>
    public PdfDocumentBuilder AddPageBreak() { EnsureFlowPage().AddPageBreak(); return this; }
    /// <summary>Adds a 2D mathematical equation rendered natively in PDF vectors.</summary>
    public PdfDocumentBuilder AddEquation(string latex, Action<MathEquationOptionsBuilder>? configure = null) { EnsureFlowPage().AddEquation(latex, configure); return this; }
    /// <summary>Adds an interactive single-line text form field.</summary>
    public PdfDocumentBuilder AddTextField(string name, string? label = null, string? defaultValue = null, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddTextField(name, label, defaultValue, configure); return this; }
    /// <summary>Adds an interactive multiline text form field.</summary>
    public PdfDocumentBuilder AddMultilineTextField(string name, string? label = null, string? defaultValue = null, double heightPt = 72.0, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddMultilineTextField(name, label, defaultValue, heightPt, configure); return this; }
    /// <summary>Adds an interactive check box form field.</summary>
    public PdfDocumentBuilder AddCheckBox(string name, string? label = null, bool isChecked = false, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddCheckBox(name, label, isChecked, configure); return this; }
    /// <summary>Adds an interactive radio button group.</summary>
    public PdfDocumentBuilder AddRadioGroup(string name, string? label, IEnumerable<PdfFormOption> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddRadioGroup(name, label, options, selectedValue, configure); return this; }
    /// <summary>Adds an interactive combo box drop-down field.</summary>
    public PdfDocumentBuilder AddComboBox(string name, string? label, IEnumerable<PdfFormOption> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddComboBox(name, label, options, selectedValue, configure); return this; }
    /// <summary>Adds an interactive combo box drop-down field from string labels.</summary>
    public PdfDocumentBuilder AddComboBox(string name, string? label, IEnumerable<string> options, string? selectedValue = null, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddComboBox(name, label, options, selectedValue, configure); return this; }
    /// <summary>Adds an interactive list box selection field.</summary>
    public PdfDocumentBuilder AddListBox(string name, string? label, IEnumerable<PdfFormOption> options, string? selectedValue = null, double heightPt = 64.0, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddListBox(name, label, options, selectedValue, heightPt, configure); return this; }
    /// <summary>Adds an interactive list box selection field from string labels.</summary>
    public PdfDocumentBuilder AddListBox(string name, string? label, IEnumerable<string> options, string? selectedValue = null, double heightPt = 64.0, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddListBox(name, label, options, selectedValue, heightPt, configure); return this; }
    /// <summary>Adds an interactive push button form field.</summary>
    public PdfDocumentBuilder AddPushButton(string name, string caption, double widthPt = 110.0, double heightPt = 24.0, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddPushButton(name, caption, widthPt, heightPt, configure); return this; }
    /// <summary>Adds an empty digital signature form field.</summary>
    public PdfDocumentBuilder AddSignatureField(string name, string? label = null, double widthPt = 200.0, double heightPt = 48.0, Action<PdfFormFieldBuilder>? configure = null) { EnsureFlowPage().AddSignatureField(name, label, widthPt, heightPt, configure); return this; }

    /// <summary>Serializes the built PDF document to raw PDF bytes.</summary>
    public byte[] ToBytes() => PdfWriterEngine.Write(this);

    /// <summary>Writes the built PDF document to disk at <paramref name="outputPath"/>.</summary>
    public void Save(string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        string full = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(full, ToBytes());
    }

    /// <summary>Writes the built PDF document to the target writable stream.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    private PdfPageBuilder EnsureFlowPage() => _defaultFlowPage ??= CreateAndRegisterFlowPage();

    private PdfPageBuilder CreateAndRegisterFlowPage()
    {
        var page = new PdfPageBuilder(null) { Theme = Theme };
        _pages.Add(page);
        return page;
    }
}
