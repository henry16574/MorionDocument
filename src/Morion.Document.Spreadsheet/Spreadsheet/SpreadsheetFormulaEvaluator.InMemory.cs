using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Represents a single lightweight in-memory spreadsheet cell supplied to
/// <see cref="SpreadsheetFormulaEvaluator.EvaluateAllFormulas(IReadOnlyList{InMemoryWorksheet})"/>
/// without requiring ZIP packaging or XML serialization.
/// </summary>
/// <param name="Row1Based">1-based worksheet row index.</param>
/// <param name="Column1Based">1-based worksheet column index.</param>
/// <param name="ValueType">Resolved value type of the cell.</param>
/// <param name="RawValue">Raw string representation of the cell value, if any.</param>
/// <param name="Formula">Optional Excel formula expression (with or without a leading <c>'='</c>).</param>
/// <param name="NumericValue">Optional pre-parsed numeric value (or Excel serial date).</param>
/// <param name="BoolValue">Optional pre-parsed boolean value.</param>
public sealed record InMemorySpreadsheetCell(
    int Row1Based,
    int Column1Based,
    SpreadsheetReadValueType ValueType,
    string? RawValue,
    string? Formula = null,
    double? NumericValue = null,
    bool? BoolValue = null);

/// <summary>
/// Represents a lightweight in-memory worksheet passed to
/// <see cref="SpreadsheetFormulaEvaluator.EvaluateAllFormulas(IReadOnlyList{InMemoryWorksheet})"/>.
/// </summary>
/// <param name="Name">Worksheet tab name.</param>
/// <param name="Cells">Collection of populated cells on this worksheet.</param>
/// <param name="HiddenRows">Optional set of 1-based row numbers marked hidden for <c>SUBTOTAL(101..111)</c> and <c>AGGREGATE</c>.</param>
public sealed record InMemoryWorksheet(
    string Name,
    IReadOnlyList<InMemorySpreadsheetCell> Cells,
    IReadOnlySet<int>? HiddenRows = null);

public static partial class SpreadsheetFormulaEvaluator
{
    private const int MaxDenseConstantGridSlots = 2500;
    private const int MaxDenseFormulaGridSlots = 8192;
    private static readonly FormulaErrorExpression InvalidSyntaxAstSentinel = new(FormulaValue.ValueError);

    private readonly record struct InMemoryFormulaTarget(WorksheetReadData Sheet, int Row1Based, int Column1Based);

    private sealed class SheetCoordKeyComparer : IEqualityComparer<(string SheetName, int Row1Based, int Column1Based)>
    {
        public static readonly SheetCoordKeyComparer Instance = new();

        public bool Equals(
            (string SheetName, int Row1Based, int Column1Based) x,
            (string SheetName, int Row1Based, int Column1Based) y) =>
            x.Row1Based == y.Row1Based &&
            x.Column1Based == y.Column1Based &&
            (ReferenceEquals(x.SheetName, y.SheetName) ||
             StringComparer.OrdinalIgnoreCase.Equals(x.SheetName, y.SheetName));

        public int GetHashCode((string SheetName, int Row1Based, int Column1Based) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.SheetName ?? string.Empty),
                obj.Row1Based,
                obj.Column1Based);
    }

    /// <summary>
    /// Evaluates every formula cell across all supplied in-memory worksheets using a single shared
    /// memoized evaluation context with multi-level cross-sheet dependency resolution, dynamic array spilling,
    /// and <c>#CIRC!</c> cycle detection.
    /// </summary>
    public static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        IReadOnlyList<InMemoryWorksheet> sheets) =>
        EvaluateAllFormulas(sheets, options: null);

    /// <summary>
    /// Evaluates every formula cell across all supplied in-memory worksheets using <paramref name="options"/>.
    /// </summary>
    public static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        IReadOnlyList<InMemoryWorksheet> sheets,
        FormulaEvaluationOptions? options) =>
        EvaluateAllFormulas(sheets, definedNames: null, tables: null, options);

    internal static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        IReadOnlyList<InMemoryWorksheet> sheets,
        IReadOnlyList<SpreadsheetDefinedName>? definedNames,
        IReadOnlyList<SpreadsheetTableMetadata>? tables,
        out IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea> spillOrigins,
        FormulaEvaluationOptions? options = null,
        IReadOnlyList<ExcelExternalLinkReadInfo>? externalLinks = null)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        var origins = new Dictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>(SheetCoordKeyComparer.Instance);
        spillOrigins = origins;
        if (sheets.Count == 0)
        {
            return new Dictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>(SheetCoordKeyComparer.Instance);
        }

        WorkbookReadData workbook = BuildInMemoryWorkbook(
            sheets,
            out List<InMemoryFormulaTarget> formulaCells,
            isDate1904: options?.Use1904DateSystem ?? false,
            definedNames: definedNames,
            tables: tables,
            externalLinks: externalLinks);
        var results = new Dictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>(
            formulaCells.Count,
            SheetCoordKeyComparer.Instance);
        if (formulaCells.Count == 0)
        {
            return results;
        }

        var ctx = new EvalContext(workbook, options, formulaCells.Count);
        for (int i = 0; i < formulaCells.Count; i++)
        {
            InMemoryFormulaTarget target = formulaCells[i];
            FormulaValue val = ctx.EvaluateSheetCell(target.Sheet, target.Row1Based, target.Column1Based);
            results[(target.Sheet.Name, target.Row1Based, target.Column1Based)] =
                val.Kind == FormulaValueKind.Array ? val.AsScalar() : val;
        }

        foreach (KeyValuePair<CellKey, FormulaArea> kvp in ctx.SpillOrigins)
        {
            origins[(kvp.Key.SheetName, kvp.Key.Row, kvp.Key.Col)] = kvp.Value;
        }

        MergeSpilledCellsIntoResults(ctx, results);
        return results;
    }

    internal static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        IReadOnlyList<InMemoryWorksheet> sheets,
        IReadOnlyList<SpreadsheetDefinedName>? definedNames,
        IReadOnlyList<SpreadsheetTableMetadata>? tables,
        FormulaEvaluationOptions? options = null) =>
        EvaluateAllFormulas(sheets, definedNames, tables, out _, options);

    /// <summary>
    /// Evaluates every formula cell across all sheets in a <see cref="WorkbookReadData"/> DOM using a single shared
    /// memoized evaluation context.
    /// </summary>
    public static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        WorkbookReadData workbook) =>
        EvaluateAllFormulas(workbook, options: null);

    /// <summary>
    /// Evaluates every formula cell across all sheets in a <see cref="WorkbookReadData"/> DOM using <paramref name="options"/>.
    /// </summary>
    public static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        WorkbookReadData workbook,
        FormulaEvaluationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        var results = new Dictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>(SheetCoordKeyComparer.Instance);
        if (workbook.Sheets.Count == 0)
        {
            return results;
        }

        var ctx = new EvalContext(workbook, options);
        for (int s = 0; s < workbook.Sheets.Count; s++)
        {
            WorksheetReadData ws = workbook.Sheets[s];
            for (int r = 0; r < ws.Rows.Count; r++)
            {
                IReadOnlyList<SpreadsheetCellData> cells = ws.Rows[r].Cells;
                for (int c = 0; c < cells.Count; c++)
                {
                    SpreadsheetCellData cell = cells[c];
                    if (cell.HasFormula)
                    {
                        FormulaValue val = ctx.EvaluateSheetCell(ws, cell.Row1Based, cell.Column1Based);
                        results[(ws.Name, cell.Row1Based, cell.Column1Based)] = val.Kind == FormulaValueKind.Array ? val.AsScalar() : val;
                    }
                }
            }
        }

        MergeSpilledCellsIntoResults(ctx, results);
        return results;
    }

    /// <summary>
    /// Evaluates a single Excel formula expression directly against in-memory worksheets without ZIP or XML serialization.
    /// </summary>
    public static FormulaValue EvaluateFormula(
        IReadOnlyList<InMemoryWorksheet> sheets,
        string sheetName,
        string formula) =>
        EvaluateFormula(sheets, sheetName, formula, options: null);

    /// <summary>
    /// Evaluates a single Excel formula expression directly against in-memory worksheets using <paramref name="options"/>.
    /// </summary>
    public static FormulaValue EvaluateFormula(
        IReadOnlyList<InMemoryWorksheet> sheets,
        string sheetName,
        string formula,
        FormulaEvaluationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        if (string.IsNullOrWhiteSpace(formula))
        {
            return FormulaValue.Empty;
        }

        WorkbookReadData workbook = BuildInMemoryWorkbook(
            sheets,
            out List<InMemoryFormulaTarget> formulaTargets,
            isDate1904: options?.Use1904DateSystem ?? false);
        var ctx = new EvalContext(workbook, options, formulaTargets.Count);
        return ctx.EvaluateExpression(sheetName, formula);
    }

    /// <summary>
    /// Maps a <see cref="FormulaValueKind"/> to its corresponding <see cref="SpreadsheetReadValueType"/>.
    /// </summary>
    public static SpreadsheetReadValueType ToReadValueType(FormulaValueKind kind) => kind switch
    {
        FormulaValueKind.Empty => SpreadsheetReadValueType.Empty,
        FormulaValueKind.Number => SpreadsheetReadValueType.Number,
        FormulaValueKind.Text => SpreadsheetReadValueType.Text,
        FormulaValueKind.Boolean => SpreadsheetReadValueType.Boolean,
        FormulaValueKind.Error => SpreadsheetReadValueType.Error,
        FormulaValueKind.Array => SpreadsheetReadValueType.Text,
        FormulaValueKind.Lambda => SpreadsheetReadValueType.Error,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported FormulaValueKind.")
    };

    /// <summary>
    /// Maps a <see cref="FormulaValue"/> to its corresponding <see cref="SpreadsheetReadValueType"/>,
    /// unwrapping dynamic arrays to their top-left scalar type.
    /// </summary>
    public static SpreadsheetReadValueType ToReadValueType(FormulaValue value) =>
        ToReadValueType(value.Kind == FormulaValueKind.Array ? value.AsScalar().Kind : value.Kind);

    /// <summary>
    /// Formats a computed <see cref="FormulaValue"/> into its Excel-compatible invariant display string
    /// (rendering an empty formula reference result as <c>"0"</c>, arrays as their top-left scalar,
    /// uninvoked lambdas as <c>"#CALC!"</c>, booleans as <c>"TRUE"</c>/<c>"FALSE"</c>, and errors as their canonical error token).
    /// </summary>
    public static string FormatFormulaDisplayValue(FormulaValue value) => value.Kind switch
    {
        FormulaValueKind.Empty => "0",
        FormulaValueKind.Number => value.AsString(),
        FormulaValueKind.Text => value.TextValue,
        FormulaValueKind.Boolean => value.BooleanValue ? "TRUE" : "FALSE",
        FormulaValueKind.Error => value.ErrorCode,
        FormulaValueKind.Array => FormatFormulaDisplayValue(value.AsScalar()),
        FormulaValueKind.Lambda => FormulaValue.CalcError,
        _ => string.Empty
    };

    internal static void ApplyFormulaValueToCellElement(XElement cellEl, XNamespace ns, XElement formulaEl, FormulaValue result)
    {
        if (result.Kind == FormulaValueKind.Array)
        {
            result = result.AsScalar();
        }
        else if (result.Kind == FormulaValueKind.Lambda)
        {
            result = FormulaValue.FromError(FormulaValue.CalcError);
        }

        cellEl.Element(ns + "v")?.Remove();
        cellEl.Element(ns + "is")?.Remove();

        string cachedText = FormatCellXmlValue(cellEl, result);
        formulaEl.AddAfterSelf(new XElement(ns + "v", cachedText));
    }

    internal static void ApplyScalarValueToSpilledCellElement(XElement cellEl, XNamespace ns, FormulaValue result)
    {
        if (result.Kind == FormulaValueKind.Array)
        {
            result = result.AsScalar();
        }
        else if (result.Kind == FormulaValueKind.Lambda)
        {
            result = FormulaValue.FromError(FormulaValue.CalcError);
        }

        cellEl.Element(ns + "v")?.Remove();
        cellEl.Element(ns + "is")?.Remove();

        string cachedText = FormatCellXmlValue(cellEl, result);
        var vElement = new XElement(ns + "v", cachedText);
        if (cellEl.Element(ns + "extLst") is { } extLst)
        {
            extLst.AddBeforeSelf(vElement);
        }
        else
        {
            cellEl.Add(vElement);
        }
    }

    private static string FormatCellXmlValue(XElement cellEl, FormulaValue result)
    {
        switch (result.Kind)
        {
            case FormulaValueKind.Number:
                if (!double.IsFinite(result.NumberValue))
                {
                    cellEl.SetAttributeValue("t", "e");
                    return FormulaValue.NumError;
                }
                cellEl.Attribute("t")?.Remove();
                return result.NumberValue.ToString("G17", CultureInfo.InvariantCulture);
            case FormulaValueKind.Text:
                cellEl.SetAttributeValue("t", "str");
                return OoxmlXmlSecurity.StripInvalidXmlChars(result.TextValue);
            case FormulaValueKind.Boolean:
                cellEl.SetAttributeValue("t", "b");
                return result.BooleanValue ? "1" : "0";
            case FormulaValueKind.Error:
                cellEl.SetAttributeValue("t", "e");
                return result.ErrorCode;
            default:
                cellEl.Attribute("t")?.Remove();
                return "0";
        }
    }

    private static void MergeSpilledCellsIntoResults(
        EvalContext ctx,
        Dictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results)
    {
        if (ctx.SpilledCells.Count == 0)
        {
            return;
        }

        foreach (KeyValuePair<CellKey, FormulaValue> kvp in ctx.SpilledCells)
        {
            var coord = (kvp.Key.SheetName, kvp.Key.Row, kvp.Key.Col);
            results.TryAdd(coord, kvp.Value);
        }
    }

    internal static string? NormalizeFormulaExpression(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        if (span.StartsWith('='))
        {
            span = span[1..].TrimStart();
        }

        return span.IsEmpty ? null : (span.Length == raw.Length ? raw : span.ToString());
    }

    private static WorkbookReadData BuildInMemoryWorkbook(
        IReadOnlyList<InMemoryWorksheet> sheets,
        out List<InMemoryFormulaTarget> formulaCells,
        bool isDate1904 = false,
        IReadOnlyList<SpreadsheetDefinedName>? definedNames = null,
        IReadOnlyList<SpreadsheetTableMetadata>? tables = null,
        IReadOnlyList<ExcelExternalLinkReadInfo>? externalLinks = null)
    {
        var readSheets = new WorksheetReadData[sheets.Count];
        int estimatedFormulaCells = 0;
        for (int s = 0; s < sheets.Count; s++)
        {
            InMemoryWorksheet? ws = sheets[s];
            if (ws is null)
            {
                throw new ArgumentException($"Worksheet at index {s} cannot be null.", nameof(sheets));
            }

            if (string.IsNullOrWhiteSpace(ws.Name))
            {
                throw new ArgumentException($"Worksheet at index {s} must have a non-empty name.", nameof(sheets));
            }

            IReadOnlyList<InMemorySpreadsheetCell>? cells = ws.Cells;
            if (cells is not null && cells.Count > 0 && !string.IsNullOrEmpty(cells[0]?.Formula))
            {
                estimatedFormulaCells += cells.Count;
            }
        }

        formulaCells = new List<InMemoryFormulaTarget>(Math.Max(8, estimatedFormulaCells));

        for (int s = 0; s < sheets.Count; s++)
        {
            InMemoryWorksheet ws = sheets[s];
            IReadOnlyList<InMemorySpreadsheetCell> cells = ws.Cells ?? Array.Empty<InMemorySpreadsheetCell>();
            int cellCount = cells.Count;

            int minR = int.MaxValue;
            int minC = int.MaxValue;
            int maxR = 0;
            int maxC = 0;
            bool hasFormulaOnSheet = false;

            for (int c = 0; c < cellCount; c++)
            {
                InMemorySpreadsheetCell? cell = cells[c];
                if (cell is null)
                {
                    throw new ArgumentException($"Cell at index {c} in worksheet '{ws.Name}' cannot be null.", nameof(sheets));
                }

                ArgumentOutOfRangeException.ThrowIfLessThan(cell.Row1Based, 1, nameof(cell.Row1Based));
                ArgumentOutOfRangeException.ThrowIfLessThan(cell.Column1Based, 1, nameof(cell.Column1Based));

                if (cell.Row1Based < minR) minR = cell.Row1Based;
                if (cell.Column1Based < minC) minC = cell.Column1Based;
                if (cell.Row1Based > maxR) maxR = cell.Row1Based;
                if (cell.Column1Based > maxC) maxC = cell.Column1Based;
                if (!hasFormulaOnSheet && !string.IsNullOrWhiteSpace(cell.Formula))
                {
                    hasFormulaOnSheet = true;
                }
            }

            (int MinRow, int MinCol, int MaxRow, int MaxCol) bounds = maxR == 0 ? (0, 0, 0, 0) : (minR, minC, maxR, maxC);
            string partPath = s switch
            {
                0 => "xl/worksheets/sheet1.xml",
                1 => "xl/worksheets/sheet2.xml",
                2 => "xl/worksheets/sheet3.xml",
                _ => string.Create(CultureInfo.InvariantCulture, $"xl/worksheets/sheet{s + 1}.xml")
            };

            long gridSlots = (long)maxR * maxC;

            if (!hasFormulaOnSheet && gridSlots <= MaxDenseConstantGridSlots)
            {
                FormulaValue[] denseValues = gridSlots > 0 ? new FormulaValue[(int)gridSlots] : Array.Empty<FormulaValue>();
                for (int c = 0; c < cellCount; c++)
                {
                    InMemorySpreadsheetCell cell = cells[c];
                    denseValues[((cell.Row1Based - 1) * maxC) + (cell.Column1Based - 1)] =
                        InMemoryCellToFormulaValue(cell, isDate1904);
                }

                readSheets[s] = new WorksheetReadData(
                    name: ws.Name,
                    sheetIndex: s,
                    partPath: partPath,
                    denseConstants: denseValues,
                    denseCells: null,
                    denseMaxRow: maxR,
                    denseMaxCol: maxC,
                    sparseLookup: null,
                    hasAnyFormulaCell: false,
                    usedBounds: bounds,
                    isDate1904: isDate1904,
                    hiddenRows: ws.HiddenRows);
                continue;
            }

            if (gridSlots > 0 && gridSlots <= MaxDenseFormulaGridSlots)
            {
                var denseCells = new SpreadsheetCellData?[(int)gridSlots];
                bool hadOverwrite = false;
                int formulaStartIdx = formulaCells.Count;

                for (int c = 0; c < cellCount; c++)
                {
                    InMemorySpreadsheetCell cell = cells[c];
                    SpreadsheetCellData cellData = ToSpreadsheetCellData(cell, isDate1904);
                    int flatIdx = ((cell.Row1Based - 1) * maxC) + (cell.Column1Based - 1);
                    if (denseCells[flatIdx] is not null)
                    {
                        hadOverwrite = true;
                    }
                    denseCells[flatIdx] = cellData;
                }

                var wsRead = new WorksheetReadData(
                    name: ws.Name,
                    sheetIndex: s,
                    partPath: partPath,
                    denseConstants: null,
                    denseCells: denseCells,
                    denseMaxRow: maxR,
                    denseMaxCol: maxC,
                    sparseLookup: null,
                    hasAnyFormulaCell: hasFormulaOnSheet,
                    usedBounds: bounds,
                    isDate1904: isDate1904,
                    hiddenRows: ws.HiddenRows);
                readSheets[s] = wsRead;

                if (!hadOverwrite)
                {
                    for (int c = 0; c < cellCount; c++)
                    {
                        InMemorySpreadsheetCell cell = cells[c];
                        SpreadsheetCellData? stored = denseCells[((cell.Row1Based - 1) * maxC) + (cell.Column1Based - 1)];
                        if (stored is not null && stored.HasFormula)
                        {
                            formulaCells.Add(new InMemoryFormulaTarget(wsRead, cell.Row1Based, cell.Column1Based));
                        }
                    }
                }
                else
                {
                    formulaCells.RemoveRange(formulaStartIdx, formulaCells.Count - formulaStartIdx);
                    for (int r = 0; r < maxR; r++)
                    {
                        int rowOff = r * maxC;
                        for (int col = 0; col < maxC; col++)
                        {
                            SpreadsheetCellData? stored = denseCells[rowOff + col];
                            if (stored is not null && stored.HasFormula)
                            {
                                formulaCells.Add(new InMemoryFormulaTarget(wsRead, r + 1, col + 1));
                            }
                        }
                    }
                }

                continue;
            }

            var coordLookup = new Dictionary<(int Row, int Col), SpreadsheetCellData>(cellCount);
            for (int c = 0; c < cellCount; c++)
            {
                InMemorySpreadsheetCell cell = cells[c];
                coordLookup[(cell.Row1Based, cell.Column1Based)] = ToSpreadsheetCellData(cell, isDate1904);
            }

            var sparseWsRead = new WorksheetReadData(
                name: ws.Name,
                sheetIndex: s,
                partPath: partPath,
                denseConstants: null,
                denseCells: null,
                denseMaxRow: 0,
                denseMaxCol: 0,
                sparseLookup: coordLookup,
                hasAnyFormulaCell: hasFormulaOnSheet,
                usedBounds: bounds,
                isDate1904: isDate1904,
                hiddenRows: ws.HiddenRows);
            readSheets[s] = sparseWsRead;

            if (hasFormulaOnSheet)
            {
                foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellData> kvp in coordLookup)
                {
                    if (kvp.Value.HasFormula)
                    {
                        formulaCells.Add(new InMemoryFormulaTarget(sparseWsRead, kvp.Key.Row, kvp.Key.Col));
                    }
                }
            }
        }

        WorkbookReadExtras? extras = externalLinks is { Count: > 0 }
            ? new WorkbookReadExtras { ExternalLinks = externalLinks }
            : null;
        return new WorkbookReadData(WorkbookReadMetadata.Empty, isDate1904, readSheets, definedNames, tables, protection: null, extras: extras);
    }

    private static FormulaValue InMemoryCellToFormulaValue(InMemorySpreadsheetCell cell, bool isDate1904)
    {
        switch (cell.ValueType)
        {
            case SpreadsheetReadValueType.Empty:
                return FormulaValue.Empty;

            case SpreadsheetReadValueType.Number:
            case SpreadsheetReadValueType.Date:
                if (cell.NumericValue.HasValue)
                {
                    return FormulaValue.FromNumber(cell.NumericValue.Value);
                }
                if (!string.IsNullOrWhiteSpace(cell.RawValue))
                {
                    ReadOnlySpan<char> trimmed = cell.RawValue.AsSpan().Trim();
                    if (double.TryParse(trimmed, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double parsedNum))
                    {
                        return FormulaValue.FromNumber(parsedNum);
                    }
                    if (cell.ValueType == SpreadsheetReadValueType.Date &&
                        DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsedDate))
                    {
                        return FormulaValue.FromNumber(ExcelDateHelper.ToExcelSerial(parsedDate, isDate1904));
                    }
                }
                return FormulaValue.Empty;

            case SpreadsheetReadValueType.Boolean:
                if (cell.BoolValue.HasValue)
                {
                    return FormulaValue.FromBoolean(cell.BoolValue.Value);
                }
                if (!string.IsNullOrWhiteSpace(cell.RawValue))
                {
                    ReadOnlySpan<char> trimmed = cell.RawValue.AsSpan().Trim();
                    if (trimmed.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("1"))
                    {
                        return FormulaValue.FromBoolean(true);
                    }
                    if (trimmed.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("0"))
                    {
                        return FormulaValue.FromBoolean(false);
                    }
                }
                return FormulaValue.FromBoolean(false);

            case SpreadsheetReadValueType.Error:
                return FormulaValue.FromError(cell.RawValue ?? FormulaValue.ValueError);

            default:
                return FormulaValue.FromText(cell.RawValue ?? string.Empty);
        }
    }

    private static SpreadsheetCellData ToSpreadsheetCellData(InMemorySpreadsheetCell cell, bool isDate1904)
    {
        string? formula = null;
        FormulaExpression? preParsedAst = null;
        if (!string.IsNullOrWhiteSpace(cell.Formula))
        {
            CachedParsedFormula cached = GetOrParseCachedFormula(cell.Formula);
            if (cached.NormalizedFormula.Length > 0)
            {
                formula = cached.NormalizedFormula;
                preParsedAst = cached.Root ?? InvalidSyntaxAstSentinel;
            }
        }

        double? numeric = cell.NumericValue;
        bool? boolean = cell.BoolValue;
        DateTime? dateVal = null;

        if (cell.ValueType is SpreadsheetReadValueType.Number or SpreadsheetReadValueType.Date)
        {
            if (!numeric.HasValue && !string.IsNullOrWhiteSpace(cell.RawValue))
            {
                ReadOnlySpan<char> trimmed = cell.RawValue.AsSpan().Trim();
                if (double.TryParse(trimmed, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double parsedNum))
                {
                    numeric = parsedNum;
                }
                else if (cell.ValueType == SpreadsheetReadValueType.Date &&
                         DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsedDate))
                {
                    dateVal = parsedDate;
                    numeric = ExcelDateHelper.ToExcelSerial(parsedDate, isDate1904);
                }
            }
        }
        else if (cell.ValueType == SpreadsheetReadValueType.Boolean && !boolean.HasValue && !string.IsNullOrWhiteSpace(cell.RawValue))
        {
            ReadOnlySpan<char> trimmed = cell.RawValue.AsSpan().Trim();
            if (trimmed.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("1"))
            {
                boolean = true;
            }
            else if (trimmed.Equals("FALSE", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("0"))
            {
                boolean = false;
            }
        }

        return new SpreadsheetCellData(
            cell.Row1Based,
            cell.Column1Based,
            cell.ValueType,
            cell.RawValue,
            formula: formula,
            numericValue: numeric,
            boolValue: boolean,
            dateValue: dateVal,
            isDate1904: isDate1904,
            preParsedAst: preParsedAst);
    }
}
