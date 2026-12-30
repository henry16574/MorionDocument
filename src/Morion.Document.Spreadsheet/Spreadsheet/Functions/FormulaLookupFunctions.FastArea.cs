using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaLookupFunctions
{
    private static bool TryEvalFastAreaIndex(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        out FormulaValue result)
    {
        result = default;
        if (!ctx.TryResolveDirectSingleArea(args[0], sheet, out WorksheetReadData? areaWs, out FormulaArea area, out _))
        {
            return false;
        }

        bool isFullCol = args[0] is FormulaRangeReferenceExpression { IsFullColumn: true };
        bool isFullRow = args[0] is FormulaRangeReferenceExpression { IsFullRow: true };
        int logicalRows = isFullCol ? A1CellAddress.MaxRow : area.RowCount;
        int logicalCols = isFullRow ? A1CellAddress.MaxColumn : area.ColCount;
        if (!FormulaLookupReferenceFunctions.TryParseIndexCoords(ctx, sheet, args, logicalRows, logicalCols, out int rowNum, out int colNum, out string? idxErr))
        {
            result = FormulaValue.FromError(idxErr ?? FormulaValue.RefError);
            return true;
        }

        int baseRow = isFullCol ? 1 : area.StartRow;
        int baseCol = isFullRow ? 1 : area.StartCol;
        int r1 = rowNum == 0 ? area.StartRow : baseRow + rowNum - 1;
        int r2 = rowNum == 0 ? area.EndRow : r1;
        int c1 = colNum == 0 ? area.StartCol : baseCol + colNum - 1;
        int c2 = colNum == 0 ? area.EndCol : c1;

        if (r1 == r2 && c1 == c2)
        {
            FormulaValue cv = ctx.EvaluateSheetCell(areaWs!, r1, c1);
            result = cv.Kind == FormulaValueKind.Array ? cv.AsScalar() : cv;
            return true;
        }

        result = FormulaLookupReferenceFunctions.MaterializeArea(ctx, new FormulaArea(area.SheetName, r1, c1, r2, c2));
        return true;
    }

    private static bool TryEvalFastAreaXLookup(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        FormulaValue lookupVal,
        out FormulaValue result)
    {
        result = default;
        if (!ctx.TryResolveDirectSingleArea(args[1], sheet, out WorksheetReadData? keyWs, out FormulaArea keyArea, out _) ||
            !ctx.TryResolveDirectSingleArea(args[2], sheet, out WorksheetReadData? retWs, out FormulaArea retArea, out _))
        {
            return false;
        }

        int kRows = keyArea.RowCount;
        int kCols = keyArea.ColCount;
        if (kRows > 1 && kCols > 1)
        {
            result = FormulaValue.FromError(FormulaValue.ValueError);
            return true;
        }

        bool verticalKeys = kCols == 1 && (kRows > 1 || retArea.RowCount == kRows);
        int keyLen = verticalKeys ? kRows : kCols;
        if ((verticalKeys && retArea.RowCount != keyLen) || (!verticalKeys && retArea.ColCount != keyLen))
        {
            result = FormulaValue.FromError(FormulaValue.ValueError);
            return true;
        }

        if (!TryParseMatchAndSearchModes(ctx, sheet, args, 4, 5, out int matchMode, out int searchMode, out FormulaValue? modeErr))
        {
            result = modeErr!.Value;
            return true;
        }

        if (lookupVal.IsError)
        {
            result = lookupVal;
            return true;
        }

        int idx = FindXMatchIndexInArea(ctx, keyWs!, keyArea, verticalKeys, keyLen, lookupVal, matchMode, searchMode);
        if (idx < 0)
        {
            result = args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression
                ? ctx.Eval(args[3], sheet)
                : FormulaValue.FromError(FormulaValue.NotAvailableError);
            return true;
        }

        WorksheetReadData targetRetWs = retWs!;
        if (verticalKeys)
        {
            int targetRow = retArea.StartRow + idx;
            if (retArea.ColCount == 1)
            {
                FormulaValue v = ctx.EvaluateSheetCell(targetRetWs, targetRow, retArea.StartCol);
                result = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
                return true;
            }

            if (retArea.ColCount > ctx.Options.MaxArrayElements)
            {
                result = FormulaValue.FromError(FormulaValue.CalcError);
                return true;
            }

            var rowSlice = new FormulaValue[1, retArea.ColCount];
            for (int c = 0; c < retArea.ColCount; c++)
            {
                FormulaValue v = ctx.EvaluateSheetCell(targetRetWs, targetRow, retArea.StartCol + c);
                rowSlice[0, c] = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
            }
            result = FormulaValue.WrapArray(rowSlice);
            return true;
        }

        int targetCol = retArea.StartCol + idx;
        if (retArea.RowCount == 1)
        {
            FormulaValue v = ctx.EvaluateSheetCell(targetRetWs, retArea.StartRow, targetCol);
            result = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
            return true;
        }

        if (retArea.RowCount > ctx.Options.MaxArrayElements)
        {
            result = FormulaValue.FromError(FormulaValue.CalcError);
            return true;
        }

        var colSlice = new FormulaValue[retArea.RowCount, 1];
        for (int r = 0; r < retArea.RowCount; r++)
        {
            FormulaValue v = ctx.EvaluateSheetCell(targetRetWs, retArea.StartRow + r, targetCol);
            colSlice[r, 0] = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
        }
        result = FormulaValue.WrapArray(colSlice);
        return true;
    }

    private static bool TryEvalFastAreaMatch(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        FormulaValue lookupVal,
        out FormulaValue result)
    {
        result = default;
        if (!ctx.TryResolveDirectSingleArea(args[1], sheet, out WorksheetReadData? vecWs, out FormulaArea vecArea, out _))
        {
            return false;
        }

        if (vecArea.RowCount > 1 && vecArea.ColCount > 1)
        {
            result = FormulaValue.FromError(FormulaValue.NotAvailableError);
            return true;
        }

        int matchType = 1;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue mt = ctx.Eval(args[2], sheet);
            if (mt.IsError) { result = mt; return true; }
            if (!mt.TryAsNumber(out double md)) { result = FormulaValue.FromError(FormulaValue.ValueError); return true; }
            matchType = md == 0 ? 0 : (md > 0 ? 1 : -1);
        }

        if (lookupVal.IsError)
        {
            result = lookupVal;
            return true;
        }

        WorksheetReadData ws = vecWs!;
        bool vertical = vecArea.ColCount == 1;
        int len = vertical ? vecArea.RowCount : vecArea.ColCount;

        if (matchType == 0)
        {
            bool isTextLookup = lookupVal.Kind == FormulaValueKind.Text;
            bool hasWildcard = isTextLookup &&
                               (lookupVal.TextValue.Contains('*') || lookupVal.TextValue.Contains('?') || lookupVal.TextValue.Contains('~'));
            for (int i = 0; i < len; i++)
            {
                FormulaValue cand = GetAreaVectorCell(ctx, ws, vecArea, vertical, i);
                bool matched = isTextLookup && !hasWildcard
                    ? (cand.Kind == FormulaValueKind.Text && string.Equals(cand.TextValue, lookupVal.TextValue, StringComparison.OrdinalIgnoreCase))
                    : SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(cand, lookupVal, allowWildcards: true);
                if (matched)
                {
                    result = FormulaValue.FromNumber(i + 1);
                    return true;
                }
            }

            result = FormulaValue.FromError(FormulaValue.NotAvailableError);
            return true;
        }

        bool ascending = matchType > 0;
        int best = -1;
        for (int i = 0; i < len; i++)
        {
            FormulaValue cand = GetAreaVectorCell(ctx, ws, vecArea, vertical, i);
            if (!SpreadsheetFormulaEvaluator.SameComparableKind(cand, lookupVal)) continue;
            int cmp = SpreadsheetFormulaEvaluator.CompareValues(cand, lookupVal);
            if (ascending) { if (cmp <= 0) best = i; else break; }
            else { if (cmp >= 0) best = i; else break; }
        }

        result = best >= 0 ? FormulaValue.FromNumber(best + 1) : FormulaValue.FromError(FormulaValue.NotAvailableError);
        return true;
    }

    private static bool TryEvalFastAreaXMatch(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        FormulaValue lookupVal,
        out FormulaValue result)
    {
        result = default;
        if (!ctx.TryResolveDirectSingleArea(args[1], sheet, out WorksheetReadData? vecWs, out FormulaArea vecArea, out _))
        {
            return false;
        }

        if (vecArea.RowCount > 1 && vecArea.ColCount > 1)
        {
            result = FormulaValue.FromError(FormulaValue.NotAvailableError);
            return true;
        }

        if (!TryParseMatchAndSearchModes(ctx, sheet, args, 2, 3, out int matchMode, out int searchMode, out FormulaValue? modeErr))
        {
            result = modeErr!.Value;
            return true;
        }

        if (lookupVal.IsError)
        {
            result = lookupVal;
            return true;
        }

        bool vertical = vecArea.ColCount == 1;
        int len = vertical ? vecArea.RowCount : vecArea.ColCount;
        int idx = FindXMatchIndexInArea(ctx, vecWs!, vecArea, vertical, len, lookupVal, matchMode, searchMode);
        result = idx >= 0 ? FormulaValue.FromNumber(idx + 1) : FormulaValue.FromError(FormulaValue.NotAvailableError);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FormulaValue GetAreaVectorCell(
        EvalContext ctx,
        WorksheetReadData ws,
        FormulaArea area,
        bool vertical,
        int index)
    {
        FormulaValue v = vertical
            ? ctx.EvaluateSheetCell(ws, area.StartRow + index, area.StartCol)
            : ctx.EvaluateSheetCell(ws, area.StartRow, area.StartCol + index);
        return v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
    }

    private static int FindXMatchIndexInArea(
        EvalContext ctx,
        WorksheetReadData ws,
        FormulaArea area,
        bool vertical,
        int len,
        FormulaValue lookup,
        int matchMode,
        int searchMode)
    {
        if (len == 0) return -1;
        if (searchMode is 2 or -2)
        {
            return BinarySearchXMatchInArea(ctx, ws, area, vertical, len, lookup, matchMode, ascending: searchMode == 2);
        }

        bool reverse = searchMode < 0;
        int start = reverse ? len - 1 : 0;
        int end = reverse ? -1 : len;
        int step = reverse ? -1 : 1;

        if (matchMode == 0 && lookup.Kind == FormulaValueKind.Text)
        {
            string target = lookup.TextValue;
            for (int i = start; i != end; i += step)
            {
                FormulaValue item = GetAreaVectorCell(ctx, ws, area, vertical, i);
                if (item.Kind == FormulaValueKind.Text &&
                    string.Equals(item.TextValue, target, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        int bestIdx = -1;
        FormulaValue bestVal = FormulaValue.Empty;

        for (int i = start; i != end; i += step)
        {
            FormulaValue item = GetAreaVectorCell(ctx, ws, area, vertical, i);
            if (matchMode == 0)
            {
                if (SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(item, lookup, allowWildcards: false)) return i;
            }
            else if (matchMode == 2)
            {
                if (SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(item, lookup, allowWildcards: true)) return i;
            }
            else if (matchMode == 3)
            {
                if (RegexMatchValue(item, lookup)) return i;
            }
            else if (SpreadsheetFormulaEvaluator.SameComparableKind(item, lookup))
            {
                int cmp = SpreadsheetFormulaEvaluator.CompareValues(item, lookup);
                if (cmp == 0) return i;
                if (matchMode == -1 && cmp < 0 && (bestIdx < 0 || SpreadsheetFormulaEvaluator.CompareValues(item, bestVal) > 0))
                {
                    bestIdx = i;
                    bestVal = item;
                }
                else if (matchMode == 1 && cmp > 0 && (bestIdx < 0 || SpreadsheetFormulaEvaluator.CompareValues(item, bestVal) < 0))
                {
                    bestIdx = i;
                    bestVal = item;
                }
            }
        }

        return bestIdx;
    }

    private static int BinarySearchXMatchInArea(
        EvalContext ctx,
        WorksheetReadData ws,
        FormulaArea area,
        bool vertical,
        int len,
        FormulaValue lookup,
        int matchMode,
        bool ascending)
    {
        int lo = 0, hi = len - 1;
        int bestSmaller = -1, bestLarger = -1;
        bool lookupEmpty = lookup.Kind == FormulaValueKind.Empty;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            FormulaValue midVal = GetAreaVectorCell(ctx, ws, area, vertical, mid);
            if (midVal.Kind == FormulaValueKind.Empty)
            {
                if (lookupEmpty) return mid;
                // Excel sorts blank cells last in both ascending and descending order.
                hi = mid - 1;
                continue;
            }
            if (lookupEmpty)
            {
                lo = mid + 1;
                continue;
            }

            bool sameKind = SpreadsheetFormulaEvaluator.SameComparableKind(midVal, lookup);
            int cmp = SpreadsheetFormulaEvaluator.CompareValues(midVal, lookup);
            if (cmp == 0 && sameKind) return mid;

            if (cmp < 0)
            {
                if (sameKind) bestSmaller = mid;
                if (ascending) lo = mid + 1; else hi = mid - 1;
            }
            else
            {
                if (sameKind) bestLarger = mid;
                if (ascending) hi = mid - 1; else lo = mid + 1;
            }
        }

        return matchMode switch
        {
            -1 => bestSmaller,
            1 => bestLarger,
            _ => -1
        };
    }
}
