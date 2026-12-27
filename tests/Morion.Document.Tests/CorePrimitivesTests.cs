using System;
using System.IO;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Morion.Document.Tests;

[TestClass]
public sealed class CorePrimitivesTests
{
    /// <summary>
    /// 測試英吋與公分換算為 EMU 與 Twips 時，應回傳符合 ECMA-376 標準之數值。
    /// </summary>
    [TestMethod]
    public void Given_InchesAndPoints_When_ConvertingUnits_Then_ReturnsExactEcma376Values()
    {
        // Arrange
        double inches = 1.0;
        double points = 12.0;

        // Act
        long emu = OoxmlUnits.InchesToEmu(inches);
        int twips = OoxmlUnits.InchesToTwips(inches);
        int halfPts = OoxmlUnits.PointsToHalfPoints(points);
        int hundredthPts = OoxmlUnits.PointsToHundredthPoints(points);

        // Assert
        Assert.AreEqual(914400L, emu);
        Assert.AreEqual(1440, twips);
        Assert.AreEqual(24, halfPts);
        Assert.AreEqual(1200, hundredthPts);
    }

    /// <summary>
    /// 測試色彩正規化工具支援三碼簡寫、六碼與含 # 前綴之 Hex 字串。
    /// </summary>
    [TestMethod]
    public void Given_ShortAndPrefixedHex_When_Normalizing_Then_ReturnsUppercaseSixDigitHex()
    {
        // Arrange
        string shortHex = "#0af";
        string argbHex = "#FF0f6cbd";

        // Act
        string normShort = DocumentColor.NormalizeHex(shortHex);
        string normArgb = DocumentColor.NormalizeArgbHex("#0f6cbd");
        string stripped = DocumentColor.NormalizeHex(argbHex);

        // Assert
        Assert.AreEqual("00AAFF", normShort);
        Assert.AreEqual("FF0F6CBD", normArgb);
        Assert.AreEqual("0F6CBD", stripped);
    }

    /// <summary>
    /// 測試傳入非法 Hex 色碼時應擲出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_InvalidHexColor_When_Normalizing_Then_ThrowsArgumentException()
    {
        // Arrange
        string invalid = "#ZZZZZZ";

        // Act
        Action act = () => DocumentColor.NormalizeHex(invalid);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試純二進位圖片解析器能正確解析 PNG 寬高與 MIME 類型。
    /// </summary>
    [TestMethod]
    public void Given_ValidPngBytes_When_InspectingImage_Then_ReturnsPngDimensions()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 20);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(png);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Png, info.Format);
        Assert.AreEqual(32, info.WidthPx);
        Assert.AreEqual(20, info.HeightPx);
        Assert.AreEqual("image/png", info.ContentType);
    }

    /// <summary>
    /// 測試純二進位圖片解析器能正確解析 JPEG 寬高。
    /// </summary>
    [TestMethod]
    public void Given_ValidJpegHeader_When_InspectingImage_Then_ReturnsJpegDimensions()
    {
        // Arrange
        byte[] jpeg = OoxmlTestFixtures.CreateMinimalJpegHeader(800, 600);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(jpeg);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Jpeg, info.Format);
        Assert.AreEqual(800, info.WidthPx);
        Assert.AreEqual(600, info.HeightPx);
    }

    /// <summary>
    /// 測試純二進位圖片解析器能正確解析 BMP 寬高。
    /// </summary>
    [TestMethod]
    public void Given_ValidBmpHeader_When_InspectingImage_Then_ReturnsBmpDimensions()
    {
        // Arrange
        byte[] bmp = OoxmlTestFixtures.CreateMinimalBmp(40, 30);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(bmp);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Bmp, info.Format);
        Assert.AreEqual(40, info.WidthPx);
        Assert.AreEqual(30, info.HeightPx);
    }

    /// <summary>
    /// 測試純二進位圖片解析器能正確解析 GIF 寬高。
    /// </summary>
    [TestMethod]
    public void Given_ValidGifHeader_When_InspectingImage_Then_ReturnsGifDimensions()
    {
        // Arrange
        byte[] gif = OoxmlTestFixtures.CreateMinimalGif(32, 24);

        // Act
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(gif);

        // Assert
        Assert.AreEqual(OoxmlImageFormat.Gif, info.Format);
        Assert.AreEqual(32, info.WidthPx);
        Assert.AreEqual(24, info.HeightPx);
    }

    /// <summary>
    /// 測試傳入不支援之圖片位元組時應擲出 InvalidDataException。
    /// </summary>
    [TestMethod]
    public void Given_UnknownBinaryBytes_When_InspectingImage_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] garbage = { 0x01, 0x02, 0x03, 0x04 };

        // Act
        Action act = () => OoxmlImageHelper.Inspect(garbage);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 測試安全 XML 解析器禁止 DOCTYPE 宣告以防禦 XXE 攻擊。
    /// </summary>
    [TestMethod]
    public void Given_XmlWithDtd_When_ParsingSecurely_Then_ThrowsXmlException()
    {
        // Arrange
        string xxe = "<!DOCTYPE foo [<!ENTITY bar 'baz'>]><root>&bar;</root>";

        // Act
        Action act = () => OoxmlXmlSecurity.ParseSecureXDocument(xxe);

        // Assert
        Assert.ThrowsException<XmlException>(act);
    }

    /// <summary>
    /// 測試 XML 控制字元清理會保留換行與 Tab 並移除非法字元。
    /// </summary>
    [TestMethod]
    public void Given_StringWithInvalidXmlChars_When_Stripping_Then_RemovesControlCharsOnly()
    {
        // Arrange
        string input = "Hello\u0000\u0007\tWorld\n";

        // Act
        string cleaned = OoxmlXmlSecurity.StripInvalidXmlChars(input);

        // Assert
        Assert.AreEqual("Hello\tWorld\n", cleaned);
    }
}
