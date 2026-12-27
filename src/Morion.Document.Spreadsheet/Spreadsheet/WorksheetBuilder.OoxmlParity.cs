using System;
using System.Collections.Generic;
using System.Globalization;

namespace Morion.Document.Spreadsheet;

internal sealed record WorksheetSplitPaneModel(
    double XSplitTwips,
    double YSplitTwips,
    string TopLeftCell,
    string ActivePane);

internal sealed record WorksheetOutlineOptionsModel(
    bool SummaryBelow,
    bool SummaryRight);

public sealed partial class WorksheetBuilder
{
    private bool _hasRichOoxmlFeatures;

    internal bool HasRichOoxmlFeatures => _hasRichOoxmlFeatures;
    internal WorksheetVisibility SheetVisibility { get; private set; } = WorksheetVisibility.Visible;
    internal bool ShowGridLinesValue { get; private set; } = true;
    internal bool RightToLeftValue { get; private set; }
    internal int? ZoomScaleValue { get; private set; }
    internal WorksheetSplitPaneModel? SplitPaneConfig { get; private set; }
    internal WorksheetProtectionOptions? ProtectionConfig { get; private set; }
    internal List<ProtectedRangeOptions> ProtectedRanges { get; } = new();
    internal List<ExcelLegacyCommentInfo> LegacyComments { get; } = new();
    internal List<ExcelThreadedCommentInfo> ThreadedComments { get; } = new();
    internal List<(string Id, string DisplayName, string UserId)> CommentPersons { get; } = new();
    internal SortedSet<int> RowBreakIndices { get; } = new();
    internal SortedSet<int> ColumnBreakIndices { get; } = new();
    internal string? PrintAreaRange { get; private set; }
    internal string? PrintTitleRows { get; private set; }
    internal string? PrintTitleColumns { get; private set; }
    internal HashSet<int> HiddenRowsSet { get; } = new();
    internal HashSet<int> HiddenColumnsSet { get; } = new();
    internal Dictionary<int, int> RowOutlineLevelsMap { get; } = new();
    internal HashSet<int> CollapsedRowsSet { get; } = new();
    internal Dictionary<int, int> ColumnOutlineLevelsMap { get; } = new();
    internal HashSet<int> CollapsedColumnsSet { get; } = new();
    internal WorksheetOutlineOptionsModel? OutlinePrConfig { get; private set; }
    internal ExcelAutoFilterBuilder? AutoFilterConfig { get; private set; }
    internal ExcelSortStateModel? StandaloneSortState { get; private set; }
    internal List<X14CfRuleModel> X14ConditionalFormattings { get; } = new();
    internal List<DataValidationModel> X14DataValidations { get; } = new();

    internal void MarkRichOoxmlFeature() => _hasRichOoxmlFeatures = true;

    /// <summary>Sets the worksheet tab visibility (<c>visible</c>, <c>hidden</c>, or <c>veryHidden</c>).</summary>
    public WorksheetBuilder Visibility(WorksheetVisibility visibility)
    {
        if (!Enum.IsDefined(visibility)) throw new ArgumentOutOfRangeException(nameof(visibility));
        SheetVisibility = visibility;
        if (visibility != WorksheetVisibility.Visible) _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Shows or hides worksheet gridlines (<c>sheetView/@showGridLines</c>).</summary>
    public WorksheetBuilder ShowGridLines(bool show = true)
    {
        ShowGridLinesValue = show;
        if (!show) _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Enables or disables right-to-left worksheet layout (<c>sheetView/@rightToLeft</c>).</summary>
    public WorksheetBuilder RightToLeft(bool rtl = true)
    {
        RightToLeftValue = rtl;
        if (rtl) _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Sets the worksheet zoom scale percentage (<c>10..400</c>) on <c>&lt;sheetView zoomScale="..."/&gt;</c>.</summary>
    public WorksheetBuilder ZoomScale(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(percent, 10);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 400);
        ZoomScaleValue = percent;
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>
    /// Configures non-frozen split panes (<c>&lt;pane state="split"/&gt;</c>) using twip split positions.
    /// </summary>
    public WorksheetBuilder SplitPanes(
        double xSplitTwips,
        double ySplitTwips,
        string? topLeftCell = null,
        string? activePane = null)
    {
        if (!double.IsFinite(xSplitTwips) || xSplitTwips < 0.0)
            throw new ArgumentOutOfRangeException(nameof(xSplitTwips));
        if (!double.IsFinite(ySplitTwips) || ySplitTwips < 0.0)
            throw new ArgumentOutOfRangeException(nameof(ySplitTwips));

        string tl = string.IsNullOrWhiteSpace(topLeftCell) ? "A1" : topLeftCell.Trim().ToUpperInvariant();
        string pane = !string.IsNullOrWhiteSpace(activePane)
            ? activePane.Trim()
            : (xSplitTwips > 0 && ySplitTwips > 0 ? "bottomRight" : (ySplitTwips > 0 ? "bottomLeft" : "topRight"));

        SplitPaneConfig = new WorksheetSplitPaneModel(xSplitTwips, ySplitTwips, tl, pane);
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Adds a legacy cell comment/note (<c>xl/comments*.xml</c> + <c>xl/drawings/vmlDrawing*.vml</c>).</summary>
    public WorksheetBuilder AddComment(string cellRef, string text, string author = "Author")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string normRef = SpreadsheetReferenceHelper.ToCellRef(r, c);
        LegacyComments.RemoveAll(cm => string.Equals(cm.CellRef, normRef, StringComparison.OrdinalIgnoreCase));
        LegacyComments.Add(new ExcelLegacyCommentInfo(
            normRef,
            string.IsNullOrWhiteSpace(author) ? "Author" : author.Trim(),
            text ?? string.Empty));
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Adds a rich-text legacy cell comment/note (<c>xl/comments*.xml</c> + <c>xl/drawings/vmlDrawing*.vml</c>).</summary>
    public WorksheetBuilder AddComment(string cellRef, IReadOnlyList<ExcelRichTextRun> richTextRuns, string author = "Author")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        ArgumentNullException.ThrowIfNull(richTextRuns);
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string normRef = SpreadsheetReferenceHelper.ToCellRef(r, c);
        var plainBuilder = new System.Text.StringBuilder();
        for (int i = 0; i < richTextRuns.Count; i++) plainBuilder.Append(richTextRuns[i].Text);
        LegacyComments.RemoveAll(cm => string.Equals(cm.CellRef, normRef, StringComparison.OrdinalIgnoreCase));
        LegacyComments.Add(new ExcelLegacyCommentInfo(
            normRef,
            string.IsNullOrWhiteSpace(author) ? "Author" : author.Trim(),
            plainBuilder.ToString(),
            richTextRuns));
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>
    /// Adds an Excel 365 modern threaded comment (<c>xl/threadedComments/threadedComment*.xml</c> + <c>xl/persons/person.xml</c>).
    /// </summary>
    public WorksheetBuilder AddThreadedComment(
        string cellRef,
        string text,
        string authorDisplayName,
        string? authorUserId = null,
        DateTime? timestampUtc = null,
        string? commentId = null,
        string? parentCommentId = null,
        bool isDone = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorDisplayName);
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string normRef = SpreadsheetReferenceHelper.ToCellRef(r, c);

        string display = authorDisplayName.Trim();
        string userId = string.IsNullOrWhiteSpace(authorUserId) ? display : authorUserId.Trim();
        string personId = RegisterOrResolvePerson(display, userId);
        string resolvedId = string.IsNullOrWhiteSpace(commentId)
            ? SpreadsheetCommentsXmlWriter.CreateDeterministicBracedGuid(
                $"tc:{Name}:{normRef}:{ThreadedComments.Count + 1}:{text}")
            : SpreadsheetCommentsXmlWriter.NormalizeBracedGuid(commentId);

        ThreadedComments.Add(new ExcelThreadedCommentInfo(
            resolvedId,
            normRef,
            personId,
            display,
            text ?? string.Empty,
            timestampUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            string.IsNullOrWhiteSpace(parentCommentId) ? null : SpreadsheetCommentsXmlWriter.NormalizeBracedGuid(parentCommentId),
            isDone));
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Enables worksheet protection (<c>&lt;sheetProtection&gt;</c>) with optional SHA-512 password hashing and granular permissions.</summary>
    public WorksheetBuilder Protect(Action<WorksheetProtectionOptions>? configure = null)
    {
        var opts = new WorksheetProtectionOptions();
        configure?.Invoke(opts);
        ProtectionConfig = opts;
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Enables worksheet protection with an optional password hashed via SHA-512.</summary>
    public WorksheetBuilder Protect(string? password) =>
        Protect(opts => opts.Password = password);

    /// <summary>Adds an editable protected range (<c>&lt;protectedRanges&gt;&lt;protectedRange/&gt;</c>) to the worksheet.</summary>
    public WorksheetBuilder AddProtectedRange(
        string name,
        string sqref,
        string? password = null,
        int spinCount = 100_000,
        byte[]? salt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(sqref);
        ProtectedRanges.Add(new ProtectedRangeOptions
        {
            Name = name.Trim(),
            Sqref = sqref.Trim(),
            Password = password,
            SpinCount = spinCount,
            Salt = salt
        });
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Adds a manual horizontal page break immediately after 1-based <paramref name="afterRow1Based"/> (<c>&lt;rowBreaks&gt;</c>).</summary>
    public WorksheetBuilder AddRowBreak(int afterRow1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(afterRow1Based, 1);
        RowBreakIndices.Add(afterRow1Based);
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Adds a manual vertical page break immediately after 1-based <paramref name="afterCol1Based"/> (<c>&lt;colBreaks&gt;</c>).</summary>
    public WorksheetBuilder AddColumnBreak(int afterCol1Based)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(afterCol1Based, 1);
        ColumnBreakIndices.Add(afterCol1Based);
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Configures the worksheet print area (<c>_xlnm.Print_Area</c> sheet-scoped defined name).</summary>
    public WorksheetBuilder SetPrintArea(string a1Range)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(a1Range);
        A1Range parsed = A1Range.Parse(a1Range);
        string c1 = A1Notation.ColumnIndexToName(parsed.Start.Column);
        string c2 = A1Notation.ColumnIndexToName(parsed.End.Column);
        PrintAreaRange = parsed.IsSingleCell
            ? string.Create(CultureInfo.InvariantCulture, $"${c1}${parsed.Start.Row}")
            : string.Create(CultureInfo.InvariantCulture, $"${c1}${parsed.Start.Row}:${c2}${parsed.End.Row}");
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>
    /// Configures repeating print title rows and/or columns (<c>_xlnm.Print_Titles</c> sheet-scoped defined name),
    /// for example <c>repeatRows: "1:2"</c>, <c>repeatColumns: "A:B"</c>.
    /// </summary>
    public WorksheetBuilder SetPrintTitles(string? repeatRows = null, string? repeatColumns = null)
    {
        if (string.IsNullOrWhiteSpace(repeatRows) && string.IsNullOrWhiteSpace(repeatColumns))
        {
            throw new ArgumentException("At least one of repeatRows or repeatColumns must be specified.");
        }

        if (!string.IsNullOrWhiteSpace(repeatRows))
        {
            A1Range parsedRows = A1Range.Parse(repeatRows.Trim());
            PrintTitleRows = string.Create(CultureInfo.InvariantCulture, $"${parsedRows.Start.Row}:${parsedRows.End.Row}");
        }

        if (!string.IsNullOrWhiteSpace(repeatColumns))
        {
            A1Range parsedCols = A1Range.Parse(repeatColumns.Trim());
            string c1 = A1Notation.ColumnIndexToName(parsedCols.Start.Column);
            string c2 = A1Notation.ColumnIndexToName(parsedCols.End.Column);
            PrintTitleColumns = $"${c1}:${c2}";
        }

        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Marks a 1-based row as hidden (<c>&lt;row hidden="1"&gt;</c>).</summary>
    public WorksheetBuilder HideRow(int row1Based, bool hidden = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row1Based, 1);
        if (hidden) HiddenRowsSet.Add(row1Based);
        else HiddenRowsSet.Remove(row1Based);
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Marks an inclusive range of 1-based rows as hidden.</summary>
    public WorksheetBuilder HideRows(int startRow1Based, int endRow1Based, bool hidden = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startRow1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(endRow1Based, startRow1Based);
        for (int r = startRow1Based; r <= endRow1Based; r++) HideRow(r, hidden);
        return this;
    }

    /// <summary>Marks a 1-based column as hidden (<c>&lt;col hidden="1"/&gt;</c>).</summary>
    public WorksheetBuilder HideColumn(int col1Based, bool hidden = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(col1Based, 1);
        if (hidden) HiddenColumnsSet.Add(col1Based);
        else HiddenColumnsSet.Remove(col1Based);
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Marks a column identified by letter (for example, <c>"D"</c>) as hidden.</summary>
    public WorksheetBuilder HideColumn(string colLetter, bool hidden = true) =>
        HideColumn(SpreadsheetReferenceHelper.ColumnNameToIndex(colLetter), hidden);

    /// <summary>Groups rows <paramref name="startRow1Based"/>..<paramref name="endRow1Based"/> at outline level <c>1..7</c>.</summary>
    public WorksheetBuilder GroupRows(int startRow1Based, int endRow1Based, int outlineLevel = 1, bool collapsed = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startRow1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(endRow1Based, startRow1Based);
        ArgumentOutOfRangeException.ThrowIfLessThan(outlineLevel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(outlineLevel, 7);

        for (int r = startRow1Based; r <= endRow1Based; r++)
        {
            RowOutlineLevelsMap[r] = outlineLevel;
            if (collapsed)
            {
                HiddenRowsSet.Add(r);
            }
        }

        if (collapsed)
        {
            int summaryRow = (OutlinePrConfig?.SummaryBelow ?? true) ? endRow1Based + 1 : Math.Max(1, startRow1Based - 1);
            CollapsedRowsSet.Add(summaryRow);
        }

        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Groups columns <paramref name="startCol1Based"/>..<paramref name="endCol1Based"/> at outline level <c>1..7</c>.</summary>
    public WorksheetBuilder GroupColumns(int startCol1Based, int endCol1Based, int outlineLevel = 1, bool collapsed = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startCol1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(endCol1Based, startCol1Based);
        ArgumentOutOfRangeException.ThrowIfLessThan(outlineLevel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(outlineLevel, 7);

        for (int c = startCol1Based; c <= endCol1Based; c++)
        {
            ColumnOutlineLevelsMap[c] = outlineLevel;
            if (collapsed)
            {
                HiddenColumnsSet.Add(c);
            }
        }

        if (collapsed)
        {
            int summaryCol = (OutlinePrConfig?.SummaryRight ?? true) ? endCol1Based + 1 : Math.Max(1, startCol1Based - 1);
            CollapsedColumnsSet.Add(summaryCol);
        }

        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Groups columns by letter range (for example, <c>"B"</c> to <c>"D"</c>) at outline level <c>1..7</c>.</summary>
    public WorksheetBuilder GroupColumns(string startColLetter, string endColLetter, int outlineLevel = 1, bool collapsed = false) =>
        GroupColumns(
            SpreadsheetReferenceHelper.ColumnNameToIndex(startColLetter),
            SpreadsheetReferenceHelper.ColumnNameToIndex(endColLetter),
            outlineLevel,
            collapsed);

    /// <summary>Configures worksheet outline summary row/column placement (<c>&lt;sheetPr&gt;&lt;outlinePr/&gt;&lt;/sheetPr&gt;</c>).</summary>
    public WorksheetBuilder OutlineOptions(bool summaryBelow = true, bool summaryRight = true)
    {
        OutlinePrConfig = new WorksheetOutlineOptionsModel(summaryBelow, summaryRight);
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Configures an AutoFilter with rich <c>&lt;filterColumn&gt;</c> criteria and/or <c>&lt;sortState&gt;</c>.</summary>
    public WorksheetBuilder AutoFilter(string range, Action<ExcelAutoFilterBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        AutoFilter(range);
        var builder = new ExcelAutoFilterBuilder(AutoFilterRange!);
        configure(builder);
        AutoFilterConfig = builder;
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>Configures standalone worksheet-level <c>&lt;sortState&gt;</c>.</summary>
    public WorksheetBuilder SortState(string range, Action<ExcelSortStateBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(range);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new ExcelSortStateBuilder(SpreadsheetAnalyticsHelper.NormalizeRangeRef(range));
        configure(builder);
        StandaloneSortState = builder.Model;
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>
    /// Adds an Excel Table (<c>ListObject</c>) with full totals row, calculated column formulas, header row visibility, and column stripes.
    /// </summary>
    public WorksheetBuilder AddExcelTable(string name, string range, Action<ExcelTableOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var opts = new ExcelTableOptions();
        configure(opts);

        string normalizedRange = SpreadsheetAnalyticsHelper.NormalizeRangeRef(range);
        string safeStyle = string.IsNullOrWhiteSpace(opts.StyleName)
            ? (AppliedTheme?.Styles.ExcelTableStyle ?? "TableStyleMedium2")
            : OoxmlXmlSecurity.StripInvalidXmlChars(opts.StyleName.Trim());

        ExcelTables.Add(new ExcelTableModel(
            OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim()),
            normalizedRange,
            safeStyle,
            opts.ShowRowStripes,
            opts.ShowFirstColumn,
            opts.ShowLastColumn,
            opts.ShowColumnStripes,
            opts.HasHeaderRow,
            opts.ShowTotalsRow,
            opts.ColumnConfigs));
        _hasRichOoxmlFeatures = true;
        return this;
    }

    /// <summary>
    /// Adds Office 2010+ <c>x14:conditionalFormatting</c> extension rules stored in worksheet <c>&lt;extLst&gt;</c>.
    /// </summary>
    public WorksheetBuilder AddExtendedConditionalFormatting(
        string sqref,
        Action<ExcelX14ConditionalFormattingBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sqref);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new ExcelX14ConditionalFormattingBuilder(OoxmlXmlSecurity.StripInvalidXmlChars(sqref.Trim()));
        configure(builder);
        if (builder.Rules.Count > 0)
        {
            X14ConditionalFormattings.AddRange(builder.Rules);
            _hasRichOoxmlFeatures = true;
        }
        return this;
    }

    /// <summary>
    /// Adds an Office 2010+ <c>x14:dataValidation</c> extension rule stored in worksheet <c>&lt;extLst&gt;</c>
    /// (enabling cross-sheet list references in Office 2010+ / Excel 365).
    /// </summary>
    public WorksheetBuilder AddExtendedDataValidation(string sqref, Action<DataValidationBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sqref);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new DataValidationBuilder(OoxmlXmlSecurity.StripInvalidXmlChars(sqref.Trim()));
        configure(builder);
        if (!string.IsNullOrEmpty(builder.Model.Formula1))
        {
            X14DataValidations.Add(builder.Model);
            _hasRichOoxmlFeatures = true;
        }
        return this;
    }

    private string RegisterOrResolvePerson(string displayName, string userId)
    {
        for (int i = 0; i < CommentPersons.Count; i++)
        {
            if (string.Equals(CommentPersons[i].DisplayName, displayName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(CommentPersons[i].UserId, userId, StringComparison.OrdinalIgnoreCase))
            {
                return CommentPersons[i].Id;
            }
        }

        string id = SpreadsheetCommentsXmlWriter.CreateDeterministicBracedGuid($"person:{displayName}:{userId}");
        CommentPersons.Add((id, displayName, userId));
        return id;
    }
}

public sealed partial class WorkbookBuilder
{
    internal bool UseDate1904System { get; private set; }
    internal WorkbookProtectionOptions? WorkbookProtectionConfig { get; private set; }

    /// <summary>Enables or disables the 1904 date system (<c>&lt;workbookPr date1904="1"/&gt;</c>).</summary>
    public WorkbookBuilder UseDate1904(bool enabled = true)
    {
        UseDate1904System = enabled;
        return this;
    }

    /// <summary>Enables workbook-level structure and/or window protection (<c>&lt;workbookProtection&gt;</c>).</summary>
    public WorkbookBuilder Protect(Action<WorkbookProtectionOptions>? configure = null)
    {
        var opts = new WorkbookProtectionOptions();
        configure?.Invoke(opts);
        WorkbookProtectionConfig = opts;
        return this;
    }

    /// <summary>Enables workbook-level protection with an optional password hashed via SHA-512.</summary>
    public WorkbookBuilder Protect(string? password, bool lockStructure = true, bool lockWindows = false) =>
        Protect(opts =>
        {
            opts.Password = password;
            opts.LockStructure = lockStructure;
            opts.LockWindows = lockWindows;
        });
}
