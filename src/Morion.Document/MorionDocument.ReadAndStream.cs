using System.Collections.Generic;
using System.IO;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Reads an Excel workbook (<c>.xlsx</c> / <c>.xltx</c>) from a file path into a structured, strongly typed <see cref="WorkbookReadData"/> DOM.
    /// </summary>
    public static WorkbookReadData ReadWorkbook(string path) =>
        WorkbookReader.Read(path);

    /// <summary>
    /// Reads an Excel workbook (<c>.xlsx</c> / <c>.xltx</c>) from a byte array into a structured, strongly typed <see cref="WorkbookReadData"/> DOM.
    /// </summary>
    public static WorkbookReadData ReadWorkbook(byte[] bytes) =>
        WorkbookReader.Read(bytes);

    /// <summary>
    /// Reads an Excel workbook (<c>.xlsx</c> / <c>.xltx</c>) from a stream into a structured, strongly typed <see cref="WorkbookReadData"/> DOM.
    /// </summary>
    public static WorkbookReadData ReadWorkbook(Stream stream) =>
        WorkbookReader.Read(stream);

    /// <summary>
    /// Reads an A1 notation range slice (for example, <c>"A1:D10"</c> or <c>"'Q1 Sales'!B2:E8"</c>) from an Excel workbook file.
    /// </summary>
    public static SpreadsheetRangeReadData ReadWorkbookRange(string path, string a1Range, string? defaultSheetName = null) =>
        ReadWorkbook(path).ReadRange(a1Range, defaultSheetName);

    /// <summary>
    /// Reads an A1 notation range slice from an in-memory Excel workbook byte array.
    /// </summary>
    public static SpreadsheetRangeReadData ReadWorkbookRange(byte[] bytes, string a1Range, string? defaultSheetName = null) =>
        ReadWorkbook(bytes).ReadRange(a1Range, defaultSheetName);

    /// <summary>
    /// Reads an A1 notation range slice from an Excel workbook stream.
    /// </summary>
    public static SpreadsheetRangeReadData ReadWorkbookRange(Stream stream, string a1Range, string? defaultSheetName = null) =>
        ReadWorkbook(stream).ReadRange(a1Range, defaultSheetName);

    /// <summary>
    /// Evaluates an Excel formula expression against <paramref name="workbook"/> in the context of <paramref name="sheetName"/>.
    /// </summary>
    public static FormulaValue EvaluateFormula(WorkbookReadData workbook, string sheetName, string formula) =>
        SpreadsheetFormulaEvaluator.EvaluateFormula(workbook, sheetName, formula);

    /// <summary>
    /// Evaluates every formula cell across all supplied in-memory worksheets in a single memoized pass without ZIP or XML serialization overhead.
    /// </summary>
    public static IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> EvaluateAllFormulas(
        IReadOnlyList<InMemoryWorksheet> sheets) =>
        SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

    /// <summary>
    /// Evaluates all formulas in an Excel (<c>.xlsx</c>) package and returns new package bytes with cached <c>&lt;v&gt;</c>
    /// values written back into every formula cell while preserving styles, formulas, charts, and other OPC parts.
    /// </summary>
    public static byte[] EvaluateWorkbookFormulas(byte[] xlsxBytes) =>
        SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsxBytes);

    /// <summary>
    /// Evaluates all formulas in an Excel (<c>.xlsx</c>) stream and returns updated package bytes with cached <c>&lt;v&gt;</c> values.
    /// </summary>
    public static byte[] EvaluateWorkbookFormulas(Stream xlsxStream) =>
        SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsxStream);

    /// <summary>
    /// Evaluates all formulas in <paramref name="inputPath"/> and saves the recalculated workbook to <paramref name="outputPath"/>.
    /// </summary>
    public static void EvaluateWorkbookFormulasToFile(string inputPath, string outputPath) =>
        SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulasToFile(inputPath, outputPath);

    /// <summary>
    /// Creates a low-memory forward-only streaming Excel (<c>.xlsx</c>) writer targeting <paramref name="outputStream"/>.
    /// </summary>
    public static StreamingWorkbookWriter CreateStreamingWorkbook(
        Stream outputStream,
        bool leaveOpen = false,
        StreamingWorkbookOptions? options = null) =>
        StreamingWorkbookWriter.Create(outputStream, leaveOpen, options);

    /// <summary>
    /// Creates a low-memory forward-only streaming Excel (<c>.xlsx</c>) writer targeting a file at <paramref name="outputPath"/>.
    /// </summary>
    public static StreamingWorkbookWriter CreateStreamingWorkbook(
        string outputPath,
        StreamingWorkbookOptions? options = null) =>
        StreamingWorkbookWriter.Create(outputPath, options);

    /// <summary>
    /// Opens a low-memory forward-only streaming Excel (<c>.xlsx</c> / <c>.xltx</c>) reader from a file path.
    /// </summary>
    public static StreamingWorkbookReader OpenStreamingWorkbookReader(string path) =>
        StreamingWorkbookReader.Open(path);

    /// <summary>
    /// Opens a low-memory forward-only streaming Excel (<c>.xlsx</c> / <c>.xltx</c>) reader from a byte array.
    /// </summary>
    public static StreamingWorkbookReader OpenStreamingWorkbookReader(byte[] bytes) =>
        StreamingWorkbookReader.Open(bytes);

    /// <summary>
    /// Opens a low-memory forward-only streaming Excel (<c>.xlsx</c> / <c>.xltx</c>) reader from a stream.
    /// </summary>
    public static StreamingWorkbookReader OpenStreamingWorkbookReader(Stream stream, bool leaveOpen = false) =>
        StreamingWorkbookReader.Open(stream, leaveOpen);

    /// <summary>
    /// Reads a Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML) from a file path into a structured <see cref="WordReadDocument"/> DOM.
    /// </summary>
    public static WordReadDocument ReadWordDocument(string path) =>
        WordDocumentReader.Read(path);

    /// <summary>
    /// Reads a Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML) from a byte array into a structured <see cref="WordReadDocument"/> DOM.
    /// </summary>
    public static WordReadDocument ReadWordDocument(byte[] bytes) =>
        WordDocumentReader.Read(bytes);

    /// <summary>
    /// Reads a Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML) from a stream into a structured <see cref="WordReadDocument"/> DOM.
    /// </summary>
    public static WordReadDocument ReadWordDocument(Stream stream) =>
        WordDocumentReader.Read(stream);
}
