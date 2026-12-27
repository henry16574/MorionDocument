# 版本更新日誌（Changelog）

[English](CHANGELOG.md) | **繁體中文**

本文件記錄 **Morion Document** 各正式發行版本的新增套件、核心架構升級與相容性變更。

## `v1.0.0`（2026-12-27）— 初始正式版（GA）

`v1.0.0` 為 **Morion Document** 生態系首次正式版發佈，採用 **十套件模組化純託管 `.NET 10` NativeAOT 架構**（純託管 Release DLL 總計 **7.35 MB** / `7,529.5 KB` / `7,710,208 bytes`，`544` 個 `.cs` 檔、`34` 個命名空間、`988` 個公開型別、`9,439` 個公開成員），全數強制啟用 `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>`、`<IsAotCompatible>true</IsAotCompatible>`、`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`，**`9 / 10` 個套件維持嚴格 `0` 外部 NuGet 相依**。

### 0. 十套件模組化架構、獨立公開門面與體積縮減
- **嚴格無環分層（PDF／Graphics／Markdown.Core 零 OOXML）**：涵蓋 `Morion.Document.Core`（`350.5 KB`、0 相依）、`Morion.Document.OoxmlCommon`（`462.5 KB`、`Core`）、`Morion.Document.Wordprocessing`（`862.5 KB`、`Core`+`OoxmlCommon`）、`Morion.Document.Presentation`（`1,190.5 KB`、`Core`+`OoxmlCommon`）、`Morion.Document.Spreadsheet`（`1,879.5 KB`、`Core`+`OoxmlCommon`）、`Morion.Document.Pdf`（`1,549.0 KB`、**僅 `Core`**）、`Morion.Document` 傘狀套件（`272.0 KB`、引用上述全部 6 套件）、`Morion.Document.Graphics`（`63.5 KB`、**僅 `Pdf`** + `Morion.Graphics 1.1.0`）、**`Morion.Document.Markdown.Core`**（`565.0 KB`、**0 相依**，CommonMark 0.31 / GFM / 13 家族 Mermaid SVG）與 `Morion.Document.Markdown`（`334.5 KB`、`Morion.Document` + `Markdown.Core`、**`0` 外部相依**）。
- **獨立公開門面與部署體積**：統一靜態入口 `MorionWord`、`MorionPresentation`、`MorionSpreadsheet`、`MorionPdf` 與 `MorionMarkdown`。純 PDF（`Core`+`Pdf`）= **`1,899.5 KB`（約 `1.86 MB`）**；僅 Word = **`1,675.5 KB`（約 `1.64 MB`）**；僅 PPT = **`2,003.5 KB`（約 `1.96 MB`）**；僅 Excel = **`2,692.5 KB`（約 `2.63 MB`）**；`Markdown.Core` = **`565.0 KB`**（NativeAOT `2.49 MB`）；全部 10 套件整合 = **`7,529.5 KB`（`7.35 MB`）**。
- **保留命名空間與 C# 14 `extension(...)` 相容性橋接**：完整保留所有 `Morion.Document.*` 命名空間；透過 `OoxmlThemePackageExtensions`（`OoxmlTheme`：`Load`、`LoadFromOfficeFile`、`ToThmxBytes`、`SaveThmx`、`ToThemeXml` + 公開 `EnsureRegistered()`）、`PresentationSlideInspector`（`OoxmlPackageInspector.InspectPresentationSlides`）與 `PdfWordTableExtensions`（`WordTableBuilder` → 純 `PdfTableBuilder` / `AddFlowTable` / `FlowTable`，並繼承主題 `WordTablePreset`），在零向上耦合前提下維持 100% 原始碼相容。

### 1. 全離線非巨集 OOXML 引擎與 Read ≡ Write 對等（Open XML SDK 3.5.1 稽核）
- **PresentationML（`16 / 16` = `100.0%` PPT 專屬 Part 讀寫全齊、`0` 存根）**：完整覆蓋全部 16 個簡報專屬 `OpenXmlPart`（全簡報可達 Part 達 `38 / 53` `71.7%` 寫入／`37 / 53` `69.8%` 讀取），新增結構化 `PresentationReader`（`MorionDocument.ReadPresentation`）與統一 `slide → slideLayout → slideMaster` 佔位符繼承解析器，支援全部 `187` 種 `prstGeom` + `a:custGeom`、遞迴 `<p:grpSp>` 群組、`p14`/`p15`/`p159:morph` 切換、`p:timing` 動畫、`MediaDataPart`、`SlideSyncDataPart`、`p:photoAlbum`、`p:tagLst`、`p188` 現代註解、`HandoutMasterPart` 與真實 `TableStylesPart`。
- **WordprocessingML（`41 / 58` 寫入／`38 / 58` 讀取、`92.2%` `w:*` 讀寫對等）**：核心 `w:*` 讀寫對等達 `261 / 283`，`wp:*`（`19/19`）與封面屬性 `cppr:*`（`7/7`）皆達 `100%`，完整涵蓋 8 類 `w:sdt` 內容控制項與 `CustomXmlPart`、現代執行緒註解（`w15`/`w16cex`/`people`）、ECMA-376 Part 2 §14.2.7 反向 GUID XOR 混淆字型 `WordFontObfuscator`（`FontPart`）、`GlossaryDocumentPart`、`DocumentTasksPart`、`WebSettingsPart`、`StylesWithEffectsPart`、`MailMergeRecipientDataPart`、`w:altChunk`、書目 `b:Sources`、原生追蹤修訂（`w:ins`/`w:del`、7 種 `*PrChange`、`MoveFrom`/`MoveTo`）與零反射 Mustache `TemplateDataModel`。
- **SpreadsheetML（`53 / 83` 寫入／`46 / 83` 讀取、`85.9%` `x:*` 讀寫對等）**：核心 `x:*` 讀寫對等達 `176 / 205`、`xdr:*` 達 `97.2%`（`35/36`），支援 `7+1` 個 `RdRichValue*` 富資料型別 Part（`71.4%` `xlrd*`）、`x14:sparklineGroups` 走勢圖、切片器、時間軸、進階樞紐分析表與 PivotCharts（`c:pivotSource`）、`ChartsheetPart`、`xl/metadata.xml`（`XLDAPR` + `XLRICHVALUE`）與 `_xlfn.`/`_xlws.`/`_xlpm.` 相容前綴、`NamedSheetViewsPart`、`CustomXmlMappingsPart`、`SingleCellTablePart`、`WorksheetSortMapPart`、`VolatileDependenciesPart`、`ExternalWorkbookPart`、`ConnectionsPart` 與 `QueryTablePart`。
- **共用圖表引擎 V3、跨三格式 SmartArt 與無損基礎設施**：共用圖表 `c:*` 聯集 `152` 標籤（**`85.9%` 讀寫對等**），新增 9 種 3D／曲面／複合圓餅圖、`ExtendedChartPart`（`cx:*`：瀑布／矩陣圖／旭日圖／直方圖／盒鬚圖／漏斗圖）、`ChartStylePart`（`cs:*`）／`ChartColorStylePart`／`ChartDrawingPart`（`cdr:*`）與內嵌 `.xlsx` 資料；5-Part SmartArt（`dgm:*` + `dsp:*`，5 種版面）全面接通 **Word + Excel + PowerPoint**（`SmartArtXmlCodec`）；導入位元組與時間戳無損保留 `TemplatePackage`、`OoxmlCustomPropertiesCodec`、零配置 SHA-512 `OoxmlProtectionCrypto` 與 `OoxmlThumbnailCodec`。

### 2. Excel 365 525 函式 AST 求值器與低記憶體正向串流
- **525 函式公式引擎與型錄**：`SpreadsheetFormulaParser` 與 `SpreadsheetFormulaCatalog`（`12` 大分類共 `525` 個 Excel 365 函式，完整涵蓋 `LAMBDA`、`LET`、`MAP`、`REDUCE`、`SCAN`、`XLOOKUP`、`FILTER`、`SORTBY`、`UNIQUE`、`GROUPBY`、`PIVOTBY`），並與 `SpreadsheetFormulaEvaluator` 保持 100% 雙向對等。
- **零 ZIP 記憶體求值與企業級 A1 工具**：`SpreadsheetFormulaEvaluator.EvaluateAllFormulas` 免解壓縮直接完成跨工作表連鎖求值；搭配 `A1CellAddress`、`A1Range`、`A1FormulaReferenceRewriter`、自動填滿與過期 `calcChain.xml` 自動清理。
- **五萬列以上正向串流**：`StreamingWorkbookWriter` 與 `StreamingWorkbookReader` 直寫／直讀 `XmlWriter`/`XmlReader` 並採無裝箱 `StreamingCellValue` 與強型別列轉換委派（零 `XDocument` DOM 膨脹）。

### 3. 可組合 PDF 1.7 / 2.0 引擎、HTML5 → PDF 與企業合規
- **可組合容器排版與純託管 HTML5 → PDF**：QuestPDF 風格 `Compose`（`Column`、`Row`、`Grid`、`LayoutTable`、`MultiColumn`、`Layers`、`Inlined`、`Decoration`、`Canvas`、`QrCode`、`Barcode`、支援漸層與陰影濾鏡之純向量 `Svg`、`OptionalLayer` OCG）與零無頭瀏覽器相依之 `ConvertHtmlToPdf`。
- **排版、合規、簽章與真密文**：TTF / OTF CFF 字型子集內嵌與 `GSUB`/`GPOS`/BiDi 塑形；全世代 PDF/A（`1b`–`4e`）、PDF/UA-1/2、Factur-X / ZUGFeRD、ISO 32000-1 Annex F 線性化與 `AuditPdfConformance`；純 BCL X.509/CMS RSA 與 ECDSA PAdES（`B-B`..`B-LTA`、`/DSS`、`/VRI`、`/DocTimeStamp`）；實體剝離底層文字串流之 `ApplyPdfRedactions`；可插拔 `IPdfOcrEngine`（`3 Tr` 可搜尋 PDF）；防 XXE 之 XFA 檢視／填充／平面化。
- **雙向轉檔與 C# 程式碼反編譯**：支援高還原 PDF ⇄ DOCX / PPTX / XLSX 雙向轉檔，以及透過 `MorionDocument.ConvertToCSharp` 將既有 OOXML 或 PDF 反編譯為可直接編譯之 Fluent C# 類別。

### 4. 模組化伴隨橋接套件（`Morion.Document.Graphics` 與 `Morion.Document.Markdown`）
- **`Morion.Document.Graphics`（`63.5 KB`、`unsafe = false`）**：由 `Morion.Graphics 1.1.0` 驅動之零 Skia 可抽換影像編解碼／濾鏡、SVG 與 PDF 頁面光柵化橋接（**僅相依 `Morion.Document.Pdf`** — 零 OOXML），透過編譯期 `Morion.Graphics.SourceGen` + 不覆寫自訂實作之 `RegisterIfUnset()` 自動註冊，並提供 `PdfGraphics`（`ToPngAsync`、`ToJpegAsync`、`RasterizePagesAsync`、`ComparePagesAsync`）與紅綠像素差異熱力圖。
- **`Morion.Document.Markdown.Core`（`565.0 KB`、`0` 相依、`unsafe = false`）**：純 BCL 獨立 CommonMark 0.31、GFM、13 家族 Mermaid 向量 SVG、程式碼區塊、行內色碼膠囊與防 XSS HTML5 引擎（`MorionMarkdown` 入口）。
- **`Morion.Document.Markdown`（`334.5 KB`、`0` 外部相依、`unsafe = false`）**：雙向 NativeAOT 橋接（`Morion.Document.Markdown.Core` ⇄ `Morion.Document`），支援 CommonMark / GFM / LaTeX 數學 / 13 家族 Mermaid 向量 SVG ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C#。

### 5. 安全政策、獨立工作區拆分與驗收閘門
- **巨集拒斥與 XML 安全防線**：嚴格拒斥全部 11 種含巨集與舊版二進位格式（`.docm`、`.dotm`、`.xlsm`、`.xltm`、`.xlam`、`.pptm`、`.potm`、`.ppam`、`.ppsm`、`.sldm`、`.xlsb`）及 VBA／ActiveX Part（拋出 `NotSupportedException`），並於所有 XML／SVG／XFA 解析器強制啟用 `DtdProcessing.Prohibit` 與 `XmlResolver = null`。
- **純淨跨平台工作區拆分**：扁平化獨立無頭引擎目錄結構（`src/`、`tests/`、`benchmarks/`、`docs/`、`scripts/`）；GUI 編輯器函式庫（`Morion.DocumentEditor.*`）與桌面應用程式（`Morion.Office.*`）已獨立拆分至兄弟工作區 `Morion Office`。
- **全綠實證驗收**：**9 組** MSTest **`1,660 / 1,660` 全數通過**（Document `1,399` + Graphics `61` + Markdown `66` + Markdown.Core `106` + Pdf.Standalone `7` + Spreadsheet.Standalone `5` + Wordprocessing.Standalone `6` + Presentation.Standalone `5` + Graphics.Standalone `5`；`0` 警告、`0` 失敗、`0` 跳過）、**5 / 5** 獨立套件 `PublishAot=true` 冒煙測試通過（`Pdf`、`Spreadsheet`、`Word`、`Presentation`、`Markdown.Core`；`0` `IL2xxx`/`IL3xxx`）、**`86 / 86`** `--verify`、**`24 / 24`** `--fidelity`（`57 / 57` 組公開標準向量）、`Office2021`/`Microsoft365` `OpenXmlValidator` **`0` Schema 錯誤**，以及 Release 建置與 `Pack-And-Test.ps1`（全 10 套件 `.nupkg`/`.snupkg`）**`0` 警告**。
