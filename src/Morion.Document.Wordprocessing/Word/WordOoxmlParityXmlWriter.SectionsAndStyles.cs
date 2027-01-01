using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Word;

internal static partial class WordOoxmlParityXmlWriter
{
    private const string RelHeader = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/header";
    private const string RelFooter = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer";
    private const string HeaderContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml";
    private const string FooterContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml";

    public static List<WordResolvedSectionRefs> EmitAllSectionHeadersAndFooters(
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        OpcPackageWriter pkg,
        ref int imageIndex)
    {
        var sections = new List<(WordPageSetup Setup, WordSectionHeadersFooters Hf)>();
        List<WordBlock> blocks = doc.Blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is WordSectionBreakBlock sb)
            {
                sections.Add((sb.PreviousSectionSetup, sb.PreviousSectionHeadersFooters ?? new WordSectionHeadersFooters()));
            }
        }

        sections.Add((doc.PageSetup, doc.CurrentSectionHeadersFooters));

        bool hasDocVisuals = doc.WatermarkOptions is not null || doc.BackgroundOptions?.ImageBytes is not null;
        int headerNum = 0;
        int footerNum = 0;
        string? lastDefaultHeaderRid = null;
        var resolved = new List<WordResolvedSectionRefs>(sections.Count);

        for (int s = 0; s < sections.Count; s++)
        {
            (WordPageSetup ps, WordSectionHeadersFooters hf) = sections[s];
            if (hf.HasEvenPageVariant)
            {
                ctx.HasEvenAndOddHeaders = true;
            }

            if (hf.HasFirstPageVariant)
            {
                ps.DifferentFirstPage = true;
            }

            string? defHdrRid = null;
            string? firstHdrRid = null;
            string? evenHdrRid = null;

            bool emitHeaders = !hf.LinkHeaderToPrevious || hf.HasAnyHeader || (s == 0 && hasDocVisuals);
            if (emitHeaders)
            {
                if (hf.DefaultHeader is not null || (s == 0 && hasDocVisuals) || (!hf.LinkHeaderToPrevious && hasDocVisuals && !hf.HasAnyHeader))
                {
                    headerNum++;
                    string partPath = string.Create(CultureInfo.InvariantCulture, $"word/header{headerNum}.xml");
                    pkg.AddXmlPart(partPath, WordVisualsXmlWriter.BuildHeaderXml(doc, ctx, hf.DefaultHeader, partPath, ps, ref imageIndex), HeaderContentType);
                    defHdrRid = pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelHeader, string.Create(CultureInfo.InvariantCulture, $"header{headerNum}.xml"));
                    lastDefaultHeaderRid = defHdrRid;
                }

                if (hf.FirstHeader is not null)
                {
                    headerNum++;
                    string partPath = string.Create(CultureInfo.InvariantCulture, $"word/header{headerNum}.xml");
                    pkg.AddXmlPart(partPath, WordVisualsXmlWriter.BuildHeaderXml(doc, ctx, hf.FirstHeader, partPath, ps, ref imageIndex), HeaderContentType);
                    firstHdrRid = pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelHeader, string.Create(CultureInfo.InvariantCulture, $"header{headerNum}.xml"));
                }

                if (hf.EvenHeader is not null)
                {
                    headerNum++;
                    string partPath = string.Create(CultureInfo.InvariantCulture, $"word/header{headerNum}.xml");
                    pkg.AddXmlPart(partPath, WordVisualsXmlWriter.BuildHeaderXml(doc, ctx, hf.EvenHeader, partPath, ps, ref imageIndex), HeaderContentType);
                    evenHdrRid = pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelHeader, string.Create(CultureInfo.InvariantCulture, $"header{headerNum}.xml"));
                }
            }
            else if (hasDocVisuals && lastDefaultHeaderRid is not null)
            {
                // Preserve document-level watermark / background-image header reference on linked subsequent sections.
                defHdrRid = lastDefaultHeaderRid;
            }

            string? defFtrRid = null;
            string? firstFtrRid = null;
            string? evenFtrRid = null;

            bool emitFooters = !hf.LinkFooterToPrevious || hf.HasAnyFooter;
            if (emitFooters)
            {
                if (hf.DefaultFooter is not null)
                {
                    footerNum++;
                    string partPath = string.Create(CultureInfo.InvariantCulture, $"word/footer{footerNum}.xml");
                    pkg.AddXmlPart(partPath, WordXmlWriter.BuildHeaderFooterXml("ftr", hf.DefaultFooter, doc, ctx, partPath), FooterContentType);
                    defFtrRid = pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelFooter, string.Create(CultureInfo.InvariantCulture, $"footer{footerNum}.xml"));
                }

                if (hf.FirstFooter is not null)
                {
                    footerNum++;
                    string partPath = string.Create(CultureInfo.InvariantCulture, $"word/footer{footerNum}.xml");
                    pkg.AddXmlPart(partPath, WordXmlWriter.BuildHeaderFooterXml("ftr", hf.FirstFooter, doc, ctx, partPath), FooterContentType);
                    firstFtrRid = pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelFooter, string.Create(CultureInfo.InvariantCulture, $"footer{footerNum}.xml"));
                }

                if (hf.EvenFooter is not null)
                {
                    footerNum++;
                    string partPath = string.Create(CultureInfo.InvariantCulture, $"word/footer{footerNum}.xml");
                    pkg.AddXmlPart(partPath, WordXmlWriter.BuildHeaderFooterXml("ftr", hf.EvenFooter, doc, ctx, partPath), FooterContentType);
                    evenFtrRid = pkg.AddTrustedRelationship("word/_rels/document.xml.rels", RelFooter, string.Create(CultureInfo.InvariantCulture, $"footer{footerNum}.xml"));
                }
            }

            string? printerRid = WordCompanionPartsXmlWriter.EmitSectionPrinterSettings(ps, ctx);
            resolved.Add(new WordResolvedSectionRefs(defHdrRid, firstHdrRid, evenHdrRid, defFtrRid, firstFtrRid, evenFtrRid, printerRid));
        }

        return resolved;
    }

    public static void WriteSectionExtraElementsUtf8(ref PooledUtf8XmlWriter w, WordPageSetup ps)
    {
        if (ps.PaperSourceOptions is { } src && (src.FirstPageTray.HasValue || src.OtherPagesTray.HasValue))
        {
            w.WriteRaw("<w:paperSrc"u8);
            if (src.FirstPageTray.HasValue)
            {
                w.WriteRaw(" w:first=\""u8);
                w.WriteInt(src.FirstPageTray.Value);
                w.WriteByte((byte)'"');
            }

            if (src.OtherPagesTray.HasValue)
            {
                w.WriteRaw(" w:other=\""u8);
                w.WriteInt(src.OtherPagesTray.Value);
                w.WriteByte((byte)'"');
            }

            w.WriteRaw("/>"u8);
        }

        if (ps.PageBordersOptions is { } pb &&
            (pb.Top is not null || pb.Left is not null || pb.Bottom is not null || pb.Right is not null))
        {
            string zOrder = pb.ZOrder == WordPageBorderZOrder.Back ? "back" : "front";
            string display = pb.Display switch
            {
                WordPageBorderDisplay.FirstPage => "firstPage",
                WordPageBorderDisplay.NotFirstPage => "notFirstPage",
                _ => "allPages"
            };
            string offsetFrom = pb.OffsetFrom == WordPageBorderOffsetFrom.Text ? "text" : "page";
            w.WriteRaw("<w:pgBorders w:zOrder=\""u8);
            w.WriteTrustedUtf8String(zOrder);
            w.WriteRaw("\" w:display=\""u8);
            w.WriteTrustedUtf8String(display);
            w.WriteRaw("\" w:offsetFrom=\""u8);
            w.WriteTrustedUtf8String(offsetFrom);
            w.WriteRaw("\">"u8);
            WriteBorderEdgeUtf8(ref w, "top"u8, pb.Top);
            WriteBorderEdgeUtf8(ref w, "left"u8, pb.Left);
            WriteBorderEdgeUtf8(ref w, "bottom"u8, pb.Bottom);
            WriteBorderEdgeUtf8(ref w, "right"u8, pb.Right);
            w.WriteRaw("</w:pgBorders>"u8);
        }

        if (ps.LineNumberingOptions is { } ln)
        {
            w.WriteRaw("<w:lnNumType w:countBy=\""u8);
            w.WriteInt(ln.CountBy);
            w.WriteRaw("\" w:start=\""u8);
            w.WriteInt(ln.Start);
            if (ln.DistanceTwips.HasValue)
            {
                w.WriteRaw("\" w:distance=\""u8);
                w.WriteInt(ln.DistanceTwips.Value);
            }

            w.WriteRaw("\" w:restart=\""u8);
            w.WriteTrustedUtf8String(WordCompanionPartsXmlWriter.FormatLineNumberRestart(ln.Restart));
            w.WriteRaw("\"/>"u8);
        }

        if (ps.PageNumberingOptions is { } pn)
        {
            w.WriteRaw("<w:pgNumType w:fmt=\""u8);
            w.WriteTrustedUtf8String(FormatPageNumberFormat(pn.Format));
            w.WriteByte((byte)'"');
            if (pn.Start.HasValue)
            {
                w.WriteRaw(" w:start=\""u8);
                w.WriteInt(pn.Start.Value);
                w.WriteByte((byte)'"');
            }

            w.WriteRaw("/>"u8);
        }

        if (ps.ColumnsOptions is { } cols && (cols.Count > 1 || cols.Separator || !cols.EqualWidth))
        {
            double safeSpaceInches = double.IsFinite(cols.SpaceInches) ? Math.Clamp(cols.SpaceInches, 0.0, 1_000_000.0) : 0.5;
            int spaceTwips = OoxmlUnits.InchesToTwips(safeSpaceInches);
            w.WriteRaw("<w:cols w:num=\""u8);
            w.WriteInt(Math.Max(1, cols.Count));
            w.WriteRaw("\" w:space=\""u8);
            w.WriteInt(spaceTwips);
            w.WriteByte((byte)'"');
            if (!cols.EqualWidth)
            {
                w.WriteRaw(" w:equalWidth=\"0\""u8);
            }

            if (cols.Separator)
            {
                w.WriteRaw(" w:sep=\"1\""u8);
            }

            if (!cols.EqualWidth && cols.ColumnWidthsInches is { Length: > 0 } widths)
            {
                w.WriteByte((byte)'>');
                for (int i = 0; i < widths.Length; i++)
                {
                    double safeWidthInches = double.IsFinite(widths[i]) ? Math.Clamp(widths[i], 0.0, 1_000_000.0) : 1.0;
                    w.WriteRaw("<w:col w:w=\""u8);
                    w.WriteInt(Math.Max(240, OoxmlUnits.InchesToTwips(safeWidthInches)));
                    if (i < widths.Length - 1)
                    {
                        w.WriteRaw("\" w:space=\""u8);
                        w.WriteInt(spaceTwips);
                    }

                    w.WriteRaw("\"/>"u8);
                }

                w.WriteRaw("</w:cols>"u8);
            }
            else
            {
                w.WriteRaw("/>"u8);
            }
        }

        WordCompanionPartsXmlWriter.WriteToggleElementUtf8(ref w, "formProt"u8, ps.FormProtectionEnabled);

        if (ps.VerticalAlignment.HasValue)
        {
            w.WriteRaw("<w:vAlign w:val=\""u8);
            w.WriteTrustedUtf8String(FormatSectionVerticalAlignment(ps.VerticalAlignment.Value));
            w.WriteRaw("\"/>"u8);
        }

        if (ps.DifferentFirstPage)
        {
            w.WriteRaw("<w:titlePg/>"u8);
        }
    }

    public static void WriteBorderEdgeUtf8(ref PooledUtf8XmlWriter w, ReadOnlySpan<byte> edgeName, WordBorderEdge? edge)
    {
        if (edge is null)
        {
            return;
        }

        w.WriteRaw("<w:"u8);
        w.WriteRaw(edgeName);
        w.WriteRaw(" w:val=\""u8);
        w.WriteTrustedUtf8String(FormatBorderStyle(edge.Style));
        w.WriteRaw("\" w:sz=\""u8);
        int sz = edge.Style == WordBorderStyle.None || !double.IsFinite(edge.WidthPt) || edge.WidthPt <= 0.0
            ? 0
            : OoxmlUnits.PointsToEighthPoints(Math.Min(edge.WidthPt, 100_000_000.0));
        w.WriteInt(sz);
        w.WriteRaw("\" w:space=\""u8);
        w.WriteInt(Math.Clamp(edge.SpacePt, 0, 31));
        w.WriteRaw("\" w:color=\""u8);
        w.WriteXmlAttrSanitized(edge.Style == WordBorderStyle.None ? "auto" : edge.ColorHex);
        w.WriteRaw("\"/>"u8);
    }

    public static XElement BuildCustomStyleElement(WordCustomStyleDefinition def)
    {
        string typeVal = def.Type switch
        {
            WordCustomStyleType.Character => "character",
            WordCustomStyleType.Table => "table",
            _ => "paragraph"
        };

        var style = new XElement(W + "style",
            new XAttribute(W + "type", typeVal),
            new XAttribute(W + "styleId", OoxmlXmlSecurity.StripInvalidXmlChars(def.StyleId)),
            new XAttribute(W + "customStyle", "1"),
            new XElement(W + "name", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(def.Name))));

        if (!string.IsNullOrWhiteSpace(def.BasedOn))
        {
            style.Add(new XElement(W + "basedOn", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(def.BasedOn))));
        }

        if (!string.IsNullOrWhiteSpace(def.NextStyleId))
        {
            style.Add(new XElement(W + "next", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(def.NextStyleId))));
        }

        if (def.QuickFormat)
        {
            style.Add(new XElement(W + "qFormat"));
        }

        if (def.ParagraphFormat is not null)
        {
            XElement? pPr = WordXmlWriter.BuildParagraphProperties(def.ParagraphFormat);
            if (pPr is not null) style.Add(pPr);
        }

        if (def.RunFormat is not null)
        {
            XElement? rPr = WordXmlWriter.BuildRunProperties(def.RunFormat, defaultBold: false, defaultColorHex: null, defaultFontSizePt: null);
            if (rPr is not null) style.Add(rPr);
        }

        if (def.Type == WordCustomStyleType.Table)
        {
            var tblPr = new XElement(W + "tblPr");
            if (!string.IsNullOrEmpty(def.TableBorderColorHex))
            {
                string color = DocumentColor.NormalizeHex(def.TableBorderColorHex);
                double safeBorderPt = double.IsFinite(def.TableBorderWidthPt) && def.TableBorderWidthPt > 0.0
                    ? Math.Min(def.TableBorderWidthPt, 100_000_000.0)
                    : 0.5;
                string sz = OoxmlUnits.PointsToEighthPoints(safeBorderPt).ToString(CultureInfo.InvariantCulture);
                tblPr.Add(new XElement(W + "tblBorders",
                    MakeBorderElement("top", WordBorderStyle.Single, sz, color, 0),
                    MakeBorderElement("left", WordBorderStyle.Single, sz, color, 0),
                    MakeBorderElement("bottom", WordBorderStyle.Single, sz, color, 0),
                    MakeBorderElement("right", WordBorderStyle.Single, sz, color, 0),
                    MakeBorderElement("insideH", WordBorderStyle.Single, sz, color, 0),
                    MakeBorderElement("insideV", WordBorderStyle.Single, sz, color, 0)));
            }

            if (!string.IsNullOrEmpty(def.TableShadingFillHex))
            {
                tblPr.Add(new XElement(W + "shd",
                    new XAttribute(W + "val", "clear"),
                    new XAttribute(W + "color", "auto"),
                    new XAttribute(W + "fill", DocumentColor.NormalizeHex(def.TableShadingFillHex))));
            }

            if (tblPr.HasElements) style.Add(tblPr);

            for (int i = 0; i < def.TableStyleOverrides.Count; i++)
            {
                style.Add(BuildTableStyleOverrideElement(def.TableStyleOverrides[i]));
            }
        }

        return style;
    }

    private static XElement BuildTableStyleOverrideElement(WordTableStyleOverrideDefinition ovr)
    {
        var tblStylePr = new XElement(W + "tblStylePr",
            new XAttribute(W + "type", FormatTableStyleRegion(ovr.Region)));

        if (ovr.ParagraphFormat is not null)
        {
            XElement? pPr = WordXmlWriter.BuildParagraphProperties(ovr.ParagraphFormat);
            if (pPr is not null) tblStylePr.Add(pPr);
        }

        if (ovr.RunFormat is not null)
        {
            XElement? rPr = WordXmlWriter.BuildRunProperties(ovr.RunFormat, defaultBold: false, defaultColorHex: null, defaultFontSizePt: null);
            if (rPr is not null) tblStylePr.Add(rPr);
        }

        if (ovr.CellBorder is not null || !string.IsNullOrEmpty(ovr.CellShadingFillHex))
        {
            var tcPr = new XElement(W + "tcPr");
            if (ovr.CellBorder is { } b)
            {
                double safeCellBorderPt = double.IsFinite(b.WidthPt) && b.WidthPt > 0.0
                    ? Math.Min(b.WidthPt, 100_000_000.0)
                    : 0.0;
                string sz = OoxmlUnits.PointsToEighthPoints(safeCellBorderPt).ToString(CultureInfo.InvariantCulture);
                tcPr.Add(new XElement(W + "tcBorders",
                    MakeBorderElement("top", b.Style, sz, b.ColorHex, b.SpacePt),
                    MakeBorderElement("left", b.Style, sz, b.ColorHex, b.SpacePt),
                    MakeBorderElement("bottom", b.Style, sz, b.ColorHex, b.SpacePt),
                    MakeBorderElement("right", b.Style, sz, b.ColorHex, b.SpacePt)));
            }

            if (!string.IsNullOrEmpty(ovr.CellShadingFillHex))
            {
                tcPr.Add(new XElement(W + "shd",
                    new XAttribute(W + "val", "clear"),
                    new XAttribute(W + "color", "auto"),
                    new XAttribute(W + "fill", DocumentColor.NormalizeHex(ovr.CellShadingFillHex))));
            }

            tblStylePr.Add(tcPr);
        }

        return tblStylePr;
    }

    public static XElement MakeBorderElement(string edgeName, WordBorderStyle style, string szEighthPt, string colorHex, int spacePt) =>
        new(W + edgeName,
            new XAttribute(W + "val", FormatBorderStyle(style)),
            new XAttribute(W + "sz", style == WordBorderStyle.None ? "0" : szEighthPt),
            new XAttribute(W + "space", Math.Clamp(spacePt, 0, 31).ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "color", style == WordBorderStyle.None ? "auto" : colorHex));

    public static string FormatBorderStyle(WordBorderStyle style) => style switch
    {
        WordBorderStyle.None => "none",
        WordBorderStyle.Double => "double",
        WordBorderStyle.Thick => "thick",
        WordBorderStyle.Dotted => "dotted",
        WordBorderStyle.Dashed => "dashed",
        WordBorderStyle.DotDash => "dotDash",
        WordBorderStyle.DotDotDash => "dotDotDash",
        WordBorderStyle.Wave => "wave",
        WordBorderStyle.Triple => "triple",
        _ => "single"
    };

    public static string FormatUnderlineStyle(WordUnderlineStyle style) => style switch
    {
        WordUnderlineStyle.None => "none",
        WordUnderlineStyle.Double => "double",
        WordUnderlineStyle.Thick => "thick",
        WordUnderlineStyle.Dotted => "dotted",
        WordUnderlineStyle.Dash => "dash",
        WordUnderlineStyle.DotDash => "dotDash",
        WordUnderlineStyle.DotDotDash => "dotDotDash",
        WordUnderlineStyle.Wave => "wave",
        WordUnderlineStyle.Words => "words",
        _ => "single"
    };

    public static string FormatTabAlignment(WordTabAlignment alignment) => alignment switch
    {
        WordTabAlignment.Center => "center",
        WordTabAlignment.Right => "right",
        WordTabAlignment.Decimal => "decimal",
        WordTabAlignment.Bar => "bar",
        WordTabAlignment.Clear => "clear",
        _ => "left"
    };

    public static string FormatTabLeader(WordTabStopLeader leader) => leader switch
    {
        WordTabStopLeader.Dot => "dot",
        WordTabStopLeader.Hyphen => "hyphen",
        WordTabStopLeader.Underscore => "underscore",
        WordTabStopLeader.Heavy => "heavy",
        WordTabStopLeader.MiddleDot => "middleDot",
        _ => "none"
    };

    public static string FormatPageNumberFormat(WordPageNumberingFormat format) => format switch
    {
        WordPageNumberingFormat.UpperRoman => "upperRoman",
        WordPageNumberingFormat.LowerRoman => "lowerRoman",
        WordPageNumberingFormat.UpperLetter => "upperLetter",
        WordPageNumberingFormat.LowerLetter => "lowerLetter",
        _ => "decimal"
    };

    public static string FormatSectionVerticalAlignment(WordSectionVerticalAlignment align) => align switch
    {
        WordSectionVerticalAlignment.Center => "center",
        WordSectionVerticalAlignment.Both => "both",
        WordSectionVerticalAlignment.Bottom => "bottom",
        _ => "top"
    };

    public static string FormatRangePermissionGroup(WordRangePermissionGroup group) => group switch
    {
        WordRangePermissionGroup.Administrators => "administrators",
        WordRangePermissionGroup.Contributors => "contributors",
        WordRangePermissionGroup.Editors => "editors",
        WordRangePermissionGroup.Owners => "owners",
        WordRangePermissionGroup.Current => "current",
        WordRangePermissionGroup.None => "none",
        _ => "everyone"
    };

    public static string FormatTableStyleRegion(WordTableStyleRegion region) => region switch
    {
        WordTableStyleRegion.WholeTable => "wholeTable",
        WordTableStyleRegion.FirstRow => "firstRow",
        WordTableStyleRegion.LastRow => "lastRow",
        WordTableStyleRegion.FirstCol => "firstCol",
        WordTableStyleRegion.LastCol => "lastCol",
        WordTableStyleRegion.Band1Vert => "band1Vert",
        WordTableStyleRegion.Band2Vert => "band2Vert",
        WordTableStyleRegion.Band1Horz => "band1Horz",
        WordTableStyleRegion.Band2Horz => "band2Horz",
        WordTableStyleRegion.NeCell => "neCell",
        WordTableStyleRegion.NwCell => "nwCell",
        WordTableStyleRegion.SeCell => "seCell",
        WordTableStyleRegion.SwCell => "swCell",
        _ => "firstRow"
    };
}
