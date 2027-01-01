using System;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Parsing;

namespace Morion.Document.Markdown.Core.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Markdown.Core</c> 在零專案參考與零外部套件相依下的獨立隔離與 CommonMark / GFM / Mermaid 核心功能。
/// </summary>
[TestClass]
public sealed class MarkdownCoreStandaloneIsolationTests
{
    private static readonly string[] ForbiddenAssemblies =
    [
        "Morion.Document",
        "Morion.Document.Core",
        "Morion.Document.OoxmlCommon",
        "Morion.Document.Pdf",
        "Morion.Document.Wordprocessing",
        "Morion.Document.Presentation",
        "Morion.Document.Spreadsheet",
        "Morion.Document.Graphics",
        "Morion.Document.Markdown"
    ];

    /// <summary>
    /// 驗證獨立使用 <see cref="MorionMarkdown.ToHtml(string?, MarkdownParseOptions?, MarkdownHtmlRenderOptions?)"/>
    /// 可完整解析 CommonMark / GFM 表格與 Mermaid 區塊並輸出 HTML 與 SVG。
    /// </summary>
    [TestMethod]
    public void Given_CommonMarkGfmAndMermaid_When_CallingMorionMarkdownToHtml_Then_ProducesHtmlAndSvg()
    {
        // Arrange
        const string markdown = """
            # Standalone Markdown Core

            | Feature | Status |
            | :--- | :--- |
            | Zero Deps | Ready |

            ```mermaid
            flowchart LR
                A[Parse] --> B[Render]
            ```
            """;

        // Act
        string html = MorionMarkdown.ToHtml(markdown);

        // Assert
        StringAssert.Contains(html, "Standalone Markdown Core");
        StringAssert.Contains(html, "<table");
        StringAssert.Contains(html, "Zero Deps");
        StringAssert.Contains(html, "<svg");
    }

    /// <summary>
    /// 驗證透過 <see cref="MermaidParser.Parse(string?)"/> 可正確辨識全部 13 種 Mermaid 圖表家族。
    /// </summary>
    [TestMethod]
    public void Given_AllThirteenMermaidFamilies_When_Parsing_Then_RecognizesEveryDiagramKind()
    {
        // Arrange
        (string Source, MermaidDiagramKind Expected)[] samples =
        [
            ("flowchart LR\n  A --> B", MermaidDiagramKind.Flowchart),
            ("sequenceDiagram\n  Alice->>Bob: Hi", MermaidDiagramKind.Sequence),
            ("classDiagram\n  class Animal", MermaidDiagramKind.Class),
            ("stateDiagram-v2\n  [*] --> Idle", MermaidDiagramKind.State),
            ("erDiagram\n  USER ||--o{ ORDER : places", MermaidDiagramKind.EntityRelationship),
            ("gantt\n  title Plan\n  Task :a1, 2026-01-01, 2d", MermaidDiagramKind.Gantt),
            ("pie\n  \"A\" : 40\n  \"B\" : 60", MermaidDiagramKind.Pie),
            ("gitGraph\n  commit", MermaidDiagramKind.GitGraph),
            ("mindmap\n  root((Core))", MermaidDiagramKind.Mindmap),
            ("journey\n  title Trip\n  section Go\n    Walk: 5: Me", MermaidDiagramKind.Journey),
            ("timeline\n  title History\n  2026 : Release", MermaidDiagramKind.Timeline),
            ("quadrantChart\n  title Matrix", MermaidDiagramKind.QuadrantChart),
            ("xychart-beta\n  title \"Sales\"\n  x-axis [a, b]\n  bar [10, 20]", MermaidDiagramKind.XyChart)
        ];

        // Act
        MermaidDiagramKind[] actual = samples.Select(s => MermaidParser.Parse(s.Source).Kind).ToArray();

        // Assert
        CollectionAssert.AreEqual(samples.Select(s => s.Expected).ToArray(), actual);
    }

    /// <summary>
    /// 驗證 <c>Morion.Document.Markdown.Core</c> 的靜態參考與執行期已載入組件皆不含任何其他 Morion.Document 套件。
    /// </summary>
    [TestMethod]
    public void Given_StandaloneMarkdownCoreProcess_When_InspectingAssemblies_Then_NoOtherMorionDocumentAssemblyLoadedOrReferenced()
    {
        // Arrange
        Assembly coreAssembly = typeof(MorionMarkdown).Assembly;

        // Act
        string[] referencedNames = coreAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();
        string[] loadedNames = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name ?? string.Empty)
            .ToArray();

        // Assert
        foreach (string forbidden in ForbiddenAssemblies)
        {
            Assert.IsFalse(referencedNames.Contains(forbidden, StringComparer.OrdinalIgnoreCase), $"Unexpected reference: {forbidden}");
            Assert.IsFalse(loadedNames.Contains(forbidden, StringComparer.OrdinalIgnoreCase), $"Unexpected loaded assembly: {forbidden}");
        }
    }
}
