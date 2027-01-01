using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Spreadsheet.StandaloneTests;

/// <summary>
/// 驗證 Spreadsheet I/O、合併、範本編輯、樣式與串流讀取之 Cycle 2 稽核 10 項缺陷修復。
/// </summary>
[TestClass]
public sealed class SpreadsheetPackageIoFidelityTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Xlrd2 = "http://schemas.microsoft.com/office/spreadsheetml/2017/richdata2";
    private static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";
    private static readonly string[] ExpectedDeduplicatedPivotNames = ["PivotTable1", "PivotTable1_2"];
    private static readonly string[] BaseRichValueFields = ["BaseItem"];
    private static readonly string[] SecondaryRichValueFields = ["SecItem"];

    // Minimal valid 1x1 RGBA PNG for internal web-image media merge testing.
    private static readonly byte[] MinimalPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO7+X8sAAAAASUVORK5CYII=");

    #region Bug 1: SupportingPropertyBag Merge Root & Offset

    /// <summary>
    /// 驗證合併兩個皆含 SupportingPropertyBag 之活頁簿時，保留正確的 supportingPropertyBags/spbData 結構、更新 count 並偏移 spb 參照（Bug 1）。
    /// </summary>
    [TestMethod]
    public void Given_TwoWorkbooksWithSupportingPropertyBags_When_Merged_Then_PreservesBothSpbsWithValidRootAndRemappedRefs()
    {
        // Arrange
        byte[] wb1 = BuildWorkbookWithSpb("Base", "Alpha", "10");
        byte[] wb2 = BuildWorkbookWithSpb("Extra", "Beta", "20");

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        XDocument spbDoc = ReadZipXmlEntry(merged, "xl/richData/rdsupportingpropertybag.xml");
        XDocument rvDoc = ReadZipXmlEntry(merged, "xl/richData/rdrichvalue.xml");
        WorkbookReadData read = WorkbookReader.Read(merged);

        // Assert
        Assert.AreEqual("supportingPropertyBags", spbDoc.Root!.Name.LocalName);
        Assert.IsNull(spbDoc.Root.Attribute("count"));
        XElement? spbData = spbDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "spbData");
        Assert.IsNotNull(spbData);
        Assert.AreEqual("2", (string?)spbData.Attribute("count"));
        List<XElement> spbs = spbData.Elements().Where(e => e.Name.LocalName == "spb").ToList();
        Assert.AreEqual(2, spbs.Count);
        Assert.AreEqual("0", (string?)spbs[0].Attribute("s"));
        Assert.AreEqual("1", (string?)spbs[1].Attribute("s"));
        List<XElement> rvs = rvDoc.Root!.Elements().Where(e => e.Name.LocalName == "rv").ToList();
        Assert.AreEqual(2, rvs.Count);
        Assert.AreEqual("1", rvs[1].Elements().Where(e => e.Name.LocalName == "v").Last().Value);
        Assert.IsNotNull(read.RichData);
        Assert.AreEqual(2, read.RichData.SupportingPropertyBags.Count);
    }

    /// <summary>
    /// 驗證基底活頁簿不含 SupportingPropertyBag、次要活頁簿含 SupportingPropertyBag 時，合併後仍產出合法的 supportingPropertyBags 根節點（Bug 1）。
    /// </summary>
    [TestMethod]
    public void Given_BaseWithoutSpbAndSecondaryWithSpb_When_Merged_Then_CreatesValidSupportingPropertyBagsRoot()
    {
        // Arrange
        byte[] baseWb = MorionSpreadsheet.Create()
            .AddSheet("Base", ws => ws.Cell("A1", c => c.Text("Plain")))
            .ToBytes();
        byte[] secWb = BuildWorkbookWithSpb("Extra", "Gamma", "30");

        // Act
        byte[] merged = MorionSpreadsheet.Merge([baseWb, secWb]);
        XDocument spbDoc = ReadZipXmlEntry(merged, "xl/richData/rdsupportingpropertybag.xml");
        WorkbookReadData read = WorkbookReader.Read(merged);

        // Assert
        Assert.AreEqual("supportingPropertyBags", spbDoc.Root!.Name.LocalName);
        Assert.IsNull(spbDoc.Root.Attribute("count"));
        XElement? spbData = spbDoc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "spbData");
        Assert.IsNotNull(spbData);
        Assert.AreEqual("1", (string?)spbData.Attribute("count"));
        Assert.AreEqual(1, read.RichData!.SupportingPropertyBags.Count);
    }

    #endregion

    #region Bug 2: RemapExternalLinkIndices Structured Table Protection

    /// <summary>
    /// 驗證合併含外部連結之活頁簿時，結構化表格之數字欄名參照不被誤改寫，且真正外部連結索引仍正確重映（Bug 2）。
    /// </summary>
    [TestMethod]
    public void Given_SecondaryWithStructuredTableNumericColumnAndExternalLink_When_Merged_Then_PreservesTableRefAndRemapsExternalLink()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .AddExternalLink(ext =>
            {
                ext.TargetPath = "ExternalA.xlsx";
                ext.AddCachedCell("ExtA", "A1", 10);
            })
            .AddSheet("Base", ws => ws.Cell("A1", c => c.Formula("=[1]ExtA!A1")))
            .ToBytes();
        byte[] wb2 = MorionSpreadsheet.Create()
            .AddExternalLink(ext =>
            {
                ext.TargetPath = "ExternalB.xlsx";
                ext.AddCachedCell("ExtB", "A1", 20);
            })
            .AddSheet("Sec", ws =>
            {
                ws.Cell("A1", c => c.Text("1"));
                ws.Cell("B1", c => c.Text("2"));
                ws.Cell("A2", c => c.Number(5));
                ws.Cell("B2", c => c.Number(7));
                ws.AddExcelTable("Sales", "A1:B2");
                ws.Cell("D1", c => c.Formula("=SUM(Sales[[#Data],[1]])"));
                ws.Cell("D2", c => c.Formula("=SUM(Sales[[1]:[2]])"));
                ws.Cell("D3", c => c.Formula("=[1]ExtB!A1 + '[1]Ext B'!B2"));
            })
            .ToBytes();

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        WorkbookReadData read = WorkbookReader.Read(merged);
        WorksheetReadData secSheet = read.GetSheet("Sec");

        // Assert
        Assert.AreEqual("SUM(Sales[[#Data],[1]])", secSheet.GetCell("D1")!.Formula);
        Assert.AreEqual("SUM(Sales[[1]:[2]])", secSheet.GetCell("D2")!.Formula);
        StringAssert.Contains(secSheet.GetCell("D3")!.Formula!, "[2]ExtB!A1");
        StringAssert.Contains(secSheet.GetCell("D3")!.Formula!, "'[2]Ext B'!B2");
    }

    /// <summary>
    /// 驗證合併含同列結構化參照 [@[1]] 與外部連結並存之公式時，不破壞 [@[1]] 並正確重映後方外部連結（Bug 2 邊界）。
    /// </summary>
    [TestMethod]
    public void Given_SecondaryWithImplicitRowNumericColumnAndExternalLink_When_Merged_Then_PreservesImplicitBracketAndRemapsExternalLink()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .AddExternalLink(ext =>
            {
                ext.TargetPath = "ExternalA.xlsx";
                ext.AddCachedCell("ExtA", "A1", 1);
            })
            .AddSheet("Base", ws => ws.Cell("A1", c => c.Number(1)))
            .ToBytes();
        byte[] wb2 = MorionSpreadsheet.Create()
            .AddExternalLink(ext =>
            {
                ext.TargetPath = "ExternalB.xlsx";
                ext.AddCachedCell("ExtB", "A1", 2);
            })
            .AddSheet("Sec", ws => ws.Cell("A1", c => c.Formula("=[@[1]] + [1]ExtB!A1")))
            .ToBytes();

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        WorkbookReadData read = WorkbookReader.Read(merged);
        string? formula = read.GetSheet("Sec").GetCell("A1")!.Formula;

        // Assert
        Assert.IsNotNull(formula);
        StringAssert.Contains(formula, "[@[1]]");
        StringAssert.Contains(formula, "[2]ExtB!A1");
    }

    #endregion

    #region Bug 3: RichData Arrays, RichStyles Merge & WebImages Internal Media Copy

    /// <summary>
    /// 驗證合併兩個含 RichData 陣列（含 r、a、spb 參照）之活頁簿時，rdarray.xml 內所有嵌入式索引皆正確偏移（Bug 3a）。
    /// </summary>
    [TestMethod]
    public void Given_TwoWorkbooksWithRichArraysReferencingRvArrayAndSpb_When_Merged_Then_OffsetsAllEmbeddedArrayRefs()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .WithRichData(rd =>
            {
                int s = rd.AddStructure("_local", new ExcelRichValueKeyDefinition("Name", ExcelRichValueKeyType.String));
                rd.AddRecord(s, BaseRichValueFields);
                int spbS = rd.AddSupportingPropertyBagStructure(new ExcelSupportingPropertyBagKeyDefinition("K", ExcelSupportingPropertyBagValueType.String));
                rd.AddSupportingPropertyBag(spbS, "BaseSpb");
                rd.AddArray(1, 1, [new ExcelRichArrayItem("1", ExcelRichArrayValueType.Int32)]);
            })
            .AddSheet("Base", ws => ws.Cell("A1", c => c.Text("BaseItem").WithRichValue(1)))
            .ToBytes();

        byte[] wb2Raw = MorionSpreadsheet.Create()
            .WithRichData(rd =>
            {
                int s = rd.AddStructure("_local", new ExcelRichValueKeyDefinition("Name", ExcelRichValueKeyType.String));
                rd.AddRecord(s, SecondaryRichValueFields);
                int spbS = rd.AddSupportingPropertyBagStructure(new ExcelSupportingPropertyBagKeyDefinition("K", ExcelSupportingPropertyBagValueType.String));
                rd.AddSupportingPropertyBag(spbS, "SecSpb");
                rd.AddArray(1, 3,
                [
                    new ExcelRichArrayItem("0", ExcelRichArrayValueType.RichValueRef),
                    new ExcelRichArrayItem("0", ExcelRichArrayValueType.ArrayRef),
                    new ExcelRichArrayItem("0", ExcelRichArrayValueType.Int32)
                ]);
            })
            .AddSheet("Sec", ws => ws.Cell("A1", c => c.Text("SecItem").WithRichValue(1)))
            .ToBytes();

        // Patch the 3rd array element in wb2's rdarray.xml to t="spb" to cover spb array refs as well.
        byte[] wb2 = PatchZipXmlEntry(wb2Raw, "xl/richData/rdarray.xml", doc =>
        {
            XElement thirdV = doc.Descendants(Xlrd2 + "v").ElementAt(2);
            thirdV.SetAttributeValue("t", "spb");
        });

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        XDocument arrDoc = ReadZipXmlEntry(merged, "xl/richData/rdarray.xml");

        // Assert
        Assert.AreEqual("2", (string?)arrDoc.Root!.Attribute("count"));
        List<XElement> arrays = arrDoc.Root.Elements(Xlrd2 + "a").ToList();
        Assert.AreEqual(2, arrays.Count);
        List<XElement> secVals = arrays[1].Elements(Xlrd2 + "v").ToList();
        Assert.AreEqual("r", (string?)secVals[0].Attribute("t"));
        Assert.AreEqual("1", secVals[0].Value);
        Assert.AreEqual("a", (string?)secVals[1].Attribute("t"));
        Assert.AreEqual("1", secVals[1].Value);
        Assert.AreEqual("spb", (string?)secVals[2].Attribute("t"));
        Assert.AreEqual("1", secVals[2].Value);
    }

    /// <summary>
    /// 驗證兩個活頁簿皆含 richStyles.xml 時，合併操作完整合併 dxfs、richProperties 與 richStyles 並重映 dxfid 與 rpv 索引（Bug 3b）。
    /// </summary>
    [TestMethod]
    public void Given_TwoWorkbooksBothWithRichStyles_When_Merged_Then_MergesDxfsRichPropertiesAndRichStylesWithRemappedIndices()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .WithRichData(rd =>
            {
                int p0 = rd.AddRichStyleProperty("_Format", ExcelRichStylePropertyType.String);
                var st = new ExcelRichStyleDefinition { Bold = true, FillColorHex = "D9E1F2", NumberFormatCode = "0.00" };
                st.PropertyValues.Add((p0, "FmtA"));
                rd.AddRichStyle(st);
            })
            .AddSheet("Base", ws => ws.Cell("A1", c => c.Number(1)))
            .ToBytes();

        byte[] wb2 = MorionSpreadsheet.Create()
            .WithRichData(rd =>
            {
                int p0 = rd.AddRichStyleProperty("_Accent", ExcelRichStylePropertyType.String);
                var st = new ExcelRichStyleDefinition { Bold = false, FillColorHex = "FCE4D6", NumberFormatCode = "#,##0" };
                st.PropertyValues.Add((p0, "FmtB"));
                rd.AddRichStyle(st);
            })
            .AddSheet("Sec", ws => ws.Cell("A1", c => c.Number(2)))
            .ToBytes();

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        XDocument stylesDoc = ReadZipXmlEntry(merged, "xl/richData/richStyles.xml");
        WorkbookReadData read = WorkbookReader.Read(merged);

        // Assert
        XElement? dxfsEl = stylesDoc.Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "dxfs");
        Assert.IsNotNull(dxfsEl);
        Assert.AreEqual("2", (string?)dxfsEl.Attribute("count"));
        Assert.IsNotNull(read.RichData);
        Assert.AreEqual(2, read.RichData.RichStyleProperties.Count);
        Assert.AreEqual(2, read.RichData.RichStyles.Count);
        Assert.AreEqual(0, read.RichData.RichStyles[0].DxfId);
        Assert.AreEqual(1, read.RichData.RichStyles[1].DxfId);
        Assert.AreEqual("#FCE4D6", read.RichData.RichStyles[1].FillColorHex);
        Assert.AreEqual(1, read.RichData.RichStyles[1].PropertyValues[0].PropertyIndex);
        Assert.AreEqual("FmtB", read.RichData.RichStyles[1].PropertyValues[0].Value);
    }

    /// <summary>
    /// 驗證次要活頁簿之 rdRichValueWebImage.xml 參照內部二進位媒體檔案時，合併後會複製目標媒體並正確重映關聯路徑（Bug 3c）。
    /// </summary>
    [TestMethod]
    public void Given_SecondaryWebImageReferencingInternalMediaPart_When_Merged_Then_CopiesBinaryMediaAndRemapsRelTarget()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .AddSheet("Base", ws => ws.Cell("A1", c => c.Text("Base")))
            .ToBytes();

        byte[] wb2Base = MorionSpreadsheet.Create()
            .WithRichData(rd => rd.AddOfflineImageRecord("urn:test:img", MinimalPngBytes, "Logo"))
            .AddSheet("Sec", ws => ws.Cell("A1", c => c.Text("Logo").WithRichValue(1)))
            .ToBytes();

        // Replace external data URI blip relationship with an internal xl/media/webimg1.png binary part.
        byte[] wb2 = InjectInternalWebImageMedia(wb2Base, "xl/media/webimg1.png", MinimalPngBytes);

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        WorkbookReadData read = WorkbookReader.Read(merged);

        // Assert
        Assert.IsNotNull(read.RichData);
        Assert.AreEqual(1, read.RichData.WebImages.Count);
        ExcelRichImageReadInfo img = read.RichData.WebImages[0];
        Assert.IsNotNull(img.BlipPartPath);
        StringAssert.Contains(img.BlipPartPath, "xl/media/");
        Assert.IsNotNull(img.ImageBytes);
        CollectionAssert.AreEqual(MinimalPngBytes, img.ImageBytes);
    }

    #endregion

    #region Bug 4: NamedCellStyle Inheritance in SpreadsheetStylesWriter

    /// <summary>
    /// 驗證儲存格套用 NamedStyle 且無額外覆寫時，cellXfs 正確繼承命名樣式之字型、填滿、框線與數字格式（Bug 4 正面）。
    /// </summary>
    [TestMethod]
    public void Given_CellWithNamedStyleAndNoDirectOverrides_When_Built_Then_CellXfInheritsFontFillBorderAndNumFmt()
    {
        // Arrange
        WorkbookBuilder wb = MorionSpreadsheet.Create()
            .AddCellStyle("Accent", s =>
            {
                s.Bold = true;
                s.FillColorHex = "D9E1F2";
                s.NumberFormatCode = "$#,##0.00";
                s.BorderStyle = ExcelBorderStyle.Thin;
            })
            .AddSheet("Styled", ws => ws.Cell("A1", c => c.Number(100).NamedStyle("Accent")));

        // Act
        byte[] xlsx = wb.ToBytes();
        XDocument stylesXml = ReadZipXmlEntry(xlsx, "xl/styles.xml");
        WorkbookReadData read = WorkbookReader.Read(xlsx);
        SpreadsheetCellData cell = read.GetSheet("Styled").GetCell("A1")!;

        // Assert
        XElement cellXf = stylesXml.Root!.Element(S + "cellXfs")!.Elements(S + "xf").ElementAt(cell.StyleIndex!.Value);
        Assert.AreEqual("1", (string?)cellXf.Attribute("xfId"));
        Assert.AreNotEqual("0", (string?)cellXf.Attribute("fontId"));
        Assert.AreNotEqual("0", (string?)cellXf.Attribute("fillId"));
        Assert.AreNotEqual("0", (string?)cellXf.Attribute("borderId"));
        Assert.AreNotEqual("0", (string?)cellXf.Attribute("numFmtId"));
        Assert.IsNotNull(cell.Style);
        Assert.IsTrue(cell.Style.Font!.Bold);
        Assert.AreEqual("#D9E1F2", cell.Style.Fill!.ForegroundColor!.RgbHex);
        Assert.AreEqual("thin", cell.Style.Border!.Top!.Style);
        Assert.AreEqual("$#,##0.00", cell.Style.NumberFormatCode);
    }

    /// <summary>
    /// 驗證儲存格同時套用 NamedStyle 與局部類別覆寫時，覆寫屬性生效且未覆寫類別仍正確繼承命名樣式（Bug 4 覆寫邊界）。
    /// </summary>
    [TestMethod]
    public void Given_CellWithNamedStyleAndExplicitCategoryOverrides_When_Built_Then_DirectOverridesWinWhileOtherCategoriesInherit()
    {
        // Arrange
        WorkbookBuilder wb = MorionSpreadsheet.Create()
            .AddCellStyle("Accent", s =>
            {
                s.Bold = true;
                s.FillColorHex = "D9E1F2";
                s.NumberFormatCode = "$#,##0.00";
                s.BorderStyle = ExcelBorderStyle.Thin;
            })
            .AddSheet("Styled", ws => ws.Cell("A1", c => c
                .Number(100)
                .NamedStyle("Accent")
                .Italic()
                .Fill("FCE4D6")
                .NumberFormat("0.00")));

        // Act
        byte[] xlsx = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(xlsx);
        SpreadsheetCellData cell = read.GetSheet("Styled").GetCell("A1")!;

        // Assert
        Assert.IsNotNull(cell.Style);
        Assert.IsTrue(cell.Style.Font!.Bold);
        Assert.IsTrue(cell.Style.Font.Italic);
        Assert.AreEqual("#FCE4D6", cell.Style.Fill!.ForegroundColor!.RgbHex);
        Assert.AreEqual("thin", cell.Style.Border!.Bottom!.Style);
        Assert.AreEqual(2, cell.Style.NumFmtId);
    }

    #endregion

    #region Bug 5: Dynamic Array Spill on Fast UTF-8 Path

    /// <summary>
    /// 驗證快速路徑中未含動態陣列函式名或大括號之溢出公式（如 =A1:A2*2）仍輸出 cm="1" 與 xl/metadata.xml（Bug 5 正面）。
    /// </summary>
    [TestMethod]
    public void Given_FastPathDynamicSpillFormulaWithoutDynamicFuncName_When_Built_Then_EmitsCm1AndXldaprMetadata()
    {
        // Arrange
        WorkbookBuilder wb = MorionSpreadsheet.Create()
            .AddSheet("S1", ws =>
            {
                ws.Cell("A1", c => c.Number(1));
                ws.Cell("A2", c => c.Number(2));
                ws.Cell("B1", c => c.Formula("A1:A2*2"));
            });

        // Act
        byte[] xlsx = wb.ToBytes();
        XDocument wsXml = ReadZipXmlEntry(xlsx, "xl/worksheets/sheet1.xml");
        bool hasMetadata = ZipContainsEntry(xlsx, "xl/metadata.xml");
        XDocument metaXml = ReadZipXmlEntry(xlsx, "xl/metadata.xml");
        WorkbookReadData read = WorkbookReader.Read(xlsx);

        // Assert
        Assert.IsTrue(hasMetadata);
        StringAssert.Contains(metaXml.ToString(), "XLDAPR");
        XElement b1 = wsXml.Descendants(S + "c").First(c => (string?)c.Attribute("r") == "B1");
        Assert.AreEqual("1", (string?)b1.Attribute("cm"));
        XElement b1F = b1.Element(S + "f")!;
        Assert.AreEqual("array", (string?)b1F.Attribute("t"));
        Assert.AreEqual("B1:B2", (string?)b1F.Attribute("ref"));
        Assert.IsTrue(read.GetSheet("S1").GetCell("B2")!.TryGetDouble(out double spilledVal));
        Assert.AreEqual(4.0, spilledVal, 1e-9);
    }

    /// <summary>
    /// 驗證快速路徑中純量公式（無多格溢出）不輸出多餘之 cm="1" 或 xl/metadata.xml（Bug 5 負面邊界）。
    /// </summary>
    [TestMethod]
    public void Given_FastPathScalarFormulaWithoutSpill_When_Built_Then_DoesNotEmitUnnecessaryDynamicMetadata()
    {
        // Arrange
        WorkbookBuilder wb = MorionSpreadsheet.Create()
            .AddSheet("S1", ws =>
            {
                ws.Cell("A1", c => c.Number(1));
                ws.Cell("A2", c => c.Number(2));
                ws.Cell("B1", c => c.Formula("SUM(A1:A2)"));
            });

        // Act
        byte[] xlsx = wb.ToBytes();
        XDocument wsXml = ReadZipXmlEntry(xlsx, "xl/worksheets/sheet1.xml");
        bool hasMetadata = ZipContainsEntry(xlsx, "xl/metadata.xml");

        // Assert
        Assert.IsFalse(hasMetadata);
        XElement b1 = wsXml.Descendants(S + "c").First(c => (string?)c.Attribute("r") == "B1");
        Assert.IsNull(b1.Attribute("cm"));
    }

    #endregion

    #region Bug 6: Shift <xm:sqref> in x14 CF, DV & Sparklines

    /// <summary>
    /// 驗證插入列與插入欄時，工作表內 x14:sparkline、x14:conditionalFormatting 與 x14:dataValidation 之 xm:sqref 皆同步位移（Bug 6 正面）。
    /// </summary>
    [TestMethod]
    public void Given_WorksheetWithSparklineX14CfAndX14Dv_When_InsertRowAndColumn_Then_ShiftsAllXmSqrefElements()
    {
        // Arrange
        byte[] seed = MorionSpreadsheet.Create()
            .AddSheet("Sheet1", ws =>
            {
                ws.Cell("A2", c => c.Number(1));
                ws.Cell("B2", c => c.Number(2));
                ws.Cell("C2", c => c.Number(3));
                ws.Cell("D2", c => c.Number(4));
                ws.AddSparklineGroup(g => g.Items.Add(new ExcelSparklineItem("A2:D2", "E2")));
                ws.AddExtendedConditionalFormatting("B2:B10", cf => cf.DataBar("4472C4"));
                ws.AddExtendedDataValidation("C2:C10", dv => dv.ListFromRange("=Sheet1!$A$1:$A$3"));
            })
            .ToBytes();

        // Act
        byte[] edited = WorkbookTemplateEditor.Open(seed)
            .InsertRow("Sheet1", 1, 2)
            .InsertColumn("Sheet1", 1, 1)
            .ToBytes();
        XDocument wsXml = ReadZipXmlEntry(edited, "xl/worksheets/sheet1.xml");

        // Assert
        List<string> sqrefs = wsXml.Descendants(Xm + "sqref").Select(e => e.Value).ToList();
        Assert.AreEqual(3, sqrefs.Count);
        CollectionAssert.Contains(sqrefs, "F4");
        CollectionAssert.Contains(sqrefs, "C4:C12");
        CollectionAssert.Contains(sqrefs, "D4:D12");
        XElement sparklineFormula = wsXml.Descendants().First(e => e.Name.LocalName == "sparkline").Element(Xm + "f")!;
        Assert.AreEqual("B4:E4", sparklineFormula.Value);
    }

    /// <summary>
    /// 驗證刪除列使 x14:sparkline、x14:conditionalFormatting 與 x14:dataValidation 之目標區間完全消失時，父節點與空 extLst 皆被乾淨移除（Bug 6 刪除邊界）。
    /// </summary>
    [TestMethod]
    public void Given_WorksheetWithSingleRowX14Ranges_When_DeleteRowRemovesTarget_Then_RemovesParentElementsCleanly()
    {
        // Arrange
        byte[] seed = MorionSpreadsheet.Create()
            .AddSheet("Sheet1", ws =>
            {
                ws.Cell("A2", c => c.Number(10));
                ws.AddSparklineGroup(g => g.Items.Add(new ExcelSparklineItem("A2:A2", "E2")));
                ws.AddExtendedConditionalFormatting("B2", cf => cf.DataBar("4472C4"));
                ws.AddExtendedDataValidation("C2", dv => dv.ListFromRange("=Sheet1!$A$1:$A$1"));
            })
            .ToBytes();

        // Act
        byte[] edited = WorkbookTemplateEditor.Open(seed)
            .DeleteRow("Sheet1", 2, 1)
            .ToBytes();
        XDocument wsXml = ReadZipXmlEntry(edited, "xl/worksheets/sheet1.xml");

        // Assert
        Assert.AreEqual(0, wsXml.Descendants(Xm + "sqref").Count());
        Assert.AreEqual(0, wsXml.Descendants().Count(e => e.Name.LocalName == "sparkline"));
        Assert.AreEqual(0, wsXml.Descendants().Count(e => e.Name.LocalName == "conditionalFormatting"));
        Assert.IsNull(wsXml.Root!.Element(S + "extLst"));
    }

    #endregion

    #region Bug 7: AddSheet Visibility, Print DefinedNames & RelSingleCellTable

    /// <summary>
    /// 驗證 WorkbookTemplateEditor.AddSheet 完整保留隱藏狀態、列印範圍/標題 definedNames（重映 localSheetId）與單格 XML 對應（Bug 7 範本端）。
    /// </summary>
    [TestMethod]
    public void Given_AddSheetWithHiddenStatePrintAreaPrintTitlesAndSingleCellTable_When_Saved_Then_PreservesAllThree()
    {
        // Arrange
        byte[] seed = MorionSpreadsheet.Create()
            .AddSheet("First", ws => ws.Cell("A1", c => c.Text("Base")))
            .ToBytes();

        // Act
        byte[] edited = WorkbookTemplateEditor.Open(seed)
            .AddSheet("Hidden", ws =>
            {
                ws.Visibility(WorksheetVisibility.VeryHidden);
                ws.SetPrintArea("A1:C5");
                ws.SetPrintTitles(repeatRows: "1:1");
                ws.Cell("B2", c => c.Text("Mapped"));
                ws.AddSingleCellTableEntry(e =>
                {
                    e.CellRef = "B2";
                    e.XPath = "/Root/Title";
                    e.UniqueName = "Title";
                    e.MapId = 1;
                });
            })
            .ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);
        WorksheetReadData hiddenSheet = read.GetSheet("Hidden");

        // Assert
        Assert.AreEqual(WorksheetVisibility.VeryHidden, hiddenSheet.Visibility);
        Assert.IsTrue(read.DefinedNames.Any(d =>
            string.Equals(d.Name, "_xlnm.Print_Area", StringComparison.OrdinalIgnoreCase) &&
            d.LocalSheetId == 1 &&
            d.Formula.Contains("Hidden!", StringComparison.Ordinal)));
        Assert.IsTrue(read.DefinedNames.Any(d =>
            string.Equals(d.Name, "_xlnm.Print_Titles", StringComparison.OrdinalIgnoreCase) &&
            d.LocalSheetId == 1));
        Assert.AreEqual(1, hiddenSheet.SingleCellTables.Count);
        Assert.AreEqual("/Root/Title", hiddenSheet.SingleCellTables[0].XPath);
    }

    /// <summary>
    /// 驗證 WorkbookMerger 合併含單格 XML 對應之次要活頁簿時，完整複製 RelSingleCellTable 部件並可供讀取（Bug 7 合併端）。
    /// </summary>
    [TestMethod]
    public void Given_SecondaryWorkbookWithSingleCellTable_When_Merged_Then_PreservesSingleCellTablePart()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .AddSheet("Base", ws => ws.Cell("A1", c => c.Text("Base")))
            .ToBytes();
        byte[] wb2 = MorionSpreadsheet.Create()
            .AddSheet("XmlMapped", ws =>
            {
                ws.Cell("C3", c => c.Text("Val"));
                ws.AddSingleCellTableEntry(e =>
                {
                    e.CellRef = "C3";
                    e.XPath = "/Order/Code";
                    e.UniqueName = "OrderCode";
                    e.MapId = 1;
                });
            })
            .ToBytes();

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        WorkbookReadData read = WorkbookReader.Read(merged);
        WorksheetReadData xmlSheet = read.GetSheet("XmlMapped");

        // Assert
        Assert.AreEqual(1, xmlSheet.SingleCellTables.Count);
        Assert.AreEqual("C3", xmlSheet.SingleCellTables[0].CellRef);
        Assert.AreEqual("/Order/Code", xmlSheet.SingleCellTables[0].XPath);
    }

    #endregion

    #region Bug 8: PivotTable Name Dedup & worksheetSource/@name Remap

    /// <summary>
    /// 驗證 WorkbookTemplateEditor.AddSheet 新增含同名 PivotTable 之工作表時，自動去重 pivotTableDefinition/@name（Bug 8 範本端）。
    /// </summary>
    [TestMethod]
    public void Given_TemplateEditorAddingSheetWithDuplicatePivotTableName_When_Saved_Then_DeduplicatesPivotTableName()
    {
        // Arrange
        byte[] seed = MorionSpreadsheet.Create()
            .AddSheet("Data1", ws =>
            {
                PopulateSimplePivotSource(ws);
                ws.AddPivotTable(pt => pt
                    .Name("PivotTable1")
                    .SourceSheet("Data1", "A1:B3")
                    .TargetCell("D1")
                    .AddRowField("Category")
                    .AddValueField("Amount"));
            })
            .ToBytes();

        // Act
        byte[] edited = WorkbookTemplateEditor.Open(seed)
            .AddSheet("Data2", ws =>
            {
                PopulateSimplePivotSource(ws);
                ws.AddPivotTable(pt => pt
                    .Name("PivotTable1")
                    .SourceSheet("Data2", "A1:B3")
                    .TargetCell("D1")
                    .AddRowField("Category")
                    .AddValueField("Amount"));
            })
            .ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);
        List<string> pivotNames = read.PivotTables.Select(p => p.Name).ToList();

        // Assert
        Assert.AreEqual(2, pivotNames.Count);
        CollectionAssert.AreEquivalent(ExpectedDeduplicatedPivotNames, pivotNames);
    }

    /// <summary>
    /// 驗證合併兩個皆含 Table1 與以 Table1 為來源之 PivotTable 活頁簿時，次要 PivotCache 之 worksheetSource/@name 同步重映為新表格名稱（Bug 8 合併端）。
    /// </summary>
    [TestMethod]
    public void Given_TableBackedPivotTableWithCollidingTableName_When_Merged_Then_RemapsWorksheetSourceNameToRenamedTable()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .AddSheet("Data1", ws =>
            {
                PopulateSimplePivotSource(ws);
                ws.AddExcelTable("Table1", "A1:B3");
            })
            .ToBytes();
        byte[] wb2Raw = MorionSpreadsheet.Create()
            .AddSheet("Data2", ws =>
            {
                PopulateSimplePivotSource(ws);
                ws.AddExcelTable("Table1", "A1:B3");
                ws.AddPivotTable(pt => pt
                    .Name("PivotTable1")
                    .SourceSheet("Data2", "A1:B3")
                    .TargetCell("D1")
                    .AddRowField("Category")
                    .AddValueField("Amount"));
            })
            .ToBytes();

        // Convert wb2's pivotCacheDefinition worksheetSource to table-backed name="Table1".
        byte[] wb2 = PatchZipXmlEntry(wb2Raw, "xl/pivotCache/pivotCacheDefinition1.xml", doc =>
        {
            XElement wsSrc = doc.Descendants().First(e => e.Name.LocalName == "worksheetSource");
            wsSrc.Attribute("ref")?.Remove();
            wsSrc.Attribute("sheet")?.Remove();
            wsSrc.SetAttributeValue("name", "Table1");
        });

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        XDocument cacheDef = ReadZipXmlEntry(merged, "xl/pivotCache/pivotCacheDefinition1.xml");
        XElement mergedWsSrc = cacheDef.Descendants().First(e => e.Name.LocalName == "worksheetSource");

        // Assert
        Assert.AreEqual("Table1_2", (string?)mergedWsSrc.Attribute("name"));
    }

    #endregion

    #region Bug 9: StreamingWorkbookReader Exact Sheet Name Probe

    /// <summary>
    /// 驗證 StreamingWorkbookReader 優先精確比對含尾端空白之合法工作表名稱，不誤因 Trim 拋出 KeyNotFoundException（Bug 9 正面）。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithTrailingSpaceSheetName_When_StreamingReadRows_Then_ResolvesExactSheetName()
    {
        // Arrange
        byte[] seed = MorionSpreadsheet.Create()
            .AddSheet("Sales", ws => ws.Cell("A1", c => c.Text("Hello")))
            .ToBytes();
        byte[] withTrailingSpace = PatchZipXmlEntry(seed, "xl/workbook.xml", doc =>
        {
            XElement sheetEl = doc.Descendants(S + "sheet").First();
            sheetEl.SetAttributeValue("name", "Sales ");
        });

        // Act
        List<SpreadsheetRowData> rows;
        using (StreamingWorkbookReader reader = StreamingWorkbookReader.Open(withTrailingSpace))
        {
            rows = reader.StreamReadRows("Sales ", hasHeaderRow: false).ToList();
        }

        // Assert
        Assert.AreEqual(1, rows.Count);
        Assert.AreEqual("Hello", rows[0].GetString(0));
    }

    /// <summary>
    /// 驗證 StreamingWorkbookReader 精確比對未命中時，仍能回退至 Trim 後工作表名稱（Bug 9 回退正面）。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithStandardSheetName_When_StreamingReadRowsWithPaddedName_Then_FallsBackToTrimmedMatch()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .AddSheet("Sales", ws => ws.Cell("A1", c => c.Text("Item")))
            .ToBytes();
        using StreamingWorkbookReader reader = StreamingWorkbookReader.Open(xlsx);

        // Act
        List<SpreadsheetRowData> rows = reader.StreamReadRows(" Sales ", hasHeaderRow: false).ToList();

        // Assert
        Assert.AreEqual(1, rows.Count);
        Assert.AreEqual("Item", rows[0].GetString(0));
    }

    /// <summary>
    /// 驗證 StreamingWorkbookReader 查無指定工作表時拋出 KeyNotFoundException（Bug 9 反面邊界）。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithStandardSheetName_When_StreamingReadRowsWithMissingName_Then_ThrowsKeyNotFoundException()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .AddSheet("Sales", ws => ws.Cell("A1", c => c.Text("Item")))
            .ToBytes();
        using StreamingWorkbookReader reader = StreamingWorkbookReader.Open(xlsx);

        // Act
        Action act = () => reader.StreamReadRows("DoesNotExist", hasHeaderRow: false);

        // Assert
        Assert.ThrowsException<KeyNotFoundException>(act);
    }

    #endregion

    #region Bug 10: SanitizeSheetName Invalid XML 1.0 Control Char Stripping

    /// <summary>
    /// 驗證工作表名稱含非法 XML 1.0 控制字元時，Rich 建置路徑會先剔除控制字元而不拋出 XmlWriter ArgumentException（Bug 10 建置正面）。
    /// </summary>
    [TestMethod]
    public void Given_SheetNameWithInvalidXmlControlChar_When_BuildingRichWorkbook_Then_StripsControlCharsAndSucceeds()
    {
        // Arrange
        WorkbookBuilder wb = MorionSpreadsheet.Create()
            .AddSheet("Sales\x01", ws =>
            {
                ws.Cell("A1", c => c.Text("Value"));
                ws.AddComment("A1", "Rich path comment", "Author");
            });

        // Act
        byte[] built = wb.ToBytes();
        WorkbookReadData readBuilt = WorkbookReader.Read(built);

        // Assert
        Assert.AreEqual("Sales", readBuilt.Sheets[0].Name);
    }

    /// <summary>
    /// 驗證範本編輯器重新命名工作表且新名稱含非法 XML 1.0 控制字元時，會剔除控制字元並正常儲存（Bug 10 重新命名正面）。
    /// </summary>
    [TestMethod]
    public void Given_SheetNameWithInvalidXmlControlChar_When_RenamingSheetInTemplateEditor_Then_StripsControlCharsAndSucceeds()
    {
        // Arrange
        byte[] seed = MorionSpreadsheet.Create()
            .AddSheet("Sales", ws => ws.Cell("A1", c => c.Text("Value")))
            .ToBytes();

        // Act
        byte[] renamed = WorkbookTemplateEditor.Open(seed)
            .RenameSheet("Sales", "Report\x02Name")
            .ToBytes();
        WorkbookReadData readRenamed = WorkbookReader.Read(renamed);

        // Assert
        Assert.AreEqual("ReportName", readRenamed.Sheets[0].Name);
    }

    /// <summary>
    /// 驗證工作表名稱僅由非法 XML 1.0 控制字元組成時，剔除後安全回退至預設工作表名稱（Bug 10 反面邊界）。
    /// </summary>
    [TestMethod]
    public void Given_SheetNameContainingOnlyInvalidXmlControlChars_When_BuildingWorkbook_Then_FallsBackToDefaultSheetName()
    {
        // Arrange
        WorkbookBuilder wb = MorionSpreadsheet.Create()
            .AddSheet("\x01\x02\x0B", ws => ws.Cell("A1", c => c.Number(42)));

        // Act
        byte[] xlsx = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(xlsx);

        // Assert
        Assert.AreEqual("Sheet1", read.Sheets[0].Name);
    }

    #endregion

    private static byte[] BuildWorkbookWithSpb(string sheetName, string label, string spbValue)
    {
        return MorionSpreadsheet.Create()
            .WithRichData(rd =>
            {
                int spbStruct = rd.AddSupportingPropertyBagStructure(
                    new ExcelSupportingPropertyBagKeyDefinition("Tag", ExcelSupportingPropertyBagValueType.String));
                int spbIdx = rd.AddSupportingPropertyBag(spbStruct, spbValue);
                int rvStruct = rd.AddStructure("_local",
                    new ExcelRichValueKeyDefinition("Title", ExcelRichValueKeyType.String),
                    new ExcelRichValueKeyDefinition("_spb", ExcelRichValueKeyType.SupportingPropertyBagRef));
                rd.AddRecord(rvStruct, [label, spbIdx.ToString(CultureInfo.InvariantCulture)], label);
            })
            .AddSheet(sheetName, ws => ws.Cell("A1", c => c.Text(label).WithRichValue(1)))
            .ToBytes();
    }

    private static void PopulateSimplePivotSource(WorksheetBuilder ws)
    {
        ws.Cell("A1", c => c.Text("Category"));
        ws.Cell("B1", c => c.Text("Amount"));
        ws.Cell("A2", c => c.Text("East"));
        ws.Cell("B2", c => c.Number(100));
        ws.Cell("A3", c => c.Text("West"));
        ws.Cell("B3", c => c.Number(200));
    }

    private static byte[] InjectInternalWebImageMedia(byte[] xlsxBytes, string mediaPartPath, byte[] pngBytes)
    {
        using var inMs = new MemoryStream(xlsxBytes, writable: false);
        using var outMs = new MemoryStream();
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                string norm = entry.FullName.Replace('\\', '/');
                ZipArchiveEntry destEntry = outZip.CreateEntry(norm);
                using Stream srcStream = entry.Open();
                using Stream dstStream = destEntry.Open();

                if (string.Equals(norm, "xl/richData/_rels/rdRichValueWebImage.xml.rels", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument relsDoc = XDocument.Load(srcStream);
                    XElement? blipRel = relsDoc.Descendants().LastOrDefault(e => e.Name.LocalName == "Relationship");
                    if (blipRel is not null)
                    {
                        blipRel.SetAttributeValue("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image");
                        blipRel.SetAttributeValue("Target", "../media/" + Path.GetFileName(mediaPartPath));
                        blipRel.Attribute("TargetMode")?.Remove();
                    }
                    relsDoc.Save(dstStream);
                }
                else if (string.Equals(norm, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument ctDoc = XDocument.Load(srcStream);
                    bool hasPngDefault = ctDoc.Root!.Elements().Any(e =>
                        e.Name.LocalName == "Default" &&
                        string.Equals((string?)e.Attribute("Extension"), "png", StringComparison.OrdinalIgnoreCase));
                    if (!hasPngDefault)
                    {
                        ctDoc.Root.AddFirst(new XElement(ctDoc.Root.Name.Namespace + "Default",
                            new XAttribute("Extension", "png"),
                            new XAttribute("ContentType", "image/png")));
                    }
                    ctDoc.Save(dstStream);
                }
                else
                {
                    srcStream.CopyTo(dstStream);
                }
            }

            ZipArchiveEntry mediaEntry = outZip.CreateEntry(mediaPartPath);
            using Stream mediaStream = mediaEntry.Open();
            mediaStream.Write(pngBytes, 0, pngBytes.Length);
        }

        return outMs.ToArray();
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> patch)
    {
        using var inMs = new MemoryStream(zipBytes, writable: false);
        using var outMs = new MemoryStream();
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                string norm = entry.FullName.Replace('\\', '/');
                ZipArchiveEntry dest = outZip.CreateEntry(norm);
                using Stream src = entry.Open();
                using Stream dst = dest.Open();
                if (string.Equals(norm, entryPath, StringComparison.OrdinalIgnoreCase))
                {
                    XDocument doc = XDocument.Load(src);
                    patch(doc);
                    doc.Save(dst);
                }
                else
                {
                    src.CopyTo(dst);
                }
            }
        }

        return outMs.ToArray();
    }

    private static XDocument ReadZipXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = archive.Entries.First(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }

    private static bool ZipContainsEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        return archive.Entries.Any(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
    }
}
