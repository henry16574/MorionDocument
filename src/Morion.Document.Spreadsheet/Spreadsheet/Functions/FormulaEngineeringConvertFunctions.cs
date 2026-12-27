using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Implements the Excel <c>CONVERT</c> engineering unit conversion function across all standard unit families
/// (mass, distance, time, pressure, force, energy, power, magnetism, temperature, volume, area, information, speed)
/// with full SI decimal (<c>Y</c>..<c>y</c>) and binary (<c>Ki</c>/<c>ki</c>..<c>Yi</c>) prefix support.
/// </summary>
internal static class FormulaEngineeringConvertFunctions
{
    private enum UnitFamily
    {
        Mass,
        Distance,
        Time,
        Pressure,
        Force,
        Energy,
        Power,
        Magnetism,
        Temperature,
        Volume,
        Area,
        Information,
        Speed
    }

    private enum TempScale
    {
        None = 0,
        Kelvin = 1,
        Celsius = 2,
        Fahrenheit = 3,
        Rankine = 4,
        Reaumur = 5
    }

    private readonly record struct UnitDef(
        UnitFamily Family,
        double ToBaseFactor,
        bool AllowSi = false,
        bool AllowBinary = false,
        int PrefixPower = 1,
        TempScale Temp = TempScale.None);

    private static readonly FrozenDictionary<string, UnitDef> Units = BuildUnits();
    private static readonly (string Prefix, double Factor)[] SiPrefixes = BuildSiPrefixes();
    private static readonly (string Prefix, double Factor)[] BinaryPrefixes = BuildBinaryPrefixes();

    public static void Register(Dictionary<string, SpreadsheetFormulaEvaluator.FormulaFunction> map)
    {
        map["CONVERT"] = FnConvert;
    }

    private static FormulaValue FnConvert(EvalContext ctx, string sheet, IReadOnlyList<FormulaExpression> args)
    {
        if (args.Count != 3) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaValue vNum = ctx.Eval(args[0], sheet);
        FormulaValue vFrom = ctx.Eval(args[1], sheet);
        FormulaValue vTo = ctx.Eval(args[2], sheet);

        if (vFrom.IsError) return vFrom;
        if (vTo.IsError) return vTo;
        if (vFrom.Kind != FormulaValueKind.Text || vTo.Kind != FormulaValueKind.Text)
            return FormulaValue.FromError(FormulaValue.ValueError);

        string fromUnit = vFrom.TextValue;
        string toUnit = vTo.TextValue;
        if (!TryResolveUnit(fromUnit, out UnitFamily fromFam, out double fromFactor, out TempScale fromTemp) ||
            !TryResolveUnit(toUnit, out UnitFamily toFam, out double toFactor, out TempScale toTemp) ||
            fromFam != toFam)
        {
            return FormulaValue.FromError(FormulaValue.NotAvailableError);
        }

        return SpreadsheetFormulaEvaluator.BroadcastUnary(vNum, item =>
        {
            if (item.IsError) return item;
            if (!FormulaEngineeringBaseBitFunctions.TryReadEngineeringNumber(item, out double num, out string? nErr))
                return FormulaValue.FromError(nErr!);

            if (fromFam == UnitFamily.Temperature)
            {
                double kelvin = ToKelvin(num, fromTemp, fromFactor);
                return FormulaValue.FromNumber(FromKelvin(kelvin, toTemp, toFactor));
            }

            return FormulaValue.FromNumber(num * fromFactor / toFactor);
        }, ctx.Options.MaxArrayElements);
    }

    private static double ToKelvin(double val, TempScale scale, double factor) => scale switch
    {
        TempScale.Kelvin => val * factor,
        TempScale.Celsius => val + 273.15,
        TempScale.Fahrenheit => ((val - 32.0) * (5.0 / 9.0)) + 273.15,
        TempScale.Rankine => val * (5.0 / 9.0),
        TempScale.Reaumur => (val * 1.25) + 273.15,
        _ => double.NaN
    };

    private static double FromKelvin(double kelvin, TempScale scale, double factor) => scale switch
    {
        TempScale.Kelvin => kelvin / factor,
        TempScale.Celsius => kelvin - 273.15,
        TempScale.Fahrenheit => ((kelvin - 273.15) * (9.0 / 5.0)) + 32.0,
        TempScale.Rankine => kelvin * (9.0 / 5.0),
        TempScale.Reaumur => (kelvin - 273.15) * 0.8,
        _ => double.NaN
    };

    private static bool TryResolveUnit(
        string token,
        out UnitFamily family,
        out double factor,
        out TempScale temp)
    {
        family = default;
        factor = 1.0;
        temp = TempScale.None;
        if (string.IsNullOrEmpty(token)) return false;

        if (Units.TryGetValue(token, out UnitDef direct))
        {
            family = direct.Family;
            factor = direct.ToBaseFactor;
            temp = direct.Temp;
            return true;
        }

        for (int i = 0; i < BinaryPrefixes.Length; i++)
        {
            string p = BinaryPrefixes[i].Prefix;
            if (token.Length > p.Length && token.StartsWith(p, StringComparison.Ordinal))
            {
                string rest = token[p.Length..];
                if (Units.TryGetValue(rest, out UnitDef def) && def.AllowBinary)
                {
                    family = def.Family;
                    factor = def.ToBaseFactor * BinaryPrefixes[i].Factor;
                    temp = def.Temp;
                    return true;
                }
            }
        }

        for (int i = 0; i < SiPrefixes.Length; i++)
        {
            string p = SiPrefixes[i].Prefix;
            if (token.Length > p.Length && token.StartsWith(p, StringComparison.Ordinal))
            {
                string rest = token[p.Length..];
                if (Units.TryGetValue(rest, out UnitDef def) && def.AllowSi)
                {
                    double pFactor = def.PrefixPower switch
                    {
                        2 => SiPrefixes[i].Factor * SiPrefixes[i].Factor,
                        3 => SiPrefixes[i].Factor * SiPrefixes[i].Factor * SiPrefixes[i].Factor,
                        _ => SiPrefixes[i].Factor
                    };
                    family = def.Family;
                    factor = def.ToBaseFactor * pFactor;
                    temp = def.Temp;
                    return true;
                }
            }
        }

        return false;
    }

    private static (string Prefix, double Factor)[] BuildSiPrefixes() =>
    [
        ("da", 1e1),
        ("Y", 1e24), ("Z", 1e21), ("E", 1e18), ("P", 1e15), ("T", 1e12),
        ("G", 1e9), ("M", 1e6), ("k", 1e3), ("h", 1e2), ("e", 1e1),
        ("d", 1e-1), ("c", 1e-2), ("m", 1e-3), ("u", 1e-6), ("n", 1e-9),
        ("p", 1e-12), ("f", 1e-15), ("a", 1e-18), ("z", 1e-21), ("y", 1e-24)
    ];

    private static (string Prefix, double Factor)[] BuildBinaryPrefixes() =>
    [
        ("Yi", 1208925819614629174706176.0), // 2^80
        ("Zi", 1180591620717411303424.0),    // 2^70
        ("Ei", 1152921504606846976.0),       // 2^60
        ("Pi", 1125899906842624.0),          // 2^50
        ("Ti", 1099511627776.0),             // 2^40
        ("Gi", 1073741824.0),                // 2^30
        ("Mi", 1048576.0),                   // 2^20
        ("Ki", 1024.0),                      // 2^10
        ("ki", 1024.0)                       // Excel lowercase alias for 2^10
    ];

    private static FrozenDictionary<string, UnitDef> BuildUnits()
    {
        var d = new Dictionary<string, UnitDef>(StringComparer.Ordinal)
        {
            // Weight and Mass (base: gram)
            ["g"] = new(UnitFamily.Mass, 1.0, AllowSi: true),
            ["sg"] = new(UnitFamily.Mass, 14593.90293720636),
            ["lbm"] = new(UnitFamily.Mass, 453.59237),
            ["u"] = new(UnitFamily.Mass, 1.66053906660e-24, AllowSi: true),
            ["ozm"] = new(UnitFamily.Mass, 28.349523125),
            ["grain"] = new(UnitFamily.Mass, 0.06479891),
            ["cwt"] = new(UnitFamily.Mass, 45359.237),
            ["shweight"] = new(UnitFamily.Mass, 45359.237),
            ["uk_cwt"] = new(UnitFamily.Mass, 50802.34544),
            ["lcwt"] = new(UnitFamily.Mass, 50802.34544),
            ["hweight"] = new(UnitFamily.Mass, 50802.34544),
            ["stone"] = new(UnitFamily.Mass, 6350.29318),
            ["ton"] = new(UnitFamily.Mass, 907184.74),
            ["uk_ton"] = new(UnitFamily.Mass, 1016046.9088),
            ["LTON"] = new(UnitFamily.Mass, 1016046.9088),
            ["brton"] = new(UnitFamily.Mass, 1016046.9088),

            // Distance (base: meter)
            ["m"] = new(UnitFamily.Distance, 1.0, AllowSi: true),
            ["mi"] = new(UnitFamily.Distance, 1609.344),
            ["Nmi"] = new(UnitFamily.Distance, 1852.0),
            ["in"] = new(UnitFamily.Distance, 0.0254),
            ["ft"] = new(UnitFamily.Distance, 0.3048),
            ["yd"] = new(UnitFamily.Distance, 0.9144),
            ["ang"] = new(UnitFamily.Distance, 1e-10, AllowSi: true),
            ["ell"] = new(UnitFamily.Distance, 1.143),
            ["ly"] = new(UnitFamily.Distance, 9.4607304725808e15, AllowSi: true),
            ["parsec"] = new(UnitFamily.Distance, 3.0856775814913673e16, AllowSi: true),
            ["pc"] = new(UnitFamily.Distance, 3.0856775814913673e16, AllowSi: true),
            ["Picapt"] = new(UnitFamily.Distance, 0.0254 / 72.0),
            ["Pica"] = new(UnitFamily.Distance, 0.0254 / 72.0),
            ["pica"] = new(UnitFamily.Distance, 0.0254 / 6.0),
            ["survey_mi"] = new(UnitFamily.Distance, 1609.3472186944373),

            // Time (base: second)
            ["yr"] = new(UnitFamily.Time, 365.25 * 86400.0),
            ["day"] = new(UnitFamily.Time, 86400.0),
            ["d"] = new(UnitFamily.Time, 86400.0),
            ["hr"] = new(UnitFamily.Time, 3600.0),
            ["mn"] = new(UnitFamily.Time, 60.0),
            ["min"] = new(UnitFamily.Time, 60.0),
            ["sec"] = new(UnitFamily.Time, 1.0, AllowSi: true),
            ["s"] = new(UnitFamily.Time, 1.0, AllowSi: true),

            // Pressure (base: Pascal)
            ["Pa"] = new(UnitFamily.Pressure, 1.0, AllowSi: true),
            ["p"] = new(UnitFamily.Pressure, 1.0, AllowSi: true),
            ["atm"] = new(UnitFamily.Pressure, 101325.0, AllowSi: true),
            ["at"] = new(UnitFamily.Pressure, 101325.0, AllowSi: true),
            ["mmHg"] = new(UnitFamily.Pressure, 133.322387415, AllowSi: true),
            ["psi"] = new(UnitFamily.Pressure, 6894.757293168361),
            ["Torr"] = new(UnitFamily.Pressure, 101325.0 / 760.0),

            // Force (base: Newton)
            ["N"] = new(UnitFamily.Force, 1.0, AllowSi: true),
            ["dyn"] = new(UnitFamily.Force, 1e-5, AllowSi: true),
            ["dy"] = new(UnitFamily.Force, 1e-5, AllowSi: true),
            ["lbf"] = new(UnitFamily.Force, 4.4482216152605),
            ["pond"] = new(UnitFamily.Force, 0.00980665, AllowSi: true),

            // Energy (base: Joule)
            ["J"] = new(UnitFamily.Energy, 1.0, AllowSi: true),
            ["e"] = new(UnitFamily.Energy, 1e-7, AllowSi: true),
            ["c"] = new(UnitFamily.Energy, 4.184, AllowSi: true),
            ["cal"] = new(UnitFamily.Energy, 4.1868, AllowSi: true),
            ["eV"] = new(UnitFamily.Energy, 1.602176634e-19, AllowSi: true),
            ["ev"] = new(UnitFamily.Energy, 1.602176634e-19, AllowSi: true),
            ["HPh"] = new(UnitFamily.Energy, 2684519.5376961727),
            ["hh"] = new(UnitFamily.Energy, 2684519.5376961727),
            ["Wh"] = new(UnitFamily.Energy, 3600.0, AllowSi: true),
            ["wh"] = new(UnitFamily.Energy, 3600.0, AllowSi: true),
            ["flb"] = new(UnitFamily.Energy, 1.3558179483314004),
            ["BTU"] = new(UnitFamily.Energy, 1055.05585262),
            ["btu"] = new(UnitFamily.Energy, 1055.05585262),

            // Power (base: Watt)
            ["HP"] = new(UnitFamily.Power, 745.69987158227022),
            ["h"] = new(UnitFamily.Power, 745.69987158227022),
            ["PS"] = new(UnitFamily.Power, 735.49875),
            ["W"] = new(UnitFamily.Power, 1.0, AllowSi: true),
            ["w"] = new(UnitFamily.Power, 1.0, AllowSi: true),

            // Magnetism (base: Tesla)
            ["T"] = new(UnitFamily.Magnetism, 1.0, AllowSi: true),
            ["ga"] = new(UnitFamily.Magnetism, 1e-4, AllowSi: true),

            // Temperature (special affine conversion via Kelvin)
            ["C"] = new(UnitFamily.Temperature, 1.0, Temp: TempScale.Celsius),
            ["cel"] = new(UnitFamily.Temperature, 1.0, Temp: TempScale.Celsius),
            ["F"] = new(UnitFamily.Temperature, 1.0, Temp: TempScale.Fahrenheit),
            ["fah"] = new(UnitFamily.Temperature, 1.0, Temp: TempScale.Fahrenheit),
            ["K"] = new(UnitFamily.Temperature, 1.0, AllowSi: true, Temp: TempScale.Kelvin),
            ["kel"] = new(UnitFamily.Temperature, 1.0, AllowSi: true, Temp: TempScale.Kelvin),
            ["Rank"] = new(UnitFamily.Temperature, 1.0, Temp: TempScale.Rankine),
            ["Reau"] = new(UnitFamily.Temperature, 1.0, Temp: TempScale.Reaumur),

            // Volume (base: liter = 0.001 m^3)
            ["tsp"] = new(UnitFamily.Volume, 0.00492892159375),
            ["tspm"] = new(UnitFamily.Volume, 0.005),
            ["tbs"] = new(UnitFamily.Volume, 0.01478676478125),
            ["oz"] = new(UnitFamily.Volume, 0.0295735295625),
            ["cup"] = new(UnitFamily.Volume, 0.2365882365),
            ["pt"] = new(UnitFamily.Volume, 0.473176473),
            ["us_pt"] = new(UnitFamily.Volume, 0.473176473),
            ["uk_pt"] = new(UnitFamily.Volume, 0.56826125),
            ["qt"] = new(UnitFamily.Volume, 0.946352946),
            ["uk_qt"] = new(UnitFamily.Volume, 1.1365225),
            ["gal"] = new(UnitFamily.Volume, 3.785411784),
            ["uk_gal"] = new(UnitFamily.Volume, 4.54609),
            ["l"] = new(UnitFamily.Volume, 1.0, AllowSi: true),
            ["L"] = new(UnitFamily.Volume, 1.0, AllowSi: true),
            ["lt"] = new(UnitFamily.Volume, 1.0, AllowSi: true),
            ["ang3"] = new(UnitFamily.Volume, 1e-27),
            ["ang^3"] = new(UnitFamily.Volume, 1e-27),
            ["barrel"] = new(UnitFamily.Volume, 158.987294928),
            ["bushel"] = new(UnitFamily.Volume, 35.23907016688),
            ["ft3"] = new(UnitFamily.Volume, 28.316846592),
            ["ft^3"] = new(UnitFamily.Volume, 28.316846592),
            ["in3"] = new(UnitFamily.Volume, 0.016387064),
            ["in^3"] = new(UnitFamily.Volume, 0.016387064),
            ["ly3"] = new(UnitFamily.Volume, 8.46786664623715e50),
            ["ly^3"] = new(UnitFamily.Volume, 8.46786664623715e50),
            ["m3"] = new(UnitFamily.Volume, 1000.0, AllowSi: true, PrefixPower: 3),
            ["m^3"] = new(UnitFamily.Volume, 1000.0, AllowSi: true, PrefixPower: 3),
            ["mi3"] = new(UnitFamily.Volume, 4.1681818254405796e12),
            ["mi^3"] = new(UnitFamily.Volume, 4.1681818254405796e12),
            ["yd3"] = new(UnitFamily.Volume, 764.554857984),
            ["yd^3"] = new(UnitFamily.Volume, 764.554857984),
            ["Nmi3"] = new(UnitFamily.Volume, 6.352182208e12),
            ["Nmi^3"] = new(UnitFamily.Volume, 6.352182208e12),
            ["Picapt3"] = new(UnitFamily.Volume, 0.016387064 / 373248.0),
            ["Picapt^3"] = new(UnitFamily.Volume, 0.016387064 / 373248.0),
            ["Pica3"] = new(UnitFamily.Volume, 0.016387064 / 373248.0),
            ["Pica^3"] = new(UnitFamily.Volume, 0.016387064 / 373248.0),
            ["GRT"] = new(UnitFamily.Volume, 2831.6846592),
            ["regton"] = new(UnitFamily.Volume, 2831.6846592),
            ["MTON"] = new(UnitFamily.Volume, 1132.67386368),

            // Area (base: square meter)
            ["uk_acre"] = new(UnitFamily.Area, 4046.8564224),
            ["us_acre"] = new(UnitFamily.Area, 4046.872609874252),
            ["ang2"] = new(UnitFamily.Area, 1e-20),
            ["ang^2"] = new(UnitFamily.Area, 1e-20),
            ["ar"] = new(UnitFamily.Area, 100.0, AllowSi: true),
            ["ft2"] = new(UnitFamily.Area, 0.09290304),
            ["ft^2"] = new(UnitFamily.Area, 0.09290304),
            ["ha"] = new(UnitFamily.Area, 10000.0, AllowSi: true),
            ["in2"] = new(UnitFamily.Area, 0.00064516),
            ["in^2"] = new(UnitFamily.Area, 0.00064516),
            ["ly2"] = new(UnitFamily.Area, 8.950542107481893e31),
            ["ly^2"] = new(UnitFamily.Area, 8.950542107481893e31),
            ["m2"] = new(UnitFamily.Area, 1.0, AllowSi: true, PrefixPower: 2),
            ["m^2"] = new(UnitFamily.Area, 1.0, AllowSi: true, PrefixPower: 2),
            ["Morgen"] = new(UnitFamily.Area, 2500.0),
            ["mi2"] = new(UnitFamily.Area, 2589988.110336),
            ["mi^2"] = new(UnitFamily.Area, 2589988.110336),
            ["Nmi2"] = new(UnitFamily.Area, 3429904.0),
            ["Nmi^2"] = new(UnitFamily.Area, 3429904.0),
            ["Picapt2"] = new(UnitFamily.Area, 0.00064516 / 5184.0),
            ["Picapt^2"] = new(UnitFamily.Area, 0.00064516 / 5184.0),
            ["Pica2"] = new(UnitFamily.Area, 0.00064516 / 5184.0),
            ["Pica^2"] = new(UnitFamily.Area, 0.00064516 / 5184.0),
            ["yd2"] = new(UnitFamily.Area, 0.83612736),
            ["yd^2"] = new(UnitFamily.Area, 0.83612736),

            // Information (base: bit)
            ["bit"] = new(UnitFamily.Information, 1.0, AllowSi: true, AllowBinary: true),
            ["byte"] = new(UnitFamily.Information, 8.0, AllowSi: true, AllowBinary: true),

            // Speed (base: m/s)
            ["admkn"] = new(UnitFamily.Speed, 1853.184 / 3600.0),
            ["kn"] = new(UnitFamily.Speed, 1852.0 / 3600.0),
            ["m/h"] = new(UnitFamily.Speed, 1.0 / 3600.0, AllowSi: true),
            ["m/hr"] = new(UnitFamily.Speed, 1.0 / 3600.0, AllowSi: true),
            ["m/s"] = new(UnitFamily.Speed, 1.0, AllowSi: true),
            ["m/sec"] = new(UnitFamily.Speed, 1.0, AllowSi: true),
            ["mph"] = new(UnitFamily.Speed, 1609.344 / 3600.0)
        };

        return d.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
