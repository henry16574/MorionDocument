using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Exporters.Csv;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using Morion.Document.Graphics;
using Morion.Document.Pdf;

namespace Morion.Document.Benchmarks;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
        string artifactsPath = ResolveArtifactsPath();

        if (args.Any(static a => string.Equals(a, "--verify", StringComparison.OrdinalIgnoreCase)))
        {
            return await RunVerificationAsync().ConfigureAwait(false);
        }
        if (args.Any(static a => string.Equals(a, "--fidelity", StringComparison.OrdinalIgnoreCase)))
        {
            return await DocumentFidelityVerifier.RunAsync(artifactsPath).ConfigureAwait(false);
        }
        if (args.Any(static a => string.Equals(a, "--batch-throughput", StringComparison.OrdinalIgnoreCase)))
        {
            return await BatchThroughputBenchmark.RunAsync(artifactsPath).ConfigureAwait(false);
        }

        bool hasCliJob = args.Any(static a =>
            string.Equals(a, "--job", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "-j", StringComparison.OrdinalIgnoreCase));

        ManualConfig config = ManualConfig.Create(DefaultConfig.Instance)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddDiagnoser(ThreadingDiagnoser.Default)
            .AddColumn(StatisticColumn.Median)
            .AddColumn(StatisticColumn.P95)
            .AddColumn(RankColumn.Arabic)
            .AddExporter(JsonExporter.Full)
            .WithArtifactsPath(artifactsPath);

        if (!hasCliJob)
        {
            config = config.AddJob(Job.Default
                .WithLaunchCount(1)
                .WithWarmupCount(3)
                .WithIterationCount(5));
        }

        string[] effectiveArgs = args.Length == 0 ? ["--filter", "*"] : args;
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(effectiveArgs, config);
        return 0;
    }

    private static string ResolveArtifactsPath()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MorionDocument.sln")))
            {
                return Path.Combine(dir.FullName, "artifacts", "benchmarks");
            }
            dir = dir.Parent;
        }
        return Path.Combine(Environment.CurrentDirectory, "artifacts", "benchmarks");
    }

    private static async Task<int> RunVerificationAsync()
    {
        Console.WriteLine("=== Morion.Document Comprehensive Benchmark Parity Verification (--verify) ===");

        // 1. PDF Suite
        var pdf = new PdfBenchmarks();
        pdf.GlobalSetup();
        Console.WriteLine("\n--- 1. PDF Engine (vs QuestPDF & UglyToad.PdfPig) ---");
        VerifyPdf("Pdf_Invoice_QuestPDF", pdf.Pdf_Invoice_QuestPDF());
        VerifyPdf("Pdf_Invoice_Morion", pdf.Pdf_Invoice_Morion());
        VerifyPdf("Pdf_Report_100Rows_QuestPDF", pdf.Pdf_Report_100Rows_QuestPDF());
        VerifyPdf("Pdf_Report_100Rows_Morion", pdf.Pdf_Report_100Rows_Morion());
        VerifyPdf("Pdf_Report_500Rows_QuestPDF", pdf.Pdf_Report_500Rows_QuestPDF());
        VerifyPdf("Pdf_Report_500Rows_Morion", pdf.Pdf_Report_500Rows_Morion());
        VerifyPdf("Pdf_Dashboard_QuestPDF", pdf.Pdf_Dashboard_QuestPDF());
        VerifyPdf("Pdf_Dashboard_Morion", pdf.Pdf_Dashboard_Morion());
        VerifyPdf("Pdf_Unicode_Cjk_QuestPDF", pdf.Pdf_Unicode_Cjk_QuestPDF());
        VerifyPdf("Pdf_Unicode_Cjk_Morion", pdf.Pdf_Unicode_Cjk_Morion());
        VerifyMetric("Pdf_Read_1Page_PdfPig", pdf.Pdf_Read_1Page_PdfPig(), "chars");
        VerifyMetric("Pdf_Read_1Page_Morion", pdf.Pdf_Read_1Page_Morion(), "chars");
        VerifyMetric("Pdf_Read_100Rows_PdfPig", pdf.Pdf_Read_100Rows_PdfPig(), "chars");
        VerifyMetric("Pdf_Read_100Rows_Morion", pdf.Pdf_Read_100Rows_Morion(), "chars");
        VerifyMetric("Pdf_Read_500Rows_PdfPig", pdf.Pdf_Read_500Rows_PdfPig(), "chars");
        VerifyMetric("Pdf_Read_500Rows_Morion", pdf.Pdf_Read_500Rows_Morion(), "chars");
        VerifyPdf("Pdf_HtmlToPdf_Morion", pdf.Pdf_HtmlToPdf_Morion());
        VerifyPdf("Pdf_TextPatch_Lossless_Morion", pdf.Pdf_TextPatch_Lossless_Morion());
        VerifyPdf("Pdf_Redact_ContentStrip_Morion", pdf.Pdf_Redact_ContentStrip_Morion());
        VerifyPdf("Pdf_Linearize_AnnexF_Morion", pdf.Pdf_Linearize_AnnexF_Morion());

        // 2. Word Suite
        var word = new WordBenchmarks();
        word.GlobalSetup();
        Console.WriteLine("\n--- 2. Word Engine (vs DocumentFormat.OpenXml) ---");
        VerifyBytes("Word_Create_20Rows_OpenXmlSdk", word.Word_Create_20Rows_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Word_Create_20Rows_Morion", word.Word_Create_20Rows_Morion(), validateOoxml: true);
        VerifyBytes("Word_Create_200Rows_OpenXmlSdk", word.Word_Create_200Rows_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Word_Create_200Rows_Morion", word.Word_Create_200Rows_Morion(), validateOoxml: true);
        VerifyEqualMetric("Word_Read_20Rows", word.Word_Read_20Rows_OpenXmlSdk(), word.Word_Read_20Rows_Morion(), "chars");
        VerifyEqualMetric("Word_Read_200Rows", word.Word_Read_200Rows_OpenXmlSdk(), word.Word_Read_200Rows_Morion(), "chars");
        VerifyBytes("Word_Merge_5Docs_OpenXmlSdk", word.Word_Merge_5Docs_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Word_Merge_5Docs_Morion", word.Word_Merge_5Docs_Morion(), validateOoxml: true);
        VerifyBytes("Word_Template_Bind_OpenXmlSdk", word.Word_Template_Bind_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Word_Template_Bind_Morion", word.Word_Template_Bind_Morion(), validateOoxml: true);

        // 3. Spreadsheet & 525-Formula Suite
        var sheet = new SpreadsheetBenchmarks();
        sheet.GlobalSetup();
        Console.WriteLine("\n--- 3. Excel & 525-Formula Engine (vs DocumentFormat.OpenXml) ---");
        VerifyBytes("Excel_Create_100Rows_OpenXmlSdk", sheet.Excel_Create_100Rows_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Excel_Create_100Rows_Morion", sheet.Excel_Create_100Rows_Morion(), validateOoxml: true);
        VerifyBytes("Excel_Create_500Rows_OpenXmlSdk", sheet.Excel_Create_500Rows_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Excel_Create_500Rows_Morion", sheet.Excel_Create_500Rows_Morion(), validateOoxml: true);
        VerifyEqualMetric("Excel_Read_500Rows", sheet.Excel_Read_500Rows_OpenXmlSdk(), sheet.Excel_Read_500Rows_Morion(), "cells");
        VerifyBytes("Excel_StreamWrite_1kRows_OpenXmlSdk", sheet.Excel_StreamWrite_1kRows_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Excel_StreamWrite_1kRows_Morion", sheet.Excel_StreamWrite_1kRows_Morion(), validateOoxml: true);
        VerifyBytes("Excel_StreamWrite_10kRows_OpenXmlSdk", sheet.Excel_StreamWrite_10kRows_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Excel_StreamWrite_10kRows_Morion", sheet.Excel_StreamWrite_10kRows_Morion(), validateOoxml: true);
        VerifyEqualMetric("Excel_StreamRead_10kRows", sheet.Excel_StreamRead_10kRows_OpenXmlSdk(), sheet.Excel_StreamRead_10kRows_Morion(), "rows");
        VerifyBytes("Excel_Formula_PackageRecalc_50Cells", sheet.Excel_Formula_PackageRecalc_50Cells_Morion(), validateOoxml: true);
        VerifyMetric("Excel_Formula_InMemory_50Cells", sheet.Excel_Formula_InMemory_50Cells_Morion(), "formulas");
        VerifyMetric("Excel_Formula_InMemory_1000Cells", sheet.Excel_Formula_InMemory_1000Cells_Morion(), "formulas");
        VerifyMetric("Excel_Formula_CatalogSearch_525", sheet.Excel_Formula_CatalogSearch_525_Morion(), "hits");

        // 4. PowerPoint & Math/OMML Suite
        var pptMath = new PresentationAndMathBenchmarks();
        pptMath.GlobalSetup();
        Console.WriteLine("\n--- 4. PowerPoint & Math/OMML Engine (vs DocumentFormat.OpenXml) ---");
        VerifyBytes("PowerPoint_Create_10Slides_OpenXmlSdk", pptMath.PowerPoint_Create_10Slides_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("PowerPoint_Create_10Slides_Morion", pptMath.PowerPoint_Create_10Slides_Morion(), validateOoxml: true);
        VerifyBytes("PowerPoint_Create_30Slides_OpenXmlSdk", pptMath.PowerPoint_Create_30Slides_OpenXmlSdk(), validateOoxml: false);
        VerifyBytes("PowerPoint_Create_30Slides_Morion", pptMath.PowerPoint_Create_30Slides_Morion(), validateOoxml: true);
        VerifyEqualMetric("PowerPoint_Read_10Slides", pptMath.PowerPoint_Read_10Slides_OpenXmlSdk(), pptMath.PowerPoint_Read_10Slides_Morion(), "chars");
        VerifyEqualMetric("PowerPoint_Read_30Slides", pptMath.PowerPoint_Read_30Slides_OpenXmlSdk(), pptMath.PowerPoint_Read_30Slides_Morion(), "chars");
        VerifyMetric("Math_Omml_ParseDom_OpenXmlSdk", pptMath.Math_Omml_ParseDom_OpenXmlSdk(), "xml-chars");
        VerifyMetric("Math_LatexToOmml_12Presets_Morion", pptMath.Math_LatexToOmml_12Presets_Morion(), "equations");
        VerifyMetric("Math_Omml_ExtractRuns_OpenXmlSdk", pptMath.Math_Omml_ExtractRuns_OpenXmlSdk(), "chars");
        VerifyMetric("Math_OmmlToLatex_12Presets_Morion", pptMath.Math_OmmlToLatex_12Presets_Morion(), "latex-chars");
        VerifyPdf("Math_ApplyPdfEquations_Morion", pptMath.Math_ApplyPdfEquations_Morion());

        // 5. Document.Graphics Suite
        var gfx = new DocumentGraphicsBenchmarks();
        try
        {
            gfx.GlobalSetup();
            Console.WriteLine("\n--- 5. Morion.Document.Graphics (vs SkiaSharp 4.x CPU) ---");
            VerifyMetric("Rasterize_Invoice96_SkiaSharp", await gfx.Rasterize_Invoice96_SkiaSharp().ConfigureAwait(false), "png-bytes");
            VerifyMetric("Rasterize_Invoice96_MorionGraphics", await gfx.Rasterize_Invoice96_MorionGraphics().ConfigureAwait(false), "png-bytes");
            VerifyMetric("Rasterize_Invoice150_SkiaSharp", await gfx.Rasterize_Invoice150_SkiaSharp().ConfigureAwait(false), "png-bytes");
            VerifyMetric("Rasterize_Invoice150_MorionGraphics", await gfx.Rasterize_Invoice150_MorionGraphics().ConfigureAwait(false), "png-bytes");
            VerifyMetric("Rasterize_DashboardJpeg_SkiaSharp", await gfx.Rasterize_DashboardJpeg_SkiaSharp().ConfigureAwait(false), "jpg-bytes");
            VerifyMetric("Rasterize_DashboardJpeg_MorionGraphics", await gfx.Rasterize_DashboardJpeg_MorionGraphics().ConfigureAwait(false), "jpg-bytes");
            VerifyEqualMetric("Rasterize_Dashboard300Rgba", await gfx.Rasterize_Dashboard300Rgba_SkiaSharp().ConfigureAwait(false), await gfx.Rasterize_Dashboard300Rgba_MorionGraphics().ConfigureAwait(false), "rgba-bytes");
            VerifyMetric("PixelDiff_150Dpi_SkiaSharp", (int)gfx.PixelDiff_150Dpi_SkiaSharp(), "changed+png");
            VerifyMetric("PixelDiff_150Dpi_MorionGraphics", (int)gfx.PixelDiff_150Dpi_MorionGraphics(), "changed+png");
        }
        finally
        {
            gfx.GlobalCleanup();
        }

        // 6. Document.Markdown Bridge Suite
        var md = new MarkdownBridgeBenchmarks();
        md.GlobalSetup();
        Console.WriteLine("\n--- 6. Morion.Document.Markdown Bridge (vs Markdig / QuestPDF / OpenXml / PdfPig) ---");
        VerifyMetric("Markdown_ToHtml_Markdig", md.Markdown_ToHtml_Markdig(), "html-chars");
        VerifyMetric("Markdown_ToHtml_Morion", md.Markdown_ToHtml_Morion(), "html-chars");
        VerifyMetric("Markdown_ToHtml_Large_Markdig", md.Markdown_ToHtml_Large_Markdig(), "html-chars");
        VerifyMetric("Markdown_ToHtml_Large_Morion", md.Markdown_ToHtml_Large_Morion(), "html-chars");
        VerifyPdf("Markdown_ToPdf_MarkdigQuestPdf", md.Markdown_ToPdf_MarkdigQuestPdf());
        VerifyPdf("Markdown_ToPdf_Morion", md.Markdown_ToPdf_Morion());
        VerifyBytes("Markdown_ToWord_MarkdigOpenXmlSdk", md.Markdown_ToWord_MarkdigOpenXmlSdk(), validateOoxml: false);
        VerifyBytes("Markdown_ToWord_Morion", md.Markdown_ToWord_Morion(), validateOoxml: true);
        VerifyBytes("Markdown_ToWorkbook_Morion", md.Markdown_ToWorkbook_Morion(), validateOoxml: true);
        VerifyBytes("Markdown_ToPresentation_Morion", md.Markdown_ToPresentation_Morion(), validateOoxml: true);
        VerifyMetric("Markdown_ToCSharp_Morion", md.Markdown_ToCSharp_Morion(), "cs-chars");
        VerifyMetric("Reverse_DocxToMd_OpenXmlSdk", md.Reverse_DocxToMd_OpenXmlSdk(), "md-chars");
        VerifyMetric("Reverse_DocxToMd_Morion", md.Reverse_DocxToMd_Morion(), "md-chars");
        VerifyMetric("Reverse_PdfToMd_PdfPig", md.Reverse_PdfToMd_PdfPig(), "md-chars");
        VerifyMetric("Reverse_PdfToMd_Morion", md.Reverse_PdfToMd_Morion(), "md-chars");

        Console.WriteLine("\n[PASS] All 6 suites (86 benchmark methods) verified successfully.");
        return 0;
    }

    private static void VerifyBytes(string label, byte[] bytes, bool validateOoxml)
    {
        if (bytes.Length == 0) throw new InvalidOperationException($"{label} produced empty output.");
        string validNote = string.Empty;
        if (validateOoxml)
        {
            using var ms = new MemoryStream(bytes, writable: false);
            OoxmlValidationReport report = MorionDocument.Validate(ms);
            if (!report.IsValid)
            {
                throw new InvalidOperationException(
                    $"{label} failed OOXML validation ({report.Issues.Count} issues: {string.Join(", ", report.Issues.Take(3).Select(static i => i.Code))}).");
            }
            validNote = " | Valid=True";
        }
        Console.WriteLine($"  {label,-44} {bytes.Length,10:N0} bytes{validNote}");
    }

    private static void VerifyMetric(string label, int value, string unit)
    {
        if (value <= 0) throw new InvalidOperationException($"{label} returned {value} {unit}.");
        Console.WriteLine($"  {label,-44} {value,10:N0} {unit}");
    }

    private static void VerifyEqualMetric(string label, int baselineVal, int morionVal, string unit)
    {
        if (baselineVal <= 0 || morionVal != baselineVal)
        {
            throw new InvalidOperationException($"{label} parity mismatch: Baseline={baselineVal}, Morion={morionVal} {unit}.");
        }
        Console.WriteLine($"  {label,-44} {morionVal,10:N0} {unit} (Exact Match)");
    }

    private static void VerifyPdf(string label, byte[] bytes)
    {
        if (bytes.Length == 0) throw new InvalidOperationException($"{label} produced empty PDF.");
        PdfInspectionReport info = MorionDocument.InspectPdf(bytes);
        if (info.PageCount <= 0) throw new InvalidOperationException($"{label} produced PDF with 0 pages.");
        Console.WriteLine($"  {label,-44} {bytes.Length,10:N0} bytes | Pages={info.PageCount}");
    }
}
