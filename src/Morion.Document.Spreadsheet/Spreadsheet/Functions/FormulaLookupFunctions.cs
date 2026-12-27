using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements Excel lookup functions (<c>VLOOKUP</c>, <c>HLOOKUP</c>, <c>LOOKUP</c>, <c>XLOOKUP</c>,
/// <c>INDEX</c>, <c>MATCH</c>, <c>XMATCH</c>, <c>CHOOSE</c>, <c>TRANSPOSE</c>, <c>HYPERLINK</c>, <c>GETPIVOTDATA</c>)
/// and registers companion reference functions from <see cref="FormulaLookupReferenceFunctions"/>.
/// </summary>
internal static partial class FormulaLookupFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["VLOOKUP"] = FnVLookup;
        map["HLOOKUP"] = FnHLookup;
        map["LOOKUP"] = FnLookup;
        map["XLOOKUP"] = FnXLookup;
        map["INDEX"] = FnIndex;
        map["MATCH"] = FnMatch;
        map["XMATCH"] = FnXMatch;
        map["CHOOSE"] = FnChoose;
        map["TRANSPOSE"] = FnTranspose;
        map["HYPERLINK"] = FnHyperlink;
        map["GETPIVOTDATA"] = FnGetPivotData;
        FormulaLookupReferenceFunctions.Register(map);
    }

    private static FormulaValue FnVLookup(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        FnVHLookupCore(ctx, sheet, args, vertical: true);

    private static FormulaValue FnHLookup(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        FnVHLookupCore(ctx, sheet, args, vertical: false);

    private static FormulaValue FnVHLookupCore(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool vertical)
    {
        if (args.Count is < 3 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue lookupVal = ctx.Eval(args[0], sheet);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? table, out FormulaValue? tErr))
            return tErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue idxVal = ctx.Eval(args[2], sheet);
        if (idxVal.IsError) return idxVal;
        if (!idxVal.TryAsNumber(out double idxD)) return FormulaValue.FromError(FormulaValue.ValueError);
        int idx = (int)Math.Truncate(idxD);
        int limit = vertical ? table!.GetLength(1) : table!.GetLength(0);
        if (idx < 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (idx > limit) return FormulaValue.FromError(FormulaValue.RefError);

        bool approx = true;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue rv = ctx.Eval(args[3], sheet);
            if (rv.IsError) return rv;
            if (!rv.TryAsBoolean(out approx)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        int scanLen = vertical ? table.GetLength(0) : table.GetLength(1);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(lookupVal, key =>
        {
            if (key.IsError) return key;
            int match = -1;
            for (int i = 0; i < scanLen; i++)
            {
                FormulaValue cand = vertical ? table[i, 0] : table[0, i];
                if (!approx)
                {
                    if (SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(cand, key, allowWildcards: true))
                    {
                        match = i;
                        break;
                    }
                }
                else if (SpreadsheetFormulaEvaluator.SameComparableKind(cand, key))
                {
                    int cmp = SpreadsheetFormulaEvaluator.CompareValues(cand, key);
                    if (cmp <= 0) match = i;
                    else break;
                }
            }

            if (match < 0) return FormulaValue.FromError(FormulaValue.NotAvailableError);
            return vertical ? table[match, idx - 1] : table[idx - 1, match];
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnLookup(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue lookupVal = ctx.Eval(args[0], sheet);

        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            if (!SpreadsheetFormulaEvaluator.TryResolveVector(ctx, args[1], sheet, out List<FormulaValue>? keys, out FormulaValue? kErr))
                return kErr ?? FormulaValue.FromError(FormulaValue.NotAvailableError);
            if (!SpreadsheetFormulaEvaluator.TryResolveVector(ctx, args[2], sheet, out List<FormulaValue>? vals, out FormulaValue? vErr))
                return vErr ?? FormulaValue.FromError(FormulaValue.NotAvailableError);

            return SpreadsheetFormulaEvaluator.BroadcastUnary(lookupVal, key =>
            {
                if (key.IsError) return key;
                int pos = FindApproxMatch(keys!, key, ascending: true);
                return pos >= 0 && pos < vals!.Count
                    ? vals[pos]
                    : FormulaValue.FromError(FormulaValue.NotAvailableError);
            }, ctx.Options.MaxArrayElements);
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? mat, out FormulaValue? mErr))
            return mErr ?? FormulaValue.FromError(FormulaValue.NotAvailableError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        bool horizontal = cols > rows;
        int len = horizontal ? cols : rows;
        var vec = new List<FormulaValue>(len);
        for (int i = 0; i < len; i++) vec.Add(horizontal ? mat[0, i] : mat[i, 0]);

        return SpreadsheetFormulaEvaluator.BroadcastUnary(lookupVal, key =>
        {
            if (key.IsError) return key;
            int pos = FindApproxMatch(vec, key, ascending: true);
            if (pos < 0) return FormulaValue.FromError(FormulaValue.NotAvailableError);
            return horizontal ? mat[rows - 1, pos] : mat[pos, cols - 1];
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnXLookup(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 6) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue lookupVal = ctx.Eval(args[0], sheet);
        if (lookupVal.Kind == FormulaValueKind.Array && lookupVal.RowCount == 1 && lookupVal.ColumnCount == 1)
        {
            lookupVal = lookupVal.AsScalar();
        }

        if (lookupVal.Kind != FormulaValueKind.Array &&
            TryEvalFastAreaXLookup(ctx, sheet, args, lookupVal, out FormulaValue fastXLookupResult))
        {
            return fastXLookupResult;
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? keyMat, out FormulaValue? kErr))
            return kErr ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[2], sheet, out FormulaValue[,]? retMat, out FormulaValue? rErr))
            return rErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        int kRows = keyMat!.GetLength(0), kCols = keyMat.GetLength(1);
        if (kRows > 1 && kCols > 1) return FormulaValue.FromError(FormulaValue.ValueError);

        bool verticalKeys = kCols == 1 && (kRows > 1 || retMat!.GetLength(0) == kRows);
        int keyLen = verticalKeys ? kRows : kCols;
        int retRows = retMat!.GetLength(0), retCols = retMat.GetLength(1);
        if ((verticalKeys && retRows != keyLen) || (!verticalKeys && retCols != keyLen))
            return FormulaValue.FromError(FormulaValue.ValueError);

        if (!TryParseMatchAndSearchModes(ctx, sheet, args, 4, 5, out int matchMode, out int searchMode, out FormulaValue? modeErr))
            return modeErr!.Value;

        var keys = new List<FormulaValue>(keyLen);
        for (int i = 0; i < keyLen; i++) keys.Add(verticalKeys ? keyMat[i, 0] : keyMat[0, i]);

        if (lookupVal.Kind != FormulaValueKind.Array)
        {
            if (lookupVal.IsError) return lookupVal;
            int idx = FindXMatchIndex(keys, lookupVal, matchMode, searchMode);
            if (idx < 0)
            {
                return args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression
                    ? ctx.Eval(args[3], sheet)
                    : FormulaValue.FromError(FormulaValue.NotAvailableError);
            }
            return ExtractXLookupReturnSlice(retMat, idx, verticalKeys);
        }

        FormulaValue notFound = args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[3], sheet)
            : FormulaValue.FromError(FormulaValue.NotAvailableError);

        return SpreadsheetFormulaEvaluator.BroadcastUnary(lookupVal, key =>
        {
            if (key.IsError) return key;
            int idx = FindXMatchIndex(keys, key, matchMode, searchMode);
            if (idx < 0) return notFound.AsScalar();
            return verticalKeys ? retMat[idx, 0] : retMat[0, idx];
        }, ctx.Options.MaxArrayElements);
    }

    internal static bool TryResolveXLookupReference(
        EvalContext ctx,
        IReadOnlyList<FormulaExpression> args,
        string sheet,
        out FormulaReference? reference,
        out string? errorCode,
        out bool handled)
    {
        reference = null;
        errorCode = null;
        handled = false;
        if (args.Count is < 3 or > 6)
        {
            handled = true;
            errorCode = FormulaValue.ValueError;
            return false;
        }

        FormulaValue lookupVal = ctx.Eval(args[0], sheet);
        if (lookupVal.Kind == FormulaValueKind.Array && lookupVal.RowCount == 1 && lookupVal.ColumnCount == 1)
        {
            lookupVal = lookupVal.AsScalar();
        }
        if (lookupVal.Kind == FormulaValueKind.Array)
        {
            return false;
        }

        if (lookupVal.IsError)
        {
            handled = true;
            errorCode = lookupVal.ErrorCode;
            return false;
        }

        if (!ctx.TryResolveReference(args[2], sheet, out FormulaReference retRef, out string? retRefErr))
        {
            if (retRefErr is not null)
            {
                handled = true;
                errorCode = retRefErr;
            }
            return false;
        }

        if (retRef.Areas.Count != 1)
        {
            handled = true;
            errorCode = FormulaValue.ValueError;
            return false;
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? keyMat, out FormulaValue? kErr))
        {
            handled = true;
            errorCode = kErr?.ErrorCode ?? FormulaValue.ValueError;
            return false;
        }

        FormulaArea retArea = retRef.Areas[0];
        int kRows = keyMat!.GetLength(0), kCols = keyMat.GetLength(1);
        if (kRows > 1 && kCols > 1)
        {
            handled = true;
            errorCode = FormulaValue.ValueError;
            return false;
        }

        bool verticalKeys = kCols == 1 && (kRows > 1 || retArea.RowCount == kRows);
        int keyLen = verticalKeys ? kRows : kCols;
        if ((verticalKeys && retArea.RowCount != keyLen) || (!verticalKeys && retArea.ColCount != keyLen))
        {
            handled = true;
            errorCode = FormulaValue.ValueError;
            return false;
        }

        if (!TryParseMatchAndSearchModes(ctx, sheet, args, 4, 5, out int matchMode, out int searchMode, out FormulaValue? modeErr))
        {
            handled = true;
            errorCode = modeErr?.ErrorCode ?? FormulaValue.ValueError;
            return false;
        }

        var keys = new List<FormulaValue>(keyLen);
        for (int i = 0; i < keyLen; i++) keys.Add(verticalKeys ? keyMat[i, 0] : keyMat[0, i]);

        int idx = FindXMatchIndex(keys, lookupVal, matchMode, searchMode);
        if (idx < 0)
        {
            if (args.Count >= 4 && args[3] is not FormulaOmittedArgumentExpression)
            {
                if (ctx.TryResolveReference(args[3], sheet, out FormulaReference fallbackRef, out string? fbErr))
                {
                    handled = true;
                    reference = fallbackRef;
                    return true;
                }
                if (fbErr is not null)
                {
                    handled = true;
                    errorCode = fbErr;
                }
                return false;
            }

            handled = true;
            errorCode = FormulaValue.NotAvailableError;
            return false;
        }

        handled = true;
        reference = verticalKeys
            ? new FormulaReference([new FormulaArea(retArea.SheetName, retArea.StartRow + idx, retArea.StartCol, retArea.StartRow + idx, retArea.EndCol)])
            : new FormulaReference([new FormulaArea(retArea.SheetName, retArea.StartRow, retArea.StartCol + idx, retArea.EndRow, retArea.StartCol + idx)]);
        return true;
    }

    private static FormulaValue ExtractXLookupReturnSlice(FormulaValue[,] retMat, int idx, bool verticalKeys)
    {
        int rows = retMat.GetLength(0), cols = retMat.GetLength(1);
        if (verticalKeys)
        {
            if (cols == 1) return retMat[idx, 0];
            var slice = new FormulaValue[1, cols];
            for (int c = 0; c < cols; c++) slice[0, c] = retMat[idx, c];
            return FormulaValue.WrapArray(slice);
        }

        if (rows == 1) return retMat[0, idx];
        var colSlice = new FormulaValue[rows, 1];
        for (int r = 0; r < rows; r++) colSlice[r, 0] = retMat[r, idx];
        return FormulaValue.WrapArray(colSlice);
    }

    private static FormulaValue FnIndex(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);

        if (args.Count is 2 or 3 &&
            TryEvalFastAreaIndex(ctx, sheet, args, out FormulaValue fastIndexResult))
        {
            return fastIndexResult;
        }

        if (ctx.TryResolveReference(args[0], sheet, out FormulaReference areaRef, out string? refErr))
        {
            if (!FormulaLookupReferenceFunctions.TryResolveIndexReference(ctx, areaRef, args, sheet, out FormulaReference? resolved, out string? idxErr))
                return FormulaValue.FromError(idxErr ?? FormulaValue.RefError);
            return FormulaLookupReferenceFunctions.MaterializeArea(ctx, resolved!.Areas[0]);
        }
        if (refErr is not null) return FormulaValue.FromError(refErr);

        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue av = ctx.Eval(args[3], sheet);
            if (av.IsError) return av;
            if (!av.TryAsNumber(out double ad)) return FormulaValue.FromError(FormulaValue.ValueError);
            if ((int)Math.Truncate(ad) != 1) return FormulaValue.FromError(FormulaValue.RefError);
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.RefError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        if (!FormulaLookupReferenceFunctions.TryParseIndexCoords(ctx, sheet, args, rows, cols, out int rowNum, out int colNum, out string? cErr))
            return FormulaValue.FromError(cErr!);

        if (rowNum > 0 && colNum > 0) return mat[rowNum - 1, colNum - 1];
        if (rowNum == 0 && colNum == 0) return rows == 1 && cols == 1 ? mat[0, 0] : FormulaValue.WrapArray(mat);
        if (rowNum == 0)
        {
            var colSlice = new FormulaValue[rows, 1];
            for (int r = 0; r < rows; r++) colSlice[r, 0] = mat[r, colNum - 1];
            return rows == 1 ? colSlice[0, 0] : FormulaValue.WrapArray(colSlice);
        }

        var rowSlice = new FormulaValue[1, cols];
        for (int c = 0; c < cols; c++) rowSlice[0, c] = mat[rowNum - 1, c];
        return cols == 1 ? rowSlice[0, 0] : FormulaValue.WrapArray(rowSlice);
    }

    private static FormulaValue FnMatch(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue lookupVal = ctx.Eval(args[0], sheet);
        if (lookupVal.Kind != FormulaValueKind.Array &&
            TryEvalFastAreaMatch(ctx, sheet, args, lookupVal, out FormulaValue fastMatchResult))
        {
            return fastMatchResult;
        }

        if (!SpreadsheetFormulaEvaluator.TryResolveVector(ctx, args[1], sheet, out List<FormulaValue>? vec, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.NotAvailableError);

        int matchType = 1;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue mt = ctx.Eval(args[2], sheet);
            if (mt.IsError) return mt;
            if (!mt.TryAsNumber(out double md)) return FormulaValue.FromError(FormulaValue.ValueError);
            matchType = md == 0 ? 0 : (md > 0 ? 1 : -1);
        }

        return SpreadsheetFormulaEvaluator.BroadcastUnary(lookupVal, key =>
        {
            if (key.IsError) return key;
            if (matchType == 0)
            {
                for (int i = 0; i < vec!.Count; i++)
                {
                    if (SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(vec[i], key, allowWildcards: true))
                        return FormulaValue.FromNumber(i + 1);
                }
                return FormulaValue.FromError(FormulaValue.NotAvailableError);
            }

            int pos = FindApproxMatch(vec!, key, ascending: matchType > 0);
            return pos >= 0 ? FormulaValue.FromNumber(pos + 1) : FormulaValue.FromError(FormulaValue.NotAvailableError);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnXMatch(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue lookupVal = ctx.Eval(args[0], sheet);
        if (lookupVal.Kind != FormulaValueKind.Array &&
            TryEvalFastAreaXMatch(ctx, sheet, args, lookupVal, out FormulaValue fastXMatchResult))
        {
            return fastXMatchResult;
        }

        if (!SpreadsheetFormulaEvaluator.TryResolveVector(ctx, args[1], sheet, out List<FormulaValue>? vec, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        if (!TryParseMatchAndSearchModes(ctx, sheet, args, 2, 3, out int matchMode, out int searchMode, out FormulaValue? modeErr))
            return modeErr!.Value;

        return SpreadsheetFormulaEvaluator.BroadcastUnary(lookupVal, key =>
        {
            if (key.IsError) return key;
            int idx = FindXMatchIndex(vec!, key, matchMode, searchMode);
            return idx >= 0 ? FormulaValue.FromNumber(idx + 1) : FormulaValue.FromError(FormulaValue.NotAvailableError);
        }, ctx.Options.MaxArrayElements);
    }

    private static bool TryParseMatchAndSearchModes(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int matchArgIdx,
        int searchArgIdx,
        out int matchMode,
        out int searchMode,
        out FormulaValue? error)
    {
        matchMode = 0;
        searchMode = 1;
        error = null;

        if (args.Count > matchArgIdx && args[matchArgIdx] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue mv = ctx.Eval(args[matchArgIdx], sheet);
            if (mv.IsError) { error = mv; return false; }
            if (!mv.TryAsNumber(out double md)) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
            matchMode = (int)Math.Truncate(md);
            if (matchMode is not (-1 or 0 or 1 or 2 or 3))
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }
        }

        if (args.Count > searchArgIdx && args[searchArgIdx] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue sv = ctx.Eval(args[searchArgIdx], sheet);
            if (sv.IsError) { error = sv; return false; }
            if (!sv.TryAsNumber(out double sd)) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
            searchMode = (int)Math.Truncate(sd);
            if (searchMode is not (-2 or -1 or 1 or 2))
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }
        }

        if (matchMode is 2 or 3 && searchMode is 2 or -2)
        {
            error = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }
        return true;
    }

    private static int FindApproxMatch(List<FormulaValue> vec, FormulaValue key, bool ascending)
    {
        int best = -1;
        for (int i = 0; i < vec.Count; i++)
        {
            if (!SpreadsheetFormulaEvaluator.SameComparableKind(vec[i], key)) continue;
            int cmp = SpreadsheetFormulaEvaluator.CompareValues(vec[i], key);
            if (ascending) { if (cmp <= 0) best = i; else break; }
            else { if (cmp >= 0) best = i; else break; }
        }
        return best;
    }

    private static int FindXMatchIndex(List<FormulaValue> keys, FormulaValue lookup, int matchMode, int searchMode)
    {
        if (keys.Count == 0) return -1;
        if (searchMode is 2 or -2)
            return BinarySearchXMatch(keys, lookup, matchMode, ascending: searchMode == 2);

        bool reverse = searchMode < 0;
        int start = reverse ? keys.Count - 1 : 0;
        int end = reverse ? -1 : keys.Count;
        int step = reverse ? -1 : 1;
        int bestIdx = -1;
        FormulaValue bestVal = FormulaValue.Empty;

        for (int i = start; i != end; i += step)
        {
            FormulaValue item = keys[i];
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

    private static int BinarySearchXMatch(List<FormulaValue> keys, FormulaValue lookup, int matchMode, bool ascending)
    {
        int lo = 0, hi = keys.Count - 1;
        int bestSmaller = -1, bestLarger = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int cmp = SpreadsheetFormulaEvaluator.CompareValues(keys[mid], lookup);
            if (cmp == 0 && SpreadsheetFormulaEvaluator.SameComparableKind(keys[mid], lookup)) return mid;

            if (cmp < 0)
            {
                bestSmaller = mid;
                if (ascending) lo = mid + 1; else hi = mid - 1;
            }
            else
            {
                bestLarger = mid;
                if (ascending) hi = mid - 1; else lo = mid + 1;
            }
        }

        return matchMode switch
        {
            -1 => bestSmaller >= 0 && SpreadsheetFormulaEvaluator.SameComparableKind(keys[bestSmaller], lookup) ? bestSmaller : -1,
            1 => bestLarger >= 0 && SpreadsheetFormulaEvaluator.SameComparableKind(keys[bestLarger], lookup) ? bestLarger : -1,
            _ => -1
        };
    }

    private static bool RegexMatchValue(FormulaValue candidate, FormulaValue patternVal)
    {
        if (candidate.IsError || patternVal.IsError) return false;
        try
        {
            return Regex.IsMatch(candidate.AsString(), patternVal.AsString(), RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static FormulaValue FnChoose(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue idxVal = ctx.Eval(args[0], sheet);
        if (idxVal.Kind != FormulaValueKind.Array)
        {
            if (idxVal.IsError) return idxVal;
            if (!idxVal.TryAsNumber(out double idxD)) return FormulaValue.FromError(FormulaValue.ValueError);
            int idx = (int)Math.Truncate(idxD);
            if (idx < 1 || idx >= args.Count) return FormulaValue.FromError(FormulaValue.ValueError);
            return args[idx] is FormulaOmittedArgumentExpression ? FormulaValue.FromNumber(0.0) : ctx.Eval(args[idx], sheet);
        }

        return SpreadsheetFormulaEvaluator.BroadcastUnary(idxVal, item =>
        {
            if (item.IsError) return item;
            if (!item.TryAsNumber(out double idxD)) return FormulaValue.FromError(FormulaValue.ValueError);
            int idx = (int)Math.Truncate(idxD);
            if (idx < 1 || idx >= args.Count) return FormulaValue.FromError(FormulaValue.ValueError);
            return args[idx] is FormulaOmittedArgumentExpression
                ? FormulaValue.FromNumber(0.0)
                : ctx.Eval(args[idx], sheet).AsScalar();
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnTranspose(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        if (rows == 1 && cols == 1) return mat[0, 0];
        var transposed = new FormulaValue[cols, rows];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                transposed[c, r] = mat[r, c];
        return FormulaValue.WrapArray(transposed);
    }

    private static FormulaValue FnHyperlink(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue link = ctx.Eval(args[0], sheet);
        if (link.IsError) return link;
        if (args.Count == 2 && args[1] is not FormulaOmittedArgumentExpression)
            return ctx.Eval(args[1], sheet);
        return link;
    }

    private enum PivotAggKind { Sum, Count, Average, Max, Min, Product }

    private static (PivotAggKind Kind, string BaseField) ParsePivotDataField(string dataField)
    {
        ReadOnlySpan<char> s = dataField.AsSpan().Trim();
        if (s.StartsWith("Sum of ", StringComparison.OrdinalIgnoreCase)) return (PivotAggKind.Sum, s[7..].Trim().ToString());
        if (s.StartsWith("Count of ", StringComparison.OrdinalIgnoreCase)) return (PivotAggKind.Count, s[9..].Trim().ToString());
        if (s.StartsWith("Average of ", StringComparison.OrdinalIgnoreCase)) return (PivotAggKind.Average, s[11..].Trim().ToString());
        if (s.StartsWith("Max of ", StringComparison.OrdinalIgnoreCase)) return (PivotAggKind.Max, s[7..].Trim().ToString());
        if (s.StartsWith("Min of ", StringComparison.OrdinalIgnoreCase)) return (PivotAggKind.Min, s[7..].Trim().ToString());
        if (s.StartsWith("Product of ", StringComparison.OrdinalIgnoreCase)) return (PivotAggKind.Product, s[11..].Trim().ToString());
        return (PivotAggKind.Sum, dataField);
    }

    private static FormulaValue FnGetPivotData(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2 || (args.Count - 2) % 2 != 0) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue dataFieldVal = ctx.Eval(args[0], sheet);
        if (dataFieldVal.IsError) return dataFieldVal;
        string dataField = dataFieldVal.AsString().Trim();
        if (string.IsNullOrEmpty(dataField)) return FormulaValue.FromError(FormulaValue.RefError);

        if (!ctx.TryResolveReference(args[1], sheet, out FormulaReference pivotRef, out _) || pivotRef.Areas.Count != 1)
            return FormulaValue.FromError(FormulaValue.RefError);

        FormulaArea anchor = pivotRef.Areas[0];
        if (!ctx.TryGetSheet(anchor.SheetName, out WorksheetReadData? ws) || ws is null)
            return FormulaValue.FromError(FormulaValue.RefError);

        (int _, int _, int maxR, int maxC) = ctx.GetCachedUsedBounds(ws);
        if (anchor.StartRow > maxR || anchor.StartCol > maxC) return FormulaValue.FromError(FormulaValue.RefError);

        var filters = new List<(string Field, FormulaValue Item)>();
        for (int i = 2; i < args.Count; i += 2)
        {
            FormulaValue f = ctx.Eval(args[i], sheet);
            FormulaValue v = ctx.Eval(args[i + 1], sheet);
            if (f.IsError) return f;
            if (v.IsError) return v;
            filters.Add((f.AsString().Trim(), v));
        }

        (PivotAggKind aggKind, string baseField) = ParsePivotDataField(dataField);

        // Try cross-tab / multi-row PivotTable layout first when top-left cell matches dataField or multi-row headers exist.
        if (TryEvalCrossTabPivotData(ctx, ws, anchor, maxR, maxC, dataField, baseField, filters, out FormulaValue crossTabResult))
        {
            return crossTabResult;
        }

        int dataCol = -1;
        var headerCols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int c = anchor.StartCol; c <= maxC; c++)
        {
            FormulaValue hv = ctx.EvaluateCell(ws.Name, anchor.StartRow, c);
            if (hv.Kind == FormulaValueKind.Empty) break;
            string hText = hv.AsString().Trim();
            headerCols.TryAdd(hText, c);
            if (StringComparer.OrdinalIgnoreCase.Equals(hText, dataField)) dataCol = c;
        }

        if (dataCol < 0 && !StringComparer.OrdinalIgnoreCase.Equals(baseField, dataField))
        {
            if (headerCols.TryGetValue(baseField, out int baseCol)) dataCol = baseCol;
        }
        if (dataCol < 0) return FormulaValue.FromError(FormulaValue.RefError);

        var nums = new List<double>();
        int nonEmptyCount = 0;
        var carryForward = new Dictionary<int, FormulaValue>();

        for (int r = anchor.StartRow + 1; r <= maxR; r++)
        {
            bool rowBlank = true;
            foreach (int c in headerCols.Values)
            {
                if (ctx.EvaluateCell(ws.Name, r, c).Kind != FormulaValueKind.Empty) { rowBlank = false; break; }
            }
            if (rowBlank) break;

            // Skip explicit Grand Total / Total summary rows when aggregating raw detail rows.
            FormulaValue firstColVal = ctx.EvaluateCell(ws.Name, r, anchor.StartCol);
            if (firstColVal.Kind == FormulaValueKind.Text && IsPivotTotalLabel(firstColVal.TextValue))
            {
                if (filters.Count == 0)
                {
                    FormulaValue totalCell = ctx.EvaluateCell(ws.Name, r, dataCol);
                    if (totalCell.IsError) return totalCell;
                    if (totalCell.Kind == FormulaValueKind.Number) return totalCell;
                }
                continue;
            }

            bool allMatch = true;
            for (int f = 0; f < filters.Count; f++)
            {
                if (!headerCols.TryGetValue(filters[f].Field, out int fCol)) return FormulaValue.FromError(FormulaValue.RefError);
                FormulaValue cellVal = ctx.EvaluateCell(ws.Name, r, fCol);
                if (cellVal.Kind != FormulaValueKind.Empty) carryForward[fCol] = cellVal;
                else if (carryForward.TryGetValue(fCol, out FormulaValue carried)) cellVal = carried;

                if (!SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(cellVal, filters[f].Item, allowWildcards: false))
                {
                    allMatch = false;
                    break;
                }
            }

            if (allMatch)
            {
                FormulaValue dv = ctx.EvaluateCell(ws.Name, r, dataCol);
                if (dv.IsError) return dv;
                if (dv.Kind != FormulaValueKind.Empty) nonEmptyCount++;
                if (dv.TryAsNumber(out double num)) nums.Add(num);
            }
        }

        return AggregatePivotValues(nums, nonEmptyCount, aggKind);
    }

    private static bool TryEvalCrossTabPivotData(
        EvalContext ctx,
        WorksheetReadData ws,
        FormulaArea anchor,
        int maxR,
        int maxC,
        string dataField,
        string baseField,
        List<(string Field, FormulaValue Item)> filters,
        out FormulaValue result)
    {
        result = FormulaValue.FromError(FormulaValue.RefError);
        FormulaValue corner = ctx.EvaluateCell(ws.Name, anchor.StartRow, anchor.StartCol);
        string cornerText = corner.AsString().Trim();

        // Detect 2-row cross-tab header:
        // Row anchor.StartRow: [dataField | ColFieldName ...] (or ["", ColFieldName ...])
        // Row anchor.StartRow+1: [RowField1, ..., ColItem1, ColItem2, ..., Grand Total]
        bool cornerMatchesData = StringComparer.OrdinalIgnoreCase.Equals(cornerText, dataField) ||
                                 StringComparer.OrdinalIgnoreCase.Equals(cornerText, baseField);
        if (!cornerMatchesData) return false;

        int subHeaderRow = anchor.StartRow + 1;
        if (subHeaderRow > maxR) return false;

        // Find table right bound across anchor.StartRow and subHeaderRow.
        int endCol = anchor.StartCol;
        for (int c = anchor.StartCol; c <= maxC; c++)
        {
            FormulaValue v0 = ctx.EvaluateCell(ws.Name, anchor.StartRow, c);
            FormulaValue v1 = ctx.EvaluateCell(ws.Name, subHeaderRow, c);
            if (v0.Kind == FormulaValueKind.Empty && v1.Kind == FormulaValueKind.Empty)
            {
                if (c > anchor.StartCol) break;
            }
            else
            {
                endCol = c;
            }
        }
        if (endCol <= anchor.StartCol) return false;

        // Locate column-field banner cell on anchor.StartRow (first non-empty cell after corner).
        int colSectionStart = -1;
        string? colFieldName = null;
        for (int c = anchor.StartCol + 1; c <= endCol; c++)
        {
            FormulaValue v0 = ctx.EvaluateCell(ws.Name, anchor.StartRow, c);
            if (v0.Kind != FormulaValueKind.Empty)
            {
                colSectionStart = c;
                colFieldName = v0.AsString().Trim();
                break;
            }
        }
        if (colSectionStart < 0 || string.IsNullOrEmpty(colFieldName)) return false;

        // Row field headers occupy anchor.StartCol .. colSectionStart - 1 on subHeaderRow.
        var rowFieldCols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int c = anchor.StartCol; c < colSectionStart; c++)
        {
            string rf = ctx.EvaluateCell(ws.Name, subHeaderRow, c).AsString().Trim();
            if (!string.IsNullOrEmpty(rf)) rowFieldCols.TryAdd(rf, c);
        }
        if (rowFieldCols.Count == 0) return false;

        // Determine target column from filters (matching colFieldName) or Total/Grand Total column.
        FormulaValue? colFilterItem = null;
        var rowFilters = new List<(int Col, FormulaValue Item)>();
        for (int i = 0; i < filters.Count; i++)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(filters[i].Field, colFieldName))
            {
                colFilterItem = filters[i].Item;
            }
            else if (rowFieldCols.TryGetValue(filters[i].Field, out int rc))
            {
                rowFilters.Add((rc, filters[i].Item));
            }
            else
            {
                result = FormulaValue.FromError(FormulaValue.RefError);
                return true;
            }
        }

        int targetCol = -1;
        for (int c = colSectionStart; c <= endCol; c++)
        {
            FormulaValue ch = ctx.EvaluateCell(ws.Name, subHeaderRow, c);
            if (colFilterItem.HasValue)
            {
                if (SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(ch, colFilterItem.Value, allowWildcards: false))
                {
                    targetCol = c;
                    break;
                }
            }
            else if (ch.Kind == FormulaValueKind.Text && IsPivotTotalLabel(ch.TextValue))
            {
                targetCol = c;
                break;
            }
        }
        if (targetCol < 0)
        {
            result = FormulaValue.FromError(FormulaValue.RefError);
            return true;
        }

        var carry = new Dictionary<int, FormulaValue>();
        for (int r = subHeaderRow + 1; r <= maxR; r++)
        {
            bool rowBlank = true;
            for (int c = anchor.StartCol; c <= endCol; c++)
            {
                if (ctx.EvaluateCell(ws.Name, r, c).Kind != FormulaValueKind.Empty) { rowBlank = false; break; }
            }
            if (rowBlank) break;

            FormulaValue lead = ctx.EvaluateCell(ws.Name, r, anchor.StartCol);
            bool isTotalRow = lead.Kind == FormulaValueKind.Text && IsPivotTotalLabel(lead.TextValue);
            if (rowFilters.Count == 0)
            {
                if (isTotalRow)
                {
                    result = ctx.EvaluateCell(ws.Name, r, targetCol);
                    return true;
                }
                continue;
            }
            if (isTotalRow) continue;

            for (int c = anchor.StartCol; c < colSectionStart; c++)
            {
                FormulaValue rv = ctx.EvaluateCell(ws.Name, r, c);
                if (rv.Kind != FormulaValueKind.Empty) carry[c] = rv;
            }

            bool allRowMatch = true;
            for (int f = 0; f < rowFilters.Count; f++)
            {
                FormulaValue rv = ctx.EvaluateCell(ws.Name, r, rowFilters[f].Col);
                if (rv.Kind == FormulaValueKind.Empty && carry.TryGetValue(rowFilters[f].Col, out FormulaValue carried))
                    rv = carried;
                if (!SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(rv, rowFilters[f].Item, allowWildcards: false))
                {
                    allRowMatch = false;
                    break;
                }
            }

            if (allRowMatch)
            {
                result = ctx.EvaluateCell(ws.Name, r, targetCol);
                return true;
            }
        }

        result = FormulaValue.FromError(FormulaValue.RefError);
        return true;
    }

    private static bool IsPivotTotalLabel(string text)
    {
        string trimmed = text.Trim();
        return StringComparer.OrdinalIgnoreCase.Equals(trimmed, "Total") ||
               StringComparer.OrdinalIgnoreCase.Equals(trimmed, "Grand Total");
    }

    private static FormulaValue AggregatePivotValues(List<double> nums, int nonEmptyCount, PivotAggKind kind)
    {
        if (kind == PivotAggKind.Count)
        {
            return nonEmptyCount > 0
                ? FormulaValue.FromNumber(nonEmptyCount)
                : FormulaValue.FromError(FormulaValue.RefError);
        }

        if (nums.Count == 0) return FormulaValue.FromError(FormulaValue.RefError);

        switch (kind)
        {
            case PivotAggKind.Average:
            {
                double sum = 0.0;
                for (int i = 0; i < nums.Count; i++) sum += nums[i];
                return FormulaValue.FromNumber(sum / nums.Count);
            }
            case PivotAggKind.Max:
            {
                double best = nums[0];
                for (int i = 1; i < nums.Count; i++) if (nums[i] > best) best = nums[i];
                return FormulaValue.FromNumber(best);
            }
            case PivotAggKind.Min:
            {
                double best = nums[0];
                for (int i = 1; i < nums.Count; i++) if (nums[i] < best) best = nums[i];
                return FormulaValue.FromNumber(best);
            }
            case PivotAggKind.Product:
            {
                double prod = 1.0;
                for (int i = 0; i < nums.Count; i++) prod *= nums[i];
                return FormulaValue.FromNumber(prod);
            }
            default:
            {
                double sum = 0.0;
                for (int i = 0; i < nums.Count; i++) sum += nums[i];
                return FormulaValue.FromNumber(sum);
            }
        }
    }
}
