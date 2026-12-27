namespace Morion.Document.Markdown.Core.Mermaid.Layout;

/// <summary>
/// 2D 向量排版座標點（單位與 SVG／WinUI 邏輯像素一致）。
/// </summary>
/// <param name="X">水平 X 座標。</param>
/// <param name="Y">垂直 Y 座標。</param>
public readonly record struct MermaidPoint(double X, double Y);

/// <summary>
/// 排版文字對齊錨點。
/// </summary>
public enum MermaidTextAnchor
{
    /// <summary>靠左對齊（起點對齊 X）。</summary>
    Start,

    /// <summary>水平置中對齊（中心對齊 X）。</summary>
    Middle,

    /// <summary>靠右對齊（終點對齊 X）。</summary>
    End
}

/// <summary>
/// 已完成排版之群組／子圖／區段背景框幾何資訊。
/// </summary>
/// <param name="Id">群組識別碼。</param>
/// <param name="Label">選填之群組標題文字。</param>
/// <param name="X">左上角 X 座標。</param>
/// <param name="Y">左上角 Y 座標。</param>
/// <param name="Width">寬度。</param>
/// <param name="Height">高度。</param>
/// <param name="FillToken">CSS 變數或主題填色語意標記（例如 <c>--morion-mermaid-group-bg</c>）。</param>
/// <param name="StrokeToken">CSS 變數或主題邊框語意標記。</param>
/// <param name="CornerRadius">圓角半徑。</param>
public sealed record MermaidLayoutGroup(
    string Id,
    string? Label,
    double X,
    double Y,
    double Width,
    double Height,
    string? FillToken = null,
    string? StrokeToken = null,
    double CornerRadius = 8);

/// <summary>
/// 已完成排版之節點或圖表視覺幾何圖元（可供 SVG 算繪器與 WinUI 原生向量卡片共用）。
/// </summary>
/// <param name="Id">圖元識別碼。</param>
/// <param name="Shape">幾何形狀種類。</param>
/// <param name="X">外接矩形左上角 X 座標。</param>
/// <param name="Y">外接矩形左上角 Y 座標。</param>
/// <param name="Width">外接矩形寬度。</param>
/// <param name="Height">外接矩形高度。</param>
/// <param name="Label">選填內部主文字。</param>
/// <param name="FillToken">CSS 變數或主題填色語意標記。</param>
/// <param name="StrokeToken">CSS 變數或主題邊框語意標記。</param>
/// <param name="CornerRadius">圓角半徑。</param>
/// <param name="PathData">選填之 SVG Path 幾何字串（用於圓餅扇區、圓柱或複雜多邊形）。</param>
/// <param name="Points">選填之多邊形頂點清單（供原生向量畫布直接繪製）。</param>
public sealed record MermaidLayoutShape(
    string Id,
    MermaidNodeShape Shape,
    double X,
    double Y,
    double Width,
    double Height,
    string? Label = null,
    string? FillToken = null,
    string? StrokeToken = null,
    double CornerRadius = 6,
    string? PathData = null,
    IReadOnlyList<MermaidPoint>? Points = null);

/// <summary>
/// 已完成排版之連線與端點箭頭幾何資訊。
/// </summary>
/// <param name="Id">連線識別碼。</param>
/// <param name="Points">折線或路徑控制點有序清單（至少 2 點）。</param>
/// <param name="LineStyle">線段樣式。</param>
/// <param name="SourceArrow">起點箭頭樣式。</param>
/// <param name="TargetArrow">終點箭頭樣式。</param>
/// <param name="Label">選填連線標籤。</param>
/// <param name="LabelPosition">選填連線標籤中心座標。</param>
/// <param name="StrokeToken">CSS 變數或主題線段顏色語意標記。</param>
public sealed record MermaidLayoutConnector(
    string Id,
    IReadOnlyList<MermaidPoint> Points,
    MermaidEdgeLineStyle LineStyle = MermaidEdgeLineStyle.Solid,
    MermaidArrowHead SourceArrow = MermaidArrowHead.None,
    MermaidArrowHead TargetArrow = MermaidArrowHead.Arrow,
    string? Label = null,
    MermaidPoint? LabelPosition = null,
    string? StrokeToken = null);

/// <summary>
/// 已完成排版之獨立文字標籤圖元。
/// </summary>
/// <param name="Text">顯示文字內容。</param>
/// <param name="X">文字基準 X 座標。</param>
/// <param name="Y">文字基準 Y 座標。</param>
/// <param name="FontSize">字型大小。</param>
/// <param name="Anchor">水平對齊錨點。</param>
/// <param name="IsBold">是否為粗體。</param>
/// <param name="FillToken">CSS 變數或主題文字顏色語意標記。</param>
public sealed record MermaidLayoutText(
    string Text,
    double X,
    double Y,
    double FontSize = 13,
    MermaidTextAnchor Anchor = MermaidTextAnchor.Middle,
    bool IsBold = false,
    string? FillToken = null);

/// <summary>
/// Mermaid 圖表自動排版引擎輸出之平台無關向量佈局模型（同時驅動 SVG 與 WinUI 原生向量卡片）。
/// </summary>
public sealed record MermaidLayoutDiagram
{
    /// <summary>圖表家族種類。</summary>
    public MermaidDiagramKind Kind { get; init; } = MermaidDiagramKind.Unknown;

    /// <summary>畫布總寬度。</summary>
    public double Width { get; init; }

    /// <summary>畫布總高度。</summary>
    public double Height { get; init; }

    /// <summary>選填圖表標題。</summary>
    public string? Title { get; init; }

    /// <summary>群組／子圖背景框清單。</summary>
    public IReadOnlyList<MermaidLayoutGroup> Groups { get; init; } = [];

    /// <summary>幾何形狀與節點清單。</summary>
    public IReadOnlyList<MermaidLayoutShape> Shapes { get; init; } = [];

    /// <summary>連線與箭頭清單。</summary>
    public IReadOnlyList<MermaidLayoutConnector> Connectors { get; init; } = [];

    /// <summary>獨立文字標籤清單。</summary>
    public IReadOnlyList<MermaidLayoutText> Texts { get; init; } = [];

    /// <summary>當 <see cref="Kind"/> 為 <see cref="MermaidDiagramKind.Unknown"/> 時保留之原始碼回退文字。</summary>
    public string? FallbackRawText { get; init; }

    /// <summary>
    /// 驗證排版佈局幾何是否滿足可執行語義契約不變量。
    /// </summary>
    /// <param name="violation">違反契約時回傳明確錯誤碼與說明；合規時為 <see langword="null"/>。</param>
    /// <returns>若所有座標、尺寸與集合均合法則傳回 <see langword="true"/>。</returns>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (!Enum.IsDefined(Kind))
        {
            violation = "MERMAID_LAYOUT_UNKNOWN_KIND";
            return false;
        }

        if (!double.IsFinite(Width) || Width <= 0 || !double.IsFinite(Height) || Height <= 0)
        {
            violation = "MERMAID_LAYOUT_INVALID_DIMENSIONS";
            return false;
        }

        if (Groups is null || Shapes is null || Connectors is null || Texts is null)
        {
            violation = "MERMAID_LAYOUT_NULL_COLLECTION";
            return false;
        }

        foreach (MermaidLayoutGroup group in Groups)
        {
            if (group is null || string.IsNullOrWhiteSpace(group.Id) ||
                !double.IsFinite(group.X) || !double.IsFinite(group.Y) ||
                !double.IsFinite(group.Width) || group.Width < 0 ||
                !double.IsFinite(group.Height) || group.Height < 0 ||
                !double.IsFinite(group.CornerRadius) || group.CornerRadius < 0)
            {
                violation = "MERMAID_LAYOUT_INVALID_GROUP";
                return false;
            }
        }

        foreach (MermaidLayoutShape shape in Shapes)
        {
            if (shape is null || string.IsNullOrWhiteSpace(shape.Id) || !Enum.IsDefined(shape.Shape) ||
                !double.IsFinite(shape.X) || !double.IsFinite(shape.Y) ||
                !double.IsFinite(shape.Width) || shape.Width < 0 ||
                !double.IsFinite(shape.Height) || shape.Height < 0 ||
                !double.IsFinite(shape.CornerRadius) || shape.CornerRadius < 0)
            {
                violation = "MERMAID_LAYOUT_INVALID_SHAPE";
                return false;
            }

            if (shape.Points is not null)
            {
                foreach (MermaidPoint pt in shape.Points)
                {
                    if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    {
                        violation = "MERMAID_LAYOUT_NON_FINITE_SHAPE_POINT";
                        return false;
                    }
                }
            }
        }

        foreach (MermaidLayoutConnector connector in Connectors)
        {
            if (connector is null || string.IsNullOrWhiteSpace(connector.Id) || connector.Points is null || connector.Points.Count < 2 ||
                !Enum.IsDefined(connector.LineStyle) || !Enum.IsDefined(connector.SourceArrow) || !Enum.IsDefined(connector.TargetArrow))
            {
                violation = "MERMAID_LAYOUT_INVALID_CONNECTOR";
                return false;
            }

            foreach (MermaidPoint pt in connector.Points)
            {
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                {
                    violation = "MERMAID_LAYOUT_NON_FINITE_CONNECTOR_POINT";
                    return false;
                }
            }

            if (connector.LabelPosition is MermaidPoint lp && (!double.IsFinite(lp.X) || !double.IsFinite(lp.Y)))
            {
                violation = "MERMAID_LAYOUT_NON_FINITE_LABEL_POINT";
                return false;
            }
        }

        foreach (MermaidLayoutText text in Texts)
        {
            if (text is null || text.Text is null || !Enum.IsDefined(text.Anchor) ||
                !double.IsFinite(text.X) || !double.IsFinite(text.Y) ||
                !double.IsFinite(text.FontSize) || text.FontSize <= 0)
            {
                violation = "MERMAID_LAYOUT_INVALID_TEXT";
                return false;
            }
        }

        violation = null;
        return true;
    }
}
