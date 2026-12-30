using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

/// <summary>
/// Direct zero-DOM UTF-8 serializer for <c>ppt/presentation.xml</c> and <c>ppt/slides/slideN.xml</c>,
/// eliminating per-slide <see cref="XDocument"/>/<see cref="XElement"/>/<see cref="XAttribute"/> allocations
/// and <see cref="int.ToString()"/> conversions on standard slide elements.
/// </summary>
internal static partial class PresentationUtf8XmlWriter
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;
    private static readonly XName XmlnsP = XNamespace.Xmlns + "p";
    private static readonly XName XmlnsA = XNamespace.Xmlns + "a";
    private static readonly XName XmlnsR = XNamespace.Xmlns + "r";

    public static void WritePresentationXml(
        ref PooledUtf8XmlWriter w,
        PresentationBuilder pres,
        string masterRid,
        string? notesMasterRid,
        string? handoutMasterRid,
        string? presentationTagsRid,
        ReadOnlySpan<(uint SlideId, string RelId)> slideIds,
        XElement? embeddedFontLst = null,
        IReadOnlyList<string>? presCustDataRids = null)
    {
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><p:presentation xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\""u8);

        if (pres.PresentationFlags is { } flags)
        {
            if (flags.FirstSlideNumberValue.HasValue)
            {
                w.WriteRaw(" firstSlideNum=\""u8);
                w.WriteInt(flags.FirstSlideNumberValue.Value);
                w.WriteByte((byte)'"');
            }

            if (flags.ShowSpecialPlaceholdersOnTitleSlideValue.HasValue)
            {
                w.WriteRaw(flags.ShowSpecialPlaceholdersOnTitleSlideValue.Value ? " showSpecialPlsOnTitleSld=\"1\""u8 : " showSpecialPlsOnTitleSld=\"0\""u8);
            }

            if (flags.RightToLeftValue.HasValue)
            {
                w.WriteRaw(flags.RightToLeftValue.Value ? " rtl=\"1\""u8 : " rtl=\"0\""u8);
            }

            if (flags.RemovePersonalInfoOnSaveValue.HasValue)
            {
                w.WriteRaw(flags.RemovePersonalInfoOnSaveValue.Value ? " removePersonalInfoOnSave=\"1\""u8 : " removePersonalInfoOnSave=\"0\""u8);
            }

            if (flags.StrictFirstAndLastCharsValue.HasValue)
            {
                w.WriteRaw(flags.StrictFirstAndLastCharsValue.Value ? " strictFirstAndLastChars=\"1\""u8 : " strictFirstAndLastChars=\"0\""u8);
            }

            if (flags.EmbedTrueTypeFontsValue.HasValue)
            {
                w.WriteRaw(flags.EmbedTrueTypeFontsValue.Value ? " embedTrueTypeFonts=\"1\""u8 : " embedTrueTypeFonts=\"0\""u8);
            }

            if (flags.SaveSubsetFontsValue.HasValue)
            {
                w.WriteRaw(flags.SaveSubsetFontsValue.Value ? " saveSubsetFonts=\"1\""u8 : " saveSubsetFonts=\"0\""u8);
            }

            if (flags.AutoCompressPicturesValue.HasValue)
            {
                w.WriteRaw(flags.AutoCompressPicturesValue.Value ? " autoCompressPictures=\"1\""u8 : " autoCompressPictures=\"0\""u8);
            }
        }

        w.WriteRaw("><p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\""u8);
        w.WriteXmlAttrSanitized(masterRid);
        w.WriteRaw("\"/></p:sldMasterIdLst>"u8);

        if (!string.IsNullOrEmpty(notesMasterRid))
        {
            w.WriteRaw("<p:notesMasterIdLst><p:notesMasterId r:id=\""u8);
            w.WriteXmlAttrSanitized(notesMasterRid);
            w.WriteRaw("\"/></p:notesMasterIdLst>"u8);
        }

        if (!string.IsNullOrEmpty(handoutMasterRid))
        {
            w.WriteRaw("<p:handoutMasterIdLst><p:handoutMasterId r:id=\""u8);
            w.WriteXmlAttrSanitized(handoutMasterRid);
            w.WriteRaw("\"/></p:handoutMasterIdLst>"u8);
        }

        w.WriteRaw("<p:sldIdLst>"u8);
        for (int i = 0; i < slideIds.Length; i++)
        {
            w.WriteRaw("<p:sldId id=\""u8);
            w.WriteUInt(slideIds[i].SlideId);
            w.WriteRaw("\" r:id=\""u8);
            w.WriteXmlAttrSanitized(slideIds[i].RelId);
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("</p:sldIdLst><p:sldSz cx=\""u8);
        w.WriteLong(OoxmlUnits.InchesToEmu(pres.SlideWidthInches));
        w.WriteRaw("\" cy=\""u8);
        w.WriteLong(OoxmlUnits.InchesToEmu(pres.SlideHeightInches));
        w.WriteRaw("\" type=\""u8);
        w.WriteRaw(pres.SizePreset switch
        {
            SlideSizePreset.Widescreen16x9 => "screen16x9"u8,
            SlideSizePreset.Standard4x3 => "screen4x3"u8,
            _ => "custom"u8
        });
        w.WriteRaw("\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/>"u8);

        if (embeddedFontLst is not null)
        {
            embeddedFontLst.SetAttributeValue(XmlnsP, P.NamespaceName);
            embeddedFontLst.SetAttributeValue(XmlnsR, R.NamespaceName);
            w.WriteXElementFragment(embeddedFontLst);
        }

        if (pres.CustomShows is { Count: > 0 } customShows)
        {
            XElement custShowLst = PresentationEnterpriseXmlWriter.BuildCustomShowListElement(customShows, slideIds);
            custShowLst.SetAttributeValue(XmlnsP, P.NamespaceName);
            custShowLst.SetAttributeValue(XmlnsR, R.NamespaceName);
            w.WriteXElementFragment(custShowLst);
        }

        if (pres.PhotoAlbum is { } photoAlbum)
        {
            XElement paEl = PresentationCompletenessXmlWriter.BuildPhotoAlbumElement(photoAlbum);
            paEl.SetAttributeValue(XmlnsP, P.NamespaceName);
            w.WriteXElementFragment(paEl);
        }

        if ((presCustDataRids is { Count: > 0 }) || !string.IsNullOrEmpty(presentationTagsRid))
        {
            w.WriteRaw("<p:custDataLst>"u8);
            if (presCustDataRids is not null)
            {
                for (int i = 0; i < presCustDataRids.Count; i++)
                {
                    w.WriteRaw("<p:custData r:id=\""u8);
                    w.WriteXmlAttrSanitized(presCustDataRids[i]);
                    w.WriteRaw("\"/>"u8);
                }
            }

            if (!string.IsNullOrEmpty(presentationTagsRid))
            {
                w.WriteRaw("<p:tags r:id=\""u8);
                w.WriteXmlAttrSanitized(presentationTagsRid);
                w.WriteRaw("\"/>"u8);
            }

            w.WriteRaw("</p:custDataLst>"u8);
        }

        if (pres.Kinsoku is { } kinsoku)
        {
            XElement kinEl = PresentationCompletenessXmlWriter.BuildKinsokuElement(kinsoku);
            kinEl.SetAttributeValue(XmlnsP, P.NamespaceName);
            w.WriteXElementFragment(kinEl);
        }

        w.WriteRaw("<p:defaultTextStyle><a:defPPr><a:defRPr lang=\"en-US\"/></a:defPPr></p:defaultTextStyle>"u8);

        if (pres.ModifyVerifier is { } verifier)
        {
            XElement mvEl = PresentationCompletenessXmlWriter.BuildModifyVerifierElement(verifier);
            mvEl.SetAttributeValue(XmlnsP, P.NamespaceName);
            w.WriteXElementFragment(mvEl);
        }

        if (pres.Sections is { Count: > 0 } sections)
        {
            XElement extLst = PresentationEnterpriseXmlWriter.BuildSectionsExtension(sections, slideIds);
            extLst.SetAttributeValue(XmlnsP, P.NamespaceName);
            w.WriteXElementFragment(extLst);
        }

        w.WriteRaw("</p:presentation>"u8);
    }

    public static bool CanStreamSlideDirectly(PresentationSlideBuilder slide, PresentationBuilder pres)
    {
        if (slide.WatermarkOptions is not null ||
            pres.DefaultWatermarkOptions is not null ||
            slide.BackgroundOptions?.ImageBytes is not null ||
            slide.IsHidden ||
            slide.ThemeOverride is not null ||
            slide.Animations is { Count: > 0 } ||
            slide.Tags is { Count: > 0 } ||
            slide.SyncData is not null ||
            slide.SmartTags is { Count: > 0 } ||
            slide.CustomDataParts is { Count: > 0 } ||
            slide.HeaderFooterConfig is not null)
        {
            return false;
        }

        if (slide.Transition is { } tr &&
            (tr.Kind > SlideTransitionKind.Cover ||
             tr.Direction != SlideTransitionDirection.Default ||
             tr.AdvanceOnClick.HasValue ||
             tr.WheelSpokes.HasValue ||
             tr.DurationMs.HasValue ||
             tr.ThroughBlack.HasValue))
        {
            return false;
        }

        List<SlideElementModel> elems = slide.Elements;
        for (int i = 0; i < elems.Count; i++)
        {
            if (HasAdvancedElement(elems[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasAdvancedElement(SlideElementModel elem) => elem switch
    {
        SlideTextBoxModel tb => tb.Style.HasAdvancedFeatures,
        SlideBulletsModel bl => bl.Style.HasAdvancedFeatures,
        SlideShapeModel sh => sh.Style.HasAdvancedFeatures,
        SlideTableModel tbl => tbl.Table.HasAdvancedFeatures,
        SlideImageModel img => img.Options is not null,
        SlideMediaModel => true,
        SlidePlaceholderContentModel => true,
        SlideSmartArtModel => true,
        SlideExtendedChartModel => true,
        SlideOleObjectModel => true,
        SlideRichTextModel rt => !string.IsNullOrEmpty(rt.RichText.WordArtWarpPresetValue) ||
            rt.RichText.BodyLayoutOptions is { HasAny: true } ||
            rt.RichText.LocksOptions is { HasAny: true } ||
            rt.RichText.ExtendedEffectsOptions is { HasAny: true },
        SlideGroupModel grp => grp.Locks is { HasAny: true } || HasAdvancedGroupChild(grp.Children),
        _ => false
    };

    private static bool HasAdvancedGroupChild(IReadOnlyList<SlideElementModel> children)
    {
        for (int i = 0; i < children.Count; i++)
        {
            if (HasAdvancedElement(children[i])) return true;
        }

        return false;
    }

    public static void WriteSlideXml(
        ref PooledUtf8XmlWriter w,
        PresentationSlideBuilder slide,
        int slideNum,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        ref int mediaCounter,
        ref int chartCounter)
    {
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><p:cSld>"u8);

        WriteNonImageBackgroundUtf8(ref w, slide, pres);

        w.WriteRaw("<p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>"u8);

        uint shapeId = 2;
        int totalSlides = pres.TotalSlidesOverride ?? pres.Slides.Count;
        string effectiveSlideBg = slide.BackgroundOptions?.ColorHex
            ?? slide.BackgroundHex
            ?? PresentationVisualsWriter.ResolveInheritedCustomBackgroundHex(slide, pres)
            ?? pres.Theme.BackgroundColorHex;

        if (!string.IsNullOrWhiteSpace(slide.TitleText))
        {
            string titleColor = slide.TitleColorHex ?? pres.AppliedTheme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary;
            if (DocumentColor.GetContrastRatio(effectiveSlideBg, titleColor) < 3.0)
            {
                titleColor = DocumentColor.PickContrastingTextColor(effectiveSlideBg);
            }

            double titleW = Math.Max(4.0, pres.SlideWidthInches - 1.4);
            double estTitleH = PresentationTypographyHelper.EstimateTextHeightInches(
                slide.TitleText!, titleW, slide.TitleFontSizePt, lineSpacing: 1.18, isBold: true, horizontalPaddingInches: 0.12, verticalPaddingInches: 0.06);
            double titleH = Math.Clamp(estTitleH, 0.60, 1.08);
            double dividerY = 0.40 + titleH + 0.05;

            WriteInlineTextBoxCoreUtf8(
                ref w,
                slide.TitleText!,
                0.7, 0.40, titleW, titleH,
                shapeId++,
                customShapeName: "Slide Title",
                fontFamilyName: pres.Theme.HeadingFontName,
                fontSizePt: slide.TitleFontSizePt,
                isBold: true,
                isItalic: false,
                textColorHex: titleColor,
                hasExplicitColor: true,
                fillColorHex: null,
                borderColorHex: null,
                borderWidthPt: 1.0,
                cornerRadiusPt: null,
                alignment: TextAlignment.Left,
                vAlignment: VerticalAlignment.Top,
                languageCode: null,
                lineSpacingMultiple: null,
                spaceAfterPt: null,
                hPadInches: 0.04,
                vPadInches: 0.02,
                autoFitEnabled: true,
                linkTarget: null,
                pres.Theme,
                pkg,
                slidePart,
                totalSlides);

            WriteSimpleSolidRectShapeUtf8(
                ref w,
                0.7, dividerY, titleW, 0.03,
                shapeId++,
                pres.Theme.PrimaryColorHex,
                pres.Theme);
        }

        List<SlideElementModel> elements = slide.Elements;
        for (int i = 0; i < elements.Count; i++)
        {
            WriteSlideElementUtf8(ref w, elements[i], ref shapeId, pres, pkg, slidePart, totalSlides, ref mediaCounter, ref chartCounter);
        }

        bool hasFooter = !string.IsNullOrWhiteSpace(slide.FooterText);
        if (hasFooter || slide.ShowSlideNumber)
        {
            string mutedColor = pres.AppliedTheme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
            if (DocumentColor.GetContrastRatio(effectiveSlideBg, mutedColor) < 4.5)
            {
                mutedColor = DocumentColor.PickContrastingTextColor(effectiveSlideBg, "333333", "D6DFEA");
            }

            if (hasFooter)
            {
                WriteInlineTextBoxCoreUtf8(
                    ref w,
                    slide.FooterText!,
                    0.7, pres.SlideHeightInches - 0.50, pres.SlideWidthInches - 2.2, 0.36,
                    shapeId++,
                    customShapeName: null,
                    fontFamilyName: null,
                    fontSizePt: 12.0,
                    isBold: false,
                    isItalic: false,
                    textColorHex: mutedColor,
                    hasExplicitColor: true,
                    fillColorHex: null,
                    borderColorHex: null,
                    borderWidthPt: 1.0,
                    cornerRadiusPt: null,
                    alignment: TextAlignment.Left,
                    vAlignment: VerticalAlignment.Top,
                    languageCode: null,
                    lineSpacingMultiple: null,
                    spaceAfterPt: null,
                    hPadInches: 0.02,
                    vPadInches: 0.02,
                    autoFitEnabled: true,
                    linkTarget: null,
                    pres.Theme,
                    pkg,
                    slidePart,
                    totalSlides);
            }

            if (slide.ShowSlideNumber)
            {
                WriteInlineTextBoxCoreUtf8(
                    ref w,
                    slideNum.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    pres.SlideWidthInches - 1.4, pres.SlideHeightInches - 0.50, 0.7, 0.36,
                    shapeId++,
                    customShapeName: null,
                    fontFamilyName: null,
                    fontSizePt: 12.0,
                    isBold: false,
                    isItalic: false,
                    textColorHex: mutedColor,
                    hasExplicitColor: true,
                    fillColorHex: null,
                    borderColorHex: null,
                    borderWidthPt: 1.0,
                    cornerRadiusPt: null,
                    alignment: TextAlignment.Right,
                    vAlignment: VerticalAlignment.Top,
                    languageCode: null,
                    lineSpacingMultiple: null,
                    spaceAfterPt: null,
                    hPadInches: 0.02,
                    vPadInches: 0.02,
                    autoFitEnabled: true,
                    linkTarget: null,
                    pres.Theme,
                    pkg,
                    slidePart,
                    totalSlides);
            }
        }

        w.WriteRaw("</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>"u8);
        WriteTransitionUtf8(ref w, slide.Transition);
        w.WriteRaw("</p:sld>"u8);
    }

    private static void WriteNonImageBackgroundUtf8(
        ref PooledUtf8XmlWriter w,
        PresentationSlideBuilder slide,
        PresentationBuilder pres)
    {
        DocumentBackgroundOptions? bg = slide.BackgroundOptions;
        if (bg is { ColorHex: not null, GradientEndColorHex: not null })
        {
            double deg = double.IsFinite(bg.GradientAngleDegrees) ? bg.GradientAngleDegrees : 0.0;
            double normDeg = ((deg % 360.0) + 360.0) % 360.0;
            int ang = (int)Math.Round(normDeg * 60000.0) % 21600000;

            w.WriteRaw("<p:bg><p:bgPr><a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\""u8);
            w.WriteXmlAttrSanitized(bg.ColorHex);
            w.WriteRaw("\"/></a:gs><a:gs pos=\"100000\"><a:srgbClr val=\""u8);
            w.WriteXmlAttrSanitized(bg.GradientEndColorHex);
            w.WriteRaw("\"/></a:gs></a:gsLst><a:lin ang=\""u8);
            w.WriteInt(ang);
            w.WriteRaw("\" scaled=\"1\"/></a:gradFill><a:effectLst/></p:bgPr></p:bg>"u8);
            return;
        }

        if (bg is null && slide.BackgroundHex is null && PresentationVisualsWriter.ResolveInheritedCustomBackgroundHex(slide, pres) is not null)
        {
            return;
        }

        string bgHex = slide.BackgroundHex ?? pres.Theme.BackgroundColorHex;
        w.WriteRaw("<p:bg><p:bgPr><a:solidFill><a:srgbClr val=\""u8);
        w.WriteXmlAttrSanitized(bgHex);
        w.WriteRaw("\"/></a:solidFill><a:effectLst/></p:bgPr></p:bg>"u8);
    }

    private static void WriteSlideElementUtf8(
        ref PooledUtf8XmlWriter w,
        SlideElementModel elem,
        ref uint shapeId,
        PresentationBuilder pres,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides,
        ref int mediaCounter,
        ref int chartCounter)
    {
        switch (elem)
        {
            case SlideTextBoxModel tb:
                WriteTextBoxModelUtf8(ref w, tb, shapeId++, pres.Theme, pkg, slidePart, totalSlides);
                break;

            case SlideBulletsModel bl:
                WriteBulletsModelUtf8(ref w, bl, shapeId++, pres.Theme);
                break;

            case SlideShapeModel sh:
                WriteShapeModelUtf8(ref w, sh, shapeId++, pres.Theme, pkg, slidePart, totalSlides);
                break;

            case SlideTableModel tbl:
                WriteTableModelUtf8(ref w, tbl, shapeId++, pres.Theme);
                break;

            case SlideGroupModel grp:
                WriteGroupElementUtf8(ref w, grp, ref shapeId, pres, pkg, slidePart, totalSlides, ref mediaCounter, ref chartCounter);
                break;

            default:
            {
                var tempContainer = new XElement(P + "spTree");
                int unusedChartEx = 0;
                int unusedDiagram = 0;
                int unusedOle = 0;
                PresentationXmlWriter.AppendSlideElement(
                    tempContainer, elem, ref shapeId, pres, pkg, slidePart, totalSlides,
                    ref mediaCounter, ref chartCounter, ref unusedChartEx, ref unusedDiagram, ref unusedOle);
                foreach (XElement child in tempContainer.Elements())
                {
                    child.SetAttributeValue(XmlnsP, P.NamespaceName);
                    child.SetAttributeValue(XmlnsA, A.NamespaceName);
                    child.SetAttributeValue(XmlnsR, R.NamespaceName);
                    w.WriteXElementFragment(child);
                }

                break;
            }
        }
    }

    private static void WriteTextBoxModelUtf8(
        ref PooledUtf8XmlWriter w,
        SlideTextBoxModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides)
    {
        SlideTextBoxBuilder style = model.Style;
        WriteInlineTextBoxCoreUtf8(
            ref w,
            model.Text,
            model.XInches, model.YInches, model.WInches, model.HInches,
            shapeId,
            customShapeName: null,
            fontFamilyName: style.FontFamilyName,
            fontSizePt: style.FontSizePtValue,
            isBold: style.IsBold,
            isItalic: style.IsItalic,
            textColorHex: style.TextColorHex,
            hasExplicitColor: style.HasExplicitColor,
            fillColorHex: style.FillColorHex,
            borderColorHex: style.BorderColorHex,
            borderWidthPt: style.BorderWidthPtValue,
            cornerRadiusPt: style.CornerRadiusPtValue,
            alignment: style.Alignment,
            vAlignment: style.VAlignment,
            languageCode: style.LanguageCode,
            lineSpacingMultiple: style.LineSpacingMultiple,
            spaceAfterPt: style.SpaceAfterPtValue,
            hPadInches: style.HorizontalPaddingInches,
            vPadInches: style.VerticalPaddingInches,
            autoFitEnabled: style.AutoFitEnabled,
            linkTarget: style.LinkTarget,
            theme,
            pkg,
            slidePart,
            totalSlides);
    }

    private static void WriteInlineTextBoxCoreUtf8(
        ref PooledUtf8XmlWriter w,
        string rawText,
        double xIn,
        double yIn,
        double wIn,
        double hIn,
        uint shapeId,
        string? customShapeName,
        string? fontFamilyName,
        double fontSizePt,
        bool isBold,
        bool isItalic,
        string textColorHex,
        bool hasExplicitColor,
        string? fillColorHex,
        string? borderColorHex,
        double borderWidthPt,
        double? cornerRadiusPt,
        TextAlignment alignment,
        VerticalAlignment vAlignment,
        string? languageCode,
        double? lineSpacingMultiple,
        double? spaceAfterPt,
        double hPadInches,
        double vPadInches,
        bool autoFitEnabled,
        SlideHyperlinkTarget? linkTarget,
        PresentationThemeBuilder theme,
        OpcPackageWriter pkg,
        string slidePart,
        int totalSlides)
    {
        string font = fontFamilyName ?? theme.BodyFontName;
        (string RelId, bool IsSlideJump)? resolvedLink =
            linkTarget is not null ? PresentationAdvancedWriter.ResolveHyperlink(linkTarget, pkg, slidePart, totalSlides) : null;
        string effectiveColor = (!hasExplicitColor && resolvedLink.HasValue)
            ? (theme.SourceTheme?.Colors.Hyperlink ?? theme.PrimaryColorHex)
            : textColorHex;
        bool underline = resolvedLink.HasValue;
        bool isRoundRect = cornerRadiusPt is > 0.0;
        bool isHeading = fontFamilyName is not null &&
            string.Equals(fontFamilyName, theme.HeadingFontName, StringComparison.OrdinalIgnoreCase) &&
            (!string.Equals(theme.HeadingFontName, theme.BodyFontName, StringComparison.OrdinalIgnoreCase) ||
             (isBold && fontSizePt >= 22.0));

        w.WriteRaw("<p:sp><p:nvSpPr><p:cNvPr id=\""u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\" name=\""u8);
        if (customShapeName is not null)
        {
            w.WriteXmlAttrSanitized(customShapeName);
        }
        else
        {
            w.WriteRaw("TextBox "u8);
            w.WriteUInt(shapeId);
        }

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

        w.WriteRaw("<p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr>"u8);

        WriteShapePrUtf8(
            ref w, xIn, yIn, wIn, hIn,
            isRoundRect ? "roundRect"u8 : "rect"u8,
            isRoundRect,
            fillColorHex, borderColorHex, borderWidthPt, cornerRadiusPt,
            theme, SchemeColorHint.Surface, SchemeColorHint.General);

        w.WriteRaw("<p:txBody>"u8);

        ReadOnlySpan<byte> anchor = vAlignment switch
        {
            VerticalAlignment.Middle => "ctr"u8,
            VerticalAlignment.Bottom => "b"u8,
            _ => "t"u8
        };

        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(rawText);
        double effLineSpc = lineSpacingMultiple ?? 1.24;
        double effSpcAft = spaceAfterPt ?? 0.0;
        int szHundredths = OoxmlUnits.PointsToHundredthPoints(fontSizePt);
        ReadOnlySpan<byte> algn = ToDrawAlignmentUtf8(alignment);
        SchemeColorHint colorHint = resolvedLink.HasValue ? SchemeColorHint.Hyperlink : SchemeColorHint.Text;

        if (clean.AsSpan().IndexOfAny('\r', '\n') < 0)
        {
            WriteBodyPrSingleLineUtf8(
                ref w, anchor, hPadInches, vPadInches, autoFitEnabled,
                clean, wIn, hIn, fontSizePt, effLineSpc, isBold, rtlColZero: false);
            w.WriteRaw("<a:lstStyle/>"u8);
            WriteTextBoxParagraphUtf8(
                ref w, clean, algn, lineSpacingMultiple, spaceAfterPt,
                szHundredths, isBold, isItalic, effectiveColor, font, theme.EastAsiaFontName,
                underline, resolvedLink, languageCode, theme, colorHint, isHeading);
        }
        else
        {
            string[] lines = clean
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');
            WriteBodyPrMultiLineUtf8(
                ref w, anchor, hPadInches, vPadInches, autoFitEnabled,
                lines, wIn, hIn, fontSizePt, effLineSpc, effSpcAft, isBold, rtlColZero: false);
            w.WriteRaw("<a:lstStyle/>"u8);
            for (int i = 0; i < lines.Length; i++)
            {
                WriteTextBoxParagraphUtf8(
                    ref w, lines[i], algn, lineSpacingMultiple, spaceAfterPt,
                    szHundredths, isBold, isItalic, effectiveColor, font, theme.EastAsiaFontName,
                    underline, resolvedLink, languageCode, theme, colorHint, isHeading);
            }
        }

        w.WriteRaw("</p:txBody></p:sp>"u8);
    }

    private static void WriteTextBoxParagraphUtf8(
        ref PooledUtf8XmlWriter w,
        string cleanLine,
        ReadOnlySpan<byte> algn,
        double? lineSpacingMultiple,
        double? spaceAfterPt,
        int szHundredths,
        bool isBold,
        bool isItalic,
        string effectiveColor,
        string font,
        string eastAsiaFont,
        bool underline,
        (string RelId, bool IsSlideJump)? resolvedLink,
        string? explicitLang,
        PresentationThemeBuilder theme,
        SchemeColorHint colorHint,
        bool isHeading)
    {
        string lang = PresentationTypographyHelper.ResolveLanguageTag(cleanLine, explicitLang);
        w.WriteRaw("<a:p><a:pPr algn=\""u8);
        w.WriteRaw(algn);
        w.WriteRaw("\" eaLnBrk=\"1\" hangingPunct=\"1\""u8);

        bool hasLnSpc = lineSpacingMultiple.HasValue;
        bool hasSpcAft = spaceAfterPt is > 0.0;
        if (hasLnSpc || hasSpcAft)
        {
            w.WriteByte((byte)'>');
            if (hasLnSpc)
            {
                int pct = (int)Math.Round(lineSpacingMultiple!.Value * 100000.0);
                w.WriteRaw("<a:lnSpc><a:spcPct val=\""u8);
                w.WriteInt(pct);
                w.WriteRaw("\"/></a:lnSpc>"u8);
            }

            if (hasSpcAft)
            {
                int spcAft = OoxmlUnits.PointsToHundredthPoints(spaceAfterPt!.Value);
                w.WriteRaw("<a:spcAft><a:spcPts val=\""u8);
                w.WriteInt(spcAft);
                w.WriteRaw("\"/></a:spcAft>"u8);
            }

            w.WriteRaw("</a:pPr>"u8);
        }
        else
        {
            w.WriteRaw("/>"u8);
        }

        w.WriteRaw("<a:r>"u8);
        WriteRunPrUtf8(
            ref w, szHundredths, isBold, isItalic, effectiveColor, font, eastAsiaFont,
            underline, resolvedLink?.RelId, resolvedLink?.IsSlideJump ?? false,
            lang, theme, colorHint, isHeading);
        WriteCleanTextElementUtf8(ref w, cleanLine);
        w.WriteRaw("</a:r><a:endParaRPr lang=\""u8);
        w.WriteXmlAttrSanitized(lang);
        w.WriteRaw("\" sz=\""u8);
        w.WriteInt(szHundredths);
        w.WriteRaw("\"/></a:p>"u8);
    }

    private static void WriteBulletsModelUtf8(
        ref PooledUtf8XmlWriter w,
        SlideBulletsModel model,
        uint shapeId,
        PresentationThemeBuilder theme)
    {
        SlideBulletsBuilder style = model.Style;
        bool isRoundRect = style.CornerRadiusPtValue is > 0.0;

        w.WriteRaw("<p:sp><p:nvSpPr><p:cNvPr id=\""u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\" name=\"Bullets "u8);
        w.WriteUInt(shapeId);
        w.WriteRaw("\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr>"u8);

        WriteShapePrUtf8(
            ref w, model.XInches, model.YInches, model.WInches, model.HInches,
            isRoundRect ? "roundRect"u8 : "rect"u8,
            isRoundRect,
            style.FillColorHex, style.BorderColorHex, style.BorderWidthPtValue, style.CornerRadiusPtValue,
            theme, SchemeColorHint.Surface, SchemeColorHint.General);

        w.WriteRaw("<p:txBody>"u8);
        WriteBodyPrMultiLineUtf8(
            ref w, "t"u8, style.HorizontalPaddingInches, style.VerticalPaddingInches, style.AutoFitEnabled,
            model.Items, Math.Max(0.4, model.WInches - 0.30), model.HInches,
            style.FontSizePtValue, style.LineSpacingMultiple, style.SpaceAfterPtValue,
            isBold: false, rtlColZero: false);
        w.WriteRaw("<a:lstStyle/>"u8);

        IReadOnlyList<string> items = model.Items;
        if (items.Count == 0)
        {
            w.WriteRaw("<a:p><a:endParaRPr lang=\"en-US\"/></a:p>"u8);
        }
        else
        {
            int szHundredths = OoxmlUnits.PointsToHundredthPoints(style.FontSizePtValue);
            int spcAft = OoxmlUnits.PointsToHundredthPoints(style.SpaceAfterPtValue);
            int lnSpcPct = (int)Math.Round(style.LineSpacingMultiple * 100000.0);
            string bulletColor = style.BulletColorHex ?? theme.PrimaryColorHex;
            string bulletChar = style.BulletChar;

            for (int i = 0; i < items.Count; i++)
            {
                string clean = OoxmlXmlSecurity.StripInvalidXmlChars(items[i]);
                string lang = PresentationTypographyHelper.ResolveLanguageTag(clean);

                w.WriteRaw("<a:p><a:pPr marL=\"274320\" indent=\"-274320\" eaLnBrk=\"1\" hangingPunct=\"1\"><a:lnSpc><a:spcPct val=\""u8);
                w.WriteInt(lnSpcPct);
                w.WriteRaw("\"/></a:lnSpc><a:spcAft><a:spcPts val=\""u8);
                w.WriteInt(spcAft);
                w.WriteRaw("\"/></a:spcAft><a:buClr>"u8);
                PresentationSchemeColorHelper.WriteColorElementUtf8(ref w, bulletColor, theme, SchemeColorHint.Accent);
                w.WriteRaw("</a:buClr><a:buChar char=\""u8);
                w.WriteXmlAttrSanitized(bulletChar);
                w.WriteRaw("\"/></a:pPr><a:r>"u8);
                WriteRunPrUtf8(
                    ref w, szHundredths, bold: false, italic: false, style.TextColorHex,
                    theme.BodyFontName, theme.EastAsiaFontName,
                    underline: false, hlinkRelId: null, isSlideJump: false,
                    lang, theme, SchemeColorHint.Text, isHeading: false);
                WriteCleanTextElementUtf8(ref w, clean);
                w.WriteRaw("</a:r><a:endParaRPr lang=\""u8);
                w.WriteXmlAttrSanitized(lang);
                w.WriteRaw("\" sz=\""u8);
                w.WriteInt(szHundredths);
                w.WriteRaw("\"/></a:p>"u8);
            }
        }

        w.WriteRaw("</p:txBody></p:sp>"u8);
    }
}
