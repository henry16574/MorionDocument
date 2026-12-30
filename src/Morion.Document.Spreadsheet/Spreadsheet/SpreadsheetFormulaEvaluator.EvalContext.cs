using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Represents a single contiguous rectangular cell region on a resolved worksheet.
/// </summary>
internal readonly record struct FormulaArea(string SheetName, int StartRow, int StartCol, int EndRow, int EndCol)
{
    public int RowCount => EndRow - StartRow + 1;
    public int ColCount => EndCol - StartCol + 1;
}

/// <summary>
/// Represents one or more resolved rectangular cell areas produced by reference algebra
/// (single cell, range, 3D sheet span, union, intersection, full column/row, spill range, defined name, or table reference).
/// </summary>
internal sealed record FormulaReference(
    IReadOnlyList<FormulaArea> Areas,
    bool IsFullColumn = false,
    bool IsFullRow = false);

/// <summary>
/// Represents an executable Excel <c>LAMBDA</c> closure capturing its definition sheet and enclosing lexical scope.
/// </summary>
internal sealed record FormulaLambda(
    IReadOnlyList<string> ParameterNames,
    FormulaExpression Body,
    string DefinitionSheet,
    IReadOnlyDictionary<string, FormulaValue> CapturedScope);

internal readonly record struct CellKey(string SheetName, int Row, int Col);

internal sealed class CellKeyComparer : IEqualityComparer<CellKey>
{
    public static readonly CellKeyComparer Instance = new();

    public bool Equals(CellKey x, CellKey y) =>
        x.Row == y.Row &&
        x.Col == y.Col &&
        (ReferenceEquals(x.SheetName, y.SheetName) ||
         StringComparer.OrdinalIgnoreCase.Equals(x.SheetName, y.SheetName));

    public int GetHashCode(CellKey obj) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.SheetName ?? string.Empty), obj.Row, obj.Col);
}

/// <summary>
/// Stateful per-evaluation execution context supporting memoized cell evaluation, cycle detection,
/// lexical scoping (<c>LET</c>/<c>LAMBDA</c>), deterministic PRNG, dynamic array spilling, and full reference algebra.
/// </summary>
internal sealed partial class EvalContext
{
    private static readonly Dictionary<string, FormulaValue> EmptyScope = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<long, FormulaValue> _cache;
    private readonly HashSet<long> _activeStack = new();
    private readonly HashSet<string> _activeDefinedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<CellKey, FormulaArea> _spillOrigins = new(CellKeyComparer.Instance);
    private readonly Dictionary<CellKey, FormulaValue> _spilledCells = new(CellKeyComparer.Instance);
    private readonly Dictionary<string, (int MaxRow, int MaxCol)> _spillMaxBounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<(int OriginRow, int OriginCol, A1Range Range)>> _savedSpillIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int MinRow, int MinCol, int MaxRow, int MaxCol)> _usedBoundsCache = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxEvalDepth = 512;
    private readonly List<Dictionary<string, FormulaValue>> _scopes = new(4);
    private int _scopeDepth;
    private int _scopeBase;
    private List<double>? _scratchDoubles1;
    private List<double>? _scratchDoubles2;
    private readonly bool _useDeterministicRng;
    private ulong _rngState;
    private int _recursionDepth;
    private int _evalDepth;
    private int _speculativeDepth;
    private int _cycleHitCounter;

    public EvalContext(WorkbookReadData workbook, FormulaEvaluationOptions? options = null, int estimatedFormulaCells = 16)
    {
        Workbook = workbook;
        Options = options ?? FormulaEvaluationOptions.Default;
        _cache = new Dictionary<long, FormulaValue>(Math.Max(16, estimatedFormulaCells));
        ActiveSheetName = workbook.Sheets.Count > 0 ? workbook.Sheets[0].Name : string.Empty;
        CurrentRow = 1;
        CurrentCol = 1;
        if (Options.RandomSeed.HasValue)
        {
            _useDeterministicRng = true;
            _rngState = Options.RandomSeed.Value;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long PackCellKey(int sheetIndex, int row1Based, int col1Based) =>
        ((long)sheetIndex << 34) | ((long)(uint)(row1Based - 1) << 14) | (uint)(col1Based - 1);

    public WorkbookReadData Workbook { get; }
    public FormulaEvaluationOptions Options { get; }
    public string ActiveSheetName { get; set; }
    public int CurrentRow { get; set; }
    public int CurrentCol { get; set; }
    public TimeProvider TimeProvider => Options.TimeProvider ?? TimeProvider.System;
    public bool IsDate1904 => Workbook.IsDate1904 || Options.Use1904DateSystem;

    public IReadOnlyDictionary<CellKey, FormulaArea> SpillOrigins => _spillOrigins;
    public IReadOnlyDictionary<CellKey, FormulaValue> SpilledCells => _spilledCells;

    public bool TryGetSheet(string sheetName, out WorksheetReadData? sheet) =>
        Workbook.TryGetSheet(sheetName, out sheet);

    public List<double> RentDoubleList(int capacityHint = 64)
    {
        List<double>? list = _scratchDoubles1;
        if (list is not null)
        {
            _scratchDoubles1 = null;
            return list;
        }

        list = _scratchDoubles2;
        if (list is not null)
        {
            _scratchDoubles2 = null;
            return list;
        }

        return new List<double>(Math.Max(16, capacityHint));
    }

    public void ReturnDoubleList(List<double> list)
    {
        if (list.Capacity > 8192)
        {
            return;
        }

        list.Clear();
        if (_scratchDoubles1 is null)
        {
            _scratchDoubles1 = list;
        }
        else if (_scratchDoubles2 is null)
        {
            _scratchDoubles2 = list;
        }
    }

    public (int MinRow, int MinCol, int MaxRow, int MaxCol) GetCachedUsedBounds(WorksheetReadData sheet)
    {
        if (sheet.PrecomputedUsedBounds.HasValue)
        {
            return sheet.PrecomputedUsedBounds.Value;
        }

        if (!_usedBoundsCache.TryGetValue(sheet.Name, out (int MinRow, int MinCol, int MaxRow, int MaxCol) bounds))
        {
            bounds = SpreadsheetFormulaEvaluator.GetUsedBounds(sheet);
            _usedBoundsCache[sheet.Name] = bounds;
        }
        return bounds;
    }

    /// <summary>Returns the next deterministic (SplitMix64) or system pseudo-random double in [0, 1).</summary>
    public double NextDouble()
    {
        if (!_useDeterministicRng) return Random.Shared.NextDouble();

        ulong z = (_rngState += 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 11) * (1.0 / (1UL << 53));
    }

    public bool TryEnterRecursion()
    {
        if (_recursionDepth >= Options.MaxRecursionDepth) return false;
        _recursionDepth++;
        return true;
    }

    public void ExitRecursion()
    {
        if (_recursionDepth > 0) _recursionDepth--;
    }

    public void PushScope(IReadOnlyDictionary<string, FormulaValue>? initialBindings = null)
    {
        Dictionary<string, FormulaValue> frame;
        if (_scopeDepth < _scopes.Count)
        {
            frame = _scopes[_scopeDepth];
        }
        else
        {
            frame = new Dictionary<string, FormulaValue>(4, StringComparer.OrdinalIgnoreCase);
            _scopes.Add(frame);
        }

        _scopeDepth++;
        if (initialBindings is not null && initialBindings.Count > 0)
        {
            foreach (KeyValuePair<string, FormulaValue> kvp in initialBindings)
            {
                frame[NormalizeLocalName(kvp.Key)] = kvp.Value;
            }
        }
    }

    public int IsolateScope()
    {
        int prevBase = _scopeBase;
        _scopeBase = _scopeDepth;
        return prevBase;
    }

    public void RestoreScope(int previousBase) => _scopeBase = previousBase;

    public void PopScope()
    {
        if (_scopeDepth > _scopeBase)
        {
            _scopeDepth--;
            _scopes[_scopeDepth].Clear();
        }
    }

    public void SetLocalVariable(string name, FormulaValue value)
    {
        if (_scopeDepth <= _scopeBase) PushScope();
        _scopes[_scopeDepth - 1][NormalizeLocalName(name)] = value;
    }

    public bool TryResolveLocalVariable(string name, out FormulaValue value)
    {
        if (_scopeDepth <= _scopeBase)
        {
            value = FormulaValue.Empty;
            return false;
        }

        string normalized = NormalizeLocalName(name);
        for (int i = _scopeDepth - 1; i >= _scopeBase; i--)
        {
            if (_scopes[i].TryGetValue(normalized, out value)) return true;
        }

        value = FormulaValue.Empty;
        return false;
    }

    public IReadOnlyDictionary<string, FormulaValue> CaptureCurrentScope()
    {
        if (_scopeDepth <= _scopeBase) return EmptyScope;
        var captured = new Dictionary<string, FormulaValue>(StringComparer.OrdinalIgnoreCase);
        for (int i = _scopeBase; i < _scopeDepth; i++)
        {
            foreach (KeyValuePair<string, FormulaValue> kvp in _scopes[i]) captured[kvp.Key] = kvp.Value;
        }
        return captured;
    }

    internal static string NormalizeLocalName(string name)
    {
        ReadOnlySpan<char> span = name.AsSpan().Trim();
        if (span.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase)) span = span[6..];
        return span.Length == name.Length ? name : span.ToString();
    }

    public FormulaValue EvaluateExpression(string sheetName, string formula)
    {
        string prevSheet = ActiveSheetName;
        ActiveSheetName = sheetName;
        try
        {
            FormulaExpression? expr = SpreadsheetFormulaEvaluator.ParseFormulaExpression(formula, out string? errorCode);
            if (expr is null) return FormulaValue.FromError(errorCode ?? FormulaValue.ValueError);
            return Eval(expr, sheetName);
        }
        finally
        {
            ActiveSheetName = prevSheet;
        }
    }

    public FormulaValue EvaluateCell(string sheetName, int row1Based, int col1Based)
    {
        if (Workbook.TryGetSheet(sheetName, out WorksheetReadData? sheet) && sheet is not null)
            return EvaluateSheetCell(sheet, row1Based, col1Based);

        if (TryResolveExternalCellValue(sheetName, row1Based, col1Based, out FormulaValue extVal))
            return extVal;

        return FormulaValue.FromError(FormulaValue.RefError);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FormulaValue EvaluateSheetCell(WorksheetReadData sheet, int row1Based, int col1Based)
    {
        if (sheet.HasDenseConstants)
        {
            FormulaValue constant = sheet.GetDenseConstant(row1Based, col1Based);
            if (_spilledCells.Count == 0 || constant.Kind != FormulaValueKind.Empty)
            {
                return constant;
            }

            return _spilledCells.TryGetValue(new CellKey(sheet.Name, row1Based, col1Based), out FormulaValue denseSpilled)
                ? denseSpilled
                : FormulaValue.Empty;
        }

        return EvaluateSheetCellSlow(sheet, row1Based, col1Based);
    }

    private FormulaValue EvaluateSheetCellSlow(WorksheetReadData sheet, int row1Based, int col1Based)
    {
        long packedKey = PackCellKey(sheet.SheetIndex, row1Based, col1Based);
        if (_cache.TryGetValue(packedKey, out FormulaValue cached)) return cached;

        SpreadsheetCellData? cell = sheet.GetCell(row1Based, col1Based);
        if (cell is null || !cell.HasFormula)
        {
            if (_spilledCells.Count > 0 &&
                _spilledCells.TryGetValue(new CellKey(sheet.Name, row1Based, col1Based), out FormulaValue spilled))
            {
                return spilled;
            }

            // If this cell lies inside a previously saved array/spill range from an upstream formula,
            // evaluate that origin first so live spilled values override stale cached XML values,
            // and shrunk spills return Empty rather than stale cached values.
            if (sheet.HasAnySavedArrayFormulaRef &&
                TryFindSavedSpillOrigin(sheet, row1Based, col1Based, out CellKey savedOrigin))
            {
                long originPacked = PackCellKey(sheet.SheetIndex, savedOrigin.Row, savedOrigin.Col);
                if (!_cache.ContainsKey(originPacked) && !_activeStack.Contains(originPacked))
                {
                    EvaluateSheetCellSlow(sheet, savedOrigin.Row, savedOrigin.Col);
                }
                return _spilledCells.TryGetValue(new CellKey(sheet.Name, row1Based, col1Based), out FormulaValue savedSpilled)
                    ? savedSpilled
                    : FormulaValue.Empty;
            }

            if (cell is null || cell.IsEmpty)
            {
                if (sheet.HasAnyFormulaCell)
                {
                    TryMaterializeUpstreamSpills(sheet, row1Based, col1Based);
                    if (_spilledCells.Count > 0 &&
                        _spilledCells.TryGetValue(new CellKey(sheet.Name, row1Based, col1Based), out FormulaValue matSpilled))
                    {
                        return matSpilled;
                    }
                }
                return FormulaValue.Empty;
            }

            return CellToFormulaValue(cell);
        }

        if (!_activeStack.Add(packedKey))
        {
            if (_speculativeDepth > 0) _cycleHitCounter++;
            return FormulaValue.FromError(FormulaValue.CircularRefError);
        }

        string prevSheet = ActiveSheetName;
        int prevRow = CurrentRow, prevCol = CurrentCol;
        int prevScopeBase = IsolateScope();
        int cyclesBefore = _cycleHitCounter;
        ActiveSheetName = sheet.Name;
        CurrentRow = row1Based;
        CurrentCol = col1Based;

        try
        {
            FormulaValue evaluated = cell.PreParsedAst is { } ast
                ? Eval(ast, sheet.Name)
                : EvaluateExpression(sheet.Name, cell.Formula!);

            bool taintedBySpeculativeCycle = _speculativeDepth > 0 && _cycleHitCounter > cyclesBefore;
            if (!taintedBySpeculativeCycle)
            {
                if (evaluated.Kind == FormulaValueKind.Array && evaluated.RawArray is { } matrix)
                {
                    evaluated = RegisterDynamicArraySpill(sheet, new CellKey(sheet.Name, row1Based, col1Based), matrix, evaluated);
                }

                _cache[packedKey] = evaluated;
            }
            return evaluated;
        }
        finally
        {
            RestoreScope(prevScopeBase);
            ActiveSheetName = prevSheet;
            CurrentRow = prevRow;
            CurrentCol = prevCol;
            _activeStack.Remove(packedKey);
        }
    }

    private FormulaValue RegisterDynamicArraySpill(
        WorksheetReadData sheet,
        CellKey originKey,
        FormulaValue[,] matrix,
        FormulaValue arrayValue)
    {
        int rows = matrix.GetLength(0);
        int cols = matrix.GetLength(1);
        if ((long)rows * cols > Options.MaxArrayElements) return FormulaValue.FromError(FormulaValue.CalcError);

        if (rows == 1 && cols == 1)
        {
            _spillOrigins[originKey] = new FormulaArea(sheet.Name, originKey.Row, originKey.Col, originKey.Row, originKey.Col);
            return matrix[0, 0];
        }

        int endRow = originKey.Row + rows - 1;
        int endCol = originKey.Col + cols - 1;
        if (endRow > A1CellAddress.MaxRow || endCol > A1CellAddress.MaxColumn)
            return FormulaValue.FromError(FormulaValue.SpillError);

        SpreadsheetCellData? originCell = sheet.GetCell(originKey.Row, originKey.Col);
        A1Range? savedSpillRange = null;
        if (!string.IsNullOrWhiteSpace(originCell?.ArrayFormulaRef) &&
            A1Range.TryParse(originCell.ArrayFormulaRef, out A1Range parsedSpill))
        {
            savedSpillRange = parsedSpill;
        }

        for (int dr = 0; dr < rows; dr++)
        {
            for (int dc = 0; dc < cols; dc++)
            {
                if (dr == 0 && dc == 0) continue;
                int tr = originKey.Row + dr, tc = originKey.Col + dc;
                bool withinSavedSpill = savedSpillRange.HasValue &&
                    tr >= savedSpillRange.Value.Start.Row && tr <= savedSpillRange.Value.End.Row &&
                    tc >= savedSpillRange.Value.Start.Column && tc <= savedSpillRange.Value.End.Column;
                SpreadsheetCellData? existing = sheet.GetCell(tr, tc);
                if (!withinSavedSpill && existing is not null && (!existing.IsEmpty || existing.HasFormula))
                    return FormulaValue.FromError(FormulaValue.SpillError);
                if (_spilledCells.ContainsKey(new CellKey(sheet.Name, tr, tc)))
                    return FormulaValue.FromError(FormulaValue.SpillError);
            }
        }

        _spillOrigins[originKey] = new FormulaArea(sheet.Name, originKey.Row, originKey.Col, endRow, endCol);
        if (_spillMaxBounds.TryGetValue(sheet.Name, out (int MaxRow, int MaxCol) curMax))
            _spillMaxBounds[sheet.Name] = (Math.Max(curMax.MaxRow, endRow), Math.Max(curMax.MaxCol, endCol));
        else
            _spillMaxBounds[sheet.Name] = (endRow, endCol);

        for (int dr = 0; dr < rows; dr++)
        {
            for (int dc = 0; dc < cols; dc++)
            {
                if (dr == 0 && dc == 0) continue;
                _spilledCells[new CellKey(sheet.Name, originKey.Row + dr, originKey.Col + dc)] = matrix[dr, dc].AsScalar();
            }
        }

        return arrayValue;
    }

    private bool TryFindSavedSpillOrigin(WorksheetReadData sheet, int row, int col, out CellKey originKey)
    {
        if (!_savedSpillIndex.TryGetValue(sheet.Name, out List<(int OriginRow, int OriginCol, A1Range Range)>? list))
        {
            list = new List<(int, int, A1Range)>();
            foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellData> kvp in sheet.CoordLookup)
            {
                if (!kvp.Value.HasFormula || string.IsNullOrWhiteSpace(kvp.Value.ArrayFormulaRef)) continue;
                if (A1Range.TryParse(kvp.Value.ArrayFormulaRef, out A1Range parsed) &&
                    (parsed.End.Row > parsed.Start.Row || parsed.End.Column > parsed.Start.Column))
                {
                    list.Add((kvp.Key.Row, kvp.Key.Col, parsed));
                }
            }
            _savedSpillIndex[sheet.Name] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            (int orow, int ocol, A1Range rng) = list[i];
            if (row == orow && col == ocol) continue;
            if (row >= rng.Start.Row && row <= rng.End.Row && col >= rng.Start.Column && col <= rng.End.Column)
            {
                originKey = new CellKey(sheet.Name, orow, ocol);
                return true;
            }
        }

        originKey = default;
        return false;
    }

    internal (int MaxRow, int MaxCol) GetSpillMaxBounds(string sheetName) =>
        _spillMaxBounds.TryGetValue(sheetName, out (int MaxRow, int MaxCol) bounds) ? bounds : (0, 0);

    private void TryMaterializeUpstreamSpills(WorksheetReadData sheet, int targetRow, int targetCol)
    {
        if (_speculativeDepth >= 4) return;
        _speculativeDepth++;
        try
        {
            foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellData> kvp in sheet.CoordLookup)
            {
                if (!kvp.Value.HasFormula || kvp.Key.Row > targetRow || kvp.Key.Col > targetCol) continue;
                long candidatePacked = PackCellKey(sheet.SheetIndex, kvp.Key.Row, kvp.Key.Col);
                if (_cache.ContainsKey(candidatePacked) || _activeStack.Contains(candidatePacked)) continue;

                EvaluateSheetCellSlow(sheet, kvp.Key.Row, kvp.Key.Col);
                if (_spilledCells.ContainsKey(new CellKey(sheet.Name, targetRow, targetCol))) return;
            }
        }
        finally
        {
            _speculativeDepth--;
        }
    }

    private void TryMaterializeSpillsForFullRange(
        WorksheetReadData sheet,
        int endRow,
        int endCol,
        bool isFullCol,
        bool isFullRow)
    {
        if (!sheet.HasAnyFormulaCell || _speculativeDepth >= 4) return;
        _speculativeDepth++;
        try
        {
            foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellData> kvp in sheet.CoordLookup)
            {
                if (!kvp.Value.HasFormula) continue;
                if (isFullCol && kvp.Key.Col > endCol) continue;
                if (isFullRow && kvp.Key.Row > endRow) continue;

                long candidatePacked = PackCellKey(sheet.SheetIndex, kvp.Key.Row, kvp.Key.Col);
                if (_cache.ContainsKey(candidatePacked) || _activeStack.Contains(candidatePacked)) continue;

                EvaluateSheetCellSlow(sheet, kvp.Key.Row, kvp.Key.Col);
            }
        }
        finally
        {
            _speculativeDepth--;
        }
    }

    public FormulaValue Eval(FormulaExpression expr, string currentSheet)
    {
        switch (expr)
        {
            case FormulaLiteralExpression lit: return lit.Value;
            case FormulaErrorExpression err: return FormulaValue.FromError(err.ErrorCode);
            case FormulaOmittedArgumentExpression: return FormulaValue.Omitted;
            case FormulaUnionExpression: return FormulaValue.FromError(FormulaValue.ValueError);
        }

        if (_evalDepth >= MaxEvalDepth) return FormulaValue.FromError(FormulaValue.NumError);
        _evalDepth++;
        try
        {
            return expr switch
            {
                FormulaArrayLiteralExpression arrLit => EvalArrayLiteral(arrLit, currentSheet),
                FormulaCellReferenceExpression cellRef => EvalCellRef(cellRef, currentSheet),
                FormulaRangeReferenceExpression or FormulaStructuredReferenceExpression or FormulaSpillRangeExpression
                    => EvalReferenceAsValue(expr, currentSheet),
                FormulaNameExpression nameExpr => EvalName(nameExpr, currentSheet),
                FormulaImplicitIntersectionExpression imp => EvalImplicitIntersection(imp.Operand, currentSheet),
                FormulaUnaryExpression unary => EvalUnary(unary, currentSheet),
                FormulaBinaryExpression bin => EvalBinary(bin, currentSheet),
                FormulaFunctionCallExpression call => EvalFunctionCall(call, currentSheet),
                FormulaInvokeExpression invoke => EvalInvoke(invoke, currentSheet),
                _ => FormulaValue.FromError(FormulaValue.ValueError)
            };
        }
        finally
        {
            _evalDepth--;
        }
    }

    private FormulaValue EvalCellRef(FormulaCellReferenceExpression cellRef, string currentSheet)
    {
        if (cellRef.EndSheet is not null) return FormulaValue.FromError(FormulaValue.ValueError);
        FormulaValue cv = EvaluateCell(cellRef.StartSheet ?? currentSheet, cellRef.Row1Based, cellRef.Column1Based);
        return cv.Kind == FormulaValueKind.Array ? cv.AsScalar() : cv;
    }

    private FormulaValue EvalArrayLiteral(FormulaArrayLiteralExpression arrLit, string currentSheet)
    {
        int rows = arrLit.Rows.Count;
        if (rows == 0) return FormulaValue.FromError(FormulaValue.CalcError);
        int cols = arrLit.Rows[0].Count;
        if (cols == 0 || (long)rows * cols > Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var matrix = new FormulaValue[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            if (arrLit.Rows[r].Count != cols) return FormulaValue.FromError(FormulaValue.ValueError);
            for (int c = 0; c < cols; c++) matrix[r, c] = Eval(arrLit.Rows[r][c], currentSheet).AsScalar();
        }
        return FormulaValue.WrapArray(matrix);
    }

    private FormulaValue EvalReferenceAsValue(FormulaExpression expr, string currentSheet)
    {
        if (TryResolveDirectSingleArea(expr, currentSheet, out WorksheetReadData? directWs, out FormulaArea directArea, out string? directErr))
        {
            return MaterializeSingleAreaValue(directWs!, directArea);
        }
        if (directErr is not null)
        {
            return FormulaValue.FromError(directErr);
        }

        if (expr is FormulaRangeReferenceExpression extRange &&
            extRange.EndSheet is null &&
            extRange.StartSheet is not null &&
            !extRange.IsFullColumn &&
            !extRange.IsFullRow &&
            TryMaterializeExternalAreaValue(
                new FormulaArea(extRange.StartSheet, extRange.StartRow, extRange.StartColumn, extRange.EndRow, extRange.EndColumn),
                out FormulaValue extRangeVal))
        {
            return extRangeVal;
        }

        if (!TryResolveReference(expr, currentSheet, out FormulaReference reference, out string? errorCode))
            return FormulaValue.FromError(errorCode ?? FormulaValue.RefError);
        if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);

        FormulaArea area = reference.Areas[0];
        if (!Workbook.TryGetSheet(area.SheetName, out WorksheetReadData? ws) || ws is null)
        {
            if (TryMaterializeExternalAreaValue(area, out FormulaValue extAreaVal))
                return extAreaVal;
            return FormulaValue.FromError(FormulaValue.RefError);
        }
        return MaterializeSingleAreaValue(ws, area);
    }

    private FormulaValue MaterializeSingleAreaValue(WorksheetReadData ws, FormulaArea area)
    {
        if (area.RowCount == 1 && area.ColCount == 1)
        {
            FormulaValue cellVal = EvaluateSheetCell(ws, area.StartRow, area.StartCol);
            return cellVal.Kind == FormulaValueKind.Array ? cellVal.AsScalar() : cellVal;
        }

        if ((long)area.RowCount * area.ColCount > Options.MaxArrayElements)
            return FormulaValue.FromError(FormulaValue.CalcError);

        var matrix = new FormulaValue[area.RowCount, area.ColCount];
        for (int r = 0; r < area.RowCount; r++)
        {
            for (int c = 0; c < area.ColCount; c++)
            {
                FormulaValue v = EvaluateSheetCell(ws, area.StartRow + r, area.StartCol + c);
                matrix[r, c] = v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
            }
        }
        return FormulaValue.WrapArray(matrix);
    }

    private FormulaValue EvalName(FormulaNameExpression nameExpr, string currentSheet)
    {
        if (nameExpr.SheetName is null && TryResolveLocalVariable(nameExpr.Name, out FormulaValue localVal))
            return localVal;

        if (!TryFindDefinedName(nameExpr.Name, nameExpr.SheetName ?? currentSheet, nameExpr.SheetName is not null, out SpreadsheetDefinedName? def) ||
            def is null)
        {
            return FormulaValue.FromError(FormulaValue.NameError);
        }

        string guardKey = $"{def.LocalSheetId?.ToString(CultureInfo.InvariantCulture) ?? "G"}:{def.Name}";
        if (!_activeDefinedNames.Add(guardKey))
        {
            if (_speculativeDepth > 0) _cycleHitCounter++;
            return FormulaValue.FromError(FormulaValue.CircularRefError);
        }
        if (!TryEnterRecursion())
        {
            _activeDefinedNames.Remove(guardKey);
            return FormulaValue.FromError(FormulaValue.NumError);
        }

        int prevScopeBase = IsolateScope();
        try
        {
            string evalSheet = def.LocalSheetId.HasValue && def.LocalSheetId.Value >= 0 && def.LocalSheetId.Value < Workbook.Sheets.Count
                ? Workbook.Sheets[def.LocalSheetId.Value].Name
                : (nameExpr.SheetName ?? currentSheet);
            return EvaluateExpression(evalSheet, def.Formula);
        }
        finally
        {
            RestoreScope(prevScopeBase);
            ExitRecursion();
            _activeDefinedNames.Remove(guardKey);
        }
    }

    private FormulaValue EvalImplicitIntersection(FormulaExpression operand, string currentSheet)
    {
        if (TryResolveReference(operand, currentSheet, out FormulaReference reference, out _))
        {
            if (reference.Areas.Count != 1) return FormulaValue.FromError(FormulaValue.ValueError);
            FormulaArea area = reference.Areas[0];
            if (reference.IsFullColumn || reference.IsFullRow)
            {
                if (reference.IsFullColumn && !reference.IsFullRow && area.ColCount == 1 &&
                    CurrentRow >= 1 && CurrentRow <= A1CellAddress.MaxRow)
                {
                    FormulaValue v = EvaluateCell(area.SheetName, CurrentRow, area.StartCol);
                    return v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
                }
                if (reference.IsFullRow && !reference.IsFullColumn && area.RowCount == 1 &&
                    CurrentCol >= 1 && CurrentCol <= A1CellAddress.MaxColumn)
                {
                    FormulaValue v = EvaluateCell(area.SheetName, area.StartRow, CurrentCol);
                    return v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
                }
                return FormulaValue.FromError(FormulaValue.ValueError);
            }
            if (area.RowCount == 1 && area.ColCount == 1)
            {
                FormulaValue v = EvaluateCell(area.SheetName, area.StartRow, area.StartCol);
                return v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
            }
            if (area.ColCount == 1 && CurrentRow >= area.StartRow && CurrentRow <= area.EndRow)
            {
                FormulaValue v = EvaluateCell(area.SheetName, CurrentRow, area.StartCol);
                return v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
            }
            if (area.RowCount == 1 && CurrentCol >= area.StartCol && CurrentCol <= area.EndCol)
            {
                FormulaValue v = EvaluateCell(area.SheetName, area.StartRow, CurrentCol);
                return v.Kind == FormulaValueKind.Array ? v.AsScalar() : v;
            }
            return FormulaValue.FromError(FormulaValue.ValueError);
        }

        FormulaValue val = Eval(operand, currentSheet);
        return val.Kind == FormulaValueKind.Array ? val.AsScalar() : val;
    }

    private FormulaValue EvalUnary(FormulaUnaryExpression unary, string currentSheet)
    {
        FormulaValue operand = Eval(unary.Operand, currentSheet);
        if (operand.Kind != FormulaValueKind.Array)
        {
            return ApplyScalarUnary(unary.Operator, operand);
        }
        return SpreadsheetFormulaEvaluator.BroadcastUnary(operand, v => ApplyScalarUnary(unary.Operator, v), Options.MaxArrayElements);
    }

    private static FormulaValue ApplyScalarUnary(FormulaUnaryOperator op, FormulaValue v)
    {
        if (v.IsError) return v;
        if (op == FormulaUnaryOperator.Plus && v.Kind == FormulaValueKind.Text && !v.TryAsNumber(out _)) return v;
        if (!v.TryAsNumber(out double num)) return FormulaValue.FromError(FormulaValue.ValueError);

        return op switch
        {
            FormulaUnaryOperator.Minus => FormulaValue.FromNumber(-num),
            FormulaUnaryOperator.Percent => FormulaValue.FromNumber(num / 100.0),
            _ => FormulaValue.FromNumber(num)
        };
    }

    private FormulaValue EvalBinary(FormulaBinaryExpression bin, string currentSheet)
    {
        if (bin.Operator is FormulaBinaryOperator.Range or FormulaBinaryOperator.Intersection)
            return EvalReferenceAsValue(bin, currentSheet);

        if (_evalDepth >= 32 &&
            bin.Left is FormulaBinaryExpression { Operator: not (FormulaBinaryOperator.Range or FormulaBinaryOperator.Intersection) })
        {
            return EvalBinaryChain(bin, currentSheet);
        }

        FormulaValue left = Eval(bin.Left, currentSheet);
        FormulaValue right = Eval(bin.Right, currentSheet);
        if (left.Kind != FormulaValueKind.Array && right.Kind != FormulaValueKind.Array)
        {
            return ApplyScalarBinary(bin.Operator, left, right);
        }

        return SpreadsheetFormulaEvaluator.BroadcastBinary(
            left, right, (l, r) => ApplyScalarBinary(bin.Operator, l, r), Options.MaxArrayElements);
    }

    private FormulaValue EvalBinaryChain(FormulaBinaryExpression root, string currentSheet)
    {
        var stack = new Stack<FormulaBinaryExpression>();
        FormulaExpression current = root;
        while (current is FormulaBinaryExpression b &&
               b.Operator is not (FormulaBinaryOperator.Range or FormulaBinaryOperator.Intersection))
        {
            stack.Push(b);
            current = b.Left;
        }

        FormulaValue acc = Eval(current, currentSheet);
        while (stack.Count > 0)
        {
            FormulaBinaryExpression node = stack.Pop();
            FormulaValue right = Eval(node.Right, currentSheet);
            if (acc.Kind != FormulaValueKind.Array && right.Kind != FormulaValueKind.Array)
            {
                acc = ApplyScalarBinary(node.Operator, acc, right);
            }
            else
            {
                acc = SpreadsheetFormulaEvaluator.BroadcastBinary(
                    acc, right, (l, r) => ApplyScalarBinary(node.Operator, l, r), Options.MaxArrayElements);
            }
        }

        return acc;
    }

    private static FormulaValue ApplyScalarBinary(FormulaBinaryOperator op, FormulaValue left, FormulaValue right)
    {
        if (left.IsError) return left;
        if (right.IsError) return right;
        if (op == FormulaBinaryOperator.Concat) return FormulaValue.FromText(left.AsString() + right.AsString());

        if (op is FormulaBinaryOperator.Equal or FormulaBinaryOperator.NotEqual
            or FormulaBinaryOperator.Less or FormulaBinaryOperator.LessEqual
            or FormulaBinaryOperator.Greater or FormulaBinaryOperator.GreaterEqual)
        {
            int cmp = SpreadsheetFormulaEvaluator.CompareValues(left, right);
            bool res = op switch
            {
                FormulaBinaryOperator.Equal => cmp == 0,
                FormulaBinaryOperator.NotEqual => cmp != 0,
                FormulaBinaryOperator.Less => cmp < 0,
                FormulaBinaryOperator.LessEqual => cmp <= 0,
                FormulaBinaryOperator.Greater => cmp > 0,
                _ => cmp >= 0
            };
            return FormulaValue.FromBoolean(res);
        }

        if (!left.TryAsNumber(out double lNum) || !right.TryAsNumber(out double rNum))
            return FormulaValue.FromError(FormulaValue.ValueError);

        return op switch
        {
            FormulaBinaryOperator.Add => FormulaValue.FromNumber(lNum + rNum),
            FormulaBinaryOperator.Subtract => FormulaValue.FromNumber(lNum - rNum),
            FormulaBinaryOperator.Multiply => FormulaValue.FromNumber(lNum * rNum),
            FormulaBinaryOperator.Divide => rNum == 0.0
                ? FormulaValue.FromError(FormulaValue.DivZeroError)
                : FormulaValue.FromNumber(lNum / rNum),
            FormulaBinaryOperator.Power => (lNum == 0.0 && rNum == 0.0)
                ? FormulaValue.FromError(FormulaValue.NumError)
                : (lNum == 0.0 && rNum < 0.0)
                    ? FormulaValue.FromError(FormulaValue.DivZeroError)
                    : FormulaValue.FromNumber(Math.Pow(lNum, rNum)),
            _ => FormulaValue.FromError(FormulaValue.ValueError)
        };
    }

    private FormulaValue EvalFunctionCall(FormulaFunctionCallExpression call, string currentSheet)
    {
        if (_scopeDepth > _scopeBase)
        {
            if (TryResolveLocalVariable(call.RawFunctionName, out FormulaValue localCallee) && localCallee.IsLambda)
                return InvokeEvaluatedArguments(localCallee, call.Arguments, currentSheet);
            if (TryResolveLocalVariable(call.FunctionName, out FormulaValue localCanonical) && localCanonical.IsLambda)
                return InvokeEvaluatedArguments(localCanonical, call.Arguments, currentSheet);
        }

        if (SpreadsheetFormulaEvaluator.TryGetFunction(call.FunctionName, out SpreadsheetFormulaEvaluator.FormulaFunction? fn) && fn is not null)
            return fn(this, currentSheet, call.Arguments);

        if (Workbook.DefinedNames.Count > 0 &&
            TryFindDefinedName(call.RawFunctionName, currentSheet, sheetOnly: false, out SpreadsheetDefinedName? def) && def is not null)
        {
            FormulaValue defVal = EvalName(new FormulaNameExpression(call.RawFunctionName), currentSheet);
            if (defVal.IsLambda) return InvokeEvaluatedArguments(defVal, call.Arguments, currentSheet);
        }

        return FormulaValue.FromError(FormulaValue.NameError);
    }

    private FormulaValue EvalInvoke(FormulaInvokeExpression invoke, string currentSheet)
    {
        FormulaValue callee = Eval(invoke.Callee, currentSheet);
        if (callee.IsError) return callee;
        return callee.IsLambda
            ? InvokeEvaluatedArguments(callee, invoke.Arguments, currentSheet)
            : FormulaValue.FromError(FormulaValue.ValueError);
    }

    private FormulaValue InvokeEvaluatedArguments(
        FormulaValue lambdaVal,
        IReadOnlyList<FormulaExpression> argExprs,
        string currentSheet)
    {
        var evaluated = new FormulaValue[argExprs.Count];
        for (int i = 0; i < argExprs.Count; i++)
        {
            evaluated[i] = argExprs[i] is FormulaOmittedArgumentExpression
                ? FormulaValue.Omitted
                : Eval(argExprs[i], currentSheet);
        }
        return SpreadsheetFormulaEvaluator.InvokeLambda(this, lambdaVal, evaluated, currentSheet);
    }

    private static FormulaValue CellToFormulaValue(SpreadsheetCellData cell) => cell.ValueType switch
    {
        SpreadsheetReadValueType.Empty => FormulaValue.Empty,
        SpreadsheetReadValueType.Number or SpreadsheetReadValueType.Date =>
            cell.TryGetDouble(out double d) ? FormulaValue.FromNumber(d) : FormulaValue.Empty,
        SpreadsheetReadValueType.Boolean =>
            cell.TryGetBoolean(out bool b) ? FormulaValue.FromBoolean(b) : FormulaValue.FromBoolean(false),
        SpreadsheetReadValueType.Error => FormulaValue.FromError(cell.RawValue ?? FormulaValue.ValueError),
        _ => FormulaValue.FromText(cell.RawValue ?? string.Empty)
    };
}
