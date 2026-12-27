using System.IO;
using Morion.Document.Export;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Converts a Word, Excel, PowerPoint, or PDF file on disk into clean, compilable <c>Morion.Document</c> fluent C# code.
    /// </summary>
    public static DocumentCSharpExportResult ConvertToCSharp(
        string path,
        DocumentCSharpExportOptions? options = null) =>
        DocumentCSharpExporter.ConvertToCSharp(path, options);

    /// <summary>
    /// Converts in-memory Word, Excel, PowerPoint, or PDF bytes into clean, compilable <c>Morion.Document</c> fluent C# code.
    /// </summary>
    public static DocumentCSharpExportResult ConvertToCSharp(
        byte[] bytes,
        DocumentCSharpExportOptions? options = null) =>
        DocumentCSharpExporter.ConvertToCSharp(bytes, options);

    /// <summary>
    /// Converts a readable Word, Excel, PowerPoint, or PDF stream into clean, compilable <c>Morion.Document</c> fluent C# code.
    /// </summary>
    public static DocumentCSharpExportResult ConvertToCSharp(
        Stream stream,
        DocumentCSharpExportOptions? options = null) =>
        DocumentCSharpExporter.ConvertToCSharp(stream, options);

    /// <summary>
    /// Converts a Word, Excel, PowerPoint, or PDF file on disk to C# source code and saves the <c>.cs</c> file
    /// (plus any companion asset files) to <paramref name="outputCsPath"/>.
    /// </summary>
    public static DocumentCSharpExportResult SaveAsCSharp(
        string inputPath,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null) =>
        DocumentCSharpExporter.SaveAsCSharp(inputPath, outputCsPath, options);

    /// <summary>
    /// Converts in-memory document bytes to C# source code and saves the <c>.cs</c> file
    /// (plus any companion asset files) to <paramref name="outputCsPath"/>.
    /// </summary>
    public static DocumentCSharpExportResult SaveAsCSharp(
        byte[] bytes,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null) =>
        DocumentCSharpExporter.SaveAsCSharp(bytes, outputCsPath, options);

    /// <summary>
    /// Converts a readable document stream to C# source code and saves the <c>.cs</c> file
    /// (plus any companion asset files) to <paramref name="outputCsPath"/>.
    /// </summary>
    public static DocumentCSharpExportResult SaveAsCSharp(
        Stream stream,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null) =>
        DocumentCSharpExporter.SaveAsCSharp(stream, outputCsPath, options);
}
