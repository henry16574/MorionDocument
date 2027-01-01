using System;
using System.Collections.Generic;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Word;

public sealed partial class WordDocumentBuilder
{
    private List<WordGlossaryEntry>? _glossaryEntries;
    private List<WordDocumentTask>? _documentTasks;
    private List<WordMailMergeRecipient>? _mailMergeRecipients;
    private List<WordEmbeddedFontEntry>? _embeddedFonts;

    internal WordWebSettingsOptions? WebSettingsOptions { get; private set; }
    internal bool EmitStylesWithEffectsPart { get; private set; }
    internal WordCoverPageProperties? CoverPagePropertiesValue { get; private set; }
    internal WordDocumentSettingsOptions? DocumentSettingsOptions { get; private set; }
    internal byte[]? ThumbnailImageBytes { get; private set; }

    internal IReadOnlyList<WordGlossaryEntry> GlossaryEntries =>
        _glossaryEntries is null ? Array.Empty<WordGlossaryEntry>() : _glossaryEntries;

    internal IReadOnlyList<WordDocumentTask> DocumentTasks =>
        _documentTasks is null ? Array.Empty<WordDocumentTask>() : _documentTasks;

    internal IReadOnlyList<WordMailMergeRecipient> MailMergeRecipients =>
        _mailMergeRecipients is null ? Array.Empty<WordMailMergeRecipient>() : _mailMergeRecipients;

    internal IReadOnlyList<WordEmbeddedFontEntry> EmbeddedFonts =>
        _embeddedFonts is null ? Array.Empty<WordEmbeddedFontEntry>() : _embeddedFonts;

    /// <summary>
    /// Adds a Building Block / AutoText entry emitted into <c>word/glossary/document.xml</c> (<c>GlossaryDocumentPart</c>).
    /// </summary>
    public WordDocumentBuilder AddGlossaryEntry(WordGlossaryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _glossaryEntries ??= new List<WordGlossaryEntry>(2);
        _glossaryEntries.Add(entry);
        return this;
    }

    /// <summary>
    /// Adds a plain-text Building Block / AutoText entry into <c>word/glossary/document.xml</c> (<c>GlossaryDocumentPart</c>).
    /// </summary>
    public WordDocumentBuilder AddGlossaryEntry(
        string name,
        string text,
        string category = "General",
        string gallery = "autoTxt",
        string? description = null)
    {
        var entry = new WordGlossaryEntry(name, category, gallery) { Description = description };
        entry.AddParagraph(text ?? string.Empty);
        return AddGlossaryEntry(entry);
    }

    /// <summary>
    /// Adds an offline Office 2021+ task emitted into <c>word/tasks.xml</c> (<c>DocumentTasksPart</c>).
    /// </summary>
    public WordDocumentBuilder AddDocumentTask(WordDocumentTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.PercentComplete.HasValue && task.PercentComplete.Value is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(task), task.PercentComplete, "Task percentComplete must be between 0 and 100.");
        }

        if (task.Priority.HasValue && task.Priority.Value is < 0 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(task), task.Priority, "Task priority must be between 0 and 10.");
        }

        _documentTasks ??= new List<WordDocumentTask>(2);
        _documentTasks.Add(task);
        return this;
    }

    /// <summary>
    /// Configures and adds an offline Office 2021+ task emitted into <c>word/tasks.xml</c> (<c>DocumentTasksPart</c>).
    /// </summary>
    public WordDocumentBuilder AddDocumentTask(Action<WordDocumentTask> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var task = new WordDocumentTask();
        configure(task);
        return AddDocumentTask(task);
    }

    /// <summary>
    /// Configures web layout settings written to <c>word/webSettings.xml</c> (<c>WebSettingsPart</c>).
    /// </summary>
    public WordDocumentBuilder WithWebSettings(Action<WordWebSettingsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        WebSettingsOptions ??= new WordWebSettingsOptions();
        configure(WebSettingsOptions);
        return this;
    }

    /// <summary>
    /// Enables or disables emission of <c>word/stylesWithEffects.xml</c> (<c>StylesWithEffectsPart</c>).
    /// </summary>
    public WordDocumentBuilder WithStylesWithEffects(bool enabled = true)
    {
        EmitStylesWithEffectsPart = enabled;
        return this;
    }

    /// <summary>
    /// Attaches binary printer settings (<c>word/printerSettings/printerSettingsN.bin</c>) to the active section via <c>w:sectPr/w:printerSettings</c>.
    /// </summary>
    public WordDocumentBuilder WithSectionPrinterSettings(byte[] printerSettingsBytes)
    {
        PageSetup.PrinterSettings(printerSettingsBytes);
        return this;
    }

    /// <summary>
    /// Adds a Mail Merge recipient inclusion/exclusion record written to <c>word/recipientData.xml</c> (<c>MailMergeRecipientDataPart</c>).
    /// </summary>
    public WordDocumentBuilder AddMailMergeRecipient(WordMailMergeRecipient recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        _mailMergeRecipients ??= new List<WordMailMergeRecipient>(4);
        _mailMergeRecipients.Add(recipient);
        return this;
    }

    /// <summary>
    /// Adds a Mail Merge recipient record using a UTF-8 unique tag string written to <c>word/recipientData.xml</c>.
    /// </summary>
    public WordDocumentBuilder AddMailMergeRecipient(string uniqueTag, int columnIndex = 0, bool active = true) =>
        AddMailMergeRecipient(new WordMailMergeRecipient(uniqueTag, columnIndex, active));

    /// <summary>
    /// Embeds an obfuscated TrueType/OpenType font (<c>word/fonts/fontN.odttf</c>) per ECMA-376 Part 2 §14.2.7
    /// and links it in <c>word/fontTable.xml</c>.
    /// </summary>
    public WordDocumentBuilder AddEmbeddedFont(WordEmbeddedFontEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        EmitFontTablePart = true;
        _embeddedFonts ??= new List<WordEmbeddedFontEntry>(2);
        _embeddedFonts.Add(entry);
        return this;
    }

    /// <summary>
    /// Embeds an obfuscated TrueType/OpenType font (<c>word/fonts/fontN.odttf</c>) per ECMA-376 Part 2 §14.2.7
    /// and links it in <c>word/fontTable.xml</c>.
    /// </summary>
    public WordDocumentBuilder AddEmbeddedFont(
        string fontName,
        byte[] rawFontBytes,
        WordEmbeddedFontVariant variant = WordEmbeddedFontVariant.Regular,
        Guid? fontKey = null,
        bool subsetted = false) =>
        AddEmbeddedFont(new WordEmbeddedFontEntry(fontName, rawFontBytes, variant, fontKey, subsetted));

    /// <summary>
    /// Configures Word Cover Page Properties Custom XML (<c>http://schemas.microsoft.com/office/2006/coverPageProps</c>).
    /// </summary>
    public WordDocumentBuilder WithCoverPageProperties(Action<WordCoverPageProperties> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        CoverPagePropertiesValue ??= new WordCoverPageProperties();
        configure(CoverPagePropertiesValue);
        return this;
    }

    /// <summary>
    /// Configures rich document settings written to <c>word/settings.xml</c> (zoom, view, trackRevisions, writeProtection, docVars, compat, etc.).
    /// </summary>
    public WordDocumentBuilder WithDocumentSettings(Action<WordDocumentSettingsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        DocumentSettingsOptions ??= new WordDocumentSettingsOptions();
        configure(DocumentSettingsOptions);
        return this;
    }

    /// <summary>
    /// Adds or updates a Word document variable (<c>w:settings/w:docVars/w:docVar</c>).
    /// </summary>
    public WordDocumentBuilder AddDocumentVariable(string name, string value)
    {
        DocumentSettingsOptions ??= new WordDocumentSettingsOptions();
        DocumentSettingsOptions.SetDocumentVariable(name, value);
        return this;
    }

    /// <summary>
    /// Configures write-reservation protection (<c>w:settings/w:writeProtection</c>) using <see cref="OoxmlProtectionCrypto"/>.
    /// </summary>
    public WordDocumentBuilder WithWriteProtection(
        string? password = null,
        bool recommended = true,
        int spinCount = OoxmlProtectionCrypto.DefaultSpinCount)
    {
        DocumentSettingsOptions ??= new WordDocumentSettingsOptions();
        DocumentSettingsOptions.WriteProtection = new WordWriteProtectionOptions
        {
            Recommended = recommended,
            Password = password,
            SpinCount = spinCount
        };
        return this;
    }

    /// <summary>
    /// Attaches an OPC package preview thumbnail (<c>docProps/thumbnail.png</c> or <c>docProps/thumbnail.jpeg</c>).
    /// </summary>
    public WordDocumentBuilder WithThumbnail(byte[] thumbnailImageBytes)
    {
        ArgumentNullException.ThrowIfNull(thumbnailImageBytes);
        if (thumbnailImageBytes.Length == 0)
        {
            throw new ArgumentException("Thumbnail image bytes cannot be empty.", nameof(thumbnailImageBytes));
        }

        ThumbnailImageBytes = (byte[])thumbnailImageBytes.Clone();
        return this;
    }

    /// <summary>
    /// Embeds a native 5-part DrawingML SmartArt diagram (<c>word/diagrams/*</c>) inline within the document body.
    /// </summary>
    public WordDocumentBuilder AddSmartArt(
        Action<SmartArtDiagramModel> configure,
        double widthInches = 6.0,
        double heightInches = 3.5,
        TextAlignment align = TextAlignment.Center,
        string? caption = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var model = new SmartArtDiagramModel();
        configure(model);
        return AddSmartArt(model, widthInches, heightInches, align, caption);
    }

    /// <summary>
    /// Embeds a native 5-part DrawingML SmartArt diagram (<c>word/diagrams/*</c>) inline within the document body.
    /// </summary>
    public WordDocumentBuilder AddSmartArt(
        SmartArtDiagramModel diagram,
        double widthInches = 6.0,
        double heightInches = 3.5,
        TextAlignment align = TextAlignment.Center,
        string? caption = null)
    {
        ArgumentNullException.ThrowIfNull(diagram);
        ValidatePositiveSize(widthInches, nameof(widthInches), "SmartArt width must be positive.");
        ValidatePositiveSize(heightInches, nameof(heightInches), "SmartArt height must be positive.");
        Blocks.Add(new WordSmartArtBlock(diagram, widthInches, heightInches, align, caption));
        return this;
    }

    /// <summary>
    /// Embeds an Office 2016+ DrawingML Extended Chart (<c>word/charts/chartExN.xml</c>, <c>cx:chartSpace</c>) inline within the document body.
    /// </summary>
    public WordDocumentBuilder AddExtendedChart(
        Action<ExtendedChartModel> configure,
        double widthInches = 6.0,
        double heightInches = 3.5,
        TextAlignment align = TextAlignment.Center,
        string? caption = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var model = new ExtendedChartModel();
        configure(model);
        return AddExtendedChart(model, widthInches, heightInches, align, caption);
    }

    /// <summary>
    /// Embeds an Office 2016+ DrawingML Extended Chart (<c>word/charts/chartExN.xml</c>, <c>cx:chartSpace</c>) inline within the document body.
    /// </summary>
    public WordDocumentBuilder AddExtendedChart(
        ExtendedChartModel chart,
        double widthInches = 6.0,
        double heightInches = 3.5,
        TextAlignment align = TextAlignment.Center,
        string? caption = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ValidatePositiveSize(widthInches, nameof(widthInches), "Extended chart width must be positive.");
        ValidatePositiveSize(heightInches, nameof(heightInches), "Extended chart height must be positive.");
        Blocks.Add(new WordExtendedChartBlock(chart, widthInches, heightInches, align, caption));
        return this;
    }

    /// <summary>
    /// Embeds a native DrawingML chart (<c>word/charts/chartN.xml</c>) with optional embedded <c>.xlsx</c> data workbook
    /// (<c>c:externalData</c>), companion style parts, and user shapes.
    /// </summary>
    public WordDocumentBuilder AddChart(
        Action<ChartBuilder> configure,
        double widthInches,
        double heightInches,
        TextAlignment align,
        string? caption,
        bool embedWorkbook)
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
        Blocks.Add(new WordChartBlock(chart, widthInches, heightInches, align, caption, embedWorkbook));
        return this;
    }
}
