using System;

namespace Morion.Document.Word;

internal static partial class WordUtf8DocumentWriter
{
    private static void WriteParagraphEastAsianAndHyphenPropsUtf8(ref PooledUtf8XmlWriter w, WordParagraphBuilder p)
    {
        if (p.SuppressAutoHyphensValue)
        {
            w.WriteRaw("<w:suppressAutoHyphens/>"u8);
        }

        WordCompanionPartsXmlWriter.WriteToggleElementUtf8(ref w, "kinsoku"u8, p.KinsokuValue);
        WordCompanionPartsXmlWriter.WriteToggleElementUtf8(ref w, "overflowPunct"u8, p.OverflowPunctValue);
        WordCompanionPartsXmlWriter.WriteToggleElementUtf8(ref w, "topLinePunct"u8, p.TopLinePunctValue);
        WordCompanionPartsXmlWriter.WriteToggleElementUtf8(ref w, "autoSpaceDE"u8, p.AutoSpaceDEValue);
        WordCompanionPartsXmlWriter.WriteToggleElementUtf8(ref w, "autoSpaceDN"u8, p.AutoSpaceDNValue);
    }

    private static void WriteParagraphAfterIndentPropsUtf8(ref PooledUtf8XmlWriter w, WordParagraphBuilder p)
    {
        if (p.ContextualSpacingValue)
        {
            w.WriteRaw("<w:contextualSpacing/>"u8);
        }

        if (p.MirrorIndentsValue)
        {
            w.WriteRaw("<w:mirrorIndents/>"u8);
        }
    }

    private static void WriteParagraphVerticalAlignmentUtf8(ref PooledUtf8XmlWriter w, WordParagraphBuilder p)
    {
        if (p.VerticalTextAlignmentValue.HasValue)
        {
            w.WriteRaw("<w:textAlignment w:val=\""u8);
            w.WriteTrustedUtf8String(WordCompanionPartsXmlWriter.FormatVerticalTextAlignment(p.VerticalTextAlignmentValue.Value));
            w.WriteRaw("\"/>"u8);
        }
    }

    private static void WriteRunCoreEffectsUtf8(ref PooledUtf8XmlWriter w, WordRunBuilder run)
    {
        if (run.IsOutline) w.WriteRaw("<w:outline/>"u8);
        if (run.IsTextShadow) w.WriteRaw("<w:shadow/>"u8);
        if (run.IsEmboss) w.WriteRaw("<w:emboss/>"u8);
        if (run.IsImprint) w.WriteRaw("<w:imprint/>"u8);
        if (run.IsNoProof) w.WriteRaw("<w:noProof/>"u8);
    }

    private static void WriteRunScaleKernPositionUtf8(ref PooledUtf8XmlWriter w, WordRunBuilder run)
    {
        if (run.CharacterScalePercentValue.HasValue)
        {
            w.WriteRaw("<w:w w:val=\""u8);
            w.WriteInt(run.CharacterScalePercentValue.Value);
            w.WriteRaw("\"/>"u8);
        }

        if (run.KerningPtValue.HasValue)
        {
            w.WriteRaw("<w:kern w:val=\""u8);
            w.WriteInt(OoxmlUnits.PointsToHalfPoints(run.KerningPtValue.Value));
            w.WriteRaw("\"/>"u8);
        }

        if (run.PositionPtValue.HasValue)
        {
            int halfPts = (int)Math.Round(run.PositionPtValue.Value * 2.0);
            w.WriteRaw("<w:position w:val=\""u8);
            w.WriteInt(halfPts);
            w.WriteRaw("\"/>"u8);
        }
    }

    private static void WriteSectionPrinterSettingsRefUtf8(ref PooledUtf8XmlWriter w, WordResolvedSectionRefs? sectionRefs)
    {
        if (!string.IsNullOrEmpty(sectionRefs?.PrinterSettingsRid))
        {
            w.WriteRaw("<w:printerSettings r:id=\""u8);
            w.WriteXmlAttrSanitized(sectionRefs.PrinterSettingsRid);
            w.WriteRaw("\"/>"u8);
        }
    }
}
