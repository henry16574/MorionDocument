namespace Morion.Document.Markdown.Core.Syntax;

/// <summary>
/// Markdown 行內語法節點之抽象基底紀錄型別。
/// </summary>
public abstract record MarkdownInline;

/// <summary>
/// 純文字行內節點。
/// </summary>
/// <param name="Text">已解碼或保留之純文字內容。</param>
public sealed record MarkdownTextInline(string Text) : MarkdownInline;

/// <summary>
/// 行內程式碼片語節點（如 <c>`code`</c>）。
/// </summary>
/// <param name="Code">程式碼字串內容。</param>
public sealed record MarkdownCodeInline(string Code) : MarkdownInline;

/// <summary>
/// 行內強調與裝飾語法節點（含斜體、粗體、刪除線、上下標與 <c>==mark==</c> 螢光標記）。
/// </summary>
/// <param name="Kind">強調種類。</param>
/// <param name="Children">子行內節點集合。</param>
public sealed record MarkdownEmphasisInline(
    MarkdownEmphasisKind Kind,
    IReadOnlyList<MarkdownInline> Children) : MarkdownInline;

/// <summary>
/// 行內或參考連結節點（含自動連結）。
/// </summary>
/// <param name="Url">目標連結位址。</param>
/// <param name="Title">選填之連結標題屬性。</param>
/// <param name="Children">連結顯示內容之行內節點集合。</param>
/// <param name="IsAutolink">是否為 GFM／CommonMark 自動連結。</param>
/// <param name="ReferenceLabel">若源自參考式連結，記錄其參考標籤；否則為 <see langword="null"/>。</param>
public sealed record MarkdownLinkInline(
    string Url,
    string? Title,
    IReadOnlyList<MarkdownInline> Children,
    bool IsAutolink = false,
    string? ReferenceLabel = null) : MarkdownInline;

/// <summary>
/// 行內或參考圖片節點。
/// </summary>
/// <param name="Url">圖片資源位址。</param>
/// <param name="Title">選填之圖片標題屬性。</param>
/// <param name="AltInlines">替代文字（Alt Text）之行內節點集合。</param>
/// <param name="ReferenceLabel">若源自參考式圖片，記錄其參考標籤；否則為 <see langword="null"/>。</param>
public sealed record MarkdownImageInline(
    string Url,
    string? Title,
    IReadOnlyList<MarkdownInline> AltInlines,
    string? ReferenceLabel = null) : MarkdownInline;

/// <summary>
/// 行內換行節點（軟換行或硬換行）。
/// </summary>
/// <param name="IsHard">是否為硬換行（如雙空白或反斜線結尾）。</param>
public sealed record MarkdownLineBreakInline(bool IsHard = false) : MarkdownInline;

/// <summary>
/// 原始行內 HTML 片段節點（預設於安全算繪模式下會被轉義或禁用）。
/// </summary>
/// <param name="RawHtml">原始 HTML 片段文字。</param>
public sealed record MarkdownHtmlInline(string RawHtml) : MarkdownInline;

/// <summary>
/// 腳註參考標記節點（如 <c>[^1]</c>）。
/// </summary>
/// <param name="Label">腳註識別標籤。</param>
/// <param name="Index">依文件中首次出現順序指派之 1-based 編號（尚未編號時為 0）。</param>
public sealed record MarkdownFootnoteReferenceInline(
    string Label,
    int Index = 0) : MarkdownInline;

/// <summary>
/// 行內 LaTeX 數學公式節點（如 <c>$E = mc^2$</c>）。
/// </summary>
/// <param name="Latex">行內 LaTeX 數學運算式原始文字。</param>
public sealed record MarkdownMathInline(string Latex) : MarkdownInline;
