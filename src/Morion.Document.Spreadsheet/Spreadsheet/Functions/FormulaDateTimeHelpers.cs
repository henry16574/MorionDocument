using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaDateTimeFunctions
{
    private const double MaxExcelSerial = 2958465.9999999;
    private const double MaxExcelSerial1904 = 2957003.9999999;

    internal static double GetMaxExcelSerial(bool isDate1904) => isDate1904 ? MaxExcelSerial1904 : MaxExcelSerial;

    private static int ExcelDaysInMonth(int year, int month, bool isDate1904) =>
        month == 2 ? LastDayOfFeb(year, isDate1904) : DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month);

    private static double ExcelDateToSerial(int year, int month, int day, bool isDate1904)
    {
        if (!isDate1904 && year == 1900 && month == 2 && day == 29)
        {
            return 60.0;
        }
        if (day == 0)
        {
            return ExcelDateToSerial(year, month, 1, isDate1904) - 1.0;
        }
        return SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(
            new DateTime(Math.Clamp(year, 1, 9999), month, day, 0, 0, 0, DateTimeKind.Unspecified),
            isDate1904);
    }

    private static bool TryComputeExcelIsoWeekNum(double serial, bool isDate1904, out int isoWeek)
    {
        isoWeek = 0;
        if (!double.IsFinite(serial) || serial < 0.0 || serial > GetMaxExcelSerial(isDate1904))
        {
            return false;
        }

        double whole = Math.Floor(serial);
        if (!isDate1904 && whole <= 60.0)
        {
            // Excel 1900 calendar places 1900-01-01 (serial 1) on Sunday (ISO week 52 of 1899),
            // 1900-01-02..1900-01-08 (serials 2..8) in ISO week 1, and merges with Gregorian at serial 61 (1900-03-01 Thu, week 9).
            isoWeek = whole <= 1.0 ? 52 : (((int)whole - 2) / 7) + 1;
            return true;
        }

        if (!SpreadsheetFormulaEvaluator.ExcelSerialToDateTime(serial, isDate1904, out DateTime dt))
        {
            return false;
        }

        isoWeek = ISOWeek.GetWeekOfYear(dt);
        return true;
    }

    private static readonly string[] DateParseFormats =
    [
        "yyyy-MM-dd", "yyyy/MM/dd", "yyyy.MM.dd",
        "M/d/yyyy", "MM/dd/yyyy", "M-d-yyyy", "MM-dd-yyyy",
        "d-MMM-yyyy", "dd-MMM-yyyy", "d MMM yyyy", "dd MMM yyyy",
        "MMM d, yyyy", "MMMM d, yyyy", "MMM dd, yyyy", "MMMM dd, yyyy",
        "d-MMMM-yyyy", "dd-MMMM-yyyy", "d MMMM yyyy", "dd MMMM yyyy",
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd H:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm",
        "yyyy-MM-ddTHH:mm:ss", "yyyy/MM/dd HH:mm:ss",
        "M/d/yyyy H:mm:ss", "M/d/yyyy h:mm:ss tt", "M/d/yyyy h:mm tt",
        "d-MMM-yyyy H:mm:ss", "d-MMM-yyyy h:mm:ss tt"
    ];

    private static readonly string[] TimeParseFormats =
    [
        "H:mm:ss", "HH:mm:ss", "H:mm", "HH:mm",
        "h:mm:ss tt", "hh:mm:ss tt", "h:mm tt", "hh:mm tt",
        "h tt", "hh tt", "H:mm:ss.fff", "HH:mm:ss.fff"
    ];

    internal static int GetExcelDayOfWeekSun0(double serial, bool isDate1904)
    {
        int whole = (int)Math.Floor(serial);
        int shifted = whole + (isDate1904 ? 5 : 6);
        int mod = shifted % 7;
        return mod < 0 ? mod + 7 : mod;
    }

    internal static bool TryCoerceDateSerial(FormulaValue value, bool isDate1904, out double serial)
    {
        if (value.Kind == FormulaValueKind.Number) { serial = value.NumberValue; return true; }
        if (value.Kind == FormulaValueKind.Empty) { serial = 0.0; return true; }
        if (value.Kind == FormulaValueKind.Text)
        {
            if (double.TryParse(value.TextValue.AsSpan().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out serial) &&
                double.IsFinite(serial))
                return true;
            return TryParseExcelDateString(value.TextValue, isDate1904, includeTime: true, out serial);
        }
        serial = 0.0;
        return false;
    }

    internal static bool TryParseExcelDateString(string text, bool isDate1904, bool includeTime, out double serial)
    {
        serial = 0.0;
        string trimmed = text.Trim();
        if (trimmed.Length == 0) return false;

        if (!isDate1904 && (trimmed.Equals("1900-02-29", StringComparison.Ordinal) || trimmed.Equals("2/29/1900", StringComparison.Ordinal)))
        {
            serial = 60.0;
            return true;
        }

        if (DateTime.TryParseExact(trimmed, DateParseFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime dt) ||
            DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt))
        {
            if (dt.Year < (isDate1904 ? 1904 : 1900)) return false;
            double full = SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(includeTime ? dt : dt.Date, isDate1904);
            serial = includeTime ? full : Math.Floor(full);
            return serial >= 0.0 && serial <= GetMaxExcelSerial(isDate1904);
        }
        return false;
    }

    internal static bool TryParseExcelTimeString(string text, out double frac)
    {
        frac = 0.0;
        string trimmed = text.Trim();
        if (trimmed.Length == 0) return false;

        if (DateTime.TryParseExact(trimmed, TimeParseFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out DateTime dt) ||
            DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out dt))
        {
            frac = dt.TimeOfDay.TotalDays;
            return frac is >= 0.0 and < 1.0;
        }
        return false;
    }

    internal static bool TryCalcDays360Us(double startSerial, double endSerial, bool isDate1904, out int days)
    {
        days = 0;
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(startSerial, isDate1904, out int y1, out int m1, out int d1) ||
            !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(endSerial, isDate1904, out int y2, out int m2, out int d2))
        {
            return false;
        }

        bool startEndOfFeb = m1 == 2 && d1 == LastDayOfFeb(y1, isDate1904);
        bool endEndOfFeb = m2 == 2 && d2 == LastDayOfFeb(y2, isDate1904);

        if (startEndOfFeb) d1 = 30;
        if (startEndOfFeb && endEndOfFeb) d2 = 30;
        if (d1 == 31) d1 = 30;
        if (d2 == 31 && d1 == 30) d2 = 30;

        days = (y2 - y1) * 360 + (m2 - m1) * 30 + (d2 - d1);
        return true;
    }

    internal static int CalcDays360Us(double startSerial, double endSerial, bool isDate1904) =>
        TryCalcDays360Us(startSerial, endSerial, isDate1904, out int days) ? days : 0;

    internal static bool TryCalcDays360Eu(double startSerial, double endSerial, bool isDate1904, out int days)
    {
        days = 0;
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(startSerial, isDate1904, out int y1, out int m1, out int d1) ||
            !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(endSerial, isDate1904, out int y2, out int m2, out int d2))
        {
            return false;
        }

        if (d1 == 31) d1 = 30;
        if (d2 == 31) d2 = 30;
        days = (y2 - y1) * 360 + (m2 - m1) * 30 + (d2 - d1);
        return true;
    }

    internal static int CalcDays360Eu(double startSerial, double endSerial, bool isDate1904) =>
        TryCalcDays360Eu(startSerial, endSerial, isDate1904, out int days) ? days : 0;

    internal static bool TryCalcYearFrac(double startSerial, double endSerial, int basis, bool isDate1904, out double yearFrac)
    {
        yearFrac = 0.0;
        double maxSerial = GetMaxExcelSerial(isDate1904);
        if (!double.IsFinite(startSerial) || !double.IsFinite(endSerial) ||
            startSerial < 0.0 || startSerial > maxSerial || endSerial < 0.0 || endSerial > maxSerial)
        {
            return false;
        }

        if (startSerial > endSerial) (startSerial, endSerial) = (endSerial, startSerial);
        if (startSerial == endSerial) return true;

        switch (basis)
        {
            case 0:
                if (!TryCalcDays360Us(startSerial, endSerial, isDate1904, out int usDays)) return false;
                yearFrac = usDays / 360.0;
                return true;
            case 2:
                yearFrac = (endSerial - startSerial) / 360.0;
                return true;
            case 3:
                yearFrac = (endSerial - startSerial) / 365.0;
                return true;
            case 4:
                if (!TryCalcDays360Eu(startSerial, endSerial, isDate1904, out int euDays)) return false;
                yearFrac = euDays / 360.0;
                return true;
            default:
                return TryCalcYearFracActualActual(startSerial, endSerial, isDate1904, out yearFrac);
        }
    }

    internal static double CalcYearFrac(double startSerial, double endSerial, int basis, bool isDate1904) =>
        TryCalcYearFrac(startSerial, endSerial, basis, isDate1904, out double yf) ? yf : double.NaN;

    private static bool TryCalcYearFracActualActual(double startSerial, double endSerial, bool isDate1904, out double yearFrac)
    {
        yearFrac = 0.0;
        if (!SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(startSerial, isDate1904, out int y1, out int m1, out int d1) ||
            !SpreadsheetFormulaEvaluator.TryDecomposeExcelDate(endSerial, isDate1904, out int y2, out int m2, out int d2))
        {
            return false;
        }

        double actualDays = endSerial - startSerial;
        if (y1 == y2)
        {
            yearFrac = actualDays / (IsExcelLeapYear(y1, isDate1904) ? 366.0 : 365.0);
            return true;
        }

        bool withinOneYear = y2 == y1 + 1 && (m2 < m1 || (m2 == m1 && d2 <= d1));
        if (withinOneYear)
        {
            bool includesFeb29 =
                (IsExcelLeapYear(y1, isDate1904) && (m1 < 2 || (m1 == 2 && d1 <= 29))) ||
                (IsExcelLeapYear(y2, isDate1904) && (m2 > 2 || (m2 == 2 && d2 == 29)));
            yearFrac = actualDays / (includesFeb29 ? 366.0 : 365.0);
            return true;
        }

        double totalDaysInYears = 0.0;
        for (int y = y1; y <= y2; y++) totalDaysInYears += IsExcelLeapYear(y, isDate1904) ? 366.0 : 365.0;
        double avgYearDays = totalDaysInYears / (y2 - y1 + 1);
        yearFrac = actualDays / avgYearDays;
        return true;
    }

    internal static bool AddCalendarMonths(
        int year,
        int month,
        int day,
        int deltaMonths,
        bool endOfMonth,
        bool isDate1904,
        out double serial)
    {
        serial = 0.0;
        long totalMonths = (long)year * 12L + (month - 1L) + deltaMonths;
        long targetYear = FloorDiv(totalMonths, 12L);
        int targetMonth = (int)(totalMonths - targetYear * 12L) + 1;
        if (targetYear < (isDate1904 ? 1904 : 1900) || targetYear > 9999) return false;

        int maxDay = targetYear == 1900 && targetMonth == 2 && !isDate1904
            ? 29
            : DateTime.DaysInMonth((int)targetYear, targetMonth);
        int targetDay = endOfMonth ? maxDay : Math.Min(day, maxDay);

        if (!isDate1904 && targetYear == 1900 && targetMonth == 2 && targetDay == 29)
        {
            serial = 60.0;
            return true;
        }

        DateTime dt = new((int)targetYear, targetMonth, targetDay, 0, 0, 0, DateTimeKind.Unspecified);
        serial = Math.Floor(SpreadsheetFormulaEvaluator.DateTimeToExcelSerial(dt, isDate1904));
        return serial >= 0.0 && serial <= GetMaxExcelSerial(isDate1904);
    }

    private static bool IsExcelLeapYear(int year, bool isDate1904) =>
        (!isDate1904 && year == 1900) || DateTime.IsLeapYear(Math.Clamp(year, 1, 9999));

    private static int LastDayOfFeb(int year, bool isDate1904) =>
        IsExcelLeapYear(year, isDate1904) ? 29 : 28;

    private static bool TryParseWeekendMask(FormulaValue val, out int mask, out string? errorCode)
    {
        mask = 0;
        errorCode = null;
        if (val.Kind == FormulaValueKind.Text)
        {
            string s = val.TextValue;
            if (s.Length != 7) { errorCode = FormulaValue.ValueError; return false; }
            int bits = 0;
            for (int i = 0; i < 7; i++)
            {
                if (s[i] == '1') bits |= 1 << i;
                else if (s[i] != '0') { errorCode = FormulaValue.ValueError; return false; }
            }
            if (bits == 0b1111111) { errorCode = FormulaValue.ValueError; return false; }
            mask = bits;
            return true;
        }

        if (!val.TryAsNumber(out double num)) { errorCode = FormulaValue.ValueError; return false; }
        int code = (int)Math.Truncate(num);
        mask = code switch
        {
            1 => 0b1100000,
            2 => 0b1000001,
            3 => 0b0000011,
            4 => 0b0000110,
            5 => 0b0001100,
            6 => 0b0011000,
            7 => 0b0110000,
            11 => 0b1000000,
            12 => 0b0000001,
            13 => 0b0000010,
            14 => 0b0000100,
            15 => 0b0001000,
            16 => 0b0010000,
            17 => 0b0100000,
            _ => -1
        };
        if (mask < 0) { errorCode = FormulaValue.NumError; return false; }
        return true;
    }

    private static bool IsWeekendDay(int serialDay, int weekendMask, bool isDate1904)
    {
        int sun0 = GetExcelDayOfWeekSun0(serialDay, isDate1904);
        int mon0 = (sun0 + 6) % 7;
        return (weekendMask & (1 << mon0)) != 0;
    }

    private static bool TryCollectHolidaySerials(
        EvalContext ctx,
        string sheet,
        FormulaExpression expr,
        out HashSet<int>? holidays,
        out FormulaValue error)
    {
        holidays = new HashSet<int>();
        error = FormulaValue.Empty;
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, expr, sheet, out FormulaValue[,]? mat, out FormulaValue? err))
        {
            error = err ?? FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }

        for (int r = 0; r < mat!.GetLength(0); r++)
        {
            for (int c = 0; c < mat.GetLength(1); c++)
            {
                FormulaValue cell = mat[r, c];
                if (cell.IsError) { error = cell; return false; }
                if (cell.Kind == FormulaValueKind.Empty) continue;
                if (!TryCoerceDateSerial(cell, ctx.IsDate1904, out double d))
                {
                    error = FormulaValue.FromError(FormulaValue.ValueError);
                    return false;
                }
                holidays.Add((int)Math.Floor(d));
            }
        }
        return true;
    }

    private static long FloorDiv(long a, long b)
    {
        long q = a / b;
        long r = a % b;
        if (r != 0 && (a < 0) != (b < 0)) q--;
        return q;
    }
}
