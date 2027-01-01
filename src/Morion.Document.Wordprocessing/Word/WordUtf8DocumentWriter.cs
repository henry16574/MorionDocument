using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Morion.Document.Equations;
using Morion.Document.Media;

namespace Morion.Document.Word;

/// <summary>
/// Direct zero-DOM UTF-8 serializer for <c>word/document.xml</c> paragraphs, runs, tables, and section properties,
/// eliminating intermediate <see cref="XElement"/>/<see cref="XAttribute"/> trees and <c>XNamespace.GetName</c> contention.
/// </summary>
internal static partial class WordUtf8DocumentWriter
{
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    private static readonly XNamespace W = WordStylesWriter.W;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XName XmlnsW = XNamespace.Xmlns + "w";
    private static readonly XName XmlnsR = XNamespace.Xmlns + "r";
    private static readonly XName XmlnsWp = XNamespace.Xmlns + "wp";
    private static readonly XName W_p = W + "p";

    public static void WriteDocumentXml(
        ref PooledUtf8XmlWriter w,
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        Queue<WordPageSetup>? sectionSetups,
        WordPageSetup? finalPageSetup,
        Queue<WordResolvedSectionRefs>? sectionRefsQueue,
        WordResolvedSectionRefs finalSectionRefs,
        ref int imageIndex)
    {
        if (WordExtendedParityXmlWriter.DocumentNeedsExtendedNamespaces(doc) ||
            WordCompanionPartsXmlWriter.DocumentNeedsCompanionRootNamespaces(doc))
        {
            w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" xmlns:w15=\"http://schemas.microsoft.com/office/word/2012/wordml\" xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" xmlns:wpg=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\" xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:mst=\"urn:schemas-microsoft-com:office:smarttags\" xmlns:cx=\"http://schemas.microsoft.com/office/drawing/2014/chartex\" mc:Ignorable=\"w14 w15 wps wpg mst cx\">"u8);
        }
        else
        {
            w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\">"u8);
        }

        if (!string.IsNullOrEmpty(doc.BackgroundOptions?.ColorHex))
        {
            w.WriteRaw("<w:background w:color=\""u8);
            w.WriteXmlAttrSanitized(doc.BackgroundOptions.ColorHex);
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("<w:body>"u8);

        List<WordBlock> blocks = doc.Blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case WordParagraphBlock pb:
                    WriteParagraphUtf8(ref w, pb.Paragraph, doc, defaultBold: false, defaultColorHex: null, defaultFontSizePt: null, ctx);
                    break;

                case WordTableBlock tb:
                    WriteTableUtf8(ref w, tb.Table, doc, ctx);
                    break;

                case WordPageBreakBlock:
                    w.WriteRaw("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>"u8);
                    break;

                case WordImageBlock ib:
                    WriteImageBlockFallback(ref w, ib, doc, ctx, ref imageIndex);
                    break;

                case WordTocBlock toc:
                {
                    var tempBody = new XElement(W + "body");
                    WordAdvancedXmlWriter.AppendTocBlocks(tempBody, toc, ctx);
                    WriteFallbackElements(ref w, tempBody);
                    break;
                }

                case WordSectionBreakBlock sb:
                {
                    WordResolvedSectionRefs secRefs = (sectionRefsQueue is { Count: > 0 })
                        ? sectionRefsQueue.Dequeue()
                        : finalSectionRefs;
                    w.WriteRaw("<w:p><w:pPr>"u8);
                    WriteSectionPropertiesUtf8(ref w, sb.PreviousSectionSetup, secRefs, sb.BreakType);
                    w.WriteRaw("</w:pPr></w:p>"u8);
                    WordPageSetup nextSetup = (sectionSetups is { Count: > 0 })
                        ? sectionSetups.Dequeue()
                        : finalPageSetup!;
                    WordAdvancedHelper.CopyPageSetup(nextSetup, doc.PageSetup);
                    break;
                }

                case WordContentControlBlock sdtBlock:
                {
                    XElement sdtEl = WordOoxmlParityXmlWriter.BuildContentControlElement(sdtBlock.Control, doc, ctx, ref imageIndex);
                    sdtEl.SetAttributeValue(XmlnsW, W.NamespaceName);
                    sdtEl.SetAttributeValue(XmlnsR, R.NamespaceName);
                    sdtEl.SetAttributeValue(XmlnsWp, Wp.NamespaceName);
                    w.WriteXElementFragment(sdtEl);
                    break;
                }

                case WordEditableRangeStartBlock permStart:
                {
                    XElement permEl = WordOoxmlParityXmlWriter.BuildPermStartElement(permStart.Id, permStart.EditorGroup, permStart.Editor);
                    permEl.SetAttributeValue(XmlnsW, W.NamespaceName);
                    w.WriteXElementFragment(permEl);
                    break;
                }

                case WordEditableRangeEndBlock permEnd:
                {
                    XElement permEl = WordOoxmlParityXmlWriter.BuildPermEndElement(permEnd.Id);
                    permEl.SetAttributeValue(XmlnsW, W.NamespaceName);
                    w.WriteXElementFragment(permEl);
                    break;
                }

                case WordDrawingShapeBlock shapeBlock:
                {
                    XElement shapeEl = WordExtendedParityXmlWriter.BuildDrawingShapeParagraph(shapeBlock.Shape, doc, ctx);
                    shapeEl.SetAttributeValue(XmlnsW, W.NamespaceName);
                    shapeEl.SetAttributeValue(XmlnsR, R.NamespaceName);
                    shapeEl.SetAttributeValue(XmlnsWp, Wp.NamespaceName);
                    w.WriteXElementFragment(shapeEl);
                    break;
                }

                case WordDrawingShapeGroupBlock groupBlock:
                {
                    XElement groupEl = WordExtendedParityXmlWriter.BuildDrawingShapeGroupParagraph(groupBlock.Group, doc, ctx);
                    groupEl.SetAttributeValue(XmlnsW, W.NamespaceName);
                    groupEl.SetAttributeValue(XmlnsR, R.NamespaceName);
                    groupEl.SetAttributeValue(XmlnsWp, Wp.NamespaceName);
                    w.WriteXElementFragment(groupEl);
                    break;
                }

                case WordAltChunkBlock altChunk:
                {
                    XElement chunkEl = WordExtendedParityXmlWriter.BuildAltChunkElement(altChunk, ctx);
                    chunkEl.SetAttributeValue(XmlnsW, W.NamespaceName);
                    chunkEl.SetAttributeValue(XmlnsR, R.NamespaceName);
                    w.WriteXElementFragment(chunkEl);
                    break;
                }

                case WordChartBlock cb:
                {
                    var tempBody = new XElement(W + "body");
                    WordAdvancedXmlWriter.AppendChartBlock(tempBody, cb, ctx);
                    WriteFallbackElements(ref w, tempBody);
                    break;
                }

                case WordSmartArtBlock sab:
                {
                    var tempBody = new XElement(W + "body");
                    WordCompanionPartsXmlWriter.AppendSmartArtBlock(tempBody, sab, ctx);
                    WriteFallbackElements(ref w, tempBody);
                    break;
                }

                case WordExtendedChartBlock ecb:
                {
                    var tempBody = new XElement(W + "body");
                    WordCompanionPartsXmlWriter.AppendExtendedChartBlock(tempBody, ecb, ctx);
                    WriteFallbackElements(ref w, tempBody);
                    break;
                }

                case WordEquationBlock eq:
                {
                    XElement oMath = OmmlXmlCodec.ParseLatexToOmmlDirect(eq.Latex, eq.Options.DisplayMode, eq.Options);
                    oMath.SetAttributeValue(XmlnsW, W.NamespaceName);
                    ReadOnlySpan<byte> jc = eq.Options.Alignment switch
                    {
                        TextAlignment.Left => "left"u8,
                        TextAlignment.Right => "right"u8,
                        TextAlignment.Justify => "both"u8,
                        _ => "center"u8
                    };
                    w.WriteRaw("<w:p><w:pPr><w:spacing w:before=\"80\" w:after=\"80\"/><w:jc w:val=\""u8);
                    w.WriteRaw(jc);
                    w.WriteRaw("\"/></w:pPr>"u8);
                    w.WriteXElementFragment(oMath);
                    w.WriteRaw("</w:p>"u8);
                    break;
                }
            }
        }

        WriteSectionPropertiesUtf8(ref w, doc.PageSetup, finalSectionRefs, breakType: null);
        w.WriteRaw("</w:body></w:document>"u8);
    }

    internal static void WriteParagraphUtf8(
        ref PooledUtf8XmlWriter w,
        WordParagraphBuilder p,
        WordDocumentBuilder doc,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt,
        WordBuildContext? ctx)
    {
        w.WriteRaw("<w:p>"u8);
        WriteParagraphPropertiesUtf8(ref w, p);

        int bmCount = p.HasBookmarks ? p.BookmarkNames.Count : 0;
        Span<int> stackBmIds = bmCount <= 8 ? stackalloc int[8] : default;
        int[]? heapBmIds = bmCount > 8 ? new int[bmCount] : null;
        if (bmCount > 0)
        {
            Span<int> bmIds = heapBmIds is not null ? heapBmIds.AsSpan() : stackBmIds[..bmCount];
            int fallbackBmId = 10000;
            List<string> bmNames = p.BookmarkNames;
            for (int i = 0; i < bmCount; i++)
            {
                int bmId = ctx is not null ? ctx.NextBookmarkId++ : fallbackBmId++;
                string uniqueName = ctx is not null
                    ? ctx.AllocateUniqueBookmarkName(bmNames[i])
                    : WordAdvancedHelper.SanitizeBookmarkName(bmNames[i]);
                bmIds[i] = bmId;
                w.WriteRaw("<w:bookmarkStart w:id=\""u8);
                w.WriteInt(bmId);
                w.WriteRaw("\" w:name=\""u8);
                w.WriteXmlAttrSanitized(uniqueName);
                w.WriteRaw("\"/>"u8);
            }
        }

        if (p.HasSinglePlainText)
        {
            WritePlainTextRunUtf8(ref w, p.SinglePlainText!, defaultBold, defaultColorHex, defaultFontSizePt);
        }
        else if (p.HasSingleRun)
        {
            WordRunBuilder run = p.SingleRun!;
            if (run.Kind == WordRunKind.Text)
            {
                WriteTextRunUtf8(ref w, run, defaultBold, defaultColorHex, defaultFontSizePt);
            }
            else if (run.Kind == WordRunKind.LineBreak)
            {
                w.WriteRaw("<w:r><w:br/></w:r>"u8);
            }
            else if (run.Kind == WordRunKind.Tab)
            {
                w.WriteRaw("<w:r><w:tab/></w:r>"u8);
            }
            else
            {
                WriteAdvancedOrFieldRunFallback(ref w, run, doc, ctx, defaultBold, defaultColorHex, defaultFontSizePt);
            }
        }
        else if (!p.HasNoRuns)
        {
            List<WordRunBuilder> runs = p.Runs;
            for (int i = 0; i < runs.Count; i++)
            {
                WordRunBuilder run = runs[i];
                if (run.Kind == WordRunKind.Text)
                {
                    WriteTextRunUtf8(ref w, run, defaultBold, defaultColorHex, defaultFontSizePt);
                    continue;
                }

                if (run.Kind == WordRunKind.LineBreak)
                {
                    w.WriteRaw("<w:r><w:br/></w:r>"u8);
                    continue;
                }

                if (run.Kind == WordRunKind.Tab)
                {
                    w.WriteRaw("<w:r><w:tab/></w:r>"u8);
                    continue;
                }

                WriteAdvancedOrFieldRunFallback(ref w, run, doc, ctx, defaultBold, defaultColorHex, defaultFontSizePt);
            }
        }

        if (bmCount > 0)
        {
            ReadOnlySpan<int> bmIds = heapBmIds is not null ? heapBmIds.AsSpan() : stackBmIds[..bmCount];
            for (int i = bmCount - 1; i >= 0; i--)
            {
                w.WriteRaw("<w:bookmarkEnd w:id=\""u8);
                w.WriteInt(bmIds[i]);
                w.WriteRaw("\"/>"u8);
            }
        }

        w.WriteRaw("</w:p>"u8);
    }

    private static void WriteParagraphPropertiesUtf8(ref PooledUtf8XmlWriter w, WordParagraphBuilder p)
    {
        int mark = w.CurrentPartLength;
        w.WriteRaw("<w:pPr>"u8);
        int innerStart = w.CurrentPartLength;

        if (!string.IsNullOrEmpty(p.StyleId))
        {
            w.WriteRaw("<w:pStyle w:val=\""u8);
            w.WriteXmlAttrSanitized(p.StyleId);
            w.WriteRaw("\"/>"u8);
        }

        if (p.KeepNextValue)
        {
            w.WriteRaw("<w:keepNext/>"u8);
        }

        if (p.KeepLinesValue)
        {
            w.WriteRaw("<w:keepLines/>"u8);
        }

        if (p.PageBreakBeforeValue)
        {
            w.WriteRaw("<w:pageBreakBefore/>"u8);
        }

        if (p.WidowControlValue.HasValue)
        {
            w.WriteRaw(p.WidowControlValue.Value ? "<w:widowControl/>"u8 : "<w:widowControl w:val=\"0\"/>"u8);
        }

        if (p.NumberingId.HasValue)
        {
            w.WriteRaw("<w:numPr><w:ilvl w:val=\""u8);
            w.WriteInt(p.NumberingLevel ?? 0);
            w.WriteRaw("\"/><w:numId w:val=\""u8);
            w.WriteInt(p.NumberingId.Value);
            w.WriteRaw("\"/></w:numPr>"u8);
        }

        if (p.SuppressLineNumbersValue)
        {
            w.WriteRaw("<w:suppressLineNumbers/>"u8);
        }

        if (p.TopBorderEdge is not null || !string.IsNullOrEmpty(p.LeftBorderColorHex) ||
            !string.IsNullOrEmpty(p.BottomBorderColorHex) || p.RightBorderEdge is not null)
        {
            w.WriteRaw("<w:pBdr>"u8);
            WordOoxmlParityXmlWriter.WriteBorderEdgeUtf8(ref w, "top"u8, p.TopBorderEdge);
            if (!string.IsNullOrEmpty(p.LeftBorderColorHex))
            {
                WordOoxmlParityXmlWriter.WriteBorderEdgeUtf8(ref w, "left"u8,
                    new WordBorderEdge(p.LeftBorderStyle, p.LeftBorderColorHex, p.LeftBorderWidthPt, SpacePt: 8));
            }

            if (!string.IsNullOrEmpty(p.BottomBorderColorHex))
            {
                WordOoxmlParityXmlWriter.WriteBorderEdgeUtf8(ref w, "bottom"u8,
                    new WordBorderEdge(p.BottomBorderStyle, p.BottomBorderColorHex, p.BottomBorderWidthPt, SpacePt: 4));
            }

            WordOoxmlParityXmlWriter.WriteBorderEdgeUtf8(ref w, "right"u8, p.RightBorderEdge);
            w.WriteRaw("</w:pBdr>"u8);
        }

        if (!string.IsNullOrEmpty(p.ShadingFillHex))
        {
            w.WriteRaw("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\""u8);
            w.WriteXmlAttrSanitized(p.ShadingFillHex);
            w.WriteRaw("\"/>"u8);
        }

        if (p.HasTabStops)
        {
            w.WriteRaw("<w:tabs>"u8);
            List<WordTabStopDefinition> tabStops = p.TabStops;
            for (int i = 0; i < tabStops.Count; i++)
            {
                WordTabStopDefinition ts = tabStops[i];
                w.WriteRaw("<w:tab w:val=\""u8);
                w.WriteTrustedUtf8String(WordOoxmlParityXmlWriter.FormatTabAlignment(ts.Alignment));
                if (ts.Leader != WordTabStopLeader.None)
                {
                    w.WriteRaw("\" w:leader=\""u8);
                    w.WriteTrustedUtf8String(WordOoxmlParityXmlWriter.FormatTabLeader(ts.Leader));
                }

                w.WriteRaw("\" w:pos=\""u8);
                w.WriteInt(OoxmlUnits.PointsToTwips(ts.PositionPt));
                w.WriteRaw("\"/>"u8);
            }

            w.WriteRaw("</w:tabs>"u8);
        }

        WriteParagraphEastAsianAndHyphenPropsUtf8(ref w, p);

        if (p.IsRightToLeftValue)
        {
            w.WriteRaw("<w:bidi/>"u8);
        }

        WordCompanionPartsXmlWriter.WriteToggleElementUtf8(ref w, "snapToGrid"u8, p.SnapToGridValue);

        if (p.SpaceBeforePt.HasValue || p.SpaceAfterPt.HasValue || p.LineSpacingMultiple.HasValue)
        {
            w.WriteRaw("<w:spacing"u8);
            if (p.SpaceBeforePt.HasValue)
            {
                w.WriteRaw(" w:before=\""u8);
                w.WriteInt(OoxmlUnits.PointsToTwips(p.SpaceBeforePt.Value));
                w.WriteByte((byte)'"');
            }

            if (p.SpaceAfterPt.HasValue)
            {
                w.WriteRaw(" w:after=\""u8);
                w.WriteInt(OoxmlUnits.PointsToTwips(p.SpaceAfterPt.Value));
                w.WriteByte((byte)'"');
            }

            if (p.LineSpacingMultiple.HasValue)
            {
                w.WriteRaw(" w:line=\""u8);
                w.WriteInt((int)Math.Round(p.LineSpacingMultiple.Value * 240.0));
                w.WriteRaw("\" w:lineRule=\"auto\""u8);
            }

            w.WriteRaw("/>"u8);
        }

        if (p.LeftIndentPt.HasValue || p.RightIndentPt.HasValue || p.HangingIndentPt.HasValue || p.FirstLineIndentPtValue.HasValue)
        {
            w.WriteRaw("<w:ind"u8);
            if (p.LeftIndentPt.HasValue)
            {
                w.WriteRaw(" w:left=\""u8);
                w.WriteInt(OoxmlUnits.PointsToTwips(p.LeftIndentPt.Value));
                w.WriteByte((byte)'"');
            }

            if (p.RightIndentPt.HasValue)
            {
                w.WriteRaw(" w:right=\""u8);
                w.WriteInt(OoxmlUnits.PointsToTwips(p.RightIndentPt.Value));
                w.WriteByte((byte)'"');
            }

            if (p.FirstLineIndentPtValue.HasValue)
            {
                w.WriteRaw(" w:firstLine=\""u8);
                w.WriteInt(OoxmlUnits.PointsToTwips(p.FirstLineIndentPtValue.Value));
                w.WriteByte((byte)'"');
            }
            else if (p.HangingIndentPt.HasValue)
            {
                w.WriteRaw(" w:hanging=\""u8);
                w.WriteInt(OoxmlUnits.PointsToTwips(p.HangingIndentPt.Value));
                w.WriteByte((byte)'"');
            }

            w.WriteRaw("/>"u8);
        }

        WriteParagraphAfterIndentPropsUtf8(ref w, p);

        if (p.Alignment.HasValue)
        {
            ReadOnlySpan<byte> jc = p.Alignment.Value switch
            {
                TextAlignment.Center => "center"u8,
                TextAlignment.Right => "right"u8,
                TextAlignment.Justify => "both"u8,
                _ => "left"u8
            };
            w.WriteRaw("<w:jc w:val=\""u8);
            w.WriteRaw(jc);
            w.WriteRaw("\"/>"u8);
        }

        WriteParagraphVerticalAlignmentUtf8(ref w, p);

        if (p.OutlineLevel.HasValue)
        {
            w.WriteRaw("<w:outlineLvl w:val=\""u8);
            w.WriteInt(p.OutlineLevel.Value);
            w.WriteRaw("\"/>"u8);
        }

        if (w.CurrentPartLength == innerStart)
        {
            w.RewindPartTo(mark);
        }
        else
        {
            w.WriteRaw("</w:pPr>"u8);
        }
    }

    internal static void WritePlainTextRunUtf8(
        ref PooledUtf8XmlWriter w,
        string text,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        w.WriteRaw("<w:r>"u8);
        if (defaultBold || !string.IsNullOrEmpty(defaultColorHex) || defaultFontSizePt.HasValue)
        {
            w.WriteRaw("<w:rPr>"u8);
            if (defaultBold)
            {
                w.WriteRaw("<w:b/><w:bCs/>"u8);
            }

            if (!string.IsNullOrEmpty(defaultColorHex))
            {
                w.WriteRaw("<w:color w:val=\""u8);
                w.WriteXmlAttrSanitized(defaultColorHex);
                w.WriteRaw("\"/>"u8);
            }

            if (defaultFontSizePt.HasValue)
            {
                int halfPt = OoxmlUnits.PointsToHalfPoints(defaultFontSizePt.Value);
                w.WriteRaw("<w:sz w:val=\""u8);
                w.WriteInt(halfPt);
                w.WriteRaw("\"/><w:szCs w:val=\""u8);
                w.WriteInt(halfPt);
                w.WriteRaw("\"/>"u8);
            }

            w.WriteRaw("</w:rPr>"u8);
        }

        w.WriteXmlElementWithOptionalPreserve("<w:t"u8, "</w:t>"u8, text);
        w.WriteRaw("</w:r>"u8);
    }

    private static void WriteTextRunUtf8(
        ref PooledUtf8XmlWriter w,
        WordRunBuilder run,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        w.WriteRaw("<w:r>"u8);
        WriteRunPropertiesUtf8(ref w, run, defaultBold, defaultColorHex, defaultFontSizePt);
        w.WriteXmlElementWithOptionalPreserve("<w:t"u8, "</w:t>"u8, run.Text);
        w.WriteRaw("</w:r>"u8);
    }

    private static void WriteRunPropertiesUtf8(
        ref PooledUtf8XmlWriter w,
        WordRunBuilder run,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        int mark = w.CurrentPartLength;
        w.WriteRaw("<w:rPr>"u8);
        int innerStart = w.CurrentPartLength;

        if (!string.IsNullOrEmpty(run.CharacterStyleId))
        {
            w.WriteRaw("<w:rStyle w:val=\""u8);
            w.WriteXmlAttrSanitized(run.CharacterStyleId);
            w.WriteRaw("\"/>"u8);
        }

        if (!string.IsNullOrEmpty(run.AsciiFont) || !string.IsNullOrEmpty(run.EastAsiaFont))
        {
            string ascii = run.AsciiFont ?? run.EastAsiaFont!;
            string ea = run.EastAsiaFont ?? ascii;
            w.WriteRaw("<w:rFonts w:ascii=\""u8);
            w.WriteXmlAttrSanitized(ascii);
            w.WriteRaw("\" w:hAnsi=\""u8);
            w.WriteXmlAttrSanitized(ascii);
            w.WriteRaw("\" w:eastAsia=\""u8);
            w.WriteXmlAttrSanitized(ea);
            w.WriteRaw("\" w:cs=\""u8);
            w.WriteXmlAttrSanitized(ascii);
            w.WriteRaw("\"/>"u8);
        }

        if (run.IsBold || defaultBold)
        {
            w.WriteRaw("<w:b/><w:bCs/>"u8);
        }

        if (run.IsItalic)
        {
            w.WriteRaw("<w:i/><w:iCs/>"u8);
        }

        if (run.IsAllCaps)
        {
            w.WriteRaw("<w:caps/>"u8);
        }

        if (run.IsSmallCaps)
        {
            w.WriteRaw("<w:smallCaps/>"u8);
        }

        if (run.IsStrikethrough)
        {
            w.WriteRaw("<w:strike/>"u8);
        }

        if (run.IsDoubleStrikethrough)
        {
            w.WriteRaw("<w:dstrike/>"u8);
        }

        WriteRunCoreEffectsUtf8(ref w, run);

        if (run.IsVanish)
        {
            w.WriteRaw("<w:vanish/>"u8);
        }

        string? color = run.ColorHex ?? defaultColorHex;
        if (!string.IsNullOrEmpty(color))
        {
            w.WriteRaw("<w:color w:val=\""u8);
            w.WriteXmlAttrSanitized(color);
            w.WriteRaw("\"/>"u8);
        }

        WriteRunScaleKernPositionUtf8(ref w, run);

        double? szPt = run.FontSizePt ?? defaultFontSizePt;
        if (szPt.HasValue)
        {
            int halfPt = OoxmlUnits.PointsToHalfPoints(szPt.Value);
            w.WriteRaw("<w:sz w:val=\""u8);
            w.WriteInt(halfPt);
            w.WriteRaw("\"/><w:szCs w:val=\""u8);
            w.WriteInt(halfPt);
            w.WriteRaw("\"/>"u8);
        }

        if (run.HighlightValue != WordHighlightColor.None)
        {
            ReadOnlySpan<byte> hl = run.HighlightValue switch
            {
                WordHighlightColor.Yellow => "yellow"u8,
                WordHighlightColor.Green => "green"u8,
                WordHighlightColor.Cyan => "cyan"u8,
                WordHighlightColor.Magenta => "magenta"u8,
                WordHighlightColor.Blue => "blue"u8,
                WordHighlightColor.Red => "red"u8,
                WordHighlightColor.DarkBlue => "darkBlue"u8,
                WordHighlightColor.DarkCyan => "darkCyan"u8,
                WordHighlightColor.DarkGreen => "darkGreen"u8,
                WordHighlightColor.DarkMagenta => "darkMagenta"u8,
                WordHighlightColor.DarkRed => "darkRed"u8,
                WordHighlightColor.DarkYellow => "darkYellow"u8,
                WordHighlightColor.DarkGray => "darkGray"u8,
                WordHighlightColor.LightGray => "lightGray"u8,
                WordHighlightColor.Black => "black"u8,
                _ => "yellow"u8
            };
            w.WriteRaw("<w:highlight w:val=\""u8);
            w.WriteRaw(hl);
            w.WriteRaw("\"/>"u8);
        }

        if (run.UnderlineStyleValue.HasValue && run.UnderlineStyleValue.Value != WordUnderlineStyle.None)
        {
            w.WriteRaw("<w:u w:val=\""u8);
            w.WriteTrustedUtf8String(WordOoxmlParityXmlWriter.FormatUnderlineStyle(run.UnderlineStyleValue.Value));
            w.WriteRaw("\"/>"u8);
        }
        else if (run.IsUnderline)
        {
            w.WriteRaw("<w:u w:val=\"single\"/>"u8);
        }

        if (!string.IsNullOrEmpty(run.ShadingFillHex))
        {
            w.WriteRaw("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\""u8);
            w.WriteXmlAttrSanitized(run.ShadingFillHex);
            w.WriteRaw("\"/>"u8);
        }

        if (run.IsSuperscript)
        {
            w.WriteRaw("<w:vertAlign w:val=\"superscript\"/>"u8);
        }
        else if (run.IsSubscript)
        {
            w.WriteRaw("<w:vertAlign w:val=\"subscript\"/>"u8);
        }

        if (run.IsRightToLeft)
        {
            w.WriteRaw("<w:rtl/>"u8);
        }

        if (run.EmphasisMarkValue.HasValue)
        {
            w.WriteRaw("<w:em w:val=\""u8);
            w.WriteTrustedUtf8String(WordCompanionPartsXmlWriter.FormatEmphasisMark(run.EmphasisMarkValue.Value));
            w.WriteRaw("\"/>"u8);
        }

        if (!string.IsNullOrEmpty(run.LanguageLatin) || !string.IsNullOrEmpty(run.LanguageEastAsia) || !string.IsNullOrEmpty(run.LanguageBidi))
        {
            w.WriteRaw("<w:lang"u8);
            if (!string.IsNullOrEmpty(run.LanguageLatin))
            {
                w.WriteRaw(" w:val=\""u8);
                w.WriteXmlAttrSanitized(run.LanguageLatin);
                w.WriteByte((byte)'"');
            }

            if (!string.IsNullOrEmpty(run.LanguageEastAsia))
            {
                w.WriteRaw(" w:eastAsia=\""u8);
                w.WriteXmlAttrSanitized(run.LanguageEastAsia);
                w.WriteByte((byte)'"');
            }

            if (!string.IsNullOrEmpty(run.LanguageBidi))
            {
                w.WriteRaw(" w:bidi=\""u8);
                w.WriteXmlAttrSanitized(run.LanguageBidi);
                w.WriteByte((byte)'"');
            }

            w.WriteRaw("/>"u8);
        }

        if (run.IsSpecVanish)
        {
            w.WriteRaw("<w:specVanish/>"u8);
        }

        WordExtendedParityXmlWriter.WriteRunTextEffectsUtf8(ref w, run.TextEffectsValue);

        if (w.CurrentPartLength == innerStart)
        {
            w.RewindPartTo(mark);
        }
        else
        {
            w.WriteRaw("</w:rPr>"u8);
        }
    }

    internal static void WriteSectionPropertiesUtf8(
        ref PooledUtf8XmlWriter w,
        WordPageSetup ps,
        WordResolvedSectionRefs? sectionRefs,
        WordSectionBreakType? breakType)
    {
        w.WriteRaw("<w:sectPr>"u8);

        if (sectionRefs is not null)
        {
            WriteHeaderFooterRefUtf8(ref w, "headerReference"u8, "default"u8, sectionRefs.DefaultHeaderRid);
            WriteHeaderFooterRefUtf8(ref w, "headerReference"u8, "first"u8, sectionRefs.FirstHeaderRid);
            WriteHeaderFooterRefUtf8(ref w, "headerReference"u8, "even"u8, sectionRefs.EvenHeaderRid);
            WriteHeaderFooterRefUtf8(ref w, "footerReference"u8, "default"u8, sectionRefs.DefaultFooterRid);
            WriteHeaderFooterRefUtf8(ref w, "footerReference"u8, "first"u8, sectionRefs.FirstFooterRid);
            WriteHeaderFooterRefUtf8(ref w, "footerReference"u8, "even"u8, sectionRefs.EvenFooterRid);
        }

        WordExtendedParityXmlWriter.WriteSectionNotePropertiesUtf8(ref w, ps);

        if (breakType.HasValue)
        {
            ReadOnlySpan<byte> typeVal = breakType.Value switch
            {
                WordSectionBreakType.Continuous => "continuous"u8,
                WordSectionBreakType.EvenPage => "evenPage"u8,
                WordSectionBreakType.OddPage => "oddPage"u8,
                _ => "nextPage"u8
            };
            w.WriteRaw("<w:type w:val=\""u8);
            w.WriteRaw(typeVal);
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("<w:pgSz w:w=\""u8);
        w.WriteInt(ps.EffectiveWidthTwips);
        w.WriteRaw("\" w:h=\""u8);
        w.WriteInt(ps.EffectiveHeightTwips);
        if (ps.Orientation == PageOrientation.Landscape)
        {
            w.WriteRaw("\" w:orient=\"landscape\"/>"u8);
        }
        else
        {
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("<w:pgMar w:top=\""u8);
        w.WriteInt(ps.MarginTopTwips);
        w.WriteRaw("\" w:right=\""u8);
        w.WriteInt(ps.MarginRightTwips);
        w.WriteRaw("\" w:bottom=\""u8);
        w.WriteInt(ps.MarginBottomTwips);
        w.WriteRaw("\" w:left=\""u8);
        w.WriteInt(ps.MarginLeftTwips);
        w.WriteRaw("\" w:header=\""u8);
        w.WriteInt(ps.HeaderMarginTwips);
        w.WriteRaw("\" w:footer=\""u8);
        w.WriteInt(ps.FooterMarginTwips);
        w.WriteRaw("\" w:gutter=\""u8);
        w.WriteInt(ps.GutterMarginTwips);
        w.WriteRaw("\"/>"u8);

        WordOoxmlParityXmlWriter.WriteSectionExtraElementsUtf8(ref w, ps);

        string? textDirVal = WordWritingDirectionHelper.ToOoxmlTextDirectionVal(ps.WritingDirection);
        if (!string.IsNullOrEmpty(textDirVal) && ps.WritingDirection != WordWritingDirection.HorizontalRightToLeft)
        {
            w.WriteRaw("<w:textDirection w:val=\""u8);
            w.WriteXmlAttrSanitized(textDirVal);
            w.WriteRaw("\"/>"u8);
        }
        else if (ps.WritingDirection == WordWritingDirection.HorizontalRightToLeft)
        {
            w.WriteRaw("<w:bidi/><w:rtlGutter/>"u8);
        }

        w.WriteRaw("<w:docGrid w:linePitch=\"360\"/>"u8);
        WriteSectionPrinterSettingsRefUtf8(ref w, sectionRefs);
        w.WriteRaw("</w:sectPr>"u8);
    }

    private static void WriteHeaderFooterRefUtf8(
        ref PooledUtf8XmlWriter w,
        ReadOnlySpan<byte> elemName,
        ReadOnlySpan<byte> typeName,
        string? rid)
    {
        if (string.IsNullOrEmpty(rid))
        {
            return;
        }

        w.WriteRaw("<w:"u8);
        w.WriteRaw(elemName);
        w.WriteRaw(" w:type=\""u8);
        w.WriteRaw(typeName);
        w.WriteRaw("\" r:id=\""u8);
        w.WriteXmlAttrSanitized(rid);
        w.WriteRaw("\"/>"u8);
    }

    private static void WriteAdvancedOrFieldRunFallback(
        ref PooledUtf8XmlWriter w,
        WordRunBuilder run,
        WordDocumentBuilder doc,
        WordBuildContext? ctx,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        var tempP = new XElement(W_p);
        if (run.Kind is WordRunKind.FieldPage or WordRunKind.FieldNumPages)
        {
            string instr = run.Kind == WordRunKind.FieldPage ? " PAGE " : " NUMPAGES ";
            WordXmlWriter.AppendFieldRuns(tempP, instr, run, "1", defaultBold, defaultColorHex, defaultFontSizePt);
        }
        else
        {
            string? savedLinkColor = null;
            if (doc.Theme is not null &&
                run.Kind is WordRunKind.ExternalHyperlink or WordRunKind.InternalLink &&
                string.Equals(run.ColorHex, DocumentFluentPalette.BrandPrimary, StringComparison.Ordinal))
            {
                savedLinkColor = run.ColorHex;
                run.Color(doc.Theme.Colors.Hyperlink);
            }

            try
            {
                WordAdvancedXmlWriter.AppendAdvancedRun(tempP, run, ctx, defaultBold, defaultColorHex, defaultFontSizePt);
            }
            finally
            {
                if (savedLinkColor is not null)
                {
                    run.Color(savedLinkColor);
                }
            }
        }

        WriteFallbackElements(ref w, tempP);
    }

    private static void WriteImageBlockFallback(
        ref PooledUtf8XmlWriter w,
        WordImageBlock ib,
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        ref int imageIndex)
    {
        OpcPackageWriter pkg = ctx.Package;
        imageIndex++;
        byte[] imgBytes = ib.Bytes;
        OoxmlImageInfo imgInfo = ib.Info;
        string? svgRid = null;
        string imgRid;
        DocumentImageEffectOptions? eff = ib.Options.Effects is { HasAnyEffect: true } rawEff ? rawEff.ResolveEffective() : null;
        bool rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(imgBytes, eff);
        if (rasterProcessed)
        {
            imgBytes = DocumentImageEffectProcessor.Apply(imgBytes, eff);
            imgInfo = OoxmlImageHelper.Inspect(imgBytes);
        }

        if (imgInfo.Format == OoxmlImageFormat.Svg)
        {
            byte[] pngFallback = DrawingMlBlipHelper.BuildSvgFallbackPng(imgBytes, imgInfo.WidthPx, imgInfo.HeightPx);
            string pngPath = $"word/media/image{imageIndex}.png";
            pkg.AddBinaryPart(pngPath, pngFallback, "png", "image/png");
            imgRid = pkg.AddRelationship("word/document.xml", RelImage, $"media/image{imageIndex}.png");

            string svgPath = $"word/media/image{imageIndex}.svg";
            pkg.AddBinaryPart(svgPath, imgBytes, imgInfo.Extension, imgInfo.ContentType);
            svgRid = pkg.AddRelationship("word/document.xml", RelImage, $"media/image{imageIndex}.svg");
        }
        else
        {
            string mediaPath = $"word/media/image{imageIndex}.{imgInfo.Extension}";
            pkg.AddBinaryPart(mediaPath, imgBytes, imgInfo.Extension, imgInfo.ContentType);
            imgRid = pkg.AddRelationship("word/document.xml", RelImage, $"media/image{imageIndex}.{imgInfo.Extension}");
        }

        bool useFloatingOrCropped =
            ib.Options.FloatingLayoutValue is { WrapStyle: not WordImageWrapStyle.Inline } ||
            ib.Options.CropValue is { HasCrop: true };
        if (!useFloatingOrCropped && eff is null)
        {
            WriteInlineImageParagraphUtf8(ref w, imgInfo, ib.Options, imgRid, ctx.DocPrId++, doc, svgRid);
        }
        else
        {
            XElement imgPara = useFloatingOrCropped
                ? WordExtendedParityXmlWriter.BuildFloatingOrCroppedImageParagraph(imgInfo, ib.Options, imgRid, ctx.DocPrId++, doc, eff, rasterProcessed, svgRid)
                : WordXmlWriter.BuildImageParagraph(imgInfo, ib.Options, imgRid, ctx.DocPrId++, doc, eff, rasterProcessed, svgRid);
            imgPara.SetAttributeValue(XmlnsW, W.NamespaceName);
            imgPara.SetAttributeValue(XmlnsR, R.NamespaceName);
            imgPara.SetAttributeValue(XmlnsWp, Wp.NamespaceName);
            w.WriteXElementFragment(imgPara);
        }

        if (!string.IsNullOrWhiteSpace(ib.Options.CaptionText))
        {
            string capColor = doc.Theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
            var cap = new WordParagraphBuilder().Align(ib.Options.Alignment).SpacingBeforePt(2).SpacingAfterPt(8);
            var r = new WordRunBuilder(ib.Options.CaptionText!);
            r.Italic().FontSize(9.0).Color(capColor);
            cap.SetSingleRun(r);
            WriteParagraphUtf8(ref w, cap, doc, defaultBold: false, defaultColorHex: null, defaultFontSizePt: null, ctx);
        }
    }

    private static void WriteFallbackElements(ref PooledUtf8XmlWriter w, XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            child.SetAttributeValue(XmlnsW, W.NamespaceName);
            child.SetAttributeValue(XmlnsR, R.NamespaceName);
            child.SetAttributeValue(XmlnsWp, Wp.NamespaceName);
            w.WriteXElementFragment(child);
        }
    }
}
