using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Markdig;
using Morion.Document.Graphics;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Pdf.Rendering;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Benchmarks;

/// <summary>
/// High-throughput batch scalability &amp; multi-core concurrency stress runner (<c>--batch-throughput</c>),
/// comparing single-thread (<c>Seq 1T</c>) vs all-core parallel (<c>Par All</c>) execution with exact GC and allocation tracking.
/// </summary>
internal static class BatchThroughputBenchmark
{
    private sealed record ThroughputRow(
        string Workload,
        string Scenario,
        double TotalMs,
        double MsPerDoc,
        double DocsPerSec,
        string Speedup,
        double CpuMs,
        double ActiveCores,
        double AllocMb,
        string GcCounts);

    public static async Task<int> RunAsync(string artifactsPath)
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
        int logicalCores = Environment.ProcessorCount;
        string runtimeDesc = RuntimeInformation.FrameworkDescription.Trim();
        Console.WriteLine($"=== Morion.Document Batch Multi-Core Throughput Benchmark ({logicalCores} logical cores · {runtimeDesc}) ===");

        var pdfBench = new PdfBenchmarks();
        pdfBench.GlobalSetup();
        var wordBench = new WordBenchmarks();
        wordBench.GlobalSetup();
        var sheetBench = new SpreadsheetBenchmarks();
        sheetBench.GlobalSetup();
        using var skiaRasterizer = new SkiaBenchmarkRasterizer();

        byte[] invoicePdf = pdfBench.Pdf_Invoice_Morion();
        IReadOnlyList<PdfPageRenderScene> scenes = MorionDocument.ExtractPdfPageRenderScenes(invoicePdf, [1]);
        var rasterInput = new PdfPageRenderInput(1, 1, scenes[0], invoicePdf);
        var rasterOpts150 = new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.Png };

        IReadOnlyList<InMemoryWorksheet> formulaSheets50 = BenchmarkDataFactory.CreateFormulaWorkloadSheets(100, 50);
        string richMd = MarkdownBridgeGoldenSamples.RichMarkdownSample;
        MarkdownPipeline markdigPipe = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

        var rows = new List<ThroughputRow>(24);

        // 1. PDF Invoice 1p Batch x 400 (QuestPDF vs Morion 1T & Parallel)
        MeasureGroup(rows, "PDF Invoice (25 items × 400)", 400,
        [
            ("Seq 1T: QuestPDF", false, () => pdfBench.Pdf_Invoice_QuestPDF().Length),
            ("Seq 1T: Morion.Document", false, () => pdfBench.Pdf_Invoice_Morion().Length),
            ("Par All: QuestPDF", true, () => pdfBench.Pdf_Invoice_QuestPDF().Length),
            ("Par All: Morion.Document", true, () => pdfBench.Pdf_Invoice_Morion().Length)
        ]);

        // 2. Word Report 20r Batch x 1,000 (OpenXml SDK vs Morion 1T & Parallel)
        MeasureGroup(rows, "Word Report (20 rows × 1,000)", 1000,
        [
            ("Seq 1T: OpenXml SDK", false, () => wordBench.Word_Create_20Rows_OpenXmlSdk().Length),
            ("Seq 1T: Morion.Document", false, () => wordBench.Word_Create_20Rows_Morion().Length),
            ("Par All: OpenXml SDK", true, () => wordBench.Word_Create_20Rows_OpenXmlSdk().Length),
            ("Par All: Morion.Document", true, () => wordBench.Word_Create_20Rows_Morion().Length)
        ]);

        // 3. Excel Stream Write 1,000 rows Batch x 200 (OpenXml SDK vs Morion 1T & Parallel)
        MeasureGroup(rows, "Excel Stream (1k rows × 200)", 200,
        [
            ("Seq 1T: OpenXml SDK", false, () => sheetBench.Excel_StreamWrite_1kRows_OpenXmlSdk().Length),
            ("Seq 1T: Morion.Document", false, () => sheetBench.Excel_StreamWrite_1kRows_Morion().Length),
            ("Par All: OpenXml SDK", true, () => sheetBench.Excel_StreamWrite_1kRows_OpenXmlSdk().Length),
            ("Par All: Morion.Document", true, () => sheetBench.Excel_StreamWrite_1kRows_Morion().Length)
        ]);

        // 4. Excel 525-Formula Engine In-Memory Batch x 1,000 (1T vs Parallel)
        MeasureGroup(rows, "Excel Formulas (50 cells × 1,000)", 1000,
        [
            ("Seq 1T: Morion Formula Engine", false, () => MorionDocument.EvaluateAllFormulas(formulaSheets50).Count),
            ("Par All: Morion Formula Engine", true, () => MorionDocument.EvaluateAllFormulas(formulaSheets50).Count)
        ]);

        // 5. PDF Page Rasterize 150 DPI PNG Batch x 80 (Apples-to-apples full PNG encode: SkiaSharp CPU vs Morion.Document.Graphics)
        await MeasureGroupAsync(rows, "PDF Raster 150 DPI PNG (× 80)", 80,
        [
            ("Seq 1T: SkiaSharp CPU", false, async () => (await skiaRasterizer.RasterizePageAsync(rasterInput, rasterOpts150).ConfigureAwait(false)).ImageBytes.Length),
            ("Seq 1T: Morion.Document.Graphics", false, async () => (await MorionPdfRasterizer.Default.RasterizePageAsync(rasterInput, rasterOpts150).ConfigureAwait(false)).ImageBytes.Length),
            ("Par All: SkiaSharp CPU", true, async () => (await skiaRasterizer.RasterizePageAsync(rasterInput, rasterOpts150).ConfigureAwait(false)).ImageBytes.Length),
            ("Par All: Morion.Document.Graphics", true, async () => (await MorionPdfRasterizer.Default.RasterizePageAsync(rasterInput, rasterOpts150).ConfigureAwait(false)).ImageBytes.Length)
        ]).ConfigureAwait(false);

        // 6. Markdown -> HTML5 Batch x 2,000 (Markdig vs Morion.Document.Markdown)
        MeasureGroup(rows, "Markdown → HTML5 (× 2,000)", 2000,
        [
            ("Seq 1T: Markdig 0.40", false, () => Markdig.Markdown.ToHtml(richMd, markdigPipe).Length),
            ("Seq 1T: Morion.Document.Markdown", false, () => MorionMarkdownDocument.ConvertMarkdownToHtml(richMd).Length),
            ("Par All: Markdig 0.40", true, () => Markdig.Markdown.ToHtml(richMd, markdigPipe).Length),
            ("Par All: Morion.Document.Markdown", true, () => MorionMarkdownDocument.ConvertMarkdownToHtml(richMd).Length)
        ]);

        string resultsDir = Path.Combine(artifactsPath, "results");
        Directory.CreateDirectory(resultsDir);
        string reportPath = Path.Combine(resultsDir, "BatchDocumentThroughput-report.md");

        var sb = new StringBuilder(4096);
        sb.AppendLine("# Morion.Document Batch Multi-Core Throughput Report");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Date: `{DateTime.UtcNow:yyyy-MM-dd}`");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Logical cores: `{logicalCores}`");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Runtime: `{runtimeDesc}` (`X64`)");
        sb.AppendLine();
        sb.AppendLine("| Workload | Scenario | Total (ms) | ms/op | Throughput (ops/s) | Speedup | CPU (ms) | Active Cores | Alloc (MB) | GC (0/1/2) |");
        sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |");
        foreach (ThroughputRow r in rows)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {r.Workload} | {r.Scenario} | {r.TotalMs:F1} | {r.MsPerDoc:F4} | {r.DocsPerSec:F1} | {r.Speedup} | {r.CpuMs:F1} | {r.ActiveCores:F2} | {r.AllocMb:F1} | {r.GcCounts} |");
        }

        File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"\nSaved batch throughput report: {reportPath}");
        return 0;
    }

    private static void MeasureGroup(
        List<ThroughputRow> output,
        string workloadName,
        int iterations,
        (string Scenario, bool ParallelExec, Func<int> Body)[] cases)
    {
        double baselineMs = 0.0;
        Console.WriteLine($"\n--- {workloadName} ---");

        for (int c = 0; c < cases.Length; c++)
        {
            (string scenario, bool parallelExec, Func<int> body) = cases[c];

            // Warm-up
            int warmupCount = Math.Min(12, iterations);
            long sink = 0;
            for (int w = 0; w < warmupCount; w++)
            {
                sink += body();
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            int g0Before = GC.CollectionCount(0);
            int g1Before = GC.CollectionCount(1);
            int g2Before = GC.CollectionCount(2);
            long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
            TimeSpan cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
            var sw = Stopwatch.StartNew();

            if (parallelExec)
            {
                Parallel.For(0, iterations, () => 0L, (idx, _, localSum) => localSum + body(),
                    localSum => System.Threading.Interlocked.Add(ref sink, localSum));
            }
            else
            {
                for (int i = 0; i < iterations; i++)
                {
                    sink += body();
                }
            }

            sw.Stop();
            TimeSpan cpuAfter = Process.GetCurrentProcess().TotalProcessorTime;
            long allocAfter = GC.GetTotalAllocatedBytes(precise: true);
            int g0 = GC.CollectionCount(0) - g0Before;
            int g1 = GC.CollectionCount(1) - g1Before;
            int g2 = GC.CollectionCount(2) - g2Before;

            if (sink == 0) throw new InvalidOperationException($"Anti-DCE guard failed on {scenario}.");

            double totalMs = Math.Max(0.05, sw.Elapsed.TotalMilliseconds);
            if (c == 0) baselineMs = totalMs;

            double msPerDoc = totalMs / iterations;
            double docsPerSec = iterations / (totalMs / 1000.0);
            double speedupVal = baselineMs / totalMs;
            string speedupStr = c == 0 ? "1.00×" : string.Create(CultureInfo.InvariantCulture, $"{speedupVal:F2}×");
            double cpuMs = Math.Max(0.0, (cpuAfter - cpuBefore).TotalMilliseconds);
            double activeCores = Math.Max(0.01, cpuMs / totalMs);
            double allocMb = Math.Max(0.0, (allocAfter - allocBefore) / (1024.0 * 1024.0));
            string gcStr = string.Create(CultureInfo.InvariantCulture, $"{g0}/{g1}/{g2}");

            Console.WriteLine($"  {scenario,-34} {totalMs,8:F1} ms | {docsPerSec,10:N1} ops/s | {speedupStr,7} | {allocMb,7:F1} MB | GC {gcStr}");
            output.Add(new ThroughputRow(workloadName, scenario, totalMs, msPerDoc, docsPerSec, speedupStr, cpuMs, activeCores, allocMb, gcStr));
        }
    }

    private static async Task MeasureGroupAsync(
        List<ThroughputRow> output,
        string workloadName,
        int iterations,
        (string Scenario, bool ParallelExec, Func<ValueTask<int>> Body)[] cases)
    {
        double baselineMs = 0.0;
        Console.WriteLine($"\n--- {workloadName} ---");
        var parallelOpts = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };
        int[] indices = new int[iterations];
        for (int i = 0; i < iterations; i++) indices[i] = i;

        for (int c = 0; c < cases.Length; c++)
        {
            (string scenario, bool parallelExec, Func<ValueTask<int>> body) = cases[c];

            int warmupCount = Math.Min(8, iterations);
            long sink = 0;
            for (int w = 0; w < warmupCount; w++)
            {
                sink += await body().ConfigureAwait(false);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            int g0Before = GC.CollectionCount(0);
            int g1Before = GC.CollectionCount(1);
            int g2Before = GC.CollectionCount(2);
            long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
            TimeSpan cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
            var sw = Stopwatch.StartNew();

            if (parallelExec)
            {
                await Parallel.ForEachAsync(indices, parallelOpts, async (_, _) =>
                {
                    int val = await body().ConfigureAwait(false);
                    System.Threading.Interlocked.Add(ref sink, val);
                }).ConfigureAwait(false);
            }
            else
            {
                for (int i = 0; i < iterations; i++)
                {
                    sink += await body().ConfigureAwait(false);
                }
            }

            sw.Stop();
            TimeSpan cpuAfter = Process.GetCurrentProcess().TotalProcessorTime;
            long allocAfter = GC.GetTotalAllocatedBytes(precise: true);
            int g0 = GC.CollectionCount(0) - g0Before;
            int g1 = GC.CollectionCount(1) - g1Before;
            int g2 = GC.CollectionCount(2) - g2Before;

            if (sink == 0) throw new InvalidOperationException($"Anti-DCE guard failed on {scenario}.");

            double totalMs = Math.Max(0.05, sw.Elapsed.TotalMilliseconds);
            if (c == 0) baselineMs = totalMs;

            double msPerDoc = totalMs / iterations;
            double docsPerSec = iterations / (totalMs / 1000.0);
            double speedupVal = baselineMs / totalMs;
            string speedupStr = c == 0 ? "1.00×" : string.Create(CultureInfo.InvariantCulture, $"{speedupVal:F2}×");
            double cpuMs = Math.Max(0.0, (cpuAfter - cpuBefore).TotalMilliseconds);
            double activeCores = Math.Max(0.01, cpuMs / totalMs);
            double allocMb = Math.Max(0.0, (allocAfter - allocBefore) / (1024.0 * 1024.0));
            string gcStr = string.Create(CultureInfo.InvariantCulture, $"{g0}/{g1}/{g2}");

            Console.WriteLine($"  {scenario,-34} {totalMs,8:F1} ms | {docsPerSec,10:N1} ops/s | {speedupStr,7} | {allocMb,7:F1} MB | GC {gcStr}");
            output.Add(new ThroughputRow(workloadName, scenario, totalMs, msPerDoc, docsPerSec, speedupStr, cpuMs, activeCores, allocMb, gcStr));
        }
    }
}
