using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Exception thrown when an encrypted PDF cannot be decrypted with the provided password or uses an unsupported security revision.
/// </summary>
public sealed class PdfEncryptionException : IOException
{
    /// <summary>Initializes a new instance of <see cref="PdfEncryptionException"/>.</summary>
    public PdfEncryptionException() { }
    /// <summary>Initializes a new instance of <see cref="PdfEncryptionException"/>.</summary>
    public PdfEncryptionException(string message) : base(message) { }
    /// <summary>Initializes a new instance of <see cref="PdfEncryptionException"/>.</summary>
    public PdfEncryptionException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Primitive-only encryption dictionary parameters extracted from a PDF <c>/Encrypt</c> dictionary and trailer <c>/ID</c>.
/// </summary>
internal readonly record struct PdfEncryptParams(
    int Version,
    int Revision,
    int KeyLengthBits,
    byte[] OwnerEntry,
    byte[] UserEntry,
    byte[]? OwnerEncKey,
    byte[]? UserEncKey,
    int Permissions,
    byte[]? FirstFileId,
    bool EncryptMetadata,
    string StreamFilterMethod,
    string StringFilterMethod,
    byte[]? PermsEntry = null);

/// <summary>
/// Pure managed ISO 32000-1 &amp; ISO 32000-2 Standard Security Handler supporting
/// V=1..5, R=2..6 (RC4-40, RC4-128, AES-128-CBC /AESV2, AES-256-CBC /AESV3).
/// </summary>
internal sealed class PdfSecurityHandler
{
    private static readonly byte[] PasswordPadding =
    [
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A
    ];

    private static readonly byte[] AesSaltBytes = [(byte)'s', (byte)'A', (byte)'l', (byte)'T'];
    private static readonly byte[] ZeroIv16 = new byte[16];
    private static readonly byte[] DefaultDeterministicSalt32 =
    [
        0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x10,
        0x21, 0x32, 0x43, 0x54, 0x65, 0x76, 0x87, 0x98, 0xA9, 0xBA, 0xCB, 0xDC, 0xED, 0xFE, 0x0F, 0x1E
    ];

    private static readonly byte[] DefaultDeterministicIv16 =
    [
        0x4D, 0x6F, 0x72, 0x69, 0x6F, 0x6E, 0x50, 0x64, 0x66, 0x49, 0x76, 0x30, 0x31, 0x32, 0x33, 0x34
    ];

    private readonly byte[] _fileEncryptionKey;

    private PdfSecurityHandler(
        int version, int revision, int permissions, bool encryptMetadata, bool authenticatedAsOwner,
        string streamFilterMethod, string stringFilterMethod, byte[] fileEncryptionKey)
    {
        Version = version;
        Revision = revision;
        Permissions = permissions;
        EncryptMetadata = encryptMetadata;
        AuthenticatedAsOwner = authenticatedAsOwner;
        StreamFilterMethod = streamFilterMethod;
        StringFilterMethod = stringFilterMethod;
        _fileEncryptionKey = fileEncryptionKey;
    }

    public int Version { get; }
    public int Revision { get; }
    public int Permissions { get; }
    public bool EncryptMetadata { get; }
    public bool AuthenticatedAsOwner { get; }
    public string StreamFilterMethod { get; }
    public string StringFilterMethod { get; }

    public static PdfSecurityHandler Create(PdfEncryptParams parameters, string? password = null)
    {
        if (parameters.Version is < 1 or > 5)
            throw new PdfEncryptionException($"Unsupported PDF encryption version V={parameters.Version}.");
        if (parameters.Revision is < 2 or > 6)
            throw new PdfEncryptionException($"Unsupported PDF security handler revision R={parameters.Revision}.");

        string effectivePassword = password ?? string.Empty;
        string streamMethod = NormalizeMethod(parameters.StreamFilterMethod, parameters.Version, parameters.Revision);
        string stringMethod = NormalizeMethod(parameters.StringFilterMethod, parameters.Version, parameters.Revision);

        (byte[] fileKey, bool asOwner) = parameters.Revision is 5 or 6
            ? AuthenticateR5OrR6(parameters, effectivePassword)
            : AuthenticateR2ToR4(parameters, effectivePassword);

        return new PdfSecurityHandler(
            parameters.Version, parameters.Revision, parameters.Permissions,
            parameters.EncryptMetadata, asOwner, streamMethod, stringMethod, fileKey);
    }

    public byte[] DecryptString(byte[] data, int objectNumber, int generationNumber)
    {
        ArgumentNullException.ThrowIfNull(data);
        return DecryptBytes(data, objectNumber, generationNumber, StringFilterMethod);
    }

    public byte[] DecryptStream(byte[] data, int objectNumber, int generationNumber, bool isMetadataStream = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (isMetadataStream && !EncryptMetadata) return (byte[])data.Clone();
        return DecryptBytes(data, objectNumber, generationNumber, StreamFilterMethod);
    }

    public byte[] DecryptBytes(byte[] data, int objectNumber, int generationNumber, string? filterMethodOverride = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0) return [];

        string method = string.IsNullOrEmpty(filterMethodOverride)
            ? StreamFilterMethod
            : NormalizeMethod(filterMethodOverride, Version, Revision);

        if (method.Equals("None", StringComparison.OrdinalIgnoreCase)) return (byte[])data.Clone();
        if (method.Equals("AESV3", StringComparison.OrdinalIgnoreCase)) return DecryptAesCbc(_fileEncryptionKey, data);
        if (method.Equals("AESV2", StringComparison.OrdinalIgnoreCase))
            return DecryptAesCbc(ComputeObjectKey(_fileEncryptionKey, objectNumber, generationNumber, isAes: true), data);

        return PdfRc4Cipher.Transform(ComputeObjectKey(_fileEncryptionKey, objectNumber, generationNumber, isAes: false), data);
    }

    internal byte[] EncryptString(byte[] plain, int objectNumber, int generationNumber, ReadOnlySpan<byte> deterministicIv = default)
    {
        ArgumentNullException.ThrowIfNull(plain);
        return EncryptBytes(plain, objectNumber, generationNumber, StringFilterMethod, deterministicIv);
    }

    internal byte[] EncryptStream(byte[] plain, int objectNumber, int generationNumber, bool isMetadataStream = false, ReadOnlySpan<byte> deterministicIv = default)
    {
        ArgumentNullException.ThrowIfNull(plain);
        if (isMetadataStream && !EncryptMetadata) return (byte[])plain.Clone();
        return EncryptBytes(plain, objectNumber, generationNumber, StreamFilterMethod, deterministicIv);
    }

    internal byte[] EncryptBytes(byte[] plain, int objectNumber, int generationNumber, string? filterMethodOverride = null, ReadOnlySpan<byte> deterministicIv = default)
    {
        ArgumentNullException.ThrowIfNull(plain);
        if (plain.Length == 0) return [];

        string method = string.IsNullOrEmpty(filterMethodOverride)
            ? StreamFilterMethod
            : NormalizeMethod(filterMethodOverride, Version, Revision);

        if (method.Equals("None", StringComparison.OrdinalIgnoreCase)) return (byte[])plain.Clone();
        ReadOnlySpan<byte> iv = deterministicIv.Length == 16 ? deterministicIv : DefaultDeterministicIv16;
        if (method.Equals("AESV3", StringComparison.OrdinalIgnoreCase)) return EncryptAes256(_fileEncryptionKey, plain, iv);
        if (method.Equals("AESV2", StringComparison.OrdinalIgnoreCase))
            return EncryptAes128(ComputeObjectKey(_fileEncryptionKey, objectNumber, generationNumber, isAes: true), plain, iv);

        return EncryptRc4(ComputeObjectKey(_fileEncryptionKey, objectNumber, generationNumber, isAes: false), plain);
    }

    internal static byte[] EncryptRc4(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plain) => PdfRc4Cipher.Transform(key, plain);
    internal static byte[] EncryptAes128(ReadOnlySpan<byte> key16, ReadOnlySpan<byte> plain, ReadOnlySpan<byte> iv16) => EncryptAesCbcWithPrefixIv(key16, plain, iv16);
    internal static byte[] EncryptAes256(ReadOnlySpan<byte> key32, ReadOnlySpan<byte> plain, ReadOnlySpan<byte> iv16) => EncryptAesCbcWithPrefixIv(key32, plain, iv16);

    /// <summary>
    /// Creates production encryption dictionary parameters using CSPRNG file encryption key and salts.
    /// </summary>
    internal static PdfEncryptParams CreateEncryptParams(
        int version, int revision, int keyLengthBits, string userPassword, string ownerPassword,
        int permissions, byte[]? firstFileId, bool encryptMetadata,
        string streamFilterMethod, string stringFilterMethod,
        out byte[] fileEncryptionKey)
    {
        if (revision is 5 or 6)
        {
            byte[] userPwd = TruncateUtf8127(userPassword);
            byte[] ownerPwd = TruncateUtf8127(string.IsNullOrEmpty(ownerPassword) ? userPassword : ownerPassword);

            fileEncryptionKey = new byte[32];
            RandomNumberGenerator.Fill(fileEncryptionKey);

            Span<byte> uSalt = stackalloc byte[16];
            Span<byte> oSalt = stackalloc byte[16];
            RandomNumberGenerator.Fill(uSalt);
            RandomNumberGenerator.Fill(oSalt);

            byte[] uEntry = new byte[48];
            ComputeHashR5OrR6(userPwd, uSalt.Slice(0, 8), [], revision).CopyTo(uEntry, 0);
            uSalt.CopyTo(uEntry.AsSpan(32, 16));
            byte[] ueEntry = WrapKeyAes256ZeroIv(ComputeHashR5OrR6(userPwd, uSalt.Slice(8, 8), [], revision), fileEncryptionKey);

            byte[] oEntry = new byte[48];
            ComputeHashR5OrR6(ownerPwd, oSalt.Slice(0, 8), uEntry, revision).CopyTo(oEntry, 0);
            oSalt.CopyTo(oEntry.AsSpan(32, 16));
            byte[] oeEntry = WrapKeyAes256ZeroIv(ComputeHashR5OrR6(ownerPwd, oSalt.Slice(8, 8), uEntry, revision), fileEncryptionKey);

            byte[]? permsEntry = revision == 6
                ? ComputePermsEntryR6(fileEncryptionKey, permissions, encryptMetadata)
                : null;

            return new PdfEncryptParams(version, revision, 256, oEntry, uEntry, oeEntry, ueEntry,
                permissions, firstFileId, encryptMetadata, streamFilterMethod, stringFilterMethod, permsEntry);
        }

        int keyLenBytes = ResolveKeyLengthBytes(revision, keyLengthBits);
        byte[] paddedUser = PadPasswordR2ToR4(userPassword);
        byte[] paddedOwner = PadPasswordR2ToR4(string.IsNullOrEmpty(ownerPassword) ? userPassword : ownerPassword);
        byte[] ownerEntry = ComputeOwnerEntryR2ToR4(paddedOwner, paddedUser, revision, keyLenBytes);

        var temp = new PdfEncryptParams(version, revision, keyLenBytes * 8, ownerEntry, new byte[32],
            null, null, permissions, firstFileId, encryptMetadata, streamFilterMethod, stringFilterMethod);
        fileEncryptionKey = ComputeFileKeyR2ToR4(paddedUser, temp, keyLenBytes);
        return temp with { UserEntry = ComputeUserEntryR2ToR4(fileEncryptionKey, revision, firstFileId) };
    }

    internal static byte[] ComputePermsEntryR6(byte[] fileKey32, int permissions, bool encryptMetadata)
    {
        byte[] plain = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(plain.AsSpan(0, 4), permissions);
        plain[4] = 0xFF;
        plain[5] = 0xFF;
        plain[6] = 0xFF;
        plain[7] = 0xFF;
        plain[8] = (byte)(encryptMetadata ? 'T' : 'F');
        plain[9] = (byte)'a';
        plain[10] = (byte)'d';
        plain[11] = (byte)'b';
        RandomNumberGenerator.Fill(plain.AsSpan(12, 4));

        using var aes = Aes.Create();
        aes.Key = fileKey32;
        return aes.EncryptCbc(plain, ZeroIv16, PaddingMode.None);
    }

    /// <summary>
    /// Creates deterministic encryption dictionary parameters and file encryption key for unit tests and test fixtures.
    /// </summary>
    internal static PdfEncryptParams CreateTestEncryptParams(
        int version, int revision, int keyLengthBits, string userPassword, string ownerPassword,
        int permissions, byte[]? firstFileId, bool encryptMetadata,
        string streamFilterMethod, string stringFilterMethod,
        out byte[] fileEncryptionKey, ReadOnlySpan<byte> deterministicSalt32 = default)
    {
        ReadOnlySpan<byte> salt = deterministicSalt32.Length == 32 ? deterministicSalt32 : DefaultDeterministicSalt32;
        if (revision is 5 or 6)
        {
            byte[] userPwd = TruncateUtf8127(userPassword);
            byte[] ownerPwd = TruncateUtf8127(string.IsNullOrEmpty(ownerPassword) ? userPassword : ownerPassword);
            fileEncryptionKey = SHA256.HashData(ConcatBytes(salt, Encoding.UTF8.GetBytes("MorionPdfTestKey")));

            byte[] uEntry = new byte[48];
            ComputeHashR5OrR6(userPwd, salt.Slice(0, 8), [], revision).CopyTo(uEntry, 0);
            salt.Slice(0, 16).CopyTo(uEntry.AsSpan(32, 16));
            byte[] ueEntry = WrapKeyAes256ZeroIv(ComputeHashR5OrR6(userPwd, salt.Slice(8, 8), [], revision), fileEncryptionKey);

            byte[] oEntry = new byte[48];
            ComputeHashR5OrR6(ownerPwd, salt.Slice(16, 8), uEntry, revision).CopyTo(oEntry, 0);
            salt.Slice(16, 16).CopyTo(oEntry.AsSpan(32, 16));
            byte[] oeEntry = WrapKeyAes256ZeroIv(ComputeHashR5OrR6(ownerPwd, salt.Slice(24, 8), uEntry, revision), fileEncryptionKey);

            byte[]? permsEntry = revision == 6
                ? ComputePermsEntryR6(fileEncryptionKey, permissions, encryptMetadata)
                : null;

            return new PdfEncryptParams(version, revision, 256, oEntry, uEntry, oeEntry, ueEntry,
                permissions, firstFileId, encryptMetadata, streamFilterMethod, stringFilterMethod, permsEntry);
        }

        int keyLenBytes = ResolveKeyLengthBytes(revision, keyLengthBits);
        byte[] paddedUser = PadPasswordR2ToR4(userPassword);
        byte[] paddedOwner = PadPasswordR2ToR4(string.IsNullOrEmpty(ownerPassword) ? userPassword : ownerPassword);
        byte[] ownerEntry = ComputeOwnerEntryR2ToR4(paddedOwner, paddedUser, revision, keyLenBytes);

        var temp = new PdfEncryptParams(version, revision, keyLenBytes * 8, ownerEntry, new byte[32],
            null, null, permissions, firstFileId, encryptMetadata, streamFilterMethod, stringFilterMethod);
        fileEncryptionKey = ComputeFileKeyR2ToR4(paddedUser, temp, keyLenBytes);
        return temp with { UserEntry = ComputeUserEntryR2ToR4(fileEncryptionKey, revision, firstFileId) };
    }

    private static (byte[] FileKey, bool AsOwner) AuthenticateR2ToR4(PdfEncryptParams p, string password)
    {
        if (p.OwnerEntry is null || p.OwnerEntry.Length < 32 || p.UserEntry is null || p.UserEntry.Length < 32)
            throw new PdfEncryptionException("Invalid PDF /O or /U entry length for R=2..4 encryption.");

        int keyLenBytes = ResolveKeyLengthBytes(p.Revision, p.KeyLengthBits);
        byte[] paddedCandidate = PadPasswordR2ToR4(password);

        byte[] userKey = ComputeFileKeyR2ToR4(paddedCandidate, p, keyLenBytes);
        if (VerifyUserEntryR2ToR4(userKey, p.Revision, p.FirstFileId, p.UserEntry)) return (userKey, false);

        byte[] recoveredUser = RecoverUserPasswordFromOwnerR2ToR4(paddedCandidate, p.OwnerEntry, p.Revision, keyLenBytes);
        byte[] ownerDerivedKey = ComputeFileKeyR2ToR4(recoveredUser, p, keyLenBytes);
        if (VerifyUserEntryR2ToR4(ownerDerivedKey, p.Revision, p.FirstFileId, p.UserEntry)) return (ownerDerivedKey, true);

        throw new PdfEncryptionException("Invalid PDF password (failed R=2..4 user and owner authentication).");
    }

    private static (byte[] FileKey, bool AsOwner) AuthenticateR5OrR6(PdfEncryptParams p, string password)
    {
        if (p.UserEntry is null || p.UserEntry.Length < 48 || p.OwnerEntry is null || p.OwnerEntry.Length < 48)
            throw new PdfEncryptionException("Invalid PDF /U or /O entry length for R=5/6 encryption.");

        byte[] pwdBytes = TruncateUtf8127(password);
        ReadOnlySpan<byte> u48 = p.UserEntry.AsSpan(0, 48);

        byte[] fileKey;
        bool asOwner;
        if (CryptographicOperations.FixedTimeEquals(ComputeHashR5OrR6(pwdBytes, p.UserEntry.AsSpan(32, 8), [], p.Revision), p.UserEntry.AsSpan(0, 32)))
        {
            if (p.UserEncKey is null || p.UserEncKey.Length < 32)
                throw new PdfEncryptionException("Missing or invalid /UE entry for R=5/6 encryption.");
            byte[] k = ComputeHashR5OrR6(pwdBytes, p.UserEntry.AsSpan(40, 8), [], p.Revision);
            fileKey = UnwrapKeyAes256ZeroIv(k, p.UserEncKey.AsSpan(0, 32));
            asOwner = false;
        }
        else if (CryptographicOperations.FixedTimeEquals(ComputeHashR5OrR6(pwdBytes, p.OwnerEntry.AsSpan(32, 8), u48, p.Revision), p.OwnerEntry.AsSpan(0, 32)))
        {
            if (p.OwnerEncKey is null || p.OwnerEncKey.Length < 32)
                throw new PdfEncryptionException("Missing or invalid /OE entry for R=5/6 encryption.");
            byte[] k = ComputeHashR5OrR6(pwdBytes, p.OwnerEntry.AsSpan(40, 8), u48, p.Revision);
            fileKey = UnwrapKeyAes256ZeroIv(k, p.OwnerEncKey.AsSpan(0, 32));
            asOwner = true;
        }
        else
        {
            throw new PdfEncryptionException("Invalid PDF password (failed R=5/6 user and owner authentication).");
        }

        if (p.Revision == 6)
        {
            if (p.PermsEntry is not { Length: 16 })
                throw new PdfEncryptionException("Missing or invalid mandatory /Perms entry for R=6 encryption (expected 16 bytes).");
            VerifyPermsEntryR6(fileKey, p.PermsEntry, p.Permissions, p.EncryptMetadata);
        }

        return (fileKey, asOwner);
    }

    private static void VerifyPermsEntryR6(byte[] fileKey32, byte[] permsEntry, int expectedPermissions, bool expectedEncryptMetadata)
    {
        if (permsEntry.Length != 16)
            throw new PdfEncryptionException("Invalid /Perms entry length for R=6 encryption (expected 16 bytes).");

        byte[] decrypted;
        try
        {
            using var aes = Aes.Create();
            aes.Key = fileKey32;
            decrypted = aes.DecryptCbc(permsEntry, ZeroIv16, PaddingMode.None);
        }
        catch (CryptographicException ex)
        {
            throw new PdfEncryptionException("Failed to decrypt /Perms entry for R=6 encryption.", ex);
        }

        if (decrypted[9] != (byte)'a' || decrypted[10] != (byte)'d' || decrypted[11] != (byte)'b')
            throw new PdfEncryptionException("PDF /Perms entry integrity check failed (invalid 'adb' signature bytes).");

        int permsFromEntry = BinaryPrimitives.ReadInt32LittleEndian(decrypted.AsSpan(0, 4));
        if (permsFromEntry != expectedPermissions)
            throw new PdfEncryptionException("PDF /Perms entry does not match /P permissions (possible tampering detected).");

        byte expectedMetaFlag = (byte)(expectedEncryptMetadata ? 'T' : 'F');
        if (decrypted[8] != expectedMetaFlag)
            throw new PdfEncryptionException("PDF /Perms EncryptMetadata flag does not match /EncryptMetadata entry (possible tampering detected).");
    }

    private static byte[] PadPasswordR2ToR4(string password)
    {
        byte[] raw = Encoding.Latin1.GetBytes(password);
        byte[] padded = new byte[32];
        int copyLen = Math.Min(raw.Length, 32);
        raw.AsSpan(0, copyLen).CopyTo(padded);
        if (copyLen < 32) PasswordPadding.AsSpan(0, 32 - copyLen).CopyTo(padded.AsSpan(copyLen));
        return padded;
    }

#pragma warning disable CA5351 // ISO 32000-1 explicitly mandates MD5 for PDF V=1..4 Standard Security Handler.
    private static byte[] ComputeFileKeyR2ToR4(ReadOnlySpan<byte> paddedPwd32, PdfEncryptParams p, int keyLenBytes)
    {
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        md5.AppendData(paddedPwd32);
        md5.AppendData(p.OwnerEntry.AsSpan(0, 32));
        Span<byte> permBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(permBytes, p.Permissions);
        md5.AppendData(permBytes);
        if (p.FirstFileId is { Length: > 0 }) md5.AppendData(p.FirstFileId);
        if (p.Revision >= 4 && !p.EncryptMetadata) md5.AppendData([0xFF, 0xFF, 0xFF, 0xFF]);

        byte[] digest = md5.GetHashAndReset();
        if (p.Revision >= 3)
            for (int i = 0; i < 50; i++) digest = MD5.HashData(digest.AsSpan(0, keyLenBytes));

        return digest[..keyLenBytes];
    }

    private static byte[] ComputeOwnerRc4Key(ReadOnlySpan<byte> paddedOwner32, int revision, int keyLenBytes)
    {
        byte[] digest = MD5.HashData(paddedOwner32);
        if (revision >= 3)
            for (int i = 0; i < 50; i++) digest = MD5.HashData(digest);
        return digest[..keyLenBytes];
    }

    private static byte[] ComputeOwnerEntryR2ToR4(ReadOnlySpan<byte> paddedOwner32, ReadOnlySpan<byte> paddedUser32, int revision, int keyLenBytes)
    {
        byte[] rc4Key = ComputeOwnerRc4Key(paddedOwner32, revision, keyLenBytes);
        byte[] buf = PdfRc4Cipher.Transform(rc4Key, paddedUser32);
        if (revision >= 3)
        {
            byte[] iterKey = new byte[keyLenBytes];
            for (int i = 1; i <= 19; i++)
            {
                for (int k = 0; k < keyLenBytes; k++) iterKey[k] = (byte)(rc4Key[k] ^ i);
                buf = PdfRc4Cipher.Transform(iterKey, buf);
            }
        }

        return buf;
    }

    private static byte[] RecoverUserPasswordFromOwnerR2ToR4(ReadOnlySpan<byte> paddedOwner32, ReadOnlySpan<byte> ownerEntry, int revision, int keyLenBytes)
    {
        byte[] rc4Key = ComputeOwnerRc4Key(paddedOwner32, revision, keyLenBytes);
        ReadOnlySpan<byte> o32 = ownerEntry.Slice(0, 32);
        if (revision == 2) return PdfRc4Cipher.Transform(rc4Key, o32);

        byte[] buf = o32.ToArray();
        byte[] iterKey = new byte[keyLenBytes];
        for (int i = 19; i >= 0; i--)
        {
            for (int k = 0; k < keyLenBytes; k++) iterKey[k] = (byte)(rc4Key[k] ^ i);
            buf = PdfRc4Cipher.Transform(iterKey, buf);
        }

        return buf;
    }

    private static byte[] ComputeUserEntryR2ToR4(ReadOnlySpan<byte> fileKey, int revision, byte[]? firstFileId)
    {
        if (revision == 2) return PdfRc4Cipher.Transform(fileKey, PasswordPadding);

        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        md5.AppendData(PasswordPadding);
        if (firstFileId is { Length: > 0 }) md5.AppendData(firstFileId);
        byte[] buf = PdfRc4Cipher.Transform(fileKey, md5.GetHashAndReset());
        byte[] iterKey = new byte[fileKey.Length];
        for (int i = 1; i <= 19; i++)
        {
            for (int k = 0; k < fileKey.Length; k++) iterKey[k] = (byte)(fileKey[k] ^ i);
            buf = PdfRc4Cipher.Transform(iterKey, buf);
        }

        byte[] uEntry = new byte[32];
        buf.AsSpan(0, 16).CopyTo(uEntry);
        return uEntry;
    }

    private static bool VerifyUserEntryR2ToR4(ReadOnlySpan<byte> fileKey, int revision, byte[]? firstFileId, ReadOnlySpan<byte> storedUserEntry)
    {
        byte[] computed = ComputeUserEntryR2ToR4(fileKey, revision, firstFileId);
        int compareLen = revision == 2 ? 32 : 16;
        return CryptographicOperations.FixedTimeEquals(computed.AsSpan(0, compareLen), storedUserEntry.Slice(0, compareLen));
    }

    private static byte[] ComputeObjectKey(ReadOnlySpan<byte> fileKey, int objectNumber, int generationNumber, bool isAes)
    {
        Span<byte> input = stackalloc byte[fileKey.Length + (isAes ? 9 : 5)];
        fileKey.CopyTo(input);
        int pos = fileKey.Length;
        input[pos++] = (byte)(objectNumber & 0xFF);
        input[pos++] = (byte)((objectNumber >> 8) & 0xFF);
        input[pos++] = (byte)((objectNumber >> 16) & 0xFF);
        input[pos++] = (byte)(generationNumber & 0xFF);
        input[pos++] = (byte)((generationNumber >> 8) & 0xFF);
        if (isAes) AesSaltBytes.CopyTo(input.Slice(pos, 4));
        return MD5.HashData(input)[..Math.Min(fileKey.Length + 5, 16)];
    }
#pragma warning restore CA5351

    private static byte[] ComputeHashR5OrR6(ReadOnlySpan<byte> pwdBytes, ReadOnlySpan<byte> salt8, ReadOnlySpan<byte> u48, int revision)
    {
        byte[] k = SHA256.HashData(ConcatBytes(pwdBytes, salt8, u48));
        if (revision == 5) return k;

        using var aes = Aes.Create();
        int round = 0;
        byte[] encrypted;
        do
        {
            int unitLen = pwdBytes.Length + k.Length + u48.Length;
            byte[] k1 = new byte[unitLen * 64];
            Span<byte> unit = k1.AsSpan(0, unitLen);
            pwdBytes.CopyTo(unit);
            k.CopyTo(unit.Slice(pwdBytes.Length));
            if (!u48.IsEmpty) u48.CopyTo(unit.Slice(pwdBytes.Length + k.Length));
            for (int r = 1; r < 64; r++) unit.CopyTo(k1.AsSpan(r * unitLen, unitLen));

            aes.Key = k[..16];
            encrypted = aes.EncryptCbc(k1, k.AsSpan(16, 16), PaddingMode.None);

            int mod3Sum = 0;
            for (int b = 0; b < 16; b++) mod3Sum += encrypted[b];
            k = (mod3Sum % 3) switch
            {
                0 => SHA256.HashData(encrypted),
                1 => SHA384.HashData(encrypted),
                _ => SHA512.HashData(encrypted)
            };
            round++;
        }
        while (round < 64 || encrypted[^1] > round - 32);

        return k.Length == 32 ? k : k[..32];
    }

    private static byte[] WrapKeyAes256ZeroIv(byte[] key32, byte[] plainKey32)
    {
        using var aes = Aes.Create();
        aes.Key = key32;
        return aes.EncryptCbc(plainKey32, ZeroIv16, PaddingMode.None);
    }

    private static byte[] UnwrapKeyAes256ZeroIv(byte[] key32, ReadOnlySpan<byte> wrappedKey32)
    {
        try
        {
            using var aes = Aes.Create();
            aes.Key = key32;
            return aes.DecryptCbc(wrappedKey32, ZeroIv16, PaddingMode.None);
        }
        catch (CryptographicException ex)
        {
            throw new PdfEncryptionException("Failed to unwrap AES-256 PDF file encryption key.", ex);
        }
    }

    private static byte[] DecryptAesCbc(byte[] key, ReadOnlySpan<byte> ivAndCiphertext)
    {
        if (ivAndCiphertext.Length < 16)
            throw new PdfEncryptionException("AES-encrypted PDF payload is shorter than the 16-byte IV.");
        if (ivAndCiphertext.Length == 16) return [];

        ReadOnlySpan<byte> iv = ivAndCiphertext.Slice(0, 16);
        ReadOnlySpan<byte> cipher = ivAndCiphertext.Slice(16);
        if (cipher.Length % 16 != 0)
            throw new PdfEncryptionException("AES-encrypted PDF payload ciphertext length is not a multiple of 16 bytes.");

        try
        {
            using var aes = Aes.Create();
            aes.Key = key;
            return aes.DecryptCbc(cipher, iv, PaddingMode.PKCS7);
        }
        catch (CryptographicException ex)
        {
            throw new PdfEncryptionException("Failed to decrypt AES-CBC PDF payload.", ex);
        }
    }

    private static byte[] EncryptAesCbcWithPrefixIv(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plain, ReadOnlySpan<byte> iv16)
    {
        using var aes = Aes.Create();
        aes.Key = key.ToArray();
        byte[] cipher = aes.EncryptCbc(plain, iv16, PaddingMode.PKCS7);
        byte[] result = new byte[16 + cipher.Length];
        iv16.CopyTo(result.AsSpan(0, 16));
        cipher.CopyTo(result, 16);
        return result;
    }

    private static int ResolveKeyLengthBytes(int revision, int keyLengthBits) =>
        revision == 2 ? 5 : Math.Clamp((keyLengthBits > 0 ? keyLengthBits : 128) / 8, 5, 16);

    private static string NormalizeMethod(string? method, int version, int revision)
    {
        if (!string.IsNullOrWhiteSpace(method))
        {
            string trimmed = method.Trim().TrimStart('/');
            if (trimmed.Equals("Identity", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("None", StringComparison.OrdinalIgnoreCase)) return "None";
            if (trimmed.Equals("AESV3", StringComparison.OrdinalIgnoreCase)) return "AESV3";
            if (trimmed.Equals("AESV2", StringComparison.OrdinalIgnoreCase)) return "AESV2";
            if (trimmed.Equals("V2", StringComparison.OrdinalIgnoreCase)) return "V2";
        }

        return version >= 5 || revision >= 5 ? "AESV3" : "V2";
    }

    private static byte[] TruncateUtf8127(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return bytes.Length <= 127 ? bytes : bytes[..127];
    }

    private static byte[] ConcatBytes(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> c = default)
    {
        byte[] buf = new byte[a.Length + b.Length + c.Length];
        a.CopyTo(buf);
        b.CopyTo(buf.AsSpan(a.Length));
        if (!c.IsEmpty) c.CopyTo(buf.AsSpan(a.Length + b.Length));
        return buf;
    }
}
