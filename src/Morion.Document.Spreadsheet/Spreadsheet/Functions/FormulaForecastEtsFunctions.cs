using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel AAA Exponential Triple Smoothing (<c>FORECAST.ETS</c>, <c>FORECAST.ETS.CONFINT</c>,
/// <c>FORECAST.ETS.SEASONALITY</c>, <c>FORECAST.ETS.STAT</c>) functions.
/// </summary>
internal static class FormulaForecastEtsFunctions
{
    private static readonly double[] EtsAlphaGrid = [0.1, 0.25, 0.45, 0.7, 0.9];
    private static readonly double[] EtsBetaGrid = [0.0, 0.1, 0.25, 0.45];
    private static readonly double[] EtsGammaSeasonalGrid = [0.05, 0.2, 0.4, 0.6];
    private static readonly double[] EtsGammaZeroGrid = [0.0];

    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["FORECAST.ETS"] = FnForecastEts;
        map["FORECAST.ETS.CONFINT"] = FnForecastEtsConfInt;
        map["FORECAST.ETS.SEASONALITY"] = FnForecastEtsSeasonality;
        map["FORECAST.ETS.STAT"] = FnForecastEtsStat;
    }

    private sealed record EtsModel(
        double[] Series,
        double StartTime,
        double Step,
        int Seasonality,
        double Alpha,
        double Beta,
        double Gamma,
        double Level,
        double Trend,
        double[] Seasonals,
        double Mae,
        double Rmse,
        double Smape,
        double Mase);

    private static bool TryBuildEtsSeries(
        EvalContext ctx,
        string sheet,
        FormulaExpression valuesExpr,
        FormulaExpression timelineExpr,
        int dataCompletion,
        int aggregation,
        out double[] series,
        out double t0,
        out double step,
        out FormulaValue? error)
    {
        series = [];
        t0 = 0.0;
        step = 1.0;
        error = null;

        if (dataCompletion is not (0 or 1) || aggregation is < 1 or > 7)
        {
            error = FormulaValue.FromError(FormulaValue.NumError);
            return false;
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, valuesExpr, sheet, out FormulaValue[,]? vArr, out error)) return false;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, timelineExpr, sheet, out FormulaValue[,]? tArr, out error)) return false;

        int len1 = vArr!.GetLength(0) * vArr.GetLength(1);
        int len2 = tArr!.GetLength(0) * tArr.GetLength(1);
        if (len1 != len2) { error = FormulaValue.FromError(FormulaValue.NotAvailableError); return false; }

        int c1 = vArr.GetLength(1);
        int c2 = tArr.GetLength(1);
        var grouped = new SortedDictionary<double, (List<double> Nums, int NonEmpty)>();
        for (int i = 0; i < len1; i++)
        {
            FormulaValue vv = vArr[i / c1, i % c1];
            FormulaValue tv = tArr[i / c2, i % c2];
            if (vv.IsError) { error = vv; return false; }
            if (tv.IsError) { error = tv; return false; }
            if (tv.Kind == FormulaValueKind.Empty) continue;
            if (!TryCoerceTimeValue(tv, ctx.IsDate1904, out double tVal))
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }
            if (vv.Kind == FormulaValueKind.Empty) continue;

            if (!grouped.TryGetValue(tVal, out (List<double> Nums, int NonEmpty) bucket))
            {
                bucket = (new List<double>(), 0);
            }
            if (vv.Kind == FormulaValueKind.Number) bucket.Nums.Add(vv.NumberValue);
            bucket.NonEmpty++;
            grouped[tVal] = bucket;
        }
        if (grouped.Count < 2) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }

        var uniqT = new List<double>(grouped.Count);
        var uniqY = new List<double>(grouped.Count);
        foreach (KeyValuePair<double, (List<double> Nums, int NonEmpty)> kvp in grouped)
        {
            if (kvp.Value.Nums.Count == 0 && aggregation != 3) continue;
            uniqT.Add(kvp.Key);
            uniqY.Add(AggregateBucket(kvp.Value.Nums, kvp.Value.NonEmpty, aggregation));
        }
        if (uniqT.Count < 2) { error = FormulaValue.FromError(FormulaValue.NumError); return false; }

        double minDiff = double.PositiveInfinity;
        for (int i = 1; i < uniqT.Count; i++)
        {
            double diff = uniqT[i] - uniqT[i - 1];
            if (diff > 1e-9 && diff < minDiff) minDiff = diff;
        }
        if (double.IsInfinity(minDiff) || minDiff <= 0.0) { error = FormulaValue.FromError(FormulaValue.NumError); return false; }

        t0 = uniqT[0];
        step = minDiff;
        double span = (uniqT[^1] - t0) / step;
        int totalSteps = (int)Math.Round(span) + 1;
        if (totalSteps > 100_000 || totalSteps < 2) { error = FormulaValue.FromError(FormulaValue.NumError); return false; }

        var grid = new double[totalSteps];
        var present = new bool[totalSteps];
        for (int i = 0; i < uniqT.Count; i++)
        {
            double rel = (uniqT[i] - t0) / step;
            int idx = (int)Math.Round(rel);
            if (Math.Abs(rel - idx) > 1e-4 || idx < 0 || idx >= totalSteps)
            {
                error = FormulaValue.FromError(FormulaValue.NumError);
                return false;
            }
            grid[idx] = uniqY[i];
            present[idx] = true;
        }

        for (int i = 0; i < totalSteps; i++)
        {
            if (present[i]) continue;
            if (dataCompletion == 0) { grid[i] = 0.0; continue; }
            int prev = i - 1;
            int next = i + 1;
            while (next < totalSteps && !present[next]) next++;
            double frac = (double)(i - prev) / (next - prev);
            grid[i] = grid[prev] + frac * (grid[next] - grid[prev]);
        }

        series = grid;
        return true;
    }

    private static bool TryCoerceTimeValue(FormulaValue v, bool isDate1904, out double serial)
    {
        if (v.Kind == FormulaValueKind.Number && double.IsFinite(v.NumberValue)) { serial = v.NumberValue; return true; }
        if (v.Kind == FormulaValueKind.Text)
        {
            ReadOnlySpan<char> span = v.TextValue.AsSpan().Trim();
            if (double.TryParse(span, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out serial) &&
                double.IsFinite(serial))
                return true;
            if (DateTime.TryParse(span, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
            {
                serial = ExcelDateHelper.ToExcelSerial(dt, isDate1904);
                return true;
            }
        }
        serial = 0.0;
        return false;
    }

    private static bool TryEvalTimeTarget(EvalContext ctx, string sheet, FormulaExpression expr, out double target, out FormulaValue? error)
    {
        target = 0.0;
        error = null;
        FormulaValue v = ctx.Eval(expr, sheet);
        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
        if (v.IsError) { error = v; return false; }
        if (!TryCoerceTimeValue(v, ctx.IsDate1904, out target))
        {
            error = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }
        return true;
    }

    private static double AggregateBucket(List<double> b, int nonEmptyCount, int agg)
    {
        // Excel aggregation parameter resolves duplicate timestamps; a unique single observation retains its value.
        if (nonEmptyCount == 1 && b.Count == 1) return b[0];
        switch (agg)
        {
            case 2: return b.Count;
            case 3: return nonEmptyCount;
            case 4: { double m = b[0]; for (int i = 1; i < b.Count; i++) if (b[i] > m) m = b[i]; return m; }
            case 5: { b.Sort(); int mid = b.Count / 2; return b.Count % 2 == 1 ? b[mid] : 0.5 * (b[mid - 1] + b[mid]); }
            case 6: { double m = b[0]; for (int i = 1; i < b.Count; i++) if (b[i] < m) m = b[i]; return m; }
            case 7: { double s = 0.0; for (int i = 0; i < b.Count; i++) s += b[i]; return s; }
            default: { double s = 0.0; for (int i = 0; i < b.Count; i++) s += b[i]; return s / b.Count; }
        }
    }

    private static int DetectSeasonality(double[] y)
    {
        int n = y.Length;
        if (n < 6) return 0;

        double mx = (n - 1) * 0.5, my = 0.0;
        for (int i = 0; i < n; i++) my += y[i];
        my /= n;
        double sxx = 0.0, sxy = 0.0;
        for (int i = 0; i < n; i++)
        {
            double dx = i - mx;
            sxx += dx * dx;
            sxy += dx * (y[i] - my);
        }
        double slope = sxx > 0.0 ? sxy / sxx : 0.0;
        double intercept = my - slope * mx;
        var detrended = new double[n];
        double denom = 0.0;
        for (int i = 0; i < n; i++)
        {
            detrended[i] = y[i] - (intercept + slope * i);
            denom += detrended[i] * detrended[i];
        }
        if (denom < 1e-12) return 0;

        int maxLag = Math.Min(n / 2, 128);
        var acf = new double[maxLag + 1];
        for (int lag = 1; lag <= maxLag; lag++)
        {
            double num = 0.0, sumA2 = 0.0, sumB2 = 0.0;
            for (int i = 0; i < n - lag; i++)
            {
                double a = detrended[i];
                double b = detrended[i + lag];
                num += a * b;
                sumA2 += a * a;
                sumB2 += b * b;
            }
            double dLag = Math.Sqrt(sumA2 * sumB2);
            acf[lag] = dLag > 1e-12 ? num / dLag : 0.0;
        }

        int bestLag = 0;
        double bestR = 0.35;
        for (int lag = 2; lag <= maxLag; lag++)
        {
            bool isPeak = acf[lag] >= acf[lag - 1] && (lag == maxLag || acf[lag] >= acf[lag + 1]);
            if (isPeak && acf[lag] > bestR + 1e-6)
            {
                bestR = acf[lag];
                bestLag = lag;
            }
        }
        return bestLag;
    }

    private static EtsModel FitEtsModel(double[] y, double t0, double step, int requestedSeasonality)
    {
        int n = y.Length;
        int season = requestedSeasonality == 1 ? DetectSeasonality(y) : requestedSeasonality;
        if (season < 2 || season * 2 > n) season = 0;

        double[] gammaGrid = season > 0 ? EtsGammaSeasonalGrid : EtsGammaZeroGrid;

        double bestMse = double.PositiveInfinity;
        EtsModel? best = null;
        for (int ia = 0; ia < EtsAlphaGrid.Length; ia++)
            for (int ib = 0; ib < EtsBetaGrid.Length; ib++)
                for (int ig = 0; ig < gammaGrid.Length; ig++)
                {
                    EtsModel cand = SimulateEts(y, t0, step, season, EtsAlphaGrid[ia], EtsBetaGrid[ib], gammaGrid[ig], out double mse);
                    if (best is null || mse < bestMse) { bestMse = mse; best = cand; }
                }

        if (!double.IsFinite(bestMse))
        {
            return best!;
        }

        double a = best!.Alpha, b = best.Beta, g = best.Gamma;
        double delta = 0.08;
        for (int round = 0; round < 4; round++)
        {
            for (int da = -1; da <= 1; da++)
                for (int db = -1; db <= 1; db++)
                    for (int dg = (season > 0 ? -1 : 0); dg <= (season > 0 ? 1 : 0); dg++)
                    {
                        double ca = Math.Clamp(a + da * delta, 0.001, 0.999);
                        double cb = Math.Clamp(b + db * delta, 0.0, 0.999);
                        double cg = season > 0 ? Math.Clamp(g + dg * delta, 0.0, 1.0 - ca) : 0.0;
                        EtsModel cand = SimulateEts(y, t0, step, season, ca, cb, cg, out double mse);
                        if (mse < bestMse) { bestMse = mse; best = cand; }
                    }
            a = best.Alpha; b = best.Beta; g = best.Gamma;
            delta *= 0.5;
        }
        return best;
    }

    private static EtsModel SimulateEts(double[] y, double t0, double step, int season, double alpha, double beta, double gamma, out double mse)
    {
        int n = y.Length;
        double level, trend;
        double[] s = season > 0 ? new double[season] : [];

        if (season > 0)
        {
            double avg1 = 0.0, avg2 = 0.0;
            for (int i = 0; i < season; i++) { avg1 += y[i]; avg2 += y[season + i]; }
            avg1 /= season; avg2 /= season;
            level = avg1;
            trend = (avg2 - avg1) / season;
            for (int i = 0; i < season; i++) s[i] = y[i] - avg1;
        }
        else
        {
            level = y[0];
            trend = n > 1 ? y[1] - y[0] : 0.0;
        }

        double sse = 0.0, sae = 0.0, smapeSum = 0.0;
        int startIdx = season > 0 ? season : 1;
        int count = 0;
        for (int t = startIdx; t < n; t++)
        {
            double sPrev = season > 0 ? s[t % season] : 0.0;
            double yHat = level + trend + sPrev;
            double err = y[t] - yHat;
            sse += err * err;
            sae += Math.Abs(err);
            double denom = Math.Abs(y[t]) + Math.Abs(yHat);
            if (denom > 0.0) smapeSum += 2.0 * Math.Abs(err) / denom;
            count++;

            double newLevel = alpha * (y[t] - sPrev) + (1.0 - alpha) * (level + trend);
            double newTrend = beta * (newLevel - level) + (1.0 - beta) * trend;
            if (season > 0) s[t % season] = gamma * (y[t] - newLevel) + (1.0 - gamma) * sPrev;
            level = newLevel;
            trend = newTrend;
        }

        double naiveDiff = 0.0;
        int naiveLag = season > 0 ? season : 1;
        for (int t = naiveLag; t < n; t++) naiveDiff += Math.Abs(y[t] - y[t - naiveLag]);
        double naiveMae = n > naiveLag ? naiveDiff / (n - naiveLag) : 1.0;

        mse = count > 0 ? sse / count : 0.0;
        double mae = count > 0 ? sae / count : 0.0;
        double rmse = Math.Sqrt(mse);
        double smape = count > 0 ? smapeSum / count : 0.0;
        double mase = naiveMae > 0.0 ? mae / naiveMae : 0.0;
        return new EtsModel(y, t0, step, season, alpha, beta, gamma, level, trend, s, mae, rmse, smape, mase);
    }

    private static FormulaValue FnForecastEts(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalTimeTarget(ctx, sheet, args[0], out double targetDate, out FormulaValue? err)) return err!.Value;
        if (!TryEvalOptionalEtsArgs(ctx, sheet, args, 3, out int seasonality, out int dataCompletion, out int aggregation, out err)) return err!.Value;

        if (!TryBuildEtsSeries(ctx, sheet, args[1], args[2], dataCompletion, aggregation, out double[] series, out double t0, out double step, out err))
            return err!.Value;
        double lastTime = t0 + (series.Length - 1) * step;
        if (targetDate < t0) return FormulaValue.FromError(FormulaValue.NumError);

        EtsModel model = FitEtsModel(series, t0, step, seasonality);
        double h = (targetDate - lastTime) / step;
        double idxD = Math.Round((targetDate - t0) / step);
        if (!double.IsFinite(h) || !double.IsFinite(idxD))
            return FormulaValue.FromError(FormulaValue.NumError);

        int seasonIdx = 0;
        if (model.Seasonality > 0)
        {
            double rem = ((idxD % model.Seasonality) + model.Seasonality) % model.Seasonality;
            if (!double.IsFinite(rem)) return FormulaValue.FromError(FormulaValue.NumError);
            seasonIdx = (int)rem;
            if ((uint)seasonIdx >= (uint)model.Seasonality) seasonIdx = 0;
        }
        double seasonal = model.Seasonality > 0 ? model.Seasonals[seasonIdx] : 0.0;
        double forecast = model.Level + h * model.Trend + seasonal;
        return double.IsFinite(forecast)
            ? FormulaValue.FromNumber(forecast)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnForecastEtsSeasonality(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        int dataCompletion = 1, aggregation = 1;
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double dcd, out FormulaValue? err)) return err!.Value;
            dataCompletion = (int)Math.Truncate(dcd);
        }
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out double aggD, out FormulaValue? err)) return err!.Value;
            aggregation = (int)Math.Truncate(aggD);
        }

        if (!TryBuildEtsSeries(ctx, sheet, args[0], args[1], dataCompletion, aggregation, out double[] series, out _, out _, out FormulaValue? sErr))
            return sErr!.Value;
        return FormulaValue.FromNumber(DetectSeasonality(series));
    }

    private static FormulaValue FnForecastEtsConfInt(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 7) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!TryEvalTimeTarget(ctx, sheet, args[0], out double targetDate, out FormulaValue? err)) return err!.Value;
        double confLevel = 0.95;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[3], out confLevel, out err)) return err!.Value;
            if (confLevel <= 0.0 || confLevel >= 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        }
        if (!TryEvalOptionalEtsArgs(ctx, sheet, args, 4, out int seasonality, out int dataCompletion, out int aggregation, out err)) return err!.Value;

        if (!TryBuildEtsSeries(ctx, sheet, args[1], args[2], dataCompletion, aggregation, out double[] series, out double t0, out double step, out err))
            return err!.Value;
        double lastTime = t0 + (series.Length - 1) * step;
        if (targetDate < t0) return FormulaValue.FromError(FormulaValue.NumError);

        EtsModel model = FitEtsModel(series, t0, step, seasonality);
        double hD = Math.Max(1.0, Math.Ceiling((targetDate - lastTime) / step));
        if (!double.IsFinite(hD)) return FormulaValue.FromError(FormulaValue.NumError);

        // O(1) closed-form evaluation of sum_{j=1}^{h-1} c_j^2 where c_j = alpha + j*alpha*beta (+ gamma when m | j).
        double n = hD - 1.0;
        double a = model.Alpha;
        double b = model.Alpha * model.Beta;
        double s1 = 0.5 * n * (n + 1.0);
        double s2 = n * (n + 1.0) * ((2.0 * n) + 1.0) / 6.0;
        double sumC2 = 1.0 + (n * a * a) + (2.0 * a * b * s1) + (b * b * s2);
        if (model.Seasonality > 0)
        {
            int m = model.Seasonality;
            double k = Math.Floor(n / m);
            if (k >= 1.0)
            {
                double g = model.Gamma;
                sumC2 += (k * ((g * g) + (2.0 * g * a))) + (g * b * m * k * (k + 1.0));
            }
        }

        double z = -FormulaSpecialMath.NormalInv(0.5 * (1.0 - confLevel));
        double ci = z * model.Rmse * Math.Sqrt(sumC2);
        return double.IsFinite(ci)
            ? FormulaValue.FromNumber(ci)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnForecastEtsStat(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[2], out double statD, out FormulaValue? err)) return err!.Value;
        int statType = (int)Math.Truncate(statD);
        if (statType is < 1 or > 8) return FormulaValue.FromError(FormulaValue.NumError);
        if (!TryEvalOptionalEtsArgs(ctx, sheet, args, 3, out int seasonality, out int dataCompletion, out int aggregation, out err)) return err!.Value;

        if (!TryBuildEtsSeries(ctx, sheet, args[0], args[1], dataCompletion, aggregation, out double[] series, out double t0, out double step, out err))
            return err!.Value;
        EtsModel m = FitEtsModel(series, t0, step, seasonality);
        double statVal = statType switch
        {
            1 => m.Alpha,
            2 => m.Beta,
            3 => m.Gamma,
            4 => m.Mase,
            5 => m.Smape,
            6 => m.Mae,
            7 => m.Rmse,
            _ => m.Step
        };
        return double.IsFinite(statVal)
            ? FormulaValue.FromNumber(statVal)
            : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static bool TryEvalOptionalEtsArgs(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int seasonIdx,
        out int seasonality,
        out int dataCompletion,
        out int aggregation,
        out FormulaValue? error)
    {
        seasonality = 1;
        dataCompletion = 1;
        aggregation = 1;
        error = null;
        if (args.Count > seasonIdx && args[seasonIdx] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[seasonIdx], out double sd, out error)) return false;
            seasonality = (int)Math.Truncate(sd);
            if (seasonality < 0) { error = FormulaValue.FromError(FormulaValue.NumError); return false; }
        }
        if (args.Count > seasonIdx + 1 && args[seasonIdx + 1] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[seasonIdx + 1], out double dcd, out error)) return false;
            dataCompletion = (int)Math.Truncate(dcd);
        }
        if (args.Count > seasonIdx + 2 && args[seasonIdx + 2] is not FormulaOmittedArgumentExpression)
        {
            if (!FormulaMathFunctions.TryEvalNumber(ctx, sheet, args[seasonIdx + 2], out double aggD, out error)) return false;
            aggregation = (int)Math.Truncate(aggD);
        }
        return true;
    }
}
