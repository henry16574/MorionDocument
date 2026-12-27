using System;
using System.Collections.Generic;

namespace Morion.Document.Word;

public sealed partial class WordRunBuilder
{
    internal bool IsOutline { get; private set; }
    internal bool IsTextShadow { get; private set; }
    internal bool IsEmboss { get; private set; }
    internal bool IsImprint { get; private set; }
    internal bool IsNoProof { get; private set; }
    internal bool IsSpecVanish { get; private set; }
    internal double? KerningPtValue { get; private set; }
    internal double? PositionPtValue { get; private set; }
    internal int? CharacterScalePercentValue { get; private set; }
    internal WordEmphasisMark? EmphasisMarkValue { get; private set; }
    internal WordSmartTagDefinition? SmartTagDefinition { get; set; }

    /// <summary>Sets outline character formatting (<c>w:outline</c>).</summary>
    public WordRunBuilder Outline(bool outline = true) { IsOutline = outline; return this; }

    /// <summary>Sets classic WordprocessingML shadow formatting (<c>w:shadow</c>).</summary>
    public WordRunBuilder TextShadow(bool shadow = true) { IsTextShadow = shadow; return this; }

    /// <summary>Sets embossed character formatting (<c>w:emboss</c>).</summary>
    public WordRunBuilder Emboss(bool emboss = true) { IsEmboss = emboss; return this; }

    /// <summary>Sets imprinted/engraved character formatting (<c>w:imprint</c>).</summary>
    public WordRunBuilder Imprint(bool imprint = true) { IsImprint = imprint; return this; }

    /// <summary>Disables spelling and grammar checking on this run (<c>w:noProof</c>).</summary>
    public WordRunBuilder NoProof(bool noProof = true) { IsNoProof = noProof; return this; }

    /// <summary>Marks this run with special hidden formatting for TOC/index entries (<c>w:specVanish</c>).</summary>
    public WordRunBuilder SpecVanish(bool specVanish = true) { IsSpecVanish = specVanish; return this; }

    /// <summary>Sets the minimum font size in points at which kerning is automatically adjusted (<c>w:kern</c>, stored in half-points).</summary>
    public WordRunBuilder KerningPt(double pt)
    {
        if (!double.IsFinite(pt) || pt < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(pt), pt, "Kerning threshold must be a non-negative finite number.");
        }

        KerningPtValue = pt;
        return this;
    }

    /// <summary>Raises (positive) or lowers (negative) run text relative to the baseline in points (<c>w:position</c>, stored in half-points).</summary>
    public WordRunBuilder PositionPt(double pt)
    {
        if (!double.IsFinite(pt))
        {
            throw new ArgumentOutOfRangeException(nameof(pt), pt, "Vertical position offset must be finite.");
        }

        PositionPtValue = pt;
        return this;
    }

    /// <summary>Scales horizontal character width by percentage (<c>w:w</c>, <c>1..600</c>).</summary>
    public WordRunBuilder CharacterScale(int percent)
    {
        if (percent is < 1 or > 600)
        {
            throw new ArgumentOutOfRangeException(nameof(percent), percent, "Character scale percentage must be between 1 and 600.");
        }

        CharacterScalePercentValue = percent;
        return this;
    }

    /// <summary>Sets the East Asian emphasis mark (<c>w:em</c>).</summary>
    public WordRunBuilder Emphasis(WordEmphasisMark mark)
    {
        if (!Enum.IsDefined(mark))
        {
            throw new ArgumentOutOfRangeException(nameof(mark), mark, "Unsupported emphasis mark.");
        }

        EmphasisMarkValue = mark;
        return this;
    }
}

public sealed partial class WordParagraphBuilder
{
    internal bool SuppressLineNumbersValue { get; private set; }
    internal bool SuppressAutoHyphensValue { get; private set; }
    internal bool? KinsokuValue { get; private set; }
    internal bool? OverflowPunctValue { get; private set; }
    internal bool? TopLinePunctValue { get; private set; }
    internal bool? AutoSpaceDEValue { get; private set; }
    internal bool? AutoSpaceDNValue { get; private set; }
    internal bool? SnapToGridValue { get; private set; }
    internal bool ContextualSpacingValue { get; private set; }
    internal bool MirrorIndentsValue { get; private set; }
    internal WordParagraphVerticalTextAlignment? VerticalTextAlignmentValue { get; private set; }

    /// <summary>Suppresses line numbers on this paragraph (<c>w:suppressLineNumbers</c>).</summary>
    public WordParagraphBuilder SuppressLineNumbers(bool suppress = true) { SuppressLineNumbersValue = suppress; return this; }

    /// <summary>Suppresses automatic hyphenation on this paragraph (<c>w:suppressAutoHyphens</c>).</summary>
    public WordParagraphBuilder SuppressAutoHyphens(bool suppress = true) { SuppressAutoHyphensValue = suppress; return this; }

    /// <summary>Controls East Asian kinsoku line-breaking rules (<c>w:kinsoku</c>).</summary>
    public WordParagraphBuilder Kinsoku(bool enabled = true) { KinsokuValue = enabled; return this; }

    /// <summary>Controls allowing punctuation to extend past the text margin (<c>w:overflowPunct</c>).</summary>
    public WordParagraphBuilder OverflowPunctuation(bool enabled = true) { OverflowPunctValue = enabled; return this; }

    /// <summary>Controls compressing leading punctuation at the start of a line (<c>w:topLinePunct</c>).</summary>
    public WordParagraphBuilder TopLinePunctuation(bool enabled = true) { TopLinePunctValue = enabled; return this; }

    /// <summary>Controls automatic spacing between East Asian and Latin text (<c>w:autoSpaceDE</c>).</summary>
    public WordParagraphBuilder AutoSpaceEastAsiaAndLatin(bool enabled = true) { AutoSpaceDEValue = enabled; return this; }

    /// <summary>Controls automatic spacing between East Asian text and numbers (<c>w:autoSpaceDN</c>).</summary>
    public WordParagraphBuilder AutoSpaceEastAsiaAndNumbers(bool enabled = true) { AutoSpaceDNValue = enabled; return this; }

    /// <summary>Controls snapping paragraph lines to the document grid (<c>w:snapToGrid</c>).</summary>
    public WordParagraphBuilder SnapToGrid(bool enabled = true) { SnapToGridValue = enabled; return this; }

    /// <summary>Ignores vertical spacing above/below when adjacent paragraphs share the same style (<c>w:contextualSpacing</c>).</summary>
    public WordParagraphBuilder ContextualSpacing(bool enabled = true) { ContextualSpacingValue = enabled; return this; }

    /// <summary>Mirrors left/right indents to inside/outside on facing pages (<c>w:mirrorIndents</c>).</summary>
    public WordParagraphBuilder MirrorIndents(bool enabled = true) { MirrorIndentsValue = enabled; return this; }

    /// <summary>Sets vertical alignment of characters on each line (<c>w:textAlignment</c>).</summary>
    public WordParagraphBuilder VerticalTextAlignment(WordParagraphVerticalTextAlignment alignment)
    {
        if (!Enum.IsDefined(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "Unsupported vertical text alignment.");
        }

        VerticalTextAlignmentValue = alignment;
        return this;
    }

    /// <summary>
    /// Appends an inline Smart Tag (<c>w:smartTag</c> with <c>w:smartTagPr/w:attr</c>) wrapping a formatted run.
    /// </summary>
    public WordParagraphBuilder AddSmartTag(
        string text,
        string uri,
        string element,
        IEnumerable<WordSmartTagProperty>? attributes = null,
        Action<WordRunBuilder>? configure = null)
    {
        var def = new WordSmartTagDefinition(uri, element, text);
        if (attributes is not null)
        {
            foreach (WordSmartTagProperty attr in attributes)
            {
                ArgumentNullException.ThrowIfNull(attr);
                def.AddAttribute(attr.Name, attr.Value, attr.Uri);
            }
        }

        return AddSmartTag(def, configure);
    }

    /// <summary>
    /// Appends an inline Smart Tag (<c>w:smartTag</c> with <c>w:smartTagPr/w:attr</c>) from a <see cref="WordSmartTagDefinition"/>.
    /// </summary>
    public WordParagraphBuilder AddSmartTag(
        WordSmartTagDefinition smartTag,
        Action<WordRunBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(smartTag);
        var run = new WordRunBuilder(smartTag.Text, WordRunKind.SmartTag)
        {
            SmartTagDefinition = smartTag
        };
        configure?.Invoke(run);
        Runs.Add(run);
        return this;
    }
}
