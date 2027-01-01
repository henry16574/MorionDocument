using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Morion.Document.Export;

/// <summary>
/// Output code structure emitted by <c>DocumentCSharpExporter</c>.
/// </summary>
public enum DocumentCSharpCodeStyle
{
    /// <summary>Full compilable C# source file with usings, namespace, and static <c>Build()</c> class.</summary>
    CompleteClass = 0,

    /// <summary>Reusable fluent builder statements ending with <c>byte[] documentBytes = ...ToBytes();</c>.</summary>
    MethodBodySnippet = 1,

    /// <summary>Runnable single-file C# program ending with <c>...Save("output...");</c>.</summary>
    TopLevelProgram = 2
}

/// <summary>
/// Strategy used for embedded images encountered inside source documents when generating C# code.
/// </summary>
public enum DocumentCSharpImageMode
{
    /// <summary>Emits <c>File.ReadAllBytes("assets/img_01.png")</c> and exports companion asset payloads in <see cref="DocumentCSharpExportResult.Assets"/>.</summary>
    ExternalFileReference = 0,

    /// <summary>Emits inline <c>Convert.FromBase64String("...")</c> payloads for a self-contained single <c>.cs</c> file.</summary>
    EmbeddedBase64 = 1,

    /// <summary>Emits descriptive C# comments documenting image dimensions and format without binary payloads.</summary>
    PlaceholderComment = 2
}

/// <summary>
/// Recognized source document family converted into fluent <c>Morion.Document</c> C# code.
/// </summary>
public enum DocumentCSharpSourceKind
{
    /// <summary>WordprocessingML (<c>.docx</c>, <c>.dotx</c>, or Flat OPC <c>.xml</c>).</summary>
    Word = 0,

    /// <summary>SpreadsheetML (<c>.xlsx</c> or <c>.xltx</c>).</summary>
    Spreadsheet = 1,

    /// <summary>PresentationML (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, or <c>.sldx</c>).</summary>
    Presentation = 2,

    /// <summary>Portable Document Format (<c>.pdf</c>).</summary>
    Pdf = 3
}

/// <summary>
/// Options controlling how Word, Excel, PowerPoint, and PDF documents are converted into <c>Morion.Document</c> fluent C# code.
/// </summary>
public sealed class DocumentCSharpExportOptions
{
    private static readonly System.Buffers.SearchValues<char> s_invalidAssetDirChars =
        System.Buffers.SearchValues.Create([.. Path.GetInvalidPathChars(), ':', '\0']);

    /// <summary>Gets or sets the generated C# output structure (default <see cref="DocumentCSharpCodeStyle.CompleteClass"/>).</summary>
    public DocumentCSharpCodeStyle CodeStyle { get; set; } = DocumentCSharpCodeStyle.CompleteClass;

    /// <summary>Gets or sets how embedded images are represented in generated C# code (default <see cref="DocumentCSharpImageMode.ExternalFileReference"/>).</summary>
    public DocumentCSharpImageMode ImageMode { get; set; } = DocumentCSharpImageMode.ExternalFileReference;

    /// <summary>Gets or sets the namespace declared in <see cref="DocumentCSharpCodeStyle.CompleteClass"/> output.</summary>
    public string Namespace { get; set; } = "GeneratedDocuments";

    /// <summary>Gets or sets the static factory class name in <see cref="DocumentCSharpCodeStyle.CompleteClass"/> output.</summary>
    public string ClassName { get; set; } = "GeneratedDocumentFactory";

    /// <summary>Gets or sets the factory method name returning <c>byte[]</c> in <see cref="DocumentCSharpCodeStyle.CompleteClass"/> output.</summary>
    public string MethodName { get; set; } = "Build";

    /// <summary>Gets or sets the relative companion assets folder name used by <see cref="DocumentCSharpImageMode.ExternalFileReference"/>.</summary>
    public string AssetsDirectoryName { get; set; } = "assets";

    /// <summary>Gets or sets the spaces per indentation level (1..8, default 4).</summary>
    public int IndentSize { get; set; } = 4;

    /// <summary>Gets or sets a value indicating whether helpful section comments are included in generated C#.</summary>
    public bool IncludeComments { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether core metadata calls (<c>WithMetadata</c>) are emitted.</summary>
    public bool IncludeMetadata { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether presentation speaker notes (<c>WithSpeakerNotes</c>) are emitted.</summary>
    public bool IncludeSpeakerNotes { get; set; } = true;

    /// <summary>Gets or sets an optional user or owner password for opening encrypted PDF documents.</summary>
    public string? PdfPassword { get; set; }

    /// <summary>Gets or sets an optional maximum number of rows emitted per worksheet when converting large spreadsheets.</summary>
    public int? MaxSpreadsheetRowsPerSheet { get; set; }

    /// <summary>
    /// Validates semantic contract invariants for cross-module and IPC boundaries.
    /// </summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (!Enum.IsDefined(CodeStyle))
        {
            violation = $"Unsupported DocumentCSharpCodeStyle '{CodeStyle}'.";
            return false;
        }

        if (!Enum.IsDefined(ImageMode))
        {
            violation = $"Unsupported DocumentCSharpImageMode '{ImageMode}'.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Namespace))
        {
            violation = "Namespace cannot be empty.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ClassName))
        {
            violation = "ClassName cannot be empty.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(MethodName))
        {
            violation = "MethodName cannot be empty.";
            return false;
        }

        if (IndentSize is < 1 or > 8)
        {
            violation = "IndentSize must be between 1 and 8.";
            return false;
        }

        if (MaxSpreadsheetRowsPerSheet is <= 0)
        {
            violation = "MaxSpreadsheetRowsPerSheet must be >= 1 when specified.";
            return false;
        }

        if (ImageMode == DocumentCSharpImageMode.ExternalFileReference)
        {
            if (string.IsNullOrWhiteSpace(AssetsDirectoryName))
            {
                violation = "AssetsDirectoryName cannot be empty when using ExternalFileReference image mode.";
                return false;
            }

            ReadOnlySpan<char> trimmedDir = AssetsDirectoryName.AsSpan().Trim();
            if (trimmedDir.SequenceEqual(".") ||
                Path.IsPathRooted(trimmedDir) ||
                trimmedDir.Contains("..", StringComparison.Ordinal) ||
                trimmedDir.ContainsAny(s_invalidAssetDirChars))
            {
                violation = "AssetsDirectoryName must be a safe relative directory path without '..', drive colons, or invalid characters.";
                return false;
            }
        }

        violation = null;
        return true;
    }
}

/// <summary>
/// Companion image asset payload generated alongside C# source code in <see cref="DocumentCSharpImageMode.ExternalFileReference"/> mode.
/// </summary>
public sealed record DocumentCSharpAsset(
    string RelativePath,
    string FileName,
    string ContentType,
    byte[] Bytes,
    int WidthPx,
    int HeightPx);

/// <summary>
/// Result produced when converting an existing Word, Excel, PowerPoint, or PDF document into fluent <c>Morion.Document</c> C# code.
/// </summary>
public sealed class DocumentCSharpExportResult
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Initializes a new <see cref="DocumentCSharpExportResult"/>.</summary>
    public DocumentCSharpExportResult(
        string code,
        DocumentCSharpSourceKind sourceKind,
        DocumentCSharpCodeStyle codeStyle,
        DocumentCSharpImageMode imageMode,
        IReadOnlyList<DocumentCSharpAsset> assets,
        IReadOnlyDictionary<string, string> statistics,
        IReadOnlyList<string> warnings)
    {
        Code = code ?? string.Empty;
        SourceKind = sourceKind;
        CodeStyle = codeStyle;
        ImageMode = imageMode;
        Assets = assets ?? [];
        Statistics = statistics ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Warnings = warnings ?? [];
    }

    /// <summary>Gets the generated C# source code.</summary>
    public string Code { get; }

    /// <summary>Gets the detected source document format family.</summary>
    public DocumentCSharpSourceKind SourceKind { get; }

    /// <summary>Gets the C# output structure used during generation.</summary>
    public DocumentCSharpCodeStyle CodeStyle { get; }

    /// <summary>Gets the image embedding mode used during generation.</summary>
    public DocumentCSharpImageMode ImageMode { get; }

    /// <summary>Gets any companion external image assets referenced by <see cref="Code"/>.</summary>
    public IReadOnlyList<DocumentCSharpAsset> Assets { get; }

    /// <summary>Gets summary metrics describing converted document elements.</summary>
    public IReadOnlyDictionary<string, string> Statistics { get; }

    /// <summary>Gets non-fatal conversion notices or truncation warnings.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>
    /// Writes <see cref="Code"/> to <paramref name="outputCsPath"/> (UTF-8 without BOM) and writes any companion
    /// <see cref="Assets"/> relative to the destination directory. Returns the full paths of written companion assets.
    /// </summary>
    public IReadOnlyList<string> WriteToFile(string outputCsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        string fullCsPath = Path.GetFullPath(outputCsPath);
        string baseDir = Path.GetDirectoryName(fullCsPath)
            ?? throw new InvalidOperationException("Target C# output path has no directory.");
        Directory.CreateDirectory(baseDir);

        File.WriteAllText(fullCsPath, Code, Utf8NoBom);

        var writtenAssets = new List<string>(Assets.Count);
        string fullBaseWithSep = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        foreach (DocumentCSharpAsset asset in Assets)
        {
            if (asset is null ||
                string.IsNullOrWhiteSpace(asset.RelativePath) ||
                asset.RelativePath.Contains("..", StringComparison.Ordinal) ||
                asset.RelativePath.IndexOfAny([':', '\0']) >= 0 ||
                Path.IsPathRooted(asset.RelativePath))
            {
                throw new InvalidOperationException($"Companion asset path '{asset?.RelativePath}' is invalid or escapes output directory.");
            }

            string normalizedRel = asset.RelativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(normalizedRel) || Path.IsPathRooted(normalizedRel))
            {
                throw new InvalidOperationException($"Companion asset path '{asset.RelativePath}' escapes output directory.");
            }

            string fullAssetPath = Path.GetFullPath(Path.Combine(baseDir, normalizedRel));
            if (!fullAssetPath.StartsWith(fullBaseWithSep, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fullAssetPath, fullCsPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Companion asset path '{asset.RelativePath}' escapes output directory or collides with C# output file.");
            }

            string? assetDir = Path.GetDirectoryName(fullAssetPath);
            if (!string.IsNullOrEmpty(assetDir))
            {
                Directory.CreateDirectory(assetDir);
            }

            File.WriteAllBytes(fullAssetPath, asset.Bytes ?? []);
            writtenAssets.Add(fullAssetPath);
        }

        return writtenAssets;
    }
}
