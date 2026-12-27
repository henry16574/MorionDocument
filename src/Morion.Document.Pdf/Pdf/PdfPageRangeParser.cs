using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Pdf;

/// <summary>
/// Parses human-friendly PDF page-range expressions such as <c>"1-5, 8, r1, r3-r1, z"</c> into an ordered
/// sequence of 1-based page numbers bounded by the document's page count.
/// </summary>
public static class PdfPageRangeParser
{
    /// <summary>
    /// Parses a comma-separated page-range expression into validated 1-based page indices.
    /// Supports positive 1-based page numbers, <c>z</c> (the last page), reverse offsets <c>r1..rN</c>
    /// counting from the end of the document, and ascending or descending ranges (<c>1-5</c>, <c>5-1</c>, <c>r3-r1</c>, <c>3-z</c>).
    /// </summary>
    public static IReadOnlyList<int> Parse(string rangeExpression, int totalPages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rangeExpression);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalPages);

        var pages = new List<int>();
        string[] tokens = rangeExpression.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            throw new FormatException("Page range expression cannot be empty.");

        foreach (string token in tokens)
        {
            int dashIdx = token.IndexOf('-', StringComparison.Ordinal);
            if (dashIdx < 0)
            {
                pages.Add(ResolveEndpoint(token, totalPages));
                continue;
            }

            if (dashIdx == 0 || dashIdx == token.Length - 1 || token.IndexOf('-', dashIdx + 1) >= 0)
                throw new FormatException($"Invalid page range token '{token}'.");

            string left = token[..dashIdx].Trim();
            string right = token[(dashIdx + 1)..].Trim();
            int start = ResolveEndpoint(left, totalPages);
            int end = ResolveEndpoint(right, totalPages);
            int step = start <= end ? 1 : -1;
            for (int p = start; step > 0 ? p <= end : p >= end; p += step)
                pages.Add(p);
        }

        if (pages.Count == 0)
            throw new FormatException("Page range expression resolved to zero pages.");

        return pages;
    }

    private static int ResolveEndpoint(string rawToken, int totalPages)
    {
        string token = rawToken.Trim();
        if (token.Length == 0)
            throw new FormatException("Empty page reference inside page range.");

        if (string.Equals(token, "z", StringComparison.OrdinalIgnoreCase))
            return totalPages;

        bool isReverse = token[0] is 'r' or 'R';
        string numberPart = isReverse ? token[1..] : token;
        if (!int.TryParse(numberPart, NumberStyles.None, CultureInfo.InvariantCulture, out int num) || num <= 0)
            throw new FormatException($"Invalid page index token '{rawToken}'.");

        int resolved = isReverse ? totalPages - num + 1 : num;
        if (resolved < 1 || resolved > totalPages)
        {
            throw new ArgumentOutOfRangeException(nameof(rawToken), resolved,
                string.Create(CultureInfo.InvariantCulture, $"Resolved page {resolved} (from '{rawToken}') is outside valid range 1..{totalPages}."));
        }

        return resolved;
    }
}
