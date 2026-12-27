namespace Morion.Document.Markdown.Core.Contracts;

/// <summary>
/// Markdown HTML 安全算繪組態契約，強制預設啟用原始 HTML 防護與危險協定封鎖。
/// </summary>
public sealed record MarkdownHtmlRenderOptions
{
    /// <summary>標準安全預設設定（禁用原始 HTML、封鎖危險 URL 協定、自動算繪 Mermaid SVG）。</summary>
    public static MarkdownHtmlRenderOptions Default { get; } = new();

    /// <summary>是否禁用原始 HTML 區塊與行內標籤（預設 <see langword="true"/>，轉義輸出以防 XSS）。</summary>
    public bool DisableRawHtml { get; init; } = true;

    /// <summary>是否封鎖危險 URL 協定（如 <c>javascript:</c>、<c>vbscript:</c>、<c>data:text/html</c>，預設 <see langword="true"/>）。</summary>
    public bool BlockDangerousUrls { get; init; } = true;

    /// <summary>是否將 <c>mermaid</c> 圖表區塊直接算繪為 CSS 變數向量 SVG 卡片（預設 <see langword="true"/>）。</summary>
    public bool RenderMermaidAsSvg { get; init; } = true;

    /// <summary>是否於安全算繪後自動將行內色碼轉換為 Fluent 色碼膠囊（預設 <see langword="false"/>）。</summary>
    public bool EnableColorPills { get; init; }

    /// <summary>色碼膠囊複製按鈕無障礙標籤文字。</summary>
    public string ColorPillCopyLabel { get; init; } = "Copy color code";

    /// <summary>色碼膠囊複製成功提示標籤文字。</summary>
    public string ColorPillCopiedLabel { get; init; } = "Color code copied";

    /// <summary>Mermaid 圖表自動排版與 SVG 算繪組態。</summary>
    public MermaidLayoutOptions MermaidLayout { get; init; } = MermaidLayoutOptions.Default;

    /// <summary>是否將軟換行算繪為 HTML <c>&lt;br /&gt;</c>（預設 <see langword="false"/>）。</summary>
    public bool SoftBreakAsHardBreak { get; init; }

    /// <summary>
    /// 驗證 HTML 算繪組態契約是否合法（含嵌套 <see cref="MermaidLayout"/> 不變量檢查）。
    /// </summary>
    /// <param name="violation">違反契約時回傳明確錯誤碼與說明；合規時為 <see langword="null"/>。</param>
    /// <returns>是否通過語義契約驗證。</returns>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (MermaidLayout is null)
        {
            violation = "MARKDOWN_RENDER_NULL_MERMAID_LAYOUT: MermaidLayout 不可為 null。";
            return false;
        }

        if (!MermaidLayout.IsValidSemanticContract(out violation))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(ColorPillCopyLabel) || ColorPillCopyLabel.Length > 128)
        {
            violation = "MARKDOWN_RENDER_INVALID_COPY_LABEL: ColorPillCopyLabel 不可為空白且長度不得超過 128。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ColorPillCopiedLabel) || ColorPillCopiedLabel.Length > 128)
        {
            violation = "MARKDOWN_RENDER_INVALID_COPIED_LABEL: ColorPillCopiedLabel 不可為空白且長度不得超過 128。";
            return false;
        }

        violation = null;
        return true;
    }
}
