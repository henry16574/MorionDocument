using System;
using System.IO;
using System.Text;
using Morion.Document.Charts;
using Morion.Document.Styling;

namespace Morion.Document.Word;

public sealed partial class WordDocumentBuilder
{
    private const string WordTemplateMainContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.template.main+xml";

    /// <summary>
    /// Applies a unified <see cref="OoxmlTheme"/> to fonts, heading/link/table/callout colors,
    /// margins, header/footer, watermark, and page background defaults.
    /// </summary>
    public WordDocumentBuilder WithTheme(OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        Theme = theme;

        DefaultEastAsiaFont = theme.Typography.EastAsiaFont;
        DefaultAsciiFont = theme.Typography.BodyFont;
        DefaultFontSizePt = double.IsFinite(theme.Typography.BodySizePt) && theme.Typography.BodySizePt > 0 ? theme.Typography.BodySizePt : 10.5;
        DefaultTextColorHex = theme.Colors.TextPrimary;

        if (theme.Styles.WordMarginInches > 0 &&
            Math.Abs(PageSetup.MarginTopInches - 0.85) < 1e-6 &&
            Math.Abs(PageSetup.MarginRightInches - 0.85) < 1e-6 &&
            Math.Abs(PageSetup.MarginBottomInches - 0.85) < 1e-6 &&
            Math.Abs(PageSetup.MarginLeftInches - 0.85) < 1e-6)
        {
            PageSetup.MarginsInches(theme.Styles.WordMarginInches);
        }

        if (HeaderParagraph is null && !string.IsNullOrWhiteSpace(theme.Styles.WordHeaderText))
        {
            WithHeader(theme.Styles.WordHeaderText);
        }

        if (FooterParagraph is null && !string.IsNullOrWhiteSpace(theme.Styles.WordFooterText))
        {
            WithFooter(theme.Styles.WordFooterText, includePageNumbers: theme.Styles.WordIncludePageNumbers);
        }

        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultWatermarkText) && WatermarkOptions is null)
        {
            WithWatermark(theme.Styles.DefaultWatermarkText, w => w
                .Color(theme.Styles.DefaultWatermarkColorHex)
                .Font(theme.Typography.EastAsiaFont)
                .Opacity(theme.Styles.DefaultWatermarkOpacity)
                .Rotation(theme.Styles.DefaultWatermarkRotation));
        }

        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultPageBackgroundHex) && BackgroundOptions is null)
        {
            WithBackgroundColor(theme.Styles.DefaultPageBackgroundHex);
        }

        return this;
    }

    /// <summary>
    /// Applies a built-in theme preset name or loads a theme file (<c>.json</c>, <c>.thmx</c>, <c>.xml</c>, or Office package).
    /// </summary>
    public WordDocumentBuilder WithTheme(string presetNameOrFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetNameOrFilePath);
        OoxmlTheme theme = OoxmlThemePresets.TryGetByName(presetNameOrFilePath, out OoxmlTheme? preset)
            ? preset
            : File.Exists(presetNameOrFilePath)
                ? OoxmlTheme.Load(presetNameOrFilePath)
                : OoxmlTheme.FromPreset(presetNameOrFilePath);
        return WithTheme(theme);
    }

    /// <summary>
    /// Builds and applies a custom <see cref="OoxmlTheme"/> via <see cref="OoxmlThemeBuilder"/>.
    /// </summary>
    public WordDocumentBuilder WithTheme(Action<OoxmlThemeBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new OoxmlThemeBuilder();
        configure(builder);
        return WithTheme(builder.Build());
    }

    /// <summary>
    /// Serializes the document as a WordprocessingML template (<c>.dotx</c>) byte array.
    /// </summary>
    public byte[] ToTemplateBytes() =>
        WordXmlWriter.BuildPackage(this, WordTemplateMainContentType);

    /// <summary>
    /// Saves the document as a WordprocessingML template (<c>.dotx</c>) file.
    /// </summary>
    public void SaveAsTemplate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using FileStream fs = File.Create(path);
        SaveAsTemplate(fs);
    }

    /// <summary>
    /// Writes the document as a WordprocessingML template (<c>.dotx</c>) to a stream.
    /// </summary>
    public void SaveAsTemplate(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToTemplateBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// Converts the document into Microsoft Word Flat OPC XML (<c>&lt;pkg:package&gt;</c>).
    /// </summary>
    public string ToFlatOpcXml() =>
        FlatOpcXmlConverter.ToFlatOpcXml(ToBytes(), OoxmlDocumentKind.Word);

    /// <summary>
    /// Saves the document as Microsoft Word Flat OPC XML (<c>.xml</c>).
    /// </summary>
    public void SaveAsFlatOpcXml(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(path, ToFlatOpcXml(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
    /// <summary>
    /// Inserts an automatic Table of Contents field block (<c>TOC</c>) and enables field updates on open.
    /// </summary>
    public WordDocumentBuilder AddTableOfContents(string title = "目錄", int maxLevel = 3)
        => AddTableOfContents(title, maxLevel, showPageNumbers: true, useDottedLeader: true, WordTocDisplayMode.IndexOnly, staticItems: null);

    /// <summary>
    /// Inserts a Table of Contents block supporting both index-only heading scanning and static content entries.
    /// </summary>
    public WordDocumentBuilder AddTableOfContents(
        string title,
        int maxLevel,
        bool showPageNumbers,
        bool useDottedLeader = true,
        WordTocDisplayMode displayMode = WordTocDisplayMode.IndexOnly,
        System.Collections.Generic.IEnumerable<WordTocStaticItem>? staticItems = null)
    {
        int clampedLevel = Math.Clamp(maxLevel, 1, 9);
        if (!Enum.IsDefined(displayMode))
        {
            throw new ArgumentOutOfRangeException(nameof(displayMode), displayMode, "Unsupported WordTocDisplayMode.");
        }

        WordTocStaticItem[]? frozenItems = staticItems is null ? null : [.. staticItems];
        Blocks.Add(new WordTocBlock(title ?? string.Empty, clampedLevel, showPageNumbers, useDottedLeader, displayMode, frozenItems));
        return this;
    }

    /// <summary>
    /// Adds a bookmark target paragraph, optionally containing visible text.
    /// </summary>
    public WordDocumentBuilder AddBookmark(string name, string? text = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var p = new WordParagraphBuilder().WithBookmark(name);
        if (!string.IsNullOrEmpty(text))
        {
            p.SpacingAfterPt(6).LineSpacing(1.15).AddText(text);
        }

        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>
    /// Ends the current section with its page setup snapshot and switches the active page setup for subsequent content.
    /// </summary>
    public WordDocumentBuilder AddSectionBreak(
        Action<WordPageSetup> nextSectionSetup,
        WordSectionBreakType breakType = WordSectionBreakType.NextPage)
    {
        ArgumentNullException.ThrowIfNull(nextSectionSetup);
        if (!Enum.IsDefined(breakType))
        {
            throw new ArgumentOutOfRangeException(nameof(breakType), breakType, "Unsupported section break type.");
        }

        WordPageSetup previousSnapshot = WordAdvancedHelper.ClonePageSetup(PageSetup);
        WordSectionHeadersFooters previousHfSnapshot = CurrentSectionHeadersFooters.CloneSnapshot();
        Blocks.Add(new WordSectionBreakBlock(previousSnapshot, breakType, previousHfSnapshot));
        CurrentSectionHeadersFooters = new WordSectionHeadersFooters
        {
            LinkHeaderToPrevious = true,
            LinkFooterToPrevious = true
        };
        nextSectionSetup(PageSetup);
        return this;
    }

    /// <summary>
    /// Embeds a native DrawingML chart (<c>word/charts/chartN.xml</c>) inline within the document body.
    /// </summary>
    public WordDocumentBuilder AddChart(
        Action<ChartBuilder> configure,
        double widthInches = 6.0,
        double heightInches = 3.5,
        TextAlignment align = TextAlignment.Center,
        string? caption = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ValidatePositiveSize(widthInches, nameof(widthInches), "Chart width must be positive.");
        ValidatePositiveSize(heightInches, nameof(heightInches), "Chart height must be positive.");

        var chart = new ChartBuilder();
        if (Theme is not null)
        {
            chart.WithTheme(Theme);
        }

        configure(chart);
        Blocks.Add(new WordChartBlock(chart, widthInches, heightInches, align, caption));
        return this;
    }

    /// <summary>
    /// Configures a diagonal or styled text watermark rendered across all pages via the document header.
    /// </summary>
    public WordDocumentBuilder WithWatermark(string text, Action<DocumentWatermarkOptions>? configure = null)
    {
        WatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure);
        return this;
    }

    /// <summary>
    /// Configures an image watermark rendered behind document content across all pages.
    /// </summary>
    public WordDocumentBuilder WithImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null)
    {
        WatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure);
        return this;
    }

    /// <summary>
    /// Configures an image watermark from a file path rendered behind document content across all pages.
    /// </summary>
    public WordDocumentBuilder WithImageWatermark(string imagePath, Action<DocumentWatermarkOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return WithImageWatermark(File.ReadAllBytes(imagePath), configure);
    }

    /// <summary>
    /// Sets a solid page background color (<c>w:background</c>) and enables background display in document settings.
    /// </summary>
    public WordDocumentBuilder WithBackgroundColor(string hex)
    {
        BackgroundOptions ??= new DocumentBackgroundOptions();
        BackgroundOptions.ColorHex = DocumentColor.NormalizeHex(hex);
        return this;
    }

    /// <summary>
    /// Sets a full-page behind-text background image rendered across all sections.
    /// </summary>
    public WordDocumentBuilder WithBackgroundImage(byte[] imageBytes, double opacity = 1.0)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (!double.IsFinite(opacity))
        {
            throw new ArgumentOutOfRangeException(nameof(opacity), opacity, "Background opacity must be finite.");
        }

        OoxmlImageInfo info = OoxmlImageHelper.Inspect(imageBytes);
        BackgroundOptions ??= new DocumentBackgroundOptions();
        BackgroundOptions.ImageBytes = imageBytes;
        BackgroundOptions.ImageInfo = info;
        BackgroundOptions.Opacity = Math.Clamp(opacity, 0.05, 1.0);
        return this;
    }

    /// <summary>
    /// Sets a full-page behind-text background image from a file path rendered across all sections.
    /// </summary>
    public WordDocumentBuilder WithBackgroundImage(string imagePath, double opacity = 1.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return WithBackgroundImage(File.ReadAllBytes(imagePath), opacity);
    }
}
