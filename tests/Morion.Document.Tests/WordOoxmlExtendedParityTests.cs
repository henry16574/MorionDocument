using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 WordprocessingML (<c>.docx</c>) 進階企業功能（現代執行緒註解與人員清單、浮動繞圖與裁切、
/// DrawingML 圖案／文字方塊／群組、富格式註腳與章節附註、自訂與圖片編號、FontTable／altChunk／MailMerge、
/// 自訂與延伸檔案屬性、傳統表單欄位 <c>w:ffData</c>、書目引用 <c>b:Sources</c> 與 <c>w14</c> 文字特效）
/// 之寫入、讀取、範本編輯與雙版本 <see cref="OpenXmlValidator"/> 零錯誤合規性。
/// </summary>
[TestClass]
public sealed class WordOoxmlExtendedParityTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static readonly string[] CustomNumberItems = ["Item One", "Item Two"];
    private static readonly string[] PictureBulletItems = ["Bullet Alpha", "Bullet Beta"];
    private static readonly string[] TierEntries = ["Standard", "Pro", "Enterprise"];

    /// <summary>
    /// 測試現代執行緒註解（含多段落富格式內容、回覆串接、已解決標記與人員清單）寫入、雙版本驗證零錯誤與往返讀取。
    /// </summary>
    [TestMethod]
    public void Given_ThreadedCommentsWithRepliesAndPeople_When_BuildingAndReading_Then_EmitsW15W16PartsAndPassesBothValidators()
    {
        // Arrange
        var rootOpts = new WordThreadedCommentOptions
        {
            Author = "Alice",
            Initials = "AL",
            UserId = "alice@contoso.com",
            DateUtc = OoxmlTestFixtures.FixedUtc,
            IsResolved = false
        };
        rootOpts.AddParagraph(p => p.AddRun("Primary ", r => r.Bold()).AddText("review note."))
                .AddParagraph("Second paragraph of root comment.");

        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Threaded Comments").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddThreadedComment("Clause 4.2", rootOpts, out int rootId)
            .AddCommentReply(rootId, "Bob", "Addressed in v2.", isResolved: true, userId: "bob@contoso.com", dateUtc: OoxmlTestFixtures.FixedUtc);

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.IsTrue(parts.ContainsKey("word/commentsExtended.xml"));
        Assert.IsTrue(parts.ContainsKey("word/commentsIds.xml"));
        Assert.IsTrue(parts.ContainsKey("word/commentsExtensible.xml"));
        Assert.IsTrue(parts.ContainsKey("word/people.xml"));

        Assert.AreEqual(2, readDoc.ThreadedComments.Count);
        WordReadThreadedCommentInfo root = readDoc.ThreadedComments[0];
        WordReadThreadedCommentInfo reply = readDoc.ThreadedComments[1];
        Assert.AreEqual("Alice", root.Author);
        Assert.IsNull(root.ParentParaId);
        Assert.IsFalse(root.IsResolved);
        Assert.AreEqual(2, root.Paragraphs.Count);
        Assert.IsFalse(string.IsNullOrEmpty(root.ParaId));
        Assert.IsFalse(string.IsNullOrEmpty(root.DurableId));

        Assert.AreEqual("Bob", reply.Author);
        Assert.AreEqual(root.ParaId, reply.ParentParaId);
        Assert.AreEqual(root.CommentId, reply.ParentCommentId);
        Assert.IsTrue(reply.IsResolved);

        Assert.AreEqual(2, readDoc.People.Count);
        Assert.IsTrue(readDoc.People.Any(p => p.Author == "Alice" && p.UserId == "alice@contoso.com"));
        Assert.IsTrue(readDoc.People.Any(p => p.Author == "Bob" && p.UserId == "bob@contoso.com"));
    }

    /// <summary>
    /// 測試 WordTemplateEditor.AddCommentReply 與 ResolveComment 於既有文件新增執行緒回覆並標記已解決，且通過雙版本驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordDocWithRootComment_When_TemplateEditorRepliesAndResolves_Then_UpdatesThreadPartsAndPassesValidators()
    {
        // Arrange
        byte[] baseDoc = MorionDocument.CreateWord()
            .AddParagraph(p => p.AddComment("Budget line", "Please confirm Q4 figure.", "Alice", dateUtc: OoxmlTestFixtures.FixedUtc))
            .ToBytes();

        // Act
        byte[] updated = WordTemplateEditor.Open(baseDoc)
            .AddCommentReply(1, "Charlie", "Confirmed with finance.", userId: "charlie@contoso.com", dateUtc: OoxmlTestFixtures.FixedUtc)
            .ResolveComment(1, resolved: true)
            .ToBytes();
        List<string> errors2021 = ValidateWord(updated, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(updated, FileFormatVersions.Microsoft365);
        IReadOnlyList<WordReadThreadedCommentInfo> threads = MorionDocument.ReadWordThreadedComments(updated);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(2, threads.Count);
        Assert.IsTrue(threads[0].IsResolved);
        Assert.AreEqual(threads[0].ParaId, threads[1].ParentParaId);
        Assert.AreEqual(threads[0].CommentId, threads[1].ParentCommentId);
        StringAssert.Contains(threads[1].Text, "Confirmed with finance.");
    }

    /// <summary>
    /// 測試針對不存在之註解編號呼叫 WordTemplateEditor.ResolveComment 時應拋出 InvalidOperationException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_MissingCommentId_When_TemplateEditorResolvesComment_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddParagraph(p => p.AddComment("Target", "Only comment 1."))
            .ToBytes();
        WordTemplateEditor editor = WordTemplateEditor.Open(docx);

        // Act
        Action act = () => editor.ResolveComment(99);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試浮動繞圖（Square/Tight/TopAndBottom/Through/BehindText）與圖片裁切（a:srcRect）之寫入、雙版本驗證與往返讀取。
    /// </summary>
    [TestMethod]
    public void Given_FloatingWrappedAndCroppedImages_When_BuildingAndReading_Then_EmitsAllWrapModesAndSrcRectWithZeroValidatorErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddImage(png, i => i.WidthInches(1.5).Wrap(WordImageWrapStyle.Square, WordImageWrapSide.Left).Crop(10, 5, 15, 10))
            .AddImage(png, i => i.WidthInches(1.2).Wrap(WordImageWrapStyle.Tight))
            .AddImage(png, i => i.WidthInches(1.2).Wrap(WordImageWrapStyle.TopAndBottom))
            .AddImage(png, i => i.WidthInches(1.2).Wrap(WordImageWrapStyle.Through))
            .AddImage(png, i => i.WidthInches(1.2).Floating(f =>
            {
                f.WrapStyle = WordImageWrapStyle.BehindText;
                f.HorizontalOffsetInches = 0.5;
                f.VerticalOffsetInches = 0.25;
            }));

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(5, readDoc.Images.Count);
        Assert.IsTrue(readDoc.Images.All(img => img.IsFloating));
        Assert.AreEqual("square", readDoc.Images[0].WrapStyle);
        Assert.AreEqual(10.0, readDoc.Images[0].CropLeftPercent);
        Assert.AreEqual(5.0, readDoc.Images[0].CropTopPercent);
        Assert.AreEqual(15.0, readDoc.Images[0].CropRightPercent);
        Assert.AreEqual(10.0, readDoc.Images[0].CropBottomPercent);
        Assert.AreEqual("tight", readDoc.Images[1].WrapStyle);
        Assert.AreEqual("topAndBottom", readDoc.Images[2].WrapStyle);
        Assert.AreEqual("through", readDoc.Images[3].WrapStyle);
        Assert.AreEqual("behindText", readDoc.Images[4].WrapStyle);
    }

    /// <summary>
    /// 測試圖片左右裁切百分比總和達 100% 以上時，WordImageBuilder.Crop 應拋出 ArgumentOutOfRangeException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidCropPercentages_When_ConfiguringWordImage_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var img = new WordImageBuilder();

        // Act
        Action act = () => img.Crop(60.0, 0.0, 45.0, 0.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試 DrawingML 圖案／文字方塊（wps:wsp）與圖案群組（wpg:wgp）搭配 mc:AlternateContent 與 VML Fallback，
    /// 確認通過雙版本驗證且 WordDocumentReader 不重複讀取 Fallback 文字方塊。
    /// </summary>
    [TestMethod]
    public void Given_DrawingMlShapesTextBoxesAndGroups_When_BuildingAndReading_Then_EmitsAlternateContentWithoutDuplicateTextBoxesAndZeroErrors()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddDrawingShape(s =>
            {
                s.Name = "CalloutBox";
                s.Preset = WordDrawingShapePreset.RoundedRectangle;
                s.WidthInches = 2.5;
                s.HeightInches = 1.0;
                s.FillColorHex = "E8F0FE";
                s.BorderColorHex = "0F6CBD";
                s.AddParagraph(p => p.AddRun("Executive ", r => r.Bold()).AddText("Summary Box"));
                s.Floating(f => f.WrapStyle = WordImageWrapStyle.Square);
            })
            .AddDrawingShapeGroup(g =>
            {
                g.Name = "DiagramGroup";
                g.WidthInches = 4.0;
                g.HeightInches = 1.2;
                g.AddShape(c =>
                {
                    c.Name = "StepA";
                    c.Preset = WordDrawingShapePreset.Rectangle;
                    c.WidthInches = 1.5;
                    c.HeightInches = 1.0;
                    c.GroupOffsetXInches = 0.0;
                    c.Text = "Input Stage";
                });
                g.AddShape(c =>
                {
                    c.Name = "StepB";
                    c.Preset = WordDrawingShapePreset.Ellipse;
                    c.WidthInches = 1.5;
                    c.HeightInches = 1.0;
                    c.GroupOffsetXInches = 2.2;
                    c.FillColorHex = "DFF6DD";
                    c.Text = "Output Stage";
                });
            });

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(2, readDoc.Shapes.Count);

        WordReadDrawingShape single = readDoc.Shapes[0];
        Assert.AreEqual("CalloutBox", single.Name);
        Assert.AreEqual("roundRect", single.Preset);
        Assert.IsTrue(single.IsTextBox);
        Assert.IsFalse(single.IsGroup);
        Assert.AreEqual("E8F0FE", single.FillColorHex);
        Assert.AreEqual("Executive Summary Box", single.Text);

        WordReadDrawingShape group = readDoc.Shapes[1];
        Assert.AreEqual("DiagramGroup", group.Name);
        Assert.IsTrue(group.IsGroup);
        Assert.AreEqual(2, group.Children.Count);
        Assert.AreEqual("Input Stage", group.Children[0].Text);
        Assert.AreEqual("Output Stage", group.Children[1].Text);

        // Only Choice branch textboxes are extracted (1 single + 2 children = 3; no Fallback duplicates).
        Assert.AreEqual(3, readDoc.TextBoxes.Count);
    }

    /// <summary>
    /// 測試加入不含任何子圖案之空群組時，AddDrawingShapeGroup 應拋出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyShapeGroup_When_AddingToWordBuilder_Then_ThrowsArgumentException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord();
        var emptyGroup = new WordDrawingShapeGroupDefinition { Name = "Empty" };

        // Act
        Action act = () => builder.AddDrawingShapeGroup(emptyGroup);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試多段落富格式註腳與章節附註搭配文件級與分節級 footnotePr/endnotePr 設定，通過雙版本驗證與往返讀取。
    /// </summary>
    [TestMethod]
    public void Given_RichMultiParagraphFootnotesEndnotesAndNoteProperties_When_BuildingAndReading_Then_RoundTripsAndPassesBothValidators()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .WithFootnoteProperties(fp =>
            {
                fp.FootnotePosition = WordFootnotePosition.BeneathText;
                fp.NumberFormat = WordPageNumberingFormat.Decimal;
                fp.StartNumber = 1;
                fp.RestartRule = WordNoteNumberRestart.EachSection;
            })
            .WithEndnoteProperties(ep =>
            {
                ep.EndnotePosition = WordEndnotePosition.DocumentEnd;
                ep.NumberFormat = WordPageNumberingFormat.LowerRoman;
                ep.StartNumber = 1;
                ep.RestartRule = WordNoteNumberRestart.Continuous;
            })
            .WithPageSetup(ps => ps
                .FootnoteProperties(fp => { fp.FootnotePosition = WordFootnotePosition.PageBottom; fp.NumberFormat = WordPageNumberingFormat.UpperLetter; })
                .EndnoteProperties(ep => { ep.EndnotePosition = WordEndnotePosition.SectionEnd; ep.NumberFormat = WordPageNumberingFormat.LowerRoman; }))
            .AddParagraph("Main thesis statement")
            .AddRichFootnote(
                p => p.AddRun("Source A: ", r => r.Bold()).AddText("First footnote paragraph."),
                p => p.AddText("Second footnote paragraph."))
            .AddRichEndnote(
                p => p.AddRun("Appendix Note: ", r => r.Italic()).AddText("First endnote paragraph."),
                p => p.AddText("Second endnote paragraph."));

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(1, readDoc.Footnotes.Count);
        Assert.AreEqual(2, readDoc.Footnotes[0].Paragraphs.Count);
        StringAssert.Contains(readDoc.Footnotes[0].Text, "First footnote paragraph.");
        StringAssert.Contains(readDoc.Footnotes[0].Text, "Second footnote paragraph.");

        Assert.AreEqual(1, readDoc.Endnotes.Count);
        Assert.AreEqual(2, readDoc.Endnotes[0].Paragraphs.Count);
        StringAssert.Contains(readDoc.Endnotes[0].Text, "First endnote paragraph.");
        StringAssert.Contains(readDoc.Endnotes[0].Text, "Second endnote paragraph.");

        Assert.IsNotNull(readDoc.FootnoteProperties);
        Assert.AreEqual("beneathText", readDoc.FootnoteProperties.Position);
        Assert.AreEqual("eachSect", readDoc.FootnoteProperties.RestartRule);
        Assert.IsNotNull(readDoc.EndnoteProperties);
        Assert.AreEqual("docEnd", readDoc.EndnoteProperties.Position);
        Assert.AreEqual("lowerRoman", readDoc.EndnoteProperties.NumberFormat);
    }

    /// <summary>
    /// 測試自訂編號格式（w:numFmt w:val="custom"）與圖片項目符號（w:numPicBullet + numbering.xml.rels），通過雙版本驗證與讀取。
    /// </summary>
    [TestMethod]
    public void Given_CustomNumberingFormatAndPictureBullets_When_BuildingAndReading_Then_EmitsNumPicBulletAndCustomFormatWithZeroErrors()
    {
        // Arrange
        byte[] bulletPng = OoxmlTestFixtures.CreateDeterministicPng(12, 12);
        var customDef = new WordCustomNumberingDefinition
        {
            NumberFormat = "custom",
            CustomFormatPattern = "0001",
            LevelText = "REQ-%1",
            StartAt = 1
        };

        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddCustomNumberedList(customDef, CustomNumberItems)
            .AddPictureBulletList(bulletPng, PictureBulletItems, bulletSizePt: 11.0);

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        XDocument numXml = parts["word/numbering.xml"];
        Assert.AreEqual(1, numXml.Descendants(W + "numPicBullet").Count());
        Assert.AreEqual(1, numXml.Descendants(W + "lvlPicBulletId").Count());
        Assert.IsTrue(parts.ContainsKey("word/_rels/numbering.xml.rels"));
        Assert.IsTrue(numXml.Descendants(W + "numFmt").Any(e =>
            (string?)e.Attribute(W + "val") == "custom" && (string?)e.Attribute(W + "format") == "0001"));
        Assert.AreEqual("custom", readDoc.Paragraphs[0].NumberingFormat);
        Assert.AreEqual("REQ-%1", readDoc.Paragraphs[0].NumberingLevelText);
        Assert.AreEqual("bullet", readDoc.Paragraphs[2].NumberingFormat);
    }

    /// <summary>
    /// 測試 FontTablePart（word/fontTable.xml）、多格式 w:altChunk（HTML/RTF/DOCX）與原生 w:mailMerge 設定，通過雙版本驗證與讀取。
    /// </summary>
    [TestMethod]
    public void Given_FontTableAltChunksAndMailMerge_When_BuildingAndReading_Then_EmitsPartsAndSettingsWithZeroValidatorErrors()
    {
        // Arrange
        byte[] embeddedDocx = MorionDocument.CreateWord().AddParagraph("Embedded chunk document").ToBytes();
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddFontTableEntry(new WordFontTableEntry("Aptos", "00", "swiss", "variable", "020B0502020204030204"))
            .AddParagraph("Before chunks")
            .AddAltChunkHtml("<html><body><p>Embedded HTML snippet</p></body></html>")
            .AddAltChunkRtf(@"{\rtf1\ansi Embedded RTF snippet}")
            .AddAltChunkDocx(embeddedDocx)
            .WithMailMerge(mm =>
            {
                mm.MainDocumentType = WordMailMergeMainDocumentType.FormLetters;
                mm.DataType = WordMailMergeDataType.Spreadsheet;
                mm.DataSourceUri = "https://data.contoso.example/recipients.xlsx";
                mm.Query = "SELECT * FROM [Recipients$]";
                mm.LinkToQuery = true;
                mm.DoNotSuppressBlankLines = true;
            });

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.IsTrue(readDoc.FontTable.Any(f => f.Name == "Aptos" && f.Family == "swiss"));
        Assert.IsTrue(readDoc.FontTable.Any(f => f.Name == "Segoe UI"));

        Assert.AreEqual(3, readDoc.AltChunks.Count);
        Assert.AreEqual("text/html", readDoc.AltChunks[0].ContentType);
        Assert.AreEqual("application/rtf", readDoc.AltChunks[1].ContentType);
        Assert.AreEqual("application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml", readDoc.AltChunks[2].ContentType);

        Assert.IsNotNull(readDoc.MailMerge);
        Assert.AreEqual("formLetters", readDoc.MailMerge.MainDocumentType);
        Assert.AreEqual("spreadsheet", readDoc.MailMerge.DataType);
        Assert.AreEqual("https://data.contoso.example/recipients.xlsx", readDoc.MailMerge.DataSourceUri);
        Assert.AreEqual("SELECT * FROM [Recipients$]", readDoc.MailMerge.Query);
        Assert.IsTrue(readDoc.MailMerge.LinkToQuery);
    }

    /// <summary>
    /// 測試傳入空位元組陣列建立 w:altChunk 時，AddAltChunk 應拋出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyAltChunkBytes_When_AddingAltChunk_Then_ThrowsArgumentException()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord();

        // Act
        Action act = () => builder.AddAltChunk(WordAltChunkFormat.Html, Array.Empty<byte>());

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試透過 OoxmlCustomPropertiesCodec 寫入與更新五種型別之 docProps/custom.xml 與延伸 docProps/app.xml，通過雙版本驗證與往返讀取。
    /// </summary>
    [TestMethod]
    public void Given_CustomAndExtendedFileProperties_When_BuildingEditingAndReadingWord_Then_RoundTripsAllFiveTypesAndAppPropsWithZeroErrors()
    {
        // Arrange
        byte[] initial = MorionDocument.CreateWord()
            .WithMetadata(m => m
                .Title("Enterprise Spec")
                .WithCompany("Contoso Corp")
                .WithManager("Grace Hopper")
                .WithTemplate("Corporate.dotx")
                .WithHyperlinkBase("https://intranet.contoso.example/")
                .WithDocSecurity(2)
                .AddCustomProperty("ProjectCode", "MOR-2026")
                .AddCustomProperty("BuildNumber", 77)
                .AddCustomProperty("Confidence", 99.5)
                .AddCustomProperty("Approved", true)
                .AddCustomProperty("ReleaseDate", OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Document body")
            .ToBytes();

        // Act
        byte[] edited = WordTemplateEditor.Open(initial)
            .SetCustomProperty("BuildNumber", 88)
            .SetCustomProperty("Reviewer", "Linus")
            .SetExtendedProperties(m => m.WithCompany("Fabrikam Holdings"))
            .ToBytes();
        List<string> errors2021 = ValidateWord(edited, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(edited, FileFormatVersions.Microsoft365);
        IReadOnlyList<DocumentCustomProperty> customProps = MorionDocument.ReadWordCustomProperties(edited);
        DocumentExtendedProperties? appProps = MorionDocument.ReadWordExtendedProperties(edited);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(6, customProps.Count);
        Assert.AreEqual("MOR-2026", customProps.Single(p => p.Name == "ProjectCode").StringValue);
        Assert.AreEqual(88, customProps.Single(p => p.Name == "BuildNumber").Int32Value);
        Assert.AreEqual(99.5, customProps.Single(p => p.Name == "Confidence").DoubleValue);
        Assert.AreEqual(true, customProps.Single(p => p.Name == "Approved").BooleanValue);
        Assert.AreEqual(OoxmlTestFixtures.FixedUtc, customProps.Single(p => p.Name == "ReleaseDate").DateTimeValue);
        Assert.AreEqual("Linus", customProps.Single(p => p.Name == "Reviewer").StringValue);

        Assert.IsNotNull(appProps);
        Assert.AreEqual("Fabrikam Holdings", appProps.Company);
        Assert.AreEqual("Grace Hopper", appProps.Manager);
        Assert.AreEqual("Corporate.dotx", appProps.Template);
        Assert.AreEqual("https://intranet.contoso.example/", appProps.HyperlinkBase);
        Assert.AreEqual(2, appProps.DocSecurity);
    }

    /// <summary>
    /// 測試傳統 Word 表單欄位（w:ffData：textInput、checkBox、ddList）之寫入、雙版本驗證零錯誤與往返讀取。
    /// </summary>
    [TestMethod]
    public void Given_LegacyFormFieldsTextCheckBoxAndDropDown_When_BuildingAndReading_Then_EmitsFfDataAndRoundTripsWithZeroValidatorErrors()
    {
        // Arrange
        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddLegacyFormField(f =>
            {
                f.Kind = WordLegacyFormFieldKind.TextInput;
                f.Name = "ApplicantName";
                f.DefaultText = "Ada Lovelace";
                f.TextValue = "Ada Lovelace";
                f.MaxLength = 80;
                f.HelpText = "Enter full name";
                f.StatusText = "Full legal name";
            }, labelPrefix: "Name: ")
            .AddLegacyFormField(f =>
            {
                f.Kind = WordLegacyFormFieldKind.CheckBox;
                f.Name = "AcceptTerms";
                f.Checked = true;
                f.CalculateOnExit = true;
            }, labelPrefix: "Terms: ")
            .AddLegacyFormField(f =>
            {
                f.Kind = WordLegacyFormFieldKind.DropDownList;
                f.Name = "LicenseTier";
                f.AddListEntries(TierEntries);
                f.SelectedIndex = 2;
            }, labelPrefix: "Tier: ");

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(3, readDoc.LegacyFormFields.Count);

        WordReadLegacyFormField textFf = readDoc.LegacyFormFields[0];
        Assert.AreEqual(WordLegacyFormFieldKind.TextInput, textFf.Kind);
        Assert.AreEqual("ApplicantName", textFf.Name);
        Assert.AreEqual("Ada Lovelace", textFf.TextValue);
        Assert.AreEqual(80, textFf.MaxLength);

        WordReadLegacyFormField checkFf = readDoc.LegacyFormFields[1];
        Assert.AreEqual(WordLegacyFormFieldKind.CheckBox, checkFf.Kind);
        Assert.AreEqual("AcceptTerms", checkFf.Name);
        Assert.AreEqual(true, checkFf.Checked);

        WordReadLegacyFormField dropFf = readDoc.LegacyFormFields[2];
        Assert.AreEqual(WordLegacyFormFieldKind.DropDownList, dropFf.Kind);
        Assert.AreEqual("LicenseTier", dropFf.Name);
        Assert.AreEqual(2, dropFf.SelectedIndex);
        Assert.AreEqual("Enterprise", dropFf.TextValue);
        Assert.AreEqual(3, dropFf.ListEntries.Count);
    }

    /// <summary>
    /// 測試 ECMA-376 書目來源（b:Sources CustomXml）、CITATION 欄位與 w14 文字特效（glow/shadow/reflection），通過雙版本驗證與讀取。
    /// </summary>
    [TestMethod]
    public void Given_BibliographySourcesCitationsAndW14TextEffects_When_BuildingAndReading_Then_EmitsSourcesXmlAndEffectsWithZeroValidatorErrors()
    {
        // Arrange
        var knuth = new WordBibliographySource("Knu97", "The Art of Computer Programming", WordBibliographySourceType.Book)
        {
            Year = "1997",
            City = "Reading",
            Publisher = "Addison-Wesley"
        }.AddAuthor("Donald", "Knuth", "E.");

        WordDocumentBuilder builder = MorionDocument.CreateWord()
            .AddBibliographySource(knuth)
            .AddParagraph(p => p
                .AddRun("Highlighted Claim ", r => r
                    .Bold()
                    .Glow(8.0, "0F6CBD", 40.0)
                    .Shadow(4.0, 3.0, 45.0, "000000", 43.0)
                    .Reflection(0.5, 50.0, 0.3, 55.0, 0.0))
                .AddCitation("Knu97", "(Knuth, 1997)"));

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(1, readDoc.BibliographySources.Count);
        WordReadBibliographySource src = readDoc.BibliographySources[0];
        Assert.AreEqual("Knu97", src.Tag);
        Assert.AreEqual("Book", src.SourceType);
        Assert.AreEqual("The Art of Computer Programming", src.Title);
        Assert.AreEqual("1997", src.Year);
        Assert.AreEqual("Addison-Wesley", src.Publisher);
        Assert.AreEqual(1, src.Authors.Count);
        Assert.AreEqual("Knuth", src.Authors[0].Last);

        Assert.IsTrue(readDoc.Fields.Any(f => f.Instruction.Contains("CITATION Knu97", StringComparison.Ordinal) && f.ResultText == "(Knuth, 1997)"));

        WordReadRun styledRun = readDoc.Paragraphs[0].Runs[0];
        Assert.IsTrue(styledRun.HasGlow);
        Assert.IsTrue(styledRun.HasShadow);
        Assert.IsTrue(styledRun.HasReflection);
    }

    /// <summary>
    /// 測試設定非正值之文字光暈半徑時，WordRunBuilder.Glow 應拋出 ArgumentOutOfRangeException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_NonPositiveGlowRadius_When_ConfiguringRunGlow_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var p = new WordParagraphBuilder();

        // Act
        Action act = () => p.AddRun("Bad", r => r.Glow(0.0, "0F6CBD"));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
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
}
