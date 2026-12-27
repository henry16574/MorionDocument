using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure BCL ISO 32000-1 / ISO 32000-2 write-time PDF encryption engine supporting
/// AES-256-CBC (<c>V=5, R=6</c> and <c>V=5, R=5</c>, <c>/AESV3</c>) and
/// AES-128-CBC (<c>V=4, R=4</c>, <c>/AESV2</c>) with CSPRNG file encryption keys, salts, and
/// per-object IVs, and full round-trip compatibility with <see cref="PdfSecurityHandler"/> and <see cref="PdfReaderDocument"/>.
/// </summary>
internal sealed class PdfWriteEncryptor
{
    private readonly PdfEncryptionOptions _options;
    private readonly PdfEncryptParams _params;
    private readonly PdfSecurityHandler _handler;
    private readonly byte[] _fileEncryptionKey;

    private PdfWriteEncryptor(
        PdfEncryptionOptions options,
        PdfEncryptParams parameters,
        PdfSecurityHandler handler,
        byte[] fileEncryptionKey)
    {
        _options = options;
        _params = parameters;
        _handler = handler;
        _fileEncryptionKey = fileEncryptionKey;
    }

    public static PdfWriteEncryptor Create(PdfEncryptionOptions options, byte[] firstFileId16)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(firstFileId16);

        (int version, int revision, int keyBits, string method) = options.Algorithm switch
        {
            PdfEncryptionAlgorithm.Aes128 => (4, 4, 128, "AESV2"),
            PdfEncryptionAlgorithm.Aes256R5 => (5, 5, 256, "AESV3"),
            _ => (5, 6, 256, "AESV3")
        };

        int permInt = options.ToPdfPermissionInt();
        string userPwd = options.UserPassword ?? string.Empty;
        string ownerPwd = string.IsNullOrEmpty(options.OwnerPassword) ? userPwd : options.OwnerPassword;

        PdfEncryptParams encParams = PdfSecurityHandler.CreateEncryptParams(
            version: version,
            revision: revision,
            keyLengthBits: keyBits,
            userPassword: userPwd,
            ownerPassword: ownerPwd,
            permissions: permInt,
            firstFileId: firstFileId16,
            encryptMetadata: options.EncryptMetadata,
            streamFilterMethod: method,
            stringFilterMethod: method,
            out byte[] fileKey);

        PdfSecurityHandler handler = PdfSecurityHandler.Create(encParams, ownerPwd);
        return new PdfWriteEncryptor(options, encParams, handler, fileKey);
    }

    public byte[] BuildEncryptDictionaryBytes()
    {
        var sb = new StringBuilder(512);
        int cfLenBytes = _params.KeyLengthBits / 8;
        string cfm = _params.StreamFilterMethod;
        string encMeta = _params.EncryptMetadata ? "true" : "false";

        sb.Append(CultureInfo.InvariantCulture,
            $"<< /Filter /Standard /V {_params.Version} /R {_params.Revision} /Length {_params.KeyLengthBits} /P {_params.Permissions} /EncryptMetadata {encMeta}");
        sb.Append(" /O <").Append(Convert.ToHexString(_params.OwnerEntry)).Append('>');
        sb.Append(" /U <").Append(Convert.ToHexString(_params.UserEntry)).Append('>');

        if (_params.Revision is 5 or 6)
        {
            if (_params.OwnerEncKey is not null)
                sb.Append(" /OE <").Append(Convert.ToHexString(_params.OwnerEncKey)).Append('>');
            if (_params.UserEncKey is not null)
                sb.Append(" /UE <").Append(Convert.ToHexString(_params.UserEncKey)).Append('>');
            if (_params.Revision == 6)
            {
                byte[] perms = _params.PermsEntry ?? PdfSecurityHandler.ComputePermsEntryR6(_fileEncryptionKey, _params.Permissions, _params.EncryptMetadata);
                sb.Append(" /Perms <").Append(Convert.ToHexString(perms)).Append('>');
            }
        }

        sb.Append(CultureInfo.InvariantCulture,
            $" /CF << /StdCF << /Type /CryptFilter /AuthEvent /DocOpen /CFM /{cfm} /Length {cfLenBytes} >> >> /StmF /StdCF /StrF /StdCF >>");
        return PdfWriterEngine.AsciiBytes(sb.ToString());
    }

    /// <summary>
    /// Encrypts an uncompressed indirect object's strings and stream payload in-place, returning the
    /// serialized encrypted indirect object body bytes.
    /// </summary>
    public byte[] EncryptUncompressedObjectBytes(int objectNumber, byte[] plainBodyBytes)
    {
        var tok = new PdfTokenizer(plainBodyBytes, 0);
        PdfObject? parsed = tok.ReadObject();
        if (parsed is null) return plainBodyBytes;

        if (parsed is PdfStream stm)
        {
            bool isMeta = string.Equals(stm.Dict.GetName("Type"), "Metadata", StringComparison.Ordinal);
            bool isXref = string.Equals(stm.Dict.GetName("Type"), "XRef", StringComparison.Ordinal);
            if (isXref)
                return PdfObjectSerializer.SerializeStream(stm.Dict, stm.RawData);

            PdfDict encDict = (PdfDict)EncryptStringsRecursive(stm.Dict, objectNumber);
            if (isMeta && !_options.EncryptMetadata)
                return PdfObjectSerializer.SerializeStream(encDict, stm.RawData);

            byte[] iv = GenerateRandomIv16();
            byte[] cipherStream = _handler.EncryptStream(stm.RawData, objectNumber, 0, isMetadataStream: isMeta, deterministicIv: iv);
            return PdfObjectSerializer.SerializeStream(encDict, cipherStream);
        }

        PdfObject encrypted = EncryptStringsRecursive(parsed, objectNumber);
        return PdfObjectSerializer.SerializeObjectBytes(encrypted);
    }

    /// <summary>
    /// Encrypts a compressed <c>/ObjStm</c> payload stream as a whole (per ISO 32000-1 §7.6.1, strings
    /// inside an object stream are NOT individually encrypted).
    /// </summary>
    public byte[] EncryptObjectStreamPayload(int objStmId, byte[] compressedStreamBytes)
    {
        byte[] iv = GenerateRandomIv16();
        return _handler.EncryptStream(compressedStreamBytes, objStmId, 0, isMetadataStream: false, deterministicIv: iv);
    }

    private PdfObject EncryptStringsRecursive(PdfObject obj, int objectNumber)
    {
        switch (obj)
        {
            case PdfString s:
            {
                byte[] iv = GenerateRandomIv16();
                byte[] encrypted = _handler.EncryptString(s.RawBytes, objectNumber, 0, deterministicIv: iv);
                return new PdfString(encrypted, IsHex: true);
            }
            case PdfArray a:
            {
                var items = new List<PdfObject>(a.Count);
                for (int i = 0; i < a.Count; i++)
                    items.Add(EncryptStringsRecursive(a[i], objectNumber));
                return new PdfArray(items);
            }
            case PdfDict d:
            {
                string? dictType = d.GetName("Type");
                if (string.Equals(dictType, "XRef", StringComparison.Ordinal) ||
                    (string.Equals(d.GetName("Filter"), "Standard", StringComparison.Ordinal) &&
                     (d.Entries.ContainsKey("U") || d.Entries.ContainsKey("O"))))
                {
                    return d;
                }

                bool isSigDict = dictType is "Sig" or "DocTimeStamp" ||
                                 (d.Entries.ContainsKey("ByteRange") && d.Entries.ContainsKey("Contents"));
                var entries = new Dictionary<string, PdfObject>(d.Entries.Count, StringComparer.Ordinal);
                foreach (KeyValuePair<string, PdfObject> kvp in d.Entries)
                {
                    entries[kvp.Key] = (isSigDict && kvp.Key == "Contents") || kvp.Key == "ID"
                        ? kvp.Value
                        : EncryptStringsRecursive(kvp.Value, objectNumber);
                }
                return new PdfDict(entries);
            }
            default:
                return obj;
        }
    }

    private static byte[] GenerateRandomIv16()
    {
        byte[] iv = new byte[16];
        RandomNumberGenerator.Fill(iv);
        return iv;
    }
}
