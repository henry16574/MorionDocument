using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 WordprocessingML (<c>.docx</c>/<c>.dotx</c>) 第三波完整離線非巨集組件覆蓋、核心 <c>w:*</c> 完整屬性、
/// 讀寫一致（Read ≡ Write）、追蹤修訂保留內嵌 <c>w:hyperlink</c>/<c>w:sdt</c> 以及巨集安全拒收之雙版本
/// <see cref="OpenXmlValidator"/> 零錯誤合規性。
/// </summary>
[TestClass]
public sealed class WordOoxmlCompanionPartsTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly DateTimeOffset FixedRevisionUtc = new(2026, 6, 15, 9, 30, 0, TimeSpan.Zero);

    private static readonly string[] QuarterlyLabels = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly double[] RevenueValues = [120.0, 145.0, 160.0, 195.0];
    private static readonly string[] WaterfallLabels = ["Start", "Growth", "Cost", "Net"];
    private static readonly double[] WaterfallValues = [100.0, 45.0, -20.0, 125.0];
    private static readonly int[] WaterfallSubtotals = [3];

    /// <summary>測試新增多筆 Building Blocks / AutoText 詞彙表項目時，應輸出合法 word/glossary/document.xml、通過雙版本驗證且完整往返讀取。</summary>
    [TestMethod]
    public void Given_GlossaryEntries_When_BuildingAndReading_Then_EmitsGlossaryPartWithFullParityAndZeroErrors()
    {
        // Arrange
        var richEntry = new WordGlossaryEntry("LegalDisclaimer", "Legal", "autoTxt")
        {
            Description = "Standard confidentiality clause",
            EntryGuid = new Guid("11111111-2222-3333-4444-555555555555")
        };
        richEntry.AddParagraph(p => p.AddRun("Confidential: ", r => r.Bold()).AddText("Internal distribution only."));
        richEntry.AddParagraph("Do not forward without approval.");
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Glossary Test").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Main body text.")
            .AddGlossaryEntry(richEntry)
            .AddGlossaryEntry("SignOff", "Best regards, Engineering Team", category: "Closings", gallery: "docParts");

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsTrue(parts.ContainsKey("word/glossary/document.xml"));
        Assert.AreEqual(2, readDoc.GlossaryEntries.Count);
        WordReadGlossaryEntry first = readDoc.GlossaryEntries[0];
        Assert.AreEqual("LegalDisclaimer", first.Name);
        Assert.AreEqual("Legal", first.Category);
        Assert.AreEqual("autoTxt", first.Gallery);
        Assert.AreEqual("Standard confidentiality clause", first.Description);
        Assert.AreEqual("{11111111-2222-3333-4444-555555555555}", first.Guid);
        Assert.AreEqual(2, first.Paragraphs.Count);
        Assert.IsTrue(first.Text.Contains("Confidential: Internal distribution only.", StringComparison.Ordinal));
        Assert.AreEqual("SignOff", readDoc.GlossaryEntries[1].Name);
        Assert.AreEqual("Best regards, Engineering Team", readDoc.GlossaryEntries[1].Text);
    }

    /// <summary>測試建立空白名稱之 WordGlossaryEntry 時，應拋出 ArgumentException（反面測試）。</summary>
    [TestMethod]
    public void Given_BlankGlossaryEntryName_When_CreatingGlossaryEntry_Then_ThrowsArgumentException()
    {
        // Arrange
        string blankName = "   ";

        // Act
        Action act = () => _ = new WordGlossaryEntry(blankName);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試新增離線文件任務（DocumentTasksPart）時，應輸出合法 word/tasks.xml、通過雙版本驗證並完整還原指派、進度、期限與優先級。</summary>
    [TestMethod]
    public void Given_DocumentTasks_When_BuildingAndReading_Then_EmitsTasksPartWithFullParityAndZeroErrors()
    {
        // Arrange
        DateTime startUtc = new(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        DateTime dueUtc = new(2026, 6, 10, 17, 0, 0, DateTimeKind.Utc);
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Tasks Test").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Document with offline tasks.")
            .AddDocumentTask(t =>
            {
                t.TaskId = "{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}";
                t.Title = "Verify security appendix";
                t.AuthorName = "Alice";
                t.AuthorUserId = "alice@contoso.com";
                t.AssigneeName = "Bob";
                t.AssigneeUserId = "bob@contoso.com";
                t.PercentComplete = 65;
                t.CreatedUtc = OoxmlTestFixtures.FixedUtc;
                t.StartDateUtc = startUtc;
                t.DueDateUtc = dueUtc;
                t.Priority = 3;
                t.CommentAnchorId = "101";
            });

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsTrue(parts.ContainsKey("word/tasks.xml"));
        Assert.AreEqual(1, readDoc.Tasks.Count);
        WordReadDocumentTask task = readDoc.Tasks[0];
        Assert.AreEqual("{AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE}", task.TaskId);
        Assert.AreEqual("Verify security appendix", task.Title);
        Assert.AreEqual("Alice", task.AuthorName);
        Assert.AreEqual("Bob", task.AssigneeName);
        Assert.AreEqual("bob@contoso.com", task.AssigneeUserId);
        Assert.AreEqual(65, task.PercentComplete);
        Assert.AreEqual(startUtc, task.StartDateUtc);
        Assert.AreEqual(dueUtc, task.DueDateUtc);
        Assert.AreEqual("101", task.CommentAnchorId);
        Assert.AreEqual(3, task.Priority);
        Assert.IsTrue(task.HistoryEventCount >= 5);
    }

    /// <summary>測試新增完成百分比超出 0..100 範圍之任務時，AddDocumentTask 應拋出 ArgumentOutOfRangeException（反面測試）。</summary>
    [TestMethod]
    public void Given_OutOfRangeTaskPercentComplete_When_AddingDocumentTask_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord();
        var invalidTask = new WordDocumentTask { Title = "Bad progress", PercentComplete = 120 };

        // Act
        Action act = () => builder.AddDocumentTask(invalidTask);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試設定 WebSettingsPart 與 StylesWithEffectsPart 時，應輸出完整網頁設定與樣式特效組件、通過雙版本驗證並正確讀回。</summary>
    [TestMethod]
    public void Given_WebSettingsAndStylesWithEffects_When_BuildingAndReading_Then_EmitsBothPartsWithFullParityAndZeroErrors()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Web & Effects").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Web-ready content.")
            .WithStylesWithEffects()
            .WithWebSettings(ws =>
            {
                ws.OptimizeForBrowser = true;
                ws.AllowPng = true;
                ws.RelyOnVml = false;
                ws.DoNotSaveAsSingleFile = true;
                ws.Encoding = "utf-8";
                ws.PixelsPerInch = 96;
                ws.AddDiv(id: 42, marginLeftTwips: 720, marginRightTwips: 720, marginTopTwips: 120, marginBottomTwips: 120, blockQuote: true);
            });

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsTrue(parts.ContainsKey("word/webSettings.xml"));
        Assert.IsTrue(parts.ContainsKey("word/stylesWithEffects.xml"));
        Assert.IsTrue(readDoc.HasStylesWithEffects);
        Assert.IsNotNull(readDoc.WebSettings);
        Assert.IsTrue(readDoc.WebSettings.OptimizeForBrowser);
        Assert.IsTrue(readDoc.WebSettings.AllowPng);
        Assert.AreEqual(false, readDoc.WebSettings.RelyOnVml);
        Assert.IsTrue(readDoc.WebSettings.DoNotSaveAsSingleFile);
        Assert.AreEqual("utf-8", readDoc.WebSettings.Encoding);
        Assert.AreEqual(96, readDoc.WebSettings.PixelsPerInch);
        Assert.AreEqual(1, readDoc.WebSettings.Divs.Count);
        Assert.AreEqual(42, readDoc.WebSettings.Divs[0].Id);
        Assert.AreEqual(720, readDoc.WebSettings.Divs[0].MarginLeftTwips);
        Assert.IsTrue(readDoc.WebSettings.Divs[0].BlockQuote);
    }

    /// <summary>測試附加章節二進位印表機設定與合併列印收件人資料時，應通過雙版本驗證並以位元組完全一致方式往返讀回。</summary>
    [TestMethod]
    public void Given_SectionPrinterSettingsAndMailMergeRecipients_When_BuildingAndReading_Then_EmitsBinaryAndRecipientPartsWithZeroErrors()
    {
        // Arrange
        byte[] printerPayload = [0x44, 0x45, 0x56, 0x4D, 0x4F, 0x44, 0x45, 0x00, 0x01, 0x02, 0x03, 0x04];
        byte[] customTagBytes = [0xDE, 0xAD, 0xBE, 0xEF];
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Printer & Recipients").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithSectionPrinterSettings(printerPayload)
            .AddMailMergeRecipient("REC-001", columnIndex: 0, active: true)
            .AddMailMergeRecipient(new WordMailMergeRecipient(customTagBytes, columnIndex: 2, active: false))
            .AddParagraph("Mail merge body.");

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsTrue(parts.ContainsKey("word/recipientData.xml"));
        Assert.IsTrue(parts.ContainsKey("word/_rels/settings.xml.rels"));
        Assert.AreEqual(1, readDoc.PrinterSettingsParts.Count);
        Assert.AreEqual(0, readDoc.PrinterSettingsParts[0].SectionIndex);
        CollectionAssert.AreEqual(printerPayload, readDoc.PrinterSettingsParts[0].DataBytes);
        Assert.AreEqual("word/printerSettings/printerSettings1.bin", readDoc.Sections[0].PrinterSettingsPartPath);
        Assert.AreEqual(2, readDoc.MailMergeRecipients.Count);
        Assert.IsTrue(readDoc.MailMergeRecipients[0].Active);
        Assert.AreEqual("REC-001", Encoding.UTF8.GetString(readDoc.MailMergeRecipients[0].UniqueTagBytes));
        Assert.IsFalse(readDoc.MailMergeRecipients[1].Active);
        Assert.AreEqual(2, readDoc.MailMergeRecipients[1].ColumnIndex);
        CollectionAssert.AreEqual(customTagBytes, readDoc.MailMergeRecipients[1].UniqueTagBytes);
    }

    /// <summary>測試附加空陣列作為印表機設定時，WithSectionPrinterSettings 應拋出 ArgumentException（反面測試）。</summary>
    [TestMethod]
    public void Given_EmptyPrinterSettingsBytes_When_AttachingSectionPrinterSettings_Then_ThrowsArgumentException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord();

        // Act
        Action act = () => builder.WithSectionPrinterSettings(Array.Empty<byte>());

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試嵌入混淆字型（.odttf）時，前 32 位元組依 ECMA-376 §14.2.7 XOR 混淆、後續維持原樣，且讀取器自動反混淆還原位元組一致之原始字型。</summary>
    [TestMethod]
    public void Given_ObfuscatedEmbeddedFonts_When_BuildingAndReading_Then_ObfuscatesFirst32BytesAndDeobfuscatesOnRead()
    {
        // Arrange
        byte[] regularRaw = new byte[64];
        byte[] boldRaw = new byte[48];
        for (int i = 0; i < regularRaw.Length; i++) regularRaw[i] = (byte)(i + 1);
        for (int i = 0; i < boldRaw.Length; i++) boldRaw[i] = (byte)(200 - i);
        var regKey = new Guid("12345678-9ABC-DEF0-1234-56789ABCDEF0");
        var boldKey = new Guid("F0E1D2C3-B4A5-9687-7869-5A4B3C2D1E0F");
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Embedded Fonts").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddEmbeddedFont("MorionSans", regularRaw, WordEmbeddedFontVariant.Regular, regKey, subsetted: true)
            .AddEmbeddedFont("MorionSans", boldRaw, WordEmbeddedFontVariant.Bold, boldKey, subsetted: false)
            .AddParagraph("Embedded font preview.");

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        byte[]? storedFont1 = ReadBinaryEntry(docx, "word/fonts/font1.odttf");
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsTrue(parts.ContainsKey("word/fontTable.xml"));
        Assert.IsTrue(parts.ContainsKey("word/_rels/fontTable.xml.rels"));
        Assert.IsNotNull(storedFont1);
        Assert.AreEqual(regularRaw.Length, storedFont1.Length);
        Assert.IsFalse(storedFont1.AsSpan(0, 32).SequenceEqual(regularRaw.AsSpan(0, 32)));
        Assert.IsTrue(storedFont1.AsSpan(32).SequenceEqual(regularRaw.AsSpan(32)));
        Assert.AreEqual(2, readDoc.EmbeddedFonts.Count);
        WordReadEmbeddedFont regRead = readDoc.EmbeddedFonts.Single(f => f.Variant == WordEmbeddedFontVariant.Regular);
        WordReadEmbeddedFont boldRead = readDoc.EmbeddedFonts.Single(f => f.Variant == WordEmbeddedFontVariant.Bold);
        Assert.AreEqual("MorionSans", regRead.FontName);
        Assert.AreEqual(regKey, regRead.FontKey);
        Assert.IsTrue(regRead.Subsetted);
        CollectionAssert.AreEqual(regularRaw, regRead.FontBytes);
        Assert.AreEqual(boldKey, boldRead.FontKey);
        Assert.IsFalse(boldRead.Subsetted);
        CollectionAssert.AreEqual(boldRaw, boldRead.FontBytes);
    }

    /// <summary>測試 WordFontObfuscator.TransformInPlace 對短於 32 位元組與空緩衝區之對稱反混淆與熱路徑零託管配置行為。</summary>
    [TestMethod]
    public void Given_ShortAndEmptyBuffers_When_TransformingWithWordFontObfuscator_Then_IsSymmetricAndZeroAllocInPlace()
    {
        // Arrange
        var key = new Guid("0A1B2C3D-4E5F-6071-8293-A4B5C6D7E8F9");
        byte[] original = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100];
        byte[] work = (byte[])original.Clone();
        WordFontObfuscator.TransformInPlace(new byte[40], key);

        // Act
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        WordFontObfuscator.TransformInPlace(Span<byte>.Empty, key);
        WordFontObfuscator.TransformInPlace(work, key);
        bool obfuscatedDiffers = !work.AsSpan().SequenceEqual(original);
        WordFontObfuscator.TransformInPlace(work, key);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        // Assert
        Assert.IsTrue(obfuscatedDiffers);
        CollectionAssert.AreEqual(original, work);
        Assert.AreEqual(0L, allocatedBytes);
    }

    /// <summary>測試內嵌 SmartTag 與封面屬性 CustomXml（cppr:CoverPageProperties），驗證雙版本零錯誤、完整往返讀取且 FullText 無重複文字。</summary>
    [TestMethod]
    public void Given_SmartTagsAndCoverPageProperties_When_BuildingAndReading_Then_RoundTripsWithoutDuplicatingFullTextAndPassesValidators()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("SmartTag & Cover").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithCoverPageProperties(cp =>
            {
                cp.PublishDate = "2026-06-01";
                cp.Abstract = "Executive architecture brief.";
                cp.CompanyAddress = "100 Enterprise Way";
                cp.CompanyPhone = "+1-555-0100";
                cp.CompanyFax = "+1-555-0199";
                cp.CompanyEmail = "docs@contoso.com";
            })
            .AddParagraph(p => p
                .AddText("Ticker: ")
                .AddSmartTag("MSFT", "urn:schemas-contoso:finance", "stockticker",
                    [new WordSmartTagProperty("exchange", "NASDAQ"), new WordSmartTagProperty("currency", "USD")], r => r.Bold())
                .AddText(" verified."));

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.AreEqual("Ticker: MSFT verified.", readDoc.Paragraphs[0].Text);
        Assert.AreEqual("Ticker: MSFT verified.", readDoc.FullText);
        Assert.AreEqual(1, readDoc.SmartTags.Count);
        WordReadSmartTag st = readDoc.SmartTags[0];
        Assert.AreEqual("urn:schemas-contoso:finance", st.Uri);
        Assert.AreEqual("stockticker", st.Element);
        Assert.AreEqual("MSFT", st.Text);
        Assert.AreEqual(2, st.Attributes.Count);
        Assert.AreEqual("NASDAQ", st.Attributes[0].Value);
        Assert.IsNotNull(readDoc.CoverPageProperties);
        Assert.AreEqual("2026-06-01", readDoc.CoverPageProperties.PublishDate);
        Assert.AreEqual("Executive architecture brief.", readDoc.CoverPageProperties.Abstract);
        Assert.AreEqual("100 Enterprise Way", readDoc.CoverPageProperties.CompanyAddress);
        Assert.AreEqual("+1-555-0100", readDoc.CoverPageProperties.CompanyPhone);
        Assert.AreEqual("+1-555-0199", readDoc.CoverPageProperties.CompanyFax);
        Assert.AreEqual("docs@contoso.com", readDoc.CoverPageProperties.CompanyEmail);
    }

    /// <summary>測試 Word 原生 SmartArt 5 組件（data/layout/colors/quickStyle/drawing）寫入、雙版本零錯誤與結構化讀取。</summary>
    [TestMethod]
    public void Given_SmartArtDiagram_When_BuildingAndReading_Then_EmitsFiveDiagramPartsWithFullParityAndZeroErrors()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Word SmartArt").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSmartArt(d =>
            {
                d.Layout = SmartArtLayoutKind.BasicProcess;
                d.AccentColorHex = "0F6CBD";
                d.Nodes.Add(new SmartArtNode("s1", "Discover"));
                d.Nodes.Add(new SmartArtNode("s2", "Design"));
                d.Nodes.Add(new SmartArtNode("s3", "Deliver"));
            }, caption: "Figure 1: Delivery Workflow");

        // Act
        byte[] docx = builder.ToBytes();
        IReadOnlyList<WordReadSmartArtDiagram> diagrams = MorionDocument.ReadWordSmartArtDiagrams(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsTrue(parts.ContainsKey("word/diagrams/data1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/diagrams/layout1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/diagrams/colors1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/diagrams/quickStyle1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/diagrams/drawing1.xml"));
        Assert.AreEqual(1, diagrams.Count);
        SmartArtReadDiagram readDiagram = diagrams[0].Diagram;
        Assert.AreEqual(SmartArtLayoutKind.BasicProcess, readDiagram.Layout);
        Assert.AreEqual("0F6CBD", readDiagram.AccentColorHex);
        Assert.AreEqual(3, readDiagram.Nodes.Count);
        Assert.AreEqual("Discover", readDiagram.Nodes[0].Text);
        Assert.AreEqual("Design", readDiagram.Nodes[1].Text);
        Assert.AreEqual("Deliver", readDiagram.Nodes[2].Text);
        Assert.IsTrue(readDiagram.FallbackShapeCount >= 3);
    }

    /// <summary>測試透過 WordTemplateEditor.UpdateSmartArtNodeText 更新 SmartArt 節點文字時，應同步更新 data1.xml 與 drawing1.xml 且維持零錯誤。</summary>
    [TestMethod]
    public void Given_WordDocWithSmartArt_When_UpdatingSmartArtNodeText_Then_UpdatesDataAndDrawingPartsWithZeroErrors()
    {
        // Arrange
        byte[] baseDoc = MorionDocument.CreateWord()
            .AddSmartArt(d =>
            {
                d.Layout = SmartArtLayoutKind.BasicCycle;
                d.Nodes.Add(new SmartArtNode("n1", "Plan"));
                d.Nodes.Add(new SmartArtNode("n2", "Build"));
                d.Nodes.Add(new SmartArtNode("n3", "Measure"));
            })
            .ToBytes();

        // Act
        byte[] updated = MorionDocument.UpdateWordSmartArtNodeText(baseDoc, nodeIndex: 1, newText: "Ship & Verify");
        IReadOnlyList<WordReadSmartArtDiagram> diagrams = MorionDocument.ReadWordSmartArtDiagrams(updated);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(updated);

        // Assert
        AssertValidWordBothVersions(updated);
        Assert.AreEqual(1, diagrams.Count);
        Assert.AreEqual("Ship & Verify", diagrams[0].Diagram.Nodes[1].Text);
        Assert.IsTrue(parts["word/diagrams/drawing1.xml"].ToString().Contains("Ship &amp; Verify", StringComparison.Ordinal));
    }

    /// <summary>測試對不存在之 SmartArt 節點索引呼叫 UpdateSmartArtNodeText 時，應拋出 ArgumentOutOfRangeException（反面測試）。</summary>
    [TestMethod]
    public void Given_OutOfRangeSmartArtNodeIndex_When_UpdatingSmartArtNodeText_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] baseDoc = MorionDocument.CreateWord().AddSmartArt(d => d.Nodes.Add(new SmartArtNode("n1", "Only Node"))).ToBytes();

        // Act
        Action act = () => _ = WordTemplateEditor.Open(baseDoc).UpdateSmartArtNodeText(nodeIndex: 5, newText: "Invalid");

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試 Word 內嵌 Extended Chart（cx:* Waterfall）與 3D Chart V2/V3（含內嵌 .xlsx、style/colors 與 userShapes），驗證雙版本零錯誤與讀寫一致。</summary>
    [TestMethod]
    public void Given_ExtendedChartAndChartV2WithCompanionParts_When_BuildingAndReading_Then_EmitsChartExAndWorkbookStyleDrawingPartsWithZeroErrors()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Word Charts Companion Suite").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddChart(c => c
                .Type(ChartType.Column3D)
                .Title("Quarterly 3D Revenue")
                .Categories(QuarterlyLabels)
                .AddSeries("FY26", RevenueValues)
                .With3DView(rotX: 20, rotY: 30, perspective: 35, rightAngleAxes: false)
                .WithDefaultStyleParts()
                .AddUserShape(new ChartUserShapeModel { FromX = 0.1, FromY = 0.1, ToX = 0.4, ToY = 0.25, Text = "Target +18%", FillHex = "EBF3FC", StrokeHex = "0F6CBD" }),
                widthInches: 6.0, heightInches: 3.5, align: TextAlignment.Center, caption: "Chart 1: 3D Revenue", embedWorkbook: true)
            .AddExtendedChart(cx =>
            {
                cx.ChartType = ExtendedChartType.Waterfall;
                cx.Title = "Cash Bridge";
                cx.ShowLegend = true;
                cx.Series.Add(new ExtendedChartSeries { Name = "USD M", Categories = WaterfallLabels, Values = WaterfallValues, SubtotalIndices = WaterfallSubtotals });
            });

        // Act
        byte[] docx = builder.ToBytes();
        IReadOnlyList<WordReadChart> charts = MorionDocument.ReadWordCharts(docx);
        IReadOnlyList<WordReadExtendedChart> extCharts = MorionDocument.ReadWordExtendedCharts(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);
        byte[]? embeddedXlsx = ReadBinaryEntry(docx, "word/embeddings/Microsoft_Excel_Worksheet1.xlsx");

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsTrue(parts.ContainsKey("word/charts/chart1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/charts/style1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/charts/colors1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/drawings/drawing1.xml"));
        Assert.IsTrue(parts.ContainsKey("word/charts/chartEx1.xml"));
        Assert.IsNotNull(embeddedXlsx);
        Assert.IsTrue(embeddedXlsx.Length > 0);
        Assert.AreEqual(1, charts.Count);
        WordReadChart rc = charts[0];
        Assert.AreEqual(ChartType.Column3D, rc.Chart.ChartType);
        Assert.AreEqual("Quarterly 3D Revenue", rc.Chart.Title);
        Assert.IsNotNull(rc.Chart.View3D);
        Assert.AreEqual(20, rc.Chart.View3D.RotX);
        Assert.AreEqual(30, rc.Chart.View3D.RotY);
        Assert.AreEqual("word/embeddings/Microsoft_Excel_Worksheet1.xlsx", rc.EmbeddedWorkbookPartPath);
        Assert.IsTrue(rc.HasStylePart);
        Assert.IsTrue(rc.HasColorStylePart);
        Assert.AreEqual(1, rc.UserShapes.Count);
        Assert.AreEqual("Target +18%", rc.UserShapes[0].Text);
        Assert.AreEqual(1, extCharts.Count);
        Assert.AreEqual(ExtendedChartType.Waterfall, extCharts[0].Chart.ChartType);
        Assert.AreEqual("Cash Bridge", extCharts[0].Chart.Title);
        Assert.AreEqual(4, extCharts[0].Chart.Series[0].Values.Count);
    }

    /// <summary>測試附加 PNG 與 JPEG 封裝縮圖（ThumbnailPart）時，應寫入 docProps/thumbnail.* 與根關聯、通過雙版本驗證並位元組一致讀回。</summary>
    [TestMethod]
    public void Given_PngAndJpegThumbnails_When_BuildingAndReading_Then_RoundTripsExactThumbnailBytesWithZeroErrors()
    {
        // Arrange
        byte[] pngThumb = OoxmlTestFixtures.CreateDeterministicPng(24, 18);
        byte[] jpgThumb = OoxmlTestFixtures.CreateMinimalJpegHeader(64, 48);

        // Act
        byte[] pngDocx = MorionDocument.CreateWord().WithThumbnail(pngThumb).AddParagraph("PNG thumb").ToBytes();
        byte[] jpgDocx = MorionDocument.CreateWord().WithThumbnail(jpgThumb).AddParagraph("JPEG thumb").ToBytes();
        WordReadDocument pngRead = MorionDocument.ReadWordDocument(pngDocx);
        WordReadDocument jpgRead = MorionDocument.ReadWordDocument(jpgDocx);

        // Assert
        AssertValidWordBothVersions(pngDocx);
        AssertValidWordBothVersions(jpgDocx);
        Assert.IsNotNull(ReadBinaryEntry(pngDocx, "docProps/thumbnail.png"));
        Assert.IsNotNull(ReadBinaryEntry(jpgDocx, "docProps/thumbnail.jpeg"));
        CollectionAssert.AreEqual(pngThumb, pngRead.ThumbnailBytes);
        CollectionAssert.AreEqual(jpgThumb, jpgRead.ThumbnailBytes);
    }

    /// <summary>測試傳入空陣列至 WithThumbnail 時，應拋出 ArgumentException（反面測試）。</summary>
    [TestMethod]
    public void Given_EmptyThumbnailBytes_When_ConfiguringWithThumbnail_Then_ThrowsArgumentException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord();

        // Act
        Action act = () => builder.WithThumbnail(Array.Empty<byte>());

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試所有章節與文件層級核心設定（含 SHA-512 writeProtection 密碼驗證、view/zoom/trackRevisions/docVars/compat/lnNumType/paperSrc/formProt）寫入與讀寫一致。</summary>
    [TestMethod]
    public void Given_AllSectionAndDocumentSettings_When_BuildingAndReading_Then_RoundTripsWriteProtectionHashAndAllSettingsWithZeroErrors()
    {
        // Arrange
        const string secret = "MorionWriteReserve!2026";
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Core Settings").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithPageSetup(ps => ps
                .LineNumbering(countBy: 5, start: 1, distanceTwips: 360, restart: WordLineNumberRestart.NewSection)
                .PaperSource(firstPageTray: 1, otherPagesTray: 4)
                .FormProtection(true))
            .WithWriteProtection(password: secret, recommended: true, spinCount: 2000)
            .AddDocumentVariable("ContractId", "CN-2026-088")
            .WithDocumentSettings(s =>
            {
                s.View = WordDocumentViewKind.Print;
                s.ZoomPercent = 115;
                s.ZoomPreset = WordZoomPreset.BestFit;
                s.TrackRevisions = true;
                s.DefaultTabStopPt = 36.0;
                s.HyphenationZonePt = 18.0;
                s.CharacterSpacingControl = WordCharacterSpacingControl.CompressPunctuation;
                s.BookFoldPrinting = true;
                s.MirrorMargins = true;
                s.UpdateFields = true;
                s.DecimalSymbol = ".";
                s.ListSeparator = ";";
                s.SpellingProofState = WordProofingState.Clean;
                s.GrammarProofState = WordProofingState.Dirty;
                s.AddCompatibilitySetting("compatibilityMode", "15");
            })
            .AddParagraph("Section settings sample.");

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        WordReadDocumentSettings? settings = MorionDocument.ReadWordDocumentSettings(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.IsNotNull(settings?.WriteProtection);
        Assert.IsTrue(settings.WriteProtection.Recommended);
        Assert.AreEqual("SHA-512", settings.WriteProtection.AlgorithmName);
        Assert.AreEqual(2000, settings.WriteProtection.SpinCount);
        Assert.IsTrue(OoxmlProtectionCrypto.VerifyPasswordHash(
            secret, settings.WriteProtection.HashValue!, settings.WriteProtection.SaltValue!,
            settings.WriteProtection.SpinCount!.Value, settings.WriteProtection.AlgorithmName!));
        Assert.IsFalse(OoxmlProtectionCrypto.VerifyPasswordHash(
            "WrongPassword", settings.WriteProtection.HashValue!, settings.WriteProtection.SaltValue!,
            settings.WriteProtection.SpinCount!.Value, settings.WriteProtection.AlgorithmName!));
        Assert.AreEqual("print", settings.View);
        Assert.AreEqual(115, settings.ZoomPercent);
        Assert.AreEqual("bestFit", settings.ZoomPreset);
        Assert.IsTrue(settings.TrackRevisions);
        Assert.AreEqual(36.0, settings.DefaultTabStopPt);
        Assert.AreEqual(18.0, settings.HyphenationZonePt);
        Assert.AreEqual("compressPunctuation", settings.CharacterSpacingControl);
        Assert.IsTrue(settings.BookFoldPrinting);
        Assert.IsTrue(settings.MirrorMargins);
        Assert.AreEqual(true, settings.UpdateFields);
        Assert.AreEqual(".", settings.DecimalSymbol);
        Assert.AreEqual(";", settings.ListSeparator);
        Assert.AreEqual("clean", settings.SpellingProofState);
        Assert.AreEqual("dirty", settings.GrammarProofState);
        Assert.AreEqual("15", settings.CompatibilitySettings[0].Value);
        Assert.AreEqual("CN-2026-088", readDoc.DocumentVariables["ContractId"]);
        WordReadSection sec = readDoc.Sections[0];
        Assert.IsNotNull(sec.LineNumbering);
        Assert.AreEqual(5, sec.LineNumbering.CountBy);
        Assert.AreEqual(1, sec.LineNumbering.Start);
        Assert.AreEqual(360, sec.LineNumbering.DistanceTwips);
        Assert.AreEqual("newSection", sec.LineNumbering.Restart);
        Assert.AreEqual(1, sec.PaperSourceFirstTray);
        Assert.AreEqual(4, sec.PaperSourceOtherTray);
        Assert.AreEqual(true, sec.FormProtection);
    }

    /// <summary>測試所有段落、文字 Run、表格與儲存格核心 w:* 屬性寫入、雙版本驗證與 100% 讀寫一致。</summary>
    [TestMethod]
    public void Given_AllCoreParagraphRunTableAndCellProperties_When_BuildingAndReading_Then_RoundTripsEveryCorePropertyWithZeroErrors()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Core W Tags").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph(p => p
                .ContextualSpacing().MirrorIndents().SuppressAutoHyphens().SuppressLineNumbers()
                .SnapToGrid(false).VerticalTextAlignment(WordParagraphVerticalTextAlignment.Center)
                .Kinsoku(false).OverflowPunctuation(false).TopLinePunctuation(true)
                .AutoSpaceEastAsiaAndLatin(false).AutoSpaceEastAsiaAndNumbers(true)
                .AddRun("Typography", r => r
                    .KerningPt(12.0).PositionPt(3.0).CharacterScale(125).Emphasis(WordEmphasisMark.Dot)
                    .Emboss().Imprint().Outline().TextShadow().SpecVanish().NoProof()))
            .AddTable(t => t
                .Align(TextAlignment.Center).RightToLeftVisual().CellSpacingPt(3.0).IndentPt(12.0)
                .Caption("Accessibility Table Title").Description("Summary of vertical and fit-text cells")
                .AddRow(r => r
                    .AddCell(c => c.Text("Vertical Cell").NoWrap().FitText().TextDirection(WordTableCellTextDirection.TopToBottomRightToLeft))
                    .AddCell(c => c.Text("Normal Cell"))));

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        WordReadParagraph para = readDoc.Paragraphs[0];
        Assert.IsTrue(para.ContextualSpacing);
        Assert.IsTrue(para.MirrorIndents);
        Assert.IsTrue(para.SuppressAutoHyphens);
        Assert.IsTrue(para.SuppressLineNumbers);
        Assert.AreEqual(false, para.SnapToGrid);
        Assert.AreEqual("center", para.VerticalTextAlignment);
        Assert.AreEqual(false, para.Kinsoku);
        Assert.AreEqual(false, para.OverflowPunctuation);
        Assert.AreEqual(true, para.TopLinePunctuation);
        Assert.AreEqual(false, para.AutoSpaceEastAsiaAndLatin);
        Assert.AreEqual(true, para.AutoSpaceEastAsiaAndNumbers);
        WordReadRun run = para.Runs[0];
        Assert.AreEqual(12.0, run.KerningPt);
        Assert.AreEqual(3.0, run.PositionPt);
        Assert.AreEqual(125, run.CharacterScalePercent);
        Assert.AreEqual("dot", run.EmphasisMark);
        Assert.IsTrue(run.IsEmboss);
        Assert.IsTrue(run.IsImprint);
        Assert.IsTrue(run.IsOutline);
        Assert.IsTrue(run.IsTextShadow);
        Assert.IsFalse(run.HasShadow);
        Assert.IsTrue(run.IsSpecVanish);
        Assert.IsTrue(run.IsNoProof);
        WordReadTable tbl = readDoc.Tables[0];
        Assert.AreEqual(TextAlignment.Center, tbl.Alignment);
        Assert.IsTrue(tbl.IsBidiVisual);
        Assert.AreEqual(60, tbl.CellSpacingTwips);
        Assert.AreEqual(240, tbl.IndentTwips);
        Assert.AreEqual("Accessibility Table Title", tbl.Caption);
        Assert.AreEqual("Summary of vertical and fit-text cells", tbl.Description);
        WordReadTableCell cell = tbl.Rows[0].Cells[0];
        Assert.IsTrue(cell.NoWrap);
        Assert.IsTrue(cell.FitText);
        Assert.AreEqual("tbRl", cell.TextDirection);
    }

    /// <summary>測試設定超出 1..600 合法範圍之字元寬度縮放百分比時，WordRunBuilder.CharacterScale 應拋出 ArgumentOutOfRangeException（反面測試）。</summary>
    [TestMethod]
    public void Given_InvalidCharacterScalePercent_When_ConfiguringRunCharacterScale_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var p = new WordParagraphBuilder();

        // Act
        Action act = () => p.AddRun("Bad", r => r.CharacterScale(750));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試區塊與內嵌 OMML 方程式、頁面背景色與可編輯範圍權限之完整讀回，並確保 FullText 向後相容。</summary>
    [TestMethod]
    public void Given_EquationsBackgroundAndEditableRanges_When_BuildingAndReading_Then_DecodesOmmlLatexAndKeepsFullTextCompatible()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Equations & Parity").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithBackgroundColor("F5F9FC")
            .AddEquation(@"\frac{a}{b} = c")
            .BeginEditableRange(id: 7, editorGroup: WordRangePermissionGroup.Everyone)
            .AddParagraph(p => p.AddText("Energy formula: ").AddEquation("E = mc^2"))
            .EndEditableRange(id: 7);

        // Act
        byte[] docx = builder.ToBytes();
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        AssertValidWordBothVersions(docx);
        Assert.AreEqual("F5F9FC", readDoc.BackgroundColorHex);
        Assert.AreEqual(1, readDoc.EditableRanges.Count);
        Assert.AreEqual("7", readDoc.EditableRanges[0].Id);
        Assert.AreEqual("everyone", readDoc.EditableRanges[0].EditorGroup);
        Assert.AreEqual(2, readDoc.Equations.Count);
        Assert.IsTrue(readDoc.Equations[0].IsDisplayMode);
        Assert.IsTrue(readDoc.Equations[0].Latex.Contains(@"\frac", StringComparison.Ordinal));
        Assert.IsFalse(readDoc.Equations[1].IsDisplayMode);
        Assert.IsTrue(readDoc.Equations[1].Latex.Contains('E', StringComparison.Ordinal));
        Assert.IsTrue(readDoc.FullText.Contains("Energy formula:", StringComparison.Ordinal));
    }

    /// <summary>測試對含內嵌 w:hyperlink 之段落錄製追蹤修訂時，應保留 w:hyperlink 包裝器並於其內寫入合法 w:del 與 w:ins，且通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_ParagraphWithHyperlink_When_RecordingTrackedChange_Then_PreservesHyperlinkWrapperAndPassesValidators()
    {
        // Arrange
        byte[] docx = CreateDocWithHyperlink();

        // Act
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            docx, paragraphIndex: 0, newText: "Visit New Portal today.", author: "Alice", timestampUtc: FixedRevisionUtc);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(tracked);
        XElement? hyperlink = parts["word/document.xml"].Descendants(W + "hyperlink").FirstOrDefault();

        // Assert
        AssertValidWordBothVersions(tracked);
        Assert.IsNotNull(hyperlink);
        Assert.IsTrue(hyperlink.Elements(W + "del").Any());
        Assert.IsTrue(hyperlink.Elements(W + "ins").Any());
    }

    /// <summary>測試接受內嵌 w:hyperlink 內之追蹤修訂時，應保留超連結元素並將顯示文字更新為新版文字。</summary>
    [TestMethod]
    public void Given_TrackedChangeInsideHyperlink_When_AcceptingAllRevisions_Then_KeepsHyperlinkIntactWithUpdatedText()
    {
        // Arrange
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            CreateDocWithHyperlink(), paragraphIndex: 0, newText: "Visit New Portal today.", author: "Alice", timestampUtc: FixedRevisionUtc);

        // Act
        byte[] accepted = MorionDocument.AcceptAllWordRevisions(tracked);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(accepted);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(accepted);

        // Assert
        AssertValidWordBothVersions(accepted);
        Assert.AreEqual("Visit New Portal today.", readDoc.Paragraphs[0].Text);
        Assert.IsTrue(parts["word/document.xml"].Descendants(W + "hyperlink").Any());
        Assert.IsTrue(readDoc.Paragraphs[0].Runs.Any(r => r.HyperlinkUri == "https://example.com/portal" && r.Text == "New Portal"));
    }

    /// <summary>測試拒絕內嵌 w:hyperlink 內之追蹤修訂時，應保留超連結元素並完整還原原始文字。</summary>
    [TestMethod]
    public void Given_TrackedChangeInsideHyperlink_When_RejectingAllRevisions_Then_KeepsHyperlinkIntactWithOriginalText()
    {
        // Arrange
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            CreateDocWithHyperlink(), paragraphIndex: 0, newText: "Visit New Portal today.", author: "Alice", timestampUtc: FixedRevisionUtc);

        // Act
        byte[] rejected = MorionDocument.RejectAllWordRevisions(tracked);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(rejected);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(rejected);

        // Assert
        AssertValidWordBothVersions(rejected);
        Assert.AreEqual("Visit Old Portal today.", readDoc.Paragraphs[0].Text);
        Assert.IsTrue(parts["word/document.xml"].Descendants(W + "hyperlink").Any());
        Assert.IsTrue(readDoc.Paragraphs[0].Runs.Any(r => r.HyperlinkUri == "https://example.com/portal" && r.Text == "Old Portal"));
    }

    /// <summary>測試對含內嵌 w:sdt 內容控制項之段落錄製追蹤修訂時，應保留 w:sdt 與 w:sdtPr 包裝器並於 w:sdtContent 內記錄修訂且通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_ParagraphWithInlineSdtContentControl_When_RecordingTrackedChange_Then_PreservesSdtWrapperAndPassesValidators()
    {
        // Arrange
        byte[] docx = BuildDocWithInlineSdtParagraph("Client: ", "client_name", "Contoso Ltd", " (Active)");

        // Act
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            docx, paragraphIndex: 0, newText: "Client: Fabrikam Inc (Active)", author: "Bob", timestampUtc: FixedRevisionUtc);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(tracked);
        XElement? sdt = parts["word/document.xml"].Descendants(W + "sdt").FirstOrDefault();
        XElement? sdtContent = sdt?.Element(W + "sdtContent");

        // Assert
        AssertValidWordBothVersions(tracked);
        Assert.IsNotNull(sdt);
        Assert.AreEqual("client_name", (string?)sdt.Element(W + "sdtPr")?.Element(W + "tag")?.Attribute(W + "val"));
        Assert.IsNotNull(sdtContent);
        Assert.IsTrue(sdtContent.Elements(W + "del").Any());
        Assert.IsTrue(sdtContent.Elements(W + "ins").Any());
    }

    /// <summary>測試接受內嵌 w:sdt 內容控制項內之追蹤修訂時，應保留內容控制項且內容更新為新版文字。</summary>
    [TestMethod]
    public void Given_TrackedChangeInsideInlineSdt_When_AcceptingAllRevisions_Then_KeepsSdtIntactWithUpdatedText()
    {
        // Arrange
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            BuildDocWithInlineSdtParagraph("Client: ", "client_name", "Contoso Ltd", " (Active)"),
            paragraphIndex: 0, newText: "Client: Fabrikam Inc (Active)", author: "Bob", timestampUtc: FixedRevisionUtc);

        // Act
        byte[] accepted = MorionDocument.AcceptAllWordRevisions(tracked);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(accepted);

        // Assert
        AssertValidWordBothVersions(accepted);
        Assert.AreEqual("Client: Fabrikam Inc (Active)", readDoc.Paragraphs[0].Text);
        Assert.AreEqual(1, readDoc.ContentControls.Count);
        Assert.AreEqual("client_name", readDoc.ContentControls[0].Tag);
        Assert.AreEqual("Fabrikam Inc", readDoc.ContentControls[0].Text);
    }

    /// <summary>測試拒絕內嵌 w:sdt 內容控制項內之追蹤修訂時，應保留內容控制項且還原原始文字。</summary>
    [TestMethod]
    public void Given_TrackedChangeInsideInlineSdt_When_RejectingAllRevisions_Then_KeepsSdtIntactWithOriginalText()
    {
        // Arrange
        byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
            BuildDocWithInlineSdtParagraph("Client: ", "client_name", "Contoso Ltd", " (Active)"),
            paragraphIndex: 0, newText: "Client: Fabrikam Inc (Active)", author: "Bob", timestampUtc: FixedRevisionUtc);

        // Act
        byte[] rejected = MorionDocument.RejectAllWordRevisions(tracked);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(rejected);

        // Assert
        AssertValidWordBothVersions(rejected);
        Assert.AreEqual("Client: Contoso Ltd (Active)", readDoc.Paragraphs[0].Text);
        Assert.AreEqual(1, readDoc.ContentControls.Count);
        Assert.AreEqual("client_name", readDoc.ContentControls[0].Tag);
        Assert.AreEqual("Contoso Ltd", readDoc.ContentControls[0].Text);
    }

    /// <summary>測試讀取含巨集組件（vbaProject.bin）之檔案時，安全防護仍維持拒收並拋出 NotSupportedException（安全反面測試）。</summary>
    [TestMethod]
    public void Given_MacroEnabledDocmArchive_When_ReadingWordDocument_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] docmBytes = InjectVbaProjectPart(MorionDocument.CreateWord().AddParagraph("Safe body").ToBytes());

        // Act
        Action act = () => _ = MorionDocument.ReadWordDocument(docmBytes);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    private static byte[] CreateDocWithHyperlink() =>
        MorionDocument.CreateWord()
            .AddParagraph(p => p.AddText("Visit ").AddHyperlink("Old Portal", "https://example.com/portal").AddText(" today."))
            .ToBytes();

    private static void AssertValidWordBothVersions(byte[] docxBytes)
    {
        List<string> errors2021 = ValidateWord(docxBytes, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docxBytes, FileFormatVersions.Microsoft365);
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
    }

    private static byte[] BuildDocWithInlineSdtParagraph(string prefix, string tag, string sdtValue, string suffix)
    {
        byte[] baseDoc = MorionDocument.CreateWord().AddParagraph("placeholder").ToBytes();
        using var inMs = new MemoryStream(baseDoc, writable: false);
        using var outMs = new MemoryStream();
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                ZipArchiveEntry dest = outZip.CreateEntry(entry.FullName);
                using Stream srcStream = entry.Open();
                using Stream dstStream = dest.Open();
                if (string.Equals(entry.FullName.Replace('\\', '/'), "word/document.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument xdoc = OoxmlXmlSecurity.LoadSecureXDocument(srcStream);
                    XElement p = xdoc.Descendants(W + "p").First();
                    p.RemoveNodes();
                    p.Add(
                        new XElement(W + "r", new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), prefix)),
                        new XElement(W + "sdt",
                            new XElement(W + "sdtPr", new XElement(W + "tag", new XAttribute(W + "val", tag)), new XElement(W + "id", new XAttribute(W + "val", "202601")), new XElement(W + "text")),
                            new XElement(W + "sdtContent", new XElement(W + "r", new XElement(W + "t", sdtValue)))),
                        new XElement(W + "r", new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), suffix)));
                    xdoc.Save(dstStream);
                }
                else
                {
                    srcStream.CopyTo(dstStream);
                }
            }
        }

        return outMs.ToArray();
    }

    private static byte[] InjectVbaProjectPart(byte[] docxBytes)
    {
        using var inMs = new MemoryStream(docxBytes, writable: false);
        using var outMs = new MemoryStream();
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                using Stream srcStream = entry.Open();
                using Stream dstStream = outZip.CreateEntry(entry.FullName).Open();
                srcStream.CopyTo(dstStream);
            }

            using Stream vbaStream = outZip.CreateEntry("word/vbaProject.bin").Open();
            vbaStream.Write([0xD0, 0xCF, 0x11, 0xE0]);
        }

        return outMs.ToArray();
    }

    private static List<string> ValidateWord(byte[] docxBytes, FileFormatVersions version)
    {
        using var ms = new MemoryStream(docxBytes, writable: false);
        using WordprocessingDocument pkg = WordprocessingDocument.Open(ms, isEditable: false);
        var validator = new OpenXmlValidator(version);
        var errors = new List<string>();
        foreach (ValidationErrorInfo err in validator.Validate(pkg))
        {
            errors.Add($"{err.Part?.Uri}: {err.ErrorType} - {err.Description} (Path: {err.Path?.XPath})");
        }

        return errors;
    }

    private static Dictionary<string, XDocument> ReadAllXmlParts(byte[] packageBytes)
    {
        var result = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(packageBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                result[entry.FullName.Replace('\\', '/')] = OoxmlXmlSecurity.LoadSecureXDocument(s);
            }
        }

        return result;
    }

    private static byte[]? ReadBinaryEntry(byte[] packageBytes, string normalizedPartPath)
    {
        using var ms = new MemoryStream(packageBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (string.Equals(entry.FullName.Replace('\\', '/'), normalizedPartPath, StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                return copy.ToArray();
            }
        }

        return null;
    }
}
