using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Morion.Document.Export;
using Morion.Document.Merge;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Standalone fluent entry point for creating, editing, reading, streaming, evaluating formulas,
/// merging, applying themes, and exporting SpreadsheetML (<c>.xlsx</c>, <c>.xltx</c>) workbooks
/// without referencing the umbrella <c>Morion.Document</c> package.
/// </summary>
public static partial class MorionSpreadsheet
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Creates a new fluent Excel (<c>.xlsx</c> / <c>.xltx</c>) workbook builder.</summary>
    public static WorkbookBuilder Create() => new();

    /// <summary>Opens an Excel workbook or template (<c>.xlsx</c>, <c>.xltx</c>) from disk for editing.</summary>
    public static WorkbookTemplateEditor OpenTemplate(string path) => WorkbookTemplateEditor.Open(path);

    /// <summary>Opens an Excel workbook or template from in-memory bytes for editing.</summary>
    public static WorkbookTemplateEditor OpenTemplate(byte[] bytes) => WorkbookTemplateEditor.Open(bytes);

    /// <summary>Opens an Excel workbook or template from a stream for editing.</summary>
    public static WorkbookTemplateEditor OpenTemplate(Stream stream) => WorkbookTemplateEditor.Open(stream);

    /// <summary>Opens an existing Excel workbook from disk for fluent editing.</summary>
    public static WorkbookTemplateEditor Edit(string path) => WorkbookTemplateEditor.Open(path);

    /// <summary>Opens an existing Excel workbook from in-memory bytes for fluent editing.</summary>
    public static WorkbookTemplateEditor Edit(byte[] bytes) => WorkbookTemplateEditor.Open(bytes);

    /// <summary>Opens an existing Excel workbook from a stream for fluent editing.</summary>
    public static WorkbookTemplateEditor Edit(Stream stream) => WorkbookTemplateEditor.Open(stream);

    /// <summary>Reads an Excel workbook (<c>.xlsx</c> / <c>.xltx</c>) from a file path into a structured <see cref="WorkbookReadData"/> DOM.</summary>
    public static WorkbookReadData Read(string path) => WorkbookReader.Read(path);

    /// <summary>Reads an Excel workbook (<c>.xlsx</c> / <c>.xltx</c>) from a byte array into a structured <see cref="WorkbookReadData"/> DOM.</summary>
    public static WorkbookReadData Read(byte[] bytes) => WorkbookReader.Read(bytes);

    /// <summary>Reads an Excel workbook (<c>.xlsx</c> / <c>.xltx</c>) from a stream into a structured <see cref="WorkbookReadData"/> DOM.</summary>
    public static WorkbookReadData Read(Stream stream) => WorkbookReader.Read(stream);

    /// <summary>Reads strongly-typed rows from the specified worksheet in an Excel workbook file.</summary>
    public static IReadOnlyList<T> ReadRows<T>(string path, string sheetName, Func<SpreadsheetRowData, T> mapper, bool hasHeaderRow = true) =>
        WorkbookReader.Read(path).ReadRows(sheetName, mapper, hasHeaderRow);

    /// <summary>Reads strongly-typed rows from the specified worksheet in an in-memory Excel workbook.</summary>
    public static IReadOnlyList<T> ReadRows<T>(byte[] bytes, string sheetName, Func<SpreadsheetRowData, T> mapper, bool hasHeaderRow = true) =>
        WorkbookReader.Read(bytes).ReadRows(sheetName, mapper, hasHeaderRow);

    /// <summary>Reads strongly-typed rows from the specified worksheet in an Excel workbook stream.</summary>
    public static IReadOnlyList<T> ReadRows<T>(Stream stream, string sheetName, Func<SpreadsheetRowData, T> mapper, bool hasHeaderRow = true) =>
        WorkbookReader.Read(stream).ReadRows(sheetName, mapper, hasHeaderRow);

    /// <summary>Reads an A1 notation range slice from an Excel workbook file.</summary>
    public static SpreadsheetRangeReadData ReadRange(string path, string a1Range, string? defaultSheetName = null) =>
        WorkbookReader.Read(path).ReadRange(a1Range, defaultSheetName);

    /// <summary>Reads an A1 notation range slice from an in-memory Excel workbook.</summary>
    public static SpreadsheetRangeReadData ReadRange(byte[] bytes, string a1Range, string? defaultSheetName = null) =>
        WorkbookReader.Read(bytes).ReadRange(a1Range, defaultSheetName);

    /// <summary>Reads an A1 notation range slice from an Excel workbook stream.</summary>
    public static SpreadsheetRangeReadData ReadRange(Stream stream, string a1Range, string? defaultSheetName = null) =>
        WorkbookReader.Read(stream).ReadRange(a1Range, defaultSheetName);

    /// <summary>Creates a low-memory forward-only streaming Excel (<c>.xlsx</c>) writer targeting <paramref name="outputStream"/>.</summary>
    public static StreamingWorkbookWriter CreateStreamingWriter(
        Stream outputStream,
        bool leaveOpen = false,
        StreamingWorkbookOptions? options = null) =>
        StreamingWorkbookWriter.Create(outputStream, leaveOpen, options);

    /// <summary>Creates a low-memory forward-only streaming Excel (<c>.xlsx</c>) writer targeting a file at <paramref name="outputPath"/>.</summary>
    public static StreamingWorkbookWriter CreateStreamingWriter(
        string outputPath,
        StreamingWorkbookOptions? options = null) =>
        StreamingWorkbookWriter.Create(outputPath, options);

    /// <summary>Creates a forward-only streaming Excel template (<c>.xltx</c>) writer targeting <paramref name="outputStream"/>.</summary>
    public static StreamingWorkbookWriter CreateStreamingTemplate(
        Stream outputStream,
        bool leaveOpen = false,
        StreamingWorkbookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(outputStream);
        return StreamingWorkbookWriter.Create(outputStream, leaveOpen, CloneOptionsAsTemplate(options));
    }

    /// <summary>Creates a forward-only streaming Excel template (<c>.xltx</c>) writer targeting a file at <paramref name="outputPath"/>.</summary>
    public static StreamingWorkbookWriter CreateStreamingTemplate(
        string outputPath,
        StreamingWorkbookOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        return StreamingWorkbookWriter.Create(outputPath, CloneOptionsAsTemplate(options));
    }

    /// <summary>Opens a low-memory forward-only streaming Excel (<c>.xlsx</c> / <c>.xltx</c>) reader from a file path.</summary>
    public static StreamingWorkbookReader OpenStreamingReader(string path) =>
        StreamingWorkbookReader.Open(path);

    /// <summary>Opens a low-memory forward-only streaming Excel (<c>.xlsx</c> / <c>.xltx</c>) reader from a byte array.</summary>
    public static StreamingWorkbookReader OpenStreamingReader(byte[] bytes) =>
        StreamingWorkbookReader.Open(bytes);

    /// <summary>Opens a low-memory forward-only streaming Excel (<c>.xlsx</c> / <c>.xltx</c>) reader from a stream.</summary>
    public static StreamingWorkbookReader OpenStreamingReader(Stream stream, bool leaveOpen = false) =>
        StreamingWorkbookReader.Open(stream, leaveOpen);

    /// <summary>Evaluates an Excel formula expression against <paramref name="workbook"/> in the context of <paramref name="sheetName"/>.</summary>
    public static FormulaValue EvaluateFormula(WorkbookReadData workbook, string sheetName, string formula) =>
        SpreadsheetFormulaEvaluator.EvaluateFormula(workbook, sheetName, formula);

    /// <summary>Evaluates every formula cell across all supplied in-memory worksheets in a single memoized pass.</summary>
    public static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        IReadOnlyList<InMemoryWorksheet> sheets) =>
        SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

    /// <summary>Evaluates all formulas in an Excel (<c>.xlsx</c>) package and returns new bytes with cached <c>&lt;v&gt;</c> values.</summary>
    public static byte[] EvaluateWorkbookFormulas(byte[] xlsxBytes) =>
        SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsxBytes);

    /// <summary>Evaluates all formulas in an Excel (<c>.xlsx</c>) stream and returns updated bytes with cached <c>&lt;v&gt;</c> values.</summary>
    public static byte[] EvaluateWorkbookFormulas(Stream xlsxStream) =>
        SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsxStream);

    /// <summary>Evaluates all formulas in <paramref name="inputPath"/> and saves the recalculated workbook to <paramref name="outputPath"/>.</summary>
    public static void EvaluateWorkbookFormulasToFile(string inputPath, string outputPath) =>
        SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulasToFile(inputPath, outputPath);

    /// <summary>Verifies a candidate password against an Excel OOXML SHA-512 sheet/workbook protection hash.</summary>
    public static bool VerifyProtectionPassword(
        string password,
        string hashBase64,
        string saltBase64,
        int spinCount,
        string algorithmName = "SHA-512") =>
        string.Equals(algorithmName, "SHA-512", StringComparison.OrdinalIgnoreCase) &&
        ExcelProtectionHelper.VerifyPasswordSha512(password, hashBase64, saltBase64, spinCount);

    /// <summary>Rewrites unprefixed Excel 2010–365 formula functions with their ECMA-376 XML compatibility prefixes.</summary>
    public static string AddFormulaCompatibilityPrefixes(string formula) =>
        ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(formula);

    /// <summary>Merges multiple Excel workbooks from disk into a single in-memory <c>.xlsx</c> package.</summary>
    public static byte[] Merge(IEnumerable<string> paths, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.Merge(paths, options);

    /// <summary>Merges multiple in-memory Excel workbooks into a single <c>.xlsx</c> package.</summary>
    public static byte[] Merge(IEnumerable<byte[]> workbooks, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.Merge(workbooks, options);

    /// <summary>Merges multiple Excel workbook streams into a single <c>.xlsx</c> package.</summary>
    public static byte[] Merge(IEnumerable<Stream> streams, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.Merge(streams, options);

    /// <summary>Merges multiple Excel workbooks on disk and saves the combined workbook to <paramref name="outputPath"/>.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPath, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.MergeToFile(inputPaths, outputPath, options);

    /// <summary>Exports an Excel workbook on disk to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(string path, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return ConvertToHtml(fs, options);
    }

    /// <summary>Exports an in-memory Excel workbook to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(byte[] bytes, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        return ConvertToHtml(ms, options);
    }

    /// <summary>Exports an Excel workbook stream to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(Stream stream, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        TemplatePackage pkg = OpenValidatedWorkbookPackage(rawBytes, "HTML");
        return SpreadsheetHtmlConverter.Convert(pkg, options ?? new OoxmlHtmlExportOptions());
    }

    /// <summary>Exports an Excel workbook on disk and writes the resulting HTML5 file to <paramref name="outputHtmlPath"/>.</summary>
    public static void SaveAsHtml(string inputPath, string outputHtmlPath, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHtmlPath);
        string html = ConvertToHtml(inputPath, options);
        string fullOutput = EnsureParentDirectory(outputHtmlPath);
        File.WriteAllText(fullOutput, html, Utf8NoBom);
    }

    /// <summary>Converts an Excel workbook on disk into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(string path, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        DocumentCSharpExportOptions effective = ValidateCSharpOptions(options);
        return ConvertToCSharp(File.ReadAllBytes(path), effective);
    }

    /// <summary>Converts an in-memory Excel workbook into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(byte[] bytes, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new InvalidDataException("Source document payload cannot be empty.");
        }

        DocumentCSharpExportOptions effective = ValidateCSharpOptions(options);
        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        TemplatePackage pkg = OpenValidatedWorkbookPackage(rawBytes, "C#");
        return SpreadsheetCSharpConverter.Convert(rawBytes, pkg, effective);
    }

    /// <summary>Converts a readable Excel workbook stream into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(Stream stream, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return ConvertToCSharp(FlatOpcXmlConverter.ReadStreamBytes(stream), options);
    }

    /// <summary>Converts an Excel file on disk into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(string inputPath, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(inputPath, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts in-memory Excel bytes into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(byte[] bytes, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(bytes, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts an Excel stream into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(Stream stream, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(stream, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Applies an <see cref="OoxmlTheme"/> to an Excel workbook file and saves it to <paramref name="outputPath"/>.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, OoxmlTheme theme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(theme);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);

        TemplatePackage pkg = TemplatePackage.Open(inputPath, "xl/workbook.xml");
        WorkbookThemeApplier.ApplyToWorkbook(pkg, theme);
        WorkbookThemeApplier.SaveWorkbookPackage(pkg, outputPath);
    }

    /// <summary>Applies a named theme preset or theme file path to an Excel workbook file and saves it to <paramref name="outputPath"/>.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, string themePresetOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themePresetOrPath);
        ApplyThemeToFile(inputPath, outputPath, OoxmlThemeApplierShared.ResolveTheme(themePresetOrPath));
    }

    private static TemplatePackage OpenValidatedWorkbookPackage(byte[] packageBytes, string targetLabel)
    {
        TemplatePackage pkg = TemplatePackage.Open(packageBytes, "[Content_Types].xml");
        if (OoxmlFormatCatalog.HasMacroParts(
                pkg.XmlParts.Keys.Concat(pkg.BinaryParts.Keys),
                pkg.XmlParts.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException($"Macro-enabled OOXML packages cannot be exported to {targetLabel}.");
        }

        OoxmlDocumentKind kind = OoxmlPackageValidator.DetectDocumentKind(pkg.XmlParts);
        if (kind != OoxmlDocumentKind.Spreadsheet)
        {
            throw new NotSupportedException($"Expected a SpreadsheetML package for {targetLabel} export, but detected '{kind}'.");
        }

        return pkg;
    }

    private static StreamingWorkbookOptions CloneOptionsAsTemplate(StreamingWorkbookOptions? options)
    {
        if (options is null)
        {
            return new StreamingWorkbookOptions { SaveAsTemplate = true };
        }

        return new StreamingWorkbookOptions
        {
            DefaultFontName = options.DefaultFontName,
            DefaultFontSizePt = options.DefaultFontSizePt,
            StyleHeaderRow = options.StyleHeaderRow,
            HeaderFillHex = options.HeaderFillHex,
            HeaderFontColorHex = options.HeaderFontColorHex,
            DateFormatCode = options.DateFormatCode,
            CompressionLevel = options.CompressionLevel,
            EntryTimestampUtc = options.EntryTimestampUtc,
            Title = options.Title,
            Author = options.Author,
            SaveAsTemplate = true
        };
    }

    private static DocumentCSharpExportOptions ValidateCSharpOptions(DocumentCSharpExportOptions? options)
    {
        DocumentCSharpExportOptions effective = options ?? new DocumentCSharpExportOptions();
        if (!effective.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        return effective;
    }

    private static string EnsureParentDirectory(string outputPath)
    {
        string fullOutput = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        return fullOutput;
    }
}
