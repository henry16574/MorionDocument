using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Describes a single built-in spreadsheet formula function supported by <see cref="SpreadsheetFormulaEvaluator"/>,
/// suitable for formula-bar autocomplete, signature help, and documentation catalogs.
/// </summary>
/// <param name="Name">Canonical uppercase Excel function name (e.g. <c>"SUM"</c>, <c>"XLOOKUP"</c>).</param>
/// <param name="Signature">Human-readable argument signature (e.g. <c>"SUM(number1, [number2], ...)"</c>).</param>
/// <param name="Category">Functional category (e.g. <c>"Math"</c>, <c>"Statistical"</c>, <c>"Logical"</c>, <c>"Text"</c>, <c>"Lookup"</c>, <c>"Date &amp; Time"</c>, <c>"Financial"</c>, <c>"Dynamic Array"</c>, <c>"Information"</c>, <c>"Engineering"</c>, <c>"Database"</c>, or <c>"External"</c>).</param>
/// <param name="Description">Concise description of what the function computes.</param>
/// <param name="IsOfflineSupported"><see langword="true"/> if computed offline; <see langword="false"/> for deterministic offline stubs returning <c>#CONNECT!</c> or <c>#N/A</c>.</param>
public sealed record SpreadsheetFormulaFunctionInfo(
    string Name,
    string Signature,
    string Category,
    string Description,
    bool IsOfflineSupported = true);

/// <summary>
/// Pure-managed, NativeAOT-safe catalog of all spreadsheet functions registered in <see cref="SpreadsheetFormulaEvaluator"/>
/// with deterministic ordinal ordering, category indexing, O(1) exact lookup, and ranked search.
/// </summary>
public static partial class SpreadsheetFormulaCatalog
{
    private static readonly SpreadsheetFormulaFunctionInfo[] Functions = BuildSortedCatalog();
    private static readonly FrozenDictionary<string, SpreadsheetFormulaFunctionInfo> ByName = BuildLookup(Functions);
    private static readonly string[] CategoryList = BuildCategories(Functions);
    private static readonly FrozenDictionary<string, SpreadsheetFormulaFunctionInfo[]> ByCategory = BuildCategoryLookup(Functions);

    /// <summary>Gets all built-in registered Excel functions sorted ordinally by <see cref="SpreadsheetFormulaFunctionInfo.Name"/>.</summary>
    public static IReadOnlyList<SpreadsheetFormulaFunctionInfo> AllFunctions => Functions;

    /// <summary>Gets all distinct formula categories in deterministic ordinal order.</summary>
    public static IReadOnlyList<string> Categories => CategoryList;

    /// <summary>
    /// Returns all functions belonging to <paramref name="category"/> (case-insensitively), sorted ordinally by name.
    /// Returns an empty list if <paramref name="category"/> is null, whitespace, or unknown.
    /// </summary>
    public static IReadOnlyList<SpreadsheetFormulaFunctionInfo> GetByCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return Array.Empty<SpreadsheetFormulaFunctionInfo>();
        return ByCategory.TryGetValue(category.Trim(), out SpreadsheetFormulaFunctionInfo[]? items)
            ? items
            : Array.Empty<SpreadsheetFormulaFunctionInfo>();
    }

    /// <summary>
    /// Searches for formula functions whose names start with <paramref name="prefix"/> (case-insensitively,
    /// ignoring optional leading <c>'='</c> and <c>_xlfn.</c> prefixes). Returns <see cref="AllFunctions"/> when blank.
    /// </summary>
    public static IReadOnlyList<SpreadsheetFormulaFunctionInfo> Search(string? prefix)
    {
        string normalized = NormalizeQuery(prefix);
        if (normalized.Length == 0) return Functions;

        var matches = new List<SpreadsheetFormulaFunctionInfo>(16);
        for (int i = 0; i < Functions.Length; i++)
        {
            if (Functions[i].Name.StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
                matches.Add(Functions[i]);
        }

        return matches;
    }

    /// <summary>
    /// Searches for formula functions with ranked ordering (exact match, then prefix matches, then substring matches),
    /// stripping any leading <c>'='</c> and <c>_xlfn.</c>/<c>_xlfn._xlws.</c>/<c>_xlfn._xlpm.</c> prefixes,
    /// with optional <paramref name="category"/> filtering and <paramref name="maxResults"/> cap (<c>&lt;= 0</c> = unlimited).
    /// </summary>
    public static IReadOnlyList<SpreadsheetFormulaFunctionInfo> Search(
        string? query,
        string? category = null,
        int maxResults = 0)
    {
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> pool = string.IsNullOrWhiteSpace(category)
            ? Functions
            : GetByCategory(category);
        if (pool.Count == 0) return Array.Empty<SpreadsheetFormulaFunctionInfo>();

        string normalized = NormalizeQuery(query);
        if (normalized.Length == 0) return ApplyCap(pool, maxResults);

        SpreadsheetFormulaFunctionInfo? exact = null;
        var prefixMatches = new List<SpreadsheetFormulaFunctionInfo>(16);
        var substringMatches = new List<SpreadsheetFormulaFunctionInfo>(16);

        for (int i = 0; i < pool.Count; i++)
        {
            SpreadsheetFormulaFunctionInfo item = pool[i];
            if (item.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase)) exact = item;
            else if (item.Name.StartsWith(normalized, StringComparison.OrdinalIgnoreCase)) prefixMatches.Add(item);
            else if (item.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase)) substringMatches.Add(item);
        }

        int total = (exact is not null ? 1 : 0) + prefixMatches.Count + substringMatches.Count;
        if (total == 0) return Array.Empty<SpreadsheetFormulaFunctionInfo>();

        int cap = maxResults > 0 ? Math.Min(maxResults, total) : total;
        var ranked = new List<SpreadsheetFormulaFunctionInfo>(cap);
        if (exact is not null && ranked.Count < cap) ranked.Add(exact);
        for (int i = 0; i < prefixMatches.Count && ranked.Count < cap; i++) ranked.Add(prefixMatches[i]);
        for (int i = 0; i < substringMatches.Count && ranked.Count < cap; i++) ranked.Add(substringMatches[i]);
        return ranked;
    }

    /// <summary>
    /// Attempts to retrieve catalog metadata for an exact function <paramref name="name"/> (case-insensitively,
    /// stripping optional leading <c>'='</c> and <c>_xlfn.</c>/<c>_xlfn._xlws.</c>/<c>_xlfn._xlpm.</c> prefixes).
    /// </summary>
    public static bool TryGet(string? name, out SpreadsheetFormulaFunctionInfo? info)
    {
        string normalized = NormalizeQuery(name);
        if (normalized.Length == 0)
        {
            info = null;
            return false;
        }

        return ByName.TryGetValue(normalized, out info);
    }

    private static string NormalizeQuery(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        if (span.StartsWith('=')) span = span[1..].TrimStart();
        return span.IsEmpty ? string.Empty : SpreadsheetFormulaParser.NormalizeFunctionName(span.ToString());
    }

    private static IReadOnlyList<SpreadsheetFormulaFunctionInfo> ApplyCap(
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> source,
        int maxResults)
    {
        if (maxResults <= 0 || maxResults >= source.Count) return source;
        var capped = new SpreadsheetFormulaFunctionInfo[maxResults];
        for (int i = 0; i < maxResults; i++) capped[i] = source[i];
        return capped;
    }

    private static SpreadsheetFormulaFunctionInfo[] BuildSortedCatalog()
    {
        SpreadsheetFormulaFunctionInfo[] mathStat = GetMathStatEntries();
        SpreadsheetFormulaFunctionInfo[] textDateFin = GetTextDateFinEntries();
        SpreadsheetFormulaFunctionInfo[] lookupEngDb = GetLookupEngDbEntries();

        var items = new SpreadsheetFormulaFunctionInfo[mathStat.Length + textDateFin.Length + lookupEngDb.Length];
        mathStat.CopyTo(items, 0);
        textDateFin.CopyTo(items, mathStat.Length);
        lookupEngDb.CopyTo(items, mathStat.Length + textDateFin.Length);

        Array.Sort(items, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return items;
    }

    private static FrozenDictionary<string, SpreadsheetFormulaFunctionInfo> BuildLookup(SpreadsheetFormulaFunctionInfo[] items)
    {
        var map = new Dictionary<string, SpreadsheetFormulaFunctionInfo>(items.Length, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Length; i++) map[items[i].Name] = items[i];
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static string[] BuildCategories(SpreadsheetFormulaFunctionInfo[] items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>(16);
        for (int i = 0; i < items.Length; i++)
        {
            if (seen.Add(items[i].Category)) list.Add(items[i].Category);
        }

        list.Sort(StringComparer.Ordinal);
        return list.ToArray();
    }

    private static FrozenDictionary<string, SpreadsheetFormulaFunctionInfo[]> BuildCategoryLookup(SpreadsheetFormulaFunctionInfo[] items)
    {
        var groups = new Dictionary<string, List<SpreadsheetFormulaFunctionInfo>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Length; i++)
        {
            SpreadsheetFormulaFunctionInfo item = items[i];
            if (!groups.TryGetValue(item.Category, out List<SpreadsheetFormulaFunctionInfo>? bucket))
            {
                bucket = new List<SpreadsheetFormulaFunctionInfo>(32);
                groups[item.Category] = bucket;
            }

            bucket.Add(item);
        }

        var frozen = new Dictionary<string, SpreadsheetFormulaFunctionInfo[]>(groups.Count, StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, List<SpreadsheetFormulaFunctionInfo>> kv in groups) frozen[kv.Key] = kv.Value.ToArray();
        return frozen.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
