using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Morion.Document.Graphics;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Morion.Document.Benchmarks;

[MemoryDiagnoser]
[ThreadingDiagnoser]
[RankColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class PdfBenchmarks
{
    private static bool s_questFontRegistered;
    private static readonly System.Threading.Lock s_fontLock = new();

    private InvoiceLineItem[] _invoiceItems = [];
    private ReportRow[] _report100 = [];
    private ReportRow[] _report500 = [];
    private KpiCardData[] _kpiCards = [];

    private byte[] _cjkFontBytes = [];
    private string _cjkFontFamily = string.Empty;

    private byte[] _invoicePdfBytes = [];
    private byte[] _report100PdfBytes = [];
    private byte[] _report500PdfBytes = [];
    private string _htmlReport50Rows = string.Empty;

    private IReadOnlyList<PdfTextPatch> _textPatches = [];
    private PdfTextPatchOptions _patchOptions = new();
    private IReadOnlyList<PdfRedactionBox> _redactionBoxes = [];
    private PdfRedactionOptions _redactionOptions = new();

    [GlobalSetup]
    public void GlobalSetup()
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
        QuestPDF.Settings.License = LicenseType.Community;

        _invoiceItems = BenchmarkDataFactory.CreateInvoiceItems(25);
        _report100 = BenchmarkDataFactory.CreateReportRows(100);
        _report500 = BenchmarkDataFactory.CreateReportRows(500);
        _kpiCards = BenchmarkDataFactory.CreateKpiCards();

        (string _, string familyName, byte[] fontBytes) = BenchmarkDataFactory.LoadCjkFont();
        _cjkFontBytes = fontBytes;
        _cjkFontFamily = familyName;

        lock (s_fontLock)
        {
            if (!s_questFontRegistered)
            {
                using var ms = new MemoryStream(_cjkFontBytes, writable: false);
                QuestPDF.Drawing.FontManager.RegisterFontFromStream(ms);
                s_questFontRegistered = true;
            }
        }

        // Pre-build identical PDF binaries consumed by both UglyToad.PdfPig and Morion.Document readers.
        _invoicePdfBytes = Pdf_Invoice_Morion();
        _report100PdfBytes = Pdf_Report_100Rows_Morion();
        _report500PdfBytes = Pdf_Report_500Rows_Morion();
        _htmlReport50Rows = BenchmarkDataFactory.CreateHtmlReportSample(BenchmarkDataFactory.CreateReportRows(50));

        _textPatches =
        [
            new PdfTextPatch(1, 0.06, 0.04, 0.48, 0.035, "Quarterly Operations Report — Revised v2.0", FontSizePt: 12.0) { Bold = true },
            new PdfTextPatch(1, 0.65, 0.14, 0.25, 0.025, "AUDITED & APPROVED", FontSizePt: 9.0, TextColorHex: "#047857"),
            new PdfTextPatch(2, 0.12, 0.20, 0.35, 0.025, "Consolidated Platform Revenue", FontSizePt: 8.5),
            new PdfTextPatch(3, 0.12, 0.25, 0.40, 0.025, "Final Reconciliation Verified", FontSizePt: 8.5)
        ];
        _patchOptions = new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false };

        _redactionBoxes =
        [
            new PdfRedactionBox(1, 0.55, 0.12, 0.20, 0.08, FillColorHex: "#111827", OverlayText: "REDACTED"),
            new PdfRedactionBox(2, 0.55, 0.18, 0.20, 0.08, FillColorHex: "#111827", OverlayText: "CONFIDENTIAL")
        ];
        _redactionOptions = new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false };
    }

    // -------------------------------------------------------------------------
    // 1. PDF Invoice (Small: 1 Page, 25 line items + header/footer + totals box)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Pdf_Invoice_1Page")]
    [Benchmark(Baseline = true)]
    public byte[] Pdf_Invoice_QuestPDF()
    {
        double subtotal = 0;
        foreach (InvoiceLineItem it in _invoiceItems) subtotal += it.Amount;
        double tax = Math.Round(subtotal * 0.05, 2);
        double total = subtotal + tax;

        return QuestPDF.Fluent.Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(static t => t.FontSize(9));

                page.Header().Row(static row =>
                {
                    row.RelativeItem().Text("INVOICE #INV-2026-0428").Bold().FontSize(16).FontColor("#047857");
                    row.ConstantItem(160).AlignRight().Text("Morion Document Systems").FontSize(10).FontColor("#475569");
                });

                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(8);
                    col.Item().Table(tbl =>
                    {
                        tbl.ColumnsDefinition(static c =>
                        {
                            c.ConstantColumn(72);
                            c.RelativeColumn(3);
                            c.ConstantColumn(40);
                            c.ConstantColumn(70);
                            c.ConstantColumn(78);
                        });
                        tbl.Header(static h =>
                        {
                            string[] labels = ["SKU", "Description", "Qty", "Unit Price", "Amount"];
                            foreach (string lbl in labels)
                            {
                                h.Cell().Background("#047857").Padding(4).Text(lbl).Bold().FontColor("#FFFFFF");
                            }
                        });
                        for (int i = 0; i < _invoiceItems.Length; i++)
                        {
                            InvoiceLineItem item = _invoiceItems[i];
                            string bg = (i % 2 == 0) ? "#FFFFFF" : "#F0FDF4";
                            tbl.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#CBD5E1").Padding(3).Text(item.Sku);
                            tbl.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#CBD5E1").Padding(3).Text(item.Description);
                            tbl.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#CBD5E1").Padding(3).AlignRight().Text(item.Qty.ToString(CultureInfo.InvariantCulture));
                            tbl.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#CBD5E1").Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${item.UnitPrice:F2}"));
                            tbl.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#CBD5E1").Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${item.Amount:F2}"));
                        }
                    });

                    col.Item().AlignRight().Width(210).Border(0.75f).BorderColor("#10B981").Background("#ECFDF5").Padding(8).Column(sum =>
                    {
                        sum.Item().Text(string.Create(CultureInfo.InvariantCulture, $"Subtotal: ${subtotal:F2}"));
                        sum.Item().Text(string.Create(CultureInfo.InvariantCulture, $"Tax (5%): ${tax:F2}"));
                        sum.Item().Text(string.Create(CultureInfo.InvariantCulture, $"Total Due: ${total:F2}")).Bold().FontSize(11).FontColor("#047857");
                    });
                });

                page.Footer().AlignCenter().Text(static t =>
                {
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" / ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    [BenchmarkCategory("Pdf_Invoice_1Page")]
    [Benchmark]
    public byte[] Pdf_Invoice_Morion()
    {
        double subtotal = 0;
        foreach (InvoiceLineItem it in _invoiceItems) subtotal += it.Amount;
        double tax = Math.Round(subtotal * 0.05, 2);
        double total = subtotal + tax;

        return MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .WithHeader(static h => h.Row(static r =>
            {
                r.RelativeItem().Text("INVOICE #INV-2026-0428", static t => t.Bold().FontSize(16).Color("#047857"));
                r.ConstantItem(160).AlignRight().Text("Morion Document Systems", static t => t.FontSize(10).Color("#475569"));
            }))
            .WithFooter(static f => f.AlignCenter().Text("Page {PageNumber} / {TotalPages}", static t => t.FontSize(9)))
            .Compose(body => body.Column(col =>
            {
                col.Item().LayoutTable(tbl =>
                {
                    tbl.ColumnsDefinition(static c =>
                    {
                        c.ConstantColumn(72);
                        c.RelativeColumn(3);
                        c.ConstantColumn(40);
                        c.ConstantColumn(70);
                        c.ConstantColumn(78);
                    });
                    tbl.Header(static h =>
                    {
                        string[] labels = ["SKU", "Description", "Qty", "Unit Price", "Amount"];
                        foreach (string lbl in labels)
                        {
                            h.Cell().Background("#047857").Padding(4).Text(lbl, static t => t.Bold().FontSize(9).Color("#FFFFFF"));
                        }
                    });
                    for (int i = 0; i < _invoiceItems.Length; i++)
                    {
                        InvoiceLineItem item = _invoiceItems[i];
                        string bg = (i % 2 == 0) ? "#FFFFFF" : "#F0FDF4";
                        tbl.Cell().Background(bg).BorderBottom(0.5, "#CBD5E1").Padding(3).Text(item.Sku, static t => t.FontSize(9));
                        tbl.Cell().Background(bg).BorderBottom(0.5, "#CBD5E1").Padding(3).Text(item.Description, static t => t.FontSize(9));
                        tbl.Cell().Background(bg).BorderBottom(0.5, "#CBD5E1").Padding(3).AlignRight().Text(item.Qty.ToString(CultureInfo.InvariantCulture), static t => t.FontSize(9));
                        tbl.Cell().Background(bg).BorderBottom(0.5, "#CBD5E1").Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${item.UnitPrice:F2}"), static t => t.FontSize(9));
                        tbl.Cell().Background(bg).BorderBottom(0.5, "#CBD5E1").Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${item.Amount:F2}"), static t => t.FontSize(9));
                    }
                });

                col.Item().AlignRight().Width(210).Border(0.75, "#10B981").Background("#ECFDF5").Padding(8).Column(sum =>
                {
                    sum.Item().Text(string.Create(CultureInfo.InvariantCulture, $"Subtotal: ${subtotal:F2}"), static t => t.FontSize(9));
                    sum.Item().Text(string.Create(CultureInfo.InvariantCulture, $"Tax (5%): ${tax:F2}"), static t => t.FontSize(9));
                    sum.Item().Text(string.Create(CultureInfo.InvariantCulture, $"Total Due: ${total:F2}"), static t => t.Bold().FontSize(11).Color("#047857"));
                });
            }, spacingPt: 8))
            .ToBytes();
    }

    // -------------------------------------------------------------------------
    // 2. PDF Report 100 Rows (Medium: ~3 pages)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Pdf_Report_100Rows")]
    [Benchmark(Baseline = true)]
    public byte[] Pdf_Report_100Rows_QuestPDF() => BuildReportQuestPdf(_report100, "Quarterly Operations Report (100 Rows)");

    [BenchmarkCategory("Pdf_Report_100Rows")]
    [Benchmark]
    public byte[] Pdf_Report_100Rows_Morion() => BuildReportMorion(_report100, "Quarterly Operations Report (100 Rows)");

    // -------------------------------------------------------------------------
    // 3. PDF Report 500 Rows (Large: ~12-14 pages)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Pdf_Report_500Rows")]
    [Benchmark(Baseline = true)]
    public byte[] Pdf_Report_500Rows_QuestPDF() => BuildReportQuestPdf(_report500, "Annual Enterprise Ledger (500 Rows)");

    [BenchmarkCategory("Pdf_Report_500Rows")]
    [Benchmark]
    public byte[] Pdf_Report_500Rows_Morion() => BuildReportMorion(_report500, "Annual Enterprise Ledger (500 Rows)");

    // -------------------------------------------------------------------------
    // 4. PDF Dashboard (12 KPI Cards in 3-Column Grid)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Pdf_Dashboard_12Cards")]
    [Benchmark(Baseline = true)]
    public byte[] Pdf_Dashboard_QuestPDF()
    {
        return QuestPDF.Fluent.Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(static t => t.FontSize(9));

                page.Header().Text("Executive KPI Dashboard").Bold().FontSize(16).FontColor("#047857");
                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(10);
                    col.Item().Text("Real-time summary of engine throughput, NativeAOT compliance, and verification metrics across all core modules.");
                    col.Item().Table(tbl =>
                    {
                        tbl.ColumnsDefinition(static c =>
                        {
                            c.RelativeColumn();
                            c.RelativeColumn();
                            c.RelativeColumn();
                        });
                        foreach (KpiCardData card in _kpiCards)
                        {
                            tbl.Cell().Padding(4).Border(0.75f).BorderColor("#D1FAE5").Background("#F0FDF4").Padding(10).Column(c =>
                            {
                                c.Spacing(3);
                                c.Item().Text(card.Title).FontSize(9).FontColor("#475569");
                                c.Item().Text(card.Value).Bold().FontSize(18).FontColor(card.AccentHex);
                                c.Item().Text(card.Delta).FontSize(8.5f).FontColor("#059669");
                            });
                        }
                    });
                });
                page.Footer().AlignCenter().Text("Morion Document Telemetry");
            });
        }).GeneratePdf();
    }

    [BenchmarkCategory("Pdf_Dashboard_12Cards")]
    [Benchmark]
    public byte[] Pdf_Dashboard_Morion()
    {
        return MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .WithHeader(static h => h.Text("Executive KPI Dashboard", static t => t.Bold().FontSize(16).Color("#047857")))
            .WithFooter(static f => f.AlignCenter().Text("Morion Document Telemetry", static t => t.FontSize(9)))
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Real-time summary of engine throughput, NativeAOT compliance, and verification metrics across all core modules.", static t => t.FontSize(9));
                col.Item().Grid(3, grid =>
                {
                    foreach (KpiCardData card in _kpiCards)
                    {
                        grid.Item().Border(0.75, "#D1FAE5").Background("#F0FDF4").Padding(10).Column(c =>
                        {
                            c.Item().Text(card.Title, static t => t.FontSize(9).Color("#475569"));
                            c.Item().Text(card.Value, t => t.Bold().FontSize(18).Color(card.AccentHex));
                            c.Item().Text(card.Delta, static t => t.FontSize(8.5).Color("#059669"));
                        }, spacingPt: 3);
                    }
                }, spacingPt: 8);
            }, spacingPt: 10))
            .ToBytes();
    }

    // -------------------------------------------------------------------------
    // 5. PDF Unicode / CJK Embedded TrueType Subset Font
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Pdf_Unicode_Cjk_EmbeddedFont")]
    [Benchmark(Baseline = true)]
    public byte[] Pdf_Unicode_Cjk_QuestPDF()
    {
        return QuestPDF.Fluent.Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(t => t.FontFamily(_cjkFontFamily).FontSize(10));

                page.Header().Text("Morion Document — 繁體中文排版效能基準").Bold().FontSize(14).FontColor("#047857");
                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(8);
                    col.Item().Text("本測試比較 Morion.Document 與 QuestPDF 在內嵌 TrueType 子集字型下輸出中英雙語段落與表格的效能與配置量。");
                    col.Item().Text("Both engines embed subsetted CJK TrueType glyph tables for deterministic cross-platform rendering.");

                    col.Item().Table(tbl =>
                    {
                        tbl.ColumnsDefinition(static c =>
                        {
                            c.ConstantColumn(50);
                            c.RelativeColumn(2);
                            c.RelativeColumn(2);
                            c.ConstantColumn(90);
                        });
                        tbl.Header(static h =>
                        {
                            h.Cell().Background("#047857").Padding(4).Text("編號").FontColor("#FFFFFF");
                            h.Cell().Background("#047857").Padding(4).Text("部門 / Department").FontColor("#FFFFFF");
                            h.Cell().Background("#047857").Padding(4).Text("區域 / Region").FontColor("#FFFFFF");
                            h.Cell().Background("#047857").Padding(4).AlignRight().Text("金額 (USD)").FontColor("#FFFFFF");
                        });
                        for (int i = 0; i < 20; i++)
                        {
                            ReportRow r = _report100[i];
                            string bg = (i % 2 == 0) ? "#FFFFFF" : "#F0FDF4";
                            tbl.Cell().Background(bg).Padding(3).Text(r.Id.ToString(CultureInfo.InvariantCulture));
                            tbl.Cell().Background(bg).Padding(3).Text($"{r.Department} 核心團隊");
                            tbl.Cell().Background(bg).Padding(3).Text(r.Region);
                            tbl.Cell().Background(bg).Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${r.Revenue:N2}"));
                        }
                    });
                });
                page.Footer().AlignCenter().Text(static t =>
                {
                    t.Span("第 ");
                    t.CurrentPageNumber();
                    t.Span(" 頁 / 共 ");
                    t.TotalPages();
                    t.Span(" 頁");
                });
            });
        }).GeneratePdf();
    }

    [BenchmarkCategory("Pdf_Unicode_Cjk_EmbeddedFont")]
    [Benchmark]
    public byte[] Pdf_Unicode_Cjk_Morion()
    {
        return MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .RegisterFont("BenchCjk", _cjkFontBytes)
            .WithDefaultTextStyle(static t => t.FontFamily("BenchCjk").FontSize(10))
            .WithHeader(static h => h.Text("Morion Document — 繁體中文排版效能基準", static t => t.Bold().FontSize(14).Color("#047857")))
            .WithFooter(static f => f.AlignCenter().Text("第 {PageNumber} 頁 / 共 {TotalPages} 頁", static t => t.FontSize(9)))
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("本測試比較 Morion.Document 與 QuestPDF 在內嵌 TrueType 子集字型下輸出中英雙語段落與表格的效能與配置量。");
                col.Item().Text("Both engines embed subsetted CJK TrueType glyph tables for deterministic cross-platform rendering.");

                col.Item().LayoutTable(tbl =>
                {
                    tbl.ColumnsDefinition(static c =>
                    {
                        c.ConstantColumn(50);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                        c.ConstantColumn(90);
                    });
                    tbl.Header(static h =>
                    {
                        h.Cell().Background("#047857").Padding(4).Text("編號", static t => t.Color("#FFFFFF"));
                        h.Cell().Background("#047857").Padding(4).Text("部門 / Department", static t => t.Color("#FFFFFF"));
                        h.Cell().Background("#047857").Padding(4).Text("區域 / Region", static t => t.Color("#FFFFFF"));
                        h.Cell().Background("#047857").Padding(4).AlignRight().Text("金額 (USD)", static t => t.Color("#FFFFFF"));
                    });
                    for (int i = 0; i < 20; i++)
                    {
                        ReportRow r = _report100[i];
                        string bg = (i % 2 == 0) ? "#FFFFFF" : "#F0FDF4";
                        tbl.Cell().Background(bg).Padding(3).Text(r.Id.ToString(CultureInfo.InvariantCulture));
                        tbl.Cell().Background(bg).Padding(3).Text($"{r.Department} 核心團隊");
                        tbl.Cell().Background(bg).Padding(3).Text(r.Region);
                        tbl.Cell().Background(bg).Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${r.Revenue:N2}"));
                    }
                });
            }, spacingPt: 8))
            .ToBytes();
    }

    // -------------------------------------------------------------------------
    // 6-8. PDF Read & Text Extraction (Small / Medium / Large vs UglyToad.PdfPig)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Pdf_Read_1Page_Invoice")]
    [Benchmark(Baseline = true)]
    public int Pdf_Read_1Page_PdfPig() => ExtractTextLengthPdfPig(_invoicePdfBytes);

    [BenchmarkCategory("Pdf_Read_1Page_Invoice")]
    [Benchmark]
    public int Pdf_Read_1Page_Morion() => ExtractTextLengthMorion(_invoicePdfBytes);

    [BenchmarkCategory("Pdf_Read_100Rows_Report")]
    [Benchmark(Baseline = true)]
    public int Pdf_Read_100Rows_PdfPig() => ExtractTextLengthPdfPig(_report100PdfBytes);

    [BenchmarkCategory("Pdf_Read_100Rows_Report")]
    [Benchmark]
    public int Pdf_Read_100Rows_Morion() => ExtractTextLengthMorion(_report100PdfBytes);

    [BenchmarkCategory("Pdf_Read_500Rows_Report")]
    [Benchmark(Baseline = true)]
    public int Pdf_Read_500Rows_PdfPig() => ExtractTextLengthPdfPig(_report500PdfBytes);

    [BenchmarkCategory("Pdf_Read_500Rows_Report")]
    [Benchmark]
    public int Pdf_Read_500Rows_Morion() => ExtractTextLengthMorion(_report500PdfBytes);

    // -------------------------------------------------------------------------
    // 9-10. Enterprise PDF Operations (HTML-to-PDF, Lossless Patch, Redact, Linearize)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Pdf_HtmlToPdf_50Rows")]
    [Benchmark]
    public byte[] Pdf_HtmlToPdf_Morion() => MorionDocument.ConvertHtmlToPdf(_htmlReport50Rows);

    [BenchmarkCategory("Pdf_Patch_Redact_Linearize")]
    [Benchmark]
    public byte[] Pdf_TextPatch_Lossless_Morion() =>
        MorionDocument.ApplyPdfTextPatches(_report100PdfBytes, _textPatches, _patchOptions);

    [BenchmarkCategory("Pdf_Patch_Redact_Linearize")]
    [Benchmark]
    public byte[] Pdf_Redact_ContentStrip_Morion() =>
        MorionDocument.ApplyPdfRedactions(_report100PdfBytes, _redactionBoxes, _redactionOptions);

    [BenchmarkCategory("Pdf_Patch_Redact_Linearize")]
    [Benchmark]
    public byte[] Pdf_Linearize_AnnexF_Morion() =>
        MorionDocument.LinearizePdf(_report100PdfBytes);

    // -------------------------------------------------------------------------
    // Shared Helpers
    // -------------------------------------------------------------------------
    private static int ExtractTextLengthPdfPig(byte[] pdfBytes)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdfBytes);
        int totalChars = 0;
        foreach (UglyToad.PdfPig.Content.Page page in doc.GetPages())
        {
            totalChars += page.Text.Length;
        }
        return totalChars;
    }

    private static int ExtractTextLengthMorion(byte[] pdfBytes)
    {
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        int totalChars = 0;
        for (int i = 0; i < doc.Pages.Count; i++)
        {
            totalChars += doc.Pages[i].ExtractText().Length;
        }
        return totalChars;
    }

    private static byte[] BuildReportQuestPdf(ReportRow[] rows, string title)
    {
        return QuestPDF.Fluent.Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(static t => t.FontSize(8.5f));

                page.Header().Text(title).Bold().FontSize(13).FontColor("#047857");
                page.Content().PaddingVertical(8).Table(tbl =>
                {
                    tbl.ColumnsDefinition(static c =>
                    {
                        c.ConstantColumn(44);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                        c.ConstantColumn(86);
                        c.ConstantColumn(72);
                    });
                    tbl.Header(static h =>
                    {
                        string[] labels = ["ID", "Department", "Region", "Revenue", "Status"];
                        foreach (string lbl in labels)
                        {
                            h.Cell().Background("#047857").Padding(4).Text(lbl).Bold().FontColor("#FFFFFF");
                        }
                    });
                    for (int i = 0; i < rows.Length; i++)
                    {
                        ReportRow r = rows[i];
                        string bg = (i % 2 == 0) ? "#FFFFFF" : "#F0FDF4";
                        tbl.Cell().Background(bg).BorderBottom(0.4f).BorderColor("#E2E8F0").Padding(3).Text(r.Id.ToString(CultureInfo.InvariantCulture));
                        tbl.Cell().Background(bg).BorderBottom(0.4f).BorderColor("#E2E8F0").Padding(3).Text(r.Department);
                        tbl.Cell().Background(bg).BorderBottom(0.4f).BorderColor("#E2E8F0").Padding(3).Text(r.Region);
                        tbl.Cell().Background(bg).BorderBottom(0.4f).BorderColor("#E2E8F0").Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${r.Revenue:N2}"));
                        tbl.Cell().Background(bg).BorderBottom(0.4f).BorderColor("#E2E8F0").Padding(3).Text(r.Status);
                    }
                });
                page.Footer().AlignCenter().Text(static t =>
                {
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" / ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    private static byte[] BuildReportMorion(ReportRow[] rows, string title)
    {
        return MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .WithHeader(h => h.Text(title, static t => t.Bold().FontSize(13).Color("#047857")))
            .WithFooter(static f => f.AlignCenter().Text("Page {PageNumber} / {TotalPages}", static t => t.FontSize(8.5)))
            .Compose(body => body.LayoutTable(tbl =>
            {
                tbl.ColumnsDefinition(static c =>
                {
                    c.ConstantColumn(44);
                    c.RelativeColumn(2);
                    c.RelativeColumn(2);
                    c.ConstantColumn(86);
                    c.ConstantColumn(72);
                });
                tbl.Header(static h =>
                {
                    string[] labels = ["ID", "Department", "Region", "Revenue", "Status"];
                    foreach (string lbl in labels)
                    {
                        h.Cell().Background("#047857").Padding(4).Text(lbl, static t => t.Bold().FontSize(8.5).Color("#FFFFFF"));
                    }
                });
                for (int i = 0; i < rows.Length; i++)
                {
                    ReportRow r = rows[i];
                    string bg = (i % 2 == 0) ? "#FFFFFF" : "#F0FDF4";
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).Text(r.Id.ToString(CultureInfo.InvariantCulture), static t => t.FontSize(8.5));
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).Text(r.Department, static t => t.FontSize(8.5));
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).Text(r.Region, static t => t.FontSize(8.5));
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).AlignRight().Text(string.Create(CultureInfo.InvariantCulture, $"${r.Revenue:N2}"), static t => t.FontSize(8.5));
                    tbl.Cell().Background(bg).BorderBottom(0.4, "#E2E8F0").Padding(3).Text(r.Status, static t => t.FontSize(8.5));
                }
            }))
            .ToBytes();
    }
}
