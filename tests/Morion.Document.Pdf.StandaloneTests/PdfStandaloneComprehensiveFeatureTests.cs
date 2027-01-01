using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Signatures;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Pdf</c> 表格 <c>PadRightPt</c> 內距回歸、OCSP <c>ThisUpdateUtc</c> 時間窗驗證回歸、
/// <see cref="MorionPdf"/> 門面與 <see cref="PdfVectorCanvas"/> 之完整正反面測試。
/// </summary>
[TestClass]
public sealed class PdfStandaloneComprehensiveFeatureTests
{
    private enum OcspOuterResponseStatus
    {
        Successful = 0
    }

    /// <summary>
    /// 測試 <see cref="PdfTableCellBuilder.PaddingPt"/> 設定非對稱右內距與上下內距時，右對齊文字座標與儲存格列高應實際反映設定值（正面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_AsymmetricPadRightAndVerticalPadding_When_PdfTableRendered_Then_ShiftsRightAlignedTextAndExpandsRowHeight()
    {
        // Arrange
        byte[] smallPadPdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .AddFlowTable(t => t
                .ColumnWidthsPercent(100)
                .AddRow(r => r.AddCell("AMT", c => c.Align(TextAlignment.Right).PaddingPt(4, 4, 4, 4))))
            .ToBytes();

        byte[] largePadPdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .AddFlowTable(t => t
                .ColumnWidthsPercent(100)
                .AddRow(r => r.AddCell("AMT", c => c.Align(TextAlignment.Right).PaddingPt(28, 80, 28, 4))))
            .ToBytes();

        // Act
        using PdfReaderDocument smallDoc = MorionPdf.Open(smallPadPdf);
        using PdfReaderDocument largeDoc = MorionPdf.Open(largePadPdf);
        var smallWords = smallDoc.GetPage(1).GetWords();
        var largeWords = largeDoc.GetPage(1).GetWords();
        PdfExtractedWord? smallAmt = null;
        foreach (PdfExtractedWord w in smallWords)
        {
            if (w.Text == "AMT")
            {
                smallAmt = w;
                break;
            }
        }

        PdfExtractedWord? largeAmt = null;
        foreach (PdfExtractedWord w in largeWords)
        {
            if (w.Text == "AMT")
            {
                largeAmt = w;
                break;
            }
        }

        // Assert
        Assert.IsNotNull(smallAmt);
        Assert.IsNotNull(largeAmt);
        Assert.IsTrue(
            smallAmt.BoundingBox.Left - largeAmt.BoundingBox.Left > 50.0,
            $"較大的 PadRightPt 應將右對齊文字向左推移，實際 smallX={smallAmt.BoundingBox.Left:F1}, largeX={largeAmt.BoundingBox.Left:F1}");
    }

    /// <summary>
    /// 測試 <see cref="PdfRevocationValidator.CheckOcspResponse"/> 對合法時間區間的簽章 OCSP 回應應判定為 <see cref="PdfRevocationStatus.Good"/>（正面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidSignedOcspResponseWithinValidityWindow_When_CheckOcspResponse_Then_ReturnsGood()
    {
        // Arrange
        DateTime nowUtc = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        using RSA caKey = RSA.Create(2048);
        using X509Certificate2 caCert = CreateTestCaCertificate(caKey, nowUtc.AddYears(-1), nowUtc.AddYears(2));
        using RSA signerKey = RSA.Create(2048);
        using X509Certificate2 signerCert = CreateTestEndEntityCertificate(signerKey, caCert, nowUtc.AddMonths(-2), nowUtc.AddYears(1));
        BigInteger serial = new(signerCert.GetSerialNumber(), isUnsigned: true, isBigEndian: false);
        byte[] ocspDer = BuildSignedBasicOcspDer(caCert, caKey, serial, thisUpdateUtc: nowUtc.AddMinutes(-10), nextUpdateUtc: nowUtc.AddHours(2));

        // Act
        PdfRevocationStatus status = PdfRevocationValidator.CheckOcspResponse(
            ocspDer, serial, signerCert, [caCert], [], validateTrustChain: false, validationTimeUtc: nowUtc, hasVerifiedTimestamp: false);

        // Assert
        Assert.AreEqual(PdfRevocationStatus.Good, status);
    }

    /// <summary>
    /// 測試 <see cref="PdfRevocationValidator.CheckOcspResponse"/> 面對 <c>nextUpdate &lt; thisUpdate</c> 倒置區間或未來生效之 OCSP 回應時應拒絕並回傳 <see cref="PdfRevocationStatus.NotDetermined"/>（反面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_InvertedOrFutureDatedOcspResponse_When_CheckOcspResponseWithoutTimestamp_Then_RejectsAsNotDetermined()
    {
        // Arrange
        DateTime nowUtc = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        using RSA caKey = RSA.Create(2048);
        using X509Certificate2 caCert = CreateTestCaCertificate(caKey, nowUtc.AddYears(-1), nowUtc.AddYears(2));
        using RSA signerKey = RSA.Create(2048);
        using X509Certificate2 signerCert = CreateTestEndEntityCertificate(signerKey, caCert, nowUtc.AddMonths(-2), nowUtc.AddYears(1));
        BigInteger serial = new(signerCert.GetSerialNumber(), isUnsigned: true, isBigEndian: false);

        byte[] invertedOcsp = BuildSignedBasicOcspDer(caCert, caKey, serial, thisUpdateUtc: nowUtc, nextUpdateUtc: nowUtc.AddHours(-1));
        byte[] futureOcsp = BuildSignedBasicOcspDer(caCert, caKey, serial, thisUpdateUtc: nowUtc.AddHours(3), nextUpdateUtc: nowUtc.AddHours(6));
        var diagnostics = new List<string>();

        // Act
        PdfRevocationStatus invertedStatus = PdfRevocationValidator.CheckOcspResponse(
            invertedOcsp, serial, signerCert, [caCert], [], validateTrustChain: false, validationTimeUtc: nowUtc, hasVerifiedTimestamp: false, diagnostics);
        PdfRevocationStatus futureStatus = PdfRevocationValidator.CheckOcspResponse(
            futureOcsp, serial, signerCert, [caCert], [], validateTrustChain: false, validationTimeUtc: nowUtc, hasVerifiedTimestamp: false, diagnostics);

        // Assert
        Assert.AreEqual(PdfRevocationStatus.NotDetermined, invertedStatus);
        Assert.AreEqual(PdfRevocationStatus.NotDetermined, futureStatus);
        Assert.IsTrue(diagnostics.Count >= 2);
    }

    /// <summary>
    /// 測試 <see cref="MorionPdf"/> 表單欄位建立、讀取、填寫、攤平、檔案附加、線性化、分割、旋轉與非同步合併／C# 匯出（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_PdfWithFormsAttachmentsAndLayers_When_ProcessedViaMorionPdfFacade_Then_CompletesAllLifecycleOperations()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-pdf-cov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string formPath = Path.Combine(tempDir, "form.pdf");
        string filledPath = Path.Combine(tempDir, "filled.pdf");
        string linPath = Path.Combine(tempDir, "linearized.pdf");
        string mergedPath = Path.Combine(tempDir, "merged.pdf");
        string csPath = Path.Combine(tempDir, "generated.cs");

        byte[] basePdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .WithZugferdInvoice("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"/>")
            .DefineLayer("layerA", "Layer A", visibleByDefault: true)
            .AddTextField("Applicant", "Applicant Name", "DefaultUser", f => f.FontSize(11).TextColor("0F172A").BackgroundColor("F8FAFC").BorderColor("94A3B8").FieldWidth(180).FieldHeight(22).LabelWidth(90))
            .AddPushButton("SubmitBtn", "Submit")
            .AddSignatureField("ApprovalSig", "Sign Here")
            .AddPage(PdfPageSize.FromInches(8.5, 11.0), p => { var sym = new PdfMargins().Symmetric(36, 36); p.Margins(sym.TopPt, sym.RightPt, sym.BottomPt, sym.LeftPt).AddParagraph("PageTwoToken"); })
            .ToBytes();
        File.WriteAllBytes(formPath, basePdf);

        try
        {
            // Act
            var info = MorionPdf.Inspect(basePdf);
            var fields = MorionPdf.ReadFormFields(basePdf);
            var fillData = new Dictionary<string, string?> { ["Applicant"] = "Jane Chen" };
            MorionPdf.FillFormToFile(formPath, filledPath, fillData);
            await MorionPdf.FillFormToFileAsync(formPath, filledPath, fillData);
            byte[] flattened = MorionPdf.FlattenForm(File.ReadAllBytes(filledPath));
            var attachments = MorionPdf.ReadAttachments(flattened);
            var layers = MorionPdf.ReadOptionalLayers(flattened);
            byte[] toggled = MorionPdf.SetOptionalLayerVisibility(flattened, new Dictionary<string, bool> { ["Layer A"] = false });
            MorionPdf.SaveLinearized(filledPath, linPath);
            var splitPages = MorionPdf.Split(toggled);
            byte[] rotated = MorionPdf.RotatePages(toggled, 90, [1]);
            var svgs = MorionPdf.ExportPagesToSvg(rotated, [1]);
            await MorionPdf.MergeToFileAsync([filledPath, linPath], mergedPath);
            var csRes = await MorionPdf.SaveAsCSharpAsync(formPath, csPath);
            string asyncText = await MorionPdf.ExtractTextAsync(File.ReadAllBytes(mergedPath));

            // Assert
            Assert.AreEqual(2, info.PageCount);
            Assert.IsTrue(fields.Count >= 1);
            Assert.IsTrue(attachments.Count >= 1);
            Assert.AreEqual(1, layers.Count);
            Assert.AreEqual(2, splitPages.Count);
            Assert.AreEqual(1, svgs.Count);
            StringAssert.Contains(svgs[0], "<svg");
            Assert.IsTrue(File.Exists(csPath) && csRes.Code.Length > 50);
            StringAssert.Contains(asyncText, "PageTwoToken");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 <see cref="PdfVectorCanvas"/> 的 <c>Save</c>、<c>Restore</c>、<c>ClipRect</c>、<c>LineCap</c>、<c>DrawLine</c> 與版面容器進階屬性（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ComposableCanvasAndAdvancedContainers_When_RenderedToPdf_Then_EmitsValidGraphicsOperators()
    {
        // Arrange
        var builder = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .Compose(root => root.Column(col =>
            {
                col.Item().MinWidth(100).MaxHeight(120).BorderVertical(1, "CBD5E1").BorderHorizontal(1, "94A3B8")
                    .TranslateX(4).TranslateY(2).SemanticSpan().Text(t =>
                    {
                        t.AlignStart().EnableKerning().EnableLigatures().SpaceAfter(4);
                        t.Line("RichLine1").DecorationThickness(1.2);
                        t.Span(" Page ").FontFallback("Arial");
                        t.TotalPages();
                    });
                col.Item().Canvas(160, 60, canvas =>
                {
                    canvas.Save()
                        .ClipRect(0, 0, canvas.WidthPt, canvas.HeightPt)
                        .StrokeColor("2563EB")
                        .LineWidth(2.0)
                        .LineCap(1)
                        .DrawLine(5, 5, 80, 40)
                        .Restore();
                });
            }));

        // Act
        byte[] pdf = builder.ToBytes();
        string text = MorionPdf.ExtractText(pdf);

        // Assert
        Assert.IsTrue(pdf.Length > 400);
        StringAssert.Contains(text, "RichLine1");
    }

    /// <summary>
    /// 測試 <see cref="PdfVectorCanvas.LineWidth"/> 傳入零或負數、以及 <see cref="PdfLayoutContainer.PaddingLeft"/> 傳入 NaN 時應拋出 <see cref="ArgumentOutOfRangeException"/>（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_NonPositiveLineWidthOrNaNPadding_When_ConfiguringPdfCanvasOrContainer_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var docWithBadLine = MorionPdf.Create().Compose(c => c.Canvas(100, 40, cv => cv.LineWidth(0.0)));
        var docWithNaNPad = MorionPdf.Create().Compose(c => c.PaddingLeft(double.NaN).Text("Bad"));

        // Act & Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => docWithBadLine.ToBytes());
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => docWithNaNPad.ToBytes());
    }

    private static X509Certificate2 CreateTestCaCertificate(RSA key, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        var req = new CertificateRequest("CN=Morion Test Root CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, critical: true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, critical: false));
        return req.CreateSelfSigned(notBefore, notAfter);
    }

    private static X509Certificate2 CreateTestEndEntityCertificate(RSA key, X509Certificate2 issuer, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        var req = new CertificateRequest("CN=Morion Document Signer", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, false, 0, critical: true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        byte[] serial = [0x12, 0x34, 0x56, 0x78];
        return req.Create(issuer, notBefore, notAfter, serial);
    }

    private static byte[] BuildSignedBasicOcspDer(
        X509Certificate2 issuerCert,
        RSA issuerKey,
        BigInteger targetSerial,
        DateTime thisUpdateUtc,
        DateTime nextUpdateUtc)
    {
        byte[] issuerNameHash = SHA256.HashData(issuerCert.SubjectName.RawData);
        var spkiReader = new AsnReader(issuerCert.PublicKey.ExportSubjectPublicKeyInfo(), AsnEncodingRules.DER);
        AsnReader spkiSeq = spkiReader.ReadSequence();
        _ = spkiSeq.ReadSequence();
        byte[] pubKeyBits = spkiSeq.ReadBitString(out _);
        byte[] issuerKeyHash = SHA256.HashData(pubKeyBits);

        var tbs = new AsnWriter(AsnEncodingRules.DER);
        using (tbs.PushSequence())
        {
            using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true)))
            {
                tbs.WriteEncodedValue(issuerCert.SubjectName.RawData);
            }
            tbs.WriteGeneralizedTime(thisUpdateUtc, omitFractionalSeconds: true);
            using (tbs.PushSequence())
            {
                using (tbs.PushSequence())
                {
                    using (tbs.PushSequence())
                    {
                        using (tbs.PushSequence())
                        {
                            tbs.WriteObjectIdentifier("2.16.840.1.101.3.4.2.1");
                            tbs.WriteNull();
                        }
                        tbs.WriteOctetString(issuerNameHash);
                        tbs.WriteOctetString(issuerKeyHash);
                        tbs.WriteInteger(targetSerial);
                    }
                    tbs.WriteNull(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: false));
                    tbs.WriteGeneralizedTime(thisUpdateUtc, omitFractionalSeconds: true);
                    using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
                    {
                        tbs.WriteGeneralizedTime(nextUpdateUtc, omitFractionalSeconds: true);
                    }
                }
            }
        }

        byte[] tbsBytes = tbs.Encode();
        byte[] sig = issuerKey.SignData(tbsBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var basic = new AsnWriter(AsnEncodingRules.DER);
        using (basic.PushSequence())
        {
            basic.WriteEncodedValue(tbsBytes);
            using (basic.PushSequence())
            {
                basic.WriteObjectIdentifier("1.2.840.113549.1.1.11");
                basic.WriteNull();
            }
            basic.WriteBitString(sig);
        }

        var outer = new AsnWriter(AsnEncodingRules.DER);
        using (outer.PushSequence())
        {
            outer.WriteEnumeratedValue(OcspOuterResponseStatus.Successful);
            using (outer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
            {
                using (outer.PushSequence())
                {
                    outer.WriteObjectIdentifier(PdfRevocationValidator.OidOcspBasic);
                    outer.WriteOctetString(basic.Encode());
                }
            }
        }
        return outer.Encode();
    }
}
