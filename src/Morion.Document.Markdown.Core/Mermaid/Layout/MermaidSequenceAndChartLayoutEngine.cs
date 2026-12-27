using System.Globalization;
using Morion.Document.Markdown.Core.Contracts;

namespace Morion.Document.Markdown.Core.Mermaid.Layout;

/// <summary>
/// 針對 <c>Sequence</c>、<c>Pie</c> 與 <c>Gantt</c> 圖表執行專屬幾何投影排版。
/// </summary>
internal static class MermaidSequenceAndChartLayoutEngine
{
    public static MermaidLayoutDiagram LayoutSequence(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidSequenceModel? seq = doc.Sequence;
        if (seq is null || (seq.Participants.Count == 0 && seq.Messages.Count == 0))
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.Sequence };
        }

        double titleReserve = string.IsNullOrWhiteSpace(doc.Title) ? 0 : 32;
        double topY = 24 + titleReserve;
        double boxH = 40;
        double minColGap = Math.Max(140, options.HorizontalGap * 2.8);

        var colWidths = new double[seq.Participants.Count];
        var participantX = new double[seq.Participants.Count];
        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int i = 0; i < seq.Participants.Count; i++)
        {
            MermaidSequenceParticipant p = seq.Participants[i];
            indexById[p.Id] = i;
            (double tw, _) = MermaidLayoutEngine.MeasureText(p.DisplayName, options.FontSize);
            colWidths[i] = Math.Max(92, tw + (options.NodePaddingX * 2));
        }

        double cursorX = 28;
        for (int i = 0; i < seq.Participants.Count; i++)
        {
            double step = i == 0 ? 0 : Math.Max(minColGap, (colWidths[i - 1] * 0.5) + (colWidths[i] * 0.5) + 40);
            cursorX += step;
            participantX[i] = cursorX + (i == 0 ? colWidths[0] * 0.5 : 0);
        }

        double msgStepY = Math.Max(46, options.VerticalGap + 6);
        double msgStartY = topY + boxH + 34;
        double bottomBoxY = msgStartY + (Math.Max(1, seq.Messages.Count) * msgStepY) + 18;
        double totalW = (seq.Participants.Count > 0 ? participantX[^1] + (colWidths[^1] * 0.5) : 200) + 28;
        double totalH = bottomBoxY + boxH + 24;

        var groups = new List<MermaidLayoutGroup>();
        var shapes = new List<MermaidLayoutShape>();
        var connectors = new List<MermaidLayoutConnector>();
        var texts = new List<MermaidLayoutText>();

        if (!string.IsNullOrWhiteSpace(doc.Title))
        {
            texts.Add(new MermaidLayoutText(doc.Title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        // 互動區塊框（alt / loop / opt / par）
        if (seq.Blocks is not null)
        {
            for (int b = 0; b < seq.Blocks.Count; b++)
            {
                MermaidSequenceBlock block = seq.Blocks[b];
                if (seq.Messages.Count == 0) continue;
                int sIdx = Math.Clamp(block.StartMessageIndex, 0, seq.Messages.Count - 1);
                int eIdx = Math.Clamp(block.EndMessageIndex, sIdx, seq.Messages.Count - 1);
                double by = msgStartY + (sIdx * msgStepY) - 24;
                double bh = ((eIdx - sIdx + 1) * msgStepY) + 14;
                double bx = 18;
                double bw = Math.Max(120, totalW - 36);
                string label = string.IsNullOrWhiteSpace(block.Condition)
                    ? block.Keyword
                    : $"{block.Keyword} [{block.Condition}]";
                groups.Add(new MermaidLayoutGroup($"seq_block_{b}", label, bx, by, bw, bh, MermaidLayoutEngine.TokenGroupBg, MermaidLayoutEngine.TokenGroupBorder, 6));
            }
        }

        // 參與者頂部／底部方框與生命線
        for (int i = 0; i < seq.Participants.Count; i++)
        {
            MermaidSequenceParticipant p = seq.Participants[i];
            double w = colWidths[i];
            double cx = participantX[i];
            double bx = cx - (w * 0.5);
            MermaidNodeShape shapeKind = p.IsActor ? MermaidNodeShape.Stadium : MermaidNodeShape.RoundedRectangle;
            double r = p.IsActor ? boxH * 0.5 : 6;

            shapes.Add(new MermaidLayoutShape(
                $"part_top_{p.Id}",
                shapeKind,
                bx,
                topY,
                w,
                boxH,
                p.DisplayName,
                MermaidLayoutEngine.TokenNodeBg,
                MermaidLayoutEngine.TokenNodeBorder,
                r,
                MermaidLayoutEngine.BuildShapePathData(shapeKind, bx, topY, w, boxH, r)));
            texts.Add(new MermaidLayoutText(p.DisplayName, cx, topY + (boxH * 0.5), options.FontSize, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));

            connectors.Add(new MermaidLayoutConnector(
                $"lifeline_{p.Id}",
                [new MermaidPoint(cx, topY + boxH), new MermaidPoint(cx, bottomBoxY)],
                MermaidEdgeLineStyle.Dotted,
                MermaidArrowHead.None,
                MermaidArrowHead.None,
                StrokeToken: MermaidLayoutEngine.TokenMuted));

            shapes.Add(new MermaidLayoutShape(
                $"part_bot_{p.Id}",
                shapeKind,
                bx,
                bottomBoxY,
                w,
                boxH,
                p.DisplayName,
                MermaidLayoutEngine.TokenNodeBg,
                MermaidLayoutEngine.TokenNodeBorder,
                r,
                MermaidLayoutEngine.BuildShapePathData(shapeKind, bx, bottomBoxY, w, boxH, r)));
            texts.Add(new MermaidLayoutText(p.DisplayName, cx, bottomBoxY + (boxH * 0.5), options.FontSize, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        // 訊息連線與激活條追蹤
        var activeStartY = new Dictionary<int, double>();
        for (int m = 0; m < seq.Messages.Count; m++)
        {
            MermaidSequenceMessage msg = seq.Messages[m];
            double y = msgStartY + (m * msgStepY);
            int fromIdx = indexById.GetValueOrDefault(msg.FromId, 0);
            int toIdx = indexById.GetValueOrDefault(msg.ToId, 0);
            double x1 = participantX[fromIdx];
            double x2 = participantX[toIdx];
            string displayLabel = seq.AutoNumber ? $"{m + 1}. {msg.Text}" : msg.Text;

            if (msg.ActivateTarget && !activeStartY.ContainsKey(toIdx))
            {
                activeStartY[toIdx] = y;
            }

            if (fromIdx == toIdx)
            {
                MermaidPoint[] selfPts =
                [
                    new(x1, y),
                    new(x1 + 36, y),
                    new(x1 + 36, y + 22),
                    new(x1, y + 22)
                ];
                connectors.Add(new MermaidLayoutConnector(
                    $"msg_{m}",
                    selfPts,
                    msg.LineStyle,
                    MermaidArrowHead.None,
                    msg.TargetArrow,
                    displayLabel,
                    new MermaidPoint(x1 + 42, y + 11),
                    MermaidLayoutEngine.TokenEdge));
            }
            else
            {
                connectors.Add(new MermaidLayoutConnector(
                    $"msg_{m}",
                    [new MermaidPoint(x1, y), new MermaidPoint(x2, y)],
                    msg.LineStyle,
                    MermaidArrowHead.None,
                    msg.TargetArrow,
                    displayLabel,
                    new MermaidPoint((x1 + x2) * 0.5, y - 10),
                    MermaidLayoutEngine.TokenEdge));
            }

            if (msg.DeactivateSource && activeStartY.Remove(fromIdx, out double actStart))
            {
                double actH = Math.Max(16, y - actStart);
                double ax = x1 - 5;
                shapes.Add(new MermaidLayoutShape(
                    $"act_{fromIdx}_{m}",
                    MermaidNodeShape.Rectangle,
                    ax,
                    actStart,
                    10,
                    actH,
                    FillToken: MermaidLayoutEngine.TokenAccent,
                    StrokeToken: MermaidLayoutEngine.TokenNodeBorder,
                    CornerRadius: 2,
                    PathData: MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.Rectangle, ax, actStart, 10, actH, 2)));
            }
        }

        foreach ((int pIdx, double actStart) in activeStartY)
        {
            double ax = participantX[pIdx] - 5;
            double actH = Math.Max(16, (bottomBoxY - 12) - actStart);
            shapes.Add(new MermaidLayoutShape(
                $"act_open_{pIdx}",
                MermaidNodeShape.Rectangle,
                ax,
                actStart,
                10,
                actH,
                FillToken: MermaidLayoutEngine.TokenAccent,
                StrokeToken: MermaidLayoutEngine.TokenNodeBorder,
                CornerRadius: 2,
                PathData: MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.Rectangle, ax, actStart, 10, actH, 2)));
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Sequence,
            Width = totalW,
            Height = totalH,
            Title = doc.Title,
            Groups = groups,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    public static MermaidLayoutDiagram LayoutPie(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidPieModel? pie = doc.Pie;
        if (pie is null || pie.Slices.Count == 0)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.Pie };
        }

        double total = pie.Slices.Sum(s => s.Value);
        if (total <= 0)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.Pie };
        }

        string? title = pie.Title ?? doc.Title;
        double titleReserve = string.IsNullOrWhiteSpace(title) ? 0 : 34;
        double radius = 104;
        double cx = 28 + radius;
        double cy = 28 + titleReserve + radius;

        var shapes = new List<MermaidLayoutShape>(pie.Slices.Count * 2);
        var texts = new List<MermaidLayoutText>();

        double legendX = cx + radius + 36;
        double legendCursorY = 36 + titleReserve;
        double maxLegendWidth = 140;

        double startAngle = -Math.PI * 0.5;
        for (int i = 0; i < pie.Slices.Count; i++)
        {
            MermaidPieSlice slice = pie.Slices[i];
            double fraction = slice.Value / total;
            double sweep = fraction * Math.PI * 2;
            string token = MermaidLayoutEngine.SeriesTokens[i % MermaidLayoutEngine.SeriesTokens.Length];

            string pathData;
            if (fraction >= 0.9999)
            {
                pathData = MermaidLayoutEngine.BuildCirclePath(cx, cy, radius);
            }
            else if (fraction <= 0.0001)
            {
                pathData = $"M {MermaidLayoutEngine.F(cx)} {MermaidLayoutEngine.F(cy)}";
            }
            else
            {
                double endAngle = startAngle + sweep;
                double x1 = cx + (radius * Math.Cos(startAngle));
                double y1 = cy + (radius * Math.Sin(startAngle));
                double x2 = cx + (radius * Math.Cos(endAngle));
                double y2 = cy + (radius * Math.Sin(endAngle));
                int largeArc = sweep > Math.PI ? 1 : 0;
                pathData = $"M {MermaidLayoutEngine.F(cx)} {MermaidLayoutEngine.F(cy)} " +
                           $"L {MermaidLayoutEngine.F(x1)} {MermaidLayoutEngine.F(y1)} " +
                           $"A {MermaidLayoutEngine.F(radius)} {MermaidLayoutEngine.F(radius)} 0 {largeArc} 1 {MermaidLayoutEngine.F(x2)} {MermaidLayoutEngine.F(y2)} Z";
                startAngle = endAngle;
            }

            shapes.Add(new MermaidLayoutShape(
                $"pie_slice_{i}",
                MermaidNodeShape.Circle,
                cx - radius,
                cy - radius,
                radius * 2,
                radius * 2,
                slice.Label,
                token,
                MermaidLayoutEngine.TokenBg,
                0,
                pathData));

            string pctText = $"{Math.Round(fraction * 100, 1).ToString("0.#", CultureInfo.InvariantCulture)}%";
            string legendLabel = pie.ShowData
                ? $"{slice.Label} ({slice.Value.ToString("0.##", CultureInfo.InvariantCulture)}, {pctText})"
                : $"{slice.Label} ({pctText})";
            (double lw, _) = MermaidLayoutEngine.MeasureText(legendLabel, options.FontSize);
            maxLegendWidth = Math.Max(maxLegendWidth, lw + 28);

            shapes.Add(new MermaidLayoutShape(
                $"pie_swatch_{i}",
                MermaidNodeShape.RoundedRectangle,
                legendX,
                legendCursorY - 7,
                14,
                14,
                null,
                token,
                MermaidLayoutEngine.TokenBg,
                3,
                MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.RoundedRectangle, legendX, legendCursorY - 7, 14, 14, 3)));
            texts.Add(new MermaidLayoutText(legendLabel, legendX + 22, legendCursorY, options.FontSize, MermaidTextAnchor.Start, false, MermaidLayoutEngine.TokenText));
            legendCursorY += Math.Max(26, options.FontSize * 1.9);
        }

        double totalW = legendX + maxLegendWidth + 24;
        double totalH = Math.Max(cy + radius + 28, legendCursorY + 18);

        if (!string.IsNullOrWhiteSpace(title))
        {
            texts.Insert(0, new MermaidLayoutText(title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Pie,
            Width = totalW,
            Height = totalH,
            Title = title,
            Shapes = shapes,
            Texts = texts
        };
    }

    public static MermaidLayoutDiagram LayoutGantt(MermaidDiagramDocument doc, MermaidLayoutOptions options)
    {
        MermaidGanttModel? gantt = doc.Gantt;
        if (gantt is null || gantt.Tasks.Count == 0)
        {
            return MermaidLayoutEngine.CreateUnknownFallback(doc.RawSource, doc.Title, options) with { Kind = MermaidDiagramKind.Gantt };
        }

        string? title = gantt.Title ?? doc.Title;
        double titleReserve = string.IsNullOrWhiteSpace(title) ? 0 : 34;

        var startDays = new Dictionary<string, double>(StringComparer.Ordinal);
        var endDays = new Dictionary<string, double>(StringComparer.Ordinal);
        DateTime? originDate = null;
        double fallbackCursor = 0;

        for (int i = 0; i < gantt.Tasks.Count; i++)
        {
            MermaidGanttTask t = gantt.Tasks[i];
            if (TryParseDate(t.StartToken, out DateTime parsedStart))
            {
                originDate ??= parsedStart;
            }
        }

        originDate ??= new DateTime(2026, 1, 1);

        for (int i = 0; i < gantt.Tasks.Count; i++)
        {
            MermaidGanttTask t = gantt.Tasks[i];
            double sDay;
            if (!string.IsNullOrWhiteSpace(t.StartToken) && t.StartToken.StartsWith("after ", StringComparison.OrdinalIgnoreCase))
            {
                string depId = t.StartToken[6..].Trim();
                sDay = endDays.TryGetValue(depId, out double depEnd) ? depEnd : fallbackCursor;
            }
            else if (TryParseDate(t.StartToken, out DateTime dt))
            {
                sDay = (dt - originDate.Value).TotalDays;
            }
            else
            {
                sDay = fallbackCursor;
            }

            double duration = ParseGanttDurationDays(t.DurationToken, originDate.Value, sDay);
            double eDay = sDay + Math.Max(0.5, duration);
            startDays[t.Id] = sDay;
            endDays[t.Id] = eDay;
            fallbackCursor = Math.Max(fallbackCursor, eDay);
        }

        double minDay = startDays.Values.Min();
        double maxDay = endDays.Values.Max();
        double totalDays = Math.Max(1, maxDay - minDay);

        double maxLabelW = 120;
        foreach (MermaidGanttTask t in gantt.Tasks)
        {
            (double lw, _) = MermaidLayoutEngine.MeasureText(t.Label, options.FontSize);
            maxLabelW = Math.Max(maxLabelW, lw + 18);
        }

        double leftColW = Math.Min(240, maxLabelW);
        double chartX = 24 + leftColW;
        double chartW = Math.Max(260, Math.Min(options.MaxCanvasWidth - chartX - 24, 560));
        double headerH = 26;
        double rowH = 34;
        double topY = 24 + titleReserve + headerH;

        var groups = new List<MermaidLayoutGroup>();
        var shapes = new List<MermaidLayoutShape>();
        var connectors = new List<MermaidLayoutConnector>();
        var texts = new List<MermaidLayoutText>();

        double totalW = chartX + chartW + 24;
        double totalH = topY + (gantt.Tasks.Count * rowH) + 28;

        if (!string.IsNullOrWhiteSpace(title))
        {
            texts.Add(new MermaidLayoutText(title, totalW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, MermaidLayoutEngine.TokenText));
        }

        // 垂直時間軸格線
        int tickCount = 4;
        for (int k = 0; k <= tickCount; k++)
        {
            double frac = (double)k / tickCount;
            double gx = chartX + (frac * chartW);
            double dayVal = minDay + (frac * totalDays);
            DateTime tickDate = originDate.Value.AddDays(Math.Round(dayVal));
            connectors.Add(new MermaidLayoutConnector(
                $"gantt_grid_{k}",
                [new MermaidPoint(gx, topY - 4), new MermaidPoint(gx, topY + (gantt.Tasks.Count * rowH))],
                MermaidEdgeLineStyle.Dotted,
                MermaidArrowHead.None,
                MermaidArrowHead.None,
                StrokeToken: MermaidLayoutEngine.TokenGroupBorder));
            texts.Add(new MermaidLayoutText(
                tickDate.ToString("MM-dd", CultureInfo.InvariantCulture),
                gx,
                topY - 14,
                Math.Max(10, options.FontSize - 2),
                MermaidTextAnchor.Middle,
                false,
                MermaidLayoutEngine.TokenMuted));
        }

        // 區段背景帶與任務長條
        string? activeSection = null;
        int secStartRow = 0;
        for (int i = 0; i <= gantt.Tasks.Count; i++)
        {
            string? sec = i < gantt.Tasks.Count ? gantt.Tasks[i].Section : null;
            if (i == gantt.Tasks.Count || !string.Equals(sec, activeSection, StringComparison.Ordinal))
            {
                if (activeSection is not null && i > secStartRow)
                {
                    double gy = topY + (secStartRow * rowH);
                    double gh = (i - secStartRow) * rowH;
                    groups.Add(new MermaidLayoutGroup($"sec_{secStartRow}", activeSection, 18, gy, totalW - 36, gh, MermaidLayoutEngine.TokenGroupBg, MermaidLayoutEngine.TokenGroupBorder, 6));
                }

                activeSection = sec;
                secStartRow = i;
            }
        }

        for (int i = 0; i < gantt.Tasks.Count; i++)
        {
            MermaidGanttTask task = gantt.Tasks[i];
            double rowCenterY = topY + (i * rowH) + (rowH * 0.5);
            texts.Add(new MermaidLayoutText(task.Label, chartX - 10, rowCenterY, options.FontSize - 0.5, MermaidTextAnchor.End, false, MermaidLayoutEngine.TokenText));

            double bx = chartX + (((startDays[task.Id] - minDay) / totalDays) * chartW);
            double bw = Math.Max(18, ((endDays[task.Id] - startDays[task.Id]) / totalDays) * chartW);
            double bh = 20;
            double by = rowCenterY - (bh * 0.5);

            string fillToken = task.Status is not null && task.Status.Contains("crit", StringComparison.Ordinal)
                ? MermaidLayoutEngine.SeriesTokens[3]
                : task.Status is not null && task.Status.Contains("active", StringComparison.Ordinal)
                    ? MermaidLayoutEngine.TokenAccent
                    : task.Status is not null && task.Status.Contains("done", StringComparison.Ordinal)
                        ? MermaidLayoutEngine.TokenMuted
                        : MermaidLayoutEngine.TokenNodeBorder;

            shapes.Add(new MermaidLayoutShape(
                $"gantt_task_{task.Id}",
                MermaidNodeShape.RoundedRectangle,
                bx,
                by,
                bw,
                bh,
                task.Label,
                fillToken,
                MermaidLayoutEngine.TokenNodeBorder,
                4,
                MermaidLayoutEngine.BuildShapePathData(MermaidNodeShape.RoundedRectangle, bx, by, bw, bh, 4)));
        }

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Gantt,
            Width = totalW,
            Height = totalH,
            Title = title,
            Groups = groups,
            Shapes = shapes,
            Connectors = connectors,
            Texts = texts
        };
    }

    private static readonly string[] GanttDateFormats = ["yyyy-MM-dd", "yyyy/MM/dd", "dd-MM-yyyy", "MM/dd/yyyy"];

    private static bool TryParseDate(string? token, out DateTime date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(token)) return false;
        return DateTime.TryParseExact(token.Trim(), GanttDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static double ParseGanttDurationDays(string? token, DateTime origin, double startDay)
    {
        if (string.IsNullOrWhiteSpace(token)) return 2;
        if (TryParseDate(token, out DateTime endDate))
        {
            return Math.Max(1, (endDate - origin).TotalDays - startDay);
        }

        string trimmed = token.Trim().ToLowerInvariant();
        if (trimmed.EndsWith('w') && double.TryParse(trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double weeks))
        {
            return Math.Max(1, weeks * 7);
        }

        if (trimmed.EndsWith('d') && double.TryParse(trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double days))
        {
            return Math.Max(0.5, days);
        }

        if (trimmed.EndsWith('h') && double.TryParse(trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double hours))
        {
            return Math.Max(0.25, hours / 24.0);
        }

        return 2;
    }
}
