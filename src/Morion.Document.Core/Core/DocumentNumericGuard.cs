using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Morion.Document;

/// <summary>
/// IEEE-754 finite floating-point precondition guards preventing <see cref="double.NaN"/>,
/// <see cref="double.PositiveInfinity"/>, and <see cref="double.NegativeInfinity"/> from bypassing
/// standard sign or relational bounds checks.
/// </summary>
public static class DocumentNumericGuard
{
    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is <c>NaN</c> or <c>±Infinity</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNotFinite(
        double value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value))
        {
            ThrowNotFinite(value, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is <c>NaN</c> or <c>±Infinity</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNotFinite(
        float value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!float.IsFinite(value))
        {
            ThrowNotFinite(value, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&lt;= 0</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNegativeOrZero(
        double value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value > 0.0))
        {
            ThrowMustBeFinitePositive(value, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&lt;= 0</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNegativeOrZero(
        float value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!float.IsFinite(value) || !(value > 0f))
        {
            ThrowMustBeFinitePositive(value, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&lt; 0</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNegative(
        double value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value >= 0.0))
        {
            ThrowMustBeFiniteNonNegative(value, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&lt; 0</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNegative(
        float value,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!float.IsFinite(value) || !(value >= 0f))
        {
            ThrowMustBeFiniteNonNegative(value, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&lt; other</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfLessThan(
        double value,
        double other,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value >= other))
        {
            ThrowMustBeGreaterOrEqual(value, other, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&lt;= other</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfLessThanOrEqual(
        double value,
        double other,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value > other))
        {
            ThrowMustBeGreater(value, other, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&gt; other</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfGreaterThan(
        double value,
        double other,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value <= other))
        {
            ThrowMustBeLessOrEqual(value, other, paramName);
        }
    }

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="value"/> is not finite or <c>&gt;= other</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfGreaterThanOrEqual(
        double value,
        double other,
        [CallerArgumentExpression(nameof(value))] string? paramName = null)
    {
        if (!double.IsFinite(value) || !(value < other))
        {
            ThrowMustBeLess(value, other, paramName);
        }
    }

    [Obsolete("Use ArgumentOutOfRangeException for integral types.", error: true)]
    internal static void ThrowIfNegativeOrZero(int value, string? paramName = null) => throw new NotSupportedException();

    [Obsolete("Use ArgumentOutOfRangeException for integral types.", error: true)]
    internal static void ThrowIfNegative(int value, string? paramName = null) => throw new NotSupportedException();

    [Obsolete("Use ArgumentOutOfRangeException for integral types.", error: true)]
    internal static void ThrowIfLessThan(int value, int other, string? paramName = null) => throw new NotSupportedException();

    [Obsolete("Use ArgumentOutOfRangeException for integral types.", error: true)]
    internal static void ThrowIfLessThanOrEqual(int value, int other, string? paramName = null) => throw new NotSupportedException();

    [Obsolete("Use ArgumentOutOfRangeException for integral types.", error: true)]
    internal static void ThrowIfGreaterThan(int value, int other, string? paramName = null) => throw new NotSupportedException();

    [Obsolete("Use ArgumentOutOfRangeException for integral types.", error: true)]
    internal static void ThrowIfGreaterThanOrEqual(int value, int other, string? paramName = null) => throw new NotSupportedException();

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowNotFinite(double value, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, $"{paramName ?? "Value"} ('{value}') must be a finite number.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowMustBeFinitePositive(double value, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, $"{paramName ?? "Value"} ('{value}') must be a finite positive value.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowMustBeFiniteNonNegative(double value, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, $"{paramName ?? "Value"} ('{value}') must be a finite non-negative value.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowMustBeGreaterOrEqual(double value, double other, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, $"{paramName ?? "Value"} ('{value}') must be a finite value greater than or equal to '{other}'.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowMustBeGreater(double value, double other, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, $"{paramName ?? "Value"} ('{value}') must be a finite value greater than '{other}'.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowMustBeLessOrEqual(double value, double other, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, $"{paramName ?? "Value"} ('{value}') must be a finite value less than or equal to '{other}'.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowMustBeLess(double value, double other, string? paramName) =>
        throw new ArgumentOutOfRangeException(paramName, value, $"{paramName ?? "Value"} ('{value}') must be a finite value less than '{other}'.");
}
