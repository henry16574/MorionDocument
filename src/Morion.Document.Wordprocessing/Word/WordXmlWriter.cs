using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Styling;

namespace Morion.Document.Word;

internal static class WordXmlWriter
{
    private static readonly XNamespace W = WordStylesWriter.W;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";

    private const string RelOfficeDoc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string RelCoreProps = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    private const string RelExtProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";
    private const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    private const string RelNumbering = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering";

    public static byte[] BuildPackage(WordDocumentBuilder doc) =>
        BuildPackage(doc, "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");

    public static byte[] BuildPackage(WordDocumentBuilder doc, string mainContentType)
    {
        var pkg = new OpcPackageWriter(doc.Metadata.ModifiedUtcValue);
        int estimatedXmlCap = Math.Max(16384, doc.Blocks.Count * 768);
        var arena = new PooledUtf8XmlWriter(estimatedXmlCap);
        try
        {
            if (doc.Metadata.IsDefault)
            {
                pkg.AddTrustedUtf8XmlPart("docProps/core.xml", DocumentMetadata.DefaultCorePropertiesUtf8,
                    "/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
            }
            else
            {
                arena.BeginPart();
                doc.Metadata.WriteCorePropertiesUtf8(ref arena);
                pkg.AddTrustedUtf8XmlPart("docProps/core.xml", arena.EndPart(),
                    "/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
            }

            if (doc.Metadata.HasExtendedAppProperties)
            {
                pkg.AddXmlPart(
                    OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath,
                    OoxmlCustomPropertiesCodec.WriteExtendedPropertiesXml(doc.Metadata),
                    OoxmlCustomPropertiesCodec.ExtendedPropertiesContentType);
            }
            else
            {
                pkg.AddTrustedUtf8XmlPart("docProps/app.xml", DocumentMetadata.DefaultAppPropertiesUtf8,
                    "/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
            }

            pkg.AddTrustedRelationship("_rels/.rels", RelOfficeDoc, "word/document.xml");
            pkg.AddTrustedRelationship("_rels/.rels", RelCoreProps, "docProps/core.xml");
            pkg.AddTrustedRelationship("_rels/.rels", RelExtProps, "docProps/app.xml");

            if (doc.Metadata.CustomProperties.Count > 0)
            {
                pkg.AddXmlPart(
                    OoxmlCustomPropertiesCodec.CustomPropertiesPartPath,
                    OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml(doc.Metadata.CustomProperties),
                    OoxmlCustomPropertiesCodec.CustomPropertiesContentType);
                pkg.AddTrustedRelationship("_rels/.rels", OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType, OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
            }

            byte[]? cachedStyles = WordStylesWriter.TryGetCachedStylesUtf8(doc);
            if (cachedStyles is not null)
            {
                pkg.AddTrustedUtf8XmlPart("word/styles.xml", cachedStyles,
                    "/word/styles.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml");
            }
            else
            {
                pkg.AddXmlPart("word/styles.xml", WordStylesWriter.BuildStylesXml(doc),
                    "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml");
            }

            pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelStyles, "styles.xml");

            if (doc.Theme is not null)
            {
                pkg.AddTrustedUtf8XmlPart("word/theme/theme1.xml", OoxmlThemeXmlCodec.GetDrawingMlThemeUtf8(doc.Theme),
                    "/word/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml");
                pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelTheme, "theme/theme1.xml");
            }

            bool hasNumbering = false;
            bool hasSectionBreaks = false;
            List<WordBlock> blocks = doc.Blocks;
            for (int i = 0; i < blocks.Count; i++)
            {
                WordBlock block = blocks[i];
                if (!hasNumbering)
                {
                    if (block is WordParagraphBlock pb && pb.Paragraph.NumberingId.HasValue)
                    {
                        hasNumbering = true;
                    }
                    else if (block is WordTableBlock tb && TableHasNumbering(tb.Table))
                    {
                        hasNumbering = true;
                    }
                    else if (block is WordContentControlBlock cb && ContentControlHasNumbering(cb.Control))
                    {
                        hasNumbering = true;
                    }
                }

                if (block is WordSectionBreakBlock)
                {
                    hasSectionBreaks = true;
                }
            }

            if (hasNumbering)
            {
                byte[]? cachedNumbering = WordStylesWriter.TryGetCachedNumberingUtf8(doc);
                if (cachedNumbering is not null)
                {
                    pkg.AddTrustedUtf8XmlPart("word/numbering.xml", cachedNumbering,
                        "/word/numbering.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml");
                }
                else
                {
                    pkg.AddXmlPart("word/numbering.xml", WordStylesWriter.BuildNumberingXml(doc, pkg),
                        "application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml");
                }

                pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelNumbering, "numbering.xml");
            }

            var ctx = new WordBuildContext(pkg, doc);
            int imageIndex = 0;

            List<WordResolvedSectionRefs> allSectionRefs = WordOoxmlParityXmlWriter.EmitAllSectionHeadersAndFooters(
                doc, ctx, pkg, ref imageIndex);
            Queue<WordResolvedSectionRefs>? sectionRefsQueue = null;
            WordResolvedSectionRefs finalSectionRefs = allSectionRefs[^1];
            if (allSectionRefs.Count > 1)
            {
                sectionRefsQueue = new Queue<WordResolvedSectionRefs>(allSectionRefs.Count - 1);
                for (int i = 0; i < allSectionRefs.Count - 1; i++)
                {
                    sectionRefsQueue.Enqueue(allSectionRefs[i]);
                }
            }

            WordPageSetup? finalPageSetup = null;
            Queue<WordPageSetup>? sectionSetups = null;
            if (hasSectionBreaks)
            {
                finalPageSetup = WordAdvancedHelper.ClonePageSetup(doc.PageSetup);
                sectionSetups = new Queue<WordPageSetup>();
                for (int i = 0; i < blocks.Count; i++)
                {
                    if (blocks[i] is WordSectionBreakBlock sb)
                    {
                        sectionSetups.Enqueue(sb.PreviousSectionSetup);
                    }
                }
            }

            try
            {
                if (sectionSetups is { Count: > 0 })
                {
                    WordAdvancedHelper.CopyPageSetup(sectionSetups.Dequeue(), doc.PageSetup);
                }

                arena.BeginPart();
                WordUtf8DocumentWriter.WriteDocumentXml(
                    ref arena,
                    doc,
                    ctx,
                    sectionSetups,
                    finalPageSetup,
                    sectionRefsQueue,
                    finalSectionRefs,
                    ref imageIndex);
                pkg.AddTrustedUtf8XmlPart("word/document.xml", arena.EndPart(), "/word/document.xml", mainContentType);
            }
            finally
            {
                if (finalPageSetup is not null)
                {
                    WordAdvancedHelper.CopyPageSetup(finalPageSetup, doc.PageSetup);
                }
            }

            WordAdvancedXmlWriter.EmitOptionalParts(ctx);
            return pkg.ToBytes();
        }
        finally
        {
            arena.Dispose();
        }
    }

    internal static XElement BuildParagraphElement(
        WordParagraphBuilder p,
        WordDocumentBuilder doc,
        bool defaultBold = false,
        string? defaultColorHex = null,
        double? defaultFontSizePt = null,
        WordBuildContext? ctx = null)
    {
        var pElem = new XElement(W + "p");
        XElement? pPr = BuildParagraphProperties(p);
        if (pPr is not null && pPr.HasElements)
        {
            pElem.Add(pPr);
        }

        List<int>? openBookmarkIds = null;
        if (p.HasBookmarks)
        {
            openBookmarkIds = new List<int>(p.BookmarkNames.Count);
            int fallbackBmId = 10000;
            foreach (string bmName in p.BookmarkNames)
            {
                int bmId = ctx is not null ? ctx.NextBookmarkId++ : fallbackBmId++;
                string uniqueName = ctx is not null
                    ? ctx.AllocateUniqueBookmarkName(bmName)
                    : WordAdvancedHelper.SanitizeBookmarkName(bmName);
                openBookmarkIds.Add(bmId);
                pElem.Add(new XElement(W + "bookmarkStart",
                    new XAttribute(W + "id", bmId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(W + "name", uniqueName)));
            }
        }

        foreach (WordRunBuilder run in p.Runs)
        {
            if (run.Kind == WordRunKind.FieldPage || run.Kind == WordRunKind.FieldNumPages)
            {
                string instr = run.Kind == WordRunKind.FieldPage ? " PAGE " : " NUMPAGES ";
                AppendFieldRuns(pElem, instr, run, "1", defaultBold, defaultColorHex, defaultFontSizePt);
                continue;
            }

            if (run.Kind == WordRunKind.LineBreak)
            {
                pElem.Add(new XElement(W + "r", new XElement(W + "br")));
                continue;
            }

            if (run.Kind != WordRunKind.Text)
            {
                string? savedLinkColor = null;
                if (doc.Theme is not null &&
                    (run.Kind == WordRunKind.ExternalHyperlink || run.Kind == WordRunKind.InternalLink) &&
                    string.Equals(run.ColorHex, DocumentFluentPalette.BrandPrimary, StringComparison.Ordinal))
                {
                    savedLinkColor = run.ColorHex;
                    run.Color(doc.Theme.Colors.Hyperlink);
                }

                try
                {
                    WordAdvancedXmlWriter.AppendAdvancedRun(pElem, run, ctx, defaultBold, defaultColorHex, defaultFontSizePt);
                }
                finally
                {
                    if (savedLinkColor is not null)
                    {
                        run.Color(savedLinkColor);
                    }
                }
                continue;
            }

            pElem.Add(BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt));
        }

        if (openBookmarkIds is not null)
        {
            for (int i = openBookmarkIds.Count - 1; i >= 0; i--)
            {
                pElem.Add(new XElement(W + "bookmarkEnd",
                    new XAttribute(W + "id", openBookmarkIds[i].ToString(CultureInfo.InvariantCulture))));
            }
        }

        return pElem;
    }

    internal static XElement BuildTextRun(
        WordRunBuilder run,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        var rElem = new XElement(W + "r");
        XElement? rPr = BuildRunProperties(run, defaultBold, defaultColorHex, defaultFontSizePt);
        if (rPr is not null && rPr.HasElements)
        {
            rElem.Add(rPr);
        }

        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(run.Text);
        var t = new XElement(W + "t", clean);
        if (clean.Length > 0 && (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1])))
        {
            t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        }

        rElem.Add(t);
        return rElem;
    }

    internal static XElement? BuildParagraphProperties(WordParagraphBuilder p)
    {
        var pPr = new XElement(W + "pPr");

        if (!string.IsNullOrEmpty(p.StyleId))
            pPr.Add(new XElement(W + "pStyle", new XAttribute(W + "val", p.StyleId)));
        if (p.KeepNextValue)
            pPr.Add(new XElement(W + "keepNext"));
        if (p.KeepLinesValue)
            pPr.Add(new XElement(W + "keepLines"));
        if (p.PageBreakBeforeValue)
            pPr.Add(new XElement(W + "pageBreakBefore"));
        if (p.WidowControlValue.HasValue)
        {
            pPr.Add(p.WidowControlValue.Value
                ? new XElement(W + "widowControl")
                : new XElement(W + "widowControl", new XAttribute(W + "val", "0")));
        }
        if (p.NumberingId.HasValue)
        {
            pPr.Add(new XElement(W + "numPr",
                new XElement(W + "ilvl", new XAttribute(W + "val", (p.NumberingLevel ?? 0).ToString(CultureInfo.InvariantCulture))),
                new XElement(W + "numId", new XAttribute(W + "val", p.NumberingId.Value.ToString(CultureInfo.InvariantCulture)))));
        }
        if (p.SuppressLineNumbersValue)
            pPr.Add(new XElement(W + "suppressLineNumbers"));

        if (p.TopBorderEdge is not null || !string.IsNullOrEmpty(p.LeftBorderColorHex) ||
            !string.IsNullOrEmpty(p.BottomBorderColorHex) || p.RightBorderEdge is not null)
        {
            var pBdr = new XElement(W + "pBdr");
            if (p.TopBorderEdge is { } top)
            {
                pBdr.Add(WordOoxmlParityXmlWriter.MakeBorderElement(
                    "top", top.Style, OoxmlUnits.PointsToEighthPoints(top.WidthPt).ToString(CultureInfo.InvariantCulture), top.ColorHex, top.SpacePt));
            }
            if (!string.IsNullOrEmpty(p.LeftBorderColorHex))
            {
                pBdr.Add(WordOoxmlParityXmlWriter.MakeBorderElement(
                    "left", p.LeftBorderStyle, OoxmlUnits.PointsToEighthPoints(p.LeftBorderWidthPt).ToString(CultureInfo.InvariantCulture), p.LeftBorderColorHex, 8));
            }
            if (!string.IsNullOrEmpty(p.BottomBorderColorHex))
            {
                pBdr.Add(WordOoxmlParityXmlWriter.MakeBorderElement(
                    "bottom", p.BottomBorderStyle, OoxmlUnits.PointsToEighthPoints(p.BottomBorderWidthPt).ToString(CultureInfo.InvariantCulture), p.BottomBorderColorHex, 4));
            }
            if (p.RightBorderEdge is { } right)
            {
                pBdr.Add(WordOoxmlParityXmlWriter.MakeBorderElement(
                    "right", right.Style, OoxmlUnits.PointsToEighthPoints(right.WidthPt).ToString(CultureInfo.InvariantCulture), right.ColorHex, right.SpacePt));
            }
            pPr.Add(pBdr);
        }

        if (!string.IsNullOrEmpty(p.ShadingFillHex))
        {
            pPr.Add(new XElement(W + "shd",
                new XAttribute(W + "val", "clear"),
                new XAttribute(W + "color", "auto"),
                new XAttribute(W + "fill", p.ShadingFillHex)));
        }

        if (p.HasTabStops)
        {
            var tabs = new XElement(W + "tabs");
            foreach (WordTabStopDefinition ts in p.TabStops)
            {
                var tabEl = new XElement(W + "tab",
                    new XAttribute(W + "val", WordOoxmlParityXmlWriter.FormatTabAlignment(ts.Alignment)),
                    new XAttribute(W + "pos", OoxmlUnits.PointsToTwips(ts.PositionPt).ToString(CultureInfo.InvariantCulture)));
                if (ts.Leader != WordTabStopLeader.None)
                {
                    tabEl.Add(new XAttribute(W + "leader", WordOoxmlParityXmlWriter.FormatTabLeader(ts.Leader)));
                }
                tabs.Add(tabEl);
            }
            pPr.Add(tabs);
        }

        if (p.SuppressAutoHyphensValue) pPr.Add(new XElement(W + "suppressAutoHyphens"));
        WordCompanionPartsXmlWriter.AddToggleElement(pPr, W + "kinsoku", p.KinsokuValue);
        WordCompanionPartsXmlWriter.AddToggleElement(pPr, W + "overflowPunct", p.OverflowPunctValue);
        WordCompanionPartsXmlWriter.AddToggleElement(pPr, W + "topLinePunct", p.TopLinePunctValue);
        WordCompanionPartsXmlWriter.AddToggleElement(pPr, W + "autoSpaceDE", p.AutoSpaceDEValue);
        WordCompanionPartsXmlWriter.AddToggleElement(pPr, W + "autoSpaceDN", p.AutoSpaceDNValue);

        if (p.IsRightToLeftValue)
        {
            pPr.Add(new XElement(W + "bidi"));
        }

        WordCompanionPartsXmlWriter.AddToggleElement(pPr, W + "snapToGrid", p.SnapToGridValue);

        if (p.SpaceBeforePt.HasValue || p.SpaceAfterPt.HasValue || p.LineSpacingMultiple.HasValue)
        {
            var sp = new XElement(W + "spacing");
            if (p.SpaceBeforePt.HasValue) sp.Add(new XAttribute(W + "before", OoxmlUnits.PointsToTwips(p.SpaceBeforePt.Value).ToString(CultureInfo.InvariantCulture)));
            if (p.SpaceAfterPt.HasValue) sp.Add(new XAttribute(W + "after", OoxmlUnits.PointsToTwips(p.SpaceAfterPt.Value).ToString(CultureInfo.InvariantCulture)));
            if (p.LineSpacingMultiple.HasValue)
            {
                sp.Add(new XAttribute(W + "line", ((int)Math.Round(p.LineSpacingMultiple.Value * 240.0)).ToString(CultureInfo.InvariantCulture)));
                sp.Add(new XAttribute(W + "lineRule", "auto"));
            }
            pPr.Add(sp);
        }

        if (p.LeftIndentPt.HasValue || p.RightIndentPt.HasValue || p.HangingIndentPt.HasValue || p.FirstLineIndentPtValue.HasValue)
        {
            var ind = new XElement(W + "ind");
            if (p.LeftIndentPt.HasValue) ind.Add(new XAttribute(W + "left", OoxmlUnits.PointsToTwips(p.LeftIndentPt.Value).ToString(CultureInfo.InvariantCulture)));
            if (p.RightIndentPt.HasValue) ind.Add(new XAttribute(W + "right", OoxmlUnits.PointsToTwips(p.RightIndentPt.Value).ToString(CultureInfo.InvariantCulture)));
            if (p.FirstLineIndentPtValue.HasValue) ind.Add(new XAttribute(W + "firstLine", OoxmlUnits.PointsToTwips(p.FirstLineIndentPtValue.Value).ToString(CultureInfo.InvariantCulture)));
            else if (p.HangingIndentPt.HasValue) ind.Add(new XAttribute(W + "hanging", OoxmlUnits.PointsToTwips(p.HangingIndentPt.Value).ToString(CultureInfo.InvariantCulture)));
            pPr.Add(ind);
        }

        if (p.ContextualSpacingValue) pPr.Add(new XElement(W + "contextualSpacing"));
        if (p.MirrorIndentsValue) pPr.Add(new XElement(W + "mirrorIndents"));

        if (p.Alignment.HasValue)
        {
            string jc = p.Alignment.Value switch
            {
                TextAlignment.Center => "center",
                TextAlignment.Right => "right",
                TextAlignment.Justify => "both",
                _ => "left"
            };
            pPr.Add(new XElement(W + "jc", new XAttribute(W + "val", jc)));
        }

        if (p.VerticalTextAlignmentValue.HasValue)
        {
            pPr.Add(new XElement(W + "textAlignment",
                new XAttribute(W + "val", WordCompanionPartsXmlWriter.FormatVerticalTextAlignment(p.VerticalTextAlignmentValue.Value))));
        }

        if (p.OutlineLevel.HasValue)
        {
            pPr.Add(new XElement(W + "outlineLvl", new XAttribute(W + "val", p.OutlineLevel.Value.ToString(CultureInfo.InvariantCulture))));
        }

        return pPr.HasElements ? pPr : null;
    }

    internal static XElement? BuildRunProperties(
        WordRunBuilder run,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        var rPr = new XElement(W + "rPr");
        if (!string.IsNullOrEmpty(run.CharacterStyleId))
        {
            rPr.Add(new XElement(W + "rStyle", new XAttribute(W + "val", run.CharacterStyleId)));
        }
        if (!string.IsNullOrEmpty(run.AsciiFont) || !string.IsNullOrEmpty(run.EastAsiaFont))
        {
            string ascii = run.AsciiFont ?? run.EastAsiaFont!;
            string ea = run.EastAsiaFont ?? ascii;
            rPr.Add(new XElement(W + "rFonts",
                new XAttribute(W + "ascii", ascii),
                new XAttribute(W + "hAnsi", ascii),
                new XAttribute(W + "eastAsia", ea),
                new XAttribute(W + "cs", ascii)));
        }

        if (run.IsBold || defaultBold) { rPr.Add(new XElement(W + "b")); rPr.Add(new XElement(W + "bCs")); }
        if (run.IsItalic) { rPr.Add(new XElement(W + "i")); rPr.Add(new XElement(W + "iCs")); }
        if (run.IsAllCaps) rPr.Add(new XElement(W + "caps"));
        if (run.IsSmallCaps) rPr.Add(new XElement(W + "smallCaps"));
        if (run.IsStrikethrough) rPr.Add(new XElement(W + "strike"));
        if (run.IsDoubleStrikethrough) rPr.Add(new XElement(W + "dstrike"));
        if (run.IsOutline) rPr.Add(new XElement(W + "outline"));
        if (run.IsTextShadow) rPr.Add(new XElement(W + "shadow"));
        if (run.IsEmboss) rPr.Add(new XElement(W + "emboss"));
        if (run.IsImprint) rPr.Add(new XElement(W + "imprint"));
        if (run.IsNoProof) rPr.Add(new XElement(W + "noProof"));
        if (run.IsVanish) rPr.Add(new XElement(W + "vanish"));

        string? color = run.ColorHex ?? defaultColorHex;
        if (!string.IsNullOrEmpty(color)) rPr.Add(new XElement(W + "color", new XAttribute(W + "val", color)));

        if (run.CharacterScalePercentValue.HasValue)
            rPr.Add(new XElement(W + "w", new XAttribute(W + "val", run.CharacterScalePercentValue.Value.ToString(CultureInfo.InvariantCulture))));
        if (run.KerningPtValue.HasValue)
            rPr.Add(new XElement(W + "kern", new XAttribute(W + "val", OoxmlUnits.PointsToHalfPoints(run.KerningPtValue.Value).ToString(CultureInfo.InvariantCulture))));
        if (run.PositionPtValue.HasValue)
            rPr.Add(new XElement(W + "position", new XAttribute(W + "val", ((int)Math.Round(run.PositionPtValue.Value * 2.0)).ToString(CultureInfo.InvariantCulture))));

        double? szPt = run.FontSizePt ?? defaultFontSizePt;
        if (szPt.HasValue)
        {
            string sz = OoxmlUnits.PointsToHalfPoints(szPt.Value).ToString(CultureInfo.InvariantCulture);
            rPr.Add(new XElement(W + "sz", new XAttribute(W + "val", sz)));
            rPr.Add(new XElement(W + "szCs", new XAttribute(W + "val", sz)));
        }

        if (run.HighlightValue != WordHighlightColor.None)
        {
            string hl = char.ToLowerInvariant(run.HighlightValue.ToString()[0]) + run.HighlightValue.ToString()[1..];
            rPr.Add(new XElement(W + "highlight", new XAttribute(W + "val", hl)));
        }

        if (run.UnderlineStyleValue.HasValue && run.UnderlineStyleValue.Value != WordUnderlineStyle.None)
        {
            rPr.Add(new XElement(W + "u", new XAttribute(W + "val", WordOoxmlParityXmlWriter.FormatUnderlineStyle(run.UnderlineStyleValue.Value))));
        }
        else if (run.IsUnderline)
        {
            rPr.Add(new XElement(W + "u", new XAttribute(W + "val", "single")));
        }

        if (!string.IsNullOrEmpty(run.ShadingFillHex))
        {
            rPr.Add(new XElement(W + "shd",
                new XAttribute(W + "val", "clear"),
                new XAttribute(W + "color", "auto"),
                new XAttribute(W + "fill", run.ShadingFillHex)));
        }

        if (run.IsSuperscript) rPr.Add(new XElement(W + "vertAlign", new XAttribute(W + "val", "superscript")));
        else if (run.IsSubscript) rPr.Add(new XElement(W + "vertAlign", new XAttribute(W + "val", "subscript")));
        if (run.IsRightToLeft) rPr.Add(new XElement(W + "rtl"));
        if (run.EmphasisMarkValue.HasValue)
            rPr.Add(new XElement(W + "em", new XAttribute(W + "val", WordCompanionPartsXmlWriter.FormatEmphasisMark(run.EmphasisMarkValue.Value))));
        if (!string.IsNullOrEmpty(run.LanguageLatin) || !string.IsNullOrEmpty(run.LanguageEastAsia) || !string.IsNullOrEmpty(run.LanguageBidi))
        {
            var langEl = new XElement(W + "lang");
            if (!string.IsNullOrEmpty(run.LanguageLatin)) langEl.Add(new XAttribute(W + "val", run.LanguageLatin));
            if (!string.IsNullOrEmpty(run.LanguageEastAsia)) langEl.Add(new XAttribute(W + "eastAsia", run.LanguageEastAsia));
            if (!string.IsNullOrEmpty(run.LanguageBidi)) langEl.Add(new XAttribute(W + "bidi", run.LanguageBidi));
            rPr.Add(langEl);
        }

        if (run.IsSpecVanish) rPr.Add(new XElement(W + "specVanish"));

        WordExtendedParityXmlWriter.AppendRunTextEffects(rPr, run.TextEffectsValue);

        return rPr.HasElements ? rPr : null;
    }

    internal static void AppendFieldRuns(
        XElement pElem,
        string instruction,
        WordRunBuilder styleRun,
        string cachedText,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        XElement MakeRun(XElement content)
        {
            var r = new XElement(W + "r");
            XElement? rPr = BuildRunProperties(styleRun, defaultBold, defaultColorHex, defaultFontSizePt);
            if (rPr is not null) r.Add(rPr);
            r.Add(content);
            return r;
        }

        pElem.Add(MakeRun(new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"))));
        pElem.Add(MakeRun(new XElement(W + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), instruction)));
        pElem.Add(MakeRun(new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate"))));
        string cleanCached = OoxmlXmlSecurity.StripInvalidXmlChars(cachedText);
        var t = new XElement(W + "t", cleanCached);
        if (cleanCached.Length > 0 && (char.IsWhiteSpace(cleanCached[0]) || char.IsWhiteSpace(cleanCached[^1])))
        {
            t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        }
        pElem.Add(MakeRun(t));
        pElem.Add(MakeRun(new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end"))));
    }

    internal static XDocument BuildHeaderFooterXml(
        string rootName,
        WordParagraphBuilder paragraph,
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        string targetPartPath)
    {
        string prevPart = ctx.CurrentPartPath;
        ctx.CurrentPartPath = targetPartPath;
        XElement pElem;
        try
        {
            pElem = BuildParagraphElement(paragraph, doc, ctx: ctx);
        }
        finally
        {
            ctx.CurrentPartPath = prevPart;
        }

        var root = new XElement(W + rootName,
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            pElem);
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XElement BuildImageParagraph(
        OoxmlImageInfo info,
        WordImageBuilder options,
        string imgRid,
        uint docPrId,
        WordDocumentBuilder doc,
        DocumentImageEffectOptions? eff,
        bool rasterProcessed,
        string? svgRid = null)
    {
        long maxContentCx = doc.PageSetup.ContentWidthEmu;
        double aspect = (double)info.HeightPx / Math.Max(1, info.WidthPx);
        long cx;
        long cy;

        if (options.WidthInchesValue.HasValue && options.HeightInchesValue.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(options.WidthInchesValue.Value);
            cy = OoxmlUnits.InchesToEmu(options.HeightInchesValue.Value);
        }
        else if (options.WidthInchesValue.HasValue)
        {
            cx = OoxmlUnits.InchesToEmu(options.WidthInchesValue.Value);
            cy = (long)Math.Round(cx * aspect);
        }
        else if (options.HeightInchesValue.HasValue)
        {
            cy = OoxmlUnits.InchesToEmu(options.HeightInchesValue.Value);
            cx = (long)Math.Round(cy / aspect);
        }
        else
        {
            long naturalCx = OoxmlUnits.PixelsToEmu(info.WidthPx);
            long capCx = options.MaxWidthInchesValue.HasValue
                ? Math.Min(maxContentCx, OoxmlUnits.InchesToEmu(options.MaxWidthInchesValue.Value))
                : maxContentCx;
            cx = Math.Min(naturalCx, capCx);
            cy = (long)Math.Round(cx * aspect);
        }

        string cxStr = Math.Max(91440L, cx).ToString(CultureInfo.InvariantCulture);
        string cyStr = Math.Max(91440L, cy).ToString(CultureInfo.InvariantCulture);
        string idStr = docPrId.ToString(CultureInfo.InvariantCulture);
        string alt = OoxmlXmlSecurity.StripInvalidXmlChars(options.AltTextValue ?? $"Image {idStr}");
        string jc = options.Alignment switch
        {
            TextAlignment.Left => "left",
            TextAlignment.Right => "right",
            _ => "center"
        };

        var blip = new XElement(A + "blip", new XAttribute(R + "embed", imgRid));
        var spPr = new XElement(Pic + "spPr",
            new XElement(A + "xfrm",
                new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(A + "ext", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr))),
            new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));
        DrawingMlImageEffectWriter.ApplyToBlipAndShapePr(blip, spPr, eff, rasterProcessed);
        DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRid);

        var drawing = new XElement(W + "drawing",
            new XElement(Wp + "inline",
                new XAttribute("distT", "0"),
                new XAttribute("distB", "0"),
                new XAttribute("distL", "0"),
                new XAttribute("distR", "0"),
                new XElement(Wp + "extent", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
                new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
                new XElement(Wp + "docPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}"), new XAttribute("descr", alt)),
                new XElement(Wp + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName), new XAttribute("noChangeAspect", "1"))),
                new XElement(A + "graphic",
                    new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                    new XElement(A + "graphicData",
                        new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
                        new XElement(Pic + "pic",
                            new XAttribute(XNamespace.Xmlns + "pic", Pic.NamespaceName),
                            new XElement(Pic + "nvPicPr",
                                new XElement(Pic + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}")),
                                new XElement(Pic + "cNvPicPr")),
                            new XElement(Pic + "blipFill",
                                blip,
                                new XElement(A + "stretch", new XElement(A + "fillRect"))),
                            spPr)))));

        return new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", "80"), new XAttribute(W + "after", "80")),
                new XElement(W + "jc", new XAttribute(W + "val", jc))),
            new XElement(W + "r", drawing));
    }

    internal static XElement BuildSectionProperties(
        WordPageSetup ps,
        string? headerRid,
        string? footerRid,
        WordSectionBreakType? breakType = null)
    {
        var sectPr = new XElement(W + "sectPr");
        if (!string.IsNullOrEmpty(headerRid))
        {
            sectPr.Add(new XElement(W + "headerReference", new XAttribute(W + "type", "default"), new XAttribute(R + "id", headerRid)));
        }

        if (!string.IsNullOrEmpty(footerRid))
        {
            sectPr.Add(new XElement(W + "footerReference", new XAttribute(W + "type", "default"), new XAttribute(R + "id", footerRid)));
        }

        if (breakType.HasValue)
        {
            string typeVal = breakType.Value switch
            {
                WordSectionBreakType.Continuous => "continuous",
                WordSectionBreakType.EvenPage => "evenPage",
                WordSectionBreakType.OddPage => "oddPage",
                _ => "nextPage"
            };
            sectPr.Add(new XElement(W + "type", new XAttribute(W + "val", typeVal)));
        }

        var pgSz = new XElement(W + "pgSz",
            new XAttribute(W + "w", ps.EffectiveWidthTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "h", ps.EffectiveHeightTwips.ToString(CultureInfo.InvariantCulture)));
        if (ps.Orientation == PageOrientation.Landscape)
        {
            pgSz.Add(new XAttribute(W + "orient", "landscape"));
        }
        sectPr.Add(pgSz);

        sectPr.Add(new XElement(W + "pgMar",
            new XAttribute(W + "top", ps.MarginTopTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "right", ps.MarginRightTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "bottom", ps.MarginBottomTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "left", ps.MarginLeftTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "header", ps.HeaderMarginTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "footer", ps.FooterMarginTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "gutter", ps.GutterMarginTwips.ToString(CultureInfo.InvariantCulture))));

        string? textDirVal = WordWritingDirectionHelper.ToOoxmlTextDirectionVal(ps.WritingDirection);
        if (!string.IsNullOrEmpty(textDirVal) && ps.WritingDirection != WordWritingDirection.HorizontalRightToLeft)
        {
            sectPr.Add(new XElement(W + "textDirection", new XAttribute(W + "val", textDirVal)));
        }
        else if (ps.WritingDirection == WordWritingDirection.HorizontalRightToLeft)
        {
            sectPr.Add(new XElement(W + "bidi"));
            sectPr.Add(new XElement(W + "rtlGutter"));
        }

        sectPr.Add(new XElement(W + "docGrid", new XAttribute(W + "linePitch", "360")));
        return sectPr;
    }

    private static bool TableHasNumbering(WordTableBuilder table)
    {
        List<WordTableRowBuilder> rows = table.Rows;
        for (int r = 0; r < rows.Count; r++)
        {
            WordTableRowBuilder row = rows[r];
            if (row.HasPlainCellsOnly)
            {
                continue;
            }

            List<WordTableCellBuilder> cells = row.Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                WordTableCellBuilder cell = cells[c];
                List<WordParagraphBuilder> paras = cell.Paragraphs;
                for (int p = 0; p < paras.Count; p++)
                {
                    if (paras[p].NumberingId.HasValue)
                    {
                        return true;
                    }
                }

                if (cell.OrderedBlocks is { Count: > 0 } blocks)
                {
                    for (int b = 0; b < blocks.Count; b++)
                    {
                        if (blocks[b] is WordTableBuilder nested && TableHasNumbering(nested))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static bool ContentControlHasNumbering(WordContentControlModel control)
    {
        for (int i = 0; i < control.RichParagraphs.Count; i++)
        {
            if (control.RichParagraphs[i].NumberingId.HasValue) return true;
        }

        for (int i = 0; i < control.RepeatingItemParagraphs.Count; i++)
        {
            if (control.RepeatingItemParagraphs[i].NumberingId.HasValue) return true;
        }

        return false;
    }
}
