using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Morion.Document 1.3.0 純託管圖片融合特效處理器與 Word/PPTX/Excel/PDF/HTML 定位插圖及轉換能力。
/// </summary>
[TestClass]
public sealed class DocumentImageEffectsAndInsertionTests
{
    private static readonly string[] ExpectedBulletItems =
    [
        "Zero NuGet dependencies",
        "Deterministic image pipeline"
    ];

    private static readonly string[] ExpectedWordParagraphMarkers =
    [
        "IMAGE:IndexZeroImg",
        "IMAGE:StartImg",
        "TEXT:INTRO",
        "IMAGE:BeforeImg",
        "TEXT:ANCHOR_MID",
        "IMAGE:AfterImg",
        "TEXT:TAIL",
        "IMAGE:Bound Hero",
        "IMAGE:AppendedImg"
    ];

    private string _tempDir = null!;

    /// <summary>
    /// 初始化確定性測試暫存目錄。
    /// </summary>
    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_ImageEffects_Deterministic");
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }

        Directory.CreateDirectory(_tempDir);
    }

    /// <summary>
    /// 清理測試暫存目錄。
    /// </summary>
    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試全部 16 種圖片融合預設在純託管管線下皆產生決定性且有效的 RGBA PNG，並保留中心不透明度或透明化邊緣。
    /// </summary>
    [TestMethod]
    [DataRow(ImageBlendPreset.None)]
    [DataRow(ImageBlendPreset.SoftFrame)]
    [DataRow(ImageBlendPreset.FadeBottom)]
    [DataRow(ImageBlendPreset.FadeLeft)]
    [DataRow(ImageBlendPreset.FadeRight)]
    [DataRow(ImageBlendPreset.FadeTop)]
    [DataRow(ImageBlendPreset.FadeHorizontal)]
    [DataRow(ImageBlendPreset.FadeVertical)]
    [DataRow(ImageBlendPreset.FadeVignette)]
    [DataRow(ImageBlendPreset.DeckledPaper)]
    [DataRow(ImageBlendPreset.TornPaper)]
    [DataRow(ImageBlendPreset.WatercolorBleed)]
    [DataRow(ImageBlendPreset.DreamySoft)]
    [DataRow(ImageBlendPreset.CircleBadge)]
    [DataRow(ImageBlendPreset.RoundedCard)]
    [DataRow(ImageBlendPreset.PageBlend)]
    public void Given_SolidPngAndBlendPreset_When_ApplyingEffectsTwice_Then_ProducesDeterministicValidPng(ImageBlendPreset preset)
    {
        // Arrange
        byte[] sourcePng = CreateSolidPatternPng(64, 64, 42, 120, 210);
        DocumentImageEffectOptions options = DocumentImageEffectOptions.FromPreset(preset, blendBackgroundHex: "FFFFFF");

        // Act
        byte[] firstOutput = DocumentImageEffectProcessor.Apply(sourcePng, options);
        byte[] secondOutput = DocumentImageEffectProcessor.Apply(sourcePng, options);

        // Assert
        CollectionAssert.AreEqual(firstOutput, secondOutput);
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(firstOutput, out DecodedRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.IsTrue(decoded.Width >= 64 && decoded.Height >= 64);

        if (preset == ImageBlendPreset.None)
        {
            CollectionAssert.AreEqual(sourcePng, firstOutput);
        }
        else
        {
            Assert.IsTrue(decoded.HasNonOpaqueAlpha, $"Preset {preset} should introduce non-opaque alpha regions.");
            byte centerAlpha = GetAlphaAt(decoded, decoded.Width / 2, decoded.Height / 2);
            Assert.IsTrue(centerAlpha >= 140, $"Preset {preset} center alpha ({centerAlpha}) should remain visibly opaque.");
        }
    }

    /// <summary>
    /// 測試無效效果參數（例如負數羽化或非法色碼）應拋出 ArgumentException，而無法解碼之 JPEG 應安全原樣退回。
    /// </summary>
    [TestMethod]
    public void Given_InvalidEffectOptionsOrNonPngPayload_When_ApplyingEffects_Then_RejectsInvalidOptionsAndPassesThroughJpeg()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPatternPng(32, 32, 30, 90, 180);
        byte[] jpegHeader = OoxmlTestFixtures.CreateMinimalJpegHeader(64, 48);
        var invalidOptions = new DocumentImageEffectOptions
        {
            FadeDepth = 1.5,
            TintColorHex = "NOTHEX"
        };
        DocumentImageEffectOptions validOptions = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.FadeBottom);

        // Act
        byte[] jpegResult = DocumentImageEffectProcessor.Apply(jpegHeader, validOptions);

        // Assert
        Assert.ThrowsException<ArgumentException>(() => DocumentImageEffectProcessor.Apply(sourcePng, invalidOptions));
        CollectionAssert.AreEqual(jpegHeader, jpegResult);
    }

    /// <summary>
    /// 測試下緣漸隱、圓形徽章、暈影與擴散陰影各自之關鍵 Alpha 與畫布擴展幾何特性。
    /// </summary>
    [TestMethod]
    public void Given_SpecificBlendPresets_When_ApplyingEffects_Then_MatchesExpectedAlphaGeometryAndShadowExpansion()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPatternPng(64, 64, 24, 100, 190);
        DocumentImageEffectOptions fadeBottom = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.FadeBottom);
        DocumentImageEffectOptions fadeVignette = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.FadeVignette);
        DocumentImageEffectOptions circleBadge = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.CircleBadge);
        DocumentImageEffectOptions deckled = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.DeckledPaper);
        DocumentImageEffectOptions torn = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.TornPaper);
        DocumentImageEffectOptions watercolor = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.WatercolorBleed);
        DocumentImageEffectOptions dreamy = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.DreamySoft);
        DocumentImageEffectOptions shadowCard = new()
        {
            ShapeMask = ImageShapeMask.RoundedRectangle,
            CornerRadiusRatio = 0.2,
            DropShadow = true,
            ShadowBlurPx = 6,
            ShadowOffsetX = 3,
            ShadowOffsetY = 5,
            ShadowOpacity = 0.4
        };

        // Act
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, fadeBottom), out DecodedRgbaImage? bottomImg));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, fadeVignette), out DecodedRgbaImage? vignetteImg));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, circleBadge), out DecodedRgbaImage? circleImg));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, deckled), out DecodedRgbaImage? deckledImg));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, torn), out DecodedRgbaImage? tornImg));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, watercolor), out DecodedRgbaImage? watercolorImg));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, dreamy), out DecodedRgbaImage? dreamyImg));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(DocumentImageEffectProcessor.Apply(sourcePng, shadowCard), out DecodedRgbaImage? shadowImg));

        // Assert
        Assert.IsNotNull(bottomImg);
        Assert.IsNotNull(vignetteImg);
        Assert.IsNotNull(circleImg);
        Assert.IsNotNull(deckledImg);
        Assert.IsNotNull(tornImg);
        Assert.IsNotNull(watercolorImg);
        Assert.IsNotNull(dreamyImg);
        Assert.IsNotNull(shadowImg);

        Assert.IsTrue(GetAlphaAt(bottomImg, 32, 4) > 230);
        Assert.IsTrue(GetAlphaAt(bottomImg, 32, 63) < 20);
        Assert.IsTrue(GetAlphaAt(vignetteImg, 0, 0) < 30);
        Assert.IsTrue(GetAlphaAt(vignetteImg, 32, 32) > 220);
        Assert.AreEqual(0, GetAlphaAt(circleImg, 1, 1));
        Assert.AreEqual(255, GetAlphaAt(circleImg, 32, 32));
        Assert.IsTrue(HasVaryingEdgeAlpha(deckledImg, sourceHeight: 64, topOffset: Math.Max(0, (8 * 2) - 4)));
        Assert.IsTrue(HasVaryingEdgeAlpha(tornImg, sourceHeight: 64, topOffset: Math.Max(0, (10 * 2) - 5)));
        Assert.IsTrue(HasVaryingEdgeAlpha(watercolorImg, sourceHeight: 64, topOffset: 0));
        Assert.IsTrue(GetAlphaAt(dreamyImg, 0, 0) < GetAlphaAt(dreamyImg, 32, 32));
        Assert.IsTrue(shadowImg.Width > 64 && shadowImg.Height > 64);
        // Drop shadow expands by 2*blurR±offset (padL=9, padR=15, padT=7, padB=17 -> 88x88); sample just outside the source card's bottom-right corner.
        int shadowPadL = (6 * 2) - 3;
        int shadowPadT = (6 * 2) - 5;
        Assert.IsTrue(GetAlphaAt(shadowImg, shadowPadL + 64 + 1, shadowPadT + 64 + 2) > 0);
    }

    /// <summary>
    /// 測試 PageBlend 指定白底時應把半透明過渡邊緣 RGB 貼合至目標背景色，避免深色光暈殘留。
    /// </summary>
    [TestMethod]
    public void Given_DarkImageWithPageBlendOnWhite_When_ApplyingEffects_Then_TranslucentEdgeRgbBlendsTowardWhite()
    {
        // Arrange
        byte[] darkPng = CreateSolidPatternPng(64, 64, 10, 12, 16);
        DocumentImageEffectOptions pageBlendWhite = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.PageBlend, blendBackgroundHex: "FFFFFF");

        // Act
        byte[] result = DocumentImageEffectProcessor.Apply(darkPng, pageBlendWhite);

        // Assert
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(result, out DecodedRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        bool foundHaloFreeSemiTransparentPixel = false;
        for (int i = 0; i < decoded.RgbaPixels.Length; i += 4)
        {
            byte a = decoded.RgbaPixels[i + 3];
            if (a > 10 && a < 180)
            {
                byte r = decoded.RgbaPixels[i];
                byte g = decoded.RgbaPixels[i + 1];
                byte b = decoded.RgbaPixels[i + 2];
                if (r > 80 && g > 80 && b > 80)
                {
                    foundHaloFreeSemiTransparentPixel = true;
                    break;
                }
            }
        }

        Assert.IsTrue(foundHaloFreeSemiTransparentPixel, "Translucent edges should blend toward FFFFFF to prevent dark halos.");
    }

    /// <summary>
    /// 測試 WordTemplateEditor 各定位插圖方法與範本繫結圖片效果皆正確置於指定段落順序並通過 OpenXmlSdk 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentAndTemplateBindings_When_InsertingPositionedBlendedImages_Then_ParagraphOrderAndSchemaAreValid()
    {
        // Arrange
        byte[] imgBytes = CreateSolidPatternPng(64, 48, 25, 110, 200);
        string imgPath = Path.Combine(_tempDir, "word-chart.png");
        File.WriteAllBytes(imgPath, imgBytes);

        byte[] baseDocx = MorionDocument.CreateWord()
            .AddParagraph("INTRO")
            .AddParagraph("ANCHOR_MID")
            .AddParagraph("TAIL")
            .AddParagraph("Hero: {{image:HeroBanner}}")
            .ToBytes();

        var templateData = TemplateDataModel.Create()
            .SetImage("HeroBanner", imgBytes, widthInches: 4.0, altText: "Bound Hero",
                effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.PageBlend, "FFFFFF"));

        // Act
        byte[] editedDocx = MorionDocument.OpenWordTemplate(baseDocx)
            .InsertImageAtStart(imgBytes, maxWidthInches: 4.5, effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.SoftFrame), altText: "StartImg")
            .InsertImageBefore("ANCHOR_MID", imgPath, maxWidthInches: 4.0, effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.FadeBottom), altText: "BeforeImg")
            .InsertImageAfter("ANCHOR_MID", imgBytes, maxWidthInches: 4.0, effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.CircleBadge), altText: "AfterImg")
            .InsertImageAtParagraph(0, imgBytes, maxWidthInches: 3.5, effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.DeckledPaper), altText: "IndexZeroImg", insertBefore: true)
            .AppendImage(imgBytes, maxWidthInches: 3.0, effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.RoundedCard), altText: "AppendedImg")
            .BindData(templateData)
            .ToBytes();

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(editedDocx, OoxmlDocumentKind.Word);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));

        List<string> paragraphMarkers = InspectWordBodyMarkers(editedDocx);
        CollectionAssert.AreEqual(ExpectedWordParagraphMarkers, paragraphMarkers);
    }

    /// <summary>
    /// 測試 WordDocumentBuilder 流暢介面 WithEffects / WithBlendPreset 輸出有效 DOCX 與融合 PNG。
    /// </summary>
    [TestMethod]
    public void Given_WordBuilderWithBlendPreset_When_SavingDocx_Then_ValidatesWithOpenXmlSdkAndEmbedsAlphaPng()
    {
        // Arrange
        byte[] sourcePng = CreateSolidPatternPng(64, 48, 40, 140, 180);

        // Act
        byte[] docx = MorionDocument.CreateWord()
            .AddHeading("Visual Section", level: 1)
            .AddImage(sourcePng, img => img
                .MaxWidthInches(4.2)
                .WithBlendPreset(ImageBlendPreset.WatercolorBleed, "FFFFFF")
                .AltText("Watercolor Visual"))
            .ToBytes();

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        byte[] embeddedMedia = ReadFirstArchiveMediaBytes(docx, "word/media/");
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(embeddedMedia, out DecodedRgbaImage? decoded));
        Assert.IsNotNull(decoded);
        Assert.IsTrue(decoded.HasNonOpaqueAlpha);
    }

    /// <summary>
    /// 測試 PowerPoint 語意投影片插圖與 PresentationTemplateEditor.AddImageToSlide 皆通過 OpenXmlSdk 且正確註冊圖片資源。
    /// </summary>
    [TestMethod]
    public void Given_PresentationSemanticDeckAndEditor_When_AddingBlendedImages_Then_ValidatesWithOpenXmlSdkAndEmbedsImages()
    {
        // Arrange
        byte[] heroPng = CreateSolidPatternPng(64, 48, 50, 120, 210);
        byte[] badgePng = CreateSolidPatternPng(48, 48, 200, 90, 60);
        string badgePath = Path.Combine(_tempDir, "badge.png");
        File.WriteAllBytes(badgePath, badgePng);

        byte[] baseDeck = MorionDocument.CreatePresentation()
            .WithTheme("FluentDark")
            .AddCoverSlide(new CoverSlideSpec
            {
                Title = "Morion.Document 1.3",
                Subtitle = "Pure-Managed Blending",
                ImageBytes = heroPng,
                ImageEffects = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.PageBlend)
            })
            .AddBulletsSlide(new BulletsSlideSpec
            {
                Title = "Key Capabilities",
                Items = ExpectedBulletItems,
                ImagePath = badgePath,
                ImageEffects = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.CircleBadge)
            })
            .AddBentoCardsSlide(new BentoCardsSlideSpec
            {
                Title = "Visual Cards",
                Cards =
                [
                    new BentoCardItem { Title = "Card A", ImageBytes = heroPng, ImageEffects = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.RoundedCard) },
                    new BentoCardItem { Title = "Card B", Body = "Standard text card" }
                ]
            })
            .AddSemanticSlide(new BlankSlideSpec
            {
                ImageBytes = badgePng,
                ImageEffects = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.DeckledPaper),
                ImageXInches = 2.0,
                ImageYInches = 1.5,
                ImageWidthInches = 4.0,
                ImageHeightInches = 3.0
            })
            .ToBytes();

        // Act
        byte[] editedDeck = MorionDocument.OpenPresentationTemplate(baseDeck)
            .AddImageToSlide(1, heroPng, xInches: 8.0, yInches: 4.5, maxWidthInches: 3.5, maxHeightInches: 2.0,
                effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.SoftFrame), altText: "OverlayLogo")
            .AddImageToSlide(2, badgePath, xInches: 9.0, yInches: 5.0, maxWidthInches: 2.0, maxHeightInches: 1.5,
                effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.TornPaper), altText: "PathOverlay")
            .ToBytes();

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(editedDeck, OoxmlDocumentKind.Presentation);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        using var inspectMs = new MemoryStream(editedDeck);
        OoxmlInspectionReport inspection = MorionDocument.Inspect(inspectMs);
        Assert.AreEqual(6, inspection.Parts.Count(p => p.StartsWith("ppt/media/", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// 測試 Excel WorksheetBuilder.AddImage 與 WorkbookTemplateEditor.AddImageToSheet 套用圖片效果後通過 OpenXmlSdk 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookAndSheetEditor_When_AddingBlendedImages_Then_ValidatesWithOpenXmlSdkAndEmbedsAlphaPng()
    {
        // Arrange
        byte[] chartPng = CreateSolidPatternPng(64, 48, 16, 124, 16);
        string chartPath = Path.Combine(_tempDir, "excel-badge.png");
        File.WriteAllBytes(chartPath, chartPng);

        byte[] baseWorkbook = MorionDocument.CreateWorkbook()
            .AddSheet("Summary", ws => ws
                .AddHeaderRow("Metric", "Value")
                .AddRow("Accuracy", 99)
                .AddImage(chartPng, fromCol1Based: 4, fromRow1Based: 2, widthPx: 120, heightPx: 90,
                    effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.RoundedCard)))
            .ToBytes();

        // Act
        byte[] editedWorkbook = MorionDocument.OpenWorkbookTemplate(baseWorkbook)
            .AddImageToSheet("Summary", chartPath, fromCol1Based: 4, fromRow1Based: 9, widthPx: 96, heightPx: 96,
                effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.CircleBadge))
            .ToBytes();

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(editedWorkbook, OoxmlDocumentKind.Spreadsheet);
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        using var inspectMs = new MemoryStream(editedWorkbook);
        OoxmlInspectionReport inspection = MorionDocument.Inspect(inspectMs);
        Assert.AreEqual(2, inspection.Parts.Count(p => p.StartsWith("xl/media/", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// 測試 PDF 產生、DOCX/PPTX 轉 PDF 與 StampPdfImage 皆輸出具 /SMask 透明遮罩之有效 PDF 並保留原有文字。
    /// </summary>
    [TestMethod]
    public void Given_BlendedImageInWordPptxAndPdf_When_ExportingAndStampingPdf_Then_PreservesTextAndEmitsSMask()
    {
        // Arrange
        byte[] badgePng = CreateSolidPatternPng(64, 64, 180, 60, 40);
        DocumentImageEffectOptions blend = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.CircleBadge);

        byte[] docx = MorionDocument.CreateWord()
            .AddHeading("PDF Export Blend", level: 1)
            .AddImage(badgePng, img => img.MaxWidthInches(2.5).WithEffects(blend))
            .ToBytes();

        byte[] composedPdf = MorionDocument.CreatePdf()
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Original Invoice Line");
                col.Item().Image(badgePng, maxWidthPt: 80, maxHeightPt: null, effects: blend);
            }))
            .ToBytes();

        // Act
        byte[] exportedWordPdf = MorionDocument.ConvertToPdf(docx);
        byte[] stampedPdf = MorionDocument.StampPdfImage(composedPdf, badgePng, page1Based: 1, xPt: 400, yPt: 40, maxWidthPt: 90, maxHeightPt: 90,
            effects: DocumentImageEffectOptions.FromPreset(ImageBlendPreset.DeckledPaper));

        // Assert
        PdfInspectionReport wordPdfReport = MorionDocument.InspectPdf(exportedWordPdf);
        PdfInspectionReport stampedReport = MorionDocument.InspectPdf(stampedPdf);
        Assert.IsTrue(wordPdfReport.ImageCount >= 1);
        Assert.IsTrue(stampedReport.ImageCount >= 2);
        StringAssert.Contains(MorionDocument.ExtractPdfText(stampedPdf), "Original Invoice Line");
        StringAssert.Contains(Encoding.ASCII.GetString(exportedWordPdf), "/SMask");
        StringAssert.Contains(Encoding.ASCII.GetString(stampedPdf), "/SMask");
    }

    /// <summary>
    /// 測試 ConvertToHtml 匯出 Word 與 PowerPoint 時保留透明融合 Base64 PNG 與對應樣式。
    /// </summary>
    [TestMethod]
    public void Given_WordAndPresentationWithBlendedImages_When_ConvertingToHtml_Then_EmbedsPngDataUris()
    {
        // Arrange
        byte[] img = CreateSolidPatternPng(48, 48, 70, 100, 220);
        byte[] docx = MorionDocument.CreateWord()
            .AddImage(img, i => i.MaxWidthInches(2.0).WithBlendPreset(ImageBlendPreset.CircleBadge))
            .ToBytes();
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddCoverSlide(new CoverSlideSpec
            {
                Title = "HTML Export",
                ImageBytes = img,
                ImageEffects = DocumentImageEffectOptions.FromPreset(ImageBlendPreset.SoftFrame)
            })
            .ToBytes();

        // Act
        string wordHtml = MorionDocument.ConvertToHtml(docx);
        string pptxHtml = MorionDocument.ConvertToHtml(pptx);

        // Assert
        StringAssert.Contains(wordHtml, "data:image/png;base64,");
        StringAssert.Contains(pptxHtml, "data:image/png;base64,");
    }

    private static byte[] CreateSolidPatternPng(int width, int height, byte r, byte g, byte b)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int idx = (y * width + x) * 4;
                rgba[idx] = (byte)Math.Clamp(r + (x % 16), 0, 255);
                rgba[idx + 1] = (byte)Math.Clamp(g + (y % 16), 0, 255);
                rgba[idx + 2] = b;
                rgba[idx + 3] = 255;
            }
        }

        return PureManagedImageCodec.EncodePng(new DecodedRgbaImage(width, height, rgba, HasNonOpaqueAlpha: false));
    }

    private static byte GetAlphaAt(DecodedRgbaImage image, int x, int y)
    {
        int idx = (y * image.Width + x) * 4;
        return image.RgbaPixels[idx + 3];
    }

    private static bool HasVaryingEdgeAlpha(DecodedRgbaImage image, int sourceHeight, int topOffset)
    {
        int topRow = Math.Clamp(topOffset + 2, 0, image.Height - 1);
        int bottomRow = Math.Clamp(topOffset + sourceHeight - 3, 0, image.Height - 1);
        var borderAlphas = new HashSet<byte>();
        for (int x = 0; x < image.Width; x++)
        {
            borderAlphas.Add(GetAlphaAt(image, x, topRow));
            borderAlphas.Add(GetAlphaAt(image, x, bottomRow));
        }

        return borderAlphas.Count > 2;
    }

    private static List<string> InspectWordBodyMarkers(byte[] docxBytes)
    {
        using var ms = new MemoryStream(docxBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry docEntry = zip.GetEntry("word/document.xml")!;
        using Stream docStream = docEntry.Open();
        XDocument doc = XDocument.Load(docStream);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

        var markers = new List<string>();
        foreach (XElement p in doc.Root!.Element(w + "body")!.Elements(w + "p"))
        {
            XElement? docPr = p.Descendants(wp + "docPr").FirstOrDefault();
            if (docPr is not null)
            {
                markers.Add("IMAGE:" + (string?)docPr.Attribute("descr"));
            }
            else
            {
                string text = string.Concat(p.Descendants(w + "t").Select(t => t.Value));
                markers.Add("TEXT:" + text);
            }
        }

        return markers;
    }

    private static byte[] ReadFirstArchiveMediaBytes(byte[] packageBytes, string prefix)
    {
        using var ms = new MemoryStream(packageBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.Entries.First(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        using Stream stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
