using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DocumentFormat.OpenXml.Packaging;
using QuestPDF.Fluent;
using SkiaSharp;

namespace Morion.Document.Benchmarks;

internal sealed record FidelityReport(
    string GeneratedAt,
    FidelityEnvironment Environment,
    FidelitySummary Summary,
    IReadOnlyList<FidelityCaseReport> FidelityCases,
    IReadOnlyList<ConformanceSuiteReport> ConformanceSuites);

internal sealed record FidelityEnvironment(
    string Os,
    string Runtime,
    string OpenXmlVersion,
    string QuestPdfVersion,
    string SkiaSharpVersion,
    string MarkdigVersion);

internal sealed record FidelitySummary(
    int Total,
    int Passed,
    int Failed);

internal sealed record FidelityCaseReport(
    string Name,
    string Category,
    string Target,
    string Status,
    string Metrics,
    double? PsnrDb = null,
    double? Ssim = null);

internal sealed record ConformanceSuiteReport(
    string Name,
    string Standard,
    string Reference,
    int VectorsTotal,
    int VectorsPassed,
    string Status,
    string Metrics);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
[JsonSerializable(typeof(FidelityReport))]
internal sealed partial class BenchmarkFidelityJsonContext : JsonSerializerContext;

internal static class FidelityReportWriter
{
    public static FidelityEnvironment CaptureEnvironment() =>
        new(
            RuntimeInformation.OSDescription.Trim(),
            RuntimeInformation.FrameworkDescription.Trim(),
            GetAssemblyVersion(typeof(WordprocessingDocument)),
            GetAssemblyVersion(typeof(QuestPDF.Fluent.Document)),
            GetAssemblyVersion(typeof(SKSurface)),
            GetAssemblyVersion(typeof(Markdig.Markdown)));

    public static string WriteJson(
        string path,
        IReadOnlyList<FidelityCaseReport> fidelityCases,
        IReadOnlyList<ConformanceSuiteReport> conformanceSuites)
    {
        int total = fidelityCases.Count;
        int passed = fidelityCases.Count(static c => c.Status == "PASS");
        int failed = total - passed;

        var report = new FidelityReport(
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            CaptureEnvironment(),
            new FidelitySummary(total, passed, failed),
            fidelityCases,
            conformanceSuites);

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(report, BenchmarkFidelityJsonContext.Default.FidelityReport);
        File.WriteAllText(path, json + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static string GetAssemblyVersion(Type markerType) =>
        markerType.Assembly.GetName().Version?.ToString() ?? "unknown";
}
