using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Equations;

/// <summary>
/// Serializes a <see cref="MathNode"/> syntax tree back to canonical LaTeX or readable Unicode linear notation.
/// </summary>
public static class MathAstSerializer
{
    /// <summary>Serializes <paramref name="node"/> into clean canonical LaTeX source.</summary>
    public static string ToLatex(MathNode? node)
    {
        if (node is null) return string.Empty;
        var sb = new StringBuilder(64);
        AppendLatexTrimmed(node, sb);
        return sb.ToString();
    }

    /// <summary>Converts <paramref name="node"/> into a compact linear Unicode fallback string (used in PPT <c>mc:Fallback</c> and plain text extraction).</summary>
    public static string ToUnicodeLinear(MathNode? node)
    {
        if (node is null) return string.Empty;
        var sb = new StringBuilder(64);
        AppendLinearTrimmed(node, sb);
        return sb.ToString();
    }

    private static void AppendLatexTrimmed(MathNode node, StringBuilder sb)
    {
        int start = sb.Length;
        AppendLatex(node, sb);
        TrimSegmentInPlace(sb, start);
    }

    private static void AppendLinearTrimmed(MathNode node, StringBuilder sb)
    {
        int start = sb.Length;
        AppendLinear(node, sb);
        TrimSegmentInPlace(sb, start);
    }

    private static void TrimSegmentInPlace(StringBuilder sb, int start)
    {
        while (sb.Length > start && char.IsWhiteSpace(sb[^1]))
        {
            sb.Length--;
        }

        int leading = 0;
        while (start + leading < sb.Length && char.IsWhiteSpace(sb[start + leading]))
        {
            leading++;
        }

        if (leading > 0)
        {
            sb.Remove(start, leading);
        }
    }

    private static void AppendLatex(MathNode node, StringBuilder sb)
    {
        switch (node)
        {
            case MathRowNode row:
                for (int i = 0; i < row.Children.Count; i++)
                {
                    if (i > 0) sb.Append(' ');
                    AppendLatex(row.Children[i], sb);
                }
                break;

            case MathTokenNode tok:
            {
                string? styleWrap = tok.IsBold && tok.IsItalic ? @"\boldsymbol{"
                    : tok.IsBold ? @"\mathbf{"
                    : tok.IsItalic ? @"\mathit{"
                    : null;
                if (styleWrap is not null)
                {
                    sb.Append(styleWrap);
                }

                if (tok.Kind == MathTokenKind.Text)
                {
                    sb.Append(@"\text{").Append(tok.Text).Append('}');
                }
                else if (tok.Kind == MathTokenKind.FunctionName)
                {
                    sb.Append('\\').Append(tok.Text);
                }
                else if (MathLatexCatalog.UnicodeToCommand.TryGetValue(tok.Text, out string? cmd))
                {
                    sb.Append(cmd);
                }
                else
                {
                    sb.Append(tok.Text);
                }

                if (styleWrap is not null)
                {
                    sb.Append('}');
                }
                break;
            }

            case MathFractionNode frac:
                if (frac.Kind == MathFractionKind.NoBar)
                {
                    sb.Append(@"\binom{");
                    AppendLatexTrimmed(frac.Numerator, sb);
                    sb.Append("}{");
                    AppendLatexTrimmed(frac.Denominator, sb);
                    sb.Append('}');
                }
                else
                {
                    sb.Append(frac.Kind == MathFractionKind.Skewed ? @"\tfrac{" : @"\frac{");
                    AppendLatexTrimmed(frac.Numerator, sb);
                    sb.Append("}{");
                    AppendLatexTrimmed(frac.Denominator, sb);
                    sb.Append('}');
                }
                break;

            case MathRadicalNode rad:
                sb.Append(@"\sqrt");
                if (rad.Degree is not null)
                {
                    sb.Append('[');
                    AppendLatexTrimmed(rad.Degree, sb);
                    sb.Append(']');
                }
                sb.Append('{');
                AppendLatexTrimmed(rad.Radicand, sb);
                sb.Append('}');
                break;

            case MathScriptNode scr:
            {
                bool braceBase = scr.Base is MathRowNode { Children.Count: > 1 }
                    or MathFractionNode
                    or MathScriptNode
                    or MathRadicalNode;
                if (braceBase) sb.Append('{');
                AppendLatex(scr.Base, sb);
                if (braceBase) sb.Append('}');
                if (scr.Subscript is not null)
                {
                    sb.Append("_{");
                    AppendLatexTrimmed(scr.Subscript, sb);
                    sb.Append('}');
                }
                if (scr.Superscript is not null)
                {
                    sb.Append("^{");
                    AppendLatexTrimmed(scr.Superscript, sb);
                    sb.Append('}');
                }
                break;
            }

            case MathNaryNode nary:
                sb.Append(MathLatexCatalog.UnicodeToCommand.TryGetValue(nary.OperatorSymbol, out string? opCmd)
                    ? opCmd
                    : (nary.OperatorSymbol == "lim" ? @"\lim" : nary.OperatorSymbol));
                if (nary.LowerLimit is not null)
                {
                    sb.Append("_{");
                    AppendLatexTrimmed(nary.LowerLimit, sb);
                    sb.Append('}');
                }
                if (nary.UpperLimit is not null)
                {
                    sb.Append("^{");
                    AppendLatexTrimmed(nary.UpperLimit, sb);
                    sb.Append('}');
                }
                if (nary.Body is not null)
                {
                    sb.Append(' ');
                    AppendLatex(nary.Body, sb);
                }
                break;

            case MathDelimiterNode delim:
                if (TryUnwrapBinomial(delim, out MathFractionNode? binomLatex))
                {
                    AppendLatex(binomLatex, sb);
                    break;
                }
                sb.Append(@"\left").Append(string.IsNullOrEmpty(delim.OpenSymbol) ? "." : EscapeDelim(delim.OpenSymbol)).Append(' ');
                for (int i = 0; i < delim.Items.Count; i++)
                {
                    if (i > 0) sb.Append(delim.Separator ?? ",");
                    AppendLatex(delim.Items[i], sb);
                }
                sb.Append(@" \right").Append(string.IsNullOrEmpty(delim.CloseSymbol) ? "." : EscapeDelim(delim.CloseSymbol));
                break;

            case MathMatrixNode mat:
                string env = mat.Kind switch
                {
                    MathMatrixKind.Parenthesized => "pmatrix",
                    MathMatrixKind.Bracketed => "bmatrix",
                    MathMatrixKind.Braced => "Bmatrix",
                    MathMatrixKind.Barred => "vmatrix",
                    MathMatrixKind.DoubleBarred => "Vmatrix",
                    MathMatrixKind.Cases => "cases",
                    MathMatrixKind.Aligned => "aligned",
                    _ => "matrix"
                };
                sb.Append(@"\begin{").Append(env).Append('}');
                for (int r = 0; r < mat.Rows.Count; r++)
                {
                    if (r > 0) sb.Append(@" \\ ");
                    IReadOnlyList<MathNode> row = mat.Rows[r];
                    for (int c = 0; c < row.Count; c++)
                    {
                        if (c > 0) sb.Append(" & ");
                        AppendLatex(row[c], sb);
                    }
                }
                sb.Append(@"\end{").Append(env).Append('}');
                break;

            case MathAccentNode acc:
                string accCmd = acc.Kind switch
                {
                    MathAccentKind.Hat => @"\hat",
                    MathAccentKind.Bar => @"\bar",
                    MathAccentKind.Vec => @"\vec",
                    MathAccentKind.Dot => @"\dot",
                    MathAccentKind.DoubleDot => @"\ddot",
                    MathAccentKind.Tilde => @"\tilde",
                    MathAccentKind.Overline => @"\overline",
                    MathAccentKind.Underline => @"\underline",
                    MathAccentKind.Overbrace => @"\overbrace",
                    MathAccentKind.Underbrace => @"\underbrace",
                    _ => @"\hat"
                };
                sb.Append(accCmd).Append('{');
                AppendLatexTrimmed(acc.Base, sb);
                sb.Append('}');
                break;

            case MathSpaceNode space:
                sb.Append(space.Kind switch
                {
                    MathSpaceKind.Medium => @"\:",
                    MathSpaceKind.Thick => @"\;",
                    MathSpaceKind.Quad => @"\quad",
                    MathSpaceKind.DoubleQuad => @"\qquad",
                    _ => @"\,"
                });
                break;

            case MathPlaceholderNode:
                sb.Append(@"\placeholder{}");
                break;
        }
    }

    private static string EscapeDelim(string symbol) => symbol switch
    {
        "{" => @"\{",
        "}" => @"\}",
        "\u2016" => @"\|",
        _ => symbol
    };

    private static void AppendLinear(MathNode node, StringBuilder sb)
    {
        switch (node)
        {
            case MathRowNode row:
                for (int i = 0; i < row.Children.Count; i++)
                {
                    if (i > 0) sb.Append(' ');
                    AppendLinear(row.Children[i], sb);
                }
                break;
            case MathTokenNode tok:
                sb.Append(tok.Text);
                break;
            case MathFractionNode frac:
                if (frac.Kind == MathFractionKind.NoBar)
                {
                    sb.Append("C(");
                    AppendLinearTrimmed(frac.Numerator, sb);
                    sb.Append(", ");
                    AppendLinearTrimmed(frac.Denominator, sb);
                    sb.Append(')');
                }
                else
                {
                    sb.Append('(');
                    AppendLinearTrimmed(frac.Numerator, sb);
                    sb.Append(")/(");
                    AppendLinearTrimmed(frac.Denominator, sb);
                    sb.Append(')');
                }
                break;
            case MathRadicalNode rad:
                if (rad.Degree is not null)
                {
                    AppendLinearTrimmed(rad.Degree, sb);
                }
                sb.Append("\u221A(");
                AppendLinearTrimmed(rad.Radicand, sb);
                sb.Append(')');
                break;
            case MathScriptNode scr:
                AppendLinear(scr.Base, sb);
                if (scr.Subscript is not null)
                {
                    sb.Append('_');
                    AppendWrappedIfComplex(scr.Subscript, sb);
                }
                if (scr.Superscript is not null)
                {
                    sb.Append('^');
                    AppendWrappedIfComplex(scr.Superscript, sb);
                }
                break;
            case MathNaryNode nary:
                sb.Append(nary.OperatorSymbol);
                if (nary.LowerLimit is not null)
                {
                    sb.Append('_');
                    AppendWrappedIfComplex(nary.LowerLimit, sb);
                }
                if (nary.UpperLimit is not null)
                {
                    sb.Append('^');
                    AppendWrappedIfComplex(nary.UpperLimit, sb);
                }
                if (nary.Body is not null)
                {
                    sb.Append(' ');
                    AppendLinearTrimmed(nary.Body, sb);
                }
                break;
            case MathDelimiterNode delim:
                if (TryUnwrapBinomial(delim, out MathFractionNode? binomLinear))
                {
                    AppendLinear(binomLinear, sb);
                    break;
                }
                sb.Append(delim.OpenSymbol);
                for (int i = 0; i < delim.Items.Count; i++)
                {
                    if (i > 0) sb.Append(delim.Separator ?? ", ");
                    AppendLinear(delim.Items[i], sb);
                }
                sb.Append(delim.CloseSymbol);
                break;
            case MathMatrixNode mat:
                (string open, string close) = mat.Kind switch
                {
                    MathMatrixKind.Parenthesized => ("(", ")"),
                    MathMatrixKind.Bracketed => ("[", "]"),
                    MathMatrixKind.Braced => ("{", "}"),
                    MathMatrixKind.Barred => ("|", "|"),
                    MathMatrixKind.DoubleBarred => ("\u2016", "\u2016"),
                    MathMatrixKind.Cases => ("{", "}"),
                    _ => ("[", "]")
                };
                sb.Append(open);
                for (int r = 0; r < mat.Rows.Count; r++)
                {
                    if (r > 0) sb.Append("; ");
                    for (int c = 0; c < mat.Rows[r].Count; c++)
                    {
                        if (c > 0) sb.Append(", ");
                        AppendLinear(mat.Rows[r][c], sb);
                    }
                }
                sb.Append(close);
                break;
            case MathAccentNode acc:
                AppendLinearTrimmed(acc.Base, sb);
                break;
            case MathSpaceNode:
                sb.Append(' ');
                break;
            case MathPlaceholderNode:
                sb.Append('\u25AF');
                break;
        }
    }

    private static bool TryUnwrapBinomial(MathDelimiterNode delim, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MathFractionNode? binom)
    {
        if (delim.OpenSymbol == "(" && delim.CloseSymbol == ")" && delim.Separator is null && delim.Items.Count == 1)
        {
            MathNode inner = delim.Items[0];
            if (inner is MathRowNode { Children.Count: 1 } singleRow)
            {
                inner = singleRow.Children[0];
            }

            if (inner is MathFractionNode { Kind: MathFractionKind.NoBar } f)
            {
                binom = f;
                return true;
            }
        }

        binom = null;
        return false;
    }

    private static void AppendWrappedIfComplex(MathNode node, StringBuilder sb)
    {
        int start = sb.Length;
        AppendLinearTrimmed(node, sb);
        int len = sb.Length - start;
        if (len > 1)
        {
            sb.Insert(start, '(');
            sb.Append(')');
        }
    }
}
