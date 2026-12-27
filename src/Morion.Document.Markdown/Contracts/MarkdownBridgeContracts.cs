using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Serialization;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Presentation;

namespace Morion.Document.Markdown.Contracts;

/// <summary>反向匯出 Markdown 時處理內嵌圖片的策略模式。</summary>
public enum MarkdownExportImageMode
{
    /// <summary>輸出 <c>![alt](assets/img_XX.ext)</c> 相對路徑連結並將圖檔列入附屬資產清單。</summary>
    ExternalFileReference = 0,

    /// <summary>以 <c>data:image/...;base64,...</c> URI 直接內嵌於 Markdown 中。</summary>
    EmbeddedBase64 = 1,

    /// <summary>略過二進位圖片負載，僅輸出替代文字註解或文字描述。</summary>
    Omit = 2
}

/// <summary>Markdown 轉為 PowerPoint 簡報時的投影片切分策略。</summary>
public enum MarkdownSlideSplitMode
{
    /// <summary>依水平分隔線 (<c>---</c>) 與一／二階標題 (<c>#</c> / <c>##</c>) 自動切分投影片。</summary>
    AutoHeadingsOrRule = 0,

    /// <summary>僅依據主題分隔線 (<c>---</c>) 切分投影片。</summary>
    HorizontalRuleOnly = 1,

    /// <summary>僅依據一階標題 (<c>#</c>) 或分隔線切分投影片。</summary>
    TopLevelHeadings = 2
}

/// <summary>從 Markdown 產生 C# Fluent 程式碼時的中繼目標格式。</summary>
public enum MarkdownCSharpTargetFormat
{
    /// <summary>產生 <c>MorionDocument.CreateWord()</c> Fluent 程式碼。</summary>
    Word = 0,

    /// <summary>產生 <c>MorionDocument.CreatePdf()</c> Fluent 程式碼。</summary>
    Pdf = 1,

    /// <summary>產生 <c>MorionDocument.CreatePresentation()</c> Fluent 程式碼。</summary>
    Presentation = 2,

    /// <summary>產生 <c>MorionDocument.CreateWorkbook()</c> Fluent 程式碼。</summary>
    Workbook = 3
}

/// <summary>由 Word / PDF / PowerPoint / Excel 轉換為 Markdown 時偵測到的來源文件類型。</summary>
public enum MarkdownSourceDocumentKind
{
    /// <summary>Word 文件（<c>.docx</c> / <c>.dotx</c> / Flat OPC <c>.xml</c>）。</summary>
    Word = 0,

    /// <summary>Excel 活頁簿（<c>.xlsx</c> / <c>.xltx</c>）。</summary>
    Spreadsheet = 1,

    /// <summary>PowerPoint 簡報（<c>.pptx</c> / <c>.potx</c> / <c>.ppsx</c> / <c>.sldx</c>）。</summary>
    Presentation = 2,

    /// <summary>PDF 文件（<c>.pdf</c>）。</summary>
    Pdf = 3
}

/// <summary>Markdown 轉 PDF 匯出選項。</summary>
public sealed record MarkdownToPdfOptions
{
    /// <summary>預設 PDF 匯出組態。</summary>
    public static MarkdownToPdfOptions Default { get; } = new();

    /// <summary>紙張大小設定，預設為 A4 直式。</summary>
    public PdfPagePreset PagePreset { get; init; } = PdfPagePreset.A4Portrait;

    /// <summary>頁面邊界（pt，16 至 144）。</summary>
    public double MarginPt { get; init; } = 42.0;

    /// <summary>Morion 主題名稱預設值。</summary>
    public string ThemePreset { get; init; } = "FluentLight";

    /// <summary>選填 PDF/A 合規等級。</summary>
    public PdfAConformanceLevel? PdfALevel { get; init; }

    /// <summary>是否啟用 PDF/UA-1 無障礙標籤結構樹。</summary>
    public bool EnablePdfUa { get; init; }

    /// <summary>PDF/UA 語言標籤（預設 <c>zh-TW</c>）。</summary>
    public string LanguageTag { get; init; } = "zh-TW";

    /// <summary>是否自動由標題建立 PDF 書籤大綱。</summary>
    public bool AutoBookmarksFromHeadings { get; init; } = true;

    /// <summary>是否以純向量 SVG 繪製 13 家族 Mermaid 圖表。</summary>
    public bool RenderMermaidAsVectorSvg { get; init; } = true;

    /// <summary>是否以純向量公式引擎繪製 LaTeX 數學式。</summary>
    public bool RenderMathEquations { get; init; } = true;

    /// <summary>解析相對圖片路徑時使用的工作基準目錄（選填）。</summary>
    public string? BaseDirectory { get; init; }

    /// <summary>驗證組態邊界。</summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (double.IsNaN(MarginPt) || double.IsInfinity(MarginPt) || MarginPt is < 12.0 or > 180.0)
        {
            violation = "MARKDOWN_BRIDGE_INVALID_MARGIN: MarginPt 必須介於 12 與 180 之間。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(LanguageTag))
        {
            violation = "MARKDOWN_BRIDGE_INVALID_LANGUAGE: LanguageTag 不可為空。";
            return false;
        }

        violation = null;
        return true;
    }
}

/// <summary>Markdown 轉 Word (<c>.docx</c>) 匯出選項。</summary>
public sealed record MarkdownToWordOptions
{
    /// <summary>預設 Word 匯出組態。</summary>
    public static MarkdownToWordOptions Default { get; } = new();

    /// <summary>Word 佈景主題預設名稱。</summary>
    public string ThemePreset { get; init; } = "FluentLight";

    /// <summary>是否將 YAML Front Matter 映射至 Word 核心文件屬性。</summary>
    public bool IncludeYamlMetadata { get; init; } = true;

    /// <summary>解析相對圖片路徑時使用的基準目錄（選填）。</summary>
    public string? BaseDirectory { get; init; }

    /// <summary>驗證組態邊界。</summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (string.IsNullOrWhiteSpace(ThemePreset))
        {
            violation = "MARKDOWN_BRIDGE_INVALID_THEME: ThemePreset 不可為空。";
            return false;
        }

        violation = null;
        return true;
    }
}

/// <summary>Markdown 轉 PowerPoint (<c>.pptx</c>) 匯出選項。</summary>
public sealed record MarkdownToPresentationOptions
{
    /// <summary>預設簡報匯出組態。</summary>
    public static MarkdownToPresentationOptions Default { get; } = new();

    /// <summary>簡報長寬比例預設值。</summary>
    public SlideSizePreset SlideSize { get; init; } = SlideSizePreset.Widescreen16x9;

    /// <summary>簡報佈景主題名稱。</summary>
    public string ThemePreset { get; init; } = "FluentLight";

    /// <summary>投影片切分方式。</summary>
    public MarkdownSlideSplitMode SplitMode { get; init; } = MarkdownSlideSplitMode.AutoHeadingsOrRule;

    /// <summary>解析相對圖片路徑時使用的基準目錄（選填）。</summary>
    public string? BaseDirectory { get; init; }

    /// <summary>驗證組態邊界。</summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (!Enum.IsDefined(SplitMode))
        {
            violation = "MARKDOWN_BRIDGE_INVALID_SPLIT_MODE: SplitMode 值不合法。";
            return false;
        }

        violation = null;
        return true;
    }
}

/// <summary>Markdown 轉 Excel (<c>.xlsx</c>) 匯出選項。</summary>
public sealed record MarkdownToWorkbookOptions
{
    /// <summary>預設活頁簿匯出組態。</summary>
    public static MarkdownToWorkbookOptions Default { get; } = new();

    /// <summary>若文件未包含任何 GFM 表格，是否改以大綱與段落摘要建立預設工作表。</summary>
    public bool CreateSummarySheetWhenNoTables { get; init; } = true;

    /// <summary>驗證組態邊界。</summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        violation = null;
        return true;
    }
}

/// <summary>Markdown 轉獨立 Fluent HTML5 匯出選項。</summary>
public sealed record MarkdownToHtmlOptions
{
    /// <summary>預設 HTML5 匯出組態。</summary>
    public static MarkdownToHtmlOptions Default { get; } = new();

    /// <summary>HTML 文件標題。</summary>
    public string? DocumentTitle { get; init; }

    /// <summary>是否採用深色 Fluent 樣式。</summary>
    public bool DarkMode { get; init; }

    /// <summary>是否啟用行內色碼膠囊增強。</summary>
    public bool EnableColorPills { get; init; } = true;

    /// <summary>是否輸出完整含 <c>&lt;style&gt;</c> 的獨立 HTML5 文件（否則僅輸出片段）。</summary>
    public bool WrapStandaloneHtmlDocument { get; init; } = true;

    /// <summary>驗證組態邊界。</summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        violation = null;
        return true;
    }
}

/// <summary>將 OOXML / PDF 反萃取為 Markdown 的選項契約。</summary>
public sealed record DocumentToMarkdownOptions
{
    /// <summary>預設反向萃取組態。</summary>
    public static DocumentToMarkdownOptions Default { get; } = new();

    /// <summary>圖片輸出處理模式。</summary>
    public MarkdownExportImageMode ImageMode { get; init; } = MarkdownExportImageMode.ExternalFileReference;

    /// <summary>外部圖片存放相對資料夾名稱（不可包含路徑跳脫片段）。</summary>
    public string AssetsDirectoryName { get; init; } = "assets";

    /// <summary>是否於開頭寫出 YAML Front Matter 中繼資料。</summary>
    public bool IncludeYamlFrontMatter { get; init; } = true;

    /// <summary>反萃取簡報時是否附加演講者備忘稿區塊。</summary>
    public bool IncludeSpeakerNotes { get; init; } = true;

    /// <summary>反萃取 Excel 工作表時每張工作表最大輸出資料列數（預設 500，上限 10,000）。</summary>
    public int MaxSpreadsheetRowsPerSheet { get; init; } = 500;

    /// <summary>開啟加密 PDF 時選填的密碼。</summary>
    public string? PdfPassword { get; init; }

    /// <summary>驗證組態與防路徑逃逸紅線。</summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (!Enum.IsDefined(ImageMode))
        {
            violation = "MARKDOWN_BRIDGE_INVALID_IMAGE_MODE: ImageMode 不合法。";
            return false;
        }

        if (ImageMode == MarkdownExportImageMode.ExternalFileReference)
        {
            string trimmedDir = AssetsDirectoryName?.Trim() ?? string.Empty;
            if (trimmedDir.Length == 0 ||
                trimmedDir == "." ||
                AssetsDirectoryName!.Contains("..", StringComparison.Ordinal) ||
                AssetsDirectoryName.Contains('/', StringComparison.Ordinal) ||
                AssetsDirectoryName.Contains('\\', StringComparison.Ordinal) ||
                AssetsDirectoryName.IndexOfAny([':', '\0']) >= 0 ||
                AssetsDirectoryName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Path.IsPathRooted(AssetsDirectoryName))
            {
                violation = "MARKDOWN_BRIDGE_INVALID_ASSETS_DIR: AssetsDirectoryName 必須為單層安全資料夾名稱。";
                return false;
            }
        }

        if (MaxSpreadsheetRowsPerSheet is < 1 or > 10_000)
        {
            violation = "MARKDOWN_BRIDGE_INVALID_MAX_ROWS: MaxSpreadsheetRowsPerSheet 必須介於 1 至 10,000。";
            return false;
        }

        violation = null;
        return true;
    }
}

/// <summary>反向轉換產生之伴隨圖片資產項目。</summary>
public sealed record MarkdownDocumentAsset(
    string RelativePath,
    string FileName,
    string ContentType,
    byte[] Bytes);

/// <summary>將 OOXML / PDF 轉換為 Markdown 的完整輸出結果。</summary>
public sealed record DocumentToMarkdownResult(
    string Markdown,
    MarkdownSourceDocumentKind SourceKind,
    IReadOnlyList<MarkdownDocumentAsset> Assets,
    IReadOnlyDictionary<string, string> Statistics,
    IReadOnlyList<string> Warnings)
{
    /// <summary>將產出的 Markdown 文字與所有伴隨圖片資產寫入指定檔案及同層資產目錄，回傳實際寫出的資產完整路徑。</summary>
    public IReadOnlyList<string> WriteToFile(string markdownPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        string fullMdPath = Path.GetFullPath(markdownPath);
        string parentDir = Path.GetDirectoryName(fullMdPath) ?? Environment.CurrentDirectory;
        Directory.CreateDirectory(parentDir);

        File.WriteAllText(fullMdPath, Markdown ?? string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        if (Assets.Count == 0)
        {
            return Array.Empty<string>();
        }

        var writtenAssets = new List<string>(Assets.Count);
        string dirWithSep = parentDir.EndsWith(Path.DirectorySeparatorChar)
            ? parentDir
            : parentDir + Path.DirectorySeparatorChar;
        foreach (MarkdownDocumentAsset asset in Assets)
        {
            if (asset is null ||
                string.IsNullOrWhiteSpace(asset.RelativePath) ||
                asset.RelativePath.Contains("..", StringComparison.Ordinal) ||
                asset.RelativePath.IndexOfAny([':', '\0']) >= 0 ||
                Path.IsPathRooted(asset.RelativePath))
            {
                throw new InvalidOperationException($"Unsafe asset path rejected: {asset?.RelativePath}");
            }

            string normalizedRel = asset.RelativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalizedRel))
            {
                throw new InvalidOperationException($"Unsafe asset path rejected: {asset.RelativePath}");
            }

            string targetFull = Path.GetFullPath(Path.Combine(parentDir, normalizedRel));
            if (!targetFull.StartsWith(dirWithSep, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(targetFull, fullMdPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Unsafe asset path rejected: {asset.RelativePath}");
            }

            string? assetDir = Path.GetDirectoryName(targetFull);
            if (!string.IsNullOrEmpty(assetDir))
            {
                Directory.CreateDirectory(assetDir);
            }

            File.WriteAllBytes(targetFull, asset.Bytes ?? []);
            writtenAssets.Add(targetFull);
        }

        return writtenAssets;
    }
}

/// <summary>Markdown 大綱標題導覽節點。</summary>
public sealed record MarkdownOutlineHeading(
    int Level,
    string Text,
    int LineNumber,
    string AnchorId);

/// <summary>Markdown 文件即時統計指標。</summary>
public sealed record MarkdownDocumentStats(
    int Words,
    int Characters,
    int Lines,
    int Headings,
    int CodeBlocks,
    int MermaidDiagrams,
    int MathExpressions,
    int Tables,
    int EstimatedReadingMinutes);

/// <summary>跨模組測試與契約驗證用之決定性黃金樣本集合。</summary>
public static class MarkdownBridgeGoldenSamples
{
    /// <summary>含 YAML、標題、表格、Alert、任務清單、Mermaid 與 LaTeX 數學式之決定性 Markdown 樣本。</summary>
    public const string RichMarkdownSample = """
        ---
        title: Morion Architecture Brief
        author: Morion AIVA
        ---

        # Architecture Overview

        Morion provides **zero-dependency** NativeAOT document pipelines with inline math $E = mc^2$ and accent color #0F6CBD.

        > [!NOTE]
        > All conversions run offline on pure .NET 10 BCL without COM automation.

        | Component | Runtime | Status |
        | :--- | :---: | ---: |
        | Morion.Document.Markdown.Core | .NET 10 | Ready |
        | Morion.Document | .NET 10 | Ready |

        - [x] Parse CommonMark and GFM AST
        - [x] Render Mermaid diagrams as vector SVG

        $$
        \int_{0}^{1} x^2 \, dx = \frac{1}{3}
        $$

        ```mermaid
        flowchart LR
            A[Markdown] --> B[Bridge]
            B --> C[PDF & OOXML]
        ```
        """;

    /// <summary>決定性預設 PDF 匯出選項。</summary>
    public static MarkdownToPdfOptions DefaultPdfOptions => MarkdownToPdfOptions.Default;

    /// <summary>決定性預設反向萃取選項。</summary>
    public static DocumentToMarkdownOptions DefaultReverseOptions => DocumentToMarkdownOptions.Default;
}

/// <summary><c>Morion.Document.Markdown</c> 編譯期零反射 STJ SourceGen 上下文。</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(MarkdownToPdfOptions))]
[JsonSerializable(typeof(MarkdownToWordOptions))]
[JsonSerializable(typeof(MarkdownToPresentationOptions))]
[JsonSerializable(typeof(MarkdownToWorkbookOptions))]
[JsonSerializable(typeof(MarkdownToHtmlOptions))]
[JsonSerializable(typeof(DocumentToMarkdownOptions))]
[JsonSerializable(typeof(MarkdownOutlineHeading))]
[JsonSerializable(typeof(IReadOnlyList<MarkdownOutlineHeading>))]
[JsonSerializable(typeof(MarkdownDocumentStats))]
[JsonSerializable(typeof(DocumentCSharpExportOptions))]
public sealed partial class MarkdownDocumentBridgeJsonContext : JsonSerializerContext;
