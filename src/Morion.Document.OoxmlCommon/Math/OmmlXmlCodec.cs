using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Equations;

/// <summary>
/// Pure `.NET 10` AOT lossless converter between <see cref="MathNode"/> syntax trees and ECMA-376 Part 1 §22.1
/// Office Math Markup Language (<c>&lt;m:oMathPara&gt;</c> / <c>&lt;m:oMath&gt;</c>) as well as PowerPoint
/// <c>&lt;mc:AlternateContent&gt;</c> (<c>&lt;a14:m&gt;</c>).
/// </summary>
public static partial class OmmlXmlCodec
{
    /// <summary>ECMA-376 Office Math XML namespace.</summary>
    public static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace A14 = "http://schemas.microsoft.com/office/drawing/2010/main";

    private static readonly XName XmlnsM = XNamespace.Xmlns + "m";
    private static readonly XName XmlnsMc = XNamespace.Xmlns + "mc";
    private static readonly XName XmlnsA14 = XNamespace.Xmlns + "a14";
    private static readonly XName XmlSpace = XNamespace.Xml + "space";

    private static readonly XName M_oMathPara = M + "oMathPara";
    private static readonly XName M_oMathParaPr = M + "oMathParaPr";
    private static readonly XName M_jc = M + "jc";
    private static readonly XName M_oMath = M + "oMath";
    private static readonly XName M_r = M + "r";
    private static readonly XName M_rPr = M + "rPr";
    private static readonly XName M_nor = M + "nor";
    private static readonly XName M_sty = M + "sty";
    private static readonly XName M_t = M + "t";
    private static readonly XName M_f = M + "f";
    private static readonly XName M_fPr = M + "fPr";
    private static readonly XName M_type = M + "type";
    private static readonly XName M_num = M + "num";
    private static readonly XName M_den = M + "den";
    private static readonly XName M_rad = M + "rad";
    private static readonly XName M_radPr = M + "radPr";
    private static readonly XName M_degHide = M + "degHide";
    private static readonly XName M_deg = M + "deg";
    private static readonly XName M_e = M + "e";
    private static readonly XName M_sSubSup = M + "sSubSup";
    private static readonly XName M_sSubSupPr = M + "sSubSupPr";
    private static readonly XName M_sSub = M + "sSub";
    private static readonly XName M_sSubPr = M + "sSubPr";
    private static readonly XName M_sSup = M + "sSup";
    private static readonly XName M_sSupPr = M + "sSupPr";
    private static readonly XName M_sub = M + "sub";
    private static readonly XName M_sup = M + "sup";
    private static readonly XName M_limLow = M + "limLow";
    private static readonly XName M_limLowPr = M + "limLowPr";
    private static readonly XName M_limUpp = M + "limUpp";
    private static readonly XName M_limUppPr = M + "limUppPr";
    private static readonly XName M_lim = M + "lim";
    private static readonly XName M_nary = M + "nary";
    private static readonly XName M_naryPr = M + "naryPr";
    private static readonly XName M_chr = M + "chr";
    private static readonly XName M_limLoc = M + "limLoc";
    private static readonly XName M_subHide = M + "subHide";
    private static readonly XName M_supHide = M + "supHide";
    private static readonly XName M_d = M + "d";
    private static readonly XName M_dPr = M + "dPr";
    private static readonly XName M_begChr = M + "begChr";
    private static readonly XName M_sepChr = M + "sepChr";
    private static readonly XName M_endChr = M + "endChr";
    private static readonly XName M_m = M + "m";
    private static readonly XName M_mPr = M + "mPr";
    private static readonly XName M_mr = M + "mr";
    private static readonly XName M_bar = M + "bar";
    private static readonly XName M_barPr = M + "barPr";
    private static readonly XName M_pos = M + "pos";
    private static readonly XName M_groupChr = M + "groupChr";
    private static readonly XName M_groupChrPr = M + "groupChrPr";
    private static readonly XName M_vertJc = M + "vertJc";
    private static readonly XName M_acc = M + "acc";
    private static readonly XName M_accPr = M + "accPr";
    private static readonly XName M_val = M + "val";

    private static readonly XName W_rPr = W + "rPr";
    private static readonly XName W_rFonts = W + "rFonts";
    private static readonly XName W_ascii = W + "ascii";
    private static readonly XName W_hAnsi = W + "hAnsi";
    private static readonly XName W_b = W + "b";
    private static readonly XName W_i = W + "i";
    private static readonly XName W_color = W + "color";
    private static readonly XName W_sz = W + "sz";
    private static readonly XName W_val = W + "val";

    private static readonly XName A_rPr = A + "rPr";
    private static readonly XName A_solidFill = A + "solidFill";
    private static readonly XName A_srgbClr = A + "srgbClr";
    private static readonly XName A_r = A + "r";
    private static readonly XName A_t = A + "t";

    private static readonly XName Mc_AlternateContent = Mc + "AlternateContent";
    private static readonly XName Mc_Choice = Mc + "Choice";
    private static readonly XName Mc_Fallback = Mc + "Fallback";
    private static readonly XName A14_m = A14 + "m";

    private static readonly XName AttrLang = "lang";
    private static readonly XName AttrSz = "sz";
    private static readonly XName AttrVal = "val";
    private static readonly XName AttrRequires = "Requires";

    private static readonly MathEquationOptions DefaultDisplayOptions = new(DisplayMode: MathDisplayMode.Display);
    private static readonly MathEquationOptions DefaultInlineOptions = new(DisplayMode: MathDisplayMode.Inline);
    private static readonly MathTokenNode LimFunctionToken = new("lim", MathTokenKind.FunctionName);
    private static readonly MathTokenNode EmptyIdentifierToken = new(string.Empty, MathTokenKind.Identifier);
    private static readonly string[] CachedHalfPtStrings = BuildCachedHalfPtStrings();

    private static string[] BuildCachedHalfPtStrings()
    {
        var arr = new string[129];
        for (int i = 0; i < arr.Length; i++)
        {
            arr[i] = i.ToString(CultureInfo.InvariantCulture);
        }

        return arr;
    }

    private readonly struct RunStyleContext
    {
        public readonly bool IncludeWordRunProperties;
        public readonly bool AllowWordRunProperties;
        public readonly string HalfPt;
        public readonly string? NormalizedColorHex;

        public RunStyleContext(bool includeWordRunProperties, bool allowWordRunProperties, string halfPt, string? normalizedColorHex)
        {
            IncludeWordRunProperties = includeWordRunProperties;
            AllowWordRunProperties = allowWordRunProperties;
            HalfPt = halfPt;
            NormalizedColorHex = normalizedColorHex;
        }
    }

    /// <summary>
    /// Converts a <see cref="MathNode"/> AST into a strict ECMA-376 <c>&lt;m:oMathPara&gt;</c> (when <see cref="MathDisplayMode.Display"/>)
    /// or <c>&lt;m:oMath&gt;</c> (when <see cref="MathDisplayMode.Inline"/>).
    /// </summary>
    public static XElement ToOmmlElement(
        MathNode root,
        MathDisplayMode mode = MathDisplayMode.Display,
        MathEquationOptions? options = null,
        bool includeWordRunProperties = true)
    {
        ArgumentNullException.ThrowIfNull(root);
        MathEquationOptions opts = options ?? (mode == MathDisplayMode.Inline ? DefaultInlineOptions : DefaultDisplayOptions);
        bool effectiveIncludeWordRPr = includeWordRunProperties && options is not null;

        string halfPt = string.Empty;
        string? normColor = null;
        if (effectiveIncludeWordRPr)
        {
            double fontPt = double.IsFinite(opts.FontSizePt) && opts.FontSizePt > 0 ? opts.FontSizePt : 14.0;
            int halfPtInt = (int)System.Math.Round(fontPt * 2.0);
            halfPt = (uint)halfPtInt < (uint)CachedHalfPtStrings.Length
                ? CachedHalfPtStrings[halfPtInt]
                : halfPtInt.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(opts.ColorHex))
            {
                normColor = DocumentColor.NormalizeHex(opts.ColorHex);
            }
        }

        var ctx = new RunStyleContext(effectiveIncludeWordRPr, includeWordRunProperties, halfPt, normColor);

        var oMath = new XElement(M_oMath);
        if (mode == MathDisplayMode.Inline)
        {
            oMath.Add(new XAttribute(XmlnsM, M.NamespaceName));
            AppendChildren(oMath, root, in ctx);
            return oMath;
        }

        AppendChildren(oMath, root, in ctx);

        string jcVal = opts.Alignment switch
        {
            TextAlignment.Left => "left",
            TextAlignment.Right => "right",
            _ => "center"
        };

        var oMathPara = new XElement(M_oMathPara, new XAttribute(XmlnsM, M.NamespaceName));
        oMathPara.Add(new XElement(M_oMathParaPr, new XElement(M_jc, new XAttribute(M_val, jcVal))));
        oMathPara.Add(oMath);
        return oMathPara;
    }

    /// <summary>
    /// Builds a PowerPoint <c>&lt;mc:AlternateContent&gt;</c> math payload wrapping <c>&lt;a14:m&gt;</c>
    /// with a linear Unicode <c>&lt;a:r&gt;</c> fallback for OpenXML compatibility.
    /// </summary>
    public static XElement ToPresentationAlternateContent(
        MathNode root,
        double fontSizePt = 18.0,
        string? colorHex = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        double resolvedSize = double.IsFinite(fontSizePt) && fontSizePt > 0 ? fontSizePt : 18.0;
        var opts = new MathEquationOptions(
            DisplayMode: MathDisplayMode.Display,
            Alignment: TextAlignment.Center,
            FontSizePt: resolvedSize,
            ColorHex: colorHex);

        XElement oMathPara = ToOmmlElement(root, MathDisplayMode.Display, opts, includeWordRunProperties: false);
        string linearFallback = MathAstSerializer.ToUnicodeLinear(root);
        if (string.IsNullOrWhiteSpace(linearFallback))
        {
            linearFallback = "Equation";
        }

        var rPr = new XElement(A_rPr, new XAttribute(AttrLang, "en-US"));
        rPr.Add(new XAttribute(AttrSz, ((int)System.Math.Round(resolvedSize * 100.0)).ToString(CultureInfo.InvariantCulture)));
        if (!string.IsNullOrWhiteSpace(colorHex))
        {
            rPr.Add(new XElement(A_solidFill,
                new XElement(A_srgbClr, new XAttribute(AttrVal, DocumentColor.NormalizeHex(colorHex)))));
        }

        var choice = new XElement(Mc_Choice, new XAttribute(XmlnsA14, A14.NamespaceName));
        choice.Add(new XAttribute(AttrRequires, "a14"));
        choice.Add(new XElement(A14_m, oMathPara));

        var fallbackRun = new XElement(A_r, rPr);
        fallbackRun.Add(new XElement(A_t, OoxmlXmlSecurity.StripInvalidXmlChars(linearFallback)));

        var alt = new XElement(Mc_AlternateContent, new XAttribute(XmlnsMc, Mc.NamespaceName));
        alt.Add(choice);
        alt.Add(new XElement(Mc_Fallback, fallbackRun));
        return alt;
    }

    private static void AppendChildren(XElement container, MathNode node, in RunStyleContext ctx)
    {
        if (node is MathRowNode row)
        {
            if (row.Children is MathNode[] arr)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    AppendNode(container, arr[i], in ctx);
                }
            }
            else if (row.Children is List<MathNode> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    AppendNode(container, list[i], in ctx);
                }
            }
            else
            {
                IReadOnlyList<MathNode> children = row.Children;
                for (int i = 0; i < children.Count; i++)
                {
                    AppendNode(container, children[i], in ctx);
                }
            }
        }
        else
        {
            AppendNode(container, node, in ctx);
        }
    }

    private static void AppendNode(XElement container, MathNode node, in RunStyleContext ctx)
    {
        switch (node)
        {
            case MathRowNode nested:
                IReadOnlyList<MathNode> children = nested.Children;
                for (int i = 0; i < children.Count; i++)
                {
                    AppendNode(container, children[i], in ctx);
                }
                break;

            case MathTokenNode tok:
                container.Add(BuildMathRun(tok.Text, tok.Kind, in ctx, tok.IsBold, tok.IsItalic));
                break;

            case MathSpaceNode sp:
                container.Add(BuildMathRun(sp.Kind switch
                {
                    MathSpaceKind.Medium => "\u2005",
                    MathSpaceKind.Thick => "\u2004",
                    MathSpaceKind.Quad => "\u2001",
                    MathSpaceKind.DoubleQuad => "\u2001\u2001",
                    _ => "\u2009"
                }, MathTokenKind.Operator, in ctx));
                break;

            case MathPlaceholderNode:
                container.Add(BuildMathRun("\u25AF", MathTokenKind.Operator, in ctx));
                break;

            case MathFractionNode frac:
            {
                string fType = frac.Kind switch
                {
                    MathFractionKind.Skewed => "skw",
                    MathFractionKind.Linear => "lin",
                    MathFractionKind.NoBar => "noBar",
                    _ => "bar"
                };
                var fEl = new XElement(M_f, new XElement(M_fPr, new XElement(M_type, new XAttribute(M_val, fType))));
                fEl.Add(BuildArgElement(M_num, frac.Numerator, in ctx));
                fEl.Add(BuildArgElement(M_den, frac.Denominator, in ctx));
                container.Add(fEl);
                break;
            }

            case MathRadicalNode rad:
            {
                var radPr = new XElement(M_radPr);
                var deg = new XElement(M_deg);
                if (rad.Degree is null)
                {
                    radPr.Add(new XElement(M_degHide, new XAttribute(M_val, "1")));
                }
                else
                {
                    AppendChildren(deg, rad.Degree, in ctx);
                }

                var radEl = new XElement(M_rad, radPr);
                radEl.Add(deg);
                radEl.Add(BuildArgElement(M_e, rad.Radicand, in ctx));
                container.Add(radEl);
                break;
            }

            case MathScriptNode scr:
            {
                if (scr.Subscript is not null && scr.Superscript is not null)
                {
                    var el = new XElement(M_sSubSup, new XElement(M_sSubSupPr));
                    el.Add(BuildArgElement(M_e, scr.Base, in ctx));
                    el.Add(BuildArgElement(M_sub, scr.Subscript, in ctx));
                    el.Add(BuildArgElement(M_sup, scr.Superscript, in ctx));
                    container.Add(el);
                }
                else if (scr.Subscript is not null)
                {
                    var el = new XElement(M_sSub, new XElement(M_sSubPr));
                    el.Add(BuildArgElement(M_e, scr.Base, in ctx));
                    el.Add(BuildArgElement(M_sub, scr.Subscript, in ctx));
                    container.Add(el);
                }
                else if (scr.Superscript is not null)
                {
                    var el = new XElement(M_sSup, new XElement(M_sSupPr));
                    el.Add(BuildArgElement(M_e, scr.Base, in ctx));
                    el.Add(BuildArgElement(M_sup, scr.Superscript, in ctx));
                    container.Add(el);
                }
                else
                {
                    AppendNode(container, scr.Base, in ctx);
                }

                break;
            }

            case MathNaryNode nary:
            {
                string safeOp = SanitizeOmmlAttrChar(nary.OperatorSymbol);
                if (!IsSingleUnicodeScalar(safeOp))
                {
                    XElement current = BuildMathRun(safeOp, MathTokenKind.FunctionName, in ctx);
                    if (nary.LowerLimit is not null)
                    {
                        var limLow = new XElement(M_limLow, new XElement(M_limLowPr));
                        limLow.Add(new XElement(M_e, current));
                        limLow.Add(BuildArgElement(M_lim, nary.LowerLimit, in ctx));
                        current = limLow;
                    }

                    if (nary.UpperLimit is not null)
                    {
                        var limUpp = new XElement(M_limUpp, new XElement(M_limUppPr));
                        limUpp.Add(new XElement(M_e, current));
                        limUpp.Add(BuildArgElement(M_lim, nary.UpperLimit, in ctx));
                        current = limUpp;
                    }

                    container.Add(current);
                    if (nary.Body is not null)
                    {
                        AppendChildren(container, nary.Body, in ctx);
                    }

                    break;
                }

                var naryPr = new XElement(M_naryPr, new XElement(M_chr, new XAttribute(M_val, safeOp)));
                naryPr.Add(new XElement(M_limLoc, new XAttribute(M_val, nary.LimitsAboveBelow ? "undOvr" : "subSup")));
                if (nary.LowerLimit is null) naryPr.Add(new XElement(M_subHide, new XAttribute(M_val, "1")));
                if (nary.UpperLimit is null) naryPr.Add(new XElement(M_supHide, new XAttribute(M_val, "1")));

                var subEl = new XElement(M_sub);
                if (nary.LowerLimit is not null) AppendChildren(subEl, nary.LowerLimit, in ctx);
                var supEl = new XElement(M_sup);
                if (nary.UpperLimit is not null) AppendChildren(supEl, nary.UpperLimit, in ctx);
                var bodyEl = new XElement(M_e);
                if (nary.Body is not null) AppendChildren(bodyEl, nary.Body, in ctx);

                var naryEl = new XElement(M_nary, naryPr);
                naryEl.Add(subEl);
                naryEl.Add(supEl);
                naryEl.Add(bodyEl);
                container.Add(naryEl);
                break;
            }

            case MathDelimiterNode delim:
            {
                var dPr = new XElement(M_dPr, new XElement(M_begChr, new XAttribute(M_val, SanitizeOmmlSingleChar(delim.OpenSymbol))));
                if (delim.Separator is not null)
                {
                    dPr.Add(new XElement(M_sepChr, new XAttribute(M_val, SanitizeOmmlSingleChar(delim.Separator))));
                }

                dPr.Add(new XElement(M_endChr, new XAttribute(M_val, SanitizeOmmlSingleChar(delim.CloseSymbol))));

                var dEl = new XElement(M_d, dPr);
                if (delim.Items.Count == 0)
                {
                    dEl.Add(new XElement(M_e));
                }
                else
                {
                    for (int i = 0; i < delim.Items.Count; i++)
                    {
                        dEl.Add(BuildArgElement(M_e, delim.Items[i], in ctx));
                    }
                }

                container.Add(dEl);
                break;
            }

            case MathMatrixNode mat:
            {
                var mEl = new XElement(M_m, new XElement(M_mPr));
                for (int r = 0; r < mat.Rows.Count; r++)
                {
                    var mr = new XElement(M_mr);
                    IReadOnlyList<MathNode> row = mat.Rows[r];
                    for (int c = 0; c < row.Count; c++)
                    {
                        mr.Add(BuildArgElement(M_e, row[c], in ctx));
                    }

                    if (row.Count == 0) mr.Add(new XElement(M_e));
                    mEl.Add(mr);
                }

                if (mat.Rows.Count == 0) mEl.Add(new XElement(M_mr, new XElement(M_e)));

                (string? openCh, string? closeCh) = mat.Kind switch
                {
                    MathMatrixKind.Parenthesized => ("(", ")"),
                    MathMatrixKind.Bracketed => ("[", "]"),
                    MathMatrixKind.Braced => ("{", "}"),
                    MathMatrixKind.Barred => ("|", "|"),
                    MathMatrixKind.DoubleBarred => ("\u2016", "\u2016"),
                    MathMatrixKind.Cases => ("{", string.Empty),
                    _ => (null, null)
                };

                if (openCh is not null)
                {
                    var outerDPr = new XElement(M_dPr, new XElement(M_begChr, new XAttribute(M_val, openCh)));
                    outerDPr.Add(new XElement(M_endChr, new XAttribute(M_val, closeCh ?? string.Empty)));
                    var outerD = new XElement(M_d, outerDPr);
                    outerD.Add(new XElement(M_e, mEl));
                    container.Add(outerD);
                }
                else
                {
                    container.Add(mEl);
                }

                break;
            }

            case MathAccentNode acc:
            {
                if (acc.Kind is MathAccentKind.Overline or MathAccentKind.Underline)
                {
                    string pos = acc.Kind == MathAccentKind.Underline ? "bot" : "top";
                    var barEl = new XElement(M_bar, new XElement(M_barPr, new XElement(M_pos, new XAttribute(M_val, pos))));
                    barEl.Add(BuildArgElement(M_e, acc.Base, in ctx));
                    container.Add(barEl);
                }
                else if (acc.Kind is MathAccentKind.Overbrace or MathAccentKind.Underbrace)
                {
                    bool isOver = acc.Kind == MathAccentKind.Overbrace;
                    var gPr = new XElement(M_groupChrPr, new XElement(M_chr, new XAttribute(M_val, isOver ? "\u23DE" : "\u23DF")));
                    gPr.Add(new XElement(M_pos, new XAttribute(M_val, isOver ? "top" : "bot")));
                    gPr.Add(new XElement(M_vertJc, new XAttribute(M_val, isOver ? "bot" : "top")));
                    var gEl = new XElement(M_groupChr, gPr);
                    gEl.Add(BuildArgElement(M_e, acc.Base, in ctx));
                    container.Add(gEl);
                }
                else
                {
                    string accChar = acc.Kind switch
                    {
                        MathAccentKind.Hat => "\u0302",
                        MathAccentKind.Bar => "\u0304",
                        MathAccentKind.Vec => "\u20D7",
                        MathAccentKind.Dot => "\u0307",
                        MathAccentKind.DoubleDot => "\u0308",
                        MathAccentKind.Tilde => "\u0303",
                        _ => "\u0302"
                    };
                    var accEl = new XElement(M_acc, new XElement(M_accPr, new XElement(M_chr, new XAttribute(M_val, accChar))));
                    accEl.Add(BuildArgElement(M_e, acc.Base, in ctx));
                    container.Add(accEl);
                }

                break;
            }
        }
    }

    private static string SanitizeOmmlAttrChar(string? raw) =>
        string.IsNullOrEmpty(raw) ? string.Empty : OoxmlXmlSecurity.StripInvalidXmlChars(raw);

    private static string SanitizeOmmlSingleChar(string? raw)
    {
        string clean = SanitizeOmmlAttrChar(raw);
        if (clean.Length <= 1)
        {
            return clean;
        }

        if (char.IsHighSurrogate(clean[0]) && char.IsLowSurrogate(clean[1]))
        {
            return clean.Length == 2 ? clean : clean[..2];
        }

        return clean[..1];
    }

    private static bool IsSingleUnicodeScalar(string s) =>
        (s.Length == 1 && !char.IsSurrogate(s[0])) ||
        (s.Length == 2 && char.IsHighSurrogate(s[0]) && char.IsLowSurrogate(s[1]));

    private static XElement BuildArgElement(XName name, MathNode child, in RunStyleContext ctx)
    {
        var el = new XElement(name);
        AppendChildren(el, child, in ctx);
        return el;
    }

    private static XElement BuildMathRun(
        string text,
        MathTokenKind kind,
        in RunStyleContext ctx,
        bool isBold = false,
        bool isItalic = false)
    {
        bool isNormalText = kind is MathTokenKind.Text or MathTokenKind.FunctionName;
        if (!isNormalText && !isBold && !isItalic && !ctx.IncludeWordRunProperties)
        {
            if (text.Length == 1)
            {
                char c0 = text[0];
                if (c0 > ' ' && (c0 < 0x007F || (c0 >= 0x00A1 && c0 < 0x1680) || (c0 >= 0x2100 && c0 <= 0x27FF)))
                {
                    return new XElement(M_r, new XElement(M_t, text));
                }
            }

            string fastSafe = text.Length == 0 ? string.Empty : OoxmlXmlSecurity.StripInvalidXmlChars(text);
            var fastT = new XElement(M_t, fastSafe);
            if (fastSafe.Length > 0 && (char.IsWhiteSpace(fastSafe[0]) || char.IsWhiteSpace(fastSafe[^1])))
            {
                fastT.Add(new XAttribute(XmlSpace, "preserve"));
            }

            return new XElement(M_r, fastT);
        }

        var r = new XElement(M_r);
        if (isNormalText)
        {
            // Per ECMA-376 §22.1.2.90 CT_RPR, <m:nor> and <m:sty> are mutually exclusive;
            // bold/italic on normal math text is carried in <w:rPr> (or <a:rPr> in PowerPoint).
            r.Add(new XElement(M_rPr, new XElement(M_nor)));
        }
        else if (isBold || isItalic)
        {
            string styVal = (isBold && isItalic) ? "bi" : (isBold ? "b" : "i");
            r.Add(new XElement(M_rPr, new XElement(M_sty, new XAttribute(M_val, styVal))));
        }

        if (ctx.IncludeWordRunProperties)
        {
            var rFonts = new XElement(W_rFonts, new XAttribute(W_ascii, "Cambria Math"));
            rFonts.Add(new XAttribute(W_hAnsi, "Cambria Math"));
            var wRPr = new XElement(W_rPr, rFonts);
            if (isBold) wRPr.Add(new XElement(W_b));
            if (isItalic) wRPr.Add(new XElement(W_i));
            if (ctx.NormalizedColorHex is not null)
            {
                wRPr.Add(new XElement(W_color, new XAttribute(W_val, ctx.NormalizedColorHex)));
            }

            wRPr.Add(new XElement(W_sz, new XAttribute(W_val, ctx.HalfPt)));
            r.Add(wRPr);
        }
        else if (isNormalText && (isBold || isItalic))
        {
            if (ctx.AllowWordRunProperties)
            {
                var wRPr = new XElement(W_rPr);
                if (isBold) wRPr.Add(new XElement(W_b));
                if (isItalic) wRPr.Add(new XElement(W_i));
                r.Add(wRPr);
            }
            else
            {
                var aRPr = new XElement(A_rPr);
                if (isBold) aRPr.Add(new XAttribute("b", "1"));
                if (isItalic) aRPr.Add(new XAttribute("i", "1"));
                r.Add(aRPr);
            }
        }

        if (text.Length == 1)
        {
            char c0 = text[0];
            if (c0 > ' ' && (c0 < 0x007F || (c0 >= 0x00A1 && c0 < 0x1680) || (c0 >= 0x2100 && c0 <= 0x27FF)))
            {
                r.Add(new XElement(M_t, text));
                return r;
            }
        }

        string safe = text.Length == 0 ? string.Empty : OoxmlXmlSecurity.StripInvalidXmlChars(text);
        var t = new XElement(M_t, safe);
        if (safe.Length > 0 && (char.IsWhiteSpace(safe[0]) || char.IsWhiteSpace(safe[^1])))
        {
            t.Add(new XAttribute(XmlSpace, "preserve"));
        }

        r.Add(t);
        return r;
    }
}
