namespace Morion.Document.Markdown.Core.Syntax;

/// <summary>
/// GitHub Flavored Markdown 警示區塊類型。
/// </summary>
public enum MarkdownAlertKind
{
    /// <summary>一般提示備註（<c>[!NOTE]</c>）。</summary>
    Note,

    /// <summary>實用建議（<c>[!TIP]</c>）。</summary>
    Tip,

    /// <summary>重要須知（<c>[!IMPORTANT]</c>）。</summary>
    Important,

    /// <summary>警告訊息（<c>[!WARNING]</c>）。</summary>
    Warning,

    /// <summary>高風險警示（<c>[!CAUTION]</c>）。</summary>
    Caution
}

/// <summary>
/// GFM 表格欄位對齊方式。
/// </summary>
public enum MarkdownTableColumnAlignment
{
    /// <summary>未指定對齊。</summary>
    None,

    /// <summary>靠左對齊（<c>:---</c>）。</summary>
    Left,

    /// <summary>置中對齊（<c>:---:</c>）。</summary>
    Center,

    /// <summary>靠右對齊（<c>---:</c>）。</summary>
    Right
}

/// <summary>
/// 行內強調與文字裝飾語法種類。
/// </summary>
public enum MarkdownEmphasisKind
{
    /// <summary>斜體強調（<c>*text*</c> / <c>_text_</c>）。</summary>
    Emphasis,

    /// <summary>粗體強調（<c>**text**</c> / <c>__text__</c>）。</summary>
    Strong,

    /// <summary>刪除線（<c>~~text~~</c>）。</summary>
    Strikethrough,

    /// <summary>下標（<c>~text~</c>）。</summary>
    Subscript,

    /// <summary>上標（<c>^text^</c>）。</summary>
    Superscript,

    /// <summary>螢光標記（<c>==text==</c>）。</summary>
    Highlight
}

/// <summary>
/// 參考式連結或圖片之定義項目（<c>[label]: url "title"</c>）。
/// </summary>
/// <param name="Label">正規化後之參考標籤（忽略大小寫比對）。</param>
/// <param name="Url">目標連結位址。</param>
/// <param name="Title">選填標題文字。</param>
/// <param name="LineNumber">定義所在之 1-based 原始行號。</param>
public sealed record MarkdownLinkDefinition(
    string Label,
    string Url,
    string? Title = null,
    int LineNumber = 0);

/// <summary>
/// 腳註定義項目（<c>[^label]: content</c>）。
/// </summary>
/// <param name="Label">腳註識別標籤。</param>
/// <param name="Blocks">腳註內含之區塊節點集合。</param>
/// <param name="LineNumber">定義所在之 1-based 原始行號。</param>
public sealed record MarkdownFootnoteDefinition(
    string Label,
    IReadOnlyList<MarkdownBlock> Blocks,
    int LineNumber = 0);

/// <summary>
/// 解析後之完整 Markdown 抽象語法樹（AST）根文件模型。
/// </summary>
public sealed record MarkdownDocument
{
    private static readonly IReadOnlyDictionary<string, MarkdownLinkDefinition> s_emptyLinks =
        new Dictionary<string, MarkdownLinkDefinition>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, MarkdownFootnoteDefinition> s_emptyFootnotes =
        new Dictionary<string, MarkdownFootnoteDefinition>(StringComparer.OrdinalIgnoreCase);

    /// <summary>初始化空的 Markdown 文件實例。</summary>
    public MarkdownDocument()
    {
    }

    /// <summary>
    /// 依據頂層區塊集合、YAML Front Matter、參考連結定義與腳註定義建立 <see cref="MarkdownDocument"/>。
    /// </summary>
    /// <param name="blocks">頂層區塊節點集合。</param>
    /// <param name="yamlFrontMatter">文件開頭擷取之原始 YAML Front Matter 內容（未含分隔線）。</param>
    /// <param name="linkDefinitions">參考連結定義字典。</param>
    /// <param name="footnoteDefinitions">腳註定義字典。</param>
    public MarkdownDocument(
        IReadOnlyList<MarkdownBlock> blocks,
        string? yamlFrontMatter = null,
        IReadOnlyDictionary<string, MarkdownLinkDefinition>? linkDefinitions = null,
        IReadOnlyDictionary<string, MarkdownFootnoteDefinition>? footnoteDefinitions = null)
    {
        Blocks = blocks ?? [];
        YamlFrontMatter = yamlFrontMatter;
        LinkDefinitions = linkDefinitions ?? s_emptyLinks;
        FootnoteDefinitions = footnoteDefinitions ?? s_emptyFootnotes;
    }

    /// <summary>共用的空文件實例。</summary>
    public static MarkdownDocument Empty { get; } = new();

    /// <summary>文件頂層區塊節點有序集合。</summary>
    public IReadOnlyList<MarkdownBlock> Blocks { get; init; } = [];

    /// <summary>選填之 YAML Front Matter 原始文字（未啟用或不存在時為 <see langword="null"/>）。</summary>
    public string? YamlFrontMatter { get; init; }

    /// <summary>檔案內收集之參考連結與圖片定義映射表。</summary>
    public IReadOnlyDictionary<string, MarkdownLinkDefinition> LinkDefinitions { get; init; } = s_emptyLinks;

    /// <summary>檔案內收集之腳註定義映射表。</summary>
    public IReadOnlyDictionary<string, MarkdownFootnoteDefinition> FootnoteDefinitions { get; init; } = s_emptyFootnotes;
}
