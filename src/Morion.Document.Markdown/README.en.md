# Morion.Document.Markdown

[繁體中文](https://github.com/henry16574/MorionDocument/blob/main/src/Morion.Document.Markdown/README.md) | English

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square) ![NativeAOT](https://img.shields.io/badge/NativeAOT-Zero--Reflection-107C10?style=flat-square) ![License: MITNC-1.0](https://img.shields.io/badge/license-MITNC--1.0-047857?style=flat-square)

**Pure `.NET 10` NativeAOT bidirectional bridge library** (**zero external NuGet dependencies**) connecting [Morion.Document.Markdown.Core](https://github.com/henry16574/MorionDocument/blob/main/src/Morion.Document.Markdown.Core/README.md) and [Morion.Document](https://github.com/henry16574/MorionDocument/blob/main/README.md) with zero COM automation and zero third-party dependencies.

## Capabilities

- **Forward Conversion**: `Markdown → PDF / Word (.docx) / PowerPoint (.pptx) / Excel (.xlsx) / HTML5 / C# Fluent API`
- **Vector Diagrams & Math**: Converts 13-family Mermaid blocks into vector SVG in PDF/HTML and renders LaTeX math into PDF vector equations or ECMA-376 OMML
- **Reverse Extraction**: `Word (.docx/.dotx/.xml) / PDF / PowerPoint (.pptx/.potx/.ppsx/.sldx) / Excel (.xlsx/.xltx) → Markdown` with external image extraction, embedded Base64, or omit modes, plus OMML-to-LaTeX round-trip
- **Outline & Statistics**: `ExtractOutline` (heading levels, anchors, line numbers) and `ComputeStatistics` (words, headings, code blocks, Mermaid, math, tables)

## Quick Start

```csharp
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;

// Markdown to vector PDF (with Mermaid SVG & LaTeX equations)
byte[] pdfBytes = MorionMarkdownDocument.ConvertMarkdownToPdf(MarkdownBridgeGoldenSamples.RichMarkdownSample);

// Markdown to editable Word (.docx)
byte[] docxBytes = MorionMarkdownDocument.ConvertMarkdownToWord(MarkdownBridgeGoldenSamples.RichMarkdownSample);

// Reverse-extract Word / PDF / PowerPoint / Excel to clean Markdown
DocumentToMarkdownResult mdResult = MorionMarkdownDocument.ConvertToMarkdown(docxBytes);
mdResult.WriteToFile("Outputs/exported.md");
```

## License

Licensed under the [MIT + NO CLAUDE License (MITNC-1.0)](https://github.com/henry16574/MorionDocument/blob/main/LICENSE).
