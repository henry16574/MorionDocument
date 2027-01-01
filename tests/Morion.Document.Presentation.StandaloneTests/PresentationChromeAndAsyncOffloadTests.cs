using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Presentation;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Presentation.StandaloneTests;

/// <summary>驗證 Cycle 3B Presentation 深度稽核所確認之 6 項缺陷修復與回歸防禦（#5–#10）。</summary>
[TestClass]
public sealed class PresentationChromeAndAsyncOffloadTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P188 = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";

    private static readonly byte[] MinimalPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    #region #5 BackgroundGradient 非有限角度防禦與 UTF-8 / ThemeApplier 保護

    /// <summary>驗證內容投影片 BackgroundGradient 傳入 NaN 或無窮大角度時立即拋出 ArgumentOutOfRangeException（#5 反面測試）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_NonFiniteGradientAngle_When_SlideBackgroundGradient_Then_ThrowsArgumentOutOfRangeException(double angleDegrees)
    {
        // Arrange
        var builder = new PresentationBuilder();

        // Act
        Action act = () => builder.AddSlide(s => s.BackgroundGradient("0F6CBD", "115EA3", angleDegrees));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證封面投影片 BackgroundGradient 傳入 NaN 或無窮大角度時立即拋出 ArgumentOutOfRangeException（#5 反面測試）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_NonFiniteGradientAngle_When_TitleSlideBackgroundGradient_Then_ThrowsArgumentOutOfRangeException(double angleDegrees)
    {
        // Arrange
        var builder = new PresentationBuilder();

        // Act
        Action act = () => builder.AddTitleSlide(t => t.Title("Cover").BackgroundGradient("0F6CBD", "115EA3", angleDegrees));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證內容投影片 BackgroundGradient 傳入有限負角度於 UTF-8 快速路徑輸出合法 ST_PositiveFixedAngle（#5 正面測試）。</summary>
    [TestMethod]
    public void Given_FiniteNegativeGradientAngle_When_SlideBuiltOnUtf8FastPath_Then_EmitsValidPositiveFixedAngle()
    {
        // Arrange
        PresentationBuilder builder = new PresentationBuilder()
            .AddSlide(s => s.BackgroundGradient("0F6CBD", "115EA3", -45.0).Title("Gradient"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        string? angAttr = (string?)slide1.Descendants(A + "lin").First().Attribute("ang");
        Assert.IsTrue(int.TryParse(angAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ang));
        Assert.AreEqual(18900000, ang);
    }

    /// <summary>驗證主題套用器面對含 NaN 或無窮大漸層角度之主題時，防禦性回退為合法角度 0（#5 反面防禦）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_ThemeWithNonFiniteGradientAngle_When_TemplateEditorApplyTheme_Then_EmitsValidZeroAngle(double angleDegrees)
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.BackgroundColor("FFFFFF").Title("Base"))
            .ToBytes();
        OoxmlTheme theme = OoxmlThemePresets.FluentLight.ToBuilder()
            .Background("#FFFFFF", "#E8F0FE", angleDegrees)
            .Build();

        // Act
        byte[] applied = PresentationTemplateEditor.Open(baseDeck).ApplyTheme(theme).ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(applied, "ppt/slides/slide1.xml");
        Assert.AreEqual("0", (string?)slide1.Descendants(A + "lin").First().Attribute("ang"));
    }

    /// <summary>驗證主題套用器面對有限漸層角度時輸出精確對應之 ST_PositiveFixedAngle（#5 正面測試）。</summary>
    [TestMethod]
    public void Given_ThemeWithFiniteGradientAngle_When_TemplateEditorApplyTheme_Then_EmitsExpectedPositiveFixedAngle()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create()
            .AddSlide(s => s.BackgroundColor("FFFFFF").Title("Base"))
            .ToBytes();
        OoxmlTheme theme = OoxmlThemePresets.FluentLight.ToBuilder()
            .Background("#FFFFFF", "#E8F0FE", 45.0)
            .Build();

        // Act
        byte[] applied = PresentationTemplateEditor.Open(baseDeck).ApplyTheme(theme).ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(applied, "ppt/slides/slide1.xml");
        Assert.AreEqual("2700000", (string?)slide1.Descendants(A + "lin").First().Attribute("ang"));
    }

    #endregion

    #region #6 建構器 NaN / Infinity 數值防禦

    /// <summary>驗證 SlideTableCellBuilder.FontSize 傳入非有限值或非正值時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(0.0)]
    public void Given_InvalidFontSize_When_SlideTableCellBuilderFontSize_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var cell = new SlideTableCellBuilder();

        // Act
        Action act = () => cell.FontSize(pt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideTableCellBuilder.Borders 傳入非有限線寬時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_NonFiniteWidth_When_SlideTableCellBuilderBorders_Then_ThrowsArgumentOutOfRangeException(double widthPt)
    {
        // Arrange
        var cell = new SlideTableCellBuilder();

        // Act
        Action act = () => cell.Borders("000000", widthPt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideTableCellBuilder 各單邊與對角線框線方法傳入非有限線寬時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow("Left", double.NaN)]
    [DataRow("Left", double.PositiveInfinity)]
    [DataRow("Right", double.NaN)]
    [DataRow("Right", double.PositiveInfinity)]
    [DataRow("Top", double.NaN)]
    [DataRow("Top", double.PositiveInfinity)]
    [DataRow("Bottom", double.NaN)]
    [DataRow("Bottom", double.NegativeInfinity)]
    [DataRow("DiagonalDown", double.NaN)]
    [DataRow("DiagonalDown", double.PositiveInfinity)]
    [DataRow("DiagonalUp", double.NaN)]
    [DataRow("DiagonalUp", double.PositiveInfinity)]
    public void Given_NonFiniteWidth_When_SlideTableCellBuilderEdgeBorder_Then_ThrowsArgumentOutOfRangeException(string edge, double widthPt)
    {
        // Arrange
        var cell = new SlideTableCellBuilder();

        // Act
        Action act = edge switch
        {
            "Left" => () => cell.BorderLeft("000000", widthPt),
            "Right" => () => cell.BorderRight("000000", widthPt),
            "Top" => () => cell.BorderTop("000000", widthPt),
            "Bottom" => () => cell.BorderBottom("000000", widthPt),
            "DiagonalDown" => () => cell.BorderDiagonalDown("000000", widthPt),
            _ => () => cell.BorderDiagonalUp("000000", widthPt)
        };

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideImageOptions.Border 傳入非有限值或非正線寬時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(0.0)]
    public void Given_InvalidWidth_When_SlideImageOptionsBorder_Then_ThrowsArgumentOutOfRangeException(double widthPt)
    {
        // Arrange
        var opts = new SlideImageOptions();

        // Act
        Action act = () => opts.Border("0F6CBD", widthPt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideImageOptions.Rotation 傳入非有限角度時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_NonFiniteAngle_When_SlideImageOptionsRotation_Then_ThrowsArgumentOutOfRangeException(double degrees)
    {
        // Arrange
        var opts = new SlideImageOptions();

        // Act
        Action act = () => opts.Rotation(degrees);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideImageOptions.Crop 任一裁切邊傳入非有限值時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN, 0.0, 0.0, 0.0)]
    [DataRow(0.0, double.PositiveInfinity, 0.0, 0.0)]
    [DataRow(0.0, 0.0, double.NegativeInfinity, 0.0)]
    [DataRow(0.0, 0.0, 0.0, double.NaN)]
    public void Given_NonFiniteCropInset_When_SlideImageOptionsCrop_Then_ThrowsArgumentOutOfRangeException(
        double left, double top, double right, double bottom)
    {
        // Arrange
        var opts = new SlideImageOptions();

        // Act
        Action act = () => opts.Crop(left, top, right, bottom);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideConnectorBuilder.WidthPt 傳入非有限值或非正線寬時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(0.0)]
    public void Given_InvalidWidth_When_SlideConnectorBuilderWidthPt_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var connector = new SlideConnectorBuilder();

        // Act
        Action act = () => connector.WidthPt(pt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichRunBuilder.FontSize 傳入非有限值或非正字級時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(0.0)]
    public void Given_InvalidFontSize_When_SlideRichRunBuilderFontSize_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.AddRun("Run", r => r.FontSize(pt));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichRunBuilder.CharacterSpacingPt 傳入非有限字距時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_NonFiniteSpacing_When_SlideRichRunBuilderCharacterSpacingPt_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.AddRun("Run", r => r.CharacterSpacingPt(pt));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichRunBuilder.UnderlineLine 傳入非有限底線寬度時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_NonFiniteWidth_When_SlideRichRunBuilderUnderlineLine_Then_ThrowsArgumentOutOfRangeException(double widthPt)
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.AddRun("Run", r => r.UnderlineLine("0F6CBD", widthPt));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichParagraphBuilder.SpaceBeforePt 傳入非有限或負間距時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(-1.0)]
    public void Given_InvalidSpaceBefore_When_SlideRichParagraphBuilderSpaceBeforePt_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.SpaceBeforePt(pt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichParagraphBuilder.SpaceAfterPt 傳入非有限或負間距時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(-1.0)]
    public void Given_InvalidSpaceAfter_When_SlideRichParagraphBuilderSpaceAfterPt_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.SpaceAfterPt(pt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichParagraphBuilder.LineSpacing 傳入非有限或非正行距時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(0.0)]
    public void Given_InvalidLineSpacing_When_SlideRichParagraphBuilderLineSpacing_Then_ThrowsArgumentOutOfRangeException(double multiple)
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.LineSpacing(multiple);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichParagraphBuilder.AddTabStop 傳入非有限或負定位點時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(-0.5)]
    public void Given_InvalidTabPosition_When_SlideRichParagraphBuilderAddTabStop_Then_ThrowsArgumentOutOfRangeException(double positionInches)
    {
        // Arrange
        var para = new SlideRichParagraphBuilder();

        // Act
        Action act = () => para.AddTabStop(positionInches);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichTextBuilder.Border 傳入非有限或負邊框寬度時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(-1.0)]
    public void Given_InvalidBorderWidth_When_SlideRichTextBuilderBorder_Then_ThrowsArgumentOutOfRangeException(double widthPt)
    {
        // Arrange
        var rt = new SlideRichTextBuilder();

        // Act
        Action act = () => rt.Border("0F6CBD", widthPt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichTextBuilder.CornerRadiusPt 傳入非有限圓角半徑時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    public void Given_NonFiniteCornerRadius_When_SlideRichTextBuilderCornerRadiusPt_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var rt = new SlideRichTextBuilder();

        // Act
        Action act = () => rt.CornerRadiusPt(pt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichTextBuilder.PaddingInches 任一邊距傳入非有限值時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN, 0.1)]
    [DataRow(0.1, double.PositiveInfinity)]
    public void Given_NonFinitePadding_When_SlideRichTextBuilderPaddingInches_Then_ThrowsArgumentOutOfRangeException(double horizontal, double vertical)
    {
        // Arrange
        var rt = new SlideRichTextBuilder();

        // Act
        Action act = () => rt.PaddingInches(horizontal, vertical);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichTextBuilder.DefaultFontSize 傳入非有限或非正字級時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(0.0)]
    public void Given_InvalidDefaultFontSize_When_SlideRichTextBuilderDefaultFontSize_Then_ThrowsArgumentOutOfRangeException(double pt)
    {
        // Arrange
        var rt = new SlideRichTextBuilder();

        // Act
        Action act = () => rt.DefaultFontSize(pt);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideRichTextBuilder.Rotation 傳入非有限旋轉角度時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN)]
    [DataRow(double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity)]
    public void Given_NonFiniteRotation_When_SlideRichTextBuilderRotation_Then_ThrowsArgumentOutOfRangeException(double degrees)
    {
        // Arrange
        var rt = new SlideRichTextBuilder();

        // Act
        Action act = () => rt.Rotation(degrees);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 PresentationViewPropertiesBuilder.GridSpacingInches 傳入無窮大或 NaN 時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.PositiveInfinity, 0.5)]
    [DataRow(0.5, double.NaN)]
    [DataRow(0.0, 0.5)]
    public void Given_InvalidGridSpacing_When_ViewPropertiesGridSpacingInches_Then_ThrowsArgumentOutOfRangeException(double xInches, double yInches)
    {
        // Arrange
        var viewProps = new PresentationViewPropertiesBuilder();

        // Act
        Action act = () => viewProps.GridSpacingInches(xInches, yInches);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 PresentationViewPropertiesBuilder.NormalView 傳入非有限分割比例時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN, 50.0)]
    [DataRow(20.0, double.PositiveInfinity)]
    public void Given_NonFiniteSplitterPercent_When_ViewPropertiesNormalView_Then_ThrowsArgumentOutOfRangeException(double leftPct, double topPct)
    {
        // Arrange
        var viewProps = new PresentationViewPropertiesBuilder();

        // Act
        Action act = () => viewProps.NormalView(leftPct, topPct);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證 SlideCustomGeometryBuilder.ArcTo 傳入 NaN 或無窮大角度時拋出 ArgumentOutOfRangeException（#6）。</summary>
    [TestMethod]
    [DataRow(double.NaN, 90.0)]
    [DataRow(0.0, double.PositiveInfinity)]
    [DataRow(double.NegativeInfinity, 45.0)]
    public void Given_NonFiniteArcAngles_When_CustomGeometryArcTo_Then_ThrowsArgumentOutOfRangeException(double startDeg, double swingDeg)
    {
        // Arrange
        var geom = new SlideCustomGeometryBuilder().MoveTo(0, 0);

        // Act
        Action act = () => geom.ArcTo(1000, 1000, startDeg, swingDeg);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>驗證所有已防護建構器於傳入合法有限數值時可正確建構並輸出有效 OOXML 屬性（#6 正面測試）。</summary>
    [TestMethod]
    public void Given_ValidFiniteParametersAcrossBuilders_When_Built_Then_EmitsValidOoxmlAttributes()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .WithViewProperties(vp => vp.NormalView(18.0, 90.0).GridSpacingInches(0.5, 0.5))
            .AddSlide(s => s
                .AddTable(t => t
                    .AddRow("Cell")
                    .ConfigureCell(0, 0, c => c
                        .FontSize(13.0)
                        .Borders("0F6CBD", 1.5)
                        .BorderDiagonalDown("333333", 0.75)
                        .BorderDiagonalUp("666666", 0.75)))
                .AddImage(MinimalPngBytes, 0.5, 4.5, 1.5, 1.5, img => img
                    .Crop(5.0, 5.0, 5.0, 5.0)
                    .Rotation(15.0)
                    .Border("0F6CBD", 1.25))
                .AddConnector(2.5, 5.0, 5.0, 5.0, c => c.WidthPt(2.0))
                .AddRichTextBox(5.5, 4.5, 4.0, 1.8, rt => rt
                    .Border("0F6CBD", 1.0)
                    .CornerRadiusPt(6.0)
                    .PaddingInches(0.1, 0.08)
                    .DefaultFontSize(14.0)
                    .Rotation(5.0)
                    .AddParagraph(p => p
                        .SpaceBeforePt(2.0)
                        .SpaceAfterPt(4.0)
                        .LineSpacing(1.2)
                        .AddTabStop(1.0)
                        .AddRun("Styled", r => r
                            .FontSize(15.0)
                            .CharacterSpacingPt(-0.5)
                            .UnderlineLine("0F6CBD", 1.25))))
                .AddShape(ShapeKind.Rectangle, 10.0, 4.5, 2.0, 1.5, sh => sh
                    .CustomGeometry(g => g.MoveTo(0, 0).ArcTo(1000, 1000, 0.0, 90.0).Close())));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument viewProps = ReadZipXmlEntry(pptx, "ppt/viewProps.xml");
        Assert.AreEqual("457200", (string?)viewProps.Descendants(P + "gridSpacing").First().Attribute("cx"));
        Assert.AreEqual("5400000", (string?)slide1.Descendants(A + "arcTo").First().Attribute("swAng"));
        Assert.AreEqual("1500", (string?)slide1.Descendants(A + "rPr").First(r => string.Equals((string?)r.Attribute("spc"), "-50", StringComparison.Ordinal)).Attribute("sz"));
    }

    #endregion

    #region #7 TableStyleGuid 非法 XML 控制字元清理

    /// <summary>驗證 TableStyleId 含非法 XML 1.0 控制字元時於寫入前清理，不拋出 XmlWriter ArgumentException（#7 反面防禦）。</summary>
    [TestMethod]
    public void Given_TableStyleIdWithInvalidXmlControlChar_When_Built_Then_SanitizesAndSerializesCleanly()
    {
        // Arrange
        PresentationBuilder builder = new PresentationBuilder()
            .AddSlide(s => s.AddTable(t => t.AddRow("A").TableStyleId("{5C22544A}\u0001")));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        Assert.AreEqual("{5C22544A}", slide1.Descendants(A + "tableStyleId").FirstOrDefault()?.Value);
    }

    /// <summary>驗證 TableStyleId 僅含非法 XML 控制字元時，清理後不輸出空的 tableStyleId 元素（#7 邊界測試）。</summary>
    [TestMethod]
    public void Given_TableStyleIdWithOnlyControlChar_When_Built_Then_OmitsEmptyTableStyleIdElement()
    {
        // Arrange
        PresentationBuilder builder = new PresentationBuilder()
            .AddSlide(s => s.AddTable(t => t.AddRow("A").TableStyleId("\u0001")));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        Assert.IsFalse(slide1.Descendants(A + "tableStyleId").Any());
    }

    /// <summary>驗證合法 TableStyleId GUID 可完整保留並序列化於 a:tableStyleId（#7 正面測試）。</summary>
    [TestMethod]
    public void Given_ValidTableStyleGuid_When_Built_Then_PreservesTableStyleIdValue()
    {
        // Arrange
        const string expectedGuid = "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}";
        PresentationBuilder builder = new PresentationBuilder()
            .AddSlide(s => s.AddTable(t => t.AddRow("A").TableStyleId(expectedGuid)));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        Assert.AreEqual(expectedGuid, slide1.Descendants(A + "tableStyleId").First().Value);
    }

    #endregion

    #region #8 AddTitleSlide 淺色主題漸層封面 WCAG 對比度

    /// <summary>驗證淺色主題設定淺色漸層背景時，AddTitleSlide 以漸層起始底色計算對比度並自動選用深色標題與副標文字（#8 回歸測試）。</summary>
    [TestMethod]
    public void Given_LightThemeWithLightSlideGradient_When_AddTitleSlide_Then_PicksDarkContrastingTitleAndSubtitle()
    {
        // Arrange
        OoxmlTheme theme = OoxmlThemePresets.FluentLight.ToBuilder()
            .Background("#FFFFFF", "#E8F0FE")
            .Build();
        PresentationBuilder builder = new PresentationBuilder()
            .WithTheme(theme)
            .AddTitleSlide(t => t.Title("Hello").Subtitle("Sub"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument theme1 = ReadZipXmlEntry(pptx, "ppt/theme/theme1.xml");
        string? titleColor = ResolveTextShapeColorHex(slide1, theme1, "Hello");
        string? subColor = ResolveTextShapeColorHex(slide1, theme1, "Sub");
        PresentationLayoutAuditReport audit = MorionPresentation.AuditLayout(pptx);

        Assert.IsFalse(string.IsNullOrEmpty(titleColor));
        Assert.IsFalse(string.IsNullOrEmpty(subColor));
        Assert.IsTrue(DocumentColor.GetContrastRatio("FFFFFF", titleColor!) >= 4.5);
        Assert.IsTrue(DocumentColor.GetContrastRatio("FFFFFF", subColor!) >= 4.5);
        Assert.IsFalse(audit.Issues.Any(i => i.Code == PresentationLayoutAuditor.CodeLowContrast));
    }

    /// <summary>驗證未設主題漸層之淺色主題封面仍維持主色背景搭配高對比文字（#8 正面測試）。</summary>
    [TestMethod]
    public void Given_LightThemeWithoutGradient_When_AddTitleSlide_Then_KeepsContrastingTextOnPrimaryColorCover()
    {
        // Arrange
        PresentationBuilder builder = new PresentationBuilder()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddTitleSlide(t => t.Title("Primary Cover").Subtitle("Cover Subtitle"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument slide1 = ReadZipXmlEntry(pptx, "ppt/slides/slide1.xml");
        XDocument theme1 = ReadZipXmlEntry(pptx, "ppt/theme/theme1.xml");
        string? titleColor = ResolveTextShapeColorHex(slide1, theme1, "Primary Cover");
        string primaryHex = OoxmlThemePresets.FluentLight.Colors.Primary;
        Assert.IsFalse(string.IsNullOrEmpty(titleColor));
        Assert.IsTrue(DocumentColor.GetContrastRatio(primaryHex, titleColor!) >= 4.5);
    }

    #endregion

    #region #9 預留位置版面宣告 type 傳遞至母片 Pass 2 繼承

    /// <summary>驗證投影片預留位置僅含 idx、版面宣告 type=body idx=1 但省略 xfrm 時，正確繼承母片 type=body（無 idx）座標與 lstStyle（#9 回歸測試）。</summary>
    [TestMethod]
    public void Given_SlidePhIdxOnlyAndLayoutDeclaresBodyWithoutXfrm_When_ReadAndInspected_Then_InheritsMasterTypeOnlyTransformAndListStyle()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddSlide(s => s.WithLayout(1)).ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slideMasters/slideMaster1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreateMasterPlaceholderWithListStyle(
                50, "Master Body", phType: "body", phIdx: null, 1.2, 2.0, 9.5, 4.0, lvl1FontSizeHundredths: 2400)));
        patched = PatchZipXmlEntry(patched, "ppt/slideLayouts/slideLayout1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreatePlaceholderWithoutXfrm(40, "Layout Body 1", phType: "body", phIdx: "1", text: null)));
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreatePlaceholderWithoutXfrm(60, "Slide Body 1", phType: null, phIdx: "1", text: "Inherited Body")));

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);
        PresentationSlidesInspectionReport report = MorionPresentation.InspectSlides(patched);

        // Assert
        PresentationReadShape shape = dom.Slides[0].Shapes.First(sh => sh.Name == "Slide Body 1");
        Assert.AreEqual(1.2, shape.XInches, 0.01);
        Assert.AreEqual(2.0, shape.YInches, 0.01);
        Assert.AreEqual(9.5, shape.WInches, 0.01);
        Assert.AreEqual(4.0, shape.HInches, 0.01);
        Assert.AreEqual(24.0, shape.Paragraphs[0].Runs[0].FontSizePt);
        SlideElementBoundsInfo inspected = report.Slides[0].ShapeBounds.First(e => e.Name == "Slide Body 1");
        Assert.AreEqual(1.2, inspected.XInches, 0.01);
        Assert.AreEqual(2.0, inspected.YInches, 0.01);
        Assert.AreEqual(9.5, inspected.WInches, 0.01);
        Assert.AreEqual(4.0, inspected.HInches, 0.01);
    }

    /// <summary>驗證投影片與版面預留位置皆僅含 idx 而未宣告 type 時，不得捏造 body 誤配母片 type=body（#9 反面防禦）。</summary>
    [TestMethod]
    public void Given_SlideAndLayoutPlaceholdersBothOmitType_When_Read_Then_DoesNotFabricateBodyFromMaster()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddSlide(s => s.WithLayout(1)).ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slideMasters/slideMaster1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreateMasterPlaceholderWithListStyle(
                50, "Master Body", phType: "body", phIdx: null, 1.2, 2.0, 9.5, 4.0, lvl1FontSizeHundredths: 2400)));
        patched = PatchZipXmlEntry(patched, "ppt/slideLayouts/slideLayout1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreatePlaceholderWithoutXfrm(40, "Layout Untyped 1", phType: null, phIdx: "1", text: null)));
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreatePlaceholderWithoutXfrm(60, "Slide Untyped 1", phType: null, phIdx: "1", text: "No Type")));

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        PresentationReadShape shape = dom.Slides[0].Shapes.First(sh => sh.Name == "Slide Untyped 1");
        Assert.AreEqual(0.0, shape.XInches, 0.001);
        Assert.AreEqual(0.0, shape.WInches, 0.001);
    }

    /// <summary>驗證版面宣告 type=body idx=1 但母片僅有衝突之 type=body idx=2 時，Pass 2 仍禁止誤配衝突 idx（#9 反面防禦）。</summary>
    [TestMethod]
    public void Given_LayoutDeclaresBodyIdx1AndMasterOnlyHasBodyIdx2_When_Read_Then_DoesNotMatchConflictingMasterIdx()
    {
        // Arrange
        byte[] baseDeck = MorionPresentation.Create().AddSlide(s => s.WithLayout(1)).ToBytes();
        byte[] patched = PatchZipXmlEntry(baseDeck, "ppt/slideMasters/slideMaster1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreateMasterPlaceholderWithListStyle(
                50, "Master Body 2", phType: "body", phIdx: "2", 7.0, 2.0, 5.0, 3.0, lvl1FontSizeHundredths: 2200)));
        patched = PatchZipXmlEntry(patched, "ppt/slideLayouts/slideLayout1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreatePlaceholderWithoutXfrm(40, "Layout Body 1", phType: "body", phIdx: "1", text: null)));
        patched = PatchZipXmlEntry(patched, "ppt/slides/slide1.xml", doc =>
            doc.Descendants(P + "spTree").First().Add(CreatePlaceholderWithoutXfrm(60, "Slide Body 1", phType: null, phIdx: "1", text: "No Conflict")));

        // Act
        PresentationReadDocument dom = MorionPresentation.Read(patched);

        // Assert
        PresentationReadShape shape = dom.Slides[0].Shapes.First(sh => sh.Name == "Slide Body 1");
        Assert.AreEqual(0.0, shape.XInches, 0.001);
        Assert.AreEqual(0.0, shape.WInches, 0.001);
    }

    #endregion

    #region #10 現代註解 ID 控制字元清理與去重互動

    /// <summary>驗證同投影片兩則現代註解 ID 去除控制字元後發生碰撞時，去重階段改派不重複且非空之 ID（#10 回歸測試）。</summary>
    [TestMethod]
    public void Given_TwoModernCommentsCollidingAfterStrippingControlChars_When_Built_Then_EmitsDistinctValidIds()
    {
        // Arrange
        const string baseId = "{11111111-1111-1111-1111-111111111111}";
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s
                .Title("Comments")
                .AddModernComment("Alice", "First", commentId: baseId + "\u0001")
                .AddModernComment("Bob", "Second", commentId: baseId));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument modernCm = ReadZipXmlEntry(pptx, "ppt/comments/modernComment1.xml");
        List<string> ids = modernCm.Descendants(P188 + "cm")
            .Select(e => (string?)e.Attribute("id") ?? string.Empty)
            .ToList();
        Assert.AreEqual(2, ids.Count);
        Assert.IsTrue(ids.All(id => !string.IsNullOrWhiteSpace(id)));
        Assert.AreEqual(2, new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase).Count);
        Assert.AreEqual(baseId, ids[0]);
    }

    /// <summary>驗證 AddModernComment 傳入僅含控制字元之 commentId 時，清理後回退產生有效非空 GUID（#10 回歸測試）。</summary>
    [TestMethod]
    public void Given_ModernCommentWithOnlyControlCharId_When_Built_Then_GeneratesNonEmptyFallbackGuid()
    {
        // Arrange
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s
                .Title("Comments")
                .AddModernComment("Alice", "A", commentId: "\u0001"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument modernCm = ReadZipXmlEntry(pptx, "ppt/comments/modernComment1.xml");
        string? emittedId = (string?)modernCm.Descendants(P188 + "cm").First().Attribute("id");
        Assert.IsFalse(string.IsNullOrWhiteSpace(emittedId));
        StringAssert.Contains(emittedId!, "{");
        StringAssert.Contains(emittedId!, "}");
    }

    /// <summary>驗證現代註解回覆之 parentCommentId 與主註解 commentId 皆含控制字元時，清理後仍能正確掛載為巢狀回覆（#10 正面測試）。</summary>
    [TestMethod]
    public void Given_ModernCommentReplyWithControlCharParentId_When_Built_Then_SanitizesAndThreadsReplyUnderParent()
    {
        // Arrange
        const string cleanParentId = "{22222222-2222-2222-2222-222222222222}";
        PresentationBuilder builder = MorionPresentation.Create()
            .AddSlide(s => s
                .Title("Threaded Comments")
                .AddModernComment("Alice", "Root comment", commentId: cleanParentId + "\u0001")
                .AddModernComment("Bob", "Reply comment", parentCommentId: cleanParentId + "\u0001", commentId: "{33333333-3333-3333-3333-333333333333}\u0002"));

        // Act
        byte[] pptx = builder.ToBytes();

        // Assert
        XDocument modernCm = ReadZipXmlEntry(pptx, "ppt/comments/modernComment1.xml");
        List<XElement> topLevel = modernCm.Root!.Elements(P188 + "cm").ToList();
        Assert.AreEqual(1, topLevel.Count);
        Assert.AreEqual(cleanParentId, (string?)topLevel[0].Attribute("id"));
        XElement? reply = topLevel[0].Element(P188 + "replyLst")?.Element(P188 + "reply");
        Assert.IsNotNull(reply);
        Assert.AreEqual("{33333333-3333-3333-3333-333333333333}", (string?)reply!.Attribute("id"));
    }

    #endregion

    private static string? ResolveTextShapeColorHex(XDocument slideDoc, XDocument themeDoc, string text)
    {
        XElement shape = slideDoc.Descendants(P + "sp")
            .First(sp => sp.Descendants(A + "t").Any(t => string.Equals(t.Value, text, StringComparison.Ordinal)));
        XElement? solidFill = shape.Descendants(A + "rPr").First().Element(A + "solidFill");
        if (solidFill is null) return null;
        string? srgb = (string?)solidFill.Element(A + "srgbClr")?.Attribute("val");
        if (!string.IsNullOrEmpty(srgb)) return srgb;
        string? scheme = (string?)solidFill.Element(A + "schemeClr")?.Attribute("val");
        if (string.IsNullOrEmpty(scheme)) return null;
        string mappedSlot = scheme switch { "tx1" => "dk1", "bg1" => "lt1", "tx2" => "dk2", "bg2" => "lt2", _ => scheme };
        XElement? slotEl = themeDoc.Descendants(A + "clrScheme").FirstOrDefault()?.Element(A + mappedSlot);
        return (string?)slotEl?.Element(A + "srgbClr")?.Attribute("val")
            ?? (string?)slotEl?.Element(A + "sysClr")?.Attribute("lastClr");
    }

    private static XElement CreateMasterPlaceholderWithListStyle(
        uint id, string name, string phType, string? phIdx,
        double xInches, double yInches, double wInches, double hInches, int lvl1FontSizeHundredths)
    {
        var ph = new XElement(P + "ph", new XAttribute("type", phType));
        if (!string.IsNullOrEmpty(phIdx)) ph.Add(new XAttribute("idx", phIdx));
        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name)),
                new XElement(P + "cNvSpPr"),
                new XElement(P + "nvPr", ph)),
            new XElement(P + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off", new XAttribute("x", ToEmu(xInches)), new XAttribute("y", ToEmu(yInches))),
                    new XElement(A + "ext", new XAttribute("cx", ToEmu(wInches)), new XAttribute("cy", ToEmu(hInches)))),
                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))),
            new XElement(P + "txBody",
                new XElement(A + "bodyPr"),
                new XElement(A + "lstStyle",
                    new XElement(A + "lvl1pPr",
                        new XElement(A + "defRPr", new XAttribute("sz", lvl1FontSizeHundredths.ToString(CultureInfo.InvariantCulture))))),
                new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US")))));
    }

    private static XElement CreatePlaceholderWithoutXfrm(uint id, string name, string? phType, string? phIdx, string? text)
    {
        var ph = new XElement(P + "ph");
        if (!string.IsNullOrEmpty(phType)) ph.Add(new XAttribute("type", phType));
        if (!string.IsNullOrEmpty(phIdx)) ph.Add(new XAttribute("idx", phIdx));
        XElement paragraph = text is not null
            ? new XElement(A + "p", new XElement(A + "r", new XElement(A + "rPr", new XAttribute("lang", "en-US")), new XElement(A + "t", text)))
            : new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US")));

        return new XElement(P + "sp",
            new XElement(P + "nvSpPr",
                new XElement(P + "cNvPr", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", name)),
                new XElement(P + "cNvSpPr"),
                new XElement(P + "nvPr", ph)),
            new XElement(P + "spPr"),
            new XElement(P + "txBody", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), paragraph));
    }

    private static string ToEmu(double inches) =>
        ((long)Math.Round(inches * OoxmlUnits.EmusPerInch)).ToString(CultureInfo.InvariantCulture);

    private static XDocument ReadZipXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
            XDocument doc;
            using (Stream s = entry.Open()) doc = XDocument.Load(s);
            mutator(doc);
            entry.Delete();
            using Stream outStream = archive.CreateEntry(entryPath).Open();
            doc.Save(outStream);
        }

        return ms.ToArray();
    }
}
