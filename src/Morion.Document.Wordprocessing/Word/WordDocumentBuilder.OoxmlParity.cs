using System;
using System.Collections.Generic;

namespace Morion.Document.Word;

public sealed partial class WordDocumentBuilder
{
    private int _nextCustomListNumId = 3;

    internal WordSectionHeadersFooters CurrentSectionHeadersFooters { get; private set; } = new();
    internal List<WordCustomXmlPartModel> CustomXmlParts { get; } = new();
    internal List<WordCustomStyleDefinition> CustomStyles { get; } = new();
    internal List<WordListRestartDefinition> ListRestartDefinitions { get; } = new();
    internal WordDocumentProtectionOptions? DocumentProtection { get; private set; }
    internal bool EvenAndOddHeadersEnabled { get; private set; }

    /// <summary>
    /// Appends a Word Structured Document Tag content control (<c>w:sdt</c>) to the document body.
    /// </summary>
    public WordDocumentBuilder AddContentControl(WordContentControlModel control)
    {
        ArgumentNullException.ThrowIfNull(control);
        Blocks.Add(new WordContentControlBlock(control));
        return this;
    }

    /// <summary>
    /// Configures and appends a Word Structured Document Tag content control (<c>w:sdt</c>) to the document body.
    /// </summary>
    public WordDocumentBuilder AddContentControl(Action<WordContentControlModel> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var model = new WordContentControlModel();
        configure(model);
        Blocks.Add(new WordContentControlBlock(model));
        return this;
    }

    /// <summary>
    /// Embeds a Custom XML part (<c>customXml/itemN.xml</c> and <c>customXml/itemPropsN.xml</c>) for <c>w:dataBinding</c> content controls.
    /// </summary>
    public WordDocumentBuilder AddCustomXmlPart(string itemId, string xmlContent, IEnumerable<string>? schemaUris = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(xmlContent);
        string normalizedId = WordContentControlModel.NormalizeStoreItemId(itemId);
        IReadOnlyList<string>? schemas = schemaUris is null ? null : [.. schemaUris];
        CustomXmlParts.Add(new WordCustomXmlPartModel(normalizedId, xmlContent, schemas));
        return this;
    }

    /// <summary>
    /// Configures a header variant (<see cref="WordHeaderFooterType.Default"/>, <see cref="WordHeaderFooterType.First"/>, or <see cref="WordHeaderFooterType.Even"/>) for the current section.
    /// </summary>
    public WordDocumentBuilder WithHeader(
        WordHeaderFooterType type,
        string text,
        TextAlignment align = TextAlignment.Right)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported header/footer type.");
        }

        string color = Theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
        var p = new WordParagraphBuilder().Align(align);
        AppendHeaderFooterTokens(p, text ?? string.Empty, 9.0, color);
        return SetCurrentSectionHeader(type, p);
    }

    /// <summary>
    /// Configures a custom paragraph header variant for the current section.
    /// </summary>
    public WordDocumentBuilder WithHeader(WordHeaderFooterType type, Action<WordParagraphBuilder> configure)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported header/footer type.");
        }

        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        return SetCurrentSectionHeader(type, p);
    }

    /// <summary>
    /// Configures a footer variant (<see cref="WordHeaderFooterType.Default"/>, <see cref="WordHeaderFooterType.First"/>, or <see cref="WordHeaderFooterType.Even"/>) for the current section.
    /// </summary>
    public WordDocumentBuilder WithFooter(
        WordHeaderFooterType type,
        string text,
        TextAlignment align = TextAlignment.Center,
        bool includePageNumbers = false)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported header/footer type.");
        }

        WordParagraphBuilder p = BuildStandardFooterParagraph(text ?? string.Empty, align, includePageNumbers, Theme);
        return SetCurrentSectionFooter(type, p);
    }

    /// <summary>
    /// Configures a custom paragraph footer variant for the current section.
    /// </summary>
    public WordDocumentBuilder WithFooter(WordHeaderFooterType type, Action<WordParagraphBuilder> configure)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported header/footer type.");
        }

        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        return SetCurrentSectionFooter(type, p);
    }

    /// <summary>Configures a first-page header (<c>w:type="first"</c>) and enables <c>w:titlePg</c> on the current section.</summary>
    public WordDocumentBuilder WithFirstPageHeader(string text, TextAlignment align = TextAlignment.Right) =>
        WithHeader(WordHeaderFooterType.First, text, align);

    /// <summary>Configures a first-page header via paragraph builder and enables <c>w:titlePg</c> on the current section.</summary>
    public WordDocumentBuilder WithFirstPageHeader(Action<WordParagraphBuilder> configure) =>
        WithHeader(WordHeaderFooterType.First, configure);

    /// <summary>Configures an even-page header (<c>w:type="even"</c>) and enables <c>w:evenAndOddHeaders</c> in document settings.</summary>
    public WordDocumentBuilder WithEvenPageHeader(string text, TextAlignment align = TextAlignment.Right) =>
        WithHeader(WordHeaderFooterType.Even, text, align);

    /// <summary>Configures an even-page header via paragraph builder and enables <c>w:evenAndOddHeaders</c>.</summary>
    public WordDocumentBuilder WithEvenPageHeader(Action<WordParagraphBuilder> configure) =>
        WithHeader(WordHeaderFooterType.Even, configure);

    /// <summary>Configures a first-page footer (<c>w:type="first"</c>) and enables <c>w:titlePg</c> on the current section.</summary>
    public WordDocumentBuilder WithFirstPageFooter(string text, TextAlignment align = TextAlignment.Center, bool includePageNumbers = false) =>
        WithFooter(WordHeaderFooterType.First, text, align, includePageNumbers);

    /// <summary>Configures a first-page footer via paragraph builder and enables <c>w:titlePg</c> on the current section.</summary>
    public WordDocumentBuilder WithFirstPageFooter(Action<WordParagraphBuilder> configure) =>
        WithFooter(WordHeaderFooterType.First, configure);

    /// <summary>Configures an even-page footer (<c>w:type="even"</c>) and enables <c>w:evenAndOddHeaders</c> in document settings.</summary>
    public WordDocumentBuilder WithEvenPageFooter(string text, TextAlignment align = TextAlignment.Center, bool includePageNumbers = false) =>
        WithFooter(WordHeaderFooterType.Even, text, align, includePageNumbers);

    /// <summary>Configures an even-page footer via paragraph builder and enables <c>w:evenAndOddHeaders</c>.</summary>
    public WordDocumentBuilder WithEvenPageFooter(Action<WordParagraphBuilder> configure) =>
        WithFooter(WordHeaderFooterType.Even, configure);

    /// <summary>
    /// Ends the current section and starts a new section with independent page setup and header/footer configuration.
    /// </summary>
    public WordDocumentBuilder AddSectionBreak(
        Action<WordPageSetup> nextSectionSetup,
        Action<WordSectionHeadersFooters>? nextSectionHeadersFooters,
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

        var nextHf = new WordSectionHeadersFooters
        {
            LinkHeaderToPrevious = true,
            LinkFooterToPrevious = true
        };
        nextSectionHeadersFooters?.Invoke(nextHf);
        CurrentSectionHeadersFooters = nextHf;
        if (nextHf.HasEvenPageVariant)
        {
            EvenAndOddHeadersEnabled = true;
        }

        PageSetup.DifferentFirstPage = nextHf.HasFirstPageVariant;
        nextSectionSetup(PageSetup);
        return this;
    }

    /// <summary>
    /// Registers a custom paragraph, character, or table style definition emitted into <c>word/styles.xml</c>.
    /// </summary>
    public WordDocumentBuilder AddCustomStyle(WordCustomStyleDefinition style)
    {
        ArgumentNullException.ThrowIfNull(style);
        CustomStyles.Add(style);
        return this;
    }

    /// <summary>
    /// Appends an endnote reference (<c>w:endnoteReference</c>) and emits <c>word/endnotes.xml</c>.
    /// Attaches to the preceding paragraph when available; otherwise inserts a paragraph hosting the reference.
    /// </summary>
    public WordDocumentBuilder AddEndnote(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (Blocks.Count > 0 && Blocks[^1] is WordParagraphBlock lastPara)
        {
            lastPara.Paragraph.AddEndnote(text);
            return this;
        }

        var p = new WordParagraphBuilder().SpacingAfterPt(6).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15);
        p.AddEndnote(text);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>
    /// Configures document editing protection (<c>w:documentProtection</c>) written to <c>word/settings.xml</c>.
    /// </summary>
    public WordDocumentBuilder WithDocumentProtection(WordDocumentProtectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        DocumentProtection = options;
        return this;
    }

    /// <summary>
    /// Configures document editing protection (<c>w:documentProtection</c>) via callback.
    /// </summary>
    public WordDocumentBuilder WithDocumentProtection(Action<WordDocumentProtectionOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new WordDocumentProtectionOptions();
        configure(options);
        DocumentProtection = options;
        return this;
    }

    /// <summary>
    /// Inserts a block-level editable range permission start marker (<c>w:permStart</c>) for protected documents.
    /// </summary>
    public WordDocumentBuilder BeginEditableRange(
        int id,
        WordRangePermissionGroup editorGroup = WordRangePermissionGroup.Everyone,
        string? editor = null)
    {
        Blocks.Add(new WordEditableRangeStartBlock(id, editorGroup, editor));
        return this;
    }

    /// <summary>
    /// Inserts a block-level editable range permission end marker (<c>w:permEnd</c>) matching <paramref name="id"/>.
    /// </summary>
    public WordDocumentBuilder EndEditableRange(int id)
    {
        Blocks.Add(new WordEditableRangeEndBlock(id));
        return this;
    }

    /// <summary>
    /// Adds a numbered list with an explicit numbering restart (<c>w:lvlOverride</c>/<c>w:startOverride</c>) starting at <paramref name="startAt"/>.
    /// </summary>
    public WordDocumentBuilder AddRestartedNumberedList(IEnumerable<string> items, int startAt = 1, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (startAt < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startAt), startAt, "Restart number must be non-negative.");
        }

        int clampedLevel = Math.Clamp(level, 0, 8);
        int numId = _nextCustomListNumId++;
        ListRestartDefinitions.Add(new WordListRestartDefinition(numId, AbstractNumId: 2, clampedLevel, startAt));

        foreach (string item in items)
        {
            var p = new WordParagraphBuilder
            {
                NumberingId = numId,
                NumberingLevel = clampedLevel
            };
            p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15).AddText(item);
            Blocks.Add(new WordParagraphBlock(p));
        }

        return this;
    }

    /// <summary>
    /// Adds a multi-level numbered list with an explicit numbering restart (<c>w:lvlOverride</c>/<c>w:startOverride</c>) starting at <paramref name="startAt"/>.
    /// </summary>
    public WordDocumentBuilder AddRestartedNumberedList(Action<WordListBuilder> configure, int startAt = 1, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (startAt < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startAt), startAt, "Restart number must be non-negative.");
        }

        int clampedLevel = Math.Clamp(level, 0, 8);
        int numId = _nextCustomListNumId++;
        ListRestartDefinitions.Add(new WordListRestartDefinition(numId, AbstractNumId: 2, clampedLevel, startAt));

        var list = new WordListBuilder();
        configure(list);
        foreach ((string text, int itemLevel) in list.Items)
        {
            var p = new WordParagraphBuilder
            {
                NumberingId = numId,
                NumberingLevel = itemLevel
            };
            p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15).AddText(text);
            Blocks.Add(new WordParagraphBlock(p));
        }

        return this;
    }

    private WordDocumentBuilder SetCurrentSectionHeader(WordHeaderFooterType type, WordParagraphBuilder paragraph)
    {
        CurrentSectionHeadersFooters.SetHeaderParagraph(type, paragraph);
        if (type == WordHeaderFooterType.Default)
        {
            HeaderParagraph = paragraph;
        }
        else if (type == WordHeaderFooterType.First)
        {
            PageSetup.DifferentFirstPage = true;
        }
        else if (type == WordHeaderFooterType.Even)
        {
            EvenAndOddHeadersEnabled = true;
        }

        return this;
    }

    private WordDocumentBuilder SetCurrentSectionFooter(WordHeaderFooterType type, WordParagraphBuilder paragraph)
    {
        CurrentSectionHeadersFooters.SetFooterParagraph(type, paragraph);
        if (type == WordHeaderFooterType.Default)
        {
            FooterParagraph = paragraph;
        }
        else if (type == WordHeaderFooterType.First)
        {
            PageSetup.DifferentFirstPage = true;
        }
        else if (type == WordHeaderFooterType.Even)
        {
            EvenAndOddHeadersEnabled = true;
        }

        return this;
    }
}
