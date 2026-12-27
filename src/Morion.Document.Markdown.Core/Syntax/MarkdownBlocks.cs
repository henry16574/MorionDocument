using Morion.Document.Markdown.Core.Mermaid;

namespace Morion.Document.Markdown.Core.Syntax;

/// <summary>
/// Markdown 區塊層級語法節點之抽象基底紀錄型別。
/// </summary>
public abstract record MarkdownBlock
{
    /// <summary>該區塊於原始輸入中之 1-based 起始行號（未知時為 0）。</summary>
    public int LineNumber { get; init; }
}

/// <summary>
/// 標題區塊節點（ATX <c>#..######</c> 與 Setext <c>===</c> / <c>---</c>）。
/// </summary>
/// <param name="Level">標題階層（1 至 6）。</param>
/// <param name="Inlines">標題內含之行內語法節點集合。</param>
public sealed record MarkdownHeadingBlock(
    int Level,
    IReadOnlyList<MarkdownInline> Inlines) : MarkdownBlock;

/// <summary>
/// 段落區塊節點。
/// </summary>
/// <param name="Inlines">段落內含之行內語法節點集合。</param>
public sealed record MarkdownParagraphBlock(
    IReadOnlyList<MarkdownInline> Inlines) : MarkdownBlock;

/// <summary>
/// 主題分隔線區塊節點（<c>---</c>、<c>***</c>、<c>___</c>）。
/// </summary>
public sealed record MarkdownThematicBreakBlock : MarkdownBlock;

/// <summary>
/// 圍欄程式碼區塊節點（支援 <c>```</c> / <c>~~~</c> 與擴充 <c>startline=N</c> 屬性）。
/// </summary>
/// <param name="Language">正規化後之主要程式語言識別字（例如 <c>csharp</c>）。</param>
/// <param name="Code">程式碼主體內容。</param>
/// <param name="InfoString">完整圍欄資訊字串（含語言與擴充參數）。</param>
/// <param name="StartLineNumber">起始顯示行號（由 <c>startline=N</c> 解析，預設為 1）。</param>
/// <param name="FenceChar">圍欄字元（<c>`</c> 或 <c>~</c>）。</param>
/// <param name="FenceLength">圍欄符號長度（至少為 3）。</param>
public sealed record MarkdownFencedCodeBlock(
    string? Language,
    string Code,
    string? InfoString = null,
    int StartLineNumber = 1,
    char FenceChar = '`',
    int FenceLength = 3) : MarkdownBlock;

/// <summary>
/// 四空白或 Tab 縮排程式碼區塊節點。
/// </summary>
/// <param name="Code">已去除前置 4 空白縮排之程式碼內容。</param>
public sealed record MarkdownIndentedCodeBlock(string Code) : MarkdownBlock;

/// <summary>
/// 圖表圍欄區塊節點（主要承載 <c>mermaid</c> 原始碼與預解析結果）。
/// </summary>
/// <param name="Language">圖表語言識別字（預設為 <c>mermaid</c>）。</param>
/// <param name="SourceCode">圖表原始語法文字。</param>
/// <param name="ParsedDiagram">若已執行解析，保存結構化之 <see cref="MermaidDiagramDocument"/>；否則為 <see langword="null"/>。</param>
public sealed record MarkdownDiagramBlock(
    string Language,
    string SourceCode,
    MermaidDiagramDocument? ParsedDiagram = null) : MarkdownBlock;

/// <summary>
/// 引用區塊節點（<c>&gt;</c>）。
/// </summary>
/// <param name="Blocks">引用區塊內部嵌套之子區塊集合。</param>
public sealed record MarkdownQuoteBlock(
    IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock;

/// <summary>
/// GitHub 風格警示引用區塊節點（<c>&gt; [!NOTE]</c> 等）。
/// </summary>
/// <param name="Kind">警示區塊類型。</param>
/// <param name="Blocks">警示區塊內部含括之子區塊集合。</param>
public sealed record MarkdownAlertBlock(
    MarkdownAlertKind Kind,
    IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock;

/// <summary>
/// 有序或無序清單區塊節點。
/// </summary>
/// <param name="IsOrdered">是否為有序清單（<c>1.</c> / <c>1)</c>）。</param>
/// <param name="Items">清單項目集合。</param>
/// <param name="StartNumber">有序清單之起始編號（預設為 1）。</param>
/// <param name="IsLoose">是否為包含空白行分隔之鬆散清單。</param>
public sealed record MarkdownListBlock(
    bool IsOrdered,
    IReadOnlyList<MarkdownListItemBlock> Items,
    int StartNumber = 1,
    bool IsLoose = false) : MarkdownBlock;

/// <summary>
/// 清單項目區塊節點（支援 GFM 核取方塊任務項目 <c>[ ]</c> / <c>[x]</c>）。
/// </summary>
/// <param name="Blocks">清單項目內含之子區塊集合。</param>
/// <param name="IsTask">是否為任務核取清單項目。</param>
/// <param name="IsChecked">任務項目之勾選狀態（非任務項目時為 <see langword="null"/>）。</param>
public sealed record MarkdownListItemBlock(
    IReadOnlyList<MarkdownBlock> Blocks,
    bool IsTask = false,
    bool? IsChecked = null) : MarkdownBlock;

/// <summary>
/// GFM 表格單一儲存格語法節點。
/// </summary>
/// <param name="Inlines">儲存格內含之行內語法節點集合。</param>
public sealed record MarkdownTableCell(IReadOnlyList<MarkdownInline> Inlines);

/// <summary>
/// GFM 管線表格區塊節點。
/// </summary>
/// <param name="Headers">表頭儲存格集合。</param>
/// <param name="Alignments">各欄位對齊設定集合。</param>
/// <param name="Rows">資料列集合（每列為儲存格集合）。</param>
public sealed record MarkdownTableBlock(
    IReadOnlyList<MarkdownTableCell> Headers,
    IReadOnlyList<MarkdownTableColumnAlignment> Alignments,
    IReadOnlyList<IReadOnlyList<MarkdownTableCell>> Rows) : MarkdownBlock;

/// <summary>
/// 定義清單單一術語與其多筆定義項目。
/// </summary>
/// <param name="Term">術語標題行內節點集合。</param>
/// <param name="Definitions">對應之多筆定義區塊集合。</param>
public sealed record MarkdownDefinitionItem(
    IReadOnlyList<MarkdownInline> Term,
    IReadOnlyList<IReadOnlyList<MarkdownBlock>> Definitions);

/// <summary>
/// 擴充定義清單區塊節點（<c>Term</c> 與 <c>: Definition</c>）。
/// </summary>
/// <param name="Items">定義清單項目集合。</param>
public sealed record MarkdownDefinitionListBlock(
    IReadOnlyList<MarkdownDefinitionItem> Items) : MarkdownBlock;

/// <summary>
/// 原始區塊級 HTML 節點（預設於安全算繪模式下會被轉義或禁用）。
/// </summary>
/// <param name="RawHtml">原始 HTML 區塊字串。</param>
public sealed record MarkdownHtmlBlock(string RawHtml) : MarkdownBlock;

/// <summary>
/// 區塊級 LaTeX 數學公式節點（<c>$$...$$</c> 或 <c>```math</c> / <c>```latex</c>）。
/// </summary>
/// <param name="Latex">LaTeX 數學運算式原始文字。</param>
public sealed record MarkdownMathBlock(string Latex) : MarkdownBlock;
