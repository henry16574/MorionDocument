using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

internal sealed partial class EvalContext
{
    public bool TryResolveDirectSingleArea(
        FormulaExpression expr,
        string currentSheet,
        out WorksheetReadData? targetSheet,
        out FormulaArea area,
        out string? errorCode)
    {
        targetSheet = null;
        area = default;
        errorCode = null;

        if (expr is FormulaRangeReferenceExpression rangeRef)
        {
            if (rangeRef.EndSheet is not null)
            {
                return false;
            }

            if (!Workbook.TryGetSheet(rangeRef.StartSheet ?? currentSheet, out targetSheet) || targetSheet is null)
            {
                if (rangeRef.StartSheet is not null && TryMatchExternalWorkbookSheet(rangeRef.StartSheet, out _, out _))
                {
                    return false;
                }
                errorCode = FormulaValue.RefError;
                return false;
            }

            area = BoundAreaToSheet(
                targetSheet,
                rangeRef.StartRow, rangeRef.StartColumn,
                rangeRef.EndRow, rangeRef.EndColumn,
                rangeRef.IsFullColumn, rangeRef.IsFullRow);
            return true;
        }

        if (expr is FormulaCellReferenceExpression cellRef)
        {
            if (cellRef.EndSheet is not null)
            {
                return false;
            }

            if (!Workbook.TryGetSheet(cellRef.StartSheet ?? currentSheet, out targetSheet) || targetSheet is null)
            {
                if (cellRef.StartSheet is not null && TryMatchExternalWorkbookSheet(cellRef.StartSheet, out _, out _))
                {
                    return false;
                }
                errorCode = FormulaValue.RefError;
                return false;
            }

            area = new FormulaArea(
                targetSheet.Name,
                cellRef.Row1Based, cellRef.Column1Based,
                cellRef.Row1Based, cellRef.Column1Based);
            return true;
        }

        return false;
    }

    public bool TryResolveReference(
        FormulaExpression expr,
        string currentSheet,
        out FormulaReference reference,
        out string? errorCode)
    {
        reference = null!;
        errorCode = null;

        if (_evalDepth >= MaxEvalDepth)
        {
            errorCode = FormulaValue.NumError;
            return false;
        }

        _evalDepth++;
        try
        {
            switch (expr)
            {
                case FormulaCellReferenceExpression cellRef:
                    return TryResolveSheetSpan(
                        cellRef.StartSheet ?? currentSheet,
                        cellRef.EndSheet,
                        cellRef.Row1Based, cellRef.Column1Based,
                        cellRef.Row1Based, cellRef.Column1Based,
                        isFullCol: false, isFullRow: false,
                        out reference, out errorCode);

                case FormulaRangeReferenceExpression rangeRef:
                    return TryResolveSheetSpan(
                        rangeRef.StartSheet ?? currentSheet,
                        rangeRef.EndSheet,
                        rangeRef.StartRow, rangeRef.StartColumn,
                        rangeRef.EndRow, rangeRef.EndColumn,
                        rangeRef.IsFullColumn, rangeRef.IsFullRow,
                        out reference, out errorCode);

                case FormulaUnionExpression union:
                    var allAreas = new List<FormulaArea>();
                    for (int i = 0; i < union.Areas.Count; i++)
                    {
                        if (!TryResolveReference(union.Areas[i], currentSheet, out FormulaReference sub, out errorCode))
                        {
                            return false;
                        }
                        allAreas.AddRange(sub.Areas);
                    }
                    reference = new FormulaReference(allAreas);
                    return true;

                case FormulaBinaryExpression { Operator: FormulaBinaryOperator.Range } rangeBin:
                    if (!TryResolveReference(rangeBin.Left, currentSheet, out FormulaReference leftRef, out errorCode) ||
                        !TryResolveReference(rangeBin.Right, currentSheet, out FormulaReference rightRef, out errorCode))
                    {
                        return false;
                    }
                    if (leftRef.Areas.Count == 0 || rightRef.Areas.Count == 0)
                    {
                        errorCode = FormulaValue.RefError;
                        return false;
                    }
                    FormulaArea la = leftRef.Areas[0];
                    FormulaArea ra = rightRef.Areas[^1];
                    if (!StringComparer.OrdinalIgnoreCase.Equals(la.SheetName, ra.SheetName))
                    {
                        errorCode = FormulaValue.ValueError;
                        return false;
                    }
                    bool rangeFullCol = leftRef.IsFullColumn || rightRef.IsFullColumn;
                    bool rangeFullRow = leftRef.IsFullRow || rightRef.IsFullRow;
                    reference = new FormulaReference(
                        [new FormulaArea(
                            la.SheetName,
                            Math.Min(la.StartRow, ra.StartRow),
                            Math.Min(la.StartCol, ra.StartCol),
                            Math.Max(la.EndRow, ra.EndRow),
                            Math.Max(la.EndCol, ra.EndCol))],
                        rangeFullCol,
                        rangeFullRow);
                    return true;

                case FormulaBinaryExpression { Operator: FormulaBinaryOperator.Intersection } interBin:
                    if (!TryResolveReference(interBin.Left, currentSheet, out FormulaReference iLeft, out errorCode) ||
                        !TryResolveReference(interBin.Right, currentSheet, out FormulaReference iRight, out errorCode))
                    {
                        return false;
                    }
                    var overlaps = new List<FormulaArea>();
                    bool resFullCol = iLeft.IsFullColumn && iRight.IsFullColumn;
                    bool resFullRow = iLeft.IsFullRow && iRight.IsFullRow;
                    for (int i = 0; i < iLeft.Areas.Count; i++)
                    {
                        FormulaArea a = iLeft.Areas[i];
                        int aStartRow = iLeft.IsFullColumn ? 1 : a.StartRow;
                        int aEndRow = iLeft.IsFullColumn ? A1CellAddress.MaxRow : a.EndRow;
                        int aStartCol = iLeft.IsFullRow ? 1 : a.StartCol;
                        int aEndCol = iLeft.IsFullRow ? A1CellAddress.MaxColumn : a.EndCol;
                        for (int j = 0; j < iRight.Areas.Count; j++)
                        {
                            FormulaArea b = iRight.Areas[j];
                            if (!StringComparer.OrdinalIgnoreCase.Equals(a.SheetName, b.SheetName)) continue;
                            int bStartRow = iRight.IsFullColumn ? 1 : b.StartRow;
                            int bEndRow = iRight.IsFullColumn ? A1CellAddress.MaxRow : b.EndRow;
                            int bStartCol = iRight.IsFullRow ? 1 : b.StartCol;
                            int bEndCol = iRight.IsFullRow ? A1CellAddress.MaxColumn : b.EndCol;
                            int sr = Math.Max(aStartRow, bStartRow);
                            int sc = Math.Max(aStartCol, bStartCol);
                            int er = Math.Min(aEndRow, bEndRow);
                            int ec = Math.Min(aEndCol, bEndCol);
                            if (sr <= er && sc <= ec)
                            {
                                if ((resFullCol || resFullRow) &&
                                    Workbook.TryGetSheet(a.SheetName, out WorksheetReadData? overlapSheet) &&
                                    overlapSheet is not null)
                                {
                                    overlaps.Add(BoundAreaToSheet(overlapSheet, sr, sc, er, ec, resFullCol, resFullRow));
                                }
                                else
                                {
                                    overlaps.Add(new FormulaArea(a.SheetName, sr, sc, er, ec));
                                }
                            }
                        }
                    }
                    if (overlaps.Count == 0)
                    {
                        errorCode = FormulaValue.NullError;
                        return false;
                    }
                    reference = new FormulaReference(overlaps, resFullCol, resFullRow);
                    return true;

                case FormulaSpillRangeExpression spill:
                    return TryResolveSpillReference(spill.Anchor, currentSheet, out reference, out errorCode);

                case FormulaNameExpression nameExpr:
                    return TryResolveDefinedNameReference(nameExpr, currentSheet, out reference, out errorCode);

                case FormulaStructuredReferenceExpression tableRef:
                    return TryResolveStructuredReference(tableRef, currentSheet, out reference, out errorCode);

                case FormulaFunctionCallExpression call:
                    return TryResolveFunctionReference(call, currentSheet, out reference, out errorCode);

                default:
                    return false;
            }
        }
        finally
        {
            _evalDepth--;
        }
    }

    private bool TryResolveSheetSpan(
        string startSheetName,
        string? endSheetName,
        int startRow, int startCol, int endRow, int endCol,
        bool isFullCol, bool isFullRow,
        out FormulaReference reference,
        out string? errorCode)
    {
        reference = null!;
        errorCode = null;

        if (!Workbook.TryGetSheet(startSheetName, out WorksheetReadData? startSheet) || startSheet is null)
        {
            if (endSheetName is null && TryMatchExternalWorkbookSheet(startSheetName, out _, out _))
            {
                return false;
            }
            errorCode = FormulaValue.RefError;
            return false;
        }

        if (endSheetName is null)
        {
            FormulaArea area = BoundAreaToSheet(startSheet, startRow, startCol, endRow, endCol, isFullCol, isFullRow);
            reference = new FormulaReference([area], isFullCol, isFullRow);
            return true;
        }

        if (!Workbook.TryGetSheet(endSheetName, out WorksheetReadData? endSheet) || endSheet is null)
        {
            errorCode = FormulaValue.RefError;
            return false;
        }

        int lo = Math.Min(startSheet.SheetIndex, endSheet.SheetIndex);
        int hi = Math.Max(startSheet.SheetIndex, endSheet.SheetIndex);
        var areas = new List<FormulaArea>(hi - lo + 1);
        for (int s = lo; s <= hi; s++)
        {
            WorksheetReadData ws = Workbook.Sheets[s];
            areas.Add(BoundAreaToSheet(ws, startRow, startCol, endRow, endCol, isFullCol, isFullRow));
        }

        reference = new FormulaReference(areas, isFullCol, isFullRow);
        return true;
    }

    private FormulaArea BoundAreaToSheet(
        WorksheetReadData ws,
        int startRow, int startCol, int endRow, int endCol,
        bool isFullCol, bool isFullRow)
    {
        if (!isFullCol && !isFullRow)
        {
            return new FormulaArea(ws.Name, startRow, startCol, endRow, endCol);
        }

        if (ws.HasAnyFormulaCell)
        {
            TryMaterializeSpillsForFullRange(ws, endRow, endCol, isFullCol, isFullRow);
        }

        (int minR, int minC, int maxR, int maxC) = GetCachedUsedBounds(ws);
        (int spillMaxR, int spillMaxC) = GetSpillMaxBounds(ws.Name);
        if (spillMaxR > maxR) maxR = spillMaxR;
        if (spillMaxC > maxC) maxC = spillMaxC;
        if (isFullCol)
        {
            int r1 = maxR > 0 ? Math.Min(minR, 1) : 1;
            int r2 = maxR > 0 ? maxR : 1;
            return new FormulaArea(ws.Name, Math.Max(1, r1), startCol, r2, endCol);
        }

        int c1 = maxC > 0 ? Math.Min(minC, 1) : 1;
        int c2 = maxC > 0 ? maxC : 1;
        return new FormulaArea(ws.Name, startRow, Math.Max(1, c1), endRow, c2);
    }

    private bool TryResolveSpillReference(
        FormulaExpression anchorExpr,
        string currentSheet,
        out FormulaReference reference,
        out string? errorCode)
    {
        reference = null!;
        errorCode = null;
        if (!TryResolveReference(anchorExpr, currentSheet, out FormulaReference anchorRef, out errorCode) ||
            anchorRef.Areas.Count != 1)
        {
            errorCode ??= FormulaValue.RefError;
            return false;
        }

        FormulaArea a = anchorRef.Areas[0];
        FormulaValue anchorVal = EvaluateCell(a.SheetName, a.StartRow, a.StartCol);
        if (anchorVal.IsError && string.Equals(anchorVal.ErrorCode, FormulaValue.SpillError, StringComparison.Ordinal))
        {
            errorCode = FormulaValue.SpillError;
            return false;
        }

        var key = new CellKey(a.SheetName, a.StartRow, a.StartCol);
        if (_spillOrigins.TryGetValue(key, out FormulaArea spillArea))
        {
            reference = new FormulaReference([spillArea]);
            return true;
        }

        errorCode = FormulaValue.RefError;
        return false;
    }

    private bool TryResolveDefinedNameReference(
        FormulaNameExpression nameExpr,
        string currentSheet,
        out FormulaReference reference,
        out string? errorCode)
    {
        reference = null!;
        errorCode = null;
        if (nameExpr.SheetName is null && TryResolveLocalVariable(nameExpr.Name, out _))
        {
            return false;
        }

        if (!TryFindDefinedName(nameExpr.Name, nameExpr.SheetName ?? currentSheet, nameExpr.SheetName is not null, out SpreadsheetDefinedName? def) ||
            def is null)
        {
            return false;
        }

        string guardKey = $"REF:{def.LocalSheetId?.ToString(CultureInfo.InvariantCulture) ?? "G"}:{def.Name}";
        if (!_activeDefinedNames.Add(guardKey))
        {
            if (_speculativeDepth > 0) _cycleHitCounter++;
            errorCode = FormulaValue.CircularRefError;
            return false;
        }

        int prevScopeBase = IsolateScope();
        try
        {
            FormulaExpression? parsed = SpreadsheetFormulaEvaluator.ParseFormulaExpression(def.Formula, out _);
            if (parsed is null) return false;
            string evalSheet = def.LocalSheetId.HasValue && def.LocalSheetId.Value >= 0 && def.LocalSheetId.Value < Workbook.Sheets.Count
                ? Workbook.Sheets[def.LocalSheetId.Value].Name
                : (nameExpr.SheetName ?? currentSheet);
            return TryResolveReference(parsed, evalSheet, out reference, out errorCode);
        }
        finally
        {
            RestoreScope(prevScopeBase);
            _activeDefinedNames.Remove(guardKey);
        }
    }

    private bool TryFindDefinedName(string name, string sheetName, bool sheetOnly, out SpreadsheetDefinedName? match)
    {
        match = null;
        IReadOnlyList<SpreadsheetDefinedName> defs = Workbook.DefinedNames;
        if (defs.Count == 0) return false;

        int? targetSheetIdx = Workbook.TryGetSheet(sheetName, out WorksheetReadData? ws) && ws is not null
            ? ws.SheetIndex
            : null;

        SpreadsheetDefinedName? globalMatch = null;
        for (int i = 0; i < defs.Count; i++)
        {
            SpreadsheetDefinedName d = defs[i];
            if (!StringComparer.OrdinalIgnoreCase.Equals(d.Name, name)) continue;
            if (targetSheetIdx.HasValue && d.LocalSheetId == targetSheetIdx.Value)
            {
                match = d;
                return true;
            }
            if (!sheetOnly && !d.LocalSheetId.HasValue && globalMatch is null)
            {
                globalMatch = d;
            }
        }

        match = globalMatch;
        return match is not null;
    }

    private bool TryResolveStructuredReference(
        FormulaStructuredReferenceExpression tableRef,
        string currentSheet,
        out FormulaReference reference,
        out string? errorCode)
    {
        reference = null!;
        errorCode = null;

        SpreadsheetTableMetadata? table = FindTable(tableRef.TableName, currentSheet, CurrentRow, CurrentCol);
        if (table is null || !TryParseTableRange(table.RefA1, out int tStartRow, out int tStartCol, out int tEndRow, out int tEndCol))
        {
            errorCode = FormulaValue.RefError;
            return false;
        }

        int dataStartRow = table.HasHeaderRow ? tStartRow + 1 : tStartRow;
        int dataEndRow = table.HasTotalsRow ? tEndRow - 1 : tEndRow;

        int r1, r2;
        switch (tableRef.Scope)
        {
            case StructuredRefScope.Headers:
                if (!table.HasHeaderRow) { errorCode = FormulaValue.RefError; return false; }
                r1 = r2 = tStartRow;
                break;

            case StructuredRefScope.Totals:
                if (!table.HasTotalsRow) { errorCode = FormulaValue.RefError; return false; }
                r1 = r2 = tEndRow;
                break;

            case StructuredRefScope.HeadersAndData:
                if (!table.HasHeaderRow) { errorCode = FormulaValue.RefError; return false; }
                r1 = tStartRow;
                r2 = dataEndRow;
                if (r1 > r2) { errorCode = FormulaValue.RefError; return false; }
                break;

            case StructuredRefScope.DataAndTotals:
                if (!table.HasTotalsRow) { errorCode = FormulaValue.RefError; return false; }
                r1 = dataStartRow;
                r2 = tEndRow;
                if (r1 > r2) { errorCode = FormulaValue.RefError; return false; }
                break;

            case StructuredRefScope.All:
                r1 = tStartRow; r2 = tEndRow;
                break;

            case StructuredRefScope.ThisRow:
                if (CurrentRow < tStartRow || CurrentRow > tEndRow) { errorCode = FormulaValue.ValueError; return false; }
                r1 = r2 = CurrentRow;
                break;

            case StructuredRefScope.Invalid:
                errorCode = FormulaValue.RefError;
                return false;

            default:
                if (dataStartRow > dataEndRow) { errorCode = FormulaValue.RefError; return false; }
                r1 = dataStartRow; r2 = dataEndRow;
                break;
        }

        int c1 = tStartCol, c2 = tEndCol;
        if (!string.IsNullOrEmpty(tableRef.ColumnStart))
        {
            int idx1 = FindTableColumnIndex(table.ColumnNames, tableRef.ColumnStart);
            if (idx1 < 0) { errorCode = FormulaValue.RefError; return false; }
            int idx2 = idx1;
            if (!string.IsNullOrEmpty(tableRef.ColumnEnd))
            {
                idx2 = FindTableColumnIndex(table.ColumnNames, tableRef.ColumnEnd);
                if (idx2 < 0) { errorCode = FormulaValue.RefError; return false; }
            }
            c1 = tStartCol + Math.Min(idx1, idx2);
            c2 = tStartCol + Math.Max(idx1, idx2);
        }

        reference = new FormulaReference([new FormulaArea(table.SheetName, r1, c1, r2, c2)]);
        return true;
    }

    private SpreadsheetTableMetadata? FindTable(string? tableName, string currentSheet, int row, int col)
    {
        IReadOnlyList<SpreadsheetTableMetadata> tables = Workbook.Tables;
        if (tables.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(tableName))
        {
            for (int i = 0; i < tables.Count; i++)
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(tables[i].Name, tableName)) return tables[i];
            }
            return null;
        }

        for (int i = 0; i < tables.Count; i++)
        {
            SpreadsheetTableMetadata t = tables[i];
            if (!StringComparer.OrdinalIgnoreCase.Equals(t.SheetName, currentSheet)) continue;
            if (TryParseTableRange(t.RefA1, out int sr, out int sc, out int er, out int ec) &&
                row >= sr && row <= er && col >= sc && col <= ec)
            {
                return t;
            }
        }

        return null;
    }

    private static bool TryParseTableRange(string refA1, out int r1, out int c1, out int r2, out int c2)
    {
        r1 = c1 = r2 = c2 = 0;
        int colon = refA1.IndexOf(':');
        if (colon < 0)
        {
            if (!WorkbookReader.TryParseCellAddress(refA1.AsSpan().Trim(), out r1, out c1)) return false;
            r2 = r1; c2 = c1;
            return true;
        }

        if (!WorkbookReader.TryParseCellAddress(refA1.AsSpan(0, colon).Trim(), out int sr, out int sc) ||
            !WorkbookReader.TryParseCellAddress(refA1.AsSpan(colon + 1).Trim(), out int er, out int ec))
        {
            return false;
        }

        r1 = Math.Min(sr, er); c1 = Math.Min(sc, ec);
        r2 = Math.Max(sr, er); c2 = Math.Max(sc, ec);
        return true;
    }

    private static int FindTableColumnIndex(IReadOnlyList<string> columns, string name)
    {
        for (int i = 0; i < columns.Count; i++)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(columns[i], name)) return i;
        }
        return -1;
    }

    private bool TryResolveFunctionReference(
        FormulaFunctionCallExpression call,
        string currentSheet,
        out FormulaReference reference,
        out string? errorCode)
    {
        FormulaReference? customRef = null;
        string? customErr = null;
        bool handled = false;
        TryResolveCustomFunctionReference(call, currentSheet, ref customRef, ref customErr, ref handled);
        if (handled)
        {
            reference = customRef!;
            errorCode = customErr;
            return customRef is not null && customErr is null;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(call.FunctionName, "INDEX") &&
            call.Arguments.Count is >= 2 and <= 4 &&
            TryResolveReference(call.Arguments[0], currentSheet, out FormulaReference areaRef, out errorCode))
        {
            int areaIdx = 1;
            if (call.Arguments.Count == 4 && call.Arguments[3] is not FormulaOmittedArgumentExpression)
            {
                FormulaValue av = Eval(call.Arguments[3], currentSheet);
                if (av.IsError) { reference = null!; errorCode = av.ErrorCode; return false; }
                if (!av.TryAsNumber(out double ad)) { reference = null!; errorCode = FormulaValue.ValueError; return false; }
                double adT = Math.Truncate(ad);
                if (adT < 1.0 || adT > areaRef.Areas.Count) { reference = null!; errorCode = FormulaValue.RefError; return false; }
                areaIdx = (int)adT;
            }
            if (areaIdx < 1 || areaIdx > areaRef.Areas.Count) { reference = null!; errorCode = FormulaValue.RefError; return false; }
            FormulaArea area = areaRef.Areas[areaIdx - 1];
            int logicalRows = areaRef.IsFullColumn ? A1CellAddress.MaxRow : area.RowCount;
            int logicalCols = areaRef.IsFullRow ? A1CellAddress.MaxColumn : area.ColCount;

            int rowNum = 0;
            if (call.Arguments[1] is not FormulaOmittedArgumentExpression)
            {
                FormulaValue rv = Eval(call.Arguments[1], currentSheet);
                if (rv.IsError) { reference = null!; errorCode = rv.ErrorCode; return false; }
                if (!rv.TryAsNumber(out double rd)) { reference = null!; errorCode = FormulaValue.ValueError; return false; }
                double rdT = Math.Truncate(rd);
                if (rdT < 0.0 || rdT > A1CellAddress.MaxRow) { reference = null!; errorCode = rdT < 0.0 ? FormulaValue.ValueError : FormulaValue.RefError; return false; }
                rowNum = (int)rdT;
            }

            int colNum = 0;
            if (call.Arguments.Count >= 3 && call.Arguments[2] is not FormulaOmittedArgumentExpression)
            {
                FormulaValue cv = Eval(call.Arguments[2], currentSheet);
                if (cv.IsError) { reference = null!; errorCode = cv.ErrorCode; return false; }
                if (!cv.TryAsNumber(out double cd)) { reference = null!; errorCode = FormulaValue.ValueError; return false; }
                double cdT = Math.Truncate(cd);
                if (cdT < 0.0 || cdT > A1CellAddress.MaxColumn) { reference = null!; errorCode = cdT < 0.0 ? FormulaValue.ValueError : FormulaValue.RefError; return false; }
                colNum = (int)cdT;
            }
            else if (call.Arguments.Count == 2)
            {
                if (logicalRows == 1 && logicalCols > 1) { colNum = rowNum; rowNum = 1; }
                else if (logicalCols == 1) { colNum = 1; }
            }

            if (rowNum > logicalRows || colNum > logicalCols)
            {
                reference = null!;
                errorCode = FormulaValue.RefError;
                return false;
            }

            int baseRow = areaRef.IsFullColumn ? 1 : area.StartRow;
            int baseCol = areaRef.IsFullRow ? 1 : area.StartCol;
            int r1 = rowNum == 0 ? area.StartRow : baseRow + rowNum - 1;
            int r2 = rowNum == 0 ? area.EndRow : r1;
            int c1 = colNum == 0 ? area.StartCol : baseCol + colNum - 1;
            int c2 = colNum == 0 ? area.EndCol : c1;
            bool resFullCol = areaRef.IsFullColumn && rowNum == 0;
            bool resFullRow = areaRef.IsFullRow && colNum == 0;

            reference = new FormulaReference([new FormulaArea(area.SheetName, r1, c1, r2, c2)], resFullCol, resFullRow);
            errorCode = null;
            return true;
        }

        reference = null!;
        errorCode = null;
        return false;
    }

    /// <summary>
    /// Resolves a single cell value from cached <see cref="WorkbookReadData.ExternalLinks"/> when
    /// <paramref name="sheetQualifier"/> uses external workbook syntax (<c>[1]Sheet1</c> or <c>[Book1.xlsx]Sheet1</c>).
    /// </summary>
    internal bool TryResolveExternalCellValue(
        string sheetQualifier,
        int row1Based,
        int col1Based,
        out FormulaValue value)
    {
        value = FormulaValue.Empty;
        if (!TryMatchExternalWorkbookSheet(sheetQualifier, out ExcelExternalLinkReadInfo? link, out string? externalSheetName) ||
            link is null || string.IsNullOrEmpty(externalSheetName))
        {
            return false;
        }

        if (!link.CachedSheetCells.TryGetValue(externalSheetName, out IReadOnlyDictionary<string, SpreadsheetCellData>? cells))
        {
            return false;
        }

        string a1 = SpreadsheetReferenceHelper.ToCellRef(row1Based, col1Based);
        if (!cells.TryGetValue(a1, out SpreadsheetCellData? cell))
        {
            value = FormulaValue.Empty;
            return true;
        }

        value = CellToFormulaValue(cell);
        return true;
    }

    internal bool TryMaterializeExternalAreaValue(FormulaArea area, out FormulaValue value)
    {
        value = FormulaValue.Empty;
        if (!TryMatchExternalWorkbookSheet(area.SheetName, out ExcelExternalLinkReadInfo? link, out string? externalSheetName) ||
            link is null || string.IsNullOrEmpty(externalSheetName))
        {
            return false;
        }

        if (!link.CachedSheetCells.TryGetValue(externalSheetName, out IReadOnlyDictionary<string, SpreadsheetCellData>? cells))
        {
            return false;
        }

        if (area.RowCount == 1 && area.ColCount == 1)
        {
            string singleA1 = SpreadsheetReferenceHelper.ToCellRef(area.StartRow, area.StartCol);
            value = cells.TryGetValue(singleA1, out SpreadsheetCellData? singleCell)
                ? CellToFormulaValue(singleCell)
                : FormulaValue.Empty;
            return true;
        }

        if ((long)area.RowCount * area.ColCount > Options.MaxArrayElements)
        {
            value = FormulaValue.FromError(FormulaValue.CalcError);
            return true;
        }

        var matrix = new FormulaValue[area.RowCount, area.ColCount];
        for (int r = 0; r < area.RowCount; r++)
        {
            for (int c = 0; c < area.ColCount; c++)
            {
                string a1 = SpreadsheetReferenceHelper.ToCellRef(area.StartRow + r, area.StartCol + c);
                matrix[r, c] = cells.TryGetValue(a1, out SpreadsheetCellData? cell)
                    ? CellToFormulaValue(cell)
                    : FormulaValue.Empty;
            }
        }

        value = FormulaValue.WrapArray(matrix);
        return true;
    }

    internal bool TryMatchExternalWorkbookSheet(
        string sheetQualifier,
        out ExcelExternalLinkReadInfo? link,
        out string? externalSheetName)
    {
        link = null;
        externalSheetName = null;
        IReadOnlyList<ExcelExternalLinkReadInfo> links = Workbook.ExternalLinks;
        if (links.Count == 0 || string.IsNullOrWhiteSpace(sheetQualifier))
        {
            return false;
        }

        int openBracket = sheetQualifier.IndexOf('[');
        int closeBracket = openBracket >= 0 ? sheetQualifier.IndexOf(']', openBracket + 1) : -1;
        if (openBracket < 0 || closeBracket <= openBracket + 1)
        {
            return false;
        }

        ReadOnlySpan<char> bookToken = sheetQualifier.AsSpan(openBracket + 1, closeBracket - openBracket - 1).Trim();
        string sheetPart = sheetQualifier[(closeBracket + 1)..].Trim();
        if (sheetPart.Length == 0)
        {
            return false;
        }

        if (int.TryParse(bookToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx1Based) &&
            idx1Based >= 1 && idx1Based <= links.Count)
        {
            link = links[idx1Based - 1];
            externalSheetName = sheetPart;
            return true;
        }

        string bookName = bookToken.ToString();
        for (int i = 0; i < links.Count; i++)
        {
            string target = links[i].TargetPath;
            if (string.Equals(target, bookName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(System.IO.Path.GetFileName(target), bookName, StringComparison.OrdinalIgnoreCase))
            {
                link = links[i];
                externalSheetName = sheetPart;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reference-evaluation partial hook enabling reference-returning functions (<c>OFFSET</c>, <c>INDIRECT</c>, <c>CHOOSE</c>, <c>IF</c>, <c>XLOOKUP</c>, etc.)
    /// to resolve directly into <see cref="FormulaReference"/> areas for range algebra.
    /// </summary>
    partial void TryResolveCustomFunctionReference(
        FormulaFunctionCallExpression call,
        string currentSheet,
        ref FormulaReference? reference,
        ref string? errorCode,
        ref bool handled);
}
