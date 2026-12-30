using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

public static partial class SpreadsheetFormulaEvaluator
{
    static partial void RegisterLookupEngDbFunctions(Dictionary<string, FormulaFunction> map)
    {
        FormulaLogicalAndLambdaFunctions.Register(map);
        FormulaLookupFunctions.Register(map);
        FormulaDynamicArrayFunctions.Register(map);
        FormulaInformationAndExternalFunctions.Register(map);
        FormulaEngineeringBaseBitFunctions.Register(map);
        FormulaEngineeringComplexBesselFunctions.Register(map);
        FormulaEngineeringConvertFunctions.Register(map);
        FormulaDatabaseFunctions.Register(map);
    }
}

/// <summary>
/// Implements Excel logical (<c>TRUE</c>..<c>SWITCH</c>), lexical (<c>LET</c>, <c>LAMBDA</c>, <c>ISOMITTED</c>),
/// and higher-order lambda array (<c>MAP</c>, <c>REDUCE</c>, <c>SCAN</c>, <c>MAKEARRAY</c>, <c>BYROW</c>, <c>BYCOL</c>) functions.
/// </summary>
internal static class FormulaLogicalAndLambdaFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["TRUE"] = FnTrue;
        map["FALSE"] = FnFalse;
        map["AND"] = static (c, s, a) => FnLogicalReduce(c, s, a, mode: 0);
        map["OR"] = static (c, s, a) => FnLogicalReduce(c, s, a, mode: 1);
        map["XOR"] = static (c, s, a) => FnLogicalReduce(c, s, a, mode: 2);
        map["NOT"] = FnNot;
        map["IF"] = FnIf;
        map["IFS"] = FnIfs;
        map["IFERROR"] = FnIfError;
        map["IFNA"] = FnIfNa;
        map["SWITCH"] = FnSwitch;
        map["LET"] = FnLet;
        map["LAMBDA"] = FnLambda;
        map["ISOMITTED"] = FnIsOmitted;
        map["MAP"] = FnMap;
        map["REDUCE"] = FnReduce;
        map["SCAN"] = FnScan;
        map["MAKEARRAY"] = FnMakeArray;
        map["BYROW"] = FnByRow;
        map["BYCOL"] = FnByCol;
    }

    private static FormulaValue FnTrue(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        args.Count == 0 ? FormulaValue.FromBoolean(true) : FormulaValue.FromError(FormulaValue.ValueError);

    private static FormulaValue FnFalse(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args) =>
        args.Count == 0 ? FormulaValue.FromBoolean(false) : FormulaValue.FromError(FormulaValue.ValueError);

    // mode: 0 = AND, 1 = OR, 2 = XOR.
    private static FormulaValue FnLogicalReduce(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args, int mode)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        bool foundAny = false;
        bool acc = mode == 0;

        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is FormulaOmittedArgumentExpression) continue;

            if (ctx.TryResolveReference(args[i], sheet, out FormulaReference reference, out string? refErr))
            {
                for (int a = 0; a < reference.Areas.Count; a++)
                {
                    FormulaArea area = reference.Areas[a];
                    for (int r = area.StartRow; r <= area.EndRow; r++)
                    {
                        for (int c = area.StartCol; c <= area.EndCol; c++)
                        {
                            FormulaValue cv = ctx.EvaluateCell(area.SheetName, r, c);
                            if (cv.Kind == FormulaValueKind.Array) cv = cv.AsScalar();
                            if (cv.IsError) return cv;
                            if (cv.Kind is FormulaValueKind.Boolean or FormulaValueKind.Number && cv.TryAsBoolean(out bool b))
                            {
                                foundAny = true;
                                acc = CombineLogical(acc, b, mode);
                            }
                        }
                    }
                }
                continue;
            }

            if (refErr is not null) return FormulaValue.FromError(refErr);

            FormulaValue val = ctx.Eval(args[i], sheet);
            if (val.IsError) return val;
            if (val.Kind == FormulaValueKind.Empty) continue;

            if (val.Kind == FormulaValueKind.Array && val.RawArray is { } arr)
            {
                for (int r = 0; r < arr.GetLength(0); r++)
                {
                    for (int c = 0; c < arr.GetLength(1); c++)
                    {
                        FormulaValue el = arr[r, c];
                        if (el.IsError) return el;
                        if (el.Kind is FormulaValueKind.Boolean or FormulaValueKind.Number && el.TryAsBoolean(out bool b))
                        {
                            foundAny = true;
                            acc = CombineLogical(acc, b, mode);
                        }
                    }
                }
                continue;
            }

            if (!val.TryAsBoolean(out bool scalarBool)) return FormulaValue.FromError(FormulaValue.ValueError);
            foundAny = true;
            acc = CombineLogical(acc, scalarBool, mode);
        }

        return foundAny ? FormulaValue.FromBoolean(acc) : FormulaValue.FromError(FormulaValue.ValueError);
    }

    private static bool CombineLogical(bool acc, bool next, int mode) => mode switch
    {
        0 => acc && next,
        1 => acc || next,
        _ => acc ^ next
    };

    private static FormulaValue FnNot(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue v = ctx.Eval(args[0], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastUnary(v, static item =>
        {
            if (item.IsError) return item;
            return item.TryAsBoolean(out bool b)
                ? FormulaValue.FromBoolean(!b)
                : FormulaValue.FromError(FormulaValue.ValueError);
        }, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnIf(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count is < 2 or > 3) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue cond = ctx.Eval(args[0], sheet);
        if (cond.Kind != FormulaValueKind.Array)
        {
            if (cond.IsError) return cond;
            if (!cond.TryAsBoolean(out bool b)) return FormulaValue.FromError(FormulaValue.ValueError);
            if (b)
            {
                return args[1] is FormulaOmittedArgumentExpression
                    ? FormulaValue.FromNumber(0.0)
                    : ctx.Eval(args[1], sheet);
            }

            return args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression
                ? ctx.Eval(args[2], sheet)
                : FormulaValue.FromBoolean(false);
        }

        FormulaValue tVal = args[1] is FormulaOmittedArgumentExpression
            ? FormulaValue.FromNumber(0.0)
            : ctx.Eval(args[1], sheet);
        FormulaValue fVal = args.Count == 3 && args[2] is not FormulaOmittedArgumentExpression
            ? ctx.Eval(args[2], sheet)
            : FormulaValue.FromBoolean(false);
        return SpreadsheetFormulaEvaluator.BroadcastTernaryIf(cond, tVal, fVal, ctx.Options.MaxArrayElements);
    }

    private static FormulaValue FnIfs(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2 || args.Count % 2 != 0) return FormulaValue.FromError(FormulaValue.ValueError);

        int pairCount = args.Count / 2;
        FormulaValue[]? conds = null;
        int maxRows = 1, maxCols = 1;
        bool anyArray = false;

        for (int p = 0; p < pairCount; p++)
        {
            FormulaValue cv = ctx.Eval(args[p * 2], sheet);
            if (!anyArray && cv.Kind != FormulaValueKind.Array)
            {
                if (cv.IsError) return cv;
                if (!cv.TryAsBoolean(out bool b)) return FormulaValue.FromError(FormulaValue.ValueError);
                if (b)
                {
                    return args[p * 2 + 1] is FormulaOmittedArgumentExpression
                        ? FormulaValue.FromNumber(0.0)
                        : ctx.Eval(args[p * 2 + 1], sheet);
                }
                continue;
            }

            if (!anyArray)
            {
                anyArray = true;
                conds = new FormulaValue[pairCount];
                for (int prev = 0; prev < p; prev++) conds[prev] = FormulaValue.FromBoolean(false);
            }

            conds![p] = cv;
            if (cv.RowCount > maxRows) maxRows = cv.RowCount;
            if (cv.ColumnCount > maxCols) maxCols = cv.ColumnCount;
        }

        if (!anyArray) return FormulaValue.FromError(FormulaValue.NotAvailableError);

        var vals = new FormulaValue[pairCount];
        for (int p = 0; p < pairCount; p++)
        {
            vals[p] = args[p * 2 + 1] is FormulaOmittedArgumentExpression
                ? FormulaValue.FromNumber(0.0)
                : ctx.Eval(args[p * 2 + 1], sheet);
            if (vals[p].RowCount > maxRows) maxRows = vals[p].RowCount;
            if (vals[p].ColumnCount > maxCols) maxCols = vals[p].ColumnCount;
        }

        if ((long)maxRows * maxCols > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var output = new FormulaValue[maxRows, maxCols];
        for (int r = 0; r < maxRows; r++)
        {
            for (int c = 0; c < maxCols; c++)
            {
                FormulaValue cellRes = FormulaValue.FromError(FormulaValue.NotAvailableError);
                for (int p = 0; p < pairCount; p++)
                {
                    FormulaValue ce = GetBroadcastCell(conds![p], r, c);
                    if (ce.IsError) { cellRes = ce; break; }
                    if (!ce.TryAsBoolean(out bool b)) { cellRes = FormulaValue.FromError(FormulaValue.ValueError); break; }
                    if (b)
                    {
                        cellRes = GetBroadcastCell(vals[p], r, c);
                        break;
                    }
                }
                output[r, c] = cellRes;
            }
        }

        return maxRows == 1 && maxCols == 1 ? output[0, 0] : FormulaValue.WrapArray(output);
    }

    private static FormulaValue FnIfError(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue primary = ctx.Eval(args[0], sheet);
        if (primary.Kind != FormulaValueKind.Array)
        {
            return primary.IsError
                ? (args[1] is FormulaOmittedArgumentExpression ? FormulaValue.Empty : ctx.Eval(args[1], sheet))
                : primary;
        }

        FormulaValue fallback = args[1] is FormulaOmittedArgumentExpression ? FormulaValue.Empty : ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(primary, fallback, static (p, fb) => p.IsError ? fb : p, ctx.Options.MaxArrayElements, propagateErrors: false);
    }

    private static FormulaValue FnIfNa(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue primary = ctx.Eval(args[0], sheet);
        if (primary.Kind != FormulaValueKind.Array)
        {
            return IsNotAvailable(primary)
                ? (args[1] is FormulaOmittedArgumentExpression ? FormulaValue.Empty : ctx.Eval(args[1], sheet))
                : primary;
        }

        FormulaValue fallback = args[1] is FormulaOmittedArgumentExpression ? FormulaValue.Empty : ctx.Eval(args[1], sheet);
        return SpreadsheetFormulaEvaluator.BroadcastBinary(primary, fallback, static (p, fb) => IsNotAvailable(p) ? fb : p, ctx.Options.MaxArrayElements, propagateErrors: false);
    }

    private static bool IsNotAvailable(FormulaValue v) =>
        v.IsError && string.Equals(v.ErrorCode, FormulaValue.NotAvailableError, StringComparison.Ordinal);

    private static FormulaValue FnSwitch(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 3) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue exprVal = ctx.Eval(args[0], sheet);
        bool hasDefault = args.Count % 2 == 0;
        int pairCount = (args.Count - 1) / 2;

        if (exprVal.Kind != FormulaValueKind.Array)
        {
            if (exprVal.IsError) return exprVal;
            for (int p = 0; p < pairCount; p++)
            {
                FormulaValue cand = ctx.Eval(args[1 + p * 2], sheet);
                if (cand.IsError) continue;
                if (SwitchEquals(exprVal, cand))
                    return ctx.Eval(args[2 + p * 2], sheet);
            }

            return hasDefault
                ? ctx.Eval(args[^1], sheet)
                : FormulaValue.FromError(FormulaValue.NotAvailableError);
        }

        var matchVals = new FormulaValue[pairCount];
        var resVals = new FormulaValue[pairCount];
        for (int p = 0; p < pairCount; p++)
        {
            matchVals[p] = ctx.Eval(args[1 + p * 2], sheet);
            resVals[p] = ctx.Eval(args[2 + p * 2], sheet);
        }
        FormulaValue defVal = hasDefault ? ctx.Eval(args[^1], sheet) : FormulaValue.FromError(FormulaValue.NotAvailableError);

        return SpreadsheetFormulaEvaluator.BroadcastUnary(exprVal, item =>
        {
            if (item.IsError) return item;
            for (int p = 0; p < pairCount; p++)
            {
                if (!matchVals[p].IsError && SwitchEquals(item, matchVals[p])) return resVals[p].AsScalar();
            }
            return defVal.AsScalar();
        }, ctx.Options.MaxArrayElements);
    }

    private static bool SwitchEquals(FormulaValue left, FormulaValue right)
    {
        FormulaValue l = left.AsScalar();
        FormulaValue r = right.AsScalar();
        if (l.Kind == FormulaValueKind.Empty && r.Kind == FormulaValueKind.Empty) return true;
        if (l.Kind != r.Kind) return false;
        return SpreadsheetFormulaEvaluator.CompareValues(l, r) == 0;
    }

    private static FormulaValue FnLet(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 3 || args.Count % 2 == 0)
            return FormulaValue.FromError(FormulaValue.ValueError);

        ctx.PushScope();
        try
        {
            for (int i = 0; i < args.Count - 1; i += 2)
            {
                if (args[i] is not FormulaNameExpression nameExpr || nameExpr.SheetName is not null)
                    return FormulaValue.FromError(FormulaValue.NameError);

                FormulaValue val = ctx.Eval(args[i + 1], sheet);
                ctx.SetLocalVariable(nameExpr.Name, val);
            }

            return ctx.Eval(args[^1], sheet);
        }
        finally
        {
            ctx.PopScope();
        }
    }

    private static FormulaValue FnLambda(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count == 0) return FormulaValue.FromError(FormulaValue.ValueError);

        int paramCount = args.Count - 1;
        var paramNames = paramCount == 0 ? Array.Empty<string>() : new string[paramCount];
        HashSet<string>? seen = paramCount > 8 ? new HashSet<string>(paramCount, StringComparer.OrdinalIgnoreCase) : null;
        for (int i = 0; i < paramCount; i++)
        {
            if (args[i] is not FormulaNameExpression nameExpr || nameExpr.SheetName is not null)
                return FormulaValue.FromError(FormulaValue.NameError);

            string norm = EvalContext.NormalizeLocalName(nameExpr.Name);
            if (seen is not null)
            {
                if (!seen.Add(norm)) return FormulaValue.FromError(FormulaValue.ValueError);
            }
            else
            {
                for (int j = 0; j < i; j++)
                {
                    if (StringComparer.OrdinalIgnoreCase.Equals(paramNames[j], norm))
                        return FormulaValue.FromError(FormulaValue.ValueError);
                }
            }
            paramNames[i] = norm;
        }

        var lambda = new FormulaLambda(paramNames, args[^1], sheet, ctx.CaptureCurrentScope());
        return FormulaValue.FromLambda(lambda);
    }

    private static FormulaValue FnIsOmitted(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
        if (args[0] is FormulaOmittedArgumentExpression) return FormulaValue.FromBoolean(true);
        if (args[0] is FormulaNameExpression nameExpr && nameExpr.SheetName is null &&
            ctx.TryResolveLocalVariable(nameExpr.Name, out FormulaValue localVal))
        {
            return FormulaValue.FromBoolean(localVal.IsOmitted);
        }

        FormulaValue val = ctx.Eval(args[0], sheet);
        return FormulaValue.FromBoolean(val.IsOmitted);
    }

    private static FormulaValue FnMap(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count < 2) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue lambdaVal = ctx.Eval(args[^1], sheet);
        if (lambdaVal.IsError) return lambdaVal;
        if (!lambdaVal.IsLambda || lambdaVal.RawLambda is not { } lambda)
            return FormulaValue.FromError(FormulaValue.ValueError);

        int arrayCount = args.Count - 1;
        if (lambda.ParameterNames.Count != arrayCount)
            return FormulaValue.FromError(FormulaValue.ValueError);

        var inputs = new FormulaValue[arrayCount][,];
        int maxRows = 1, maxCols = 1;
        for (int i = 0; i < arrayCount; i++)
        {
            if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[i], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
                return err ?? FormulaValue.FromError(FormulaValue.ValueError);
            inputs[i] = mat!;
            if (mat!.GetLength(0) > maxRows) maxRows = mat.GetLength(0);
            if (mat.GetLength(1) > maxCols) maxCols = mat.GetLength(1);
        }

        if ((long)maxRows * maxCols > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var output = new FormulaValue[maxRows, maxCols];
        var callArgs = new FormulaValue[arrayCount];
        for (int r = 0; r < maxRows; r++)
        {
            for (int c = 0; c < maxCols; c++)
            {
                for (int i = 0; i < arrayCount; i++)
                {
                    callArgs[i] = GetBroadcastMatrixCell(inputs[i], r, c);
                }

                FormulaValue res = SpreadsheetFormulaEvaluator.InvokeLambda(ctx, lambdaVal, callArgs, sheet);
                output[r, c] = UnwrapSingleCellResult(res);
            }
        }

        return maxRows == 1 && maxCols == 1 ? output[0, 0] : FormulaValue.WrapArray(output);
    }

    private static FormulaValue FnReduce(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);

        bool omittedInitial = args[0] is FormulaOmittedArgumentExpression;
        FormulaValue acc = omittedInitial
            ? FormulaValue.Empty
            : ctx.Eval(args[0], sheet);
        if (acc.IsOmitted)
        {
            omittedInitial = true;
            acc = FormulaValue.Empty;
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue lambdaVal = ctx.Eval(args[2], sheet);
        if (lambdaVal.IsError) return lambdaVal;
        if (!lambdaVal.IsLambda || lambdaVal.RawLambda is not { } lambda || lambda.ParameterNames.Count != 2)
            return FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0);
        int cols = mat.GetLength(1);
        if (rows == 0 || cols == 0)
            return acc;

        var callArgs = new FormulaValue[2];
        bool seeded = !omittedInitial;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (!seeded)
                {
                    acc = mat[r, c];
                    seeded = true;
                    continue;
                }

                callArgs[0] = acc;
                callArgs[1] = mat[r, c];
                acc = SpreadsheetFormulaEvaluator.InvokeLambda(ctx, lambdaVal, callArgs, sheet);
            }
        }

        return acc;
    }

    private static FormulaValue FnScan(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);

        bool omittedInitial = args[0] is FormulaOmittedArgumentExpression;
        FormulaValue acc = omittedInitial
            ? FormulaValue.Empty
            : ctx.Eval(args[0], sheet);
        if (acc.IsOmitted)
        {
            omittedInitial = true;
            acc = FormulaValue.Empty;
        }

        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[1], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue lambdaVal = ctx.Eval(args[2], sheet);
        if (lambdaVal.IsError) return lambdaVal;
        if (!lambdaVal.IsLambda || lambdaVal.RawLambda is not { } lambda || lambda.ParameterNames.Count != 2)
            return FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0);
        int cols = mat.GetLength(1);
        if ((long)rows * cols > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var output = new FormulaValue[rows, cols];
        var callArgs = new FormulaValue[2];
        bool seeded = !omittedInitial;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (!seeded)
                {
                    acc = mat[r, c];
                    seeded = true;
                    output[r, c] = UnwrapSingleCellResult(acc);
                    continue;
                }

                callArgs[0] = acc;
                callArgs[1] = mat[r, c];
                acc = SpreadsheetFormulaEvaluator.InvokeLambda(ctx, lambdaVal, callArgs, sheet);
                output[r, c] = UnwrapSingleCellResult(acc);
            }
        }

        return rows == 1 && cols == 1 ? output[0, 0] : FormulaValue.WrapArray(output);
    }

    private static FormulaValue FnMakeArray(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue rv = ctx.Eval(args[0], sheet);
        if (rv.IsError) return rv;
        FormulaValue cv = ctx.Eval(args[1], sheet);
        if (cv.IsError) return cv;
        if (!rv.TryAsNumber(out double rd) || !cv.TryAsNumber(out double cd))
            return FormulaValue.FromError(FormulaValue.ValueError);

        double rt = Math.Truncate(rd);
        double ct = Math.Truncate(cd);
        if (!double.IsFinite(rt) || !double.IsFinite(ct) || rt < 1.0 || ct < 1.0)
            return FormulaValue.FromError(FormulaValue.ValueError);
        if (rt > ctx.Options.MaxArrayElements || ct > ctx.Options.MaxArrayElements || rt * ct > ctx.Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);
        int rows = (int)rt;
        int cols = (int)ct;

        FormulaValue lambdaVal = ctx.Eval(args[2], sheet);
        if (lambdaVal.IsError) return lambdaVal;
        if (!lambdaVal.IsLambda || lambdaVal.RawLambda is not { } lambda || lambda.ParameterNames.Count != 2)
            return FormulaValue.FromError(FormulaValue.ValueError);

        var output = new FormulaValue[rows, cols];
        var callArgs = new FormulaValue[2];
        for (int r = 0; r < rows; r++)
        {
            callArgs[0] = FormulaValue.FromNumber(r + 1);
            for (int c = 0; c < cols; c++)
            {
                callArgs[1] = FormulaValue.FromNumber(c + 1);
                FormulaValue res = SpreadsheetFormulaEvaluator.InvokeLambda(ctx, lambdaVal, callArgs, sheet);
                output[r, c] = UnwrapSingleCellResult(res);
            }
        }

        return rows == 1 && cols == 1 ? output[0, 0] : FormulaValue.WrapArray(output);
    }

    private static FormulaValue FnByRow(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue lambdaVal = ctx.Eval(args[1], sheet);
        if (lambdaVal.IsError) return lambdaVal;
        if (!lambdaVal.IsLambda || lambdaVal.RawLambda is not { } lambda || lambda.ParameterNames.Count != 1)
            return FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0);
        int cols = mat.GetLength(1);
        var output = new FormulaValue[rows, 1];
        var callArgs = new FormulaValue[1];

        for (int r = 0; r < rows; r++)
        {
            var rowSlice = new FormulaValue[1, cols];
            for (int c = 0; c < cols; c++) rowSlice[0, c] = mat[r, c];
            callArgs[0] = FormulaValue.WrapArray(rowSlice);
            FormulaValue res = SpreadsheetFormulaEvaluator.InvokeLambda(ctx, lambdaVal, callArgs, sheet);
            output[r, 0] = UnwrapSingleCellResult(res);
        }

        return rows == 1 ? output[0, 0] : FormulaValue.WrapArray(output);
    }

    private static FormulaValue FnByCol(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 2) return FormulaValue.FromError(FormulaValue.ValueError);
        if (!SpreadsheetFormulaEvaluator.To2DArray(ctx, args[0], sheet, out FormulaValue[,]? mat, out FormulaValue? err))
            return err ?? FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue lambdaVal = ctx.Eval(args[1], sheet);
        if (lambdaVal.IsError) return lambdaVal;
        if (!lambdaVal.IsLambda || lambdaVal.RawLambda is not { } lambda || lambda.ParameterNames.Count != 1)
            return FormulaValue.FromError(FormulaValue.ValueError);

        int rows = mat!.GetLength(0);
        int cols = mat.GetLength(1);
        var output = new FormulaValue[1, cols];
        var callArgs = new FormulaValue[1];

        for (int c = 0; c < cols; c++)
        {
            var colSlice = new FormulaValue[rows, 1];
            for (int r = 0; r < rows; r++) colSlice[r, 0] = mat[r, c];
            callArgs[0] = FormulaValue.WrapArray(colSlice);
            FormulaValue res = SpreadsheetFormulaEvaluator.InvokeLambda(ctx, lambdaVal, callArgs, sheet);
            output[0, c] = UnwrapSingleCellResult(res);
        }

        return cols == 1 ? output[0, 0] : FormulaValue.WrapArray(output);
    }

    private static FormulaValue UnwrapSingleCellResult(FormulaValue value)
    {
        if (value.Kind != FormulaValueKind.Array || value.RawArray is not { } arr) return value;
        if (arr.GetLength(0) == 1 && arr.GetLength(1) == 1) return arr[0, 0].AsScalar();
        return FormulaValue.FromError(FormulaValue.CalcError);
    }

    private static FormulaValue GetBroadcastCell(FormulaValue v, int r, int c)
    {
        if (v.Kind != FormulaValueKind.Array || v.RawArray is not { } arr) return v;
        return GetBroadcastMatrixCell(arr, r, c);
    }

    private static FormulaValue GetBroadcastMatrixCell(FormulaValue[,] arr, int r, int c)
    {
        int rows = arr.GetLength(0);
        int cols = arr.GetLength(1);
        if (rows == 1 && cols == 1) return arr[0, 0];
        if (rows == 1) return c < cols ? arr[0, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        if (cols == 1) return r < rows ? arr[r, 0] : FormulaValue.FromError(FormulaValue.NotAvailableError);
        return r < rows && c < cols ? arr[r, c] : FormulaValue.FromError(FormulaValue.NotAvailableError);
    }
}
