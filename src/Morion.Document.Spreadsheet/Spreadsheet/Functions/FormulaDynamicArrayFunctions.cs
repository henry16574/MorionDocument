using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements Excel 365 dynamic array reshaping and filtering functions (<c>FILTER</c>, <c>SORT</c>, <c>SORTBY</c>,
/// <c>UNIQUE</c>, <c>VSTACK</c>, <c>HSTACK</c>, <c>TOROW</c>, <c>TOCOL</c>, <c>WRAPROWS</c>, <c>WRAPCOLS</c>,
/// <c>TAKE</c>, <c>DROP</c>, <c>EXPAND</c>, <c>CHOOSECOLS</c>, <c>CHOOSEROWS</c>, <c>TRIMRANGE</c>)
/// and registers grouping functions from <see cref="FormulaDynamicArrayGroupingFunctions"/>.
/// </summary>
internal static class FormulaDynamicArrayFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["FILTER"] = FnFilter;
        map["SORT"] = FnSort;
        map["SORTBY"] = FnSortBy;
        map["UNIQUE"] = FnUnique;
        map["VSTACK"] = FnVStack;
        map["HSTACK"] = FnHStack;
        map["TOROW"] = static (c, s, a) => FnToVector(c, s, a, asRow: true);
        map["TOCOL"] = static (c, s, a) => FnToVector(c, s, a, asRow: false);
        map["WRAPROWS"] = static (c, s, a) => FnWrap(c, s, a, byRows: true);
        map["WRAPCOLS"] = static (c, s, a) => FnWrap(c, s, a, byRows: false);
        map["TAKE"] = FnTake;
        map["DROP"] = FnDrop;
        map["EXPAND"] = FnExpand;
        map["CHOOSECOLS"] = static (c, s, a) => FnChooseAxis(c, s, a, chooseCols: true);
        map["CHOOSEROWS"] = static (c, s, a) => FnChooseAxis(c, s, a, chooseCols: false);
        map["TRIMRANGE"] = FnTrimRange;
        FormulaDynamicArrayGroupingFunctions.Register(map);
    }

    private static FormulaValue FnFilter(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? data, out FormulaValue? dErr))
            return dErr ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? inc, out FormulaValue? iErr))
            return iErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = data!.GetLength(0), cols = data.GetLength(1);
        int iRows = inc!.GetLength(0), iCols = inc.GetLength(1);

        bool filterRows;
        if (iCols == 1 && iRows == rows) filterRows = true;
        else if (iRows == 1 && iCols == cols) filterRows = false;
        else return FormulaValue.FromError(FormulaValue.ValueError);

        var kept = new List<int>();
        int len = filterRows ? rows : cols;
        for (int i = 0; i < len; i++)
        {
            FormulaValue flag = filterRows ? inc[i, 0] : inc[0, i];
            if (flag.IsError) return flag;
            if (!flag.TryAsBoolean(out bool keep)) return FormulaValue.FromError(FormulaValue.ValueError);
            if (keep) kept.Add(i);
        }

        if (kept.Count == 0)
        {
            return args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression
                ? ctx.Eval(args[2], sheet)
                : FormulaValue.FromError(FormulaValue.CalcError);
        }

        if (filterRows)
        {
            var res = new FormulaValue[kept.Count, cols];
            for (int r = 0; r < kept.Count; r++)
                for (int c = 0; c < cols; c++) res[r, c] = data[kept[r], c];
            return UnwrapIfSingle(res);
        }

        var colRes = new FormulaValue[rows, kept.Count];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < kept.Count; c++) colRes[r, c] = data[r, kept[c]];
        return UnwrapIfSingle(colRes);
    }

    private static FormulaValue FnSort(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? data, out FormulaValue? dErr))
            return dErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        bool byCol = false;
        if (args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue bv = ctx.Eval(args[3], sheet);
            if (bv.IsError) return bv;
            if (!bv.TryAsBoolean(out byCol)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        int rows = data!.GetLength(0), cols = data.GetLength(1);
        int keyLimit = byCol ? rows : cols;

        if (!TryReadIntList(ctx, sheet, args, 1, defaultValue: 1, out List<int>? sortIndices, out FormulaValue? idxErr))
            return idxErr!.Value;
        if (!TryReadIntList(ctx, sheet, args, 2, defaultValue: 1, out List<int>? sortOrders, out FormulaValue? ordErr))
            return ordErr!.Value;

        for (int k = 0; k < sortIndices!.Count; k++)
            if (sortIndices[k] < 1 || sortIndices[k] > keyLimit) return FormulaValue.FromError(FormulaValue.ValueError);
        for (int k = 0; k < sortOrders!.Count; k++)
            if (sortOrders[k] is not (1 or -1)) return FormulaValue.FromError(FormulaValue.ValueError);

        int count = byCol ? cols : rows;
        var order = new int[count];
        for (int i = 0; i < count; i++) order[i] = i;

        Array.Sort(order, (a, b) =>
        {
            for (int k = 0; k < sortIndices.Count; k++)
            {
                int keyIdx = sortIndices[k] - 1;
                int dir = k < sortOrders.Count ? sortOrders[k] : sortOrders[^1];
                FormulaValue va = byCol ? data[keyIdx, a] : data[a, keyIdx];
                FormulaValue vb = byCol ? data[keyIdx, b] : data[b, keyIdx];
                int cmp = CompareForSort(va, vb, dir);
                if (cmp != 0) return cmp;
            }
            return a.CompareTo(b);
        });

        return ReorderMatrix(data, order, byCol);
    }

    private static FormulaValue FnSortBy(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? data, out FormulaValue? dErr))
            return dErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = data!.GetLength(0), cols = data.GetLength(1);
        var keys = new List<(FormulaValue[] Values, int Order)>();
        bool? byCol = null;

        for (int i = 1; i < args.Count; i += 2)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[i], sheet, out FormulaValue[,]? keyMat, out FormulaValue? kErr))
                return kErr ?? FormulaValue.FromError(FormulaValue.ValueError);

            int kr = keyMat!.GetLength(0), kc = keyMat.GetLength(1);
            bool keyIsCol;
            if (kc == 1 && kr == rows) keyIsCol = false;
            else if (kr == 1 && kc == cols) keyIsCol = true;
            else return FormulaValue.FromError(FormulaValue.ValueError);

            if (byCol.HasValue && byCol.Value != keyIsCol) return FormulaValue.FromError(FormulaValue.ValueError);
            byCol = keyIsCol;

            int len = keyIsCol ? cols : rows;
            var vec = new FormulaValue[len];
            for (int j = 0; j < len; j++) vec[j] = keyIsCol ? keyMat[0, j] : keyMat[j, 0];

            int dir = 1;
            if (i + 1 < args.Count && args[i + 1] is not FormulaOmittedArgumentExpression)
            {
                FormulaValue ov = ctx.Eval(args[i + 1], sheet);
                if (ov.IsError) return ov;
                if (!ov.TryAsNumber(out double od)) return FormulaValue.FromError(FormulaValue.ValueError);
                double odT = Math.Truncate(od);
                if (odT is not (1.0 or -1.0)) return FormulaValue.FromError(FormulaValue.ValueError);
                dir = (int)odT;
            }

            keys.Add((vec, dir));
        }

        bool sortCols = byCol ?? false;
        int count = sortCols ? cols : rows;
        var order = new int[count];
        for (int i = 0; i < count; i++) order[i] = i;

        Array.Sort(order, (a, b) =>
        {
            for (int k = 0; k < keys.Count; k++)
            {
                int cmp = CompareForSort(keys[k].Values[a], keys[k].Values[b], keys[k].Order);
                if (cmp != 0) return cmp;
            }
            return a.CompareTo(b);
        });

        return ReorderMatrix(data, order, sortCols);
    }

    private static FormulaValue FnUnique(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? data, out FormulaValue? dErr))
            return dErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        bool byCol = false;
        if (args.Count >= 2 && args[1] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue bv = ctx.Eval(args[1], sheet);
            if (bv.IsError) return bv;
            if (!bv.TryAsBoolean(out byCol)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        bool exactlyOnce = false;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue ev = ctx.Eval(args[2], sheet);
            if (ev.IsError) return ev;
            if (!ev.TryAsBoolean(out exactlyOnce)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        int rows = data!.GetLength(0), cols = data.GetLength(1);
        int count = byCol ? cols : rows;
        int tupleLen = byCol ? rows : cols;

        var seen = new Dictionary<TupleKey, (int FirstIndex, int Count)>();
        var distinctOrder = new List<TupleKey>();
        for (int i = 0; i < count; i++)
        {
            var elems = new FormulaValue[tupleLen];
            for (int j = 0; j < tupleLen; j++) elems[j] = byCol ? data[j, i] : data[i, j];
            var key = new TupleKey(elems);
            if (seen.TryGetValue(key, out (int FirstIndex, int Count) info))
            {
                seen[key] = (info.FirstIndex, info.Count + 1);
            }
            else
            {
                seen[key] = (i, 1);
                distinctOrder.Add(key);
            }
        }

        var keptIndices = new List<int>();
        for (int i = 0; i < distinctOrder.Count; i++)
        {
            (int firstIdx, int occ) = seen[distinctOrder[i]];
            if (!exactlyOnce || occ == 1) keptIndices.Add(firstIdx);
        }

        if (keptIndices.Count == 0) return FormulaValue.FromError(FormulaValue.CalcError);
        return ReorderMatrix(data, keptIndices.ToArray(), byCol);
    }

    private static FormulaValue FnVStack(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        var parts = new List<FormulaValue[,]>(args.Count);
        for (int i = 0; i < args.Count; i++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArraysAllowing3D(ctx, args[i], sheet, parts, out FormulaValue? err))
                return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        }

        int totalRows = 0, maxCols = 0;
        for (int p = 0; p < parts.Count; p++)
        {
            totalRows += parts[p].GetLength(0);
            if (parts[p].GetLength(1) > maxCols) maxCols = parts[p].GetLength(1);
        }

        if ((long)totalRows * maxCols > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);
        var res = new FormulaValue[totalRows, maxCols];
        FormulaValue pad = FormulaValue.FromError(FormulaValue.NotAvailableError);
        int rowCursor = 0;
        for (int p = 0; p < parts.Count; p++)
        {
            FormulaValue[,] m = parts[p];
            int rLen = m.GetLength(0), cLen = m.GetLength(1);
            for (int r = 0; r < rLen; r++)
                for (int c = 0; c < maxCols; c++) res[rowCursor + r, c] = c < cLen ? m[r, c] : pad;
            rowCursor += rLen;
        }
        return UnwrapIfSingle(res);
    }

    private static FormulaValue FnHStack(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
        var parts = new List<FormulaValue[,]>(args.Count);
        for (int i = 0; i < args.Count; i++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArraysAllowing3D(ctx, args[i], sheet, parts, out FormulaValue? err))
                return err ?? FormulaValue.FromError(FormulaValue.ValueError);
        }

        int maxRows = 0, totalCols = 0;
        for (int p = 0; p < parts.Count; p++)
        {
            if (parts[p].GetLength(0) > maxRows) maxRows = parts[p].GetLength(0);
            totalCols += parts[p].GetLength(1);
        }

        if ((long)maxRows * totalCols > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);
        var res = new FormulaValue[maxRows, totalCols];
        FormulaValue pad = FormulaValue.FromError(FormulaValue.NotAvailableError);
        int colCursor = 0;
        for (int p = 0; p < parts.Count; p++)
        {
            FormulaValue[,] m = parts[p];
            int rLen = m.GetLength(0), cLen = m.GetLength(1);
            for (int r = 0; r < maxRows; r++)
                for (int c = 0; c < cLen; c++) res[r, colCursor + c] = r < rLen ? m[r, c] : pad;
            colCursor += cLen;
        }
        return UnwrapIfSingle(res);
    }

    private static FormulaValue FnToVector(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool asRow)
    {
        if (args.Count is < 1 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        var areas = new List<FormulaValue[,]>(1);
        if (!SpreadsheetFormulaEvaluator.To2DArraysAllowing3D(ctx, args[0], sheet, areas, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        if (!TryOptionalInt(ctx, sheet, args, 1, out int? ignoreOpt, out FormulaValue? iErr)) return iErr!.Value;
        int ignore = ignoreOpt ?? 0;
        if (ignore is < 0 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);

        bool byCol = false;
        if (args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression)
        {
            FormulaValue bv = ctx.Eval(args[2], sheet);
            if (bv.IsError) return bv;
            if (!bv.TryAsBoolean(out byCol)) return FormulaValue.FromError(FormulaValue.ValueError);
        }

        int estCapacity = 0;
        for (int a = 0; a < areas.Count; a++) estCapacity += areas[a].Length;
        var items = new List<FormulaValue>(estCapacity);
        for (int a = 0; a < areas.Count; a++)
        {
            FormulaValue[,] mat = areas[a];
            int rows = mat.GetLength(0), cols = mat.GetLength(1);
            if (!byCol)
            {
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++) AddIfNotIgnored(items, mat[r, c], ignore);
            }
            else
            {
                for (int c = 0; c < cols; c++)
                    for (int r = 0; r < rows; r++) AddIfNotIgnored(items, mat[r, c], ignore);
            }
        }

        if (items.Count == 0) return FormulaValue.FromError(FormulaValue.CalcError);
        if (items.Count == 1) return items[0];

        if (asRow)
        {
            var res = new FormulaValue[1, items.Count];
            for (int i = 0; i < items.Count; i++) res[0, i] = items[i];
            return FormulaValue.WrapArray(res);
        }

        var colRes = new FormulaValue[items.Count, 1];
        for (int i = 0; i < items.Count; i++) colRes[i, 0] = items[i];
        return FormulaValue.WrapArray(colRes);
    }

    private static void AddIfNotIgnored(List<FormulaValue> items, FormulaValue v, int ignore)
    {
        if ((ignore is 1 or 3) && v.Kind == FormulaValueKind.Empty) return;
        if ((ignore is 2 or 3) && v.IsError) return;
        items.Add(v);
    }

    private static FormulaValue FnWrap(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool byRows)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        if (rows > 1 && cols > 1) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue wcVal = ctx.Eval(args[1], sheet);
        if (wcVal.IsError) return wcVal;
        if (!wcVal.TryAsNumber(out double wcd)) return FormulaValue.FromError(FormulaValue.ValueError);
        double wcdT = Math.Truncate(wcd);
        if (wcdT < 1.0) return FormulaValue.FromError(FormulaValue.NumError);
        if (wcdT > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);
        int wrapCount = (int)wcdT;

        FormulaValue pad = args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[2], sheet).AsScalar()
            : FormulaValue.FromError(FormulaValue.NotAvailableError);

        int len = rows * cols;
        var vec = new FormulaValue[len];
        int k = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) vec[k++] = mat[r, c];

        int groups = (len + wrapCount - 1) / wrapCount;
        int outRows = byRows ? groups : wrapCount;
        int outCols = byRows ? wrapCount : groups;
        if ((long)outRows * outCols > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        var res = new FormulaValue[outRows, outCols];
        for (int r = 0; r < outRows; r++)
        {
            for (int c = 0; c < outCols; c++)
            {
                int idx = byRows ? (r * wrapCount + c) : (c * wrapCount + r);
                res[r, c] = idx < len ? vec[idx] : pad;
            }
        }
        return UnwrapIfSingle(res);
    }

    private static FormulaValue FnTake(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        if (!TryOptionalInt(ctx, sheet, args, 1, out int? takeRows, out FormulaValue? rErr)) return rErr!.Value;
        if (!TryOptionalInt(ctx, sheet, args, 2, out int? takeCols, out FormulaValue? cErr)) return cErr!.Value;
        if (takeRows == 0 || takeCols == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        (int rStart, int rCount) = ComputeTakeSlice(rows, takeRows);
        (int cStart, int cCount) = ComputeTakeSlice(cols, takeCols);
        return SliceMatrix(mat, rStart, rCount, cStart, cCount);
    }

    private static FormulaValue FnDrop(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        if (!TryOptionalInt(ctx, sheet, args, 1, out int? dropRows, out FormulaValue? rErr)) return rErr!.Value;
        if (!TryOptionalInt(ctx, sheet, args, 2, out int? dropCols, out FormulaValue? cErr)) return cErr!.Value;

        (int rStart, int rCount) = ComputeDropSlice(rows, dropRows ?? 0);
        (int cStart, int cCount) = ComputeDropSlice(cols, dropCols ?? 0);
        if (rCount <= 0 || cCount <= 0) return FormulaValue.FromError(FormulaValue.CalcError);
        return SliceMatrix(mat, rStart, rCount, cStart, cCount);
    }

    private static (int Start, int Count) ComputeTakeSlice(int total, int? n)
    {
        if (!n.HasValue) return (0, total);
        long abs = Math.Abs((long)n.Value);
        int count = (int)Math.Min(total, abs);
        return n.Value > 0 ? (0, count) : (total - count, count);
    }

    private static (int Start, int Count) ComputeDropSlice(int total, int n)
    {
        long abs = Math.Abs((long)n);
        if (abs >= total) return (0, 0);
        int drop = (int)abs;
        return n >= 0 ? (drop, total - drop) : (0, total - drop);
    }

    private static FormulaValue FnExpand(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 4) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        if (!TryOptionalInt(ctx, sheet, args, 1, out int? targetR, out FormulaValue? rErr)) return rErr!.Value;
        if (!TryOptionalInt(ctx, sheet, args, 2, out int? targetC, out FormulaValue? cErr)) return cErr!.Value;

        int outR = targetR ?? rows;
        int outC = targetC ?? cols;
        if (outR < rows || outC < cols) return FormulaValue.FromError(FormulaValue.ValueError);
        if ((long)outR * outC > ctx.Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        FormulaValue pad = args.Count == 4 && args[3] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[3], sheet).AsScalar()
            : FormulaValue.FromError(FormulaValue.NotAvailableError);

        var res = new FormulaValue[outR, outC];
        for (int r = 0; r < outR; r++)
            for (int c = 0; c < outC; c++)
                res[r, c] = (r < rows && c < cols) ? mat[r, c] : pad;
        return UnwrapIfSingle(res);
    }

    private static FormulaValue FnChooseAxis(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, bool chooseCols)
    {
        if (args.Count < 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        int limit = chooseCols ? cols : rows;
        var indices = new List<int>();

        for (int i = 1; i < args.Count; i++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[i], sheet, out FormulaValue[,]? idxMat, out FormulaValue? iErr))
                return iErr ?? FormulaValue.FromError(FormulaValue.ValueError);
            for (int r = 0; r < idxMat!.GetLength(0); r++)
            {
                for (int c = 0; c < idxMat.GetLength(1); c++)
                {
                    FormulaValue v = idxMat[r, c];
                    if (v.IsError) return v;
                    if (!v.TryAsNumber(out double d)) return FormulaValue.FromError(FormulaValue.ValueError);
                    double dt = Math.Truncate(d);
                    if (dt == 0.0 || dt < -limit || dt > limit) return FormulaValue.FromError(FormulaValue.ValueError);
                    int idx = (int)dt;
                    int zeroBased = idx > 0 ? idx - 1 : limit + idx;
                    if (zeroBased < 0 || zeroBased >= limit) return FormulaValue.FromError(FormulaValue.ValueError);
                    indices.Add(zeroBased);
                }
            }
        }

        if (chooseCols)
        {
            if ((long)rows * indices.Count > ctx.Options.MaxArrayElements)
                return FormulaValue.FromError(FormulaValue.CalcError);
            var res = new FormulaValue[rows, indices.Count];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < indices.Count; c++) res[r, c] = mat[r, indices[c]];
            return UnwrapIfSingle(res);
        }

        if ((long)indices.Count * cols > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);
        var rowRes = new FormulaValue[indices.Count, cols];
        for (int r = 0; r < indices.Count; r++)
            for (int c = 0; c < cols; c++) rowRes[r, c] = mat[indices[r], c];
        return UnwrapIfSingle(rowRes);
    }

    private static FormulaValue FnTrimRange(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 1 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        if (!TryOptionalInt(ctx, sheet, args, 1, out int? trimRowsOpt, out FormulaValue? rErr)) return rErr!.Value;
        if (!TryOptionalInt(ctx, sheet, args, 2, out int? trimColsOpt, out FormulaValue? cErr)) return cErr!.Value;
        int trimRows = trimRowsOpt ?? 3;
        int trimCols = trimColsOpt ?? 3;
        if (trimRows is < 0 or > 3 || trimCols is < 0 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0), cols = mat.GetLength(1);
        int r1 = 0, r2 = rows - 1, c1 = 0, c2 = cols - 1;

        if (trimRows is 1 or 3)
            while (r1 <= r2 && IsRowBlank(mat, r1, c1, c2)) r1++;
        if (trimRows is 2 or 3)
            while (r2 >= r1 && IsRowBlank(mat, r2, c1, c2)) r2--;
        if (r1 > r2) return FormulaValue.Empty;

        if (trimCols is 1 or 3)
            while (c1 <= c2 && IsColBlank(mat, c1, r1, r2)) c1++;
        if (trimCols is 2 or 3)
            while (c2 >= c1 && IsColBlank(mat, c2, r1, r2)) c2--;
        if (c1 > c2) return FormulaValue.Empty;

        return SliceMatrix(mat, r1, r2 - r1 + 1, c1, c2 - c1 + 1);
    }

    private static bool IsRowBlank(FormulaValue[,] mat, int r, int c1, int c2)
    {
        for (int c = c1; c <= c2; c++) if (mat[r, c].Kind != FormulaValueKind.Empty) return false;
        return true;
    }

    private static bool IsColBlank(FormulaValue[,] mat, int c, int r1, int r2)
    {
        for (int r = r1; r <= r2; r++) if (mat[r, c].Kind != FormulaValueKind.Empty) return false;
        return true;
    }

    internal static int CompareForSort(FormulaValue a, FormulaValue b, int dir)
    {
        bool aEmpty = a.Kind == FormulaValueKind.Empty;
        bool bEmpty = b.Kind == FormulaValueKind.Empty;
        if (aEmpty && bEmpty) return 0;
        if (aEmpty) return 1;
        if (bEmpty) return -1;

        int cmp;
        if (a.Kind == b.Kind)
        {
            cmp = a.Kind switch
            {
                FormulaValueKind.Number => a.NumberValue.CompareTo(b.NumberValue),
                FormulaValueKind.Text => string.Compare(a.TextValue, b.TextValue, StringComparison.OrdinalIgnoreCase),
                FormulaValueKind.Boolean => a.BooleanValue.CompareTo(b.BooleanValue),
                FormulaValueKind.Error => string.Compare(a.ErrorCode, b.ErrorCode, StringComparison.Ordinal),
                _ => 0
            };
        }
        else
        {
            cmp = SortTypeRank(a.Kind).CompareTo(SortTypeRank(b.Kind));
        }

        return dir >= 0 ? cmp : -cmp;
    }

    private static int SortTypeRank(FormulaValueKind kind) => kind switch
    {
        FormulaValueKind.Number => 1,
        FormulaValueKind.Text => 2,
        FormulaValueKind.Boolean => 3,
        FormulaValueKind.Error => 4,
        _ => 5
    };

    private static FormulaValue ReorderMatrix(FormulaValue[,] data, int[] order, bool byCol)
    {
        int rows = data.GetLength(0), cols = data.GetLength(1);
        if (!byCol)
        {
            var res = new FormulaValue[order.Length, cols];
            for (int r = 0; r < order.Length; r++)
                for (int c = 0; c < cols; c++) res[r, c] = data[order[r], c];
            return UnwrapIfSingle(res);
        }

        var colRes = new FormulaValue[rows, order.Length];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < order.Length; c++) colRes[r, c] = data[r, order[c]];
        return UnwrapIfSingle(colRes);
    }

    private static FormulaValue SliceMatrix(FormulaValue[,] mat, int rStart, int rCount, int cStart, int cCount)
    {
        if (rCount <= 0 || cCount <= 0) return FormulaValue.FromError(FormulaValue.CalcError);
        var res = new FormulaValue[rCount, cCount];
        for (int r = 0; r < rCount; r++)
            for (int c = 0; c < cCount; c++) res[r, c] = mat[rStart + r, cStart + c];
        return UnwrapIfSingle(res);
    }

    internal static FormulaValue UnwrapIfSingle(FormulaValue[,] mat) =>
        mat.GetLength(0) == 1 && mat.GetLength(1) == 1 ? mat[0, 0] : FormulaValue.WrapArray(mat);

    internal static bool TryOptionalInt(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int index,
        out int? value,
        out FormulaValue? error)
    {
        value = null;
        error = null;
        if (args.Count <= index || args[index] is FormulaOmittedArgumentExpression) return true;
        FormulaValue v = ctx.Eval(args[index], sheet);
        if (v.IsError) { error = v; return false; }
        if (!v.TryAsNumber(out double d)) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
        value = SaturateToSafeInt32(d);
        return true;
    }

    private static int SaturateToSafeInt32(double d)
    {
        double dt = Math.Truncate(d);
        if (dt >= int.MaxValue) return int.MaxValue;
        if (dt <= -int.MaxValue) return -int.MaxValue;
        return (int)dt;
    }

    private static bool TryReadIntList(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        int index,
        int defaultValue,
        out List<int>? result,
        out FormulaValue? error)
    {
        result = null;
        error = null;
        if (args.Count <= index || args[index] is FormulaOmittedArgumentExpression)
        {
            result = [defaultValue];
            return true;
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[index], sheet, out FormulaValue[,]? mat, out error))
            return false;

        result = new List<int>(mat!.Length);
        for (int r = 0; r < mat.GetLength(0); r++)
        {
            for (int c = 0; c < mat.GetLength(1); c++)
            {
                if (mat[r, c].IsError) { error = mat[r, c]; return false; }
                if (!mat[r, c].TryAsNumber(out double d)) { error = FormulaValue.FromError(FormulaValue.ValueError); return false; }
                result.Add(SaturateToSafeInt32(d));
            }
        }
        return true;
    }

    internal readonly struct TupleKey(FormulaValue[] elements) : IEquatable<TupleKey>
    {
        public FormulaValue[] Elements { get; } = elements;

        public bool Equals(TupleKey other)
        {
            if (Elements.Length != other.Elements.Length) return false;
            for (int i = 0; i < Elements.Length; i++)
            {
                FormulaValue a = Elements[i], b = other.Elements[i];
                if (a.Kind != b.Kind) return false;
                bool eq = a.Kind switch
                {
                    FormulaValueKind.Empty => true,
                    FormulaValueKind.Number => a.NumberValue.Equals(b.NumberValue),
                    FormulaValueKind.Boolean => a.BooleanValue == b.BooleanValue,
                    FormulaValueKind.Text => string.Equals(a.TextValue, b.TextValue, StringComparison.OrdinalIgnoreCase),
                    FormulaValueKind.Error => string.Equals(a.ErrorCode, b.ErrorCode, StringComparison.Ordinal),
                    _ => a.Equals(b)
                };
                if (!eq) return false;
            }
            return true;
        }

        public override bool Equals(object? obj) => obj is TupleKey other && Equals(other);

        public override int GetHashCode()
        {
            var hc = new HashCode();
            for (int i = 0; i < Elements.Length; i++)
            {
                FormulaValue e = Elements[i];
                hc.Add(e.Kind);
                if (e.Kind == FormulaValueKind.Text) hc.Add(e.TextValue, StringComparer.OrdinalIgnoreCase);
                else if (e.Kind == FormulaValueKind.Number) hc.Add(e.NumberValue);
                else if (e.Kind == FormulaValueKind.Boolean) hc.Add(e.BooleanValue);
                else if (e.Kind == FormulaValueKind.Error) hc.Add(e.ErrorCode, StringComparer.Ordinal);
            }
            return hc.ToHashCode();
        }
    }
}
