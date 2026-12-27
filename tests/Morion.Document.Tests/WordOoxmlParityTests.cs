using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Merge;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 WordprocessingML (<c>.docx</c>/<c>.dotx</c>) 企業級功能完整度：
/// 內容控制項 (<c>w:sdt</c>) 與 CustomXML 繫結、多節獨立 First/Even/Default 頁首頁尾與版面設定、
/// 自訂樣式與巢狀表格、章節附註、文件保護 SHA-512 與可編輯範圍、完整 Reader DOM / 修訂讀取及 WordDocumentMerger 修復。
/// </summary>
[TestClass]
public sealed class WordOoxmlParityTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    private const string StoreGuid1 = "{11111111-2222-3333-4444-555555555555}";
    private const string StoreGuid2 = "{66666666-7777-8888-9999-AAAAAAAAAAAA}";

    private static readonly string[] ContractSchemaUris = ["urn:morion:contract"];
    private static readonly string[][] AppendedRowValues = [["New Link Text", "Value B", "Value C"]];
    private static readonly string[] RestartedListItems = ["Restarted Five", "Six"];
    private static readonly byte[] FixedSalt16 = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
    private static readonly string[] ExpectedPrChanges =
    [
        "pPrChange", "rPrChange", "tblPrChange", "tblGridChange", "trPrChange", "tcPrChange", "sectPrChange"
    ];

    /// <summary>
    /// 測試全部 8 種內容控制項 (PlainText/RichText/DropDownList/ComboBox/DatePicker/CheckBox/Picture/RepeatingSection)
    /// 與 CustomXmlPart + w:dataBinding 之寫入、雙版本 OpenXmlValidator 零錯誤與 WordDocumentReader 往返讀取。
    /// </summary>
    [TestMethod]
    public void Given_AllEightContentControlKindsAndCustomXmlPart_When_BuildingAndReadingWord_Then_PassesBothOpenXmlValidatorsAndRoundTripsAllControls()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 18);
        var builder = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("SDT Suite").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddCustomXmlPart(StoreGuid1, "<contract xmlns=\"urn:morion:contract\"><customer>Contoso Ltd</customer><approved>true</approved></contract>", ContractSchemaUris)
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.PlainText;
                c.Tag = "customer_name";
                c.Alias = "Customer Name";
                c.Lock = WordContentControlLock.SdtLocked;
                c.TextValue = "Contoso Ltd";
                c.WithDataBinding("/ns0:contract[1]/ns0:customer[1]", StoreGuid1, "xmlns:ns0='urn:morion:contract'");
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.RichText;
                c.Tag = "notes_rich";
                c.Alias = "Rich Notes";
                c.Lock = WordContentControlLock.ContentLocked;
                c.AddRichParagraph(p => p.AddRun("Formatted ", r => r.Bold()).AddRun("summary", r => r.Italic()));
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.DropDownList;
                c.Tag = "status_dd";
                c.Alias = "Status";
                c.AddListItem("Draft", "draft").AddListItem("Approved", "approved");
                c.TextValue = "approved";
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.ComboBox;
                c.Tag = "region_cb";
                c.Alias = "Region";
                c.AddListItem("APAC", "apac").AddListItem("EMEA", "emea");
                c.TextValue = "APAC";
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.DatePicker;
                c.Tag = "effective_date";
                c.Alias = "Effective Date";
                c.DateValue = OoxmlTestFixtures.FixedUtc;
                c.DateFormat = "yyyy-MM-dd";
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.CheckBox;
                c.Tag = "is_approved";
                c.Alias = "Approved Flag";
                c.Checked = true;
                c.WithDataBinding("/ns0:contract[1]/ns0:approved[1]", StoreGuid1, "xmlns:ns0='urn:morion:contract'");
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.Picture;
                c.Tag = "company_logo";
                c.Alias = "Company Logo";
                c.Lock = WordContentControlLock.SdtContentLocked;
                c.PictureBytes = png;
                c.PictureWidthInches = 1.2;
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.RepeatingSection;
                c.Tag = "line_items";
                c.Alias = "Line Items";
                c.RepeatingSectionTitle = "Deliverables";
                c.DoNotAllowInsertDeleteSection = true;
                c.AddRepeatingItem("Item Alpha").AddRepeatingItem("Item Beta");
            });

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(1, readDoc.CustomXmlParts.Count);
        Assert.AreEqual(StoreGuid1, readDoc.CustomXmlParts[0].ItemId);

        WordReadContentControl plain = readDoc.ContentControls.Single(c => c.Tag == "customer_name");
        Assert.AreEqual(WordContentControlKind.PlainText, plain.Kind);
        Assert.AreEqual("Customer Name", plain.Alias);
        Assert.AreEqual(WordContentControlLock.SdtLocked, plain.Lock);
        Assert.AreEqual("Contoso Ltd", plain.Text);
        Assert.AreEqual(StoreGuid1, plain.DataBindingStoreItemId);

        WordReadContentControl dd = readDoc.ContentControls.Single(c => c.Tag == "status_dd");
        Assert.AreEqual(WordContentControlKind.DropDownList, dd.Kind);
        Assert.AreEqual(2, dd.ListItems.Count);
        Assert.AreEqual("Approved", dd.Text);

        WordReadContentControl dt = readDoc.ContentControls.Single(c => c.Tag == "effective_date");
        Assert.AreEqual(WordContentControlKind.DatePicker, dt.Kind);
        Assert.AreEqual("2026-06-01", dt.Text);

        WordReadContentControl chk = readDoc.ContentControls.Single(c => c.Tag == "is_approved");
        Assert.AreEqual(WordContentControlKind.CheckBox, chk.Kind);
        Assert.AreEqual(true, chk.Checked);

        WordReadContentControl pic = readDoc.ContentControls.Single(c => c.Tag == "company_logo");
        Assert.AreEqual(WordContentControlKind.Picture, pic.Kind);
        Assert.AreEqual(WordContentControlLock.SdtContentLocked, pic.Lock);
        Assert.AreEqual(1, readDoc.Images.Count);

        WordReadContentControl rep = readDoc.ContentControls.Single(c => c.Tag == "line_items");
        Assert.AreEqual(WordContentControlKind.RepeatingSection, rep.Kind);
        StringAssert.Contains(rep.Text, "Item Alpha");
        StringAssert.Contains(rep.Text, "Item Beta");
    }

    /// <summary>
    /// 測試 WordTemplateEditor.SetContentControlValue 依 Tag 與 Alias 更新純文字、核取方塊、下拉選單與綁定之 CustomXmlPart 節點且通過驗證。
    /// </summary>
    [TestMethod]
    public void Given_DocumentWithBoundContentControls_When_UpdatingValuesByTagAndAliasInTemplateEditor_Then_UpdatesSdtAndCustomXmlWithZeroValidatorErrors()
    {
        // Arrange
        byte[] template = MorionDocument.CreateWord()
            .AddCustomXmlPart(StoreGuid1, "<order><client>OldCorp</client><accepted>false</accepted></order>")
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.PlainText;
                c.Tag = "client_tag";
                c.Alias = "Client Alias";
                c.TextValue = "OldCorp";
                c.WithDataBinding("/order/client", StoreGuid1);
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.CheckBox;
                c.Tag = "accept_flag";
                c.Alias = "Accept Checkbox";
                c.Checked = false;
                c.WithDataBinding("/order/accepted", StoreGuid1);
            })
            .AddContentControl(c =>
            {
                c.Kind = WordContentControlKind.DropDownList;
                c.Tag = "priority_dd";
                c.Alias = "Priority Level";
                c.AddListItem("Low", "L").AddListItem("High", "H");
                c.TextValue = "L";
            })
            .ToBytes();

        // Act
        byte[] updated = WordTemplateEditor.Open(template)
            .SetContentControlValue("client_tag", "Fabrikam Inc")
            .SetContentControlChecked("Accept Checkbox", isChecked: true)
            .SetContentControlValue("Priority Level", "H")
            .ToBytes();

        // Assert
        List<string> errors = ValidateWord(updated, FileFormatVersions.Microsoft365);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(updated);
        Assert.AreEqual("Fabrikam Inc", readDoc.ContentControls.Single(c => c.Tag == "client_tag").Text);
        Assert.AreEqual(true, readDoc.ContentControls.Single(c => c.Tag == "accept_flag").Checked);
        Assert.AreEqual("High", readDoc.ContentControls.Single(c => c.Tag == "priority_dd").Text);
        StringAssert.Contains(readDoc.CustomXmlParts[0].XmlContent, "<client>Fabrikam Inc</client>");
        StringAssert.Contains(readDoc.CustomXmlParts[0].XmlContent, "<accepted>true</accepted>");
    }

    /// <summary>
    /// 測試 SetContentControlValue 找不到對應 Tag 或 Alias 時應拋出 InvalidOperationException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_MissingContentControlTag_When_SetContentControlValue_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("No SDT").ToBytes();
        WordTemplateEditor editor = WordTemplateEditor.Open(docx);

        // Act
        Action act = () => editor.SetContentControlValue("non_existent_tag", "value");

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試多節文件各自配置獨立之 First/Even/Default 頁首頁尾、linkToPrevious、多欄、頁面框線、頁碼與垂直對齊時，應輸出獨立部件並通過雙版本驗證。
    /// </summary>
    [TestMethod]
    public void Given_MultiSectionDocumentWithDistinctFirstEvenDefaultHeadersColumnsBordersAndPageNumbers_When_BuildingAndReading_Then_EmitsPerSectionPartsAndZeroValidatorErrors()
    {
        // Arrange
        var builder = MorionDocument.CreateWord()
            .WithPageSetup(p => p
                .A4().Portrait().MarginsInches(1.0)
                .HeaderFooterMarginsInches(0.4, 0.4, gutterInches: 0.25)
                .Columns(2, spaceInches: 0.35, separator: true)
                .PageBorders(b => b.AllEdges("1F4E79", 1.5, WordBorderStyle.Double, 18))
                .PageNumbering(start: 1, format: WordPageNumberingFormat.LowerRoman)
                .VerticalAlign(WordSectionVerticalAlignment.Center))
            .WithHeader(WordHeaderFooterType.First, "Cover Page Header")
            .WithHeader(WordHeaderFooterType.Default, "Section 1 Odd Header")
            .WithHeader(WordHeaderFooterType.Even, "Section 1 Even Header")
            .WithFooter(WordHeaderFooterType.Default, "Section 1 Footer", includePageNumbers: true)
            .AddParagraph("Section 1 Content")
            .AddSectionBreak(
                next => next.Letter().Landscape().MarginsInches(0.75).PageNumbering(start: 1, format: WordPageNumberingFormat.Decimal),
                hf => hf.Header("Section 2 Distinct Header").Footer("Section 2 Distinct Footer"),
                WordSectionBreakType.NextPage)
            .AddParagraph("Section 2 Content")
            .AddSectionBreak(
                next => next.A4().Portrait(),
                hf => hf.LinkToPrevious(headers: true, footers: true),
                WordSectionBreakType.Continuous)
            .AddParagraph("Section 3 Linked Content");

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.IsNotNull(parts["word/settings.xml"].Root?.Element(W + "evenAndOddHeaders"));
        Assert.AreEqual(3, readDoc.Sections.Count);

        WordReadSection s0 = readDoc.Sections[0];
        Assert.IsTrue(s0.DifferentFirstPage);
        Assert.AreEqual(2, s0.ColumnCount);
        Assert.IsTrue(s0.ColumnSeparator);
        Assert.IsTrue(s0.HasPageBorders);
        Assert.AreEqual(1, s0.PageNumberStart);
        Assert.AreEqual("lowerRoman", s0.PageNumberFormat);
        Assert.AreEqual("center", s0.VerticalAlignment);
        Assert.AreEqual(360, s0.GutterMarginTwips);
        Assert.AreEqual(3, s0.HeaderPartPaths.Count);

        WordReadSection s1 = readDoc.Sections[1];
        Assert.AreEqual(PageOrientation.Landscape, s1.Orientation);
        Assert.AreEqual("decimal", s1.PageNumberFormat);
        Assert.AreEqual(1, s1.HeaderPartPaths.Count);
        Assert.AreNotEqual(s0.HeaderPartPaths[WordHeaderFooterKind.Default], s1.HeaderPartPaths[WordHeaderFooterKind.Default]);

        WordReadSection s2 = readDoc.Sections[2];
        Assert.AreEqual(0, s2.HeaderPartPaths.Count);
        Assert.AreEqual(0, s2.FooterPartPaths.Count);
    }

    /// <summary>
    /// 測試 WordTemplateEditor.SetHeader/SetFooter 針對指定分節與 First/Even 變體更新時不覆蓋無關分節並清除孤兒表格/SDT。
    /// </summary>
    [TestMethod]
    public void Given_MultiSectionWordDoc_When_TemplateEditorSetsSpecificSectionHeaderAndFooterVariants_Then_DoesNotClobberOtherSectionsAndRemovesOrphanTables()
    {
        // Arrange
        byte[] baseDoc = MorionDocument.CreateWord()
            .WithHeader("Sec0 Original Header")
            .AddParagraph("Section 0")
            .AddSectionBreak(next => next.Landscape(), hf => hf.Header("Sec1 Original Header"))
            .AddParagraph("Section 1")
            .ToBytes();
        byte[] withOrphanTable = MutateZipXml(baseDoc, "word/header1.xml", hdr =>
        {
            hdr.Root!.Add(new XElement(W + "tbl", new XElement(W + "tr", new XElement(W + "tc", new XElement(W + "p")))));
        });

        // Act
        byte[] edited = WordTemplateEditor.Open(withOrphanTable)
            .SetHeader("Sec0 Clean Default", TextAlignment.Left, sectionIndex: 0, type: WordHeaderFooterType.Default)
            .SetHeader("Sec1 First Page", TextAlignment.Right, sectionIndex: 1, type: WordHeaderFooterType.First)
            .SetFooter("Sec1 Even Footer", TextAlignment.Center, includePageNumbers: false, sectionIndex: 1, type: WordHeaderFooterType.Even)
            .ToBytes();

        // Assert
        List<string> errors = ValidateWord(edited, FileFormatVersions.Microsoft365);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(edited);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(edited);

        Assert.AreEqual(0, parts["word/header1.xml"].Descendants(W + "tbl").Count());
        Assert.IsNotNull(parts["word/settings.xml"].Root?.Element(W + "evenAndOddHeaders"));
        Assert.IsFalse(readDoc.Sections[0].DifferentFirstPage);
        Assert.IsTrue(readDoc.Sections[1].DifferentFirstPage);
        Assert.IsTrue(readDoc.Headers.Any(h => h.Text.Contains("Sec0 Clean Default", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Headers.Any(h => h.Text.Contains("Sec1 Original Header", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Headers.Any(h => h.Kind == WordHeaderFooterKind.First && h.Text.Contains("Sec1 First Page", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Footers.Any(f => f.Kind == WordHeaderFooterKind.Even && f.Text.Contains("Sec1 Even Footer", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 測試 WordTemplateEditor.SetHeader 傳入越界 sectionIndex 時應拋出 ArgumentOutOfRangeException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_OutOfRangeSectionIndex_When_TemplateEditorSetHeader_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Single Section").ToBytes();
        WordTemplateEditor editor = WordTemplateEditor.Open(docx);

        // Act
        Action act = () => editor.SetHeader("Invalid", sectionIndex: 3);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試 WordTemplateEditor.SetMetadata 無損保留 core.xml 既有擴充欄位，且 SetBackgroundColor 清除衝突主題色屬性。
    /// </summary>
    [TestMethod]
    public void Given_DocxWithExtendedCorePropsAndThemeBackground_When_TemplateEditorSetsMetadataAndBackgroundColor_Then_PreservesCoreFieldsAndClearsThemeAttrs()
    {
        // Arrange
        byte[] baseDoc = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Initial").Author("AuthorA").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithBackgroundColor("FFFFFF")
            .AddParagraph("Body")
            .ToBytes();
        byte[] enriched = MutateZipXml(baseDoc, "docProps/core.xml", core =>
        {
            XElement root = core.Root!;
            root.Add(
                new XElement(Cp + "revision", "7"),
                new XElement(Cp + "lastPrinted", "2026-05-01T08:00:00Z"),
                new XElement(Cp + "contentStatus", "Final"),
                new XElement(Cp + "version", "2.1"),
                new XElement(Dc + "language", "zh-TW"),
                new XElement(Dc + "identifier", "DOC-2026-001"));
            XElement? lmb = root.Element(Cp + "lastModifiedBy");
            if (lmb is not null) lmb.Value = "OriginalReviewer";
            else root.Add(new XElement(Cp + "lastModifiedBy", "OriginalReviewer"));
        });
        enriched = MutateZipXml(enriched, "word/document.xml", doc =>
        {
            XElement bg = doc.Root!.Element(W + "background")!;
            bg.SetAttributeValue(W + "themeColor", "accent1");
            bg.SetAttributeValue(W + "themeTint", "80");
            bg.SetAttributeValue(W + "themeShade", "BF");
        });

        // Act
        byte[] edited = WordTemplateEditor.Open(enriched)
            .SetMetadata(m => m.Title("Updated Title"))
            .SetBackgroundColor("E8F0FE")
            .ToBytes();

        // Assert
        List<string> errors = ValidateWord(edited, FileFormatVersions.Microsoft365);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Dictionary<string, XDocument> parts = ReadAllXmlParts(edited);
        XElement coreRoot = parts["docProps/core.xml"].Root!;
        Assert.AreEqual("Updated Title", coreRoot.Element(Dc + "title")?.Value);
        Assert.AreEqual("OriginalReviewer", coreRoot.Element(Cp + "lastModifiedBy")?.Value);
        Assert.AreEqual("7", coreRoot.Element(Cp + "revision")?.Value);
        Assert.AreEqual("2026-05-01T08:00:00Z", coreRoot.Element(Cp + "lastPrinted")?.Value);
        Assert.AreEqual("Final", coreRoot.Element(Cp + "contentStatus")?.Value);
        Assert.AreEqual("2.1", coreRoot.Element(Cp + "version")?.Value);
        Assert.AreEqual("zh-TW", coreRoot.Element(Dc + "language")?.Value);
        Assert.AreEqual("DOC-2026-001", coreRoot.Element(Dc + "identifier")?.Value);

        XElement bgAfter = parts["word/document.xml"].Root!.Element(W + "background")!;
        Assert.AreEqual("E8F0FE", (string?)bgAfter.Attribute(W + "color"));
        Assert.IsNull(bgAfter.Attribute(W + "themeColor"));
        Assert.IsNull(bgAfter.Attribute(W + "themeTint"));
        Assert.IsNull(bgAfter.Attribute(W + "themeShade"));
    }

    /// <summary>
    /// 測試 WordTemplateEditor.AppendTableRows 於末列含超連結與 gridSpan 時應保留超連結包裝並展開欄位不遺失資料值。
    /// </summary>
    [TestMethod]
    public void Given_TableWithHyperlinkAndGridSpanRow_When_TemplateEditorAppendsRows_Then_PreservesHyperlinkAndExpandsGridSpanWithoutDroppingValues()
    {
        // Arrange
        byte[] template = MorionDocument.CreateWord()
            .AddTable(t => t
                .AddHeaderRow("Link", "ColB", "ColC")
                .AddRow(r => r
                    .AddCell(c => c.AddParagraph(p => p.AddHyperlink("Portal", "https://example.com/item")))
                    .AddCell("MergedSpan", c => c.ColSpan(2))))
            .ToBytes();

        // Act
        byte[] updated = WordTemplateEditor.Open(template)
            .AppendTableRows(0, AppendedRowValues)
            .ToBytes();

        // Assert
        List<string> errors = ValidateWord(updated, FileFormatVersions.Microsoft365);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(updated);
        WordReadTableRow appended = readDoc.Tables[0].Rows[2];
        Assert.AreEqual(3, appended.Cells.Count);
        Assert.AreEqual("New Link Text", appended.Cells[0].Text);
        Assert.AreEqual("https://example.com/item", appended.Cells[0].Paragraphs[0].Runs[0].HyperlinkUri);
        Assert.AreEqual("Value B", appended.Cells[1].Text);
        Assert.AreEqual("Value C", appended.Cells[2].Text);
    }

    /// <summary>
    /// 測試自訂樣式 (Paragraph/Character/Table + w:tblStylePr)、w:tblStyle/w:tblLook、w:trHeight、單邊與斜線框線、浮動表格及巢狀表格之雙版本驗證與往返讀取。
    /// </summary>
    [TestMethod]
    public void Given_CustomStylesNestedTablesFloatingTablePerEdgeBordersAndRowHeight_When_BuildingAndReading_Then_PassesValidatorsAndRoundTrips()
    {
        // Arrange
        var paraStyle = new WordCustomStyleDefinition("AccentLead", "Accent Lead", WordCustomStyleType.Paragraph) { BasedOn = "Normal" }
            .WithParagraphFormat(p => p.SpacingBeforePt(8).SpacingAfterPt(4).KeepLines())
            .WithRunFormat(r => r.Bold().Color("0F6CBD").FontSize(12));
        var charStyle = new WordCustomStyleDefinition("InlineBadge", "Inline Badge", WordCustomStyleType.Character)
            .WithRunFormat(r => r.SmallCaps().Shading("FFF4CE").Color("8A5300"));
        var tableStyle = new WordCustomStyleDefinition("EnterpriseGrid", "Enterprise Grid", WordCustomStyleType.Table)
        {
            TableBorderColorHex = "D0D7DE",
            TableShadingFillHex = "FFFFFF"
        }.AddTableStyleOverride(WordTableStyleRegion.FirstRow, ovr =>
        {
            ovr.CellShadingFillHex = "0F6CBD";
            ovr.WithRunFormat(r => r.Bold().Color("FFFFFF"));
        });

        var builder = MorionDocument.CreateWord()
            .AddCustomStyle(paraStyle)
            .AddCustomStyle(charStyle)
            .AddCustomStyle(tableStyle)
            .AddParagraph(p => p.Style("AccentLead").AddText("Lead ").AddRun("NEW", r => r.Style("InlineBadge")))
            .AddTable(t => t
                .StyleId("EnterpriseGrid")
                .Look(l => { l.FirstRow = true; l.NoHorizontalBand = false; l.NoVerticalBand = true; })
                .FloatingPosition(fp => { fp.HorizontalAnchor = "margin"; fp.VerticalAnchor = "text"; fp.XTwips = 120; fp.YTwips = 80; })
                .AddRow(r => r
                    .Header()
                    .HeightPt(28, WordTableRowHeightRule.Exact)
                    .AddCell("Header A", c => c
                        .TopBorder("1F4E79", 1.5, WordBorderStyle.Double)
                        .BottomBorder("1F4E79", 1.0, WordBorderStyle.Thick)
                        .LeftBorder("CCCCCC", 0.5, WordBorderStyle.Dotted)
                        .RightBorder("CCCCCC", 0.5, WordBorderStyle.Dashed)
                        .TopLeftToBottomRightBorder("999999", 0.5, WordBorderStyle.Single)
                        .TopRightToBottomLeftBorder("999999", 0.5, WordBorderStyle.Single))
                    .AddCell("Nested Container", c => c
                        .AddParagraph(p => p.AddText("Before Nested"))
                        .AddTable(inner => inner.AddRow("Inner 1", "Inner 2").AddRow("Inner 3", "Inner 4")))));

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.IsTrue(parts["word/styles.xml"].Descendants(W + "tblStylePr").Any(e => (string?)e.Attribute(W + "type") == "firstRow"));

        WordReadTable outer = readDoc.Tables[0];
        Assert.AreEqual("EnterpriseGrid", outer.StyleId);
        Assert.IsTrue(outer.IsFloating);
        Assert.AreEqual(560, outer.Rows[0].HeightTwips);
        Assert.AreEqual("exact", outer.Rows[0].HeightRule);
        Assert.IsNotNull(outer.Rows[0].Cells[0].Borders?.TopLeftToBottomRight);
        Assert.IsNotNull(outer.Rows[0].Cells[0].Borders?.TopRightToBottomLeft);
        Assert.AreEqual(1, outer.Rows[0].Cells[1].NestedTables.Count);
        Assert.AreEqual("Inner 4", outer.Rows[0].Cells[1].NestedTables[0].Rows[1].Cells[1].Text);
        StringAssert.Contains(readDoc.AllText, "Inner 4");
    }

    /// <summary>
    /// 測試章節附註 (Endnotes) 與註腳 (Footnotes) 之寫入、endnotes.xml 部件關係與 WordDocumentReader 讀取皆通過雙版本驗證。
    /// </summary>
    [TestMethod]
    public void Given_DocumentWithEndnotesAndFootnotes_When_BuildingAndReading_Then_EmitsEndnotesPartAndReadsBackBoth()
    {
        // Arrange
        var builder = MorionDocument.CreateWord()
            .AddParagraph(p => p.AddText("Claim one").AddFootnote("Footnote evidence A.").AddEndnote("Endnote reference 1."))
            .AddParagraph("Claim two")
            .AddEndnote("Endnote reference 2.");

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        IReadOnlyList<WordReadFootnote> footnotes = MorionDocument.ReadWordFootnotes(docx);
        IReadOnlyList<WordReadEndnote> endnotes = MorionDocument.ReadWordEndnotes(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(1, footnotes.Count);
        StringAssert.Contains(footnotes[0].Text, "Footnote evidence A.");
        Assert.AreEqual(2, endnotes.Count);
        StringAssert.Contains(endnotes[0].Text, "Endnote reference 1.");
        StringAssert.Contains(endnotes[1].Text, "Endnote reference 2.");
    }

    /// <summary>
    /// 測試文件保護 (w:documentProtection 含 SHA-512 spinCount 雜湊) 與可編輯區段 (w:permStart/w:permEnd) 符合規範且雜湊驗證正確。
    /// </summary>
    [TestMethod]
    public void Given_ProtectedDocumentWithSha512PasswordAndEditableRanges_When_Building_Then_EmitsDocumentProtectionHashPermMarkersAndZeroErrors()
    {
        // Arrange
        var builder = MorionDocument.CreateWord()
            .WithDocumentProtection(p =>
            {
                p.EditMode = WordDocumentProtectionEditMode.ReadOnly;
                p.Enforce = true;
                p.Password = "MorionSecret!2026";
                p.SpinCount = 1000;
                p.Salt = FixedSalt16;
            })
            .AddParagraph("Locked header notice")
            .BeginEditableRange(1, WordRangePermissionGroup.Everyone)
            .AddParagraph(p => p.AddText("Editable block ").BeginEditableRange(2, editor: "alice@contoso.com").AddText("inline range").EndEditableRange(2))
            .EndEditableRange(1);

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);
        XElement dp = parts["word/settings.xml"].Root!.Element(W + "documentProtection")!;

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual("readOnly", (string?)dp.Attribute(W + "edit"));
        Assert.AreEqual("1", (string?)dp.Attribute(W + "enforcement"));
        Assert.AreEqual("SHA-512", (string?)dp.Attribute(W + "algorithmName"));
        Assert.AreEqual("1000", (string?)dp.Attribute(W + "spinCount"));
        Assert.IsTrue(WordOoxmlParityXmlWriter.VerifySha512SpinHash(
            "MorionSecret!2026", (string)dp.Attribute(W + "hashValue")!, (string)dp.Attribute(W + "saltValue")!, 1000));
        Assert.IsFalse(WordOoxmlParityXmlWriter.VerifySha512SpinHash(
            "WrongPassword", (string)dp.Attribute(W + "hashValue")!, (string)dp.Attribute(W + "saltValue")!, 1000));
        Assert.AreEqual(2, parts["word/document.xml"].Descendants(W + "permStart").Count());
        Assert.AreEqual(2, parts["word/document.xml"].Descendants(W + "permEnd").Count());
    }

    /// <summary>
    /// 測試豐富段落/Run 格式 (tabs/keepLines/pageBreakBefore/widowControl/firstLine/right/四邊框線/caps/smallCaps/dstrike/vanish/shd/lang/rtl/wave底線)、清單重啟編號與通用欄位碼。
    /// </summary>
    [TestMethod]
    public void Given_RichParagraphRunListRestartAndGenericFields_When_BuildingAndReading_Then_RoundTripsAllFormattingAndPassesValidators()
    {
        // Arrange
        var builder = MorionDocument.CreateWord()
            .AddParagraph(p => p
                .KeepLines()
                .PageBreakBefore()
                .WidowControl(false)
                .IndentLeftPt(18).IndentRightPt(12).FirstLineIndentPt(24)
                .TopBorder("1F4E79", 1.0, WordBorderStyle.Single)
                .RightBorder("1F4E79", 1.0, WordBorderStyle.Dashed)
                .BottomBorder("1F4E79", 1.5, WordBorderStyle.Double)
                .LeftBorder("1F4E79", 2.0, WordBorderStyle.Thick)
                .AddTabStop(280, WordTabAlignment.Right, WordTabStopLeader.Dot)
                .AddRun("Styled", r => r
                    .AllCaps().SmallCaps().DoubleStrikethrough().Vanish()
                    .Underline(WordUnderlineStyle.Wave)
                    .Shading("E8F0FE")
                    .Highlight(WordHighlightColor.Cyan)
                    .Language("en-US", "zh-TW", "ar-SA")
                    .RightToLeft())
                .AddTab()
                .AddField("DATE \\@ \"yyyy-MM-dd\"", "2026-06-01")
                .AddText(" ")
                .AddField("DOCPROPERTY Title", "SpecDoc"))
            .AddNumberedList("One", "Two")
            .AddRestartedNumberedList(RestartedListItems, startAt: 5);

        // Act
        byte[] docx = builder.ToBytes();
        List<string> errors2021 = ValidateWord(docx, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(docx, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(docx);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(docx);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));

        WordReadParagraph p0 = readDoc.Paragraphs[0];
        Assert.IsTrue(p0.KeepLines);
        Assert.IsTrue(p0.PageBreakBefore);
        Assert.AreEqual(false, p0.WidowControl);
        Assert.AreEqual(18.0, p0.LeftIndentPt);
        Assert.AreEqual(12.0, p0.RightIndentPt);
        Assert.AreEqual(24.0, p0.FirstLineIndentPt);
        Assert.IsNotNull(p0.Borders?.Top);
        Assert.IsNotNull(p0.Borders?.Right);
        Assert.AreEqual(1, p0.TabStops.Count);
        Assert.AreEqual(280.0, p0.TabStops[0].PositionPt);
        Assert.AreEqual(2, p0.Fields.Count);
        StringAssert.Contains(p0.Fields[0].Instruction, "DATE");
        Assert.AreEqual("2026-06-01", p0.Fields[0].ResultText);

        WordReadRun r0 = p0.Runs[0];
        Assert.IsTrue(r0.IsAllCaps);
        Assert.IsTrue(r0.IsSmallCaps);
        Assert.IsTrue(r0.IsDoubleStrikethrough);
        Assert.IsTrue(r0.IsVanish);
        Assert.IsTrue(r0.IsRightToLeft);
        Assert.AreEqual("wave", r0.UnderlineStyle);
        Assert.AreEqual("E8F0FE", r0.ShadingFillHex);
        Assert.AreEqual("cyan", r0.HighlightColor);
        Assert.AreEqual("en-US", r0.Language);

        WordReadParagraph listItem = readDoc.Paragraphs[3];
        Assert.AreEqual("decimal", listItem.NumberingFormat);
        Assert.IsTrue(parts["word/numbering.xml"].Descendants(W + "startOverride").Any(e => (string?)e.Attribute(W + "val") == "5"));
    }

    /// <summary>
    /// 測試設定無效之多欄數量 (0 欄) 時，WordPageSetup.Columns 應拋出 ArgumentOutOfRangeException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ZeroColumnCount_When_ConfiguringPageSetupColumns_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var ps = new WordPageSetup();

        // Act
        Action act = () => ps.Columns(0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試設定負值表格列高時，WordTableRowBuilder.HeightPt 應拋出 ArgumentOutOfRangeException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_NegativeRowHeight_When_ConfiguringTableRowHeight_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var row = new WordTableRowBuilder();

        // Act
        Action act = () => row.HeightPt(-5);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試 WordDocumentReader 讀取文字方塊、fldSimple 與 7 種 *PrChange，且 WordTrackChangesService.ReadRevisions 完整區分 MoveFrom/MoveTo、段落標記修訂與全部 7 種 *PrChange。
    /// </summary>
    [TestMethod]
    public void Given_WordDocWithTextBoxSimpleFieldMoveAndAllSevenPrChanges_When_ReadingDomAndRevisions_Then_ExtractsAllRevisionKindsAndDomNodes()
    {
        // Arrange
        byte[] baseDoc = MorionDocument.CreateWord()
            .AddParagraph("Alpha")
            .AddTable(t => t.AddRow("CellA"))
            .ToBytes();
        byte[] mutated = MutateZipXml(baseDoc, "word/document.xml", doc =>
        {
            XElement body = doc.Root!.Element(W + "body")!;
            XElement firstP = body.Element(W + "p")!;
            firstP.AddFirst(new XElement(W + "pPr",
                new XElement(W + "rPr",
                    new XElement(W + "ins", new XAttribute(W + "id", "101"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z")),
                    new XElement(W + "del", new XAttribute(W + "id", "102"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"))),
                new XElement(W + "pPrChange", new XAttribute(W + "id", "103"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"), new XElement(W + "pPr"))));
            firstP.Element(W + "r")!.AddFirst(new XElement(W + "rPr",
                new XElement(W + "rPrChange", new XAttribute(W + "id", "104"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"), new XElement(W + "rPr"))));
            firstP.Add(
                new XElement(W + "moveFrom", new XAttribute(W + "id", "105"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"),
                    new XElement(W + "r", new XElement(W + "delText", "MovedOld"))),
                new XElement(W + "moveTo", new XAttribute(W + "id", "106"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"),
                    new XElement(W + "r", new XElement(W + "t", "MovedNew"))),
                new XElement(W + "fldSimple", new XAttribute(W + "instr", " AUTHOR "),
                    new XElement(W + "r", new XElement(W + "t", "Morion"))),
                new XElement(W + "r", new XElement(W + "pict",
                    new XElement(W + "txbxContent", new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "BoxedText")))))));

            XElement tbl = body.Element(W + "tbl")!;
            tbl.Element(W + "tblPr")!.Add(new XElement(W + "tblPrChange", new XAttribute(W + "id", "107"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"), new XElement(W + "tblPr")));
            tbl.Element(W + "tblGrid")!.Add(new XElement(W + "tblGridChange", new XAttribute(W + "id", "108"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"), new XElement(W + "tblGrid")));
            XElement tr = tbl.Element(W + "tr")!;
            XElement? trPr = tr.Element(W + "trPr");
            if (trPr is null)
            {
                trPr = new XElement(W + "trPr");
                tr.AddFirst(trPr);
            }
            trPr.Add(new XElement(W + "trPrChange", new XAttribute(W + "id", "109"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"), new XElement(W + "trPr")));
            XElement tc = tr.Element(W + "tc")!;
            XElement? tcPr = tc.Element(W + "tcPr");
            if (tcPr is null)
            {
                tcPr = new XElement(W + "tcPr");
                tc.AddFirst(tcPr);
            }
            tcPr.Add(new XElement(W + "tcPrChange", new XAttribute(W + "id", "110"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"), new XElement(W + "tcPr")));
            body.Element(W + "sectPr")!.Add(new XElement(W + "sectPrChange", new XAttribute(W + "id", "111"), new XAttribute(W + "author", "Ed"), new XAttribute(W + "date", "2026-06-01T00:00:00Z"), new XElement(W + "sectPr")));
        });

        // Act
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(mutated);
        IReadOnlyList<WordTrackedRevision> revisions = MorionDocument.ReadWordRevisions(mutated);

        // Assert
        Assert.AreEqual(1, readDoc.TextBoxes.Count);
        Assert.AreEqual("BoxedText", readDoc.TextBoxes[0].Text);
        StringAssert.Contains(readDoc.AllText, "BoxedText");
        Assert.IsTrue(readDoc.Fields.Any(f => f.IsSimpleField && f.Instruction == "AUTHOR" && f.ResultText == "Morion"));
        Assert.AreEqual(7, readDoc.FormattingRevisions.Count);

        Assert.IsTrue(revisions.Any(r => r.Id == "101" && r.Kind == WordRevisionKind.ParagraphMarkInsertion));
        Assert.IsTrue(revisions.Any(r => r.Id == "102" && r.Kind == WordRevisionKind.ParagraphMarkDeletion));
        Assert.IsTrue(revisions.Any(r => r.Id == "105" && r.Kind == WordRevisionKind.MoveFrom && r.Text == "MovedOld"));
        Assert.IsTrue(revisions.Any(r => r.Id == "106" && r.Kind == WordRevisionKind.MoveTo && r.Text == "MovedNew"));
        foreach (string prName in ExpectedPrChanges)
        {
            Assert.IsTrue(
                revisions.Any(r => r.Kind == WordRevisionKind.FormatChange && r.PropertyChangeElement == prName),
                $"Expected FormatChange revision for {prName}");
        }
    }

    /// <summary>
    /// 測試 WordDocumentMerger 合併相異方向區段、各自頁首頁尾、同名相異自訂樣式、CustomXmlPart 與 commentsExtensible 時，
    /// 應保留區段與頁首頁尾、重映射衝突樣式、安全保留 CustomXml 且雙版本 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_TwoWordDocsWithDifferentSectionsHeadersConflictingStylesAndCustomXml_When_Merging_Then_PreservesSectionsHeadersRemapsStylesAndPassesValidators()
    {
        // Arrange
        var redStyle = new WordCustomStyleDefinition("BrandBox", "Brand Box", WordCustomStyleType.Paragraph)
            .WithRunFormat(r => r.Color("C50F1F").Bold());
        var blueStyle = new WordCustomStyleDefinition("BrandBox", "Brand Box", WordCustomStyleType.Paragraph)
            .WithRunFormat(r => r.Color("0F6CBD").Italic());

        byte[] doc1 = MorionDocument.CreateWord()
            .WithPageSetup(p => p.A4().Portrait())
            .WithHeader("Portrait Header One")
            .WithFooter("Portrait Footer One")
            .AddCustomStyle(redStyle)
            .AddCustomXmlPart(StoreGuid1, "<doc1><v>A</v></doc1>")
            .AddParagraph(p => p.Style("BrandBox").AddText("First Doc Red Style"))
            .ToBytes();

        byte[] doc2 = MorionDocument.CreateWord()
            .WithPageSetup(p => p.Letter().Landscape())
            .WithHeader("Landscape Header Two")
            .WithFooter("Landscape Footer Two")
            .AddCustomStyle(blueStyle)
            .AddCustomXmlPart(StoreGuid2, "<doc2><v>B</v></doc2>")
            .AddParagraph(p => p.Style("BrandBox").AddText("Second Doc Blue Style"))
            .ToBytes();

        // Act
        byte[] merged = WordDocumentMerger.Merge([doc1, doc2]);
        List<string> errors2021 = ValidateWord(merged, FileFormatVersions.Office2021);
        List<string> errors365 = ValidateWord(merged, FileFormatVersions.Microsoft365);
        WordReadDocument readDoc = MorionDocument.ReadWordDocument(merged);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(merged);

        // Assert
        Assert.AreEqual(0, errors2021.Count, string.Join(Environment.NewLine, errors2021));
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.AreEqual(2, readDoc.Sections.Count);
        Assert.AreEqual(PageOrientation.Portrait, readDoc.Sections[0].Orientation);
        Assert.AreEqual(PageOrientation.Landscape, readDoc.Sections[1].Orientation);
        Assert.IsTrue(readDoc.Headers.Any(h => h.Text.Contains("Portrait Header One", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Headers.Any(h => h.Text.Contains("Landscape Header Two", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Footers.Any(f => f.Text.Contains("Portrait Footer One", StringComparison.Ordinal)));
        Assert.IsTrue(readDoc.Footers.Any(f => f.Text.Contains("Landscape Footer Two", StringComparison.Ordinal)));
        Assert.AreEqual(2, readDoc.CustomXmlParts.Count);

        List<string> styleIds = parts["word/styles.xml"].Root!.Elements(W + "style")
            .Select(s => (string?)s.Attribute(W + "styleId") ?? string.Empty).ToList();
        CollectionAssert.Contains(styleIds, "BrandBox");
        CollectionAssert.Contains(styleIds, "BrandBox_m1");
        Assert.AreEqual("BrandBox", readDoc.Paragraphs[0].StyleId);
        Assert.AreEqual("BrandBox_m1", readDoc.Paragraphs[readDoc.Paragraphs.Count - 1].StyleId);
    }

    /// <summary>
    /// 測試 WordDocumentMerger 合併含有 commentsExtensible (w16cex) 部件之來源文件時，
    /// 不應將其誤當一般附件複製為重複部件，且合併結果應通過 Microsoft365 驗證。
    /// </summary>
    [TestMethod]
    public void Given_SecondDocWithCommentsExtensiblePart_When_Merging_Then_DoesNotMisCopyPartAsGenericExtraAndPassesValidator()
    {
        // Arrange
        byte[] doc1 = MorionDocument.CreateWord().AddParagraph("Base doc").ToBytes();
        byte[] doc2Base = MorionDocument.CreateWord().AddParagraph("Second doc with w16cex").ToBytes();
        const string commentsExtensibleRel = "http://schemas.microsoft.com/office/2018/08/relationships/commentsExtensible";
        const string commentsExtensibleCt = "application/vnd.openxmlformats-officedocument.wordprocessingml.commentsExtensible+xml";
        XNamespace w16cex = "http://schemas.microsoft.com/office/word/2018/wordml/cex";
        var w16cexDoc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(w16cex + "commentsExtensible", new XAttribute(XNamespace.Xmlns + "w16cex", w16cex.NamespaceName)));
        byte[] doc2 = InjectXmlPartAndRel(doc2Base, "word/commentsExtensible.xml", w16cexDoc, commentsExtensibleCt, commentsExtensibleRel, "commentsExtensible.xml");

        // Act
        byte[] merged = WordDocumentMerger.Merge([doc1, doc2]);
        List<string> errors365 = ValidateWord(merged, FileFormatVersions.Microsoft365);
        Dictionary<string, XDocument> parts = ReadAllXmlParts(merged);

        // Assert
        Assert.AreEqual(0, errors365.Count, string.Join(Environment.NewLine, errors365));
        Assert.IsFalse(parts.Keys.Any(k => k.Contains("commentsExtensible", StringComparison.OrdinalIgnoreCase)));
        Assert.IsFalse(parts["word/_rels/document.xml.rels"].Descendants()
            .Any(e => e.Name.LocalName == "Relationship" &&
                      string.Equals((string?)e.Attribute("Type"), commentsExtensibleRel, StringComparison.Ordinal)));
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

    private static readonly XmlWriterSettings Utf8XmlSettings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = false,
        OmitXmlDeclaration = false,
        CloseOutput = false
    };

    private static void SaveXml(Stream dst, XDocument doc)
    {
        using var xw = XmlWriter.Create(dst, Utf8XmlSettings);
        doc.Save(xw);
    }

    private static byte[] MutateZipXml(byte[] zipBytes, string targetPart, Action<XDocument> mutate)
    {
        using var inMs = new MemoryStream(zipBytes, writable: false);
        using var inZip = new ZipArchive(inMs, ZipArchiveMode.Read);
        using var outMs = new MemoryStream();
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName, CompressionLevel.Optimal);
                dst.LastWriteTime = src.LastWriteTime;
                using Stream srcStream = src.Open();
                using Stream dstStream = dst.Open();
                if (string.Equals(src.FullName.Replace('\\', '/'), targetPart, StringComparison.OrdinalIgnoreCase))
                {
                    XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(srcStream);
                    mutate(doc);
                    SaveXml(dstStream, doc);
                }
                else
                {
                    srcStream.CopyTo(dstStream);
                }
            }
        }

        return outMs.ToArray();
    }

    private static byte[] InjectXmlPartAndRel(
        byte[] zipBytes, string partPath, XDocument partDoc, string contentType, string relType, string relTarget)
    {
        using var inMs = new MemoryStream(zipBytes, writable: false);
        using var inZip = new ZipArchive(inMs, ZipArchiveMode.Read);
        using var outMs = new MemoryStream();
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                string norm = src.FullName.Replace('\\', '/');
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName, CompressionLevel.Optimal);
                dst.LastWriteTime = src.LastWriteTime;
                using Stream srcStream = src.Open();
                using Stream dstStream = dst.Open();
                if (string.Equals(norm, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument ct = OoxmlXmlSecurity.LoadSecureXDocument(srcStream);
                    ct.Root!.Add(new XElement(CtNs + "Override", new XAttribute("PartName", "/" + partPath), new XAttribute("ContentType", contentType)));
                    SaveXml(dstStream, ct);
                }
                else if (string.Equals(norm, "word/_rels/document.xml.rels", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument rels = OoxmlXmlSecurity.LoadSecureXDocument(srcStream);
                    rels.Root!.Add(new XElement(RelNs + "Relationship", new XAttribute("Id", "rId999"), new XAttribute("Type", relType), new XAttribute("Target", relTarget)));
                    SaveXml(dstStream, rels);
                }
                else
                {
                    srcStream.CopyTo(dstStream);
                }
            }

            ZipArchiveEntry extra = outZip.CreateEntry(partPath, CompressionLevel.Optimal);
            using Stream extraStream = extra.Open();
            SaveXml(extraStream, partDoc);
        }

        return outMs.ToArray();
    }
}
