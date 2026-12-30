using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements Excel 365 grouping and pivoting dynamic array functions (<c>GROUPBY</c>, <c>PIVOTBY</c>).
/// </summary>
internal static class FormulaDynamicArrayGroupingFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["GROUPBY"] = FnGroupBy;
        map["PIVOTBY"] = FnPivotBy;
    }

    private static FormulaValue FnGroupBy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 3 or > 7) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? rowFields, out FormulaValue? rfErr))
            return rfErr ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? values, out FormulaValue? vErr))
            return vErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = rowFields!.GetLength(0), rfCols = rowFields.GetLength(1), vCols = values!.GetLength(1);
        if (values.GetLength(0) != rows) return FormulaValue.FromError(FormulaValue.ValueError);

        if (!TryResolveAggregator(ctx, sheet, args[2], out Func<FormulaValue[,], FormulaValue[,], FormulaValue>? agg, out FormulaValue? aggErr))
            return aggErr!.Value;

        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 3, out int? headerModeOpt, out FormulaValue? hErr)) return hErr!.Value;
        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 4, out int? totalDepthOpt, out FormulaValue? tErr)) return tErr!.Value;
        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 5, out int? sortColOpt, out FormulaValue? sErr)) return sErr!.Value;

        if (headerModeOpt.HasValue && headerModeOpt.Value is < 0 or > 3)
            return FormulaValue.FromError(FormulaValue.ValueError);
        if (totalDepthOpt.HasValue && totalDepthOpt.Value is < -2 or > 2)
            return FormulaValue.FromError(FormulaValue.ValueError);

        bool hasHeader = DetermineHasHeader(headerModeOpt, values, rows);
        bool showHeader = headerModeOpt is 2 or 3 || (!headerModeOpt.HasValue && hasHeader);
        int totalDepth = totalDepthOpt ?? 1;

        FormulaValue[,]? filterMat = null;
        if (args.Count >= 7 && args[6] is not FormulaOmittedArgumentExpression)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[6], sheet, out filterMat, out FormulaValue? fErr))
                return fErr ?? FormulaValue.FromError(FormulaValue.ValueError);
            if (filterMat!.GetLength(0) != rows || filterMat.GetLength(1) != 1)
                return FormulaValue.FromError(FormulaValue.ValueError);
        }

        int dataStart = hasHeader ? 1 : 0;
        var groups = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, List<int>>();
        var groupKeys = new List<FormulaDynamicArrayFunctions.TupleKey>();
        var allIncludedRows = new List<int>();

        for (int r = dataStart; r < rows; r++)
        {
            if (filterMat is not null)
            {
                if (filterMat[r, 0].IsError) return filterMat[r, 0];
                if (!filterMat[r, 0].TryAsBoolean(out bool keep) || !keep) continue;
            }
            allIncludedRows.Add(r);
            var elems = new FormulaValue[rfCols];
            for (int c = 0; c < rfCols; c++) elems[c] = rowFields[r, c];
            var key = new FormulaDynamicArrayFunctions.TupleKey(elems);
            if (!groups.TryGetValue(key, out List<int>? list))
            {
                list = new List<int>();
                groups[key] = list;
                groupKeys.Add(key);
            }
            list.Add(r);
        }

        FormulaValue[][,] allMats = BuildColumnAllMatrices(values, allIncludedRows, vCols);

        var bodyRows = new List<(FormulaDynamicArrayFunctions.TupleKey Key, List<int> RawRows, FormulaValue[] RowOut)>(groupKeys.Count);
        for (int g = 0; g < groupKeys.Count; g++)
        {
            FormulaDynamicArrayFunctions.TupleKey key = groupKeys[g];
            List<int> idxs = groups[key];
            var rowOut = new FormulaValue[rfCols + vCols];
            for (int c = 0; c < rfCols; c++) rowOut[c] = key.Elements[c];
            for (int vc = 0; vc < vCols; vc++) rowOut[rfCols + vc] = EvaluateColumnBucket(values, idxs, vc, allMats[vc], agg!);
            bodyRows.Add((key, idxs, rowOut));
        }

        bool emitSubtotals = Math.Abs(totalDepth) >= 2 && rfCols >= 2;
        int sortCol = sortColOpt ?? 1;
        if (sortCol != 0)
        {
            long absSort = Math.Abs((long)sortCol);
            if (absSort > rfCols + vCols) return FormulaValue.FromError(FormulaValue.ValueError);
            int absCol = (int)absSort - 1;
            int dir = sortCol > 0 ? 1 : -1;
            if (emitSubtotals)
            {
                SortGroupByHierarchically(bodyRows, rfCols, absCol, dir, values, allMats, agg!);
            }
            else
            {
                bodyRows.Sort((a, b) => FormulaDynamicArrayFunctions.CompareForSort(a.RowOut[absCol], b.RowOut[absCol], dir));
            }
        }
        else if (emitSubtotals && bodyRows.Count > 1)
        {
            int[] order = ComputeStablePrefixOrder(bodyRows.Count, i => bodyRows[i].Key, rfCols);
            var reordered = new (FormulaDynamicArrayFunctions.TupleKey Key, List<int> RawRows, FormulaValue[] RowOut)[bodyRows.Count];
            for (int i = 0; i < order.Length; i++) reordered[i] = bodyRows[order[i]];
            bodyRows.Clear();
            bodyRows.AddRange(reordered);
        }

        var outRows = new List<FormulaValue[]>(bodyRows.Count + 4);

        if (showHeader)
        {
            var hdr = new FormulaValue[rfCols + vCols];
            for (int c = 0; c < rfCols; c++)
                hdr[c] = hasHeader ? rowFields[0, c] : FormulaValue.FromText(string.Create(CultureInfo.InvariantCulture, $"Row Field {c + 1}"));
            for (int vc = 0; vc < vCols; vc++)
                hdr[rfCols + vc] = hasHeader ? values[0, vc] : FormulaValue.FromText(string.Create(CultureInfo.InvariantCulture, $"Value {vc + 1}"));
            outRows.Add(hdr);
        }

        if (totalDepth < 0)
            outRows.Add(BuildGrandTotalRow(rfCols, vCols, values, allIncludedRows, allMats, agg!));

        if (!emitSubtotals)
        {
            for (int i = 0; i < bodyRows.Count; i++) outRows.Add(bodyRows[i].RowOut);
        }
        else if (totalDepth < 0)
        {
            for (int i = 0; i < bodyRows.Count; i++)
            {
                for (int lvl = 0; lvl < rfCols - 1; lvl++)
                {
                    if (i == 0 || !SamePrefix(bodyRows[i - 1].Key, bodyRows[i].Key, lvl + 1))
                    {
                        var subIndices = new List<int>();
                        for (int j = i; j < bodyRows.Count && SamePrefix(bodyRows[i].Key, bodyRows[j].Key, lvl + 1); j++)
                            subIndices.AddRange(bodyRows[j].RawRows);
                        outRows.Add(BuildSubtotalRow(bodyRows[i].Key, lvl + 1, rfCols, vCols, values, subIndices, allMats, agg!));
                    }
                }
                outRows.Add(bodyRows[i].RowOut);
            }
        }
        else
        {
            for (int i = 0; i < bodyRows.Count; i++)
            {
                outRows.Add(bodyRows[i].RowOut);
                for (int lvl = rfCols - 2; lvl >= 0; lvl--)
                {
                    if (i == bodyRows.Count - 1 || !SamePrefix(bodyRows[i].Key, bodyRows[i + 1].Key, lvl + 1))
                    {
                        var subIndices = new List<int>();
                        int start = i;
                        while (start > 0 && SamePrefix(bodyRows[start - 1].Key, bodyRows[i].Key, lvl + 1)) start--;
                        for (int j = start; j <= i; j++) subIndices.AddRange(bodyRows[j].RawRows);
                        outRows.Add(BuildSubtotalRow(bodyRows[i].Key, lvl + 1, rfCols, vCols, values, subIndices, allMats, agg!));
                    }
                }
            }
        }

        if (totalDepth > 0)
            outRows.Add(BuildGrandTotalRow(rfCols, vCols, values, allIncludedRows, allMats, agg!));

        if (outRows.Count == 0 || (long)outRows.Count * (rfCols + vCols) > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var result = new FormulaValue[outRows.Count, rfCols + vCols];
        for (int r = 0; r < outRows.Count; r++)
            for (int c = 0; c < rfCols + vCols; c++) result[r, c] = outRows[r][c];

        return FormulaDynamicArrayFunctions.UnwrapIfSingle(result);
    }

    private static FormulaValue[] BuildGrandTotalRow(
        int rfCols,
        int vCols,
        FormulaValue[,] values,
        List<int> allRows,
        FormulaValue[][,] allMats,
        Func<FormulaValue[,], FormulaValue[,], FormulaValue> agg)
    {
        var row = new FormulaValue[rfCols + vCols];
        row[0] = FormulaValue.FromText("Total");
        for (int c = 1; c < rfCols; c++) row[c] = FormulaValue.Empty;
        for (int vc = 0; vc < vCols; vc++) row[rfCols + vc] = EvaluateColumnBucket(values, allRows, vc, allMats[vc], agg);
        return row;
    }

    private static FormulaValue[] BuildSubtotalRow(
        FormulaDynamicArrayFunctions.TupleKey key,
        int prefixLen,
        int rfCols,
        int vCols,
        FormulaValue[,] values,
        List<int> subRows,
        FormulaValue[][,] allMats,
        Func<FormulaValue[,], FormulaValue[,], FormulaValue> agg)
    {
        var row = new FormulaValue[rfCols + vCols];
        for (int c = 0; c < rfCols; c++)
            row[c] = c < prefixLen ? key.Elements[c] : FormulaValue.Empty;
        for (int vc = 0; vc < vCols; vc++)
            row[rfCols + vc] = EvaluateColumnBucket(values, subRows, vc, allMats[vc], agg);
        return row;
    }

    private static bool SamePrefix(FormulaDynamicArrayFunctions.TupleKey a, FormulaDynamicArrayFunctions.TupleKey b, int len)
    {
        for (int i = 0; i < len; i++)
        {
            if (FormulaDynamicArrayFunctions.CompareForSort(a.Elements[i], b.Elements[i], 1) != 0)
                return false;
        }
        return true;
    }

    private static FormulaDynamicArrayFunctions.TupleKey SlicePrefix(FormulaDynamicArrayFunctions.TupleKey key, int len)
    {
        var elems = new FormulaValue[len];
        Array.Copy(key.Elements, elems, len);
        return new FormulaDynamicArrayFunctions.TupleKey(elems);
    }

    private static void SortGroupByHierarchically(
        List<(FormulaDynamicArrayFunctions.TupleKey Key, List<int> RawRows, FormulaValue[] RowOut)> bodyRows,
        int rfCols,
        int absCol,
        int dir,
        FormulaValue[,] values,
        FormulaValue[][,] allMats,
        Func<FormulaValue[,], FormulaValue[,], FormulaValue> agg)
    {
        if (bodyRows.Count <= 1) return;

        if (absCol < rfCols)
        {
            bodyRows.Sort((a, b) =>
            {
                for (int lvl = 0; lvl < rfCols; lvl++)
                {
                    int lvlDir = lvl == absCol ? dir : 1;
                    int cmp = FormulaDynamicArrayFunctions.CompareForSort(a.Key.Elements[lvl], b.Key.Elements[lvl], lvlDir);
                    if (cmp != 0) return cmp;
                }
                return 0;
            });
            return;
        }

        int vc = absCol - rfCols;
        int prefixLevels = rfCols - 1;
        var prefixTotals = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, FormulaValue>[prefixLevels];
        for (int lvl = 0; lvl < prefixLevels; lvl++)
        {
            var buckets = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, List<int>>();
            for (int i = 0; i < bodyRows.Count; i++)
            {
                FormulaDynamicArrayFunctions.TupleKey pKey = SlicePrefix(bodyRows[i].Key, lvl + 1);
                if (!buckets.TryGetValue(pKey, out List<int>? list))
                {
                    list = new List<int>();
                    buckets[pKey] = list;
                }
                list.AddRange(bodyRows[i].RawRows);
            }

            var lvlMap = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, FormulaValue>(buckets.Count);
            foreach (KeyValuePair<FormulaDynamicArrayFunctions.TupleKey, List<int>> kvp in buckets)
                lvlMap[kvp.Key] = EvaluateColumnBucket(values, kvp.Value, vc, allMats[vc], agg);
            prefixTotals[lvl] = lvlMap;
        }

        var sortable = new (int Index, FormulaDynamicArrayFunctions.TupleKey Key, FormulaValue DetailVal, FormulaValue[] PrefixVals)[bodyRows.Count];
        for (int i = 0; i < bodyRows.Count; i++)
        {
            var pVals = new FormulaValue[prefixLevels];
            for (int lvl = 0; lvl < prefixLevels; lvl++)
                pVals[lvl] = prefixTotals[lvl][SlicePrefix(bodyRows[i].Key, lvl + 1)];
            sortable[i] = (i, bodyRows[i].Key, bodyRows[i].RowOut[absCol], pVals);
        }

        Array.Sort(sortable, (a, b) => CompareHierarchicalValueItems(a.Key, a.DetailVal, a.PrefixVals, b.Key, b.DetailVal, b.PrefixVals, rfCols, dir));

        var reordered = new (FormulaDynamicArrayFunctions.TupleKey Key, List<int> RawRows, FormulaValue[] RowOut)[bodyRows.Count];
        for (int i = 0; i < sortable.Length; i++) reordered[i] = bodyRows[sortable[i].Index];
        bodyRows.Clear();
        bodyRows.AddRange(reordered);
    }

    private static int[] ComputeStablePrefixOrder(
        int count,
        Func<int, FormulaDynamicArrayFunctions.TupleKey> getKey,
        int dimCols)
    {
        int prefixLevels = dimCols - 1;
        var ranks = new int[count][];
        var seen = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, int>[prefixLevels];
        for (int lvl = 0; lvl < prefixLevels; lvl++)
        {
            seen[lvl] = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, int>();
        }

        var order = new int[count];
        for (int i = 0; i < count; i++)
        {
            order[i] = i;
            FormulaDynamicArrayFunctions.TupleKey key = getKey(i);
            var rowRanks = new int[prefixLevels];
            for (int lvl = 0; lvl < prefixLevels; lvl++)
            {
                FormulaDynamicArrayFunctions.TupleKey pKey = SlicePrefix(key, lvl + 1);
                if (!seen[lvl].TryGetValue(pKey, out int firstIdx))
                {
                    firstIdx = i;
                    seen[lvl][pKey] = firstIdx;
                }
                rowRanks[lvl] = firstIdx;
            }
            ranks[i] = rowRanks;
        }

        Array.Sort(order, (a, b) =>
        {
            int[] ra = ranks[a];
            int[] rb = ranks[b];
            for (int lvl = 0; lvl < prefixLevels; lvl++)
            {
                int cmp = ra[lvl].CompareTo(rb[lvl]);
                if (cmp != 0) return cmp;
            }
            return a.CompareTo(b);
        });

        return order;
    }

    private static bool SortPivotAxisKeys(
        List<FormulaDynamicArrayFunctions.TupleKey> keys,
        Dictionary<FormulaDynamicArrayFunctions.TupleKey, List<int>> keyAll,
        int dimCols,
        int totalDepth,
        int sortOrder,
        int vCols,
        FormulaValue[,] values,
        FormulaValue[][,] grandAllMats,
        Func<FormulaValue[,], FormulaValue[,], FormulaValue> agg)
    {
        bool emitSubtotals = Math.Abs(totalDepth) >= 2 && dimCols >= 2;
        if (sortOrder == 0)
        {
            if (emitSubtotals && keys.Count > 1)
            {
                int[] order = ComputeStablePrefixOrder(keys.Count, i => keys[i], dimCols);
                var reordered = new FormulaDynamicArrayFunctions.TupleKey[keys.Count];
                for (int i = 0; i < order.Length; i++) reordered[i] = keys[order[i]];
                keys.Clear();
                keys.AddRange(reordered);
            }
            return true;
        }

        long absSort = Math.Abs((long)sortOrder);
        if (absSort > dimCols + vCols) return false;
        if (keys.Count <= 1) return true;

        int dir = sortOrder > 0 ? 1 : -1;

        if (absSort <= dimCols)
        {
            int colIdx = (int)absSort - 1;
            if (emitSubtotals)
            {
                keys.Sort((a, b) =>
                {
                    for (int lvl = 0; lvl < dimCols; lvl++)
                    {
                        int lvlDir = lvl == colIdx ? dir : 1;
                        int cmp = FormulaDynamicArrayFunctions.CompareForSort(a.Elements[lvl], b.Elements[lvl], lvlDir);
                        if (cmp != 0) return cmp;
                    }
                    return 0;
                });
            }
            else
            {
                keys.Sort((a, b) => FormulaDynamicArrayFunctions.CompareForSort(a.Elements[colIdx], b.Elements[colIdx], dir));
            }
            return true;
        }

        int vc = (int)absSort - dimCols - 1;
        if (!emitSubtotals)
        {
            var totalsCache = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, FormulaValue>(keys.Count);
            foreach (FormulaDynamicArrayFunctions.TupleKey key in keys)
                totalsCache[key] = EvaluateColumnBucket(values, keyAll[key], vc, grandAllMats[vc], agg);
            keys.Sort((a, b) => FormulaDynamicArrayFunctions.CompareForSort(totalsCache[a], totalsCache[b], dir));
            return true;
        }

        int prefixLevels = dimCols - 1;
        var prefixTotals = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, FormulaValue>[prefixLevels];
        for (int lvl = 0; lvl < prefixLevels; lvl++)
        {
            var buckets = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, List<int>>();
            for (int i = 0; i < keys.Count; i++)
            {
                FormulaDynamicArrayFunctions.TupleKey pKey = SlicePrefix(keys[i], lvl + 1);
                if (!buckets.TryGetValue(pKey, out List<int>? list))
                {
                    list = new List<int>();
                    buckets[pKey] = list;
                }
                list.AddRange(keyAll[keys[i]]);
            }

            var lvlMap = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, FormulaValue>(buckets.Count);
            foreach (KeyValuePair<FormulaDynamicArrayFunctions.TupleKey, List<int>> kvp in buckets)
                lvlMap[kvp.Key] = EvaluateColumnBucket(values, kvp.Value, vc, grandAllMats[vc], agg);
            prefixTotals[lvl] = lvlMap;
        }

        var sortable = new (FormulaDynamicArrayFunctions.TupleKey Key, FormulaValue DetailVal, FormulaValue[] PrefixVals)[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            FormulaDynamicArrayFunctions.TupleKey key = keys[i];
            var pVals = new FormulaValue[prefixLevels];
            for (int lvl = 0; lvl < prefixLevels; lvl++)
                pVals[lvl] = prefixTotals[lvl][SlicePrefix(key, lvl + 1)];
            FormulaValue detailVal = EvaluateColumnBucket(values, keyAll[key], vc, grandAllMats[vc], agg);
            sortable[i] = (key, detailVal, pVals);
        }

        Array.Sort(sortable, (a, b) => CompareHierarchicalValueItems(a.Key, a.DetailVal, a.PrefixVals, b.Key, b.DetailVal, b.PrefixVals, dimCols, dir));
        for (int i = 0; i < sortable.Length; i++) keys[i] = sortable[i].Key;
        return true;
    }

    private static int CompareHierarchicalValueItems(
        FormulaDynamicArrayFunctions.TupleKey aKey,
        FormulaValue aDetail,
        FormulaValue[] aPrefixVals,
        FormulaDynamicArrayFunctions.TupleKey bKey,
        FormulaValue bDetail,
        FormulaValue[] bPrefixVals,
        int dimCols,
        int dir)
    {
        for (int lvl = 0; lvl < dimCols - 1; lvl++)
        {
            int keyCmp = FormulaDynamicArrayFunctions.CompareForSort(aKey.Elements[lvl], bKey.Elements[lvl], 1);
            if (keyCmp != 0)
            {
                int valCmp = FormulaDynamicArrayFunctions.CompareForSort(aPrefixVals[lvl], bPrefixVals[lvl], dir);
                return valCmp != 0 ? valCmp : keyCmp;
            }
        }

        int detailCmp = FormulaDynamicArrayFunctions.CompareForSort(aDetail, bDetail, dir);
        if (detailCmp != 0) return detailCmp;
        return FormulaDynamicArrayFunctions.CompareForSort(aKey.Elements[dimCols - 1], bKey.Elements[dimCols - 1], 1);
    }

    private readonly record struct PivotAxisSlot(
        FormulaValue[] Labels,
        List<int> RawRows,
        FormulaDynamicArrayFunctions.TupleKey? DetailKey,
        bool IsGrandTotal);

    private static FormulaValue FnPivotBy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 4 or > 10) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? rowFields, out FormulaValue? rfErr))
            return rfErr ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? colFields, out FormulaValue? cfErr))
            return cfErr ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[2], sheet, out FormulaValue[,]? values, out FormulaValue? vErr))
            return vErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = rowFields!.GetLength(0), rfCols = rowFields.GetLength(1), cfCols = colFields!.GetLength(1), vCols = values!.GetLength(1);
        if (colFields.GetLength(0) != rows || values.GetLength(0) != rows || vCols < 1)
            return FormulaValue.FromError(FormulaValue.ValueError);

        if (!TryResolveAggregator(ctx, sheet, args[3], out Func<FormulaValue[,], FormulaValue[,], FormulaValue>? agg, out FormulaValue? aggErr))
            return aggErr!.Value;

        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 4, out int? headerModeOpt, out FormulaValue? hErr)) return hErr!.Value;
        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 5, out int? rowTotalOpt, out FormulaValue? rtErr)) return rtErr!.Value;
        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 6, out int? rowSortOpt, out FormulaValue? rsErr)) return rsErr!.Value;
        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 7, out int? colTotalOpt, out FormulaValue? ctErr)) return ctErr!.Value;
        if (!FormulaDynamicArrayFunctions.TryOptionalInt(ctx, sheet, args, 8, out int? colSortOpt, out FormulaValue? csErr)) return csErr!.Value;

        if (headerModeOpt.HasValue && headerModeOpt.Value is < 0 or > 3)
            return FormulaValue.FromError(FormulaValue.ValueError);
        if (rowTotalOpt.HasValue && rowTotalOpt.Value is < -2 or > 2)
            return FormulaValue.FromError(FormulaValue.ValueError);
        if (colTotalOpt.HasValue && colTotalOpt.Value is < -2 or > 2)
            return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue[,]? filterMat = null;
        if (args.Count >= 10 && args[9] is not FormulaOmittedArgumentExpression)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[9], sheet, out filterMat, out FormulaValue? fErr))
                return fErr ?? FormulaValue.FromError(FormulaValue.ValueError);
            if (filterMat!.GetLength(0) != rows || filterMat.GetLength(1) != 1)
                return FormulaValue.FromError(FormulaValue.ValueError);
        }

        bool hasHeader = DetermineHasHeader(headerModeOpt, values, rows);
        bool showHeader = headerModeOpt is 2 or 3;
        int rowTotalDepth = rowTotalOpt ?? 1;
        int colTotalDepth = colTotalOpt ?? 1;
        int rowSortOrder = rowSortOpt ?? 1;
        int colSortOrder = colSortOpt ?? 1;
        int dataStart = hasHeader ? 1 : 0;

        var rowKeys = new List<FormulaDynamicArrayFunctions.TupleKey>();
        var colKeys = new List<FormulaDynamicArrayFunctions.TupleKey>();
        var rowKeySet = new HashSet<FormulaDynamicArrayFunctions.TupleKey>();
        var colKeySet = new HashSet<FormulaDynamicArrayFunctions.TupleKey>();
        var buckets = new Dictionary<(FormulaDynamicArrayFunctions.TupleKey R, FormulaDynamicArrayFunctions.TupleKey C), List<int>>();
        var rowAll = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, List<int>>();
        var colAll = new Dictionary<FormulaDynamicArrayFunctions.TupleKey, List<int>>();
        var grandAll = new List<int>();

        for (int r = dataStart; r < rows; r++)
        {
            if (filterMat is not null)
            {
                if (filterMat[r, 0].IsError) return filterMat[r, 0];
                if (!filterMat[r, 0].TryAsBoolean(out bool keep) || !keep) continue;
            }

            var rElems = new FormulaValue[rfCols];
            for (int c = 0; c < rfCols; c++) rElems[c] = rowFields[r, c];
            var rk = new FormulaDynamicArrayFunctions.TupleKey(rElems);
            if (rowKeySet.Add(rk)) rowKeys.Add(rk);

            var cElems = new FormulaValue[cfCols];
            for (int c = 0; c < cfCols; c++) cElems[c] = colFields[r, c];
            var ck = new FormulaDynamicArrayFunctions.TupleKey(cElems);
            if (colKeySet.Add(ck)) colKeys.Add(ck);

            if (!buckets.TryGetValue((rk, ck), out List<int>? b)) { b = new List<int>(); buckets[(rk, ck)] = b; }
            b.Add(r);
            if (!rowAll.TryGetValue(rk, out List<int>? ra)) { ra = new List<int>(); rowAll[rk] = ra; }
            ra.Add(r);
            if (!colAll.TryGetValue(ck, out List<int>? ca)) { ca = new List<int>(); colAll[ck] = ca; }
            ca.Add(r);
            grandAll.Add(r);
        }

        if (grandAll.Count == 0)
            return FormulaValue.FromError(FormulaValue.CalcError);

        FormulaValue[][,] grandAllMats = BuildColumnAllMatrices(values, grandAll, vCols);

        if (!SortPivotAxisKeys(rowKeys, rowAll, rfCols, rowTotalDepth, rowSortOrder, vCols, values, grandAllMats, agg!))
            return FormulaValue.FromError(FormulaValue.ValueError);

        if (!SortPivotAxisKeys(colKeys, colAll, cfCols, colTotalDepth, colSortOrder, vCols, values, grandAllMats, agg!))
            return FormulaValue.FromError(FormulaValue.ValueError);

        List<PivotAxisSlot> rowSlots = BuildPivotAxisSlots(rowKeys, rowAll, grandAll, rfCols, rowTotalDepth, labelAtLastRow: false);
        List<PivotAxisSlot> colSlots = BuildPivotAxisSlots(colKeys, colAll, grandAll, cfCols, colTotalDepth, labelAtLastRow: true);

        int headerOffset = showHeader ? 1 : 0;
        int valHeaderRows = vCols > 1 ? 1 : 0;
        int outRows = headerOffset + cfCols + valHeaderRows + rowSlots.Count;
        int outCols = rfCols + (colSlots.Count * vCols);
        if (outRows == 0 || outCols == 0 || (long)outRows * outCols > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var result = new FormulaValue[outRows, outCols];
        for (int r = 0; r < outRows; r++)
            for (int c = 0; c < outCols; c++) result[r, c] = FormulaValue.Empty;

        if (showHeader)
        {
            int firstDataCol = rfCols;
            for (int ci = 0; ci < colSlots.Count; ci++)
            {
                if (!colSlots[ci].IsGrandTotal) { firstDataCol = rfCols + (ci * vCols); break; }
            }
            if (firstDataCol < outCols)
            {
                result[0, firstDataCol] = hasHeader ? colFields[0, 0] : FormulaValue.FromText("Column Field 1");
            }
            int rowHeaderRow = headerOffset + cfCols + valHeaderRows - 1;
            for (int rc = 0; rc < rfCols; rc++)
            {
                result[rowHeaderRow, rc] = hasHeader
                    ? rowFields[0, rc]
                    : FormulaValue.FromText(string.Create(CultureInfo.InvariantCulture, $"Row Field {rc + 1}"));
            }
        }

        for (int ci = 0; ci < colSlots.Count; ci++)
        {
            int baseCol = rfCols + (ci * vCols);
            for (int cr = 0; cr < cfCols; cr++)
                result[headerOffset + cr, baseCol] = colSlots[ci].Labels[cr];

            if (valHeaderRows == 1)
            {
                for (int vc = 0; vc < vCols; vc++)
                {
                    result[headerOffset + cfCols, baseCol + vc] = hasHeader
                        ? values[0, vc]
                        : FormulaValue.FromText(string.Create(CultureInfo.InvariantCulture, $"Value {vc + 1}"));
                }
            }
        }

        int rowStart = headerOffset + cfCols + valHeaderRows;
        for (int ri = 0; ri < rowSlots.Count; ri++)
        {
            PivotAxisSlot rSlot = rowSlots[ri];
            int dstR = rowStart + ri;
            for (int rc = 0; rc < rfCols; rc++) result[dstR, rc] = rSlot.Labels[rc];

            for (int ci = 0; ci < colSlots.Count; ci++)
            {
                PivotAxisSlot cSlot = colSlots[ci];
                List<int>? cellIndices;
                if (rSlot.DetailKey is { } rk && cSlot.DetailKey is { } ck)
                {
                    buckets.TryGetValue((rk, ck), out cellIndices);
                }
                else if (rSlot.IsGrandTotal)
                {
                    cellIndices = cSlot.RawRows;
                }
                else if (cSlot.IsGrandTotal)
                {
                    cellIndices = rSlot.RawRows;
                }
                else
                {
                    cellIndices = IntersectSortedIndices(rSlot.RawRows, cSlot.RawRows);
                }

                if (cellIndices is not null && cellIndices.Count > 0)
                {
                    int baseCol = rfCols + (ci * vCols);
                    for (int vc = 0; vc < vCols; vc++)
                    {
                        result[dstR, baseCol + vc] = EvaluateColumnBucket(values, cellIndices, vc, grandAllMats[vc], agg!);
                    }
                }
            }
        }

        return FormulaDynamicArrayFunctions.UnwrapIfSingle(result);
    }

    private static List<PivotAxisSlot> BuildPivotAxisSlots(
        List<FormulaDynamicArrayFunctions.TupleKey> keys,
        Dictionary<FormulaDynamicArrayFunctions.TupleKey, List<int>> keyAll,
        List<int> grandAll,
        int dimCols,
        int totalDepth,
        bool labelAtLastRow)
    {
        var slots = new List<PivotAxisSlot>(keys.Count + 4);
        bool emitTotal = totalDepth != 0;
        bool totalFirst = totalDepth < 0;
        bool emitSubtotals = Math.Abs(totalDepth) >= 2 && dimCols >= 2;

        PivotAxisSlot CreateGrandTotalSlot()
        {
            var labels = new FormulaValue[dimCols];
            for (int i = 0; i < dimCols; i++) labels[i] = FormulaValue.Empty;
            labels[labelAtLastRow ? dimCols - 1 : 0] = FormulaValue.FromText("Total");
            return new PivotAxisSlot(labels, grandAll, null, IsGrandTotal: true);
        }

        PivotAxisSlot CreateSubtotalSlot(FormulaDynamicArrayFunctions.TupleKey key, int prefixLen, List<int> mergedRows)
        {
            mergedRows.Sort();
            var labels = new FormulaValue[dimCols];
            for (int i = 0; i < dimCols; i++) labels[i] = i < prefixLen ? key.Elements[i] : FormulaValue.Empty;
            return new PivotAxisSlot(labels, mergedRows, null, IsGrandTotal: false);
        }

        if (emitTotal && totalFirst) slots.Add(CreateGrandTotalSlot());

        if (!emitSubtotals)
        {
            for (int i = 0; i < keys.Count; i++)
                slots.Add(new PivotAxisSlot(keys[i].Elements, keyAll[keys[i]], keys[i], IsGrandTotal: false));
        }
        else if (totalFirst)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                for (int lvl = 0; lvl < dimCols - 1; lvl++)
                {
                    if (i == 0 || !SamePrefix(keys[i - 1], keys[i], lvl + 1))
                    {
                        var subRows = new List<int>();
                        for (int j = i; j < keys.Count && SamePrefix(keys[i], keys[j], lvl + 1); j++)
                            subRows.AddRange(keyAll[keys[j]]);
                        slots.Add(CreateSubtotalSlot(keys[i], lvl + 1, subRows));
                    }
                }
                slots.Add(new PivotAxisSlot(keys[i].Elements, keyAll[keys[i]], keys[i], IsGrandTotal: false));
            }
        }
        else
        {
            for (int i = 0; i < keys.Count; i++)
            {
                slots.Add(new PivotAxisSlot(keys[i].Elements, keyAll[keys[i]], keys[i], IsGrandTotal: false));
                for (int lvl = dimCols - 2; lvl >= 0; lvl--)
                {
                    if (i == keys.Count - 1 || !SamePrefix(keys[i], keys[i + 1], lvl + 1))
                    {
                        var subRows = new List<int>();
                        int start = i;
                        while (start > 0 && SamePrefix(keys[start - 1], keys[i], lvl + 1)) start--;
                        for (int j = start; j <= i; j++) subRows.AddRange(keyAll[keys[j]]);
                        slots.Add(CreateSubtotalSlot(keys[i], lvl + 1, subRows));
                    }
                }
            }
        }

        if (emitTotal && !totalFirst) slots.Add(CreateGrandTotalSlot());
        return slots;
    }

    private static List<int> IntersectSortedIndices(List<int> a, List<int> b)
    {
        var result = new List<int>();
        int i = 0, j = 0;
        while (i < a.Count && j < b.Count)
        {
            int va = a[i], vb = b[j];
            if (va == vb) { result.Add(va); i++; j++; }
            else if (va < vb) i++;
            else j++;
        }
        return result;
    }

    private static bool DetermineHasHeader(int? headerModeOpt, FormulaValue[,] values, int rows)
    {
        if (headerModeOpt.HasValue) return headerModeOpt.Value is 1 or 3;
        return rows >= 2 && values[0, 0].Kind == FormulaValueKind.Text && values[1, 0].Kind == FormulaValueKind.Number;
    }

    private static FormulaValue[][,] BuildColumnAllMatrices(FormulaValue[,] values, List<int> allRows, int vCols)
    {
        var mats = new FormulaValue[vCols][,];
        for (int vc = 0; vc < vCols; vc++) mats[vc] = BuildSingleColumnMatrix(values, allRows, vc);
        return mats;
    }

    private static FormulaValue[,] BuildSingleColumnMatrix(FormulaValue[,] values, List<int> rowIndices, int colIdx)
    {
        if (rowIndices.Count == 0) return new FormulaValue[0, 1];
        var vec = new FormulaValue[rowIndices.Count, 1];
        for (int i = 0; i < rowIndices.Count; i++) vec[i, 0] = values[rowIndices[i], colIdx];
        return vec;
    }

    private static FormulaValue EvaluateColumnBucket(
        FormulaValue[,] values,
        List<int> rowIndices,
        int colIdx,
        FormulaValue[,] allMat,
        Func<FormulaValue[,], FormulaValue[,], FormulaValue> agg)
    {
        if (rowIndices.Count == 0) return FormulaValue.Empty;
        var vec = new FormulaValue[rowIndices.Count, 1];
        for (int i = 0; i < rowIndices.Count; i++) vec[i, 0] = values[rowIndices[i], colIdx];
        return agg(vec, allMat).AsScalar();
    }

    private static bool TryResolveAggregator(
        EvalContext ctx,
        string sheet,
        FormulaExpression expr,
        out Func<FormulaValue[,], FormulaValue[,], FormulaValue>? agg,
        out FormulaValue? error)
    {
        agg = null;
        error = null;

        if (expr is FormulaNameExpression nameExpr && nameExpr.SheetName is null)
        {
            string canonical = SpreadsheetFormulaParser.NormalizeFunctionName(nameExpr.Name);
            if (SpreadsheetFormulaEvaluator.TryGetFunction(canonical, out SpreadsheetFormulaEvaluator.FormulaFunction? fn) && fn is not null)
            {
                if (string.Equals(canonical, "PERCENTOF", StringComparison.OrdinalIgnoreCase))
                {
                    agg = (mat, allMat) => fn(ctx, sheet, [
                        new FormulaLiteralExpression(FormulaValue.WrapArray(mat)),
                        new FormulaLiteralExpression(FormulaValue.WrapArray(allMat))
                    ]);
                }
                else
                {
                    agg = (mat, _) => fn(ctx, sheet, [new FormulaLiteralExpression(FormulaValue.WrapArray(mat))]);
                }
                return true;
            }
        }

        FormulaValue val = ctx.Eval(expr, sheet);
        if (val.IsError) { error = val; return false; }
        if (val.IsLambda)
        {
            bool wantsTwoArgs = val.RawLambda is { } lam && lam.ParameterNames.Count == 2;
            agg = wantsTwoArgs
                ? (mat, allMat) => SpreadsheetFormulaEvaluator.InvokeLambda(ctx, val, [FormulaValue.WrapArray(mat), FormulaValue.WrapArray(allMat)], sheet)
                : (mat, _) => SpreadsheetFormulaEvaluator.InvokeLambda(ctx, val, [FormulaValue.WrapArray(mat)], sheet);
            return true;
        }

        error = FormulaValue.FromError(FormulaValue.ValueError);
        return false;
    }
}
