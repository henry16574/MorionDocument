using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Morion.Document.Graphics;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Morion.Document.Benchmarks;

[MemoryDiagnoser]
[ThreadingDiagnoser]
[RankColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class MarkdownBridgeBenchmarks
{
    private const string HtmlShellPrefix =
        "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"/><title>Document</title>" +
        "<style>body{font-family:system-ui,sans-serif;max-width:860px;margin:2rem auto;line-height:1.6}" +
        "table{border-collapse:collapse;width:100%}th,td{border:1px solid #cbd5e1;padding:6px 10px}</style></head><body>";
    private const string HtmlShellSuffix = "</body></html>";

    private MarkdownPipeline _markdigPipeline = null!;
    private string _richMarkdown = string.Empty;
    private string _largeMarkdown = string.Empty;

    private byte[] _richDocxBytes = [];
    private byte[] _richPdfBytes = [];

    [GlobalSetup]
    public void GlobalSetup()
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
        QuestPDF.Settings.License = LicenseType.Community;

        _markdigPipeline = new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .Build();

        _richMarkdown = MarkdownBridgeGoldenSamples.RichMarkdownSample;
        _largeMarkdown = BenchmarkDataFactory.CreateLargeMarkdownSpec(sections: 12, rowsPerTable: 12);

        _richDocxBytes = MorionMarkdownDocument.ConvertMarkdownToWord(_largeMarkdown);
        _richPdfBytes = MorionMarkdownDocument.ConvertMarkdownToPdf(_largeMarkdown);
    }

    // -------------------------------------------------------------------------
    // 1. Markdown -> Standalone HTML5 (Rich Sample with YAML, GFM Table, Math, Mermaid)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Markdown_ToHtml_RichDoc")]
    [Benchmark(Baseline = true)]
    public int Markdown_ToHtml_Markdig()
    {
        string body = Markdig.Markdown.ToHtml(_richMarkdown, _markdigPipeline);
        return string.Concat(HtmlShellPrefix, body, HtmlShellSuffix).Length;
    }

    [BenchmarkCategory("Markdown_ToHtml_RichDoc")]
    [Benchmark]
    public int Markdown_ToHtml_Morion() =>
        MorionMarkdownDocument.ConvertMarkdownToHtml(_richMarkdown).Length;

    // -------------------------------------------------------------------------
    // 2. Markdown -> Standalone HTML5 (Large 12-Section Engineering Spec)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Markdown_ToHtml_LargeSpec")]
    [Benchmark(Baseline = true)]
    public int Markdown_ToHtml_Large_Markdig()
    {
        string body = Markdig.Markdown.ToHtml(_largeMarkdown, _markdigPipeline);
        return string.Concat(HtmlShellPrefix, body, HtmlShellSuffix).Length;
    }

    [BenchmarkCategory("Markdown_ToHtml_LargeSpec")]
    [Benchmark]
    public int Markdown_ToHtml_Large_Morion() =>
        MorionMarkdownDocument.ConvertMarkdownToHtml(_largeMarkdown).Length;

    // -------------------------------------------------------------------------
    // 3. Markdown -> Vector PDF (Morion Bridge vs Markdig AST + QuestPDF)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Markdown_ToPdf_RichDoc")]
    [Benchmark(Baseline = true)]
    public byte[] Markdown_ToPdf_MarkdigQuestPdf()
    {
        MarkdownDocument ast = Markdig.Markdown.Parse(_richMarkdown, _markdigPipeline);
        return QuestPDF.Fluent.Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(42);
                page.DefaultTextStyle(static t => t.FontSize(10));
                page.Content().Column(col =>
                {
                    col.Spacing(6);
                    foreach (Block block in ast)
                    {
                        switch (block)
                        {
                            case HeadingBlock hb:
                                col.Item().Text(ExtractInlineText(hb.Inline))
                                    .Bold().FontSize(hb.Level == 1 ? 18 : 14).FontColor("#047857");
                                break;
                            case ParagraphBlock pb:
                                string pText = ExtractInlineText(pb.Inline);
                                if (pText.Length > 0) col.Item().Text(pText);
                                break;
                            case Table mdTable:
                                RenderQuestTable(col, mdTable);
                                break;
                            case CodeBlock cb:
                                col.Item().Background("#F8FAFC").Padding(6).Text(cb.Lines.ToString()).FontSize(8.5f);
                                break;
                            case QuoteBlock qb:
                                col.Item().BorderLeft(2).BorderColor("#0EA5E9").PaddingLeft(8)
                                    .Text(ExtractBlockText(qb));
                                break;
                            case ListBlock lb:
                                foreach (Block item in lb)
                                {
                                    col.Item().Text("• " + ExtractBlockText(item));
                                }
                                break;
                        }
                    }
                });
            });
        }).GeneratePdf();
    }

    [BenchmarkCategory("Markdown_ToPdf_RichDoc")]
    [Benchmark]
    public byte[] Markdown_ToPdf_Morion() =>
        MorionMarkdownDocument.ConvertMarkdownToPdf(_richMarkdown);

    // -------------------------------------------------------------------------
    // 4. Markdown -> Word (.docx) (Morion Bridge vs Markdig AST + OpenXml SDK)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Markdown_ToWord_RichDoc")]
    [Benchmark(Baseline = true)]
    public byte[] Markdown_ToWord_MarkdigOpenXmlSdk()
    {
        MarkdownDocument ast = Markdig.Markdown.Parse(_richMarkdown, _markdigPipeline);
        using var ms = new MemoryStream(16 * 1024);
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            var main = doc.AddMainDocumentPart();
            var body = new W.Body();

            foreach (Block block in ast)
            {
                switch (block)
                {
                    case HeadingBlock hb:
                        body.AppendChild(CreateWordPara(ExtractInlineText(hb.Inline), bold: true, hb.Level == 1 ? "32" : "26"));
                        break;
                    case ParagraphBlock pb:
                        string pText = ExtractInlineText(pb.Inline);
                        if (pText.Length > 0) body.AppendChild(CreateWordPara(pText, bold: false, "21"));
                        break;
                    case Table mdTable:
                        body.AppendChild(BuildOpenXmlTable(mdTable));
                        break;
                    case CodeBlock cb:
                        body.AppendChild(CreateWordPara(cb.Lines.ToString(), bold: false, "18"));
                        break;
                    case QuoteBlock qb:
                        body.AppendChild(CreateWordPara(ExtractBlockText(qb), bold: false, "21"));
                        break;
                    case ListBlock lb:
                        foreach (Block item in lb)
                        {
                            body.AppendChild(CreateWordPara("• " + ExtractBlockText(item), bold: false, "21"));
                        }
                        break;
                }
            }

            body.AppendChild(new W.SectionProperties());
            main.Document = new W.Document(body);
            main.Document.Save();
        }
        return ms.ToArray();
    }

    [BenchmarkCategory("Markdown_ToWord_RichDoc")]
    [Benchmark]
    public byte[] Markdown_ToWord_Morion() =>
        MorionMarkdownDocument.ConvertMarkdownToWord(_richMarkdown);

    // -------------------------------------------------------------------------
    // 5. Markdown -> Excel (.xlsx), PowerPoint (.pptx), & Compilable C# Code
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Markdown_ToExcel_Pptx_CSharp")]
    [Benchmark]
    public byte[] Markdown_ToWorkbook_Morion() =>
        MorionMarkdownDocument.ConvertMarkdownToWorkbook(_largeMarkdown);

    [BenchmarkCategory("Markdown_ToExcel_Pptx_CSharp")]
    [Benchmark]
    public byte[] Markdown_ToPresentation_Morion() =>
        MorionMarkdownDocument.ConvertMarkdownToPresentation(_richMarkdown);

    [BenchmarkCategory("Markdown_ToExcel_Pptx_CSharp")]
    [Benchmark]
    public int Markdown_ToCSharp_Morion() =>
        MorionMarkdownDocument.ConvertMarkdownToCSharp(_richMarkdown, MarkdownCSharpTargetFormat.Word).Code.Length;

    // -------------------------------------------------------------------------
    // 6. Reverse Word (.docx) -> Clean GFM Markdown
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Reverse_DocxToMarkdown")]
    [Benchmark(Baseline = true)]
    public int Reverse_DocxToMd_OpenXmlSdk()
    {
        using var ms = new MemoryStream(_richDocxBytes, writable: false);
        using var doc = WordprocessingDocument.Open(ms, isEditable: false);
        W.Body? body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return 0;

        var sb = new StringBuilder(16 * 1024);
        foreach (OpenXmlElement el in body.ChildElements)
        {
            if (el is W.Paragraph p)
            {
                string text = p.InnerText;
                if (string.IsNullOrWhiteSpace(text)) continue;
                string? styleId = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
                if (string.Equals(styleId, "Heading1", StringComparison.OrdinalIgnoreCase) || string.Equals(styleId, "Title", StringComparison.OrdinalIgnoreCase))
                    sb.Append("# ").AppendLine(text);
                else if (string.Equals(styleId, "Heading2", StringComparison.OrdinalIgnoreCase))
                    sb.Append("## ").AppendLine(text);
                else
                    sb.AppendLine(text);
                sb.AppendLine();
            }
            else if (el is W.Table tbl)
            {
                bool firstRow = true;
                foreach (W.TableRow tr in tbl.Elements<W.TableRow>())
                {
                    int colCount = 0;
                    sb.Append('|');
                    foreach (W.TableCell tc in tr.Elements<W.TableCell>())
                    {
                        sb.Append(' ').Append(tc.InnerText.Trim()).Append(" |");
                        colCount++;
                    }
                    sb.AppendLine();
                    if (firstRow && colCount > 0)
                    {
                        sb.Append('|');
                        for (int c = 0; c < colCount; c++) sb.Append(" --- |");
                        sb.AppendLine();
                        firstRow = false;
                    }
                }
                sb.AppendLine();
            }
        }
        return sb.Length;
    }

    [BenchmarkCategory("Reverse_DocxToMarkdown")]
    [Benchmark]
    public int Reverse_DocxToMd_Morion() =>
        MorionMarkdownDocument.ConvertToMarkdown(_richDocxBytes).Markdown.Length;

    // -------------------------------------------------------------------------
    // 7. Reverse PDF (.pdf) -> Clean Markdown
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Reverse_PdfToMarkdown")]
    [Benchmark(Baseline = true)]
    public int Reverse_PdfToMd_PdfPig()
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(_richPdfBytes);
        var sb = new StringBuilder(16 * 1024);
        foreach (UglyToad.PdfPig.Content.Page page in doc.GetPages())
        {
            sb.AppendLine(page.Text);
            sb.AppendLine();
        }
        return sb.Length;
    }

    [BenchmarkCategory("Reverse_PdfToMarkdown")]
    [Benchmark]
    public int Reverse_PdfToMd_Morion() =>
        MorionMarkdownDocument.ConvertToMarkdown(_richPdfBytes).Markdown.Length;

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------
    private static string ExtractInlineText(ContainerInline? inline)
    {
        if (inline is null) return string.Empty;
        var sb = new StringBuilder();
        foreach (LiteralInline lit in inline.FindDescendants<LiteralInline>())
        {
            sb.Append(lit.Content.ToString());
        }
        return sb.ToString();
    }

    private static string ExtractBlockText(Block block)
    {
        if (block is LeafBlock directLeaf)
        {
            return directLeaf.Inline is not null
                ? ExtractInlineText(directLeaf.Inline)
                : directLeaf.Lines.ToString();
        }
        if (block is not ContainerBlock container)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (Block child in container)
        {
            string part = ExtractBlockText(child);
            if (part.Length > 0)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(part);
            }
        }
        return sb.ToString();
    }

    private static void RenderQuestTable(ColumnDescriptor col, Table mdTable)
    {
        int colCount = Math.Max(1, mdTable.ColumnDefinitions.Count);
        col.Item().Table(tbl =>
        {
            tbl.ColumnsDefinition(c =>
            {
                for (int i = 0; i < colCount; i++) c.RelativeColumn();
            });
            foreach (Block rowObj in mdTable)
            {
                if (rowObj is not TableRow tr) continue;
                foreach (Block cellObj in tr)
                {
                    if (cellObj is not TableCell tc) continue;
                    string bg = tr.IsHeader ? "#047857" : "#FFFFFF";
                    string fg = tr.IsHeader ? "#FFFFFF" : "#1E293B";
                    tbl.Cell().Background(bg).Border(0.5f).BorderColor("#CBD5E1").Padding(3)
                        .Text(ExtractBlockText(tc)).FontColor(fg);
                }
            }
        });
    }

    private static W.Table BuildOpenXmlTable(Table mdTable)
    {
        var table = new W.Table();
        foreach (Block rowObj in mdTable)
        {
            if (rowObj is not TableRow tr) continue;
            var wRow = new W.TableRow();
            foreach (Block cellObj in tr)
            {
                if (cellObj is not TableCell tc) continue;
                wRow.AppendChild(new W.TableCell(CreateWordPara(ExtractBlockText(tc), bold: tr.IsHeader, "20")));
            }
            table.AppendChild(wRow);
        }
        return table;
    }

    private static W.Paragraph CreateWordPara(string text, bool bold, string fontSizeHalfPt)
    {
        var rPr = new W.RunProperties(new W.FontSize { Val = fontSizeHalfPt });
        if (bold) rPr.AppendChild(new W.Bold());
        return new W.Paragraph(new W.Run(rPr, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }
}
