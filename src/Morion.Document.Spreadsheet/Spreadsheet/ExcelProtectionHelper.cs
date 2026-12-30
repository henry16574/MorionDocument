using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Result of pure-BCL SHA-512 iterative password hashing compatible with ECMA-376 / Excel OOXML
/// <c>sheetProtection</c>, <c>workbookProtection</c>, and <c>protectedRange</c> elements.
/// </summary>
/// <param name="AlgorithmName">Hash algorithm identifier (<c>"SHA-512"</c>).</param>
/// <param name="HashValueBase64">Base64-encoded final hash digest.</param>
/// <param name="SaltValueBase64">Base64-encoded 16-byte cryptographic salt.</param>
/// <param name="SpinCount">Number of iterative SHA-512 rounds (default <c>100000</c>).</param>
public readonly record struct ExcelProtectionHash(
    string AlgorithmName,
    string HashValueBase64,
    string SaltValueBase64,
    int SpinCount);

/// <summary>
/// Configures worksheet-level protection (<c>&lt;sheetProtection&gt;</c>) with optional SHA-512 password hashing.
/// </summary>
public sealed class WorksheetProtectionOptions
{
    /// <summary>Gets or sets an optional plaintext password hashed with SHA-512 and <see cref="SpinCount"/> iterations.</summary>
    public string? Password { get; set; }

    /// <summary>Gets or sets the SHA-512 iteration count (default: <c>100000</c>).</summary>
    public int SpinCount { get; set; } = 100_000;

    /// <summary>Gets or sets an optional 16-byte salt for deterministic password hashing; random salt is generated when <see langword="null"/>.</summary>
    public byte[]? Salt { get; set; }

    /// <summary>Gets or sets whether drawing objects/shapes are protected (default: <see langword="true"/>).</summary>
    public bool ProtectObjects { get; set; } = true;

    /// <summary>Gets or sets whether scenarios are protected (default: <see langword="true"/>).</summary>
    public bool ProtectScenarios { get; set; } = true;

    /// <summary>Gets or sets whether users may select locked cells (default: <see langword="true"/>).</summary>
    public bool AllowSelectLockedCells { get; set; } = true;

    /// <summary>Gets or sets whether users may select unlocked cells (default: <see langword="true"/>).</summary>
    public bool AllowSelectUnlockedCells { get; set; } = true;

    /// <summary>Gets or sets whether users may format cells (default: <see langword="false"/>).</summary>
    public bool AllowFormatCells { get; set; }

    /// <summary>Gets or sets whether users may format columns (default: <see langword="false"/>).</summary>
    public bool AllowFormatColumns { get; set; }

    /// <summary>Gets or sets whether users may format rows (default: <see langword="false"/>).</summary>
    public bool AllowFormatRows { get; set; }

    /// <summary>Gets or sets whether users may insert columns (default: <see langword="false"/>).</summary>
    public bool AllowInsertColumns { get; set; }

    /// <summary>Gets or sets whether users may insert rows (default: <see langword="false"/>).</summary>
    public bool AllowInsertRows { get; set; }

    /// <summary>Gets or sets whether users may insert hyperlinks (default: <see langword="false"/>).</summary>
    public bool AllowInsertHyperlinks { get; set; }

    /// <summary>Gets or sets whether users may delete columns (default: <see langword="false"/>).</summary>
    public bool AllowDeleteColumns { get; set; }

    /// <summary>Gets or sets whether users may delete rows (default: <see langword="false"/>).</summary>
    public bool AllowDeleteRows { get; set; }

    /// <summary>Gets or sets whether users may sort ranges (default: <see langword="false"/>).</summary>
    public bool AllowSort { get; set; }

    /// <summary>Gets or sets whether users may use AutoFilter (default: <see langword="false"/>).</summary>
    public bool AllowAutoFilter { get; set; }

    /// <summary>Gets or sets whether users may interact with PivotTables (default: <see langword="false"/>).</summary>
    public bool AllowPivotTables { get; set; }
}

/// <summary>
/// Configures workbook-level structure and window protection (<c>&lt;workbookProtection&gt;</c>).
/// </summary>
public sealed class WorkbookProtectionOptions
{
    /// <summary>Gets or sets an optional plaintext password hashed with SHA-512 and <see cref="SpinCount"/> iterations.</summary>
    public string? Password { get; set; }

    /// <summary>Gets or sets the SHA-512 iteration count (default: <c>100000</c>).</summary>
    public int SpinCount { get; set; } = 100_000;

    /// <summary>Gets or sets an optional 16-byte salt for deterministic password hashing; random salt is generated when <see langword="null"/>.</summary>
    public byte[]? Salt { get; set; }

    /// <summary>Gets or sets whether workbook sheet structure (add/delete/rename/reorder) is locked (default: <see langword="true"/>).</summary>
    public bool LockStructure { get; set; } = true;

    /// <summary>Gets or sets whether workbook window geometry is locked (default: <see langword="false"/>).</summary>
    public bool LockWindows { get; set; }
}

/// <summary>
/// Configures an editable range exemption on a protected worksheet (<c>&lt;protectedRanges&gt;&lt;protectedRange/&gt;</c>).
/// </summary>
public sealed class ProtectedRangeOptions
{
    /// <summary>Gets or sets the range title (must be a valid Excel identifier without spaces).</summary>
    public string Name { get; set; } = "Range1";

    /// <summary>Gets or sets the A1 range or space-delimited <c>sqref</c> (for example, <c>"B2:D10"</c>).</summary>
    public string Sqref { get; set; } = "A1";

    /// <summary>Gets or sets an optional password required to edit the range.</summary>
    public string? Password { get; set; }

    /// <summary>Gets or sets the SHA-512 iteration count (default: <c>100000</c>).</summary>
    public int SpinCount { get; set; } = 100_000;

    /// <summary>Gets or sets an optional 16-byte salt for deterministic password hashing.</summary>
    public byte[]? Salt { get; set; }
}

/// <summary>
/// Pure-BCL SHA-512 iterative password hasher and XML builder for SpreadsheetML protection elements.
/// </summary>
public static class ExcelProtectionHelper
{
    /// <summary>
    /// Maximum allowed SHA-512 iteration count per Excel / MS-OFFCRYPTO specification (<c>10,000,000</c>),
    /// preventing CPU denial-of-service from maliciously crafted <c>spinCount</c> attributes.
    /// </summary>
    public const int MaxSpinCount = 10_000_000;

    /// <summary>
    /// Computes an Excel-compatible iterative SHA-512 password hash (<c>algorithmName="SHA-512"</c>) using UTF-16LE password encoding
    /// and a 16-byte salt over <paramref name="spinCount"/> rounds.
    /// </summary>
    public static ExcelProtectionHash HashPasswordSha512(
        string password,
        int spinCount = 100_000,
        byte[]? salt = null)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentOutOfRangeException.ThrowIfLessThan(spinCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(spinCount, MaxSpinCount);

        byte[] saltBytes;
        if (salt is not null)
        {
            if (salt.Length == 0)
            {
                throw new ArgumentException("Salt cannot be empty.", nameof(salt));
            }
            saltBytes = salt;
        }
        else
        {
            saltBytes = RandomNumberGenerator.GetBytes(16);
        }

        byte[] pwdBytes = Encoding.Unicode.GetBytes(password);
        byte[] initial = new byte[saltBytes.Length + pwdBytes.Length];
        Buffer.BlockCopy(saltBytes, 0, initial, 0, saltBytes.Length);
        Buffer.BlockCopy(pwdBytes, 0, initial, saltBytes.Length, pwdBytes.Length);

        Span<byte> hash = stackalloc byte[64];
        Span<byte> roundBuf = stackalloc byte[68];
        SHA512.HashData(initial, hash);

        for (int i = 0; i < spinCount; i++)
        {
            hash.CopyTo(roundBuf);
            BinaryPrimitives.WriteInt32LittleEndian(roundBuf[64..], i);
            SHA512.HashData(roundBuf, hash);
        }

        return new ExcelProtectionHash(
            "SHA-512",
            Convert.ToBase64String(hash),
            Convert.ToBase64String(saltBytes),
            spinCount);
    }

    /// <summary>
    /// Verifies a plaintext <paramref name="password"/> against stored SHA-512 OOXML protection attributes in constant time.
    /// </summary>
    public static bool VerifyPasswordSha512(
        string password,
        string hashValueBase64,
        string saltValueBase64,
        int spinCount)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (string.IsNullOrWhiteSpace(hashValueBase64) ||
            string.IsNullOrWhiteSpace(saltValueBase64) ||
            spinCount < 1 ||
            spinCount > MaxSpinCount)
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(saltValueBase64);
            byte[] expected = Convert.FromBase64String(hashValueBase64);
            ExcelProtectionHash computed = HashPasswordSha512(password, spinCount, salt);
            byte[] actual = Convert.FromBase64String(computed.HashValueBase64);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    internal static XElement BuildSheetProtectionElement(WorksheetProtectionOptions options, XNamespace s)
    {
        var el = new XElement(s + "sheetProtection");
        if (!string.IsNullOrEmpty(options.Password))
        {
            ExcelProtectionHash hashed = HashPasswordSha512(options.Password, options.SpinCount, options.Salt);
            el.Add(
                new XAttribute("algorithmName", hashed.AlgorithmName),
                new XAttribute("hashValue", hashed.HashValueBase64),
                new XAttribute("saltValue", hashed.SaltValueBase64),
                new XAttribute("spinCount", hashed.SpinCount.ToString(CultureInfo.InvariantCulture)));
        }

        el.Add(new XAttribute("sheet", "1"));
        if (options.ProtectObjects) el.Add(new XAttribute("objects", "1"));
        if (options.ProtectScenarios) el.Add(new XAttribute("scenarios", "1"));
        if (options.AllowFormatCells) el.Add(new XAttribute("formatCells", "0"));
        if (options.AllowFormatColumns) el.Add(new XAttribute("formatColumns", "0"));
        if (options.AllowFormatRows) el.Add(new XAttribute("formatRows", "0"));
        if (options.AllowInsertColumns) el.Add(new XAttribute("insertColumns", "0"));
        if (options.AllowInsertRows) el.Add(new XAttribute("insertRows", "0"));
        if (options.AllowInsertHyperlinks) el.Add(new XAttribute("insertHyperlinks", "0"));
        if (options.AllowDeleteColumns) el.Add(new XAttribute("deleteColumns", "0"));
        if (options.AllowDeleteRows) el.Add(new XAttribute("deleteRows", "0"));
        if (!options.AllowSelectLockedCells) el.Add(new XAttribute("selectLockedCells", "1"));
        if (options.AllowSort) el.Add(new XAttribute("sort", "0"));
        if (options.AllowAutoFilter) el.Add(new XAttribute("autoFilter", "0"));
        if (options.AllowPivotTables) el.Add(new XAttribute("pivotTables", "0"));
        if (!options.AllowSelectUnlockedCells) el.Add(new XAttribute("selectUnlockedCells", "1"));
        return el;
    }

    internal static XElement BuildWorkbookProtectionElement(WorkbookProtectionOptions options, XNamespace s)
    {
        var el = new XElement(s + "workbookProtection");
        if (options.LockStructure) el.Add(new XAttribute("lockStructure", "1"));
        if (options.LockWindows) el.Add(new XAttribute("lockWindows", "1"));
        if (!string.IsNullOrEmpty(options.Password))
        {
            ExcelProtectionHash hashed = HashPasswordSha512(options.Password, options.SpinCount, options.Salt);
            el.Add(
                new XAttribute("workbookAlgorithmName", hashed.AlgorithmName),
                new XAttribute("workbookHashValue", hashed.HashValueBase64),
                new XAttribute("workbookSaltValue", hashed.SaltValueBase64),
                new XAttribute("workbookSpinCount", hashed.SpinCount.ToString(CultureInfo.InvariantCulture)));
        }

        return el;
    }

    internal static XElement BuildProtectedRangeElement(ProtectedRangeOptions range, XNamespace s)
    {
        string safeName = SanitizeProtectedRangeName(range.Name);
        var el = new XElement(s + "protectedRange",
            new XAttribute("sqref", OoxmlXmlSecurity.StripInvalidXmlChars(range.Sqref.Trim())),
            new XAttribute("name", safeName));

        if (!string.IsNullOrEmpty(range.Password))
        {
            ExcelProtectionHash hashed = HashPasswordSha512(range.Password, range.SpinCount, range.Salt);
            el.Add(
                new XAttribute("algorithmName", hashed.AlgorithmName),
                new XAttribute("hashValue", hashed.HashValueBase64),
                new XAttribute("saltValue", hashed.SaltValueBase64),
                new XAttribute("spinCount", hashed.SpinCount.ToString(CultureInfo.InvariantCulture)));
        }

        return el;
    }

    internal static string SanitizeProtectedRangeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Range1";
        }

        var sb = new StringBuilder(name.Length);
        foreach (char ch in name.Trim())
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        }

        string clean = sb.ToString();
        if (clean.Length == 0 || (!char.IsLetter(clean[0]) && clean[0] != '_'))
        {
            clean = "R_" + clean;
        }

        return clean;
    }
}
