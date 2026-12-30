using System;

namespace Morion.Document;

/// <summary>
/// ECMA-376 measurement unit conversion helpers (EMU, twips, half-points, hundredth-points, eighth-points).
/// </summary>
public static class OoxmlUnits
{
    /// <summary>Represents the emus per inch constant or field.</summary>
    public const long EmusPerInch = 914400L;
    /// <summary>Represents the emus per cm constant or field.</summary>
    public const long EmusPerCm = 360000L;
    /// <summary>Represents the emus per pt constant or field.</summary>
    public const long EmusPerPt = 12700L;
    /// <summary>Represents the emus per pixel96 dpi constant or field.</summary>
    public const long EmusPerPixel96Dpi = 9525L;
    /// <summary>Represents the twips per point constant or field.</summary>
    public const int TwipsPerPoint = 20;
    /// <summary>Represents the twips per inch constant or field.</summary>
    public const int TwipsPerInch = 1440;

    /// <summary>Performs the inches to emu operation.</summary>
    public static long InchesToEmu(double inches) => (long)Math.Round(inches * EmusPerInch);

    /// <summary>Performs the cm to emu operation.</summary>
    public static long CmToEmu(double centimeters) => (long)Math.Round(centimeters * EmusPerCm);

    /// <summary>Performs the points to emu operation.</summary>
    public static long PointsToEmu(double points) => (long)Math.Round(points * EmusPerPt);

    /// <summary>Performs the pixels to emu operation.</summary>
    public static long PixelsToEmu(double pixels, double dpi = 96.0)
    {
        if (!double.IsFinite(dpi) || dpi <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi), "DPI must be finite and positive.");
        }

        return (long)Math.Round(pixels / dpi * EmusPerInch);
    }

    /// <summary>Performs the inches to twips operation.</summary>
    public static int InchesToTwips(double inches) => (int)Math.Round(inches * TwipsPerInch);

    /// <summary>Performs the cm to twips operation.</summary>
    public static int CmToTwips(double centimeters) => (int)Math.Round(centimeters / 2.54 * TwipsPerInch);

    /// <summary>Performs the points to twips operation.</summary>
    public static int PointsToTwips(double points) => (int)Math.Round(points * TwipsPerPoint);

    /// <summary>Performs the points to half points operation.</summary>
    public static int PointsToHalfPoints(double points) => (int)Math.Round(points * 2.0);

    /// <summary>Performs the points to hundredth points operation.</summary>
    public static int PointsToHundredthPoints(double points) => (int)Math.Round(points * 100.0);

    /// <summary>Performs the points to eighth points operation.</summary>
    public static int PointsToEighthPoints(double points) => (int)Math.Round(points * 8.0);
}
