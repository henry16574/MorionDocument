using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Provides OpenXML SpreadsheetML formula compatibility helpers for Excel 2010–365 future functions
/// (<c>_xlfn.</c> / <c>_xlfn._xlws.</c> / <c>_xlpm.</c> prefixes), dynamic array metadata (<c>xl/metadata.xml</c>),
/// external workbook reference detection, and <c>xl/calcChain.xml</c> invalidation.
/// </summary>
public static partial class ExcelFormulaXmlCompatibility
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
        var root = new XElement(S + "metadata", new XAttribute(XNamespace.Xmlns + "xda", Xda.NamespaceName));
        bool mutated = false;
        int typeIdx = EnsureMetadataType(root, S, "XLDAPR", isCellMeta: true, ref mutated);
        int futureIdx = EnsureFutureBlock(EnsureFutureMetadata(root, S, "XLDAPR", ref mutated), S, isRichValue: false, rvIdx0Based: 0, ref mutated);
        EnsureMetadataBlock(root, S, "cellMetadata", typeIdx, futureIdx, ref mutated);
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
                if (isCalcChain) rel.Remove();
            }
        }
    }

    internal static int EnsureDynamicArrayMetadataPart(TemplatePackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (!package.XmlParts.TryGetValue(MetadataPartPath, out XDocument? existingDoc) || existingDoc.Root is null)
        {
            package.XmlParts[MetadataPartPath] = BuildDynamicArrayMetadataXml();
            EnsureMetadataPackageWiring(package, markDirty: true);
            return 1;
        }

        return EnsureMetadataEntryCore(package, existingDoc.Root, isRichValue: false, rvIdx0Based: 0, forceDirty: false);
    }

    internal static int AppendRichValueMetadataEntry(TemplatePackage package, int richValueIndex0Based)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (!package.XmlParts.TryGetValue(MetadataPartPath, out XDocument? existingDoc) || existingDoc.Root is null)
        {
            existingDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(S + "metadata",
                    new XAttribute(XNamespace.Xmlns + "x", S.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "xlrd", SpreadsheetRichDataXmlWriter.Xlrd.NamespaceName)));
            package.XmlParts[MetadataPartPath] = existingDoc;
        }

        return EnsureMetadataEntryCore(package, existingDoc.Root!, isRichValue: true, rvIdx0Based: richValueIndex0Based, forceDirty: true);
    }

    private static int EnsureMetadataEntryCore(TemplatePackage package, XElement root, bool isRichValue, int rvIdx0Based, bool forceDirty)
    {
        XNamespace s = root.Name.Namespace == XNamespace.None ? S : root.Name.Namespace;
        string prefix = isRichValue ? "xlrd" : "xda";
        XNamespace extNs = isRichValue ? SpreadsheetRichDataXmlWriter.Xlrd : Xda;
        string typeName = isRichValue ? "XLRICHVALUE" : "XLDAPR";
        string blockContainer = isRichValue ? "valueMetadata" : "cellMetadata";

        bool mutated = forceDirty;
        if (root.GetPrefixOfNamespace(extNs) is null && root.Attribute(XNamespace.Xmlns + prefix) is null)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + prefix, extNs.NamespaceName));
            mutated = true;
        }

        int typeIdx = EnsureMetadataType(root, s, typeName, isCellMeta: !isRichValue, ref mutated);
        XElement futureEl = EnsureFutureMetadata(root, s, typeName, ref mutated);
        int futureIdx = EnsureFutureBlock(futureEl, s, isRichValue, rvIdx0Based, ref mutated);
        int metaIdx = EnsureMetadataBlock(root, s, blockContainer, typeIdx, futureIdx, ref mutated);
        EnsureMetadataPackageWiring(package, markDirty: mutated);
        return metaIdx;
    }

    private static void EnsureMetadataPackageWiring(TemplatePackage package, bool markDirty)
    {
        if (markDirty) package.MarkDirty(MetadataPartPath);
        package.SetOverrideContentType(MetadataPartPath, MetadataContentType);
        XDocument wbRels = package.GetOrCreateRels("xl/workbook.xml");
        bool hasRel = wbRels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" &&
            (string.Equals((string?)e.Attribute("Type"), RelSheetMetadata, StringComparison.OrdinalIgnoreCase) ||
             string.Equals((string?)e.Attribute("Target"), "metadata.xml", StringComparison.OrdinalIgnoreCase)));
        if (!hasRel) package.AddRelationship("xl/workbook.xml", RelSheetMetadata, "metadata.xml");
    }

    private static int EnsureMetadataType(XElement root, XNamespace s, string typeName, bool isCellMeta, ref bool mutated)
    {
        XElement? typesEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "metadataTypes");
        if (typesEl is null)
        {
            typesEl = new XElement(s + "metadataTypes", new XAttribute("count", "0"));
            InsertMetadataChildInOrder(root, typesEl);
            mutated = true;
        }

        int idx = 0;
        foreach (XElement mt in typesEl.Elements().Where(e => e.Name.LocalName == "metadataType"))
        {
            idx++;
            if (string.Equals((string?)mt.Attribute("name"), typeName, StringComparison.OrdinalIgnoreCase)) return idx;
        }

        var added = new XElement(s + "metadataType",
            new XAttribute("name", typeName), new XAttribute("minSupportedVersion", "120000"),
            new XAttribute("copy", "1"), new XAttribute("pasteAll", "1"), new XAttribute("pasteValues", "1"),
            new XAttribute("merge", "1"), new XAttribute("splitFirst", "1"), new XAttribute("rowColShift", "1"),
            new XAttribute("clearFormats", "1"), new XAttribute("clearComments", "1"),
            new XAttribute("assign", "1"), new XAttribute("coerce", "1"));
        if (isCellMeta) added.Add(new XAttribute("cellMeta", "1"));
        typesEl.Add(added);
        typesEl.SetAttributeValue("count", (idx + 1).ToString(CultureInfo.InvariantCulture));
        mutated = true;
        return idx + 1;
    }

    private static XElement EnsureFutureMetadata(XElement root, XNamespace s, string name, ref bool mutated)
    {
        XElement? existing = root.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "futureMetadata" &&
            string.Equals((string?)e.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var created = new XElement(s + "futureMetadata", new XAttribute("name", name), new XAttribute("count", "0"));
        InsertMetadataChildInOrder(root, created);
        mutated = true;
        return created;
    }

    private static int EnsureFutureBlock(XElement futureEl, XNamespace s, bool isRichValue, int rvIdx0Based, ref bool mutated)
    {
        int idx = 0;
        foreach (XElement bk in futureEl.Elements().Where(e => e.Name.LocalName == "bk"))
        {
            if (isRichValue)
            {
                XElement? rvb = bk.Descendants().FirstOrDefault(e => e.Name.LocalName == "rvb");
                if (rvb is not null &&
                    int.TryParse((string?)rvb.Attribute("i"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) &&
                    parsed == rvIdx0Based) return idx;
            }
            else
            {
                XElement? dap = bk.Descendants().FirstOrDefault(e => e.Name.LocalName == "dynamicArrayProperties");
                if (dap is not null &&
                    ((string?)dap.Attribute("fDynamic") is "1" or "true") &&
                    ((string?)dap.Attribute("fCollapsed") is null or "0" or "false")) return idx;
            }
            idx++;
        }

        XElement payload = isRichValue
            ? new XElement(s + "ext", new XAttribute("uri", SpreadsheetRichDataXmlWriter.RichValueExtUri),
                new XElement(SpreadsheetRichDataXmlWriter.Xlrd + "rvb", new XAttribute("i", rvIdx0Based.ToString(CultureInfo.InvariantCulture))))
            : new XElement(s + "ext", new XAttribute("uri", DynamicArrayExtUri),
                new XElement(Xda + "dynamicArrayProperties", new XAttribute("fDynamic", "1"), new XAttribute("fCollapsed", "0")));
        futureEl.Add(new XElement(s + "bk", new XElement(s + "extLst", payload)));
        futureEl.SetAttributeValue("count", (idx + 1).ToString(CultureInfo.InvariantCulture));
        mutated = true;
        return idx;
    }

    private static int EnsureMetadataBlock(XElement root, XNamespace s, string containerName, int typeIdx, int futureIdx, ref bool mutated)
    {
        XElement? container = root.Elements().FirstOrDefault(e => e.Name.LocalName == containerName);
        if (container is null)
        {
            container = new XElement(s + containerName, new XAttribute("count", "0"));
            InsertMetadataChildInOrder(root, container);
            mutated = true;
        }

        int idx = 0;
        foreach (XElement bk in container.Elements().Where(e => e.Name.LocalName == "bk"))
        {
            idx++;
            List<XElement> rcs = bk.Elements().Where(e => e.Name.LocalName == "rc").ToList();
            if (rcs.Count == 1 &&
                int.TryParse((string?)rcs[0].Attribute("t"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) &&
                int.TryParse((string?)rcs[0].Attribute("v"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) &&
                t == typeIdx && v == futureIdx) return idx;
        }

        container.Add(new XElement(s + "bk",
            new XElement(s + "rc",
                new XAttribute("t", typeIdx.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("v", futureIdx.ToString(CultureInfo.InvariantCulture)))));
        container.SetAttributeValue("count", (idx + 1).ToString(CultureInfo.InvariantCulture));
        mutated = true;
        return idx + 1;
    }

    private static void InsertMetadataChildInOrder(XElement root, XElement child)
    {
        static int Order(string localName) => localName switch
        {
            "metadataTypes" => 0, "metadataStrings" => 1, "mdxMetadata" => 2,
            "futureMetadata" => 3, "cellMetadata" => 4, "valueMetadata" => 5, "extLst" => 6, _ => 7
        };
        int targetOrder = Order(child.Name.LocalName);
        XElement? after = root.Elements().FirstOrDefault(e => Order(e.Name.LocalName) > targetOrder);
        if (after is not null) after.AddBeforeSelf(child);
        else root.Add(child);
    }
}
