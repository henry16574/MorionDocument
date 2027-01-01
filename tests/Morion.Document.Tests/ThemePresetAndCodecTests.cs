using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Presentation;
using Morion.Document.Styling;

namespace Morion.Document.Tests;

[TestClass]
public sealed class ThemePresetAndCodecTests
{
    private static readonly string TempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentThemeTests");

    [TestInitialize]
    public void Setup()
    {
        if (Directory.Exists(TempDir))
        {
            Directory.Delete(TempDir, recursive: true);
        }
        Directory.CreateDirectory(TempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(TempDir))
        {
            Directory.Delete(TempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試內建 8 個主題預設應完整註冊且各具唯一名稱與正規化 6 碼大寫十六進位色票。
    /// </summary>
    [TestMethod]
    public void Given_BuiltInPresets_When_EnumeratingAll_Then_ContainsEightNormalizedThemes()
    {
        // Arrange
        IReadOnlyList<OoxmlTheme> all = OoxmlThemePresets.All;

        // Act
        IReadOnlyList<string> names = OoxmlThemePresets.ListNames();

        // Assert
        Assert.AreEqual(8, all.Count);
        Assert.AreEqual(8, names.Count);
        Assert.AreEqual(8, names.Distinct(StringComparer.Ordinal).Count());
        foreach (OoxmlTheme theme in all)
        {
            Assert.AreEqual(6, theme.Colors.Primary.Length);
            Assert.AreEqual(theme.Colors.Primary.ToUpperInvariant(), theme.Colors.Primary);
            Assert.AreEqual(6, theme.Colors.Canvas.Length);
            Assert.IsTrue(theme.Colors.ChartPalette.Count >= 6);
        }
    }

    /// <summary>
    /// 測試依名稱查詢預設主題應支援不分大小寫以及連字號、底線與空白分隔格式。
    /// </summary>
    [TestMethod]
    [DataRow("FluentLight", "FluentLight")]
    [DataRow("fluent-dark", "FluentDark")]
    [DataRow("corporate_navy", "CorporateNavy")]
    [DataRow("executive emerald", "ExecutiveEmerald")]
    [DataRow("MINIMAL-MONOCHROME", "MinimalMonochrome")]
    [DataRow("warm_editorial", "WarmEditorial")]
    [DataRow("ocean teal", "OceanTeal")]
    [DataRow("royal-plum", "RoyalPlum")]
    public void Given_PresetNameVariants_When_CallingFromPreset_Then_ResolvesExpectedTheme(string query, string expectedName)
    {
        // Arrange
        // Act
        OoxmlTheme resolved = OoxmlTheme.FromPreset(query);

        // Assert
        Assert.AreEqual(expectedName, resolved.Name);
    }

    /// <summary>
    /// 測試查詢未知預設主題名稱時應拋出包含可用清單之 KeyNotFoundException。
    /// </summary>
    [TestMethod]
    public void Given_UnknownPresetName_When_CallingFromPreset_Then_ThrowsKeyNotFoundWithValidList()
    {
        // Arrange
        KeyNotFoundException? thrown = null;
        // Act
        try
        {
            _ = OoxmlTheme.FromPreset("DoesNotExist");
        }
        catch (KeyNotFoundException ex)
        {
            thrown = ex;
        }

        // Assert
        Assert.IsNotNull(thrown);
        Assert.IsTrue(thrown.Message.Contains("FluentLight", StringComparison.Ordinal));
        Assert.IsTrue(thrown.Message.Contains("FluentDark", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 FluentDark 預設主題應具備正確深色模式旗標與指定色彩配置。
    /// </summary>
    [TestMethod]
    public void Given_FluentDarkPreset_When_InspectingTokens_Then_MatchesDarkSurfacePalette()
    {
        // Arrange
        // Act
        OoxmlTheme dark = OoxmlThemePresets.FluentDark;

        // Assert
        Assert.IsTrue(dark.IsDark);
        Assert.AreEqual("1F1F1F", dark.Colors.Canvas);
        Assert.AreEqual("292929", dark.Colors.Card);
        Assert.AreEqual("242424", dark.Colors.Subtle);
        Assert.AreEqual("3D3D3D", dark.Colors.StrokeSubtle);
        Assert.AreEqual("FFFFFF", dark.Colors.TextPrimary);
        Assert.AreEqual("C8C8C8", dark.Colors.TextSecondary);
        Assert.AreEqual("4CC2FF", dark.Colors.Primary);
        Assert.AreEqual("0F6CBD", dark.Colors.PrimaryDark);
        Assert.AreEqual("163554", dark.Colors.PrimaryTint);
    }

    /// <summary>
    /// 測試 WarmEditorial 預設主題應設定 Georgia 字體與 Striped 表格預設。
    /// </summary>
    [TestMethod]
    public void Given_WarmEditorialPreset_When_InspectingTypographyAndStyles_Then_UsesGeorgiaAndStriped()
    {
        // Arrange
        // Act
        OoxmlTheme editorial = OoxmlThemePresets.WarmEditorial;

        // Assert
        Assert.AreEqual("9A3412", editorial.Colors.Primary);
        Assert.AreEqual("Georgia", editorial.Typography.HeadingFont);
        Assert.AreEqual("Georgia", editorial.Typography.BodyFont);
        Assert.AreEqual("Microsoft JhengHei", editorial.Typography.EastAsiaFont);
        Assert.AreEqual(WordTablePreset.Striped, editorial.Styles.WordTablePreset);
    }

    /// <summary>
    /// 測試 ToBuilder 複製既有主題並覆寫屬性時不得汙染原始預設且正規化所有十六進位色彩。
    /// </summary>
    [TestMethod]
    public void Given_PresetTheme_When_DerivingViaToBuilder_Then_ClonesIndependentlyAndNormalizesColors()
    {
        // Arrange
        OoxmlTheme source = OoxmlThemePresets.CorporateNavy;

        // Act
        OoxmlTheme derived = source.ToBuilder("CustomNavyBrand")
            .Description("Derived from CorporateNavy")
            .Author("Architecture Team")
            .Version("2.1")
            .Primary("#abc")
            .Accent("#ff123456")
            .WordStyle(WordTablePreset.FluentCard, "Header", "Footer", includePageNumbers: true, marginInches: 1.0)
            .Watermark("CONFIDENTIAL", "#999999", 0.30, -30.0)
            .Background("#F0F4F8", "#DCE6F2", 90.0)
            .Build();

        // Assert
        Assert.AreEqual("CustomNavyBrand", derived.Name);
        Assert.AreEqual("AABBCC", derived.Colors.Primary);
        Assert.AreEqual("123456", derived.Colors.Accent);
        Assert.AreEqual("1B365D", source.Colors.Primary);
        Assert.AreEqual("2B6CB0", source.Colors.Accent);
        Assert.AreEqual(WordTablePreset.FluentCard, derived.Styles.WordTablePreset);
        Assert.AreEqual("CONFIDENTIAL", derived.Styles.DefaultWatermarkText);
        Assert.AreEqual("DCE6F2", derived.Styles.DefaultSlideGradientEndHex);
        Assert.AreEqual(90.0, derived.Styles.DefaultSlideGradientAngle);
    }

    /// <summary>
    /// 測試完整自訂主題經 JSON 序列化與反序列化往返後應無損保留所有色彩、排版與文件預設。
    /// </summary>
    [TestMethod]
    public void Given_FullCustomTheme_When_RoundTrippingJsonAndFileLoad_Then_PreservesAllFieldsLosslessly()
    {
        // Arrange
        OoxmlTheme original = OoxmlTheme.Create("AuditBrand")
            .Description("Quarterly compliance theme")
            .DarkMode(true)
            .Author("Morion QA")
            .Version("3.0")
            .Primary("2563EB")
            .PrimaryDark("1E40AF")
            .PrimaryTint("1E293B")
            .Accent("10B981")
            .Canvas("0F172A")
            .Card("1E293B")
            .Subtle("172033")
            .CodeBackground("0B1120")
            .TextColors("F8FAFC", "CBD5E1", "94A3B8", "FFFFFF")
            .Strokes("334155", "475569")
            .SemanticColors("22C55E", "F59E0B", "EF4444")
            .Links("38BDF8", "A78BFA")
            .ChartPalette("2563EB", "10B981", "F59E0B", "EF4444")
            .Fonts("Segoe UI Semibold", "Segoe UI", "Microsoft JhengHei", "Cascadia Mono")
            .FontSizes(11.0, 17.5, 24.0, 10.5, 1.25)
            .WordStyle(WordTablePreset.HeaderAccent, "Internal", "Page", includePageNumbers: true, marginInches: 0.75)
            .ExcelStyle("TableStyleDark2", "PivotStyleDark3")
            .PresentationStyle(SlideSizePreset.Standard4x3, "Morion Deck", showSlideNumber: true, SlideTransitionKind.Fade)
            .Watermark("DRAFT", "64748B", 0.18, -35.0)
            .Background("0F172A", "1E293B", 180.0)
            .Build();

        string jsonPath = Path.Combine(TempDir, "audit-brand.json");

        // Act
        string compactJson = original.ToJson(indented: false);
        OoxmlTheme fromString = OoxmlTheme.FromJson(compactJson);
        original.SaveJson(jsonPath);
        OoxmlTheme fromFile = OoxmlTheme.Load(jsonPath);

        // Assert
        Assert.IsFalse(compactJson.Contains('\n'));
        Assert.AreEqual(original.Name, fromString.Name);
        Assert.AreEqual(original.Description, fromString.Description);
        Assert.AreEqual(original.IsDark, fromString.IsDark);
        Assert.AreEqual(original.Author, fromString.Author);
        Assert.AreEqual(original.Version, fromString.Version);
        Assert.AreEqual(original.Colors, fromString.Colors);
        Assert.AreEqual(original.Typography, fromString.Typography);
        Assert.AreEqual(original.Styles, fromString.Styles);
        Assert.AreEqual(original.Colors, fromFile.Colors);
        Assert.AreEqual(original.Styles, fromFile.Styles);
    }

    /// <summary>
    /// 測試亮色與深色主題匯出 .thmx 封包與 DrawingML XML 並重新載入後應正確還原 12 色槽與字體並具備合法 OPC 結構。
    /// </summary>
    [TestMethod]
    [DataRow("FluentLight")]
    [DataRow("FluentDark")]
    [DataRow("WarmEditorial")]
    public void Given_LightAndDarkThemes_When_RoundTrippingThmxAndXml_Then_RestoresPaletteFontsAndValidOpcParts(string presetName)
    {
        // Arrange
        OoxmlTheme original = OoxmlTheme.FromPreset(presetName);
        string thmxPath = Path.Combine(TempDir, $"{presetName}.thmx");
        string xmlPath = Path.Combine(TempDir, $"{presetName}.xml");

        // Act
        original.SaveThmx(thmxPath);
        original.ToThemeXml().Save(xmlPath);

        OoxmlTheme fromThmx = OoxmlTheme.Load(thmxPath);
        OoxmlTheme fromXml = OoxmlTheme.Load(xmlPath);

        using FileStream fs = File.OpenRead(thmxPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        ZipArchiveEntry? themeEntry = zip.GetEntry("theme/theme/theme1.xml");
        ZipArchiveEntry? managerEntry = zip.GetEntry("theme/theme/themeManager.xml");
        ZipArchiveEntry? relsEntry = zip.GetEntry("_rels/.rels");

        // Assert
        Assert.IsNotNull(themeEntry);
        Assert.IsNotNull(managerEntry);
        Assert.IsNotNull(relsEntry);

        Assert.AreEqual(original.Name, fromThmx.Name);
        Assert.AreEqual(original.IsDark, fromThmx.IsDark);
        Assert.AreEqual(original.Colors.Primary, fromThmx.Colors.Primary);
        Assert.AreEqual(original.Colors.Accent, fromThmx.Colors.Accent);
        Assert.AreEqual(original.Colors.Canvas, fromThmx.Colors.Canvas);
        Assert.AreEqual(original.Colors.Card, fromThmx.Colors.Card);
        Assert.AreEqual(original.Colors.TextPrimary, fromThmx.Colors.TextPrimary);
        Assert.AreEqual(original.Colors.Hyperlink, fromThmx.Colors.Hyperlink);
        Assert.AreEqual(original.Typography.HeadingFont, fromThmx.Typography.HeadingFont);
        Assert.AreEqual(original.Typography.BodyFont, fromThmx.Typography.BodyFont);
        Assert.AreEqual(original.Typography.EastAsiaFont, fromThmx.Typography.EastAsiaFont);

        Assert.AreEqual(original.Colors.Primary, fromXml.Colors.Primary);
        Assert.AreEqual(original.IsDark, fromXml.IsDark);

        var sdkTheme = new DocumentFormat.OpenXml.Drawing.Theme(original.ToThemeXml().Root!.ToString(SaveOptions.DisableFormatting));
        var validator = new OpenXmlValidator(FileFormatVersions.Office2021);
        List<string> sdkErrors = validator.Validate(sdkTheme).Select(e => $"{e.ErrorType}: {e.Description}").ToList();
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試含 sysClr 系統色槽的外部 DrawingML XML 主題應可正確解析而不遺失色彩資訊。
    /// </summary>
    [TestMethod]
    public void Given_ExternalDrawingMlWithSysClr_When_ParsingThemeXml_Then_ExtractsLastClrAndFonts()
    {
        // Arrange
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var doc = new XDocument(new XElement(a + "theme",
            new XAttribute("name", "OfficeExternal"),
            new XElement(a + "themeElements",
                new XElement(a + "clrScheme",
                    new XAttribute("name", "Office"),
                    new XElement(a + "dk1", new XElement(a + "sysClr", new XAttribute("val", "windowText"), new XAttribute("lastClr", "111827"))),
                    new XElement(a + "lt1", new XElement(a + "sysClr", new XAttribute("val", "window"), new XAttribute("lastClr", "FFFFFF"))),
                    new XElement(a + "dk2", new XElement(a + "srgbClr", new XAttribute("val", "374151"))),
                    new XElement(a + "lt2", new XElement(a + "srgbClr", new XAttribute("val", "F3F4F6"))),
                    new XElement(a + "accent1", new XElement(a + "srgbClr", new XAttribute("val", "2563EB"))),
                    new XElement(a + "accent2", new XElement(a + "srgbClr", new XAttribute("val", "059669"))),
                    new XElement(a + "accent3", new XElement(a + "srgbClr", new XAttribute("val", "10B981"))),
                    new XElement(a + "accent4", new XElement(a + "srgbClr", new XAttribute("val", "F59E0B"))),
                    new XElement(a + "accent5", new XElement(a + "srgbClr", new XAttribute("val", "DC2626"))),
                    new XElement(a + "accent6", new XElement(a + "srgbClr", new XAttribute("val", "1D4ED8"))),
                    new XElement(a + "hlink", new XElement(a + "srgbClr", new XAttribute("val", "2563EB"))),
                    new XElement(a + "folHlink", new XElement(a + "srgbClr", new XAttribute("val", "7C3AED")))),
                new XElement(a + "fontScheme",
                    new XAttribute("name", "OfficeFonts"),
                    new XElement(a + "majorFont",
                        new XElement(a + "latin", new XAttribute("typeface", "Aptos Display")),
                        new XElement(a + "ea", new XAttribute("typeface", "Microsoft JhengHei"))),
                    new XElement(a + "minorFont",
                        new XElement(a + "latin", new XAttribute("typeface", "Aptos")),
                        new XElement(a + "ea", new XAttribute("typeface", "Microsoft JhengHei")))))));

        // Act
        OoxmlTheme parsed = OoxmlThemeXmlCodec.ParseDrawingMlThemeXml(doc);

        // Assert
        Assert.AreEqual("OfficeExternal", parsed.Name);
        Assert.IsFalse(parsed.IsDark);
        Assert.AreEqual("111827", parsed.Colors.TextPrimary);
        Assert.AreEqual("FFFFFF", parsed.Colors.Card);
        Assert.AreEqual("F3F4F6", parsed.Colors.Canvas);
        Assert.AreEqual("2563EB", parsed.Colors.Primary);
        Assert.AreEqual("Aptos Display", parsed.Typography.HeadingFont);
        Assert.AreEqual("Aptos", parsed.Typography.BodyFont);
    }

    /// <summary>
    /// 測試從現有 Word (.docx)、PowerPoint (.pptx) 與 Excel (.xlsx) 檔案載入主題時應萃取對應樣式、背景、字型與版面尺寸。
    /// </summary>
    [TestMethod]
    public void Given_ExistingWordPptxAndXlsxFiles_When_LoadingThemeFromOfficeFiles_Then_ExtractsPackageStyles()
    {
        // Arrange
        string docxPath = Path.Combine(TempDir, "sample.docx");
        MorionDocument.CreateWord()
            .WithMetadata(m => m.Author("Doc Author"))
            .WithDefaultFont("PMingLiU", "Calibri", 11.5)
            .WithPageSetup(p => p.MarginsInches(1.0))
            .WithBackgroundColor("FDF8F3")
            .AddHeading("Title", 1)
            .AddParagraph("Body text")
            .Save(docxPath);

        string pptxPath = Path.Combine(TempDir, "sample.pptx");
        MorionDocument.CreatePresentation()
            .WithSlideSize(SlideSizePreset.Standard4x3)
            .WithTheme(t => t.PrimaryColor("6D28D9").AccentColor("9333EA").BackgroundColor("FAF5FF").HeadingFont("Georgia").BodyFont("Calibri"))
            .AddSlide(s => s
                .Title("Deck")
                .BackgroundGradient("1E1B4B", "4C1D95", 90.0)
                .WithTransition(SlideTransitionKind.Wipe))
            .Save(pptxPath);

        string xlsxPath = Path.Combine(TempDir, "sample.xlsx");
        MorionDocument.CreateWorkbook()
            .WithDefaultFont("Arial", 10.0)
            .AddSheet("Data", ws => ws
                .Cell(1, 1, c => c.Text("Header").Fill("0E7490").FontColor("FFFFFF").Bold()))
            .Save(xlsxPath);

        // Act
        OoxmlTheme wordTheme = OoxmlTheme.Load(docxPath);
        OoxmlTheme pptxTheme = OoxmlTheme.Load(pptxPath);
        OoxmlTheme xlsxTheme = OoxmlTheme.Load(xlsxPath);

        // Assert
        Assert.AreEqual("Doc Author", wordTheme.Author);
        Assert.AreEqual("Calibri", wordTheme.Typography.BodyFont);
        Assert.AreEqual("PMingLiU", wordTheme.Typography.EastAsiaFont);
        Assert.AreEqual(11.5, wordTheme.Typography.BodySizePt);
        Assert.AreEqual(1.0, wordTheme.Styles.WordMarginInches);
        Assert.AreEqual("FDF8F3", wordTheme.Styles.DefaultPageBackgroundHex);

        Assert.AreEqual("6D28D9", pptxTheme.Colors.Primary);
        Assert.AreEqual("9333EA", pptxTheme.Colors.Accent);
        Assert.AreEqual("Georgia", pptxTheme.Typography.HeadingFont);
        Assert.AreEqual("Calibri", pptxTheme.Typography.BodyFont);
        Assert.AreEqual(SlideSizePreset.Standard4x3, pptxTheme.Styles.PresentationSlideSize);
        Assert.AreEqual("1E1B4B", pptxTheme.Styles.DefaultPageBackgroundHex);
        Assert.AreEqual("4C1D95", pptxTheme.Styles.DefaultSlideGradientEndHex);
        Assert.AreEqual(90.0, pptxTheme.Styles.DefaultSlideGradientAngle);
        Assert.AreEqual(SlideTransitionKind.Wipe, pptxTheme.Styles.PresentationTransitionKind);

        Assert.AreEqual("Arial", xlsxTheme.Typography.BodyFont);
        Assert.AreEqual(10.0, xlsxTheme.Typography.ExcelFontSizePt);
        Assert.AreEqual("0E7490", xlsxTheme.Colors.Primary);
        Assert.AreEqual("TableStyleMedium2", xlsxTheme.Styles.ExcelTableStyle);
    }

    /// <summary>
    /// 測試當 .thmx 與獨立 DrawingML .xml 檔名與內部 &lt;a:theme name&gt; 不同時，載入應保留 XML 內建主題名稱，僅於名稱缺失時才回退為檔名。
    /// </summary>
    [TestMethod]
    public void Given_ThmxAndXmlWithNonMatchingFilenames_When_LoadingTheme_Then_PreservesEmbeddedThemeNameAndFallsBackOnlyWhenMissing()
    {
        // Arrange
        OoxmlTheme custom = OoxmlTheme.Create("MorionBrand")
            .Primary("0F6CBD")
            .Accent("038387")
            .Build();
        string thmxPath = Path.Combine(TempDir, "brand_theme.thmx");
        string namedXmlPath = Path.Combine(TempDir, "different_filename.xml");
        string unnamedXmlPath = Path.Combine(TempDir, "fallback_by_filename.xml");

        custom.SaveThmx(thmxPath);
        XDocument namedDoc = custom.ToThemeXml();
        namedDoc.Save(namedXmlPath);

        XDocument unnamedDoc = custom.ToThemeXml();
        unnamedDoc.Root!.SetAttributeValue("name", string.Empty);
        unnamedDoc.Save(unnamedXmlPath);

        // Act
        OoxmlTheme fromThmx = OoxmlTheme.Load(thmxPath);
        OoxmlTheme fromNamedXml = OoxmlTheme.Load(namedXmlPath);
        OoxmlTheme fromUnnamedXml = OoxmlTheme.Load(unnamedXmlPath);

        // Assert
        Assert.AreEqual("MorionBrand", fromThmx.Name);
        Assert.AreEqual("MorionBrand", fromNamedXml.Name);
        Assert.AreEqual("fallback_by_filename", fromUnnamedXml.Name);
    }
}
