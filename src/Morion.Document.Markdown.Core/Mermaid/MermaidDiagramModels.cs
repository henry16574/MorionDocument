namespace Morion.Document.Markdown.Core.Mermaid;

/// <summary>
/// 支援之 Mermaid 圖表家族種類（涵蓋 13 種標準圖表家族與未知回退模式）。
/// </summary>
public enum MermaidDiagramKind
{
    /// <summary>流程圖（<c>flowchart</c> / <c>graph</c>）。</summary>
    Flowchart,

    /// <summary>循序圖（<c>sequenceDiagram</c>）。</summary>
    Sequence,

    /// <summary>狀態圖（<c>stateDiagram</c> / <c>stateDiagram-v2</c>）。</summary>
    State,

    /// <summary>類別圖（<c>classDiagram</c>）。</summary>
    Class,

    /// <summary>實體關聯圖（<c>erDiagram</c>）。</summary>
    EntityRelationship,

    /// <summary>圓餅圖（<c>pie</c>）。</summary>
    Pie,

    /// <summary>甘特圖（<c>gantt</c>）。</summary>
    Gantt,

    /// <summary>心智圖（<c>mindmap</c>）。</summary>
    Mindmap,

    /// <summary>時間軸圖（<c>timeline</c>）。</summary>
    Timeline,

    /// <summary>Git 分支圖（<c>gitGraph</c>）。</summary>
    GitGraph,

    /// <summary>使用者旅程圖（<c>journey</c>）。</summary>
    Journey,

    /// <summary>象限圖（<c>quadrantChart</c>）。</summary>
    QuadrantChart,

    /// <summary>XY 雙軸統計圖（<c>xychart-beta</c>）。</summary>
    XyChart,

    /// <summary>未知或無法辨識之圖表語法（回退以純文字原始碼安全呈現）。</summary>
    Unknown
}

/// <summary>
/// 圖表排版流向。
/// </summary>
public enum MermaidDirection
{
    /// <summary>由上而下（<c>TD</c> / <c>TB</c>）。</summary>
    TopToBottom,

    /// <summary>由下而上（<c>BT</c>）。</summary>
    BottomToTop,

    /// <summary>由左至右（<c>LR</c>）。</summary>
    LeftToRight,

    /// <summary>由右至左（<c>RL</c>）。</summary>
    RightToLeft
}

/// <summary>
/// 圖表節點外框幾何形狀。
/// </summary>
public enum MermaidNodeShape
{
    /// <summary>直角矩形（<c>[text]</c>）。</summary>
    Rectangle,

    /// <summary>圓角矩形（<c>(text)</c>）。</summary>
    RoundedRectangle,

    /// <summary>膠囊形 / 體育場形（<c>([text])</c>）。</summary>
    Stadium,

    /// <summary>副程式雙線矩形（<c>[[text]]</c>）。</summary>
    Subroutine,

    /// <summary>圓柱體 / 資料庫（<c>[(text)]</c>）。</summary>
    Cylinder,

    /// <summary>正圓形（<c>((text))</c>）。</summary>
    Circle,

    /// <summary>雙重同心圓（<c>(((text)))</c>）。</summary>
    DoubleCircle,

    /// <summary>非對稱旗幟形（<c>&gt;text]</c>）。</summary>
    Asymmetric,

    /// <summary>菱形 / 決策節點（<c>{text}</c>）。</summary>
    Diamond,

    /// <summary>六邊形（<c>{{text}}</c>）。</summary>
    Hexagon,

    /// <summary>右傾平行四邊形（<c>[/text/]</c>）。</summary>
    Parallelogram,

    /// <summary>左傾平行四邊形（<c>[\text\]</c>）。</summary>
    ParallelogramAlt,

    /// <summary>上窄下寬梯形（<c>[/text\]</c>）。</summary>
    Trapezoid,

    /// <summary>上寬下窄倒梯形（<c>[\text/]</c>）。</summary>
    TrapezoidAlt,

    /// <summary>狀態圖起點實心圓（<c>[*]</c> 起點）。</summary>
    StartState,

    /// <summary>狀態圖終點牛眼圓（<c>[*]</c> 終點）。</summary>
    EndState,

    /// <summary>狀態圖分岔 / 匯合條（<c>&lt;&lt;fork&gt;&gt;</c> / <c>&lt;&lt;join&gt;&gt;</c>）。</summary>
    ForkJoin
}

/// <summary>
/// 連線線段樣式。
/// </summary>
public enum MermaidEdgeLineStyle
{
    /// <summary>實線。</summary>
    Solid,

    /// <summary>虛線。</summary>
    Dotted,

    /// <summary>粗實線。</summary>
    Thick,

    /// <summary>不可見排版輔助線（<c>~~~</c>）。</summary>
    Invisible
}

/// <summary>
/// 連線端點箭頭樣式。
/// </summary>
public enum MermaidArrowHead
{
    /// <summary>無箭頭端點。</summary>
    None,

    /// <summary>標準實心尖箭頭。</summary>
    Arrow,

    /// <summary>圓點端點（<c>o</c>）。</summary>
    Circle,

    /// <summary>叉號端點（<c>x</c>）。</summary>
    Cross,

    /// <summary>空心繼承三角箭頭（<c>--&gt;|></c> / <c>&lt;|--</c>）。</summary>
    Triangle,

    /// <summary>實心組合菱形（<c>*--</c>）。</summary>
    FilledDiamond,

    /// <summary>空心聚合菱形（<c>o--</c>）。</summary>
    OpenDiamond,

    /// <summary>ER 圖單數端記號（<c>||</c> / <c>|o</c>）。</summary>
    CrowFootOne,

    /// <summary>ER 圖多數端記號（<c>}|</c> / <c>}o</c>）。</summary>
    CrowFootMany
}

/// <summary>
/// 通用圖表節點模型（適用於 Flowchart、State、Class 與 ER 圖表）。
/// </summary>
/// <param name="Id">節點唯一識別碼。</param>
/// <param name="Label">節點顯示文字。</param>
/// <param name="Shape">節點幾何形狀。</param>
/// <param name="SubgraphId">所屬子圖識別碼；未隸屬子圖時為 <see langword="null"/>。</param>
/// <param name="CssClass">自訂樣式類別名稱。</param>
/// <param name="SecondaryLines">次要區塊文字行（如 Class 屬性／方法或 ER 欄位清單）。</param>
public sealed record MermaidNode(
    string Id,
    string Label,
    MermaidNodeShape Shape = MermaidNodeShape.Rectangle,
    string? SubgraphId = null,
    string? CssClass = null,
    IReadOnlyList<string>? SecondaryLines = null);

/// <summary>
/// 通用圖表邊線／關聯模型。
/// </summary>
/// <param name="FromId">起點節點識別碼。</param>
/// <param name="ToId">終點節點識別碼。</param>
/// <param name="Label">邊線標籤文字。</param>
/// <param name="LineStyle">線段樣式。</param>
/// <param name="SourceArrow">起點端箭頭樣式。</param>
/// <param name="TargetArrow">終點端箭頭樣式。</param>
/// <param name="SourceCardinality">起點基數標註（如 <c>1</c>、<c>0..*</c>）。</param>
/// <param name="TargetCardinality">終點基數標註。</param>
public sealed record MermaidEdge(
    string FromId,
    string ToId,
    string? Label = null,
    MermaidEdgeLineStyle LineStyle = MermaidEdgeLineStyle.Solid,
    MermaidArrowHead SourceArrow = MermaidArrowHead.None,
    MermaidArrowHead TargetArrow = MermaidArrowHead.Arrow,
    string? SourceCardinality = null,
    string? TargetCardinality = null);

/// <summary>
/// 子圖群組容器模型（支援巢狀子圖與獨立方向）。
/// </summary>
/// <param name="Id">子圖唯一識別碼。</param>
/// <param name="Title">子圖標題。</param>
/// <param name="NodeIds">直接屬於此子圖之節點識別碼清單。</param>
/// <param name="Direction">子圖專屬流向；繼承父圖方向時為 <see langword="null"/>。</param>
/// <param name="ParentSubgraphId">外層父子圖識別碼；頂層子圖為 <see langword="null"/>。</param>
public sealed record MermaidSubgraph(
    string Id,
    string Title,
    IReadOnlyList<string> NodeIds,
    MermaidDirection? Direction = null,
    string? ParentSubgraphId = null);

/// <summary>
/// 循序圖參與者定義。
/// </summary>
/// <param name="Id">參與者識別碼。</param>
/// <param name="DisplayName">顯示名稱（別名）。</param>
/// <param name="IsActor">是否以人形 Actor 符號繪製。</param>
public sealed record MermaidSequenceParticipant(
    string Id,
    string DisplayName,
    bool IsActor = false);

/// <summary>
/// 循序圖單筆訊息傳遞定義。
/// </summary>
/// <param name="FromId">發送端參與者識別碼。</param>
/// <param name="ToId">接收端參與者識別碼。</param>
/// <param name="Text">訊息說明文字。</param>
/// <param name="LineStyle">箭頭線段樣式（實線或虛線）。</param>
/// <param name="TargetArrow">終點箭頭樣式。</param>
/// <param name="ActivateTarget">是否於送達時啟用目標生命線激活條。</param>
/// <param name="DeactivateSource">是否於送出後停用來源生命線激活條。</param>
public sealed record MermaidSequenceMessage(
    string FromId,
    string ToId,
    string Text,
    MermaidEdgeLineStyle LineStyle = MermaidEdgeLineStyle.Solid,
    MermaidArrowHead TargetArrow = MermaidArrowHead.Arrow,
    bool ActivateTarget = false,
    bool DeactivateSource = false);

/// <summary>
/// 循序圖互動片段群組（如 <c>loop</c>、<c>alt</c>、<c>opt</c>、<c>par</c>）。
/// </summary>
/// <param name="Keyword">片段關鍵字（例如 <c>alt</c>、<c>loop</c>）。</param>
/// <param name="Condition">片段條件說明。</param>
/// <param name="StartMessageIndex">涵蓋之起始訊息索引（0-based）。</param>
/// <param name="EndMessageIndex">涵蓋之結束訊息索引（0-based，含）。</param>
public sealed record MermaidSequenceBlock(
    string Keyword,
    string Condition,
    int StartMessageIndex,
    int EndMessageIndex);

/// <summary>
/// 循序圖專屬結構模型（<c>sequenceDiagram</c>）。
/// </summary>
/// <param name="Participants">參與者有序清單。</param>
/// <param name="Messages">訊息傳遞有序清單。</param>
/// <param name="Blocks">互動片段區塊清單。</param>
/// <param name="AutoNumber">是否自動為訊息編號。</param>
public sealed record MermaidSequenceModel(
    IReadOnlyList<MermaidSequenceParticipant> Participants,
    IReadOnlyList<MermaidSequenceMessage> Messages,
    IReadOnlyList<MermaidSequenceBlock>? Blocks = null,
    bool AutoNumber = false);

/// <summary>
/// 圓餅圖單一扇區項目。
/// </summary>
/// <param name="Label">扇區標籤。</param>
/// <param name="Value">非負數數值。</param>
public sealed record MermaidPieSlice(
    string Label,
    double Value);

/// <summary>
/// 圓餅圖專屬結構模型（<c>pie</c>）。
/// </summary>
/// <param name="Slices">扇區資料清單。</param>
/// <param name="Title">圖表標題。</param>
/// <param name="ShowData">是否顯示原始數值。</param>
public sealed record MermaidPieModel(
    IReadOnlyList<MermaidPieSlice> Slices,
    string? Title = null,
    bool ShowData = false);

/// <summary>
/// 甘特圖單筆任務定義。
/// </summary>
/// <param name="Id">任務識別碼。</param>
/// <param name="Label">任務名稱。</param>
/// <param name="Section">所屬區段名稱。</param>
/// <param name="Status">任務狀態標記（如 <c>done</c>、<c>active</c>、<c>crit</c>）。</param>
/// <param name="StartToken">起始日期或依賴標記（如 <c>2026-01-01</c> 或 <c>after t1</c>）。</param>
/// <param name="DurationToken">持續時間或結束標記（如 <c>5d</c>、<c>2026-01-10</c>）。</param>
public sealed record MermaidGanttTask(
    string Id,
    string Label,
    string? Section = null,
    string? Status = null,
    string? StartToken = null,
    string? DurationToken = null);

/// <summary>
/// 甘特圖專屬結構模型（<c>gantt</c>）。
/// </summary>
/// <param name="Tasks">任務有序清單。</param>
/// <param name="Title">甘特圖標題。</param>
/// <param name="DateFormat">日期解析格式字串。</param>
/// <param name="AxisFormat">時間軸刻度格式字串。</param>
public sealed record MermaidGanttModel(
    IReadOnlyList<MermaidGanttTask> Tasks,
    string? Title = null,
    string? DateFormat = null,
    string? AxisFormat = null);

/// <summary>
/// 心智圖樹狀節點。
/// </summary>
/// <param name="Id">節點識別碼。</param>
/// <param name="Label">節點文字。</param>
/// <param name="Shape">節點形狀。</param>
/// <param name="Depth">縮排層級深度（根節點為 0）。</param>
/// <param name="Children">子節點清單。</param>
public sealed record MermaidMindmapNode(
    string Id,
    string Label,
    MermaidNodeShape Shape,
    int Depth,
    IReadOnlyList<MermaidMindmapNode> Children);

/// <summary>
/// 心智圖專屬結構模型（<c>mindmap</c>）。
/// </summary>
/// <param name="Root">心智圖根節點。</param>
public sealed record MermaidMindmapModel(MermaidMindmapNode Root);

/// <summary>
/// 時間軸圖單一時間點項目。
/// </summary>
/// <param name="Period">時間標籤（如年份或階段）。</param>
/// <param name="Events">該時間點對應之事件描述清單。</param>
/// <param name="Section">所屬區段標題。</param>
public sealed record MermaidTimelineEntry(
    string Period,
    IReadOnlyList<string> Events,
    string? Section = null);

/// <summary>
/// 時間軸圖專屬結構模型（<c>timeline</c>）。
/// </summary>
/// <param name="Entries">時間點事件清單。</param>
/// <param name="Title">時間軸標題。</param>
public sealed record MermaidTimelineModel(
    IReadOnlyList<MermaidTimelineEntry> Entries,
    string? Title = null);

/// <summary>
/// Git 分支圖單筆操作指令。
/// </summary>
/// <param name="Operation">操作種類（<c>commit</c>、<c>branch</c>、<c>checkout</c>、<c>merge</c>、<c>cherry-pick</c>）。</param>
/// <param name="Branch">目標或當前分支名稱。</param>
/// <param name="CommitId">提交識別碼。</param>
/// <param name="Tag">選填標籤名稱。</param>
/// <param name="CommitType">提交樣式（<c>NORMAL</c>、<c>REVERSE</c>、<c>HIGHLIGHT</c>）。</param>
public sealed record MermaidGitGraphOperation(
    string Operation,
    string Branch,
    string? CommitId = null,
    string? Tag = null,
    string? CommitType = null);

/// <summary>
/// Git 分支圖專屬結構模型（<c>gitGraph</c>）。
/// </summary>
/// <param name="Operations">依序執行之 Git 操作清單。</param>
/// <param name="MainBranchName">主分支名稱（預設 <c>main</c>）。</param>
public sealed record MermaidGitGraphModel(
    IReadOnlyList<MermaidGitGraphOperation> Operations,
    string MainBranchName = "main");

/// <summary>
/// 使用者旅程圖單筆步驟任務。
/// </summary>
/// <param name="Label">步驟描述。</param>
/// <param name="Score">滿意度評分（通常介於 1 至 5）。</param>
/// <param name="Section">所屬階段區段。</param>
/// <param name="Actors">參與角色名稱清單。</param>
public sealed record MermaidJourneyTask(
    string Label,
    int Score,
    string? Section = null,
    IReadOnlyList<string>? Actors = null);

/// <summary>
/// 使用者旅程圖專屬結構模型（<c>journey</c>）。
/// </summary>
/// <param name="Tasks">步驟任務清單。</param>
/// <param name="Title">旅程圖標題。</param>
public sealed record MermaidJourneyModel(
    IReadOnlyList<MermaidJourneyTask> Tasks,
    string? Title = null);

/// <summary>
/// 象限圖資料點。
/// </summary>
/// <param name="Label">資料點名稱。</param>
/// <param name="X">正規化 X 座標（0.0 至 1.0）。</param>
/// <param name="Y">正規化 Y 座標（0.0 至 1.0）。</param>
public sealed record MermaidQuadrantPoint(
    string Label,
    double X,
    double Y);

/// <summary>
/// 象限圖專屬結構模型（<c>quadrantChart</c>）。
/// </summary>
/// <param name="Points">座標資料點清單。</param>
/// <param name="Title">圖表標題。</param>
/// <param name="XAxisLeft">X 軸左側標籤。</param>
/// <param name="XAxisRight">X 軸右側標籤。</param>
/// <param name="YAxisBottom">Y 軸下側標籤。</param>
/// <param name="YAxisTop">Y 軸上側標籤。</param>
/// <param name="Quadrant1Label">第一象限（右上）標籤。</param>
/// <param name="Quadrant2Label">第二象限（左上）標籤。</param>
/// <param name="Quadrant3Label">第三象限（左下）標籤。</param>
/// <param name="Quadrant4Label">第四象限（右下）標籤。</param>
public sealed record MermaidQuadrantModel(
    IReadOnlyList<MermaidQuadrantPoint> Points,
    string? Title = null,
    string? XAxisLeft = null,
    string? XAxisRight = null,
    string? YAxisBottom = null,
    string? YAxisTop = null,
    string? Quadrant1Label = null,
    string? Quadrant2Label = null,
    string? Quadrant3Label = null,
    string? Quadrant4Label = null);

/// <summary>
/// XY 圖表單一資料數列。
/// </summary>
/// <param name="SeriesType">數列類型（<c>bar</c> 或 <c>line</c>）。</param>
/// <param name="Values">數值序列。</param>
/// <param name="Name">數列名稱。</param>
public sealed record MermaidXyChartSeries(
    string SeriesType,
    IReadOnlyList<double> Values,
    string? Name = null);

/// <summary>
/// XY 雙軸統計圖專屬結構模型（<c>xychart-beta</c>）。
/// </summary>
/// <param name="XAxisLabels">X 軸類別標籤清單。</param>
/// <param name="Series">資料數列清單（長條或折線）。</param>
/// <param name="Title">圖表標題。</param>
/// <param name="YAxisTitle">Y 軸標題。</param>
/// <param name="YAxisMin">Y 軸下限；自動計算時為 <see langword="null"/>。</param>
/// <param name="YAxisMax">Y 軸上限；自動計算時為 <see langword="null"/>。</param>
/// <param name="IsHorizontal">是否為水平方向配置。</param>
public sealed record MermaidXyChartModel(
    IReadOnlyList<string> XAxisLabels,
    IReadOnlyList<MermaidXyChartSeries> Series,
    string? Title = null,
    string? YAxisTitle = null,
    double? YAxisMin = null,
    double? YAxisMax = null,
    bool IsHorizontal = false);

/// <summary>
/// 解析後之 Mermaid 圖表結構化文件契約（涵蓋通用圖論節點邊線與 9 種專用模型）。
/// </summary>
public sealed record MermaidDiagramDocument
{
    /// <summary>圖表家族種類。</summary>
    public MermaidDiagramKind Kind { get; init; } = MermaidDiagramKind.Unknown;

    /// <summary>圖表主要流向。</summary>
    public MermaidDirection Direction { get; init; } = MermaidDirection.TopToBottom;

    /// <summary>選填圖表標題。</summary>
    public string? Title { get; init; }

    /// <summary>原始 Mermaid 原始碼字串（供 <see cref="MermaidDiagramKind.Unknown"/> 回退或診斷檢視）。</summary>
    public string RawSource { get; init; } = string.Empty;

    /// <summary>通用節點集合。</summary>
    public IReadOnlyList<MermaidNode> Nodes { get; init; } = [];

    /// <summary>通用邊線／關聯集合。</summary>
    public IReadOnlyList<MermaidEdge> Edges { get; init; } = [];

    /// <summary>子圖群組集合。</summary>
    public IReadOnlyList<MermaidSubgraph> Subgraphs { get; init; } = [];

    /// <summary>循序圖專屬模型。</summary>
    public MermaidSequenceModel? Sequence { get; init; }

    /// <summary>圓餅圖專屬模型。</summary>
    public MermaidPieModel? Pie { get; init; }

    /// <summary>甘特圖專屬模型。</summary>
    public MermaidGanttModel? Gantt { get; init; }

    /// <summary>心智圖專屬模型。</summary>
    public MermaidMindmapModel? Mindmap { get; init; }

    /// <summary>時間軸圖專屬模型。</summary>
    public MermaidTimelineModel? Timeline { get; init; }

    /// <summary>Git 分支圖專屬模型。</summary>
    public MermaidGitGraphModel? GitGraph { get; init; }

    /// <summary>使用者旅程圖專屬模型。</summary>
    public MermaidJourneyModel? Journey { get; init; }

    /// <summary>象限圖專屬模型。</summary>
    public MermaidQuadrantModel? Quadrant { get; init; }

    /// <summary>XY 統計圖專屬模型。</summary>
    public MermaidXyChartModel? XyChart { get; init; }

    /// <summary>解析期間產生之非致命語法警告或診斷訊息。</summary>
    public IReadOnlyList<string> Diagnostics { get; init; } = [];

    /// <summary>
    /// 驗證 Mermaid 圖表文件是否滿足可執行語義契約不變量。
    /// </summary>
    /// <param name="violation">違反契約時回傳明確錯誤碼與說明；合規時為 <see langword="null"/>。</param>
    /// <returns>若通過契約檢核則傳回 <see langword="true"/>。</returns>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (!Enum.IsDefined(Kind))
        {
            violation = "MERMAID_DOC_UNKNOWN_KIND";
            return false;
        }

        if (!Enum.IsDefined(Direction))
        {
            violation = "MERMAID_DOC_UNKNOWN_DIRECTION";
            return false;
        }

        if (RawSource is null || Nodes is null || Edges is null || Subgraphs is null || Diagnostics is null)
        {
            violation = "MERMAID_DOC_NULL_COLLECTION";
            return false;
        }

        foreach (MermaidNode node in Nodes)
        {
            if (node is null || string.IsNullOrWhiteSpace(node.Id) || node.Label is null || !Enum.IsDefined(node.Shape))
            {
                violation = "MERMAID_DOC_INVALID_NODE";
                return false;
            }
        }

        foreach (MermaidEdge edge in Edges)
        {
            if (edge is null || string.IsNullOrWhiteSpace(edge.FromId) || string.IsNullOrWhiteSpace(edge.ToId) ||
                !Enum.IsDefined(edge.LineStyle) || !Enum.IsDefined(edge.SourceArrow) || !Enum.IsDefined(edge.TargetArrow))
            {
                violation = "MERMAID_DOC_INVALID_EDGE";
                return false;
            }
        }

        foreach (MermaidSubgraph subgraph in Subgraphs)
        {
            if (subgraph is null || string.IsNullOrWhiteSpace(subgraph.Id) || subgraph.NodeIds is null)
            {
                violation = "MERMAID_DOC_INVALID_SUBGRAPH";
                return false;
            }
        }

        if (Pie is not null)
        {
            if (Pie.Slices is null)
            {
                violation = "MERMAID_PIE_NULL_SLICES";
                return false;
            }

            foreach (MermaidPieSlice slice in Pie.Slices)
            {
                if (slice is null || string.IsNullOrWhiteSpace(slice.Label) || !double.IsFinite(slice.Value) || slice.Value < 0)
                {
                    violation = "MERMAID_PIE_INVALID_SLICE";
                    return false;
                }
            }
        }

        if (Quadrant is not null)
        {
            if (Quadrant.Points is null)
            {
                violation = "MERMAID_QUADRANT_NULL_POINTS";
                return false;
            }

            foreach (MermaidQuadrantPoint point in Quadrant.Points)
            {
                if (point is null || string.IsNullOrWhiteSpace(point.Label) ||
                    !double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
                    point.X < 0 || point.X > 1 || point.Y < 0 || point.Y > 1)
                {
                    violation = "MERMAID_QUADRANT_POINT_OUT_OF_RANGE";
                    return false;
                }
            }
        }

        if (XyChart is not null)
        {
            if (XyChart.XAxisLabels is null || XyChart.Series is null)
            {
                violation = "MERMAID_XYCHART_NULL_DATA";
                return false;
            }

            if ((XyChart.YAxisMin.HasValue && !double.IsFinite(XyChart.YAxisMin.Value)) ||
                (XyChart.YAxisMax.HasValue && !double.IsFinite(XyChart.YAxisMax.Value)))
            {
                violation = "MERMAID_XYCHART_NON_FINITE_AXIS";
                return false;
            }

            foreach (MermaidXyChartSeries series in XyChart.Series)
            {
                if (series is null || series.Values is null || string.IsNullOrWhiteSpace(series.SeriesType))
                {
                    violation = "MERMAID_XYCHART_INVALID_SERIES";
                    return false;
                }

                foreach (double value in series.Values)
                {
                    if (!double.IsFinite(value))
                    {
                        violation = "MERMAID_XYCHART_NON_FINITE_VALUE";
                        return false;
                    }
                }
            }
        }

        violation = null;
        return true;
    }
}
