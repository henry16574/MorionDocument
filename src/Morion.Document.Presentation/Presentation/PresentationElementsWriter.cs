using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Morion.Document.Media;

namespace Morion.Document.Presentation;

internal static partial class PresentationElementsWriter
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    public static XElement BuildTextBox(
        SlideTextBoxModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter? pkg = null,
        string? slidePart = null,
        int totalSlides = 0)
    {
        string font = model.Style.FontFamilyName ?? theme.BodyFontName;
        PresentationAdvancedWriter.ResolvedActionLink? resolvedClick =
            PresentationAdvancedWriter.ResolveActionLink(model.Style.LinkTarget, pkg, slidePart, totalSlides);
        PresentationAdvancedWriter.ResolvedActionLink? resolvedHover =
            PresentationAdvancedWriter.ResolveActionLink(model.Style.HoverLinkTarget, pkg, slidePart, totalSlides);
        string effectiveColor = (!model.Style.HasExplicitColor && resolvedClick.HasValue)
            ? (theme.SourceTheme?.Colors.Hyperlink ?? theme.PrimaryColorHex)
            : model.Style.TextColorHex;
        bool underline = resolvedClick.HasValue;

        string prst = model.Style.CornerRadiusPtValue is > 0.0 ? "roundRect" : "rect";
        bool isHeading = model.Style.FontFamilyName is not null &&
            string.Equals(model.Style.FontFamilyName, theme.HeadingFontName, StringComparison.OrdinalIgnoreCase) &&
            (!string.Equals(theme.HeadingFontName, theme.BodyFontName, StringComparison.OrdinalIgnoreCase) ||
             (model.Style.IsBold && model.Style.FontSizePtValue >= 22.0));
        var spPr = BuildShapePr(
            model.XInches, model.YInches, model.WInches, model.HInches,
            prst, model.Style.FillColorHex, model.Style.BorderColorHex, model.Style.BorderWidthPtValue,
            model.Style.CornerRadiusPtValue,
            theme,
            SchemeColorHint.Surface,
            SchemeColorHint.General,
            rotationDegrees: model.Style.RotationDegrees,
            flipH: model.Style.FlipHorizontalValue,
            flipV: model.Style.FlipVerticalValue);

        string anchor = model.Style.VAlignment switch
        {
            VerticalAlignment.Middle => "ctr",
            VerticalAlignment.Bottom => "b",
            _ => "t"
        };

        string[] lines = OoxmlXmlSecurity.StripInvalidXmlChars(model.Text)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        XElement bodyPr = BuildBodyPr(
            anchor,
            model.Style.HorizontalPaddingInches,
            model.Style.VerticalPaddingInches,
            model.Style.AutoFitEnabled,
            lines,
            model.WInches,
            model.HInches,
            model.Style.FontSizePtValue,
            model.Style.LineSpacingMultiple ?? 1.24,
            model.Style.SpaceAfterPtValue ?? 0.0,
            model.Style.IsBold,
            autoFitModeOverride: model.Style.AutoFitModeOverride,
            verticalText: model.Style.VerticalTextDirection,
            wordArtWarpPreset: model.Style.WordArtWarpPresetValue);
        PresentationCompletenessXmlWriter.ApplyExtendedBodyPr(bodyPr, model.Style.BodyLayoutOptions);
        PresentationCompletenessXmlWriter.ApplyExtendedEffects(spPr, model.Style.ExtendedEffectsOptions);

        var txBody = new XElement(P + "txBody", bodyPr, new XElement(A + "lstStyle"));
        string algn = ToDrawAlignment(model.Style.Alignment);
        string sz = OoxmlUnits.PointsToHundredthPoints(model.Style.FontSizePtValue).ToString(CultureInfo.InvariantCulture);

        foreach (string line in lines)
        {
            string lang = PresentationTypographyHelper.ResolveLanguageTag(line, model.Style.LanguageCode);
            var pPr = new XElement(A + "pPr",
                new XAttribute("algn", algn),
                new XAttribute("eaLnBrk", "1"),
                new XAttribute("hangingPunct", "1"));
            if (model.Style.OutlineLevel > 0)
            {
                pPr.Add(new XAttribute("lvl", model.Style.OutlineLevel.ToString(CultureInfo.InvariantCulture)));
                pPr.Add(new XAttribute("marL", (274320L * model.Style.OutlineLevel).ToString(CultureInfo.InvariantCulture)));
            }

            if (model.Style.IsRightToLeft)
            {
                pPr.Add(new XAttribute("rtl", "1"));
            }

            if (model.Style.LineSpacingMultiple.HasValue)
            {
                int pct = (int)Math.Round(model.Style.LineSpacingMultiple.Value * 100000.0);
                pPr.Add(new XElement(A + "lnSpc", new XElement(A + "spcPct", new XAttribute("val", pct.ToString(CultureInfo.InvariantCulture)))));
            }

            if (model.Style.SpaceAfterPtValue.HasValue && model.Style.SpaceAfterPtValue.Value > 0.0)
            {
                string spcAft = OoxmlUnits.PointsToHundredthPoints(model.Style.SpaceAfterPtValue.Value).ToString(CultureInfo.InvariantCulture);
                pPr.Add(new XElement(A + "spcAft", new XElement(A + "spcPts", new XAttribute("val", spcAft))));
            }

            PresentationCompletenessXmlWriter.AppendTabStopList(pPr, model.Style.TabStops);

            var rPr = BuildRunPr(
                sz, model.Style.IsBold, model.Style.IsItalic, effectiveColor, font, theme.EastAsiaFontName,
                underline: underline, lang: lang, theme: theme,
                colorHint: resolvedClick.HasValue ? SchemeColorHint.Hyperlink : SchemeColorHint.Text,
                isHeading: isHeading,
                strikethrough: model.Style.IsStrikethrough,
                doubleStrikethrough: model.Style.IsDoubleStrikethrough,
                baselinePermille: model.Style.BaselinePermilleValue,
                clickLink: resolvedClick,
                hoverLink: resolvedHover);
            PresentationCompletenessXmlWriter.ApplyExtendedRunPr(rPr, model.Style.RunExtraFormatting);

            txBody.Add(new XElement(A + "p",
                pPr,
                new XElement(A + "r", rPr, BuildTextElement(line)),
                new XElement(A + "endParaRPr", new XAttribute("lang", lang), new XAttribute("sz", sz))));
        }

        var cNvPr = new XElement(P + "cNvPr",
            new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("name", $"TextBox {shapeId}"));
        if (!string.IsNullOrWhiteSpace(model.Style.AltTextValue))
        {
            cNvPr.Add(new XAttribute("descr", OoxmlXmlSecurity.StripInvalidXmlChars(model.Style.AltTextValue)));
        }

        if (resolvedClick.HasValue) cNvPr.Add(PresentationAdvancedWriter.BuildHlinkClick(resolvedClick.Value));
        if (resolvedHover.HasValue) cNvPr.Add(PresentationAdvancedWriter.BuildHlinkHover(resolvedHover.Value));

        var cNvSpPr = new XElement(P + "cNvSpPr", new XAttribute("txBox", "1"));
        if (model.Style.LocksOptions is { HasAny: true } tbLocks)
        {
            cNvSpPr.Add(PresentationCompletenessXmlWriter.BuildLocksElement("spLocks", tbLocks));
        }

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                cNvPr,
                cNvSpPr,
                new XElement(P + "nvPr")),
            spPr,
            txBody);
    }

    public static XElement BuildBullets(
        SlideBulletsModel model,
        uint shapeId,
        PresentationThemeBuilder theme)
    {
        string prst = model.Style.CornerRadiusPtValue is > 0.0 ? "roundRect" : "rect";
        var spPr = BuildShapePr(
            model.XInches, model.YInches, model.WInches, model.HInches,
            prst, model.Style.FillColorHex, model.Style.BorderColorHex, model.Style.BorderWidthPtValue,
            model.Style.CornerRadiusPtValue,
            theme,
            SchemeColorHint.Surface,
            SchemeColorHint.General);

        XElement bodyPr = BuildBodyPr(
            "t",
            model.Style.HorizontalPaddingInches,
            model.Style.VerticalPaddingInches,
            model.Style.AutoFitEnabled,
            model.Items,
            Math.Max(0.4, model.WInches - 0.30),
            model.HInches,
            model.Style.FontSizePtValue,
            model.Style.LineSpacingMultiple,
            model.Style.SpaceAfterPtValue,
            isBold: false,
            autoFitModeOverride: model.Style.AutoFitModeOverride);

        var txBody = new XElement(P + "txBody", bodyPr, new XElement(A + "lstStyle"));
        string sz = OoxmlUnits.PointsToHundredthPoints(model.Style.FontSizePtValue).ToString(CultureInfo.InvariantCulture);
        string spcAft = OoxmlUnits.PointsToHundredthPoints(model.Style.SpaceAfterPtValue).ToString(CultureInfo.InvariantCulture);
        int lnSpcPct = (int)Math.Round(model.Style.LineSpacingMultiple * 100000.0);
        string bulletColor = model.Style.BulletColorHex ?? theme.PrimaryColorHex;

        if (model.Items.Count == 0)
        {
            txBody.Add(new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"))));
        }
        else
        {
            for (int i = 0; i < model.Items.Count; i++)
            {
                string clean = OoxmlXmlSecurity.StripInvalidXmlChars(model.Items[i]);
                string lang = PresentationTypographyHelper.ResolveLanguageTag(clean);
                int lvl = model.Style.ItemLevels is not null && i < model.Style.ItemLevels.Count
                    ? model.Style.ItemLevels[i]
                    : 0;
                long marL = 274320L * (lvl + 1);

                var pPr = new XElement(A + "pPr",
                    new XAttribute("marL", marL.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("indent", "-274320"),
                    new XAttribute("eaLnBrk", "1"),
                    new XAttribute("hangingPunct", "1"));
                if (lvl > 0) pPr.Add(new XAttribute("lvl", lvl.ToString(CultureInfo.InvariantCulture)));
                if (model.Style.IsRightToLeft) pPr.Add(new XAttribute("rtl", "1"));

                pPr.Add(new XElement(A + "lnSpc", new XElement(A + "spcPct", new XAttribute("val", lnSpcPct.ToString(CultureInfo.InvariantCulture)))));
                pPr.Add(new XElement(A + "spcAft", new XElement(A + "spcPts", new XAttribute("val", spcAft))));
                pPr.Add(new XElement(A + "buClr", PresentationSchemeColorHelper.BuildColorElement(bulletColor, theme, SchemeColorHint.Accent)));
                if (!string.IsNullOrEmpty(model.Style.AutoNumberScheme))
                {
                    var autoNum = new XElement(A + "buAutoNum", new XAttribute("type", OoxmlXmlSecurity.StripInvalidXmlChars(model.Style.AutoNumberScheme)));
                    if (model.Style.AutoNumberStartAt > 1)
                    {
                        autoNum.Add(new XAttribute("startAt", model.Style.AutoNumberStartAt.ToString(CultureInfo.InvariantCulture)));
                    }

                    pPr.Add(autoNum);
                }
                else
                {
                    string safeBullet = OoxmlXmlSecurity.StripInvalidXmlChars(model.Style.BulletChar);
                    if (safeBullet.Length == 0) safeBullet = "\u2022";
                    pPr.Add(new XElement(A + "buChar", new XAttribute("char", safeBullet)));
                }

                var rPr = BuildRunPr(sz, false, false, model.Style.TextColorHex, theme.BodyFontName, theme.EastAsiaFontName, lang: lang, theme: theme, colorHint: SchemeColorHint.Text);
                txBody.Add(new XElement(A + "p",
                    pPr,
                    new XElement(A + "r", rPr, BuildTextElement(clean)),
                    new XElement(A + "endParaRPr", new XAttribute("lang", lang), new XAttribute("sz", sz))));
            }
        }

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", $"Bullets {shapeId}")),
                new XElement(P + "cNvSpPr", new XAttribute("txBox", "1")),
                new XElement(P + "nvPr")),
            spPr,
            txBody);
    }

    public static XElement BuildShape(
        SlideShapeModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter? pkg = null,
        string? slidePart = null,
        int totalSlides = 0,
        int mediaCounterSeed = 0)
    {
        int localMedia = mediaCounterSeed;
        return BuildShape(model, shapeId, theme, pkg, slidePart, totalSlides, ref localMedia);
    }

    public static XElement BuildShape(
        SlideShapeModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter? pkg,
        string? slidePart,
        int totalSlides,
        ref int mediaCounter)
    {
        PresentationAdvancedWriter.ResolvedActionLink? resolvedClick =
            PresentationAdvancedWriter.ResolveActionLink(model.Style.LinkTarget, pkg, slidePart, totalSlides);
        PresentationAdvancedWriter.ResolvedActionLink? resolvedHover =
            PresentationAdvancedWriter.ResolveActionLink(model.Style.HoverLinkTarget, pkg, slidePart, totalSlides);

        string prst = !string.IsNullOrEmpty(model.Style.CustomPresetNameValue)
            ? model.Style.CustomPresetNameValue
            : model.Kind switch
            {
                ShapeKind.RoundedRectangle => "roundRect",
                ShapeKind.Ellipse => "ellipse",
                ShapeKind.Triangle => "triangle",
                ShapeKind.RightArrow => "rightArrow",
                ShapeKind.Diamond => "diamond",
                ShapeKind.Star5 => "star5",
                ShapeKind.Line => "line",
                _ => "rect"
            };

        bool isLine = model.Kind == ShapeKind.Line || string.Equals(prst, "line", StringComparison.Ordinal) || string.Equals(prst, "lineInv", StringComparison.Ordinal);
        string? fill = (isLine || model.Style.ExplicitNoFill) ? null : model.Style.FillColorHex;
        string? border = isLine
            ? (model.Style.BorderColorHex ?? model.Style.FillColorHex)
            : model.Style.BorderColorHex;

        string? imageFillRelId = null;
        string? imageFillSvgRelId = null;
        if (!isLine && model.Style.ImageFillBytes is { } fillImgBytes && pkg is not null && !string.IsNullOrEmpty(slidePart))
        {
            OoxmlImageInfo fillInfo = OoxmlImageHelper.Inspect(fillImgBytes);
            mediaCounter++;
            if (fillInfo.Format == OoxmlImageFormat.Svg)
            {
                byte[] pngFallback = DrawingMlBlipHelper.BuildSvgFallbackPng(fillImgBytes, fillInfo.WidthPx, fillInfo.HeightPx);
                string pngPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.png");
                pkg.AddBinaryPart(pngPath, pngFallback, "png", "image/png");
                imageFillRelId = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.png"));

                string svgPath = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.svg");
                pkg.AddBinaryPart(svgPath, fillImgBytes, fillInfo.Extension, fillInfo.ContentType);
                imageFillSvgRelId = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.svg"));
            }
            else
            {
                string path = string.Create(CultureInfo.InvariantCulture, $"ppt/media/image{mediaCounter}.{fillInfo.Extension}");
                pkg.AddBinaryPart(path, fillImgBytes, fillInfo.Extension, fillInfo.ContentType);
                imageFillRelId = pkg.AddRelationship(slidePart, RelImage, string.Create(CultureInfo.InvariantCulture, $"../media/image{mediaCounter}.{fillInfo.Extension}"));
            }
        }

        SchemeColorHint shapeFillHint = string.IsNullOrEmpty(border) ? SchemeColorHint.Accent : SchemeColorHint.Surface;
        var spPr = BuildShapePr(
            model.XInches, model.YInches, model.WInches, model.HInches,
            prst, fill, border, model.Style.BorderWidthPtValue,
            prst == "roundRect" ? model.Style.CornerRadiusPtValue : null,
            theme,
            shapeFillHint,
            SchemeColorHint.General,
            rotationDegrees: model.Style.RotationDegrees,
            flipH: model.Style.FlipHorizontalValue,
            flipV: model.Style.FlipVerticalValue,
            customGeometry: model.Style.CustomGeometryBuilder,
            gradientFill: isLine ? null : model.Style.GradientFillSpec,
            patternFill: isLine ? null : model.Style.PatternFillSpec,
            imageFillRelId: imageFillRelId,
            lineSpec: model.Style.LineSpec,
            effects: model.Style.ShapeEffects,
            threeD: model.Style.ThreeDOptions,
            imageFillTile: model.Style.ImageFillTileOptions,
            imageFillColorTransforms: model.Style.ImageFillColorTransforms,
            extendedEffects: model.Style.ExtendedEffectsOptions,
            imageFillSvgRelId: imageFillSvgRelId);

        string[]? textLines = string.IsNullOrEmpty(model.Style.TextValue)
            ? null
            : OoxmlXmlSecurity.StripInvalidXmlChars(model.Style.TextValue)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');

        XElement bodyPr = textLines is not null
            ? BuildBodyPr("ctr", 0.08, 0.04, model.Style.AutoFitEnabled, textLines, model.WInches, model.HInches, model.Style.FontSizePtValue, 1.18, 0.0, model.Style.IsBold, rtlColZero: true, autoFitModeOverride: model.Style.AutoFitModeOverride, wordArtWarpPreset: model.Style.WordArtWarpPresetValue)
            : new XElement(A + "bodyPr", new XAttribute("wrap", "square"), new XAttribute("rtlCol", "0"), new XAttribute("anchor", "ctr"));
        PresentationCompletenessXmlWriter.ApplyExtendedBodyPr(bodyPr, model.Style.BodyLayoutOptions);

        var txBody = new XElement(P + "txBody", bodyPr, new XElement(A + "lstStyle"));
        if (textLines is not null)
        {
            string sz = OoxmlUnits.PointsToHundredthPoints(model.Style.FontSizePtValue).ToString(CultureInfo.InvariantCulture);
            string algn = ToDrawAlignment(model.Style.TextAlign);
            foreach (string line in textLines)
            {
                string lang = PresentationTypographyHelper.ResolveLanguageTag(line);
                var rPr = BuildRunPr(
                    sz, model.Style.IsBold, false, model.Style.TextColorHex, theme.BodyFontName, theme.EastAsiaFontName,
                    lang: lang, theme: theme, colorHint: SchemeColorHint.Text,
                    clickLink: resolvedClick, hoverLink: resolvedHover);
                txBody.Add(new XElement(A + "p",
                    new XElement(A + "pPr",
                        new XAttribute("algn", algn),
                        new XAttribute("eaLnBrk", "1"),
                        new XAttribute("hangingPunct", "1")),
                    new XElement(A + "r", rPr, BuildTextElement(line)),
                    new XElement(A + "endParaRPr", new XAttribute("lang", lang), new XAttribute("sz", sz))));
            }
        }
        else
        {
            txBody.Add(new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"))));
        }

        var cNvPr = new XElement(P + "cNvPr",
            new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("name", $"Shape {shapeId}"));
        if (!string.IsNullOrWhiteSpace(model.Style.AltTextValue))
        {
            cNvPr.Add(new XAttribute("descr", OoxmlXmlSecurity.StripInvalidXmlChars(model.Style.AltTextValue)));
        }

        if (resolvedClick.HasValue) cNvPr.Add(PresentationAdvancedWriter.BuildHlinkClick(resolvedClick.Value));
        if (resolvedHover.HasValue) cNvPr.Add(PresentationAdvancedWriter.BuildHlinkHover(resolvedHover.Value));

        var cNvSpPr = new XElement(P + "cNvSpPr");
        if (model.Style.LocksOptions is { HasAny: true } shLocks)
        {
            cNvSpPr.Add(PresentationCompletenessXmlWriter.BuildLocksElement("spLocks", shLocks));
        }

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                cNvPr,
                cNvSpPr,
                new XElement(P + "nvPr")),
            spPr,
            txBody);
    }

    public static XElement BuildPicture(
        SlideImageModel model,
        string imageRelId,
        uint shapeId,
        DocumentImageEffectOptions? resolvedEffects = null,
        bool rasterProcessed = false,
        string? svgRelId = null)
    {
        double maxW = OoxmlUnits.InchesToEmu(model.MaxWInches);
        double maxH = OoxmlUnits.InchesToEmu(model.MaxHInches);
        double ratio = Math.Min(maxW / Math.Max(1, model.Info.WidthPx), maxH / Math.Max(1, model.Info.HeightPx));
        long cx = Math.Max(91440L, (long)Math.Round(model.Info.WidthPx * ratio));
        long cy = Math.Max(91440L, (long)Math.Round(model.Info.HeightPx * ratio));
        long x = OoxmlUnits.InchesToEmu(model.XInches);
        long y = OoxmlUnits.InchesToEmu(model.YInches);

        SlideImageOptions? opts = model.Options;
        var xfrm = new XElement(A + "xfrm");
        if (opts is not null)
        {
            if (Math.Abs(opts.RotationDegrees) > 1e-6)
            {
                int rot = (int)Math.Round(opts.RotationDegrees * 60000.0);
                xfrm.Add(new XAttribute("rot", rot.ToString(CultureInfo.InvariantCulture)));
            }

            if (opts.FlipHorizontalValue) xfrm.Add(new XAttribute("flipH", "1"));
            if (opts.FlipVerticalValue) xfrm.Add(new XAttribute("flipV", "1"));
        }

        xfrm.Add(
            new XElement(A + "off", new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)), new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
            new XElement(A + "ext", new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))));

        var blip = new XElement(A + "blip", new XAttribute(R + "embed", imageRelId));
        var spPr = new XElement(P + "spPr",
            xfrm,
            new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));

        if (opts is { BorderColorHex: not null })
        {
            var ln = new XElement(A + "ln",
                new XAttribute("w", OoxmlUnits.PointsToEmu(opts.BorderWidthPtValue).ToString(CultureInfo.InvariantCulture)),
                new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", opts.BorderColorHex))));
            if (opts.BorderDashStyle != DrawingLineDashStyle.Solid)
            {
                ln.Add(new XElement(A + "prstDash", new XAttribute("val", DrawingMlEnumMaps.ToDashString(opts.BorderDashStyle))));
            }

            PresentationCompletenessXmlWriter.ApplyExtendedLineProperties(
                ln, opts.BorderCompoundKind, opts.BorderCustomDashStops, opts.BorderCapStyle, opts.BorderJoinStyle);
            spPr.Add(ln);
        }

        DrawingMlImageEffectWriter.ApplyToBlipAndShapePr(blip, spPr, resolvedEffects, rasterProcessed);
        PresentationCompletenessXmlWriter.ApplyImageColorTransforms(blip, opts?.ColorTransformOptions);
        PresentationCompletenessXmlWriter.ApplyExtendedEffects(spPr, opts?.ExtendedEffectsOptions);
        DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRelId);

        var blipFill = new XElement(P + "blipFill", blip);
        if (opts is not null && (opts.CropLeftPercent.HasValue || opts.CropTopPercent.HasValue || opts.CropRightPercent.HasValue || opts.CropBottomPercent.HasValue))
        {
            var srcRect = new XElement(A + "srcRect");
            if (opts.CropLeftPercent is > 0.0) srcRect.Add(new XAttribute("l", ((int)Math.Round(opts.CropLeftPercent.Value * 1000.0)).ToString(CultureInfo.InvariantCulture)));
            if (opts.CropTopPercent is > 0.0) srcRect.Add(new XAttribute("t", ((int)Math.Round(opts.CropTopPercent.Value * 1000.0)).ToString(CultureInfo.InvariantCulture)));
            if (opts.CropRightPercent is > 0.0) srcRect.Add(new XAttribute("r", ((int)Math.Round(opts.CropRightPercent.Value * 1000.0)).ToString(CultureInfo.InvariantCulture)));
            if (opts.CropBottomPercent is > 0.0) srcRect.Add(new XAttribute("b", ((int)Math.Round(opts.CropBottomPercent.Value * 1000.0)).ToString(CultureInfo.InvariantCulture)));
            blipFill.Add(srcRect);
        }

        blipFill.Add(opts?.TileOptions is { } tileOpts
            ? PresentationCompletenessXmlWriter.BuildTileElement(tileOpts)
            : new XElement(A + "stretch", new XElement(A + "fillRect")));

        var cNvPr = new XElement(P + "cNvPr",
            new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("name", $"Picture {shapeId}"));
        if (!string.IsNullOrWhiteSpace(opts?.AltTextValue))
        {
            cNvPr.Add(new XAttribute("descr", OoxmlXmlSecurity.StripInvalidXmlChars(opts.AltTextValue)));
        }

        XElement picLocksEl = opts?.LocksOptions is { HasAny: true } picLocks
            ? PresentationCompletenessXmlWriter.BuildLocksElement("picLocks", picLocks)
            : new XElement(A + "picLocks", new XAttribute("noChangeAspect", "1"));

        return new XElement(P + "pic",
            new XElement(P + "nvPicPr",
                cNvPr,
                new XElement(P + "cNvPicPr", picLocksEl),
                new XElement(P + "nvPr")),
            blipFill,
            spPr);
    }

    internal static XElement BuildBodyPr(
        string anchor,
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
        bool rtlColZero = false,
        SlideTextAutoFitMode? autoFitModeOverride = null,
        SlideVerticalTextDirection verticalText = SlideVerticalTextDirection.Horizontal,
        string? wordArtWarpPreset = null)
    {
        long hIns = OoxmlUnits.InchesToEmu(Math.Max(0.0, hPadInches));
        long vIns = OoxmlUnits.InchesToEmu(Math.Max(0.0, vPadInches));
        var bodyPr = new XElement(A + "bodyPr",
            new XAttribute("wrap", "square"),
            new XAttribute("lIns", hIns.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("tIns", vIns.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("rIns", hIns.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("bIns", vIns.ToString(CultureInfo.InvariantCulture)));
        if (verticalText != SlideVerticalTextDirection.Horizontal)
        {
            bodyPr.Add(new XAttribute("vert", DrawingMlEnumMaps.ToVerticalTextString(verticalText)));
        }

        if (rtlColZero)
        {
            bodyPr.Add(new XAttribute("rtlCol", "0"));
        }

        bodyPr.Add(new XAttribute("anchor", anchor));

        if (!string.IsNullOrWhiteSpace(wordArtWarpPreset))
        {
            bodyPr.Add(new XElement(A + "prstTxWarp",
                new XAttribute("prst", wordArtWarpPreset),
                new XElement(A + "avLst")));
        }

        if (autoFitModeOverride == SlideTextAutoFitMode.Shape)
        {
            bodyPr.Add(new XElement(A + "spAutoFit"));
        }
        else if (autoFitModeOverride == SlideTextAutoFitMode.None)
        {
            bodyPr.Add(new XElement(A + "noAutofit"));
        }
        else if (autoFitEnabled || autoFitModeOverride == SlideTextAutoFitMode.Normal)
        {
            PresentationTypographyHelper.AutoFitPlan plan = PresentationTypographyHelper.ComputeAutoFit(
                paragraphs, boxWInches, boxHInches, fontSizePt, lineSpacing, spaceAfterPt, isBold,
                hPadInches * 2.0, vPadInches * 2.0);
            var normAutofit = new XElement(A + "normAutofit");
            if (plan.FontScalePermille.HasValue)
            {
                normAutofit.Add(new XAttribute("fontScale", plan.FontScalePermille.Value.ToString(CultureInfo.InvariantCulture)));
            }

            if (plan.LineSpaceReductionPermille.HasValue)
            {
                normAutofit.Add(new XAttribute("lnSpcReduction", plan.LineSpaceReductionPermille.Value.ToString(CultureInfo.InvariantCulture)));
            }

            bodyPr.Add(normAutofit);
        }

        return bodyPr;
    }

    internal static XElement BuildShapePr(
        double xIn,
        double yIn,
        double wIn,
        double hIn,
        string prst,
        string? fillHex,
        string? borderHex,
        double borderWidthPt,
        double? cornerRadiusPt = null,
        PresentationThemeBuilder? theme = null,
        SchemeColorHint fillHint = SchemeColorHint.General,
        SchemeColorHint borderHint = SchemeColorHint.General,
        double rotationDegrees = 0.0,
        bool flipH = false,
        bool flipV = false,
        SlideCustomGeometryBuilder? customGeometry = null,
        SlideGradientFillSpec? gradientFill = null,
        SlidePatternFillSpec? patternFill = null,
        string? imageFillRelId = null,
        SlideShapeLineSpec? lineSpec = null,
        DocumentImageEffectOptions? effects = null,
        SlideShape3DOptions? threeD = null,
        DrawingPictureTileOptions? imageFillTile = null,
        DrawingImageColorTransforms? imageFillColorTransforms = null,
        DrawingExtendedEffectsOptions? extendedEffects = null,
        string? imageFillSvgRelId = null)
    {
        var xfrm = new XElement(A + "xfrm");
        if (Math.Abs(rotationDegrees) > 1e-6)
        {
            int rot = (int)Math.Round(rotationDegrees * 60000.0);
            xfrm.Add(new XAttribute("rot", rot.ToString(CultureInfo.InvariantCulture)));
        }

        if (flipH) xfrm.Add(new XAttribute("flipH", "1"));
        if (flipV) xfrm.Add(new XAttribute("flipV", "1"));
        xfrm.Add(
            new XElement(A + "off",
                new XAttribute("x", OoxmlUnits.InchesToEmu(xIn).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", OoxmlUnits.InchesToEmu(yIn).ToString(CultureInfo.InvariantCulture))),
            new XElement(A + "ext",
                new XAttribute("cx", Math.Max(12700L, OoxmlUnits.InchesToEmu(wIn)).ToString(CultureInfo.InvariantCulture)),
                new XAttribute("cy", Math.Max(12700L, OoxmlUnits.InchesToEmu(hIn)).ToString(CultureInfo.InvariantCulture))));

        XElement geomEl = customGeometry is not null
            ? BuildCustomGeometryElement(customGeometry)
            : BuildPresetGeometryElement(prst, wIn, hIn, cornerRadiusPt);

        var spPr = new XElement(P + "spPr", xfrm, geomEl);

        if (!string.IsNullOrEmpty(imageFillRelId))
        {
            var blip = new XElement(A + "blip", new XAttribute(R + "embed", imageFillRelId));
            PresentationCompletenessXmlWriter.ApplyImageColorTransforms(blip, imageFillColorTransforms);
            DrawingMlBlipHelper.AppendSvgBlipExtension(blip, imageFillSvgRelId);
            spPr.Add(new XElement(A + "blipFill",
                blip,
                imageFillTile is not null
                    ? PresentationCompletenessXmlWriter.BuildTileElement(imageFillTile)
                    : new XElement(A + "stretch", new XElement(A + "fillRect"))));
        }
        else if (gradientFill is not null)
        {
            var gsLst = new XElement(A + "gsLst");
            foreach ((double posPct, string hex) in gradientFill.Stops)
            {
                int pos = Math.Clamp((int)Math.Round(posPct * 1000.0), 0, 100000);
                gsLst.Add(new XElement(A + "gs",
                    new XAttribute("pos", pos.ToString(CultureInfo.InvariantCulture)),
                    new XElement(A + "srgbClr", new XAttribute("val", hex))));
            }

            double deg = double.IsFinite(gradientFill.AngleDegrees) ? gradientFill.AngleDegrees : 0.0;
            double normDeg = ((deg % 360.0) + 360.0) % 360.0;
            int ang = (int)Math.Round(normDeg * 60000.0) % 21600000;
            spPr.Add(new XElement(A + "gradFill",
                gsLst,
                new XElement(A + "lin", new XAttribute("ang", ang.ToString(CultureInfo.InvariantCulture)), new XAttribute("scaled", "1"))));
        }
        else if (patternFill is not null)
        {
            spPr.Add(new XElement(A + "pattFill",
                new XAttribute("prst", OoxmlXmlSecurity.StripInvalidXmlChars(patternFill.PresetPattern)),
                new XElement(A + "fgClr", new XElement(A + "srgbClr", new XAttribute("val", patternFill.ForegroundHex))),
                new XElement(A + "bgClr", new XElement(A + "srgbClr", new XAttribute("val", patternFill.BackgroundHex)))));
        }
        else if (!string.IsNullOrEmpty(fillHex))
        {
            spPr.Add(new XElement(A + "solidFill",
                PresentationSchemeColorHelper.BuildColorElement(fillHex, theme, fillHint)));
        }
        else
        {
            spPr.Add(new XElement(A + "noFill"));
        }

        if (!string.IsNullOrEmpty(borderHex))
        {
            var ln = new XElement(A + "ln",
                new XAttribute("w", OoxmlUnits.PointsToEmu(borderWidthPt).ToString(CultureInfo.InvariantCulture)));
            if (lineSpec is not null)
            {
                ln.Add(new XAttribute("cap", DrawingMlEnumMaps.ToCapString(lineSpec.CapStyle)));
            }

            ln.Add(new XElement(A + "solidFill",
                PresentationSchemeColorHelper.BuildColorElement(borderHex, theme, borderHint)));

            if (lineSpec is not null)
            {
                if (lineSpec.DashStyle != DrawingLineDashStyle.Solid)
                {
                    ln.Add(new XElement(A + "prstDash", new XAttribute("val", DrawingMlEnumMaps.ToDashString(lineSpec.DashStyle))));
                }

                ln.Add(lineSpec.JoinStyle switch
                {
                    DrawingLineJoinStyle.Bevel => new XElement(A + "bevel"),
                    DrawingLineJoinStyle.Miter => new XElement(A + "miter"),
                    _ => new XElement(A + "round")
                });

                if (lineSpec.HeadArrow != DrawingArrowHeadKind.None)
                {
                    ln.Add(new XElement(A + "headEnd",
                        new XAttribute("type", DrawingMlEnumMaps.ToArrowKindString(lineSpec.HeadArrow)),
                        new XAttribute("w", DrawingMlEnumMaps.ToArrowSizeString(lineSpec.HeadArrowWidth)),
                        new XAttribute("len", DrawingMlEnumMaps.ToArrowSizeString(lineSpec.HeadArrowLength))));
                }

                if (lineSpec.TailArrow != DrawingArrowHeadKind.None)
                {
                    ln.Add(new XElement(A + "tailEnd",
                        new XAttribute("type", DrawingMlEnumMaps.ToArrowKindString(lineSpec.TailArrow)),
                        new XAttribute("w", DrawingMlEnumMaps.ToArrowSizeString(lineSpec.TailArrowWidth)),
                        new XAttribute("len", DrawingMlEnumMaps.ToArrowSizeString(lineSpec.TailArrowLength))));
                }

                PresentationCompletenessXmlWriter.ApplyExtendedLineProperties(ln, lineSpec.CompoundKind, lineSpec.CustomDashStops);
            }

            spPr.Add(ln);
        }

        if (effects is { HasAnyEffect: true })
        {
            XElement? effectLst = DrawingMlImageEffectWriter.BuildEffectList(effects.ResolveEffective(), rasterProcessed: false);
            if (effectLst is not null)
            {
                spPr.Add(effectLst);
            }
        }

        PresentationCompletenessXmlWriter.ApplyExtendedEffects(spPr, extendedEffects);

        if (threeD is not null)
        {
            spPr.Add(PresentationExtendedXmlWriter.BuildScene3DElement(threeD));
            spPr.Add(PresentationExtendedXmlWriter.BuildShape3DElement(threeD));
        }

        return spPr;
    }

    private static XElement BuildPresetGeometryElement(string prst, double wIn, double hIn, double? cornerRadiusPt)
    {
        var avLst = new XElement(A + "avLst");
        if (string.Equals(prst, "roundRect", StringComparison.Ordinal))
        {
            int adj = PresentationTypographyHelper.ComputeRoundRectAdj(
                wIn, hIn, cornerRadiusPt ?? PresentationTypographyHelper.DefaultRoundRectCornerRadiusPt);
            avLst.Add(new XElement(A + "gd",
                new XAttribute("name", "adj"),
                new XAttribute("fmla", string.Create(CultureInfo.InvariantCulture, $"val {adj}"))));
        }

        return new XElement(A + "prstGeom", new XAttribute("prst", prst), avLst);
    }

    private static XElement BuildCustomGeometryElement(SlideCustomGeometryBuilder custom)
    {
        var pathEl = new XElement(A + "path",
            new XAttribute("w", custom.WidthUnits.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("h", custom.HeightUnits.ToString(CultureInfo.InvariantCulture)));

        foreach (CustomGeometryCommand cmd in custom.Commands)
        {
            switch (cmd)
            {
                case CustomMoveToCommand mv:
                    pathEl.Add(new XElement(A + "moveTo", BuildPt(mv.X, mv.Y)));
                    break;
                case CustomLineToCommand ln:
                    pathEl.Add(new XElement(A + "lnTo", BuildPt(ln.X, ln.Y)));
                    break;
                case CustomCubicBezierCommand cb:
                    pathEl.Add(new XElement(A + "cubicBezTo", BuildPt(cb.X1, cb.Y1), BuildPt(cb.X2, cb.Y2), BuildPt(cb.X3, cb.Y3)));
                    break;
                case CustomQuadBezierCommand qb:
                    pathEl.Add(new XElement(A + "quadBezTo", BuildPt(qb.X1, qb.Y1), BuildPt(qb.X2, qb.Y2)));
                    break;
                case CustomArcToCommand arc:
                    pathEl.Add(new XElement(A + "arcTo",
                        new XAttribute("wR", arc.WidthRadius.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("hR", arc.HeightRadius.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("stAng", arc.StartAngle60k.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("swAng", arc.SwingAngle60k.ToString(CultureInfo.InvariantCulture))));
                    break;
                case CustomCloseCommand:
                    pathEl.Add(new XElement(A + "close"));
                    break;
            }
        }

        return new XElement(A + "custGeom",
            new XElement(A + "avLst"),
            new XElement(A + "gdLst"),
            new XElement(A + "ahLst"),
            new XElement(A + "cxnLst"),
            new XElement(A + "rect", new XAttribute("l", "l"), new XAttribute("t", "t"), new XAttribute("r", "r"), new XAttribute("b", "b")),
            new XElement(A + "pathLst", pathEl));
    }

    private static XElement BuildPt(long x, long y) =>
        new(A + "pt",
            new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("y", y.ToString(CultureInfo.InvariantCulture)));

    internal static XElement BuildRunPr(
        string sz,
        bool bold,
        bool italic,
        string colorHex,
        string latinFont,
        string eaFont,
        bool underline = false,
        string? hlinkRelId = null,
        bool isSlideJump = false,
        string lang = "en-US",
        PresentationThemeBuilder? theme = null,
        SchemeColorHint colorHint = SchemeColorHint.Text,
        bool isHeading = false,
        bool strikethrough = false,
        bool doubleStrikethrough = false,
        int? baselinePermille = null,
        PresentationAdvancedWriter.ResolvedActionLink? clickLink = null,
        PresentationAdvancedWriter.ResolvedActionLink? hoverLink = null)
    {
        string safeLang = OoxmlXmlSecurity.StripInvalidXmlChars(lang);
        if (string.IsNullOrWhiteSpace(safeLang)) safeLang = "en-US";
        var rPr = new XElement(A + "rPr",
            new XAttribute("lang", safeLang),
            new XAttribute("sz", sz));
        if (bold) rPr.Add(new XAttribute("b", "1"));
        if (italic) rPr.Add(new XAttribute("i", "1"));
        if (underline) rPr.Add(new XAttribute("u", "sng"));
        if (doubleStrikethrough) rPr.Add(new XAttribute("strike", "dblStrike"));
        else if (strikethrough) rPr.Add(new XAttribute("strike", "sngStrike"));
        if (baselinePermille.HasValue && baselinePermille.Value != 0)
        {
            rPr.Add(new XAttribute("baseline", baselinePermille.Value.ToString(CultureInfo.InvariantCulture)));
        }

        (string resolvedLatin, string resolvedEa, string resolvedCs) =
            PresentationSchemeColorHelper.ResolveThemeTypefaces(latinFont, eaFont, theme, isHeading);

        rPr.Add(new XElement(A + "solidFill",
            PresentationSchemeColorHelper.BuildColorElement(colorHex, theme, colorHint)));
        rPr.Add(new XElement(A + "latin", new XAttribute("typeface", OoxmlXmlSecurity.StripInvalidXmlChars(resolvedLatin))));
        rPr.Add(new XElement(A + "ea", new XAttribute("typeface", OoxmlXmlSecurity.StripInvalidXmlChars(resolvedEa))));
        rPr.Add(new XElement(A + "cs", new XAttribute("typeface", OoxmlXmlSecurity.StripInvalidXmlChars(resolvedCs))));

        if (clickLink.HasValue)
        {
            rPr.Add(PresentationAdvancedWriter.BuildHlinkClick(clickLink.Value));
        }
        else if (!string.IsNullOrEmpty(hlinkRelId))
        {
            rPr.Add(PresentationAdvancedWriter.BuildHlinkClick(hlinkRelId, isSlideJump));
        }

        if (hoverLink.HasValue)
        {
            rPr.Add(PresentationAdvancedWriter.BuildHlinkMouseOver(hoverLink.Value));
        }

        return rPr;
    }

    internal static XElement BuildTextElement(string text)
    {
        var t = new XElement(A + "t", text);
        if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
        {
            t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        }

        return t;
    }

    internal static string ToDrawAlignment(TextAlignment alignment) => alignment switch
    {
        TextAlignment.Center => "ctr",
        TextAlignment.Right => "r",
        TextAlignment.Justify => "just",
        _ => "l"
    };
}
