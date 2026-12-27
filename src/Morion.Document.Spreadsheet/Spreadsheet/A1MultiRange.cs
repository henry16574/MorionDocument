using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Represents an ordered union of one or more <see cref="A1Range"/> areas parsed from either
/// comma-separated formula unions (for example, <c>"A1:B5,D1:E5"</c>) or OOXML <c>sqref</c>
/// space-separated lists (for example, <c>"A1:B5 D1:E5"</c>).
/// </summary>
public sealed class A1MultiRange
{
    private readonly A1Range[] _ranges;

    /// <summary>Initializes a new instance of <see cref="A1MultiRange"/> from one or more ranges.</summary>
    public A1MultiRange(IEnumerable<A1Range> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        var list = new List<A1Range>(ranges);
        if (list.Count == 0)
        {
            throw new ArgumentException("At least one A1 range is required.", nameof(ranges));
        }

        _ranges = list.ToArray();
    }

    /// <summary>Gets the constituent normalized ranges in order.</summary>
    public IReadOnlyList<A1Range> Ranges => _ranges;

    /// <summary>Returns whether any constituent range contains <paramref name="cell"/>.</summary>
    public bool Contains(A1CellAddress cell)
    {
        for (int i = 0; i < _ranges.Length; i++)
        {
            if (_ranges[i].Contains(cell))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Formats as an OOXML <c>sqref</c> space-separated string (omitting sheet prefixes).</summary>
    public string ToSqrefString(bool includeAbsoluteMarkers = false)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < _ranges.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(_ranges[i].ToA1String(includeAbsoluteMarkers, includeSheet: false));
        }

        return sb.ToString();
    }

    /// <summary>Formats as a comma-separated A1 multi-range union string.</summary>
    public string ToCommaSeparatedString(bool includeAbsoluteMarkers = true, bool includeSheet = true)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < _ranges.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(_ranges[i].ToA1String(includeAbsoluteMarkers, includeSheet));
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public override string ToString() => ToCommaSeparatedString();

    /// <summary>Parses a comma-separated or space-separated A1 multi-range expression.</summary>
    public static A1MultiRange Parse(string text)
    {
        if (!TryParse(text, out A1MultiRange? result) || result is null)
        {
            throw new FormatException($"Invalid A1 multi-range expression '{text}'.");
        }

        return result;
    }

    /// <summary>Attempts to parse a comma-separated or space-separated A1 multi-range expression.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out A1MultiRange? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        List<string> segments = SplitMultiRangeTokens(text.AsSpan());
        if (segments.Count == 0)
        {
            return false;
        }

        var parsed = new List<A1Range>(segments.Count);
        for (int i = 0; i < segments.Count; i++)
        {
            if (!A1Range.TryParse(segments[i], out A1Range range))
            {
                return false;
            }

            parsed.Add(range);
        }

        result = new A1MultiRange(parsed);
        return true;
    }

    private static List<string> SplitMultiRangeTokens(ReadOnlySpan<char> span)
    {
        var list = new List<string>();
        bool inQuote = false;
        int tokenStart = 0;

        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c == '\'')
            {
                if (inQuote && i + 1 < span.Length && span[i + 1] == '\'')
                {
                    i++;
                    continue;
                }

                inQuote = !inQuote;
                continue;
            }

            if (!inQuote && (c == ',' || char.IsWhiteSpace(c)))
            {
                if (i > tokenStart)
                {
                    string seg = span[tokenStart..i].Trim().ToString();
                    if (seg.Length > 0)
                    {
                        list.Add(seg);
                    }
                }

                tokenStart = i + 1;
            }
        }

        if (inQuote)
        {
            return new List<string>();
        }

        if (tokenStart < span.Length)
        {
            string tail = span[tokenStart..].Trim().ToString();
            if (tail.Length > 0)
            {
                list.Add(tail);
            }
        }

        return list;
    }
}
