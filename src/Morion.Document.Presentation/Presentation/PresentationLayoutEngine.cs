using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Morion.Document.Media;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

/// <summary>
/// Safe-zone auto-layout engine that renders all 9 semantic slide archetypes (<see cref="SlideLayoutArchetype"/>)
/// with deterministic margins, CJK-aware typography spacing, accurate 8pt rounded corners, and WCAG-verified contrast.
/// </summary>
internal static partial class PresentationLayoutEngine
{
    internal readonly record struct SafeCanvas(
        double SlideW,
        double SlideH,
        double Left,
        double Right,
        double Width,
        double BodyTop,
        double BodyBottom,
        double BodyHeight,
        double FooterTop);

    public static void ApplySemanticSlide(PresentationBuilder pres, ISemanticSlideSpec spec)
    {
        ArgumentNullException.ThrowIfNull(pres);
        ArgumentNullException.ThrowIfNull(spec);

        switch (spec)
        {
            case CoverSlideSpec cover: RenderCover(pres, cover); break;
            case SectionSlideSpec section: RenderSection(pres, section); break;
            case BulletsSlideSpec bullets: RenderBullets(pres, bullets); break;
            case TwoColumnSlideSpec twoCol: RenderTwoColumn(pres, twoCol); break;
            case BentoCardsSlideSpec bento: RenderBentoCards(pres, bento); break;
            case KpiSlideSpec kpi: RenderKpi(pres, kpi); break;
            case TimelineSlideSpec timeline: RenderTimeline(pres, timeline); break;
            case ComparisonTableSlideSpec table: RenderComparisonTable(pres, table); break;
            case ChartSidebarSlideSpec chart: RenderChartSidebar(pres, chart); break;
            case BlankSlideSpec blank: RenderBlank(pres, blank); break;
            default: throw new NotSupportedException($"Unsupported semantic slide spec '{spec.GetType().Name}'.");
        }
    }

    private static void RenderBlank(PresentationBuilder pres, BlankSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        string bgHex = !string.IsNullOrWhiteSpace(spec.BackgroundColorHex) ? spec.BackgroundColorHex! : colors.Canvas;
        pres.AddSlide(s =>
        {
            s.LayoutIndex1Based = Math.Max(1, spec.LayoutIndex1Based);
            if (!string.IsNullOrWhiteSpace(spec.BackgroundColorHex))
            {
                s.BackgroundColor(spec.BackgroundColorHex!);
            }

            ApplyCommonChrome(s, spec, includeFooterAndNum: !string.IsNullOrWhiteSpace(spec.Footer) || spec.ShowSlideNumber == true);

            if (HasImage(spec.ImageBytes, spec.ImagePath))
            {
                double ix = spec.ImageXInches ?? 0.8;
                double iy = spec.ImageYInches ?? 0.8;
                double iw = spec.ImageWidthInches ?? Math.Max(1.0, pres.SlideWidthInches - 1.6);
                double ih = spec.ImageHeightInches ?? Math.Max(1.0, pres.SlideHeightInches - 1.6);
                AddOptionalImage(s, spec.ImageBytes, spec.ImagePath, spec.ImageEffects, bgHex, ix, iy, iw, ih);
            }
        });
    }

    private static void RenderCover(PresentationBuilder pres, CoverSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        bool isDark = pres.AppliedTheme?.IsDark == true;
        string bgStart = !string.IsNullOrWhiteSpace(spec.BackgroundStartHex)
            ? DocumentColor.NormalizeHex(spec.BackgroundStartHex)
            : (isDark ? "163554" : colors.Primary);
        string bgEnd = !string.IsNullOrWhiteSpace(spec.BackgroundEndHex)
            ? DocumentColor.NormalizeHex(spec.BackgroundEndHex)
            : (isDark ? colors.Canvas : colors.PrimaryDark);
        string onBgTitle = DocumentColor.PickContrastingTextColor(bgStart, "1F1F1F", "FFFFFF");
        string onBgSub = onBgTitle == "FFFFFF"
            ? (DocumentColor.GetContrastRatio(bgStart, "E2E8F0") >= 4.6 ? "E2E8F0" : "F8FAFC")
            : (DocumentColor.GetContrastRatio(bgStart, "334155") >= 4.6 ? "334155" : "1F1F1F");
        string accentBar = colors.Accent;

        double slideW = pres.SlideWidthInches;
        double slideH = pres.SlideHeightInches;
        double marginX = slideW >= 11.0 ? 0.72 : 0.55;
        double contentW = slideW - marginX * 2.0;

        pres.AddSlide(s =>
        {
            s.BackgroundGradient(bgStart, bgEnd, 135.0);
            ApplyCommonChrome(s, spec, includeFooterAndNum: false);
            if (spec.ShowSlideNumber.HasValue)
            {
                s.WithSlideNumber(spec.ShowSlideNumber.Value);
            }
            if (!string.IsNullOrWhiteSpace(spec.MetaText) && !string.IsNullOrWhiteSpace(spec.Footer))
            {
                s.WithFooter(spec.Footer!);
            }

            // Left vertical brand accent strip
            s.AddShape(ShapeKind.Rectangle, 0.0, 0.0, 0.22, slideH, sh => sh.Fill(accentBar));

            // Balanced 2-zone cover: Left hero (58%) + Right highlight panel (38%)
            double leftW = contentW * 0.58;
            double gap = 0.42;
            double rightX = marginX + leftW + gap;
            double rightW = Math.Max(2.8, contentW - leftW - gap);
            double cursorY = 1.25;

            if (!string.IsNullOrWhiteSpace(spec.Eyebrow))
            {
                string badgeFill = onBgTitle == "FFFFFF" ? "1E3A5F" : colors.PrimaryTint;
                string badgeFg = DocumentColor.PickContrastingTextColor(badgeFill, colors.PrimaryDark, "FFFFFF");
                double bw = PresentationTypographyHelper.EstimateBadgeWidthInches(spec.Eyebrow!, 12.0, 1.1, leftW);
                s.AddBadge(spec.Eyebrow!, marginX, cursorY, bw, 0.38, badgeFill, badgeFg);
                cursorY += 0.58;
            }
            else
            {
                s.AddShape(ShapeKind.RoundedRectangle, marginX, cursorY, 1.25, 0.08, sh => sh.Fill(accentBar).CornerRadiusPt(3.0));
                cursorY += 0.28;
            }

            double titlePt = spec.Title.Length > 34 ? 34.0 : 40.0;
            double titleH = Math.Clamp(
                PresentationTypographyHelper.EstimateTextHeightInches(spec.Title, leftW, titlePt, 1.16, 0.0, isBold: true, horizontalPaddingInches: 0.12, verticalPaddingInches: 0.06),
                0.95, 2.35);
            s.AddTextBox(spec.Title, marginX, cursorY, leftW, titleH, tb =>
                tb.FontFamily(pres.Theme.HeadingFontName).FontSize(titlePt).Bold().Color(onBgTitle).LineSpacing(1.16).PaddingInches(0.04, 0.02));
            cursorY += titleH + 0.24;

            if (!string.IsNullOrWhiteSpace(spec.Subtitle))
            {
                double subH = Math.Clamp(
                    PresentationTypographyHelper.EstimateTextHeightInches(spec.Subtitle!, leftW, 18.0, 1.28, 0.0, isBold: false, horizontalPaddingInches: 0.12, verticalPaddingInches: 0.06),
                    0.60, 1.75);
                s.AddTextBox(spec.Subtitle!, marginX, cursorY, leftW, subH, tb =>
                    tb.FontFamily(pres.Theme.BodyFontName).FontSize(18.0).Color(onBgSub).LineSpacing(1.28).PaddingInches(0.04, 0.02));
            }

            string? metaLine = !string.IsNullOrWhiteSpace(spec.MetaText) ? spec.MetaText : spec.Footer;
            if (!string.IsNullOrWhiteSpace(metaLine))
            {
                s.AddTextBox(metaLine!, marginX, slideH - 0.85, leftW, 0.42, tb =>
                    tb.FontFamily(pres.Theme.BodyFontName).FontSize(12.0).Color(onBgSub).PaddingInches(0.04, 0.02));
            }

            // Right-side balanced hero highlight panel (ensures cover right half is never dead void)
            string panelFill = onBgTitle == "FFFFFF" ? "16263D" : colors.Card;
            string panelBorder = onBgTitle == "FFFFFF" ? "334E68" : colors.StrokeSubtle;
            string tileFill = onBgTitle == "FFFFFF" ? "1F3450" : colors.Subtle;
            string tileBorder = onBgTitle == "FFFFFF" ? "3B5A7A" : colors.StrokeSubtle;
            string panelTitleFg = DocumentColor.GetContrastRatio(tileFill, colors.Primary) >= 4.5
                ? colors.Primary
                : DocumentColor.PickContrastingTextColor(tileFill, "1F1F1F", "FFFFFF");
            string panelBodyFg = DocumentColor.GetContrastRatio(tileFill, "CBD5E1") >= 4.5 && onBgTitle == "FFFFFF"
                ? "E2E8F0"
                : DocumentColor.PickContrastingTextColor(tileFill, colors.TextSecondary, "E2E8F0");
            if (DocumentColor.GetContrastRatio(tileFill, panelBodyFg) < 4.5)
            {
                panelBodyFg = DocumentColor.PickContrastingTextColor(tileFill, "1F1F1F", "FFFFFF");
            }
            double panelY = 1.15;
            double panelH = slideH - 2.10;

            s.AddShape(ShapeKind.RoundedRectangle, rightX, panelY, rightW, panelH, sh =>
                sh.Fill(panelFill).Border(panelBorder, 1.0).CornerRadiusPt(10.0));
            s.AddShape(ShapeKind.RoundedRectangle, rightX + 0.20, panelY + 0.20, rightW - 0.40, 0.07, sh =>
                sh.Fill(accentBar).CornerRadiusPt(3.0));

            bool hasHeroImg = HasImage(spec.ImageBytes, spec.ImagePath);
            if (hasHeroImg && (spec.Highlights is null || spec.Highlights.Count == 0))
            {
                AddOptionalImage(s, spec.ImageBytes, spec.ImagePath, spec.ImageEffects, panelFill,
                    rightX + 0.24, panelY + 0.42, rightW - 0.48, panelH - 0.64);
                return;
            }

            double itemStartY = panelY + 0.44;
            double availH = panelH - 0.64;
            if (hasHeroImg)
            {
                double heroImgH = Math.Clamp(availH * 0.42, 1.2, 2.3);
                AddOptionalImage(s, spec.ImageBytes, spec.ImagePath, spec.ImageEffects, panelFill,
                    rightX + 0.22, itemStartY, rightW - 0.44, heroImgH);
                itemStartY += heroImgH + 0.16;
                availH = Math.Max(0.8, (panelY + panelH - 0.20) - itemStartY);
            }

            List<CoverHighlightItem> items = spec.Highlights is { Count: > 0 }
                ? spec.Highlights.Take(hasHeroImg ? 2 : 4).ToList()
                : BuildDefaultCoverHighlights(pres, spec);

            double itemGap = 0.18;
            double itemH = (availH - itemGap * (items.Count - 1)) / Math.Max(1, items.Count);

            for (int i = 0; i < items.Count; i++)
            {
                CoverHighlightItem hi = items[i];
                double iy = itemStartY + i * (itemH + itemGap);
                s.AddShape(ShapeKind.RoundedRectangle, rightX + 0.20, iy, rightW - 0.40, itemH, sh =>
                    sh.Fill(tileFill).Border(tileBorder, 0.75).CornerRadiusPt(8.0));

                double innerX = rightX + 0.36;
                double innerW = rightW - 0.72;
                bool showDetail = !string.IsNullOrWhiteSpace(hi.Detail) && itemH >= 1.20;
                s.AddTextBox(hi.Label, innerX, iy + 0.12, innerW, 0.26, tb =>
                    tb.FontSize(12.0).Bold().Color(panelBodyFg).PaddingInches(0.02, 0.01));
                double valH = Math.Max(0.36, itemH - (showDetail ? 0.88 : 0.52));
                s.AddTextBox(hi.Value, innerX, iy + 0.42, innerW, valH, tb =>
                    tb.FontSize(items.Count <= 3 ? 20.0 : 17.0).Bold().Color(panelTitleFg).PaddingInches(0.02, 0.01));
                if (showDetail)
                {
                    s.AddTextBox(hi.Detail!, innerX, iy + itemH - 0.40, innerW, 0.30, tb =>
                        tb.FontSize(12.0).Color(panelBodyFg).PaddingInches(0.02, 0.01));
                }
            }
        });
    }

    private static void RenderSection(PresentationBuilder pres, SectionSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        bool isDark = pres.AppliedTheme?.IsDark == true;
        string bgStart = isDark ? "163554" : colors.Primary;
        string bgEnd = isDark ? colors.Canvas : colors.PrimaryDark;
        string fg = DocumentColor.PickContrastingTextColor(bgStart, "1F1F1F", "FFFFFF");
        string subFg = fg == "FFFFFF"
            ? (DocumentColor.GetContrastRatio(bgStart, "E2E8F0") >= 4.6 ? "E2E8F0" : "F8FAFC")
            : (DocumentColor.GetContrastRatio(bgStart, "334155") >= 4.6 ? "334155" : "1F1F1F");
        double slideW = pres.SlideWidthInches;
        double slideH = pres.SlideHeightInches;
        double marginX = slideW >= 11.0 ? 0.90 : 0.65;
        double contentW = slideW - marginX * 2.0;

        pres.AddSlide(s =>
        {
            s.BackgroundGradient(bgStart, bgEnd, 135.0);
            ApplyCommonChrome(s, spec, includeFooterAndNum: !string.IsNullOrWhiteSpace(spec.Footer) || spec.ShowSlideNumber.HasValue);

            s.AddShape(ShapeKind.Rectangle, 0.0, 0.0, 0.22, slideH, sh => sh.Fill(colors.Accent));

            double y = slideH * 0.30;
            if (!string.IsNullOrWhiteSpace(spec.SectionLabel))
            {
                string pillFill = fg == "FFFFFF" ? "1E3A5F" : colors.PrimaryTint;
                string pillFg = DocumentColor.PickContrastingTextColor(pillFill, colors.PrimaryDark, "FFFFFF");
                double bw = PresentationTypographyHelper.EstimateBadgeWidthInches(spec.SectionLabel!, 12.0, 1.0, 3.6);
                s.AddBadge(spec.SectionLabel!, marginX, y - 0.56, bw, 0.38, pillFill, pillFg);
            }

            bool hasSecImg = HasImage(spec.ImageBytes, spec.ImagePath);
            double textW = hasSecImg ? contentW * 0.56 : contentW;

            s.AddShape(ShapeKind.RoundedRectangle, marginX, y, 1.4, 0.08, sh => sh.Fill(colors.Accent).CornerRadiusPt(3.0));
            s.AddTextBox(spec.Title, marginX, y + 0.26, textW, 1.35, tb =>
                tb.FontFamily(pres.Theme.HeadingFontName).FontSize(36.0).Bold().Color(fg).PaddingInches(0.04, 0.02));

            if (!string.IsNullOrWhiteSpace(spec.Subtitle))
            {
                s.AddTextBox(spec.Subtitle!, marginX, y + 1.68, hasSecImg ? textW : contentW * 0.85, 1.0, tb =>
                    tb.FontFamily(pres.Theme.BodyFontName).FontSize(18.0).Color(subFg).LineSpacing(1.28).PaddingInches(0.04, 0.02));
            }

            if (hasSecImg)
            {
                double imgX = marginX + contentW * 0.60;
                double imgW = contentW * 0.38;
                AddOptionalImage(s, spec.ImageBytes, spec.ImagePath, spec.ImageEffects, bgStart,
                    imgX, slideH * 0.20, imgW, slideH * 0.60);
            }
        });
    }

    private static void RenderBullets(PresentationBuilder pres, BulletsSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        pres.AddSlide(s =>
        {
            SafeCanvas canvas = SetupHeaderAndCanvas(pres, s, spec.Title, spec.Lead);
            ApplyCommonChrome(s, spec, includeFooterAndNum: true);

            bool hasCallout = !string.IsNullOrWhiteSpace(spec.CalloutTitle) || !string.IsNullOrWhiteSpace(spec.CalloutBody);
            bool hasSideImage = HasImage(spec.ImageBytes, spec.ImagePath);
            double bulletsW = (hasCallout || hasSideImage) ? canvas.Width * 0.62 : canvas.Width;
            double gap = 0.34;

            s.AddShape(ShapeKind.RoundedRectangle, canvas.Left, canvas.BodyTop, bulletsW, canvas.BodyHeight, sh =>
                sh.Fill(colors.Card).Border(colors.StrokeSubtle, 1.0).CornerRadiusPt(8.0));

            double bulletFontPt = spec.Items.Count <= 4 ? 18.0 : (spec.Items.Count <= 6 ? 16.0 : 14.5);
            s.AddBullets(
                spec.Items,
                canvas.Left + 0.26,
                canvas.BodyTop + 0.24,
                bulletsW - 0.52,
                canvas.BodyHeight - 0.48,
                b => b.FontSize(bulletFontPt).SpaceAfterPt(spec.Items.Count <= 5 ? 12.0 : 8.0).Color(colors.TextPrimary).BulletColor(colors.Primary));

            if (hasCallout)
            {
                double callX = canvas.Left + bulletsW + gap;
                double callW = Math.Max(2.4, canvas.Width - bulletsW - gap);
                (string accent, string tint) = ResolveToneColors(colors, spec.CalloutTone, null);
                s.AddShape(ShapeKind.RoundedRectangle, callX, canvas.BodyTop, callW, canvas.BodyHeight, sh =>
                    sh.Fill(tint).Border(accent, 1.0).CornerRadiusPt(8.0));

                double cy = canvas.BodyTop + 0.24;
                if (!string.IsNullOrWhiteSpace(spec.CalloutBadge))
                {
                    double bw = PresentationTypographyHelper.EstimateBadgeWidthInches(spec.CalloutBadge!, 12.0, 0.9, callW - 0.44);
                    s.AddBadge(spec.CalloutBadge!, callX + 0.22, cy, bw, 0.36, accent, DocumentColor.PickContrastingTextColor(accent));
                    cy += 0.52;
                }

                string headingFg = DocumentColor.GetContrastRatio(tint, accent) >= 3.0 ? accent : DocumentColor.PickContrastingTextColor(tint);
                string bodyFg = DocumentColor.GetContrastRatio(tint, colors.TextPrimary) >= 4.5 ? colors.TextPrimary : DocumentColor.PickContrastingTextColor(tint);
                if (!string.IsNullOrWhiteSpace(spec.CalloutTitle))
                {
                    double ch = Math.Clamp(PresentationTypographyHelper.EstimateTextHeightInches(spec.CalloutTitle!, callW - 0.44, 18.0, 1.2, 0.0, isBold: true, horizontalPaddingInches: 0.08, verticalPaddingInches: 0.04), 0.40, 0.95);
                    s.AddTextBox(spec.CalloutTitle!, callX + 0.22, cy, callW - 0.44, ch, tb =>
                        tb.FontSize(18.0).Bold().Color(headingFg).PaddingInches(0.04, 0.02));
                    cy += ch + 0.12;
                }

                if (!string.IsNullOrWhiteSpace(spec.CalloutBody))
                {
                    double maxBodyH = Math.Max(0.6, canvas.BodyBottom - cy - 0.20);
                    double remH = hasSideImage ? maxBodyH * 0.46 : maxBodyH;
                    s.AddTextBox(spec.CalloutBody!, callX + 0.22, cy, callW - 0.44, remH, tb =>
                        tb.FontSize(15.0).Color(bodyFg).LineSpacing(1.28).PaddingInches(0.04, 0.02));
                    cy += remH + 0.14;
                }

                if (hasSideImage && canvas.BodyBottom - cy >= 0.8)
                {
                    AddOptionalImage(s, spec.ImageBytes, spec.ImagePath, spec.ImageEffects, tint,
                        callX + 0.22, cy, callW - 0.44, canvas.BodyBottom - cy - 0.18);
                }
            }
            else if (hasSideImage)
            {
                double imgX = canvas.Left + bulletsW + gap;
                double imgW = Math.Max(2.2, canvas.Width - bulletsW - gap);
                AddOptionalImage(s, spec.ImageBytes, spec.ImagePath, spec.ImageEffects, colors.Canvas,
                    imgX, canvas.BodyTop, imgW, canvas.BodyHeight);
            }
        });
    }

    private static void RenderTwoColumn(PresentationBuilder pres, TwoColumnSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        pres.AddSlide(s =>
        {
            SafeCanvas canvas = SetupHeaderAndCanvas(pres, s, spec.Title, spec.Lead);
            ApplyCommonChrome(s, spec, includeFooterAndNum: true);

            double ratio = Math.Clamp(spec.LeftRatio, 0.32, 0.68);
            double gap = 0.36;
            double leftW = (canvas.Width - gap) * ratio;
            double rightW = canvas.Width - gap - leftW;

            RenderColumnCard(s, colors, spec.Left, canvas.Left, canvas.BodyTop, leftW, canvas.BodyHeight, groupName: "Column Card 1");
            RenderColumnCard(s, colors, spec.Right, canvas.Left + leftW + gap, canvas.BodyTop, rightW, canvas.BodyHeight, groupName: "Column Card 2");
        });
    }

    private static void RenderBentoCards(PresentationBuilder pres, BentoCardsSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        List<BentoCardItem> cards = spec.Cards.Count > 0
            ? spec.Cards.Take(6).ToList()
            : [new BentoCardItem { Title = "Card", Body = string.Empty }];

        pres.AddSlide(s =>
        {
            SafeCanvas canvas = SetupHeaderAndCanvas(pres, s, spec.Title, spec.Lead);
            ApplyCommonChrome(s, spec, includeFooterAndNum: true);

            int cols = cards.Count switch
            {
                1 => 1,
                2 => 2,
                3 => 3,
                4 => 2,
                _ => 3
            };
            int rows = (int)Math.Ceiling(cards.Count / (double)cols);
            double gapX = 0.30;
            double gapY = 0.26;
            double cardW = (canvas.Width - gapX * (cols - 1)) / cols;
            double cardH = (canvas.BodyHeight - gapY * (rows - 1)) / rows;

            for (int i = 0; i < cards.Count; i++)
            {
                int r = i / cols;
                int c = i % cols;
                double cx = canvas.Left + c * (cardW + gapX);
                double cy = canvas.BodyTop + r * (cardH + gapY);
                BentoCardItem card = cards[i];

                var block = new TwoColumnBlock
                {
                    Heading = card.Title,
                    Body = card.Body,
                    Bullets = card.Bullets,
                    Badge = card.Badge,
                    AccentTone = card.AccentTone,
                    AccentHex = card.AccentHex,
                    ImagePath = card.ImagePath,
                    ImageBytes = card.ImageBytes,
                    ImageEffects = card.ImageEffects
                };
                RenderColumnCard(
                    s,
                    colors,
                    block,
                    cx,
                    cy,
                    cardW,
                    cardH,
                    compact: rows > 1,
                    groupName: string.Create(CultureInfo.InvariantCulture, $"Bento Card {i + 1}"));
            }
        });
    }

}
