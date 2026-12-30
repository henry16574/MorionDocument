using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Equations;

/// <summary>
/// Pure `.NET 10` AOT 2D mathematical bounding-box layout engine and PDF vector/text operator emitter.
/// Used identically for embedded PDF equations, Word/PPT → PDF conversion, and <see cref="PdfEquationOverlayWriter"/>.
/// </summary>
public static class PdfMathVectorRenderer
{
    private sealed record LayoutBox(
        double Width,
        double Ascent,
        double Descent,
        Action<StringBuilder, double, double> EmitOps)
    {
        public double TotalHeight => Ascent + Descent;
    }

    /// <summary>Measures the 2D dimensions (in points) of <paramref name="node"/> at <paramref name="fontSizePt"/>.</summary>
    public static (double WidthPt, double AscentPt, double DescentPt) Measure(
        MathNode node,
        double fontSizePt)
    {
        ArgumentNullException.ThrowIfNull(node);
        var defaultRegistry = PdfFontFamilyRegistry.Create(PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        return Measure(node, fontSizePt, defaultRegistry);
    }

    internal static (double WidthPt, double AscentPt, double DescentPt) Measure(
        MathNode node,
        double fontSizePt,
        PdfFontFamilyRegistry fontRegistry)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(fontRegistry);
        double resolvedSize = double.IsFinite(fontSizePt) ? System.Math.Max(6.0, fontSizePt) : 12.0;
        LayoutBox box = Layout(node, resolvedSize, fontRegistry, null, "111111");
        return (box.Width, box.Ascent, box.Descent);
    }

    /// <summary>
    /// Emits PDF content stream operators rendering <paramref name="node"/> centered or aligned within a
    /// PDF bottom-up rectangle <c>(boxX, boxY, boxW, boxH)</c>.
    /// </summary>
    internal static void AppendEquationInRect(
        StringBuilder sb,
        MathNode node,
        double boxX,
        double boxY,
        double boxW,
        double boxH,
        double fontSizePt,
        string colorHex,
        TextAlignment alignment,
        string? equationNumber,
        PdfFontFamilyRegistry fontRegistry,
        string? customFontFamily = null)
    {
        if (!double.IsFinite(boxX) || !double.IsFinite(boxY) ||
            !double.IsFinite(boxW) || !double.IsFinite(boxH) ||
            boxW <= 0.0 || boxH <= 0.0)
        {
            return;
        }

        double resolvedSize = double.IsFinite(fontSizePt) ? System.Math.Clamp(fontSizePt, 6.0, 48.0) : 12.0;
        string normColor = DocumentColor.NormalizeHex(colorHex, "111111");
        LayoutBox box = Layout(node, resolvedSize, fontRegistry, customFontFamily, normColor);

        double reservedNumW = 0.0;
        string? eqNum = string.IsNullOrWhiteSpace(equationNumber) ? null : equationNumber.Trim();
        if (eqNum is not null)
        {
            reservedNumW = MeasureText(eqNum, resolvedSize * 0.85, fontRegistry, customFontFamily, bold: false, italic: false) + 12.0;
        }

        double boxWidth = double.IsFinite(box.Width) ? System.Math.Max(1.0, box.Width) : 1.0;
        double boxHeight = double.IsFinite(box.TotalHeight) ? System.Math.Max(1.0, box.TotalHeight) : resolvedSize;
        double availW = System.Math.Max(12.0, boxW - reservedNumW - 8.0);
        double availH = System.Math.Max(12.0, boxH - 4.0);
        double scale = System.Math.Min(1.0, System.Math.Min(availW / boxWidth, availH / boxHeight));
        if (!double.IsFinite(scale) || scale <= 0.0)
        {
            scale = 1.0;
        }

        double scaledW = box.Width * scale;
        double startX = alignment switch
        {
            TextAlignment.Left => boxX + 4.0,
            TextAlignment.Right => boxX + boxW - reservedNumW - scaledW - 4.0,
            _ => boxX + (availW - scaledW) * 0.5 + 4.0
        };
        double centerY = boxY + boxH * 0.5;
        double baselineY = centerY - (box.Ascent - box.Descent) * 0.5 * scale;

        sb.Append("q ");
        sb.Append(PdfWriterEngine.FormatColorOp(normColor, stroke: false)).Append(' ');
        sb.Append(PdfWriterEngine.FormatColorOp(normColor, stroke: true)).Append('\n');
        sb.Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(scale)} 0 0 {PdfWriterEngine.FormatNum(scale)} {PdfWriterEngine.FormatNum(startX)} {PdfWriterEngine.FormatNum(baselineY)} cm\n");
        box.EmitOps(sb, 0.0, 0.0);
        sb.Append("Q\n");

        if (eqNum is not null)
        {
            double numFontPt = resolvedSize * 0.85;
            double numW = MeasureText(eqNum, numFontPt, fontRegistry, customFontFamily, bold: false, italic: false);
            double numX = boxX + boxW - numW - 4.0;
            double numY = centerY - numFontPt * 0.32;
            sb.Append(PdfWriterEngine.FormatColorOp(normColor, stroke: false)).Append('\n');
            sb.Append(CultureInfo.InvariantCulture,
                $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(numX)} {PdfWriterEngine.FormatNum(numY)} Tm\n");
            fontRegistry.AppendStyledTextOperators(sb, eqNum, numFontPt, customFontFamily, bold: false, italic: false, monospace: false);
            sb.Append("ET\n");
        }
    }

    private static LayoutBox Layout(
        MathNode node,
        double fontPt,
        PdfFontFamilyRegistry reg,
        string? family,
        string colorHex)
    {
        switch (node)
        {
            case MathRowNode row:
                return LayoutRow(row.Children, fontPt, reg, family, colorHex);

            case MathTokenNode tok:
            {
                bool bold = tok.IsBold;
                bool italic = tok.IsItalic || (tok.Kind == MathTokenKind.Identifier && !tok.IsBold && tok.Text.Length == 1 && char.IsLetter(tok.Text[0]));
                string text = tok.Kind == MathTokenKind.Operator && tok.Text is "=" or "+" or "-" or "<" or ">"
                    ? tok.Text
                    : tok.Text;
                double w = System.Math.Max(fontPt * 0.28, MeasureText(text, fontPt, reg, family, bold, italic));
                double pad = tok.Kind == MathTokenKind.Operator && text is "=" or "+" or "-" or "<" or ">" or "\u00B1" or "\u2264" or "\u2265" or "\u2260" or "\u2248" or "\u2192"
                    ? fontPt * 0.16 : 0.5;
                double asc = fontPt * 0.78;
                double desc = fontPt * 0.24;
                return new LayoutBox(w + pad * 2.0, asc, desc, (sb, x, y) =>
                {
                    sb.Append(CultureInfo.InvariantCulture,
                        $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(x + pad)} {PdfWriterEngine.FormatNum(y)} Tm ");
                    reg.AppendStyledTextOperators(sb, text, fontPt, family, bold: bold, italic: italic, monospace: false);
                    sb.Append("ET\n");
                });
            }

            case MathSpaceNode sp:
            {
                double w = sp.Kind switch
                {
                    MathSpaceKind.Medium => fontPt * 0.28,
                    MathSpaceKind.Thick => fontPt * 0.38,
                    MathSpaceKind.Quad => fontPt * 1.0,
                    MathSpaceKind.DoubleQuad => fontPt * 2.0,
                    _ => fontPt * 0.18
                };
                return new LayoutBox(w, fontPt * 0.5, fontPt * 0.1, (_, _, _) => { });
            }

            case MathPlaceholderNode:
            {
                double w = fontPt * 0.62;
                double asc = fontPt * 0.72;
                double desc = fontPt * 0.14;
                double boxH = asc + desc - (fontPt * 0.08);
                double inset = fontPt * 0.06;
                return new LayoutBox(w, asc, desc, (sb, x, baseline) =>
                {
                    double bx = x + inset;
                    double by = baseline - desc + (fontPt * 0.04);
                    double bw = System.Math.Max(2.0, w - (2.0 * inset));
                    string dash = System.Math.Max(1.0, fontPt * 0.1).ToString("0.###", CultureInfo.InvariantCulture);
                    string lw = System.Math.Max(0.4, fontPt * 0.05).ToString("0.###", CultureInfo.InvariantCulture);
                    sb.Append("q ").Append(lw).Append(" w [").Append(dash).Append(' ').Append(dash).Append("] 0 d ");
                    sb.Append(PdfWriterEngine.FormatNum(bx)).Append(' ')
                        .Append(PdfWriterEngine.FormatNum(by)).Append(' ')
                        .Append(PdfWriterEngine.FormatNum(bw)).Append(' ')
                        .Append(PdfWriterEngine.FormatNum(boxH)).Append(" re S Q\n");
                });
            }

            case MathFractionNode frac:
            {
                if (frac.Kind is MathFractionKind.Skewed or MathFractionKind.Linear)
                {
                    double partPt = frac.Kind == MathFractionKind.Skewed ? System.Math.Max(6.0, fontPt * 0.74) : fontPt;
                    LayoutBox num = Layout(frac.Numerator, partPt, reg, family, colorHex);
                    LayoutBox den = Layout(frac.Denominator, partPt, reg, family, colorHex);
                    double slashW = fontPt * 0.42;
                    double numLift = frac.Kind == MathFractionKind.Skewed ? fontPt * 0.24 : 0.0;
                    double denDrop = frac.Kind == MathFractionKind.Skewed ? -fontPt * 0.14 : 0.0;
                    double totalW = num.Width + slashW + den.Width + fontPt * 0.12;
                    double asc = System.Math.Max(fontPt * 0.80, System.Math.Max(num.Ascent + numLift, den.Ascent + denDrop));
                    double desc = System.Math.Max(fontPt * 0.24, System.Math.Max(num.Descent - numLift, den.Descent - denDrop));

                    return new LayoutBox(totalW, asc, desc, (sb, x, y) =>
                    {
                        num.EmitOps(sb, x, y + numLift);
                        double slashX0 = x + num.Width + fontPt * 0.04;
                        double slashX1 = slashX0 + slashW - fontPt * 0.04;
                        if (frac.Kind == MathFractionKind.Skewed)
                        {
                            double strokeW = System.Math.Max(0.6, fontPt * 0.055);
                            sb.Append(CultureInfo.InvariantCulture,
                                $"{PdfWriterEngine.FormatNum(strokeW)} w {PdfWriterEngine.FormatNum(slashX0)} {PdfWriterEngine.FormatNum(y - desc * 0.75)} m " +
                                $"{PdfWriterEngine.FormatNum(slashX1)} {PdfWriterEngine.FormatNum(y + asc * 0.85)} l S\n");
                        }
                        else
                        {
                            sb.Append(CultureInfo.InvariantCulture,
                                $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(slashX0 + fontPt * 0.04)} {PdfWriterEngine.FormatNum(y)} Tm ");
                            reg.AppendStyledTextOperators(sb, "/", fontPt, family, bold: false, italic: false, monospace: false);
                            sb.Append("ET\n");
                        }

                        den.EmitOps(sb, x + num.Width + slashW + fontPt * 0.08, y + denDrop);
                    });
                }

                double subPt = System.Math.Max(6.0, fontPt * 0.78);
                LayoutBox stackedNum = Layout(frac.Numerator, subPt, reg, family, colorHex);
                LayoutBox stackedDen = Layout(frac.Denominator, subPt, reg, family, colorHex);
                double barGap = fontPt * 0.18;
                double axis = fontPt * 0.28;
                double innerW = System.Math.Max(stackedNum.Width, stackedDen.Width) + fontPt * 0.25;
                double stackedAsc = axis + barGap + stackedNum.TotalHeight;
                double stackedDesc = System.Math.Max(fontPt * 0.22, barGap + stackedDen.TotalHeight - axis);
                return new LayoutBox(innerW + 2.0, stackedAsc, stackedDesc, (sb, x, y) =>
                {
                    double barY = y + axis;
                    double numY = barY + barGap + stackedNum.Descent;
                    double denY = barY - barGap - stackedDen.Ascent;
                    stackedNum.EmitOps(sb, x + (innerW + 2.0 - stackedNum.Width) * 0.5, numY);
                    stackedDen.EmitOps(sb, x + (innerW + 2.0 - stackedDen.Width) * 0.5, denY);
                    if (frac.Kind != MathFractionKind.NoBar)
                    {
                        double strokeW = System.Math.Max(0.6, fontPt * 0.055);
                        sb.Append(CultureInfo.InvariantCulture,
                            $"{PdfWriterEngine.FormatNum(strokeW)} w {PdfWriterEngine.FormatNum(x + 1.0)} {PdfWriterEngine.FormatNum(barY)} m {PdfWriterEngine.FormatNum(x + innerW + 1.0)} {PdfWriterEngine.FormatNum(barY)} l S\n");
                    }
                });
            }

            case MathRadicalNode rad:
            {
                LayoutBox body = Layout(rad.Radicand, fontPt, reg, family, colorHex);
                LayoutBox? deg = rad.Degree is not null ? Layout(rad.Degree, System.Math.Max(5.5, fontPt * 0.55), reg, family, colorHex) : null;
                double hookW = fontPt * 0.58;
                double degW = deg is not null ? System.Math.Max(hookW * 0.6, deg.Width) : 0.0;
                double leftPad = System.Math.Max(hookW, degW * 0.5 + hookW * 0.65);
                double topPad = fontPt * 0.22;
                double asc = System.Math.Max(body.Ascent + topPad, deg is not null ? body.Ascent * 0.45 + deg.TotalHeight : 0.0);
                double desc = body.Descent + fontPt * 0.08;
                double totalW = leftPad + body.Width + fontPt * 0.22;
                return new LayoutBox(totalW, asc, desc, (sb, x, y) =>
                {
                    double strokeW = System.Math.Max(0.7, fontPt * 0.06);
                    double barTopY = y + body.Ascent + topPad * 0.65;
                    double botY = y - body.Descent * 0.85;
                    double midY = y + body.Ascent * 0.25;
                    double rootCornerX = x + leftPad - hookW * 0.12;
                    double vBotX = x + leftPad - hookW * 0.48;
                    double leftTipX = x + leftPad - hookW * 0.92;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"{PdfWriterEngine.FormatNum(strokeW)} w 1 j {PdfWriterEngine.FormatNum(leftTipX)} {PdfWriterEngine.FormatNum(midY)} m " +
                        $"{PdfWriterEngine.FormatNum(vBotX)} {PdfWriterEngine.FormatNum(botY)} l " +
                        $"{PdfWriterEngine.FormatNum(rootCornerX)} {PdfWriterEngine.FormatNum(barTopY)} l " +
                        $"{PdfWriterEngine.FormatNum(x + totalW - 1.0)} {PdfWriterEngine.FormatNum(barTopY)} l S\n");
                    if (deg is not null)
                    {
                        deg.EmitOps(sb, x + System.Math.Max(0.0, vBotX - deg.Width * 0.65 - x), midY + fontPt * 0.18 + deg.Descent);
                    }
                    body.EmitOps(sb, x + leftPad + fontPt * 0.08, y);
                });
            }

            case MathScriptNode scr:
            {
                LayoutBox b = Layout(scr.Base, fontPt, reg, family, colorHex);
                double scriptPt = System.Math.Max(5.5, fontPt * 0.65);
                LayoutBox? sup = scr.Superscript is not null ? Layout(scr.Superscript, scriptPt, reg, family, colorHex) : null;
                LayoutBox? sub = scr.Subscript is not null ? Layout(scr.Subscript, scriptPt, reg, family, colorHex) : null;
                double rightW = System.Math.Max(sup?.Width ?? 0.0, sub?.Width ?? 0.0);
                double supYShift = fontPt * 0.42;
                double subYShift = -fontPt * 0.24;
                double asc = System.Math.Max(b.Ascent, sup is not null ? supYShift + sup.Ascent : 0.0);
                double desc = System.Math.Max(b.Descent, sub is not null ? -subYShift + sub.Descent : 0.0);
                return new LayoutBox(b.Width + rightW + 1.0, asc, desc, (sb, x, y) =>
                {
                    b.EmitOps(sb, x, y);
                    double rx = x + b.Width + 0.8;
                    sup?.EmitOps(sb, rx, y + supYShift);
                    sub?.EmitOps(sb, rx, y + subYShift);
                });
            }

            case MathNaryNode nary:
            {
                double symPt = nary.OperatorSymbol == "lim" ? fontPt : fontPt * 1.38;
                double symW = System.Math.Max(fontPt * 0.8, MeasureText(nary.OperatorSymbol, symPt, reg, family, false, false));
                double limPt = System.Math.Max(5.5, fontPt * 0.64);
                LayoutBox? low = nary.LowerLimit is not null ? Layout(nary.LowerLimit, limPt, reg, family, colorHex) : null;
                LayoutBox? upp = nary.UpperLimit is not null ? Layout(nary.UpperLimit, limPt, reg, family, colorHex) : null;
                LayoutBox? body = nary.Body is not null ? Layout(nary.Body, fontPt, reg, family, colorHex) : null;

                double symAsc = symPt * 0.72;
                double symDesc = symPt * 0.28;
                double bodyOffset = body is not null ? fontPt * 0.2 : 0.0;

                if (!nary.LimitsAboveBelow)
                {
                    double limColW = System.Math.Max(low?.Width ?? 0.0, upp?.Width ?? 0.0);
                    double limGap = limColW > 0.0 ? fontPt * 0.08 : 0.0;
                    double supY = symAsc * 0.52;
                    double subY = -symDesc * 0.78;
                    double ascSide = System.Math.Max(symAsc, System.Math.Max(upp is not null ? supY + upp.Ascent : 0.0, body?.Ascent ?? 0.0));
                    double descSide = System.Math.Max(symDesc, System.Math.Max(low is not null ? -subY + low.Descent : 0.0, body?.Descent ?? 0.0));
                    double totalSideW = symW + limGap + limColW + bodyOffset + (body?.Width ?? 0.0);

                    return new LayoutBox(totalSideW, ascSide, descSide, (sb, x, y) =>
                    {
                        sb.Append(CultureInfo.InvariantCulture,
                            $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(y - fontPt * 0.1)} Tm ");
                        reg.AppendStyledTextOperators(sb, nary.OperatorSymbol, symPt, family, false, false, false);
                        sb.Append("ET\n");
                        double limX = x + symW + limGap;
                        upp?.EmitOps(sb, limX, y + supY);
                        low?.EmitOps(sb, limX, y + subY);
                        body?.EmitOps(sb, limX + limColW + bodyOffset, y);
                    });
                }

                double opColW = System.Math.Max(symW, System.Math.Max(low?.Width ?? 0.0, upp?.Width ?? 0.0)) + fontPt * 0.2;
                double uppH = upp is not null ? upp.TotalHeight + fontPt * 0.10 : 0.0;
                double lowH = low is not null ? low.TotalHeight + fontPt * 0.10 : 0.0;
                double asc = System.Math.Max(symAsc + uppH, body?.Ascent ?? 0.0);
                double desc = System.Math.Max(symDesc + lowH, body?.Descent ?? 0.0);
                double totalW = opColW + bodyOffset + (body?.Width ?? 0.0);

                return new LayoutBox(totalW, asc, desc, (sb, x, y) =>
                {
                    double symX = x + (opColW - symW) * 0.5;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(symX)} {PdfWriterEngine.FormatNum(y - fontPt * 0.1)} Tm ");
                    reg.AppendStyledTextOperators(sb, nary.OperatorSymbol, symPt, family, false, false, false);
                    sb.Append("ET\n");
                    if (upp is not null)
                    {
                        upp.EmitOps(sb, x + (opColW - upp.Width) * 0.5, y + symAsc + fontPt * 0.08 + upp.Descent);
                    }
                    if (low is not null)
                    {
                        low.EmitOps(sb, x + (opColW - low.Width) * 0.5, y - symDesc - fontPt * 0.08 - low.Ascent);
                    }
                    body?.EmitOps(sb, x + opColW + bodyOffset, y);
                });
            }

            case MathDelimiterNode delim:
            {
                LayoutBox inner = LayoutRow(delim.Items, fontPt, reg, family, colorHex, delim.Separator);
                double delimW = fontPt * 0.38;
                double leftW = string.IsNullOrEmpty(delim.OpenSymbol) ? 0.0 : delimW;
                double rightW = string.IsNullOrEmpty(delim.CloseSymbol) ? 0.0 : delimW;
                double asc = inner.Ascent + fontPt * 0.08;
                double desc = inner.Descent + fontPt * 0.08;
                return new LayoutBox(leftW + inner.Width + rightW, asc, desc, (sb, x, y) =>
                {
                    double topY = y + asc;
                    double botY = y - desc;
                    if (!string.IsNullOrEmpty(delim.OpenSymbol))
                    {
                        DrawStretchedDelimiter(sb, delim.OpenSymbol, x + leftW * 0.25, leftW * 0.65, botY, topY, fontPt);
                    }
                    inner.EmitOps(sb, x + leftW, y);
                    if (!string.IsNullOrEmpty(delim.CloseSymbol))
                    {
                        DrawStretchedDelimiter(sb, delim.CloseSymbol, x + leftW + inner.Width + rightW * 0.1, rightW * 0.65, botY, topY, fontPt);
                    }
                });
            }

            case MathMatrixNode mat:
                return LayoutMatrix(mat, fontPt, reg, family, colorHex);

            case MathAccentNode acc:
            {
                LayoutBox b = Layout(acc.Base, fontPt, reg, family, colorHex);
                double accH = fontPt * 0.30;
                bool isUnder = acc.Kind is MathAccentKind.Underline or MathAccentKind.Underbrace;
                double asc = isUnder ? b.Ascent : b.Ascent + accH;
                double desc = isUnder ? b.Descent + accH : b.Descent;
                return new LayoutBox(b.Width, asc, desc, (sb, x, y) =>
                {
                    b.EmitOps(sb, x, y);
                    double strokeW = System.Math.Max(0.65, fontPt * 0.055);
                    if (acc.Kind == MathAccentKind.Underbrace)
                    {
                        double baseY = y - b.Descent - fontPt * 0.08;
                        double depth = fontPt * 0.18;
                        DrawHorizontalCurlyBrace(sb, x, x + b.Width, baseY, -depth, strokeW);
                    }
                    else if (acc.Kind == MathAccentKind.Overbrace)
                    {
                        double baseY = y + b.Ascent + fontPt * 0.08;
                        double height = fontPt * 0.18;
                        DrawHorizontalCurlyBrace(sb, x, x + b.Width, baseY, height, strokeW);
                    }
                    else if (acc.Kind == MathAccentKind.Underline)
                    {
                        double ly = y - b.Descent - fontPt * 0.12;
                        sb.Append(CultureInfo.InvariantCulture,
                            $"{PdfWriterEngine.FormatNum(strokeW)} w {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(ly)} m {PdfWriterEngine.FormatNum(x + b.Width)} {PdfWriterEngine.FormatNum(ly)} l S\n");
                    }
                    else if (acc.Kind is MathAccentKind.Bar or MathAccentKind.Overline)
                    {
                        double ly = y + b.Ascent + fontPt * 0.12;
                        sb.Append(CultureInfo.InvariantCulture,
                            $"{PdfWriterEngine.FormatNum(strokeW)} w {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(ly)} m {PdfWriterEngine.FormatNum(x + b.Width)} {PdfWriterEngine.FormatNum(ly)} l S\n");
                    }
                    else
                    {
                        string glyph = acc.Kind switch
                        {
                            MathAccentKind.Vec => "\u2192",
                            MathAccentKind.Dot => "\u02D9",
                            MathAccentKind.DoubleDot => "\u00A8",
                            MathAccentKind.Tilde => "~",
                            _ => "^"
                        };
                        double gPt = fontPt * 0.72;
                        double gw = MeasureText(glyph, gPt, reg, family, false, false);
                        sb.Append(CultureInfo.InvariantCulture,
                            $"BT 1 0 0 1 {PdfWriterEngine.FormatNum(x + (b.Width - gw) * 0.5)} {PdfWriterEngine.FormatNum(y + b.Ascent + fontPt * 0.04)} Tm ");
                        reg.AppendStyledTextOperators(sb, glyph, gPt, family, false, false, false);
                        sb.Append("ET\n");
                    }
                });
            }

            default:
                return new LayoutBox(4.0, fontPt * 0.7, fontPt * 0.2, (_, _, _) => { });
        }
    }

    private static LayoutBox LayoutRow(
        IReadOnlyList<MathNode> children,
        double fontPt,
        PdfFontFamilyRegistry reg,
        string? family,
        string colorHex,
        string? separator = null)
    {
        if (children.Count == 0)
        {
            return new LayoutBox(fontPt * 0.3, fontPt * 0.7, fontPt * 0.2, (_, _, _) => { });
        }

        var boxes = new List<LayoutBox>(children.Count * 2);
        for (int i = 0; i < children.Count; i++)
        {
            if (i > 0 && separator is not null)
            {
                boxes.Add(Layout(new MathTokenNode(separator, MathTokenKind.Operator), fontPt, reg, family, colorHex));
            }
            boxes.Add(Layout(children[i], fontPt, reg, family, colorHex));
        }

        double totalW = 0.0;
        double maxAsc = fontPt * 0.65;
        double maxDesc = fontPt * 0.20;
        for (int i = 0; i < boxes.Count; i++)
        {
            totalW += boxes[i].Width;
            if (boxes[i].Ascent > maxAsc) maxAsc = boxes[i].Ascent;
            if (boxes[i].Descent > maxDesc) maxDesc = boxes[i].Descent;
        }

        return new LayoutBox(totalW, maxAsc, maxDesc, (sb, x, y) =>
        {
            double curX = x;
            for (int i = 0; i < boxes.Count; i++)
            {
                boxes[i].EmitOps(sb, curX, y);
                curX += boxes[i].Width;
            }
        });
    }

    private static LayoutBox LayoutMatrix(
        MathMatrixNode mat,
        double fontPt,
        PdfFontFamilyRegistry reg,
        string? family,
        string colorHex)
    {
        int rowCount = mat.Rows.Count;
        int colCount = 0;
        for (int r = 0; r < rowCount; r++) colCount = System.Math.Max(colCount, mat.Rows[r].Count);
        if (rowCount == 0 || colCount == 0)
        {
            return new LayoutBox(fontPt, fontPt * 0.7, fontPt * 0.2, (_, _, _) => { });
        }

        var cells = new LayoutBox[rowCount, colCount];
        double[] colW = new double[colCount];
        double[] rowAsc = new double[rowCount];
        double[] rowDesc = new double[rowCount];

        for (int r = 0; r < rowCount; r++)
        {
            for (int c = 0; c < mat.Rows[r].Count; c++)
            {
                LayoutBox b = Layout(mat.Rows[r][c], fontPt * 0.88, reg, family, colorHex);
                cells[r, c] = b;
                if (b.Width > colW[c]) colW[c] = b.Width;
                if (b.Ascent > rowAsc[r]) rowAsc[r] = b.Ascent;
                if (b.Descent > rowDesc[r]) rowDesc[r] = b.Descent;
            }
        }

        double colGap = fontPt * 0.55;
        double rowGap = fontPt * 0.35;
        double gridW = 0.0;
        for (int c = 0; c < colCount; c++) gridW += colW[c] + (c > 0 ? colGap : 0.0);
        double gridH = 0.0;
        for (int r = 0; r < rowCount; r++) gridH += rowAsc[r] + rowDesc[r] + (r > 0 ? rowGap : 0.0);

        (string? open, string? close) = mat.Kind switch
        {
            MathMatrixKind.Parenthesized => ("(", ")"),
            MathMatrixKind.Bracketed => ("[", "]"),
            MathMatrixKind.Braced => ("{", "}"),
            MathMatrixKind.Barred => ("|", "|"),
            MathMatrixKind.DoubleBarred => ("\u2016", "\u2016"),
            MathMatrixKind.Cases => ("{", null),
            _ => (null, null)
        };

        double delimW = fontPt * 0.42;
        double leftW = open is not null ? delimW : 0.0;
        double rightW = close is not null ? delimW : 0.0;
        double halfH = gridH * 0.5;
        double axis = fontPt * 0.25;
        double asc = halfH + axis + fontPt * 0.1;
        double desc = System.Math.Max(fontPt * 0.2, halfH - axis + fontPt * 0.1);

        return new LayoutBox(leftW + gridW + rightW, asc, desc, (sb, x, y) =>
        {
            double topY = y + asc - fontPt * 0.05;
            double botY = y - desc + fontPt * 0.05;
            if (open is not null) DrawStretchedDelimiter(sb, open, x + 2.0, leftW * 0.7, botY, topY, fontPt);
            if (close is not null) DrawStretchedDelimiter(sb, close, x + leftW + gridW + rightW * 0.15, rightW * 0.7, botY, topY, fontPt);

            double curTop = y + axis + halfH;
            for (int r = 0; r < rowCount; r++)
            {
                double rowBaseline = curTop - rowAsc[r];
                double curX = x + leftW;
                for (int c = 0; c < mat.Rows[r].Count; c++)
                {
                    LayoutBox cell = cells[r, c];
                    double cellX = mat.Kind == MathMatrixKind.Cases ? curX : curX + (colW[c] - cell.Width) * 0.5;
                    cell.EmitOps(sb, cellX, rowBaseline);
                    curX += colW[c] + colGap;
                }
                curTop -= rowAsc[r] + rowDesc[r] + rowGap;
            }
        });
    }

    private static void DrawStretchedDelimiter(StringBuilder sb, string sym, double x, double w, double botY, double topY, double fontPt)
    {
        double strokeW = System.Math.Max(0.75, fontPt * 0.06);
        double midY = (botY + topY) * 0.5;
        sb.Append(CultureInfo.InvariantCulture, $"{PdfWriterEngine.FormatNum(strokeW)} w 1 J ");
        switch (sym)
        {
            case "(":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x - w * 0.15)} {PdfWriterEngine.FormatNum(topY * 0.65 + botY * 0.35)} " +
                    $"{PdfWriterEngine.FormatNum(x - w * 0.15)} {PdfWriterEngine.FormatNum(topY * 0.35 + botY * 0.65)} " +
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(botY)} c S\n");
                break;
            case ")":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x + w * 1.15)} {PdfWriterEngine.FormatNum(topY * 0.65 + botY * 0.35)} " +
                    $"{PdfWriterEngine.FormatNum(x + w * 1.15)} {PdfWriterEngine.FormatNum(topY * 0.35 + botY * 0.65)} " +
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(botY)} c S\n");
                break;
            case "[":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(topY)} m {PdfWriterEngine.FormatNum(x + 1.0)} {PdfWriterEngine.FormatNum(topY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + 1.0)} {PdfWriterEngine.FormatNum(botY)} l {PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "]":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(topY)} m {PdfWriterEngine.FormatNum(x + w - 1.0)} {PdfWriterEngine.FormatNum(topY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w - 1.0)} {PdfWriterEngine.FormatNum(botY)} l {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "{":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(topY)} m {PdfWriterEngine.FormatNum(x + w * 0.45)} {PdfWriterEngine.FormatNum(topY - fontPt * 0.12)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.45)} {PdfWriterEngine.FormatNum(midY + fontPt * 0.12)} l {PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(midY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.45)} {PdfWriterEngine.FormatNum(midY - fontPt * 0.12)} l {PdfWriterEngine.FormatNum(x + w * 0.45)} {PdfWriterEngine.FormatNum(botY + fontPt * 0.12)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "}":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(topY)} m {PdfWriterEngine.FormatNum(x + w * 0.55)} {PdfWriterEngine.FormatNum(topY - fontPt * 0.12)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.55)} {PdfWriterEngine.FormatNum(midY + fontPt * 0.12)} l {PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(midY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.55)} {PdfWriterEngine.FormatNum(midY - fontPt * 0.12)} l {PdfWriterEngine.FormatNum(x + w * 0.55)} {PdfWriterEngine.FormatNum(botY + fontPt * 0.12)} l " +
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "\u2016":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w * 0.3)} {PdfWriterEngine.FormatNum(topY)} m {PdfWriterEngine.FormatNum(x + w * 0.3)} {PdfWriterEngine.FormatNum(botY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.7)} {PdfWriterEngine.FormatNum(topY)} m {PdfWriterEngine.FormatNum(x + w * 0.7)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "\u27E8":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(midY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "\u27E9":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(midY)} l " +
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "\u230A":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w * 0.25)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.25)} {PdfWriterEngine.FormatNum(botY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "\u230B":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w * 0.75)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.75)} {PdfWriterEngine.FormatNum(botY)} l " +
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "\u2308":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.25)} {PdfWriterEngine.FormatNum(topY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.25)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            case "\u2309":
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x)} {PdfWriterEngine.FormatNum(topY)} m " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.75)} {PdfWriterEngine.FormatNum(topY)} l " +
                    $"{PdfWriterEngine.FormatNum(x + w * 0.75)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
            default:
                sb.Append(CultureInfo.InvariantCulture,
                    $"{PdfWriterEngine.FormatNum(x + w * 0.5)} {PdfWriterEngine.FormatNum(topY)} m {PdfWriterEngine.FormatNum(x + w * 0.5)} {PdfWriterEngine.FormatNum(botY)} l S\n");
                break;
        }
    }

    private static void DrawHorizontalCurlyBrace(
        StringBuilder sb,
        double leftX,
        double rightX,
        double baseY,
        double deltaY,
        double strokeW)
    {
        double width = System.Math.Max(4.0, rightX - leftX);
        double midX = leftX + width * 0.5;
        double midY = baseY + deltaY * 0.55;
        double tipY = baseY + deltaY;
        double shoulder = System.Math.Min(width * 0.18, System.Math.Abs(deltaY) * 1.4);
        double innerHandle = System.Math.Min(width * 0.12, System.Math.Abs(deltaY) * 0.9);

        sb.Append(CultureInfo.InvariantCulture, $"{PdfWriterEngine.FormatNum(strokeW)} w 1 J ");
        sb.Append(CultureInfo.InvariantCulture,
            $"{PdfWriterEngine.FormatNum(leftX)} {PdfWriterEngine.FormatNum(baseY)} m " +
            $"{PdfWriterEngine.FormatNum(leftX)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(leftX + shoulder * 0.4)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(leftX + shoulder)} {PdfWriterEngine.FormatNum(midY)} c " +
            $"{PdfWriterEngine.FormatNum(midX - innerHandle)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(midX)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(midX)} {PdfWriterEngine.FormatNum(tipY)} c " +
            $"{PdfWriterEngine.FormatNum(midX)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(midX + innerHandle)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(rightX - shoulder)} {PdfWriterEngine.FormatNum(midY)} c " +
            $"{PdfWriterEngine.FormatNum(rightX - shoulder * 0.4)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(rightX)} {PdfWriterEngine.FormatNum(midY)} " +
            $"{PdfWriterEngine.FormatNum(rightX)} {PdfWriterEngine.FormatNum(baseY)} c S\n");
    }

    private static double MeasureText(string text, double fontPt, PdfFontFamilyRegistry reg, string? family, bool bold, bool italic) =>
        string.IsNullOrEmpty(text) ? 0.0 : reg.MeasureStyledTextWidthPt(text, fontPt, family, bold, italic, monospace: false);
}
