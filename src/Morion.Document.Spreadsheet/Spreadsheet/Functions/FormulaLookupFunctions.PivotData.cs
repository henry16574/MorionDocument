using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

internal static partial class FormulaLookupFunctions
{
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
        if (TryEvalCrossTabPivotData(ctx, ws, anchor, maxR, maxC, dataField, baseField, aggKind, filters, out FormulaValue crossTabResult))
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

        var filterCols = new int[filters.Count];
        for (int f = 0; f < filters.Count; f++)
        {
            if (!headerCols.TryGetValue(filters[f].Field, out int fCol))
                return FormulaValue.FromError(FormulaValue.RefError);
            filterCols[f] = fCol;
        }

        var nums = new List<double>();
        int nonEmptyCount = 0;
        var carryForward = new Dictionary<int, FormulaValue>();
        var rowFilterVals = filters.Count > 0 ? new FormulaValue[filters.Count] : Array.Empty<FormulaValue>();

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

            // Populate carryForward for every filter column before evaluating filters,
            // so an early mismatch break never drops an outer outline label.
            for (int f = 0; f < filters.Count; f++)
            {
                int fCol = filterCols[f];
                FormulaValue cellVal = ctx.EvaluateCell(ws.Name, r, fCol);
                if (cellVal.Kind != FormulaValueKind.Empty) carryForward[fCol] = cellVal;
                else if (carryForward.TryGetValue(fCol, out FormulaValue carried)) cellVal = carried;
                rowFilterVals[f] = cellVal;
            }

            bool allMatch = true;
            for (int f = 0; f < filters.Count; f++)
            {
                if (!SpreadsheetFormulaEvaluator.ExactOrWildcardEquals(rowFilterVals[f], filters[f].Item, allowWildcards: false))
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
        PivotAggKind aggKind,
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
        var nums = new List<double>();
        int nonEmptyCount = 0;
        int matchCount = 0;
        FormulaValue firstMatch = default;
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

            bool isInnerSubtotalRow = false;
            for (int c = anchor.StartCol + 1; c < colSectionStart; c++)
            {
                FormulaValue fv = ctx.EvaluateCell(ws.Name, r, c);
                if (fv.Kind == FormulaValueKind.Text && IsPivotTotalLabel(fv.TextValue))
                {
                    isInnerSubtotalRow = true;
                    break;
                }
            }
            if (isInnerSubtotalRow) continue;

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
                FormulaValue cellVal = ctx.EvaluateCell(ws.Name, r, targetCol);
                if (cellVal.IsError)
                {
                    result = cellVal;
                    return true;
                }
                if (matchCount == 0) firstMatch = cellVal;
                matchCount++;
                if (cellVal.Kind != FormulaValueKind.Empty) nonEmptyCount++;
                if (cellVal.TryAsNumber(out double num)) nums.Add(num);
            }
        }

        if (matchCount == 0)
        {
            result = FormulaValue.FromError(FormulaValue.RefError);
            return true;
        }

        result = matchCount == 1
            ? firstMatch
            : AggregatePivotValues(nums, nonEmptyCount, aggKind == PivotAggKind.Count ? PivotAggKind.Sum : aggKind);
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
