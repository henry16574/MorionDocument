using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Provides OpenXML SpreadsheetML formula compatibility helpers for Excel 2010–365 future functions
/// (<c>_xlfn.</c> / <c>_xlfn._xlws.</c> / <c>_xlpm.</c> prefixes), dynamic array metadata (<c>xl/metadata.xml</c>),
/// external workbook reference detection, and <c>xl/calcChain.xml</c> invalidation.
/// </summary>
public static class ExcelFormulaXmlCompatibility
{
    internal const string MetadataPartPath = "xl/metadata.xml";
    internal const string CalcChainPartPath = "xl/calcChain.xml";
    internal const string RelSheetMetadata = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata";
    internal const string RelCalcChain = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain";
    internal const string MetadataContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml";
    internal const string DynamicArrayNamespace = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";
    internal const string DynamicArrayExtUri = "{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}";

    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Xda = DynamicArrayNamespace;

    /// <summary>
    /// Functions requiring the <c>_xlfn._xlws.</c> OpenXML prefix in saved worksheet <c>&lt;f&gt;</c> elements.
    /// </summary>
    private static readonly FrozenSet<string> XlwsFunctions = FrozenSet.ToFrozenSet(
        new[]
        {
            "FILTER",
            "SORT",
            "PY"
        },
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Excel 2010–365 future functions requiring the <c>_xlfn.</c> OpenXML prefix in saved worksheet <c>&lt;f&gt;</c> elements.
    /// </summary>
    private static readonly FrozenSet<string> XlfnFunctions = FrozenSet.ToFrozenSet(
        new[]
        {
            // Excel 365 / 2021 / 2024 Dynamic Array, Lambda & Text/Regex functions
            "XLOOKUP", "XMATCH", "SORTBY", "UNIQUE", "SEQUENCE", "RANDARRAY",
            "LET", "LAMBDA", "MAP", "REDUCE", "SCAN", "BYROW", "BYCOL", "MAKEARRAY", "ISOMITTED",
            "VSTACK", "HSTACK", "TOCOL", "TOROW", "WRAPROWS", "WRAPCOLS",
            "TAKE", "DROP", "CHOOSEROWS", "CHOOSECOLS", "EXPAND",
            "TEXTBEFORE", "TEXTAFTER", "TEXTSPLIT", "VALUETOTEXT", "ARRAYTOTEXT",
            "GROUPBY", "PIVOTBY", "PERCENTOF",
            "REGEXTEST", "REGEXEXTRACT", "REGEXREPLACE",
            "TRIMRANGE", "IMAGE", "SINGLE", "ANCHORARRAY",
            "STOCKHISTORY", "TRANSLATE", "DETECTLANGUAGE", "COPILOT", "FIELDVALUE",

            // Excel 2016 / 2019
            "IFS", "SWITCH", "MAXIFS", "MINIFS", "TEXTJOIN", "CONCAT",
            "FORECAST.ETS", "FORECAST.ETS.CONFINT", "FORECAST.ETS.SEASONALITY", "FORECAST.ETS.STAT", "FORECAST.LINEAR",

            // Excel 2013
            "ACOT", "ACOTH", "ARABIC", "BASE", "BINOM.DIST.RANGE",
            "BITAND", "BITLSHIFT", "BITOR", "BITRSHIFT", "BITXOR",
            "CEILING.MATH", "COMBINA", "COT", "COTH", "CSC", "CSCH",
            "DAYS", "DECIMAL", "ENCODEURL", "FILTERXML", "FLOOR.MATH", "FORMULATEXT",
            "GAMMA", "GAUSS", "IFNA",
            "IMCOSH", "IMCOT", "IMCSC", "IMCSCH", "IMSEC", "IMSECH", "IMSINH", "IMTAN",
            "ISFORMULA", "ISOWEEKNUM", "MUNIT", "NUMBERVALUE", "PDURATION", "PERMUTATIONA",
            "PHI", "RRI", "SEC", "SECH", "SHEET", "SHEETS", "SKEW.P",
            "UNICHAR", "UNICODE", "WEBSERVICE", "XOR",

            // Excel 2010
            "AGGREGATE", "BETA.DIST", "BETA.INV", "BINOM.DIST", "BINOM.INV",
            "CEILING.PRECISE", "CHISQ.DIST", "CHISQ.DIST.RT", "CHISQ.INV", "CHISQ.INV.RT", "CHISQ.TEST",
            "CONFIDENCE.NORM", "CONFIDENCE.T", "COVARIANCE.P", "COVARIANCE.S",
            "ECMA.CEILING", "ERF.PRECISE", "ERFC.PRECISE", "EXPON.DIST",
            "F.DIST", "F.DIST.RT", "F.INV", "F.INV.RT", "F.TEST",
            "FLOOR.PRECISE", "GAMMA.DIST", "GAMMA.INV", "GAMMALN.PRECISE",
            "HYPGEOM.DIST", "ISO.CEILING", "LOGNORM.DIST", "LOGNORM.INV",
            "MODE.MULT", "MODE.SNGL", "NEGBINOM.DIST", "NETWORKDAYS.INTL",
            "NORM.DIST", "NORM.INV", "NORM.S.DIST", "NORM.S.INV",
            "PERCENTILE.EXC", "PERCENTILE.INC", "PERCENTRANK.EXC", "PERCENTRANK.INC",
            "POISSON.DIST", "QUARTILE.EXC", "QUARTILE.INC", "RANK.AVG", "RANK.EQ",
            "STDEV.P", "STDEV.S", "T.DIST", "T.DIST.2T", "T.DIST.RT", "T.INV", "T.INV.2T", "T.TEST",
            "VAR.P", "VAR.S", "WEIBULL.DIST", "WORKDAY.INTL", "Z.TEST"
        },
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Functions whose results participate in Excel 365 dynamic array spilling (<c>xda:dynamicArrayProperties</c> + <c>cm="1"</c>).
    /// </summary>
    private static readonly FrozenSet<string> DynamicArrayFunctions = FrozenSet.ToFrozenSet(
        new[]
        {
            "FILTER", "SORT", "SORTBY", "UNIQUE", "SEQUENCE", "RANDARRAY",
            "XLOOKUP", "XMATCH", "VSTACK", "HSTACK", "TOCOL", "TOROW",
            "WRAPROWS", "WRAPCOLS", "TAKE", "DROP", "CHOOSEROWS", "CHOOSECOLS", "EXPAND",
            "TEXTSPLIT", "GROUPBY", "PIVOTBY", "MAP", "SCAN", "BYROW", "BYCOL", "MAKEARRAY",
            "TRIMRANGE", "ANCHORARRAY", "FREQUENCY", "TRANSPOSE", "MUNIT", "MODE.MULT",
            "STOCKHISTORY", "REGEXEXTRACT"
        },
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="functionName"/> requires the <c>_xlfn._xlws.</c> XML prefix.
    /// </summary>
    public static bool RequiresXlwsPrefix(ReadOnlySpan<char> functionName) =>
        XlwsFunctions.GetAlternateLookup<ReadOnlySpan<char>>().Contains(functionName);

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="functionName"/> requires the <c>_xlfn.</c> XML prefix.
    /// </summary>
    public static bool RequiresXlfnPrefix(ReadOnlySpan<char> functionName) =>
        XlfnFunctions.GetAlternateLookup<ReadOnlySpan<char>>().Contains(functionName);

    /// <summary>
    /// Rewrites unprefixed Excel 2010–365 future function calls (and <c>LET</c>/<c>LAMBDA</c> lexical parameters)
    /// outside string/sheet/bracket literals to carry their required <c>_xlfn.</c>, <c>_xlfn._xlws.</c>, or <c>_xlpm.</c> prefixes.
    /// Returns the original <paramref name="formula"/> instance with zero allocations when no rewrite is needed.
    /// </summary>
    public static string AddXmlCompatibilityPrefixes(string formula)
    {
        if (string.IsNullOrEmpty(formula) || formula.IndexOf('(') < 0)
        {
            return formula;
        }

        ReadOnlySpan<char> span = formula.AsSpan();
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup = XlwsFunctions.GetAlternateLookup<ReadOnlySpan<char>>();
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup = XlfnFunctions.GetAlternateLookup<ReadOnlySpan<char>>();

        bool needsRewrite = false;
        bool hasLetOrLambda = false;
        int i = 0;
        while (i < span.Length)
        {
            char c = span[i];
            if (c == '"')
            {
                i = SkipStringLiteral(span, i);
                continue;
            }

            if (c == '\'')
            {
                i = SkipQuotedSheetName(span, i);
                continue;
            }

            if (c == '[')
            {
                i = SkipBracketedSegment(span, i);
                continue;
            }

            if (IsIdentifierStart(c))
            {
                int start = i;
                i++;
                while (i < span.Length && IsIdentifierPart(span[i]))
                {
                    i++;
                }

                int nextNonSpace = SkipSpaces(span, i);
                if (nextNonSpace < span.Length && span[nextNonSpace] == '(' && !IsPrecededByMemberOrSheet(span, start))
                {
                    ReadOnlySpan<char> ident = span[start..i];
                    if (ident.Equals("LET", StringComparison.OrdinalIgnoreCase) ||
                        ident.Equals("LAMBDA", StringComparison.OrdinalIgnoreCase) ||
                        ident.Equals("_xlfn.LET", StringComparison.OrdinalIgnoreCase) ||
                        ident.Equals("_xlfn.LAMBDA", StringComparison.OrdinalIgnoreCase))
                    {
                        hasLetOrLambda = true;
                        needsRewrite = true;
                        break;
                    }

                    if (!HasKnownXmlPrefix(ident) && (xlwsLookup.Contains(ident) || xlfnLookup.Contains(ident)))
                    {
                        needsRewrite = true;
                        break;
                    }
                }

                continue;
            }

            i++;
        }

        if (!needsRewrite)
        {
            return formula;
        }

        if (hasLetOrLambda)
        {
            return RewriteWithLexicalParams(formula, xlwsLookup, xlfnLookup);
        }

        return RewriteFunctionPrefixesOnly(formula, xlwsLookup, xlfnLookup);
    }

    /// <summary>
    /// Detects whether <paramref name="formula"/> invokes an Excel 365 dynamic-array function or uses the spill-range
    /// operator (<c>#</c>) so <c>xl/metadata.xml</c> and <c>cm="1"</c> should be emitted.
    /// </summary>
    public static bool IsDynamicArrayFormula(string? formula)
    {
        if (string.IsNullOrEmpty(formula))
        {
            return false;
        }

        ReadOnlySpan<char> span = formula.AsSpan();
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> daLookup = DynamicArrayFunctions.GetAlternateLookup<ReadOnlySpan<char>>();

        int i = 0;
        while (i < span.Length)
        {
            char c = span[i];
            if (c == '"')
            {
                i = SkipStringLiteral(span, i);
                continue;
            }

            if (c == '\'')
            {
                i = SkipQuotedSheetName(span, i);
                continue;
            }

            if (c == '[')
            {
                i = SkipBracketedSegment(span, i);
                continue;
            }

            if (c == '#' && i > 0 && char.IsAsciiDigit(span[i - 1]))
            {
                return true;
            }

            if (IsIdentifierStart(c))
            {
                int start = i;
                i++;
                while (i < span.Length && IsIdentifierPart(span[i]))
                {
                    i++;
                }

                int nextNonSpace = SkipSpaces(span, i);
                if (nextNonSpace < span.Length && span[nextNonSpace] == '(' && !IsPrecededByMemberOrSheet(span, start))
                {
                    ReadOnlySpan<char> ident = StripKnownXmlPrefixes(span[start..i]);
                    if (daLookup.Contains(ident))
                    {
                        return true;
                    }
                }

                continue;
            }

            i++;
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="formula"/> references an external workbook
    /// (for example, <c>[1]Sheet1!A1</c> or <c>'[Book1.xlsx]Sheet1'!A1</c>) outside string literals.
    /// </summary>
    public static bool ContainsExternalWorkbookReference(string? formula)
    {
        if (string.IsNullOrEmpty(formula) || formula.IndexOf('[') < 0 || formula.IndexOf('!') < 0)
        {
            return false;
        }

        ReadOnlySpan<char> span = formula.AsSpan();
        int i = 0;
        while (i < span.Length)
        {
            char c = span[i];
            if (c == '"')
            {
                i = SkipStringLiteral(span, i);
                continue;
            }

            if (c == '\'')
            {
                int start = i;
                int end = SkipQuotedSheetName(span, i);
                int after = SkipSpaces(span, end);
                if (after < span.Length && span[after] == '!')
                {
                    ReadOnlySpan<char> inner = span.Slice(start + 1, Math.Max(0, end - start - 2));
                    int openBracket = inner.IndexOf('[');
                    if (openBracket >= 0 && inner[(openBracket + 1)..].IndexOf(']') > 0)
                    {
                        return true;
                    }
                }

                i = end;
                continue;
            }

            if (c == '[')
            {
                bool precededByIdent = i > 0 && (char.IsAsciiLetterOrDigit(span[i - 1]) || span[i - 1] == '_' || span[i - 1] == ']');
                int end = SkipBracketedSegment(span, i);
                if (!precededByIdent && end > i + 2 && end < span.Length)
                {
                    int scan = end;
                    while (scan < span.Length && (IsIdentifierPart(span[scan]) || span[scan] == ':' || span[scan] == ' '))
                    {
                        scan++;
                    }

                    if (scan < span.Length && span[scan] == '!')
                    {
                        return true;
                    }
                }

                i = end;
                continue;
            }

            i++;
        }

        return false;
    }

    /// <summary>
    /// Builds a valid OpenXML <c>xl/metadata.xml</c> document registering Excel 365 dynamic array cell metadata
    /// (<c>XLDAPR</c> / <c>xda:dynamicArrayProperties</c>) referenced by worksheet cells with <c>cm="1"</c>.
    /// </summary>
    public static XDocument BuildDynamicArrayMetadataXml()
    {
        var root = new XElement(S + "metadata",
            new XAttribute(XNamespace.Xmlns + "xda", Xda.NamespaceName),
            new XElement(S + "metadataTypes",
                new XAttribute("count", "1"),
                new XElement(S + "metadataType",
                    new XAttribute("name", "XLDAPR"),
                    new XAttribute("minSupportedVersion", "120000"),
                    new XAttribute("copy", "1"),
                    new XAttribute("pasteAll", "1"),
                    new XAttribute("pasteValues", "1"),
                    new XAttribute("merge", "1"),
                    new XAttribute("splitFirst", "1"),
                    new XAttribute("rowColShift", "1"),
                    new XAttribute("clearFormats", "1"),
                    new XAttribute("clearComments", "1"),
                    new XAttribute("assign", "1"),
                    new XAttribute("coerce", "1"),
                    new XAttribute("cellMeta", "1"))),
            new XElement(S + "futureMetadata",
                new XAttribute("name", "XLDAPR"),
                new XAttribute("count", "1"),
                new XElement(S + "bk",
                    new XElement(S + "extLst",
                        new XElement(S + "ext",
                            new XAttribute("uri", DynamicArrayExtUri),
                            new XElement(Xda + "dynamicArrayProperties",
                                new XAttribute("fDynamic", "1"),
                                new XAttribute("fCollapsed", "0")))))),
            new XElement(S + "cellMetadata",
                new XAttribute("count", "1"),
                new XElement(S + "bk",
                    new XElement(S + "rc",
                        new XAttribute("t", "1"),
                        new XAttribute("v", "0")))));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static void RemoveCalcChain(TemplatePackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        package.XmlParts.Remove(CalcChainPartPath);
        package.BinaryParts.Remove(CalcChainPartPath);
        package.RemoveOverrideContentType(CalcChainPartPath);

        string wbRelsPath = TemplatePackage.BuildRelsPath("xl/workbook.xml");
        if (package.XmlParts.TryGetValue(wbRelsPath, out XDocument? wbRels) && wbRels.Root is not null)
        {
            foreach (XElement rel in wbRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship").ToList())
            {
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                bool isCalcChain =
                    string.Equals(type, RelCalcChain, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(type) && type.EndsWith("/calcChain", StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(target) &&
                     string.Equals(OoxmlPackageValidator.ResolveTargetPath("xl", target), CalcChainPartPath, StringComparison.OrdinalIgnoreCase));
                if (isCalcChain)
                {
                    rel.Remove();
                }
            }
        }
    }

    internal static void EnsureDynamicArrayMetadataPart(TemplatePackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (!package.XmlParts.TryGetValue(MetadataPartPath, out XDocument? existingDoc) || existingDoc.Root is null)
        {
            package.XmlParts[MetadataPartPath] = BuildDynamicArrayMetadataXml();
        }
        else
        {
            bool hasXldapr = existingDoc.Root.Descendants()
                .Any(e => e.Name.LocalName == "metadataType" &&
                          string.Equals((string?)e.Attribute("name"), "XLDAPR", StringComparison.OrdinalIgnoreCase));
            if (!hasXldapr)
            {
                XElement? valMeta = existingDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "valueMetadata");
                int rvCount = valMeta is not null
                    ? valMeta.Elements().Count(e => e.Name.LocalName == "bk")
                    : 0;
                XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                package.XmlParts[MetadataPartPath] = SpreadsheetRichDataXmlWriter.BuildCombinedMetadataXml(
                    hasDynamicArray: true,
                    richValueRecordCount: rvCount,
                    s);
                package.MarkDirty(MetadataPartPath);
            }
        }

        package.SetOverrideContentType(MetadataPartPath, MetadataContentType);
        XDocument wbRels = package.GetOrCreateRels("xl/workbook.xml");
        bool hasRel = wbRels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" &&
            (string.Equals((string?)e.Attribute("Type"), RelSheetMetadata, StringComparison.OrdinalIgnoreCase) ||
             string.Equals((string?)e.Attribute("Target"), "metadata.xml", StringComparison.OrdinalIgnoreCase)));
        if (!hasRel)
        {
            package.AddRelationship("xl/workbook.xml", RelSheetMetadata, "metadata.xml");
        }
    }

    private static string RewriteFunctionPrefixesOnly(
        string formula,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        ReadOnlySpan<char> span = formula.AsSpan();
        var sb = new StringBuilder(formula.Length + 24);
        int lastCopied = 0;
        int i = 0;

        while (i < span.Length)
        {
            char c = span[i];
            if (c == '"') { i = SkipStringLiteral(span, i); continue; }
            if (c == '\'') { i = SkipQuotedSheetName(span, i); continue; }
            if (c == '[') { i = SkipBracketedSegment(span, i); continue; }

            if (IsIdentifierStart(c))
            {
                int start = i;
                i++;
                while (i < span.Length && IsIdentifierPart(span[i])) i++;

                int nextNonSpace = SkipSpaces(span, i);
                if (nextNonSpace < span.Length && span[nextNonSpace] == '(' && !IsPrecededByMemberOrSheet(span, start))
                {
                    ReadOnlySpan<char> ident = span[start..i];
                    if (!HasKnownXmlPrefix(ident))
                    {
                        string? prefix = xlwsLookup.Contains(ident)
                            ? "_xlfn._xlws."
                            : (xlfnLookup.Contains(ident) ? "_xlfn." : null);
                        if (prefix is not null)
                        {
                            sb.Append(span[lastCopied..start]);
                            sb.Append(prefix);
                            sb.Append(ident);
                            lastCopied = i;
                        }
                    }
                }

                continue;
            }

            i++;
        }

        if (lastCopied == 0)
        {
            return formula;
        }

        sb.Append(span[lastCopied..]);
        return sb.ToString();
    }

    private static string RewriteWithLexicalParams(
        string formula,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        ReadOnlySpan<char> span = formula.AsSpan();
        var sb = new StringBuilder(formula.Length + 48);
        var scopeStack = new List<HashSet<string>>(4);
        RewriteSlice(span, 0, span.Length, sb, scopeStack, xlwsLookup, xlfnLookup);
        string rewritten = sb.ToString();
        return string.Equals(rewritten, formula, StringComparison.Ordinal) ? formula : rewritten;
    }

    private static void RewriteSlice(
        ReadOnlySpan<char> span,
        int startIndex,
        int endIndex,
        StringBuilder sb,
        List<HashSet<string>> scopeStack,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        int i = startIndex;
        while (i < endIndex)
        {
            char c = span[i];
            if (c == '"')
            {
                int next = Math.Min(endIndex, SkipStringLiteral(span, i));
                sb.Append(span[i..next]);
                i = next;
                continue;
            }

            if (c == '\'')
            {
                int next = Math.Min(endIndex, SkipQuotedSheetName(span, i));
                sb.Append(span[i..next]);
                i = next;
                continue;
            }

            if (c == '[')
            {
                int next = Math.Min(endIndex, SkipBracketedSegment(span, i));
                sb.Append(span[i..next]);
                i = next;
                continue;
            }

            if (IsIdentifierStart(c))
            {
                int identStart = i;
                i++;
                while (i < endIndex && IsIdentifierPart(span[i])) i++;
                ReadOnlySpan<char> ident = span[identStart..i];

                int nextNonSpace = SkipSpaces(span[..endIndex], i);
                bool isCall = nextNonSpace < endIndex && span[nextNonSpace] == '(';
                bool precededByMemberOrSheet = IsPrecededByMemberOrSheet(span, identStart);

                if (isCall && !precededByMemberOrSheet)
                {
                    ReadOnlySpan<char> bare = StripKnownXmlPrefixes(ident);
                    bool isLet = bare.Equals("LET", StringComparison.OrdinalIgnoreCase);
                    bool isLambda = bare.Equals("LAMBDA", StringComparison.OrdinalIgnoreCase);
                    if ((isLet || isLambda) && TryFindMatchingCloseParen(span, nextNonSpace, endIndex, out int closeParen))
                    {
                        if (!HasKnownXmlPrefix(ident))
                        {
                            sb.Append("_xlfn.");
                        }

                        sb.Append(ident);
                        sb.Append(span[i..(nextNonSpace + 1)]);
                        RewriteLetOrLambdaArgs(span, nextNonSpace + 1, closeParen, isLet, sb, scopeStack, xlwsLookup, xlfnLookup);
                        sb.Append(')');
                        i = closeParen + 1;
                        continue;
                    }

                    if (!HasKnownXmlPrefix(ident))
                    {
                        if (IsInLexicalScope(ident, scopeStack))
                        {
                            sb.Append("_xlpm.");
                            sb.Append(ident);
                            continue;
                        }

                        if (xlwsLookup.Contains(ident))
                        {
                            sb.Append("_xlfn._xlws.");
                            sb.Append(ident);
                            continue;
                        }

                        if (xlfnLookup.Contains(ident))
                        {
                            sb.Append("_xlfn.");
                            sb.Append(ident);
                            continue;
                        }
                    }

                    sb.Append(ident);
                    continue;
                }

                if (!precededByMemberOrSheet &&
                    !HasKnownXmlPrefix(ident) &&
                    IsInLexicalScope(ident, scopeStack))
                {
                    sb.Append("_xlpm.");
                }

                sb.Append(ident);
                continue;
            }

            sb.Append(c);
            i++;
        }
    }

    private static void RewriteLetOrLambdaArgs(
        ReadOnlySpan<char> span,
        int argsStart,
        int argsEnd,
        bool isLet,
        StringBuilder sb,
        List<HashSet<string>> scopeStack,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlwsLookup,
        FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> xlfnLookup)
    {
        List<(int Start, int End)> argRanges = SplitTopLevelArgs(span, argsStart, argsEnd);
        var localScope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        scopeStack.Add(localScope);
        try
        {
            for (int a = 0; a < argRanges.Count; a++)
            {
                if (a > 0) sb.Append(',');
                (int aStart, int aEnd) = argRanges[a];
                bool isParamDecl = isLet
                    ? (a % 2 == 0 && a + 1 < argRanges.Count)
                    : (a + 1 < argRanges.Count);

                if (isParamDecl)
                {
                    int trimStart = aStart;
                    while (trimStart < aEnd && char.IsWhiteSpace(span[trimStart])) trimStart++;
                    int trimEnd = aEnd;
                    while (trimEnd > trimStart && char.IsWhiteSpace(span[trimEnd - 1])) trimEnd--;
                    ReadOnlySpan<char> paramTok = span[trimStart..trimEnd];
                    if (paramTok.Length > 0 && IsValidSimpleParamToken(paramTok))
                    {
                        sb.Append(span[aStart..trimStart]);
                        ReadOnlySpan<char> bareParam = StripKnownXmlPrefixes(paramTok);
                        localScope.Add(bareParam.ToString());
                        if (!paramTok.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append("_xlpm.");
                        }

                        sb.Append(paramTok);
                        sb.Append(span[trimEnd..aEnd]);
                        continue;
                    }
                }

                RewriteSlice(span, aStart, aEnd, sb, scopeStack, xlwsLookup, xlfnLookup);
            }
        }
        finally
        {
            scopeStack.RemoveAt(scopeStack.Count - 1);
        }
    }

    private static List<(int Start, int End)> SplitTopLevelArgs(ReadOnlySpan<char> span, int start, int end)
    {
        var result = new List<(int Start, int End)>(4);
        int parenDepth = 0;
        int braceDepth = 0;
        int segStart = start;
        int i = start;
        while (i < end)
        {
            char c = span[i];
            if (c == '"') { i = Math.Min(end, SkipStringLiteral(span, i)); continue; }
            if (c == '\'') { i = Math.Min(end, SkipQuotedSheetName(span, i)); continue; }
            if (c == '[') { i = Math.Min(end, SkipBracketedSegment(span, i)); continue; }

            if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == '{') braceDepth++;
            else if (c == '}' && braceDepth > 0) braceDepth--;
            else if (c == ',' && parenDepth == 0 && braceDepth == 0)
            {
                result.Add((segStart, i));
                segStart = i + 1;
            }

            i++;
        }

        result.Add((segStart, end));
        return result;
    }

    private static bool TryFindMatchingCloseParen(ReadOnlySpan<char> span, int openParenIndex, int limit, out int closeParenIndex)
    {
        int depth = 0;
        int i = openParenIndex;
        while (i < limit)
        {
            char c = span[i];
            if (c == '"') { i = Math.Min(limit, SkipStringLiteral(span, i)); continue; }
            if (c == '\'') { i = Math.Min(limit, SkipQuotedSheetName(span, i)); continue; }
            if (c == '[') { i = Math.Min(limit, SkipBracketedSegment(span, i)); continue; }

            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                {
                    closeParenIndex = i;
                    return true;
                }
            }

            i++;
        }

        closeParenIndex = -1;
        return false;
    }

    private static bool IsInLexicalScope(ReadOnlySpan<char> ident, List<HashSet<string>> scopeStack)
    {
        if (scopeStack.Count == 0) return false;
        string name = ident.ToString();
        for (int i = scopeStack.Count - 1; i >= 0; i--)
        {
            if (scopeStack[i].Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidSimpleParamToken(ReadOnlySpan<char> tok)
    {
        if (tok.IsEmpty || !IsIdentifierStart(tok[0])) return false;
        for (int i = 1; i < tok.Length; i++)
        {
            if (!IsIdentifierPart(tok[i])) return false;
        }
        return true;
    }

    private static bool HasKnownXmlPrefix(ReadOnlySpan<char> ident) =>
        ident.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase) ||
        ident.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase) ||
        ident.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase);

    private static ReadOnlySpan<char> StripKnownXmlPrefixes(ReadOnlySpan<char> ident)
    {
        while (true)
        {
            if (ident.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase)) ident = ident[6..];
            else if (ident.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase)) ident = ident[6..];
            else if (ident.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase)) ident = ident[6..];
            else break;
        }

        return ident;
    }

    private static bool IsPrecededByMemberOrSheet(ReadOnlySpan<char> span, int start) =>
        start > 0 && (span[start - 1] == '!' || span[start - 1] == '.');

    private static bool IsIdentifierStart(char c) => char.IsAsciiLetter(c) || c == '_';

    private static bool IsIdentifierPart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.';

    private static int SkipSpaces(ReadOnlySpan<char> span, int index)
    {
        while (index < span.Length && span[index] == ' ') index++;
        return index;
    }

    private static int SkipStringLiteral(ReadOnlySpan<char> span, int index)
    {
        index++; // opening '"'
        while (index < span.Length)
        {
            if (span[index] == '"')
            {
                if (index + 1 < span.Length && span[index + 1] == '"')
                {
                    index += 2;
                    continue;
                }
                return index + 1;
            }
            index++;
        }
        return span.Length;
    }

    private static int SkipQuotedSheetName(ReadOnlySpan<char> span, int index)
    {
        index++; // opening '\''
        while (index < span.Length)
        {
            if (span[index] == '\'')
            {
                if (index + 1 < span.Length && span[index + 1] == '\'')
                {
                    index += 2;
                    continue;
                }
                return index + 1;
            }
            index++;
        }
        return span.Length;
    }

    private static int SkipBracketedSegment(ReadOnlySpan<char> span, int index)
    {
        int depth = 0;
        while (index < span.Length)
        {
            char ch = span[index];
            if (ch == '\'' && index + 1 < span.Length)
            {
                index += 2;
                continue;
            }
            if (ch == '[') depth++;
            else if (ch == ']')
            {
                depth--;
                if (depth == 0) return index + 1;
            }
            index++;
        }
        return span.Length;
    }
}
