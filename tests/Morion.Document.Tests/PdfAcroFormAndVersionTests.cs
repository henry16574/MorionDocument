using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfAcroFormAndVersionTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_AcroFormTests_Deterministic");
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    /// <summary>
    /// 測試預設 PDF 1.7 與可選 PDF 2.0 輸出均包含 XRef Stream、Object Stream、XMP 中繼資料且不再輸出 PDF 1.4。
    /// </summary>
    [TestMethod]
    public void Given_Pdf17AndPdf20Builders_When_Built_Then_EmitsXrefStreamObjStmAndXmpMetadata()
    {
        // Arrange
        byte[] pdf17 = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithMetadata(m => m.Title("Spec 1.7 Doc").Author("Morion").Subject("PDF17"))
            .AddHeading("PDF 1.7 Default", 1)
            .AddParagraph("Default output uses XRef Stream and Object Streams.")
            .ToBytes();

        byte[] pdf20 = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithPdfVersion(PdfVersion.Pdf20)
            .UseXrefStream(false) // PDF 2.0 must force XRef Stream
            .WithMetadata(m => m.Title("Spec 2.0 Doc").Author("Morion").Subject("PDF20"))
            .AddHeading("PDF 2.0 Modern", 1)
            .AddParagraph("ISO 32000-2 compliant output.")
            .ToBytes();

        // Act
        string raw17 = Encoding.Latin1.GetString(pdf17);
        string raw20 = Encoding.Latin1.GetString(pdf20);
        PdfInspectionReport rep17 = MorionDocument.InspectPdf(pdf17);
        PdfInspectionReport rep20 = MorionDocument.InspectPdf(pdf20);

        // Assert
        Assert.IsTrue(raw17.StartsWith("%PDF-1.7\n", StringComparison.Ordinal));
        Assert.IsTrue(raw20.StartsWith("%PDF-2.0\n", StringComparison.Ordinal));
        Assert.IsTrue(raw17.Contains("/Type /XRef", StringComparison.Ordinal));
        Assert.IsTrue(raw17.Contains("/Type /ObjStm", StringComparison.Ordinal));
        Assert.IsTrue(raw17.Contains("/Type /Metadata /Subtype /XML", StringComparison.Ordinal));
        Assert.IsTrue(raw20.Contains("/Type /XRef", StringComparison.Ordinal));
        Assert.IsTrue(raw20.Contains("/Type /ObjStm", StringComparison.Ordinal));
        Assert.IsTrue(rep17.IsValid, string.Join("; ", rep17.Issues));
        Assert.IsTrue(rep20.IsValid, string.Join("; ", rep20.Issues));
        Assert.AreEqual("1.7", rep17.PdfVersion);
        Assert.AreEqual("2.0", rep20.PdfVersion);
        Assert.AreEqual("Spec 1.7 Doc", rep17.Title);
        Assert.AreEqual("Spec 2.0 Doc", rep20.Title);
    }

    /// <summary>
    /// 測試傳入合成 TrueType 字型時內嵌精簡子集（CIDFontType2 + /Identity-H + /ToUnicode + /FontFile2）並正確還原中文文字。
    /// </summary>
    [TestMethod]
    public void Given_EmbeddedTrueTypeFont_When_BuildingCjkPdf_Then_EmbedsCidFontType2SubsetAndExtractsText()
    {
        // Arrange
        byte[] syntheticTtf = CreateDeterministicMinimalTtf([0x4E2D, 0x6587, 0x8868, 0x55AE]); // 中文表單

        // Act
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithEmbeddedFont(syntheticTtf)
            .UseObjectStreams(false)
            .AddHeading("中文表單 Report", 1)
            .AddParagraph("中文表單 ASCII 2026")
            .ToBytes();
        string rawLatin = Encoding.Latin1.GetString(pdfBytes);
        string extracted = MorionDocument.ExtractPdfText(pdfBytes);
        PdfInspectionReport report = MorionDocument.InspectPdf(pdfBytes);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(rawLatin.Contains("/Subtype /CIDFontType2", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/Encoding /Identity-H", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/FontFile2 ", StringComparison.Ordinal));
        Assert.IsTrue(rawLatin.Contains("/ToUnicode ", StringComparison.Ordinal));
        Assert.IsTrue(extracted.Contains("中文表單", StringComparison.Ordinal), $"Extracted: '{extracted}'");
        Assert.IsTrue(extracted.Contains("Report", StringComparison.Ordinal), $"Extracted: '{extracted}'");
    }

    /// <summary>
    /// 測試建置包含全部 8 種 AcroForm 欄位（跨頁、中英混合與單選群組座標）並由解析器完整還原，且不含過時 /NeedAppearances。
    /// </summary>
    [TestMethod]
    public void Given_AllEightAcroFormFieldTypesAcrossTwoPages_When_Parsed_Then_AllDefinitionsAndRectsMatch()
    {
        // Arrange
        byte[] formPdf = CreateAllFieldsSamplePdf(PdfVersion.Pdf20, useXrefStream: true);

        // Act
        string rawLatin = Encoding.Latin1.GetString(formPdf);
        PdfInspectionReport report = MorionDocument.InspectPdf(formPdf);
        IReadOnlyList<PdfFormFieldDefinition> fields = MorionDocument.GetPdfFormFields(formPdf);
        Dictionary<string, PdfFormFieldDefinition> byName = fields.ToDictionary(f => f.FullName, StringComparer.Ordinal);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("2.0", report.PdfVersion);
        Assert.AreEqual(2, report.PageCount);
        Assert.IsFalse(rawLatin.Contains("/NeedAppearances", StringComparison.Ordinal));
        Assert.AreEqual(8, fields.Count);

        Assert.AreEqual(PdfFormFieldKind.Text, byName["applicant_name"].Kind);
        Assert.AreEqual("張三", byName["applicant_name"].Value);
        Assert.IsTrue(byName["applicant_name"].IsRequired);
        Assert.AreEqual(40, byName["applicant_name"].MaxLength);
        Assert.AreEqual("請輸入姓名", byName["applicant_name"].Tooltip);
        Assert.AreEqual(0, byName["applicant_name"].PageIndex);

        Assert.AreEqual(PdfFormFieldKind.MultilineText, byName["notes"].Kind);
        Assert.AreEqual("Initial note", byName["notes"].Value);

        Assert.AreEqual(PdfFormFieldKind.Checkbox, byName["agree_terms"].Kind);
        Assert.AreEqual("Yes", byName["agree_terms"].Value);
        Assert.AreEqual("Yes", byName["agree_terms"].OnStateName);

        Assert.AreEqual(PdfFormFieldKind.RadioGroup, byName["plan"].Kind);
        Assert.AreEqual("pro", byName["plan"].Value);
        Assert.AreEqual(3, byName["plan"].RadioOptions.Count);
        Assert.IsTrue(byName["plan"].RadioOptions.All(o => o.Rect.Width > 5 && o.Rect.Height > 5));

        Assert.AreEqual(PdfFormFieldKind.ComboBox, byName["country"].Kind);
        Assert.AreEqual("TW", byName["country"].Value);
        Assert.AreEqual(3, byName["country"].Options.Count);

        Assert.AreEqual(PdfFormFieldKind.ListBox, byName["department"].Kind);
        Assert.AreEqual("Engineering", byName["department"].Value);

        Assert.AreEqual(PdfFormFieldKind.PushButton, byName["submit_btn"].Kind);
        Assert.AreEqual(1, byName["submit_btn"].PageIndex);

        Assert.AreEqual(PdfFormFieldKind.Signature, byName["applicant_sig"].Kind);
        Assert.AreEqual(1, byName["applicant_sig"].PageIndex);
    }

    /// <summary>
    /// 測試可編輯模式填寫表單（支援 XRef Stream 與傳統 xref 兩種來源格式）會以無損增量更新寫入 /Prev 並保留原始頁面位元組。
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Given_InteractiveFormPdf_When_FilledInEditableMode_Then_AppendsIncrementalUpdateAndReParsesNewValues(bool useXrefStream)
    {
        // Arrange
        byte[] sourcePdf = CreateAllFieldsSamplePdf(PdfVersion.Pdf17, useXrefStream);
        var updates = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["applicant_name"] = "王小明 Alice",
            ["notes"] = "第一行備註\nSecond line note",
            ["agree_terms"] = "Off",
            ["plan"] = "enterprise",
            ["country"] = "JP",
            ["department"] = "Design",
            ["applicant_sig"] = "Signed by Wang"
        };

        // Act
        byte[] filledPdf = MorionDocument.FillPdfForm(
            sourcePdf,
            updates,
            new PdfFormFillOptions { Flatten = false, AutoDiscoverSystemFont = false });
        PdfInspectionReport report = MorionDocument.InspectPdf(filledPdf);
        Dictionary<string, PdfFormFieldDefinition> parsed = MorionDocument.GetPdfFormFields(filledPdf)
            .ToDictionary(f => f.FullName, StringComparer.Ordinal);
        string tailLatin = Encoding.Latin1.GetString(filledPdf, sourcePdf.Length, filledPdf.Length - sourcePdf.Length);

        // Assert
        Assert.IsTrue(filledPdf.Length > sourcePdf.Length);
        Assert.IsTrue(filledPdf.AsSpan(0, sourcePdf.Length).SequenceEqual(sourcePdf), "Incremental update must preserve original bytes verbatim.");
        Assert.IsTrue(tailLatin.Contains("/Prev ", StringComparison.Ordinal));
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("王小明 Alice", parsed["applicant_name"].Value);
        Assert.AreEqual("第一行備註\nSecond line note", parsed["notes"].Value);
        Assert.AreEqual("Off", parsed["agree_terms"].Value);
        Assert.AreEqual("enterprise", parsed["plan"].Value);
        Assert.AreEqual("JP", parsed["country"].Value);
        Assert.AreEqual("Design", parsed["department"].Value);
        Assert.AreEqual("Signed by Wang", parsed["applicant_sig"].Value);
    }

    /// <summary>
    /// 測試平面化模式填寫表單會將所有欄位外觀烘焙進頁面內容、移除互動欄位與 /AcroForm，且靜態文字可完整擷取。
    /// </summary>
    [TestMethod]
    public void Given_InteractiveFormPdf_When_FilledInFlattenedMode_Then_ZeroFieldsRemainAndFilledTextIsExtracted()
    {
        // Arrange
        byte[] syntheticTtf = CreateDeterministicMinimalTtf([0x738B, 0x5C0F, 0x660E, 0x4E2D, 0x6587]); // 王小明中文
        byte[] sourcePdf = CreateAllFieldsSamplePdf(PdfVersion.Pdf17, useXrefStream: true);
        var updates = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["applicant_name"] = "王小明",
            ["notes"] = "Flattened中文Summary",
            ["agree_terms"] = "Yes",
            ["plan"] = "free",
            ["country"] = "US",
            ["department"] = "Operations",
            ["applicant_sig"] = "Approved2026"
        };

        // Act
        byte[] flattened = MorionDocument.FillPdfForm(
            sourcePdf,
            updates,
            new PdfFormFillOptions
            {
                Flatten = true,
                TargetVersion = PdfVersion.Pdf20,
                EmbeddedFontBytes = syntheticTtf,
                AutoDiscoverSystemFont = false
            });
        PdfInspectionReport report = MorionDocument.InspectPdf(flattened);
        IReadOnlyList<PdfFormFieldDefinition> remainingFields = MorionDocument.GetPdfFormFields(flattened);
        string extractedText = MorionDocument.ExtractPdfText(flattened);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("2.0", report.PdfVersion);
        Assert.AreEqual(2, report.PageCount);
        Assert.AreEqual(0, remainingFields.Count);
        Assert.IsTrue(extractedText.Contains("王小明", StringComparison.Ordinal), $"Extracted: '{extractedText}'");
        Assert.IsTrue(extractedText.Contains("Flattened", StringComparison.Ordinal), $"Extracted: '{extractedText}'");
        Assert.IsTrue(extractedText.Contains("Approved2026", StringComparison.Ordinal), $"Extracted: '{extractedText}'");
    }

    /// <summary>
    /// 測試 MorionDocument 統一檔案與串流入口（OpenPdf、ExtractPdfText、GetPdfFormFields、FillPdfFormToFile）端對端運作。
    /// </summary>
    [TestMethod]
    public void Given_PdfFormFileOnDisk_When_UsingUnifiedOoxmlDocumentOverloads_Then_AllFileAndStreamApisSucceed()
    {
        // Arrange
        string inputPath = Path.Combine(_tempDir, "form_input.pdf");
        string outputPath = Path.Combine(_tempDir, "form_filled.pdf");
        File.WriteAllBytes(inputPath, CreateAllFieldsSamplePdf(PdfVersion.Pdf17, useXrefStream: true));

        // Act
        MorionDocument.FillPdfFormToFile(
            inputPath,
            outputPath,
            new Dictionary<string, string?> { ["applicant_name"] = "FileRoundTrip" },
            new PdfFormFillOptions { Flatten = false, AutoDiscoverSystemFont = false });

        using PdfReaderDocument openedFromPath = MorionDocument.OpenPdf(outputPath);
        string textFromPath = MorionDocument.ExtractPdfText(outputPath);
        IReadOnlyList<PdfFormFieldDefinition> fieldsFromPath = MorionDocument.GetPdfFormFields(outputPath);
        using FileStream fs = File.OpenRead(outputPath);
        IReadOnlyList<PdfFormFieldDefinition> fieldsFromStream = MorionDocument.GetPdfFormFields(fs);

        // Assert
        Assert.IsTrue(File.Exists(outputPath));
        Assert.AreEqual(2, openedFromPath.PageCount);
        Assert.IsTrue(textFromPath.Contains("Registration Form", StringComparison.Ordinal));
        Assert.AreEqual(8, fieldsFromPath.Count);
        Assert.AreEqual(fieldsFromPath.Count, fieldsFromStream.Count);
        Assert.AreEqual("FileRoundTrip", fieldsFromPath.First(f => f.Name == "applicant_name").Value);
    }

    /// <summary>
    /// 測試連續兩次可編輯增量更新會正確串接多層 /Prev 並保留最新欄位值與完整原始前綴位元組。
    /// </summary>
    [TestMethod]
    public void Given_FormPdf_When_FilledTwiceIncrementally_Then_SecondUpdateOverridesFirstLosslessly()
    {
        // Arrange
        byte[] sourcePdf = CreateAllFieldsSamplePdf(PdfVersion.Pdf20, useXrefStream: true);
        var opts = new PdfFormFillOptions { Flatten = false, AutoDiscoverSystemFont = false };

        // Act
        byte[] firstFill = MorionDocument.FillPdfForm(sourcePdf, new Dictionary<string, string?> { ["applicant_name"] = "第一次填寫", ["plan"] = "free" }, opts);
        byte[] secondFill = MorionDocument.FillPdfForm(firstFill, new Dictionary<string, string?> { ["applicant_name"] = "第二次覆寫 Final", ["agree_terms"] = "Off" }, opts);
        Dictionary<string, PdfFormFieldDefinition> parsed = MorionDocument.GetPdfFormFields(secondFill)
            .ToDictionary(f => f.FullName, StringComparer.Ordinal);
        PdfInspectionReport report = MorionDocument.InspectPdf(secondFill);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.IsTrue(secondFill.AsSpan(0, firstFill.Length).SequenceEqual(firstFill));
        Assert.AreEqual("第二次覆寫 Final", parsed["applicant_name"].Value);
        Assert.AreEqual("free", parsed["plan"].Value);
        Assert.AreEqual("Off", parsed["agree_terms"].Value);
    }

    /// <summary>
    /// 測試固定座標表單欄位建構 API（含 ReadOnly、Required 與自訂 RadioGroup 選項座標）精確輸出預期底部原點 Rect。
    /// </summary>
    [TestMethod]
    public void Given_PositionedAcroFormFields_When_BuiltAndParsed_Then_CoordinatesAndFlagsAreAccurate()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(PdfPagePreset.A4Portrait)
            .AddPage(configure: p =>
            {
                p.AddTextField("code", 60, 100, 180, 24, "A-001", b => b.ReadOnly().Required());
                p.AddCheckBox("flag", 60, 140, 16, isChecked: false, b => b.OnState("Checked"));
                p.AddRadioGroup("choice", [
                    new PdfRadioOptionPlacement("A", "Option A", 60, 180, 14),
                    new PdfRadioOptionPlacement("B", "Option B", 160, 180, 14)
                ], selectedValue: "B");
                p.AddComboBox("role", 60, 220, 160, 22, [PdfFormOption.Create("dev", "Developer"), PdfFormOption.Create("qa", "QA")], "dev");
                p.AddListBox("tags", 60, 260, 160, 56, [PdfFormOption.Create("p1", "Priority 1"), PdfFormOption.Create("p2", "Priority 2")], "p2");
            })
            .ToBytes();

        // Act
        Dictionary<string, PdfFormFieldDefinition> parsed = MorionDocument.GetPdfFormFields(pdf)
            .ToDictionary(f => f.FullName, StringComparer.Ordinal);

        // Assert
        Assert.AreEqual(5, parsed.Count);
        Assert.IsTrue(parsed["code"].IsReadOnly);
        Assert.IsTrue(parsed["code"].IsRequired);
        Assert.AreEqual(60.0, parsed["code"].Rect.Left, 0.5);
        Assert.AreEqual(180.0, parsed["code"].Rect.Width, 0.5);
        Assert.AreEqual(24.0, parsed["code"].Rect.Height, 0.5);
        Assert.AreEqual("Checked", parsed["flag"].OnStateName);
        Assert.AreEqual("Off", parsed["flag"].Value);
        Assert.AreEqual("B", parsed["choice"].Value);
        Assert.AreEqual(2, parsed["choice"].RadioOptions.Count);
        Assert.AreEqual("dev", parsed["role"].Value);
        Assert.AreEqual("p2", parsed["tags"].Value);
    }

    private static byte[] CreateAllFieldsSamplePdf(PdfVersion version, bool useXrefStream) =>
        MorionDocument.CreatePdf()
            .WithPdfVersion(version)
            .UseXrefStream(useXrefStream)
            .WithAutoSystemFontEmbedding(false)
            .WithMetadata(m => m.Title("AcroForm Suite").Author("Morion"))
            .AddHeading("Registration Form", 1)
            .AddTextField("applicant_name", "Applicant Name", "張三", b => b.Required().MaxLength(40).Tooltip("請輸入姓名"))
            .AddMultilineTextField("notes", "Notes", "Initial note", heightPt: 60.0)
            .AddCheckBox("agree_terms", "I agree to terms", isChecked: true)
            .AddRadioGroup("plan", "Subscription Plan", [
                new PdfFormOption("free", "Free Tier"),
                new PdfFormOption("pro", "Pro Tier"),
                new PdfFormOption("enterprise", "Enterprise")
            ], selectedValue: "pro")
            .AddComboBox("country", "Country", [
                new PdfFormOption("TW", "Taiwan 台灣"),
                new PdfFormOption("JP", "Japan 日本"),
                new PdfFormOption("US", "United States")
            ], selectedValue: "TW")
            .AddListBox("department", "Department", ["Engineering", "Design", "Operations"], selectedValue: "Engineering")
            .AddPage(configure: p =>
            {
                p.AddHeading("Approval Page", 2);
                p.AddPushButton("submit_btn", 54, 110, 110, 26, "Submit");
                p.AddSignatureField("applicant_sig", 54, 155, 220, 50);
            })
            .ToBytes();

    /// <summary>
    /// 在記憶體中以固定常數建構最小合法 TrueType 字型（含 Format 12 cmap 與簡單矩形輪廓），零外部檔案與零隨機性。
    /// </summary>
    private static byte[] CreateDeterministicMinimalTtf(int[] codePoints)
    {
        int[] sorted = [.. codePoints.Distinct().OrderBy(x => x)];
        int numGlyphs = sorted.Length + 1; // GID 0 = .notdef

        // Simple 1-contour box glyph (20 bytes, 4-byte aligned)
        byte[] singleGlyph = new byte[20];
        BinaryPrimitives.WriteInt16BigEndian(singleGlyph.AsSpan(0, 2), 1);   // numberOfContours
        BinaryPrimitives.WriteInt16BigEndian(singleGlyph.AsSpan(2, 2), 50);  // xMin
        BinaryPrimitives.WriteInt16BigEndian(singleGlyph.AsSpan(4, 2), 0);   // yMin
        BinaryPrimitives.WriteInt16BigEndian(singleGlyph.AsSpan(6, 2), 850); // xMax
        BinaryPrimitives.WriteInt16BigEndian(singleGlyph.AsSpan(8, 2), 800); // yMax
        BinaryPrimitives.WriteUInt16BigEndian(singleGlyph.AsSpan(10, 2), 0); // endPtsOfContours[0]
        BinaryPrimitives.WriteUInt16BigEndian(singleGlyph.AsSpan(12, 2), 0); // instructionLength
        singleGlyph[14] = 0x31; // on-curve + short X/Y positive
        singleGlyph[15] = 50;
        singleGlyph[16] = 50;

        byte[] glyf = new byte[numGlyphs * singleGlyph.Length];
        byte[] loca = new byte[(numGlyphs + 1) * 4];
        byte[] hmtx = new byte[numGlyphs * 4];
        for (int g = 0; g < numGlyphs; g++)
        {
            Buffer.BlockCopy(singleGlyph, 0, glyf, g * singleGlyph.Length, singleGlyph.Length);
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(g * 4, 4), (uint)(g * singleGlyph.Length));
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(g * 4, 2), 1000);
            BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(g * 4 + 2, 2), 50);
        }
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(numGlyphs * 4, 4), (uint)glyf.Length);

        byte[] head = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12, 4), 0x5F0F3CF5);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(36, 2), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(38, 2), -200);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40, 2), 1000);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42, 2), 900);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50, 2), 1); // long loca

        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 880);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -120);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), (ushort)numGlyphs);

        byte[] maxp = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), (ushort)numGlyphs);

        byte[] os2 = new byte[78];
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(0, 2), 2);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(68, 2), 880);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(70, 2), -120);

        byte[] post = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(post.AsSpan(0, 4), 0x00030000);

        byte[] psNameBytes = Encoding.BigEndianUnicode.GetBytes("MorionTestFont");
        byte[] name = new byte[6 + 12 + psNameBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(4, 2), 18);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(6, 2), 3);  // Windows
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(8, 2), 1);  // Unicode BMP
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(10, 2), 0x0409);
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(12, 2), 6); // PostScript name
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(14, 2), (ushort)psNameBytes.Length);
        Buffer.BlockCopy(psNameBytes, 0, name, 18, psNameBytes.Length);

        // cmap with Windows Unicode full repertoire Format 12 subtable
        int f12Len = 16 + sorted.Length * 12;
        byte[] cmap = new byte[12 + f12Len];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1);  // numTables
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3);  // platformID = 3
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 10); // encodingID = 10
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12); // offset
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(12, 2), 12); // format 12
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(16, 4), (uint)f12Len);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(24, 4), (uint)sorted.Length);
        for (int i = 0; i < sorted.Length; i++)
        {
            int off = 28 + i * 12;
            BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(off, 4), (uint)sorted[i]);
            BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(off + 4, 4), (uint)sorted[i]);
            BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(off + 8, 4), (uint)(i + 1));
        }

        (string Tag, byte[] Data)[] tables =
        [
            ("OS/2", os2), ("cmap", cmap), ("glyf", glyf), ("head", head), ("hhea", hhea),
            ("hmtx", hmtx), ("loca", loca), ("maxp", maxp), ("name", name), ("post", post)
        ];

        int dirSize = 12 + tables.Length * 16;
        int totalSize = dirSize;
        foreach ((_, byte[] d) in tables) totalSize += (d.Length + 3) & ~3;

        byte[] ttf = new byte[totalSize];
        BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(ttf.AsSpan(4, 2), (ushort)tables.Length);

        int dataOff = dirSize;
        for (int i = 0; i < tables.Length; i++)
        {
            (string tag, byte[] data) = tables[i];
            int recOff = 12 + i * 16;
            Encoding.ASCII.GetBytes(tag, ttf.AsSpan(recOff, 4));
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 4, 4), ComputeTableChecksum(data));
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 8, 4), (uint)dataOff);
            BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(recOff + 12, 4), (uint)data.Length);
            Buffer.BlockCopy(data, 0, ttf, dataOff, data.Length);
            dataOff += (data.Length + 3) & ~3;
        }

        return ttf;
    }

    private static uint ComputeTableChecksum(byte[] data)
    {
        uint sum = 0;
        int i = 0;
        while (i + 4 <= data.Length) { sum += BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i, 4)); i += 4; }
        if (i < data.Length)
        {
            Span<byte> tail = stackalloc byte[4];
            data.AsSpan(i).CopyTo(tail);
            sum += BinaryPrimitives.ReadUInt32BigEndian(tail);
        }
        return sum;
    }
}
