using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Morion.Document.Spreadsheet;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace Morion.Document.Benchmarks;

[MemoryDiagnoser]
[ThreadingDiagnoser]
[RankColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class SpreadsheetBenchmarks
{
    private static readonly OpenXmlAttribute[] InlineStrAttrs = [new("t", string.Empty, "inlineStr")];
    private static readonly OpenXmlAttribute[] NumAttrs = [new("t", string.Empty, "n")];
    private static readonly string[] SearchQueries = ["SUM", "XLOOK", "LAM", "LET", "FILT", "IRR", "NPV", "NORM", "BESSEL", "REGEX", "PIVOT", "GROUP"];

    private ExcelDomRow[] _domRows100 = [];
    private ExcelDomRow[] _domRows500 = [];
    private ExcelStreamRow[] _streamRows1k = [];
    private ExcelStreamRow[] _streamRows10k = [];

    private byte[] _excelDom500Bytes = [];
    private byte[] _excelStream10kBytes = [];

    private byte[] _formulaWorkbook50Bytes = [];
    private IReadOnlyList<InMemoryWorksheet> _formulaSheets50 = [];
    private IReadOnlyList<InMemoryWorksheet> _formulaSheets1000 = [];

    [GlobalSetup]
    public void GlobalSetup()
    {
        _domRows100 = BenchmarkDataFactory.CreateExcelDomRows(100);
        _domRows500 = BenchmarkDataFactory.CreateExcelDomRows(500);
        _streamRows1k = BenchmarkDataFactory.CreateExcelStreamRows(1_000);
        _streamRows10k = BenchmarkDataFactory.CreateExcelStreamRows(10_000);

        _excelDom500Bytes = Excel_Create_500Rows_Morion();
        _excelStream10kBytes = Excel_StreamWrite_10kRows_Morion();

        _formulaSheets50 = BenchmarkDataFactory.CreateFormulaWorkloadSheets(dataRows: 100, formulaCellsCount: 50);
        _formulaSheets1000 = BenchmarkDataFactory.CreateFormulaWorkloadSheets(dataRows: 500, formulaCellsCount: 1_000);

        _formulaWorkbook50Bytes = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws =>
            {
                for (int i = 0; i < _domRows100.Length; i++)
                {
                    ExcelDomRow r = _domRows100[i];
                    ws.Cell(i + 1, 1, c => c.Text(string.Create(CultureInfo.InvariantCulture, $"SKU-{1001 + i}")));
                    ws.Cell(i + 1, 2, c => c.Text(r.Region));
                    ws.Cell(i + 1, 3, c => c.Number(r.Quantity));
                    ws.Cell(i + 1, 4, c => c.Number(r.UnitPrice));
                }
            })
            .AddSheet("Analytics", ws =>
            {
                IReadOnlyList<InMemorySpreadsheetCell> fCells = _formulaSheets50[1].Cells;
                for (int i = 0; i < fCells.Count; i++)
                {
                    InMemorySpreadsheetCell fc = fCells[i];
                    ws.Cell(fc.Row1Based, fc.Column1Based, c => c.Formula(fc.Formula!));
                }
            })
            .ToBytes();
    }

    // -------------------------------------------------------------------------
    // 1. Excel DOM Create Small (100 rows x 6 cols)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Excel_Create_100Rows")]
    [Benchmark(Baseline = true)]
    public byte[] Excel_Create_100Rows_OpenXmlSdk() => BuildExcelDomOpenXmlSdk(_domRows100, 24 * 1024);

    [BenchmarkCategory("Excel_Create_100Rows")]
    [Benchmark]
    public byte[] Excel_Create_100Rows_Morion() => BuildExcelDomMorion(_domRows100);

    // -------------------------------------------------------------------------
    // 2. Excel DOM Create Medium (500 rows x 6 cols)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Excel_Create_500Rows")]
    [Benchmark(Baseline = true)]
    public byte[] Excel_Create_500Rows_OpenXmlSdk() => BuildExcelDomOpenXmlSdk(_domRows500, 64 * 1024);

    [BenchmarkCategory("Excel_Create_500Rows")]
    [Benchmark]
    public byte[] Excel_Create_500Rows_Morion() => BuildExcelDomMorion(_domRows500);

    // -------------------------------------------------------------------------
    // 3. Excel DOM Read Medium (500 rows x 6 cols)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Excel_Read_500Rows")]
    [Benchmark(Baseline = true)]
    public int Excel_Read_500Rows_OpenXmlSdk()
    {
        using var ms = new MemoryStream(_excelDom500Bytes, writable: false);
        using var doc = SpreadsheetDocument.Open(ms, isEditable: false);
        WorkbookPart? wbPart = doc.WorkbookPart;
        if (wbPart is null) return 0;

        S.Sheet? firstSheet = wbPart.Workbook?.Sheets?.GetFirstChild<S.Sheet>();
        if (firstSheet?.Id?.Value is null) return 0;

        var wsPart = (WorksheetPart)wbPart.GetPartById(firstSheet.Id.Value);
        SharedStringTable? sst = wbPart.SharedStringTablePart?.SharedStringTable;
        int cellCount = 0;

        S.Worksheet? ws = wsPart.Worksheet;
        if (ws is null) return 0;
        foreach (S.Row row in ws.Descendants<S.Row>())
        {
            foreach (S.Cell cell in row.Elements<S.Cell>())
            {
                _ = ResolveCellText(cell, sst);
                cellCount++;
            }
        }
        return cellCount;
    }

    [BenchmarkCategory("Excel_Read_500Rows")]
    [Benchmark]
    public int Excel_Read_500Rows_Morion()
    {
        WorkbookReadData wb = MorionDocument.ReadWorkbook(_excelDom500Bytes);
        WorksheetReadData sheet = wb.Sheets[0];
        int cellCount = 0;
        foreach (SpreadsheetRowData row in sheet.Rows)
        {
            for (int i = 0; i < row.CellCount; i++)
            {
                _ = row.Cells[i].RawValue;
                cellCount++;
            }
        }
        return cellCount;
    }

    // -------------------------------------------------------------------------
    // 4. Excel Forward-Only Streaming Write Medium (1,000 rows x 5 cols)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Excel_StreamWrite_1kRows")]
    [Benchmark(Baseline = true)]
    public byte[] Excel_StreamWrite_1kRows_OpenXmlSdk() => BuildExcelStreamOpenXmlSdk(_streamRows1k, 96 * 1024);

    [BenchmarkCategory("Excel_StreamWrite_1kRows")]
    [Benchmark]
    public byte[] Excel_StreamWrite_1kRows_Morion() => BuildExcelStreamMorion(_streamRows1k, 96 * 1024);

    // -------------------------------------------------------------------------
    // 5. Excel Forward-Only Streaming Write Large (10,000 rows x 5 cols)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Excel_StreamWrite_10kRows")]
    [Benchmark(Baseline = true)]
    public byte[] Excel_StreamWrite_10kRows_OpenXmlSdk() => BuildExcelStreamOpenXmlSdk(_streamRows10k, 512 * 1024);

    [BenchmarkCategory("Excel_StreamWrite_10kRows")]
    [Benchmark]
    public byte[] Excel_StreamWrite_10kRows_Morion() => BuildExcelStreamMorion(_streamRows10k, 512 * 1024);

    // -------------------------------------------------------------------------
    // 6. Excel Forward-Only Streaming Read Large (10,000 rows x 5 cols)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Excel_StreamRead_10kRows")]
    [Benchmark(Baseline = true)]
    public int Excel_StreamRead_10kRows_OpenXmlSdk()
    {
        using var ms = new MemoryStream(_excelStream10kBytes, writable: false);
        using var doc = SpreadsheetDocument.Open(ms, isEditable: false);
        WorkbookPart? wbPart = doc.WorkbookPart;
        if (wbPart is null) return 0;

        S.Sheet? firstSheet = wbPart.Workbook?.Sheets?.GetFirstChild<S.Sheet>();
        if (firstSheet?.Id?.Value is null) return 0;

        var wsPart = (WorksheetPart)wbPart.GetPartById(firstSheet.Id.Value);
        int rowCount = 0;
        using OpenXmlReader reader = OpenXmlReader.Create(wsPart);
        while (reader.Read())
        {
            if (reader.ElementType == typeof(S.Row) && reader.IsStartElement)
            {
                rowCount++;
            }
            else if ((reader.ElementType == typeof(S.CellValue) || reader.ElementType == typeof(S.Text)) && reader.IsStartElement)
            {
                _ = reader.GetText();
            }
        }
        return rowCount;
    }

    [BenchmarkCategory("Excel_StreamRead_10kRows")]
    [Benchmark]
    public int Excel_StreamRead_10kRows_Morion()
    {
        using StreamingWorkbookReader reader = MorionDocument.OpenStreamingWorkbookReader(_excelStream10kBytes);
        int rowCount = 0;
        foreach (SpreadsheetRowData row in reader.StreamReadRows("Telemetry", hasHeaderRow: false))
        {
            for (int i = 0; i < row.CellCount; i++)
            {
                _ = row.Cells[i].RawValue;
            }
            rowCount++;
        }
        return rowCount;
    }

    // -------------------------------------------------------------------------
    // 7-9. Excel 365 525-Function Formula Engine (Small 50 cells / Large 1,000 cells / Catalog)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Excel_Formula_Eval_50Cells")]
    [Benchmark]
    public byte[] Excel_Formula_PackageRecalc_50Cells_Morion() =>
        MorionDocument.EvaluateWorkbookFormulas(_formulaWorkbook50Bytes);

    [BenchmarkCategory("Excel_Formula_Eval_50Cells")]
    [Benchmark]
    public int Excel_Formula_InMemory_50Cells_Morion() =>
        MorionDocument.EvaluateAllFormulas(_formulaSheets50).Count;

    [BenchmarkCategory("Excel_Formula_Eval_1000Cells")]
    [Benchmark]
    public int Excel_Formula_InMemory_1000Cells_Morion() =>
        MorionDocument.EvaluateAllFormulas(_formulaSheets1000).Count;

    [BenchmarkCategory("Excel_Formula_Catalog_525Functions")]
    [Benchmark]
    public int Excel_Formula_CatalogSearch_525_Morion()
    {
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> all = SpreadsheetFormulaCatalog.AllFunctions;
        int matched = 0;
        for (int i = 0; i < all.Count; i++)
        {
            if (SpreadsheetFormulaCatalog.TryGet(all[i].Name, out _))
            {
                matched++;
            }
        }
        for (int q = 0; q < SearchQueries.Length; q++)
        {
            matched += SpreadsheetFormulaCatalog.Search(SearchQueries[q], maxResults: 16).Count;
        }
        return matched;
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------
    private static byte[] BuildExcelDomOpenXmlSdk(ExcelDomRow[] rows, int initialCap)
    {
        using var ms = new MemoryStream(initialCap);
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook, true))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new S.Workbook();

            var wsPart = wbPart.AddNewPart<WorksheetPart>();
            var sheetData = new S.SheetData();

            var header = new S.Row { RowIndex = 1U };
            string[] headers = ["ID", "Region", "Product", "Qty", "UnitPrice", "Total"];
            for (int c = 0; c < headers.Length; c++)
            {
                header.AppendChild(CreateInlineStringCell(headers[c]));
            }
            sheetData.AppendChild(header);

            for (int i = 0; i < rows.Length; i++)
            {
                ExcelDomRow r = rows[i];
                var row = new S.Row { RowIndex = (uint)(i + 2) };
                row.AppendChild(CreateNumberCell(r.Id));
                row.AppendChild(CreateInlineStringCell(r.Region));
                row.AppendChild(CreateInlineStringCell(r.Product));
                row.AppendChild(CreateNumberCell(r.Quantity));
                row.AppendChild(CreateNumberCell(r.UnitPrice));
                row.AppendChild(CreateNumberCell(r.Total));
                sheetData.AppendChild(row);
            }

            wsPart.Worksheet = new S.Worksheet(sheetData);
            var sheets = wbPart.Workbook.AppendChild(new S.Sheets());
            sheets.AppendChild(new S.Sheet
            {
                Id = wbPart.GetIdOfPart(wsPart),
                SheetId = 1U,
                Name = "Sales"
            });
            wbPart.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static byte[] BuildExcelDomMorion(ExcelDomRow[] rows)
    {
        return MorionDocument.CreateWorkbook()
            .AddSheet("Sales", ws =>
            {
                ws.AddHeaderRow("ID", "Region", "Product", "Qty", "UnitPrice", "Total");
                foreach (ExcelDomRow r in rows)
                {
                    ws.AddRow(r.Id, r.Region, r.Product, r.Quantity, r.UnitPrice, r.Total);
                }
            })
            .ToBytes();
    }

    private static byte[] BuildExcelStreamOpenXmlSdk(ExcelStreamRow[] rows, int initialCap)
    {
        using var ms = new MemoryStream(initialCap);
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook, true))
        {
            var wbPart = doc.AddWorkbookPart();
            var wsPart = wbPart.AddNewPart<WorksheetPart>();

            using (var writer = OpenXmlWriter.Create(wsPart))
            {
                writer.WriteStartElement(new S.Worksheet());
                writer.WriteStartElement(new S.SheetData());

                writer.WriteStartElement(new S.Row());
                WriteSaxStringCell(writer, "ID");
                WriteSaxStringCell(writer, "Region");
                WriteSaxStringCell(writer, "Category");
                WriteSaxStringCell(writer, "Value");
                WriteSaxStringCell(writer, "Score");
                writer.WriteEndElement();

                Span<char> numBuf = stackalloc char[32];
                for (int i = 0; i < rows.Length; i++)
                {
                    ExcelStreamRow r = rows[i];
                    writer.WriteStartElement(new S.Row());
                    WriteSaxLongCell(writer, r.Id, numBuf);
                    WriteSaxStringCell(writer, r.Region);
                    WriteSaxStringCell(writer, r.Category);
                    WriteSaxDoubleCell(writer, r.Value, numBuf);
                    WriteSaxDoubleCell(writer, r.Score, numBuf);
                    writer.WriteEndElement();
                }

                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            using (var wbWriter = OpenXmlWriter.Create(wbPart))
            {
                wbWriter.WriteStartElement(new S.Workbook());
                wbWriter.WriteStartElement(new S.Sheets());
                wbWriter.WriteElement(new S.Sheet
                {
                    Id = wbPart.GetIdOfPart(wsPart),
                    SheetId = 1U,
                    Name = "Telemetry"
                });
                wbWriter.WriteEndElement();
                wbWriter.WriteEndElement();
            }
        }
        return ms.ToArray();
    }

    [System.Runtime.CompilerServices.InlineArray(5)]
    private struct RowBuffer5
    {
        private StreamingCellValue _element0;
    }

    private static byte[] BuildExcelStreamMorion(ExcelStreamRow[] rows, int initialCap)
    {
        using var ms = new MemoryStream(initialCap);
        using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook(ms, leaveOpen: true))
        {
            writer.BeginSheet("Telemetry", "ID", "Region", "Category", "Value", "Score");
            RowBuffer5 rowBuf = default;
            Span<StreamingCellValue> rowSpan = rowBuf;
            for (int i = 0; i < rows.Length; i++)
            {
                ExcelStreamRow r = rows[i];
                rowSpan[0] = StreamingCellValue.FromInt64(r.Id);
                rowSpan[1] = StreamingCellValue.FromText(r.Region);
                rowSpan[2] = StreamingCellValue.FromText(r.Category);
                rowSpan[3] = StreamingCellValue.FromDouble(r.Value);
                rowSpan[4] = StreamingCellValue.FromDouble(r.Score);
                writer.WriteTypedRow(rowSpan);
            }
            writer.Finish();
        }
        return ms.ToArray();
    }

    private static S.Cell CreateInlineStringCell(string value) =>
        new()
        {
            DataType = CellValues.InlineString,
            InlineString = new S.InlineString(new S.Text(value))
        };

    private static S.Cell CreateNumberCell(double value) =>
        new()
        {
            DataType = CellValues.Number,
            CellValue = new S.CellValue(value.ToString(CultureInfo.InvariantCulture))
        };

    private static string ResolveCellText(S.Cell cell, SharedStringTable? sst)
    {
        if (cell.InlineString?.Text?.Text is { } inlineText) return inlineText;
        string raw = cell.CellValue?.Text ?? string.Empty;
        if (cell.DataType?.Value == CellValues.SharedString && sst is not null && int.TryParse(raw, out int idx))
        {
            OpenXmlElement? item = sst.ElementAtOrDefault(idx);
            return item?.InnerText ?? raw;
        }
        return raw;
    }

    private static void WriteSaxStringCell(OpenXmlWriter writer, string value)
    {
        writer.WriteStartElement(new S.Cell(), InlineStrAttrs);
        writer.WriteStartElement(new S.InlineString());
        writer.WriteElement(new S.Text(value));
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteSaxLongCell(OpenXmlWriter writer, long value, Span<char> buf)
    {
        value.TryFormat(buf, out int written, provider: CultureInfo.InvariantCulture);
        writer.WriteStartElement(new S.Cell(), NumAttrs);
        writer.WriteElement(new S.CellValue(new string(buf[..written])));
        writer.WriteEndElement();
    }

    private static void WriteSaxDoubleCell(OpenXmlWriter writer, double value, Span<char> buf)
    {
        value.TryFormat(buf, out int written, provider: CultureInfo.InvariantCulture);
        writer.WriteStartElement(new S.Cell(), NumAttrs);
        writer.WriteElement(new S.CellValue(new string(buf[..written])));
        writer.WriteEndElement();
    }
}
