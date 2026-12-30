using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Categorizes the result value produced by <see cref="SpreadsheetFormulaEvaluator"/>.
/// </summary>
public enum FormulaValueKind
{
    /// <summary>Blank/empty cell value.</summary>
    Empty = 0,

    /// <summary>IEEE 754 double-precision numeric value.</summary>
    Number = 1,

    /// <summary>Text string value.</summary>
    Text = 2,

    /// <summary>Logical boolean value.</summary>
    Boolean = 3,

    /// <summary>Excel error value such as <c>#DIV/0!</c>, <c>#N/A</c>, <c>#SPILL!</c>, or <c>#CIRC!</c>.</summary>
    Error = 4,

    /// <summary>Two-dimensional dynamic array value.</summary>
    Array = 5,

    /// <summary>First-class executable <c>LAMBDA</c> function value.</summary>
    Lambda = 6
}

/// <summary>
/// Configuration options for deterministic Excel formula evaluation (fixed <see cref="TimeProvider"/>,
/// deterministic PRNG seed, recursion depth guard, and dynamic array element cap).
/// </summary>
public sealed record FormulaEvaluationOptions(
    TimeProvider? TimeProvider = null,
    ulong? RandomSeed = null,
    int MaxRecursionDepth = 64,
    int MaxArrayElements = 1_000_000,
    bool Use1904DateSystem = false)
{
    /// <summary>Gets the default formula evaluation options.</summary>
    public static FormulaEvaluationOptions Default { get; } = new();
}

/// <summary>
/// Represents an immutable typed result returned by <see cref="SpreadsheetFormulaEvaluator"/>.
/// Supports scalars, all 14 standard Excel error literals plus <c>#CIRC!</c>, 2D dynamic arrays, and <c>LAMBDA</c> values.
/// </summary>
public readonly struct FormulaValue : IEquatable<FormulaValue>
{
    /// <summary>Empty intersection error code (<c>#NULL!</c>).</summary>
    public const string NullError = "#NULL!";

    /// <summary>Division-by-zero error code (<c>#DIV/0!</c>).</summary>
    public const string DivZeroError = "#DIV/0!";

    /// <summary>Invalid argument or operand type error code (<c>#VALUE!</c>).</summary>
    public const string ValueError = "#VALUE!";

    /// <summary>Invalid cell or range reference error code (<c>#REF!</c>).</summary>
    public const string RefError = "#REF!";

    /// <summary>Unrecognized function or identifier error code (<c>#NAME?</c>).</summary>
    public const string NameError = "#NAME?";

    /// <summary>Numeric overflow or NaN error code (<c>#NUM!</c>).</summary>
    public const string NumError = "#NUM!";

    /// <summary>Lookup value not found error code (<c>#N/A</c>).</summary>
    public const string NotAvailableError = "#N/A";

    /// <summary>Asynchronous external data pending error code (<c>#GETTING_DATA</c>).</summary>
    public const string GettingDataError = "#GETTING_DATA";

    /// <summary>Dynamic array spill obstructed error code (<c>#SPILL!</c>).</summary>
    public const string SpillError = "#SPILL!";

    /// <summary>Formula calculation engine error code (<c>#CALC!</c>).</summary>
    public const string CalcError = "#CALC!";

    /// <summary>Invalid data-type field access error code (<c>#FIELD!</c>).</summary>
    public const string FieldError = "#FIELD!";

    /// <summary>Blocked external resource error code (<c>#BLOCKED!</c>).</summary>
    public const string BlockedError = "#BLOCKED!";

    /// <summary>External data connection error code (<c>#CONNECT!</c>).</summary>
    public const string UnknownError = "#UNKNOWN!";

    /// <summary>External connection failure error code (<c>#CONNECT!</c>).</summary>
    public const string ConnectError = "#CONNECT!";

    /// <summary>Circular formula reference error code (<c>#CIRC!</c>).</summary>
    public const string CircularRefError = "#CIRC!";

    private static readonly object OmittedSentinel = new();
    private readonly object? _payload;

    private FormulaValue(FormulaValueKind kind, double number, string? text, bool boolean, object? payload)
    {
        Kind = kind;
        NumberValue = number;
        TextValue = text ?? string.Empty;
        BooleanValue = boolean;
        _payload = payload;
    }

    /// <summary>Gets the empty formula value.</summary>
    public static FormulaValue Empty => default;

    /// <summary>Gets the internal sentinel representing an explicitly omitted <c>LAMBDA</c> parameter.</summary>
    internal static FormulaValue Omitted => new(FormulaValueKind.Empty, 0.0, null, false, OmittedSentinel);

    /// <summary>Gets the kind of this value.</summary>
    public FormulaValueKind Kind { get; }

    /// <summary>Gets the numeric value when <see cref="Kind"/> is <see cref="FormulaValueKind.Number"/>.</summary>
    public double NumberValue { get; }

    /// <summary>Gets the text value when <see cref="Kind"/> is <see cref="FormulaValueKind.Text"/> or <see cref="FormulaValueKind.Error"/>.</summary>
    public string TextValue { get; }

    /// <summary>Gets the boolean value when <see cref="Kind"/> is <see cref="FormulaValueKind.Boolean"/>.</summary>
    public bool BooleanValue { get; }

    /// <summary>Gets the error code when <see cref="Kind"/> is <see cref="FormulaValueKind.Error"/>, or empty string otherwise.</summary>
    public string ErrorCode => Kind == FormulaValueKind.Error ? TextValue : string.Empty;

    /// <summary>Gets a value indicating whether this value represents an Excel error.</summary>
    public bool IsError => Kind == FormulaValueKind.Error;

    /// <summary>Gets a value indicating whether this value holds a 2D dynamic array.</summary>
    public bool IsArray => Kind == FormulaValueKind.Array;

    /// <summary>Gets a value indicating whether this value holds an executable <c>LAMBDA</c>.</summary>
    public bool IsLambda => Kind == FormulaValueKind.Lambda;

    /// <summary>Gets a value indicating whether this empty value originated from an omitted argument.</summary>
    internal bool IsOmitted => Kind == FormulaValueKind.Empty && ReferenceEquals(_payload, OmittedSentinel);

    /// <summary>Gets the number of rows in this array (or <c>1</c> for a scalar value).</summary>
    public int RowCount => Kind == FormulaValueKind.Array && _payload is FormulaValue[,] m ? m.GetLength(0) : 1;

    /// <summary>Gets the number of columns in this array (or <c>1</c> for a scalar value).</summary>
    public int ColumnCount => Kind == FormulaValueKind.Array && _payload is FormulaValue[,] m ? m.GetLength(1) : 1;

    internal FormulaValue[,]? RawArray => _payload as FormulaValue[,];
    internal FormulaLambda? RawLambda => _payload as FormulaLambda;

    /// <summary>Creates a numeric formula value (or <c>#NUM!</c> if NaN/Infinity).</summary>
    public static FormulaValue FromNumber(double value) =>
        double.IsNaN(value) || double.IsInfinity(value)
            ? FromError(NumError)
            : new FormulaValue(FormulaValueKind.Number, value == 0.0 ? 0.0 : value, null, false, null);

    /// <summary>Creates a text formula value.</summary>
    public static FormulaValue FromText(string? value) =>
        new(FormulaValueKind.Text, 0.0, value ?? string.Empty, false, null);

    /// <summary>Creates a boolean formula value.</summary>
    public static FormulaValue FromBoolean(bool value) =>
        new(FormulaValueKind.Boolean, 0.0, null, value, null);

    /// <summary>Creates an error formula value.</summary>
    public static FormulaValue FromError(string errorCode) =>
        new(FormulaValueKind.Error, 0.0, string.IsNullOrEmpty(errorCode) ? ValueError : errorCode, false, null);

    /// <summary>Creates a 2D array formula value by defensively copying <paramref name="matrix"/>.</summary>
    public static FormulaValue FromArray(FormulaValue[,] matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.GetLength(0) == 0 || matrix.GetLength(1) == 0)
        {
            return FromError(CalcError);
        }

        return new FormulaValue(FormulaValueKind.Array, 0.0, null, false, (FormulaValue[,])matrix.Clone());
    }

    internal static FormulaValue WrapArray(FormulaValue[,] matrix)
    {
        if (matrix.GetLength(0) == 0 || matrix.GetLength(1) == 0)
        {
            return FromError(CalcError);
        }

        return new FormulaValue(FormulaValueKind.Array, 0.0, null, false, matrix);
    }

    /// <summary>Creates a first-class <c>LAMBDA</c> formula value.</summary>
    public static FormulaValue FromLambda(IReadOnlyList<string> parameterNames, FormulaExpression body, string? definitionSheet = null)
    {
        ArgumentNullException.ThrowIfNull(parameterNames);
        ArgumentNullException.ThrowIfNull(body);
        var lambda = new FormulaLambda(
            parameterNames,
            body,
            definitionSheet ?? string.Empty,
            new Dictionary<string, FormulaValue>(StringComparer.OrdinalIgnoreCase));
        return new FormulaValue(FormulaValueKind.Lambda, 0.0, null, false, lambda);
    }

    internal static FormulaValue FromLambda(FormulaLambda lambda) =>
        new(FormulaValueKind.Lambda, 0.0, null, false, lambda);

    /// <summary>Returns a defensive 2D array copy of this value (wrapping scalars as a 1×1 array).</summary>
    public FormulaValue[,] AsArray()
    {
        if (Kind == FormulaValueKind.Array && _payload is FormulaValue[,] m)
        {
            return (FormulaValue[,])m.Clone();
        }

        return new FormulaValue[1, 1] { { this } };
    }

    /// <summary>Extracts the top-left scalar element (<c>[0,0]</c>) if this value is an array, or returns this value unchanged.</summary>
    public FormulaValue AsScalar()
    {
        if (Kind == FormulaValueKind.Array && _payload is FormulaValue[,] m)
        {
            return m.Length > 0 ? m[0, 0].AsScalar() : FromError(CalcError);
        }

        return this;
    }

    /// <summary>Formats this value as an Excel string using invariant culture.</summary>
    public string AsString() => Kind switch
    {
        FormulaValueKind.Empty => string.Empty,
        FormulaValueKind.Text => TextValue,
        FormulaValueKind.Error => TextValue,
        FormulaValueKind.Boolean => BooleanValue ? "TRUE" : "FALSE",
        FormulaValueKind.Number => NumberValue.ToString("G15", CultureInfo.InvariantCulture),
        FormulaValueKind.Array => AsScalar().AsString(),
        FormulaValueKind.Lambda => CalcError,
        _ => string.Empty
    };

    /// <summary>Attempts to coerce this value to a number following Excel scalar coercion rules.</summary>
    public bool TryAsNumber(out double number)
    {
        switch (Kind)
        {
            case FormulaValueKind.Number: number = NumberValue; return true;
            case FormulaValueKind.Empty: number = 0.0; return true;
            case FormulaValueKind.Boolean: number = BooleanValue ? 1.0 : 0.0; return true;
            case FormulaValueKind.Text:
                if (double.TryParse(TextValue.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out number) &&
                    double.IsFinite(number))
                {
                    return true;
                }
                number = 0.0;
                return false;
            case FormulaValueKind.Array:
                return AsScalar().TryAsNumber(out number);
            default:
                number = 0.0;
                return false;
        }
    }

    /// <summary>Attempts to coerce this value to a boolean following Excel logical coercion rules.</summary>
    public bool TryAsBoolean(out bool boolean)
    {
        switch (Kind)
        {
            case FormulaValueKind.Boolean: boolean = BooleanValue; return true;
            case FormulaValueKind.Number: boolean = NumberValue != 0.0; return true;
            case FormulaValueKind.Empty: boolean = false; return true;
            case FormulaValueKind.Text:
                ReadOnlySpan<char> s = TextValue.AsSpan().Trim();
                if (s.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) { boolean = true; return true; }
                if (s.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) { boolean = false; return true; }
                boolean = false;
                return false;
            case FormulaValueKind.Array:
                return AsScalar().TryAsBoolean(out boolean);
            default:
                boolean = false;
                return false;
        }
    }

    /// <inheritdoc />
    public bool Equals(FormulaValue other)
    {
        if (Kind != other.Kind) return false;
        return Kind switch
        {
            FormulaValueKind.Empty => true,
            FormulaValueKind.Number => NumberValue.Equals(other.NumberValue),
            FormulaValueKind.Boolean => BooleanValue == other.BooleanValue,
            FormulaValueKind.Array => ArraysEqual(RawArray, other.RawArray),
            FormulaValueKind.Lambda => ReferenceEquals(_payload, other._payload),
            _ => string.Equals(TextValue, other.TextValue, StringComparison.Ordinal)
        };
    }

    private static bool ArraysEqual(FormulaValue[,]? a, FormulaValue[,]? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        int rows = a.GetLength(0);
        int cols = a.GetLength(1);
        if (rows != b.GetLength(0) || cols != b.GetLength(1)) return false;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (!a[r, c].Equals(b[r, c])) return false;
            }
        }
        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FormulaValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Kind switch
    {
        FormulaValueKind.Number => HashCode.Combine(Kind, NumberValue),
        FormulaValueKind.Boolean => HashCode.Combine(Kind, BooleanValue),
        FormulaValueKind.Text or FormulaValueKind.Error => HashCode.Combine(Kind, TextValue),
        FormulaValueKind.Array when RawArray is { } m => HashCode.Combine(Kind, m.GetLength(0), m.GetLength(1), m[0, 0]),
        FormulaValueKind.Lambda => HashCode.Combine(Kind, _payload),
        _ => 0
    };

    /// <summary>Compares two <see cref="FormulaValue"/> instances for equality.</summary>
    public static bool operator ==(FormulaValue left, FormulaValue right) => left.Equals(right);

    /// <summary>Compares two <see cref="FormulaValue"/> instances for inequality.</summary>
    public static bool operator !=(FormulaValue left, FormulaValue right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => AsString();
}

/// <summary>
/// Pure BCL recursive-descent Excel formula parser, deterministic evaluator, and cached-value (<c>&lt;v&gt;</c>) recalculator.
/// Supports full Excel 365 expression grammar, dynamic arrays, reference algebra, defined names, structured table references, and cycle detection.
/// </summary>
public static partial class SpreadsheetFormulaEvaluator
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly XNamespace SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    internal delegate FormulaValue FormulaFunction(EvalContext ctx, string sheetName, IReadOnlyList<FormulaExpression> args);

    private static readonly FrozenDictionary<string, FormulaFunction> Functions = BuildFunctionTable();

    internal static IReadOnlyCollection<string> RegisteredFunctionNames => Functions.Keys;

    internal static bool TryGetFunction(string canonicalName, out FormulaFunction? fn)
    {
        FrozenDictionary<string, FormulaFunction>.AlternateLookup<ReadOnlySpan<char>> lookup =
            Functions.GetAlternateLookup<ReadOnlySpan<char>>();
        return lookup.TryGetValue(canonicalName.AsSpan(), out fn);
    }

    /// <summary>
    /// Evaluates a single Excel formula expression against <paramref name="workbook"/> in the context of <paramref name="sheetName"/>.
    /// </summary>
    public static FormulaValue EvaluateFormula(WorkbookReadData workbook, string sheetName, string formula) =>
        EvaluateFormula(workbook, sheetName, formula, options: null);

    /// <summary>
    /// Evaluates a single Excel formula expression against <paramref name="workbook"/> using deterministic <paramref name="options"/>.
    /// </summary>
    public static FormulaValue EvaluateFormula(
        WorkbookReadData workbook,
        string sheetName,
        string formula,
        FormulaEvaluationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        if (string.IsNullOrWhiteSpace(formula)) return FormulaValue.Empty;

        var ctx = new EvalContext(workbook, options);
        return ctx.EvaluateExpression(sheetName, formula);
    }

    private static readonly string[] WorkbookChildOrder =
    {
        "fileVersion", "fileSharing", "workbookPr", "workbookProtection", "bookViews", "sheets",
        "functionGroups", "externalReferences", "definedNames", "calcPr", "oleSize",
        "customWorkbookViews", "pivotCaches", "smartTagPr", "smartTagTypes", "webPublishing",
        "fileRecoveryPr", "webPublishObjects", "extLst"
    };

    /// <summary>
    /// Evaluates all formulas in an Excel (<c>.xlsx</c>) package and returns new package bytes with cached <c>&lt;v&gt;</c>
    /// values written back into every formula cell while preserving existing styles, formulas, charts, and other OPC parts.
    /// </summary>
    public static byte[] EvaluateWorkbookFormulas(byte[] xlsxBytes) =>
        EvaluateWorkbookFormulas(xlsxBytes, options: null);

    /// <summary>
    /// Evaluates all formulas in an Excel (<c>.xlsx</c>) package using <paramref name="options"/> and returns recalculated package bytes.
    /// </summary>
    public static byte[] EvaluateWorkbookFormulas(byte[] xlsxBytes, FormulaEvaluationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(xlsxBytes);
        byte[] opcBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(xlsxBytes);
        WorkbookReadData workbook = WorkbookReader.Read(opcBytes);

        var sheetsByPart = new Dictionary<string, WorksheetReadData>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            WorksheetReadData ws = workbook.Sheets[i];
            if (HasAnyFormula(ws)) sheetsByPart[ws.PartPath] = ws;
        }

        if (sheetsByPart.Count == 0)
        {
            return (byte[])opcBytes.Clone();
        }

        var ctx = new EvalContext(workbook, options);
        long totalUncompressed = 0;

        using var inStream = new MemoryStream(opcBytes, writable: false);
        using var inArchive = new ZipArchive(inStream, ZipArchiveMode.Read, leaveOpen: false);
        using var outStream = new MemoryStream(opcBytes.Length + 4096);
        using (var outArchive = new ZipArchive(outStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry srcEntry in inArchive.Entries)
            {
                if (string.IsNullOrEmpty(srcEntry.FullName)) continue;
                string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(srcEntry.FullName);
                if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;

                // Invalidate/remove stale xl/calcChain.xml so Excel never reports a corrupted calculation chain.
                if (string.Equals(norm, ExcelFormulaXmlCompatibility.CalcChainPartPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ZipArchiveEntry dstEntry = outArchive.CreateEntry(norm, CompressionLevel.Optimal);
                dstEntry.LastWriteTime = srcEntry.LastWriteTime;

                if (sheetsByPart.TryGetValue(norm, out WorksheetReadData? sheet))
                {
                    XDocument doc;
                    using (Stream s = srcEntry.Open())
                        doc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);

                    ApplyEvaluatedFormulaValues(doc, sheet.Name, ctx);
                    WriteXmlEntry(dstEntry, doc);
                }
                else if (string.Equals(norm, "xl/workbook.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument wbDoc;
                    using (Stream s = srcEntry.Open())
                        wbDoc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);

                    EnsureFullCalcOnLoad(wbDoc);
                    WriteXmlEntry(dstEntry, wbDoc);
                }
                else if (string.Equals(norm, "xl/_rels/workbook.xml.rels", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument relsDoc;
                    using (Stream s = srcEntry.Open())
                        relsDoc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);

                    RemoveCalcChainRelationship(relsDoc);
                    WriteXmlEntry(dstEntry, relsDoc);
                }
                else if (string.Equals(norm, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument ctDoc;
                    using (Stream s = srcEntry.Open())
                        ctDoc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);

                    RemoveCalcChainContentTypeOverride(ctDoc);
                    WriteXmlEntry(dstEntry, ctDoc);
                }
                else
                {
                    byte[] entryBytes;
                    using (Stream src = srcEntry.Open())
                        entryBytes = OoxmlXmlSecurity.ReadBoundedBytes(src, ref totalUncompressed, norm);
                    using Stream dst = dstEntry.Open();
                    dst.Write(entryBytes, 0, entryBytes.Length);
                }
            }
        }

        return outStream.ToArray();
    }

    /// <summary>
    /// Evaluates all formulas in an Excel package stream and returns updated <c>.xlsx</c> bytes with cached values.
    /// </summary>
    public static byte[] EvaluateWorkbookFormulas(Stream xlsxStream) =>
        EvaluateWorkbookFormulas(xlsxStream, options: null);

    /// <summary>
    /// Evaluates all formulas in an Excel package stream using <paramref name="options"/> and returns updated <c>.xlsx</c> bytes.
    /// </summary>
    public static byte[] EvaluateWorkbookFormulas(Stream xlsxStream, FormulaEvaluationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(xlsxStream);
        long total = 0;
        byte[] raw = OoxmlXmlSecurity.ReadBoundedBytes(xlsxStream, ref total, "workbook");
        return EvaluateWorkbookFormulas(raw, options);
    }

    /// <summary>
    /// Evaluates all formulas in <paramref name="inputPath"/> and writes the recalculated workbook to <paramref name="outputPath"/>.
    /// </summary>
    public static void EvaluateWorkbookFormulasToFile(string inputPath, string outputPath) =>
        EvaluateWorkbookFormulasToFile(inputPath, outputPath, options: null);

    /// <summary>
    /// Evaluates all formulas in <paramref name="inputPath"/> using <paramref name="options"/> and writes to <paramref name="outputPath"/>.
    /// </summary>
    public static void EvaluateWorkbookFormulasToFile(string inputPath, string outputPath, FormulaEvaluationOptions? options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);

        byte[] updated = EvaluateWorkbookFormulas(File.ReadAllBytes(inputPath), options);
        string fullOut = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullOut);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(fullOut, updated);
    }

    private static bool HasAnyFormula(WorksheetReadData ws)
    {
        for (int r = 0; r < ws.Rows.Count; r++)
        {
            IReadOnlyList<SpreadsheetCellData> cells = ws.Rows[r].Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                if (cells[c].HasFormula) return true;
            }
        }
        return false;
    }

    private static void ApplyEvaluatedFormulaValues(XDocument wsDoc, string sheetName, EvalContext ctx)
    {
        XNamespace ns = wsDoc.Root?.Name.Namespace ?? SpreadsheetNs;
        var priorSpillRanges = new List<(int OriginRow, int OriginCol, A1Range Range)>();
        ctx.TryGetSheet(sheetName, out WorksheetReadData? wsData);
        int currentRow = 0;

        foreach (XElement rowEl in wsDoc.Descendants(ns + "row"))
        {
            currentRow = int.TryParse((string?)rowEl.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rNum)
                ? rNum
                : currentRow + 1;
            int currentCol = 0;

            foreach (XElement cellEl in rowEl.Elements(ns + "c"))
            {
                string? addr = (string?)cellEl.Attribute("r");
                int cellRow = currentRow;
                int cellCol;
                if (!string.IsNullOrEmpty(addr) && WorkbookReader.TryParseCellAddress(addr.AsSpan(), out int pr, out int pc))
                {
                    cellRow = pr;
                    cellCol = pc;
                    currentCol = pc;
                }
                else
                {
                    cellCol = ++currentCol;
                }

                XElement? fEl = cellEl.Element(ns + "f");
                if (fEl is null) continue;

                string? oldType = (string?)fEl.Attribute("t");
                string? oldRef = (string?)fEl.Attribute("ref");
                A1Range parsedOldRef = default;
                bool wasMultiCellArray =
                    string.Equals(oldType, "array", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(oldRef) &&
                    A1Range.TryParse(oldRef.Trim(), out parsedOldRef) &&
                    (parsedOldRef.End.Row > parsedOldRef.Start.Row || parsedOldRef.End.Column > parsedOldRef.Start.Column);
                if (wasMultiCellArray)
                {
                    priorSpillRanges.Add((cellRow, cellCol, parsedOldRef));
                }

                string? effectiveFormula = fEl.Value;
                if (string.IsNullOrEmpty(effectiveFormula) &&
                    wsData is not null &&
                    wsData.GetCell(cellRow, cellCol) is { HasFormula: true } parsedCell)
                {
                    effectiveFormula = parsedCell.Formula;
                }

                XElement? existingV = cellEl.Element(ns + "v");
                bool hasExistingCache = existingV is not null && !string.IsNullOrEmpty(existingV.Value);
                if (hasExistingCache &&
                    !string.IsNullOrEmpty(effectiveFormula) &&
                    ExcelFormulaXmlCompatibility.ContainsExternalWorkbookReference(effectiveFormula))
                {
                    // Preserve valid cached <v> for external workbook references ([Book.xlsx]Sheet1!A1),
                    // including slave shared formula cells (<f t="shared" si="0"/>) whose XML text is empty.
                    continue;
                }

                FormulaValue result = ctx.EvaluateCell(sheetName, cellRow, cellCol);
                if (hasExistingCache &&
                    result.Kind == FormulaValueKind.Error &&
                    string.Equals(result.ErrorCode, FormulaValue.ConnectError, StringComparison.Ordinal))
                {
                    // Preserve existing Excel cached <v> when offline evaluation returns #CONNECT!.
                    continue;
                }

                if (ctx.SpillOrigins.TryGetValue(new CellKey(sheetName, cellRow, cellCol), out FormulaArea spillArea) &&
                    (spillArea.RowCount > 1 || spillArea.ColCount > 1))
                {
                    string tl = SpreadsheetReferenceHelper.ToCellRef(spillArea.StartRow, spillArea.StartCol);
                    string br = SpreadsheetReferenceHelper.ToCellRef(spillArea.EndRow, spillArea.EndCol);
                    fEl.SetAttributeValue("t", "array");
                    fEl.SetAttributeValue("ref", $"{tl}:{br}");
                }
                else if (wasMultiCellArray)
                {
                    // Multi-cell dynamic spill shrunk to 1x1 scalar; clear stale multi-cell array ref.
                    // 1x1 CSE array formulas (!wasMultiCellArray) keep their t="array" and ref intact.
                    fEl.Attribute("t")?.Remove();
                    fEl.Attribute("ref")?.Remove();
                }
                ApplyFormulaValueToCellElement(cellEl, ns, fEl, result);
            }
        }

        ClearVacatedSpillCells(wsDoc, ns, sheetName, priorSpillRanges, ctx);
        WriteSpilledCellsToWorksheetXml(wsDoc, ns, sheetName, ctx);
    }

    private static void ClearVacatedSpillCells(
        XDocument wsDoc,
        XNamespace ns,
        string sheetName,
        List<(int OriginRow, int OriginCol, A1Range Range)> priorSpillRanges,
        EvalContext ctx)
    {
        if (priorSpillRanges.Count == 0) return;

        var vacated = new HashSet<(int Row, int Col)>();
        for (int i = 0; i < priorSpillRanges.Count; i++)
        {
            (int orow, int ocol, A1Range rng) = priorSpillRanges[i];
            for (int r = rng.Start.Row; r <= rng.End.Row; r++)
            {
                for (int c = rng.Start.Column; c <= rng.End.Column; c++)
                {
                    if (r == orow && c == ocol) continue;
                    if (!ctx.SpilledCells.ContainsKey(new CellKey(sheetName, r, c)))
                    {
                        vacated.Add((r, c));
                    }
                }
            }
        }

        if (vacated.Count == 0) return;

        int currentRow = 0;
        foreach (XElement rowEl in wsDoc.Descendants(ns + "row"))
        {
            currentRow = int.TryParse((string?)rowEl.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rNum)
                ? rNum
                : currentRow + 1;
            int currentCol = 0;
            foreach (XElement cellEl in rowEl.Elements(ns + "c"))
            {
                string? addr = (string?)cellEl.Attribute("r");
                int cellRow = currentRow;
                int cellCol;
                if (!string.IsNullOrEmpty(addr) && WorkbookReader.TryParseCellAddress(addr.AsSpan(), out int pr, out int pc))
                {
                    cellRow = pr;
                    cellCol = pc;
                    currentCol = pc;
                }
                else
                {
                    cellCol = ++currentCol;
                }

                if (!vacated.Contains((cellRow, cellCol)) || cellEl.Element(ns + "f") is not null) continue;
                cellEl.Element(ns + "v")?.Remove();
                cellEl.Element(ns + "is")?.Remove();
                cellEl.Attribute("t")?.Remove();
            }
        }
    }

    private static void WriteSpilledCellsToWorksheetXml(XDocument wsDoc, XNamespace ns, string sheetName, EvalContext ctx)
    {
        if (ctx.SpilledCells.Count == 0) return;
        XElement? sheetData = wsDoc.Root?.Element(ns + "sheetData");
        if (sheetData is null) return;

        var sheetSpills = new List<(int Row, int Col, FormulaValue Value)>();
        foreach (KeyValuePair<CellKey, FormulaValue> kvp in ctx.SpilledCells)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(kvp.Key.SheetName, sheetName))
            {
                sheetSpills.Add((kvp.Key.Row, kvp.Key.Col, kvp.Value));
            }
        }

        if (sheetSpills.Count == 0) return;
        sheetSpills.Sort(static (a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Col.CompareTo(b.Col));

        for (int i = 0; i < sheetSpills.Count; i++)
        {
            (int row, int col, FormulaValue val) = sheetSpills[i];
            XElement rowEl = GetOrInsertRowElement(sheetData, ns, row);
            string a1 = SpreadsheetReferenceHelper.ToCellRef(row, col);
            XElement cellEl = GetOrInsertCellElement(rowEl, ns, col, a1);
            if (cellEl.Element(ns + "f") is not null) continue;

            ApplyScalarValueToSpilledCellElement(cellEl, ns, val);
        }
    }

    private static XElement GetOrInsertRowElement(XElement sheetData, XNamespace ns, int targetRow)
    {
        XElement? insertBefore = null;
        foreach (XElement existing in sheetData.Elements(ns + "row"))
        {
            if (int.TryParse((string?)existing.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r))
            {
                if (r == targetRow) return existing;
                if (r > targetRow) { insertBefore = existing; break; }
            }
        }

        var newRow = new XElement(ns + "row", new XAttribute("r", targetRow.ToString(CultureInfo.InvariantCulture)));
        if (insertBefore is not null) insertBefore.AddBeforeSelf(newRow);
        else sheetData.Add(newRow);
        return newRow;
    }

    private static XElement GetOrInsertCellElement(XElement rowEl, XNamespace ns, int targetCol, string targetA1)
    {
        XElement? insertBefore = null;
        foreach (XElement existing in rowEl.Elements(ns + "c"))
        {
            string? rAttr = (string?)existing.Attribute("r");
            if (!string.IsNullOrEmpty(rAttr) && WorkbookReader.TryParseCellAddress(rAttr.AsSpan(), out _, out int col))
            {
                if (col == targetCol) return existing;
                if (col > targetCol) { insertBefore = existing; break; }
            }
        }

        var newCell = new XElement(ns + "c", new XAttribute("r", targetA1));
        if (insertBefore is not null) insertBefore.AddBeforeSelf(newCell);
        else rowEl.Add(newCell);
        return newCell;
    }

    private static void WriteXmlEntry(ZipArchiveEntry dstEntry, XDocument doc)
    {
        using Stream dst = dstEntry.Open();
        using var writer = XmlWriter.Create(dst, new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        });
        doc.Save(writer);
    }

    private static void RemoveCalcChainRelationship(XDocument relsDoc)
    {
        if (relsDoc.Root is null) return;
        List<XElement>? toRemove = null;
        foreach (XElement rel in relsDoc.Root.Elements())
        {
            if (rel.Name.LocalName != "Relationship") continue;
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            bool isCalcChain =
                string.Equals(type, ExcelFormulaXmlCompatibility.RelCalcChain, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(type) && type.EndsWith("/calcChain", StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(target) &&
                 string.Equals(OoxmlPackageValidator.ResolveTargetPath("xl", target), ExcelFormulaXmlCompatibility.CalcChainPartPath, StringComparison.OrdinalIgnoreCase));
            if (isCalcChain)
            {
                (toRemove ??= new List<XElement>(1)).Add(rel);
            }
        }

        if (toRemove is not null)
        {
            for (int i = 0; i < toRemove.Count; i++) toRemove[i].Remove();
        }
    }

    private static void RemoveCalcChainContentTypeOverride(XDocument ctDoc)
    {
        if (ctDoc.Root is null) return;
        List<XElement>? toRemove = null;
        foreach (XElement ov in ctDoc.Root.Elements())
        {
            if (ov.Name.LocalName == "Override" &&
                string.Equals((string?)ov.Attribute("PartName"), "/" + ExcelFormulaXmlCompatibility.CalcChainPartPath, StringComparison.OrdinalIgnoreCase))
            {
                (toRemove ??= new List<XElement>(1)).Add(ov);
            }
        }

        if (toRemove is not null)
        {
            for (int i = 0; i < toRemove.Count; i++) toRemove[i].Remove();
        }
    }

    private static void EnsureFullCalcOnLoad(XDocument wbDoc)
    {
        if (wbDoc.Root is not { } root)
        {
            return;
        }

        XNamespace ns = root.Name.Namespace;
        XElement? calcPr = root.Element(ns + "calcPr");
        if (calcPr is null)
        {
            calcPr = new XElement(ns + "calcPr",
                new XAttribute("calcId", "191029"),
                new XAttribute("fullCalcOnLoad", "1"));
            Templates.TemplateXmlHelpers.InsertElementInSchemaOrder(root, calcPr, WorkbookChildOrder);
        }
        else
        {
            if (calcPr.Attribute("calcId") is null)
            {
                calcPr.SetAttributeValue("calcId", "191029");
            }
            calcPr.SetAttributeValue("fullCalcOnLoad", "1");
        }
    }
}
