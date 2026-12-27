using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Morion.Document.Templates;
using Morion.Document.Word;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Morion.Document.Benchmarks;

[MemoryDiagnoser]
[ThreadingDiagnoser]
[RankColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class WordBenchmarks
{
    private WordParagraphData[] _sectionsMedium = [];
    private string[][] _tableRows20 = [];

    private WordParagraphData[] _sectionsLarge = [];
    private string[][] _tableRows200 = [];

    private byte[] _wordMediumBytes = [];
    private byte[] _wordLargeBytes = [];
    private byte[][] _mergeInputs5Docs = [];

    private byte[] _morionTemplateBytes = [];
    private byte[] _openXmlTemplateBytes = [];
    private InvoiceLineItem[] _templateItems25 = [];
    private TemplateDataModel _templateModel = new();

    [GlobalSetup]
    public void GlobalSetup()
    {
        _sectionsMedium = BenchmarkDataFactory.CreateWordSections(3, 7);
        _tableRows20 = BenchmarkDataFactory.CreateWordTableRows(20);

        _sectionsLarge = BenchmarkDataFactory.CreateWordSections(10, 6);
        _tableRows200 = BenchmarkDataFactory.CreateWordTableRows(200);

        _wordMediumBytes = Word_Create_20Rows_Morion();
        _wordLargeBytes = Word_Create_200Rows_Morion();

        _mergeInputs5Docs = new byte[5][];
        for (int i = 0; i < 5; i++)
        {
            _mergeInputs5Docs[i] = MorionDocument.CreateWord()
                .AddHeading(string.Create(CultureInfo.InvariantCulture, $"Chapter {i + 1}: Subsystem Reliability"), level: 1)
                .AddParagraph(_sectionsMedium[i % _sectionsMedium.Length].Paragraphs[0])
                .AddParagraph(_sectionsMedium[i % _sectionsMedium.Length].Paragraphs[1])
                .AddTable(t =>
                {
                    t.Style(WordTablePreset.FluentCard)
                     .AddHeaderRow("Component", "Module", "Status", "Latency");
                    for (int r = 0; r < 6; r++)
                    {
                        t.AddRow(_tableRows20[(i * 3 + r) % _tableRows20.Length]);
                    }
                })
                .ToBytes();
        }

        _templateItems25 = BenchmarkDataFactory.CreateInvoiceItems(25);
        _morionTemplateBytes = MorionDocument.CreateWord()
            .AddTitle("{{ReportTitle}}")
            .AddParagraph("Prepared by {{PreparedBy}} for fiscal period {{Quarter}} — Customer: {{CustomerName}}.")
            .AddTable(static t =>
            {
                t.Style(WordTablePreset.FluentCard)
                 .AddHeaderRow("SKU", "Description", "Qty", "Amount")
                 .AddRow("{{#Items}}{{Sku}}", "{{Description}}", "{{Qty}}", "{{Amount}}{{/Items}}");
            })
            .ToBytes();

        _openXmlTemplateBytes = MorionDocument.CreateWord()
            .AddTitle("{{ReportTitle}}")
            .AddParagraph("Prepared by {{PreparedBy}} for fiscal period {{Quarter}} — Customer: {{CustomerName}}.")
            .AddTable(static t =>
            {
                t.Style(WordTablePreset.FluentCard)
                 .AddHeaderRow("SKU", "Description", "Qty", "Amount");
            })
            .ToBytes();

        _templateModel = TemplateDataModel.Create()
            .Set("ReportTitle", "Enterprise Contract Fulfillment Statement")
            .Set("PreparedBy", "Morion Document Engine")
            .Set("Quarter", "2026-Q4")
            .Set("CustomerName", "Contoso Global Cloud")
            .SetList("Items", list =>
            {
                foreach (InvoiceLineItem it in _templateItems25)
                {
                    list.AddItem(m => m
                        .Set("Sku", it.Sku)
                        .Set("Description", it.Description)
                        .Set("Qty", it.Qty)
                        .Set("Amount", string.Create(CultureInfo.InvariantCulture, $"${it.Amount:F2}")));
                }
            });
    }

    // -------------------------------------------------------------------------
    // 1. Word Create Medium (3 headings + 20 paragraphs + 20x4 table)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Word_Create_Report_20Rows")]
    [Benchmark(Baseline = true)]
    public byte[] Word_Create_20Rows_OpenXmlSdk() =>
        BuildWordOpenXmlSdk(_sectionsMedium, _tableRows20, 16 * 1024);

    [BenchmarkCategory("Word_Create_Report_20Rows")]
    [Benchmark]
    public byte[] Word_Create_20Rows_Morion() =>
        BuildWordMorion(_sectionsMedium, _tableRows20);

    // -------------------------------------------------------------------------
    // 2. Word Create Large (10 headings + 60 paragraphs + 200x4 table)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Word_Create_Large_200Rows")]
    [Benchmark(Baseline = true)]
    public byte[] Word_Create_200Rows_OpenXmlSdk() =>
        BuildWordOpenXmlSdk(_sectionsLarge, _tableRows200, 96 * 1024);

    [BenchmarkCategory("Word_Create_Large_200Rows")]
    [Benchmark]
    public byte[] Word_Create_200Rows_Morion() =>
        BuildWordMorion(_sectionsLarge, _tableRows200);

    // -------------------------------------------------------------------------
    // 3. Word Read Medium (20-row report text extraction)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Word_Read_ExtractText_20Rows")]
    [Benchmark(Baseline = true)]
    public int Word_Read_20Rows_OpenXmlSdk() => ReadWordCharsOpenXmlSdk(_wordMediumBytes);

    [BenchmarkCategory("Word_Read_ExtractText_20Rows")]
    [Benchmark]
    public int Word_Read_20Rows_Morion() => ReadWordCharsMorion(_wordMediumBytes);

    // -------------------------------------------------------------------------
    // 4. Word Read Large (200-row report text extraction)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Word_Read_ExtractText_200Rows")]
    [Benchmark(Baseline = true)]
    public int Word_Read_200Rows_OpenXmlSdk() => ReadWordCharsOpenXmlSdk(_wordLargeBytes);

    [BenchmarkCategory("Word_Read_ExtractText_200Rows")]
    [Benchmark]
    public int Word_Read_200Rows_Morion() => ReadWordCharsMorion(_wordLargeBytes);

    // -------------------------------------------------------------------------
    // 5. Word Merge 5 Documents (.docx -> combined .docx)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Word_Merge_5Documents")]
    [Benchmark(Baseline = true)]
    public byte[] Word_Merge_5Docs_OpenXmlSdk()
    {
        using var targetMs = new MemoryStream(_mergeInputs5Docs[0].Length * 4);
        targetMs.Write(_mergeInputs5Docs[0], 0, _mergeInputs5Docs[0].Length);
        targetMs.Position = 0;

        using (var targetDoc = WordprocessingDocument.Open(targetMs, isEditable: true))
        {
            W.Body targetBody = targetDoc.MainDocumentPart!.Document!.Body!;
            W.SectionProperties? finalSectPr = targetBody.Elements<W.SectionProperties>().LastOrDefault();

            for (int i = 1; i < _mergeInputs5Docs.Length; i++)
            {
                var breakPara = new W.Paragraph(new W.Run(new W.Break { Type = BreakValues.Page }));
                InsertBeforeSectionProps(targetBody, finalSectPr, breakPara);

                using var srcMs = new MemoryStream(_mergeInputs5Docs[i], writable: false);
                using var srcDoc = WordprocessingDocument.Open(srcMs, isEditable: false);
                W.Body? srcBody = srcDoc.MainDocumentPart?.Document?.Body;
                if (srcBody is null) continue;

                foreach (OpenXmlElement child in srcBody.ChildElements)
                {
                    if (child is W.SectionProperties) continue;
                    InsertBeforeSectionProps(targetBody, finalSectPr, child.CloneNode(deep: true));
                }
            }

            targetDoc.MainDocumentPart.Document.Save();
        }

        return targetMs.ToArray();
    }

    [BenchmarkCategory("Word_Merge_5Documents")]
    [Benchmark]
    public byte[] Word_Merge_5Docs_Morion() =>
        MorionDocument.MergeWord(_mergeInputs5Docs);

    // -------------------------------------------------------------------------
    // 6. Word Template Bind (4 scalars + 25 line-item table rows)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Word_Template_Bind_25Items")]
    [Benchmark(Baseline = true)]
    public byte[] Word_Template_Bind_OpenXmlSdk()
    {
        using var ms = new MemoryStream(_openXmlTemplateBytes.Length + 16384);
        ms.Write(_openXmlTemplateBytes, 0, _openXmlTemplateBytes.Length);
        ms.Position = 0;

        using (var doc = WordprocessingDocument.Open(ms, isEditable: true))
        {
            W.Body body = doc.MainDocumentPart!.Document!.Body!;
            foreach (W.Text txt in body.Descendants<W.Text>())
            {
                string v = txt.Text;
                if (v.Contains("{{", StringComparison.Ordinal))
                {
                    txt.Text = v
                        .Replace("{{ReportTitle}}", "Enterprise Contract Fulfillment Statement", StringComparison.Ordinal)
                        .Replace("{{PreparedBy}}", "Morion Document Engine", StringComparison.Ordinal)
                        .Replace("{{Quarter}}", "2026-Q4", StringComparison.Ordinal)
                        .Replace("{{CustomerName}}", "Contoso Global Cloud", StringComparison.Ordinal);
                }
            }

            W.Table? tbl = body.Elements<W.Table>().FirstOrDefault();
            if (tbl is not null)
            {
                foreach (InvoiceLineItem it in _templateItems25)
                {
                    tbl.AppendChild(CreateWordRow(
                    [
                        it.Sku,
                        it.Description,
                        it.Qty.ToString(CultureInfo.InvariantCulture),
                        string.Create(CultureInfo.InvariantCulture, $"${it.Amount:F2}")
                    ], isHeader: false));
                }
            }

            doc.MainDocumentPart.Document.Save();
        }

        return ms.ToArray();
    }

    [BenchmarkCategory("Word_Template_Bind_25Items")]
    [Benchmark]
    public byte[] Word_Template_Bind_Morion() =>
        MorionDocument.BindWordTemplate(_morionTemplateBytes, _templateModel);

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------
    private static byte[] BuildWordOpenXmlSdk(WordParagraphData[] sections, string[][] tableRows, int initialCap)
    {
        using var ms = new MemoryStream(initialCap);
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            var main = doc.AddMainDocumentPart();
            var body = new W.Body();

            body.AppendChild(CreateWordPara(BenchmarkDataFactory.WordTitle, bold: true, fontSizeHalfPt: "36"));
            foreach (WordParagraphData section in sections)
            {
                body.AppendChild(CreateWordPara(section.Heading, bold: true, fontSizeHalfPt: "28"));
                foreach (string para in section.Paragraphs)
                {
                    body.AppendChild(CreateWordPara(para, bold: false, fontSizeHalfPt: "22"));
                }
            }

            var table = new W.Table();
            table.AppendChild(CreateWordRow(["Component", "Module", "Status", "Latency"], isHeader: true));
            foreach (string[] row in tableRows)
            {
                table.AppendChild(CreateWordRow(row, isHeader: false));
            }
            body.AppendChild(table);
            body.AppendChild(new W.SectionProperties());
            main.Document = new W.Document(body);
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private static byte[] BuildWordMorion(WordParagraphData[] sections, string[][] tableRows)
    {
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddTitle(BenchmarkDataFactory.WordTitle);

        foreach (WordParagraphData section in sections)
        {
            builder.AddHeading(section.Heading, level: 1);
            foreach (string para in section.Paragraphs)
            {
                builder.AddParagraph(para);
            }
        }

        builder.AddTable(t =>
        {
            t.Style(WordTablePreset.FluentCard)
             .AddHeaderRow("Component", "Module", "Status", "Latency");
            foreach (string[] row in tableRows)
            {
                t.AddRow(row);
            }
        });

        return builder.ToBytes();
    }

    private static int ReadWordCharsOpenXmlSdk(byte[] docxBytes)
    {
        using var ms = new MemoryStream(docxBytes, writable: false);
        using var doc = WordprocessingDocument.Open(ms, isEditable: false);
        W.Body? body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return 0;

        int totalChars = 0;
        foreach (W.Paragraph p in body.Descendants<W.Paragraph>())
        {
            totalChars += p.InnerText.Length;
        }
        return totalChars;
    }

    private static int ReadWordCharsMorion(byte[] docxBytes)
    {
        WordReadDocument doc = MorionDocument.ReadWordDocument(docxBytes);
        int totalChars = 0;
        foreach (WordReadParagraph p in doc.Paragraphs)
        {
            totalChars += p.Text.Length;
        }
        foreach (WordReadTable tbl in doc.Tables)
        {
            foreach (WordReadTableRow row in tbl.Rows)
            {
                foreach (WordReadTableCell cell in row.Cells)
                {
                    foreach (WordReadParagraph cp in cell.Paragraphs)
                    {
                        totalChars += cp.Text.Length;
                    }
                }
            }
        }
        return totalChars;
    }

    private static void InsertBeforeSectionProps(W.Body body, W.SectionProperties? sectPr, OpenXmlElement element)
    {
        if (sectPr is not null)
            body.InsertBefore(element, sectPr);
        else
            body.AppendChild(element);
    }

    private static W.Paragraph CreateWordPara(string text, bool bold, string fontSizeHalfPt)
    {
        var rPr = new W.RunProperties(new W.FontSize { Val = fontSizeHalfPt });
        if (bold) rPr.AppendChild(new W.Bold());
        return new W.Paragraph(new W.Run(rPr, new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static W.TableRow CreateWordRow(string[] cells, bool isHeader)
    {
        var tr = new W.TableRow();
        foreach (string text in cells)
        {
            tr.AppendChild(new W.TableCell(CreateWordPara(text, bold: isHeader, fontSizeHalfPt: "20")));
        }
        return tr;
    }
}
