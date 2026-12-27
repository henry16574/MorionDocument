using System;
using System.Text;
using Morion.Document.Pdf.Layout;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

/// <summary>
/// Shared mapping helper converting <see cref="WordTableBuilder"/> definitions into pure <see cref="PdfTableBuilder"/> models.
/// </summary>
internal static class WordToPdfTableMapper
{
    public static PdfTableBuilder Map(WordTableBuilder source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var target = new PdfTableBuilder()
            .Style(source.Preset)
            .WidthPercent(source.WidthPercentValue);

        if (source.ColumnPercents is { Length: > 0 } pcts)
        {
            target.ColumnWidthsPercent(pcts);
        }

        foreach (WordTableRowBuilder srcRow in source.Rows)
        {
            var dstRow = new PdfTableRowBuilder().Header(srcRow.IsHeader);
            if (srcRow.RowShadingHex is not null)
            {
                dstRow.Shading(srcRow.RowShadingHex);
            }

            if (srcRow.HasPlainCellsOnly)
            {
                int plainCount = srcRow.PlainCellCount;
                for (int i = 0; i < plainCount; i++)
                {
                    dstRow.AddCell(srcRow.GetPlainCell(i));
                }
            }
            else
            {
                foreach (WordTableCellBuilder srcCell in srcRow.Cells)
                {
                    dstRow.AddCell(MapCellText(srcCell), dstCell =>
                    {
                        if (srcCell.ColSpanValue > 1) dstCell.ColSpan(srcCell.ColSpanValue);
                        if (srcCell.RowSpanValue > 1) dstCell.RowSpan(srcCell.RowSpanValue);
                        if (srcCell.ShadingHex is not null) dstCell.Shading(srcCell.ShadingHex);
                        if (srcCell.Alignment is { } align) dstCell.Align(align);
                        if (srcCell.VAlignment is { } vAlign) dstCell.VerticalAlign(vAlign);
                        if (srcCell.IsBold is { } bold) dstCell.Bold(bold);
                        if (srcCell.TextColorHex is not null) dstCell.Color(srcCell.TextColorHex);
                        if (srcCell.FontSizePtValue is { } fs) dstCell.FontSize(fs);
                        if (srcCell.BorderColorHex is not null)
                        {
                            dstCell.Borders(srcCell.BorderColorHex, srcCell.BorderWidthPtValue);
                        }
                        else if (Math.Abs(srcCell.BorderWidthPtValue - 0.5) > 1e-6)
                        {
                            dstCell.Borders(DocumentFluentPalette.StrokeSubtle, srcCell.BorderWidthPtValue);
                        }
                        if (srcCell.PadTopPt.HasValue || srcCell.PadRightPt.HasValue || srcCell.PadBottomPt.HasValue || srcCell.PadLeftPt.HasValue)
                        {
                            dstCell.PaddingPt(
                                srcCell.PadTopPt ?? 4.0,
                                srcCell.PadRightPt ?? 5.0,
                                srcCell.PadBottomPt ?? 4.0,
                                srcCell.PadLeftPt ?? 5.0);
                        }
                    });
                }
            }

            target.Rows.Add(dstRow);
        }

        return target;
    }

    private static string MapCellText(WordTableCellBuilder cell)
    {
        if (cell.Paragraphs.Count == 0) return string.Empty;
        if (cell.Paragraphs.Count == 1)
        {
            WordParagraphBuilder single = cell.Paragraphs[0];
            if (single.Runs.Count == 0) return string.Empty;
            if (single.Runs.Count == 1) return single.Runs[0].Text;
        }

        var sb = new StringBuilder();
        foreach (WordParagraphBuilder p in cell.Paragraphs)
        {
            if (sb.Length > 0) sb.Append('\n');
            foreach (WordRunBuilder run in p.Runs) sb.Append(run.Text);
        }

        return sb.ToString();
    }
}

/// <summary>
/// Backward-compatibility extension methods bridging <see cref="WordTableBuilder"/> onto pure PDF builders and layout containers.
/// </summary>
public static class PdfWordTableExtensions
{
    extension(PdfDocumentBuilder builder)
    {
        /// <summary>Adds a configured <see cref="WordTableBuilder"/> table to the active flow page.</summary>
        public PdfDocumentBuilder AddTable(Action<WordTableBuilder> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            var wordTable = new WordTableBuilder();
            if (builder.Theme is not null) wordTable.Style(builder.Theme.Styles.WordTablePreset);
            configure(wordTable);
            return builder.AddFlowTable(WordToPdfTableMapper.Map(wordTable));
        }
    }

    extension(PdfPageBuilder page)
    {
        /// <summary>Adds a configured <see cref="WordTableBuilder"/> table to this page.</summary>
        public PdfPageBuilder AddTable(Action<WordTableBuilder> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            var wordTable = new WordTableBuilder();
            if (page.Theme is not null) wordTable.Style(page.Theme.Styles.WordTablePreset);
            configure(wordTable);
            return page.AddFlowTable(WordToPdfTableMapper.Map(wordTable));
        }

        /// <summary>Adds an explicitly positioned <see cref="WordTableBuilder"/> table to this page.</summary>
        public PdfPageBuilder AddPositionedTable(double xPt, double yPt, double widthPt, double heightPt, WordTableBuilder table)
        {
            ArgumentNullException.ThrowIfNull(table);
            return page.AddPositionedFlowTable(xPt, yPt, widthPt, heightPt, WordToPdfTableMapper.Map(table));
        }
    }

    extension(PdfLayoutContainer container)
    {
        /// <summary>Renders a pre-configured <see cref="WordTableBuilder"/> table with automatic multi-page pagination and repeating headers.</summary>
        public void Table(WordTableBuilder table)
        {
            ArgumentNullException.ThrowIfNull(table);
            container.FlowTable(WordToPdfTableMapper.Map(table));
        }

        /// <summary>Configures and renders a <see cref="WordTableBuilder"/> table with automatic multi-page pagination and repeating headers.</summary>
        public void Table(Action<WordTableBuilder> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            var wordTable = new WordTableBuilder();
            configure(wordTable);
            container.FlowTable(WordToPdfTableMapper.Map(wordTable));
        }
    }
}
