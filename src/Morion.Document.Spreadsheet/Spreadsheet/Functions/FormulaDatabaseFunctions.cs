using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements all 12 Excel Database functions (<c>DSUM</c>, <c>DAVERAGE</c>, <c>DCOUNT</c>, <c>DCOUNTA</c>,
/// <c>DGET</c>, <c>DMAX</c>, <c>DMIN</c>, <c>DPRODUCT</c>, <c>DSTDEV</c>, <c>DSTDEVP</c>, <c>DVAR</c>, <c>DVARP</c>)
/// with full multi-row OR / multi-column AND criteria matching and field-name or 1-based column-index lookup.
/// </summary>
internal static class FormulaDatabaseFunctions
{
    private enum DbAggregateKind
    {
        Sum,
        Average,
        Count,
        CountA,
        Get,
        Max,
        Min,
        Product,
        StDev,
        StDevP,
        Var,
        VarP
    }

    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["DSUM"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Sum);
        map["DAVERAGE"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Average);
        map["DCOUNT"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Count);
        map["DCOUNTA"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.CountA);
        map["DGET"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Get);
        map["DMAX"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Max);
        map["DMIN"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Min);
        map["DPRODUCT"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Product);
        map["DSTDEV"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.StDev);
        map["DSTDEVP"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.StDevP);
        map["DVAR"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.Var);
        map["DVARP"] = static (c, s, a) => FnDatabase(c, s, a, DbAggregateKind.VarP);
    }

    private static FormulaValue FnDatabase(
        EvalContext ctx,
        string sheet,
        IReadOnlyList<FormulaExpression> args,
        DbAggregateKind kind)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? db, out FormulaValue? dbErr))
            return dbErr ?? FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[2], sheet, out FormulaValue[,]? crit, out FormulaValue? cErr))
            return cErr ?? FormulaValue.FromError(FormulaValue.ValueError);

        int dbRows = db!.GetLength(0), dbCols = db.GetLength(1);
        int critRows = crit!.GetLength(0), critCols = crit.GetLength(1);
        if (dbRows < 2 || critRows < 2) return FormulaValue.FromError(FormulaValue.ValueError);

        var headerMap = new Dictionary<string, int>(dbCols, StringComparer.OrdinalIgnoreCase);
        for (int c = 0; c < dbCols; c++)
        {
            string h = db[0, c].AsString().Trim();
            if (!string.IsNullOrEmpty(h)) headerMap.TryAdd(h, c);
        }

        if (!TryResolveFieldColumn(ctx, sheet, args[1], headerMap, dbCols, kind, out int fieldCol, out FormulaValue? fErr))
            return fErr!.Value;

        var critColMap = new int[critCols];
        for (int cc = 0; cc < critCols; cc++)
        {
            string ch = crit[0, cc].AsString().Trim();
            critColMap[cc] = !string.IsNullOrEmpty(ch) && headerMap.TryGetValue(ch, out int mapped) ? mapped : -1;
        }

        (string Sheet, string Formula)?[,]? computedFormulas = TryExtractComputedCriteriaFormulas(ctx, sheet, args[2], critRows, critCols, critColMap);

        var matchingRows = new List<int>();
        for (int dr = 1; dr < dbRows; dr++)
        {
            if (RecordMatchesCriteriaTable(ctx, db, dr, crit, critRows, critCols, critColMap, computedFormulas))
            {
                matchingRows.Add(dr);
            }
        }

        return AggregateMatchingRecords(db, matchingRows, fieldCol, kind);
    }

    private static (string Sheet, string Formula)?[,]? TryExtractComputedCriteriaFormulas(
        EvalContext ctx,
        string sheet,
        FormulaExpression critExpr,
        int critRows,
        int critCols,
        int[] critColMap)
    {
        if (!ctx.TryResolveReference(critExpr, sheet, out FormulaReference critRef, out _) || critRef.Areas.Count != 1)
            return null;

        FormulaArea critArea = critRef.Areas[0];
        if (!ctx.TryGetSheet(critArea.SheetName, out WorksheetReadData? critSheet) || critSheet is null)
            return null;

        (string Sheet, string Formula)?[,]? formulas = null;
        for (int cc = 0; cc < critCols; cc++)
        {
            if (critColMap[cc] >= 0) continue;
            for (int cr = 1; cr < critRows; cr++)
            {
                SpreadsheetCellData? cell = critSheet.GetCell(critArea.StartRow + cr, critArea.StartCol + cc);
                if (cell is not null && cell.HasFormula)
                {
                    formulas ??= new (string Sheet, string Formula)?[critRows, critCols];
                    formulas[cr, cc] = (critArea.SheetName, cell.Formula!);
                }
            }
        }

        return formulas;
    }

    private static bool TryResolveFieldColumn(
        EvalContext ctx,
        string sheet,
        FormulaExpression fieldExpr,
        Dictionary<string, int> headerMap,
        int dbCols,
        DbAggregateKind kind,
        out int fieldCol,
        out FormulaValue? error)
    {
        fieldCol = -1;
        error = null;

        bool allowOmitted = kind is DbAggregateKind.Count or DbAggregateKind.CountA;
        if (fieldExpr is FormulaOmittedArgumentExpression)
        {
            if (allowOmitted) return true;
            error = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }

        FormulaValue fv = ctx.Eval(fieldExpr, sheet);
        if (fv.IsError) { error = fv; return false; }
        if (fv.Kind == FormulaValueKind.Empty)
        {
            if (allowOmitted) return true;
            error = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }

        if (fv.Kind == FormulaValueKind.Boolean)
        {
            error = FormulaValue.FromError(FormulaValue.ValueError);
            return false;
        }

        if (fv.Kind == FormulaValueKind.Number)
        {
            int idx = (int)Math.Truncate(fv.NumberValue);
            if (idx < 1 || idx > dbCols)
            {
                error = FormulaValue.FromError(FormulaValue.ValueError);
                return false;
            }
            fieldCol = idx - 1;
            return true;
        }

        if (fv.Kind == FormulaValueKind.Text)
        {
            string name = fv.TextValue.Trim();
            if (headerMap.TryGetValue(name, out int mapped))
            {
                fieldCol = mapped;
                return true;
            }
        }

        error = FormulaValue.FromError(FormulaValue.ValueError);
        return false;
    }

    private static bool RecordMatchesCriteriaTable(
        EvalContext ctx,
        FormulaValue[,] db,
        int dbRow,
        FormulaValue[,] crit,
        int critRows,
        int critCols,
        int[] critColMap,
        (string Sheet, string Formula)?[,]? computedFormulas)
    {
        for (int cr = 1; cr < critRows; cr++)
        {
            bool rowMatched = true;
            for (int cc = 0; cc < critCols; cc++)
            {
                int targetCol = critColMap[cc];
                if (targetCol < 0 && computedFormulas is not null && computedFormulas[cr, cc] is { } cf)
                {
                    string shifted = WorkbookReader.ShiftFormulaRelativeReferences(cf.Formula, dbRow - 1, 0);
                    FormulaValue evalVal = ctx.EvaluateExpression(cf.Sheet, shifted);
                    if (evalVal.Kind == FormulaValueKind.Array) evalVal = evalVal.AsScalar();
                    if (evalVal.IsError || !evalVal.TryAsBoolean(out bool matched) || !matched)
                    {
                        rowMatched = false;
                        break;
                    }
                    continue;
                }

                FormulaValue critVal = crit[cr, cc];
                if (critVal.Kind == FormulaValueKind.Empty) continue;

                if (targetCol < 0)
                {
                    if (critVal.Kind == FormulaValueKind.Boolean)
                    {
                        if (!critVal.BooleanValue) { rowMatched = false; break; }
                        continue;
                    }
                    rowMatched = false;
                    break;
                }

                if (!DatabaseCellMatchesCriteria(db[dbRow, targetCol], critVal))
                {
                    rowMatched = false;
                    break;
                }
            }

            if (rowMatched) return true;
        }

        return false;
    }

    private static bool DatabaseCellMatchesCriteria(FormulaValue cellVal, FormulaValue criteria)
    {
        if (criteria.Kind == FormulaValueKind.Text)
        {
            ReadOnlySpan<char> text = criteria.TextValue.AsSpan();
            if (text.Length > 0 &&
                !text.StartsWith(">=", StringComparison.Ordinal) &&
                !text.StartsWith("<=", StringComparison.Ordinal) &&
                !text.StartsWith("<>", StringComparison.Ordinal) &&
                text[0] is not ('>' or '<' or '='))
            {
                ReadOnlySpan<char> trimmed = text.Trim();
                bool hasWildcard = text.Contains('*') || text.Contains('?') || text.Contains('~');
                bool isFiniteNum = double.TryParse(trimmed, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double parsedNum) &&
                                   double.IsFinite(parsedNum);
                if (!hasWildcard &&
                    !isFiniteNum &&
                    !trimmed.Equals("TRUE", StringComparison.OrdinalIgnoreCase) &&
                    !trimmed.Equals("FALSE", StringComparison.OrdinalIgnoreCase) &&
                    !SpreadsheetFormulaEvaluator.PreparedCriteria.IsExcelErrorLiteral(trimmed))
                {
                    return cellVal.Kind == FormulaValueKind.Text &&
                           cellVal.TextValue.AsSpan().StartsWith(text, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        return SpreadsheetFormulaEvaluator.MatchesCriteria(cellVal, criteria);
    }

    private static FormulaValue AggregateMatchingRecords(
        FormulaValue[,] db,
        List<int> rows,
        int fieldCol,
        DbAggregateKind kind)
    {
        if (kind == DbAggregateKind.Get)
        {
            if (rows.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);
            if (rows.Count > 1) return FormulaValue.FromError(FormulaValue.NumError);
            return db[rows[0], fieldCol];
        }

        if (kind == DbAggregateKind.CountA)
        {
            if (fieldCol < 0) return FormulaValue.FromNumber(rows.Count);
            int countA = 0;
            for (int i = 0; i < rows.Count; i++)
                if (db[rows[i], fieldCol].Kind != FormulaValueKind.Empty) countA++;
            return FormulaValue.FromNumber(countA);
        }

        if (kind == DbAggregateKind.Count && fieldCol < 0)
            return FormulaValue.FromNumber(rows.Count);

        var nums = new List<double>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            FormulaValue v = db[rows[i], fieldCol];
            if (v.IsError)
            {
                if (kind == DbAggregateKind.Count) continue;
                return v;
            }
            if (v.Kind == FormulaValueKind.Number) nums.Add(v.NumberValue);
        }

        return kind switch
        {
            DbAggregateKind.Count => FormulaValue.FromNumber(nums.Count),
            DbAggregateKind.Sum => FormulaValue.FromNumber(ComputeSum(nums)),
            DbAggregateKind.Average => nums.Count == 0
                ? FormulaValue.FromError(FormulaValue.DivZeroError)
                : FormulaValue.FromNumber(ComputeSum(nums) / nums.Count),
            DbAggregateKind.Max => FormulaValue.FromNumber(ComputeExtrema(nums, isMax: true)),
            DbAggregateKind.Min => FormulaValue.FromNumber(ComputeExtrema(nums, isMax: false)),
            DbAggregateKind.Product => FormulaValue.FromNumber(ComputeProduct(nums)),
            DbAggregateKind.Var => ComputeVariance(nums, sample: true, sqrt: false),
            DbAggregateKind.VarP => ComputeVariance(nums, sample: false, sqrt: false),
            DbAggregateKind.StDev => ComputeVariance(nums, sample: true, sqrt: true),
            DbAggregateKind.StDevP => ComputeVariance(nums, sample: false, sqrt: true),
            _ => FormulaValue.FromError(FormulaValue.ValueError)
        };
    }

    private static double ComputeSum(List<double> nums)
    {
        double sum = 0.0;
        for (int i = 0; i < nums.Count; i++) sum += nums[i];
        return sum;
    }

    private static double ComputeExtrema(List<double> nums, bool isMax)
    {
        if (nums.Count == 0) return 0.0;
        double best = nums[0];
        for (int i = 1; i < nums.Count; i++)
        {
            if (isMax ? nums[i] > best : nums[i] < best) best = nums[i];
        }
        return best;
    }

    private static double ComputeProduct(List<double> nums)
    {
        if (nums.Count == 0) return 0.0;
        double prod = 1.0;
        for (int i = 0; i < nums.Count; i++) prod *= nums[i];
        return prod;
    }

    private static FormulaValue ComputeVariance(List<double> nums, bool sample, bool sqrt)
    {
        int minCount = sample ? 2 : 1;
        if (nums.Count < minCount) return FormulaValue.FromError(FormulaValue.DivZeroError);

        double mean = ComputeSum(nums) / nums.Count;
        double ss = 0.0;
        for (int i = 0; i < nums.Count; i++)
        {
            double diff = nums[i] - mean;
            ss += diff * diff;
        }

        double variance = ss / (sample ? nums.Count - 1 : nums.Count);
        return FormulaValue.FromNumber(sqrt ? Math.Sqrt(variance) : variance);
    }
}
