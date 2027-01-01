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
        double idxT = Math.Truncate(idxD);
        int limit = vertical ? table!.GetLength(1) : table!.GetLength(0);
        if (idxT < 1.0) return FormulaValue.FromError(FormulaValue.ValueError);
        if (idxT > limit) return FormulaValue.FromError(FormulaValue.RefError);
        int idx = (int)idxT;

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
        bool lookupEmpty = lookup.Kind == FormulaValueKind.Empty;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            FormulaValue midVal = keys[mid];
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

    private static bool RegexMatchValue(FormulaValue candidate, FormulaValue patternVal)
    {
        if (candidate.IsError || patternVal.IsError) return false;
        try
        {
            return FormulaTextRegexAndFormatFunctions
                .GetOrCreateUserRegex(patternVal.AsString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                .IsMatch(candidate.AsString());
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
}
