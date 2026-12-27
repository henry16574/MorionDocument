using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Excel trigonometric, inverse trigonometric, hyperbolic, and reciprocal trigonometric functions.
/// </summary>
internal static class FormulaTrigFunctions
{
    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["PI"] = static (_, _, a) => a.Count == 0 ? FormulaValue.FromNumber(Math.PI) : FormulaValue.FromError(FormulaValue.ValueError);
        map["DEGREES"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(x * (180.0 / Math.PI)));
        map["RADIANS"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(x * (Math.PI / 180.0)));
        map["SIN"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Sin(x)));
        map["COS"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Cos(x)));
        map["TAN"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Tan(x)));
        map["ASIN"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x is < -1.0 or > 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Asin(x)));
        map["ACOS"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x is < -1.0 or > 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Acos(x)));
        map["ATAN"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Atan(x)));
        // Excel ATAN2(x_num, y_num) has reversed argument order relative to Math.Atan2(y, x).
        map["ATAN2"] = static (c, s, a) => FormulaMathFunctions.BinaryMath(c, s, a, static (x, y) =>
            x == 0.0 && y == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(Math.Atan2(y, x)));
        map["SINH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Sinh(x)));
        map["COSH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Cosh(x)));
        map["TANH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Tanh(x)));
        map["ASINH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(Math.Asinh(x)));
        map["ACOSH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x < 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Acosh(x)));
        map["ATANH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x is <= -1.0 or >= 1.0 ? FormulaValue.FromError(FormulaValue.NumError) : FormulaValue.FromNumber(Math.Atanh(x)));
        map["SEC"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
        {
            double cos = Math.Cos(x);
            return cos == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(1.0 / cos);
        });
        map["CSC"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
        {
            double sin = Math.Sin(x);
            return sin == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(1.0 / sin);
        });
        map["COT"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
        {
            double sin = Math.Sin(x);
            return sin == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(Math.Cos(x) / sin);
        });
        map["SECH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x => FormulaValue.FromNumber(1.0 / Math.Cosh(x)));
        map["CSCH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(1.0 / Math.Sinh(x)));
        map["COTH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x == 0.0 ? FormulaValue.FromError(FormulaValue.DivZeroError) : FormulaValue.FromNumber(Math.Cosh(x) / Math.Sinh(x)));
        map["ACOT"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
        {
            if (x == 0.0) return FormulaValue.FromNumber(Math.PI * 0.5);
            double res = Math.Atan(1.0 / x);
            return FormulaValue.FromNumber(x < 0.0 ? Math.PI + res : res);
        });
        map["ACOTH"] = static (c, s, a) => FormulaMathFunctions.UnaryMath(c, s, a, static x =>
            x is >= -1.0 and <= 1.0
                ? FormulaValue.FromError(FormulaValue.NumError)
                : FormulaValue.FromNumber(0.5 * Math.Log((x + 1.0) / (x - 1.0))));
    }
}
