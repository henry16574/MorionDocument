# Morion.Document.Markdown

繁體中文 | [English](https://github.com/henry16574/MorionDocument/blob/main/src/Morion.Document.Markdown/README.en.md)

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square) ![NativeAOT](https://img.shields.io/badge/NativeAOT-Zero--Reflection-107C10?style=flat-square) ![License: MITNC-1.0](https://img.shields.io/badge/license-MITNC--1.0-047857?style=flat-square)

**純 `.NET 10` NativeAOT 雙向文件橋接函式庫**（**零外部 NuGet 相依**），串接 [Morion.Document.Markdown.Core](https://github.com/henry16574/MorionDocument/blob/main/src/Morion.Document.Markdown.Core/README.md) 與 [Morion.Document](https://github.com/henry16574/MorionDocument/blob/main/README.zh-TW.md)，提供零 COM 與零外部第三方依賴的 Markdown 雙向轉換能力。

## 核心功能

- **正向轉換**：`Markdown → PDF / Word (.docx) / PowerPoint (.pptx) / Excel (.xlsx) / HTML5 / C# Fluent API`
- **向量圖表與數學公式**：正向將 13 家族 Mermaid 圖表渲染為純向量 SVG、將 `$...$` / `$$...$$` 渲染為向量 PDF 公式或 ECMA-376 OMML
- **反向萃取**：`Word (.docx/.dotx/.xml) / PDF / PowerPoint (.pptx/.potx/.ppsx/.sldx) / Excel (.xlsx/.xltx) → Markdown`（支援外部圖檔資產、Base64 與略過模式，並自動還原 OMML 為 LaTeX）
- **大綱與統計**：`ExtractOutline`（標題層級與行號）與 `ComputeStatistics`（字數、標題、程式碼、Mermaid、數學式與表格統計）

## 快速上手

```csharp
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;

// Markdown 轉向量 PDF（含 Mermaid SVG 與 LaTeX 公式）
byte[] pdfBytes = MorionMarkdownDocument.ConvertMarkdownToPdf(MarkdownBridgeGoldenSamples.RichMarkdownSample);

// Markdown 轉可編輯 Word (.docx)
byte[] docxBytes = MorionMarkdownDocument.ConvertMarkdownToWord(MarkdownBridgeGoldenSamples.RichMarkdownSample);

// Word / PDF / PowerPoint / Excel 反向轉回乾淨 Markdown
DocumentToMarkdownResult mdResult = MorionMarkdownDocument.ConvertToMarkdown(docxBytes);
mdResult.WriteToFile("Outputs/exported.md");
```

## 授權

採用 [MIT + NO CLAUDE License (MITNC-1.0)](https://github.com/henry16574/MorionDocument/blob/main/LICENSE) 授權。
