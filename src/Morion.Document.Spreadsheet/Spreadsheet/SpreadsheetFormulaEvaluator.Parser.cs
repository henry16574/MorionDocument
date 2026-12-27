using System;
using System.Collections.Concurrent;

namespace Morion.Document.Spreadsheet;

internal readonly record struct CachedParsedFormula(string NormalizedFormula, FormulaExpression? Root);

public static partial class SpreadsheetFormulaEvaluator
{
    private const int MaxFormulaAstCacheEntries = 8192;
    private static readonly FormulaLiteralExpression EmptyFormulaLiteral = new(FormulaValue.Empty);
    private static readonly ConcurrentDictionary<string, CachedParsedFormula> FormulaAstCache = new(StringComparer.Ordinal);

    internal static CachedParsedFormula GetOrParseCachedFormula(string? rawFormula)
    {
        if (string.IsNullOrWhiteSpace(rawFormula))
        {
            return new CachedParsedFormula(string.Empty, EmptyFormulaLiteral);
        }

        if (FormulaAstCache.TryGetValue(rawFormula, out CachedParsedFormula cached))
        {
            return cached;
        }

        ReadOnlySpan<char> span = rawFormula.AsSpan().Trim();
        if (span.StartsWith('='))
        {
            span = span[1..].TrimStart();
        }

        if (span.IsEmpty)
        {
            return new CachedParsedFormula(string.Empty, EmptyFormulaLiteral);
        }

        string normalized = span.Length == rawFormula.Length ? rawFormula : span.ToString();
        if (!ReferenceEquals(normalized, rawFormula) &&
            FormulaAstCache.TryGetValue(normalized, out cached))
        {
            if (FormulaAstCache.Count < MaxFormulaAstCacheEntries)
            {
                FormulaAstCache.TryAdd(rawFormula, cached);
            }
            return cached;
        }

        FormulaParseResult parsed = SpreadsheetFormulaParser.Parse(normalized);
        var entry = new CachedParsedFormula(normalized, parsed.Success ? parsed.Root : null);

        if (FormulaAstCache.Count >= MaxFormulaAstCacheEntries)
        {
            FormulaAstCache.Clear();
        }

        FormulaAstCache.TryAdd(normalized, entry);
        if (!ReferenceEquals(normalized, rawFormula))
        {
            FormulaAstCache.TryAdd(rawFormula, entry);
        }

        return entry;
    }

    internal static FormulaExpression? ParseFormulaExpression(string formula, out string? errorCode)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            errorCode = null;
            return EmptyFormulaLiteral;
        }

        CachedParsedFormula entry = GetOrParseCachedFormula(formula);
        if (entry.Root is null)
        {
            errorCode = FormulaValue.ValueError;
            return null;
        }

        errorCode = null;
        return entry.Root;
    }
}
