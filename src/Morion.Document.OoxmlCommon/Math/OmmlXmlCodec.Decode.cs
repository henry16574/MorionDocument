using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Equations;

public static partial class OmmlXmlCodec
{
    /// <summary>
    /// Decodes an ECMA-376 <c>&lt;m:oMathPara&gt;</c>, <c>&lt;m:oMath&gt;</c>, or <c>&lt;a14:m&gt;</c> element back into a <see cref="MathRowNode"/> AST.
    /// </summary>
    public static MathRowNode FromOmmlElement(XElement? omml)
    {
        if (omml is null) return MathRowNode.Empty;

        string rootLocal = omml.Name.LocalName;
        if (rootLocal == "oMathPara")
        {
            return DecodeOmmlPara(omml);
        }

        if (rootLocal == "m" && omml.Name.Namespace == A14)
        {
            XElement? para = FindChild(omml, "oMathPara");
            if (para is not null)
            {
                return DecodeOmmlPara(para);
            }
        }

        XElement? target = rootLocal == "oMath"
            ? omml
            : FindDescendant(omml, "oMath") ?? omml;

        return DecodeContainer(target);
    }

    private static MathRowNode DecodeOmmlPara(XElement para)
    {
        XElement? firstOMath = null;
        List<XElement>? extraOMaths = null;

        foreach (XElement child in para.Elements())
        {
            if (child.Name.LocalName == "oMath")
            {
                if (firstOMath is null)
                {
                    firstOMath = child;
                }
                else
                {
                    extraOMaths ??= new List<XElement>(4) { firstOMath };
                    extraOMaths.Add(child);
                }
            }
        }

        if (firstOMath is null) return MathRowNode.Empty;
        if (extraOMaths is null) return DecodeContainer(firstOMath);

        var rows = new List<IReadOnlyList<MathNode>>(extraOMaths.Count);
        for (int i = 0; i < extraOMaths.Count; i++)
        {
            rows.Add([DecodeContainer(extraOMaths[i])]);
        }

        return new MathRowNode([new MathMatrixNode(rows, MathMatrixKind.Aligned)]);
    }

    /// <summary>Extracts readable linear Unicode text from any Word/PPT OMML element.</summary>
    public static string ExtractLinearText(XElement? omml) =>
        MathAstSerializer.ToUnicodeLinear(FromOmmlElement(omml));

    private static MathRowNode DecodeContainer(XElement container)
    {
        MathNode? n0 = null, n1 = null, n2 = null, n3 = null;
        List<MathNode>? list = null;
        int count = 0;

        foreach (XElement child in container.Elements())
        {
            MathNode? decoded = DecodeElement(child);
            if (decoded is null)
            {
                continue;
            }

            switch (count)
            {
                case 0: n0 = decoded; break;
                case 1: n1 = decoded; break;
                case 2: n2 = decoded; break;
                case 3: n3 = decoded; break;
                case 4:
                    list = new List<MathNode>(12) { n0!, n1!, n2!, n3!, decoded };
                    break;
                default:
                    list!.Add(decoded);
                    break;
            }

            count++;
        }

        if (count == 0) return MathRowNode.Empty;
        if (list is not null) return new MathRowNode(list);
        MathNode[] arr = count switch
        {
            1 => [n0!],
            2 => [n0!, n1!],
            3 => [n0!, n1!, n2!],
            _ => [n0!, n1!, n2!, n3!]
        };
        return new MathRowNode(arr);
    }

    private static MathNode DecodeSingleArg(XElement? arg)
    {
        if (arg is null) return EmptyIdentifierToken;
        MathRowNode row = DecodeContainer(arg);
        return row.Children.Count == 1 ? row.Children[0] : row;
    }

    private static MathNode? DecodeElement(XElement el)
    {
        string local = el.Name.LocalName;
        switch (local)
        {
            case "r":
            {
                string? firstText = null;
                StringBuilder? multiText = null;
                XElement? mRPr = null;
                XElement? wRPr = null;

                foreach (XElement child in el.Elements())
                {
                    string cName = child.Name.LocalName;
                    if (cName == "t")
                    {
                        if (firstText is null)
                        {
                            firstText = child.Value;
                        }
                        else
                        {
                            multiText ??= new StringBuilder(firstText.Length + child.Value.Length).Append(firstText);
                            multiText.Append(child.Value);
                        }
                    }
                    else if (cName == "rPr")
                    {
                        if (child.Name.Namespace == M)
                        {
                            mRPr ??= child;
                        }
                        else
                        {
                            wRPr ??= child;
                        }
                    }
                }

                string txt = multiText is not null ? multiText.ToString() : (firstText ?? string.Empty);
                if (txt == "\u25AF")
                {
                    return MathPlaceholderNode.Instance;
                }

                bool nor = false;
                string? sty = null;
                if (mRPr is not null)
                {
                    foreach (XElement mp in mRPr.Elements())
                    {
                        string mpName = mp.Name.LocalName;
                        if (mpName == "nor") nor = IsOmmlOnOffEnabled(mp);
                        else if (mpName == "sty" && sty is null) sty = GetValAttr(mp);
                    }
                }

                bool isBold = sty is "b" or "bi";
                bool isItalic = sty is "i" or "bi";
                if (wRPr is not null && (!isBold || !isItalic))
                {
                    foreach (XElement wp in wRPr.Elements())
                    {
                        string wpName = wp.Name.LocalName;
                        if (wpName == "b" && IsOmmlOnOffEnabled(wp)) isBold = true;
                        else if (wpName == "i" && IsOmmlOnOffEnabled(wp)) isItalic = true;
                    }

                    if (!isBold && (string?)wRPr.Attribute("b") is "1" or "true") isBold = true;
                    if (!isItalic && (string?)wRPr.Attribute("i") is "1" or "true") isItalic = true;
                }

                MathTokenKind kind = nor
                    ? (MathLatexCatalog.NamedFunctions.Contains(txt) ? MathTokenKind.FunctionName : MathTokenKind.Text)
                    : (txt.Length > 0 && char.IsDigit(txt[0]) ? MathTokenKind.Number
                       : IsSingleIdentifierGlyph(txt) ? MathTokenKind.Identifier
                       : MathTokenKind.Operator);
                return new MathTokenNode(txt, kind) { IsBold = isBold, IsItalic = isItalic };
            }

            case "f":
            {
                XElement? fPr = null, num = null, den = null;
                foreach (XElement child in el.Elements())
                {
                    switch (child.Name.LocalName)
                    {
                        case "fPr": fPr ??= child; break;
                        case "num": num ??= child; break;
                        case "den": den ??= child; break;
                    }
                }

                string? t = GetValAttr(FindChild(fPr, "type"));
                MathFractionKind fk = t switch
                {
                    "skw" => MathFractionKind.Skewed,
                    "lin" => MathFractionKind.Linear,
                    "noBar" => MathFractionKind.NoBar,
                    _ => MathFractionKind.Bar
                };
                return new MathFractionNode(DecodeSingleArg(num), DecodeSingleArg(den), fk);
            }

            case "rad":
            {
                XElement? radPr = null, degEl = null, eEl = null;
                foreach (XElement child in el.Elements())
                {
                    switch (child.Name.LocalName)
                    {
                        case "radPr": radPr ??= child; break;
                        case "deg": degEl ??= child; break;
                        case "e": eEl ??= child; break;
                    }
                }

                bool degHide = IsOmmlOnOffEnabled(FindChild(radPr, "degHide"));
                MathNode? deg = !degHide && degEl is not null && degEl.HasElements ? DecodeSingleArg(degEl) : null;
                return new MathRadicalNode(DecodeSingleArg(eEl), deg);
            }

            case "sPre":
            {
                XElement? subEl = FindChild(el, "sub");
                XElement? supEl = FindChild(el, "sup");
                MathNode baseNode = DecodeSingleArg(FindChild(el, "e"));
                MathNode? subNode = subEl is not null && subEl.HasElements ? DecodeSingleArg(subEl) : null;
                MathNode? supNode = supEl is not null && supEl.HasElements ? DecodeSingleArg(supEl) : null;
                var preScript = new MathScriptNode(new MathTokenNode(string.Empty, MathTokenKind.Text), subNode, supNode);
                return new MathRowNode([preScript, baseNode]);
            }

            case "sSup":
                return new MathScriptNode(
                    DecodeSingleArg(FindChild(el, "e")),
                    Subscript: null,
                    Superscript: DecodeSingleArg(FindChild(el, "sup")));

            case "sSub":
                return new MathScriptNode(
                    DecodeSingleArg(FindChild(el, "e")),
                    Subscript: DecodeSingleArg(FindChild(el, "sub")),
                    Superscript: null);

            case "sSubSup":
                return new MathScriptNode(
                    DecodeSingleArg(FindChild(el, "e")),
                    Subscript: DecodeSingleArg(FindChild(el, "sub")),
                    Superscript: DecodeSingleArg(FindChild(el, "sup")));

            case "nary":
            {
                XElement? pr = null, subEl = null, supEl = null, bodyEl = null;
                foreach (XElement child in el.Elements())
                {
                    switch (child.Name.LocalName)
                    {
                        case "naryPr": pr ??= child; break;
                        case "sub": subEl ??= child; break;
                        case "sup": supEl ??= child; break;
                        case "e": bodyEl ??= child; break;
                    }
                }

                string chr = GetValAttr(FindChild(pr, "chr")) ?? "\u222B";
                string limLoc = GetValAttr(FindChild(pr, "limLoc")) ?? "undOvr";
                bool subHide = IsOmmlOnOffEnabled(FindChild(pr, "subHide"));
                bool supHide = IsOmmlOnOffEnabled(FindChild(pr, "supHide"));
                return new MathNaryNode(
                    chr,
                    !subHide && subEl is not null && subEl.HasElements ? DecodeSingleArg(subEl) : null,
                    !supHide && supEl is not null && supEl.HasElements ? DecodeSingleArg(supEl) : null,
                    bodyEl is not null && bodyEl.HasElements ? DecodeSingleArg(bodyEl) : null,
                    LimitsAboveBelow: !string.Equals(limLoc, "subSup", StringComparison.OrdinalIgnoreCase));
            }

            case "limLow":
            {
                XElement? eEl = FindChild(el, "e");
                MathNode limArg = DecodeSingleArg(FindChild(el, "lim"));
                MathNode baseNode = DecodeSingleArg(eEl);
                if (baseNode is MathTokenNode tok && !string.IsNullOrWhiteSpace(tok.Text) && !IsSingleUnicodeScalar(tok.Text))
                {
                    return new MathNaryNode(tok.Text, limArg, UpperLimit: null, Body: null, LimitsAboveBelow: true);
                }

                if (baseNode is MathNaryNode { LowerLimit: null } existingNary && !IsSingleUnicodeScalar(existingNary.OperatorSymbol))
                {
                    return existingNary with { LowerLimit = limArg };
                }

                string linearBase = MathAstSerializer.ToUnicodeLinear(baseNode);
                if (string.Equals(linearBase, "lim", StringComparison.Ordinal))
                {
                    return new MathNaryNode("lim", limArg, UpperLimit: null, Body: null, LimitsAboveBelow: true);
                }

                return new MathScriptNode(baseNode, Subscript: limArg, Superscript: null);
            }

            case "limUpp":
            {
                XElement? eEl = FindChild(el, "e");
                MathNode limArg = DecodeSingleArg(FindChild(el, "lim"));
                MathNode baseNode = DecodeSingleArg(eEl);
                if (baseNode is MathTokenNode tok && !string.IsNullOrWhiteSpace(tok.Text) && !IsSingleUnicodeScalar(tok.Text))
                {
                    return new MathNaryNode(tok.Text, LowerLimit: null, UpperLimit: limArg, Body: null, LimitsAboveBelow: true);
                }

                if (baseNode is MathNaryNode { UpperLimit: null } existingNary && !IsSingleUnicodeScalar(existingNary.OperatorSymbol))
                {
                    return existingNary with { UpperLimit = limArg };
                }

                string linearBase = MathAstSerializer.ToUnicodeLinear(baseNode);
                if (string.Equals(linearBase, "lim", StringComparison.Ordinal))
                {
                    return new MathNaryNode("lim", LowerLimit: null, UpperLimit: limArg, Body: null, LimitsAboveBelow: true);
                }

                return new MathScriptNode(baseNode, Subscript: null, Superscript: limArg);
            }

            case "groupChr":
            {
                XElement? pr = FindChild(el, "groupChrPr");
                string? chr = GetValAttr(FindChild(pr, "chr"));
                string? pos = GetValAttr(FindChild(pr, "pos"));
                MathNode baseNode = DecodeSingleArg(FindChild(el, "e"));
                MathAccentKind ak = chr switch
                {
                    "\u23DE" => MathAccentKind.Overbrace,
                    "\u23DF" => MathAccentKind.Underbrace,
                    _ => string.Equals(pos, "top", StringComparison.OrdinalIgnoreCase)
                        ? MathAccentKind.Overbrace
                        : MathAccentKind.Underbrace
                };
                return new MathAccentNode(baseNode, ak);
            }

            case "eqArr":
            {
                var rows = new List<IReadOnlyList<MathNode>>();
                foreach (XElement child in el.Elements())
                {
                    if (child.Name.LocalName == "e")
                    {
                        rows.Add([DecodeSingleArg(child)]);
                    }
                }

                return new MathMatrixNode(rows, MathMatrixKind.Aligned);
            }

            case "borderBox" or "phant":
                return DecodeSingleArg(FindChild(el, "e"));

            case "oMathPara":
                return DecodeOmmlPara(el);

            case "d":
            {
                XElement? dPr = null;
                XElement? firstArg = null;
                List<XElement>? args = null;

                foreach (XElement child in el.Elements())
                {
                    string cLocal = child.Name.LocalName;
                    if (cLocal == "dPr")
                    {
                        dPr ??= child;
                    }
                    else if (cLocal == "e")
                    {
                        if (firstArg is null)
                        {
                            firstArg = child;
                        }
                        else
                        {
                            args ??= new List<XElement>(4) { firstArg };
                            args.Add(child);
                        }
                    }
                }

                string beg = GetValAttr(FindChild(dPr, "begChr")) ?? "(";
                string end = GetValAttr(FindChild(dPr, "endChr")) ?? ")";
                string? sep = GetValAttr(FindChild(dPr, "sepChr"));

                if (args is null && firstArg is not null)
                {
                    XElement? singleChild = GetSingleChildElement(firstArg);
                    if (singleChild is not null && singleChild.Name.LocalName == "m" &&
                        DecodeElement(singleChild) is MathMatrixNode mat)
                    {
                        MathMatrixKind? mk = (beg, end) switch
                        {
                            ("(", ")") => MathMatrixKind.Parenthesized,
                            ("[", "]") => MathMatrixKind.Bracketed,
                            ("{", "}") => MathMatrixKind.Braced,
                            ("|", "|") => MathMatrixKind.Barred,
                            ("\u2016", "\u2016") => MathMatrixKind.DoubleBarred,
                            ("{", "") => MathMatrixKind.Cases,
                            ("", "") => MathMatrixKind.Plain,
                            _ => null
                        };
                        return mk.HasValue
                            ? mat with { Kind = mk.Value }
                            : new MathDelimiterNode(beg, end, [mat], sep);
                    }

                    return new MathDelimiterNode(beg, end, [DecodeSingleArg(firstArg)], sep);
                }

                if (firstArg is null)
                {
                    return new MathDelimiterNode(beg, end, Array.Empty<MathNode>(), sep);
                }

                var items = new MathNode[args!.Count];
                for (int i = 0; i < args.Count; i++)
                {
                    items[i] = DecodeSingleArg(args[i]);
                }

                return new MathDelimiterNode(beg, end, items, sep);
            }

            case "m":
            {
                var rows = new List<IReadOnlyList<MathNode>>(4);
                foreach (XElement mr in el.Elements())
                {
                    if (mr.Name.LocalName != "mr") continue;
                    var row = new List<MathNode>(4);
                    foreach (XElement e in mr.Elements())
                    {
                        if (e.Name.LocalName == "e")
                        {
                            row.Add(DecodeSingleArg(e));
                        }
                    }

                    rows.Add(row);
                }

                return new MathMatrixNode(rows, MathMatrixKind.Plain);
            }

            case "acc":
            {
                string? chr = GetValAttr(FindChild(FindChild(el, "accPr"), "chr"));
                MathAccentKind ak = chr switch
                {
                    "\u0304" => MathAccentKind.Bar,
                    "\u20D7" => MathAccentKind.Vec,
                    "\u0307" => MathAccentKind.Dot,
                    "\u0308" => MathAccentKind.DoubleDot,
                    "\u0303" => MathAccentKind.Tilde,
                    "\u23DE" => MathAccentKind.Overbrace,
                    "\u23DF" => MathAccentKind.Underbrace,
                    _ => MathAccentKind.Hat
                };
                return new MathAccentNode(DecodeSingleArg(FindChild(el, "e")), ak);
            }

            case "bar":
            {
                string? pos = GetValAttr(FindChild(FindChild(el, "barPr"), "pos"));
                return new MathAccentNode(
                    DecodeSingleArg(FindChild(el, "e")),
                    string.Equals(pos, "bot", StringComparison.OrdinalIgnoreCase) ? MathAccentKind.Underline : MathAccentKind.Overline);
            }

            case "func":
                return new MathRowNode([
                    DecodeSingleArg(FindChild(el, "fName")),
                    DecodeSingleArg(FindChild(el, "e"))
                ]);

            case "oMath" or "e" or "box":
                return DecodeContainer(el);

            default:
                return null;
        }
    }

    private static XElement? FindChild(XElement? parent, string localName)
    {
        if (parent is null) return null;
        foreach (XElement child in parent.Elements())
        {
            if (child.Name.LocalName == localName)
            {
                return child;
            }
        }

        return null;
    }

    private static XElement? FindDescendant(XElement parent, string localName)
    {
        foreach (XElement desc in parent.Descendants())
        {
            if (desc.Name.LocalName == localName)
            {
                return desc;
            }
        }

        return null;
    }

    private static XElement? GetSingleChildElement(XElement parent)
    {
        XElement? only = null;
        foreach (XElement child in parent.Elements())
        {
            if (only is not null)
            {
                return null;
            }

            only = child;
        }

        return only;
    }

    private static string? GetValAttr(XElement? el) =>
        el?.Attribute(M_val)?.Value ?? el?.Attribute(AttrVal)?.Value;

    private static bool IsOmmlOnOffEnabled(XElement? el)
    {
        if (el is null)
        {
            return false;
        }

        string? val = el.Attribute(M_val)?.Value
            ?? el.Attribute(AttrVal)?.Value
            ?? el.Attribute(W_val)?.Value;
        if (val is null)
        {
            foreach (XAttribute attr in el.Attributes())
            {
                if (attr.Name.LocalName == "val")
                {
                    val = attr.Value;
                    break;
                }
            }
        }

        return val is null ||
               (!string.Equals(val, "0", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(val, "off", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSingleIdentifierGlyph(string txt)
    {
        if (txt.Length == 1)
        {
            return char.IsLetter(txt[0]);
        }

        if (txt.Length == 2 && char.IsHighSurrogate(txt[0]) && char.IsLowSurrogate(txt[1]))
        {
            int cp = char.ConvertToUtf32(txt[0], txt[1]);
            return CharUnicodeInfo.GetUnicodeCategory(cp) is
                UnicodeCategory.UppercaseLetter or
                UnicodeCategory.LowercaseLetter or
                UnicodeCategory.TitlecaseLetter or
                UnicodeCategory.ModifierLetter or
                UnicodeCategory.OtherLetter;
        }

        return false;
    }
}
