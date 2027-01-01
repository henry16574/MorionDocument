using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document;
using Morion.Document.Equations;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證跨套件公開選項、語法樹節點、範本輔助工具與列舉契約之正反面行為。
/// </summary>
[TestClass]
public sealed class PublicModelAstAndContractCoverageTests
{
    /// <summary>
    /// 測試核心調色盤、功能開關、自訂屬性型別、影像邊緣淡化與數學公式語法樹／目錄之有效行為（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_CorePaletteSwitchesAndMathAstTypes_When_Evaluated_Then_PreservesDefinedSemanticsAndHighContrast()
    {
        // Arrange
        Type paletteType = typeof(DocumentFluentPalette);
        Type switchesType = typeof(MorionDocumentFeatureSwitches);
        var spaceNode = new MathSpaceNode(MathSpaceKind.Quad);
        MathPlaceholderNode placeholder = MathPlaceholderNode.Instance;

        // Act
        double contrast = DocumentColor.GetContrastRatio(DocumentFluentPalette.BrandPrimaryDark, DocumentFluentPalette.SurfaceCard);
        bool wordEnabled = MorionDocumentFeatureSwitches.EnableWord;
        bool hasAlpha = MathLatexCatalog.CommandToUnicode.TryGetValue("alpha", out string? alphaGlyph);
        DocumentCustomPropertyType[] propTypes = Enum.GetValues<DocumentCustomPropertyType>();
        ImageEdgeFadeDirection[] fadeDirs = Enum.GetValues<ImageEdgeFadeDirection>();
        MathFractionKind[] fracKinds = Enum.GetValues<MathFractionKind>();
        MathMatrixKind[] matrixKinds = Enum.GetValues<MathMatrixKind>();
        MathSpaceKind[] spaceKinds = Enum.GetValues<MathSpaceKind>();
        MathVisualStructureKind[] structKinds = Enum.GetValues<MathVisualStructureKind>();

        // Assert
        Assert.IsNotNull(paletteType);
        Assert.IsNotNull(switchesType);
        Assert.IsTrue(contrast > 4.5);
        Assert.IsTrue(wordEnabled);
        Assert.IsTrue(hasAlpha);
        Assert.AreEqual("\u03B1", alphaGlyph);
        Assert.AreEqual(MathSpaceKind.Quad, spaceNode.Kind);
        Assert.AreSame(placeholder, MathPlaceholderNode.Instance);
        Assert.AreEqual(5, propTypes.Length);
        Assert.IsTrue(fadeDirs.Contains(ImageEdgeFadeDirection.Horizontal));
        Assert.AreEqual(4, fracKinds.Length);
        Assert.AreEqual(8, matrixKinds.Length);
        Assert.AreEqual(5, spaceKinds.Length);
        Assert.IsTrue(structKinds.Contains(MathVisualStructureKind.StackedFraction));
    }

    /// <summary>
    /// 測試核心列舉未定義數值與不存在之 LaTeX 指令查詢時應回傳 false（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_UndefinedCoreEnumsAndUnknownLatexCommand_When_Queried_Then_ReturnsFalse()
    {
        // Arrange
        const string unknownCmd = "nonExistentMorionMacro999";

        // Act
        bool foundCmd = MathLatexCatalog.CommandToUnicode.TryGetValue(unknownCmd, out _);
        bool definedProp = Enum.IsDefined((DocumentCustomPropertyType)99);
        bool definedFade = Enum.IsDefined((ImageEdgeFadeDirection)99);
        bool definedFrac = Enum.IsDefined((MathFractionKind)99);
        bool definedMat = Enum.IsDefined((MathMatrixKind)99);
        bool definedSpace = Enum.IsDefined((MathSpaceKind)99);
        bool definedStruct = Enum.IsDefined((MathVisualStructureKind)99);

        // Assert
        Assert.IsFalse(foundCmd);
        Assert.IsFalse(definedProp);
        Assert.IsFalse(definedFade);
        Assert.IsFalse(definedFrac);
        Assert.IsFalse(definedMat);
        Assert.IsFalse(definedSpace);
        Assert.IsFalse(definedStruct);
    }

    /// <summary>
    /// 測試 TemplateXmlHelpers 跨多個分割 XML Run 取代佔位符時，應正確合併取代並保留首個 Run 格式（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_SplitRunsContainingPlaceholder_When_ReplaceTextAcrossRuns_Then_ReplacesCleanlyAndPreservesSeverityEnums()
    {
        // Arrange
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var paragraph = new XElement(w + "p",
            new XElement(w + "r", new XElement(w + "rPr", new XElement(w + "b")), new XElement(w + "t", "{{Cust")),
            new XElement(w + "r", new XElement(w + "t", "omer}}")));

        // Act
        int count = TemplateXmlHelpers.ReplaceTextAcrossRuns(paragraph, w + "r", w + "t", "{{Customer}}", "Morion Corp");
        OoxmlValidationSeverity[] severities = Enum.GetValues<OoxmlValidationSeverity>();
        TemplateValueKind[] valueKinds = Enum.GetValues<TemplateValueKind>();

        // Assert
        Assert.AreEqual(1, count);
        Assert.AreEqual("Morion Corp", string.Concat(paragraph.Descendants(w + "t").Select(t => t.Value)));
        Assert.IsNotNull(paragraph.Descendants(w + "b").FirstOrDefault());
        Assert.AreEqual(2, severities.Length);
        Assert.IsTrue(valueKinds.Contains(TemplateValueKind.Object));
    }

    /// <summary>
    /// 測試 TemplateXmlHelpers 傳入 null 容器時應擲出 ArgumentNullException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_NullXmlContainer_When_ReplaceTextAcrossRuns_Then_ThrowsArgumentNullException()
    {
        // Arrange
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        // Act & Assert
        Assert.ThrowsException<ArgumentNullException>(() =>
            TemplateXmlHelpers.ReplaceTextAcrossRuns(null!, w + "r", w + "t", "{{A}}", "B"));
    }

    /// <summary>
    /// 測試 Wordprocessing 公開模型、版面設定選項與保護結構建構時應完整保留所有設定值（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_WordprocessingPublicModelsAndOptions_When_Constructed_Then_PreservesConfiguredProperties()
    {
        // Arrange
        byte[] sampleFont = [0x00, 0x01, 0x00, 0x00, 0x00, 0x0A];

        // Act
        var protection = new WordReadDocumentProtection("readOnly", Enforced: true, FormattingOnly: false, "SHA-512", "AA==", "BB==", 100_000);
        var person = new WordPersonEntry("Alice Chen", "alice@morion.dev", "AD");
        var crop = new WordImageCrop(5.0, 10.0, 5.0, 10.0);
        var reflection = new WordTextReflectionEffect(BlurRadiusPt: 1.0, StartAlphaPercent: 60.0, DistancePt: 2.0);
        var customXml = new WordCustomXmlPartModel("{11111111-1111-1111-1111-111111111111}", "<root/>", ["urn:morion:schema"]);
        var tabStop = new WordTabStopDefinition(144.0, WordTabAlignment.Right, WordTabStopLeader.None);
        var cols = new WordColumnsOptions { Count = 2, SpaceInches = 0.25, Separator = true, EqualWidth = true };
        var pageNums = new WordPageNumberingOptions { Start = 3, Format = WordPageNumberingFormat.UpperRoman };
        var webDiv = new WordWebDivOptions { Id = 2002, MarginLeftTwips = 240, BlockQuote = true };
        var embeddedFont = new WordEmbeddedFontEntry("MorionSans", sampleFont);
        var smartTag = new WordSmartTagDefinition("urn:morion:tags", "ticker", "MRN");
        var lineNums = new WordLineNumberingOptions { CountBy = 5, Start = 1, DistanceTwips = 180 };
        var paperSrc = new WordPaperSourceOptions { FirstPageTray = 1, OtherPagesTray = 2 };
        var writeProt = new WordWriteProtectionOptions { Recommended = true, Password = "secret" };
        WordPageBorderDisplay[] displays = Enum.GetValues<WordPageBorderDisplay>();
        WordPageBorderOffsetFrom[] offsets = Enum.GetValues<WordPageBorderOffsetFrom>();
        WordPageBorderZOrder[] zOrders = Enum.GetValues<WordPageBorderZOrder>();

        // Assert
        Assert.IsTrue(protection.Enforced);
        Assert.AreEqual("Alice Chen", person.Author);
        Assert.AreEqual(10.0, crop.TopPercent);
        Assert.AreEqual(2.0, reflection.DistancePt);
        Assert.AreEqual("<root/>", customXml.XmlContent);
        Assert.AreEqual(144.0, tabStop.PositionPt);
        Assert.AreEqual(2, cols.Count);
        Assert.AreEqual(3, pageNums.Start);
        Assert.IsTrue(webDiv.BlockQuote);
        Assert.AreEqual("MorionSans", embeddedFont.FontName);
        Assert.AreEqual("ticker", smartTag.Element);
        Assert.AreEqual(5, lineNums.CountBy);
        Assert.AreEqual(2, paperSrc.OtherPagesTray);
        Assert.AreEqual("secret", writeProt.Password);
        Assert.AreEqual(3, displays.Length);
        Assert.AreEqual(2, offsets.Length);
        Assert.AreEqual(2, zOrders.Length);
    }

    /// <summary>
    /// 測試 WordEmbeddedFontEntry 與 WordSmartTagDefinition 傳入空白或空陣列參數時應擲出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyFontBytesOrBlankSmartTagUri_When_ConstructingWordModels_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] emptyBytes = [];

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => new WordEmbeddedFontEntry("BadFont", emptyBytes));
        Assert.ThrowsException<ArgumentException>(() => new WordSmartTagDefinition("   ", "tag", "val"));
    }

    /// <summary>
    /// 測試 Presentation 公開繪圖定位點、同步選項、禁則處理與版面配置原型之建構行為（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PresentationPublicModelsAndOptions_When_Configured_Then_RetainsValues()
    {
        // Arrange
        var hash = new OoxmlProtectionHash("SHA-512", "ABCD==", "EFGH==", 100_000);

        // Act
        var tab = new DrawingTabStop(2.5, DrawingTabAlignment.Center);
        var extraFmt = new DrawingRunExtraFormatting();
        var smartTag = new PresentationSmartTagEntry("region", "APAC", "urn:morion:ppt");
        var customData = new PresentationCustomDataPart("<meta id='1'/>");
        SlideSyncDataOptions sync = new SlideSyncDataOptions()
            .ServerSlideId("SLD-42")
            .ServerSlideModifiedTimeUtc(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var kinsoku = new PresentationKinsokuOptions("zh-TW", "!),.:;?", "([{");
        var verifier = new PresentationModifyVerifierOptions(hash);
        var border = new SlideTableCellBorder("1F2937", WidthPt: 1.5);
        var placeholder = new SlidePlaceholderDefinition("title", "0", "Title 1", 0.5, 0.4, 9.0, 1.0, 28.0, "111827");
        SlideAnimationCategory[] categories = Enum.GetValues<SlideAnimationCategory>();
        SlideLayoutArchetype[] archetypes = Enum.GetValues<SlideLayoutArchetype>();

        // Assert
        Assert.AreEqual(2.5, tab.PositionInches);
        Assert.IsNotNull(extraFmt);
        Assert.AreEqual("APAC", smartTag.Value);
        Assert.AreEqual("<meta id='1'/>", customData.XmlContent);
        Assert.IsNotNull(sync);
        Assert.AreEqual("zh-TW", kinsoku.Language);
        Assert.AreEqual("rsaAES", verifier.CryptProviderType);
        Assert.AreEqual(1.5, border.WidthPt);
        Assert.AreEqual("Title 1", placeholder.Name);
        Assert.AreEqual(3, categories.Length);
        Assert.IsTrue(archetypes.Contains(SlideLayoutArchetype.BentoCards));
    }

    /// <summary>
    /// 測試 SlideSyncDataOptions.ServerSlideId 傳入空白字串時應擲出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_WhitespaceServerSlideId_When_ConfiguringSlideSyncDataOptions_Then_ThrowsArgumentException()
    {
        // Arrange
        var sync = new SlideSyncDataOptions();

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => sync.ServerSlideId("   "));
    }

    /// <summary>
    /// 測試 Spreadsheet 公開資料模型、RichData 結構與公式解析器完整 AST 節點型別之解析與建構（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ComplexExcelFormulasAndRichSpreadsheetModels_When_ParsedAndConstructed_Then_ProducesConcreteAstAndModels()
    {
        // Arrange
        var consolidateRef = new ExcelDataConsolidateRef("A1:C10", "Q1", null);
        var extCell = new ExcelExternalLinkCellValue("B2", 125.5);
        var queryField = new ExcelQueryTableFieldOptions("Revenue", TableColumnId: 1);
        var calcField = new PivotCalculatedFieldModel("Margin", "=Profit/Revenue", "0.0%");
        var protRange = new ProtectedRangeOptions { Name = "LockedZone", Sqref = "A1:D5" };
        var richStruct = new ExcelRichValueStructureDefinition { TypeName = "_localImage" };
        var richRecord = new ExcelRichValueRecord { StructureIndex = 0, FallbackValue = "Image" };
        var spbStruct = new ExcelSupportingPropertyBagStructureDefinition();
        var gradStop = new ExcelGradientStop(0.5, "2563EB");
        var tableElem = new ExcelCustomTableStyleElementOptions { Bold = true, FillColorHex = "EFF6FF" };

        // Act
        FormulaParseResult arrayParse = SpreadsheetFormulaParser.Parse("={1,2;3,4}");
        FormulaParseResult structParse = SpreadsheetFormulaParser.Parse("=SUM(Sales[[#Data],[Amount]], DefinedTax, A1#, -5%, (B1:B2, C1:C2), LAMBDA(x,x+1)(10))");
        ExcelGradientType[] gradTypes = Enum.GetValues<ExcelGradientType>();
        ExcelFontVerticalAlign[] vAligns = Enum.GetValues<ExcelFontVerticalAlign>();
        FormulaTokenKind[] tokenKinds = Enum.GetValues<FormulaTokenKind>();
        StructuredRefScope[] scopes = Enum.GetValues<StructuredRefScope>();
        FormulaUnaryOperator[] unaryOps = Enum.GetValues<FormulaUnaryOperator>();
        StreamingCellValueKind[] streamKinds = Enum.GetValues<StreamingCellValueKind>();
        FormulaToken firstToken = structParse.Tokens[0];

        // Assert
        Assert.IsTrue(arrayParse.Success);
        Assert.IsInstanceOfType<FormulaArrayLiteralExpression>(arrayParse.Root);
        Assert.IsTrue(structParse.Success);
        var sumCall = (FormulaFunctionCallExpression)structParse.Root!;
        Assert.IsInstanceOfType<FormulaStructuredReferenceExpression>(sumCall.Arguments[0]);
        Assert.IsInstanceOfType<FormulaNameExpression>(sumCall.Arguments[1]);
        Assert.IsInstanceOfType<FormulaSpillRangeExpression>(sumCall.Arguments[2]);
        Assert.IsInstanceOfType<FormulaUnaryExpression>(sumCall.Arguments[3]);
        Assert.IsInstanceOfType<FormulaUnionExpression>(sumCall.Arguments[4]);
        Assert.IsInstanceOfType<FormulaInvokeExpression>(sumCall.Arguments[5]);
        Assert.AreNotEqual(FormulaTokenKind.End, firstToken.Kind);
        Assert.AreEqual("Q1", consolidateRef.Sheet);
        Assert.AreEqual("B2", extCell.CellRef);
        Assert.AreEqual("Revenue", queryField.Name);
        Assert.AreEqual("Margin", calcField.Name);
        Assert.AreEqual("LockedZone", protRange.Name);
        Assert.AreEqual("_localImage", richStruct.TypeName);
        Assert.AreEqual("Image", richRecord.FallbackValue);
        Assert.AreEqual(0, spbStruct.Keys.Count);
        Assert.AreEqual(0.5, gradStop.Position);
        Assert.IsTrue(tableElem.Bold);
        Assert.AreEqual(2, gradTypes.Length);
        Assert.AreEqual(3, vAligns.Length);
        Assert.IsTrue(tokenKinds.Contains(FormulaTokenKind.QuotedIdentifier));
        Assert.IsTrue(scopes.Contains(StructuredRefScope.Data));
        Assert.AreEqual(3, unaryOps.Length);
        Assert.IsTrue(streamKinds.Contains(StreamingCellValueKind.Decimal));
    }

    /// <summary>
    /// 測試語法損毀之試算表公式經 SpreadsheetFormulaParser.Parse 解析時應回報 Success 為 false 且不拋出例外（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_MalformedFormulaSyntax_When_Parsed_Then_ReturnsUnsuccessfulParseResult()
    {
        // Arrange
        const string brokenFormula = "=SUM(1, , * )";

        // Act
        FormulaParseResult result = SpreadsheetFormulaParser.Parse(brokenFormula);

        // Assert
        Assert.IsFalse(result.Success);
        Assert.IsNotNull(result.ErrorMessage);
        Assert.IsTrue(result.ErrorPosition >= 0);
    }

    /// <summary>
    /// 測試 PDF 電子發票中繼資料、無障礙語意標籤、書籤、圖層重複模式與行內排版列舉之端對端行為（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PdfAccessibilityBookmarksAndInlinedLayoutTypes_When_Composed_Then_ProducesValidPdfAndPreservesModels()
    {
        // Arrange
        PdfFacturXProfile firstProfile = Enum.GetValues<PdfFacturXProfile>()[0];
        var facturX = new PdfFacturXMetadata("factur-x.xml", firstProfile);
        var tagSpec = new PdfSemanticTagSpec("P", AltText: "Accessible paragraph", Language: "zh-TW");
        var bookmark = new PdfBookmarkItem("Chapter 1", PageNumber1Based: 1, Level: 1);
        var layerDef = new PdfOptionalLayerDefinition("grid", "Grid Overlay");

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .DefineLayer(layerDef.Id, layerDef.Name, layerDef.VisibleByDefault)
            .AddBookmark(bookmark.Title, bookmark.PageNumber1Based, bookmark.Level)
            .Compose(c => c.SemanticTag(tagSpec.Role, altText: tagSpec.AltText, language: tagSpec.Language).Inlined(inl =>
            {
                inl.Spacing(8.0);
                inl.Item().Text("Left");
                inl.Item().Text("Right");
            }))
            .ToBytes();
        PdfLayerRepeatMode[] repeatModes = Enum.GetValues<PdfLayerRepeatMode>();
        PdfConformanceSeverity[] severities = Enum.GetValues<PdfConformanceSeverity>();
        PdfInlinedAlignment[] inlinedAligns = Enum.GetValues<PdfInlinedAlignment>();
        PdfInlinedBaseline[] inlinedBaselines = Enum.GetValues<PdfInlinedBaseline>();

        // Assert
        Assert.IsTrue(pdf.Length > 100);
        Assert.AreEqual("factur-x.xml", facturX.FileName);
        Assert.AreEqual("P", tagSpec.Role);
        Assert.AreEqual(3, repeatModes.Length);
        Assert.AreEqual(3, severities.Length);
        Assert.IsTrue(inlinedAligns.Contains(PdfInlinedAlignment.SpaceBetween));
        Assert.IsTrue(inlinedBaselines.Contains(PdfInlinedBaseline.Middle));
    }

    /// <summary>
    /// 測試 PDF 重複註冊相同 OCG 圖層識別碼時應擲出 ArgumentException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_DuplicateOptionalLayerId_When_DefiningLayerOnPdfBuilder_Then_ThrowsArgumentException()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf().DefineLayer("dup", "Layer One");

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => builder.DefineLayer("dup", "Layer Two"));
    }
}
