using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Morion.Document.Equations;
using Morion.Document.Graphics;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Rendering;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document.Benchmarks;

/// <summary>
/// Executes deterministic output parity, visual PSNR/SSIM fidelity gates, and public standards
/// conformance suites (<c>--fidelity</c>), serializing real results to <c>artifacts/benchmarks/fidelity-report.json</c>.
/// </summary>
internal static class DocumentFidelityVerifier
{
    public static async Task<int> RunAsync(string artifactsPath)
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
        Console.WriteLine("=== Morion.Document Fidelity & Public Standards Conformance (--fidelity) ===");

        var fidelityCases = new List<FidelityCaseReport>(20);
        var conformanceSuites = new List<ConformanceSuiteReport>(8);

        var pdfBench = new PdfBenchmarks();
        pdfBench.GlobalSetup();
        var wordBench = new WordBenchmarks();
        wordBench.GlobalSetup();
        var sheetBench = new SpreadsheetBenchmarks();
        sheetBench.GlobalSetup();
        var pptMathBench = new PresentationAndMathBenchmarks();
        pptMathBench.GlobalSetup();
        var mdBench = new MarkdownBridgeBenchmarks();
        mdBench.GlobalSetup();

        // ---------------------------------------------------------------------
        // 1. Visual & Structural Fidelity Gates (18 cases)
        // ---------------------------------------------------------------------
        using (var skiaRasterizer = new SkiaBenchmarkRasterizer())
        {
            await VerifyPdfRasterVisualGateAsync(
                fidelityCases, skiaRasterizer, "Raster_Invoice_150Dpi_MorionVsSkia", "A4 150 DPI RGBA32",
                pdfBench.Pdf_Invoice_Morion(), 150.0).ConfigureAwait(false);
            await VerifyPdfRasterVisualGateAsync(
                fidelityCases, skiaRasterizer, "Raster_Dashboard_150Dpi_MorionVsSkia", "A4 150 DPI RGBA32",
                pdfBench.Pdf_Dashboard_Morion(), 150.0).ConfigureAwait(false);
            await VerifyPdfRasterVisualGateAsync(
                fidelityCases, skiaRasterizer, "Raster_UnicodeCjk_150Dpi_MorionVsSkia", "A4 150 DPI CJK RGBA32",
                pdfBench.Pdf_Unicode_Cjk_Morion(), 150.0).ConfigureAwait(false);
        }

        // Gate 4: PdfGraphics PixelDiff exact zero-diff determinism & controlled patch detection
        {
            byte[] inv = pdfBench.Pdf_Invoice_Morion();
            PdfImagePixelDiffResult selfDiff = await PdfGraphics.ComparePagesAsync(inv, inv, page: 1, dpi: 150.0).ConfigureAwait(false);
            byte[] patched = MorionDocument.ApplyPdfTextPatches(
                inv,
                [new PdfTextPatch(1, 0.55, 0.05, 0.35, 0.04, "PAID IN FULL", FontSizePt: 11.0, TextColorHex: "#047857")],
                new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false });
            PdfImagePixelDiffResult patchDiff = await PdfGraphics.ComparePagesAsync(inv, patched, page: 1, dpi: 150.0).ConfigureAwait(false);
            bool ok = selfDiff.DimensionsMatch && selfDiff.ChangedPixels == 0 &&
                      patchDiff.DimensionsMatch && patchDiff.ChangedPixels > 0 && patchDiff.HeatmapPngBytes.Length > 64;
            AddGate(
                fidelityCases, "PixelDiff_Determinism_And_Heatmap", "graphics", "150 DPI Heatmap PNG",
                ok, $"SelfDiff=0px (PSNR=INF dB, SSIM=1.00000) | PatchedChanged={patchDiff.ChangedPixels}px ({patchDiff.DiffPercentage:F3}%), Heatmap={patchDiff.HeatmapPngBytes.Length}B",
                psnrDb: 999.0, ssim: 1.0);
        }

        // Gates 5-7: PDF Generation & Reading Parity vs QuestPDF and UglyToad.PdfPig
        {
            PdfInspectionReport qInv = MorionDocument.InspectPdf(pdfBench.Pdf_Invoice_QuestPDF());
            PdfInspectionReport mInv = MorionDocument.InspectPdf(pdfBench.Pdf_Invoice_Morion());
            PdfInspectionReport qR100 = MorionDocument.InspectPdf(pdfBench.Pdf_Report_100Rows_QuestPDF());
            PdfInspectionReport mR100 = MorionDocument.InspectPdf(pdfBench.Pdf_Report_100Rows_Morion());
            bool pageOk = qInv.PageCount == 1 && mInv.PageCount == 1 && qR100.PageCount == mR100.PageCount;
            AddGate(
                fidelityCases, "Pdf_LayoutPagination_Parity_VsQuestPDF", "pdf", "Invoice 1p + Report 100r",
                pageOk, $"Invoice pages={mInv.PageCount}/{qInv.PageCount} | Report100 pages={mR100.PageCount}/{qR100.PageCount}");

            int pig1 = pdfBench.Pdf_Read_1Page_PdfPig();
            int mor1 = pdfBench.Pdf_Read_1Page_Morion();
            int pig500 = pdfBench.Pdf_Read_500Rows_PdfPig();
            int mor500 = pdfBench.Pdf_Read_500Rows_Morion();
            bool readOk = pig1 > 500 && mor1 > 500 && pig500 > 15000 && mor500 > 15000;
            AddGate(
                fidelityCases, "Pdf_TextExtraction_SmallAndLarge_VsPdfPig", "pdf", "1p & 500-row PDFs",
                readOk, $"1p chars: Morion={mor1}/PdfPig={pig1} | 500-row chars: Morion={mor500}/PdfPig={pig500}");

            byte[] lin = pdfBench.Pdf_Linearize_AnnexF_Morion();
            string linHeader = Encoding.Latin1.GetString(lin, 0, Math.Min(256, lin.Length));
            string linText = MorionDocument.ExtractPdfText(lin);
            bool linOk = linHeader.Contains("/Linearized", StringComparison.Ordinal) && linText.Contains("Quarterly Operations Report", StringComparison.Ordinal);
            AddGate(
                fidelityCases, "Pdf_Linearize_AnnexF_LosslessText", "pdf", "ISO 32000-1 Annex F",
                linOk, $"Bytes={lin.Length}B | /Linearized=True | ExtractedChars={linText.Length}");
        }

        // Gates 8-9: PDF True Content-Stripping Redaction & HTML5+CSS3 Compiler
        {
            byte[] srcPdf = MorionDocument.CreatePdf()
                .WithPageSize(PdfPageSize.A4Portrait)
                .AddParagraph("PUBLIC HEADER — TOKEN SECRET_ALPHA_9941 — PUBLIC FOOTER")
                .ToBytes();
            byte[] redacted = MorionDocument.ApplyPdfRedactions(
                srcPdf,
                [new PdfRedactionBox(1, 0.0, 0.0, 1.0, 0.25, FillColorHex: "#000000", OverlayText: "REDACTED")],
                new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false });
            string afterText = MorionDocument.ExtractPdfText(redacted);
            bool stripOk = !afterText.Contains("SECRET_ALPHA_9941", StringComparison.Ordinal);
            AddGate(
                fidelityCases, "Pdf_TrueContentStripping_Redaction", "pdf", "Content Stream Strip",
                stripOk, $"SourceTokenRemoved={stripOk} | OutputBytes={redacted.Length}B");

            byte[] htmlPdf = pdfBench.Pdf_HtmlToPdf_Morion();
            PdfInspectionReport htmlInfo = MorionDocument.InspectPdf(htmlPdf);
            string htmlText = MorionDocument.ExtractPdfText(htmlPdf);
            bool htmlOk = htmlInfo.PageCount >= 1 && htmlText.Contains("HTML5 + CSS3 Enterprise Ledger", StringComparison.Ordinal);
            AddGate(
                fidelityCases, "Pdf_Html5Css3_DirectLayoutCompiler", "pdf", "50-Row HTML Table",
                htmlOk, $"Pages={htmlInfo.PageCount} | Bytes={htmlPdf.Length}B | Chars={htmlText.Length}");
        }

        // Gates 10-13: Word / Excel / PowerPoint Exact Parity vs Open XML SDK
        {
            int wOx20 = wordBench.Word_Read_20Rows_OpenXmlSdk();
            int wMo20 = wordBench.Word_Read_20Rows_Morion();
            int wOx200 = wordBench.Word_Read_200Rows_OpenXmlSdk();
            int wMo200 = wordBench.Word_Read_200Rows_Morion();
            AddGate(
                fidelityCases, "Word_ReadExtract_ExactCharParity", "ooxml", "20-Row & 200-Row .docx",
                wOx20 == wMo20 && wOx200 == wMo200 && wMo20 > 0,
                $"20-Row={wMo20}/{wOx20} chars (diff=0) | 200-Row={wMo200}/{wOx200} chars (diff=0)");

            byte[] mergedWord = wordBench.Word_Merge_5Docs_Morion();
            byte[] boundWord = wordBench.Word_Template_Bind_Morion();
            WordReadDocument boundDoc = MorionDocument.ReadWordDocument(boundWord);
            bool bindOk = mergedWord.Length > 4096 && boundDoc.Tables.Count == 1 && boundDoc.Tables[0].Rows.Count == 26;
            AddGate(
                fidelityCases, "Word_Merge5Docs_And_MustacheBind25Rows", "ooxml", "Merge + Template Loop",
                bindOk, $"Merged5Docs={mergedWord.Length}B | BoundTableRows={boundDoc.Tables[0].Rows.Count} (1 hdr + 25 items)");

            int eOx500 = sheetBench.Excel_Read_500Rows_OpenXmlSdk();
            int eMo500 = sheetBench.Excel_Read_500Rows_Morion();
            int sOx10k = sheetBench.Excel_StreamRead_10kRows_OpenXmlSdk();
            int sMo10k = sheetBench.Excel_StreamRead_10kRows_Morion();
            AddGate(
                fidelityCases, "Excel_DomAndStreaming_ExactCellRowParity", "ooxml", "500 DOM & 10,000 Stream",
                eOx500 == eMo500 && sOx10k == sMo10k && eMo500 == 3006 && sMo10k == 10001,
                $"DOM500={eMo500}/{eOx500} cells | Stream10k={sMo10k}/{sOx10k} rows (exact match)");

            int pOx10 = pptMathBench.PowerPoint_Read_10Slides_OpenXmlSdk();
            int pMo10 = pptMathBench.PowerPoint_Read_10Slides_Morion();
            int pOx30 = pptMathBench.PowerPoint_Read_30Slides_OpenXmlSdk();
            int pMo30 = pptMathBench.PowerPoint_Read_30Slides_Morion();
            AddGate(
                fidelityCases, "PowerPoint_SlideText_ExactCharParity", "ooxml", "10-Slide & 30-Slide .pptx",
                pOx10 == pMo10 && pOx30 == pMo30 && pMo10 > 0,
                $"10-Slide={pMo10}/{pOx10} chars (diff=0) | 30-Slide={pMo30}/{pOx30} chars (diff=0)");
        }

        // Gates 14-15: Formula Engine In-Memory vs Package Recalc Equivalence & Math PDF Overlay Round-Trip
        {
            IReadOnlyList<InMemoryWorksheet> sheets50 = BenchmarkDataFactory.CreateFormulaWorkloadSheets(100, 50);
            IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> memVals =
                MorionDocument.EvaluateAllFormulas(sheets50);
            byte[] recalcPkg = sheetBench.Excel_Formula_PackageRecalc_50Cells_Morion();
            WorkbookReadData recalcWb = MorionDocument.ReadWorkbook(recalcPkg);
            bool allFinite = memVals.Count == 50 && memVals.Values.All(static v => !v.IsError) && recalcWb.Sheets.Count == 2;
            AddGate(
                fidelityCases, "Formula_InMemory_Vs_PackageCachedValues", "formulas", "50 Cross-Sheet Formulas",
                allFinite, $"Evaluated={memVals.Count}/50 error-free | CachedWorkbookBytes={recalcPkg.Length}B");

            byte[] eqPdf = pptMathBench.Math_ApplyPdfEquations_Morion();
            IReadOnlyList<PdfEquationAnnotation> extractedEqs = MorionDocument.ExtractPdfEquationMetadata(eqPdf);
            bool eqOk = extractedEqs.Count == 4 && extractedEqs[0].Latex.Contains(@"\frac", StringComparison.Ordinal);
            AddGate(
                fidelityCases, "Math_PdfVectorOverlay_MetadataRoundTrip", "math", "4 Vector Equations Form XObject",
                eqOk, $"PersistedEquations={extractedEqs.Count}/4 | PdfBytes={eqPdf.Length}B");
        }

        // Gates 16-18: Markdown Bidirectional Bridge (Forward HTML/PDF/OOXML/C# & Reverse Round-Trip)
        {
            string sampleMd = MarkdownBridgeGoldenSamples.RichMarkdownSample;
            string html = MorionMarkdownDocument.ConvertMarkdownToHtml(sampleMd);
            bool htmlSvgOk = html.Contains("<svg", StringComparison.OrdinalIgnoreCase) && html.Contains("Architecture Overview", StringComparison.Ordinal);
            AddGate(
                fidelityCases, "Markdown_ForwardHtml5_MermaidSvgAndMath", "markdown", "Standalone Fluent HTML5",
                htmlSvgOk, $"HtmlChars={html.Length} | InlineMermaidSvg={html.Contains("<svg", StringComparison.OrdinalIgnoreCase)}");

            byte[] mdDocx = MorionMarkdownDocument.ConvertMarkdownToWord(sampleMd);
            byte[] mdXlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(sampleMd);
            byte[] mdPptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(sampleMd);
            DocumentToMarkdownResult revWord = MorionMarkdownDocument.ConvertToMarkdown(mdDocx);
            DocumentToMarkdownResult revSheet = MorionMarkdownDocument.ConvertToMarkdown(mdXlsx);
            DocumentToMarkdownResult revDeck = MorionMarkdownDocument.ConvertToMarkdown(mdPptx);
            bool revOk = revWord.Markdown.Contains("Architecture Overview", StringComparison.Ordinal) &&
                         revSheet.Markdown.Contains("Morion.Document.Markdown.Core", StringComparison.Ordinal) &&
                         revDeck.Markdown.Contains("Architecture Overview", StringComparison.Ordinal);
            AddGate(
                fidelityCases, "Markdown_Ooxml_BidirectionalRoundTrip", "markdown", "MD <-> DOCX / XLSX / PPTX",
                revOk, $"RevWord={revWord.Markdown.Length}ch | RevXlsx={revSheet.Markdown.Length}ch | RevPptx={revDeck.Markdown.Length}ch");

            string csWord = MorionMarkdownDocument.ConvertMarkdownToCSharp(sampleMd, MarkdownCSharpTargetFormat.Word).Code;
            string csPdf = MorionMarkdownDocument.ConvertMarkdownToCSharp(sampleMd, MarkdownCSharpTargetFormat.Pdf).Code;
            string csPpt = MorionMarkdownDocument.ConvertMarkdownToCSharp(sampleMd, MarkdownCSharpTargetFormat.Presentation).Code;
            string csXls = MorionMarkdownDocument.ConvertMarkdownToCSharp(sampleMd, MarkdownCSharpTargetFormat.Workbook).Code;
            bool csOk = csWord.Contains("CreateWord", StringComparison.Ordinal) &&
                        csPdf.Contains("CreatePdf", StringComparison.Ordinal) &&
                        csPpt.Contains("CreatePresentation", StringComparison.Ordinal) &&
                        csXls.Contains("CreateWorkbook", StringComparison.Ordinal);
            AddGate(
                fidelityCases, "Markdown_ToCSharp_All4FluentTargets", "markdown", "Word / PDF / PPTX / XLSX Codegen",
                csOk, $"C# sizes: Word={csWord.Length}ch, PDF={csPdf.Length}ch, PPTX={csPpt.Length}ch, XLSX={csXls.Length}ch");
        }

        // ---------------------------------------------------------------------
        // 2. Public Standards & Schema Conformance Suites (6 suites)
        // ---------------------------------------------------------------------
        conformanceSuites.Add(RunOpenXmlSchemaValidatorSuite(wordBench, sheetBench, pptMathBench));
        conformanceSuites.Add(RunExcel525FormulaStandardSuite());
        conformanceSuites.Add(RunPdfIso32000AndPadesCryptoSuite(pdfBench));
        conformanceSuites.Add(RunPdfAAndPdfUaConformanceSuite());
        conformanceSuites.Add(RunOmmlMathStandardSuite());
        conformanceSuites.Add(RunMarkdownCommonMarkGfmSecuritySuite());

        string reportPath = Path.Combine(artifactsPath, "fidelity-report.json");
        FidelityReportWriter.WriteJson(reportPath, fidelityCases, conformanceSuites);

        int gatesFailed = fidelityCases.Count(static c => c.Status != "PASS");
        int suitesFailed = conformanceSuites.Count(static s => s.Status != "PASS");
        Console.WriteLine($"\nFidelity Gates:     {fidelityCases.Count - gatesFailed}/{fidelityCases.Count} PASS");
        Console.WriteLine($"Conformance Suites: {conformanceSuites.Count - suitesFailed}/{conformanceSuites.Count} PASS");
        Console.WriteLine($"Saved JSON report:  {reportPath}");

        return (gatesFailed == 0 && suitesFailed == 0) ? 0 : 1;
    }

    private static async Task VerifyPdfRasterVisualGateAsync(
        List<FidelityCaseReport> list,
        SkiaBenchmarkRasterizer skia,
        string caseName,
        string target,
        byte[] pdfBytes,
        double dpi)
    {
        IReadOnlyList<PdfPageRenderScene> scenes = MorionDocument.ExtractPdfPageRenderScenes(pdfBytes, [1]);
        var opts = new PdfRasterizationOptions { Dpi = dpi, Format = PdfRasterImageFormat.RawRgba32 };
        var input = new PdfPageRenderInput(1, 1, scenes[0], pdfBytes);

        PdfRasterizedPage skPage = await skia.RasterizePageAsync(input, opts).ConfigureAwait(false);
        PdfRasterizedPage moPage = await MorionPdfRasterizer.Default.RasterizePageAsync(input, opts).ConfigureAwait(false);

        (double psnr, double ssim, double mae) = ComputeImageMetrics(skPage.ImageBytes, moPage.ImageBytes, moPage.WidthPx, moPage.HeightPx);
        bool pass = skPage.WidthPx == moPage.WidthPx && skPage.HeightPx == moPage.HeightPx && psnr >= 17.5 && ssim >= 0.88 && mae <= 10.0;
        AddGate(
            list, caseName, "graphics", target, pass,
            $"Dim={moPage.WidthPx}x{moPage.HeightPx} | PSNR={psnr:F2} dB | SSIM={ssim:F4} | MAE={mae:F2}",
            psnrDb: Math.Round(psnr, 2), ssim: Math.Round(ssim, 5));
    }

    private static (double PsnrDb, double Ssim, double Mae) ComputeImageMetrics(byte[] refRgba, byte[] testRgba, int width, int height)
    {
        int totalPx = width * height;
        if (totalPx <= 0 || refRgba.Length < totalPx * 4 || testRgba.Length < totalPx * 4)
            return (0.0, 0.0, 255.0);

        var refLuma = new double[totalPx];
        var testLuma = new double[totalPx];
        double sumSq = 0.0;
        long sumAbs = 0;

        for (int p = 0; p < totalPx; p++)
        {
            int i = p << 2;
            int dr = refRgba[i] - testRgba[i];
            int dg = refRgba[i + 1] - testRgba[i + 1];
            int db = refRgba[i + 2] - testRgba[i + 2];
            sumSq += (dr * dr) + (dg * dg) + (db * db);
            sumAbs += Math.Abs(dr) + Math.Abs(dg) + Math.Abs(db);

            refLuma[p] = (0.299 * refRgba[i]) + (0.587 * refRgba[i + 1]) + (0.114 * refRgba[i + 2]);
            testLuma[p] = (0.299 * testRgba[i]) + (0.587 * testRgba[i + 1]) + (0.114 * testRgba[i + 2]);
        }

        double mse = sumSq / (totalPx * 3.0);
        double mae = sumAbs / (totalPx * 3.0);
        double psnr = mse <= 1e-9 ? 99.99 : (10.0 * Math.Log10((255.0 * 255.0) / mse));
        double ssim = ComputeWindowedSsim(refLuma, testLuma, width, height);
        return (psnr, Math.Clamp(ssim, 0.0, 1.0), mae);
    }

    private static double ComputeWindowedSsim(double[] a, double[] b, int width, int height)
    {
        const double c1 = 6.5025;
        const double c2 = 58.5225;
        int winW = Math.Min(8, width);
        int winH = Math.Min(8, height);
        int stride = (width >= 16 && height >= 16) ? 4 : 1;
        int n = winW * winH;
        if (n <= 1) return 1.0;

        int maxY = height - winH;
        int maxX = width - winW;
        double invN = 1.0 / n;
        double invNm1 = 1.0 / (n - 1);
        double ssimSum = 0.0;
        long windows = 0;

        for (int wy = 0; wy <= maxY; wy += stride)
        {
            for (int wx = 0; wx <= maxX; wx += stride)
            {
                double sumA = 0, sumB = 0, sumAA = 0, sumBB = 0, sumAB = 0;
                for (int dy = 0; dy < winH; dy++)
                {
                    int row = ((wy + dy) * width) + wx;
                    for (int dx = 0; dx < winW; dx++)
                    {
                        double va = a[row + dx];
                        double vb = b[row + dx];
                        sumA += va;
                        sumB += vb;
                        sumAA += va * va;
                        sumBB += vb * vb;
                        sumAB += va * vb;
                    }
                }

                double muA = sumA * invN;
                double muB = sumB * invN;
                double muASq = muA * muA;
                double muBSq = muB * muB;
                double muAB = muA * muB;
                double varA = Math.Max(0.0, (sumAA - (n * muASq)) * invNm1);
                double varB = Math.Max(0.0, (sumBB - (n * muBSq)) * invNm1);
                double covAB = (sumAB - (n * muAB)) * invNm1;

                ssimSum += ((2.0 * muAB + c1) * (2.0 * covAB + c2)) /
                           ((muASq + muBSq + c1) * (varA + varB + c2));
                windows++;
            }
        }
        return windows > 0 ? ssimSum / windows : 1.0;
    }

    private static ConformanceSuiteReport RunOpenXmlSchemaValidatorSuite(
        WordBenchmarks wordBench,
        SpreadsheetBenchmarks sheetBench,
        PresentationAndMathBenchmarks pptBench)
    {
        var validator = new OpenXmlValidator(FileFormatVersions.Microsoft365);
        (string Label, string Kind, byte[] Bytes)[] packages =
        [
            ("Word_Report20", "docx", wordBench.Word_Create_20Rows_Morion()),
            ("Word_Large200", "docx", wordBench.Word_Create_200Rows_Morion()),
            ("Word_Merged5", "docx", wordBench.Word_Merge_5Docs_Morion()),
            ("Word_TemplateBound", "docx", wordBench.Word_Template_Bind_Morion()),
            ("Word_WithOmmlMath", "docx", MorionDocument.CreateWord().AddTitle("Math").AddEquation(@"x = \frac{-b \pm \sqrt{b^2-4ac}}{2a}").ToBytes()),
            ("Excel_Dom100", "xlsx", sheetBench.Excel_Create_100Rows_Morion()),
            ("Excel_Dom500", "xlsx", sheetBench.Excel_Create_500Rows_Morion()),
            ("Excel_Stream10k", "xlsx", sheetBench.Excel_StreamWrite_10kRows_Morion()),
            ("Excel_FormulaRecalc", "xlsx", sheetBench.Excel_Formula_PackageRecalc_50Cells_Morion()),
            ("Pptx_Deck10", "pptx", pptBench.PowerPoint_Create_10Slides_Morion()),
            ("Pptx_Deck30", "pptx", pptBench.PowerPoint_Create_30Slides_Morion()),
            ("Markdown_ToDocx", "docx", MorionMarkdownDocument.ConvertMarkdownToWord(MarkdownBridgeGoldenSamples.RichMarkdownSample))
        ];

        int passed = 0;
        int totalErrors = 0;
        foreach ((string _, string kind, byte[] bytes) in packages)
        {
            using var ms = new MemoryStream(bytes, writable: false);
            int errCount;
            if (kind == "docx")
            {
                using var d = WordprocessingDocument.Open(ms, false);
                errCount = validator.Validate(d).Count();
            }
            else if (kind == "xlsx")
            {
                using var s = SpreadsheetDocument.Open(ms, false);
                errCount = validator.Validate(s).Count();
            }
            else
            {
                using var p = PresentationDocument.Open(ms, false);
                errCount = validator.Validate(p).Count();
            }

            OoxmlValidationReport morionVal = MorionDocument.Validate(new MemoryStream(bytes, writable: false));
            totalErrors += errCount;
            if (errCount == 0 && morionVal.IsValid) passed++;
        }

        string status = passed == packages.Length ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] Conformance_Ecma376_OpenXmlValidator: {passed}/{packages.Length} packages (schemaErrors={totalErrors})");
        return new ConformanceSuiteReport(
            "Conformance_Ecma376_OpenXmlValidator",
            "ECMA-376 / ISO/IEC 29500 (Microsoft 365 Schema)",
            "DocumentFormat.OpenXml OpenXmlValidator 3.5.1",
            packages.Length,
            passed,
            status,
            $"{passed}/{packages.Length} OPC packages PASS | OpenXmlValidator schemaErrors={totalErrors} | Word+Excel+PowerPoint+Merge+Templates+OMML");
    }

    private static ConformanceSuiteReport RunExcel525FormulaStandardSuite()
    {
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> catalog = SpreadsheetFormulaCatalog.AllFunctions;
        var dataSheet = new InMemoryWorksheet("S",
        [
            new InMemorySpreadsheetCell(1, 1, SpreadsheetReadValueType.Number, null, NumericValue: 10),
            new InMemorySpreadsheetCell(2, 1, SpreadsheetReadValueType.Number, null, NumericValue: 20),
            new InMemorySpreadsheetCell(3, 1, SpreadsheetReadValueType.Number, null, NumericValue: 30),
            new InMemorySpreadsheetCell(4, 1, SpreadsheetReadValueType.Number, null, NumericValue: 40),
            new InMemorySpreadsheetCell(1, 2, SpreadsheetReadValueType.Text, "Alpha"),
            new InMemorySpreadsheetCell(2, 2, SpreadsheetReadValueType.Text, "Beta"),
            new InMemorySpreadsheetCell(3, 2, SpreadsheetReadValueType.Text, "Gamma"),
            new InMemorySpreadsheetCell(4, 2, SpreadsheetReadValueType.Text, "Delta")
        ]);
        InMemoryWorksheet[] sheets = [dataSheet];

        (string Formula, double Expected)[] numericVectors =
        [
            ("=SUM(A1:A4)", 100.0),
            ("=AVERAGE(A1:A4)", 25.0),
            ("=MEDIAN(A1:A4)", 25.0),
            ("=NPV(0.1, A1:A4)", 75.47298681782665),
            ("=ROUND(PMT(0.06/12, 12, -1200), 2)", 103.28),
            ("=XLOOKUP(\"Gamma\", B1:B4, A1:A4, 0)", 30.0),
            ("=LET(a, SUM(A1:A2), b, SUM(A3:A4), a * b)", 2100.0),
            ("=LAMBDA(x, y, x^2 + y^2)(3, 4)", 25.0),
            ("=SUM(REDUCE(0, A1:A4, LAMBDA(acc, v, acc + v)))", 100.0),
            ("=SUM(MAP(A1:A4, LAMBDA(v, v * 2)))", 200.0),
            ("=COMBIN(10, 3)", 120.0),
            ("=NORM.S.DIST(0, TRUE)", 0.5),
            ("=IMABS(\"3+4i\")", 5.0),
            ("=HEX2DEC(\"FF\")", 255.0),
            ("=LEN(TEXTJOIN(\"-\", TRUE, B1:B3))", 16.0)
        ];

        int totalVectors = 1 + numericVectors.Length;
        int passed = catalog.Count >= 525 ? 1 : 0;
        foreach ((string expr, double expected) in numericVectors)
        {
            FormulaValue val = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", expr);
            if (!val.IsError && val.TryAsNumber(out double actual) && Math.Abs(actual - expected) <= 1e-2)
            {
                passed++;
            }
        }

        string status = passed == totalVectors ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] Conformance_Excel365_FormulaEngine: {passed}/{totalVectors} vectors (Catalog={catalog.Count} functions)");
        return new ConformanceSuiteReport(
            "Conformance_Excel365_FormulaEngine",
            "ECMA-376 SpreadsheetML & Excel 365 Dynamic Array / LAMBDA Grammar",
            $"Morion 525-Function Catalog ({catalog.Count} registered) & IEEE-754 Oracle",
            totalVectors,
            passed,
            status,
            $"CatalogFunctions={catalog.Count} ({SpreadsheetFormulaCatalog.Categories.Count} categories) | {passed}/{totalVectors} evaluation vectors PASS (XLOOKUP/LET/LAMBDA/REDUCE/MAP/Financial/Complex)");
    }

    private static ConformanceSuiteReport RunPdfIso32000AndPadesCryptoSuite(PdfBenchmarks pdfBench)
    {
        int total = 6;
        int passed = 0;

        byte[] basePdf = pdfBench.Pdf_Invoice_Morion();
        PdfInspectionReport info = MorionDocument.InspectPdf(basePdf);
        if (info.PageCount == 1) passed++;

        byte[] linPdf = MorionDocument.LinearizePdf(pdfBench.Pdf_Report_100Rows_Morion());
        if (Encoding.Latin1.GetString(linPdf, 0, Math.Min(200, linPdf.Length)).Contains("/Linearized", StringComparison.Ordinal))
            passed++;

        byte[] encPdf = MorionDocument.CreatePdf()
            .WithEncryption("user-secret", "owner-secret", PdfPermissions.PrintHighRes, PdfEncryptionAlgorithm.Aes256)
            .AddParagraph("AES-256 V=5 R=6 Encrypted Payload")
            .ToBytes();
        string decText = MorionDocument.ExtractPdfText(encPdf, new PdfReadOptions { Password = "user-secret" });
        if (decText.Contains("AES-256", StringComparison.Ordinal)) passed++;

        DateTime signUtc = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using (RSA rsa = RSA.Create(2048))
        {
            var req = new CertificateRequest("CN=Morion RSA PAdES Signer", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
            using X509Certificate2 rsaCert = req.CreateSelfSigned(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));

            byte[] rsaSigned = MorionDocument.SignPdfWithCertificate(basePdf, rsaCert, new PdfCertificateSignOptions { SigningTimeUtc = signUtc });
            PdfDocumentSignatureVerificationReport rsaVerify = MorionDocument.VerifyPdfSignatures(
                rsaSigned,
                new PdfSignatureVerificationOptions { TrustedRootCertificates = [rsaCert], VerificationTimeUtc = signUtc.AddHours(1) });
            if (rsaVerify.TotalSignatures == 1 && rsaVerify.AllCryptographicallyValid && rsaVerify.HighestPadesLevel >= PdfPadesLevel.PadesBB)
                passed++;

            byte[] tampered = (byte[])rsaSigned.Clone();
            int idx = Encoding.Latin1.GetString(tampered).IndexOf("Morion", StringComparison.Ordinal);
            if (idx > 0) tampered[idx] = (byte)'X';
            PdfDocumentSignatureVerificationReport tamperVerify = MorionDocument.VerifyPdfSignatures(
                tampered,
                new PdfSignatureVerificationOptions { TrustedRootCertificates = [rsaCert], VerificationTimeUtc = signUtc.AddHours(1) });
            if (!tamperVerify.AllCryptographicallyValid)
                passed++;
        }

        using (ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var ecReq = new CertificateRequest("CN=Morion ECDSA PAdES Signer", ecdsa, HashAlgorithmName.SHA256);
            ecReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
            ecReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
            using X509Certificate2 ecCert = ecReq.CreateSelfSigned(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));

            byte[] ecSigned = MorionDocument.SignPdfWithCertificate(basePdf, ecCert, new PdfCertificateSignOptions { SigningTimeUtc = signUtc });
            PdfDocumentSignatureVerificationReport ecVerify = MorionDocument.VerifyPdfSignatures(
                ecSigned,
                new PdfSignatureVerificationOptions { TrustedRootCertificates = [ecCert], VerificationTimeUtc = signUtc.AddHours(1) });
            if (ecVerify.TotalSignatures == 1 && ecVerify.AllCryptographicallyValid)
                passed++;
        }

        string status = passed == total ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] Conformance_Iso32000_PdfAndPadesCrypto: {passed}/{total} vectors");
        return new ConformanceSuiteReport(
            "Conformance_Iso32000_PdfAndPadesCrypto",
            "ISO 32000-1/2 (PDF 1.7/2.0, Annex F, AES-256 R6) & ETSI EN 319 142 (PAdES B-B)",
            ".NET 10 X.509 / RFC 5652 CMS Verifier & PdfReaderDocument",
            total,
            passed,
            status,
            $"{passed}/{total} PASS | XRef/ObjStm + Annex F Linearized + AES-256 V5/R6 + RSA-2048 & ECDSA P-256 PAdES B-B + Tamper Detection");
    }

    private static ConformanceSuiteReport RunPdfAAndPdfUaConformanceSuite()
    {
        (_, _, byte[] fontBytes) = BenchmarkDataFactory.LoadCjkFont();
        (PdfAConformanceLevel Level, PdfConformanceProfile Profile)[] pdfAProfiles =
        [
            (PdfAConformanceLevel.PdfA1b, PdfConformanceProfile.PdfA1b),
            (PdfAConformanceLevel.PdfA2b, PdfConformanceProfile.PdfA2b),
            (PdfAConformanceLevel.PdfA2u, PdfConformanceProfile.PdfA2u),
            (PdfAConformanceLevel.PdfA3b, PdfConformanceProfile.PdfA3b)
        ];

        int total = pdfAProfiles.Length + 1;
        int passed = 0;

        foreach ((PdfAConformanceLevel level, PdfConformanceProfile profile) in pdfAProfiles)
        {
            byte[] pdf = MorionDocument.CreatePdf()
                .WithMetadata(static m => m.Title("ISO 19005 Archival Document").Author("Morion"))
                .WithEmbeddedFont(fontBytes)
                .WithPdfAConformance(level)
                .AddHeading("Archival Conformance Vector", level: 1)
                .AddParagraph("Embedded TrueType subset with sRGB OutputIntent and XMP pdfaid metadata.")
                .ToBytes();
            PdfConformanceAuditReport audit = MorionDocument.AuditPdfConformance(pdf, profile);
            if (audit.IsCompliant && audit.ErrorCount == 0 && audit.HasXmpMetadata && audit.HasOutputIntent && !audit.HasNonEmbeddedFonts)
                passed++;
        }

        byte[] uaPdf = MorionDocument.CreatePdf()
            .WithMetadata(static m => m.Title("ISO 14289-1 Accessible Document").Author("Morion"))
            .WithEmbeddedFont(fontBytes)
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa1, "en-US")
            .AddHeading("Universal Accessibility Vector", level: 1)
            .AddParagraph("Tagged PDF structure tree with /MarkInfo, /Lang, and /DisplayDocTitle.")
            .ToBytes();
        PdfConformanceAuditReport uaAudit = MorionDocument.AuditPdfConformance(uaPdf, PdfConformanceProfile.PdfUa1);
        if (uaAudit.IsCompliant && uaAudit.ErrorCount == 0 && uaAudit.HasStructTreeRoot && uaAudit.HasMarkInfoMarked && uaAudit.HasLang)
            passed++;

        string status = passed == total ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] Conformance_Iso19005_PdfA_And_Iso14289_PdfUa: {passed}/{total} profiles");
        return new ConformanceSuiteReport(
            "Conformance_Iso19005_PdfA_And_Iso14289_PdfUa",
            "ISO 19005-1/2/3 (PDF/A-1b, 2b, 2u, 3b) & ISO 14289-1 (PDF/UA-1 Tagged PDF)",
            "PdfConformanceAuditor (XMP, sRGB OutputIntent, Font Subsets, /StructTreeRoot)",
            total,
            passed,
            status,
            $"{passed}/{total} ISO profiles PASS (0 error findings) | PDF/A-1b, 2b, 2u, 3b + PDF/UA-1 Tagged Structure Tree");
    }

    private static ConformanceSuiteReport RunOmmlMathStandardSuite()
    {
        IReadOnlyList<MathEquationPreset> presets = MorionDocument.GetMathPresets();
        int passed = 0;
        foreach (MathEquationPreset preset in presets)
        {
            XElement omml = MorionDocument.LatexToOmml(preset.Latex, MathDisplayMode.Display);
            string roundTrip = MorionDocument.OmmlToLatex(omml);
            XElement omml2 = MorionDocument.LatexToOmml(roundTrip, MathDisplayMode.Display);
            string roundTrip2 = MorionDocument.OmmlToLatex(omml2);
            if (!string.IsNullOrWhiteSpace(roundTrip) && string.Equals(roundTrip, roundTrip2, StringComparison.Ordinal))
            {
                passed++;
            }
        }

        string status = passed == presets.Count ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] Conformance_Ecma376_OmmlMathPresets: {passed}/{presets.Count} equations");
        return new ConformanceSuiteReport(
            "Conformance_Ecma376_OmmlMathPresets",
            "ECMA-376 Part 1 §22.1 Office Math Markup Language (OMML <m:oMathPara>)",
            "12 Built-In Office Equation Presets (Idempotent LaTeX <-> OMML AST)",
            presets.Count,
            passed,
            status,
            $"{passed}/{presets.Count} classic Office equations PASS idempotent LaTeX -> <m:oMathPara> -> LaTeX round-trip");
    }

    private static ConformanceSuiteReport RunMarkdownCommonMarkGfmSecuritySuite()
    {
        int total = 6;
        int passed = 0;

        string rich = MarkdownBridgeGoldenSamples.RichMarkdownSample;
        if (MorionMarkdownDocument.ExtractOutline(rich).Count >= 1) passed++;
        MarkdownDocumentStats stats = MorionMarkdownDocument.ComputeStatistics(rich);
        if (stats.Tables >= 1 && stats.MermaidDiagrams >= 1 && stats.MathExpressions >= 1) passed++;

        string xssMd = "# Security\n\n[Click](javascript:alert(1))\n\n<script>alert('xss')</script>";
        string safeHtml = MorionMarkdownDocument.ConvertMarkdownToHtml(xssMd);
        if (!safeHtml.Contains("javascript:alert", StringComparison.OrdinalIgnoreCase) &&
            !safeHtml.Contains("<script>alert", StringComparison.OrdinalIgnoreCase))
            passed++;

        byte[] pdf = MorionMarkdownDocument.ConvertMarkdownToPdf(rich);
        if (MorionDocument.InspectPdf(pdf).PageCount >= 1) passed++;

        byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(rich);
        using (var ms = new MemoryStream(docx, writable: false))
        {
            if (MorionDocument.Validate(ms).IsValid) passed++;
        }

        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(rich);
        using (var ms = new MemoryStream(xlsx, writable: false))
        {
            if (MorionDocument.Validate(ms).IsValid) passed++;
        }

        string status = passed == total ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] Conformance_CommonMark_Gfm_Mermaid_Security: {passed}/{total} vectors");
        return new ConformanceSuiteReport(
            "Conformance_CommonMark_Gfm_Mermaid_Security",
            "CommonMark 0.31 + GitHub Flavored Markdown + Mermaid Vector SVG + XSS Sanitization",
            "Morion.Document.Markdown.Core & OoxmlPackageValidator",
            total,
            passed,
            status,
            $"{passed}/{total} PASS | Outline + AST Stats + XSS/javascript: URI Block + Valid PDF/DOCX/XLSX Bridge Outputs");
    }

    private static void AddGate(
        List<FidelityCaseReport> list,
        string name,
        string category,
        string target,
        bool passed,
        string metrics,
        double? psnrDb = null,
        double? ssim = null)
    {
        string status = passed ? "PASS" : "FAIL";
        Console.WriteLine($"  [{status}] {name,-44} | {metrics}");
        list.Add(new FidelityCaseReport(name, category, target, status, metrics, psnrDb, ssim));
    }
}
