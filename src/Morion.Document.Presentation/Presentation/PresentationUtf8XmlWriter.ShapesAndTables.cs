using System;
using System.Collections.Generic;

namespace Morion.Document.Presentation;

internal static partial class PresentationUtf8XmlWriter
{
    private static void WriteSimpleSolidRectShapeUtf8(
        ref PooledUtf8XmlWriter w,
        double xIn,
        double yIn,
        double wIn,
        double hIn,
        uint shapeId,
        string fillHex,
        PresentationThemeBuilder theme)
    {
        w.WriteRaw("<p:sp><p:nvSpPr><p:cNvPr id=\""u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\" name=\"Shape "u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>"u8);

        WriteShapePrUtf8(
            ref w, xIn, yIn, wIn, hIn,
            "rect"u8, isRoundRect: false,
            fillHex, borderHex: null, borderWidthPt: 1.0, cornerRadiusPt: null,
            theme, SchemeColorHint.Accent, SchemeColorHint.General);

        w.WriteRaw("<p:txBody><a:bodyPr wrap=\"square\" rtlCol=\"0\" anchor=\"ctr\"/><a:lstStyle/><a:p><a:endParaRPr lang=\"en-US\"/></a:p></p:txBody></p:sp>"u8);
    }

    private static void WriteShapeModelUtf8(
        ref PooledUtf8XmlWriter w,
        SlideShapeModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides)
    {
        SlideShapeBuilder style = model.Style;
        (string RelId, bool IsSlideJump)? resolvedLink =
            style.LinkTarget is not null ? PresentationAdvancedWriter.ResolveHyperlink(style.LinkTarget, pkg, slidePart, totalSlides) : null;

        ReadOnlySpan<byte> prst = model.Kind switch
        {
            ShapeKind.RoundedRectangle => "roundRect"u8,
            ShapeKind.Ellipse => "ellipse"u8,
            ShapeKind.Triangle => "triangle"u8,
            ShapeKind.RightArrow => "rightArrow"u8,
            ShapeKind.Diamond => "diamond"u8,
            ShapeKind.Star5 => "star5"u8,
            ShapeKind.Line => "line"u8,
            _ => "rect"u8
        };
        bool isRoundRect = model.Kind == ShapeKind.RoundedRectangle;

        string? fill = model.Kind == ShapeKind.Line ? null : style.FillColorHex;
        string? border = model.Kind == ShapeKind.Line
            ? (style.BorderColorHex ?? style.FillColorHex)
            : style.BorderColorHex;
        SchemeColorHint shapeFillHint = string.IsNullOrEmpty(border) ? SchemeColorHint.Accent : SchemeColorHint.Surface;

        w.WriteRaw("<p:sp><p:nvSpPr><p:cNvPr id=\""u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\" name=\"Shape "u8);
        w.WriteUInt(shapeId);
        if (resolvedLink.HasValue)
        {
            w.WriteRaw("\">"u8);
            WriteHlinkClickUtf8(ref w, resolvedLink.Value.RelId, resolvedLink.Value.IsSlideJump);
            w.WriteRaw("</p:cNvPr>"u8);
        }
        else
        {
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("<p:cNvSpPr/><p:nvPr/></p:nvSpPr>"u8);

        WriteShapePrUtf8(
            ref w, model.XInches, model.YInches, model.WInches, model.HInches,
            prst, isRoundRect,
            fill, border, style.BorderWidthPtValue,
            isRoundRect ? style.CornerRadiusPtValue : null,
            theme, shapeFillHint, SchemeColorHint.General);

        if (string.IsNullOrEmpty(style.TextValue))
        {
            w.WriteRaw("<p:txBody><a:bodyPr wrap=\"square\" rtlCol=\"0\" anchor=\"ctr\"/><a:lstStyle/><a:p><a:endParaRPr lang=\"en-US\"/></a:p></p:txBody></p:sp>"u8);
            return;
        }

        w.WriteRaw("<p:txBody>"u8);
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(style.TextValue);
        int szHundredths = OoxmlUnits.PointsToHundredthPoints(style.FontSizePtValue);
        ReadOnlySpan<byte> algn = ToDrawAlignmentUtf8(style.TextAlign);

        if (clean.AsSpan().IndexOfAny('\r', '\n') < 0)
        {
            WriteBodyPrSingleLineUtf8(
                ref w, "ctr"u8, 0.08, 0.04, style.AutoFitEnabled,
                clean, model.WInches, model.HInches, style.FontSizePtValue, 1.18, style.IsBold, rtlColZero: true);
            w.WriteRaw("<a:lstStyle/>"u8);
            WriteShapeTextParagraphUtf8(ref w, clean, algn, szHundredths, style.IsBold, style.TextColorHex, resolvedLink, theme);
        }
        else
        {
            string[] textLines = clean
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');
            WriteBodyPrMultiLineUtf8(
                ref w, "ctr"u8, 0.08, 0.04, style.AutoFitEnabled,
                textLines, model.WInches, model.HInches, style.FontSizePtValue, 1.18, 0.0, style.IsBold, rtlColZero: true);
            w.WriteRaw("<a:lstStyle/>"u8);
            for (int i = 0; i < textLines.Length; i++)
            {
                WriteShapeTextParagraphUtf8(ref w, textLines[i], algn, szHundredths, style.IsBold, style.TextColorHex, resolvedLink, theme);
            }
        }

        w.WriteRaw("</p:txBody></p:sp>"u8);
    }

    private static void WriteShapeTextParagraphUtf8(
        ref PooledUtf8XmlWriter w,
        string line,
        ReadOnlySpan<byte> algn,
        int szHundredths,
        bool isBold,
        string textColorHex,
        (string RelId, bool IsSlideJump)? resolvedLink,
        PresentationThemeBuilder theme)
    {
        string lang = PresentationTypographyHelper.ResolveLanguageTag(line);
        w.WriteRaw("<a:p><a:pPr algn=\""u8);
        w.WriteRaw(algn);
        w.WriteRaw("\" eaLnBrk=\"1\" hangingPunct=\"1\"/><a:r>"u8);
        WriteRunPrUtf8(
            ref w, szHundredths, isBold, italic: false, textColorHex,
            theme.BodyFontName, theme.EastAsiaFontName,
            underline: false, resolvedLink?.RelId, resolvedLink?.IsSlideJump ?? false,
            lang, theme, SchemeColorHint.Text, isHeading: false);
        WriteCleanTextElementUtf8(ref w, line);
        w.WriteRaw("</a:r><a:endParaRPr lang=\""u8);
        w.WriteXmlAttrSanitized(lang);
        w.WriteRaw("\" sz=\""u8);
        w.WriteInt(szHundredths);
        w.WriteRaw("\"/></a:p>"u8);
    }

    private static void WriteTableModelUtf8(
        ref PooledUtf8XmlWriter w,
        SlideTableModel model,
        uint shapeId,
        PresentationThemeBuilder theme)
    {
        SlideTableBuilder tbl = model.Table;
        int colCount = 0;
        for (int i = 0; i < tbl.Rows.Count; i++)
        {
            if (tbl.Rows[i].Length > colCount) colCount = tbl.Rows[i].Length;
        }

        colCount = Math.Max(1, colCount);
        long x = OoxmlUnits.InchesToEmu(model.XInches);
        long y = OoxmlUnits.InchesToEmu(model.YInches);
        long totalW = Math.Max(914400L, OoxmlUnits.InchesToEmu(model.WInches));
        long totalH = Math.Max(457200L, OoxmlUnits.InchesToEmu(model.HInches));
        Span<long> stackWidths = colCount <= 16 ? stackalloc long[16] : default;
        long[]? heapWidths = colCount > 16 ? new long[colCount] : null;
        Span<long> colWidths = heapWidths is not null ? heapWidths.AsSpan() : stackWidths[..colCount];
        ResolveTableColumnWidthsEmuInto(totalW, colCount, tbl.ColumnWidthPercents, colWidths);
        long rowH = Math.Max(320000L, totalH / Math.Max(1, tbl.Rows.Count));

        w.WriteRaw("<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\""u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\" name=\"Table "u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr><p:xfrm><a:off x=\""u8);
        w.WriteLong(x);
        w.WriteRaw("\" y=\""u8);
        w.WriteLong(y);
        w.WriteRaw("\"/><a:ext cx=\""u8);
        w.WriteLong(totalW);
        w.WriteRaw("\" cy=\""u8);
        w.WriteLong(totalH);
        w.WriteRaw("\"/></p:xfrm><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblPr firstRow=\""u8);
        w.WriteRaw(tbl.FirstRowIsHeader ? "1"u8 : "0"u8);
        w.WriteRaw("\" bandRow=\"1\"/><a:tblGrid>"u8);

        for (int c = 0; c < colCount; c++)
        {
            w.WriteRaw("<a:gridCol w=\""u8);
            w.WriteLong(colWidths[c]);
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("</a:tblGrid>"u8);

        int szHundredths = OoxmlUnits.PointsToHundredthPoints(tbl.FontSizePtValue);
        for (int rIdx = 0; rIdx < tbl.Rows.Count; rIdx++)
        {
            bool isHeader = tbl.FirstRowIsHeader && rIdx == 0;
            w.WriteRaw("<a:tr h=\""u8);
            w.WriteLong(rowH);
            w.WriteRaw("\">"u8);

            string[] rowArr = tbl.Rows[rIdx];
            for (int cIdx = 0; cIdx < colCount; cIdx++)
            {
                bool isHighlighted = !isHeader && tbl.HighlightColumnIndex == cIdx;
                string bgHex = isHeader
                    ? tbl.HeaderFillHex
                    : (isHighlighted ? tbl.HighlightColumnFillHex : ((rIdx & 1) == 1 ? tbl.AlternateRowFillHex : tbl.BodyFillHex));
                string fgHex = isHeader
                    ? tbl.HeaderTextHex
                    : (isHighlighted && DocumentColor.GetContrastRatio(bgHex, tbl.TextColorHex) < 4.5
                        ? DocumentColor.PickContrastingTextColor(bgHex)
                        : tbl.TextColorHex);

                string val = cIdx < rowArr.Length ? rowArr[cIdx] : string.Empty;
                string clean = OoxmlXmlSecurity.StripInvalidXmlChars(val);
                string lang = PresentationTypographyHelper.ResolveLanguageTag(clean);

                w.WriteRaw("<a:tc><a:txBody><a:bodyPr wrap=\"square\"/><a:lstStyle/><a:p><a:pPr algn=\"l\" eaLnBrk=\"1\" hangingPunct=\"1\"/><a:r>"u8);
                WriteRunPrUtf8(
                    ref w, szHundredths, isHeader || isHighlighted, italic: false, fgHex,
                    theme.BodyFontName, theme.EastAsiaFontName,
                    underline: false, hlinkRelId: null, isSlideJump: false,
                    lang, theme, SchemeColorHint.Text, isHeading: false);
                WriteCleanTextElementUtf8(ref w, clean);
                w.WriteRaw("</a:r><a:endParaRPr lang=\""u8);
                w.WriteXmlAttrSanitized(lang);
                w.WriteRaw("\" sz=\""u8);
                w.WriteInt(szHundredths);
                w.WriteRaw("\"/></a:p></a:txBody><a:tcPr marL=\"91440\" marR=\"91440\" marT=\"54864\" marB=\"54864\" anchor=\"ctr\">"u8);

                WriteCellBorderUtf8(ref w, "lnL"u8, tbl.BorderColorHex, theme);
                WriteCellBorderUtf8(ref w, "lnR"u8, tbl.BorderColorHex, theme);
                WriteCellBorderUtf8(ref w, "lnT"u8, tbl.BorderColorHex, theme);
                WriteCellBorderUtf8(ref w, "lnB"u8, tbl.BorderColorHex, theme);

                w.WriteRaw("<a:solidFill>"u8);
                PresentationSchemeColorHelper.WriteColorElementUtf8(ref w, bgHex, theme, isHeader ? SchemeColorHint.Accent : SchemeColorHint.Surface);
                w.WriteRaw("</a:solidFill></a:tcPr></a:tc>"u8);
            }

            w.WriteRaw("</a:tr>"u8);
        }

        w.WriteRaw("</a:tbl></a:graphicData></a:graphic></p:graphicFrame>"u8);
    }

    private static void WriteCellBorderUtf8(
        ref PooledUtf8XmlWriter w,
        ReadOnlySpan<byte> edge,
        string colorHex,
        PresentationThemeBuilder theme)
    {
        w.WriteRaw("<a:"u8);
        w.WriteRaw(edge);
        w.WriteRaw(" w=\"12700\" cap=\"flat\" cmpd=\"sng\" algn=\"ctr\"><a:solidFill>"u8);
        PresentationSchemeColorHelper.WriteColorElementUtf8(ref w, colorHex, theme, SchemeColorHint.General);
        w.WriteRaw("</a:solidFill></a:"u8);
        w.WriteRaw(edge);
        w.WriteByte((byte)'>');
    }

    private static void WriteGroupElementUtf8(
        ref PooledUtf8XmlWriter w,
        SlideGroupModel grp,
        ref uint shapeId,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides,
        ref int mediaCounter,
        ref int chartCounter)
    {
        uint groupId = shapeId++;
        long x = OoxmlUnits.InchesToEmu(grp.XInches);
        long y = OoxmlUnits.InchesToEmu(grp.YInches);
        long cx = Math.Max(12700L, OoxmlUnits.InchesToEmu(grp.WInches));
        long cy = Math.Max(12700L, OoxmlUnits.InchesToEmu(grp.HInches));

        w.WriteRaw("<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\""u8);
        w.WriteUInt(groupId);
        w.WriteRaw("\" name=\""u8);
        w.WriteXmlAttrSanitized(grp.Name);
        w.WriteRaw("\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\""u8);
        w.WriteLong(x);
        w.WriteRaw("\" y=\""u8);
        w.WriteLong(y);
        w.WriteRaw("\"/><a:ext cx=\""u8);
        w.WriteLong(cx);
        w.WriteRaw("\" cy=\""u8);
        w.WriteLong(cy);
        w.WriteRaw("\"/><a:chOff x=\""u8);
        w.WriteLong(x);
        w.WriteRaw("\" y=\""u8);
        w.WriteLong(y);
        w.WriteRaw("\"/><a:chExt cx=\""u8);
        w.WriteLong(cx);
        w.WriteRaw("\" cy=\""u8);
        w.WriteLong(cy);
        w.WriteRaw("\"/></a:xfrm></p:grpSpPr>"u8);

        for (int i = 0; i < grp.Children.Count; i++)
        {
            WriteSlideElementUtf8(ref w, grp.Children[i], ref shapeId, pres, pkg, slidePart, totalSlides, ref mediaCounter, ref chartCounter);
        }

        w.WriteRaw("</p:grpSp>"u8);
    }

    private static void WriteShapePrUtf8(
        ref PooledUtf8XmlWriter w,
        double xIn,
        double yIn,
        double wIn,
        double hIn,
        ReadOnlySpan<byte> prst,
        bool isRoundRect,
        string? fillHex,
        string? borderHex,
        double borderWidthPt,
        double? cornerRadiusPt,
        PresentationThemeBuilder theme,
        SchemeColorHint fillHint,
        SchemeColorHint borderHint)
    {
        w.WriteRaw("<p:spPr><a:xfrm><a:off x=\""u8);
        w.WriteLong(OoxmlUnits.InchesToEmu(xIn));
        w.WriteRaw("\" y=\""u8);
        w.WriteLong(OoxmlUnits.InchesToEmu(yIn));
        w.WriteRaw("\"/><a:ext cx=\""u8);
        w.WriteLong(Math.Max(12700L, OoxmlUnits.InchesToEmu(wIn)));
        w.WriteRaw("\" cy=\""u8);
        w.WriteLong(Math.Max(12700L, OoxmlUnits.InchesToEmu(hIn)));
        w.WriteRaw("\"/></a:xfrm><a:prstGeom prst=\""u8);
        w.WriteRaw(prst);
        w.WriteRaw("\">"u8);

        if (isRoundRect)
        {
            int adj = PresentationTypographyHelper.ComputeRoundRectAdj(
                wIn, hIn, cornerRadiusPt ?? PresentationTypographyHelper.DefaultRoundRectCornerRadiusPt);
            w.WriteRaw("<a:avLst><a:gd name=\"adj\" fmla=\"val "u8);
            w.WriteInt(adj);
            w.WriteRaw("\"/></a:avLst></a:prstGeom>"u8);
        }
        else
        {
            w.WriteRaw("<a:avLst/></a:prstGeom>"u8);
        }

        if (!string.IsNullOrEmpty(fillHex))
        {
            w.WriteRaw("<a:solidFill>"u8);
            PresentationSchemeColorHelper.WriteColorElementUtf8(ref w, fillHex, theme, fillHint);
            w.WriteRaw("</a:solidFill>"u8);
        }
        else
        {
            w.WriteRaw("<a:noFill/>"u8);
        }

        if (!string.IsNullOrEmpty(borderHex))
        {
            w.WriteRaw("<a:ln w=\""u8);
            w.WriteLong(OoxmlUnits.PointsToEmu(borderWidthPt));
            w.WriteRaw("\"><a:solidFill>"u8);
            PresentationSchemeColorHelper.WriteColorElementUtf8(ref w, borderHex, theme, borderHint);
            w.WriteRaw("</a:solidFill></a:ln>"u8);
        }

        w.WriteRaw("</p:spPr>"u8);
    }

    private static void WriteBodyPrSingleLineUtf8(
        ref PooledUtf8XmlWriter w,
        ReadOnlySpan<byte> anchor,
        double hPadInches,
        double vPadInches,
        bool autoFitEnabled,
        string singleLine,
        double boxWInches,
        double boxHInches,
        double fontSizePt,
        double lineSpacing,
        bool isBold,
        bool rtlColZero)
    {
        WriteBodyPrHeaderUtf8(ref w, anchor, hPadInches, vPadInches, rtlColZero);
        if (!autoFitEnabled)
        {
            w.WriteRaw("/>"u8);
            return;
        }

        PresentationTypographyHelper.AutoFitPlan plan = PresentationTypographyHelper.ComputeAutoFitSingleLine(
            singleLine, boxWInches, boxHInches, fontSizePt, lineSpacing, isBold, hPadInches * 2.0, vPadInches * 2.0);
        WriteBodyPrAutoFitTailUtf8(ref w, in plan);
    }

    private static void WriteBodyPrMultiLineUtf8(
        ref PooledUtf8XmlWriter w,
        ReadOnlySpan<byte> anchor,
        double hPadInches,
        double vPadInches,
        bool autoFitEnabled,
        IReadOnlyList<string> paragraphs,
        double boxWInches,
        double boxHInches,
        double fontSizePt,
        double lineSpacing,
        double spaceAfterPt,
        bool isBold,
        bool rtlColZero)
    {
        WriteBodyPrHeaderUtf8(ref w, anchor, hPadInches, vPadInches, rtlColZero);
        if (!autoFitEnabled)
        {
            w.WriteRaw("/>"u8);
            return;
        }

        PresentationTypographyHelper.AutoFitPlan plan = PresentationTypographyHelper.ComputeAutoFit(
            paragraphs, boxWInches, boxHInches, fontSizePt, lineSpacing, spaceAfterPt, isBold, hPadInches * 2.0, vPadInches * 2.0);
        WriteBodyPrAutoFitTailUtf8(ref w, in plan);
    }

    private static void WriteBodyPrHeaderUtf8(
        ref PooledUtf8XmlWriter w,
        ReadOnlySpan<byte> anchor,
        double hPadInches,
        double vPadInches,
        bool rtlColZero)
    {
        long hIns = OoxmlUnits.InchesToEmu(Math.Max(0.0, hPadInches));
        long vIns = OoxmlUnits.InchesToEmu(Math.Max(0.0, vPadInches));
        w.WriteRaw("<a:bodyPr wrap=\"square\" lIns=\""u8);
        w.WriteLong(hIns);
        w.WriteRaw("\" tIns=\""u8);
        w.WriteLong(vIns);
        w.WriteRaw("\" rIns=\""u8);
        w.WriteLong(hIns);
        w.WriteRaw("\" bIns=\""u8);
        w.WriteLong(vIns);
        if (rtlColZero)
        {
            w.WriteRaw("\" rtlCol=\"0"u8);
        }

        w.WriteRaw("\" anchor=\""u8);
        w.WriteRaw(anchor);
        w.WriteByte((byte)'"');
    }

    private static void WriteBodyPrAutoFitTailUtf8(
        ref PooledUtf8XmlWriter w,
        in PresentationTypographyHelper.AutoFitPlan plan)
    {
        w.WriteRaw("><a:normAutofit"u8);
        if (plan.FontScalePermille.HasValue)
        {
            w.WriteRaw(" fontScale=\""u8);
            w.WriteInt(plan.FontScalePermille.Value);
            w.WriteByte((byte)'"');
        }

        if (plan.LineSpaceReductionPermille.HasValue)
        {
            w.WriteRaw(" lnSpcReduction=\""u8);
            w.WriteInt(plan.LineSpaceReductionPermille.Value);
            w.WriteByte((byte)'"');
        }

        w.WriteRaw("/></a:bodyPr>"u8);
    }

    private static void WriteRunPrUtf8(
        ref PooledUtf8XmlWriter w,
        int szHundredths,
        bool bold,
        bool italic,
        string colorHex,
        string latinFont,
        string eaFont,
        bool underline,
        string? hlinkRelId,
        bool isSlideJump,
        string lang,
        PresentationThemeBuilder theme,
        SchemeColorHint colorHint,
        bool isHeading)
    {
        w.WriteRaw("<a:rPr lang=\""u8);
        w.WriteXmlAttrSanitized(lang);
        w.WriteRaw("\" sz=\""u8);
        w.WriteInt(szHundredths);
        w.WriteByte((byte)'"');
        if (bold) w.WriteRaw(" b=\"1\""u8);
        if (italic) w.WriteRaw(" i=\"1\""u8);
        if (underline) w.WriteRaw(" u=\"sng\""u8);
        w.WriteRaw("><a:solidFill>"u8);

        (string resolvedLatin, string resolvedEa, string resolvedCs) =
            PresentationSchemeColorHelper.ResolveThemeTypefaces(latinFont, eaFont, theme, isHeading);

        PresentationSchemeColorHelper.WriteColorElementUtf8(ref w, colorHex, theme, colorHint);
        w.WriteRaw("</a:solidFill><a:latin typeface=\""u8);
        w.WriteXmlAttrSanitized(resolvedLatin);
        w.WriteRaw("\"/><a:ea typeface=\""u8);
        w.WriteXmlAttrSanitized(resolvedEa);
        w.WriteRaw("\"/><a:cs typeface=\""u8);
        w.WriteXmlAttrSanitized(resolvedCs);
        w.WriteRaw("\"/>"u8);

        if (!string.IsNullOrEmpty(hlinkRelId))
        {
            WriteHlinkClickUtf8(ref w, hlinkRelId, isSlideJump);
        }

        w.WriteRaw("</a:rPr>"u8);
    }

    private static void WriteHlinkClickUtf8(ref PooledUtf8XmlWriter w, string relId, bool isSlideJump)
    {
        w.WriteRaw("<a:hlinkClick r:id=\""u8);
        w.WriteXmlAttrSanitized(relId);
        if (isSlideJump)
        {
            w.WriteRaw("\" action=\"ppaction://hlinksldjump\"/>"u8);
        }
        else
        {
            w.WriteRaw("\"/>"u8);
        }
    }

    private static void WriteCleanTextElementUtf8(ref PooledUtf8XmlWriter w, string cleanText)
    {
        if (cleanText.Length == 0)
        {
            w.WriteRaw("<a:t></a:t>"u8);
            return;
        }

        bool preserve = char.IsWhiteSpace(cleanText[0]) || char.IsWhiteSpace(cleanText[^1]);
        w.WriteRaw(preserve ? "<a:t xml:space=\"preserve\">"u8 : "<a:t>"u8);
        w.WriteXmlTextSanitizedSpan(cleanText.AsSpan());
        w.WriteRaw("</a:t>"u8);
    }

    private static void WriteTransitionUtf8(ref PooledUtf8XmlWriter w, SlideTransitionModel? transition)
    {
        if (transition is null || (transition.Kind == SlideTransitionKind.None && !transition.AdvanceAfterMs.HasValue))
        {
            return;
        }

        ReadOnlySpan<byte> spd = transition.Speed switch
        {
            SlideTransitionSpeed.Slow => "slow"u8,
            SlideTransitionSpeed.Fast => "fast"u8,
            _ => "med"u8
        };

        w.WriteRaw("<p:transition spd=\""u8);
        w.WriteRaw(spd);
        if (transition.AdvanceAfterMs.HasValue)
        {
            w.WriteRaw("\" advTm=\""u8);
            w.WriteInt(transition.AdvanceAfterMs.Value);
        }

        ReadOnlySpan<byte> effect = transition.Kind switch
        {
            SlideTransitionKind.Fade => "<p:fade/>"u8,
            SlideTransitionKind.Push => "<p:push dir=\"l\"/>"u8,
            SlideTransitionKind.Wipe => "<p:wipe dir=\"r\"/>"u8,
            SlideTransitionKind.Split => "<p:split/>"u8,
            SlideTransitionKind.Cut => "<p:cut/>"u8,
            SlideTransitionKind.Dissolve => "<p:dissolve/>"u8,
            SlideTransitionKind.Cover => "<p:cover/>"u8,
            _ => ReadOnlySpan<byte>.Empty
        };

        if (effect.IsEmpty)
        {
            w.WriteRaw("\"/>"u8);
        }
        else
        {
            w.WriteRaw("\">"u8);
            w.WriteRaw(effect);
            w.WriteRaw("</p:transition>"u8);
        }
    }

    private static void ResolveTableColumnWidthsEmuInto(
        long totalW,
        int colCount,
        IReadOnlyList<double>? percents,
        Span<long> widths)
    {
        if (percents is { Count: > 0 })
        {
            double sum = 0.0;
            Span<double> stackWeights = colCount <= 16 ? stackalloc double[16] : default;
            double[]? heapWeights = colCount > 16 ? new double[colCount] : null;
            Span<double> weights = heapWeights is not null ? heapWeights.AsSpan() : stackWeights[..colCount];
            for (int c = 0; c < colCount; c++)
            {
                double weight = c < percents.Count && percents[c] > 0.0 ? percents[c] : (100.0 / colCount);
                weights[c] = weight;
                sum += weight;
            }

            if (sum > 0.0)
            {
                long used = 0;
                for (int c = 0; c < colCount - 1; c++)
                {
                    widths[c] = Math.Max(91440L, (long)Math.Round(totalW * (weights[c] / sum)));
                    used += widths[c];
                }

                widths[colCount - 1] = Math.Max(91440L, totalW - used);
                return;
            }
        }

        long equalW = totalW / colCount;
        for (int c = 0; c < colCount; c++)
        {
            widths[c] = c == colCount - 1 ? totalW - (equalW * (colCount - 1)) : equalW;
        }
    }

    private static ReadOnlySpan<byte> ToDrawAlignmentUtf8(TextAlignment alignment) => alignment switch
    {
        TextAlignment.Center => "ctr"u8,
        TextAlignment.Right => "r"u8,
        TextAlignment.Justify => "just"u8,
        _ => "l"u8
    };
}
