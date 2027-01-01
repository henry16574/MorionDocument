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
using Morion.Document.Core;
using Morion.Document.Diagrams;
using Morion.Document.Templates;
using CsChartStyle = DocumentFormat.OpenXml.Office2013.Drawing.ChartStyle.ChartStyle;
using CsColorStyle = DocumentFormat.OpenXml.Office2013.Drawing.ChartStyle.ColorStyle;
using CUserShapes = DocumentFormat.OpenXml.Drawing.Charts.UserShapes;

namespace Morion.Document.Tests;

[TestClass]
public sealed class OoxmlSharedCompanionPartsTests
{
    private static readonly string[] Quarters = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly string[] Dates = ["2026-01-01", "2026-02-01", "2026-03-01", "2026-04-01"];
    private static readonly double[] Revenue = [120.0, 150.0, 185.0, 210.0];
    private static readonly double[] Cost = [85.0, 95.0, 110.0, 130.0];
    private static readonly double[] MarginPct = [18.5, 22.0, 24.5, 27.0];
    private static readonly double[] BubbleX = [1.0, 2.0, 3.0, 4.0];
    private static readonly double[] BubbleY = [10.0, 25.0, 40.0, 55.0];
    private static readonly double[] BubbleSizes = [8.0, 16.0, 24.0, 12.0];
    private static readonly string[] CustomPalette = ["#0F6CBD", "038387", "#107C10"];
    private static readonly string[] ExpectedHierarchyLines = ["CEO", "Engineering", "Runtime", "Design"];

    #region 1. OoxmlThumbnailCodec

    /// <summary>測試 JPEG 標頭位元組經 ResolveThumbnailPartPath 應回傳 docProps/thumbnail.jpeg 與 image/jpeg 且熱路徑配置為零。</summary>
    [TestMethod]
    public void Given_JpegHeaderBytes_When_ResolvingThumbnailPartPath_Then_ReturnsJpegPathWithZeroAllocation()
    {
        // Arrange
        byte[] jpeg = OoxmlTestFixtures.CreateMinimalJpegHeader();
        _ = OoxmlThumbnailCodec.ResolveThumbnailPartPath(jpeg, out _);

        // Act
        long before = GC.GetAllocatedBytesForCurrentThread();
        string path = OoxmlThumbnailCodec.ResolveThumbnailPartPath(jpeg, out string contentType);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.AreEqual("docProps/thumbnail.jpeg", path);
        Assert.AreEqual("image/jpeg", contentType);
        Assert.AreEqual(0L, allocated);
    }

    /// <summary>測試 PNG 標頭位元組經 ResolveThumbnailPartPath 應回傳 docProps/thumbnail.png 與 image/png。</summary>
    [TestMethod]
    public void Given_PngHeaderBytes_When_ResolvingThumbnailPartPath_Then_ReturnsPngPathAndContentType()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng();

        // Act
        string path = OoxmlThumbnailCodec.ResolveThumbnailPartPath(png, out string contentType);

        // Assert
        Assert.AreEqual("docProps/thumbnail.png", path);
        Assert.AreEqual("image/png", contentType);
    }

    /// <summary>測試 GIF 標頭位元組經 ResolveThumbnailPartPath 應回傳 docProps/thumbnail.gif 與 image/gif。</summary>
    [TestMethod]
    public void Given_GifHeaderBytes_When_ResolvingThumbnailPartPath_Then_ReturnsGifPathAndContentType()
    {
        // Arrange
        byte[] gif = OoxmlTestFixtures.CreateMinimalGif();

        // Act
        string path = OoxmlThumbnailCodec.ResolveThumbnailPartPath(gif, out string contentType);

        // Assert
        Assert.AreEqual("docProps/thumbnail.gif", path);
        Assert.AreEqual("image/gif", contentType);
    }

    /// <summary>測試 BMP 標頭位元組經 ResolveThumbnailPartPath 應回傳 docProps/thumbnail.bmp 與 image/bmp。</summary>
    [TestMethod]
    public void Given_BmpHeaderBytes_When_ResolvingThumbnailPartPath_Then_ReturnsBmpPathAndContentType()
    {
        // Arrange
        byte[] bmp = OoxmlTestFixtures.CreateMinimalBmp();

        // Act
        string path = OoxmlThumbnailCodec.ResolveThumbnailPartPath(bmp, out string contentType);

        // Assert
        Assert.AreEqual("docProps/thumbnail.bmp", path);
        Assert.AreEqual("image/bmp", contentType);
    }

    /// <summary>測試未知或空位元組序列經 ResolveThumbnailPartPath 應安全預設為 PNG 路徑與內容型別。</summary>
    [TestMethod]
    public void Given_UnknownSignatureBytes_When_ResolvingThumbnailPartPath_Then_DefaultsToPng()
    {
        // Arrange
        byte[] unknown = [0x01, 0x02, 0x03, 0x04];

        // Act
        string path = OoxmlThumbnailCodec.ResolveThumbnailPartPath(unknown, out string contentType);

        // Assert
        Assert.AreEqual("docProps/thumbnail.png", path);
        Assert.AreEqual("image/png", contentType);
    }

    /// <summary>測試內嵌於 Word 封裝並透過 _rels/.rels 關聯之縮圖部件應可無損讀回並通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_OpcPackageWithThumbnailRelationship_When_ReadingAndValidating_Then_RoundTripsBytesWithZeroErrors()
    {
        // Arrange
        byte[] thumbBytes = OoxmlTestFixtures.CreateMinimalJpegHeader();
        string partPath = OoxmlThumbnailCodec.ResolveThumbnailPartPath(thumbBytes, out string contentType);
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("With Thumbnail").ToBytes();
        TemplatePackage pkg = TemplatePackage.Open(baseDocx, "word/document.xml");
        pkg.BinaryParts[partPath] = thumbBytes;
        pkg.EnsureDefaultContentType("jpeg", contentType);
        pkg.AddRelationship(string.Empty, OoxmlThumbnailCodec.ThumbnailRelType, partPath);
        byte[] packageBytes = pkg.ToBytes();

        // Act
        byte[]? readBack;
        using (var ms = new MemoryStream(packageBytes, writable: false))
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            readBack = OoxmlThumbnailCodec.ReadThumbnail(zip);
        }

        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(packageBytes, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(readBack);
        CollectionAssert.AreEqual(thumbBytes, readBack);
    }

    /// <summary>測試缺少 _rels/.rels 縮圖關聯但存在 docProps/thumbnail.png 時，ReadThumbnail 應透過後備路徑讀回縮圖。</summary>
    [TestMethod]
    public void Given_ArchiveWithoutThumbnailRelButWithFallbackPart_When_ReadingThumbnail_Then_ReturnsFallbackBytes()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng();
        using var ms = new MemoryStream();
        using (var createZip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = createZip.CreateEntry("docProps/thumbnail.png");
            using Stream es = entry.Open();
            es.Write(png, 0, png.Length);
        }

        ms.Position = 0;

        // Act
        byte[]? readBack;
        using (var readZip = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            readBack = OoxmlThumbnailCodec.ReadThumbnail(readZip);
        }

        // Assert
        Assert.IsNotNull(readBack);
        CollectionAssert.AreEqual(png, readBack);
    }

    /// <summary>測試不包含任何縮圖之封裝呼叫 ReadThumbnail 時應回傳 null。</summary>
    [TestMethod]
    public void Given_PackageWithoutThumbnail_When_ReadingThumbnail_Then_ReturnsNull()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("No Thumb").ToBytes();

        // Act
        byte[]? readBack;
        using (var ms = new MemoryStream(baseDocx, writable: false))
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            readBack = OoxmlThumbnailCodec.ReadThumbnail(zip);
        }

        // Assert
        Assert.IsNull(readBack);
    }

    /// <summary>測試傳入 null 的 ZipArchive 呼叫 ReadThumbnail 時應拋出 ArgumentNullException。</summary>
    [TestMethod]
    public void Given_NullZipArchive_When_ReadingThumbnail_Then_ThrowsArgumentNullException()
    {
        // Arrange
        ZipArchive archive = null!;

        // Act
        Action act = () => _ = OoxmlThumbnailCodec.ReadThumbnail(archive);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    #endregion

    #region 2. Chart Engine V3: All 9 New Chart Types (3D, Surface, OfPie) + OpenXmlValidator + Read Parity

    /// <summary>測試 Column3D 圖表輸出 bar3DChart、view3D、牆面與 serAx，通過 Office 2021 與 M365 驗證並完整往返。</summary>
    [TestMethod]
    public void Given_Column3DChart_When_WritingAndReading_Then_PassesValidationAndPreserves3DViewAndSerAx()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Column3D)
            .Title("3D Revenue Columns")
            .Categories(Quarters)
            .AddSeries("Revenue", Revenue, "#0F6CBD")
            .AddSeries("Cost", Cost, "#038387")
            .With3DView(rotX: 22, rotY: 35, perspective: 45, rightAngleAxes: false);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Column3D, parsed.ChartType);
        Assert.IsNotNull(parsed.View3D);
        Assert.AreEqual(22, parsed.View3D.RotX);
        Assert.AreEqual(35, parsed.View3D.RotY);
        Assert.AreEqual(45, parsed.View3D.Perspective);
        Assert.IsFalse(parsed.View3D.RightAngleAxes);
        Assert.IsTrue(parsed.HasFloor);
        Assert.IsTrue(parsed.HasSideWall);
        Assert.IsTrue(parsed.HasBackWall);
        Assert.IsTrue(parsed.PrimaryAxes.Any(a => a.Kind == ChartAxisKind.Series));
    }

    /// <summary>測試 Bar3D 橫向 3D 長條圖輸出 barDir=bar 與三個座標軸，通過驗證並正確還原類型。</summary>
    [TestMethod]
    public void Given_Bar3DChart_When_WritingAndReading_Then_PassesValidationAndRestoresBar3DType()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Bar3D)
            .Title("3D Horizontal Bars")
            .Categories(Quarters)
            .AddSeries("Revenue", Revenue, "#0F6CBD")
            .With3DView(new Chart3DViewOptions { RotX = 18, RotY = 25, Perspective = 30, RightAngleAxes = true });

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Bar3D, parsed.ChartType);
        Assert.AreEqual(3, parsed.PrimaryAxes.Count);
        Assert.AreEqual("l", parsed.PrimaryAxes.First(a => a.Kind == ChartAxisKind.Category).Position);
        Assert.AreEqual("b", parsed.PrimaryAxes.First(a => a.Kind == ChartAxisKind.Value).Position);
        Assert.IsTrue(parsed.PrimaryAxes.Any(a => a.Kind == ChartAxisKind.Series));
    }

    /// <summary>測試 Line3D 圖表輸出 line3DChart、smooth 屬性與 serAx，通過驗證並完整讀回。</summary>
    [TestMethod]
    public void Given_Line3DChart_When_WritingAndReading_Then_PassesValidationAndPreservesSmoothAnd3DAxes()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Line3D)
            .Title("3D Trend")
            .Categories(Quarters)
            .AddSeries("Revenue", Revenue, s => s.Color("#0F6CBD").Smooth(true));

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Line3D, parsed.ChartType);
        Assert.AreEqual((bool?)true, parsed.Series[0].Smooth);
        Assert.AreEqual("0F6CBD", parsed.Series[0].FillHex);
        Assert.IsTrue(parsed.PrimaryAxes.Any(a => a.Kind == ChartAxisKind.Series));
    }

    /// <summary>測試 Pie3D 圖表輸出 pie3DChart、view3D、切片爆炸比例且不含座標軸，通過驗證並完整往返。</summary>
    [TestMethod]
    public void Given_Pie3DChartWithExplosion_When_WritingAndReading_Then_PassesValidationWithoutAxes()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Pie3D)
            .Title("3D Share")
            .Categories(Quarters)
            .AddSeries("Share", Revenue, s => s.Explosion(20))
            .With3DView(rotX: 35, rotY: 10, perspective: 40, rightAngleAxes: false)
            .ShowDataLabels(show: true, showPercent: true, showCategory: true);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Pie3D, parsed.ChartType);
        Assert.AreEqual(0, parsed.Axes.Count);
        Assert.AreEqual((uint?)20u, parsed.Series[0].Explosion);
        Assert.IsTrue(parsed.ShowDataLabels);
        Assert.IsTrue(parsed.DataLabelShowPercent);
        Assert.IsTrue(parsed.DataLabelShowCategory);
        Assert.AreEqual(35, parsed.View3D?.RotX);
    }

    /// <summary>測試 Area3D 圖表輸出 area3DChart、3D 牆面與 serAx，通過驗證並完整讀回。</summary>
    [TestMethod]
    public void Given_Area3DChart_When_WritingAndReading_Then_PassesValidationAndRestoresArea3D()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Area3D)
            .Title("3D Volume")
            .Categories(Quarters)
            .AddSeries("Revenue", Revenue, "#107C10")
            .AddSeries("Cost", Cost, "#F7630C");

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Area3D, parsed.ChartType);
        Assert.AreEqual(2, parsed.Series.Count);
        Assert.AreEqual("107C10", parsed.Series[0].FillHex);
        Assert.IsTrue(parsed.HasFloor);
        Assert.IsTrue(parsed.PrimaryAxes.Any(a => a.Kind == ChartAxisKind.Series));
    }

    /// <summary>測試 Surface 曲面圖輸出 surfaceChart 與三個座標軸，通過驗證並正確讀回。</summary>
    [TestMethod]
    public void Given_SurfaceChart_When_WritingAndReading_Then_PassesValidationAndRestoresSurface()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Surface)
            .Title("Contour Surface")
            .Categories(Quarters)
            .AddSeries("Layer 1", Revenue, "#0F6CBD")
            .AddSeries("Layer 2", Cost, "#038387");

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Surface, parsed.ChartType);
        Assert.AreEqual(2, parsed.Series.Count);
        Assert.AreEqual(3, parsed.PrimaryAxes.Count);
        Assert.IsTrue(parsed.PrimaryAxes.Any(a => a.Kind == ChartAxisKind.Series));
    }

    /// <summary>測試 Surface3D 立體曲面圖輸出 surface3DChart、view3D 與三個座標軸，通過驗證並正確讀回。</summary>
    [TestMethod]
    public void Given_Surface3DChart_When_WritingAndReading_Then_PassesValidationAndRestoresSurface3D()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Surface3D)
            .Title("3D Terrain")
            .Categories(Quarters)
            .AddSeries("Band A", Revenue)
            .AddSeries("Band B", Cost)
            .With3DView(rotX: 25, rotY: 40, perspective: 35, rightAngleAxes: true);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Surface3D, parsed.ChartType);
        Assert.AreEqual(25, parsed.View3D?.RotX);
        Assert.AreEqual(40, parsed.View3D?.RotY);
        Assert.AreEqual(3, parsed.PrimaryAxes.Count);
    }

    /// <summary>測試 PieOfPie 子母圓餅圖輸出 ofPieChart(val=pie) 與 splitPos，通過驗證並完整讀回。</summary>
    [TestMethod]
    public void Given_PieOfPieChartWithSplitPosition_When_WritingAndReading_Then_PassesValidationAndPreservesSplitPos()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.PieOfPie)
            .Title("Market Breakdown")
            .Categories(Quarters)
            .AddSeries("Share", Revenue)
            .WithOfPieSplitPosition(2.0);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.PieOfPie, parsed.ChartType);
        Assert.AreEqual(2.0, parsed.OfPieSplitPosition);
        Assert.AreEqual(0, parsed.Axes.Count);
    }

    /// <summary>測試 BarOfPie 複合橫條圓餅圖輸出 ofPieChart(val=bar)，通過驗證並正確還原類型與空分割位置。</summary>
    [TestMethod]
    public void Given_BarOfPieChartWithoutSplitPosition_When_WritingAndReading_Then_PassesValidationAndRestoresBarOfPie()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.BarOfPie)
            .Title("Long Tail Share")
            .Categories(Quarters)
            .AddSeries("Share", Revenue);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.BarOfPie, parsed.ChartType);
        Assert.IsNull(parsed.OfPieSplitPosition);
    }

    /// <summary>測試設定非正數或非有限 OfPieSplitPosition 時應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_NonPositiveOfPieSplitPosition_When_ConfiguringBuilder_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var builder = new ChartBuilder().Type(ChartType.PieOfPie);

        // Act
        Action act = () => _ = builder.WithOfPieSplitPosition(0.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試對 PieOfPie 圖表加入次座標軸數列時，ChartXmlWriter 應拒絕並拋出 InvalidOperationException。</summary>
    [TestMethod]
    public void Given_PieOfPieWithSecondarySeries_When_BuildingChartSpaceXml_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.PieOfPie)
            .Categories(Quarters)
            .AddSeries("Primary", Revenue)
            .AddSecondarySeries("InvalidSecondary", MarginPct);

        // Act
        Action act = () => _ = ChartXmlWriter.BuildChartSpaceXml(builder);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    #endregion

    #region 3. PivotChart, ChartStyle/Color/Drawing Parts & Full OoxmlChartReader Read ≡ Write Parity

    /// <summary>測試 PivotChart 搭配 c:pivotSource、c:userShapes 及伴隨之 Style/Color/Drawing 三大部件皆通過 Office 2021 與 M365 驗證並完整往返。</summary>
    [TestMethod]
    public void Given_PivotChartWithStyleColorAndUserShapesParts_When_BuildingAndValidatingAllParts_Then_ZeroErrorsAndFullReadParity()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Column3D)
            .Title("Pivot Sales")
            .Categories(Quarters)
            .AddSeries("Revenue", Revenue, "#0F6CBD")
            .WithPivotSource("[Sales.xlsx]Summary!PivotTable1", formatId: 3u)
            .WithDefaultStyleParts(true)
            .AddUserShape(new ChartUserShapeModel
            {
                FromX = 0.08,
                FromY = 0.12,
                ToX = 0.42,
                ToY = 0.28,
                Text = "Target Hit\n+18% YoY",
                FillHex = "#FFF4CE",
                StrokeHex = "F7630C"
            })
            .WithUserShapesRelId("rId2");

        // Act
        XDocument chartDoc = ChartXmlWriter.BuildChartSpaceXml(builder);
        string styleXml = ChartStyleXmlWriter.BuildDefaultChartStyleXml("#0F6CBD");
        string colorStyleXml = ChartStyleXmlWriter.BuildDefaultChartColorStyleXml(CustomPalette);
        string userShapesXml = ChartStyleXmlWriter.BuildUserShapesXml(builder.UserShapes);
        List<string> errors = ValidateChartWithOpenXmlSdk(chartDoc, styleXml, colorStyleXml, userShapesXml);
        OoxmlChartReadData readChart = OoxmlChartReader.Read(chartDoc);
        IReadOnlyList<ChartUserShapeModel> readShapes = OoxmlChartReader.ReadUserShapes(XDocument.Parse(userShapesXml));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.IsTrue(builder.IncludeStyleParts);
        Assert.AreEqual("[Sales.xlsx]Summary!PivotTable1", readChart.PivotSourceName);
        Assert.AreEqual(3u, readChart.PivotSourceFormatId);
        Assert.AreEqual("rId2", readChart.UserShapesRelId);
        Assert.AreEqual(1, readShapes.Count);
        Assert.AreEqual(0.08, readShapes[0].FromX, 1e-9);
        Assert.AreEqual(0.12, readShapes[0].FromY, 1e-9);
        Assert.AreEqual(0.42, readShapes[0].ToX, 1e-9);
        Assert.AreEqual(0.28, readShapes[0].ToY, 1e-9);
        Assert.AreEqual("Target Hit\n+18% YoY", readShapes[0].Text);
        Assert.AreEqual("FFF4CE", readShapes[0].FillHex);
        Assert.AreEqual("F7630C", readShapes[0].StrokeHex);
    }

    /// <summary>測試 ChartStyleXmlWriter 常數完全對齊 OpenXML 標準內容型別與關聯型別 URI。</summary>
    [TestMethod]
    public void Given_ChartStyleXmlWriterConstants_When_Inspecting_Then_MatchStandardOpenXmlPartUris()
    {
        // Arrange
        const string expectedStyleCt = "application/vnd.ms-office.chartstyle+xml";

        // Act
        string actualStyleCt = ChartStyleXmlWriter.StyleContentType;

        // Assert
        Assert.AreEqual(expectedStyleCt, actualStyleCt);
        Assert.AreEqual("application/vnd.ms-office.chartcolorstyle+xml", ChartStyleXmlWriter.ColorStyleContentType);
        Assert.AreEqual("application/vnd.openxmlformats-officedocument.drawingml.chartshapes+xml", ChartStyleXmlWriter.DrawingContentType);
        Assert.AreEqual("http://schemas.microsoft.com/office/2011/relationships/chartStyle", ChartStyleXmlWriter.StyleRelType);
        Assert.AreEqual("http://schemas.microsoft.com/office/2011/relationships/chartColorStyle", ChartStyleXmlWriter.ColorStyleRelType);
        Assert.AreEqual("http://schemas.openxmlformats.org/officeDocument/2006/relationships/chartUserShapes", ChartStyleXmlWriter.DrawingRelType);
    }

    /// <summary>測試預設參數呼叫 ChartStyleXmlWriter 建置樣式與色彩 XML 時皆通過 OpenXmlValidator 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_DefaultNullArguments_When_BuildingStyleAndColorXml_Then_PassOpenXmlValidatorZeroErrors()
    {
        // Arrange
        var validator = new OpenXmlValidator(FileFormatVersions.Microsoft365);

        // Act
        string styleXml = ChartStyleXmlWriter.BuildDefaultChartStyleXml();
        string colorXml = ChartStyleXmlWriter.BuildDefaultChartColorStyleXml();
        string emptyShapesXml = ChartStyleXmlWriter.BuildUserShapesXml([]);
        var errors = new List<string>();
        errors.AddRange(validator.Validate(new CsChartStyle(ToOuterXml(styleXml))).Select(e => e.Description));
        errors.AddRange(validator.Validate(new CsColorStyle(ToOuterXml(colorXml))).Select(e => e.Description));
        errors.AddRange(validator.Validate(new CUserShapes(ToOuterXml(emptyShapesXml))).Select(e => e.Description));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
    }

    /// <summary>測試組合圖含圖例覆蓋、全資料標籤旗標、主副軸刻度、日期軸、主格線、趨勢線與誤差線於 OoxmlChartReader 100% 往返一致。</summary>
    [TestMethod]
    public void Given_FullFeaturedComboChart_When_WritingAndReading_Then_AchievesCompleteReadWriteParity()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Combo)
            .SecondaryType(ChartType.Line)
            .Title("Full Parity Combo")
            .Categories(Dates)
            .CategoryAxis(a => a.Title("Date").UseDateAxis(true, "yyyy-mm-dd").MajorGridlines(true))
            .ValueAxis(a => a.Title("USD").Min(10.0).Max(1000.0).MajorUnit(100.0).LogBase(10.0).NumberFormatCode("$#,##0").MajorGridlines(true))
            .SecondaryValueAxis(a => a.Title("Margin %").Min(0.0).Max(100.0).MajorUnit(20.0).NumberFormatCode("0%").MajorGridlines(false))
            .Legend(ChartLegendPosition.Top, overlay: true)
            .ShowDataLabels(show: true, showPercent: true, showCategory: true)
            .AddSeries("Revenue", Revenue, s => s
                .Color("#0F6CBD")
                .WithTrendline(ChartTrendlineType.Linear, name: "Trend", displayEquation: true, displayRSquared: true)
                .WithErrorBars(ChartErrorBarValueType.Percentage, value: 5.0))
            .AddSecondarySeries("Margin", MarginPct, "#D13438", configure: s => s.Smooth(true));

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartWithOpenXmlSdk(doc);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ChartType.Combo, parsed.ChartType);
        Assert.AreEqual(ChartLegendPosition.Top, parsed.LegendPosition);
        Assert.IsTrue(parsed.LegendOverlay);
        Assert.IsTrue(parsed.ShowDataLabels);
        Assert.IsTrue(parsed.DataLabelShowPercent);
        Assert.IsTrue(parsed.DataLabelShowCategory);
        OoxmlChartReadAxis primaryDate = parsed.PrimaryAxes.First(a => a.UseDateAxis);
        Assert.AreEqual("Date", primaryDate.Title);
        Assert.IsTrue(primaryDate.HasMajorGridlines);
        OoxmlChartReadAxis primaryVal = parsed.PrimaryAxes.First(a => a.Kind == ChartAxisKind.Value);
        Assert.AreEqual(10.0, primaryVal.AxisMin);
        Assert.AreEqual(1000.0, primaryVal.AxisMax);
        Assert.AreEqual(100.0, primaryVal.MajorUnit);
        Assert.AreEqual(10.0, primaryVal.LogBase);
        Assert.AreEqual("$#,##0", primaryVal.NumberFormatCode);
        Assert.IsTrue(primaryVal.HasMajorGridlines);
        OoxmlChartReadAxis secVal = parsed.SecondaryAxes.First(a => a.Kind == ChartAxisKind.Value);
        Assert.AreEqual("Margin %", secVal.Title);
        Assert.AreEqual(0.0, secVal.AxisMin);
        Assert.AreEqual(100.0, secVal.AxisMax);
        Assert.IsFalse(secVal.HasMajorGridlines);
        Assert.AreEqual("0F6CBD", parsed.Series[0].FillHex);
        Assert.AreEqual(1, parsed.Series[0].Trendlines.Count);
        Assert.AreEqual(1, parsed.Series[0].ErrorBars.Count);
        Assert.AreEqual("D13438", parsed.SecondarySeries[0].FillHex);
        Assert.AreEqual((bool?)true, parsed.SecondarySeries[0].Smooth);
    }

    /// <summary>測試泡泡圖之 BubbleSizes、BubbleScalePercent 與 FillHex 經 OoxmlChartReader 完整讀回。</summary>
    [TestMethod]
    public void Given_BubbleChartWithScale_When_WritingAndReading_Then_RestoresBubbleSizesAndScale()
    {
        // Arrange
        ChartBuilder builder = new ChartBuilder()
            .Type(ChartType.Bubble)
            .BubbleScale(135)
            .AddBubbleSeries("Bubbles", BubbleX, BubbleY, BubbleSizes, "#8764B8");

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        OoxmlChartReadData parsed = OoxmlChartReader.Read(doc);

        // Assert
        Assert.AreEqual(ChartType.Bubble, parsed.ChartType);
        Assert.AreEqual(135, parsed.BubbleScalePercent);
        Assert.AreEqual("8764B8", parsed.Series[0].FillHex);
        CollectionAssert.AreEqual(BubbleSizes, parsed.Series[0].BubbleSizes.ToArray());
    }

    /// <summary>測試 BuildUserShapesXml 傳入非有限座標值（NaN）時應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_UserShapeWithNaNCoordinate_When_BuildingUserShapesXml_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        ChartUserShapeModel[] shapes = [new ChartUserShapeModel { FromX = double.NaN, FromY = 0.1, ToX = 0.5, ToY = 0.5 }];

        // Act
        Action act = () => _ = ChartStyleXmlWriter.BuildUserShapesXml(shapes);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試 BuildDefaultChartStyleXml 傳入無效十六進位色碼時應拋出 ArgumentException。</summary>
    [TestMethod]
    public void Given_InvalidAccentHex_When_BuildingDefaultChartStyleXml_Then_ThrowsArgumentException()
    {
        // Arrange
        const string invalidHex = "NOT-HEX";

        // Act
        Action act = () => _ = ChartStyleXmlWriter.BuildDefaultChartStyleXml(invalidHex);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試 OoxmlChartReader.ReadUserShapes 面對錯誤根元素 XML 時應拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_WrongRootElementXml_When_ReadingUserShapes_Then_ThrowsInvalidDataException()
    {
        // Arrange
        XDocument wrongDoc = XDocument.Parse("<notUserShapes />");

        // Act
        Action act = () => _ = OoxmlChartReader.ReadUserShapes(wrongDoc);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    #endregion

    #region 4. SmartArtXmlCodec.ReadDiagram Full Readback

    /// <summary>測試 BasicProcess SmartArt 四部件經 ReadDiagram 應完整還原版面、強調色、節點、純文字行與後備形狀數。</summary>
    [TestMethod]
    public void Given_BasicProcessSmartArtParts_When_ReadingDiagram_Then_RecoversAllMetadataAndFallbackShapeCount()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess, AccentColorHex = "#0F6CBD" };
        model.Nodes.Add(new SmartArtNode("p1", "Plan"));
        model.Nodes.Add(new SmartArtNode("p2", "Build"));
        model.Nodes.Add(new SmartArtNode("p3", "Ship"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);

        // Act
        SmartArtReadDiagram diagram = SmartArtXmlCodec.ReadDiagram(
            XDocument.Parse(parts.DataXml),
            XDocument.Parse(parts.LayoutXml),
            XDocument.Parse(parts.ColorsXml),
            XDocument.Parse(parts.DrawingXml));

        // Assert
        Assert.AreEqual(SmartArtLayoutKind.BasicProcess, diagram.Layout);
        Assert.AreEqual("0F6CBD", diagram.AccentColorHex);
        Assert.AreEqual(3, diagram.Nodes.Count);
        Assert.AreEqual(3, diagram.PlainTextLines.Count);
        Assert.AreEqual(5, diagram.FallbackShapeCount); // 3 nodes + 2 arrows
    }

    /// <summary>測試 BasicCycle SmartArt 經 ReadDiagram 應精準還原 BasicCycle 版面、強調色與 4 個橢圓後備形狀。</summary>
    [TestMethod]
    public void Given_BasicCycleSmartArtParts_When_ReadingDiagram_Then_RecoversBasicCycleLayoutAndColor()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicCycle, AccentColorHex = "107C10" };
        model.Nodes.Add(new SmartArtNode("c1", "Plan"));
        model.Nodes.Add(new SmartArtNode("c2", "Do"));
        model.Nodes.Add(new SmartArtNode("c3", "Check"));
        model.Nodes.Add(new SmartArtNode("c4", "Act"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);

        // Act
        SmartArtReadDiagram diagram = SmartArtXmlCodec.ReadDiagram(
            XDocument.Parse(parts.DataXml),
            XDocument.Parse(parts.LayoutXml),
            XDocument.Parse(parts.ColorsXml),
            XDocument.Parse(parts.DrawingXml));

        // Assert
        Assert.AreEqual(SmartArtLayoutKind.BasicCycle, diagram.Layout);
        Assert.AreEqual("107C10", diagram.AccentColorHex);
        Assert.AreEqual(4, diagram.Nodes.Count);
        Assert.AreEqual(4, diagram.FallbackShapeCount);
    }

    /// <summary>測試 Hierarchy SmartArt 經 ReadDiagram 應完整還原巢狀樹狀節點、前序文字行與連線形狀總數。</summary>
    [TestMethod]
    public void Given_HierarchySmartArtParts_When_ReadingDiagram_Then_RecoversHierarchyTreeAndPlainTextLines()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.Hierarchy, AccentColorHex = "#2B579A" };
        model.Nodes.Add(new SmartArtNode(
            "ceo",
            "CEO",
            [
                new SmartArtNode("eng", "Engineering", [new SmartArtNode("rt", "Runtime")]),
                new SmartArtNode("des", "Design")
            ]));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);

        // Act
        SmartArtReadDiagram diagram = SmartArtXmlCodec.ReadDiagram(
            XDocument.Parse(parts.DataXml),
            XDocument.Parse(parts.LayoutXml),
            XDocument.Parse(parts.ColorsXml),
            XDocument.Parse(parts.DrawingXml));

        // Assert
        Assert.AreEqual(SmartArtLayoutKind.Hierarchy, diagram.Layout);
        Assert.AreEqual("2B579A", diagram.AccentColorHex);
        Assert.AreEqual(1, diagram.Nodes.Count);
        CollectionAssert.AreEqual(ExpectedHierarchyLines, diagram.PlainTextLines.ToList());
        Assert.AreEqual(7, diagram.FallbackShapeCount); // 4 nodes + 3 hierarchy connectors
    }

    /// <summary>測試 BasicBlockList SmartArt 經 ReadDiagram 應還原 BasicBlockList 版面與網格形狀數。</summary>
    [TestMethod]
    public void Given_BasicBlockListSmartArtParts_When_ReadingDiagram_Then_RecoversBasicBlockListLayout()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicBlockList, AccentColorHex = "8764B8" };
        model.Nodes.Add(new SmartArtNode("b1", "Speed"));
        model.Nodes.Add(new SmartArtNode("b2", "Safety"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);

        // Act
        SmartArtReadDiagram diagram = SmartArtXmlCodec.ReadDiagram(
            XDocument.Parse(parts.DataXml),
            XDocument.Parse(parts.LayoutXml),
            XDocument.Parse(parts.ColorsXml),
            XDocument.Parse(parts.DrawingXml));

        // Assert
        Assert.AreEqual(SmartArtLayoutKind.BasicBlockList, diagram.Layout);
        Assert.AreEqual("8764B8", diagram.AccentColorHex);
        Assert.AreEqual(2, diagram.FallbackShapeCount);
    }

    /// <summary>測試 BasicRelationship SmartArt 僅傳入 dataDoc（省略選用部件）時，ReadDiagram 仍應從 prSet 還原版面且安全回傳 null 色碼與 0 形狀數。</summary>
    [TestMethod]
    public void Given_BasicRelationshipDataDocOnly_When_ReadingDiagramWithoutOptionalParts_Then_RecoversLayoutFromDataModel()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicRelationship, AccentColorHex = "D13438" };
        model.Nodes.Add(new SmartArtNode("r1", "Input"));
        model.Nodes.Add(new SmartArtNode("r2", "Output"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);

        // Act
        SmartArtReadDiagram diagram = SmartArtXmlCodec.ReadDiagram(XDocument.Parse(parts.DataXml));

        // Assert
        Assert.AreEqual(SmartArtLayoutKind.BasicRelationship, diagram.Layout);
        Assert.IsNull(diagram.AccentColorHex);
        Assert.AreEqual(2, diagram.Nodes.Count);
        Assert.AreEqual(0, diagram.FallbackShapeCount);
    }

    /// <summary>測試外部工具產生僅含 alg type="snake" 而無 Morion uniqueId 之 layoutDoc 時，ReadDiagram 應依據演算法識別為 BasicBlockList。</summary>
    [TestMethod]
    public void Given_ExternalLayoutDocWithSnakeAlgorithm_When_ReadingDiagram_Then_InfersBasicBlockListFromAlgorithm()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess };
        model.Nodes.Add(new SmartArtNode("n1", "Item"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        XDocument externalLayout = XDocument.Parse(
            """
            <dgm:layoutDef xmlns:dgm="http://schemas.openxmlformats.org/drawingml/2006/diagram" uniqueId="urn:external/custom">
              <dgm:layoutNode name="diagram">
                <dgm:alg type="snake" />
              </dgm:layoutNode>
            </dgm:layoutDef>
            """);

        // Act
        SmartArtReadDiagram diagram = SmartArtXmlCodec.ReadDiagram(
            XDocument.Parse(parts.DataXml),
            layoutDoc: externalLayout);

        // Assert
        Assert.AreEqual(SmartArtLayoutKind.BasicBlockList, diagram.Layout);
    }

    /// <summary>測試傳入 null 的 dataDoc 給 SmartArtXmlCodec.ReadDiagram 時應拋出 ArgumentNullException。</summary>
    [TestMethod]
    public void Given_NullDataDoc_When_ReadingDiagram_Then_ThrowsArgumentNullException()
    {
        // Arrange
        XDocument dataDoc = null!;

        // Act
        Action act = () => _ = SmartArtXmlCodec.ReadDiagram(dataDoc);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    #endregion

    #region Helpers

    private static List<string> ValidateChartWithOpenXmlSdk(
        XDocument chartDoc,
        string? styleXml = null,
        string? colorStyleXml = null,
        string? userShapesXml = null)
    {
        using var ms = new MemoryStream();
        using (var pkg = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            WorkbookPart wbPart = pkg.AddWorkbookPart();
            wbPart.Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
            WorksheetPart wsPart = wbPart.AddNewPart<WorksheetPart>();
            wsPart.Worksheet = new DocumentFormat.OpenXml.Spreadsheet.Worksheet(
                new DocumentFormat.OpenXml.Spreadsheet.SheetData());
            DrawingsPart drawingsPart = wsPart.AddNewPart<DrawingsPart>();
            ChartPart chartPart = drawingsPart.AddNewPart<ChartPart>();

            ChartDrawingPart? drawingPart = null;
            if (userShapesXml is not null)
            {
                drawingPart = chartPart.AddNewPart<ChartDrawingPart>("rId2");
                FeedUtf8(drawingPart, userShapesXml);
            }

            ChartStylePart? stylePart = null;
            if (styleXml is not null)
            {
                stylePart = chartPart.AddNewPart<ChartStylePart>();
                FeedUtf8(stylePart, styleXml);
            }

            ChartColorStylePart? colorPart = null;
            if (colorStyleXml is not null)
            {
                colorPart = chartPart.AddNewPart<ChartColorStylePart>();
                FeedUtf8(colorPart, colorStyleXml);
            }

            using var xmlStream = new MemoryStream();
            chartDoc.Save(xmlStream);
            xmlStream.Position = 0;
            chartPart.FeedData(xmlStream);

            var errors = new List<string>();
            ValidatePartAllVersions(chartPart, errors);
            if (drawingPart is not null)
            {
                ValidatePartAllVersions(drawingPart, errors);
            }

            if (stylePart is not null)
            {
                ValidatePartAllVersions(stylePart, errors);
            }

            if (colorPart is not null)
            {
                ValidatePartAllVersions(colorPart, errors);
            }

            return errors;
        }
    }

    private static void ValidatePartAllVersions(OpenXmlPart part, List<string> errors)
    {
        var v2021 = new OpenXmlValidator(FileFormatVersions.Office2021);
        foreach (ValidationErrorInfo e in v2021.Validate(part))
        {
            errors.Add($"[Office2021] {e.Part?.Uri} {e.ErrorType}: {e.Description} ({e.Path?.XPath})");
        }

        var v365 = new OpenXmlValidator(FileFormatVersions.Microsoft365);
        foreach (ValidationErrorInfo e in v365.Validate(part))
        {
            errors.Add($"[M365] {e.Part?.Uri} {e.ErrorType}: {e.Description} ({e.Path?.XPath})");
        }
    }

    private static void FeedUtf8(OpenXmlPart part, string xml)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(xml);
        using var ms = new MemoryStream(bytes, writable: false);
        part.FeedData(ms);
    }

    private static string ToOuterXml(string xml) =>
        XDocument.Parse(xml).Root!.ToString(SaveOptions.DisableFormatting);

    #endregion
}
