using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Morion.Document;

/// <summary>
/// Immutable ISO/IEC 29500 (ECMA-376) password protection hash bundle suitable for
/// Word <c>w:documentProtection</c> and Excel <c>sheetProtection</c>/<c>workbookProtection</c> attributes.
/// </summary>
public readonly record struct OoxmlProtectionHash
{
    /// <summary>Initializes a protection hash record.</summary>
    public OoxmlProtectionHash(string algorithmName, string hashValue, string saltValue, int spinCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(algorithmName);
        ArgumentException.ThrowIfNullOrWhiteSpace(hashValue);
        ArgumentException.ThrowIfNullOrWhiteSpace(saltValue);
        if (spinCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(spinCount), spinCount, "Spin count must be non-negative.");
        }

        AlgorithmName = algorithmName;
        HashValue = hashValue;
        SaltValue = saltValue;
        SpinCount = spinCount;
    }

    /// <summary>Gets the hash algorithm name (e.g., <c>SHA-512</c>).</summary>
    public string AlgorithmName { get; }

    /// <summary>Gets the Base64-encoded iterative password hash.</summary>
    public string HashValue { get; }

    /// <summary>Gets the Base64-encoded cryptographic salt.</summary>
    public string SaltValue { get; }

    /// <summary>Gets the hash iteration spin count (default <c>100000</c>).</summary>
    public int SpinCount { get; }

    /// <summary>Gets the WordprocessingML <c>w:cryptAlgorithmSid</c> identifier for <see cref="AlgorithmName"/>.</summary>
    public int WordCryptAlgorithmSid => OoxmlProtectionCrypto.GetWordCryptAlgorithmSid(AlgorithmName);
}

/// <summary>
/// Pure-BCL implementation of ISO/IEC 29500 (ECMA-376 Part 1 §17.15.1.29 &amp; §18.3.1.85) Agile password protection hashing
/// and legacy ECMA-376 16-bit XOR password verifier computation.
/// </summary>
public static class OoxmlProtectionCrypto
{
    /// <summary>Default ECMA-376 Agile hash algorithm name (<c>SHA-512</c>).</summary>
    public const string DefaultAlgorithmName = "SHA-512";

    /// <summary>Default ECMA-376 spin iteration count (<c>100000</c>).</summary>
    public const int DefaultSpinCount = 100_000;

    /// <summary>Default cryptographic salt length in bytes (<c>16</c>).</summary>
    public const int DefaultSaltByteLength = 16;

    /// <summary>Maximum permitted spin count to guard against denial-of-service on untrusted files (<c>10_000_000</c>).</summary>
    public const int MaxSpinCount = 10_000_000;

    private const int Sha256HashBytes = 32;
    private const int Sha384HashBytes = 48;
    private const int Sha512HashBytes = 64;

    /// <summary>
    /// Computes an ISO/IEC 29500 Agile protection hash using iterative <c>H_{i+1} = Hash(H_i || LE32(i))</c>
    /// starting from <c>H_0 = Hash(salt || UTF16LE(password))</c>.
    /// </summary>
    /// <param name="password">Cleartext protection password.</param>
    /// <param name="spinCount">Number of hash iterations (default <see cref="DefaultSpinCount"/>).</param>
    /// <param name="salt">Optional explicit salt bytes; when empty, 16 cryptographically random bytes are generated.</param>
    /// <param name="algorithmName">Hash algorithm (<c>SHA-512</c>, <c>SHA-384</c>, or <c>SHA-256</c>; default <c>SHA-512</c>).</param>
    /// <returns>The computed <see cref="OoxmlProtectionHash"/> containing Base64 hash and salt values.</returns>
    public static OoxmlProtectionHash ComputePasswordHash(
        string password,
        int spinCount = DefaultSpinCount,
        ReadOnlySpan<byte> salt = default,
        string algorithmName = DefaultAlgorithmName)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (spinCount < 0 || spinCount > MaxSpinCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(spinCount),
                spinCount,
                string.Create(CultureInfo.InvariantCulture, $"Spin count must be between 0 and {MaxSpinCount}."));
        }

        string canonicalAlgo = NormalizeAlgorithmName(algorithmName);
        int hashByteLen = GetHashByteLength(canonicalAlgo);

        Span<byte> generatedSalt = stackalloc byte[DefaultSaltByteLength];
        if (salt.IsEmpty)
        {
            RandomNumberGenerator.Fill(generatedSalt);
        }

        scoped ReadOnlySpan<byte> effectiveSalt = salt.IsEmpty ? generatedSalt : salt;

        Span<byte> hashBuffer = stackalloc byte[hashByteLen];
        try
        {
            ComputeAgileHashCore(password, effectiveSalt, spinCount, canonicalAlgo, hashBuffer);
            string hashBase64 = Convert.ToBase64String(hashBuffer);
            string saltBase64 = Convert.ToBase64String(effectiveSalt);
            return new OoxmlProtectionHash(canonicalAlgo, hashBase64, saltBase64, spinCount);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(hashBuffer);
            CryptographicOperations.ZeroMemory(generatedSalt);
        }
    }

    /// <summary>
    /// Verifies a cleartext password against an <see cref="OoxmlProtectionHash"/> in constant time.
    /// </summary>
    public static bool VerifyPasswordHash(string password, OoxmlProtectionHash expected) =>
        VerifyPasswordHash(password, expected.HashValue, expected.SaltValue, expected.SpinCount, expected.AlgorithmName);

    /// <summary>
    /// Verifies a cleartext password against Base64-encoded ECMA-376 protection hash parameters in constant time.
    /// </summary>
    public static bool VerifyPasswordHash(
        string password,
        string hashValueBase64,
        string saltValueBase64,
        int spinCount,
        string algorithmName = DefaultAlgorithmName)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (string.IsNullOrWhiteSpace(hashValueBase64) ||
            string.IsNullOrWhiteSpace(saltValueBase64) ||
            spinCount < 0 ||
            spinCount > MaxSpinCount)
        {
            return false;
        }

        if (!TryNormalizeAlgorithmName(algorithmName, out string canonicalAlgo))
        {
            return false;
        }

        int hashByteLen = GetHashByteLength(canonicalAlgo);
        byte[] expectedHash;
        byte[] saltBytes;
        try
        {
            expectedHash = Convert.FromBase64String(hashValueBase64.Trim());
            saltBytes = Convert.FromBase64String(saltValueBase64.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        if (expectedHash.Length != hashByteLen || saltBytes.Length == 0)
        {
            return false;
        }

        Span<byte> computed = stackalloc byte[hashByteLen];
        try
        {
            ComputeAgileHashCore(password, saltBytes, spinCount, canonicalAlgo, computed);
            return CryptographicOperations.FixedTimeEquals(expectedHash, computed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(computed);
        }
    }

    /// <summary>
    /// Computes the legacy ECMA-376 16-bit XOR password verifier formatted as 4 uppercase hexadecimal characters
    /// (e.g., <c>"password"</c> produces <c>"83AF"</c>).
    /// </summary>
    public static string ComputeLegacyXorHash(string password) =>
        ComputeLegacyXorVerifier(password).ToString("X4", CultureInfo.InvariantCulture);

    /// <summary>
    /// Computes the raw 16-bit legacy ECMA-376 XOR password verifier value.
    /// </summary>
    public static ushort ComputeLegacyXorVerifier(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        int maxBytes = Encoding.UTF8.GetMaxByteCount(password.Length);
        byte[]? rented = null;
        Span<byte> bytes = maxBytes <= 256
            ? stackalloc byte[maxBytes]
            : (rented = ArrayPool<byte>.Shared.Rent(maxBytes));

        try
        {
            int len = Encoding.UTF8.GetBytes(password.AsSpan(), bytes);
            ushort hash = 0;
            for (int i = len - 1; i >= 0; i--)
            {
                hash = (ushort)(((hash >> 14) & 0x0001) | ((hash << 1) & 0x7FFF));
                hash ^= bytes[i];
            }

            hash = (ushort)(((hash >> 14) & 0x0001) | ((hash << 1) & 0x7FFF));
            hash ^= (ushort)len;
            hash ^= 0xCE4B;
            return hash;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>
    /// Maps an ISO/IEC 29500 hash algorithm name to its WordprocessingML <c>w:cryptAlgorithmSid</c> numeric identifier.
    /// </summary>
    public static int GetWordCryptAlgorithmSid(string algorithmName) =>
        NormalizeAlgorithmName(algorithmName) switch
        {
            "SHA-256" => 12,
            "SHA-384" => 13,
            "SHA-512" => 14,
            _ => throw new NotSupportedException($"Unsupported protection hash algorithm '{algorithmName}'.")
        };

    private static void ComputeAgileHashCore(
        string password,
        ReadOnlySpan<byte> salt,
        int spinCount,
        string canonicalAlgo,
        Span<byte> destination)
    {
        int hashLen = destination.Length;
        int passwordByteLen = Encoding.Unicode.GetByteCount(password);
        int initialLen = checked(salt.Length + passwordByteLen);

        byte[]? rentedInitial = null;
        Span<byte> initialInput = initialLen <= 512
            ? stackalloc byte[initialLen]
            : (rentedInitial = ArrayPool<byte>.Shared.Rent(initialLen)).AsSpan(0, initialLen);

        Span<byte> iterInput = stackalloc byte[hashLen + 4];
        Span<byte> iterOutput = stackalloc byte[hashLen];

        try
        {
            salt.CopyTo(initialInput);
            Encoding.Unicode.GetBytes(password.AsSpan(), initialInput.Slice(salt.Length, passwordByteLen));

            ComputeOneHash(canonicalAlgo, initialInput, iterInput.Slice(0, hashLen));

            for (uint i = 0; i < (uint)spinCount; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(iterInput.Slice(hashLen, 4), i);
                ComputeOneHash(canonicalAlgo, iterInput, iterOutput);
                iterOutput.CopyTo(iterInput);
            }

            iterInput.Slice(0, hashLen).CopyTo(destination);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(initialInput);
            CryptographicOperations.ZeroMemory(iterInput);
            CryptographicOperations.ZeroMemory(iterOutput);
            if (rentedInitial is not null)
            {
                ArrayPool<byte>.Shared.Return(rentedInitial);
            }
        }
    }

    private static void ComputeOneHash(string canonicalAlgo, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        bool ok = canonicalAlgo switch
        {
            "SHA-512" => SHA512.TryHashData(source, destination, out _),
            "SHA-384" => SHA384.TryHashData(source, destination, out _),
            "SHA-256" => SHA256.TryHashData(source, destination, out _),
            _ => throw new NotSupportedException($"Unsupported protection hash algorithm '{canonicalAlgo}'.")
        };

        if (!ok)
        {
            throw new CryptographicException($"Hash buffer length mismatch for algorithm '{canonicalAlgo}'.");
        }
    }

    private static string NormalizeAlgorithmName(string algorithmName)
    {
        if (!TryNormalizeAlgorithmName(algorithmName, out string canonical))
        {
            throw new NotSupportedException(
                $"Unsupported ECMA-376 protection hash algorithm '{algorithmName}'. Supported algorithms: SHA-512, SHA-384, SHA-256.");
        }

        return canonical;
    }

    private static bool TryNormalizeAlgorithmName(string? algorithmName, out string canonical)
    {
        if (string.IsNullOrWhiteSpace(algorithmName))
        {
            canonical = string.Empty;
            return false;
        }

        ReadOnlySpan<char> trimmed = algorithmName.AsSpan().Trim();
        if (trimmed.Equals("SHA-512", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("SHA512", StringComparison.OrdinalIgnoreCase))
        {
            canonical = "SHA-512";
            return true;
        }

        if (trimmed.Equals("SHA-384", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("SHA384", StringComparison.OrdinalIgnoreCase))
        {
            canonical = "SHA-384";
            return true;
        }

        if (trimmed.Equals("SHA-256", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("SHA256", StringComparison.OrdinalIgnoreCase))
        {
            canonical = "SHA-256";
            return true;
        }

        canonical = string.Empty;
        return false;
    }

    private static int GetHashByteLength(string canonicalAlgo) => canonicalAlgo switch
    {
        "SHA-512" => Sha512HashBytes,
        "SHA-384" => Sha384HashBytes,
        "SHA-256" => Sha256HashBytes,
        _ => throw new NotSupportedException($"Unsupported protection hash algorithm '{canonicalAlgo}'.")
    };
}
