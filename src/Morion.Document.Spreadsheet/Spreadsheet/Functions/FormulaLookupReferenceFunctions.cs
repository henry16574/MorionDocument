using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

internal sealed partial class EvalContext
{
    partial void TryResolveCustomFunctionReference(
        FormulaFunctionCallExpression call,
        string currentSheet,
        ref FormulaReference? reference,
        ref string? errorCode,
        ref bool handled)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "OFFSET"))
        {
            handled = true;
            if (!FormulaLookupReferenceFunctions.TryResolveOffsetReference(this, call.Arguments, currentSheet, out FormulaReference? res, out string? err))
            {
                reference = null;
                errorCode = err ?? FormulaValue.ValueError;
                return;
            }
            reference = res;
            errorCode = null;
            return;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "INDIRECT"))
        {
            handled = true;
            if (!FormulaLookupReferenceFunctions.TryResolveIndirectReference(this, call.Arguments, currentSheet, out FormulaReference? res, out string? err))
            {
                reference = null;
                errorCode = err ?? FormulaValue.RefError;
                return;
            }
            reference = res;
            errorCode = null;
            return;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "INDEX"))
        {
            string? areaErr = null;
            if (call.Arguments.Count is >= 2 and <= 4 &&
                TryResolveReference(call.Arguments[0], currentSheet, out FormulaReference areaRef, out areaErr))
            {
                handled = true;
                if (!FormulaLookupReferenceFunctions.TryResolveIndexReference(this, areaRef, call.Arguments, currentSheet, out FormulaReference? res, out string? err))
                {
                    reference = null;
                    errorCode = err ?? FormulaValue.RefError;
                    return;
                }
                reference = res;
                errorCode = null;
                return;
            }
            if (areaErr is not null)
            {
                handled = true;
                reference = null;
                errorCode = areaErr;
            }
            return;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "CHOOSE"))
        {
            if (call.Arguments.Count < 2) return;
            FormulaValue idxVal = Eval(call.Arguments[0], currentSheet);
            if (idxVal.Kind == FormulaValueKind.Array) return;
            if (idxVal.IsError) { handled = true; errorCode = idxVal.ErrorCode; return; }
            if (!idxVal.TryAsNumber(out double idxD)) { handled = true; errorCode = FormulaValue.ValueError; return; }
            double idxT = Math.Truncate(idxD);
            if (idxT < 1.0 || idxT >= call.Arguments.Count) { handled = true; errorCode = FormulaValue.ValueError; return; }
            int idx = (int)idxT;

            if (TryResolveReference(call.Arguments[idx], currentSheet, out FormulaReference chosenRef, out string? chosenErr))
            {
                handled = true;
                reference = chosenRef;
                errorCode = null;
            }
            else if (chosenErr is not null)
            {
                handled = true;
                reference = null;
                errorCode = chosenErr;
            }
            return;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "IF") && call.Arguments.Count is 2 or 3)
        {
            FormulaValue cond = Eval(call.Arguments[0], currentSheet);
            if (cond.Kind == FormulaValueKind.Array) return;
            if (cond.IsError) { handled = true; reference = null; errorCode = cond.ErrorCode; return; }
            if (!cond.TryAsBoolean(out bool b)) { handled = true; reference = null; errorCode = FormulaValue.ValueError; return; }
            FormulaExpression? branch = b ? call.Arguments[1] : (call.Arguments.Count == 3 ? call.Arguments[2] : null);
            if (branch is null || branch is FormulaOmittedArgumentExpression) return;
            if (TryResolveReference(branch, currentSheet, out FormulaReference branchRef, out string? branchErr))
            {
                handled = true;
                reference = branchRef;
                errorCode = null;
            }
            else if (branchErr is not null)
            {
                handled = true;
                reference = null;
                errorCode = branchErr;
            }
            return;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "IFS") &&
            call.Arguments.Count >= 2 && call.Arguments.Count % 2 == 0)
        {
            int pairCount = call.Arguments.Count / 2;
            for (int p = 0; p < pairCount; p++)
            {
                FormulaValue cv = Eval(call.Arguments[p * 2], currentSheet);
                if (cv.Kind == FormulaValueKind.Array) return;
                if (cv.IsError) { handled = true; reference = null; errorCode = cv.ErrorCode; return; }
                if (!cv.TryAsBoolean(out bool b)) { handled = true; reference = null; errorCode = FormulaValue.ValueError; return; }
                if (!b) continue;
                FormulaExpression branch = call.Arguments[p * 2 + 1];
                if (branch is FormulaOmittedArgumentExpression) return;
                if (TryResolveReference(branch, currentSheet, out FormulaReference ifsRef, out string? ifsErr))
                {
                    handled = true;
                    reference = ifsRef;
                    errorCode = null;
                }
                else if (ifsErr is not null)
                {
                    handled = true;
                    reference = null;
                    errorCode = ifsErr;
                }
                return;
            }
            handled = true;
            reference = null;
            errorCode = FormulaValue.NotAvailableError;
            return;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "XLOOKUP"))
        {
            if (FormulaLookupFunctions.TryResolveXLookupReference(
                this, call.Arguments, currentSheet, out FormulaReference? xRef, out string? xErr, out bool xHandled))
            {
                handled = true;
                reference = xRef;
                errorCode = null;
            }
            else if (xHandled)
            {
                handled = true;
                reference = null;
                errorCode = xErr ?? FormulaValue.NotAvailableError;
            }
        }
    }
}

/// <summary>
/// Implements Excel reference-manipulation functions (<c>OFFSET</c>, <c>INDIRECT</c>, <c>ROW</c>/<c>ROWS</c>,
/// <c>COLUMN</c>/<c>COLUMNS</c>, <c>ADDRESS</c>, <c>AREAS</c>, <c>FORMULATEXT</c>) and custom reference resolution hooks.
/// </summary>
internal static class FormulaLookupReferenceFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["OFFSET"] = FnOffset;
        map["INDIRECT"] = FnIndirect;
        map["ROW"] = FnRow;
        map["ROWS"] = FnRows;
        map["COLUMN"] = FnColumn;
        map["COLUMNS"] = FnColumns;
        map["ADDRESS"] = FnAddress;
        map["AREAS"] = FnAreas;
        map["FORMULATEXT"] = FnFormulaText;
    }

    internal static bool TryResolveIndexReference(
        EvalContext ctx,
        FormulaReference areaRef,
        IReadOnlyList<FormulaExpression> args,
        string sheet,
        out FormulaReference? reference,
        out string? errorCode)
    {
        reference = null;
        errorCode = null;

        int areaIdx = 1;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue av = ctx.Eval(args[3], sheet);
            if (av.IsError) { errorCode = av.ErrorCode; return false; }
            if (!av.TryAsNumber(out double ad)) { errorCode = FormulaValue.ValueError; return false; }
            double adT = Math.Truncate(ad);
            if (adT < 1.0 || adT > areaRef.Areas.Count) { errorCode = FormulaValue.RefError; return false; }
            areaIdx = (int)adT;
        }
        if (areaIdx < 1 || areaIdx > areaRef.Areas.Count) { errorCode = FormulaValue.RefError; return false; }

        FormulaArea area = areaRef.Areas[areaIdx - 1];
        int logicalRows = areaRef.IsFullColumn ? A1CellAddress.MaxRow : area.RowCount;
        int logicalCols = areaRef.IsFullRow ? A1CellAddress.MaxColumn : area.ColCount;
        if (!TryParseIndexCoords(ctx, sheet, args, logicalRows, logicalCols, out int rowNum, out int colNum, out errorCode))
            return false;

        int baseRow = areaRef.IsFullColumn ? 1 : area.StartRow;
        int baseCol = areaRef.IsFullRow ? 1 : area.StartCol;
        int r1 = rowNum == 0 ? area.StartRow : baseRow + rowNum - 1;
        int r2 = rowNum == 0 ? area.EndRow : r1;
        int c1 = colNum == 0 ? area.StartCol : baseCol + colNum - 1;
        int c2 = colNum == 0 ? area.EndCol : c1;
        bool resFullCol = areaRef.IsFullColumn && rowNum == 0;
        bool resFullRow = areaRef.IsFullRow && colNum == 0;
        reference = new FormulaReference([new FormulaArea(area.SheetName, r1, c1, r2, c2)], resFullCol, resFullRow);
        return true;
    }

    internal static bool TryParseIndexCoords(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int rows,
        int cols,
        out int rowNum,
        out int colNum,
        out string? errorCode)
    {
        rowNum = 0;
        colNum = 0;
        errorCode = null;

        if (args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue rv = ctx.Eval(args[1], sheet);
            if (rv.IsError) { errorCode = rv.ErrorCode; return false; }
            if (!rv.TryAsNumber(out double rd)) { errorCode = FormulaValue.ValueError; return false; }
            double rdT = Math.Truncate(rd);
            if (rdT < 0.0) { errorCode = FormulaValue.ValueError; return false; }
            if (rdT > int.MaxValue) { errorCode = FormulaValue.RefError; return false; }
            rowNum = (int)rdT;
        }

        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue cv = ctx.Eval(args[2], sheet);
            if (cv.IsError) { errorCode = cv.ErrorCode; return false; }
            if (!cv.TryAsNumber(out double cd)) { errorCode = FormulaValue.ValueError; return false; }
            double cdT = Math.Truncate(cd);
            if (cdT < 0.0) { errorCode = FormulaValue.ValueError; return false; }
            if (cdT > int.MaxValue) { errorCode = FormulaValue.RefError; return false; }
            colNum = (int)cdT;
        }
        else if (args.Count == 2)
        {
            if (rows == 1 && cols > 1)
            {
                colNum = rowNum;
                rowNum = 1;
            }
            else if (cols == 1)
            {
                colNum = 1;
            }
            else if (rowNum > 0)
            {
                colNum = 0;
            }
        }

        if (rowNum < 0 || colNum < 0) { errorCode = FormulaValue.ValueError; return false; }
        if (rowNum > rows || colNum > cols) { errorCode = FormulaValue.RefError; return false; }
        return true;
    }

    private static FormulaValue FnOffset(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (!TryResolveOffsetReference(ctx, args, sheet, out FormulaReference? reference, out string? err))
            return FormulaValue.FromError(err ?? FormulaValue.ValueError);
        return MaterializeArea(ctx, reference!.Areas[0]);
    }

    internal static bool TryResolveOffsetReference(
        EvalContext ctx,
        IReadOnlyList<FormulaExpression> args,
        string sheet,
        out FormulaReference? reference,
        out string? errorCode)
    {
        reference = null;
        errorCode = null;
        if (args.Count is < 3 or > 5) { errorCode = FormulaValue.ValueError; return false; }

        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference baseRef, out string? refErr))
        {
            errorCode = refErr ?? FormulaValue.ValueError;
            return false;
        }
        if (baseRef.Areas.Count != 1) { errorCode = FormulaValue.ValueError; return false; }

        FormulaValue rOffVal = ctx.Eval(args[1], sheet);
        if (rOffVal.IsError) { errorCode = rOffVal.ErrorCode; return false; }
        FormulaValue cOffVal = ctx.Eval(args[2], sheet);
        if (cOffVal.IsError) { errorCode = cOffVal.ErrorCode; return false; }
        if (!rOffVal.TryAsNumber(out double rOffD) || !cOffVal.TryAsNumber(out double cOffD))
        {
            errorCode = FormulaValue.ValueError;
            return false;
        }

        FormulaArea baseArea = baseRef.Areas[0];
        int height = baseArea.RowCount;
        int width = baseArea.ColCount;

        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue hv = ctx.Eval(args[3], sheet);
            if (hv.IsError) { errorCode = hv.ErrorCode; return false; }
            if (!hv.TryAsNumber(out double hd)) { errorCode = FormulaValue.ValueError; return false; }
            double hdT = Math.Truncate(hd);
            if (hdT <= 0.0 || hdT > A1CellAddress.MaxRow) { errorCode = FormulaValue.RefError; return false; }
            height = (int)hdT;
        }

        if (args.Count == 5 && args[4] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue wv = ctx.Eval(args[4], sheet);
            if (wv.IsError) { errorCode = wv.ErrorCode; return false; }
            if (!wv.TryAsNumber(out double wd)) { errorCode = FormulaValue.ValueError; return false; }
            double wdT = Math.Truncate(wd);
            if (wdT <= 0.0 || wdT > A1CellAddress.MaxColumn) { errorCode = FormulaValue.RefError; return false; }
            width = (int)wdT;
        }

        if (height <= 0 || width <= 0) { errorCode = FormulaValue.RefError; return false; }

        double rOffT = Math.Truncate(rOffD);
        double cOffT = Math.Truncate(cOffD);
        if (rOffT < -A1CellAddress.MaxRow || rOffT > A1CellAddress.MaxRow ||
            cOffT < -A1CellAddress.MaxColumn || cOffT > A1CellAddress.MaxColumn)
        {
            errorCode = FormulaValue.RefError;
            return false;
        }

        long startRow = (long)baseArea.StartRow + (long)rOffT;
        long startCol = (long)baseArea.StartCol + (long)cOffT;
        long endRow = startRow + height - 1;
        long endCol = startCol + width - 1;

        if (startRow < 1 || endRow > A1CellAddress.MaxRow || startCol < 1 || endCol > A1CellAddress.MaxColumn)
        {
            errorCode = FormulaValue.RefError;
            return false;
        }

        reference = new FormulaReference([new FormulaArea(baseArea.SheetName, (int)startRow, (int)startCol, (int)endRow, (int)endCol)]);
        return true;
    }

    private static FormulaValue FnIndirect(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (!TryResolveIndirectReference(ctx, args, sheet, out FormulaReference? reference, out string? err))
            return FormulaValue.FromError(err ?? FormulaValue.RefError);
        if (reference!.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        return MaterializeArea(ctx, reference.Areas[0]);
    }

    internal static bool TryResolveIndirectReference(
        EvalContext ctx,
        IReadOnlyList<FormulaExpression> args,
        string sheet,
        out FormulaReference? reference,
        out string? errorCode)
    {
        reference = null;
        errorCode = null;
        if (args.Count is < 1 or > 2) { errorCode = FormulaValue.ValueError; return false; }

        FormulaValue textVal = ctx.Eval(args[0], sheet);
        if (textVal.IsError) { errorCode = textVal.ErrorCode; return false; }
        string refText = textVal.AsString().Trim();
        if (string.IsNullOrEmpty(refText) || refText[0] == '=') { errorCode = FormulaValue.RefError; return false; }

        bool isA1 = true;
        if (args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue a1Val = ctx.Eval(args[1], sheet);
            if (a1Val.IsError) { errorCode = a1Val.ErrorCode; return false; }
            if (!a1Val.TryAsBoolean(out isA1)) { errorCode = FormulaValue.ValueError; return false; }
        }

        if (isA1)
        {
            string? err = null;
            FormulaExpression? parsed = SpreadsheetFormulaEvaluator.ParseFormulaExpression(refText, out _);
            if (parsed is not null &&
                IsAllowedIndirectReferenceAst(parsed) &&
                ctx.TryResolveReference(parsed, sheet, out FormulaReference resolved, out err))
            {
                reference = resolved;
                return true;
            }
            errorCode = err ?? FormulaValue.RefError;
            return false;
        }

        return TryParseR1C1Reference(ctx, refText, sheet, out reference, out errorCode);
    }

    private static bool IsAllowedIndirectReferenceAst(FormulaExpression expr) => expr switch
    {
        FormulaCellReferenceExpression => true,
        FormulaRangeReferenceExpression => true,
        FormulaNameExpression => true,
        FormulaStructuredReferenceExpression => true,
        FormulaSpillRangeExpression spill => IsAllowedIndirectReferenceAst(spill.Anchor),
        FormulaBinaryExpression { Operator: FormulaBinaryOperator.Range or FormulaBinaryOperator.Intersection } bin =>
            IsAllowedIndirectReferenceAst(bin.Left) && IsAllowedIndirectReferenceAst(bin.Right),
        _ => false
    };

    private static bool TryParseR1C1Reference(
        EvalContext ctx,
        string refText,
        string currentSheet,
        out FormulaReference? reference,
        out string? errorCode)
    {
        reference = null;
        errorCode = FormulaValue.RefError;

        string targetSheet = currentSheet;
        ReadOnlySpan<char> span = refText.AsSpan().Trim();
        int bang = FindSheetBang(span);
        if (bang >= 0)
        {
            ReadOnlySpan<char> sheetPart = span[..bang].Trim();
            if (sheetPart.Length >= 2 && sheetPart[0] == '\'' && sheetPart[^1] == '\'')
                targetSheet = sheetPart[1..^1].ToString().Replace("''", "'", StringComparison.Ordinal);
            else
                targetSheet = sheetPart.ToString();
            span = span[(bang + 1)..].Trim();
        }

        if (!ctx.TryGetSheet(targetSheet, out WorksheetReadData? ws) || ws is null)
            return false;

        int colon = span.IndexOf(':');
        if (colon < 0)
        {
            if (!TryParseR1C1Part(span, ctx.CurrentRow, ctx.CurrentCol, out int? r, out int? c)) return false;
            int r1 = r ?? 1, r2 = r ?? Math.Max(1, ctx.GetCachedUsedBounds(ws).MaxRow);
            int c1 = c ?? 1, c2 = c ?? Math.Max(1, ctx.GetCachedUsedBounds(ws).MaxCol);
            reference = new FormulaReference([new FormulaArea(ws.Name, r1, c1, r2, c2)], IsFullColumn: !r.HasValue, IsFullRow: !c.HasValue);
            errorCode = null;
            return true;
        }

        if (!TryParseR1C1Part(span[..colon].Trim(), ctx.CurrentRow, ctx.CurrentCol, out int? sr, out int? sc) ||
            !TryParseR1C1Part(span[(colon + 1)..].Trim(), ctx.CurrentRow, ctx.CurrentCol, out int? er, out int? ec))
        {
            return false;
        }

        bool fullCol = !sr.HasValue && !er.HasValue && sc.HasValue && ec.HasValue;
        bool fullRow = !sc.HasValue && !ec.HasValue && sr.HasValue && er.HasValue;
        if (!fullCol && !fullRow && (!sr.HasValue || !er.HasValue || !sc.HasValue || !ec.HasValue)) return false;

        (int minR, int minC, int maxR, int maxC) = ctx.GetCachedUsedBounds(ws);
        int aR1 = fullCol ? Math.Max(1, Math.Min(minR == 0 ? 1 : minR, 1)) : Math.Min(sr!.Value, er!.Value);
        int aR2 = fullCol ? Math.Max(1, maxR) : Math.Max(sr!.Value, er!.Value);
        int aC1 = fullRow ? Math.Max(1, Math.Min(minC == 0 ? 1 : minC, 1)) : Math.Min(sc!.Value, ec!.Value);
        int aC2 = fullRow ? Math.Max(1, maxC) : Math.Max(sc!.Value, ec!.Value);
        reference = new FormulaReference([new FormulaArea(ws.Name, aR1, aC1, aR2, aC2)], fullCol, fullRow);
        errorCode = null;
        return true;
    }

    private static int FindSheetBang(ReadOnlySpan<char> s)
    {
        bool inQuote = false;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\'')
            {
                if (inQuote && i + 1 < s.Length && s[i + 1] == '\'') { i++; continue; }
                inQuote = !inQuote;
            }
            else if (s[i] == '!' && !inQuote) return i;
        }
        return -1;
    }

    private static bool TryParseR1C1Part(ReadOnlySpan<char> part, int baseRow, int baseCol, out int? row, out int? col)
    {
        row = null;
        col = null;
        if (part.IsEmpty) return false;

        int pos = 0;
        if (pos < part.Length && (part[pos] == 'R' || part[pos] == 'r'))
        {
            pos++;
            if (!TryReadR1C1Coord(part, ref pos, baseRow, A1CellAddress.MaxRow, out int r)) return false;
            row = r;
        }

        if (pos < part.Length && (part[pos] == 'C' || part[pos] == 'c'))
        {
            pos++;
            if (!TryReadR1C1Coord(part, ref pos, baseCol, A1CellAddress.MaxColumn, out int c)) return false;
            col = c;
        }

        return pos == part.Length && (row.HasValue || col.HasValue);
    }

    private static bool TryReadR1C1Coord(ReadOnlySpan<char> part, ref int pos, int baseCoord, int maxCoord, out int value)
    {
        value = baseCoord;
        if (pos >= part.Length || part[pos] is 'C' or 'c')
        {
            return value >= 1 && value <= maxCoord;
        }

        if (part[pos] == '[')
        {
            int close = part[pos..].IndexOf(']');
            if (close < 2) return false;
            ReadOnlySpan<char> numSpan = part.Slice(pos + 1, close - 1);
            if (!int.TryParse(numSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int delta)) return false;
            pos += close + 1;
            long target = (long)baseCoord + delta;
            if (target < 1 || target > maxCoord) return false;
            value = (int)target;
            return true;
        }

        int start = pos;
        while (pos < part.Length && char.IsAsciiDigit(part[pos])) pos++;
        if (pos == start) return false;
        if (!int.TryParse(part[start..pos], NumberStyles.None, CultureInfo.InvariantCulture, out int abs) || abs < 1 || abs > maxCoord)
            return false;
        value = abs;
        return true;
    }

    private static FormulaValue FnRow(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count > 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (args.Count == 0 || args[0] is FormulaOmittedArgumentExpression)
            return FormulaValue.FromNumber(ctx.CurrentRow);

        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
            return FormulaValue.FromError(refErr ?? FormulaValue.ValueError);
        if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaArea area = reference.Areas[0];
        if (area.RowCount == 1) return FormulaValue.FromNumber(area.StartRow);
        if (area.RowCount > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[area.RowCount, 1];
        for (int i = 0; i < area.RowCount; i++) res[i, 0] = FormulaValue.FromNumber(area.StartRow + i);
        return FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnRows(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
        {
            if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
            return FormulaValue.FromNumber(reference.IsFullColumn ? A1CellAddress.MaxRow : reference.Areas[0].RowCount);
        }
        if (refErr is not null) return FormulaValue.FromError(refErr);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        return FormulaValue.FromNumber(mat!.GetLength(0));
    }

    private static FormulaValue FnColumn(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count > 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (args.Count == 0 || args[0] is FormulaOmittedArgumentExpression)
            return FormulaValue.FromNumber(ctx.CurrentCol);

        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
            return FormulaValue.FromError(refErr ?? FormulaValue.ValueError);
        if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaArea area = reference.Areas[0];
        if (area.ColCount == 1) return FormulaValue.FromNumber(area.StartCol);
        if (area.ColCount > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[1, area.ColCount];
        for (int i = 0; i < area.ColCount; i++) res[0, i] = FormulaValue.FromNumber(area.StartCol + i);
        return FormulaValue.WrapArray(res);
    }

    private static FormulaValue FnColumns(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? refErr))
        {
            if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
            return FormulaValue.FromNumber(reference.IsFullRow ? A1CellAddress.MaxColumn : reference.Areas[0].ColCount);
        }
        if (refErr is not null) return FormulaValue.FromError(refErr);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        return FormulaValue.FromNumber(mat!.GetLength(1));
    }

    private static FormulaValue FnAddress(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 5) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue rv = ctx.Eval(args[0], sheet);
        if (rv.IsError) return rv;
        FormulaValue cv = ctx.Eval(args[1], sheet);
        if (cv.IsError) return cv;
        if (!rv.TryAsNumber(out double rd) || !cv.TryAsNumber(out double cd))
            return FormulaValue.FromError(FormulaValue.ValueError);

        double rdT = Math.Truncate(rd);
        double cdT = Math.Truncate(cd);
        if (rdT < 1.0 || rdT > A1CellAddress.MaxRow || cdT < 1.0 || cdT > A1CellAddress.MaxColumn)
            return FormulaValue.FromError(FormulaValue.ValueError);
        int row = (int)rdT;
        int col = (int)cdT;

        int absNum = 1;
        if (args.Count >= 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue av = ctx.Eval(args[2], sheet);
            if (av.IsError) return av;
            if (!av.TryAsNumber(out double ad)) return FormulaValue.FromError(FormulaValue.ValueError);
            double adT = Math.Truncate(ad);
            if (adT < 1.0 || adT > 4.0) return FormulaValue.FromError(FormulaValue.ValueError);
            absNum = (int)adT;
        }

        bool isA1 = true;
        if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue a1v = ctx.Eval(args[3], sheet);
            if (a1v.IsError) return a1v;
            if (!a1v.TryAsBoolean(out isA1)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        string sheetPrefix = string.Empty;
        if (args.Count == 5 && args[4] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue sv = ctx.Eval(args[4], sheet);
            if (sv.IsError) return sv;
            string sName = sv.AsString();
            if (!string.IsNullOrEmpty(sName))
            {
                sheetPrefix = A1Notation.NeedsSheetQuoting(sName)
                    ? "'" + sName.Replace("'", "''", StringComparison.Ordinal) + "'!"
                    : sName + "!";
            }
        }

        bool absRow = absNum is 1 or 2;
        bool absCol = absNum is 1 or 3;
        string coord;
        if (isA1)
        {
            string colName = SpreadsheetReferenceHelper.ColumnIndexToName(col);
            coord = string.Create(CultureInfo.InvariantCulture, $"{(absCol ? "$" : string.Empty)}{colName}{(absRow ? "$" : string.Empty)}{row}");
        }
        else
        {
            string rPart = absRow
                ? string.Create(CultureInfo.InvariantCulture, $"R{row}")
                : string.Create(CultureInfo.InvariantCulture, $"R[{row}]");
            string cPart = absCol
                ? string.Create(CultureInfo.InvariantCulture, $"C{col}")
                : string.Create(CultureInfo.InvariantCulture, $"C[{col}]");
            coord = rPart + cPart;
        }

        return FormulaValue.FromText(sheetPrefix + coord);
    }

    private static FormulaValue FnAreas(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? err))
            return FormulaValue.FromError(err ?? FormulaValue.ValueError);
        return FormulaValue.FromNumber(reference.Areas.Count);
    }

    private static FormulaValue FnFormulaText(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!ctx.TryResolveReference(args[0], sheet, out FormulaReference reference, out string? err))
            return FormulaValue.FromError(err ?? FormulaValue.NotAvailableError);
        if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaArea area = reference.Areas[0];
        if (!ctx.TryGetSheet(area.SheetName, out WorksheetReadData? ws) || ws is null)
            return FormulaValue.FromError(FormulaValue.RefError);

        if (area.RowCount == 1 && area.ColCount == 1)
        {
            SpreadsheetCellData? cell = ws.GetCell(area.StartRow, area.StartCol);
            return cell is not null && cell.HasFormula
                ? FormulaValue.FromText("=" + cell.Formula)
                : FormulaValue.FromError(FormulaValue.NotAvailableError);
        }

        if ((long)area.RowCount * area.ColCount > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var mat = new FormulaValue[area.RowCount, area.ColCount];
        for (int r = 0; r < area.RowCount; r++)
        {
            for (int c = 0; c < area.ColCount; c++)
            {
                SpreadsheetCellData? cell = ws.GetCell(area.StartRow + r, area.StartCol + c);
                mat[r, c] = cell is not null && cell.HasFormula
                    ? FormulaValue.FromText("=" + cell.Formula)
                    : FormulaValue.FromError(FormulaValue.NotAvailableError);
            }
        }
        return FormulaValue.WrapArray(mat);
    }

    internal static FormulaValue MaterializeArea(EvalContext ctx, FormulaArea area)
    {
        if (area.RowCount == 1 && area.ColCount == 1)
        {
            FormulaValue cv = ctx.EvaluateCell(area.SheetName, area.StartRow, area.StartCol);
            return cv.Kind == FormulaValueKind.Array ? cv.AsScalar() : cv;
        }

        if ((long)area.RowCount * area.ColCount > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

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
}
