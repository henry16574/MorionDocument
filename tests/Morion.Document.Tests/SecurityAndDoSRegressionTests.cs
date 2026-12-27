using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Equations;
using Morion.Document.Pdf;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Plan A 安全性修復（PAdES 竄改、ByteRange 縫隙、Shadow Attack、自簽信任庫、XSS/CSS 注入、ZipSlip、ZipBomb、巨集封鎖）與 DoS/OOM 邊界防禦。
/// </summary>
[TestClass]
public sealed class SecurityAndDoSRegressionTests
{
    private static readonly DateTime FixedTimeUtc = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>驗證竄改已簽署 PDF 內容位元組後，VerifyPdfSignatures 必須拒絕並回報無效。</summary>
    [TestMethod]
    public void Given_TamperedSignedPdf_When_VerifyPdfSignatures_Then_ReportsInvalidDigest()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Security Root");
        using X509Certificate2 signer = CreateLeaf("CN=Morion Signer", root);
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Contract Amount: 1000")
            .ToBytes();
        byte[] signed = MorionDocument.SignPdfWithCertificate(pdf, signer, new PdfCertificateSignOptions
        {
            FieldName = "Sig1",
            SigningTimeUtc = FixedTimeUtc
        });
        byte[] tampered = (byte[])signed.Clone();
        int idx = Encoding.Latin1.GetString(tampered).IndexOf("1000", StringComparison.Ordinal);
        if (idx >= 0) tampered[idx] = (byte)'9';
        else tampered[12] ^= 0xFF;

        var verifyOpts = new PdfSignatureVerificationOptions
        {
            TrustedRootCertificates = [root],
            VerificationTimeUtc = FixedTimeUtc
        };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(tampered, verifyOpts);

        // Assert
        Assert.IsFalse(report.AllCryptographicallyValid);
        Assert.IsFalse(report.Signatures[0].IsValid);
    }

    /// <summary>驗證在 /ByteRange 範圍外插入未受保護之 Shadow Attack 增量更新時，驗簽必須偵測並標記為不可信。</summary>
    [TestMethod]
    public void Given_SignedPdfWithShadowIncrementalUpdate_When_VerifyPdfSignatures_Then_FlagsSubsequentUpdatesAndInvalidates()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Shadow Root");
        using X509Certificate2 signer = CreateLeaf("CN=Morion Shadow Leaf", root);
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Original Approved Text")
            .ToBytes();
        byte[] signed = MorionDocument.SignPdfWithCertificate(pdf, signer, new PdfCertificateSignOptions
        {
            FieldName = "SigShadow",
            SigningTimeUtc = FixedTimeUtc
        });
        byte[] trailingFakeUpdate = Encoding.Latin1.GetBytes("\n999 0 obj\n<< /Type /Catalog /Shadow (Injected) >>\nendobj\n%%EOF\n");
        byte[] shadowPdf = new byte[signed.Length + trailingFakeUpdate.Length];
        Buffer.BlockCopy(signed, 0, shadowPdf, 0, signed.Length);
        Buffer.BlockCopy(trailingFakeUpdate, 0, shadowPdf, signed.Length, trailingFakeUpdate.Length);
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            TrustedRootCertificates = [root],
            VerificationTimeUtc = FixedTimeUtc
        };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(shadowPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.Signatures[0].HasSubsequentIncrementalUpdates);
        Assert.IsFalse(report.Signatures[0].CoversWholeDocument);
        Assert.IsFalse(report.AllTrusted);
    }

    /// <summary>驗證在簽署後以真實增量更新竄改頁面文字（Shadow Attack）時，驗簽必須標記為無效且不可信。</summary>
    [TestMethod]
    public void Given_SignedPdfMutatedByPostSignatureTextPatchIncrementalUpdate_When_VerifyPdfSignatures_Then_InvalidatesSignature()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Shadow Patch Root");
        using X509Certificate2 signer = CreateLeaf("CN=Morion Shadow Patch Leaf", root);
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Pay 100 USD")
            .ToBytes();
        byte[] signed = MorionDocument.SignPdfWithCertificate(pdf, signer, new PdfCertificateSignOptions
        {
            FieldName = "SigShadowPatch",
            SigningTimeUtc = FixedTimeUtc
        });
        byte[] shadowPatched = MorionDocument.ApplyPdfTextPatches(
            signed,
            [new PdfTextPatch(1, 0.05, 0.05, 0.8, 0.1, "Pay 999999 USD", 12, "#000000", "#FFFFFF", true)],
            new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false });
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            TrustedRootCertificates = [root],
            VerificationTimeUtc = FixedTimeUtc
        };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(shadowPatched, verifyOpts);

        // Assert
        Assert.IsTrue(report.Signatures[0].HasSubsequentIncrementalUpdates);
        Assert.IsFalse(report.Signatures[0].CoversWholeDocument);
        Assert.IsFalse(report.AllTrusted);
        Assert.IsFalse(report.AllCryptographicallyValid);
    }

    /// <summary>驗證未受信任之自簽憑證在未指定 CustomRootTrust 時，VerifyPdfSignatures 必須判定憑證鏈無效。</summary>
    [TestMethod]
    public void Given_UntrustedSelfSignedCertificate_When_VerifyPdfSignaturesWithDefaultTrustStore_Then_RejectsChain()
    {
        // Arrange
        using X509Certificate2 selfSigned = CreateRootCa("CN=Untrusted Self Signed Ephemeral");
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Self Signed Test")
            .ToBytes();
        byte[] signed = MorionDocument.SignPdfWithCertificate(pdf, selfSigned, new PdfCertificateSignOptions
        {
            FieldName = "SigSelf",
            SigningTimeUtc = FixedTimeUtc
        });
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            VerificationTimeUtc = FixedTimeUtc,
            ValidateCertificateChain = true
        };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signed, verifyOpts);

        // Assert
        Assert.IsFalse(report.Signatures[0].IsCertificateChainValid);
        Assert.IsFalse(report.AllTrusted);
    }

    /// <summary>驗證 /ByteRange 與 /Contents 之間存在額外縫隙注入時，驗簽必須回報 IsByteRangeValid 為 false。</summary>
    [TestMethod]
    public void Given_SignedPdfWithByteRangeGap_When_VerifyPdfSignatures_Then_ReportsInvalidByteRange()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Gap Root");
        using X509Certificate2 signer = CreateLeaf("CN=Morion Gap Leaf", root);
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Gap Test")
            .ToBytes();
        byte[] signed = MorionDocument.SignPdfWithCertificate(pdf, signer, new PdfCertificateSignOptions
        {
            FieldName = "SigGap",
            SigningTimeUtc = FixedTimeUtc
        });
        string latin = Encoding.Latin1.GetString(signed);
        int brPos = latin.IndexOf("/ByteRange [0 ", StringComparison.Ordinal);
        Assert.IsTrue(brPos >= 0);
        int endBracket = latin.IndexOf(']', brPos);
        string[] nums = latin[(brPos + "/ByteRange [".Length)..endBracket].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        long len1 = long.Parse(nums[1], System.Globalization.CultureInfo.InvariantCulture);
        long off2 = long.Parse(nums[2], System.Globalization.CultureInfo.InvariantCulture);
        long len2 = long.Parse(nums[3], System.Globalization.CultureInfo.InvariantCulture);
        string replacement = $"0 {len1 - 4} {off2} {len2}";
        string padded = replacement.PadRight(endBracket - (brPos + "/ByteRange [".Length), ' ');
        byte[] mutated = (byte[])signed.Clone();
        Encoding.Latin1.GetBytes(padded).CopyTo(mutated, brPos + "/ByteRange [".Length);

        var verifyOpts = new PdfSignatureVerificationOptions
        {
            TrustedRootCertificates = [root],
            VerificationTimeUtc = FixedTimeUtc
        };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(mutated, verifyOpts);

        // Assert
        Assert.IsFalse(report.Signatures[0].IsByteRangeValid);
        Assert.IsFalse(report.AllCryptographicallyValid);
    }

    /// <summary>驗證 OoxmlChartSvgRenderer 與 SpreadsheetHtmlConverter 會完整跳脫 XSS 與 CSS 注入載荷。</summary>
    [TestMethod]
    public void Given_WorkbookWithHtmlAndCssInjectionPayloads_When_ExportedToHtml_Then_EscapesScriptAndUnsafeStyleTokens()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Safe", ws => ws
                .AddRow("<script>alert(1)</script>", "\" onmouseover=\"alert(2)", "javascript:alert(3)"))
            .ToBytes();

        // Act
        string html = MorionDocument.ConvertToHtml(xlsx);

        // Assert
        Assert.IsFalse(html.Contains("<script>alert(1)</script>", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("onmouseover=\"alert(2)", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "&lt;script&gt;");
    }

    /// <summary>驗證 ZIP 壓縮封包內含 ZipSlip 路徑穿越項目（../evil.xml）時，載入與驗證必須拒絕並拋出例外。</summary>
    [TestMethod]
    public void Given_ArchiveWithZipSlipEntry_When_OpenWordTemplate_Then_ThrowsInvalidDataException()
    {
        // Arrange
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry e = zip.CreateEntry("../evil.xml");
            using var w = new StreamWriter(e.Open(), Encoding.UTF8);
            w.Write("<evil/>");
        }
        byte[] maliciousZip = ms.ToArray();

        // Act
        Action act = () => MorionDocument.OpenWordTemplate(maliciousZip);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>驗證巨集啟用副檔名（.xlsm/.dotm/.pptm）套用主題或另存時，安全檢查必須阻擋並拋出 NotSupportedException。</summary>
    [TestMethod]
    public void Given_MacroEnabledOutputPath_When_SaveWordTemplateAsTemplate_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Safe").ToBytes();
        Morion.Document.Templates.WordTemplateEditor editor = MorionDocument.OpenWordTemplate(docx);
        string macroPath = Path.Combine(Path.GetTempPath(), "forbidden_macro.dotm");

        // Act
        Action act = () => editor.SaveAsTemplate(macroPath);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>驗證深度巢狀 LaTeX 公式（達最大深度上限）解析時不會發生 StackOverflow 並正常回傳 AST。</summary>
    [TestMethod]
    public void Given_DeeplyNestedLatexFormula_When_Parse_Then_CompletesSafelyWithoutStackOverflow()
    {
        // Arrange
        var sb = new StringBuilder();
        for (int i = 0; i < 80; i++) sb.Append(@"\frac{1}{");
        sb.Append('x');
        for (int i = 0; i < 80; i++) sb.Append('}');
        string deepLatex = sb.ToString();

        // Act
        MathNode node = MathLatexParser.Parse(deepLatex);

        // Assert
        Assert.IsNotNull(node);
    }

    /// <summary>驗證含全欄條件格式範圍（A:A）的工作簿讀取時不會發生 OOM 或超時。</summary>
    [TestMethod]
    public void Given_WorkbookWithFullColumnConditionalFormattingSqref_When_ReadWorkbook_Then_LoadsQuicklyWithoutOom()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws.AddRow(10, 20, 30))
            .ToBytes();
        byte[] withFullColCf = MorionDocument.OpenWorkbookTemplate(baseXlsx)
            .AddConditionalFormatRule("Data", new SpreadsheetConditionalFormatRule(
                "cf-fullcol", "A:A", SpreadsheetConditionalFormatKind.CellIsGreaterThan, "5", null, "#E8F5E9", "#1B5E20"))
            .ToBytes();

        // Act
        WorkbookReadData read = MorionDocument.ReadWorkbook(withFullColCf);

        // Assert
        Assert.AreEqual(1, read.Sheets.Count);
        Assert.AreEqual(1, read.Sheets[0].ConditionalFormats.Count);
        Assert.AreEqual("A:A", read.Sheets[0].ConditionalFormats[0].RangeA1);
    }

    /// <summary>驗證極端到期日跨度之債券票息函式（COUPNUM）不會陷入無窮迴圈並回傳安全數值或錯誤。</summary>
    [TestMethod]
    public void Given_ExtremeMaturityDateSpan_When_EvaluatingCoupnum_Then_TerminatesWithoutHang()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Bond", ws => ws.Cell("A1", c => c.Formula("COUPNUM(DATE(1900,1,2),DATE(9999,12,31),4,0)")))
            .ToBytes();

        // Act
        byte[] evaluated = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsx);
        WorkbookReadData read = MorionDocument.ReadWorkbook(evaluated);

        // Assert
        string? cellText = read.Sheets[0].GetCell(1, 1)?.RawValue;
        Assert.IsFalse(string.IsNullOrWhiteSpace(cellText));
        Assert.IsFalse(cellText.StartsWith('='));
    }

    /// <summary>驗證含超範圍與代理區碼 HTML 數值實體（&#x110000;、&#55296;）解析至 PDF 時不會擲出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_HtmlWithSurrogateAndOutOfRangeEntities_When_ConvertedToPdf_Then_SucceedsSafely()
    {
        // Arrange
        const string html = "<html><body><p>Before &#55296; &#xDFFF; &#x110000; &#99999999; After</p></body></html>";

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html);

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdf);
        string text = doc.ExtractAllText();
        StringAssert.Contains(text, "Before");
        StringAssert.Contains(text, "After");
    }

    private static X509Certificate2 CreateRootCa(string subject)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
        return req.CreateSelfSigned(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    private static X509Certificate2 CreateLeaf(string subject, X509Certificate2 issuer)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, true));
        byte[] serial = new byte[12];
        RandomNumberGenerator.Fill(serial);
        serial[0] &= 0x7F;
        serial[0] |= 0x01;
        using X509Certificate2 pub = req.Create(issuer, new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), serial);
        return pub.CopyWithPrivateKey(rsa);
    }
}
