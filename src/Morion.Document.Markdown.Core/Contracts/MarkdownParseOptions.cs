namespace Morion.Document.Markdown.Core.Contracts;

/// <summary>
/// Markdown 解析管線之強型別組態契約，控制 CommonMark、GFM 與擴充語法開關及安全上限。
/// </summary>
public sealed record MarkdownParseOptions
{
    /// <summary>標準預設設定（啟用 CommonMark、GFM、GitHub Alerts、YAML Front Matter、Mermaid 與全擴充語法）。</summary>
    public static MarkdownParseOptions Default { get; } = new();

    /// <summary>嚴格 CommonMark 預設設定（僅保留標準 CommonMark 與參考連結，停用所有 GFM 與擴充語法）。</summary>
    public static MarkdownParseOptions CommonMarkStrict { get; } = new()
    {
        EnableGfmTables = false,
        EnableTaskLists = false,
        EnableStrikethrough = false,
        EnableAutolinks = false,
        EnableGitHubAlerts = false,
        EnableYamlFrontMatter = false,
        EnableMermaidDiagrams = false,
        EnableFootnotes = false,
        EnableDefinitionLists = false,
        EnableSubSuperscript = false,
        EnableHighlightMark = false,
        EnableMath = false,
        EnableReferenceLinks = true,
        MaxNestingDepth = 64,
        MaxInputLength = 4_000_000
    };

    /// <summary>是否啟用 GFM 管線表格解析。</summary>
    public bool EnableGfmTables { get; init; } = true;

    /// <summary>是否啟用 GFM 核取方塊任務清單（<c>- [ ]</c> / <c>- [x]</c>）。</summary>
    public bool EnableTaskLists { get; init; } = true;

    /// <summary>是否啟用刪除線語法（<c>~~text~~</c>）。</summary>
    public bool EnableStrikethrough { get; init; } = true;

    /// <summary>是否啟用純文字 URL／Email 自動連結辨識。</summary>
    public bool EnableAutolinks { get; init; } = true;

    /// <summary>是否啟用 GitHub Alerts 警示引用區塊（<c>[!NOTE]</c>、<c>[!TIP]</c>、<c>[!IMPORTANT]</c>、<c>[!WARNING]</c>、<c>[!CAUTION]</c>）。</summary>
    public bool EnableGitHubAlerts { get; init; } = true;

    /// <summary>是否解析文件開頭之 YAML Front Matter 區段（<c>---</c>）。</summary>
    public bool EnableYamlFrontMatter { get; init; } = true;

    /// <summary>是否將 <c>mermaid</c> 圍欄區塊解析為結構化 <c>MarkdownDiagramBlock</c>。</summary>
    public bool EnableMermaidDiagrams { get; init; } = true;

    /// <summary>是否啟用腳註參考與定義（<c>[^id]</c> / <c>[^id]:</c>）。</summary>
    public bool EnableFootnotes { get; init; } = true;

    /// <summary>是否啟用定義清單語法（<c>Term</c> 與 <c>: Definition</c>）。</summary>
    public bool EnableDefinitionLists { get; init; } = true;

    /// <summary>是否啟用下標（<c>~sub~</c>）與上標（<c>^sup^</c>）語法。</summary>
    public bool EnableSubSuperscript { get; init; } = true;

    /// <summary>是否啟用螢光標記語法（<c>==mark==</c>）。</summary>
    public bool EnableHighlightMark { get; init; } = true;

    /// <summary>是否啟用 LaTeX 數學公式語法（區塊 <c>$$...$$</c> / <c>```math</c> 與行內 <c>$...$</c>）。</summary>
    public bool EnableMath { get; init; } = true;

    /// <summary>是否啟用參考式連結與圖片定義解析（<c>[text][ref]</c>）。</summary>
    public bool EnableReferenceLinks { get; init; } = true;

    /// <summary>區塊與行內遞迴最大允許巢狀深度（預設 64，防止惡意深度巢狀堆疊溢位）。</summary>
    public int MaxNestingDepth { get; init; } = 64;

    /// <summary>單次輸入 Markdown 文本最大允許字元數（預設 4,000,000 字元）。</summary>
    public int MaxInputLength { get; init; } = 4_000_000;

    /// <summary>
    /// 驗證解析組態契約是否符合可執行不變量邊界。
    /// </summary>
    /// <param name="violation">違反契約時回傳明確錯誤碼與說明；合規時為 <see langword="null"/>。</param>
    /// <returns>是否通過語義契約驗證。</returns>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (MaxNestingDepth is < 1 or > 512)
        {
            violation = "MARKDOWN_PARSE_INVALID_NESTING_DEPTH: MaxNestingDepth 必須介於 1 至 512 之間。";
            return false;
        }

        if (MaxInputLength is < 1 or > 64_000_000)
        {
            violation = "MARKDOWN_PARSE_INVALID_INPUT_LENGTH: MaxInputLength 必須介於 1 至 64,000,000 字元之間。";
            return false;
        }

        violation = null;
        return true;
    }
}
