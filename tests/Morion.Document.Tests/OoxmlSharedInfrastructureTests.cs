using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class OoxmlSharedInfrastructureTests
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Dcterms = "http://purl.org/dc/terms/";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private static readonly string[] ExpectedPids = ["2", "3", "4", "5", "6"];
    private static readonly string[] Quarters = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly string[] Dates = ["2026-01-01", "2026-02-01", "2026-03-01", "2026-04-01"];
    private static readonly double[] Revenue = [120.0, 150.0, 180.0, 210.0];
    private static readonly double[] MarginPct = [18.5, 21.0, 22.5, 25.0];
    private static readonly double[] ScatterX = [1.0, 2.5, 4.0, 6.0];
    private static readonly double[] ScatterY = [10.0, 24.5, 38.0, 61.0];
    private static readonly double[] BubbleSizes = [12.0, 25.0, 40.0, 18.0];
    private static readonly double[] StockOpen = [100.0, 108.0, 105.0, 112.0];
    private static readonly double[] StockHigh = [112.0, 115.0, 118.0, 125.0];
    private static readonly double[] StockLow = [96.0, 101.0, 102.0, 109.0];
    private static readonly double[] StockClose = [108.0, 105.0, 112.0, 121.0];
    private static readonly byte[] FixedSalt16 =
        [0x10, 0x21, 0x32, 0x43, 0x54, 0x65, 0x76, 0x87, 0x98, 0xA9, 0xBA, 0xCB, 0xDC, 0xED, 0xFE, 0x0F];

    #region Custom & Extended Properties + Lossless Core Patching

    /// <summary>測試五種自訂屬性型別序列化與反序列化往返無損，且嵌入 Word 封裝可通過 Office 2021 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_AllFiveCustomPropertyTypes_When_WritingAndReadingCustomProperties_Then_RoundTripsLosslesslyAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        var reviewDate = new DateTime(2026, 6, 15, 14, 30, 0, DateTimeKind.Utc);
        DocumentMetadata metadata = new DocumentMetadata()
            .AddCustomProperty("Department", "Engineering")
            .AddCustomProperty("BuildNumber", 4021)
            .AddCustomProperty("TargetScore", 98.75)
            .AddCustomProperty("Approved", true)
            .AddCustomProperty("ReviewedAt", reviewDate);
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Custom Props").ToBytes();

        // Act
        XDocument customXml = OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml(metadata.CustomProperties);
        IReadOnlyList<DocumentCustomProperty> fromBytes = OoxmlCustomPropertiesCodec.ReadCustomProperties(SerializeXmlBytes(customXml));
        IReadOnlyList<DocumentCustomProperty> fromDoc = OoxmlCustomPropertiesCodec.ReadCustomProperties(customXml);
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");
        pkg.XmlParts[OoxmlCustomPropertiesCodec.CustomPropertiesPartPath] = customXml;
        pkg.SetOverrideContentType(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath, OoxmlCustomPropertiesCodec.CustomPropertiesContentType);
        pkg.AddRelationship(string.Empty, OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType, OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pkg.ToBytes(), OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(5, fromBytes.Count);
        Assert.AreEqual(5, fromDoc.Count);
        CollectionAssert.AreEqual(metadata.CustomProperties.ToList(), fromBytes.ToList());
        CollectionAssert.AreEqual(ExpectedPids, customXml.Root!.Elements().Select(e => (string?)e.Attribute("pid")).ToList());
        Assert.IsTrue(customXml.Root.Elements().All(e =>
            string.Equals((string?)e.Attribute("fmtid"), OoxmlCustomPropertiesCodec.CustomPropertyFormatId, StringComparison.Ordinal)));
    }

    /// <summary>測試建立非有限浮點數（NaN）自訂屬性時應拒絕並拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_NonFiniteDoubleCustomProperty_When_Constructing_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        double invalidValue = double.NaN;

        // Act
        Action act = () => _ = new DocumentCustomProperty("Ratio", invalidValue);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試延伸應用程式屬性（Company、Manager、Template、HyperlinkBase、DocSecurity）寫入 app.xml 與讀回皆一致並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_ExtendedAppProperties_When_WritingAndReadingAppXml_Then_RoundTripsAllFieldsAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        DocumentMetadata metadata = new DocumentMetadata()
            .WithApplication("Morion Suite")
            .WithAppVersion("2.5.0")
            .WithCompany("Contoso Labs")
            .WithManager("Ada Lovelace")
            .WithTemplate("Corporate.dotx")
            .WithHyperlinkBase("https://docs.contoso.example/")
            .WithDocSecurity(4);
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Extended Props").ToBytes();

        // Act
        XDocument appXml = OoxmlCustomPropertiesCodec.WriteExtendedPropertiesXml(metadata);
        DocumentExtendedProperties read = OoxmlCustomPropertiesCodec.ReadExtendedProperties(appXml);
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");
        pkg.XmlParts[OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath] = appXml;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pkg.ToBytes(), OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Morion Suite", read.Application);
        Assert.AreEqual("2.5.0", read.AppVersion);
        Assert.AreEqual("Contoso Labs", read.Company);
        Assert.AreEqual("Ada Lovelace", read.Manager);
        Assert.AreEqual("Corporate.dotx", read.Template);
        Assert.AreEqual("https://docs.contoso.example/", read.HyperlinkBase);
        Assert.AreEqual(4, read.DocSecurity);
    }

    /// <summary>測試 PatchCorePropertiesLosslessly 僅更新明確指定的欄位，完整保留既有核心中繼資料與未知元素。</summary>
    [TestMethod]
    public void Given_RichCoreXmlWithUnknownElement_When_PatchingLosslessly_Then_UpdatesOnlyExplicitFieldsAndPreservesAllOthers()
    {
        // Arrange
        XNamespace customNs = "https://contoso.example/custom-meta";
        var existingCore = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(Cp + "coreProperties",
                new XAttribute(XNamespace.Xmlns + "cp", Cp.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "dc", Dc.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "dcterms", Dcterms.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "xsi", Xsi.NamespaceName),
                new XElement(Dc + "title", "Original Title"),
                new XElement(Dc + "creator", "Original Creator"),
                new XElement(Cp + "lastModifiedBy", "Previous Reviewer"),
                new XElement(Cp + "revision", "12"),
                new XElement(Cp + "lastPrinted", "2025-11-10T09:15:00Z"),
                new XElement(Cp + "contentStatus", "Final"),
                new XElement(Cp + "version", "3.2"),
                new XElement(Dc + "language", "zh-TW"),
                new XElement(Dc + "identifier", "DOC-2026-0099"),
                new XElement(Dcterms + "created", new XAttribute(Xsi + "type", "dcterms:W3CDTF"), "2025-01-05T08:00:00Z"),
                new XElement(Dcterms + "modified", new XAttribute(Xsi + "type", "dcterms:W3CDTF"), "2025-12-01T16:00:00Z"),
                new XElement(customNs + "workflowTicket", "JIRA-7788")));
        DocumentMetadata updates = new DocumentMetadata().Title("Patched Title").Keywords("ooxml, lossless");

        // Act
        OoxmlCustomPropertiesCodec.PatchCorePropertiesLosslessly(existingCore, updates);

        // Assert
        XElement root = existingCore.Root!;
        Assert.AreEqual("Patched Title", root.Element(Dc + "title")?.Value);
        Assert.AreEqual("ooxml, lossless", root.Element(Cp + "keywords")?.Value);
        Assert.AreEqual("Original Creator", root.Element(Dc + "creator")?.Value);
        Assert.AreEqual("Previous Reviewer", root.Element(Cp + "lastModifiedBy")?.Value);
        Assert.AreEqual("12", root.Element(Cp + "revision")?.Value);
        Assert.AreEqual("2025-11-10T09:15:00Z", root.Element(Cp + "lastPrinted")?.Value);
        Assert.AreEqual("Final", root.Element(Cp + "contentStatus")?.Value);
        Assert.AreEqual("3.2", root.Element(Cp + "version")?.Value);
        Assert.AreEqual("zh-TW", root.Element(Dc + "language")?.Value);
        Assert.AreEqual("DOC-2026-0099", root.Element(Dc + "identifier")?.Value);
        Assert.AreEqual("2025-01-05T08:00:00Z", root.Element(Dcterms + "created")?.Value);
        Assert.AreEqual("2025-12-01T16:00:00Z", root.Element(Dcterms + "modified")?.Value);
        Assert.AreEqual("JIRA-7788", root.Element(customNs + "workflowTicket")?.Value);
    }

    /// <summary>測試無損修補標準核心屬性後寫回 Word 封裝應通過 Office 2021 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_StandardCoreXml_When_PatchingTitleAndModifiedUtcInPackage_Then_ValidatesWithOpenXmlSdkZeroErrors()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Core Patch").ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(docx, "word/document.xml");
        XDocument coreDoc = pkg.GetRequiredXml("docProps/core.xml");
        DocumentMetadata updates = new DocumentMetadata()
            .Title("Audited Report").LastModifiedBy("Release Bot").Revision("4").Language("en-US")
            .ModifiedUtc(OoxmlTestFixtures.FixedUtc);

        // Act
        OoxmlCustomPropertiesCodec.PatchCorePropertiesLosslessly(coreDoc, updates);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pkg.ToBytes(), OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Audited Report", coreDoc.Root!.Element(Dc + "title")?.Value);
        Assert.AreEqual("Release Bot", coreDoc.Root!.Element(Cp + "lastModifiedBy")?.Value);
    }

    /// <summary>測試對缺少根節點之空 core.xml 執行無損修補時應拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_CoreXmlWithoutRoot_When_PatchingLosslessly_Then_ThrowsInvalidDataException()
    {
        // Arrange
        var emptyDoc = new XDocument();
        DocumentMetadata updates = new DocumentMetadata().Title("Test");

        // Act
        Action act = () => OoxmlCustomPropertiesCodec.PatchCorePropertiesLosslessly(emptyDoc, updates);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    #endregion

    #region ECMA-376 Protection Password Hashing

    /// <summary>測試預設 SHA-512 密碼保護雜湊應使用 spinCount=100000、16 位元組隨機鹽值與 64 位元組雜湊，並通過正確密碼驗證。</summary>
    [TestMethod]
    public void Given_PasswordWithDefaultParameters_When_ComputingAndVerifyingSha512Hash_Then_ReturnsTrueWithExpectedMetadata()
    {
        // Arrange
        const string password = "Morion!Protect#2026";

        // Act
        OoxmlProtectionHash computed = OoxmlProtectionCrypto.ComputePasswordHash(password);
        bool verified = OoxmlProtectionCrypto.VerifyPasswordHash(password, computed);

        // Assert
        Assert.IsTrue(verified);
        Assert.AreEqual("SHA-512", computed.AlgorithmName);
        Assert.AreEqual(100_000, computed.SpinCount);
        Assert.AreEqual(14, computed.WordCryptAlgorithmSid);
        Assert.AreEqual(16, Convert.FromBase64String(computed.SaltValue).Length);
        Assert.AreEqual(64, Convert.FromBase64String(computed.HashValue).Length);
    }

    /// <summary>測試驗證錯誤密碼時 VerifyPasswordHash 應回傳 false。</summary>
    [TestMethod]
    public void Given_WrongPassword_When_VerifyingProtectionHash_Then_ReturnsFalse()
    {
        // Arrange
        OoxmlProtectionHash expected = OoxmlProtectionCrypto.ComputePasswordHash("CorrectPass", spinCount: 256);

        // Act
        bool verified = OoxmlProtectionCrypto.VerifyPasswordHash("WrongPass", expected);

        // Assert
        Assert.IsFalse(verified);
    }

    /// <summary>測試指定固定鹽值與疊代次數時，ComputePasswordHash 應精確符合 ECMA-376 H_0=SHA512(salt||UTF16LE(pw)) 與 H_{i+1}=SHA512(H_i||LE32(i)) 規格。</summary>
    [TestMethod]
    public void Given_FixedSaltAndSpinCount_When_ComputingSha512Hash_Then_MatchesExactEcma376IterationFormula()
    {
        // Arrange
        const string password = "Abc";
        const int spinCount = 3;
        byte[] pwBytes = Encoding.Unicode.GetBytes(password);
        byte[] initial = new byte[FixedSalt16.Length + pwBytes.Length];
        FixedSalt16.CopyTo(initial, 0);
        pwBytes.CopyTo(initial, FixedSalt16.Length);
        byte[] current = SHA512.HashData(initial);
        byte[] step = new byte[current.Length + 4];
        for (uint i = 0; i < spinCount; i++)
        {
            current.CopyTo(step, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(step.AsSpan(current.Length, 4), i);
            current = SHA512.HashData(step);
        }

        string expectedBase64 = Convert.ToBase64String(current);

        // Act
        OoxmlProtectionHash actual = OoxmlProtectionCrypto.ComputePasswordHash(password, spinCount, FixedSalt16, "SHA-512");

        // Assert
        Assert.AreEqual(expectedBase64, actual.HashValue);
        Assert.AreEqual(Convert.ToBase64String(FixedSalt16), actual.SaltValue);
        Assert.IsTrue(OoxmlProtectionCrypto.VerifyPasswordHash(password, actual));
    }

    /// <summary>測試 SHA-256 與 SHA-384 演算法分支皆應產生對應雜湊長度、Word SID 並通過驗證。</summary>
    [TestMethod]
    [DataRow("SHA-256", 32, 12)]
    [DataRow("SHA-384", 48, 13)]
    public void Given_Sha256OrSha384Algorithm_When_ComputingAndVerifyingHash_Then_ProducesExpectedLengthAndSid(
        string algorithmName, int expectedByteLength, int expectedSid)
    {
        // Arrange
        const string password = "SheetPassword";

        // Act
        OoxmlProtectionHash hash = OoxmlProtectionCrypto.ComputePasswordHash(password, spinCount: 32, FixedSalt16, algorithmName);
        bool verified = OoxmlProtectionCrypto.VerifyPasswordHash(password, hash);

        // Assert
        Assert.IsTrue(verified);
        Assert.AreEqual(expectedByteLength, Convert.FromBase64String(hash.HashValue).Length);
        Assert.AreEqual(expectedSid, hash.WordCryptAlgorithmSid);
    }

    /// <summary>測試傳入不支援之雜湊演算法名稱時應拋出 NotSupportedException。</summary>
    [TestMethod]
    public void Given_UnsupportedAlgorithmName_When_ComputingPasswordHash_Then_ThrowsNotSupportedException()
    {
        // Arrange
        const string badAlgo = "MD5";

        // Act
        Action act = () => _ = OoxmlProtectionCrypto.ComputePasswordHash("secret", spinCount: 10, FixedSalt16, badAlgo);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>測試傳入負數 spinCount 時應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_NegativeSpinCount_When_ComputingPasswordHash_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        const int invalidSpin = -1;

        // Act
        Action act = () => _ = OoxmlProtectionCrypto.ComputePasswordHash("secret", spinCount: invalidSpin);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試舊版 16 位元 XOR 密碼驗證器針對標準測試向量 password 應精確輸出 83AF。</summary>
    [TestMethod]
    public void Given_StandardPasswordVector_When_ComputingLegacyXorHash_Then_Returns83AF()
    {
        // Arrange
        const string password = "password";

        // Act
        string xorHex = OoxmlProtectionCrypto.ComputeLegacyXorHash(password);

        // Assert
        Assert.AreEqual("83AF", xorHex);
    }

    #endregion

    #region TemplatePackage Dirty-Tracking & Byte-Preserving Round-Trip

    /// <summary>測試 TemplatePackage 僅修改單一 XML 部件時，未修改部件（含註解、縮排與自訂時間戳記）應以原始位元組逐位元組保留。</summary>
    [TestMethod]
    public void Given_PackageWithCommentedCustomFormattedXml_When_EditingOnlyDocumentXml_Then_PreservesExactBytesAndTimestampsOfUntouchedParts()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Original Text").ToBytes();
        var customTimestamp = new DateTimeOffset(2024, 5, 10, 14, 20, 0, TimeSpan.Zero);
        byte[] signatureXmlBytes = Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!-- preserved xml comment -->\n<Signature xmlns=\"http://www.w3.org/2000/09/xmldsig#\">\n  <SignedInfo/>\n</Signature>\n");
        byte[] sourceArchive = InjectCustomEntry(baseDocx, "_xmlsignatures/sig1.xml", signatureXmlBytes, customTimestamp);
        DateTimeOffset sourceSigTime = ReadZipEntryRaw(sourceArchive, "_xmlsignatures/sig1.xml").LastWriteTime;
        TemplatePackage pkg = TemplatePackage.Open(sourceArchive, "word/document.xml");

        // Act
        pkg.GetRequiredXml("word/document.xml").Descendants(W + "t").First().Value = "Modified Text";
        bool docDirty = pkg.IsDirty("word/document.xml");
        bool sigDirty = pkg.IsDirty("_xmlsignatures/sig1.xml");
        bool stylesDirty = pkg.IsDirty("word/styles.xml");
        byte[] savedBytes = pkg.ToBytes();

        // Assert
        Assert.IsTrue(docDirty);
        Assert.IsFalse(sigDirty);
        Assert.IsFalse(stylesDirty);
        (byte[] roundTrippedSigBytes, DateTimeOffset roundTrippedTime) = ReadZipEntryRaw(savedBytes, "_xmlsignatures/sig1.xml");
        CollectionAssert.AreEqual(signatureXmlBytes, roundTrippedSigBytes);
        Assert.AreEqual(sourceSigTime, roundTrippedTime);
        Assert.AreEqual(customTimestamp.DateTime, roundTrippedTime.DateTime);
        StringAssert.Contains(Encoding.UTF8.GetString(ReadZipEntryRaw(savedBytes, "word/document.xml").Bytes), "Modified Text");
    }

    /// <summary>測試對未修改部件呼叫 MarkDirty 後，儲存時應強制以決定性格式重新序列化而非輸出原始含註解位元組。</summary>
    [TestMethod]
    public void Given_UntouchedXmlPart_When_CallingMarkDirty_Then_ReserializesDeterministicallyOnSave()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Dirty Test").ToBytes();
        byte[] commentedXml = Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><!-- should be stripped on reserialize --><root><child>ok</child></root>");
        byte[] sourceArchive = InjectCustomEntry(baseDocx, "custom/note.xml", commentedXml, new DateTimeOffset(2024, 3, 1, 0, 0, 0, TimeSpan.Zero));
        TemplatePackage pkg = TemplatePackage.Open(sourceArchive, "word/document.xml");

        // Act
        pkg.MarkDirty("custom/note.xml");
        bool isDirty = pkg.IsDirty("custom/note.xml");
        string reserialized = Encoding.UTF8.GetString(ReadZipEntryRaw(pkg.ToBytes(), "custom/note.xml").Bytes);

        // Assert
        Assert.IsTrue(isDirty);
        Assert.IsFalse(reserialized.Contains("should be stripped", StringComparison.Ordinal));
        StringAssert.Contains(reserialized, "<root><child>ok</child></root>");
    }

    /// <summary>測試直接以新 XDocument 實例覆寫 TemplatePackage.XmlParts 條目時，應自動偵測為已變更狀態。</summary>
    [TestMethod]
    public void Given_TemplatePackage_When_ReplacingXDocumentInstance_Then_IsDirtyReturnsTrue()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Swap Doc").ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");
        XDocument cloned = new XDocument(pkg.GetRequiredXml("word/styles.xml"));

        // Act
        pkg.XmlParts["word/styles.xml"] = cloned;
        bool isDirty = pkg.IsDirty("word/styles.xml");

        // Assert
        Assert.IsTrue(isDirty);
    }

    #endregion

    #region OoxmlThemeApplier Fixes

    /// <summary>測試套用主題至含有過時 w:themeColor 與 w:*Theme 屬性之 Word 樣式時，應完整移除衝突主題屬性並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_WordStylesWithStaleThemeAttributes_When_ApplyingTheme_Then_RemovesConflictingThemeAttrsAndValidatesZeroErrors()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddHeading("Heading One", 1)
            .AddParagraph("Body")
            .ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");
        XElement h1Style = pkg.GetRequiredXml("word/styles.xml").Descendants(W + "style")
            .First(s => string.Equals((string?)s.Attribute(W + "styleId"), "Heading1", StringComparison.Ordinal));
        XElement h1RPr = h1Style.Element(W + "rPr") ?? throw new InvalidDataException("Heading1 missing w:rPr.");
        XElement h1Color = h1RPr.Element(W + "color") ?? throw new InvalidDataException("Heading1 missing w:color.");
        h1Color.SetAttributeValue(W + "themeColor", "accent1");
        h1Color.SetAttributeValue(W + "themeTint", "BF");
        h1Color.SetAttributeValue(W + "themeShade", "80");
        XElement h1Fonts = h1RPr.Element(W + "rFonts") ?? throw new InvalidDataException("Heading1 missing w:rFonts.");
        h1Fonts.SetAttributeValue(W + "asciiTheme", "majorHAnsi");
        h1Fonts.SetAttributeValue(W + "hAnsiTheme", "majorHAnsi");
        h1Fonts.SetAttributeValue(W + "eastAsiaTheme", "majorEastAsia");
        h1Fonts.SetAttributeValue(W + "csTheme", "majorBidi");

        // Act
        OoxmlThemeApplier.ApplyToWord(pkg, OoxmlThemePresets.WarmEditorial);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pkg.ToBytes(), OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("9A3412", (string?)h1Color.Attribute(W + "val"));
        Assert.IsNull(h1Color.Attribute(W + "themeColor"));
        Assert.IsNull(h1Color.Attribute(W + "themeTint"));
        Assert.IsNull(h1Color.Attribute(W + "themeShade"));
        Assert.AreEqual("Georgia", (string?)h1Fonts.Attribute(W + "ascii"));
        Assert.IsNull(h1Fonts.Attribute(W + "asciiTheme"));
        Assert.IsNull(h1Fonts.Attribute(W + "hAnsiTheme"));
        Assert.IsNull(h1Fonts.Attribute(W + "eastAsiaTheme"));
        Assert.IsNull(h1Fonts.Attribute(W + "csTheme"));
    }

    /// <summary>測試套用主題至多主題與含繼承／bgRef 背景之簡報時，應保留主主題 fmtScheme 與 objectDefaults、不破壞次要主題，並尊重母片繼承與 p:bgRef。</summary>
    [TestMethod]
    public void Given_MultiThemePresentationWithInheritedAndBgRefSlides_When_ApplyingTheme_Then_PreservesSecondaryThemeAndBackgroundInheritance()
    {
        // Arrange
        byte[] basePptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Inherited Slide"))
            .AddSlide(s => s.Title("BgRef Slide"))
            .AddSlide(s => s.Title("Explicit Override Slide"))
            .ToBytes();
        TemplatePackage setupPkg = TemplatePackage.Open(basePptx, "ppt/presentation.xml");
        XDocument primaryTheme = setupPkg.GetRequiredXml("ppt/theme/theme1.xml");
        primaryTheme.Root!.Element(A + "themeElements")!.Element(A + "fmtScheme")!.SetAttributeValue("name", "CustomBrandFmt");
        primaryTheme.Root!.Add(new XElement(A + "objectDefaults"));
        XDocument secondaryTheme = OoxmlThemeXmlCodec.BuildDrawingMlThemeXml(OoxmlThemePresets.RoyalPlum);
        secondaryTheme.Root!.Element(A + "themeElements")!.Element(A + "fmtScheme")!.SetAttributeValue("name", "SecondaryFmt");
        setupPkg.XmlParts["ppt/theme/theme2.xml"] = secondaryTheme;
        setupPkg.SetOverrideContentType("ppt/theme/theme2.xml", "application/vnd.openxmlformats-officedocument.theme+xml");
        setupPkg.GetRequiredXml("ppt/slides/slide1.xml").Root!.Element(P + "cSld")!.Element(P + "bg")?.Remove();
        XElement slide2CSld = setupPkg.GetRequiredXml("ppt/slides/slide2.xml").Root!.Element(P + "cSld")!;
        slide2CSld.Element(P + "bg")?.Remove();
        slide2CSld.AddFirst(new XElement(P + "bg",
            new XElement(P + "bgRef", new XAttribute("idx", "1001"), new XElement(A + "schemeClr", new XAttribute("val", "bg1")))));
        TemplatePackage pkg = TemplatePackage.Open(setupPkg.ToBytes(), "ppt/presentation.xml");

        // Act
        OoxmlThemeApplier.ApplyToPresentation(pkg, OoxmlThemePresets.ExecutiveEmerald);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pkg.ToBytes(), OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        XDocument outTheme1 = pkg.GetRequiredXml("ppt/theme/theme1.xml");
        XDocument outTheme2 = pkg.GetRequiredXml("ppt/theme/theme2.xml");
        Assert.AreEqual("0F5132", (string?)outTheme1.Descendants(A + "accent1").First().Element(A + "srgbClr")?.Attribute("val"));
        Assert.AreEqual("CustomBrandFmt", (string?)outTheme1.Descendants(A + "fmtScheme").First().Attribute("name"));
        Assert.IsNotNull(outTheme1.Root!.Element(A + "objectDefaults"));
        Assert.IsFalse(pkg.IsDirty("ppt/theme/theme2.xml"));
        Assert.AreEqual("6D28D9", (string?)outTheme2.Descendants(A + "accent1").First().Element(A + "srgbClr")?.Attribute("val"));
        Assert.AreEqual("SecondaryFmt", (string?)outTheme2.Descendants(A + "fmtScheme").First().Attribute("name"));
        Assert.IsNull(pkg.GetRequiredXml("ppt/slides/slide1.xml").Root!.Element(P + "cSld")!.Element(P + "bg"));
        Assert.IsNotNull(pkg.GetRequiredXml("ppt/slides/slide2.xml").Root!.Element(P + "cSld")!.Element(P + "bg")!.Element(P + "bgRef"));
        Assert.AreEqual(
            OoxmlThemePresets.ExecutiveEmerald.Colors.Canvas,
            (string?)pkg.GetRequiredXml("ppt/slides/slide3.xml").Root!.Element(P + "cSld")!.Element(P + "bg")!.Descendants(A + "srgbClr").First().Attribute("val"));
    }

    #endregion

    #region Chart Engine V2 + Embedded Workbook + OoxmlChartReader

    /// <summary>測試 100% 堆疊直條圖與橫條圖應輸出 percentStacked、overlap=100、0% 數字格式，通過 Office 2021 驗證並由 OoxmlChartReader 還原。</summary>
    [TestMethod]
    [DataRow(ChartType.StackedColumn100, "col", "b", "l")]
    [DataRow(ChartType.StackedBar100, "bar", "l", "b")]
    public void Given_PercentStackedCharts_When_BuildingAndReading_Then_ValidatesZeroErrorsAndRoundTrips(
        ChartType chartType, string expectedBarDir, string expectedCatPos, string expectedValPos)
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(chartType).Title("Mix Share").Categories(Quarters)
            .AddSeries("Product A", Revenue).AddSeries("Product B", MarginPct);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> sdkErrors = ValidateChartXmlWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        XElement barChart = doc.Root!.Descendants(C + "barChart").Single();
        Assert.AreEqual(expectedBarDir, (string?)barChart.Element(C + "barDir")?.Attribute("val"));
        Assert.AreEqual("percentStacked", (string?)barChart.Element(C + "grouping")?.Attribute("val"));
        Assert.AreEqual("100", (string?)barChart.Element(C + "overlap")?.Attribute("val"));
        Assert.AreEqual(chartType, parsed.ChartType);
        Assert.AreEqual(expectedCatPos, parsed.Axes.First(a => a.Kind == ChartAxisKind.Category).Position);
        Assert.AreEqual(expectedValPos, parsed.Axes.First(a => a.Kind == ChartAxisKind.Value).Position);
    }

    /// <summary>測試散佈圖搭配多項式趨勢線與固定誤差線應輸出雙數值軸、xVal/yVal、trendline 與 errBars，通過 Office 2021 驗證並完整讀回。</summary>
    [TestMethod]
    public void Given_ScatterChartWithTrendlineAndErrorBars_When_BuildingAndReading_Then_ValidatesZeroErrorsAndRoundTrips()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Scatter).Title("Correlation").ScatterStyle(ChartScatterStyle.Marker)
            .AddScatterSeries("Samples", ScatterX, ScatterY, "#0F6CBD", s => s
                .WithTrendline(ChartTrendlineType.Polynomial, name: "Poly Fit", order: 3, displayEquation: true, displayRSquared: true)
                .WithErrorBars(ChartErrorBarValueType.FixedValue, value: 2.5, ChartErrorBarType.Both, ChartErrorBarDirection.Y));

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> sdkErrors = ValidateChartXmlWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(ChartType.Scatter, parsed.ChartType);
        Assert.AreEqual(2, parsed.Axes.Count(a => a.Kind == ChartAxisKind.Value));
        CollectionAssert.AreEqual(ScatterX, parsed.Series[0].XValues.ToArray());
        CollectionAssert.AreEqual(ScatterY, parsed.Series[0].Values.ToArray());
        Assert.AreEqual(ChartTrendlineType.Polynomial, parsed.Series[0].Trendlines[0].Type);
        Assert.AreEqual(3, parsed.Series[0].Trendlines[0].Order);
        Assert.IsTrue(parsed.Series[0].Trendlines[0].DisplayEquation);
        Assert.IsTrue(parsed.Series[0].Trendlines[0].DisplayRSquared);
        Assert.AreEqual(ChartErrorBarValueType.FixedValue, parsed.Series[0].ErrorBars[0].ValueType);
        Assert.AreEqual(2.5, parsed.Series[0].ErrorBars[0].Value);
    }

    /// <summary>測試泡泡圖應輸出 xVal、yVal、bubbleSize 與雙數值軸，通過 Office 2021 驗證並由 OoxmlChartReader 完整還原。</summary>
    [TestMethod]
    public void Given_BubbleChart_When_BuildingAndReading_Then_ValidatesZeroErrorsAndRoundTripsBubbleSizes()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Bubble).Title("Portfolio").BubbleScale(120)
            .AddBubbleSeries("Projects", ScatterX, ScatterY, BubbleSizes, "#038387");

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> sdkErrors = ValidateChartXmlWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(ChartType.Bubble, parsed.ChartType);
        CollectionAssert.AreEqual(BubbleSizes, parsed.Series[0].BubbleSizes.ToArray());
        Assert.AreEqual("120", (string?)doc.Root!.Descendants(C + "bubbleScale").Single().Attribute("val"));
    }

    /// <summary>測試雷達圖應輸出合法 radarChart 與 radarStyle 並通過 Office 2021 驗證與 OoxmlChartReader 讀回。</summary>
    [TestMethod]
    public void Given_FilledRadarChart_When_BuildingAndReading_Then_ValidatesZeroErrorsAndRoundTrips()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Radar).RadarStyle(ChartRadarStyle.Filled).Title("Capability Radar")
            .Categories(Quarters).AddSeries("Team A", Revenue);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> sdkErrors = ValidateChartXmlWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(ChartType.Radar, parsed.ChartType);
        Assert.AreEqual("filled", (string?)doc.Root!.Descendants(C + "radarStyle").Single().Attribute("val"));
        CollectionAssert.AreEqual(Revenue, parsed.Series[0].Values.ToArray());
    }

    /// <summary>測試高低收（3 數列）與開高低收（4 數列）股價圖應輸出 hiLowLines 與 upDownBars 並通過 Office 2021 驗證與讀回。</summary>
    [TestMethod]
    [DataRow(false, 3)]
    [DataRow(true, 4)]
    public void Given_StockChart_When_BuildingHlcOrOhlcAndReading_Then_ValidatesZeroErrorsAndRoundTrips(bool includeOpen, int expectedSeriesCount)
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Stock).Title("MSFT Stock").Categories(Dates).UseDateAxis(true, "yyyy-mm-dd")
            .AddStockSeries(StockHigh, StockLow, StockClose, includeOpen ? StockOpen : null);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> sdkErrors = ValidateChartXmlWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(ChartType.Stock, parsed.ChartType);
        Assert.AreEqual(expectedSeriesCount, parsed.Series.Count);
        Assert.IsNotNull(doc.Root!.Descendants(C + "hiLowLines").FirstOrDefault());
        Assert.AreEqual(includeOpen, doc.Root!.Descendants(C + "upDownBars").Any());
        Assert.IsTrue(parsed.Axes.Any(a => a.Kind == ChartAxisKind.Date));
    }

    /// <summary>測試股價圖少於 3 個數列時應拒絕輸出並拋出 InvalidOperationException。</summary>
    [TestMethod]
    public void Given_StockChartWithTwoSeries_When_BuildingXml_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Stock).Categories(Dates).AddSeries("High", StockHigh).AddSeries("Low", StockLow);

        // Act
        Action act = () => _ = ChartXmlWriter.BuildChartSpaceXml(builder);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>測試組合圖含右側副數值軸（axPos=r）、軸上下限、主刻度間距、對數刻度、數字格式與日期軸皆通過 Office 2021 驗證並完整讀回。</summary>
    [TestMethod]
    public void Given_ComboChartWithSecondaryAxisAndAxisScalingOptions_When_BuildingAndReading_Then_ValidatesZeroErrorsAndRoundTrips()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Combo).SecondaryType(ChartType.Line).Title("Revenue vs Margin")
            .Categories(Dates).UseDateAxis(true, "yyyy-mm-dd")
            .AddSeries("Revenue", Revenue, "#0F6CBD")
            .AddSecondarySeries("Margin %", MarginPct, "#D13438")
            .AxisMin(10.0).AxisMax(1000.0).MajorUnit(100.0).LogBase(10.0).NumberFormatCode("$#,##0")
            .SecondaryValueAxis(a => a.Title("Margin (%)").Min(0.0).Max(50.0).MajorUnit(10.0).NumberFormatCode("0.0\"%\""));

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> sdkErrors = ValidateChartXmlWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(ChartType.Combo, parsed.ChartType);
        Assert.AreEqual(ChartType.Column, parsed.PrimaryChartType);
        Assert.AreEqual(ChartType.Line, parsed.SecondaryChartType);
        Assert.AreEqual(1, parsed.Series.Count);
        Assert.AreEqual(1, parsed.SecondarySeries.Count);
        Assert.IsTrue(parsed.SecondarySeries[0].IsSecondaryAxis);
        OoxmlChartReadAxis primaryVal = parsed.Axes.First(a => a.Kind == ChartAxisKind.Value && !a.IsSecondary);
        Assert.AreEqual(10.0, primaryVal.Min);
        Assert.AreEqual(1000.0, primaryVal.Max);
        Assert.AreEqual(100.0, primaryVal.MajorUnit);
        Assert.AreEqual(10.0, primaryVal.LogBase);
        Assert.AreEqual("$#,##0", primaryVal.NumberFormatCode);
        OoxmlChartReadAxis secondaryVal = parsed.Axes.First(a => a.Kind == ChartAxisKind.Value && a.IsSecondary);
        Assert.AreEqual("r", secondaryVal.Position);
        Assert.AreEqual("Margin (%)", secondaryVal.Title);
        Assert.AreEqual(0.0, secondaryVal.Min);
        Assert.AreEqual(50.0, secondaryVal.Max);
        Assert.AreEqual(10.0, secondaryVal.MajorUnit);
    }

    /// <summary>測試所有六種趨勢線型別與三種誤差線模式（fixedVal、percentage、stdDev）皆可通過 Office 2021 驗證並正確讀回。</summary>
    [TestMethod]
    [DataRow(ChartTrendlineType.Linear, ChartErrorBarValueType.FixedValue)]
    [DataRow(ChartTrendlineType.Exponential, ChartErrorBarValueType.Percentage)]
    [DataRow(ChartTrendlineType.Logarithmic, ChartErrorBarValueType.StandardDeviation)]
    [DataRow(ChartTrendlineType.Polynomial, ChartErrorBarValueType.FixedValue)]
    [DataRow(ChartTrendlineType.Power, ChartErrorBarValueType.Percentage)]
    [DataRow(ChartTrendlineType.MovingAverage, ChartErrorBarValueType.StandardDeviation)]
    public void Given_TrendlineAndErrorBarVariants_When_BuildingAndReading_Then_ValidatesZeroErrorsAndPreservesTypes(
        ChartTrendlineType trendlineType, ChartErrorBarValueType errorBarType)
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Line).Categories(Quarters)
            .AddSeries("Metric", Revenue, s => s.WithTrendline(trendlineType, order: 2, period: 2).WithErrorBars(errorBarType, value: 5.0));

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> sdkErrors = ValidateChartXmlWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(trendlineType, parsed.Series[0].Trendlines[0].Type);
        Assert.AreEqual(errorBarType, parsed.Series[0].ErrorBars[0].ValueType);
        Assert.AreEqual(5.0, parsed.Series[0].ErrorBars[0].Value);
    }

    /// <summary>測試對數座標軸底數小於 2 時應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_LogBaseBelowTwo_When_ConfiguringAxis_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var builder = new ChartBuilder();

        // Act
        Action act = () => _ = builder.LogBase(1.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試 ChartEmbeddedWorkbookBuilder 產生的最小 .xlsx 與帶有 c:externalData 之圖表皆通過 Office 2021 零錯誤驗證，並能讀回 externalData 關聯編號。</summary>
    [TestMethod]
    public void Given_ChartModelWithEmbeddedWorkbook_When_BuildingMinimalXlsxAndExternalData_Then_ValidatesBothWithOpenXmlSdkZeroErrors()
    {
        // Arrange
        OoxmlChartModel model = new ChartBuilder()
            .Type(ChartType.Column).Title("Embedded Data Chart").Categories(Quarters)
            .CategoryFormula("Sheet1!$A$2:$A$5")
            .AddSeries("Revenue", Revenue, valuesFormulaRef: "Sheet1!$B$2:$B$5", nameFormulaRef: "Sheet1!$B$1")
            .AddSecondarySeries("Margin", MarginPct, valuesFormulaRef: "Sheet1!$C$2:$C$5", nameFormulaRef: "Sheet1!$C$1")
            .EmbeddedWorkbookRelId("rId1", autoUpdate: false)
            .ToModel();

        // Act
        byte[] xlsxBytes = ChartEmbeddedWorkbookBuilder.BuildMinimalXlsx(model);
        List<string> xlsxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        XDocument chartXml = ChartXmlWriter.BuildChartSpaceXml(model);
        List<string> chartErrors = ValidateChartXmlWithOpenXmlSdk(chartXml, embeddedXlsx: xlsxBytes);
        OoxmlChartReadData readChart = OoxmlChartReader.Read(SerializeXmlBytes(chartXml));

        // Assert
        Assert.AreEqual(0, xlsxErrors.Count, string.Join(Environment.NewLine, xlsxErrors));
        Assert.AreEqual(0, chartErrors.Count, string.Join(Environment.NewLine, chartErrors));
        Assert.AreEqual("rId1", readChart.ExternalDataRelId);
        Assert.AreEqual((bool?)false, readChart.ExternalDataAutoUpdate);
        Assert.AreEqual("Sheet1!$A$2:$A$5", readChart.CategoryFormulaRef);
        Assert.AreEqual("Sheet1!$B$2:$B$5", readChart.Series[0].ValuesFormulaRef);
        Assert.AreEqual("Sheet1!$B$1", readChart.Series[0].NameFormulaRef);
        StringAssert.Contains(Encoding.UTF8.GetString(ReadZipEntryRaw(xlsxBytes, "xl/worksheets/sheet1.xml").Bytes), "Revenue");
    }

    /// <summary>測試 OoxmlChartReader 面對非 chartSpace 根元素 XML 時應拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_NonChartSpaceXml_When_ReadingWithOoxmlChartReader_Then_ThrowsInvalidDataException()
    {
        // Arrange
        var invalidDoc = new XDocument(new XElement("notAChart"));

        // Act
        Action act = () => _ = OoxmlChartReader.Read(invalidDoc);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    #endregion

    #region Test Helpers

    private static List<string> ValidateChartXmlWithOpenXmlSdk(XDocument doc, byte[]? embeddedXlsx = null)
    {
        using var ms = new MemoryStream();
        using (var pkg = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            WorkbookPart wbPart = pkg.AddWorkbookPart();
            wbPart.Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
            WorksheetPart wsPart = wbPart.AddNewPart<WorksheetPart>();
            wsPart.Worksheet = new DocumentFormat.OpenXml.Spreadsheet.Worksheet(new DocumentFormat.OpenXml.Spreadsheet.SheetData());
            DrawingsPart drawingsPart = wsPart.AddNewPart<DrawingsPart>();
            ChartPart chartPart = drawingsPart.AddNewPart<ChartPart>();

            XDocument docToValidate = new(doc);
            if (embeddedXlsx is not null)
            {
                EmbeddedPackagePart embeddedPart = chartPart.AddEmbeddedPackagePart(ChartEmbeddedWorkbookBuilder.EmbeddedWorkbookContentType);
                using var xlsxMs = new MemoryStream(embeddedXlsx, writable: false);
                embeddedPart.FeedData(xlsxMs);
                XElement? extData = docToValidate.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "externalData");
                extData?.SetAttributeValue(R + "id", chartPart.GetIdOfPart(embeddedPart));
            }

            using var xmlStream = new MemoryStream();
            docToValidate.Save(xmlStream);
            xmlStream.Position = 0;
            chartPart.FeedData(xmlStream);

            var validator = new OpenXmlValidator(FileFormatVersions.Office2021);
            return validator.Validate(chartPart).Select(e => $"{e.ErrorType}: {e.Description} ({e.Path?.XPath})").ToList();
        }
    }

    private static byte[] SerializeXmlBytes(XDocument doc)
    {
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, OmitXmlDeclaration = false, CloseOutput = false };
        using (var writer = XmlWriter.Create(ms, settings)) doc.Save(writer);
        return ms.ToArray();
    }

    private static byte[] InjectCustomEntry(byte[] zipBytes, string entryPath, byte[] entryBytes, DateTimeOffset lastWriteTime)
    {
        using var outMs = new MemoryStream();
        using (var inMs = new MemoryStream(zipBytes, writable: false))
        using (var src = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var dst = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in src.Entries)
            {
                ZipArchiveEntry copy = dst.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                copy.LastWriteTime = entry.LastWriteTime;
                using Stream s = entry.Open();
                using Stream d = copy.Open();
                s.CopyTo(d);
            }

            ZipArchiveEntry injected = dst.CreateEntry(entryPath, CompressionLevel.Optimal);
            injected.LastWriteTime = lastWriteTime;
            using Stream injectedStream = injected.Open();
            injectedStream.Write(entryBytes, 0, entryBytes.Length);
        }

        return outMs.ToArray();
    }

    private static (byte[] Bytes, DateTimeOffset LastWriteTime) ReadZipEntryRaw(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.IsNotNull(entry, $"Missing ZIP entry '{entryPath}'.");
        using Stream s = entry.Open();
        using var copy = new MemoryStream();
        s.CopyTo(copy);
        return (copy.ToArray(), entry.LastWriteTime);
    }

    #endregion
}
