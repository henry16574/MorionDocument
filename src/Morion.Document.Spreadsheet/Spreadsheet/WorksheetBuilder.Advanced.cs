using System;
using System.IO;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

public sealed partial class WorksheetBuilder
{
    /// <summary>Performs the add chart operation.</summary>
    public WorksheetBuilder AddChart(Action<ChartBuilder> configure, string fromCell, string toCell)
    {
        ArgumentNullException.ThrowIfNull(configure);
        (int fromRow, int fromCol) = SpreadsheetReferenceHelper.ParseCellRef(fromCell);
        (int toRow, int toCol) = SpreadsheetReferenceHelper.ParseCellRef(toCell);
        return AddChart(configure, fromCol, fromRow, toCol, toRow);
    }

    /// <summary>Performs the add chart operation.</summary>
    public WorksheetBuilder AddChart(
        Action<ChartBuilder> configure,
        int fromCol1Based,
        int fromRow1Based,
        int toCol1Based,
        int toRow1Based)
    {
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromCol1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromRow1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(toCol1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(toRow1Based, 1);

        var builder = new ChartBuilder();
        if (AppliedTheme is not null)
        {
            builder.WithTheme(AppliedTheme);
        }
        configure(builder);
        Charts.Add(new WorksheetChartModel(
            builder,
            fromCol1Based,
            fromRow1Based,
            Math.Max(fromCol1Based, toCol1Based),
            Math.Max(fromRow1Based, toRow1Based)));
        return this;
    }

    /// <summary>Performs the add pivot table operation.</summary>
    public WorksheetBuilder AddPivotTable(Action<PivotTableBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PivotTableBuilder();
        if (AppliedTheme is not null)
        {
            builder.Style(AppliedTheme.Styles.ExcelPivotStyle);
        }
        configure(builder);
        PivotTables.Add(builder);
        return this;
    }

    /// <summary>Performs the add conditional formatting operation.</summary>
    public WorksheetBuilder AddConditionalFormatting(string sqref, Action<ConditionalFormattingBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sqref);
        ArgumentNullException.ThrowIfNull(configure);

        var builder = new ConditionalFormattingBuilder();
        configure(builder);
        if (builder.Rules.Count > 0)
        {
            ConditionalFormattings.Add(new ConditionalFormattingRuleGroup(
                OoxmlXmlSecurity.StripInvalidXmlChars(sqref.Trim()),
                builder.Rules));
        }

        return this;
    }

    /// <summary>Performs the add data validation operation.</summary>
    public WorksheetBuilder AddDataValidation(string sqref, Action<DataValidationBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sqref);
        ArgumentNullException.ThrowIfNull(configure);

        var builder = new DataValidationBuilder(OoxmlXmlSecurity.StripInvalidXmlChars(sqref.Trim()));
        configure(builder);
        if (!string.IsNullOrEmpty(builder.Model.Formula1))
        {
            DataValidations.Add(builder.Model);
        }

        return this;
    }

    /// <summary>Performs the add hyperlink operation.</summary>
    public WorksheetBuilder AddHyperlink(
        string cellRef,
        string url,
        string? displayText = null,
        string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        return AddHyperlinkCore(cellRef, url.Trim(), null, displayText, tooltip);
    }

    /// <summary>Performs the add internal link operation.</summary>
    public WorksheetBuilder AddInternalLink(
        string cellRef,
        string targetLocation,
        string? displayText = null,
        string? tooltip = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLocation);
        return AddHyperlinkCore(cellRef, null, targetLocation.Trim(), displayText, tooltip);
    }

    /// <summary>Performs the add excel table operation.</summary>
    public WorksheetBuilder AddExcelTable(
        string name,
        string range,
        string? styleName = null,
        bool showRowStripes = true,
        bool showFirstColumn = false,
        bool showLastColumn = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string normalizedRange = SpreadsheetAnalyticsHelper.NormalizeRangeRef(range);
        string safeStyle = string.IsNullOrWhiteSpace(styleName)
            ? (AppliedTheme?.Styles.ExcelTableStyle ?? "TableStyleMedium2")
            : OoxmlXmlSecurity.StripInvalidXmlChars(styleName.Trim());

        ExcelTables.Add(new ExcelTableModel(
            OoxmlXmlSecurity.StripInvalidXmlChars(name.Trim()),
            normalizedRange,
            safeStyle,
            showRowStripes,
            showFirstColumn,
            showLastColumn));
        return this;
    }

    private WorksheetBuilder AddHyperlinkCore(
        string cellRef,
        string? url,
        string? targetLocation,
        string? displayText,
        string? tooltip)
    {
        (int row, int col) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string normalizedRef = SpreadsheetReferenceHelper.ToCellRef(row, col);

        if (displayText is not null &&
            (!Cells.TryGetValue((row, col), out SpreadsheetCellBuilder? existing) ||
             existing.ValueKind == SpreadsheetCellValueKind.Empty))
        {
            SpreadsheetCellBuilder cell = GetOrCreateCell(row, col);
            cell.Text(displayText);
            if (cell.FontColorHex is null)
            {
                cell.FontColor(AppliedTheme?.Colors.Hyperlink ?? DocumentFluentPalette.BrandPrimary);
            }
            AutoHyperlinkStyledCells.Add((row, col));
            if (row >= _nextRow)
            {
                _nextRow = row + 1;
            }
        }

        Hyperlinks.Add(new WorksheetHyperlinkModel(
            normalizedRef,
            url is null ? null : OoxmlXmlSecurity.StripInvalidXmlChars(url),
            targetLocation is null ? null : OoxmlXmlSecurity.StripInvalidXmlChars(targetLocation),
            displayText is null ? null : OoxmlXmlSecurity.StripInvalidXmlChars(displayText),
            string.IsNullOrWhiteSpace(tooltip) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(tooltip.Trim())));
        return this;
    }

    /// <summary>
    /// Sets the worksheet tab color (<c>x:sheetPr/x:tabColor</c>) using RGB or ARGB hex.
    /// </summary>
    public WorksheetBuilder WithTabColor(string hex)
    {
        TabColorHex = DocumentColor.NormalizeArgbHex(hex);
        return this;
    }

    /// <summary>
    /// Sets a tiled worksheet background image (<c>x:picture</c>).
    /// </summary>
    public WorksheetBuilder WithBackgroundImage(byte[] imageBytes)
    {
        BackgroundImageOptions = DocumentBackgroundOptions.CreateImage(imageBytes);
        return this;
    }

    /// <summary>
    /// Sets a tiled worksheet background image from a file path (<c>x:picture</c>).
    /// </summary>
    public WorksheetBuilder WithBackgroundImage(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return WithBackgroundImage(File.ReadAllBytes(imagePath));
    }

    /// <summary>
    /// Configures a centered print header watermark (<c>x:headerFooter/x:oddHeader</c>) for the worksheet.
    /// </summary>
    public WorksheetBuilder WithWatermark(string text, Action<DocumentWatermarkOptions>? configure = null)
    {
        WatermarkOptions = DocumentWatermarkOptions.CreateText(text, configure);
        return this;
    }

    /// <summary>
    /// Configures an image watermark embedded as a worksheet background picture (<c>x:picture</c>).
    /// </summary>
    public WorksheetBuilder WithImageWatermark(byte[] imageBytes, Action<DocumentWatermarkOptions>? configure = null)
    {
        WatermarkOptions = DocumentWatermarkOptions.CreateImage(imageBytes, configure);
        return this;
    }

    /// <summary>
    /// Configures an image watermark from a file path embedded as a worksheet background picture (<c>x:picture</c>).
    /// </summary>
    public WorksheetBuilder WithImageWatermark(string imagePath, Action<DocumentWatermarkOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return WithImageWatermark(File.ReadAllBytes(imagePath), configure);
    }
}
