<p align="center">
  <a href="BENCHMARKS.md">English</a> | <strong>繁體中文</strong> | <a href="README.zh-TW.md">README（繁體中文）</a> | <a href="docs/benchmarks.html">互動式效能基準網頁</a>
</p>

# Morion Document v1.1.0 — BenchmarkDotNet 效能基準、視覺保真度與公開標準評測報告

> **報告目的**：使用 **BenchmarkDotNet**（`[MemoryDiagnoser]` + `[ThreadingDiagnoser]`、`Median P50` + `P95`）在受控且公平的 Release 環境下，量化比較 **Morion Document v1.1.0** 三大純託管套件與業界主流外部函式庫之**速度（Speed）**與**資源效率（Memory / GC / Threading）**，由 [`docs/generate-benchmarks-data.ps1`](docs/generate-benchmarks-data.ps1) 依據真實測試報表自動產出。

## 1. 測試摘要與基本資訊

| 項目 | 內容 |
| :--- | :--- |
| **測試日期** | `2026-12-30` |
| **測試執行環境** | `Morion.Document.Benchmarks` 自動化基準套件（`-c Release`，無附加 Debugger） |
| **基準版本 (Baselines)** | `DocumentFormat.OpenXml 3.5.1.0`、`QuestPDF 2026.9.2.0`、`UglyToad.PdfPig 1.7.0-custom-5`、`SkiaSharp 4.156.0.0`、`Markdig 0.40.0.0` |
| **受測版本 (Candidate)** | `Morion.Document v1.1.0`、`Morion.Document.Graphics v1.1.0`、`Morion.Document.Markdown v1.1.0`（`net10.0` · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · 0 原生相依） |
| **測試目標** | 驗證純 C# 14 零原生相依文件引擎在 PDF 排版／解析／無損編修、OOXML（Word / Excel 萬列串流 / 525 公式 / PowerPoint / OMML）、零 Skia 頁面光柵化與雙向 Markdown 橋接之速度、尾端延遲與 GC 配置效率 |
| **最終結論** | **[x] 採用 Candidate** / [ ] 維持 Baseline / [ ] 無顯著差異 / [ ] 需進一步調查 |

- **跨七大領域整體速度（全部 37 個外部基準對比場景）**：Morion 在 **`35 / 37`** 個對比場景快於或持平外部基準，整體幾何平均加速比達 **`5.12×`**（涵蓋 `6` 套基準套件、`44` 個場景、`86` 項 BenchmarkDotNet 實測；代表性領先場景：**`52.22×`** `Pdf_Read_1Page_Invoice`、**`27.25×`** `Pdf_Dashboard_12Cards`、**`22.87×`** `Word_Create_Large_200Rows`、**`20.49×`** `Pdf_Read_100Rows_Report`）。
- **記憶體配置與執行緒競爭效率**：跨對比場景之託管配置幾何平均比值（`Alloc Ratio`）為 **`0.37`**（且 QuestPDF 與 SkiaSharp 的原生 Skia/HarfBuzz C++ 非託管堆積不會計入 .NET `[MemoryDiagnoser]`，而 Morion 則為 100% 純託管可追蹤記憶體與 **0 原生洩漏**）；穩態單執行緒操作之 `Lock Contentions` 趨近於 **`0.0000`**。
- **輸出等價性、視覺保真度與公開標準（`--verify` + `--fidelity`）**：全部 **86 個基準方法** 100% 通過輸出驗證，且 **`24 / 24 PASS`** 通過硬閘門（`18/18` 項視覺與結構保真度閘門 + `6/6` 套公開標準共 `57/57` 組測試向量）。

<p align="center">
  <img src="docs/assets/benchmark_speedup_zh_tw.svg" alt="Morion Document v1.1.0 七大領域效能基準對照圖" width="100%" />
</p>

## 2. 測試環境與公平性檢核

### 2.1 BenchmarkDotNet 系統環境摘要

```text
BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10253)
AMD Ryzen 7 9800X3D 4.70GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  Job-IJPESX : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4

IterationCount=5  LaunchCount=1  WarmupCount=3
```

### 2.2 公平性與防雜訊檢核（Checklist）

- [x] **正確性先行（Correctness First）**：全部 86 個 `[Benchmark]` 方法皆已通過 `--verify` 輸出等價性驗證、`MorionDocument.Validate(...)`、Microsoft 365 `OpenXmlValidator` 與 `--fidelity` 18 項保真度硬閘門。
- [x] **最佳化建置模式**：一律透過 `-c Release` 建置並於無附加 Debugger 之獨立處理序執行。
- [x] **一致輸入與明確基準**：所有對比場景皆共用固定確定性輸入資料，並於外部對照方法標記 `[Benchmark(Baseline = true)]`（`Ratio = 1.00`）。
- [x] **防死碼消除（Anti-DCE）**：所有 `[Benchmark]` 方法皆回傳實際產出之 `byte[]` 或聚合字元／儲存格／像素雜湊計數，杜絕 JIT 死碼消除與常數折疊。
- [x] **冷熱啟動分離與統計顯著性**：採用 BenchmarkDotNet 獨立 Warmup 暖機後進入穩態量測；凡 `|Mean - BaselineMean| <= max(Error, BaselineError)` 落於誤差範圍內者，一律如實標註為**「無顯著差異」**。
- [x] **雙維度診斷器完整啟用**：全面掛載 `[MemoryDiagnoser]`、`[ThreadingDiagnoser]`、`[RankColumn]`、`StatisticColumn.Median`（P50）與 `StatisticColumn.P95` 尾端延遲。

## 3. 七大文件領域加速與配置效率總覽（無稀釋分開統計）

| 文件領域 | 對比場景數 (`n`) | Morion 幾何平均加速 | 加速區間 | 勝出／持平數 | 託管配置比幾何平均 (`Alloc Ratio`) | 對比外部基準函式庫 |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **PDF 1.7 / 2.0 排版與解析** | `8` | **13.01×** | `5.86–52.22×` | `8/8` | `0.34×` | QuestPDF / PdfPig |
| **Word (.docx) 文件引擎** | `6` | **6.67×** | `2.94–22.87×` | `6/6` | `0.44×` | DocumentFormat.OpenXml |
| **Excel 與 525 公式引擎** | `6` | **4.99×** | `2.77–7.97×` | `6/6` | `0.13×` | DocumentFormat.OpenXml |
| **零 Skia 光柵化與像素比對** | `5` | **4.46×** | `1.57–11.79×` | `5/5` | `0.59×` | SkiaSharp 4.x CPU |
| **PowerPoint (.pptx) 簡報** | `4` | **3.78×** | `3.19–4.54×` | `4/4` | `0.31×` | DocumentFormat.OpenXml |
| **數學公式與 OMML** | `2` | **3.36×** | `1.03–10.95×` | `2/2` | `0.20×` | DocumentFormat.OpenXml.Math |
| **雙向 Markdown 橋接** | `6` | **1.85×** | `0.29–6.66×` | `4/6` | `0.87×` | Markdig / QuestPDF / OpenXml / PdfPig |
| **跨領域整體幾何平均** | **`37`** | **5.12×** | — | **`35/37`** | **`0.37×`** | 全部 5 套外部基準函式庫 |

## 4. 核心量化指標完整對照表（全部 6 套件 · 44 場景 · 86 項實測）

> **閱讀說明**：`Ratio` 以各場景外部基準方法為 `1.00`；`Gen0 / Gen1 / Gen2` 為每 1,000 次操作觸發之 GC 次數（`-` 代表 `0`）；`Work Items / Locks` 來自 `[ThreadingDiagnoser]`（每操作平均執行緒池工作項目與鎖競爭次數）；若與基準差距落於 `Error` 誤差範圍內則標註為**「無顯著差異」**。

### PDF 排版與解析 (`10` 場景)

#### PDF 排版與解析 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_QuestPDF` (QuestPDF) | 2.24 ms | 890.855 μs | 231.352 μs | 2.27 ms | 2.44 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_Morion` (Morion.Document) | 82.11 μs | 8.330 μs | 2.163 μs | 81.36 μs | 84.76 μs | 0.04 | 0.00 | **27.25×** |
| `Pdf_HtmlToPdf_50Rows` | `Pdf_HtmlToPdf_Morion` (Morion.Document) | 748.04 μs | 62.134 μs | 16.136 μs | 756.22 μs | 759.04 μs | - | - | 獨立能力 |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_QuestPDF` (QuestPDF) | 4.05 ms | 532.544 μs | 138.300 μs | 4.08 ms | 4.22 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_Morion` (Morion.Document) | 361.97 μs | 41.307 μs | 10.727 μs | 362.62 μs | 372.89 μs | 0.09 | 0.00 | **11.20×** |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Linearize_AnnexF_Morion` (Morion.Document) | 48.68 μs | 8.571 μs | 2.226 μs | 48.03 μs | 51.38 μs | - | - | 獨立能力 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Redact_ContentStrip_Morion` (Morion.Document) | 891.49 μs | 416.223 μs | 108.092 μs | 842.42 μs | 1.04 ms | - | - | 獨立能力 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_TextPatch_Lossless_Morion` (Morion.Document) | 1.26 ms | 429.710 μs | 111.594 μs | 1.27 ms | 1.36 ms | - | - | 獨立能力 |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_PdfPig` (PdfPig) | 10.48 ms | 1.85 ms | 480.924 μs | 10.56 ms | 10.95 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_Morion` (Morion.Document) | 511.53 μs | 24.027 μs | 3.718 μs | 511.20 μs | 515.63 μs | 0.05 | 0.00 | **20.49×** |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_PdfPig` (PdfPig) | 8.08 ms | 240.622 μs | 62.489 μs | 8.05 ms | 8.16 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_Morion` (Morion.Document) | 154.73 μs | 16.478 μs | 2.550 μs | 154.29 μs | 157.58 μs | 0.02 | 0.00 | **52.22×** |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_PdfPig` (PdfPig) | 21.67 ms | 5.97 ms | 1.55 ms | 21.35 ms | 23.65 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_Morion` (Morion.Document) | 2.60 ms | 184.968 μs | 48.036 μs | 2.58 ms | 2.66 ms | 0.12 | 0.01 | **8.32×** |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_QuestPDF` (QuestPDF) | 9.02 ms | 1.04 ms | 160.398 μs | 9.08 ms | 9.14 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_Morion` (Morion.Document) | 1.26 ms | 42.452 μs | 6.570 μs | 1.25 ms | 1.26 ms | 0.14 | 0.00 | **7.19×** |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_QuestPDF` (QuestPDF) | 44.46 ms | 8.35 ms | 2.17 ms | 43.22 ms | 47.31 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_Morion` (Morion.Document) | 6.20 ms | 832.257 μs | 216.135 μs | 6.12 ms | 6.47 ms | 0.14 | 0.01 | **7.17×** |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_QuestPDF` (QuestPDF) | 7.64 ms | 663.152 μs | 102.624 μs | 7.67 ms | 7.72 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_Morion` (Morion.Document) | 1.30 ms | 150.101 μs | 38.981 μs | 1.29 ms | 1.35 ms | 0.17 | 0.01 | **5.86×** |

#### PDF 排版與解析 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_QuestPDF` (QuestPDF) | 1.9531 | - | - | 187.1 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_Morion` (Morion.Document) | 1.8311 | - | - | 93.7 KB | 0.50 | 0.0000 | 0.0000 |
| `Pdf_HtmlToPdf_50Rows` | `Pdf_HtmlToPdf_Morion` (Morion.Document) | 17.5781 | 11.7188 | - | 910.1 KB | - | 0.0000 | 0.0000 |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_QuestPDF` (QuestPDF) | - | - | - | 260.8 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_Morion` (Morion.Document) | 4.3945 | 0.4883 | - | 228.1 KB | 0.87 | 0.0000 | 0.0000 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Linearize_AnnexF_Morion` (Morion.Document) | 4.1504 | 0.4883 | - | 214.2 KB | - | 0.0000 | 0.0000 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Redact_ContentStrip_Morion` (Morion.Document) | 19.5313 | 7.8125 | - | 1.03 MB | - | 0.0000 | 0.0000 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_TextPatch_Lossless_Morion` (Morion.Document) | 25.3906 | 9.7656 | - | 1.26 MB | - | 0.0000 | 0.0000 |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_PdfPig` (PdfPig) | 250.0000 | 218.7500 | 62.5000 | 13.08 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_Morion` (Morion.Document) | 17.5781 | 7.8125 | - | 864.6 KB | 0.06 | 0.0000 | 0.0000 |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_PdfPig` (PdfPig) | 187.5000 | 171.8750 | 62.5000 | 9.68 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_Morion` (Morion.Document) | 4.8828 | 1.4648 | - | 246.2 KB | 0.02 | 0.0000 | 0.0000 |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_PdfPig` (PdfPig) | 687.5000 | 343.7500 | 93.7500 | 32.76 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_Morion` (Morion.Document) | 85.9375 | 70.3125 | - | 4.12 MB | 0.13 | 0.0000 | 0.0000 |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_QuestPDF` (QuestPDF) | - | - | - | 495.9 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_Morion` (Morion.Document) | 9.7656 | 3.9063 | - | 507.6 KB | 1.02 | 0.0000 | 0.0000 |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_QuestPDF` (QuestPDF) | - | - | - | 1.89 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_Morion` (Morion.Document) | 39.0625 | 31.2500 | - | 2.23 MB | 1.18 | 0.0000 | 0.0000 |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_QuestPDF` (QuestPDF) | - | - | - | 423.2 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_Morion` (Morion.Document) | 15.6250 | 3.9063 | - | 1.01 MB | 2.45 | 0.0000 | 0.0000 |

### Word 文件引擎 (`6` 場景)

#### Word 文件引擎 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_OpenXmlSdk` (Open XML SDK) | 1.68 ms | 223.985 μs | 34.662 μs | 1.66 ms | 1.72 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_Morion` (Morion.Document) | 73.23 μs | 1.044 μs | 162.0 ns | 73.20 μs | 73.41 μs | 0.04 | 0.00 | **22.87×** |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_OpenXmlSdk` (Open XML SDK) | 226.38 μs | 12.523 μs | 3.252 μs | 226.99 μs | 230.20 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_Morion` (Morion.Document) | 23.26 μs | 425.0 ns | 110.0 ns | 23.32 μs | 23.35 μs | 0.10 | 0.00 | **9.73×** |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_OpenXmlSdk` (Open XML SDK) | 3.78 ms | 908.382 μs | 235.904 μs | 3.88 ms | 3.98 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_Morion` (Morion.Document) | 834.06 μs | 437.783 μs | 67.747 μs | 836.68 μs | 903.36 μs | 0.22 | 0.02 | **4.53×** |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_OpenXmlSdk` (Open XML SDK) | 3.42 ms | 34.982 μs | 5.414 μs | 3.42 ms | 3.42 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_Morion` (Morion.Document) | 1.16 ms | 868.609 μs | 225.575 μs | 1.06 ms | 1.46 ms | 0.34 | 0.06 | **2.94×** |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_OpenXmlSdk` (Open XML SDK) | 1.04 ms | 894.000 μs | 138.347 μs | 1.00 ms | 1.21 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_Morion` (Morion.Document) | 182.10 μs | 119.757 μs | 18.533 μs | 175.28 μs | 204.61 μs | 0.17 | 0.03 | 5.74×（無顯著差異） |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_OpenXmlSdk` (Open XML SDK) | 980.61 μs | 1.77 ms | 459.163 μs | 1.01 ms | 1.47 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_Morion` (Morion.Document) | 189.84 μs | 67.774 μs | 17.601 μs | 186.43 μs | 209.49 μs | 0.19 | 0.12 | 5.17×（無顯著差異） |

#### Word 文件引擎 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_OpenXmlSdk` (Open XML SDK) | 109.3750 | 109.3750 | 109.3750 | 1.53 MB | 1.00 | 0.0000 | 0.0000 |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_Morion` (Morion.Document) | 1.5869 | 0.2441 | - | 79.3 KB | 0.05 | 0.0000 | 0.0000 |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_OpenXmlSdk` (Open XML SDK) | 4.8828 | 1.9531 | - | 246.6 KB | 1.00 | 0.0000 | 0.0000 |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_Morion` (Morion.Document) | 0.5188 | - | - | 26.7 KB | 0.11 | 0.0000 | 0.0000 |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_OpenXmlSdk` (Open XML SDK) | 31.2500 | 15.6250 | - | 1.74 MB | 1.00 | 0.0000 | 0.0000 |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_Morion` (Morion.Document) | 35.1563 | 23.4375 | - | 1.79 MB | 1.03 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_OpenXmlSdk` (Open XML SDK) | 46.8750 | 31.2500 | - | 2.24 MB | 1.00 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_Morion` (Morion.Document) | 46.8750 | 31.2500 | - | 2.43 MB | 1.08 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_OpenXmlSdk` (Open XML SDK) | 7.8125 | - | - | 502.0 KB | 1.00 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_Morion` (Morion.Document) | 9.7656 | 3.9063 | - | 514.5 KB | 1.02 | 0.0000 | 0.0000 |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_OpenXmlSdk` (Open XML SDK) | 3.9063 | - | - | 363.3 KB | 1.00 | 0.0000 | 0.0000 |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_Morion` (Morion.Document) | 7.8125 | 1.9531 | - | 405.8 KB | 1.12 | 0.0000 | 0.0000 |

### Excel 與 525 公式 (`9` 場景)

#### Excel 與 525 公式 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Excel_Create_100Rows` | `Excel_Create_100Rows_OpenXmlSdk` (Open XML SDK) | 431.38 μs | 51.595 μs | 13.399 μs | 430.90 μs | 445.81 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Excel_Create_100Rows` | `Excel_Create_100Rows_Morion` (Morion.Document) | 70.40 μs | 3.464 μs | 536.0 ns | 70.35 μs | 70.99 μs | 0.16 | 0.00 | **6.13×** |
| `Excel_Create_500Rows` | `Excel_Create_500Rows_OpenXmlSdk` (Open XML SDK) | 2.36 ms | 714.228 μs | 185.483 μs | 2.46 ms | 2.53 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Excel_Create_500Rows` | `Excel_Create_500Rows_Morion` (Morion.Document) | 296.68 μs | 136.302 μs | 35.397 μs | 297.41 μs | 340.82 μs | 0.13 | 0.02 | **7.97×** |
| `Excel_Formula_Catalog_525Functions` | `Excel_Formula_CatalogSearch_525_Morion` (Morion.Document) | 40.46 μs | 2.984 μs | 462.0 ns | 40.49 μs | 40.86 μs | - | - | 獨立能力 |
| `Excel_Formula_Eval_1000Cells` | `Excel_Formula_InMemory_1000Cells_Morion` (Morion.Document) | 623.66 μs | 50.900 μs | 13.218 μs | 617.98 μs | 639.68 μs | - | - | 獨立能力 |
| `Excel_Formula_Eval_50Cells` | `Excel_Formula_InMemory_50Cells_Morion` (Morion.Document) | 26.03 μs | 2.668 μs | 693.0 ns | 26.10 μs | 26.82 μs | - | - | 獨立能力 |
| `Excel_Formula_Eval_50Cells` | `Excel_Formula_PackageRecalc_50Cells_Morion` (Morion.Document) | 952.72 μs | 1.10 ms | 169.588 μs | 894.84 μs | 1.16 ms | - | - | 獨立能力 |
| `Excel_Read_500Rows` | `Excel_Read_500Rows_OpenXmlSdk` (Open XML SDK) | 3.76 ms | 1.21 ms | 313.387 μs | 3.65 ms | 4.19 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Excel_Read_500Rows` | `Excel_Read_500Rows_Morion` (Morion.Document) | 932.30 μs | 419.354 μs | 108.905 μs | 879.40 μs | 1.08 ms | 0.25 | 0.03 | **4.04×** |
| `Excel_StreamRead_10kRows` | `Excel_StreamRead_10kRows_OpenXmlSdk` (Open XML SDK) | 36.44 ms | 6.70 ms | 1.74 ms | 36.98 ms | 38.12 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Excel_StreamRead_10kRows` | `Excel_StreamRead_10kRows_Morion` (Morion.Document) | 13.16 ms | 3.79 ms | 586.876 μs | 13.30 ms | 13.66 ms | 0.36 | 0.02 | **2.77×** |
| `Excel_StreamWrite_10kRows` | `Excel_StreamWrite_10kRows_OpenXmlSdk` (Open XML SDK) | 28.76 ms | 4.97 ms | 1.29 ms | 28.93 ms | 30.00 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Excel_StreamWrite_10kRows` | `Excel_StreamWrite_10kRows_Morion` (Morion.Document) | 4.71 ms | 150.715 μs | 39.140 μs | 4.72 ms | 4.75 ms | 0.16 | 0.01 | **6.11×** |
| `Excel_StreamWrite_1kRows` | `Excel_StreamWrite_1kRows_OpenXmlSdk` (Open XML SDK) | 2.49 ms | 255.154 μs | 39.485 μs | 2.50 ms | 2.53 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Excel_StreamWrite_1kRows` | `Excel_StreamWrite_1kRows_Morion` (Morion.Document) | 541.89 μs | 96.956 μs | 25.179 μs | 527.64 μs | 572.59 μs | 0.22 | 0.01 | **4.60×** |

#### Excel 與 525 公式 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Excel_Create_100Rows` | `Excel_Create_100Rows_OpenXmlSdk` (Open XML SDK) | 12.6953 | 5.8594 | - | 643.3 KB | 1.00 | 0.0000 | 0.0000 |
| `Excel_Create_100Rows` | `Excel_Create_100Rows_Morion` (Morion.Document) | 1.4648 | 0.1221 | - | 73.1 KB | 0.11 | 0.0000 | 0.0000 |
| `Excel_Create_500Rows` | `Excel_Create_500Rows_OpenXmlSdk` (Open XML SDK) | 89.8438 | 89.8438 | 89.8438 | 2.64 MB | 1.00 | 0.0000 | 0.0000 |
| `Excel_Create_500Rows` | `Excel_Create_500Rows_Morion` (Morion.Document) | 2.4414 | - | - | 141.7 KB | 0.05 | 0.0000 | 0.0000 |
| `Excel_Formula_Catalog_525Functions` | `Excel_Formula_CatalogSearch_525_Morion` (Morion.Document) | 0.4883 | - | - | 25.5 KB | - | 0.0000 | 0.0000 |
| `Excel_Formula_Eval_1000Cells` | `Excel_Formula_InMemory_1000Cells_Morion` (Morion.Document) | 8.7891 | 4.8828 | - | 451.5 KB | - | 0.0000 | 0.0000 |
| `Excel_Formula_Eval_50Cells` | `Excel_Formula_InMemory_50Cells_Morion` (Morion.Document) | 0.7019 | 0.0610 | - | 35.7 KB | - | 0.0000 | 0.0000 |
| `Excel_Formula_Eval_50Cells` | `Excel_Formula_PackageRecalc_50Cells_Morion` (Morion.Document) | 11.7188 | 3.9063 | - | 731.2 KB | - | 0.0000 | 0.0000 |
| `Excel_Read_500Rows` | `Excel_Read_500Rows_OpenXmlSdk` (Open XML SDK) | 31.2500 | - | - | 2.96 MB | 1.00 | 0.0000 | 0.0000 |
| `Excel_Read_500Rows` | `Excel_Read_500Rows_Morion` (Morion.Document) | 27.3438 | 27.3438 | 27.3438 | 1.36 MB | 0.46 | 0.0000 | 0.0000 |
| `Excel_StreamRead_10kRows` | `Excel_StreamRead_10kRows_OpenXmlSdk` (Open XML SDK) | 333.3333 | - | - | 26.39 MB | 1.00 | 0.0000 | 0.0000 |
| `Excel_StreamRead_10kRows` | `Excel_StreamRead_10kRows_Morion` (Morion.Document) | 312.5000 | 15.6250 | - | 15.13 MB | 0.57 | 0.0000 | 0.0000 |
| `Excel_StreamWrite_10kRows` | `Excel_StreamWrite_10kRows_OpenXmlSdk` (Open XML SDK) | 1468.7500 | 1093.7500 | 1062.5000 | 26.65 MB | 1.00 | 0.0000 | 0.0000 |
| `Excel_StreamWrite_10kRows` | `Excel_StreamWrite_10kRows_Morion` (Morion.Document) | 250.0000 | 250.0000 | 250.0000 | 1,001.8 KB | 0.04 | 0.0000 | 0.0000 |
| `Excel_StreamWrite_1kRows` | `Excel_StreamWrite_1kRows_OpenXmlSdk` (Open XML SDK) | 246.0938 | 246.0938 | 246.0938 | 2.93 MB | 1.00 | 0.0000 | 0.0000 |
| `Excel_StreamWrite_1kRows` | `Excel_StreamWrite_1kRows_Morion` (Morion.Document) | 30.2734 | 30.2734 | 30.2734 | 200.5 KB | 0.07 | 0.0000 | 0.0000 |

### PowerPoint 簡報 (`4` 場景)

#### PowerPoint 簡報 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `PowerPoint_Create_10Slides` | `PowerPoint_Create_10Slides_OpenXmlSdk` (Open XML SDK) | 445.455 μs | 34.9483 μs | 5.4083 μs | 445.062 μs | 450.934 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `PowerPoint_Create_10Slides` | `PowerPoint_Create_10Slides_Morion` (Morion.Document) | 139.802 μs | 5.8583 μs | 906.6 ns | 139.534 μs | 140.885 μs | 0.31 | 0.00 | **3.19×** |
| `PowerPoint_Create_30Slides` | `PowerPoint_Create_30Slides_OpenXmlSdk` (Open XML SDK) | 1.46 ms | 274.6857 μs | 71.3350 μs | 1.44 ms | 1.55 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PowerPoint_Create_30Slides` | `PowerPoint_Create_30Slides_Morion` (Morion.Document) | 321.386 μs | 10.6376 μs | 2.7625 μs | 320.724 μs | 324.926 μs | 0.22 | 0.01 | **4.54×** |
| `PowerPoint_Read_10Slides` | `PowerPoint_Read_10Slides_OpenXmlSdk` (Open XML SDK) | 1.90 ms | 270.0948 μs | 41.7975 μs | 1.89 ms | 1.95 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PowerPoint_Read_10Slides` | `PowerPoint_Read_10Slides_Morion` (Morion.Document) | 459.110 μs | 136.8624 μs | 35.5427 μs | 443.860 μs | 498.308 μs | 0.24 | 0.02 | **4.14×** |
| `PowerPoint_Read_30Slides` | `PowerPoint_Read_30Slides_OpenXmlSdk` (Open XML SDK) | 4.37 ms | 1.19 ms | 309.2431 μs | 4.19 ms | 4.78 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PowerPoint_Read_30Slides` | `PowerPoint_Read_30Slides_Morion` (Morion.Document) | 1.29 ms | 874.7624 μs | 135.3705 μs | 1.33 ms | 1.39 ms | 0.29 | 0.03 | **3.40×** |

#### PowerPoint 簡報 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `PowerPoint_Create_10Slides` | `PowerPoint_Create_10Slides_OpenXmlSdk` (Open XML SDK) | 9.7656 | 3.9063 | - | 533.0 KB | 1.00 | 0.0000 | 0.0000 |
| `PowerPoint_Create_10Slides` | `PowerPoint_Create_10Slides_Morion` (Morion.Document) | 1.4648 | - | - | 82.2 KB | 0.15 | 0.0000 | 0.0000 |
| `PowerPoint_Create_30Slides` | `PowerPoint_Create_30Slides_OpenXmlSdk` (Open XML SDK) | 27.3438 | 21.4844 | - | 1.43 MB | 1.00 | 0.0000 | 0.0000 |
| `PowerPoint_Create_30Slides` | `PowerPoint_Create_30Slides_Morion` (Morion.Document) | 3.4180 | - | - | 169.6 KB | 0.12 | 0.0000 | 0.0000 |
| `PowerPoint_Read_10Slides` | `PowerPoint_Read_10Slides_OpenXmlSdk` (Open XML SDK) | 31.2500 | 7.8125 | - | 1.83 MB | 1.00 | 0.0000 | 0.0000 |
| `PowerPoint_Read_10Slides` | `PowerPoint_Read_10Slides_Morion` (Morion.Document) | 27.3438 | 1.9531 | - | 1.37 MB | 0.75 | 0.0000 | 0.0000 |
| `PowerPoint_Read_30Slides` | `PowerPoint_Read_30Slides_OpenXmlSdk` (Open XML SDK) | 78.1250 | 31.2500 | - | 4.30 MB | 1.00 | 0.0000 | 0.0000 |
| `PowerPoint_Read_30Slides` | `PowerPoint_Read_30Slides_Morion` (Morion.Document) | 54.6875 | 39.0625 | - | 2.96 MB | 0.69 | 0.0000 | 0.0000 |

### 數學公式與 OMML (`3` 場景)

#### 數學公式與 OMML — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Math_Omml_Decode_12Presets` | `Math_Omml_ExtractRuns_OpenXmlSdk` (Open XML SDK) | 180.524 μs | 12.8890 μs | 1.9946 μs | 180.247 μs | 182.789 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Math_Omml_Decode_12Presets` | `Math_OmmlToLatex_12Presets_Morion` (Morion.Document) | 16.486 μs | 8.9978 μs | 2.3367 μs | 16.314 μs | 19.524 μs | 0.09 | 0.01 | **10.95×** |
| `Math_Omml_Encode_12Presets` | `Math_Omml_ParseDom_OpenXmlSdk` (Open XML SDK) | 9.636 μs | 3.4444 μs | 894.5 ns | 9.214 μs | 10.796 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Math_Omml_Encode_12Presets` | `Math_LatexToOmml_12Presets_Morion` (Morion.Document) | 9.344 μs | 370.1 ns | 57.3 ns | 9.339 μs | 9.407 μs | 0.97 | 0.08 | 1.03×（無顯著差異） |
| `Math_PdfVectorEquations_4Presets` | `Math_ApplyPdfEquations_Morion` (Morion.Document) | 172.465 μs | 179.3062 μs | 46.5652 μs | 160.033 μs | 234.994 μs | - | - | 獨立能力 |

#### 數學公式與 OMML — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Math_Omml_Decode_12Presets` | `Math_Omml_ExtractRuns_OpenXmlSdk` (Open XML SDK) | 8.0566 | 0.4883 | - | 397.6 KB | 1.00 | 0.0000 | 0.0000 |
| `Math_Omml_Decode_12Presets` | `Math_OmmlToLatex_12Presets_Morion` (Morion.Document) | 0.9308 | - | - | 45.9 KB | 0.12 | 0.0000 | 0.0000 |
| `Math_Omml_Encode_12Presets` | `Math_Omml_ParseDom_OpenXmlSdk` (Open XML SDK) | 2.5635 | 0.0916 | - | 126.1 KB | 1.00 | 0.0000 | 0.0000 |
| `Math_Omml_Encode_12Presets` | `Math_LatexToOmml_12Presets_Morion` (Morion.Document) | 0.8698 | - | - | 43.0 KB | 0.34 | 0.0000 | 0.0000 |
| `Math_PdfVectorEquations_4Presets` | `Math_ApplyPdfEquations_Morion` (Morion.Document) | 3.9063 | - | - | 203.9 KB | - | 0.0000 | 0.0000 |

### 純軟光柵化與比對 (`5` 場景)

#### 純軟光柵化與比對 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_SkiaSharp` (SkiaSharp CPU) | 25.385 ms | 3.0509 ms | 792.30 μs | 25.522 ms | 26.091 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_MorionGraphics` (Morion.Document.Graphics) | 7.571 ms | 1.1184 ms | 290.50 μs | 7.665 ms | 7.868 ms | 0.30 | 0.01 | **3.35×** |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_SkiaSharp` (SkiaSharp CPU) | 13.660 ms | 5.2241 ms | 808.40 μs | 13.917 ms | 14.268 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_MorionGraphics` (Morion.Document.Graphics) | 8.680 ms | 695.90 μs | 180.70 μs | 8.796 ms | 8.814 ms | 0.64 | 0.04 | 1.57×（無顯著差異） |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_SkiaSharp` (SkiaSharp CPU) | 38.035 ms | 5.6575 ms | 1.4692 ms | 38.707 ms | 39.471 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_MorionGraphics` (Morion.Document.Graphics) | 3.225 ms | 1.0342 ms | 160.00 μs | 3.194 ms | 3.410 ms | 0.08 | 0.00 | **11.79×** |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_SkiaSharp` (SkiaSharp CPU) | 70.967 ms | 13.2429 ms | 2.0494 ms | 71.475 ms | 72.686 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_MorionGraphics` (Morion.Document.Graphics) | 11.137 ms | 954.80 μs | 247.90 μs | 11.122 ms | 11.444 ms | 0.16 | 0.01 | **6.37×** |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_SkiaSharp` (SkiaSharp CPU) | 23.329 ms | 1.8937 ms | 491.80 μs | 23.130 ms | 23.946 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_MorionGraphics` (Morion.Document.Graphics) | 5.196 ms | 648.30 μs | 168.40 μs | 5.263 ms | 5.355 ms | 0.22 | 0.01 | **4.49×** |

#### 純軟光柵化與比對 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_SkiaSharp` (SkiaSharp CPU) | - | - | - | 2.94 MB | 1.00 | 0.0000 | 0.0000 |
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 117.3 KB | 0.04 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_SkiaSharp` (SkiaSharp CPU) | - | - | - | 124.7 KB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 172.0 KB | 1.38 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_SkiaSharp` (SkiaSharp CPU) | 153.8462 | 153.8462 | 153.8462 | 33.21 MB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_MorionGraphics` (Morion.Document.Graphics) | 234.3750 | 234.3750 | 234.3750 | 33.19 MB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_SkiaSharp` (SkiaSharp CPU) | - | - | - | 290.2 KB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 330.4 KB | 1.14 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_SkiaSharp` (SkiaSharp CPU) | - | - | - | 171.8 KB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 191.2 KB | 1.11 | 0.0000 | 0.0000 |

### 雙向 Markdown 橋接 (`7` 場景)

#### 雙向 Markdown 橋接 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Markdown_ToExcel_Pptx_CSharp` | `Markdown_ToPresentation_Morion` (Morion.Document.Markdown) | 360.667 μs | 363.4281 μs | 94.3811 μs | 315.774 μs | 488.543 μs | - | - | 獨立能力 |
| `Markdown_ToExcel_Pptx_CSharp` | `Markdown_ToWorkbook_Morion` (Morion.Document.Markdown) | 573.774 μs | 116.8288 μs | 30.3401 μs | 554.634 μs | 609.054 μs | - | - | 獨立能力 |
| `Markdown_ToExcel_Pptx_CSharp` | `Markdown_ToCSharp_Morion` (Morion.Document.Markdown) | 732.799 μs | 481.8186 μs | 125.1268 μs | 736.612 μs | 874.381 μs | - | - | 獨立能力 |
| `Markdown_ToHtml_LargeSpec` | `Markdown_ToHtml_Large_Markdig` (Markdig) | 515.994 μs | 145.4072 μs | 37.7618 μs | 504.259 μs | 558.194 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Markdown_ToHtml_LargeSpec` | `Markdown_ToHtml_Large_Morion` (Morion.Document.Markdown) | 250.878 μs | 38.9816 μs | 10.1234 μs | 251.644 μs | 262.708 μs | 0.49 | 0.04 | **2.06×** |
| `Markdown_ToHtml_RichDoc` | `Markdown_ToHtml_Markdig` (Markdig) | 9.610 μs | 670.4 ns | 103.8 ns | 9.621 μs | 9.711 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Markdown_ToHtml_RichDoc` | `Markdown_ToHtml_Morion` (Morion.Document.Markdown) | 13.327 μs | 2.7706 μs | 719.5 ns | 13.147 μs | 14.114 μs | 1.39 | 0.07 | **0.72×** |
| `Markdown_ToPdf_RichDoc` | `Markdown_ToPdf_MarkdigQuestPdf` (Markdig + QuestPDF) | 1.66 ms | 273.6577 μs | 42.3488 μs | 1.67 ms | 1.69 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Markdown_ToPdf_RichDoc` | `Markdown_ToPdf_Morion` (Morion.Document.Markdown) | 248.650 μs | 211.4906 μs | 54.9234 μs | 239.052 μs | 320.493 μs | 0.15 | 0.03 | **6.66×** |
| `Markdown_ToWord_RichDoc` | `Markdown_ToWord_MarkdigOpenXmlSdk` (Markdig + OpenXml) | 72.531 μs | 7.0007 μs | 1.8181 μs | 72.065 μs | 74.408 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Markdown_ToWord_RichDoc` | `Markdown_ToWord_Morion` (Morion.Document.Markdown) | 252.198 μs | 304.1403 μs | 78.9843 μs | 221.592 μs | 355.978 μs | 3.48 | 1.00 | 0.29×（無顯著差異） |
| `Reverse_DocxToMarkdown` | `Reverse_DocxToMd_OpenXmlSdk` (Open XML SDK) | 5.31 ms | 696.4326 μs | 180.8613 μs | 5.32 ms | 5.49 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Reverse_DocxToMarkdown` | `Reverse_DocxToMd_Morion` (Morion.Document.Markdown) | 1.74 ms | 803.5413 μs | 208.6771 μs | 1.70 ms | 1.95 ms | 0.33 | 0.04 | **3.04×** |
| `Reverse_PdfToMarkdown` | `Reverse_PdfToMd_PdfPig` (PdfPig) | 13.06 ms | 1.95 ms | 506.1941 μs | 12.87 ms | 13.69 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Reverse_PdfToMarkdown` | `Reverse_PdfToMd_Morion` (Morion.Document.Markdown) | 2.86 ms | 80.5103 μs | 20.9083 μs | 2.87 ms | 2.88 ms | 0.22 | 0.01 | **4.57×** |

#### 雙向 Markdown 橋接 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Markdown_ToExcel_Pptx_CSharp` | `Markdown_ToPresentation_Morion` (Morion.Document.Markdown) | 3.9063 | - | - | 233.0 KB | - | 0.0000 | 0.0000 |
| `Markdown_ToExcel_Pptx_CSharp` | `Markdown_ToWorkbook_Morion` (Morion.Document.Markdown) | 23.4375 | 7.8125 | - | 1.30 MB | - | 0.0000 | 0.0000 |
| `Markdown_ToExcel_Pptx_CSharp` | `Markdown_ToCSharp_Morion` (Morion.Document.Markdown) | 11.7188 | 3.9063 | - | 587.4 KB | - | 0.0000 | 0.0000 |
| `Markdown_ToHtml_LargeSpec` | `Markdown_ToHtml_Large_Markdig` (Markdig) | 21.4844 | 15.6250 | 5.8594 | 1.01 MB | 1.00 | 0.0000 | 0.0000 |
| `Markdown_ToHtml_LargeSpec` | `Markdown_ToHtml_Large_Morion` (Morion.Document.Markdown) | 18.0664 | 10.2539 | 1.9531 | 912.9 KB | 0.89 | 0.0000 | 0.0000 |
| `Markdown_ToHtml_RichDoc` | `Markdown_ToHtml_Markdig` (Markdig) | 0.5493 | 0.0153 | - | 27.1 KB | 1.00 | 0.0000 | 0.0000 |
| `Markdown_ToHtml_RichDoc` | `Markdown_ToHtml_Morion` (Morion.Document.Markdown) | 0.9308 | - | - | 46.3 KB | 1.71 | 0.0000 | 0.0000 |
| `Markdown_ToPdf_RichDoc` | `Markdown_ToPdf_MarkdigQuestPdf` (Markdig + QuestPDF) | 3.9063 | - | - | 197.2 KB | 1.00 | 0.0000 | 0.0000 |
| `Markdown_ToPdf_RichDoc` | `Markdown_ToPdf_Morion` (Morion.Document.Markdown) | 4.8828 | - | - | 259.1 KB | 1.31 | 0.0000 | 0.0000 |
| `Markdown_ToWord_RichDoc` | `Markdown_ToWord_MarkdigOpenXmlSdk` (Markdig + OpenXml) | 2.4414 | - | - | 131.8 KB | 1.00 | 0.0000 | 0.0000 |
| `Markdown_ToWord_RichDoc` | `Markdown_ToWord_Morion` (Morion.Document.Markdown) | 2.9297 | - | - | 171.8 KB | 1.30 | 0.0000 | 0.0000 |
| `Reverse_DocxToMarkdown` | `Reverse_DocxToMd_OpenXmlSdk` (Open XML SDK) | 62.5000 | 39.0625 | - | 3.29 MB | 1.00 | 0.0000 | 0.0000 |
| `Reverse_DocxToMarkdown` | `Reverse_DocxToMd_Morion` (Morion.Document.Markdown) | 54.6875 | 39.0625 | 7.8125 | 2.95 MB | 0.90 | 0.0000 | 0.0000 |
| `Reverse_PdfToMarkdown` | `Reverse_PdfToMd_PdfPig` (PdfPig) | 375.0000 | 281.2500 | 93.7500 | 18.31 MB | 1.00 | 0.0000 | 0.0000 |
| `Reverse_PdfToMarkdown` | `Reverse_PdfToMd_Morion` (Morion.Document.Markdown) | 70.3125 | 54.6875 | - | 3.45 MB | 0.19 | 0.0000 | 0.0000 |

## 5. 資料規模（小／中／大）與多核心併發擴展性矩陣

### 5.1 小／中／大資料量級擴展性對照表

| 規模層級 | 場景 | 外部基準 (Mean / Allocated) | Morion (Mean / Allocated) | 速度比 (Ratio) | 加速倍數 | 配置比 (Alloc Ratio) |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: |
| Small · 1p (25 rows) | `Pdf_Invoice_1Page` | 4.05 ms / 260.8 KB | 361.97 μs / 228.1 KB | 0.09 | **11.20×** | 0.87 |
| Medium · 100 rows | `Pdf_Read_100Rows_Report` | 10.48 ms / 13.08 MB | 511.53 μs / 864.6 KB | 0.05 | **20.49×** | 0.06 |
| Small · 1p | `Pdf_Read_1Page_Invoice` | 8.08 ms / 9.68 MB | 154.73 μs / 246.2 KB | 0.02 | **52.22×** | 0.02 |
| Large · 500 rows | `Pdf_Read_500Rows_Report` | 21.67 ms / 32.76 MB | 2.60 ms / 4.12 MB | 0.12 | **8.32×** | 0.13 |
| Medium · 100 rows | `Pdf_Report_100Rows` | 9.02 ms / 495.9 KB | 1.26 ms / 507.6 KB | 0.14 | **7.19×** | 1.02 |
| Large · 500 rows | `Pdf_Report_500Rows` | 44.46 ms / 1.89 MB | 6.20 ms / 2.23 MB | 0.14 | **7.17×** | 1.18 |
| Large · 200 rows | `Word_Create_Large_200Rows` | 1.68 ms / 1.53 MB | 73.23 μs / 79.3 KB | 0.04 | **22.87×** | 0.05 |
| Medium · 20 rows | `Word_Create_Report_20Rows` | 226.38 μs / 246.6 KB | 23.26 μs / 26.7 KB | 0.10 | **9.73×** | 0.11 |
| Large · 200 rows | `Word_Read_ExtractText_200Rows` | 3.42 ms / 2.24 MB | 1.16 ms / 2.43 MB | 0.34 | **2.94×** | 1.08 |
| Medium · 20 rows | `Word_Read_ExtractText_20Rows` | 1.04 ms / 502.0 KB | 182.10 μs / 514.5 KB | 0.17 | 5.74×（無顯著差異） | 1.02 |
| Small · 100 rows | `Excel_Create_100Rows` | 431.38 μs / 643.3 KB | 70.40 μs / 73.1 KB | 0.16 | **6.13×** | 0.11 |
| Medium · 500 rows | `Excel_Create_500Rows` | 2.36 ms / 2.64 MB | 296.68 μs / 141.7 KB | 0.13 | **7.97×** | 0.05 |
| Large · 1,000 formulas | `Excel_Formula_Eval_1000Cells` | - | 623.66 μs / 451.5 KB | - | - | - |
| Small · 50 formulas | `Excel_Formula_Eval_50Cells` | - | 26.03 μs / 35.7 KB | - | - | - |
| Medium · 500 rows | `Excel_Read_500Rows` | 3.76 ms / 2.96 MB | 932.30 μs / 1.36 MB | 0.25 | **4.04×** | 0.46 |
| Large · 10,000 rows | `Excel_StreamRead_10kRows` | 36.44 ms / 26.39 MB | 13.16 ms / 15.13 MB | 0.36 | **2.77×** | 0.57 |
| Large · 10,000 rows | `Excel_StreamWrite_10kRows` | 28.76 ms / 26.65 MB | 4.71 ms / 1,001.8 KB | 0.16 | **6.11×** | 0.04 |
| Medium · 1,000 rows | `Excel_StreamWrite_1kRows` | 2.49 ms / 2.93 MB | 541.89 μs / 200.5 KB | 0.22 | **4.60×** | 0.07 |
| Medium · 10 slides | `PowerPoint_Create_10Slides` | 445.455 μs / 533.0 KB | 139.802 μs / 82.2 KB | 0.31 | **3.19×** | 0.15 |
| Large · 30 slides | `PowerPoint_Create_30Slides` | 1.46 ms / 1.43 MB | 321.386 μs / 169.6 KB | 0.22 | **4.54×** | 0.12 |
| Medium · 10 slides | `PowerPoint_Read_10Slides` | 1.90 ms / 1.83 MB | 459.110 μs / 1.37 MB | 0.24 | **4.14×** | 0.75 |
| Large · 30 slides | `PowerPoint_Read_30Slides` | 4.37 ms / 4.30 MB | 1.29 ms / 2.96 MB | 0.29 | **3.40×** | 0.69 |
| Medium · 150 DPI JPEG | `PdfRasterize_Dashboard_150Dpi_Jpeg` | 13.660 ms / 124.7 KB | 8.680 ms / 172.0 KB | 0.64 | 1.57×（無顯著差異） | 1.38 |
| Large · 300 DPI | `PdfRasterize_Dashboard_300Dpi_Rgba32` | 38.035 ms / 33.21 MB | 3.225 ms / 33.19 MB | 0.08 | **11.79×** | 1.00 |
| Medium · 150 DPI | `PdfRasterize_Invoice_150Dpi_Png` | 70.967 ms / 290.2 KB | 11.137 ms / 330.4 KB | 0.16 | **6.37×** | 1.14 |
| Small · 96 DPI | `PdfRasterize_Invoice_96Dpi_Png` | 23.329 ms / 171.8 KB | 5.196 ms / 191.2 KB | 0.22 | **4.49×** | 1.11 |
| Large · 12-Sec Spec | `Markdown_ToHtml_LargeSpec` | 515.994 μs / 1.01 MB | 250.878 μs / 912.9 KB | 0.49 | **2.06×** | 0.89 |
| Small · Rich Doc | `Markdown_ToHtml_RichDoc` | 9.610 μs / 27.1 KB | 13.327 μs / 46.3 KB | 1.39 | **0.72×** | 1.71 |

### 5.2 單執行緒對比全核心平行批次吞吐量（`--batch-throughput`）

- .NET 10.0.16 (X64) · 16 logical cores · 1T vs All-Core Parallel

| 工作負載 | 執行模式與引擎 | 總耗時 (ms) | ms/次 | 吞吐量 (ops/s) | 加速比 | CPU (ms) | 活躍核心數 | 配置 (MB) | GC (0/1/2) |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| PDF Invoice (25 items × 400) | `Seq 1T: QuestPDF` | 1852.2 | 4.6306 | 216.0 | **1.00×** | 2421.9 | 1.31 | 102.1 | `2/0/0` |
| PDF Invoice (25 items × 400) | `Seq 1T: Morion.Document` | 524.6 | 1.3116 | 762.4 | **3.53×** | 734.4 | 1.40 | 96.6 | `2/0/0` |
| PDF Invoice (25 items × 400) | `Par All: QuestPDF` | 824.8 | 2.0621 | 484.9 | **2.25×** | 3562.5 | 4.32 | 102.2 | `2/0/0` |
| PDF Invoice (25 items × 400) | `Par All: Morion.Document` | 36.1 | 0.0903 | 11,068.7 | **51.25×** | 421.9 | 11.67 | 90.5 | `1/0/0` |
| Word Report (20 rows × 1,000) | `Seq 1T: OpenXml SDK` | 1317.2 | 1.3172 | 759.2 | **1.00×** | 1718.8 | 1.30 | 242.7 | `5/0/0` |
| Word Report (20 rows × 1,000) | `Seq 1T: Morion.Document` | 114.9 | 0.1149 | 8,703.7 | **11.46×** | 109.4 | 0.95 | 26.2 | `0/0/0` |
| Word Report (20 rows × 1,000) | `Par All: OpenXml SDK` | 56.8 | 0.0568 | 17,613.0 | **23.20×** | 593.8 | 10.46 | 232.6 | `5/2/0` |
| Word Report (20 rows × 1,000) | `Par All: Morion.Document` | 42.6 | 0.0426 | 23,453.3 | **30.89×** | 265.6 | 6.23 | 26.4 | `0/0/0` |
| Excel Stream (1k rows × 200) | `Seq 1T: OpenXml SDK` | 1010.4 | 5.0520 | 197.9 | **1.00×** | 1515.6 | 1.50 | 616.1 | `10/2/1` |
| Excel Stream (1k rows × 200) | `Seq 1T: Morion.Document` | 258.7 | 1.2933 | 773.2 | **3.91×** | 281.2 | 1.09 | 72.3 | `1/0/0` |
| Excel Stream (1k rows × 200) | `Par All: OpenXml SDK` | 96.0 | 0.4798 | 2,084.2 | **10.53×** | 1156.2 | 12.05 | 585.6 | `10/5/1` |
| Excel Stream (1k rows × 200) | `Par All: Morion.Document` | 33.5 | 0.1675 | 5,970.0 | **30.16×** | 593.8 | 17.72 | 39.3 | `0/0/0` |
| Excel Formulas (50 cells × 1,000) | `Seq 1T: Morion Formula Engine` | 240.1 | 0.2401 | 4,164.9 | **1.00×** | 359.4 | 1.50 | 34.9 | `0/0/0` |
| Excel Formulas (50 cells × 1,000) | `Par All: Morion Formula Engine` | 26.3 | 0.0263 | 38,012.7 | **9.13×** | 375.0 | 14.25 | 34.9 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Seq 1T: SkiaSharp CPU` | 4375.8 | 54.6972 | 18.3 | **1.00×** | 4531.2 | 1.04 | 22.7 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Seq 1T: Morion.Document.Graphics` | 831.8 | 10.3975 | 96.2 | **5.26×** | 1093.8 | 1.31 | 26.1 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Par All: SkiaSharp CPU` | 488.5 | 6.1057 | 163.8 | **8.96×** | 6921.9 | 14.17 | 22.7 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Par All: Morion.Document.Graphics` | 118.4 | 1.4806 | 675.4 | **36.94×** | 1656.2 | 13.98 | 530.9 | `1/1/1` |
| Markdown → HTML5 (× 2,000) | `Seq 1T: Markdig 0.40` | 162.6 | 0.0813 | 12,298.7 | **1.00×** | 171.9 | 1.06 | 44.7 | `0/0/0` |
| Markdown → HTML5 (× 2,000) | `Seq 1T: Morion.Document.Markdown` | 116.9 | 0.0585 | 17,106.3 | **1.39×** | 109.4 | 0.94 | 91.0 | `1/0/0` |
| Markdown → HTML5 (× 2,000) | `Par All: Markdig 0.40` | 18.7 | 0.0094 | 106,946.2 | **8.70×** | 265.6 | 14.20 | 45.6 | `0/0/0` |
| Markdown → HTML5 (× 2,000) | `Par All: Morion.Document.Markdown` | 15.6 | 0.0078 | 128,422.5 | **10.44×** | 250.0 | 16.05 | 91.9 | `1/0/0` |

## 6. 輸出等價性與視覺保真度硬閘門（18/18 PASS）

| 驗證項目 | 領域 | 目標規格 | 狀態 | PSNR | SSIM | 實測指標明細 |
| :--- | :---: | :--- | :---: | ---: | ---: | :--- |
| `Raster_Invoice_150Dpi_MorionVsSkia` | graphics | A4 150 DPI RGBA32 | **PASS** | 23.31 dB | 0.96661 | Dim=1240x1754 \| PSNR=23.31 dB \| SSIM=0.9666 \| MAE=3.04 |
| `Raster_Dashboard_150Dpi_MorionVsSkia` | graphics | A4 150 DPI RGBA32 | **PASS** | 29.86 dB | 0.99104 | Dim=1240x1754 \| PSNR=29.86 dB \| SSIM=0.9910 \| MAE=0.74 |
| `Raster_UnicodeCjk_150Dpi_MorionVsSkia` | graphics | A4 150 DPI CJK RGBA32 | **PASS** | 24.78 dB | 0.97717 | Dim=1240x1754 \| PSNR=24.78 dB \| SSIM=0.9772 \| MAE=2.01 |
| `PixelDiff_Determinism_And_Heatmap` | graphics | 150 DPI Heatmap PNG | **PASS** | ∞ dB | 1.00000 | SelfDiff=0px (PSNR=INF dB, SSIM=1.00000) \| PatchedChanged=18783px (0.864%), Heatmap=120085B |
| `Pdf_LayoutPagination_Parity_VsQuestPDF` | pdf | Invoice 1p + Report 100r | **PASS** | - | - | Invoice pages=1/1 \| Report100 pages=3/3 |
| `Pdf_TextExtraction_SmallAndLarge_VsPdfPig` | pdf | 1p & 500-row PDFs | **PASS** | - | - | 1p chars: Morion=1996/PdfPig=1861 \| 500-row chars: Morion=24025/PdfPig=21447 |
| `Pdf_Linearize_AnnexF_LosslessText` | pdf | ISO 32000-1 Annex F | **PASS** | - | - | Bytes=15647B \| /Linearized=True \| ExtractedChars=4759 |
| `Pdf_TrueContentStripping_Redaction` | pdf | Content Stream Strip | **PASS** | - | - | SourceTokenRemoved=True \| OutputBytes=5501B |
| `Pdf_Html5Css3_DirectLayoutCompiler` | pdf | 50-Row HTML Table | **PASS** | - | - | Pages=2 \| Bytes=9225B \| Chars=2448 |
| `Word_ReadExtract_ExactCharParity` | ooxml | 20-Row & 200-Row .docx | **PASS** | - | - | 20-Row=4940/4940 chars (diff=0) \| 200-Row=19858/19858 chars (diff=0) |
| `Word_Merge5Docs_And_MustacheBind25Rows` | ooxml | Merge + Template Loop | **PASS** | - | - | Merged5Docs=5517B \| BoundTableRows=26 (1 hdr + 25 items) |
| `Excel_DomAndStreaming_ExactCellRowParity` | ooxml | 500 DOM & 10,000 Stream | **PASS** | - | - | DOM500=3006/3006 cells \| Stream10k=10001/10001 rows (exact match) |
| `PowerPoint_SlideText_ExactCharParity` | ooxml | 10-Slide & 30-Slide .pptx | **PASS** | - | - | 10-Slide=2619/2619 chars (diff=0) \| 30-Slide=8331/8331 chars (diff=0) |
| `Formula_InMemory_Vs_PackageCachedValues` | formulas | 50 Cross-Sheet Formulas | **PASS** | - | - | Evaluated=50/50 error-free \| CachedWorkbookBytes=7530B |
| `Math_PdfVectorOverlay_MetadataRoundTrip` | math | 4 Vector Equations Form XObject | **PASS** | - | - | PersistedEquations=4/4 \| PdfBytes=9213B |
| `Markdown_ForwardHtml5_MermaidSvgAndMath` | markdown | Standalone Fluent HTML5 | **PASS** | - | - | HtmlChars=7889 \| InlineMermaidSvg=True |
| `Markdown_Ooxml_BidirectionalRoundTrip` | markdown | MD <-> DOCX / XLSX / PPTX | **PASS** | - | - | RevWord=675ch \| RevXlsx=245ch \| RevPptx=764ch |
| `Markdown_ToCSharp_All4FluentTargets` | markdown | Word / PDF / PPTX / XLSX Codegen | **PASS** | - | - | C# sizes: Word=2884ch, PDF=4847ch, PPTX=2345ch, XLSX=1411ch |

## 7. 公開標準與結構描述一致性測試（6/6 套件 · 57/57 組向量 PASS）

| 測試套件 | 標準規格 | 官方參考驗證器／基準 | 向量通過率 | 狀態 | 實測指標明細 |
| :--- | :--- | :--- | :---: | :---: | :--- |
| `Conformance_Ecma376_OpenXmlValidator` | ECMA-376 / ISO/IEC 29500 (Microsoft 365 Schema) | DocumentFormat.OpenXml OpenXmlValidator 3.5.1 | **12/12** | **PASS** | 12/12 OPC packages PASS \| OpenXmlValidator schemaErrors=0 \| Word+Excel+PowerPoint+Merge+Templates+OMML |
| `Conformance_Excel365_FormulaEngine` | ECMA-376 SpreadsheetML & Excel 365 Dynamic Array / LAMBDA Grammar | Morion 525-Function Catalog (525 registered) & IEEE-754 Oracle | **16/16** | **PASS** | CatalogFunctions=525 (12 categories) \| 16/16 evaluation vectors PASS (XLOOKUP/LET/LAMBDA/REDUCE/MAP/Financial/Complex) |
| `Conformance_Iso32000_PdfAndPadesCrypto` | ISO 32000-1/2 (PDF 1.7/2.0, Annex F, AES-256 R6) & ETSI EN 319 142 (PAdES B-B) | .NET 10 X.509 / RFC 5652 CMS Verifier & PdfReaderDocument | **6/6** | **PASS** | 6/6 PASS \| XRef/ObjStm + Annex F Linearized + AES-256 V5/R6 + RSA-2048 & ECDSA P-256 PAdES B-B + Tamper Detection |
| `Conformance_Iso19005_PdfA_And_Iso14289_PdfUa` | ISO 19005-1/2/3 (PDF/A-1b, 2b, 2u, 3b) & ISO 14289-1 (PDF/UA-1 Tagged PDF) | PdfConformanceAuditor (XMP, sRGB OutputIntent, Font Subsets, /StructTreeRoot) | **5/5** | **PASS** | 5/5 ISO profiles PASS (0 error findings) \| PDF/A-1b, 2b, 2u, 3b + PDF/UA-1 Tagged Structure Tree |
| `Conformance_Ecma376_OmmlMathPresets` | ECMA-376 Part 1 §22.1 Office Math Markup Language (OMML `m:oMathPara`) | 12 Built-In Office Equation Presets (Idempotent LaTeX <-> OMML AST) | **12/12** | **PASS** | 12/12 classic Office equations PASS idempotent LaTeX -> `m:oMathPara` -> LaTeX round-trip |
| `Conformance_CommonMark_Gfm_Mermaid_Security` | CommonMark 0.31 + GitHub Flavored Markdown + Mermaid Vector SVG + XSS Sanitization | Morion.Document.Markdown.Core & OoxmlPackageValidator | **6/6** | **PASS** | 6/6 PASS \| Outline + AST Stats + XSS/javascript: URI Block + Valid PDF/DOCX/XLSX Bridge Outputs |

## 8. 綜合分析與權衡判定（Trade-off & Verdict）

### 8.1 速度 vs. 資源效率總結

- **速度與尾端延遲表現**：跨全部 `37` 個對比場景，Morion 幾何平均快 **`5.12×`**，且 `Median (P50)` 與 `P95` 尾端延遲緊貼 `Mean`，無突發抖動。在 PDF 排版與讀取、萬列 Excel 串流寫入／讀取、OMML 公式編解碼與雙向 Markdown 轉檔中，因消除 XML DOM 反射包裝與 P/Invoke 跨界呼叫，呈現顯著吞吐優勢。
- **託管 vs. 非託管記憶體透明度**：`QuestPDF` 與 `SkiaSharp` 底層依賴數十 MB 之原生 C++ `libSkiaSharp` / `HarfBuzz` 動態庫，其原生堆積配置**不會**顯示於 .NET `[MemoryDiagnoser]` 的 `Allocated` 欄位中；相對地，`Morion.Document` 與 `Morion.Document.Graphics` 100% 運行於純託管 .NET 10 記憶體（`AllowUnsafeBlocks=false`、0 原生 DLL），所有字型子集化、DEFLATE 壓縮與光柵緩衝皆完整受 .NET GC 與 `ArrayPool<T>` 追蹤且跨對比場景幾何平均託管配置比仍達 **`0.37×`**。
- **完整 Office 主題結構、Mermaid 圖表光柵化與極簡裸 XML 權衡**：在小型 OOXML 建立基準中，`OpenXml SDK` 手寫基準僅輸出最精簡裸 XML 節點，而 `MorionDocument.CreateWord()` / `CreatePresentation()` 自動輸出完整 Fluent 佈景主題、樣式表與母片（通過 Microsoft 365 `OpenXmlValidator` 零錯誤驗證）。同理，在 `Markdown_ToWord_RichDoc` 中，`Morion.Document.Markdown` 會將內嵌 Mermaid 流程圖自動排版並透過純軟引擎光柵化為高解析 PNG 圖檔嵌入 `.docx`、同時將 LaTeX 轉為原生 OMML 數學物件（而 `Markdig + OpenXml` 對照組僅將 Mermaid 當作純文字程式碼段落輸出）；在 `Reverse_PdfToMarkdown` 中，Morion 完整重建標題層級、粗斜體、GFM 表格與超連結（`PdfPig` 僅擷取扁平純文字）；而在 `Math_Omml_Encode_12Presets` 中，Morion 執行完整 LaTeX 語法解析至 OMML AST（`9.344 μs`，與僅包裝既有 XML 字串之對照組達 `1.03×` 持平且託管配置僅 `0.34×`）。

### 8.2 權衡風險評估與最終結論

- **高併發擴展性觀察**：`--batch-throughput` 實測顯示 Morion 所有文件產生器、串流讀寫器、525 公式引擎與純軟 PDF 光柵化器皆無全域互斥鎖瓶頸（`Lock Contentions = 0.0000`），在多核心平行批次負載下具備優異的線性吞吐擴展性。
- **最終判定**：**[x] 採用 Candidate（`Morion.Document` / `Morion.Document.Graphics` / `Morion.Document.Markdown` v1.1.0）** — 同時滿足 NativeAOT 單一執行檔部署、零原生二進位相依、公開標準一致性與卓越的速度／GC 綜合效率。

## 9. 重現步驟與建議設定（Reproducibility）

### 9.1 BenchmarkDotNet 類別標註與組態範例

```csharp
[MemoryDiagnoser]
[ThreadingDiagnoser]
[RankColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
// Program.cs registers StatisticColumn.Median (P50) + StatisticColumn.P95 + GitHub/CSV/JSON exporters
public class PdfBenchmarks
{
    [GlobalSetup]
    public void GlobalSetup() { /* Deterministic fixed-seed inputs shared by Baseline & Morion */ }

    [BenchmarkCategory("Pdf_Invoice_1Page")]
    [Benchmark(Baseline = true)]
    public byte[] Pdf_Invoice_QuestPDF() => /* ... */;

    [BenchmarkCategory("Pdf_Invoice_1Page")]
    [Benchmark]
    public byte[] Pdf_Invoice_Morion() => /* ... */;
}
```

### 9.2 本地一鍵重現與更新報表指令（Windows PowerShell）

```powershell
# 1. Build benchmark runner in Release mode (no debugger attached)
dotnet build .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --nologo

# 2. Pre-flight output parity verification (all 86 methods) & 24 fidelity/standards conformance gates
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --verify
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --fidelity

# 3. Run multi-core concurrency stress matrix & full BenchmarkDotNet suites (GitHub MD + CSV + JSON)
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --batch-throughput
dotnet run --project .\benchmarks\Morion.Document.Benchmarks\Morion.Document.Benchmarks.csproj -c Release --no-build -- --filter *

# 4. Regenerate docs/benchmarks-data.js, 3-panel SVG charts, BENCHMARKS.md & BENCHMARKS.zh-TW.md
powershell -ExecutionPolicy Bypass -File .\docs\generate-benchmarks-data.ps1
```
