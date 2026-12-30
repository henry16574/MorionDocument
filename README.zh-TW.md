<p align="center">
  <img src="docs/assets/morion_document_banner.png" alt="Morion Document 橫幅" width="100%" />
</p>

<p align="center">
  <a href="README.md">English</a> | <strong>繁體中文</strong> | <a href="CHANGELOG.zh-TW.md">版本更新日誌 (v1.1.0)</a> | <a href="BENCHMARKS.zh-TW.md">完整效能基準 (Markdown)</a> | <a href="https://henry16574.github.io/MorionDocument/">互動式說明網頁</a> | <a href="https://henry16574.github.io/MorionDocument/tutorials.html">教學與遷移指南</a> | <a href="https://henry16574.github.io/MorionDocument/benchmarks.html">互動式基準網頁</a> | <a href="https://henry16574.github.io/MorionDocument/api.html">API 參考文件</a> | <a href="docs/ooxml-sdk-coverage-audit.md">OOXML SDK 覆蓋率稽核</a>
</p>

<p align="center">
  <a href="https://www.nuget.org/packages/Morion.Document"><img alt="NuGet 版本" src="https://flat.badgen.net/nuget/v/Morion.Document?color=004880&label=NuGet&icon=nuget" /></a>
  <img alt=".NET 10" src="https://flat.badgen.net/badge/.NET/10.0/512BD4" />
  <img alt="NativeAOT" src="https://flat.badgen.net/badge/NativeAOT/%E7%9B%B8%E5%AE%B9/059669" />
  <img alt="零 Unsafe" src="https://flat.badgen.net/badge/unsafe/0%20%E5%8D%80%E5%A1%8A/2DD4BF" />
  <img alt="零外部相依 9/10 套件" src="https://flat.badgen.net/badge/%E9%9B%B6%E5%A4%96%E9%83%A8%E7%9B%B8%E4%BE%9D/9%2F10%20%E5%A5%97%E4%BB%B6/16A34A" />
  <img alt="測試 2,279 通過" src="https://flat.badgen.net/badge/%E6%B8%AC%E8%A9%A6/2%2C279%20%E9%80%9A%E9%81%8E/34D399" />
  <a href="LICENSE"><img alt="MITNC-1.0 授權" src="https://flat.badgen.net/badge/license/MITNC-1.0/047857" /></a>
  <img alt="Gemini Neon" src="https://img.shields.io/badge/Built%20with-Gemini%20Neon-8E75B2?style=flat-square&logo=googlegemini&logoColor=white" />
  <a href="https://ko-fi.com/morionl"><img alt="Support .Morion. ❤️" src="https://img.shields.io/badge/Support%20.Morion.%20%E2%9D%A4%EF%B8%8F-FF5E5B?style=flat-square&logo=ko-fi&logoColor=white" /></a>
</p>

# Morion Document

**Morion Document**（`Morion.Document` NuGet 生態系）是一套獨立、零 `unsafe`、純 **.NET 10 NativeAOT** 之 Office Open XML（`.docx`、`.dotx`、`.xml`、`.xlsx`、`.xltx`、`.pptx`、`.potx`、`.ppsx`、`.sldx`、`.thmx`）、ISO PDF 1.7 / 2.0 與 CommonMark / GFM / Mermaid 統一文件引擎，採用 **十套件模組化架構**（**`9 / 10` 個套件零外部 NuGet 相依**，含 `Morion.Document.Markdown.Core` 與 `Morion.Document.Markdown`），並提供可抽換零 Skia `Morion.Graphics` 光柵化橋接（`Morion.Document.Graphics`，僅相依 `Morion.Document.Pdf` — 零 OOXML）。

全部 10 個正式發行函式庫皆強制啟用 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`、`<IsAotCompatible>true</IsAotCompatible>`、`<EnableTrimAnalyzer>true</EnableTrimAnalyzer>` 與 `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>` — 100% 純託管 C#，無需附帶任何原生執行期動態庫。

> [!NOTE]
> **已於 Windows（`win-x64`、`.NET 10.0.16`）實測驗證；核心函式庫完全建構於跨平台可攜之 `net10.0` BCL，零原生作業系統相依。** 點陣像素解碼／編碼、縮放、藝術影像濾鏡與 PDF 頁面光柵化完全隔離於 `Morion.Document.Graphics`（預設對接 `Morion.Graphics 1.1.1`，於編譯期透過 `Morion.Graphics.SourceGen` + 不覆寫既有實作之 `RegisterIfUnset()` 自動註冊；可設 `<MorionAutoRegister>false</MorionAutoRegister>` 關閉，或隨時以 `MorionDocumentGraphicsBootstrap.Register(...)` 抽換）。若未安裝 `Morion.Document.Graphics`（且未手動註冊 `DocumentGraphicsRegistry`）即呼叫點陣操作，將明確拋出 `NotSupportedException`。

---

## `v1.1.0` 核心亮點與版本摘要

`v1.1.0` 為 **Morion Document** 向後相容之維護、記憶體最佳化、安全加固與正確性發行版本，涵蓋全部 **10 個模組化純託管 NuGet 套件**（完整保留既有 `Morion.Document.*` 命名空間；明細請見 **[CHANGELOG.zh-TW.md](CHANGELOG.zh-TW.md)** 與 **[OOXML SDK 3.5.1 覆蓋率稽核報告](docs/ooxml-sdk-coverage-audit.md)**）：

- **記憶體大幅最佳化、`Morion.Graphics 1.1.1` 同步與三輪深度稽核**：PDF 配置大幅下降最高 **`-82.3%`**（`Pdf_Report_500Rows` `12.57 MB → 2.23 MB`、`Pdf_Invoice_1Page` `814.9 KB → 228.1 KB`）；`GraphicsRenderWorkspacePool` 改為 `System.Threading.Lock` 有界池並新增 `PdfGraphics.ReleasePooledWorkspaces()`；全面升級至 **`Morion.Graphics 1.1.1`**（預設 `PackageReference` + 條件式 `-p:UseLocalMorionGraphics=true` 與 `Directory.Build.props` Release 組態傳遞修正），並完成三輪輪換視角稽核修正 **`350+` 處隱藏缺陷**（`2,279 / 2,279` 測試全數通過）。

- **全離線非巨集 OOXML SDK 3.5.1 對齊**：PresentationML PPT 專屬 `OpenXmlPart` 達 **`16 / 16`（`100.0%`）讀寫全齊、`0` 存根**並新增 `PresentationReader`（`MorionDocument.ReadPresentation`）；WordprocessingML 達 `41 / 58` 寫入／`38 / 58` 讀取（**`92.2%` `w:*` 讀寫對等**）；SpreadsheetML 達 `53 / 83` 寫入／`46 / 83` 讀取（**`85.9%` `x:*` 讀寫對等**）並支援 `7+1` 個 `RdRichValue*` Part；SmartArt（`dgm:*`/`dsp:*`）與擴充圖表（`cx:*` 及 3D／曲面／複合圓餅／PivotCharts）全面接通 Word、Excel、PowerPoint，搭配 `OoxmlCustomPropertiesCodec`、`OoxmlProtectionCrypto`、`OoxmlThumbnailCodec`、無損 `TemplatePackage` 與 `Office2021`/`Microsoft365` `OpenXmlValidator` **`0` Schema 錯誤**。
- **525 函式 Excel 365 AST 引擎與五萬列正向串流**：離線支援 12 大分類（`LAMBDA`、`LET`、`MAP`、`REDUCE`、`SCAN`、`XLOOKUP`、`FILTER`、`SORTBY`、`UNIQUE`、`GROUPBY`、`PIVOTBY`）、`_xlfn.`/`_xlws.`/`_xlpm.` 與 `xl/metadata.xml`（`XLDAPR` + `XLRICHVALUE`）相容輸出、零 ZIP 跨表求值及 `StreamingWorkbookWriter` / `StreamingWorkbookReader`。
- **可組合 PDF 1.7 / 2.0 引擎與企業合規**：QuestPDF 風格 `Compose` 排版、純託管 HTML5 + CSS3 → PDF、TTF/OTF CFF 字型子集與 `GSUB`/`GPOS`/BiDi 塑形、PDF/A（`1b`–`4e`）、PDF/UA-1/2、Factur-X、Annex F 線性化、純 BCL X.509/CMS PAdES（`B-B`..`B-LTA`）、真內容剝離 `ApplyPdfRedactions`、可插拔 `IPdfOcrEngine`（`3 Tr`）、防 XXE XFA 平面化、雙向 PDF ⇄ OOXML 與 `MorionDocument.ConvertToCSharp`。
- **十套件模組化拆分與零外部相依 Markdown Core**：獨立公開門面（`MorionWord`、`MorionPresentation`、`MorionSpreadsheet`、`MorionPdf`、`MorionMarkdown`）讓 **純 PDF**（`Core` + `Pdf`）僅 **`1.90 MB`**（`1,947.5 KB`、零 OOXML），單一 OOXML 格式部署分別僅 **`1.68 MB`**（Word）／**`2.00 MB`**（PPT）／**`2.72 MB`**（Excel），獨立 **`Morion.Document.Markdown.Core`** 僅 **`574.0 KB`**（零相依、CommonMark + GFM + 13 家族 Mermaid SVG，NativeAOT 冒煙 `2.49 MB`）。`Morion.Document.Graphics`（`75.0 KB`，僅相依 `Pdf` + `Morion.Graphics 1.1.1`）提供 `PdfGraphics` 與差異熱力圖；`Morion.Document.Markdown`（`339.5 KB`、**零外部相依**）雙向轉換 Markdown/LaTeX/Mermaid ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C#。

---

## NuGet 套件列表（`v1.1.0`）

全部 10 個正式發行套件統一採用 **`1.1.0`** 版本與 **MIT + NO CLAUDE 授權條款（`MITNC-1.0`）**，並保留所有既有 `Morion.Document.*` 命名空間（**`9 / 10` 個套件零外部 NuGet 相依**）。

| # | 套件名稱 | 直接相依 | `.cs` | DLL 大小 | 核心職責簡述 | 安裝指令 (`v1.1.0`) |
| :---: | :--- | :--- | ---: | ---: | :--- | :--- |
| 1 | **`Morion.Document.Core`** | *無*（`0` 外部相依） | `25` | `352.0 KB` | 純 BCL 共用型別、色彩、中繼資料、列舉、影像契約、圖表／主題／數學 AST 模型與 C# 程式碼生成輔助 | `dotnet add package Morion.Document.Core --version 1.1.0` |
| 2 | **`Morion.Document.OoxmlCommon`** | `Core` | `51` | `472.5 KB` | OPC ZIP／Flat-OPC、XML 安全防線、驗證／檢視器、DrawingML 媒體、共用圖表、SmartArt、OMML 編解碼、主題與套版核心 | `dotnet add package Morion.Document.OoxmlCommon --version 1.1.0` |
| 3 | **`Morion.Document.Wordprocessing`** | `Core`, `OoxmlCommon` | `63` | `898.5 KB` | 獨立 `MorionWord` 入口：`.docx`/`.dotx`/Flat-OPC 建檔、讀取、套版、合併、追蹤修訂、HTML5 與 C# 轉換器 | `dotnet add package Morion.Document.Wordprocessing --version 1.1.0` |
| 4 | **`Morion.Document.Presentation`** | `Core`, `OoxmlCommon` | `64` | `1,218.5 KB` | 獨立 `MorionPresentation` 入口：`.pptx`/`.potx`/`.ppsx`/`.sldx`（`16/16` PPT Part）、`PresentationReader`、版面稽核、合併與轉換器 | `dotnet add package Morion.Document.Presentation --version 1.1.0` |
| 5 | **`Morion.Document.Spreadsheet`** | `Core`, `OoxmlCommon` | `130` | `1,964.5 KB` | 獨立 `MorionSpreadsheet` 入口：`.xlsx`/`.xltx`、525 函式 Excel 365 AST 求值器、正向串流、A1 引擎、合併與轉換器 | `dotnet add package Morion.Document.Spreadsheet --version 1.1.0` |
| 6 | **`Morion.Document.Pdf`** | **僅 `Core`** *（零 OOXML）* | `129` | `1,595.5 KB` | 獨立 `MorionPdf` 入口：PDF 1.7/2.0 `Compose`、HTML5→PDF、CFF/TTF 塑形、PDF/A（`1b`–`4e`）、PDF/UA-1/2、PAdES、真密文、OCR 與 XFA | `dotnet add package Morion.Document.Pdf --version 1.1.0` |
| 7 | **`Morion.Document`** *（傘狀）* | 上述全部 6 套件 | `39` | `277.0 KB` | 統一 `MorionDocument` 入口、跨格式 OOXML ⇄ PDF、HTML5／C# 匯出與 `PdfWordTableExtensions` 相容橋接 | `dotnet add package Morion.Document --version 1.1.0` |
| 8 | **`Morion.Document.Graphics`** | **僅 `Pdf`** + `Morion.Graphics` | `10` | `75.0 KB` | 零 Skia 可抽換影像編解碼／濾鏡、SVG 與 PDF 頁面光柵化（`PdfGraphics`）暨紅綠像素差異熱力圖 | `dotnet add package Morion.Document.Graphics --version 1.1.0` |
| 9 | **`Morion.Document.Markdown.Core`** | *無*（`0` 外部相依） | `34` | `574.0 KB` | 獨立 `MorionMarkdown` 入口：CommonMark 0.31、GFM、13 家族 Mermaid 向量 SVG、程式碼區塊、行內色碼膠囊與防 XSS HTML5 | `dotnet add package Morion.Document.Markdown.Core --version 1.1.0` |
| 10 | **`Morion.Document.Markdown`** | `Morion.Document`, `Markdown.Core` | `21` | `339.5 KB` | 雙向 NativeAOT 橋接（`0` 外部相依）：CommonMark / GFM / LaTeX / 13 家族 Mermaid SVG ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C# | `dotnet add package Morion.Document.Markdown --version 1.1.0` |

> **全部 10 個套件 Release DLL 總計大小：** **7.58 MB**（`7,767.0 KB` / `7,953,408 bytes`，`566` 個 `.cs` 檔，`34` 個命名空間、`988` 個公開型別、`9,444` 個公開成員）— 全為純託管 `net10.0` Release DLL，無需附帶任何原生動態庫。

### 獨立部署體積與相依圖

| 部署情境 | 包含套件 | Release DLL 合計 |
| :--- | :--- | ---: |
| **純 PDF** *（零 OOXML）* | `Core` + `Pdf` | **`1,947.5 KB`（約 `1.90 MB`）** |
| **PDF + 零 Skia 光柵化** | `Core` + `Pdf` + `Graphics` | **`2,022.5 KB`（約 `1.98 MB`）** |
| **僅 Word** | `Core` + `OoxmlCommon` + `Wordprocessing` | **`1,723.0 KB`（約 `1.68 MB`）** |
| **僅 PowerPoint** | `Core` + `OoxmlCommon` + `Presentation` | **`2,043.0 KB`（約 `2.00 MB`）** |
| **僅 Excel** | `Core` + `OoxmlCommon` + `Spreadsheet` | **`2,789.0 KB`（約 `2.72 MB`）** |
| **僅 Markdown.Core** *（零相依）* | `Markdown.Core` | **`574.0 KB`（約 `0.56 MB`）** |
| **全部 10 套件整合** | 傘狀套件 + 6 子套件 + Graphics + Markdown.Core + Markdown | **`7,767.0 KB`（`7.58 MB`）** |

```text
Morion.Document.Core
├── Morion.Document.OoxmlCommon
│   ├── Morion.Document.Wordprocessing
│   ├── Morion.Document.Presentation
│   └── Morion.Document.Spreadsheet
└── Morion.Document.Pdf  （零 OOXML）
    └── Morion.Document.Graphics  （+ Morion.Graphics 1.1.1）

Morion.Document.Markdown.Core  （零相依，CommonMark + GFM + 13 家族 Mermaid SVG）

Morion.Document（傘狀 -> Core、OoxmlCommon、Wordprocessing、Presentation、Spreadsheet、Pdf）
└── Morion.Document.Markdown  （+ Morion.Document.Markdown.Core，零外部相依）
```

**C# 14 `extension(...)` 相容性橋接（零向上耦合，100% 原始碼相容）：**
- **`OoxmlTheme`**（`Morion.Document.OoxmlCommon` 內之 `OoxmlThemePackageExtensions`）：於不污染純 `Core` 前提下擴充 `Load`、`LoadFromOfficeFile`、`ToThmxBytes`、`SaveThmx`、`ToThemeXml`，並透過 `[ModuleInitializer]` 註冊 `IOoxmlThemePackageCodec`，使 `PdfDocumentBuilder.WithTheme(...)` 在載入 OOXML 時可讀取非 JSON 主題（純 PDF 模式下明確拋出 `NotSupportedException`）。
- **`OoxmlPackageInspector`**（`Morion.Document.Presentation` 內之 `PresentationSlideInspector`）：擴充 `InspectPresentationSlides(string|byte[]|Stream)`，同時保持核心檢視器留駐 `OoxmlCommon`。
- **`PdfWordTableExtensions`**（`Morion.Document` 傘狀套件）：將 `WordTableBuilder` 橋接至純 PDF 的 `PdfDocumentBuilder.AddTable`、`PdfPageBuilder.AddTable` / `AddPositionedTable` 與 `PdfLayoutContainer.Table`（底層委派至基於 `PdfTableBuilder` 之 `AddFlowTable` / `AddPositionedFlowTable` / `FlowTable`）。

### 工作區目錄結構與兄弟 Office 專案

本儲存庫為獨立、100% 跨平台之純無頭（Headless）文件引擎工作區：

```text
Morion Document/
├── src/
│   ├── Morion.Document.Core/           # 純 BCL 共用原語、契約、主題與數學 AST
│   ├── Morion.Document.OoxmlCommon/    # 共用 OPC、XML 安全、DrawingML、圖表、SmartArt 與 OMML
│   ├── Morion.Document.Wordprocessing/ # 獨立 Word（.docx/.dotx/.xml）引擎
│   ├── Morion.Document.Presentation/   # 獨立 PowerPoint（.pptx/.potx/.ppsx/.sldx）引擎
│   ├── Morion.Document.Spreadsheet/    # 獨立 Excel（.xlsx/.xltx）+ 525 函式 AST + 串流引擎
│   ├── Morion.Document.Pdf/            # 獨立 PDF 1.7/2.0 引擎（僅相依 Core，零 OOXML）
│   ├── Morion.Document/                # 傘狀入口、OOXML ⇄ PDF 與相容性橋接
│   ├── Morion.Document.Graphics/       # 零 Skia Morion.Graphics 光柵化橋接（僅相依 Pdf）
│   ├── Morion.Document.Markdown.Core/  # 獨立 CommonMark/GFM/13 家族 Mermaid SVG 引擎（零相依）
│   └── Morion.Document.Markdown/       # 雙向 Markdown ⇄ OOXML/PDF/HTML5/C# 橋接（零外部相依）
├── tests/
│   ├── Morion.Document.Tests/
│   ├── Morion.Document.Graphics.Tests/
│   ├── Morion.Document.Markdown.Tests/
│   ├── Morion.Document.Markdown.Core.Tests/
│   ├── Morion.Document.Pdf.StandaloneTests/
│   ├── Morion.Document.Spreadsheet.StandaloneTests/
│   ├── Morion.Document.Wordprocessing.StandaloneTests/
│   ├── Morion.Document.Presentation.StandaloneTests/
│   └── Morion.Document.Graphics.StandaloneTests/
├── benchmarks/
│   └── Morion.Document.Benchmarks/     # 6 組 BenchmarkDotNet 套件、對等驗證（--verify）與保真度閘門（--fidelity）
├── docs/                               # 互動式說明網站、API 參考與基準儀表板
└── scripts/                            # 打包與驗證腳本（Pack-And-Test.ps1）
```

> [!NOTE]
> 多格式 GUI 編輯器函式庫（`Morion.DocumentEditor.*`）與獨立桌面 Office 應用程式（`Morion.Office.*`）已獨立拆分至兄弟工作區 **`Morion Office`**（`..\Morion Office`），使 `Morion Document` 嚴格保持純無頭且無任何 UI 框架或作業系統相依。

---

## 系統架構與核心能力

- **Word 編輯、零反射套版與追蹤修訂（`Morion.Document.Word`, `Templates`）**：流暢式 `.docx` / `.dotx` / Flat OPC `.xml` 建檔（`WordDocumentBuilder`）、樣式表格（`WordTablePreset`）、雙模式目錄（`IndexOnly` / `StaticContent`）、四向書寫方向（直書 / RTL）、頁首頁尾、文字／圖片浮水印、ECMA-376 OMML 數學公式、8 類 `w:sdt` 內容控制項與 `CustomXmlPart`、現代執行緒註解（`w15`/`w16cex`/`people`）、`WordFontObfuscator`（`FontPart`）、`GlossaryDocumentPart`、`DocumentTasksPart`、`WebSettingsPart`、`StylesWithEffectsPart`、`MailMergeRecipientDataPart`、`w:altChunk`、書目 `b:Sources`、零反射 Mustache 資料繫結（`TemplateDataModel` + `WordTemplateEditor`）、安全關聯重映射 `WordDocumentMerger` 與原生 OOXML 追蹤修訂（`w:ins` / `w:del` / 7 種 `*PrChange` / `MoveFrom` / `MoveTo`）。
- **Excel 365 525 函式引擎與正向串流（`Morion.Document.Spreadsheet`）**：流暢式建表（`WorkbookBuilder`）並於輸出時自動重算 `<v>` 快取、`_xlfn.`/`xl/metadata.xml`（`XLDAPR` + `XLRICHVALUE`）相容輸出、`7+1` 個 `RdRichValue*` 富資料型別 Part、`x14:sparklineGroups` 走勢圖、切片器、時間軸、進階樞紐分析表與 PivotCharts（`c:pivotSource`）、`ChartsheetPart`、條件格式 `<dxfs>`、企業級 A1 範圍與公式平移改寫（`A1CellAddress`、`A1Range`、`A1FormulaReferenceRewriter`）、自動填滿、五萬列以上低記憶體正向串流讀寫（`StreamingWorkbookWriter` / `StreamingWorkbookReader`）、零 ZIP 純記憶體跨表求值（`SpreadsheetFormulaEvaluator.EvaluateAllFormulas`），以及 525 函式 Excel 365 AST 解析器暨 12 分類型錄（`SpreadsheetFormulaParser` / `SpreadsheetFormulaCatalog`，完整涵蓋 `LAMBDA`、`LET`、`MAP`、`REDUCE`、`SCAN`、`XLOOKUP`、`FILTER`、`SORTBY`、`UNIQUE`、`GROUPBY`、`PIVOTBY`）。
- **PowerPoint 簡報、共用圖表 V3、SmartArt 與數學公式（`Presentation`, `Charts`, `Diagrams`, `Equations`）**：語意投影片規格（Bento 卡片、KPI、時間軸、雙欄對照、圖表側欄）、結構化 `PresentationReader`（`MorionDocument.ReadPresentation`，涵蓋 `16/16` PPT 專屬 Part、`0` 存根，含 `SlideSyncDataPart`、`p:photoAlbum`、`p:tagLst`、`p188` 註解、`HandoutMasterPart`、`TableStylesPart`）、全部 `187` 種 `prstGeom` + `a:custGeom`、`p14`/`p15`/`p159:morph` 切換與 `p:timing` 動畫、遞迴 `<p:grpSp>` 群組元件、`<a:schemeClr>` 與 `.thmx` DrawingML 主題無縫換色、`.sldx` 單頁封裝編解碼、3D／曲面／複合圓餅／PivotCharts + `ExtendedChartPart`（`cx:*`）+ 內嵌 `.xlsx` 資料、5-Part SmartArt（`dgm:*`/`dsp:*`）跨 Word／Excel／PowerPoint（`SmartArtXmlCodec`）、雙向 LaTeX ⇄ Math AST ⇄ ECMA-376 OMML（`MathLatexParser`、`OmmlXmlCodec`、`<m:oMath>` 與 `<a14:m>`）、無損 `TemplatePackage`、`OoxmlCustomPropertiesCodec`、SHA-512 `OoxmlProtectionCrypto`、`OoxmlThumbnailCodec`，以及決定性重疊／溢位與 WCAG 2.1 對比稽核（`AuditPresentationLayout`）。
- **PDF 1.7 / 2.0 可組合排版與企業合規（`Morion.Document.Pdf`）**：QuestPDF 風格可組合排版（`Compose`、`Column`、`Row`、`Grid`、`LayoutTable`、`MultiColumn`、`Layers`、`Inlined`、`Decoration`、`Canvas`、`QrCode`、`Barcode`、支援漸層與陰影濾鏡之純向量 `Svg`、`OptionalLayer` OCG 圖層）、純託管 HTML5 + CSS3 → PDF（`ConvertHtmlToPdf`）、TTF 與 OTF CFF 字型子集內嵌與 `GSUB`/`GPOS`/BiDi 塑形、全世代 PDF/A（`1b`–`4e`）與 PDF/UA-1/2 生成暨 `AuditPdfConformance` 合規預檢、Factur-X / ZUGFeRD 電子發票、ISO 32000-1 Annex F 線性化、逐頁匯出 SVG、無損文本補丁、真內容剝離密文（`ApplyPdfRedactions`）、純 BCL X.509/CMS RSA 與 ECDSA 簽章及驗簽（`SignPdfWithCertificate`、`VerifyPdfSignatures`、LTV `/DSS`、`/VRI`、`/DocTimeStamp`）、可插拔 `IPdfOcrEngine` `3 Tr` 雙層可搜尋 PDF、防 XXE 之 XFA 檢視／填充／平面化，以及雙向 PDF ⇄ DOCX / PPTX / XLSX 轉換。
- **零 Skia 光柵化與雙向 Markdown 橋接（`Morion.Document.Graphics`, `Morion.Document.Markdown`, `Export`）**：由 `Morion.Graphics 1.1.1` 驅動之零 Skia 可抽換影像編解碼、藝術混合與色調濾鏡、PDF 頁面光柵化（`PdfGraphics.ToPngAsync`、`RasterizePagesAsync`）與紅綠視覺回歸熱力圖（`ComparePagesAsync`）；雙向 CommonMark / GFM / LaTeX / 13 家族 Mermaid SVG ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C#（`MorionMarkdownDocument`）；以及將既有 OOXML 與 PDF 文件反編譯為可編譯 C# Fluent 類別（`MorionDocument.ConvertToCSharp`）。詳見[教學與 Open XML / QuestPDF 遷移指南](https://henry16574.github.io/MorionDocument/tutorials.html)、[互動式基準網頁](https://henry16574.github.io/MorionDocument/benchmarks.html)、[API 參考文件](https://henry16574.github.io/MorionDocument/api.html)與 [Open XML SDK 3.5.1 覆蓋率稽核報告](docs/ooxml-sdk-coverage-audit.md)。

### 進階 OOXML 公開 API 速查表（寫入／讀取／原地編輯）

| 套件 | 寫入（Builder / Codec） | 讀取（Reader） | 原地編輯（Editor） |
| :--- | :--- | :--- | :--- |
| **共用**（`OoxmlCommon` + `Core`） | `DocumentMetadata` / `OoxmlCustomPropertiesCodec`、`OoxmlProtectionCrypto`、`OoxmlThumbnailCodec`、`ChartBuilder`（`With3DView`、`WithOfPieSplitPosition`、`WithPivotSource`、`AddUserShape`、`WithDefaultStyleParts`、`AddSecondarySeries`）、`ExtendedChartXmlWriter`、`ChartStyleXmlWriter`、`SmartArtXmlCodec.BuildParts`、`OmmlXmlCodec` | `OoxmlChartReader.ReadUserShapes`、`ExtendedChartXmlReader`、`SmartArtXmlCodec`（`ReadDiagram`、`ReadNodes`、`ExtractPlainTextLines`） | `SmartArtXmlCodec.UpdateNodeText` |
| **Word**（`Wordprocessing`） | `AddContentControl`、`AddCustomXmlPart`、`AddLegacyFormField`、`AddThreadedComment`、`AddCommentReply`、`AddPerson`、`AddEmbeddedFont` / `WordFontObfuscator`、`AddGlossaryEntry`、`AddDocumentTask`、`WithWebSettings`、`WithStylesWithEffects`、`WithSectionPrinterSettings`、`WithCoverPageProperties`、`AddAltChunkHtml`、`AddBibliographySource`、`WithMailMerge` / `AddMailMergeRecipient`、`AddDrawingShape`、`AddDrawingShapeGroup`、`AddSmartArt`、`AddExtendedChart`、`WithDocumentProtection`、`WithWriteProtection`、`BeginEditableRange` | `WordReadDocument`（`ContentControls`、`CustomXmlParts`、`LegacyFormFields`、`ThreadedComments`、`People`、`EmbeddedFonts`、`GlossaryEntries`、`Tasks`、`WebSettings`、`CoverPageProperties`、`AltChunks`、`BibliographySources`、`MailMerge`、`Shapes`、`SmartArtDiagrams`、`ExtendedCharts`、`DocumentSettings`） | `WordTemplateEditor`（`SetContentControlValue`、`SetContentControlChecked`、`AddCommentReply`、`ResolveComment`、`UpdateSmartArtNodeText`） |
| **Excel**（`Spreadsheet`） | `WithRichData`、`AddSparklineGroup`、`AddSlicer`、`AddTimeline`、`AddPivotTable`、`AddPivotChart`、`AddChartSheet`、`AddExtendedChart`、`AddSmartArt`、`AddThreadedComment`、`AddExternalLink`、`AddConnection`、`AddQueryTable`、`WithXmlMappings`、`AddSingleCellTableEntry`、`AddNamedSheetView`、`WithSortMap`、`WithPrinterSettings`、`AddOleObject`、`AddScenario`、`AddCustomSheetView`、`WithDataConsolidate`、`WithPhoneticProperties`、`AddCellWatch`、`AddIgnoredError`、`AddExtendedConditionalFormatting`、`AddExtendedDataValidation`、`AddShape`、`AddShapeGroup` | `WorkbookReadData` / `WorksheetReadData`（`RichData`、`DynamicArrayCells`、`SparklineGroups`、`Slicers`、`Timelines`、`PivotTables`、`ChartSheets`、`ExtendedCharts`、`SmartArtDiagrams`、`ThreadedComments`、`ExternalLinks`、`Connections`、`QueryTables`、`XmlMaps`、`NamedSheetViews`、`Scenarios`、`CustomSheetViews`、`CellWatches`、`IgnoredErrors`、`Shapes`、`OleObjects`） | `WorkbookTemplateEditor`（`SetRichValue`、`AddSparklineGroup`、`AddThreadedComment`、`ResolveThreadedComment`、`AddExtendedChart`、`AddSmartArt`、`UpdateSmartArtNodeText`） |
| **PowerPoint**（`Presentation`） | `WithHandoutMaster`、`WithShowProperties`、`WithViewProperties`、`AddComment`、`AddModernComment`、`AddTag`、`WithSlideSyncData`、`AddGroup`、`AddShape`、`AddConnector`、`WithTransition`、`AddAnimation`、`AddMotionPathAnimation`、`AddAudio`、`AddVideo`、`AddSection`、`AddCustomShow`、`WithPhotoAlbum`、`WithKinsoku`、`WithWriteProtectionPassword`、`WithThemeOverride`、`AddEmbeddedFont`、`AddOleObject`、`AddSmartArt`、`AddExtendedChart` | `PresentationReader.Read` → `PresentationReadDocument` / `PresentationReadSlide`（`HandoutMaster`、`ShowProperties`、`ViewProperties`、`Comments`、`Tags`、`SlideSyncData`、`Groups`、`Shapes`、`Connectors`、`Transition`、`Animations`、`MediaItems`、`Sections`、`CustomShows`、`PhotoAlbum`、`ThemeOverride`、`EmbeddedFonts`、`OleObjects`、`SmartArtDiagrams`、`ExtendedCharts`） | `PresentationTemplateEditor`（`AddModernComment`、`AddSlideTag`、`SetSlideSyncData`、`SetViewProperties`、`SetThemeOverride`、`UpdateSmartArtNodeText`） |

> **無損透傳邊界說明：** 無專屬 `TemplateEditor` 變更方法之細部 Part（`GlossaryDocumentPart`、`DocumentTasksPart`、`WebSettingsPart`、`MailMerge`、`Bibliography`、`Slicer`、`Timeline`、`XmlMaps`、`QueryTable`、`ChartSheet`、`PhotoAlbum`、`CustomShow`、`HandoutMaster`）皆提供 **Builder + Reader** 公開 API，且在透過 `TemplatePackage` 編輯同檔案其他部位時會原位元組無損保留。

---

## 驗證狀態與安全政策

| 測試套件／環境 | 狀態 |
| :--- | :--- |
| **`Morion.Document.Tests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`1,459` 通過、`0` 失敗、`0` 跳過；`Office2021` / `Microsoft365` `OpenXmlValidator` `0` 錯誤）。 |
| **`Morion.Document.Graphics.Tests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`98` 通過、`0` 失敗、`0` 跳過；零 Skia 光柵、像素差異與 4 層跨 ISA 降級矩陣）。 |
| **`Morion.Document.Markdown.Tests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`90` 通過、`0` 失敗、`0` 跳過；正反向 Markdown／Mermaid／LaTeX 測試）。 |
| **`Morion.Document.Markdown.Core.Tests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`168` 通過、`0` 失敗、`0` 跳過；零相依隔離 + 13 家族 Mermaid + `PublishAot=true` 冒煙 `2.49 MB`）。 |
| **`Morion.Document.Pdf.StandaloneTests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`163` 通過、`0` 失敗、`0` 跳過；零 OOXML／傘狀隔離 + `PublishAot=true` 冒煙通過）。 |
| **`Morion.Document.Spreadsheet.StandaloneTests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`72` 通過、`0` 失敗、`0` 跳過；零 PDF／Word／PPT／傘狀隔離 + `PublishAot=true` 冒煙通過）。 |
| **`Morion.Document.Wordprocessing.StandaloneTests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`57` 通過、`0` 失敗、`0` 跳過；零 PDF／PPT／Excel／傘狀隔離 + `PublishAot=true` 冒煙通過）。 |
| **`Morion.Document.Presentation.StandaloneTests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`167` 通過、`0` 失敗、`0` 跳過；零 PDF／Word／Excel／傘狀隔離 + `PublishAot=true` 冒煙通過）。 |
| **`Morion.Document.Graphics.StandaloneTests`** | Windows `win-x64` Release 已驗證（建置 `0` 警告；`5` 通過、`0` 失敗、`0` 跳過；僅相依 `Pdf` 之 SourceGen 自動註冊隔離）。 |
| **全解決方案測試套件合計（`9` 組）** | **`2,279 / 2,279` 全數通過**（`0` 警告、`0` 失敗、`0` 跳過），全程啟用 `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`、`<IsAotCompatible>true</IsAotCompatible>` 與 `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>`。 |
| **跨平台可攜性** | 全部 10 個發行函式庫皆僅鎖定可攜式 `net10.0` BCL，零原生動態庫與零平台專屬 P/Invoke。 |

### 支援格式矩陣與巨集／XXE 安全防線

| 副檔名 | 格式說明 | 建立 | 編輯／套版 | 讀取／檢視 | 驗證 | 匯出 PDF / HTML5 / C# |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: |
| `.docx` / `.dotx` / `.xml` | Word 文件／範本／Flat OPC XML | 支援 | 支援 | 支援 | 支援 | 支援 |
| `.xlsx` / `.xltx` | Excel 活頁簿／範本 | 支援 | 支援 | 支援（DOM + 串流） | 支援 | 支援 |
| `.pptx` / `.potx` / `.ppsx` / `.sldx` | PowerPoint 簡報／範本／放映／單頁 | 支援 | 支援 | 支援 | 支援 | 支援 |
| `.thmx` | Office DrawingML 主題 | 支援 | 支援 | 支援 | 支援 | — |
| `.pdf` | PDF 1.7 / 2.0（含 PDF/A、PDF/UA、PAdES） | 支援 | 支援 | 支援 | 支援 | SVG / OOXML / C# |
| `.md` | CommonMark / GFM / LaTeX / 13 家族 Mermaid *（橋接）* | 支援 | 支援 | 支援 | — | PDF / OOXML / HTML5 / C# |

> **安全政策：** 全面拒斥全部 11 種含巨集與舊版二進位格式（`.docm`、`.dotm`、`.xlsm`、`.xltm`、`.xlam`、`.pptm`、`.potm`、`.ppam`、`.ppsm`、`.sldm`、`.xlsb`）以及任何內含 `vbaProject.bin` / `vbaData.xml` 之封裝（拋出 `NotSupportedException`），且所有 XML／SVG／XFA 解析器均強制啟用 `DtdProcessing.Prohibit` 與 `XmlResolver = null`。

---

## 最新效能基準重點摘要（`2026-12-30`）

測試環境：**AMD Ryzen 7 9800X3D**（8C/16T、4.70 GHz、Windows 11、`.NET 10.0.16` X64 RyuJIT `x86-64-v4`、`BenchmarkDotNet v0.15.8`、`WarmupCount=3`、`IterationCount=5`、`[MemoryDiagnoser]` + `[ThreadingDiagnoser]`、`Median P50` + `P95`），直接對比 **`DocumentFormat.OpenXml 3.5.1`**、**`QuestPDF 2026.9.2`**、**`UglyToad.PdfPig 1.7.0`**、**`SkiaSharp 4.156.0`** CPU 與 **`Markdig 0.40.0`**。完整 **6 組 BenchmarkDotNet 套件**（`44` 個場景、`86` 項實測）、多核心批次併發、視覺保真度閘門與公開標準報表提供 Markdown 版（**[BENCHMARKS.zh-TW.md](BENCHMARKS.zh-TW.md)**）與互動網頁版（**[Interactive Benchmarks](https://henry16574.github.io/MorionDocument/benchmarks.html)**）。

- **全 7 大領域整體速度（`37` 個一對一對比場景／`86` 項實測）**：在 **`35 / 37`** 個對比場景中快於或持平外部基準 —— **整體幾何平均加速 `5.12×`**，且跨全部對比場景**託管記憶體配置幾何平均減少 `63%`（`Alloc Ratio = 0.37×`）**（最高達 **`52.22×`** `Pdf_Read_1Page_Invoice`、**`27.25×`** `Pdf_Dashboard_12Cards`、**`22.87×`** `Word_Create_Large_200Rows`、**`20.49×`** `Pdf_Read_100Rows_Report`、**`11.79×`** `PdfRasterize_Dashboard_300Dpi_Rgba32`），穩態 `Lock Contentions = 0.0000` 且 **`0` 原生動態庫**。
- **可組合 PDF 1.7/2.0 引擎與零 Skia PDF 光柵化**：`Morion.Document` PDF 對比 `QuestPDF` / `PdfPig` **`8 / 8` 全勝**（幾何平均 **`13.01×`**、**`0.34×` 配置比**：`單頁發票讀取` **`52.22×`** [`154.73 μs` vs `8.08 ms`、**`0.02×` 配置**]、`12 卡儀表板` **`27.25×`** [`82.11 μs` vs `2.24 ms`、**`0.50×` 配置**]、`100 列報表讀取` **`20.49×`** [`511.53 μs` vs `10.48 ms`、**`0.06×` 配置**]、`單頁發票建檔` **`11.20×`** [`361.97 μs` vs `4.05 ms`、**`0.87×` 配置**]、`500 列讀取` **`8.32×`** [`0.13×` 配置]、`100 列報表` **`7.19×`** [`1.02×` 配置]、`500 列報表` **`7.17×`** [`2.23 MB` vs `1.89 MB`、`1.18×` 配置]、`CJK 內嵌子集字型` **`5.86×`**）。`Morion.Document.Graphics` 對比 `SkiaSharp 4.156` CPU **`5 / 5` 全勝**（幾何平均 **`4.46×`**、**`0.59×` 配置比**：`300 DPI RGBA32` **`11.79×`** [`3.225 ms` vs `38.035 ms`]、`150 DPI Invoice PNG` **`6.37×`** [`11.137 ms` vs `70.967 ms`]、`96 DPI PNG` **`4.49×`**、`150 DPI PixelDiff` **`3.35×`** [**`0.04×` 配置**]、`150 DPI JPEG` **`1.57×`**）。
- **OOXML Word、PowerPoint、Excel 525 函式、數學與雙向 Markdown 引擎**：Word **`6 / 6` 全勝**（幾何平均 **`6.67×`**、**`0.44×` 配置比**：`200 列建檔` **`22.87×`** [`73.23 μs` vs `1.68 ms`、**`0.05×` 配置**]、`20 列建檔` **`9.73×`** [`23.26 μs` vs `226.38 μs`、**`0.11×` 配置**]、`20 列讀取` **`5.74×`** [`1.02×` 配置]、`範本綁定 25 筆` **`5.17×`**、`5 檔合併` **`4.53×`**、`200 列讀取` **`2.94×`** [`1.08×` 配置、`0` Gen2 GC]）；PowerPoint **`4 / 4` 全勝**（幾何平均 **`3.78×`**、**`0.31×` 配置比**：`30/10 頁建檔` **`4.54×`/`3.19×`** 且配置僅 **`0.12×`/`0.15×`**、`10/30 頁讀取` **`4.14×`/`3.40×`**）；Excel **`6 / 6` 全勝**（幾何平均 **`4.99×`** 且**託管記憶體減少 `87%`** [`0.13×` 配置比]：`500/100 列 DOM 建檔` **`7.97×`/`6.13×`** 且配置僅 **`0.05×`/`0.11×`**、`10k 串流寫入` **`6.11×`** [**`0.04×` 配置：`1,001.8 KB` vs `26.65 MB`**]、`1k 串流寫入` **`4.60×`** [**`0.07×` 配置**]、`500 列讀取` **`4.04×`** [`0.46×` 配置]、`10k 串流讀取` **`2.77×`** [`0.57×` 配置]、525 公式 50 格 **`26.03 μs`**）；數學與 OMML **`2 / 2` 全勝／持平**（幾何平均 **`3.36×`**、**`0.20×` 配置比**：`OMML→LaTeX` **`10.95×`**、`LaTeX→OMML` **`1.03×`** [`9.344 μs` vs `9.636 μs`、**`0.34×` 配置**]）；雙向 Markdown 幾何平均快 **`1.85×`**（`4 / 6` 勝出／持平、**`0.87×` 配置比**：`MD→PDF` **`6.66×`**、`PDF→MD` **`4.57×`** [`0.19×` 配置]、`DOCX→MD` **`3.04×`**、`12 節 GFM→HTML5` **`2.06×`**）。
- **多核心批次併發吞吐（`--batch-throughput`，16 邏輯核心）與保真度（`--fidelity`）**：PDF 發票 ×400 達 **`11,068.7 ops/s`**（較 QuestPDF 1T 快 `51.25×`、**配置僅 `90.5 MB`，低於 QuestPDF 的 `102.2 MB`**、`GC 1/0/0`）、Word 報告 ×1,000 達 **`23,453.3 ops/s`**（較 OpenXml 1T 快 `30.89×`、`GC 0/0/0`）、Excel 1k 串流 ×200 達 **`5,970.0 ops/s`**（較 OpenXml 1T 快 `30.16×`、記憶體省 `15.7×`、`GC 0/0/0`）、525 公式 ×1,000 達 **`38,012.7 ops/s`**（擴展 `9.13×`、`GC 0/0/0`）、150 DPI PDF 光柵 ×80 達 **`675.4 pages/s`**（較 Skia 1T 快 `36.94×`）、Markdown→HTML5 ×2,000 達 **`128,422.5 ops/s`**（較 Markdig 1T 快 `10.44×`，**單緒 `1.39×` 勝出**）；**`24 / 24 PASS`** 保真度與公開標準閘門（`18/18` 對等／PSNR／SSIM 閘門＋`6/6` 標準套件共 **`57 / 57` 組官方向量**，含 `12/12` 組 M365 `OpenXmlValidator` `0` Schema 錯誤）。

<p align="center">
  <img src="docs/assets/benchmark_speedup_zh_tw.svg" alt="Morion Document v1.1.0 全 7 大領域三面板加速倍率柱狀圖" width="100%" />
</p>

<details>
<summary>展開全 7 大領域無稀釋幾何平均加速倍率與記憶體效率明細（完整報表見 BENCHMARKS.zh-TW.md）</summary>

| 領域分類（對比場景數 `n`） | Morion 幾何平均加速 | 加速區間 | 勝出／持平 | 幾何平均 `Alloc Ratio` | 代表性工作負載與對照基準 |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **PDF 1.7 / 2.0 引擎** (`8`) | **`13.01×`** | `5.86–52.22×` | `8/8` | **`0.34×`**\* | 對比 `QuestPDF` / `PdfPig`：`單頁讀取` (**`52.22×`**, `154.73 μs`, **`0.02×` 配置**)、`儀表板` (**`27.25×`**, `82.11 μs`, **`0.50×` 配置**)、`100 列讀取` (**`20.49×`**, `0.06×` 配置)、`單頁發票` (**`11.20×`**, **`0.87×` 配置**)、`500 列報表` (**`7.17×`**, `1.18×` 配置) |
| **Word (.docx) 引擎** (`6`) | **`6.67×`** | `2.94–22.87×` | `6/6` | **`0.44×`** | 對比 `Open XML SDK`：`200 列建檔` (**`22.87×`**, `73.23 μs`, **`0.05×` 配置**)、`20 列建檔` (**`9.73×`**, **`0.11×` 配置**)、`20 列讀取` (**`5.74×`**, `1.02×` 配置)、`200 列讀取` (**`2.94×`**, `1.08×` 配置, `0` Gen2 GC) |
| **Excel 與 525 公式引擎** (`6`) | **`4.99×`** | `2.77–7.97×` | `6/6` | **`0.13×`** | 對比 `Open XML SDK`：`500 列建檔` (**`7.97×`**, **`0.05×` 配置**)、`100 列建檔` (**`6.13×`**, **`0.11×` 配置**)、`10k 串流寫入` (**`6.11×`**, **`0.04×` 配置**)、`500 列讀取` (**`4.04×`**)；525 公式 50 格 **`26.03 μs`** |
| **零 Skia 光柵與像素比對** (`5`) | **`4.46×`** | `1.57–11.79×` | `5/5` | **`0.59×`**\* | 對比 `SkiaSharp 4.x` CPU：`300 DPI RGBA32` (**`11.79×`**, `3.225 ms`)、`150 DPI PNG` (**`6.37×`**, `11.137 ms`)、`96 DPI PNG` (**`4.49×`**)、`PixelDiff` (**`3.35×`**, **`0.04×` 配置**) |
| **PowerPoint (.pptx) 引擎** (`4`) | **`3.78×`** | `3.19–4.54×` | `4/4` | **`0.31×`** | 對比 `Open XML SDK`：`30 頁建檔` (**`4.54×`**, **`0.12×` 配置**)、`10 頁讀取` (**`4.14×`**, `0.75×` 配置)、`30 頁讀取` (**`3.40×`**)、`10 頁建檔` (**`3.19×`**, **`0.15×` 配置**) |
| **數學與 OMML 公式** (`2`) | **`3.36×`** | `1.03–10.95×` | `2/2` | **`0.20×`** | 對比 `OpenXml.Math`：`OMML→LaTeX 12 預設` (**`10.95×`**, `16.486 μs`, **`0.12×` 配置**)；單遍 `LaTeX→OMML` (**`1.03×`**, `9.344 μs`, **`0.34×` 配置**)；獨立 PDF 向量公式 `172.5 μs` |
| **雙向 Markdown 橋接** (`6`) | **`1.85×`**\*\* | `0.29–6.66×` | `4/6` | **`0.87×`** | 對比 `Markdig` / `QuestPDF` / `OpenXml` / `PdfPig`：`MD→PDF` (**`6.66×`**)、`PDF→MD` (**`4.57×`**, `2.86 ms`, **`0.19×` 配置**)、`DOCX→MD` (**`3.04×`**)、`12 節 GFM→HTML5` (**`2.06×`**) |
| **全部對比場景幾何平均 (`37`)** | **`5.12×`** | — | **`35/37`** | **`0.37×`** | 全 `6` 組套件 · 共 `44` 個場景 · `86` 項 BenchmarkDotNet 實測 |

> *\*QuestPDF 與 SkiaSharp 的排版與光柵化另配置未計入 .NET `[MemoryDiagnoser]` 之原生 C++ Skia/HarfBuzz 非託管記憶體；Morion 100% 運行於受追蹤之純託管記憶體（`0` 原生 DLL）。\*\*於 `Markdown_ToWord_RichDoc` 與 `Reverse_PdfToMarkdown` 中，Morion 完整渲染高 DPI Mermaid 圖檔與原生 OMML 公式並重建語意化 GFM 表格／連結，而簡易對照組僅輸出純文字。*

</details>

---

## 快速上手範例

### 單一套件獨立引用快速上手（無須引用傘狀套件）

僅需安裝目標格式套件 —— 例如 **`Morion.Document.Pdf`**（約 `1.90 MB`、零 OOXML）或 **`Morion.Document.Wordprocessing`**（約 `1.68 MB`、零 PDF／Excel／PPT）：

```csharp
// 1. 僅安裝 PDF（dotnet add package Morion.Document.Pdf --version 1.1.0）
using Morion.Document.Pdf;

byte[] purePdf = MorionPdf.Create()
    .WithMetadata(m => m.Title("獨立 PDF 發票").Author("Morion"))
    .Compose(body => body.Column(col =>
    {
        col.Item().Text("純 PDF — 零 OOXML", t => t.Bold().FontSize(16));
        col.Item().FlowTable(t => t
            .AddHeaderRow("指標", "數值")
            .AddRow("部署體積", "~1.90 MB"));
    }, spacingPt: 10))
    .ToBytes();
PdfConformanceAuditReport pdfAudit = MorionPdf.AuditConformance(purePdf, PdfConformanceProfile.PdfA3a);

// 2. 僅安裝 Word（dotnet add package Morion.Document.Wordprocessing --version 1.1.0）
using Morion.Document.Word;

byte[] pureDocx = MorionWord.Create()
    .WithTheme("FluentLight")
    .AddTitle("獨立 Word 摘要")
    .AddParagraph("不載入任何 PDF、Excel 或 PowerPoint 組件。")
    .ToBytes();
byte[] trackedDocx = MorionWord.RecordTrackedParagraphChange(
    pureDocx, paragraphIndex: 1, "修訂後條文。", "Reviewer", DateTimeOffset.UtcNow);
```

### 1. Word（`.docx`）建檔、零反射套版與原生追蹤修訂

```csharp
using Morion.Document;
using Morion.Document.Templates;
using Morion.Document.Word;

// 建立套用 Fluent 主題、樣式表格與 Mustache 佔位符之 Word 文件
byte[] templateDocx = MorionDocument.CreateWord()
    .WithMetadata(m => m.Title("季度架構摘要").Author("Morion"))
    .WithTheme("FluentLight")
    .AddTitle("季度架構摘要 — {{Customer}}")
    .AddParagraph("純 .NET 10 NativeAOT 零外部相依 OOXML 文件引擎。")
    .AddTable(t => t
        .Style(WordTablePreset.FluentCard)
        .AddHeaderRow("元件", "狀態", "相依性")
        .AddRow("Morion.Document", "GA v1.1.0", "0 外部相依")
        .AddRow("Morion.Document.Graphics", "GA v1.1.0", "零 Skia 光柵橋接"))
    .ToBytes();

// 零反射資料繫結（100% 相容 NativeAOT）
TemplateDataModel model = TemplateDataModel.Create().Set("Customer", "Contoso Ltd.");
byte[] docx = MorionDocument.OpenWordTemplate(templateDocx).BindData(model).ToBytes();

// 寫入、讀取與接受原生 OOXML 追蹤修訂（w:ins / w:del）
byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
    docx, paragraphIndex: 1, "核定修訂後條文內容。", "Reviewer", DateTimeOffset.UtcNow);
IReadOnlyList<WordTrackedRevision> revisions = MorionDocument.ReadWordRevisions(tracked);
byte[] accepted = MorionDocument.AcceptAllWordRevisions(tracked);
```

### 2. Excel 365 525 函式零 ZIP 記憶體求值與五萬列正向串流

```csharp
using Morion.Document;
using Morion.Document.Spreadsheet;

// 1. 零 ZIP 純記憶體跨表 Excel 365 公式求值（支援 525 個函式，含 LET/LAMBDA/XLOOKUP）
IReadOnlyList<InMemoryWorksheet> sheets =
[
    new("Main", [
        new(1, 1, SpreadsheetReadValueType.Number, "10", NumericValue: 10),
        new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=A1*3")
    ]),
    new("Summary", [
        new(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "=LET(x, Main!B1, x*2)")
    ])
];
var evaluated = SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets); // Summary!A1 == 60

// 2. 低記憶體正向串流寫入與讀取（五萬列以上不產生 DOM 記憶體膨脹）
using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook("telemetry.xlsx"))
{
    writer.BeginSheet("Telemetry", "RowId", "Metric", "Value");
    for (int i = 1; i <= 50_000; i++)
        writer.WriteRow(i, "latency_ms", i * 0.25);
    writer.Finish();
}

using StreamingWorkbookReader reader = MorionDocument.OpenStreamingWorkbookReader("telemetry.xlsx");
foreach (SpreadsheetRowData row in reader.StreamReadRows("Telemetry", hasHeaderRow: true))
{
    // 透過正向 XmlReader 逐列串流消費
}
```

### 3. 可組合 PDF（`PDF/A-3a`、`PDF/UA-1`、OCG）與零 Skia `PdfGraphics` 光柵化

```csharp
using Morion.Document;
using Morion.Document.Graphics;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Html;

// 引用 Morion.Document.Graphics 後即由 Morion.Graphics.SourceGen + RegisterIfUnset() 自動註冊預設後端
// 欲關閉自動註冊可於 .csproj 設定 <MorionAutoRegister>false</MorionAutoRegister>
byte[] pdf = MorionDocument.CreatePdf()
    .WithMetadata(m => m.Title("企業稽核報告").Author("Morion"))
    .WithPdfAConformance(PdfAConformanceLevel.PdfA3a)
    .WithPdfUaConformance("zh-TW", enable: true)
    .WithLinearization(true)
    .DefineLayer("guides", "Designer Guides", visibleByDefault: true)
    .Compose(body => body.Column(col =>
    {
        col.Item().SemanticHeading(1).Text("發票摘要",
            t => t.Bold().FontSize(18).FontFeature("smcp").FontFeature("tnum"));
        col.Item().OptionalLayer("guides").SemanticParagraph()
            .Text("受管 OCG 可選內容圖層。");
        col.Item().KeepTogether(card => card
            .Padding(12).Border(1, "#CBD5E1").Background("#F8FAFC")
            .Text("應付總額：$10,000.00"));
    }, spacingPt: 10))
    .ToBytes();

PdfConformanceAuditReport audit = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfUa1);

// 純託管 HTML5 + CSS3 -> PDF，以及零 Skia 頁面光柵化與像素差異熱力圖比對
byte[] htmlPdf = MorionDocument.ConvertHtmlToPdf(
    "<h1 style=\"color:#047857\">Invoice</h1><p>Pure-managed HTML5 + CSS3.</p>",
    new HtmlToPdfOptions { AutoBookmarksFromHeadings = true });
byte[] pngPage = await PdfGraphics.ToPngAsync(pdf, page: 1, dpi: 150.0);
var diff = await PdfGraphics.ComparePagesAsync(pdf, pdf, page: 1, dpi: 150.0);
```

### 4. 雙向 Markdown（`Morion.Document.Markdown`）與文件反編譯 C# 程式碼

```csharp
using Morion.Document;
using Morion.Document.Export;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;

// Markdown（CommonMark / GFM / LaTeX / 13 家族 Mermaid SVG）→ PDF 與 DOCX → 反向還原 Markdown
byte[] mdPdf = MorionMarkdownDocument.ConvertMarkdownToPdf(MarkdownBridgeGoldenSamples.RichMarkdownSample);
byte[] mdDocx = MorionMarkdownDocument.ConvertMarkdownToWord(MarkdownBridgeGoldenSamples.RichMarkdownSample);
DocumentToMarkdownResult roundTrip = MorionMarkdownDocument.ConvertToMarkdown(mdDocx);

// 將任意 OOXML 或 PDF 文件反編譯為可直接編譯之 Fluent C# 類別
DocumentCSharpExportResult cs = MorionDocument.ConvertToCSharp(mdDocx, new DocumentCSharpExportOptions
{
    CodeStyle = DocumentCSharpCodeStyle.CompleteClass,
    ImageMode = DocumentCSharpImageMode.ExternalFileReference,
    Namespace = "GeneratedDocuments",
    ClassName = "BriefFactory"
});
```

---

## 使用說明與指令指南（建置、測試、基準與文件生成）

> **上游套件來源說明：** `9 / 10` 個套件維持 **零外部 NuGet 相依**；僅 `Morion.Document.Graphics` 引用 `Morion.Graphics 1.1.1`（預設 `<PackageReference>`；傳入 `-p:UseLocalMorionGraphics=true` 可切換至兄弟工作區原始碼）。

### 建置、測試與 NuGet 打包

```powershell
# 建置全解決方案（Release，警告視為錯誤）
dotnet build .\MorionDocument.sln -c Release --nologo

# 執行全部 9 組 MSTest 單元測試套件（Release，含全部 6 組獨立隔離測試）
dotnet test .\MorionDocument.sln -c Release --no-build --nologo

# 依拓樸順序打包全部 10 個 NuGet 套件（v1.1.0 .nupkg 與 .snupkg）並執行測試
powershell -ExecutionPolicy Bypass -File .\scripts\Pack-And-Test.ps1
```

### 效能基準與互動式說明網站資料更新

```powershell
# 1. 建置基準測試專案（Release）
dotnet build .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --nologo

# 2. 執行全基準套件功能對等驗證（86 項方法）與 24 項保真度／公開標準一致性閘門（57/57 組向量）
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --verify
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --fidelity

# 3. 執行多核心批次併發吞吐矩陣與全 6 組 BenchmarkDotNet 速度及記憶體配置基準
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --batch-throughput
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --filter *

# 4. 重新產生 docs/api-data.js、docs/benchmarks-data.js、SVG 圖表與 BENCHMARKS*.md
powershell -ExecutionPolicy Bypass -File .\docs\generate-api-data.ps1
powershell -ExecutionPolicy Bypass -File .\docs\generate-benchmarks-data.ps1
```

### NativeAOT、低記憶體串流與 MSBuild 編譯開關

- **低記憶體正向串流熱路徑**：處理五萬列以上大型試算表時，優先採用 `MorionDocument.CreateStreamingWorkbook(...)` 與 `MorionDocument.OpenStreamingWorkbookReader(...)` 搭配無裝箱 `StreamingCellValue` 或顯式列轉換委派，避免整棵 `XDocument` 駐留記憶體。
- **SourceGen 編譯期自動註冊（`Morion.Document.Graphics`）**：引用 `Morion.Document.Graphics` 時，內附 `Morion.Graphics.SourceGen` 會以 `[assembly: MorionPluginInitializer]` 與 `RegisterIfUnset()` 自動掛載一次 `Morion.Graphics 1.1.1` 編解碼、點陣濾鏡、SVG 光柵器與 `MorionPdfRasterizer`（零反射、NativeAOT 安全、絕不覆寫自訂實作）；欲改為純手動初始化可於 `.csproj` 設定 `<MorionAutoRegister>false</MorionAutoRegister>`。

---

## 功能支援度對比（Morion Document vs Open XML SDK vs QuestPDF）

圖例：`◯` 完整／內建支援 · `△` 部分支援／需額外套件或手動操作底層 XML · `✕` 不支援

| 功能項目 | Morion Document | Open XML SDK | QuestPDF |
| :--- | :---: | :---: | :---: |
| 純託管 C#（零原生執行期動態庫） | ◯ | ◯ | ✕（內附原生 Skia／HarfBuzz） |
| 核心套件零外部 NuGet 相依 | ◯（`Morion.Document`） | △（`System.IO.Packaging`） | ✕ |
| NativeAOT 與裁剪安全（`AllowUnsafeBlocks=false`） | ◯ | △（部分路徑含反射） | ✕（依賴原生 C++ 動態庫） |
| 流暢式 Word／Excel／PowerPoint 建立與結構化讀取 | ◯ | △（僅底層 XML DOM） | ✕ |
| 原生 Word 追蹤修訂（`w:ins` / `w:del`）與零反射套版 | ◯ | △（需手動組裝 XML） | ✕ |
| 525 函式 Excel 365 AST 引擎與零 ZIP 記憶體求值 | ◯ | ✕ | ✕ |
| 低記憶體正向 Excel 串流讀寫 | ◯ | △（`OpenXmlWriter` / `Reader`） | ✕ |
| 跨格式 LaTeX ⇄ ECMA-376 OMML 與純向量 PDF 數學公式 | ◯ | △（僅底層 OMML 節點類別） | ✕ |
| 可組合 PDF 1.7 / 2.0 排版與純託管 HTML5 → PDF | ◯ | ✕ | △（可組合排版；無 HTML5） |
| PDF/A（`1b`–`4e`）、PDF/UA-1/2 預檢、OCG、PAdES 與真密文 | ◯ | ✕ | △（支援 PDF/A 與標籤；無 PAdES／密文） |
| 雙向 OOXML ⇄ PDF 轉檔與文件反編譯 C# 程式碼 | ◯ | ✕ | ✕ |
| 雙向 Markdown／13 家族 Mermaid／LaTeX 橋接 | ◯（`Morion.Document.Markdown`） | ✕ | ✕ |
| 可抽換零 Skia PDF 光柵化與像素差異熱力圖 | ◯（`Morion.Document.Graphics`） | ✕ | △（依賴原生 Skia 匯出點陣圖） |

---

## 贊助支持

如果 Morion Document 對你有幫助，歡迎贊助支持持續開發：[Support .Morion. ❤️](https://ko-fi.com/morionl)

---

## 授權條款

採用 [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE)（`LicenseRef-MITNC-1.0`）授權釋出。Copyright (c) 2026 Morion.
