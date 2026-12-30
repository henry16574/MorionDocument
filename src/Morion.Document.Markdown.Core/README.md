# Morion.Document.Markdown.Core

Pure **.NET 10 NativeAOT** CommonMark 0.31, GitHub Flavored Markdown (GFM), 13-family Mermaid vector SVG, inline color-code pill rendering, and XSS-safe HTML5 engine with **zero external NuGet dependencies**.

## Install

```powershell
dotnet add package Morion.Document.Markdown.Core --version 1.1.0
```

- **Dependencies**: None (`0` external NuGet packages, `0` project references; DLL `565.0 KB`, standalone NativeAOT smoke ~`2.49 MB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`
- **Repository**: [henry16574/MorionDocument](https://github.com/henry16574/MorionDocument)

## Key Capabilities

- **CommonMark + GFM Parser & AST**: Clean zero-reflection parser (`MorionMarkdown.Parse`) supporting headings, tables, task lists, blockquotes, fenced code blocks, emphasis, links, and images.
- **13-Family Mermaid Vector SVG**: Pure-managed offline parsing & vector SVG rendering across `flowchart`, `sequenceDiagram`, `classDiagram`, `stateDiagram-v2`, `erDiagram`, `pie`, `gantt`, `mindmap`, `timeline`, `gitGraph`, `journey`, `quadrantChart`, and `xychart-beta`.
- **Inline Color-Code Pills**: Built-in color literal parsing and inline swatch badge rendering (`MarkdownColorCodeEngine`, `MarkdownColorPillHtmlRenderer`, `ColorCodeFormat`).
- **XSS-Safe HTML5 Rendering**: Sanitizes dangerous URL schemes (`javascript:`, unsafe `data:`) and escapes untrusted HTML by default (`MorionMarkdown.ToHtml`).

## Quick Start

```csharp
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Syntax;

string markdown = """
    # Morion Markdown Core

    | Feature | Status |
    | :--- | :--- |
    | Zero External Deps | Ready |

    ```mermaid
    flowchart LR
        A[Parse] --> B[Render SVG]
    ```
    """;

MarkdownDocument ast = MorionMarkdown.Parse(markdown);
string html = MorionMarkdown.ToHtml(ast);
```

## License

Licensed under the [MIT + NO CLAUDE License (MITNC-1.0)](https://github.com/henry16574/MorionDocument/blob/main/LICENSE).
