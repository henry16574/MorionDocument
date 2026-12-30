using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Word;

public sealed partial class WordDocumentBuilder
{
    private List<WordPersonEntry>? _people;
    private List<WordResolvedCustomNumbering>? _customNumberings;
    private List<WordFontTableEntry>? _fontTableEntries;
    private List<WordBibliographySource>? _bibliographySources;
    private int _nextCustomAbstractNumId = 10;
    private int _nextCustomNumId = 100;
    private int _nextPreassignedCommentId = 1;

    internal WordNotePropertiesOptions? DocumentFootnoteProperties { get; private set; }
    internal WordNotePropertiesOptions? DocumentEndnoteProperties { get; private set; }
    internal WordMailMergeOptions? MailMergeOptions { get; private set; }
    internal bool EmitFontTablePart { get; private set; }
    internal string BibliographyStyleName { get; private set; } = "APA";
    internal string BibliographySelectedStyle { get; private set; } = "\\APA.XSL";

    internal IReadOnlyList<WordPersonEntry> People =>
        _people is null ? Array.Empty<WordPersonEntry>() : _people;

    internal IReadOnlyList<WordResolvedCustomNumbering> CustomNumberings =>
        _customNumberings is null ? Array.Empty<WordResolvedCustomNumbering>() : _customNumberings;

    internal IReadOnlyList<WordFontTableEntry> FontTableEntries =>
        _fontTableEntries is null ? Array.Empty<WordFontTableEntry>() : _fontTableEntries;

    internal IReadOnlyList<WordBibliographySource> BibliographySources =>
        _bibliographySources is null ? Array.Empty<WordBibliographySource>() : _bibliographySources;

    /// <summary>
    /// Appends a paragraph containing a modern threaded comment (<c>w:comment</c> + <c>w15:commentEx</c> +
    /// <c>w16cid:commentId</c> + <c>w16cex:commentExtensible</c> + <c>word/people.xml</c>) and outputs its allocated comment ID.
    /// </summary>
    public WordDocumentBuilder AddThreadedComment(
        string anchorText,
        WordThreadedCommentOptions options,
        out int commentId)
    {
        ArgumentNullException.ThrowIfNull(anchorText);
        ArgumentNullException.ThrowIfNull(options);
        commentId = _nextPreassignedCommentId++;
        var p = new WordParagraphBuilder().SpacingAfterPt(6).LineSpacing(1.15);
        p.AddThreadedComment(anchorText, options, commentId);
        Blocks.Add(new WordParagraphBlock(p));
        RegisterPersonFromComment(options);
        return this;
    }

    /// <summary>
    /// Appends a paragraph containing a modern threaded comment configured via callback and outputs its allocated comment ID.
    /// </summary>
    public WordDocumentBuilder AddThreadedComment(
        string anchorText,
        Action<WordThreadedCommentOptions> configure,
        out int commentId)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new WordThreadedCommentOptions();
        configure(options);
        return AddThreadedComment(anchorText, options, out commentId);
    }

    /// <summary>
    /// Appends a reply to an existing threaded comment identified by <paramref name="parentCommentId"/>.
    /// </summary>
    public WordDocumentBuilder AddCommentReply(
        int parentCommentId,
        string author,
        string text,
        bool isResolved = false,
        string? userId = null,
        DateTime? dateUtc = null)
    {
        return AddCommentReply(parentCommentId, author, text, out _, isResolved, userId, dateUtc);
    }

    /// <summary>
    /// Appends a reply to an existing threaded comment identified by <paramref name="parentCommentId"/> and outputs the reply's comment ID.
    /// </summary>
    public WordDocumentBuilder AddCommentReply(
        int parentCommentId,
        string author,
        string text,
        out int replyCommentId,
        bool isResolved = false,
        string? userId = null,
        DateTime? dateUtc = null)
    {
        if (parentCommentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parentCommentId), parentCommentId, "Parent comment ID must be positive.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var options = new WordThreadedCommentOptions
        {
            Author = string.IsNullOrWhiteSpace(author) ? "Morion" : author,
            Text = text,
            IsResolved = isResolved,
            ParentCommentId = parentCommentId,
            UserId = userId,
            DateUtc = dateUtc
        };

        replyCommentId = _nextPreassignedCommentId++;
        WordParagraphBuilder? targetPara = FindLastParagraphBlock();
        if (targetPara is null)
        {
            targetPara = new WordParagraphBuilder();
            Blocks.Add(new WordParagraphBlock(targetPara));
        }

        targetPara.AddThreadedComment(string.Empty, options, replyCommentId);
        RegisterPersonFromComment(options);
        return this;
    }

    /// <summary>
    /// Registers an author entry to be written into <c>word/people.xml</c> (<c>w15:person</c>).
    /// </summary>
    public WordDocumentBuilder AddPerson(string author, string? userId = null, string providerId = "None")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        _people ??= new List<WordPersonEntry>(4);
        string trimmed = author.Trim();
        for (int i = 0; i < _people.Count; i++)
        {
            if (string.Equals(_people[i].Author, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                _people[i] = new WordPersonEntry(trimmed, userId ?? _people[i].UserId, string.IsNullOrWhiteSpace(providerId) ? "None" : providerId);
                return this;
            }
        }

        _people.Add(new WordPersonEntry(trimmed, userId, string.IsNullOrWhiteSpace(providerId) ? "None" : providerId));
        return this;
    }

    /// <summary>
    /// Adds a DrawingML shape or text box (<c>mc:AlternateContent</c> / <c>wps:wsp</c> + VML fallback) to the document body.
    /// </summary>
    public WordDocumentBuilder AddDrawingShape(WordDrawingShapeDefinition shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ValidatePositiveSize(shape.WidthInches, nameof(shape), "Shape width must be positive.");
        ValidatePositiveSize(shape.HeightInches, nameof(shape), "Shape height must be positive.");
        Blocks.Add(new WordDrawingShapeBlock(shape));
        return this;
    }

    /// <summary>
    /// Adds a DrawingML shape or text box configured via callback.
    /// </summary>
    public WordDocumentBuilder AddDrawingShape(Action<WordDrawingShapeDefinition> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var shape = new WordDrawingShapeDefinition();
        configure(shape);
        return AddDrawingShape(shape);
    }

    /// <summary>
    /// Adds a DrawingML shape group (<c>mc:AlternateContent</c> / <c>wpg:wgp</c> + VML fallback) to the document body.
    /// </summary>
    public WordDocumentBuilder AddDrawingShapeGroup(WordDrawingShapeGroupDefinition group)
    {
        ArgumentNullException.ThrowIfNull(group);
        ValidatePositiveSize(group.WidthInches, nameof(group), "Shape group width must be positive.");
        ValidatePositiveSize(group.HeightInches, nameof(group), "Shape group height must be positive.");
        if (group.Shapes.Count == 0)
        {
            throw new ArgumentException("Shape group must contain at least one child shape.", nameof(group));
        }

        Blocks.Add(new WordDrawingShapeGroupBlock(group));
        return this;
    }

    /// <summary>
    /// Adds a DrawingML shape group configured via callback.
    /// </summary>
    public WordDocumentBuilder AddDrawingShapeGroup(Action<WordDrawingShapeGroupDefinition> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var group = new WordDrawingShapeGroupDefinition();
        configure(group);
        return AddDrawingShapeGroup(group);
    }

    /// <summary>
    /// Attaches a richly formatted multi-paragraph footnote to the most recent paragraph (or a new paragraph if none exists).
    /// </summary>
    public WordDocumentBuilder AddRichFootnote(params Action<WordParagraphBuilder>[] footnoteParagraphs)
    {
        WordParagraphBuilder target = EnsureCurrentParagraphBlock();
        target.AddRichFootnote(footnoteParagraphs);
        return this;
    }

    /// <summary>
    /// Attaches a richly formatted multi-paragraph endnote to the most recent paragraph (or a new paragraph if none exists).
    /// </summary>
    public WordDocumentBuilder AddRichEndnote(params Action<WordParagraphBuilder>[] endnoteParagraphs)
    {
        WordParagraphBuilder target = EnsureCurrentParagraphBlock();
        target.AddRichEndnote(endnoteParagraphs);
        return this;
    }

    /// <summary>
    /// Configures document-wide footnote placement and numbering in <c>word/settings.xml</c> (<c>w:footnotePr</c>).
    /// </summary>
    public WordDocumentBuilder WithFootnoteProperties(Action<WordNotePropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        DocumentFootnoteProperties ??= new WordNotePropertiesOptions();
        configure(DocumentFootnoteProperties);
        return this;
    }

    /// <summary>
    /// Configures document-wide endnote placement and numbering in <c>word/settings.xml</c> (<c>w:endnotePr</c>).
    /// </summary>
    public WordDocumentBuilder WithEndnoteProperties(Action<WordNotePropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        DocumentEndnoteProperties ??= new WordNotePropertiesOptions();
        configure(DocumentEndnoteProperties);
        return this;
    }

    /// <summary>
    /// Appends a list using a custom <c>w:numFmt</c> pattern or picture bullet (<c>w:numPicBullet</c>) definition.
    /// </summary>
    public WordDocumentBuilder AddCustomNumberedList(WordCustomNumberingDefinition definition, IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(items);
        if (definition.StartAt < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(definition), definition.StartAt, "Custom numbering StartAt must be non-negative.");
        }

        if (!double.IsFinite(definition.PictureBulletSizePt) || definition.PictureBulletSizePt <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(definition), definition.PictureBulletSizePt, "Picture bullet size must be a positive finite number.");
        }

        if (!double.IsFinite(definition.IndentLeftPt) || definition.IndentLeftPt < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(definition), definition.IndentLeftPt, "Custom numbering left indent must be a non-negative finite number.");
        }

        _customNumberings ??= new List<WordResolvedCustomNumbering>(2);
        int abstractId = _nextCustomAbstractNumId++;
        int numId = _nextCustomNumId++;
        _customNumberings.Add(new WordResolvedCustomNumbering(abstractId, numId, definition));

        foreach (string item in items)
        {
            var p = new WordParagraphBuilder
            {
                NumberingId = numId,
                NumberingLevel = 0
            };
            p.SpacingAfterPt(3).LineSpacing(1.15).AddText(item ?? string.Empty);
            Blocks.Add(new WordParagraphBlock(p));
        }

        return this;
    }

    /// <summary>
    /// Appends a picture-bullet list (<c>w:numPicBullet</c> + <c>w:lvlPicBulletId</c>) using the supplied image bytes.
    /// </summary>
    public WordDocumentBuilder AddPictureBulletList(
        byte[] bulletImageBytes,
        IEnumerable<string> items,
        double bulletSizePt = 10.0)
    {
        ArgumentNullException.ThrowIfNull(bulletImageBytes);
        if (bulletImageBytes.Length == 0)
        {
            throw new ArgumentException("Picture bullet image bytes cannot be empty.", nameof(bulletImageBytes));
        }

        ValidatePositiveSize(bulletSizePt, nameof(bulletSizePt), "Bullet size must be positive.");
        var def = new WordCustomNumberingDefinition
        {
            NumberFormat = "bullet",
            LevelText = "\uF0B7",
            PictureBulletBytes = bulletImageBytes,
            PictureBulletSizePt = bulletSizePt
        };
        return AddCustomNumberedList(def, items);
    }

    /// <summary>
    /// Enables generation of <c>word/fontTable.xml</c> (<c>FontTablePart</c>) and registers an explicit font entry.
    /// </summary>
    public WordDocumentBuilder AddFontTableEntry(WordFontTableEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Name);
        EmitFontTablePart = true;
        _fontTableEntries ??= new List<WordFontTableEntry>(4);
        _fontTableEntries.Add(entry);
        return this;
    }

    /// <summary>
    /// Enables emission of <c>word/fontTable.xml</c> (<c>FontTablePart</c>) populated with the document's active fonts.
    /// </summary>
    public WordDocumentBuilder WithFontTable(bool enabled = true)
    {
        EmitFontTablePart = enabled;
        return this;
    }

    /// <summary>
    /// Embeds an <c>AlternativeFormatImportPart</c> (<c>w:altChunk</c>) into the document body.
    /// </summary>
    public WordDocumentBuilder AddAltChunk(WordAltChunkFormat format, byte[] contentBytes)
    {
        if (!Enum.IsDefined(format))
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported altChunk format.");
        }

        ArgumentNullException.ThrowIfNull(contentBytes);
        if (contentBytes.Length == 0)
        {
            throw new ArgumentException("AltChunk content bytes cannot be empty.", nameof(contentBytes));
        }

        Blocks.Add(new WordAltChunkBlock(format, contentBytes));
        return this;
    }

    /// <summary>Embeds an HTML <c>w:altChunk</c> part (<c>text/html</c>) into the document body.</summary>
    public WordDocumentBuilder AddAltChunkHtml(string html)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(html);
        return AddAltChunk(WordAltChunkFormat.Html, Encoding.UTF8.GetBytes(html));
    }

    /// <summary>Embeds an RTF <c>w:altChunk</c> part (<c>application/rtf</c>) into the document body.</summary>
    public WordDocumentBuilder AddAltChunkRtf(string rtf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rtf);
        return AddAltChunk(WordAltChunkFormat.Rtf, Encoding.UTF8.GetBytes(rtf));
    }

    /// <summary>Embeds a nested <c>.docx</c> <c>w:altChunk</c> part into the document body.</summary>
    public WordDocumentBuilder AddAltChunkDocx(byte[] docxBytes) =>
        AddAltChunk(WordAltChunkFormat.Docx, docxBytes);

    /// <summary>
    /// Configures native Word Mail Merge settings in <c>word/settings.xml</c> (<c>w:mailMerge</c>).
    /// </summary>
    public WordDocumentBuilder WithMailMerge(Action<WordMailMergeOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        MailMergeOptions ??= new WordMailMergeOptions();
        configure(MailMergeOptions);
        return this;
    }

    /// <summary>
    /// Registers an ECMA-376 bibliography source (<c>b:Sources/b:Source</c>) stored in a Custom XML part.
    /// </summary>
    public WordDocumentBuilder AddBibliographySource(
        WordBibliographySource source,
        string? styleName = null,
        string? selectedStyle = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _bibliographySources ??= new List<WordBibliographySource>(4);
        _bibliographySources.Add(source);
        if (!string.IsNullOrWhiteSpace(styleName))
        {
            BibliographyStyleName = styleName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(selectedStyle))
        {
            BibliographySelectedStyle = selectedStyle.Trim();
        }

        return this;
    }

    /// <summary>
    /// Appends a paragraph containing a legacy Word form field (<c>w:ffData</c>).
    /// </summary>
    public WordDocumentBuilder AddLegacyFormField(WordLegacyFormFieldDefinition field, string? labelPrefix = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        var p = new WordParagraphBuilder().SpacingAfterPt(6).LineSpacing(1.15);
        if (!string.IsNullOrEmpty(labelPrefix))
        {
            p.AddText(labelPrefix);
        }

        p.AddLegacyFormField(field);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>
    /// Appends a paragraph containing a legacy Word form field configured via callback.
    /// </summary>
    public WordDocumentBuilder AddLegacyFormField(Action<WordLegacyFormFieldDefinition> configure, string? labelPrefix = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var field = new WordLegacyFormFieldDefinition();
        configure(field);
        return AddLegacyFormField(field, labelPrefix);
    }

    private void RegisterPersonFromComment(WordThreadedCommentOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.Author))
        {
            AddPerson(options.Author, options.UserId, options.ProviderId);
        }
    }

    private WordParagraphBuilder? FindLastParagraphBlock()
    {
        for (int i = Blocks.Count - 1; i >= 0; i--)
        {
            if (Blocks[i] is WordParagraphBlock pb)
            {
                return pb.Paragraph;
            }
        }

        return null;
    }

    private WordParagraphBuilder EnsureCurrentParagraphBlock()
    {
        WordParagraphBuilder? existing = FindLastParagraphBlock();
        if (existing is not null)
        {
            return existing;
        }

        var created = new WordParagraphBuilder();
        Blocks.Add(new WordParagraphBlock(created));
        return created;
    }

    private static void ValidatePositiveSize(double value, string paramName, string message)
    {
        if (!double.IsFinite(value) || value <= 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, value, message);
        }
    }
}
