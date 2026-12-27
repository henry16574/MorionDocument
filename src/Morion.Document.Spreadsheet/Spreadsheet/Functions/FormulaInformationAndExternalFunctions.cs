using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements Excel information functions (<c>ISBLANK</c>..<c>INFO</c>, <c>ERROR.TYPE</c>, <c>TYPE</c>)
/// and deterministic offline stubs for external/web/OLAP/COM functions (returning <c>#CONNECT!</c> or <c>#N/A</c>, never <c>#NAME?</c>).
/// </summary>
internal static class FormulaInformationAndExternalFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        // Information functions (19)
        map["ISBLANK"] = static (c, s, a) => FnIsPredicate(c, s, a, static v => v.Kind == FormulaValueKind.Empty);
        map["ISERR"] = static (c, s, a) => FnIsPredicate(c, s, a, static v =>
            v.IsError && !string.Equals(v.ErrorCode, FormulaValue.NotAvailableError, StringComparison.Ordinal));
        map["ISERROR"] = static (c, s, a) => FnIsPredicate(c, s, a, static v => v.IsError);
        map["ISEVEN"] = static (c, s, a) => FnIsParity(c, s, a, checkEven: true);
        map["ISFORMULA"] = FnIsFormula;
        map["ISLOGICAL"] = static (c, s, a) => FnIsPredicate(c, s, a, static v => v.Kind == FormulaValueKind.Boolean);
        map["ISNA"] = static (c, s, a) => FnIsPredicate(c, s, a, static v =>
            v.IsError && string.Equals(v.ErrorCode, FormulaValue.NotAvailableError, StringComparison.Ordinal));
        map["ISNONTEXT"] = static (c, s, a) => FnIsPredicate(c, s, a, static v => v.Kind != FormulaValueKind.Text);
        map["ISNUMBER"] = static (c, s, a) => FnIsPredicate(c, s, a, static v => v.Kind == FormulaValueKind.Number);
        map["ISODD"] = static (c, s, a) => FnIsParity(c, s, a, checkEven: false);
        map["ISREF"] = FnIsRef;
        map["ISTEXT"] = static (c, s, a) => FnIsPredicate(c, s, a, static v => v.Kind == FormulaValueKind.Text);
        map["ERROR.TYPE"] = FnErrorType;
        map["TYPE"] = FnType;
        map["NA"] = FnNa;
        map["SHEET"] = FnSheet;
        map["SHEETS"] = FnSheets;
        map["CELL"] = FnCell;
        map["INFO"] = FnInfo;

        // Offline-unavailable external/web/OLAP/COM/AI stubs (19)
        map["WEBSERVICE"] = FnOfflineConnect;
        map["STOCKHISTORY"] = FnOfflineConnect;
        map["RTD"] = FnOfflineConnect;
        map["CUBEVALUE"] = FnOfflineConnect;
        map["CUBEMEMBER"] = FnOfflineConnect;
        map["CUBEMEMBERPROPERTY"] = FnOfflineConnect;
        map["CUBERANKEDMEMBER"] = FnOfflineConnect;
        map["CUBESET"] = FnOfflineConnect;
        map["CUBESETCOUNT"] = FnOfflineConnect;
        map["CUBEKPIMEMBER"] = FnOfflineConnect;
        map["PY"] = FnOfflineConnect;
        map["IMAGE"] = FnOfflineConnect;
        map["TRANSLATE"] = FnOfflineConnect;
        map["DETECTLANGUAGE"] = FnOfflineConnect;
        map["SQL.REQUEST"] = FnOfflineConnect;
        map["COPILOT"] = FnOfflineConnect;
        map["CALL"] = FnOfflineNotAvailable;
        map["REGISTER.ID"] = FnOfflineNotAvailable;
        map["FIELDVALUE"] = FnOfflineNotAvailable;
    }

    private static FormulaValue FnOfflineConnect(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        FormulaValue.FromError(FormulaValue.ConnectError);

    private static FormulaValue FnOfflineNotAvailable(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        FormulaValue.FromError(FormulaValue.NotAvailableError);

    private static FormulaValue FnIsPredicate(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        Func<FormulaValue, bool> predicate)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue val = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(
            val,
            item => FormulaValue.FromBoolean(predicate(item)),
            ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnIsParity(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        bool checkEven)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue val = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(val, item =>
        {
            if (item.IsError) return item;
            if (item.Kind == FormulaValueKind.Empty) return FormulaValue.FromBoolean(checkEven);
            if (item.Kind != FormulaValueKind.Number) return FormulaValue.FromError(FormulaValue.ValueError);

            double truncated = Math.Truncate(item.NumberValue);
            double rem = Math.IEEERemainder(truncated, 2.0);
            bool isEven = Math.Abs(rem) < 0.5;
            return FormulaValue.FromBoolean(checkEven ? isEven : !isEven);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnIsFormula(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
            return FormulaValue.FromError(refErr ?? FormulaValue.ValueError);
        if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaArea area = reference.Areas[0];
        if (!ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws) || ws is null)
            return FormulaValue.FromError(FormulaValue.RefError);

        if (area.RowCount == 1 && area.ColCount == 1)
        {
            SpreadsheetCellData? cell = ws.GetCell(area.StartRow, area.StartCol);
            return FormulaValue.FromBoolean(cell is not null && cell.HasFormula);
        }

        if ((long)area.RowCount * area.ColCount > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[area.RowCount, area.ColCount];
        for (int r = 0; r < area.RowCount; r++)
        {
            for (int c = 0; c < area.ColCount; c++)
            {
                SpreadsheetCellData? cell = ws.GetCell(area.StartRow + r, area.StartCol + c);
                res[r, c] = FormulaValue.FromBoolean(cell is not null && cell.HasFormula);
            }
        }
        return FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnIsRef(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        bool ok = ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr) &&
                  refErr is null &&
                  reference.Areas.Count > 0;
        return FormulaValue.FromBoolean(ok);
    }

    private static FormulaValue FnErrorType(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue val = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(val, static item =>
        {
            if (!item.IsError) return FormulaValue.FromError(FormulaValue.NotAvailableError);
            int code = item.ErrorCode switch
            {
                FormulaValue.NullError => 1,
                FormulaValue.DivZeroError => 2,
                FormulaValue.ValueError => 3,
                FormulaValue.RefError => 4,
                FormulaValue.NameError => 5,
                FormulaValue.NumError => 6,
                FormulaValue.NotAvailableError => 7,
                FormulaValue.GettingDataError => 8,
                FormulaValue.SpillError => 9,
                FormulaValue.ConnectError => 10,
                FormulaValue.BlockedError => 11,
                FormulaValue.UnknownError => 12,
                FormulaValue.FieldError => 13,
                FormulaValue.CalcError => 14,
                _ => 0
            };
            return code > 0 ? FormulaValue.FromNumber(code) : FormulaValue.FromError(FormulaValue.NotAvailableError);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnType(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue val = ctx.Eval(args[0], sheet);
        int code = val.Kind switch
        {
            FormulaValueKind.Empty or FormulaValueKind.Number => 1,
            FormulaValueKind.Text => 2,
            FormulaValueKind.Boolean => 4,
            FormulaValueKind.Error => 16,
            FormulaValueKind.Array => 64,
            FormulaValueKind.Lambda => 128,
            _ => 1
        };
        return FormulaValue.FromNumber(code);
    }

    private static FormulaValue FnNa(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        args.Count == 0
            ? FormulaValue.FromError(FormulaValue.NotAvailableError)
            : FormulaValue.FromError(FormulaValue.ValueError);

    private static FormulaValue FnSheet(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count > 1) return FormulaValue.FromError(FormulaValue.ValueError);

        if (args.Count == 0 || args[0] is FormulaOmittedArgumentExpression)
        {
            return ctx.TryGetSheet(sheet, out WorksheetReadData? curWs) && curWs is not null
                ? FormulaValue.FromNumber(curWs.SheetIndex + 1)
                : FormulaValue.FromError(FormulaValue.NotAvailableError);
        }

        if (ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
        {
            if (reference.Areas.Count == 0) return FormulaValue.FromError(FormulaValue.RefError);
            string targetSheet = reference.Areas[0].SheetName;
            return ctx.TryGetSheet(targetSheet, out WorksheetReadData? refWs) && refWs is not null
                ? FormulaValue.FromNumber(refWs.SheetIndex + 1)
                : FormulaValue.FromError(FormulaValue.RefError);
        }
        if (refErr is not null) return FormulaValue.FromError(refErr);

        FormulaValue nameVal = ctx.Eval(args[0], sheet);
        if (nameVal.IsError) return nameVal;
        string name = nameVal.AsString().Trim();
        if (string.IsNullOrEmpty(name)) return FormulaValue.FromError(FormulaValue.NotAvailableError);

        return ctx.TryGetSheet(name, out WorksheetReadData? namedWs) && namedWs is not null
            ? FormulaValue.FromNumber(namedWs.SheetIndex + 1)
            : FormulaValue.FromError(FormulaValue.NotAvailableError);
    }

    private static FormulaValue FnSheets(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count > 1) return FormulaValue.FromError(FormulaValue.ValueError);

        if (args.Count == 0 || args[0] is FormulaOmittedArgumentExpression)
            return FormulaValue.FromNumber(ctx.Workbook.Sheets.Count);

        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
            return FormulaValue.FromError(refErr ?? FormulaValue.ValueError);

        var uniqueSheets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < reference.Areas.Count; i++) uniqueSheets.Add(reference.Areas[i].SheetName);
        return FormulaValue.FromNumber(uniqueSheets.Count);
    }

    private static FormulaValue FnCell(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue infoVal = ctx.Eval(args[0], sheet);
        if (infoVal.IsError) return infoVal;
        string infoType = infoVal.AsString().Trim().ToUpperInvariant();

        string targetSheet = sheet;
        int row = ctx.CurrentRow;
        int col = ctx.CurrentCol;
        if (args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            if (!ctx.TryResolveReference(args[1], sheet, out FormulaReference reference, out string? refErr) ||
                reference.Areas.Count == 0)
            {
                return FormulaValue.FromError(refErr ?? FormulaValue.ValueError);
            }
            FormulaArea area = reference.Areas[0];
            targetSheet = area.SheetName;
            row = area.StartRow;
            col = area.StartCol;
        }

        ctx.TryGetSheet(targetSheet, out WorksheetReadData? ws);
        SpreadsheetCellData? cell = ws?.GetCell(row, col);

        switch (infoType)
        {
            case "ADDRESS":
            case "COORD":
                string colName = SpreadsheetReferenceHelper.ColumnIndexToName(col);
                string a1 = string.Create(CultureInfo.InvariantCulture, $"${colName}${row}");
                if (!StringComparer.OrdinalIgnoreCase.Equals(targetSheet, sheet))
                {
                    a1 = "'" + targetSheet.Replace("'", "''", StringComparison.Ordinal) + "'!" + a1;
                }
                return FormulaValue.FromText(a1);

            case "COL":
                return FormulaValue.FromNumber(col);

            case "ROW":
                return FormulaValue.FromNumber(row);

            case "CONTENTS":
                FormulaValue contents = ctx.EvaluateCell(targetSheet, row, col);
                return contents.Kind == FormulaValueKind.Array ? contents.AsScalar() : contents;

            case "TYPE":
                FormulaValue v = ctx.EvaluateCell(targetSheet, row, col);
                if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                return v.Kind switch
                {
                    FormulaValueKind.Empty => FormulaValue.FromText("b"),
                    FormulaValueKind.Text => FormulaValue.FromText("l"),
                    _ => FormulaValue.FromText("v")
                };

            case "FILENAME":
                return FormulaValue.FromText(string.Empty);

            case "FORMAT":
                return FormulaValue.FromText(MapCellFormatCode(cell?.NumberFormatCode, cell?.NumberFormatId));

            case "PREFIX":
                return FormulaValue.FromText(MapCellAlignmentPrefix(cell));

            case "PROTECT":
                return FormulaValue.FromNumber(cell is null || cell.IsLocked ? 1.0 : 0.0);

            case "COLOR":
                return FormulaValue.FromNumber(HasNegativeColorFormat(cell?.NumberFormatCode) ? 1.0 : 0.0);

            case "PARENTHESES":
                return FormulaValue.FromNumber(HasPositiveParenthesesFormat(cell?.NumberFormatCode) ? 1.0 : 0.0);

            case "WIDTH":
                double width = ws is not null && ws.ColumnWidths.TryGetValue(col, out double cw) ? cw : 8.0;
                return FormulaValue.FromNumber(Math.Round(width, MidpointRounding.AwayFromZero));

            default:
                return FormulaValue.FromError(FormulaValue.ValueError);
        }
    }

    private static string MapCellAlignmentPrefix(SpreadsheetCellData? cell)
    {
        if (cell is null || cell.ValueType != SpreadsheetReadValueType.Text)
        {
            return string.Empty;
        }

        return cell.HorizontalAlignment?.ToLowerInvariant() switch
        {
            "left" => "'",
            "right" => "\"",
            "center" => "^",
            "fill" => "\\",
            _ => string.Empty
        };
    }

    private static bool HasNegativeColorFormat(string? formatCode)
    {
        if (string.IsNullOrWhiteSpace(formatCode)) return false;
        int semi = formatCode.IndexOf(';');
        if (semi < 0 || semi + 1 >= formatCode.Length) return false;
        int nextSemi = formatCode.IndexOf(';', semi + 1);
        ReadOnlySpan<char> negSection = nextSemi > semi
            ? formatCode.AsSpan(semi + 1, nextSemi - semi - 1)
            : formatCode.AsSpan(semi + 1);

        return negSection.Contains("[RED]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[BLUE]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[GREEN]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[YELLOW]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[CYAN]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[MAGENTA]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[WHITE]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[BLACK]", StringComparison.OrdinalIgnoreCase) ||
               negSection.Contains("[COLOR", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasPositiveParenthesesFormat(string? formatCode)
    {
        if (string.IsNullOrWhiteSpace(formatCode)) return false;
        int semi = formatCode.IndexOf(';');
        ReadOnlySpan<char> posSection = semi >= 0 ? formatCode.AsSpan(0, semi) : formatCode.AsSpan();
        return posSection.Contains('(') && posSection.Contains(')');
    }

    private static string MapCellFormatCode(string? formatCode, int? numFmtId)
    {
        if (string.IsNullOrWhiteSpace(formatCode) ||
            StringComparer.OrdinalIgnoreCase.Equals(formatCode, "General"))
        {
            return numFmtId switch
            {
                1 => "F0",
                2 => "F2",
                3 => ",0",
                4 => ",2",
                5 or 7 => "C0",
                6 or 8 => "C2",
                9 => "P0",
                10 => "P2",
                11 => "S2",
                14 or 22 => "D4",
                15 => "D1",
                16 => "D2",
                17 => "D3",
                18 => "D6",
                19 => "D7",
                20 => "D8",
                21 => "D9",
                _ => "G"
            };
        }

        if (formatCode.Contains('%', StringComparison.Ordinal))
        {
            int dec = CountDecimalZeros(formatCode);
            return string.Create(CultureInfo.InvariantCulture, $"P{dec}");
        }
        if (formatCode.Contains('$', StringComparison.Ordinal))
        {
            int dec = CountDecimalZeros(formatCode);
            return string.Create(CultureInfo.InvariantCulture, $"C{dec}");
        }
        if (formatCode.Contains("yy", StringComparison.OrdinalIgnoreCase)) return "D1";
        if (formatCode.Contains("E+", StringComparison.OrdinalIgnoreCase) || formatCode.Contains("E-", StringComparison.OrdinalIgnoreCase))
        {
            int dec = CountDecimalZeros(formatCode);
            return string.Create(CultureInfo.InvariantCulture, $"S{dec}");
        }
        if (formatCode.Contains("0.", StringComparison.Ordinal))
        {
            int dec = CountDecimalZeros(formatCode);
            return formatCode.Contains(',', StringComparison.Ordinal)
                ? string.Create(CultureInfo.InvariantCulture, $",{dec}")
                : string.Create(CultureInfo.InvariantCulture, $"F{dec}");
        }
        if (formatCode.Contains(',', StringComparison.Ordinal)) return ",0";
        return "G";
    }

    private static int CountDecimalZeros(string formatCode)
    {
        int semi = formatCode.IndexOf(';');
        ReadOnlySpan<char> pos = semi >= 0 ? formatCode.AsSpan(0, semi) : formatCode.AsSpan();
        int dot = pos.IndexOf('.');
        if (dot < 0) return 0;
        int count = 0;
        for (int i = dot + 1; i < pos.Length; i++)
        {
            if (pos[i] is '0' or '#') count++;
            else break;
        }
        return count;
    }

    private static FormulaValue FnInfo(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue typeVal = ctx.Eval(args[0], sheet);
        if (typeVal.IsError) return typeVal;
        string key = typeVal.AsString().Trim().ToUpperInvariant();

        return key switch
        {
            "NUMFILE" => FormulaValue.FromNumber(ctx.Workbook.Sheets.Count),
            "RECALC" => FormulaValue.FromText("Automatic"),
            "RELEASE" => FormulaValue.FromText("16.0"),
            "SYSTEM" => FormulaValue.FromText(OperatingSystem.IsMacOS() ? "mac" : "pcdos"),
            "OSVERSION" => FormulaValue.FromText(OperatingSystem.IsWindows()
                ? string.Create(CultureInfo.InvariantCulture, $"Windows ({(Environment.Is64BitOperatingSystem ? "64" : "32")}-bit) NT {Environment.OSVersion.Version.Major}.{Environment.OSVersion.Version.Minor:D2}")
                : RuntimeInformation.OSDescription),
            "ORIGIN" => FormulaValue.FromText("$A:$A$1"),
            "DIRECTORY" => FormulaValue.FromText(string.Empty),
            _ => FormulaValue.FromError(FormulaValue.ValueError)
        };
    }
}
