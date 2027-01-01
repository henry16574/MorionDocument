# 版本更新日誌（Changelog）

[English](CHANGELOG.md) | **繁體中文**

本文件記錄 **Morion Document** 各正式發行版本的新增套件、核心架構升級與相容性變更。

## `v1.2.0`（2027-01-02）— NativeAOT 與分析器護欄加固、語意化模組重構、OOXML 效能最佳化與 100% 公開型別測試覆蓋

`v1.2.0` 強化全部 **10 個模組化純託管 `.NET 10` NativeAOT 套件** 之編譯期護欄、執行期安全邊界、OOXML 效能與自動化測試覆蓋：

- **建置與分析器護欄**：於 `.editorconfig`、`Directory.Build.props`、`Directory.Build.targets` 與 `Morion.Document.csproj` 強制啟用 NativeAOT 裁切切換開關、`sealed` 型別（`CA1852`）與 `ConfigureAwait` 分析器規則。
- **Core、PDF、Graphics 與 Markdown 加固**：新增 `DocumentNumericGuard` 有限數值守衛、強化 XML 安全限制、導入 `PdfPixelDiffEngine` SIMD 差異比較、改善 PDF tokenizer 與憑證撤銷驗證，並將舊有階段命名檔案整理為語意化模組名稱。
- **OOXML 效能與語意化模組**：最佳化 Word 合併、模板繫結、C# 匯出與試算表公式引擎，並將附屬組件與排版模組重命名為語意化結構。
- **測試覆蓋**：擴充 `sealed` MSTest 測試套件至 100% 公開型別覆蓋，補齊雙側驗證與熱路徑零配置斷言。

## `v1.1.0`（2026-12-31）— 記憶體大幅最佳化、`Morion.Graphics 1.1.1` 同步與三輪深度稽核

`v1.1.0` 為向後相容之維護、記憶體效率、安全加固與正確性發行版本，涵蓋全部 **10 個模組化純託管 `.NET 10` NativeAOT 套件**（純託管 Release DLL 總計 **7.58 MB** / `7,767.0 KB` / `7,953,408 bytes`，`566` 個 `.cs` 檔、`34` 個命名空間、`988` 個公開型別、`9,444` 個公開成員），維持 `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>`、`<IsAotCompatible>true</IsAotCompatible>`、`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`，以及 **`9 / 10` 個套件嚴格 `0` 外部 NuGet 相依**。

### 1. 記憶體與配置大幅最佳化（`PDF`、`Graphics`、`Word`）
- **PDF 排版與寫入器**：導入精簡附加模型、單行純文字快路徑與池化 Latin-1／壓縮串流緩衝，顯著降低堆積配置 —— `Pdf_Report_500Rows` **`12.57 MB → 2.23 MB`（`-82.3%`）**、`Pdf_Invoice_1Page` **`814.9 KB → 228.1 KB`（`-72.0%`）**、`PDF Invoice × 400` 批次 **`329.8 MB → 96.6 MB`（1T）／`319.0 MB → 90.5 MB`（16T）**。
- **`GraphicsRenderWorkspacePool` 與新增釋放 API**：以 `System.Threading.Lock` 保護之 `BoundedWorkspacePool` 取代無上限 `[ThreadStatic]` 緩衝（含版本化租約 Handle 與 `IsFaulted` 棄置），並新增公開方法 **`PdfGraphics.ReleasePooledWorkspaces()`**。
- **Core 與 Word 精簡讀取模型**：於 `DocumentColor` 加入 64 槽無鎖 `#RRGGBB` 正規化快取，並實作位元封裝之 `WordReadRun` / `WordReadParagraph`。

### 2. `Morion.Graphics 1.1.1` 升級與打包組態衛生
- **生態系版本同步（`1.1.0 → 1.1.1`）**：全面更新 `Directory.Packages.props`、套件 README、根目錄 README 與 `docs/` 內所有 `Morion.Graphics` 參考至 **`1.1.1`**。
- **預設 `PackageReference` + 條件式本機原始碼切換**：`Morion.Document.Graphics` 與相關測試專案改為預設引用 `<PackageReference Include="Morion.Graphics" />`（`1.1.1`），僅於傳入 `-p:UseLocalMorionGraphics=true` 時切換至兄弟原始碼專案。
- **根治方案層級 Release 組態傳遞**：於 `Directory.Build.props` 加入 `<ShouldUnsetParentConfigurationAndPlatform Condition="'$(ShouldUnsetParentConfigurationAndPlatform)' == ''">false</ShouldUnsetParentConfigurationAndPlatform>`，確保 `dotnet build MorionDocument.sln -c Release` 正確以 `Release` 組態編譯外部 `ProjectReference`（避免退回 `Debug`）。

### 3. 三輪輪換視角深度稽核（全 10 套件累計修正 `350+` 處已確認隱藏缺陷）
- **安全防線加固**：修補 CMS 分離式 `eContent` 簽章偽造與不可信 `SigningTimeUtc` 撤銷回溯繞過（PAdES）；修正 ZipSlip 尾斜線繞過與 `FlateBomb` 吞例外問題；封鎖 Windows `.docm.` 尾點與 Excel 4.0 XLM `xl/macrosheets/` 巨集繞過；補齊 SVG `<pattern>` 與 CSS `@media` 遞迴深度上限；強化 Markdown URL XSS 白名單與單引號工作表名 `"` 危險公式封鎖繞過。
- **Core、PDF、HTML5、BiDi、PDF/UA、AcroForm、XFA 與真密文**：修正 `0x7F` DEL 無窮迴圈／OOM、`RenderFlowTable` 無窮迴圈、`/GoTo` 連結誤拒多簽／B-LTA、`IsDryRun` 污染、`BlockDecoration` 逐頁 `After` 預留、`PdfObjectSerializer` `< 0.0005` 小數歸零、SVG 巢狀 `<tspan>` 與 `<style>` CSS 層疊、CSS 後代回溯與覆蓋、阿拉伯數字 BiDi 方向，並新增 **`PdfLayoutTextRun.OriginXPt`**。
- **OOXML（`OoxmlCommon`、`Wordprocessing`、`Spreadsheet`、`Presentation`、`Morion.Document`）**：修正 `PooledUtf8XmlWriter` 擴容回捲損毀、`WordTrackChangesService` 保留 `instrText`/非文字 run 與 `w14:paraId` 去重、多列模板迴圈深度感知、`WorkbookMerger.RichData` SPB／陣列／樣式合併與結構化表格 `[1]` 誤改、**`FormulaEvaluationOptions.Use1904DateSystem`** 傳遞與 `*IF/*IFS`/`FORECAST.ETS`/`TEXT`/`GETPIVOTDATA`/`BESSELK`/`A1FormulaReferenceRewriter` 修正，以及 PPTX `AddSlide`/`DuplicateSlide` SmartArt/圖表/現代註解 GUID、佔位符繼承、WCAG 漸層對比與控制字元一致性。
- **Markdown 與 Mermaid（`Markdown.Core` & `Markdown`）**：將 $O(N^2)$ 強調／數學／括號掃描與遞迴圖／心智圖排版重構為線性／迭代演算法；修正無空白與撇號 Mermaid 流程圖邊、雙欄 PDF 閱讀順序、XXE 安全 Flat OPC 偵測與 `AssetsDirectoryName` 路徑跳脫。

### 4. 全綠實證驗收（`v1.1.0`）
- **9 組** MSTest **`2,279 / 2,279` 全數通過**（Document `1,459` + Markdown.Core `168` + Presentation.Standalone `167` + Pdf.Standalone `163` + Graphics `98` [含 4 層跨 ISA 降級矩陣] + Markdown `90` + Spreadsheet.Standalone `72` + Wordprocessing.Standalone `57` + Graphics.Standalone `5`；較 `v1.0.0` 新增 **`+619`** 項回歸測試，`0` 警告、`0` 失敗、`0` 跳過）。
- **`86 / 86`** `--verify`、**`24 / 24`** `--fidelity`（`18/18` 對等／PSNR／SSIM + `6/6` 公開標準套件、`12/12` `OpenXmlValidator` `schemaErrors=0`）、實機 `win-x64` `PublishAot=true` 冒煙測試通過（`0` `IL2xxx`/`IL3xxx`），並完成 `Pack-And-Test.ps1` 全 10 個 `1.1.0` `.nupkg`/`.snupkg` 打包驗證。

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
