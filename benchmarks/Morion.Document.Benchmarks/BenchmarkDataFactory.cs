using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Benchmarks;

internal sealed record WordParagraphData(string Heading, string[] Paragraphs);

internal sealed record ExcelDomRow(int Id, string Region, string Product, int Quantity, double UnitPrice, double Total);

internal sealed record ExcelStreamRow(long Id, string Region, string Category, double Value, double Score);

internal sealed record SlideContentData(string Title, string[] Bullets);

internal sealed record InvoiceLineItem(string Sku, string Description, int Qty, double UnitPrice, double Amount);

internal sealed record ReportRow(int Id, string Department, string Region, double Revenue, string Status);

internal sealed record KpiCardData(string Title, string Value, string Delta, string AccentHex);

internal static class BenchmarkDataFactory
{
    private static readonly string[] Regions = ["North America", "Europe", "Asia Pacific", "Latin America"];
    private static readonly string[] Products = ["Core Engine", "PDF Composer", "Stream Reader", "Markup Bridge", "Graphics Pack"];
    private static readonly string[] Departments = ["Engineering", "Platform", "Enterprise", "Operations", "Analytics"];
    private static readonly string[] Statuses = ["Active", "Verified", "Pending", "Completed"];

    public static string WordTitle => "Quarterly Architecture & Reliability Review";

    public static WordParagraphData[] CreateWordSections(int sectionCount = 3, int paragraphsPerSection = 7)
    {
        var sections = new WordParagraphData[sectionCount];
        string[] baseHeadings =
        [
            "Executive Summary",
            "Engine Architecture & NativeAOT Guarantees",
            "Operational Metrics & Verification",
            "Spreadsheet 525-Formula Engine Evaluation",
            "Zero-Skia Pure Managed PDF Rasterization",
            "Bidirectional CommonMark & Mermaid Bridge",
            "Archival Conformance (PDF/A & PDF/UA)",
            "Cryptographic PAdES B-B..B-LTA Signatures",
            "Streaming Low-Allocation Package Writers",
            "Enterprise Template & Merge Pipelines"
        ];

        int globalIdx = 1;
        for (int s = 0; s < sectionCount; s++)
        {
            int count = (s == sectionCount - 1 && sectionCount == 3 && paragraphsPerSection == 7) ? 6 : paragraphsPerSection;
            var paras = new string[count];
            for (int p = 0; p < count; p++)
            {
                paras[p] = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Paragraph {globalIdx++}: Morion.Document delivers deterministic, zero-reflection Open XML and PDF 1.7/2.0 generation with strict NativeAOT compatibility and zero native runtime dependencies across .NET 10 workloads.");
            }
            string title = baseHeadings[s % baseHeadings.Length];
            sections[s] = new WordParagraphData(string.Create(CultureInfo.InvariantCulture, $"{s + 1}. {title}"), paras);
        }
        return sections;
    }

    public static string[][] CreateWordTableRows(int rowCount = 20)
    {
        var rows = new string[rowCount][];
        for (int i = 0; i < rowCount; i++)
        {
            rows[i] =
            [
                string.Create(CultureInfo.InvariantCulture, $"CMP-{i + 1:000}"),
                Products[i % Products.Length],
                Statuses[i % Statuses.Length],
                string.Create(CultureInfo.InvariantCulture, $"{(i + 1) * 4.25:F2} ms")
            ];
        }
        return rows;
    }

    public static ExcelDomRow[] CreateExcelDomRows(int rowCount = 500)
    {
        var rows = new ExcelDomRow[rowCount];
        for (int i = 0; i < rowCount; i++)
        {
            int qty = (i % 15) + 1;
            double price = Math.Round(19.5 + (i % 30) * 12.25, 2);
            rows[i] = new ExcelDomRow(
                i + 1,
                Regions[i % Regions.Length],
                Products[i % Products.Length],
                qty,
                price,
                Math.Round(qty * price, 2));
        }
        return rows;
    }

    public static ExcelStreamRow[] CreateExcelStreamRows(int rowCount = 10_000)
    {
        var rows = new ExcelStreamRow[rowCount];
        for (int i = 0; i < rowCount; i++)
        {
            rows[i] = new ExcelStreamRow(
                i + 1,
                Regions[i % Regions.Length],
                Departments[i % Departments.Length],
                Math.Round((i + 1) * 1.37, 2),
                Math.Round(60.0 + (i % 40) * 0.95, 2));
        }
        return rows;
    }

    public static SlideContentData[] CreateSlides(int contentSlides = 9)
    {
        var slides = new SlideContentData[contentSlides];
        for (int i = 0; i < contentSlides; i++)
        {
            slides[i] = new SlideContentData(
                string.Create(CultureInfo.InvariantCulture, $"Slide {i + 2}: {Departments[i % Departments.Length]} Milestones"),
                [
                    string.Create(CultureInfo.InvariantCulture, $"Delivered zero-dependency milestone #{i + 1} with deterministic output."),
                    string.Create(CultureInfo.InvariantCulture, $"Verified ECMA-376 Open XML schema compliance across {Regions[i % Regions.Length]}."),
                    "Sustained low-allocation streaming throughput under .NET 10 NativeAOT.",
                    "Completed automated regression gate with zero warnings."
                ]);
        }
        return slides;
    }

    public static InvoiceLineItem[] CreateInvoiceItems(int count = 25)
    {
        var items = new InvoiceLineItem[count];
        for (int i = 0; i < count; i++)
        {
            int qty = (i % 5) + 1;
            double price = Math.Round(45.0 + i * 17.5, 2);
            items[i] = new InvoiceLineItem(
                string.Create(CultureInfo.InvariantCulture, $"SKU-{1000 + i}"),
                string.Create(CultureInfo.InvariantCulture, $"{Products[i % Products.Length]} Enterprise License ({Regions[i % Regions.Length]})"),
                qty,
                price,
                Math.Round(qty * price, 2));
        }
        return items;
    }

    public static ReportRow[] CreateReportRows(int count)
    {
        var rows = new ReportRow[count];
        for (int i = 0; i < count; i++)
        {
            rows[i] = new ReportRow(
                i + 1,
                Departments[i % Departments.Length],
                Regions[i % Regions.Length],
                Math.Round(12500.0 + (i * 431.75) % 85000.0, 2),
                Statuses[i % Statuses.Length]);
        }
        return rows;
    }

    public static KpiCardData[] CreateKpiCards() =>
    [
        new("Throughput", "142.8K/s", "+18.4%", "#10B981"),
        new("P99 Latency", "4.2 ms", "-22.1%", "#059669"),
        new("Memory Footprint", "3.58 MB", "-12.0%", "#047857"),
        new("OOXML Formats", "10 / 10", "100%", "#10B981"),
        new("Excel Functions", "525", "Excel 365", "#059669"),
        new("External Deps", "0", "Pure BCL", "#16A34A"),
        new("Test Pass Rate", "100%", "All Suites", "#10B981"),
        new("PDF/A Levels", "1b-4e", "Compliant", "#059669"),
        new("PDF/UA Support", "UA-1 / 2", "Tagged", "#047857"),
        new("AOT Warnings", "0", "Trim Safe", "#16A34A"),
        new("Unsafe Blocks", "0", "Managed", "#10B981"),
        new("Build Status", "Release", "Zero Warn", "#059669")
    ];

    public static IReadOnlyList<InMemoryWorksheet> CreateFormulaWorkloadSheets(int dataRows, int formulaCellsCount)
    {
        var dataCells = new List<InMemorySpreadsheetCell>(dataRows * 4);
        for (int r = 1; r <= dataRows; r++)
        {
            string sku = string.Create(CultureInfo.InvariantCulture, $"SKU-{1000 + r}");
            string region = Regions[(r - 1) % Regions.Length];
            double qty = ((r % 12) + 1) * 2.0;
            double price = Math.Round(25.0 + ((r * 7) % 90) * 1.5, 2);

            dataCells.Add(new InMemorySpreadsheetCell(r, 1, SpreadsheetReadValueType.Text, sku));
            dataCells.Add(new InMemorySpreadsheetCell(r, 2, SpreadsheetReadValueType.Text, region));
            dataCells.Add(new InMemorySpreadsheetCell(r, 3, SpreadsheetReadValueType.Number, null, NumericValue: qty));
            dataCells.Add(new InMemorySpreadsheetCell(r, 4, SpreadsheetReadValueType.Number, null, NumericValue: price));
        }

        string[] templates =
        [
            "=SUM(Data!C1:C{0})",
            "=AVERAGE(Data!D1:D{0})",
            "=SUMPRODUCT(Data!C1:C50, Data!D1:D50)",
            "=XLOOKUP(\"SKU-1015\", Data!A1:A{0}, Data!D1:D{0}, 0)",
            "=SUMIFS(Data!D1:D{0}, Data!B1:B{0}, \"Europe\")",
            "=LET(x, SUM(Data!C1:C25), y, AVERAGE(Data!D1:D25), ROUND(x * y / 10, 2))",
            "=LAMBDA(a, b, SQRT(a*a + b*b))(SUM(Data!C1:C10), SUM(Data!D1:D10))",
            "=NPV(0.06, Data!D1:D20) + PMT(0.05/12, 36, -10000)",
            "=STDEV.S(Data!D1:D40) + MEDIAN(Data!C1:C40)",
            "=IFERROR(INDEX(Data!D1:D{0}, MATCH(\"SKU-1020\", Data!A1:A{0}, 0)), 0)"
        ];

        var calcCells = new List<InMemorySpreadsheetCell>(formulaCellsCount);
        for (int i = 0; i < formulaCellsCount; i++)
        {
            int row = (i / 5) + 1;
            int col = (i % 5) + 1;
            int spanEnd = Math.Min(dataRows, 40 + ((i * 13) % Math.Max(1, dataRows - 39)));
            string expr = string.Format(CultureInfo.InvariantCulture, templates[i % templates.Length], spanEnd);
            calcCells.Add(new InMemorySpreadsheetCell(row, col, SpreadsheetReadValueType.Number, null, Formula: expr));
        }

        return
        [
            new InMemoryWorksheet("Data", dataCells),
            new InMemoryWorksheet("Analytics", calcCells)
        ];
    }

    public static string CreateHtmlReportSample(ReportRow[] rows)
    {
        var sb = new StringBuilder(8192);
        sb.Append("""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <style>
                body { font-family: Helvetica, Arial, sans-serif; color: #1E293B; font-size: 10pt; }
                h1 { color: #047857; font-size: 16pt; margin-bottom: 4pt; }
                p.lead { color: #475569; margin-bottom: 10pt; }
                table { width: 100%; border-collapse: collapse; }
                th { background-color: #047857; color: #FFFFFF; padding: 5pt; text-align: left; }
                td { border-bottom: 1px solid #E2E8F0; padding: 4pt; }
              </style>
            </head>
            <body>
              <h1>HTML5 + CSS3 Enterprise Ledger</h1>
              <p class="lead">Compiled directly via pure-managed HtmlToPdfLayoutCompiler with zero Chromium dependencies.</p>
              <table>
                <thead>
                  <tr><th>ID</th><th>Department</th><th>Region</th><th>Revenue</th><th>Status</th></tr>
                </thead>
                <tbody>
            """);
        for (int i = 0; i < rows.Length; i++)
        {
            ReportRow r = rows[i];
            sb.Append(CultureInfo.InvariantCulture,
                $"<tr><td>{r.Id}</td><td>{r.Department}</td><td>{r.Region}</td><td>${r.Revenue:N2}</td><td>{r.Status}</td></tr>");
        }
        sb.Append("</tbody></table></body></html>");
        return sb.ToString();
    }

    public static string CreateLargeMarkdownSpec(int sections = 12, int rowsPerTable = 12)
    {
        var sb = new StringBuilder(24 * 1024);
        sb.AppendLine("---");
        sb.AppendLine("title: Morion Enterprise Document Architecture Specification");
        sb.AppendLine("author: Morion Document Engineering");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine("# Enterprise Document Engine Specification");
        sb.AppendLine();

        for (int s = 1; s <= sections; s++)
        {
            string dept = Departments[(s - 1) % Departments.Length];
            sb.AppendLine(CultureInfo.InvariantCulture, $"## {s}. {dept} Subsystem Architecture");
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"Section {s} specifies **deterministic NativeAOT** binary generation, zero-reflection AST evaluation, and strict schema validation with inline energy relation $E_{{{s}}} = m c^2 + {s}\\hbar\\omega$.");
            sb.AppendLine();
            sb.AppendLine("> [!TIP]");
            sb.AppendLine("> Pure managed execution eliminates native C++ binary distribution and P/Invoke marshaling overhead.");
            sb.AppendLine();
            sb.AppendLine("- [x] Verified ECMA-376 OpenXML schema compliance");
            sb.AppendLine("- [x] Verified ISO 32000-1/2 PDF cross-reference integrity");
            sb.AppendLine();
            sb.AppendLine("| ID | Module | Region | Latency | Status |");
            sb.AppendLine("| :--- | :--- | :--- | ---: | :---: |");
            for (int r = 1; r <= rowsPerTable; r++)
            {
                string prod = Products[(s + r) % Products.Length];
                string reg = Regions[(s + r) % Regions.Length];
                string st = Statuses[(s + r) % Statuses.Length];
                double ms = Math.Round(0.45 + ((s * 3 + r) * 0.18), 2);
                sb.AppendLine(CultureInfo.InvariantCulture, $"| `{s:00}-{r:00}` | {prod} | {reg} | {ms:F2} ms | **{st}** |");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static (string FontPath, string FamilyName, byte[] Bytes) LoadCjkFont()
    {
        (string Path, string Family)[] candidates =
        [
            (@"C:\Windows\Fonts\msjh.ttc", "Microsoft JhengHei"),
            (@"C:\Windows\Fonts\mingliu.ttc", "MingLiU"),
            (@"C:\Windows\Fonts\arial.ttf", "Arial")
        ];

        foreach ((string path, string family) in candidates)
        {
            if (File.Exists(path))
            {
                return (path, family, File.ReadAllBytes(path));
            }
        }

        throw new FileNotFoundException("No suitable TrueType/CJK system font found in C:\\Windows\\Fonts.");
    }
}
