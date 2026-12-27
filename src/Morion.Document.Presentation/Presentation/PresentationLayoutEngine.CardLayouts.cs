using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Morion.Document.Media;
using Morion.Document.Styling;

namespace Morion.Document.Presentation;

internal static partial class PresentationLayoutEngine
{
    private static void RenderKpi(PresentationBuilder pres, KpiSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        List<KpiItem> kpis = spec.Kpis.Take(4).ToList();
        bool hasTakeaways = spec.Takeaways is { Count: > 0 } || !string.IsNullOrWhiteSpace(spec.TakeawayHeading);

        pres.AddSlide(s =>
        {
            SafeCanvas canvas = SetupHeaderAndCanvas(pres, s, spec.Title, spec.Lead);
            ApplyCommonChrome(s, spec, includeFooterAndNum: true);

            double kpiH = hasTakeaways ? canvas.BodyHeight * 0.54 : canvas.BodyHeight * 0.78;
            double kpiY = hasTakeaways ? canvas.BodyTop : canvas.BodyTop + (canvas.BodyHeight - kpiH) * 0.35;
            int count = Math.Max(1, kpis.Count);
            double gap = 0.28;
            double tileW = (canvas.Width - gap * (count - 1)) / count;

            for (int i = 0; i < kpis.Count; i++)
            {
                KpiItem kpi = kpis[i];
                double tx = canvas.Left + i * (tileW + gap);
                (string accent, string tint) = ResolveToneColors(colors, kpi.Tone, kpi.AccentHex);

                var tileHost = new PresentationSlideBuilder { AppliedTheme = s.AppliedTheme };
                tileHost.AddShape(ShapeKind.RoundedRectangle, tx, kpiY, tileW, kpiH, sh =>
                    sh.Fill(colors.Card).Border(colors.StrokeSubtle, 1.0).CornerRadiusPt(8.0));
                tileHost.AddShape(ShapeKind.RoundedRectangle, tx + 0.16, kpiY + 0.14, tileW - 0.32, 0.06, sh =>
                    sh.Fill(accent).CornerRadiusPt(3.0));

                double innerX = tx + 0.22;
                double innerW = tileW - 0.44;
                double curY = kpiY + 0.32;

                if (!string.IsNullOrWhiteSpace(kpi.DeltaBadge))
                {
                    double bw = PresentationTypographyHelper.EstimateBadgeWidthInches(kpi.DeltaBadge!, 12.0, 0.85, innerW);
                    string badgeFg = DocumentColor.GetContrastRatio(tint, accent) >= 4.5 ? accent : DocumentColor.PickContrastingTextColor(tint);
                    tileHost.AddBadge(kpi.DeltaBadge!, innerX, curY, bw, 0.34, tint, badgeFg);
                    curY += 0.46;
                }

                string valColor = DocumentColor.GetContrastRatio(colors.Card, accent) >= 3.0 ? accent : colors.TextPrimary;
                double valPt = kpi.Value.Length > 7 ? 32.0 : (count >= 4 ? 36.0 : 42.0);
                tileHost.AddTextBox(kpi.Value, innerX, curY, innerW, 0.78, tb =>
                    tb.FontFamily(pres.Theme.HeadingFontName).FontSize(valPt).Bold().Color(valColor).PaddingInches(0.02, 0.01));
                curY += 0.80;

                tileHost.AddTextBox(kpi.Label, innerX, curY, innerW, 0.42, tb =>
                    tb.FontSize(15.0).Bold().Color(colors.TextPrimary).PaddingInches(0.02, 0.01));
                curY += 0.44;

                if (!string.IsNullOrWhiteSpace(kpi.Description) && curY < kpiY + kpiH - 0.32)
                {
                    tileHost.AddTextBox(kpi.Description!, innerX, curY, innerW, (kpiY + kpiH - 0.14) - curY, tb =>
                        tb.FontSize(13.0).Color(colors.TextSecondary).LineSpacing(1.22).PaddingInches(0.02, 0.01));
                }

                s.Elements.Add(new SlideGroupModel(
                    string.Create(CultureInfo.InvariantCulture, $"KPI Card {i + 1}"),
                    tx,
                    kpiY,
                    tileW,
                    kpiH,
                    tileHost.Elements));
            }

            if (hasTakeaways)
            {
                double bandY = kpiY + kpiH + 0.26;
                double bandH = Math.Max(1.0, canvas.BodyBottom - bandY);
                RenderSummaryBand(s, colors, canvas.Left, bandY, canvas.Width, bandH,
                    spec.TakeawayHeading ?? "Key Takeaways", spec.Takeaways ?? []);
            }
        });
    }

    private static void RenderTimeline(PresentationBuilder pres, TimelineSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        List<TimelineStepItem> steps = spec.Steps.Take(5).ToList();
        int count = Math.Max(1, steps.Count);

        pres.AddSlide(s =>
        {
            SafeCanvas canvas = SetupHeaderAndCanvas(pres, s, spec.Title, spec.Lead);
            ApplyCommonChrome(s, spec, includeFooterAndNum: true);

            double topBandH = canvas.BodyHeight * 0.56;
            double connectorGap = count >= 5 ? 0.26 : 0.34;
            double cardW = (canvas.Width - connectorGap * (count - 1)) / count;
            double midY = canvas.BodyTop + topBandH * 0.50;

            for (int i = 0; i < steps.Count; i++)
            {
                TimelineStepItem step = steps[i];
                double cx = canvas.Left + i * (cardW + connectorGap);
                (string accent, _) = ResolveToneColors(colors, step.Tone, step.AccentHex);

                var stepHost = new PresentationSlideBuilder { AppliedTheme = s.AppliedTheme };
                stepHost.AddShape(ShapeKind.RoundedRectangle, cx, canvas.BodyTop, cardW, topBandH, sh =>
                    sh.Fill(colors.Card).Border(colors.StrokeSubtle, 1.0).CornerRadiusPt(8.0));
                stepHost.AddShape(ShapeKind.RoundedRectangle, cx + 0.14, canvas.BodyTop + 0.12, cardW - 0.28, 0.06, sh =>
                    sh.Fill(accent).CornerRadiusPt(3.0));

                double innerX = cx + 0.18;
                double innerW = cardW - 0.36;
                double bw = PresentationTypographyHelper.EstimateBadgeWidthInches(step.StepLabel, 12.0, 0.65, innerW);
                stepHost.AddBadge(step.StepLabel, innerX, canvas.BodyTop + 0.28, bw, 0.34, accent, DocumentColor.PickContrastingTextColor(accent));

                double titleY = canvas.BodyTop + 0.72;
                double titlePt = count >= 5 ? 14.5 : 16.0;
                double titleH = Math.Clamp(PresentationTypographyHelper.EstimateTextHeightInches(step.Title, innerW, titlePt, 1.18, 0.0, isBold: true, horizontalPaddingInches: 0.08, verticalPaddingInches: 0.04), 0.38, 0.72);
                stepHost.AddTextBox(step.Title, innerX, titleY, innerW, titleH, tb =>
                    tb.FontSize(titlePt).Bold().Color(colors.TextPrimary).PaddingInches(0.02, 0.01));

                double descY = titleY + titleH + 0.08;
                double descH = Math.Max(0.55, (canvas.BodyTop + topBandH - 0.14) - descY);
                stepHost.AddTextBox(step.Description, innerX, descY, innerW, descH, tb =>
                    tb.FontSize(count >= 5 ? 12.5 : 13.5).Color(colors.TextSecondary).LineSpacing(1.24).PaddingInches(0.02, 0.01));

                s.Elements.Add(new SlideGroupModel(
                    string.Create(CultureInfo.InvariantCulture, $"Timeline Step {i + 1}"),
                    cx,
                    canvas.BodyTop,
                    cardW,
                    topBandH,
                    stepHost.Elements));

                // Real OOXML arrow connector between adjacent timeline steps
                if (i < steps.Count - 1)
                {
                    double x1 = cx + cardW + 0.04;
                    double x2 = cx + cardW + connectorGap - 0.04;
                    s.AddConnector(x1, midY, x2, midY, colors.Primary, widthPt: 2.0, endArrow: true);
                }
            }

            // Balanced lower summary band so bottom half is never empty void
            double summaryY = canvas.BodyTop + topBandH + 0.26;
            double summaryH = Math.Max(0.95, canvas.BodyBottom - summaryY);
            IReadOnlyList<string> summaryItems = spec.SummaryItems is { Count: > 0 }
                ? spec.SummaryItems
                : steps.Select(st => $"{st.StepLabel} {st.Title}").Take(3).ToList();
            RenderSummaryBand(s, colors, canvas.Left, summaryY, canvas.Width, summaryH,
                spec.SummaryHeading ?? "Execution Highlights", summaryItems);
        });
    }

    private static void RenderComparisonTable(PresentationBuilder pres, ComparisonTableSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        pres.AddSlide(s =>
        {
            SafeCanvas canvas = SetupHeaderAndCanvas(pres, s, spec.Title, spec.Lead);
            ApplyCommonChrome(s, spec, includeFooterAndNum: true);

            bool hasTakeaway = !string.IsNullOrWhiteSpace(spec.Takeaway);
            double tableH = hasTakeaway ? canvas.BodyHeight - 0.92 : canvas.BodyHeight;

            s.AddTable(canvas.Left, canvas.BodyTop, canvas.Width, tableH, t =>
            {
                t.FontSize(spec.Rows.Count >= 6 ? 13.0 : 14.0);
                if (spec.ColumnWidthsPercent is { Count: > 0 })
                {
                    t.ColumnWidthsPercent([.. spec.ColumnWidthsPercent]);
                }
                if (spec.HighlightColumnIndex.HasValue)
                {
                    t.HighlightColumn(spec.HighlightColumnIndex.Value, colors.PrimaryTint);
                }
                if (spec.Headers.Count > 0)
                {
                    t.AddHeaderRow([.. spec.Headers]);
                }
                foreach (IReadOnlyList<string> row in spec.Rows)
                {
                    t.AddRow([.. row]);
                }
            });

            if (hasTakeaway)
            {
                double takeY = canvas.BodyTop + tableH + 0.18;
                double takeH = Math.Max(0.62, canvas.BodyBottom - takeY);
                string textFg = DocumentColor.GetContrastRatio(colors.PrimaryTint, colors.TextPrimary) >= 4.5
                    ? colors.TextPrimary
                    : DocumentColor.PickContrastingTextColor(colors.PrimaryTint);
                s.AddShape(ShapeKind.RoundedRectangle, canvas.Left, takeY, canvas.Width, takeH, sh =>
                    sh.Fill(colors.PrimaryTint).Border(colors.Primary, 1.0).CornerRadiusPt(8.0));
                s.AddTextBox(spec.Takeaway!, canvas.Left + 0.22, takeY + 0.10, canvas.Width - 0.44, takeH - 0.20, tb =>
                    tb.FontSize(14.0).Bold().Color(textFg).VerticalAlign(VerticalAlignment.Middle).PaddingInches(0.04, 0.02));
            }
        });
    }

    private static void RenderChartSidebar(PresentationBuilder pres, ChartSidebarSlideSpec spec)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        pres.AddSlide(s =>
        {
            SafeCanvas canvas = SetupHeaderAndCanvas(pres, s, spec.Title, spec.Lead);
            ApplyCommonChrome(s, spec, includeFooterAndNum: true);

            double gap = 0.34;
            double chartW = (canvas.Width - gap) * 0.63;
            double sideX = canvas.Left + chartW + gap;
            double sideW = canvas.Width - gap - chartW;

            s.AddChart(spec.ConfigureChart, canvas.Left, canvas.BodyTop, chartW, canvas.BodyHeight);

            double sideY = canvas.BodyTop;
            if (!string.IsNullOrWhiteSpace(spec.BadgeText))
            {
                (string accent, string tint) = ResolveToneColors(colors, spec.BadgeTone, null);
                string badgeFg = DocumentColor.GetContrastRatio(tint, accent) >= 4.5 ? accent : DocumentColor.PickContrastingTextColor(tint);
                double bw = PresentationTypographyHelper.EstimateBadgeWidthInches(spec.BadgeText!, 12.0, 1.0, sideW);
                s.AddBadge(spec.BadgeText!, sideX, sideY, bw, 0.38, tint, badgeFg);
                sideY += 0.50;
            }

            double cardH = Math.Max(1.6, canvas.BodyBottom - sideY);
            var sideBlock = new TwoColumnBlock
            {
                Heading = string.IsNullOrWhiteSpace(spec.SidebarHeading) ? "Key Insights" : spec.SidebarHeading!,
                Bullets = spec.Takeaways,
                AccentTone = SlideAccentTone.Primary
            };
            RenderColumnCard(s, colors, sideBlock, sideX, sideY, sideW, cardH, groupName: "Sidebar Card");
        });
    }

    private static void RenderColumnCard(
        PresentationSlideBuilder s,
        OoxmlThemeColors colors,
        TwoColumnBlock block,
        double x,
        double y,
        double w,
        double h,
        bool compact = false,
        string? groupName = null)
    {
        (string accent, string tint) = ResolveToneColors(colors, block.AccentTone, block.AccentHex);
        double cornerInset = 0.14;
        double stripeH = Math.Max(0.20, h - cornerInset * 2.0);

        var cardHost = new PresentationSlideBuilder { AppliedTheme = s.AppliedTheme };
        cardHost.AddShape(ShapeKind.RoundedRectangle, x, y, w, h, sh =>
            sh.Fill(colors.Card).Border(colors.StrokeSubtle, 1.0).CornerRadiusPt(8.0));
        cardHost.AddShape(ShapeKind.RoundedRectangle, x + 0.08, y + cornerInset, 0.06, stripeH, sh =>
            sh.Fill(accent).CornerRadiusPt(3.0));

        double innerX = x + 0.26;
        double innerW = Math.Max(0.60, w - 0.42);
        double curY = y + (compact ? 0.16 : 0.22);

        if (!string.IsNullOrWhiteSpace(block.Badge))
        {
            double bw = PresentationTypographyHelper.EstimateBadgeWidthInches(block.Badge!, 12.0, 0.65, innerW);
            string badgeFg = DocumentColor.GetContrastRatio(tint, accent) >= 4.5 ? accent : DocumentColor.PickContrastingTextColor(tint);
            cardHost.AddBadge(block.Badge!, innerX, curY, bw, 0.34, tint, badgeFg);
            curY += 0.44;
        }

        string headingColor = DocumentColor.GetContrastRatio(colors.Card, accent) >= 3.0 ? accent : colors.TextPrimary;
        double headPt = compact ? 16.5 : 19.0;
        double headH = Math.Clamp(
            PresentationTypographyHelper.EstimateTextHeightInches(block.Heading, innerW, headPt, 1.18, 0.0, isBold: true, horizontalPaddingInches: 0.08, verticalPaddingInches: 0.04),
            0.36, Math.Max(0.45, h * 0.35));
        cardHost.AddTextBox(block.Heading, innerX, curY, innerW, headH, tb =>
            tb.FontSize(headPt).Bold().Color(headingColor).PaddingInches(0.03, 0.01));
        curY += headH + 0.10;

        double bottomLimit = y + h - 0.16;
        double remH = Math.Max(0.45, bottomLimit - curY);

        if (HasImage(block.ImageBytes, block.ImagePath))
        {
            double imgH = string.IsNullOrWhiteSpace(block.Body) && (block.Bullets is null || block.Bullets.Count == 0)
                ? remH
                : remH * 0.56;
            AddOptionalImage(cardHost, block.ImageBytes, block.ImagePath, block.ImageEffects, colors.Card, innerX, curY, innerW, imgH);
            curY += imgH + 0.12;
            remH = Math.Max(0.35, bottomLimit - curY);
        }

        if (!string.IsNullOrWhiteSpace(block.Body))
        {
            double bodyPt = compact ? 13.5 : 15.0;
            bool hasBullets = block.Bullets is { Count: > 0 };
            double bodyH = hasBullets
                ? Math.Clamp(PresentationTypographyHelper.EstimateTextHeightInches(block.Body!, innerW, bodyPt, 1.24, 0, false, 0.08, 0.04), 0.38, remH * 0.45)
                : remH;
            cardHost.AddTextBox(block.Body!, innerX, curY, innerW, bodyH, tb =>
                tb.FontSize(bodyPt).Color(colors.TextSecondary).LineSpacing(1.24).PaddingInches(0.03, 0.01));
            curY += bodyH + 0.08;
            remH = Math.Max(0.35, bottomLimit - curY);
        }

        if (block.Bullets is { Count: > 0 } && remH >= 0.35)
        {
            double bPt = compact || block.Bullets.Count >= 5 ? 13.5 : 15.0;
            cardHost.AddBullets(block.Bullets, innerX, curY, innerW, remH, b =>
                b.FontSize(bPt).SpaceAfterPt(compact ? 5.0 : 8.0).Color(colors.TextPrimary).BulletColor(accent).PaddingInches(0.04, 0.02));
        }

        s.Elements.Add(new SlideGroupModel(groupName ?? "Card Group", x, y, w, h, cardHost.Elements));
    }

    private static void RenderSummaryBand(
        PresentationSlideBuilder s,
        OoxmlThemeColors colors,
        double x,
        double y,
        double w,
        double h,
        string heading,
        IReadOnlyList<string> items)
    {
        s.AddShape(ShapeKind.RoundedRectangle, x, y, w, h, sh =>
            sh.Fill(colors.Subtle).Border(colors.StrokeSubtle, 1.0).CornerRadiusPt(8.0));
        s.AddShape(ShapeKind.RoundedRectangle, x + 0.08, y + 0.14, 0.06, Math.Max(0.20, h - 0.28), sh =>
            sh.Fill(colors.Primary).CornerRadiusPt(3.0));

        double innerX = x + 0.26;
        double innerW = w - 0.44;
        string headingColor = DocumentColor.GetContrastRatio(colors.Subtle, colors.Primary) >= 3.0 ? colors.Primary : colors.TextPrimary;
        s.AddTextBox(heading, innerX, y + 0.14, innerW, 0.38, tb =>
            tb.FontSize(15.0).Bold().Color(headingColor).PaddingInches(0.02, 0.01));

        if (items.Count > 0)
        {
            double listY = y + 0.56;
            double listH = Math.Max(0.42, (y + h - 0.12) - listY);
            if (items.Count >= 2 && items.Count <= 3 && listH <= 1.25)
            {
                double colGap = 0.28;
                double colW = (innerW - colGap * (items.Count - 1)) / items.Count;
                for (int i = 0; i < items.Count; i++)
                {
                    s.AddBullets([items[i]], innerX + i * (colW + colGap), listY, colW, listH, b =>
                        b.FontSize(13.5).SpaceAfterPt(4.0).Color(colors.TextPrimary).BulletColor(colors.Accent).PaddingInches(0.02, 0.01));
                }
            }
            else
            {
                s.AddBullets(items, innerX, listY, innerW, listH, b =>
                    b.FontSize(14.0).SpaceAfterPt(6.0).Color(colors.TextPrimary).BulletColor(colors.Primary).PaddingInches(0.02, 0.01));
            }
        }
    }

    private static SafeCanvas SetupHeaderAndCanvas(
        PresentationBuilder pres,
        PresentationSlideBuilder slide,
        string title,
        string? lead)
    {
        OoxmlThemeColors colors = ResolveColors(pres);
        double slideW = pres.SlideWidthInches;
        double slideH = pres.SlideHeightInches;
        double marginX = slideW >= 11.0 ? 0.70 : 0.55;
        double contentW = slideW - marginX * 2.0;

        double titlePt = title.Length > 34 ? 26.0 : 28.0;
        slide.Title(title, fontSizePt: titlePt);

        double estTitleH = PresentationTypographyHelper.EstimateTextHeightInches(
            title, contentW, titlePt, lineSpacing: 1.18, isBold: true, horizontalPaddingInches: 0.12, verticalPaddingInches: 0.06);
        double titleH = Math.Clamp(estTitleH, 0.60, 1.08);
        double dividerY = 0.40 + titleH + 0.05;
        double bodyTop = dividerY + 0.22;

        if (!string.IsNullOrWhiteSpace(lead))
        {
            double leadY = dividerY + 0.12;
            double leadH = Math.Clamp(
                PresentationTypographyHelper.EstimateTextHeightInches(lead!, contentW, 14.0, 1.22, 0.0, isBold: false, horizontalPaddingInches: 0.10, verticalPaddingInches: 0.04),
                0.34, 0.64);
            slide.AddTextBox(lead!, marginX, leadY, contentW, leadH, tb =>
                tb.FontSize(14.0).Color(colors.TextSecondary).PaddingInches(0.03, 0.01));
            bodyTop = leadY + leadH + 0.16;
        }

        double footerTop = slideH - 0.50;
        double bodyBottom = footerTop - 0.18;
        return new SafeCanvas(slideW, slideH, marginX, slideW - marginX, contentW, bodyTop, bodyBottom, Math.Max(1.8, bodyBottom - bodyTop), footerTop);
    }

    private static void ApplyCommonChrome(PresentationSlideBuilder slide, ISemanticSlideSpec spec, bool includeFooterAndNum)
    {
        if (includeFooterAndNum)
        {
            if (!string.IsNullOrWhiteSpace(spec.Footer)) slide.WithFooter(spec.Footer!);
            if (spec.ShowSlideNumber.HasValue) slide.WithSlideNumber(spec.ShowSlideNumber.Value);
        }

        if (!string.IsNullOrWhiteSpace(spec.SpeakerNotes)) slide.WithSpeakerNotes(spec.SpeakerNotes!);
        if (spec.TransitionKind.HasValue) slide.WithTransition(spec.TransitionKind.Value, spec.TransitionSpeed);
    }

    private static OoxmlThemeColors ResolveColors(PresentationBuilder pres) =>
        pres.AppliedTheme?.Colors ?? new OoxmlThemeColors
        {
            Primary = pres.Theme.PrimaryColorHex,
            Accent = pres.Theme.AccentColorHex,
            Canvas = pres.Theme.BackgroundColorHex
        };

    private static (string Accent, string Tint) ResolveToneColors(OoxmlThemeColors colors, SlideAccentTone tone, string? explicitAccentHex)
    {
        if (!string.IsNullOrWhiteSpace(explicitAccentHex))
        {
            string norm = DocumentColor.NormalizeHex(explicitAccentHex);
            return (norm, colors.Subtle);
        }

        return tone switch
        {
            SlideAccentTone.Accent => (colors.Accent, colors.PrimaryTint),
            SlideAccentTone.Success => (colors.Success, colors.SuccessTint),
            SlideAccentTone.Warning => (colors.Warning, colors.WarningTint),
            SlideAccentTone.Danger => (colors.Danger, colors.DangerTint),
            SlideAccentTone.Neutral => (colors.TextSecondary, colors.Subtle),
            _ => (colors.Primary, colors.PrimaryTint)
        };
    }

    private static List<CoverHighlightItem> BuildDefaultCoverHighlights(PresentationBuilder pres, CoverSlideSpec spec)
    {
        var list = new List<CoverHighlightItem>();
        if (!string.IsNullOrWhiteSpace(pres.Metadata.AuthorValue))
        {
            list.Add(new CoverHighlightItem("AUTHOR", pres.Metadata.AuthorValue!));
        }
        if (!string.IsNullOrWhiteSpace(pres.Metadata.SubjectValue))
        {
            list.Add(new CoverHighlightItem("TOPIC", pres.Metadata.SubjectValue!));
        }
        if (!string.IsNullOrWhiteSpace(spec.MetaText))
        {
            list.Add(new CoverHighlightItem("EDITION", spec.MetaText!));
        }
        if (list.Count < 2)
        {
            list.Add(new CoverHighlightItem("FORMAT", pres.SlideWidthInches > 11.0 ? "16:9 Widescreen" : "4:3 Standard"));
        }
        if (list.Count < 3)
        {
            list.Add(new CoverHighlightItem("THEME", pres.AppliedTheme?.Name ?? "Morion Fluent"));
        }

        return list;
    }

    private static bool HasImage(byte[]? imageBytes, string? imagePath) =>
        imageBytes is { Length: > 0 } || !string.IsNullOrWhiteSpace(imagePath);

    private static void AddOptionalImage(
        PresentationSlideBuilder slide,
        byte[]? imageBytes,
        string? imagePath,
        DocumentImageEffectOptions? effects,
        string fallbackBlendBgHex,
        double x,
        double y,
        double maxW,
        double maxH)
    {
        DocumentImageEffectOptions? resolved = effects is { Preset: ImageBlendPreset.PageBlend }
            ? effects.WithFallbackBlendBackground(fallbackBlendBgHex)
            : effects;

        if (imageBytes is { Length: > 0 })
        {
            slide.AddImage(imageBytes, x, y, maxW, maxH, resolved);
        }
        else if (!string.IsNullOrWhiteSpace(imagePath))
        {
            slide.AddImage(imagePath!, x, y, maxW, maxH, resolved);
        }
    }
}
