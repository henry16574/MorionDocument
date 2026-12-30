using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

public static partial class SpreadsheetFormulaEvaluator
{
    internal static FormulaValue? AccumulateNumbers(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        out double sum,
        out double min,
        out double max,
        out int count)
    {
        sum = 0.0;
        min = double.PositiveInfinity;
        max = double.NegativeInfinity;
        count = 0;

        for (int i = 0; i < args.Count; i++)
        {
            FormulaExpression arg = args[i];
            if (arg is FormulaOmittedArgumentExpression)
            {
                continue;
            }

            if (ctx.TryResolveDirectSingleArea(arg, sheet, out WorksheetReadData? directWs, out FormulaArea directArea, out string? directErr))
            {
                WorksheetReadData ws = directWs!;
                for (int r = directArea.StartRow; r <= directArea.EndRow; r++)
                {
                    for (int c = directArea.StartCol; c <= directArea.EndCol; c++)
                    {
                        FormulaValue v = ctx.EvaluateSheetCell(ws, r, c);
                        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                        if (v.IsError) return v;
                        if (v.Kind == FormulaValueKind.Number)
                        {
                            double d = v.NumberValue;
                            sum += d;
                            if (d < min) min = d;
                            if (d > max) max = d;
                            count++;
                        }
                    }
                }
                continue;
            }

            if (directErr is not null)
            {
                return FormulaValue.FromError(directErr);
            }

            if (ctx.TryResolveReference(arg, sheet, out FormulaReference reference, out string? refErr))
            {
                for (int a = 0; a < reference.Areas.Count; a++)
                {
                    FormulaArea area = reference.Areas[a];
                    if (!ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws) || ws is null)
                    {
                        return FormulaValue.FromError(FormulaValue.RefError);
                    }

                    for (int r = area.StartRow; r <= area.EndRow; r++)
                    {
                        for (int c = area.StartCol; c <= area.EndCol; c++)
                        {
                            FormulaValue v = ctx.EvaluateSheetCell(ws, r, c);
                            if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                            if (v.IsError) return v;
                            if (v.Kind == FormulaValueKind.Number)
                            {
                                double d = v.NumberValue;
                                sum += d;
                                if (d < min) min = d;
                                if (d > max) max = d;
                                count++;
                            }
                        }
                    }
                }
                continue;
            }

            if (refErr is not null)
            {
                return FormulaValue.FromError(refErr);
            }

            FormulaValue val = ctx.Eval(arg, sheet);
            if (val.IsError) return val;
            if (val.Kind == FormulaValueKind.Empty) continue;

            if (val.Kind == FormulaValueKind.Array && val.RawArray is { } arr)
            {
                int rows = arr.GetLength(0);
                int cols = arr.GetLength(1);
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        FormulaValue elem = arr[r, c];
                        if (elem.IsError) return elem;
                        if (elem.Kind == FormulaValueKind.Number)
                        {
                            double d = elem.NumberValue;
                            sum += d;
                            if (d < min) min = d;
                            if (d > max) max = d;
                            count++;
                        }
                    }
                }
                continue;
            }

            if (val.TryAsNumber(out double num))
            {
                sum += num;
                if (num < min) min = num;
                if (num > max) max = num;
                count++;
            }
            else if (arg is not FormulaCellReferenceExpression)
            {
                return FormulaValue.FromError(FormulaValue.ValueError);
            }
        }

        return null;
    }

    internal static FormulaValue? CollectNumbers(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        List<double> target,
        bool includeTextAndBoolInRefs = false,
        int startIndex = 0)
    {
        for (int i = startIndex; i < args.Count; i++)
        {
            FormulaExpression arg = args[i];
            if (arg is FormulaOmittedArgumentExpression)
            {
                continue;
            }

            if (ctx.TryResolveDirectSingleArea(arg, sheet, out WorksheetReadData? directWs, out FormulaArea directArea, out string? directErr))
            {
                WorksheetReadData ws = directWs!;
                int areaCount = directArea.RowCount * directArea.ColCount;
                if (areaCount > 16)
                {
                    target.EnsureCapacity(target.Count + areaCount);
                }

                for (int r = directArea.StartRow; r <= directArea.EndRow; r++)
                {
                    for (int c = directArea.StartCol; c <= directArea.EndCol; c++)
                    {
                        FormulaValue v = ctx.EvaluateSheetCell(ws, r, c);
                        if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                        if (v.IsError) return v;
                        if (v.Kind == FormulaValueKind.Number)
                        {
                            target.Add(v.NumberValue);
                        }
                        else if (includeTextAndBoolInRefs)
                        {
                            if (v.Kind == FormulaValueKind.Boolean) target.Add(v.BooleanValue ? 1.0 : 0.0);
                            else if (v.Kind == FormulaValueKind.Text) target.Add(0.0);
                        }
                    }
                }
                continue;
            }

            if (directErr is not null)
            {
                return FormulaValue.FromError(directErr);
            }

            if (ctx.TryResolveReference(arg, sheet, out FormulaReference reference, out string? refErr))
            {
                for (int a = 0; a < reference.Areas.Count; a++)
                {
                    FormulaArea area = reference.Areas[a];
                    if (!ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws) || ws is null)
                    {
                        return FormulaValue.FromError(FormulaValue.RefError);
                    }

                    for (int r = area.StartRow; r <= area.EndRow; r++)
                    {
                        for (int c = area.StartCol; c <= area.EndCol; c++)
                        {
                            FormulaValue v = ctx.EvaluateSheetCell(ws, r, c);
                            if (v.Kind == FormulaValueKind.Array) v = v.AsScalar();
                            if (v.IsError) return v;
                            if (v.Kind == FormulaValueKind.Number)
                            {
                                target.Add(v.NumberValue);
                            }
                            else if (includeTextAndBoolInRefs)
                            {
                                if (v.Kind == FormulaValueKind.Boolean) target.Add(v.BooleanValue ? 1.0 : 0.0);
                                else if (v.Kind == FormulaValueKind.Text) target.Add(0.0);
                            }
                        }
                    }
                }
                continue;
            }

            if (refErr is not null)
            {
                return FormulaValue.FromError(refErr);
            }

            FormulaValue val = ctx.Eval(arg, sheet);
            if (val.IsError) return val;
            if (val.Kind == FormulaValueKind.Empty) continue;

            if (val.Kind == FormulaValueKind.Array && val.RawArray is { } arr)
            {
                int rows = arr.GetLength(0);
                int cols = arr.GetLength(1);
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        FormulaValue elem = arr[r, c];
                        if (elem.IsError) return elem;
                        if (elem.Kind == FormulaValueKind.Number)
                        {
                            target.Add(elem.NumberValue);
                        }
                        else if (includeTextAndBoolInRefs)
                        {
                            if (elem.Kind == FormulaValueKind.Boolean) target.Add(elem.BooleanValue ? 1.0 : 0.0);
                            else if (elem.Kind == FormulaValueKind.Text) target.Add(0.0);
                        }
                    }
                }
                continue;
            }

            if (val.TryAsNumber(out double num))
            {
                target.Add(num);
            }
            else if (includeTextAndBoolInRefs && val.Kind == FormulaValueKind.Text)
            {
                target.Add(0.0);
            }
            else if (arg is not FormulaCellReferenceExpression)
            {
                return FormulaValue.FromError(FormulaValue.ValueError);
            }
        }

        return null;
    }

    internal static bool To2DArray(
        EvalContext ctx,
        FormulaExpression expr,
        string sheetName,
        out FormulaValue[,]? matrix,
        out FormulaValue? error)
    {
        matrix = null;
        error = null;

        if (ctx.TryResolveDirectSingleArea(expr, sheetName, out WorksheetReadData? directWs, out FormulaArea directArea, out string? directErr))
        {
            if ((long)directArea.RowCount * directArea.ColCount > ctx.Options.MaxArrayElements)
            {
                error = FormulaValue.FromError(FormulaValue.CalcError);
                return false;
            }

            WorksheetReadData ws = directWs!;
            var mat = new FormulaValue[directArea.RowCount, directArea.ColCount];
            for (int r = 0; r < directArea.RowCount; r++)
            {
                for (int c = 0; c < directArea.ColCount; c++)
                {
                    FormulaValue v = ctx.EvaluateSheetCell(ws, directArea.StartRow + r, directArea.StartCol + c);
                    mat[r, c] = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
                }
            }

            matrix = mat;
            return true;
        }

        if (directErr is not null)
        {
            error = FormulaValue.FromError(directErr);
            return false;
        }

        if (ctx.TryResolveReference(expr, sheetName, out FormulaReference reference, out string? refErr))
        {
            if (reference.Areas.Count != 1)
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }

            FormulaArea area = reference.Areas[0];
            if ((long)area.RowCount * area.ColCount > ctx.Options.MaxArrayElements)
            {
                error = FormulaValue.FromError(FormulaValue.CalcError);
                return false;
            }

            if (!ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws) || ws is null)
            {
                error = FormulaValue.FromError(FormulaValue.RefError);
                return false;
            }

            var mat = new FormulaValue[area.RowCount, area.ColCount];
            for (int r = 0; r < area.RowCount; r++)
            {
                for (int c = 0; c < area.ColCount; c++)
                {
                    FormulaValue v = ctx.EvaluateSheetCell(ws, area.StartRow + r, area.StartCol + c);
                    mat[r, c] = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
                }
            }

            matrix = mat;
            return true;
        }

        if (refErr is not null)
        {
            error = FormulaValue.FromError(refErr);
            return false;
        }

        FormulaValue val = ctx.Eval(expr, sheetName);
        if (val.IsError)
        {
            error = val;
            return false;
        }

        if (val.Kind == FormulaValueKind.Array && val.RawArray is { } raw)
        {
            matrix = raw;
            return true;
        }

        matrix = new FormulaValue[1, 1] { { val } };
        return true;
    }

    internal static bool To2DArraysAllowing3D(
        EvalContext ctx,
        FormulaExpression expr,
        string sheetName,
        List<FormulaValue[,]> targets,
        out FormulaValue? error)
    {
        error = null;
        if (ctx.TryResolveReference(expr, sheetName, out FormulaReference reference, out string? refErr))
        {
            long totalElements = 0;
            for (int a = 0; a < reference.Areas.Count; a++)
            {
                FormulaArea area = reference.Areas[a];
                totalElements += (long)area.RowCount * area.ColCount;
                if (totalElements > ctx.Options.MaxArrayElements)
                {
                    error = FormulaValue.FromError(FormulaValue.CalcError);
                    return false;
                }

                var mat = new FormulaValue[area.RowCount, area.ColCount];
                for (int r = 0; r < area.RowCount; r++)
                {
                    for (int c = 0; c < area.ColCount; c++)
                    {
                        FormulaValue v = ctx.EvaluateCell(area.SheetName, area.StartRow + r, area.StartCol + c);
                        mat[r, c] = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
                    }
                }

                targets.Add(mat);
            }

            return true;
        }

        if (refErr is not null)
        {
            error = FormulaValue.FromError(refErr);
            return false;
        }

        if (!To2DArray(ctx, expr, sheetName, out FormulaValue[,]? singleMat, out error))
        {
            return false;
        }

        targets.Add(singleMat!);
        return true;
    }

    internal static FormulaValue BroadcastUnary(
        FormulaValue operand,
        Func<FormulaValue, FormulaValue> op,
        int maxElements = 1_000_000)
    {
        if (operand.Kind != FormulaValueKind.Array || operand.RawArray is not { } arr)
        {
            return op(operand);
        }

        int rows = arr.GetLength(0);
        int cols = arr.GetLength(1);
        if ((long)rows * cols > maxElements)
        {
            return FormulaValue.FromError(FormulaValue.CalcError);
        }

        var result = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                result[r, c] = op(arr[r, c]);
            }
        }

        return rows == 1 && cols == 1 ? result[0, 0] : FormulaValue.WrapArray(result);
    }

    internal static FormulaValue BroadcastBinary(
        FormulaValue left,
        FormulaValue right,
        Func<FormulaValue, FormulaValue, FormulaValue> op,
        int maxElements = 1_000_000,
        bool propagateErrors = true)
    {
        bool leftIsArr = left.Kind == FormulaValueKind.Array && left.RawArray is not null;
        bool rightIsArr = right.Kind == FormulaValueKind.Array && right.RawArray is not null;
        if (!leftIsArr && !rightIsArr)
        {
            return op(left, right);
        }

        FormulaValue[,]? lArr = leftIsArr ? left.RawArray : null;
        FormulaValue[,]? rArr = rightIsArr ? right.RawArray : null;
        int lRows = lArr?.GetLength(0) ?? 1;
        int lCols = lArr?.GetLength(1) ?? 1;
        int rRows = rArr?.GetLength(0) ?? 1;
        int rCols = rArr?.GetLength(1) ?? 1;

        int rows = Math.Max(lRows, rRows);
        int cols = Math.Max(lCols, rCols);
        if ((long)rows * cols > maxElements)
        {
            return FormulaValue.FromError(FormulaValue.CalcError);
        }

        var result = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                FormulaValue lv = GetBroadcastElement(lArr, left, lRows, lCols, r, c);
                FormulaValue rv = GetBroadcastElement(rArr, right, rRows, rCols, r, c);
                result[r, c] = propagateErrors && lv.IsError
                    ? lv
                    : (propagateErrors && rv.IsError ? rv : op(lv, rv));
            }
        }

        return rows == 1 && cols == 1 ? result[0, 0] : FormulaValue.WrapArray(result);
    }

    private static FormulaValue GetBroadcastElement(
        FormulaValue[,]? arr,
        FormulaValue scalar,
        int rows,
        int cols,
        int r,
        int c)
    {
        if (arr is null) return scalar;
        if (rows == 1 && cols == 1) return arr[0, 0];
        if (rows == 1) return c < cols ? arr[0, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        if (cols == 1) return r < rows ? arr[r, 0] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        return r < rows && c < cols ? arr[r, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
    }

    internal static FormulaValue BroadcastTernaryIf(FormulaValue cond, FormulaValue tVal, FormulaValue fVal, int maxElements = 1_000_000)
    {
        FormulaValue[,] cArr = cond.AsArray();
        FormulaValue[,] tArr = tVal.AsArray();
        FormulaValue[,] fArr = fVal.AsArray();
        int rows = Math.Max(cArr.GetLength(0), Math.Max(tArr.GetLength(0), fArr.GetLength(0)));
        int cols = Math.Max(cArr.GetLength(1), Math.Max(tArr.GetLength(1), fArr.GetLength(1)));
        if ((long)rows * cols > maxElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                FormulaValue cv = GetBroadcastElement(cArr, cond, cArr.GetLength(0), cArr.GetLength(1), r, c);
                if (cv.IsError) { res[r, c] = cv; continue; }
                if (!cv.TryAsBoolean(out bool b)) { res[r, c] = FormulaValue.FromError(FormulaValue.ValueError); continue; }
                res[r, c] = b
                    ? GetBroadcastElement(tArr, tVal, tArr.GetLength(0), tArr.GetLength(1), r, c)
                    : GetBroadcastElement(fArr, fVal, fArr.GetLength(0), fArr.GetLength(1), r, c);
            }
        }
        return rows == 1 && cols == 1 ? res[0, 0] : FormulaValue.WrapArray(res);
    }

    internal static FormulaValue EvaluateCellOrArrayValue(EvalContext ctx, FormulaExpression expr, string sheetName)
    {
        if (ctx.TryResolveReference(expr, sheetName, out FormulaReference reference, out string? refErr))
        {
            if (reference.Areas.Count != 1)
            {
                return FormulaValue.FromError(FormulaValue.ValueError);
            }

            FormulaArea area = reference.Areas[0];
            if (area.RowCount == 1 && area.ColCount == 1)
            {
                FormulaValue v = ctx.EvaluateCell(area.SheetName, area.StartRow, area.StartCol);
                return v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
            }

            if ((long)area.RowCount * area.ColCount > ctx.Options.MaxArrayElements)
            {
                return FormulaValue.FromError(FormulaValue.CalcError);
            }

            var mat = new FormulaValue[area.RowCount, area.ColCount];
            for (int r = 0; r < area.RowCount; r++)
            {
                for (int c = 0; c < area.ColCount; c++)
                {
                    FormulaValue v = ctx.EvaluateCell(area.SheetName, area.StartRow + r, area.StartCol + c);
                    mat[r, c] = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
                }
            }
            return FormulaValue.WrapArray(mat);
        }

        if (refErr is not null)
        {
            return FormulaValue.FromError(refErr);
        }

        return ctx.Eval(expr, sheetName);
    }

    internal static FormulaValue InvokeLambda(
        EvalContext ctx,
        FormulaValue lambdaVal,
        IReadOnlyList<FormulaValue> argVals,
        string sheetName)
    {
        if (lambdaVal.IsError) return lambdaVal;
        if (!lambdaVal.IsLambda || lambdaVal.RawLambda is not { } lambda)
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }

        if (argVals.Count > lambda.ParameterNames.Count)
        {
            return FormulaValue.FromError(FormulaValue.ValueError);
        }

        if (!ctx.TryEnterRecursion())
        {
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        int prevScopeBase = ctx.IsolateScope();
        ctx.PushScope(lambda.CapturedScope);
        try
        {
            for (int i = 0; i < lambda.ParameterNames.Count; i++)
            {
                FormulaValue bound = i < argVals.Count ? argVals[i] : FormulaValue.Omitted;
                ctx.SetLocalVariable(lambda.ParameterNames[i], bound);
            }

            string evalSheet = string.IsNullOrEmpty(lambda.DefinitionSheet) ? sheetName : lambda.DefinitionSheet;
            return ctx.Eval(lambda.Body, evalSheet);
        }
        finally
        {
            ctx.PopScope();
            ctx.RestoreScope(prevScopeBase);
            ctx.ExitRecursion();
        }
    }

    internal static (int MinRow, int MinCol, int MaxRow, int MaxCol) GetUsedBounds(WorksheetReadData ws)
    {
        int minRow = int.MaxValue;
        int minCol = int.MaxValue;
        int maxRow = 0;
        int maxCol = 0;

        if (ws.CoordLookup.Count > 0)
        {
            foreach ((int r, int c) in ws.CoordLookup.Keys)
            {
                if (r < minRow) minRow = r;
                if (c < minCol) minCol = c;
                if (r > maxRow) maxRow = r;
                if (c > maxCol) maxCol = c;
            }
        }
        else
        {
            for (int i = 0; i < ws.Rows.Count; i++)
            {
                SpreadsheetRowData row = ws.Rows[i];
                for (int j = 0; j < row.Cells.Count; j++)
                {
                    SpreadsheetCellData cell = row.Cells[j];
                    if (cell.Row1Based < minRow) minRow = cell.Row1Based;
                    if (cell.Column1Based < minCol) minCol = cell.Column1Based;
                    if (cell.Row1Based > maxRow) maxRow = cell.Row1Based;
                    if (cell.Column1Based > maxCol) maxCol = cell.Column1Based;
                }
            }
        }

        return maxRow == 0 ? (0, 0, 0, 0) : (minRow, minCol, maxRow, maxCol);
    }

    internal static bool ExcelSerialToDateTime(double serial, bool isDate1904, out DateTime result) =>
        ExcelDateHelper.TryFromExcelSerial(serial, isDate1904, out result);

    internal static double DateTimeToExcelSerial(DateTime value, bool isDate1904 = false) =>
        ExcelDateHelper.ToExcelSerial(value, isDate1904);

    internal static bool TryDecomposeExcelDate(double serial, bool isDate1904, out int year, out int month, out int day)
    {
        year = month = day = 0;
        if (double.IsNaN(serial) || double.IsInfinity(serial)) return false;

        double whole = Math.Floor(serial);
        if (!isDate1904)
        {
            if (whole == 0.0) { year = 1900; month = 1; day = 0; return true; }
            if (whole == 60.0) { year = 1900; month = 2; day = 29; return true; }
        }

        if (!ExcelDateHelper.TryFromExcelSerial(serial, isDate1904, out DateTime dt))
        {
            return false;
        }

        year = dt.Year;
        month = dt.Month;
        day = dt.Day;
        return true;
    }

    internal static bool SameComparableKind(FormulaValue a, FormulaValue b) =>
        a.Kind == b.Kind && a.Kind is FormulaValueKind.Number or FormulaValueKind.Text or FormulaValueKind.Boolean;

    internal static int CompareValues(FormulaValue left, FormulaValue right)
    {
        if (left.Kind == FormulaValueKind.Array) left = left.AsScalar();
        if (right.Kind == FormulaValueKind.Array) right = right.AsScalar();

        if (left.Kind == FormulaValueKind.Empty && right.Kind == FormulaValueKind.Empty) return 0;
        if (left.Kind == FormulaValueKind.Empty) left = CoerceEmptyTo(right.Kind);
        else if (right.Kind == FormulaValueKind.Empty) right = CoerceEmptyTo(left.Kind);

        if (left.Kind == right.Kind)
        {
            return left.Kind switch
            {
                FormulaValueKind.Number => left.NumberValue.CompareTo(right.NumberValue),
                FormulaValueKind.Text => string.Compare(left.TextValue, right.TextValue, StringComparison.OrdinalIgnoreCase),
                FormulaValueKind.Boolean => left.BooleanValue.CompareTo(right.BooleanValue),
                FormulaValueKind.Error => string.Compare(left.ErrorCode, right.ErrorCode, StringComparison.Ordinal),
                _ => 0
            };
        }

        return TypeRank(left.Kind).CompareTo(TypeRank(right.Kind));
    }

    private static FormulaValue CoerceEmptyTo(FormulaValueKind target) => target switch
    {
        FormulaValueKind.Number => FormulaValue.FromNumber(0.0),
        FormulaValueKind.Text => FormulaValue.FromText(string.Empty),
        FormulaValueKind.Boolean => FormulaValue.FromBoolean(false),
        _ => FormulaValue.Empty
    };

    private static int TypeRank(FormulaValueKind kind) => kind switch
    {
        FormulaValueKind.Number => 1,
        FormulaValueKind.Text => 2,
        FormulaValueKind.Boolean => 3,
        FormulaValueKind.Error => 4,
        _ => 0
    };
}
