using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaDateTimeFunctions
{
    internal static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["DATE"] = FnDate;
        map["DATEDIF"] = FnDateDif;
        map["DATEVALUE"] = FnDateValue;
        map["DAY"] = FnDay;
        map["DAYS"] = FnDays;
        map["DAYS360"] = FnDays360;
        map["EDATE"] = static (c, s, a) => FnEDateOrEoMonth(c, s, a, endOfMonth: false);
        map["EOMONTH"] = static (c, s, a) => FnEDateOrEoMonth(c, s, a, endOfMonth: true);
        map["HOUR"] = static (c, s, a) => FnTimePart(c, s, a, part: 0);
        map["MINUTE"] = static (c, s, a) => FnTimePart(c, s, a, part: 1);
        map["SECOND"] = static (c, s, a) => FnTimePart(c, s, a, part: 2);
        map["ISOWEEKNUM"] = FnIsoWeekNum;
        map["MONTH"] = FnMonth;
        map["YEAR"] = FnYear;
        map["NETWORKDAYS"] = static (c, s, a) => FnNetworkDaysCore(c, s, a, intl: false);
        map["NETWORKDAYS.INTL"] = static (c, s, a) => FnNetworkDaysCore(c, s, a, intl: true);
        map["NOW"] = FnNow;
        map["TODAY"] = FnToday;
        map["TIME"] = FnTime;
        map["TIMEVALUE"] = FnTimeValue;
        map["WEEKDAY"] = FnWeekday;
        map["WEEKNUM"] = FnWeekNum;
        map["WORKDAY"] = static (c, s, a) => FnWorkdayCore(c, s, a, intl: false);
        map["WORKDAY.INTL"] = static (c, s, a) => FnWorkdayCore(c, s, a, intl: true);
        map["YEARFRAC"] = FnYearFrac;
    }

    private static FormulaValue FnDate(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue yv = ctx.Eval(args[0], sheet);
        FormulaValue mv = ctx.Eval(args[1], sheet);
        FormulaValue dv = ctx.Eval(args[2], sheet);

        return FormulaTextFunctions.BroadcastTernary(yv, mv, dv, (yVal, mVal, dVal) =>
        {
            if (yVal.IsError) return yVal;
            if (mVal.IsError) return mVal;
            if (dVal.IsError) return dVal;
            if (!yVal.TryAsNumber(out double yd) || !mVal.TryAsNumber(out double md) || !dVal.TryAsNumber(out double dd))
                return FormulaValue.FromError(FormulaValue.ValueError);

            int year = (int)Math.Truncate(yd);
            int month = (int)Math.Truncate(md);
            int day = (int)Math.Truncate(dd);
            if (year < 0 || year >= 10000) return FormulaValue.FromError(FormulaValue.NumError);
            if (year < 1900) year += 1900;

            long totalMonths = (long)year * 12L + (month - 1L);
            long normYear = FloorDiv(totalMonths, 12L);
            int normMonth = (int)(totalMonths - normYear * 12L) + 1;
            if (normYear < 1900 || normYear > 9999) return FormulaValue.FromError(FormulaValue.NumError);

            double firstOfMonth = SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(
                new DateTime((int)normYear, normMonth, 1, 0, 0, 0, DateTimeKind.Unspecified),
                ctx.IsDate1904);
            double serial = firstOfMonth + (day - 1);
            if (serial < 0.0 || serial > GetMaxExcelSerial(ctx.IsDate1904)) return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(serial);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnDateDif(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue sv = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue ev = ctx.Eval(args[1], sheet).AsScalar();
        FormulaValue uv = ctx.Eval(args[2], sheet).AsScalar();
        if (sv.IsError) return sv;
        if (ev.IsError) return ev;
        if (uv.IsError) return uv;

        if (!TryCoerceDateSerial(sv, ctx.IsDate1904, out double startRaw) ||
            !TryCoerceDateSerial(ev, ctx.IsDate1904, out double endRaw))
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }

        double startSerial = Math.Floor(startRaw);
        double endSerial = Math.Floor(endRaw);
        if (startSerial < 0.0 || endSerial < 0.0 || startSerial > endSerial)
            return FormulaValue.FromError(FormulaValue.NumError);

        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(startSerial, ctx.IsDate1904, out int y1, out int m1, out int d1) ||
            !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(endSerial, ctx.IsDate1904, out int y2, out int m2, out int d2))
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        string unit = uv.AsString().Trim().ToUpperInvariant();
        switch (unit)
        {
            case "D":
                return FormulaValue.FromNumber(endSerial - startSerial);
            case "Y":
            {
                int years = y2 - y1;
                if (m2 < m1 || (m2 == m1 && d2 < d1)) years--;
                return FormulaValue.FromNumber(Math.Max(0, years));
            }
            case "M":
            {
                int months = (y2 - y1) * 12 + (m2 - m1);
                if (d2 < d1) months--;
                return FormulaValue.FromNumber(Math.Max(0, months));
            }
            case "YM":
            {
                int months = (m2 - m1) - (d2 < d1 ? 1 : 0);
                if (months < 0) months += 12;
                return FormulaValue.FromNumber(months);
            }
            case "YD":
            {
                int anchorYear = (m1 < m2 || (m1 == m2 && d1 <= d2)) ? y2 : y2 - 1;
                int clampedDay = d1 == 0 ? 0 : Math.Min(d1, ExcelDaysInMonth(Math.Max(1, anchorYear), m1, ctx.IsDate1904));
                double anchorSerial = ExcelDateToSerial(Math.Max(1, anchorYear), m1, clampedDay, ctx.IsDate1904);
                return FormulaValue.FromNumber(Math.Max(0.0, endSerial - anchorSerial));
            }
            case "MD":
            {
                if (d2 >= d1) return FormulaValue.FromNumber(d2 - d1);
                int prevMonth = m2 == 1 ? 12 : m2 - 1;
                int prevYear = m2 == 1 ? y2 - 1 : y2;
                int prevMonthDays = ExcelDaysInMonth(Math.Max(1, prevYear), prevMonth, ctx.IsDate1904);
                return FormulaValue.FromNumber(Math.Max(0, prevMonthDays - d1 + d2));
            }
            default:
                return FormulaValue.FromError(FormulaValue.NumError);
        }
    }

    private static FormulaValue FnDateValue(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), item =>
        {
            if (item.IsError) return item;
            if (item.Kind != FormulaValueKind.Text) return FormulaValue.FromError(FormulaValue.ValueError);
            return TryParseExcelDateString(item.TextValue, ctx.IsDate1904, includeTime: false, out double serial)
                ? FormulaValue.FromNumber(serial)
                : FormulaValue.FromError(FormulaValue.ValueError);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnTimeValue(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), item =>
        {
            if (item.IsError) return item;
            if (item.Kind != FormulaValueKind.Text) return FormulaValue.FromError(FormulaValue.ValueError);
            return TryParseExcelTimeString(item.TextValue, out double frac)
                ? FormulaValue.FromNumber(frac)
                : FormulaValue.FromError(FormulaValue.ValueError);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnDay(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), item =>
        {
            if (item.IsError) return item;
            if (!TryCoerceDateSerial(item, ctx.IsDate1904, out double serial))
                return FormulaValue.FromError(FormulaValue.ValueError);
            if (serial < 0.0 || !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(serial, ctx.IsDate1904, out _, out _, out int day))
                return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(day);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnMonth(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), item =>
        {
            if (item.IsError) return item;
            if (!TryCoerceDateSerial(item, ctx.IsDate1904, out double serial))
                return FormulaValue.FromError(FormulaValue.ValueError);
            if (serial < 0.0 || !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(serial, ctx.IsDate1904, out _, out int month, out _))
                return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(month);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnYear(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), item =>
        {
            if (item.IsError) return item;
            if (!TryCoerceDateSerial(item, ctx.IsDate1904, out double serial))
                return FormulaValue.FromError(FormulaValue.ValueError);
            if (serial < 0.0 || !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(serial, ctx.IsDate1904, out int year, out _, out _))
                return FormulaValue.FromError(FormulaValue.NumError);
            return FormulaValue.FromNumber(year);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnDays(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(
            ctx.Eval(args[0], sheet),
            ctx.Eval(args[1], sheet),
            (endVal, startVal) =>
            {
                if (endVal.IsError) return endVal;
                if (startVal.IsError) return startVal;
                if (!TryCoerceDateSerial(endVal, ctx.IsDate1904, out double endSer) ||
                    !TryCoerceDateSerial(startVal, ctx.IsDate1904, out double startSer))
                {
                    return FormulaValue.FromError(FormulaValue.ValueError);
                }
                return FormulaValue.FromNumber(Math.Truncate(endSer) - Math.Truncate(startSer));
            },
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnDays360(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue sv = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue ev = ctx.Eval(args[1], sheet).AsScalar();
        if (sv.IsError) return sv;
        if (ev.IsError) return ev;

        bool european = false;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue mv = ctx.Eval(args[2], sheet).AsScalar();
            if (mv.IsError) return mv;
            if (!mv.TryAsBoolean(out european)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        if (!TryCoerceDateSerial(sv, ctx.IsDate1904, out double startSer) ||
            !TryCoerceDateSerial(ev, ctx.IsDate1904, out double endSer))
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }
        double maxSerial = GetMaxExcelSerial(ctx.IsDate1904);
        if (startSer < 0.0 || startSer > maxSerial || endSer < 0.0 || endSer > maxSerial)
            return FormulaValue.FromError(FormulaValue.NumError);

        bool ok = european
            ? TryCalcDays360Eu(Math.Floor(startSer), Math.Floor(endSer), ctx.IsDate1904, out int days)
            : TryCalcDays360Us(Math.Floor(startSer), Math.Floor(endSer), ctx.IsDate1904, out days);
        return ok ? FormulaValue.FromNumber(days) : FormulaValue.FromError(FormulaValue.NumError);
    }

    private static FormulaValue FnEDateOrEoMonth(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool endOfMonth)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(
            ctx.Eval(args[0], sheet),
            ctx.Eval(args[1], sheet),
            (sv, mv) =>
            {
                if (sv.IsError) return sv;
                if (mv.IsError) return mv;
                if (!TryCoerceDateSerial(sv, ctx.IsDate1904, out double startSer) || !mv.TryAsNumber(out double md))
                    return FormulaValue.FromError(FormulaValue.ValueError);
                if (startSer < 0.0 || !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(startSer, ctx.IsDate1904, out int y, out int m, out int d))
                    return FormulaValue.FromError(FormulaValue.NumError);

                int delta = (int)Math.Truncate(md);
                return AddCalendarMonths(y, m, Math.Max(1, d), delta, endOfMonth, ctx.IsDate1904, out double result)
                    ? FormulaValue.FromNumber(result)
                    : FormulaValue.FromError(FormulaValue.NumError);
            },
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnTimePart(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int part)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), item =>
        {
            if (item.IsError) return item;
            double serial;
            if (item.Kind == FormulaValueKind.Text)
            {
                if (double.TryParse(item.TextValue.AsSpan().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double numSerial) &&
                    double.IsFinite(numSerial))
                {
                    serial = numSerial;
                }
                else if (TryParseExcelTimeString(item.TextValue, out double tf)) serial = tf;
                else if (TryParseExcelDateString(item.TextValue, ctx.IsDate1904, includeTime: true, out double ds)) serial = ds;
                else return FormulaValue.FromError(FormulaValue.ValueError);
            }
            else if (!item.TryAsNumber(out serial))
            {
                return FormulaValue.FromError(FormulaValue.ValueError);
            }

            if (serial < 0.0) return FormulaValue.FromError(FormulaValue.NumError);
            double frac = serial - Math.Floor(serial);
            int totalSec = (int)Math.Round(frac * 86400.0, MidpointRounding.AwayFromZero) % 86400;
            int val = part switch
            {
                0 => totalSec / 3600,
                1 => (totalSec / 60) % 60,
                _ => totalSec % 60
            };
            return FormulaValue.FromNumber(val);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnTime(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);
        return FormulaTextFunctions.BroadcastTernary(
            ctx.Eval(args[0], sheet),
            ctx.Eval(args[1], sheet),
            ctx.Eval(args[2], sheet),
            static (hv, mv, sv) =>
            {
                if (hv.IsError) return hv;
                if (mv.IsError) return mv;
                if (sv.IsError) return sv;
                if (!hv.TryAsNumber(out double hd) || !mv.TryAsNumber(out double md) || !sv.TryAsNumber(out double sd))
                    return FormulaValue.FromError(FormulaValue.ValueError);

                int h = (int)Math.Truncate(hd);
                int m = (int)Math.Truncate(md);
                int s = (int)Math.Truncate(sd);
                if (h > 32767 || m > 32767 || s > 32767 || h < -32768 || m < -32768 || s < -32768)
                    return FormulaValue.FromError(FormulaValue.NumError);

                long totalSec = h * 3600L + m * 60L + s;
                if (totalSec < 0) return FormulaValue.FromError(FormulaValue.NumError);
                return FormulaValue.FromNumber((totalSec % 86400L) / 86400.0);
            },
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnNow(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 0) return FormulaValue.FromError(FormulaValue.ValueError);
        DateTime now = GetDeterministicWallClockNow(ctx);
        return FormulaValue.FromNumber(SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(now, ctx.IsDate1904));
    }

    private static FormulaValue FnToday(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 0) return FormulaValue.FromError(FormulaValue.ValueError);
        DateTime today = GetDeterministicWallClockNow(ctx).Date;
        return FormulaValue.FromNumber(Math.Floor(SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(today, ctx.IsDate1904)));
    }

    private static DateTime GetDeterministicWallClockNow(EvalContext ctx)
    {
        if (ctx.Options.TimeProvider is not null)
        {
            if (!ctx.TimeProvider.LocalTimeZone.Equals(TimeZoneInfo.Local))
            {
                return ctx.TimeProvider.GetLocalNow().DateTime;
            }
            return ctx.TimeProvider.GetUtcNow().DateTime;
        }
        return ctx.TimeProvider.GetLocalNow().DateTime;
    }

    private static FormulaValue FnWeekday(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue dv = ctx.Eval(args[0], sheet);
        FormulaValue rv = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(1.0);

        return SpreadsheetFormulaEvaluator.BroadcastBinary(dv, rv, (dVal, rVal) =>
        {
            if (dVal.IsError) return dVal;
            if (rVal.IsError) return rVal;
            if (!TryCoerceDateSerial(dVal, ctx.IsDate1904, out double serial) || !rVal.TryAsNumber(out double rd))
                return FormulaValue.FromError(FormulaValue.ValueError);
            if (serial < 0.0 || serial > GetMaxExcelSerial(ctx.IsDate1904)) return FormulaValue.FromError(FormulaValue.NumError);

            int sun0 = GetExcelDayOfWeekSun0(serial, ctx.IsDate1904);
            int rt = (int)Math.Truncate(rd);
            int res = rt switch
            {
                1 or 17 => sun0 + 1,
                2 or 11 => ((sun0 + 6) % 7) + 1,
                3 => (sun0 + 6) % 7,
                12 => ((sun0 + 5) % 7) + 1,
                13 => ((sun0 + 4) % 7) + 1,
                14 => ((sun0 + 3) % 7) + 1,
                15 => ((sun0 + 2) % 7) + 1,
                16 => ((sun0 + 1) % 7) + 1,
                _ => -1
            };
            return res < 0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(res);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnIsoWeekNum(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(ctx.Eval(args[0], sheet), item =>
        {
            if (item.IsError) return item;
            if (!TryCoerceDateSerial(item, ctx.IsDate1904, out double serial))
                return FormulaValue.FromError(FormulaValue.ValueError);
            return TryComputeExcelIsoWeekNum(serial, ctx.IsDate1904, out int isoWeek)
                ? FormulaValue.FromNumber(isoWeek)
                : FormulaValue.FromError(FormulaValue.NumError);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnWeekNum(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue dv = ctx.Eval(args[0], sheet);
        FormulaValue rv = args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[1], sheet)
            : FormulaValue.FromNumber(1.0);

        return SpreadsheetFormulaEvaluator.BroadcastBinary(dv, rv, (dVal, rVal) =>
        {
            if (dVal.IsError) return dVal;
            if (rVal.IsError) return rVal;
            if (!TryCoerceDateSerial(dVal, ctx.IsDate1904, out double serial) || !rVal.TryAsNumber(out double rd))
                return FormulaValue.FromError(FormulaValue.ValueError);
            if (serial < 0.0 || !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(serial, ctx.IsDate1904, out int year, out _, out _))
                return FormulaValue.FromError(FormulaValue.NumError);

            double rtD = Math.Truncate(rd);
            if (!double.IsFinite(rtD) || rtD < 1.0 || rtD > 21.0) return FormulaValue.FromError(FormulaValue.NumError);
            int rt = (int)rtD;
            if (rt == 21)
            {
                return TryComputeExcelIsoWeekNum(serial, ctx.IsDate1904, out int isoWeek)
                    ? FormulaValue.FromNumber(isoWeek)
                    : FormulaValue.FromError(FormulaValue.NumError);
            }

            int startDow = rt switch
            {
                1 or 17 => 0,
                2 or 11 => 1,
                12 => 2,
                13 => 3,
                14 => 4,
                15 => 5,
                16 => 6,
                _ => -1
            };
            if (startDow < 0) return FormulaValue.FromError(FormulaValue.NumError);

            double wholeSerial = Math.Floor(serial);
            if (!ctx.IsDate1904 && wholeSerial == 0.0)
            {
                return FormulaValue.FromNumber(0.0);
            }

            double jan1Serial = SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(
                new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
                ctx.IsDate1904);
            int jan1Sun0 = GetExcelDayOfWeekSun0(jan1Serial, ctx.IsDate1904);
            int dayOfYear = (int)(wholeSerial - Math.Floor(jan1Serial)) + 1;
            int offset = (jan1Sun0 - startDow + 7) % 7;
            return FormulaValue.FromNumber((dayOfYear - 1 + offset) / 7 + 1);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnNetworkDaysCore(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool intl)
    {
        int maxArgs = intl ? 4 : 3;
        if (args.Count < 2 || args.Count > maxArgs) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue sv = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue ev = ctx.Eval(args[1], sheet).AsScalar();
        if (sv.IsError) return sv;
        if (ev.IsError) return ev;

        if (!TryCoerceDateSerial(sv, ctx.IsDate1904, out double startRaw) ||
            !TryCoerceDateSerial(ev, ctx.IsDate1904, out double endRaw))
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }

        double maxSerial = GetMaxExcelSerial(ctx.IsDate1904);
        if (startRaw < 0.0 || startRaw > maxSerial || endRaw < 0.0 || endRaw > maxSerial)
            return FormulaValue.FromError(FormulaValue.NumError);
        int startDay = (int)Math.Floor(startRaw);
        int endDay = (int)Math.Floor(endRaw);

        int weekendMask = 0b1100000; // Mon=bit0 .. Sun=bit6 -> Sat(bit5) & Sun(bit6)
        if (intl && args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue wv = ctx.Eval(args[2], sheet).AsScalar();
            if (wv.IsError) return wv;
            if (!TryParseWeekendMask(wv, out weekendMask, out string? wErr))
                return FormulaValue.FromError(wErr ?? FormulaValue.ValueError);
        }

        int holArgIdx = intl ? 3 : 2;
        HashSet<int>? holidays = null;
        if (args.Count > holArgIdx && args[holArgIdx] is not FormulaOmittedArgumentExpression)
        {
            if (!TryCollectHolidaySerials(ctx, sheet, args[holArgIdx], out holidays, out FormulaValue hErr))
                return hErr;
        }

        int sign = startDay <= endDay ? 1 : -1;
        int lo = Math.Min(startDay, endDay);
        int hi = Math.Max(startDay, endDay);
        int totalDays = hi - lo + 1;
        int fullWeeks = totalDays / 7;
        int remDays = totalDays % 7;

        int workdaysPerWeek = 0;
        for (int b = 0; b < 7; b++)
        {
            if ((weekendMask & (1 << b)) == 0) workdaysPerWeek++;
        }

        int count = fullWeeks * workdaysPerWeek;
        for (int i = 0; i < remDays; i++)
        {
            if (!IsWeekendDay(lo + fullWeeks * 7 + i, weekendMask, ctx.IsDate1904)) count++;
        }

        if (holidays is not null)
        {
            foreach (int h in holidays)
            {
                if (h >= lo && h <= hi && !IsWeekendDay(h, weekendMask, ctx.IsDate1904)) count--;
            }
        }

        return FormulaValue.FromNumber(sign * count);
    }

    private static FormulaValue FnWorkdayCore(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool intl)
    {
        int maxArgs = intl ? 4 : 3;
        if (args.Count < 2 || args.Count > maxArgs) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue sv = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue dv = ctx.Eval(args[1], sheet).AsScalar();
        if (sv.IsError) return sv;
        if (dv.IsError) return dv;

        if (!TryCoerceDateSerial(sv, ctx.IsDate1904, out double startRaw) || !dv.TryAsNumber(out double deltaD))
            return FormulaValue.FromError(FormulaValue.ValueError);

        double maxSerial = GetMaxExcelSerial(ctx.IsDate1904);
        if (startRaw < 0.0 || startRaw > maxSerial) return FormulaValue.FromError(FormulaValue.NumError);
        double truncatedDelta = Math.Truncate(deltaD);
        if (Math.Abs(truncatedDelta) > maxSerial * 7.0) return FormulaValue.FromError(FormulaValue.NumError);

        int current = (int)Math.Floor(startRaw);
        long remaining = (long)truncatedDelta;

        int weekendMask = 0b1100000;
        if (intl && args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue wv = ctx.Eval(args[2], sheet).AsScalar();
            if (wv.IsError) return wv;
            if (!TryParseWeekendMask(wv, out weekendMask, out string? wErr))
                return FormulaValue.FromError(wErr ?? FormulaValue.ValueError);
        }

        if (weekendMask == 0b1111111) return FormulaValue.FromError(FormulaValue.ValueError);

        int holArgIdx = intl ? 3 : 2;
        HashSet<int>? holidays = null;
        if (args.Count > holArgIdx && args[holArgIdx] is not FormulaOmittedArgumentExpression)
        {
            if (!TryCollectHolidaySerials(ctx, sheet, args[holArgIdx], out holidays, out FormulaValue hErr))
                return hErr;
        }

        if (remaining == 0) return FormulaValue.FromNumber(current);

        int step = remaining > 0 ? 1 : -1;
        long stepsLeft = Math.Abs(remaining);
        int maxSerialInt = (int)maxSerial;
        while (stepsLeft > 0)
        {
            current += step;
            if (current < 0 || current > maxSerialInt) return FormulaValue.FromError(FormulaValue.NumError);
            if (IsWeekendDay(current, weekendMask, ctx.IsDate1904)) continue;
            if (holidays is not null && holidays.Contains(current)) continue;
            stepsLeft--;
        }

        return FormulaValue.FromNumber(current);
    }

    private static FormulaValue FnYearFrac(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue sv = ctx.Eval(args[0], sheet).AsScalar();
        FormulaValue ev = ctx.Eval(args[1], sheet).AsScalar();
        if (sv.IsError) return sv;
        if (ev.IsError) return ev;

        int basis = 0;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue bv = ctx.Eval(args[2], sheet).AsScalar();
            if (bv.IsError) return bv;
            if (!bv.TryAsNumber(out double bd)) return FormulaValue.FromError(FormulaValue.ValueError);
            basis = (int)Math.Truncate(bd);
        }

        if (basis is < 0 or > 4) return FormulaValue.FromError(FormulaValue.NumError);
        if (!TryCoerceDateSerial(sv, ctx.IsDate1904, out double sSer) ||
            !TryCoerceDateSerial(ev, ctx.IsDate1904, out double eSer))
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }
        double maxSerial = GetMaxExcelSerial(ctx.IsDate1904);
        if (sSer < 0.0 || sSer > maxSerial || eSer < 0.0 || eSer > maxSerial)
            return FormulaValue.FromError(FormulaValue.NumError);

        return TryCalcYearFrac(Math.Floor(sSer), Math.Floor(eSer), basis, ctx.IsDate1904, out double yf)
            ? FormulaValue.FromNumber(yf)
            : FormulaValue.FromError(FormulaValue.NumError);
    }
}
