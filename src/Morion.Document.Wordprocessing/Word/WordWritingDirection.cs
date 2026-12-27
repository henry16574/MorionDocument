using System;

namespace Morion.Document.Word;

/// <summary>
/// Specifies the section-level text layout and column/line progression direction in WordprocessingML (<c>w:sectPr</c>).
/// </summary>
public enum WordWritingDirection
{
    /// <summary>Standard horizontal top-to-bottom lines flowing left-to-right (<c>lrTb</c>).</summary>
    HorizontalLeftToRight = 0,

    /// <summary>Horizontal top-to-bottom lines flowing right-to-left (<c>lrTb</c> + <c>&lt;w:bidi/&gt;</c>).</summary>
    HorizontalRightToLeft = 1,

    /// <summary>Traditional East Asian vertical top-to-bottom columns advancing right-to-left (<c>tbRl</c>).</summary>
    VerticalRightToLeft = 2,

    /// <summary>Vertical top-to-bottom columns advancing left-to-right (<c>tbLrV</c>).</summary>
    VerticalLeftToRight = 3
}

/// <summary>
/// Pure helper methods mapping <see cref="WordWritingDirection"/> to ECMA-376 OOXML attributes and elements.
/// </summary>
public static class WordWritingDirectionHelper
{
    /// <summary>Returns whether the direction arranges text in vertical columns.</summary>
    public static bool IsVertical(WordWritingDirection direction) =>
        direction is WordWritingDirection.VerticalRightToLeft or WordWritingDirection.VerticalLeftToRight;

    /// <summary>Returns whether the primary visual progression flows right-to-left.</summary>
    public static bool IsRightToLeftFlow(WordWritingDirection direction) =>
        direction is WordWritingDirection.HorizontalRightToLeft or WordWritingDirection.VerticalRightToLeft;

    /// <summary>Returns the ECMA-376 <c>w:textDirection/@w:val</c> string, or <see langword="null"/> when omitted for default horizontal LTR.</summary>
    public static string? ToOoxmlTextDirectionVal(WordWritingDirection direction) => direction switch
    {
        WordWritingDirection.HorizontalRightToLeft => "lrTb",
        WordWritingDirection.VerticalRightToLeft => "tbRl",
        WordWritingDirection.VerticalLeftToRight => "tbLrV",
        _ => null
    };

    /// <summary>Returns whether <c>&lt;w:bidi/&gt;</c> is emitted at section level (<c>w:sectPr</c>).</summary>
    public static bool RequiresSectionBidi(WordWritingDirection direction) =>
        direction == WordWritingDirection.HorizontalRightToLeft;

    /// <summary>Parses a section writing direction from OOXML <c>w:textDirection/@w:val</c> and <c>&lt;w:bidi/&gt;</c>.</summary>
    public static WordWritingDirection FromOoxml(string? textDirectionVal, bool sectionBidi)
    {
        if (!string.IsNullOrWhiteSpace(textDirectionVal))
        {
            string trimmed = textDirectionVal.Trim();
            if (string.Equals(trimmed, "tbRl", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "tbRlV", StringComparison.OrdinalIgnoreCase))
            {
                return WordWritingDirection.VerticalRightToLeft;
            }

            if (string.Equals(trimmed, "tbLrV", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "btLr", StringComparison.OrdinalIgnoreCase))
            {
                return WordWritingDirection.VerticalLeftToRight;
            }
        }

        return sectionBidi
            ? WordWritingDirection.HorizontalRightToLeft
            : WordWritingDirection.HorizontalLeftToRight;
    }
}
