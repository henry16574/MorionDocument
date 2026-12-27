using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

/// <summary>
/// Schema-ordered ECMA-376 XML writers for PresentationML &amp; DrawingML completeness features:
/// <c>SlideSyncDataPart</c>, real <c>ViewPropertiesPart</c>, <c>p:photoAlbum</c>, <c>p:kinsoku</c>,
/// <c>p:modifyVerifier</c>, <c>p:custDataLst</c>/<c>p:custData</c> (smart tags / custom XML),
/// <c>p:hf</c>, DrawingML <c>a:tile</c>, image color transforms, <c>a:innerShdw</c>/<c>a:prstShdw</c>/<c>a:reflection</c>,
/// compound lines &amp; <c>a:custDash</c>, element locks, <c>a:bodyPr</c> columns/rotation,
/// <c>a:tabLst</c>, <c>a:highlight</c>/<c>a:uLn</c>/<c>a:uFill</c>, diagonal cell borders,
/// and theme <c>a:objectDefaults</c>/<c>a:extraClrSchemeLst</c>.
/// </summary>
internal static class PresentationCompletenessXmlWriter
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;
    internal static readonly XNamespace SmartTagsNs = "urn:morion:presentation:smartTags";

    internal const string RelSlideSyncData = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideUpdateInfo";
    internal const string CtSlideSyncData = "application/vnd.openxmlformats-officedocument.presentationml.slideUpdateInfo+xml";
    internal const string RelCustomXml = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml";
    internal const string CtCustomXml = "application/xml";

    private static readonly string[] ThemeSlotOrder =
    [
        "dk1", "lt1", "dk2", "lt2",
        "accent1", "accent2", "accent3", "accent4", "accent5", "accent6",
        "hlink", "folHlink"
    ];

    public static XDocument BuildSlideSyncPropertiesXml(SlideSyncDataOptions sync)
    {
        var root = new XElement(P + "sldSyncPr",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute("serverSldId", sync.ServerSlideIdValue),
            new XAttribute("serverSldModifiedTime", sync.ServerSlideModifiedTimeUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
            new XAttribute("clientInsertedTime", sync.ClientInsertedTimeUtcValue.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XDocument BuildViewPropertiesXml(PresentationViewPropertiesBuilder vp)
    {
        var root = new XElement(P + "viewPr",
            new XAttribute(XNamespace.Xmlns + "p", P.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XAttribute("lastView", ToViewKindString(vp.LastViewValue)),
            new XAttribute("showComments", vp.ShowCommentsValue ? "1" : "0"));

        var normal = new XElement(P + "normalViewPr",
            new XAttribute("showOutlineIcons", vp.ShowOutlineIconsValue ? "1" : "0"));
        if (vp.SnapVerticalSplitterValue) normal.Add(new XAttribute("snapVertSplitter", "1"));
        if (vp.VertBarStateValue.HasValue) normal.Add(new XAttribute("vertBarState", ToSplitterBarString(vp.VertBarStateValue.Value)));
        if (vp.HorzBarStateValue.HasValue) normal.Add(new XAttribute("horzBarState", ToSplitterBarString(vp.HorzBarStateValue.Value)));
        if (vp.PreferSingleViewValue) normal.Add(new XAttribute("preferSingleView", "1"));
        normal.Add(
            new XElement(P + "restoredLeft", new XAttribute("sz", vp.RestoredLeftPercentThousandths.ToString(CultureInfo.InvariantCulture))),
            new XElement(P + "restoredTop", new XAttribute("sz", vp.RestoredTopPercentThousandths.ToString(CultureInfo.InvariantCulture))));
        root.Add(normal);

        if (vp.IncludeSlideView)
        {
            var cSldViewPr = new XElement(P + "cSldViewPr",
                new XAttribute("snapToGrid", vp.SlideSnapToGrid ? "1" : "0"),
                new XAttribute("snapToObjects", vp.SlideSnapToObjects ? "1" : "0"),
                new XAttribute("showGuides", vp.SlideShowGuides ? "1" : "0"),
                BuildCommonViewPr(vp.SlideZoomNumerator, vp.SlideZoomDenominator, vp.SlideOriginX, vp.SlideOriginY, vp.SlideVariableScale));

            if (vp.SlideGuides is { Count: > 0 })
            {
                var guideLst = new XElement(P + "guideLst");
                foreach (PresentationViewGuide g in vp.SlideGuides)
                {
                    guideLst.Add(new XElement(P + "guide",
                        new XAttribute("orient", g.IsHorizontal ? "horz" : "vert"),
                        new XAttribute("pos", g.PositionEighthPoints.ToString(CultureInfo.InvariantCulture))));
                }

                cSldViewPr.Add(guideLst);
            }

            root.Add(new XElement(P + "slideViewPr", cSldViewPr));
        }

        if (vp.IncludeSorterView)
        {
            root.Add(new XElement(P + "sorterViewPr",
                new XAttribute("showFormatting", vp.SorterShowFormatting ? "1" : "0"),
                BuildCommonViewPr(vp.SorterZoomNumerator, vp.SorterZoomDenominator, 0, 0, variableScale: false)));
        }

        if (vp.IncludeNotesView)
        {
            root.Add(new XElement(P + "notesViewPr",
                new XElement(P + "cSldViewPr",
                    new XAttribute("snapToGrid", vp.NotesSnapToGrid ? "1" : "0"),
                    new XAttribute("showGuides", vp.NotesShowGuides ? "1" : "0"),
                    BuildCommonViewPr(vp.NotesZoomNumerator, vp.NotesZoomDenominator, 0, 0, variableScale: true))));
        }

        if (vp.GridSpacingCxEmu.HasValue && vp.GridSpacingCyEmu.HasValue)
        {
            root.Add(new XElement(P + "gridSpacing",
                new XAttribute("cx", vp.GridSpacingCxEmu.Value.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("cy", vp.GridSpacingCyEmu.Value.ToString(CultureInfo.InvariantCulture))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XElement BuildPhotoAlbumElement(PresentationPhotoAlbumOptions album)
    {
        return new XElement(P + "photoAlbum",
            new XAttribute("bw", album.BlackWhiteValue ? "1" : "0"),
            new XAttribute("showCaptions", album.ShowCaptionsValue ? "1" : "0"),
            new XAttribute("layout", ToPhotoAlbumLayoutString(album.LayoutValue)),
            new XAttribute("frame", ToPhotoAlbumFrameString(album.FrameValue)));
    }

    public static XElement BuildKinsokuElement(PresentationKinsokuOptions kinsoku)
    {
        var el = new XElement(P + "kinsoku");
        if (!string.IsNullOrWhiteSpace(kinsoku.Language))
            el.Add(new XAttribute("lang", OoxmlXmlSecurity.StripInvalidXmlChars(kinsoku.Language)));
        if (!string.IsNullOrEmpty(kinsoku.InvalidStartChars))
            el.Add(new XAttribute("invalStChars", OoxmlXmlSecurity.StripInvalidXmlChars(kinsoku.InvalidStartChars)));
        if (!string.IsNullOrEmpty(kinsoku.InvalidEndChars))
            el.Add(new XAttribute("invalEndChars", OoxmlXmlSecurity.StripInvalidXmlChars(kinsoku.InvalidEndChars)));
        return el;
    }

    public static XElement BuildModifyVerifierElement(PresentationModifyVerifierOptions verifier)
    {
        OoxmlProtectionHash h = verifier.ProtectionHash;
        string spinStr = h.SpinCount.ToString(CultureInfo.InvariantCulture);
        return new XElement(P + "modifyVerifier",
            new XAttribute("cryptProviderType", verifier.CryptProviderType),
            new XAttribute("cryptAlgorithmClass", "hash"),
            new XAttribute("cryptAlgorithmType", "typeAny"),
            new XAttribute("cryptAlgorithmSid", h.WordCryptAlgorithmSid.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("spinCount", spinStr),
            new XAttribute("saltData", h.SaltValue),
            new XAttribute("hashData", h.HashValue),
            new XAttribute("algorithmName", h.AlgorithmName),
            new XAttribute("hashValue", h.HashValue),
            new XAttribute("saltValue", h.SaltValue),
            new XAttribute("spinValue", spinStr));
    }

    public static XDocument BuildSmartTagsCustomXml(IReadOnlyList<PresentationSmartTagEntry> smartTags)
    {
        var root = new XElement(SmartTagsNs + "smartTags",
            new XAttribute("xmlns", SmartTagsNs.NamespaceName));
        foreach (PresentationSmartTagEntry entry in smartTags)
        {
            var item = new XElement(SmartTagsNs + "smartTag",
                new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Name)),
                new XAttribute("val", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Value)));
            if (!string.IsNullOrWhiteSpace(entry.NamespaceUri))
            {
                item.Add(new XAttribute("uri", OoxmlXmlSecurity.StripInvalidXmlChars(entry.NamespaceUri)));
            }

            root.Add(item);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static XElement? BuildCustomerDataListElement(IReadOnlyList<string>? custDataRelIds, string? tagsRelId)
    {
        bool hasCust = custDataRelIds is { Count: > 0 };
        bool hasTags = !string.IsNullOrEmpty(tagsRelId);
        if (!hasCust && !hasTags) return null;

        var lst = new XElement(P + "custDataLst");
        if (hasCust)
        {
            foreach (string rid in custDataRelIds!)
            {
                lst.Add(new XElement(P + "custData", new XAttribute(R + "id", rid)));
            }
        }

        if (hasTags)
        {
            lst.Add(new XElement(P + "tags", new XAttribute(R + "id", tagsRelId!)));
        }

        return lst;
    }

    public static XElement BuildHeaderFooterElement(PresentationHeaderFooterOptions hf) =>
        new(P + "hf",
            new XAttribute("sldNum", hf.ShowSlideNumberValue ? "1" : "0"),
            new XAttribute("hdr", hf.ShowHeaderValue ? "1" : "0"),
            new XAttribute("ftr", hf.ShowFooterValue ? "1" : "0"),
            new XAttribute("dt", hf.ShowDateTimeValue ? "1" : "0"));

    public static void AppendSlideHeaderFooterPlaceholders(
        XElement spTree,
        PresentationHeaderFooterOptions hf,
        int slideNum,
        double slideWInches,
        double slideHInches,
        ref uint shapeId)
    {
        double bottomY = Math.Max(0.5, slideHInches - 0.55);
        if (hf.ShowDateTimeValue && !string.IsNullOrWhiteSpace(hf.DateTimeTextValue))
        {
            spTree.Add(BuildHfPlaceholder(shapeId++, "Date Placeholder", "dt", "10", 0.5, bottomY, 2.8, 0.36, hf.DateTimeTextValue!));
        }

        if (hf.ShowFooterValue && !string.IsNullOrWhiteSpace(hf.FooterTextValue))
        {
            spTree.Add(BuildHfPlaceholder(shapeId++, "Footer Placeholder", "ftr", "11", 3.5, bottomY, Math.Max(2.5, slideWInches - 6.0), 0.36, hf.FooterTextValue!));
        }

        if (hf.ShowSlideNumberValue)
        {
            spTree.Add(BuildHfPlaceholder(shapeId++, "Slide Number Placeholder", "sldNum", "12", Math.Max(1.0, slideWInches - 2.0), bottomY, 1.5, 0.36, slideNum.ToString(CultureInfo.InvariantCulture), isSlideNumField: true));
        }
    }

    public static XElement BuildTileElement(DrawingPictureTileOptions tile)
    {
        return new XElement(A + "tile",
            new XAttribute("tx", tile.OffsetXEmu.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("ty", tile.OffsetYEmu.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("sx", ((int)Math.Round(tile.ScaleXPercentValue * 1000.0)).ToString(CultureInfo.InvariantCulture)),
            new XAttribute("sy", ((int)Math.Round(tile.ScaleYPercentValue * 1000.0)).ToString(CultureInfo.InvariantCulture)),
            new XAttribute("flip", ToTileFlipString(tile.FlipValue)),
            new XAttribute("algn", ToRectAlignmentString(tile.AlignmentValue)));
    }

    public static void ApplyImageColorTransforms(XElement blip, DrawingImageColorTransforms? transforms)
    {
        if (transforms is null || !transforms.HasAnyTransform) return;

        var items = new List<XElement>(5);
        if (transforms.BiLevelThresholdPercentValue.HasValue)
        {
            int thresh = Math.Clamp((int)Math.Round(transforms.BiLevelThresholdPercentValue.Value * 1000.0), 0, 100000);
            items.Add(new XElement(A + "biLevel", new XAttribute("thresh", thresh.ToString(CultureInfo.InvariantCulture))));
        }

        if (transforms.GrayscaleValue)
        {
            items.Add(new XElement(A + "grayscl"));
        }

        if (transforms.BrightnessPercentValue.HasValue || transforms.ContrastPercentValue.HasValue)
        {
            var lum = new XElement(A + "lum");
            if (transforms.BrightnessPercentValue.HasValue)
                lum.Add(new XAttribute("bright", ((int)Math.Round(transforms.BrightnessPercentValue.Value * 1000.0)).ToString(CultureInfo.InvariantCulture)));
            if (transforms.ContrastPercentValue.HasValue)
                lum.Add(new XAttribute("contrast", ((int)Math.Round(transforms.ContrastPercentValue.Value * 1000.0)).ToString(CultureInfo.InvariantCulture)));
            items.Add(lum);
        }

        if (!string.IsNullOrEmpty(transforms.DuotoneColor1Hex) && !string.IsNullOrEmpty(transforms.DuotoneColor2Hex))
        {
            items.Add(new XElement(A + "duotone",
                new XElement(A + "srgbClr", new XAttribute("val", transforms.DuotoneColor1Hex)),
                new XElement(A + "srgbClr", new XAttribute("val", transforms.DuotoneColor2Hex))));
        }

        if (!string.IsNullOrEmpty(transforms.ColorChangeFromHex) && !string.IsNullOrEmpty(transforms.ColorChangeToHex))
        {
            items.Add(new XElement(A + "clrChange",
                new XAttribute("useA", transforms.ColorChangeUseAlpha ? "1" : "0"),
                new XElement(A + "clrFrom", new XElement(A + "srgbClr", new XAttribute("val", transforms.ColorChangeFromHex))),
                new XElement(A + "clrTo", new XElement(A + "srgbClr", new XAttribute("val", transforms.ColorChangeToHex)))));
        }

        XElement? extLst = blip.Element(A + "extLst");
        foreach (XElement item in items)
        {
            if (extLst is not null) extLst.AddBeforeSelf(item);
            else blip.Add(item);
        }
    }

    public static void ApplyExtendedEffects(XElement spPr, DrawingExtendedEffectsOptions? extEffects)
    {
        if (extEffects is null || !extEffects.HasAny) return;

        XElement? existing = spPr.Element(A + "effectLst");
        XElement? blur = existing?.Element(A + "blur");
        XElement? fillOverlay = existing?.Element(A + "fillOverlay");
        XElement? glow = existing?.Element(A + "glow");
        XElement? innerShdw = existing?.Element(A + "innerShdw");
        XElement? outerShdw = existing?.Element(A + "outerShdw");
        XElement? prstShdw = existing?.Element(A + "prstShdw");
        XElement? reflection = existing?.Element(A + "reflection");
        XElement? softEdge = existing?.Element(A + "softEdge");

        if (extEffects.InnerShadowSpec is { } isSpec)
        {
            int alpha = Math.Clamp((int)Math.Round(isSpec.AlphaPct * 1000.0), 0, 100000);
            long dir = (long)Math.Round((((isSpec.DirectionDeg % 360.0) + 360.0) % 360.0) * 60000.0);
            innerShdw = new XElement(A + "innerShdw",
                new XAttribute("blurRad", OoxmlUnits.PointsToEmu(isSpec.BlurPt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dist", OoxmlUnits.PointsToEmu(isSpec.DistancePt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dir", dir.ToString(CultureInfo.InvariantCulture)),
                new XElement(A + "srgbClr",
                    new XAttribute("val", isSpec.ColorHex),
                    new XElement(A + "alpha", new XAttribute("val", alpha.ToString(CultureInfo.InvariantCulture)))));
        }

        if (extEffects.PresetShadowSpec is { } psSpec)
        {
            int alpha = Math.Clamp((int)Math.Round(psSpec.AlphaPct * 1000.0), 0, 100000);
            long dir = (long)Math.Round((((psSpec.DirectionDeg % 360.0) + 360.0) % 360.0) * 60000.0);
            prstShdw = new XElement(A + "prstShdw",
                new XAttribute("prst", string.Create(CultureInfo.InvariantCulture, $"shdw{(int)psSpec.Preset}")),
                new XAttribute("dist", OoxmlUnits.PointsToEmu(psSpec.DistancePt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dir", dir.ToString(CultureInfo.InvariantCulture)),
                new XElement(A + "srgbClr",
                    new XAttribute("val", psSpec.ColorHex),
                    new XElement(A + "alpha", new XAttribute("val", alpha.ToString(CultureInfo.InvariantCulture)))));
        }

        if (extEffects.ReflectionSpec is { } refSpec)
        {
            long dir = (long)Math.Round((((refSpec.DirectionDeg % 360.0) + 360.0) % 360.0) * 60000.0);
            reflection = new XElement(A + "reflection",
                new XAttribute("blurRad", OoxmlUnits.PointsToEmu(refSpec.BlurPt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("stA", ((int)Math.Round(refSpec.StartAlphaPct * 1000.0)).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("stPos", "0"),
                new XAttribute("endA", ((int)Math.Round(refSpec.EndAlphaPct * 1000.0)).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("endPos", ((int)Math.Round(refSpec.EndPosPct * 1000.0)).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dist", OoxmlUnits.PointsToEmu(refSpec.DistancePt).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("dir", dir.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("fadeDir", "5400000"),
                new XAttribute("sy", "-100000"),
                new XAttribute("algn", ToRectAlignmentString(refSpec.Align)),
                new XAttribute("rotWithShape", "0"));
        }

        // Strict ECMA-376 CT_EffectList order: blur, fillOverlay, glow, innerShdw, outerShdw, prstShdw, reflection, softEdge
        var merged = new XElement(A + "effectLst");
        if (blur is not null) merged.Add(blur);
        if (fillOverlay is not null) merged.Add(fillOverlay);
        if (glow is not null) merged.Add(glow);
        if (innerShdw is not null) merged.Add(innerShdw);
        if (outerShdw is not null) merged.Add(outerShdw);
        if (prstShdw is not null) merged.Add(prstShdw);
        if (reflection is not null) merged.Add(reflection);
        if (softEdge is not null) merged.Add(softEdge);

        if (existing is not null)
        {
            existing.ReplaceWith(merged);
        }
        else if ((spPr.Element(A + "scene3d") ?? spPr.Element(A + "sp3d") ?? spPr.Element(A + "extLst")) is { } anchor)
        {
            anchor.AddBeforeSelf(merged);
        }
        else
        {
            spPr.Add(merged);
        }
    }

    public static void ApplyExtendedLineProperties(
        XElement ln,
        DrawingCompoundLineKind? compoundKind,
        IReadOnlyList<DrawingCustomDashStop>? customDashStops,
        DrawingLineCapStyle? capOverride = null,
        DrawingLineJoinStyle? joinOverride = null)
    {
        if (capOverride.HasValue && ln.Attribute("cap") is null)
        {
            ln.SetAttributeValue("cap", DrawingMlEnumMaps.ToCapString(capOverride.Value));
        }

        if (compoundKind.HasValue)
        {
            ln.SetAttributeValue("cmpd", ToCompoundLineString(compoundKind.Value));
        }

        if (customDashStops is { Count: > 0 })
        {
            ln.Element(A + "prstDash")?.Remove();
            ln.Element(A + "custDash")?.Remove();
            var custDash = new XElement(A + "custDash");
            foreach (DrawingCustomDashStop stop in customDashStops)
            {
                int d = Math.Max(1000, (int)Math.Round(stop.DashLengthPercent * 1000.0));
                int sp = Math.Max(1000, (int)Math.Round(stop.SpaceLengthPercent * 1000.0));
                custDash.Add(new XElement(A + "ds",
                    new XAttribute("d", d.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("sp", sp.ToString(CultureInfo.InvariantCulture))));
            }

            XElement? afterDash = ln.Element(A + "round")
                ?? ln.Element(A + "bevel")
                ?? ln.Element(A + "miter")
                ?? ln.Element(A + "headEnd")
                ?? ln.Element(A + "tailEnd")
                ?? ln.Element(A + "extLst");
            if (afterDash is not null) afterDash.AddBeforeSelf(custDash);
            else ln.Add(custDash);
        }

        if (joinOverride.HasValue &&
            ln.Element(A + "round") is null &&
            ln.Element(A + "bevel") is null &&
            ln.Element(A + "miter") is null)
        {
            XElement joinEl = joinOverride.Value switch
            {
                DrawingLineJoinStyle.Bevel => new XElement(A + "bevel"),
                DrawingLineJoinStyle.Miter => new XElement(A + "miter"),
                _ => new XElement(A + "round")
            };
            XElement? afterJoin = ln.Element(A + "headEnd") ?? ln.Element(A + "tailEnd") ?? ln.Element(A + "extLst");
            if (afterJoin is not null) afterJoin.AddBeforeSelf(joinEl);
            else ln.Add(joinEl);
        }
    }

    public static XElement BuildLocksElement(string localName, DrawingElementLocksOptions locks)
    {
        var el = new XElement(A + localName);
        if (locks.NoGroupValue) el.Add(new XAttribute("noGrp", "1"));
        if (locks.NoUngroupValue && string.Equals(localName, "grpSpLocks", StringComparison.Ordinal)) el.Add(new XAttribute("noUngrp", "1"));
        if (locks.NoSelectValue) el.Add(new XAttribute("noSelect", "1"));
        if (locks.NoRotateValue && !string.Equals(localName, "graphicFrameLocks", StringComparison.Ordinal)) el.Add(new XAttribute("noRot", "1"));
        if (locks.NoChangeAspectValue) el.Add(new XAttribute("noChangeAspect", "1"));
        if (locks.NoMoveValue) el.Add(new XAttribute("noMove", "1"));
        if (locks.NoResizeValue) el.Add(new XAttribute("noResize", "1"));
        if (locks.NoDrilldownValue && string.Equals(localName, "graphicFrameLocks", StringComparison.Ordinal)) el.Add(new XAttribute("noDrilldown", "1"));

        if (localName is "spLocks" or "picLocks")
        {
            if (locks.NoEditPointsValue) el.Add(new XAttribute("noEditPoints", "1"));
            if (locks.NoAdjustHandlesValue) el.Add(new XAttribute("noAdjustHandles", "1"));
            if (locks.NoChangeArrowheadsValue) el.Add(new XAttribute("noChangeArrowheads", "1"));
            if (locks.NoChangeShapeTypeValue) el.Add(new XAttribute("noChangeShapeType", "1"));
        }

        if (locks.NoTextEditValue && string.Equals(localName, "spLocks", StringComparison.Ordinal)) el.Add(new XAttribute("noTextEdit", "1"));
        if (locks.NoCropValue && string.Equals(localName, "picLocks", StringComparison.Ordinal)) el.Add(new XAttribute("noCrop", "1"));
        return el;
    }

    public static void ApplyExtendedBodyPr(XElement bodyPr, DrawingTextBodyLayoutOptions? layout)
    {
        if (layout is null || !layout.HasAny) return;
        if (layout.TextRotationDegreesValue.HasValue)
        {
            int rot = (int)Math.Round(layout.TextRotationDegreesValue.Value * 60000.0);
            bodyPr.SetAttributeValue("rot", rot.ToString(CultureInfo.InvariantCulture));
        }

        if (layout.ColumnCountValue.HasValue)
        {
            bodyPr.SetAttributeValue("numCol", layout.ColumnCountValue.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (layout.ColumnSpacingInchesValue.HasValue)
        {
            bodyPr.SetAttributeValue("spcCol", OoxmlUnits.InchesToEmu(layout.ColumnSpacingInchesValue.Value).ToString(CultureInfo.InvariantCulture));
        }

        if (layout.FromWordArtValue.HasValue)
        {
            bodyPr.SetAttributeValue("fromWordArt", layout.FromWordArtValue.Value ? "1" : "0");
        }

        if (layout.UprightValue.HasValue)
        {
            bodyPr.SetAttributeValue("upright", layout.UprightValue.Value ? "1" : "0");
        }
    }

    public static void AppendTabStopList(XElement pPr, IReadOnlyList<DrawingTabStop>? tabStops)
    {
        if (tabStops is null || tabStops.Count == 0) return;

        var tabLst = new XElement(A + "tabLst");
        int count = Math.Min(32, tabStops.Count);
        for (int i = 0; i < count; i++)
        {
            DrawingTabStop tab = tabStops[i];
            tabLst.Add(new XElement(A + "tab",
                new XAttribute("pos", OoxmlUnits.InchesToEmu(Math.Max(0.0, tab.PositionInches)).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("algn", ToTabAlignmentString(tab.Alignment))));
        }

        XElement? afterTab = pPr.Element(A + "defRPr") ?? pPr.Element(A + "extLst");
        if (afterTab is not null) afterTab.AddBeforeSelf(tabLst);
        else pPr.Add(tabLst);
    }

    public static void ApplyExtendedRunPr(XElement rPr, DrawingRunExtraFormatting? extra)
    {
        if (extra is null || !extra.HasAny) return;

        if (extra.Capitalization.HasValue)
        {
            rPr.SetAttributeValue("cap", extra.Capitalization.Value switch
            {
                DrawingTextCaps.All => "all",
                DrawingTextCaps.Small => "small",
                _ => "none"
            });
        }

        if (extra.CharacterSpacingPt.HasValue)
        {
            int spc = OoxmlUnits.PointsToHundredthPoints(extra.CharacterSpacingPt.Value);
            rPr.SetAttributeValue("spc", spc.ToString(CultureInfo.InvariantCulture));
        }

        // Strict CT_TextCharacterProperties order: ln, fill, effectLst, highlight, uLn/uLnTx, uFill/uFillTx, latin, ea, cs...
        XElement? insertBefore = rPr.Element(A + "latin")
            ?? rPr.Element(A + "ea")
            ?? rPr.Element(A + "cs")
            ?? rPr.Element(A + "sym")
            ?? rPr.Element(A + "hlinkClick")
            ?? rPr.Element(A + "hlinkMouseOver")
            ?? rPr.Element(A + "rtl")
            ?? rPr.Element(A + "extLst");

        void InsertOrdered(XElement el)
        {
            if (insertBefore is not null) insertBefore.AddBeforeSelf(el);
            else rPr.Add(el);
        }

        if (!string.IsNullOrEmpty(extra.HighlightColorHex))
        {
            InsertOrdered(new XElement(A + "highlight",
                new XElement(A + "srgbClr", new XAttribute("val", extra.HighlightColorHex))));
        }

        if (!string.IsNullOrEmpty(extra.UnderlineLineColorHex))
        {
            if (rPr.Attribute("u") is null) rPr.SetAttributeValue("u", "sng");
            var uLn = new XElement(A + "uLn");
            if (extra.UnderlineLineWidthPt.HasValue)
                uLn.Add(new XAttribute("w", OoxmlUnits.PointsToEmu(extra.UnderlineLineWidthPt.Value).ToString(CultureInfo.InvariantCulture)));
            uLn.Add(new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", extra.UnderlineLineColorHex))));
            InsertOrdered(uLn);
        }

        if (!string.IsNullOrEmpty(extra.UnderlineFillColorHex))
        {
            if (rPr.Attribute("u") is null) rPr.SetAttributeValue("u", "sng");
            InsertOrdered(new XElement(A + "uFill",
                new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", extra.UnderlineFillColorHex)))));
        }
    }

    public static XElement BuildThemeObjectDefaultsElement(DrawingThemeObjectDefaultsOptions opts)
    {
        var objDef = new XElement(A + "objectDefaults");
        if (opts.HasShapeDefault)
        {
            var spPr = new XElement(A + "spPr");
            if (!string.IsNullOrEmpty(opts.ShapeFillHex))
                spPr.Add(new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", opts.ShapeFillHex))));
            if (!string.IsNullOrEmpty(opts.ShapeStrokeHex))
                spPr.Add(new XElement(A + "ln",
                    new XAttribute("w", OoxmlUnits.PointsToEmu(opts.ShapeStrokeWidthPt).ToString(CultureInfo.InvariantCulture)),
                    new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", opts.ShapeStrokeHex)))));
            objDef.Add(new XElement(A + "spDef", spPr, new XElement(A + "bodyPr"), new XElement(A + "lstStyle")));
        }

        if (opts.HasLineDefault)
        {
            var lnSpPr = new XElement(A + "spPr",
                new XElement(A + "ln",
                    new XAttribute("w", OoxmlUnits.PointsToEmu(opts.LineStrokeWidthPt).ToString(CultureInfo.InvariantCulture)),
                    new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", opts.LineStrokeHex!)))));
            objDef.Add(new XElement(A + "lnDef", lnSpPr, new XElement(A + "bodyPr"), new XElement(A + "lstStyle")));
        }

        if (opts.HasTextDefault)
        {
            var lstStyle = new XElement(A + "lstStyle");
            var defRPr = new XElement(A + "defRPr");
            if (opts.TextFontSizePt.HasValue)
                defRPr.Add(new XAttribute("sz", OoxmlUnits.PointsToHundredthPoints(opts.TextFontSizePt.Value).ToString(CultureInfo.InvariantCulture)));
            if (!string.IsNullOrEmpty(opts.TextColorHex))
                defRPr.Add(new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", opts.TextColorHex))));
            lstStyle.Add(new XElement(A + "defPPr", defRPr));
            objDef.Add(new XElement(A + "txDef", new XElement(A + "spPr"), new XElement(A + "bodyPr"), lstStyle));
        }

        return objDef;
    }

    public static XElement BuildExtraColorSchemeListElement(
        IReadOnlyList<DrawingThemeExtraColorScheme> schemes,
        PresentationThemeBuilder baseTheme)
    {
        var list = new XElement(A + "extraClrSchemeLst");
        foreach (DrawingThemeExtraColorScheme scheme in schemes)
        {
            var clrScheme = new XElement(A + "clrScheme", new XAttribute("name", scheme.NameValue));
            foreach (string slot in ThemeSlotOrder)
            {
                string hex = scheme.Slots.TryGetValue(slot, out string? custom)
                    ? custom
                    : ResolveBaseSlotHex(slot, baseTheme);
                clrScheme.Add(new XElement(A + slot, new XElement(A + "srgbClr", new XAttribute("val", hex))));
            }

            var clrMap = new XElement(A + "clrMap",
                new XAttribute("bg1", "lt1"),
                new XAttribute("tx1", "dk1"),
                new XAttribute("bg2", "lt2"),
                new XAttribute("tx2", "dk2"),
                new XAttribute("accent1", "accent1"),
                new XAttribute("accent2", "accent2"),
                new XAttribute("accent3", "accent3"),
                new XAttribute("accent4", "accent4"),
                new XAttribute("accent5", "accent5"),
                new XAttribute("accent6", "accent6"),
                new XAttribute("hlink", "hlink"),
                new XAttribute("folHlink", "folHlink"));

            list.Add(new XElement(A + "extraClrScheme", clrScheme, clrMap));
        }

        return list;
    }

    private static XElement BuildCommonViewPr(int num, int den, long originX, long originY, bool variableScale)
    {
        var cViewPr = new XElement(P + "cViewPr");
        if (variableScale) cViewPr.Add(new XAttribute("varScale", "1"));
        cViewPr.Add(
            new XElement(P + "scale",
                new XElement(A + "sx", new XAttribute("n", num.ToString(CultureInfo.InvariantCulture)), new XAttribute("d", den.ToString(CultureInfo.InvariantCulture))),
                new XElement(A + "sy", new XAttribute("n", num.ToString(CultureInfo.InvariantCulture)), new XAttribute("d", den.ToString(CultureInfo.InvariantCulture)))),
            new XElement(P + "origin",
                new XAttribute("x", originX.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", originY.ToString(CultureInfo.InvariantCulture))));
        return cViewPr;
    }

    private static XElement BuildHfPlaceholder(
        uint id, string name, string phType, string idx,
        double xIn, double yIn, double wIn, double hIn,
        string text, bool isSlideNumField = false)
    {
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        string idStr = id.ToString(CultureInfo.InvariantCulture);
        XElement content = isSlideNumField
            ? new XElement(A + "fld",
                new XAttribute("id", DrawingMlEnumMaps.CreateDeterministicGuid($"hf-sldnum-{idStr}-{clean}")),
                new XAttribute("type", "slidenum"),
                new XElement(A + "rPr", new XAttribute("lang", "en-US"), new XAttribute("sz", "1200")),
                PresentationElementsWriter.BuildTextElement(clean))
            : new XElement(A + "r",
                new XElement(A + "rPr", new XAttribute("lang", "en-US"), new XAttribute("sz", "1200")),
                PresentationElementsWriter.BuildTextElement(clean));

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", name)),
                new XElement(P + "cNvSpPr", new XElement(A + "spLocks", new XAttribute("noGrp", "1"))),
                new XElement(P + "nvPr", new XElement(P + "ph", new XAttribute("type", phType), new XAttribute("idx", idx)))),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off",
                        new XAttribute("x", OoxmlUnits.InchesToEmu(xIn).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("y", OoxmlUnits.InchesToEmu(yIn).ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "ext",
                        new XAttribute("cx", OoxmlUnits.InchesToEmu(wIn).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", OoxmlUnits.InchesToEmu(hIn).ToString(CultureInfo.InvariantCulture)))),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))),
            new XElement(P + "txBody",
                new XElement(A + "bodyPr"),
                new XElement(A + "lstStyle"),
                new XElement(A + "p", content, new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"), new XAttribute("sz", "1200")))));
    }

    internal static string ToViewKindString(PresentationViewKind kind) => kind switch
    {
        PresentationViewKind.SlideMasterView => "sldMasterView",
        PresentationViewKind.NotesView => "notesView",
        PresentationViewKind.HandoutView => "handoutView",
        PresentationViewKind.NotesMasterView => "notesMasterView",
        PresentationViewKind.OutlineView => "outlineView",
        PresentationViewKind.SlideSorterView => "sldSorterView",
        PresentationViewKind.SlideThumbnailView => "sldThumbnailView",
        _ => "sldView"
    };

    internal static string ToSplitterBarString(PresentationSplitterBarState state) => state switch
    {
        PresentationSplitterBarState.Minimized => "minimized",
        PresentationSplitterBarState.Maximized => "maximized",
        _ => "restored"
    };

    internal static string ToPhotoAlbumLayoutString(PhotoAlbumLayout layout) => layout switch
    {
        PhotoAlbumLayout.OnePicture => "1pic",
        PhotoAlbumLayout.TwoPictures => "2pic",
        PhotoAlbumLayout.FourPictures => "4pic",
        PhotoAlbumLayout.OnePictureWithTitle => "1picTitle",
        PhotoAlbumLayout.TwoPicturesWithTitle => "2picTitle",
        PhotoAlbumLayout.FourPicturesWithTitle => "4picTitle",
        _ => "fitToSlide"
    };

    internal static string ToPhotoAlbumFrameString(PhotoAlbumFrameShape frame) => frame switch
    {
        PhotoAlbumFrameShape.Style2 => "frameStyle2",
        PhotoAlbumFrameShape.Style3 => "frameStyle3",
        PhotoAlbumFrameShape.Style4 => "frameStyle4",
        PhotoAlbumFrameShape.Style5 => "frameStyle5",
        PhotoAlbumFrameShape.Style6 => "frameStyle6",
        PhotoAlbumFrameShape.Style7 => "frameStyle7",
        _ => "frameStyle1"
    };

    internal static string ToTileFlipString(DrawingTileFlipMode flip) => flip switch
    {
        DrawingTileFlipMode.Horizontal => "x",
        DrawingTileFlipMode.Vertical => "y",
        DrawingTileFlipMode.HorizontalAndVertical => "xy",
        _ => "none"
    };

    internal static string ToRectAlignmentString(DrawingRectangleAlignment align) => align switch
    {
        DrawingRectangleAlignment.Top => "t",
        DrawingRectangleAlignment.TopRight => "tr",
        DrawingRectangleAlignment.Left => "l",
        DrawingRectangleAlignment.Center => "ctr",
        DrawingRectangleAlignment.Right => "r",
        DrawingRectangleAlignment.BottomLeft => "bl",
        DrawingRectangleAlignment.Bottom => "b",
        DrawingRectangleAlignment.BottomRight => "br",
        _ => "tl"
    };

    internal static string ToCompoundLineString(DrawingCompoundLineKind kind) => kind switch
    {
        DrawingCompoundLineKind.Double => "dbl",
        DrawingCompoundLineKind.ThickThin => "thickThin",
        DrawingCompoundLineKind.ThinThick => "thinThick",
        DrawingCompoundLineKind.Triple => "tri",
        _ => "sng"
    };

    internal static string ToTabAlignmentString(DrawingTabAlignment align) => align switch
    {
        DrawingTabAlignment.Center => "ctr",
        DrawingTabAlignment.Right => "r",
        DrawingTabAlignment.Decimal => "dec",
        _ => "l"
    };

    private static string ResolveBaseSlotHex(string slot, PresentationThemeBuilder baseTheme) => slot switch
    {
        "dk1" => DocumentFluentPalette.TextPrimary,
        "lt1" => "FFFFFF",
        "dk2" => DocumentFluentPalette.TextSecondary,
        "lt2" => baseTheme.BackgroundColorHex,
        "accent1" => baseTheme.PrimaryColorHex,
        "accent2" => baseTheme.AccentColorHex,
        "accent3" => DocumentFluentPalette.SemanticSuccess,
        "accent4" => DocumentFluentPalette.SemanticWarning,
        "accent5" => DocumentFluentPalette.SemanticDanger,
        "accent6" => DocumentFluentPalette.BrandPrimaryDark,
        "hlink" => baseTheme.PrimaryColorHex,
        _ => "7030A0"
    };
}
