namespace Morion.Document.Markdown.Core.Contracts;

/// <summary>
/// Mermaid 圖表自動排版與向量算繪組態契約。
/// </summary>
public sealed record MermaidLayoutOptions
{
    /// <summary>標準預設排版組態（最大畫布寬度 860、間距 48×44、字級 13、啟用 CSS 變數）。</summary>
    public static MermaidLayoutOptions Default { get; } = new();

    /// <summary>畫布最大目標寬度（邏輯像素，預設 860）。</summary>
    public double MaxCanvasWidth { get; init; } = 860;

    /// <summary>節點水平內距（邏輯像素，預設 16）。</summary>
    public double NodePaddingX { get; init; } = 16;

    /// <summary>節點垂直內距（邏輯像素，預設 10）。</summary>
    public double NodePaddingY { get; init; } = 10;

    /// <summary>同層或欄間水平間距（邏輯像素，預設 48）。</summary>
    public double HorizontalGap { get; init; } = 48;

    /// <summary>層級間垂直間距（邏輯像素，預設 44）。</summary>
    public double VerticalGap { get; init; } = 44;

    /// <summary>圖表文字基準字級（邏輯像素，預設 13）。</summary>
    public double FontSize { get; init; } = 13;

    /// <summary>SVG 輸出是否採用 CSS 變數主題色票（<c>var(--morion-mermaid-*)</c>，預設 <see langword="true"/>）。</summary>
    public bool EnableCssVariables { get; init; } = true;

    /// <summary>
    /// 驗證 Mermaid 排版組態是否滿足可執行語義契約。
    /// </summary>
    /// <param name="violation">違反契約時回傳明確錯誤碼與說明；合規時為 <see langword="null"/>。</param>
    /// <returns>是否通過語義契約驗證。</returns>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (!double.IsFinite(MaxCanvasWidth) || MaxCanvasWidth is < 120 or > 10_000)
        {
            violation = "MERMAID_LAYOUT_INVALID_CANVAS_WIDTH: MaxCanvasWidth 必須介於 120 至 10,000 之間。";
            return false;
        }

        if (!double.IsFinite(NodePaddingX) || NodePaddingX is < 0 or > 200 ||
            !double.IsFinite(NodePaddingY) || NodePaddingY is < 0 or > 200)
        {
            violation = "MERMAID_LAYOUT_INVALID_PADDING: NodePaddingX 與 NodePaddingY 必須介於 0 至 200 之間。";
            return false;
        }

        if (!double.IsFinite(HorizontalGap) || HorizontalGap is < 0 or > 1_000 ||
            !double.IsFinite(VerticalGap) || VerticalGap is < 0 or > 1_000)
        {
            violation = "MERMAID_LAYOUT_INVALID_GAP: HorizontalGap 與 VerticalGap 必須介於 0 至 1,000 之間。";
            return false;
        }

        if (!double.IsFinite(FontSize) || FontSize is < 6 or > 96)
        {
            violation = "MERMAID_LAYOUT_INVALID_FONT_SIZE: FontSize 必須介於 6 至 96 之間。";
            return false;
        }

        violation = null;
        return true;
    }
}
