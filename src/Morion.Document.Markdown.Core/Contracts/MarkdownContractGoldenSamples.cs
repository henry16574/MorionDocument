using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;

namespace Morion.Document.Markdown.Core.Contracts;

/// <summary>
/// Morion.Document.Markdown.Core 跨模組決定性黃金測試向量（含完整 Markdown 語法＋XSS 負載，以及全部 13 種 Mermaid 圖表家族與 Unknown 回退）。
/// </summary>
public static class MarkdownContractGoldenSamples
{
    /// <summary>
    /// 包含 YAML Front Matter、GFM、GitHub Alerts、腳註、定義清單、<c>startline=N</c>、行內裝飾、色碼、Mermaid 與 XSS 攻擊負載之決定性 Markdown 黃金樣本。
    /// </summary>
    public const string FullMarkdownWithXssSample = """
        ---
        title: Morion Markdown Core Golden Vector
        version: 1.1.0
        ---

        # Morion Markdown 1.1.0

        Regular *italic*, **bold**, ~~strike~~, H~2~O, E=mc^2^, and ==highlighted== text with #3B82F6 color.
        Visit https://morion.example.dev or use [reference link][ref-doc][^1].

        > [!NOTE]
        > Pure .NET 10 BCL NativeAOT Markdown engine.

        > [!WARNING]
        > Untrusted raw HTML and dangerous protocols must be neutralized.

        | Feature | Status | Alignment |
        | :--- | :---: | ---: |
        | CommonMark + GFM | Active | 100% |
        | Mermaid SVG | Active | 13 |

        - [x] Implement parser AST
        - [ ] Verify XSS blocking

        Term One
        : Definition line for term one.

        ```csharp startline=42
        public static string Greet() => "Hello Morion";
        ```

        ```mermaid
        flowchart TD
            A[Input] --> B{Safe?}
            B -->|Yes| C((Render))
        ```

        <script>alert('xss-block')</script>
        Inline <img src="x" onerror="alert(1)" /> and [bad link](javascript:alert(1)) and [bad vb](vbscript:msgbox(1)) and [bad data](data:text/html,<script>alert(1)</script>).

        [^1]: Deterministic footnote definition body.
        [ref-doc]: https://morion.example.dev/docs "Morion Docs"
        """;

    /// <summary>黃金向量：Flowchart 流程圖（含子圖與多種節點形狀）。</summary>
    public const string MermaidFlowchartSample = """
        flowchart LR
            subgraph Core["Core Pipeline"]
                A[Markdown Input] --> B(Tokenizer)
                B --> C{Valid?}
            end
            C -->|Yes| D([SVG Output])
            C -->|No| E[(Error Log)]
        """;

    /// <summary>黃金向量：Sequence 循序圖。</summary>
    public const string MermaidSequenceSample = """
        sequenceDiagram
            autonumber
            actor User
            participant App as WinUI Card
            participant Core as Morion.Document.Markdown.Core
            User->>+App: Render Markdown
            App->>+Core: ComputeLayout(doc)
            Core-->>-App: MermaidLayoutDiagram
            App-->>-User: Vector Canvas
        """;

    /// <summary>黃金向量：State 狀態圖（v2）。</summary>
    public const string MermaidStateSample = """
        stateDiagram-v2
            [*] --> Idle
            Idle --> Parsing : InputReceived
            Parsing --> Rendered : Success
            Rendered --> [*]
        """;

    /// <summary>黃金向量：Class 類別圖。</summary>
    public const string MermaidClassSample = """
        classDiagram
            class MarkdownDocument {
                +IReadOnlyList~MarkdownBlock~ Blocks
                +string YamlFrontMatter
            }
            class MarkdownBlock {
                +int LineNumber
            }
            MarkdownDocument *-- MarkdownBlock : contains
        """;

    /// <summary>黃金向量：Entity Relationship 實體關聯圖。</summary>
    public const string MermaidErSample = """
        erDiagram
            DOCUMENT ||--o{ BLOCK : contains
            BLOCK ||--|{ INLINE : renders
            DOCUMENT {
                string title
                string frontMatter
            }
        """;

    /// <summary>黃金向量：Pie 圓餅圖。</summary>
    public const string MermaidPieSample = """
        pie showData
            title Coverage Distribution
            "CommonMark" : 45
            "GFM Extensions" : 25
            "Mermaid Engine" : 30
        """;

    /// <summary>黃金向量：Gantt 甘特圖。</summary>
    public const string MermaidGanttSample = """
        gantt
            title Release 1.1.0 Plan
            dateFormat YYYY-MM-DD
            section Foundation
            Contracts & AST :done, w1, 2026-12-01, 2d
            section Delivery
            Parser & Renderer :active, w2, after w1, 3d
        """;

    /// <summary>黃金向量：Mindmap 心智圖。</summary>
    public const string MermaidMindmapSample = """
        mindmap
          root((Morion Markdown))
            Syntax
              CommonMark
              GFM Tables
            Mermaid
              Layout Engine
              SVG Renderer
        """;

    /// <summary>黃金向量：Timeline 時間軸圖。</summary>
    public const string MermaidTimelineSample = """
        timeline
            title Morion.Document.Markdown.Core Roadmap
            1.0.0 : ColorCodes Engine : Fluent Color Pills
            1.1.0 : Full Markdown AST : 13 Mermaid Families
        """;

    /// <summary>黃金向量：GitGraph 分支圖。</summary>
    public const string MermaidGitGraphSample = """
        gitGraph
            commit id: "init"
            branch feat/mermaid
            checkout feat/mermaid
            commit id: "layout"
            checkout main
            merge feat/mermaid tag: "v1.1.0"
        """;

    /// <summary>黃金向量：Journey 使用者旅程圖。</summary>
    public const string MermaidJourneySample = """
        journey
            title Developer Adoption
            section Discovery
              Read Contract Doc: 5: Developer
              Add Package: 4: Developer
            section Integration
              Render Mermaid SVG: 5: Developer, WinUI
        """;

    /// <summary>黃金向量：QuadrantChart 象限圖。</summary>
    public const string MermaidQuadrantSample = """
        quadrantChart
            title Architecture Tradeoffs
            x-axis Low Coupling --> High Coupling
            y-axis Low Performance --> High Performance
            quadrant-1 Ideal Core
            quadrant-2 Fast Coupled
            quadrant-3 Legacy
            quadrant-4 Clean Slow
            Morion.Document.Markdown.Core: [0.15, 0.92]
            External Wrapper: [0.78, 0.45]
        """;

    /// <summary>黃金向量：XyChart XY 雙軸統計圖。</summary>
    public const string MermaidXyChartSample = """
        xychart-beta
            title "Render Latency (ms)"
            x-axis [Q1, Q2, Q3, Q4]
            y-axis "Milliseconds" 0 --> 20
            bar [12, 9, 6, 4]
            line [10, 8, 5, 3]
        """;

    /// <summary>黃金向量：Unknown 未支援圖表語法回退樣本。</summary>
    public const string MermaidUnknownFallbackSample = """
        sankey-beta
            Source,Target,10
        """;

    /// <summary>依 <see cref="MermaidDiagramKind"/> 映射之全部 14 種（13 家族＋Unknown）決定性 Mermaid 原始碼樣本字典。</summary>
    public static IReadOnlyDictionary<MermaidDiagramKind, string> MermaidSamplesByKind { get; } =
        new Dictionary<MermaidDiagramKind, string>
        {
            [MermaidDiagramKind.Flowchart] = MermaidFlowchartSample,
            [MermaidDiagramKind.Sequence] = MermaidSequenceSample,
            [MermaidDiagramKind.State] = MermaidStateSample,
            [MermaidDiagramKind.Class] = MermaidClassSample,
            [MermaidDiagramKind.EntityRelationship] = MermaidErSample,
            [MermaidDiagramKind.Pie] = MermaidPieSample,
            [MermaidDiagramKind.Gantt] = MermaidGanttSample,
            [MermaidDiagramKind.Mindmap] = MermaidMindmapSample,
            [MermaidDiagramKind.Timeline] = MermaidTimelineSample,
            [MermaidDiagramKind.GitGraph] = MermaidGitGraphSample,
            [MermaidDiagramKind.Journey] = MermaidJourneySample,
            [MermaidDiagramKind.QuadrantChart] = MermaidQuadrantSample,
            [MermaidDiagramKind.XyChart] = MermaidXyChartSample,
            [MermaidDiagramKind.Unknown] = MermaidUnknownFallbackSample
        };

    /// <summary>黃金樣本：最小合法 Flowchart 結構化模型。</summary>
    public static MermaidDiagramDocument SampleFlowchartDocument { get; } = new()
    {
        Kind = MermaidDiagramKind.Flowchart,
        Direction = MermaidDirection.TopToBottom,
        Title = "Sample Flow",
        RawSource = "flowchart TD\n    A[Start] --> B[End]",
        Nodes =
        [
            new MermaidNode("A", "Start", MermaidNodeShape.Rectangle),
            new MermaidNode("B", "End", MermaidNodeShape.Stadium)
        ],
        Edges =
        [
            new MermaidEdge("A", "B", "next", MermaidEdgeLineStyle.Solid, MermaidArrowHead.None, MermaidArrowHead.Arrow)
        ]
    };

    /// <summary>黃金樣本：對應 <see cref="SampleFlowchartDocument"/> 之最小合法排版模型。</summary>
    public static MermaidLayoutDiagram SampleFlowchartLayout { get; } = new()
    {
        Kind = MermaidDiagramKind.Flowchart,
        Width = 320,
        Height = 200,
        Title = "Sample Flow",
        Shapes =
        [
            new MermaidLayoutShape("A", MermaidNodeShape.Rectangle, 90, 20, 140, 44, "Start"),
            new MermaidLayoutShape("B", MermaidNodeShape.Stadium, 90, 120, 140, 44, "End", CornerRadius: 22)
        ],
        Connectors =
        [
            new MermaidLayoutConnector(
                "A->B",
                [new MermaidPoint(160, 64), new MermaidPoint(160, 120)],
                MermaidEdgeLineStyle.Solid,
                MermaidArrowHead.None,
                MermaidArrowHead.Arrow,
                "next",
                new MermaidPoint(172, 92))
        ],
        Texts =
        [
            new MermaidLayoutText("Start", 160, 42, 13, MermaidTextAnchor.Middle, false),
            new MermaidLayoutText("End", 160, 142, 13, MermaidTextAnchor.Middle, false)
        ]
    };
}
