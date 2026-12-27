<p align="center">
  <a href="BENCHMARKS.md">English</a> | <strong>繁體中文</strong> | <a href="README.zh-TW.md">README（繁體中文）</a> | <a href="docs/benchmarks.html">互動式效能基準網頁</a>
</p>

# Morion Document v1.0.0 — BenchmarkDotNet 效能基準、視覺保真度與公開標準評測報告

> **報告目的**：使用 **BenchmarkDotNet**（`[MemoryDiagnoser]` + `[ThreadingDiagnoser]`、`Median P50` + `P95`）在受控且公平的 Release 環境下，量化比較 **Morion Document v1.0.0** 三大純託管套件與業界主流外部函式庫之**速度（Speed）**與**資源效率（Memory / GC / Threading）**，由 [`docs/generate-benchmarks-data.ps1`](docs/generate-benchmarks-data.ps1) 依據真實測試報表自動產出。

## 1. 測試摘要與基本資訊

| 項目 | 內容 |
| :--- | :--- |
| **測試日期** | `2026-12-27` |
| **測試執行環境** | `Morion.Document.Benchmarks` 自動化基準套件（`-c Release`，無附加 Debugger） |
| **基準版本 (Baselines)** | `DocumentFormat.OpenXml 3.5.1.0`、`QuestPDF 2026.9.2.0`、`UglyToad.PdfPig 1.7.0-custom-5`、`SkiaSharp 4.156.0.0`、`Markdig 0.40.0.0` |
| **受測版本 (Candidate)** | `Morion.Document v1.0.0`、`Morion.Document.Graphics v1.0.0`、`Morion.Document.Markdown v1.0.0`（`net10.0` · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · 0 原生相依） |
| **測試目標** | 驗證純 C# 14 零原生相依文件引擎在 PDF 排版／解析／無損編修、OOXML（Word / Excel 萬列串流 / 525 公式 / PowerPoint / OMML）、零 Skia 頁面光柵化與雙向 Markdown 橋接之速度、尾端延遲與 GC 配置效率 |
| **最終結論** | **[x] 採用 Candidate** / [ ] 維持 Baseline / [ ] 無顯著差異 / [ ] 需進一步調查 |

- **跨七大領域整體速度（全部 37 個外部基準對比場景）**：Morion 在 **`35 / 37`** 個對比場景快於或持平外部基準，整體幾何平均加速比達 **`4.92×`**（涵蓋 `6` 套基準套件、`44` 個場景、`86` 項 BenchmarkDotNet 實測；代表性領先場景：**`56.19×`** `Pdf_Read_1Page_Invoice`、**`28.56×`** `Word_Create_Large_200Rows`、**`20.70×`** `Pdf_Read_100Rows_Report`、**`16.05×`** `Pdf_Dashboard_12Cards`）。
- **記憶體配置與執行緒競爭效率**：跨對比場景之託管配置幾何平均比值（`Alloc Ratio`）為 **`0.43`**（且 QuestPDF 與 SkiaSharp 的原生 Skia/HarfBuzz C++ 非託管堆積不會計入 .NET `[MemoryDiagnoser]`，而 Morion 則為 100% 純託管可追蹤記憶體與 **0 原生洩漏**）；穩態單執行緒操作之 `Lock Contentions` 趨近於 **`0.0000`**。
- **輸出等價性、視覺保真度與公開標準（`--verify` + `--fidelity`）**：全部 **86 個基準方法** 100% 通過輸出驗證，且 **`24 / 24 PASS`** 通過硬閘門（`18/18` 項視覺與結構保真度閘門 + `6/6` 套公開標準共 `57/57` 組測試向量）。

<p align="center">
  <img src="docs/assets/benchmark_speedup_zh_tw.svg" alt="Morion Document v1.0.0 七大領域效能基準對照圖" width="100%" />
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
| **PDF 1.7 / 2.0 排版與解析** | `8` | **11.18×** | `4.93–56.19×` | `8/8` | `0.76×` | QuestPDF / PdfPig |
| **Word (.docx) 文件引擎** | `6` | **6.20×** | `2.99–28.56×` | `6/6` | `0.44×` | DocumentFormat.OpenXml |
| **Excel 與 525 公式引擎** | `6` | **4.99×** | `2.77–7.97×` | `6/6` | `0.13×` | DocumentFormat.OpenXml |
| **零 Skia 光柵化與像素比對** | `5` | **4.60×** | `1.90–8.52×` | `5/5` | `0.59×` | SkiaSharp 4.x CPU |
| **PowerPoint (.pptx) 簡報** | `4` | **3.78×** | `3.19–4.54×` | `4/4` | `0.31×` | DocumentFormat.OpenXml |
| **數學公式與 OMML** | `2` | **3.36×** | `1.03–10.95×` | `2/2` | `0.20×` | DocumentFormat.OpenXml.Math |
| **雙向 Markdown 橋接** | `6` | **1.85×** | `0.29–6.66×` | `4/6` | `0.87×` | Markdig / QuestPDF / OpenXml / PdfPig |
| **跨領域整體幾何平均** | **`37`** | **4.92×** | — | **`35/37`** | **`0.43×`** | 全部 5 套外部基準函式庫 |

## 4. 核心量化指標完整對照表（全部 6 套件 · 44 場景 · 86 項實測）

> **閱讀說明**：`Ratio` 以各場景外部基準方法為 `1.00`；`Gen0 / Gen1 / Gen2` 為每 1,000 次操作觸發之 GC 次數（`-` 代表 `0`）；`Work Items / Locks` 來自 `[ThreadingDiagnoser]`（每操作平均執行緒池工作項目與鎖競爭次數）；若與基準差距落於 `Error` 誤差範圍內則標註為**「無顯著差異」**。

### PDF 排版與解析 (`10` 場景)

#### PDF 排版與解析 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_QuestPDF` (QuestPDF) | 1.78 ms | 75.570 μs | 11.694 μs | 1.78 ms | 1.79 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_Morion` (Morion.Document) | 110.97 μs | 31.895 μs | 8.283 μs | 106.88 μs | 120.55 μs | 0.06 | 0.00 | **16.05×** |
| `Pdf_HtmlToPdf_50Rows` | `Pdf_HtmlToPdf_Morion` (Morion.Document) | 838.35 μs | 152.824 μs | 23.650 μs | 832.17 μs | 865.90 μs | - | - | 獨立能力 |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_QuestPDF` (QuestPDF) | 3.72 ms | 545.437 μs | 84.407 μs | 3.73 ms | 3.80 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_Morion` (Morion.Document) | 463.35 μs | 20.963 μs | 5.444 μs | 460.81 μs | 470.06 μs | 0.12 | 0.00 | **8.03×** |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Linearize_AnnexF_Morion` (Morion.Document) | 60.42 μs | 16.942 μs | 4.400 μs | 62.26 μs | 64.00 μs | - | - | 獨立能力 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Redact_ContentStrip_Morion` (Morion.Document) | 779.77 μs | 49.003 μs | 12.726 μs | 773.02 μs | 796.69 μs | - | - | 獨立能力 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_TextPatch_Lossless_Morion` (Morion.Document) | 1.15 ms | 91.181 μs | 23.680 μs | 1.15 ms | 1.17 ms | - | - | 獨立能力 |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_PdfPig` (PdfPig) | 11.22 ms | 935.485 μs | 144.767 μs | 11.24 ms | 11.35 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_Morion` (Morion.Document) | 542.14 μs | 15.135 μs | 3.931 μs | 543.36 μs | 545.16 μs | 0.05 | 0.00 | **20.70×** |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_PdfPig` (PdfPig) | 9.01 ms | 1.32 ms | 342.246 μs | 9.17 ms | 9.24 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_Morion` (Morion.Document) | 160.31 μs | 9.133 μs | 2.372 μs | 159.17 μs | 163.49 μs | 0.02 | 0.00 | **56.19×** |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_PdfPig` (PdfPig) | 22.98 ms | 4.36 ms | 1.13 ms | 22.73 ms | 24.33 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_Morion` (Morion.Document) | 2.67 ms | 182.036 μs | 47.274 μs | 2.68 ms | 2.72 ms | 0.12 | 0.01 | **8.62×** |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_QuestPDF` (QuestPDF) | 9.07 ms | 323.791 μs | 50.107 μs | 9.08 ms | 9.12 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_Morion` (Morion.Document) | 1.56 ms | 115.910 μs | 30.101 μs | 1.56 ms | 1.59 ms | 0.17 | 0.00 | **5.83×** |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_QuestPDF` (QuestPDF) | 41.72 ms | 3.95 ms | 1.03 ms | 41.50 ms | 42.88 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_Morion` (Morion.Document) | 8.47 ms | 444.211 μs | 68.742 μs | 8.48 ms | 8.52 ms | 0.20 | 0.00 | **4.93×** |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_QuestPDF` (QuestPDF) | 8.48 ms | 587.028 μs | 152.449 μs | 8.41 ms | 8.69 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_Morion` (Morion.Document) | 1.29 ms | 45.645 μs | 11.854 μs | 1.29 ms | 1.30 ms | 0.15 | 0.00 | **6.58×** |

#### PDF 排版與解析 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_QuestPDF` (QuestPDF) | 1.9531 | - | - | 187.1 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Dashboard_12Cards` | `Pdf_Dashboard_Morion` (Morion.Document) | 4.6387 | 0.8545 | - | 228.9 KB | 1.22 | 0.0000 | 0.0000 |
| `Pdf_HtmlToPdf_50Rows` | `Pdf_HtmlToPdf_Morion` (Morion.Document) | 35.1563 | 27.3438 | - | 1.71 MB | - | 0.0000 | 0.0000 |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_QuestPDF` (QuestPDF) | - | - | - | 260.8 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Invoice_1Page` | `Pdf_Invoice_Morion` (Morion.Document) | 16.6016 | 9.7656 | - | 814.9 KB | 3.13 | 0.0000 | 0.0000 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Linearize_AnnexF_Morion` (Morion.Document) | 4.3945 | 0.4883 | - | 216.5 KB | - | 0.0000 | 0.0000 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_Redact_ContentStrip_Morion` (Morion.Document) | 21.4844 | 9.7656 | - | 1.04 MB | - | 0.0000 | 0.0000 |
| `Pdf_Patch_Redact_Linearize` | `Pdf_TextPatch_Lossless_Morion` (Morion.Document) | 27.3438 | 11.7188 | - | 1.34 MB | - | 0.0000 | 0.0000 |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_PdfPig` (PdfPig) | 265.6250 | 250.0000 | 78.1250 | 13.03 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Read_100Rows_Report` | `Pdf_Read_100Rows_Morion` (Morion.Document) | 17.5781 | 7.8125 | - | 884.0 KB | 0.07 | 0.0000 | 0.0000 |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_PdfPig` (PdfPig) | 187.5000 | 171.8750 | 62.5000 | 9.68 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Read_1Page_Invoice` | `Pdf_Read_1Page_Morion` (Morion.Document) | 5.1270 | 1.2207 | - | 251.3 KB | 0.03 | 0.0000 | 0.0000 |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_PdfPig` (PdfPig) | 656.2500 | 250.0000 | 62.5000 | 32.32 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Read_500Rows_Report` | `Pdf_Read_500Rows_Morion` (Morion.Document) | 85.9375 | 66.4063 | - | 4.29 MB | 0.13 | 0.0000 | 0.0000 |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_QuestPDF` (QuestPDF) | - | - | - | 495.9 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Report_100Rows` | `Pdf_Report_100Rows_Morion` (Morion.Document) | 46.8750 | 37.1094 | - | 2.30 MB | 4.74 | 0.0000 | 0.0000 |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_QuestPDF` (QuestPDF) | - | - | - | 1.89 MB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Report_500Rows` | `Pdf_Report_500Rows_Morion` (Morion.Document) | 250.0000 | 234.3750 | - | 12.57 MB | 6.64 | 0.0000 | 0.0000 |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_QuestPDF` (QuestPDF) | - | - | - | 423.2 KB | 1.00 | 0.0000 | 0.0000 |
| `Pdf_Unicode_Cjk_EmbeddedFont` | `Pdf_Unicode_Cjk_Morion` (Morion.Document) | 27.3438 | 13.6719 | - | 1.45 MB | 3.52 | 0.0000 | 0.0000 |

### Word 文件引擎 (`6` 場景)

#### Word 文件引擎 — 速度與統計分佈（Mean / Error / StdDev / Median P50 / P95 / Ratio）

| 場景 | 方法 (引擎) | Mean | Error | StdDev | Median (P50) | P95 | Ratio | RatioSD | 加速倍數 / 顯著性 |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_OpenXmlSdk` (Open XML SDK) | 2.16 ms | 1.43 ms | 371.382 μs | 1.99 ms | 2.63 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_Morion` (Morion.Document) | 75.52 μs | 4.409 μs | 1.145 μs | 75.96 μs | 76.62 μs | 0.04 | 0.01 | **28.56×** |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_OpenXmlSdk` (Open XML SDK) | 267.63 μs | 97.062 μs | 25.207 μs | 270.83 μs | 296.13 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_Morion` (Morion.Document) | 23.64 μs | 3.535 μs | 918.0 ns | 23.32 μs | 24.63 μs | 0.09 | 0.01 | **11.32×** |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_OpenXmlSdk` (Open XML SDK) | 4.04 ms | 1.07 ms | 278.127 μs | 3.87 ms | 4.36 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_Morion` (Morion.Document) | 861.74 μs | 445.262 μs | 68.905 μs | 876.37 μs | 919.12 μs | 0.21 | 0.02 | **4.69×** |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_OpenXmlSdk` (Open XML SDK) | 5.09 ms | 2.46 ms | 639.004 μs | 5.23 ms | 5.77 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_Morion` (Morion.Document) | 1.42 ms | 1.37 ms | 355.285 μs | 1.25 ms | 1.81 ms | 0.28 | 0.07 | **3.58×** |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_OpenXmlSdk` (Open XML SDK) | 1.05 ms | 246.221 μs | 63.943 μs | 1.05 ms | 1.13 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_Morion` (Morion.Document) | 299.17 μs | 66.765 μs | 17.339 μs | 305.90 μs | 314.54 μs | 0.28 | 0.02 | **3.51×** |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_OpenXmlSdk` (Open XML SDK) | 597.86 μs | 1.59 ms | 246.708 μs | 506.32 μs | 897.53 μs | 1.00 | 0.00 | 基準 (1.00×) |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_Morion` (Morion.Document) | 199.89 μs | 59.455 μs | 15.440 μs | 201.04 μs | 215.39 μs | 0.33 | 0.11 | 2.99×（無顯著差異） |

#### Word 文件引擎 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_OpenXmlSdk` (Open XML SDK) | 121.0938 | 121.0938 | 121.0938 | 1.53 MB | 1.00 | 0.0000 | 0.0000 |
| `Word_Create_Large_200Rows` | `Word_Create_200Rows_Morion` (Morion.Document) | 1.5869 | 0.2441 | - | 79.3 KB | 0.05 | 0.0000 | 0.0000 |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_OpenXmlSdk` (Open XML SDK) | 4.8828 | 1.9531 | - | 246.6 KB | 1.00 | 0.0000 | 0.0000 |
| `Word_Create_Report_20Rows` | `Word_Create_20Rows_Morion` (Morion.Document) | 0.5188 | - | - | 26.7 KB | 0.11 | 0.0000 | 0.0000 |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_OpenXmlSdk` (Open XML SDK) | 31.2500 | 15.6250 | - | 1.74 MB | 1.00 | 0.0000 | 0.0000 |
| `Word_Merge_5Documents` | `Word_Merge_5Docs_Morion` (Morion.Document) | 35.1563 | 23.4375 | - | 1.79 MB | 1.03 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_OpenXmlSdk` (Open XML SDK) | 31.2500 | - | - | 2.24 MB | 1.00 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_200Rows` | `Word_Read_200Rows_Morion` (Morion.Document) | 46.8750 | 31.2500 | - | 2.54 MB | 1.13 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_OpenXmlSdk` (Open XML SDK) | 7.8125 | - | - | 502.0 KB | 1.00 | 0.0000 | 0.0000 |
| `Word_Read_ExtractText_20Rows` | `Word_Read_20Rows_Morion` (Morion.Document) | 9.7656 | 3.9063 | - | 527.5 KB | 1.05 | 0.0000 | 0.0000 |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_OpenXmlSdk` (Open XML SDK) | 3.9063 | - | - | 372.8 KB | 1.00 | 0.0000 | 0.0000 |
| `Word_Template_Bind_25Items` | `Word_Template_Bind_Morion` (Morion.Document) | 7.8125 | 1.9531 | - | 405.8 KB | 1.09 | 0.0000 | 0.0000 |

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
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_SkiaSharp` (SkiaSharp CPU) | 26.259 ms | 2.3570 ms | 612.10 μs | 26.118 ms | 27.010 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_MorionGraphics` (Morion.Document.Graphics) | 7.435 ms | 383.00 μs | 99.50 μs | 7.442 ms | 7.551 ms | 0.28 | 0.01 | **3.53×** |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_SkiaSharp` (SkiaSharp CPU) | 13.317 ms | 2.2235 ms | 344.10 μs | 13.428 ms | 13.575 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_MorionGraphics` (Morion.Document.Graphics) | 7.009 ms | 1.5105 ms | 392.30 μs | 7.177 ms | 7.409 ms | 0.53 | 0.03 | **1.90×** |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_SkiaSharp` (SkiaSharp CPU) | 25.958 ms | 2.6851 ms | 415.50 μs | 26.028 ms | 26.333 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_MorionGraphics` (Morion.Document.Graphics) | 3.048 ms | 199.20 μs | 51.70 μs | 3.058 ms | 3.101 ms | 0.12 | 0.00 | **8.52×** |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_SkiaSharp` (SkiaSharp CPU) | 54.084 ms | 4.8091 ms | 744.20 μs | 54.162 ms | 54.766 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_MorionGraphics` (Morion.Document.Graphics) | 8.174 ms | 407.00 μs | 105.70 μs | 8.190 ms | 8.294 ms | 0.15 | 0.00 | **6.62×** |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_SkiaSharp` (SkiaSharp CPU) | 23.374 ms | 3.0909 ms | 478.30 μs | 23.510 ms | 23.752 ms | 1.00 | 0.00 | 基準 (1.00×) |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_MorionGraphics` (Morion.Document.Graphics) | 4.310 ms | 174.50 μs | 27.00 μs | 4.314 ms | 4.335 ms | 0.18 | 0.00 | **5.42×** |

#### 純軟光柵化與比對 — 記憶體配置、GC 與執行緒競爭（[MemoryDiagnoser] + [ThreadingDiagnoser]）

| 場景 | 方法 (引擎) | Gen0 (/1k) | Gen1 (/1k) | Gen2 (/1k) | Allocated | Alloc Ratio | Work Items | Lock Contentions |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_SkiaSharp` (SkiaSharp CPU) | - | - | - | 2.94 MB | 1.00 | 0.0000 | 0.0000 |
| `PdfPixelDiff_150Dpi_Heatmap` | `PixelDiff_150Dpi_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 117.4 KB | 0.04 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_SkiaSharp` (SkiaSharp CPU) | - | - | - | 123.5 KB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_150Dpi_Jpeg` | `Rasterize_DashboardJpeg_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 170.8 KB | 1.38 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_SkiaSharp` (SkiaSharp CPU) | 218.7500 | 218.7500 | 218.7500 | 33.21 MB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Dashboard_300Dpi_Rgba32` | `Rasterize_Dashboard300Rgba_MorionGraphics` (Morion.Document.Graphics) | 242.1875 | 242.1875 | 242.1875 | 33.19 MB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_SkiaSharp` (SkiaSharp CPU) | - | - | - | 290.5 KB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_150Dpi_Png` | `Rasterize_Invoice150_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 330.9 KB | 1.14 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_SkiaSharp` (SkiaSharp CPU) | - | - | - | 172.0 KB | 1.00 | 0.0000 | 0.0000 |
| `PdfRasterize_Invoice_96Dpi_Png` | `Rasterize_Invoice96_MorionGraphics` (Morion.Document.Graphics) | - | - | - | 190.7 KB | 1.11 | 0.0000 | 0.0000 |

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
| Small · 1p (25 rows) | `Pdf_Invoice_1Page` | 3.72 ms / 260.8 KB | 463.35 μs / 814.9 KB | 0.12 | **8.03×** | 3.13 |
| Medium · 100 rows | `Pdf_Read_100Rows_Report` | 11.22 ms / 13.03 MB | 542.14 μs / 884.0 KB | 0.05 | **20.70×** | 0.07 |
| Small · 1p | `Pdf_Read_1Page_Invoice` | 9.01 ms / 9.68 MB | 160.31 μs / 251.3 KB | 0.02 | **56.19×** | 0.03 |
| Large · 500 rows | `Pdf_Read_500Rows_Report` | 22.98 ms / 32.32 MB | 2.67 ms / 4.29 MB | 0.12 | **8.62×** | 0.13 |
| Medium · 100 rows | `Pdf_Report_100Rows` | 9.07 ms / 495.9 KB | 1.56 ms / 2.30 MB | 0.17 | **5.83×** | 4.74 |
| Large · 500 rows | `Pdf_Report_500Rows` | 41.72 ms / 1.89 MB | 8.47 ms / 12.57 MB | 0.20 | **4.93×** | 6.64 |
| Large · 200 rows | `Word_Create_Large_200Rows` | 2.16 ms / 1.53 MB | 75.52 μs / 79.3 KB | 0.04 | **28.56×** | 0.05 |
| Medium · 20 rows | `Word_Create_Report_20Rows` | 267.63 μs / 246.6 KB | 23.64 μs / 26.7 KB | 0.09 | **11.32×** | 0.11 |
| Large · 200 rows | `Word_Read_ExtractText_200Rows` | 5.09 ms / 2.24 MB | 1.42 ms / 2.54 MB | 0.28 | **3.58×** | 1.13 |
| Medium · 20 rows | `Word_Read_ExtractText_20Rows` | 1.05 ms / 502.0 KB | 299.17 μs / 527.5 KB | 0.28 | **3.51×** | 1.05 |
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
| Medium · 150 DPI JPEG | `PdfRasterize_Dashboard_150Dpi_Jpeg` | 13.317 ms / 123.5 KB | 7.009 ms / 170.8 KB | 0.53 | **1.90×** | 1.38 |
| Large · 300 DPI | `PdfRasterize_Dashboard_300Dpi_Rgba32` | 25.958 ms / 33.21 MB | 3.048 ms / 33.19 MB | 0.12 | **8.52×** | 1.00 |
| Medium · 150 DPI | `PdfRasterize_Invoice_150Dpi_Png` | 54.084 ms / 290.5 KB | 8.174 ms / 330.9 KB | 0.15 | **6.62×** | 1.14 |
| Small · 96 DPI | `PdfRasterize_Invoice_96Dpi_Png` | 23.374 ms / 172.0 KB | 4.310 ms / 190.7 KB | 0.18 | **5.42×** | 1.11 |
| Large · 12-Sec Spec | `Markdown_ToHtml_LargeSpec` | 515.994 μs / 1.01 MB | 250.878 μs / 912.9 KB | 0.49 | **2.06×** | 0.89 |
| Small · Rich Doc | `Markdown_ToHtml_RichDoc` | 9.610 μs / 27.1 KB | 13.327 μs / 46.3 KB | 1.39 | **0.72×** | 1.71 |

### 5.2 單執行緒對比全核心平行批次吞吐量（`--batch-throughput`）

- .NET 10.0.16 (X64) · 16 logical cores · 1T vs All-Core Parallel

| 工作負載 | 執行模式與引擎 | 總耗時 (ms) | ms/次 | 吞吐量 (ops/s) | 加速比 | CPU (ms) | 活躍核心數 | 配置 (MB) | GC (0/1/2) |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| PDF Invoice (25 items × 400) | `Seq 1T: QuestPDF` | 1751.3 | 4.3781 | 228.4 | **1.00×** | 2156.2 | 1.23 | 102.1 | `2/0/0` |
| PDF Invoice (25 items × 400) | `Seq 1T: Morion.Document` | 628.2 | 1.5705 | 636.8 | **2.79×** | 812.5 | 1.29 | 329.8 | `6/0/0` |
| PDF Invoice (25 items × 400) | `Par All: QuestPDF` | 708.5 | 1.7713 | 564.6 | **2.47×** | 2500.0 | 3.53 | 102.2 | `2/0/0` |
| PDF Invoice (25 items × 400) | `Par All: Morion.Document` | 48.1 | 0.1203 | 8,312.7 | **36.39×** | 500.0 | 10.39 | 319.0 | `7/4/0` |
| Word Report (20 rows × 1,000) | `Seq 1T: OpenXml SDK` | 1366.2 | 1.3662 | 732.0 | **1.00×** | 1656.2 | 1.21 | 243.5 | `5/0/0` |
| Word Report (20 rows × 1,000) | `Seq 1T: Morion.Document` | 112.9 | 0.1129 | 8,857.8 | **12.10×** | 109.4 | 0.97 | 26.2 | `0/0/0` |
| Word Report (20 rows × 1,000) | `Par All: OpenXml SDK` | 177.2 | 0.1772 | 5,643.7 | **7.71×** | 1593.8 | 8.99 | 243.3 | `5/2/0` |
| Word Report (20 rows × 1,000) | `Par All: Morion.Document` | 41.8 | 0.0418 | 23,895.4 | **32.65×** | 265.6 | 6.35 | 26.4 | `0/0/0` |
| Excel Stream (1k rows × 200) | `Seq 1T: OpenXml SDK` | 1026.1 | 5.1307 | 194.9 | **1.00×** | 1531.2 | 1.49 | 616.1 | `10/2/1` |
| Excel Stream (1k rows × 200) | `Seq 1T: Morion.Document` | 263.3 | 1.3165 | 759.6 | **3.90×** | 328.1 | 1.25 | 62.2 | `0/0/0` |
| Excel Stream (1k rows × 200) | `Par All: OpenXml SDK` | 82.6 | 0.4129 | 2,421.9 | **12.43×** | 1203.1 | 14.57 | 585.6 | `10/6/1` |
| Excel Stream (1k rows × 200) | `Par All: Morion.Document` | 35.5 | 0.1777 | 5,629.0 | **28.88×** | 359.4 | 10.11 | 39.2 | `0/0/0` |
| Excel Formulas (50 cells × 1,000) | `Seq 1T: Morion Formula Engine` | 203.8 | 0.2038 | 4,906.7 | **1.00×** | 250.0 | 1.23 | 34.9 | `0/0/0` |
| Excel Formulas (50 cells × 1,000) | `Par All: Morion Formula Engine` | 23.0 | 0.0230 | 43,552.3 | **8.88×** | 250.0 | 10.89 | 34.9 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Seq 1T: SkiaSharp CPU` | 4457.2 | 55.7154 | 17.9 | **1.00×** | 4359.4 | 0.98 | 22.7 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Seq 1T: Morion.Document.Graphics` | 760.6 | 9.5073 | 105.2 | **5.86×** | 1000.0 | 1.31 | 26.1 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Par All: SkiaSharp CPU` | 508.5 | 6.3562 | 157.3 | **8.77×** | 6453.1 | 12.69 | 22.7 | `0/0/0` |
| PDF Raster 150 DPI PNG (× 80) | `Par All: Morion.Document.Graphics` | 130.9 | 1.6365 | 611.1 | **34.05×** | 1859.4 | 14.20 | 531.0 | `1/1/1` |
| Markdown → HTML5 (× 2,000) | `Seq 1T: Markdig 0.40` | 156.9 | 0.0785 | 12,746.7 | **1.00×** | 187.5 | 1.20 | 44.6 | `0/0/0` |
| Markdown → HTML5 (× 2,000) | `Seq 1T: Morion.Document.Markdown` | 115.7 | 0.0578 | 17,288.9 | **1.36×** | 125.0 | 1.08 | 90.8 | `1/0/0` |
| Markdown → HTML5 (× 2,000) | `Par All: Markdig 0.40` | 23.2 | 0.0116 | 86,078.5 | **6.75×** | 265.6 | 11.43 | 45.2 | `0/0/0` |
| Markdown → HTML5 (× 2,000) | `Par All: Morion.Document.Markdown` | 17.1 | 0.0086 | 116,667.1 | **9.15×** | 296.9 | 17.32 | 91.7 | `1/0/0` |

## 6. 輸出等價性與視覺保真度硬閘門（18/18 PASS）

| 驗證項目 | 領域 | 目標規格 | 狀態 | PSNR | SSIM | 實測指標明細 |
| :--- | :---: | :--- | :---: | ---: | ---: | :--- |
| `Raster_Invoice_150Dpi_MorionVsSkia` | graphics | A4 150 DPI RGBA32 | **PASS** | 23.31 dB | 0.96696 | Dim=1240x1754 \| PSNR=23.31 dB \| SSIM=0.9670 \| MAE=3.03 |
| `Raster_Dashboard_150Dpi_MorionVsSkia` | graphics | A4 150 DPI RGBA32 | **PASS** | 29.86 dB | 0.99095 | Dim=1240x1754 \| PSNR=29.86 dB \| SSIM=0.9910 \| MAE=0.74 |
| `Raster_UnicodeCjk_150Dpi_MorionVsSkia` | graphics | A4 150 DPI CJK RGBA32 | **PASS** | 24.80 dB | 0.97618 | Dim=1240x1754 \| PSNR=24.80 dB \| SSIM=0.9762 \| MAE=2.00 |
| `PixelDiff_Determinism_And_Heatmap` | graphics | 150 DPI Heatmap PNG | **PASS** | ∞ dB | 1.00000 | SelfDiff=0px (PSNR=INF dB, SSIM=1.00000) \| PatchedChanged=20521px (0.944%), Heatmap=119999B |
| `Pdf_LayoutPagination_Parity_VsQuestPDF` | pdf | Invoice 1p + Report 100r | **PASS** | - | - | Invoice pages=1/1 \| Report100 pages=3/3 |
| `Pdf_TextExtraction_SmallAndLarge_VsPdfPig` | pdf | 1p & 500-row PDFs | **PASS** | - | - | 1p chars: Morion=1996/PdfPig=1861 \| 500-row chars: Morion=24109/PdfPig=21525 |
| `Pdf_Linearize_AnnexF_LosslessText` | pdf | ISO 32000-1 Annex F | **PASS** | - | - | Bytes=16233B \| /Linearized=True \| ExtractedChars=4759 |
| `Pdf_TrueContentStripping_Redaction` | pdf | Content Stream Strip | **PASS** | - | - | SourceTokenRemoved=True \| OutputBytes=5501B |
| `Pdf_Html5Css3_DirectLayoutCompiler` | pdf | 50-Row HTML Table | **PASS** | - | - | Pages=2 \| Bytes=9225B \| Chars=2448 |
| `Word_ReadExtract_ExactCharParity` | ooxml | 20-Row & 200-Row .docx | **PASS** | - | - | 20-Row=4940/4940 chars (diff=0) \| 200-Row=19858/19858 chars (diff=0) |
| `Word_Merge5Docs_And_MustacheBind25Rows` | ooxml | Merge + Template Loop | **PASS** | - | - | Merged5Docs=5517B \| BoundTableRows=26 (1 hdr + 25 items) |
| `Excel_DomAndStreaming_ExactCellRowParity` | ooxml | 500 DOM & 10,000 Stream | **PASS** | - | - | DOM500=3006/3006 cells \| Stream10k=10001/10001 rows (exact match) |
| `PowerPoint_SlideText_ExactCharParity` | ooxml | 10-Slide & 30-Slide .pptx | **PASS** | - | - | 10-Slide=2619/2619 chars (diff=0) \| 30-Slide=8331/8331 chars (diff=0) |
| `Formula_InMemory_Vs_PackageCachedValues` | formulas | 50 Cross-Sheet Formulas | **PASS** | - | - | Evaluated=50/50 error-free \| CachedWorkbookBytes=7530B |
| `Math_PdfVectorOverlay_MetadataRoundTrip` | math | 4 Vector Equations Form XObject | **PASS** | - | - | PersistedEquations=4/4 \| PdfBytes=9213B |
| `Markdown_ForwardHtml5_MermaidSvgAndMath` | markdown | Standalone Fluent HTML5 | **PASS** | - | - | HtmlChars=7880 \| InlineMermaidSvg=True |
| `Markdown_Ooxml_BidirectionalRoundTrip` | markdown | MD <-> DOCX / XLSX / PPTX | **PASS** | - | - | RevWord=664ch \| RevXlsx=236ch \| RevPptx=755ch |
| `Markdown_ToCSharp_All4FluentTargets` | markdown | Word / PDF / PPTX / XLSX Codegen | **PASS** | - | - | C# sizes: Word=2875ch, PDF=4838ch, PPTX=2336ch, XLSX=1402ch |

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

- **速度與尾端延遲表現**：跨全部 `37` 個對比場景，Morion 幾何平均快 **`4.92×`**，且 `Median (P50)` 與 `P95` 尾端延遲緊貼 `Mean`，無突發抖動。在 PDF 排版與讀取、萬列 Excel 串流寫入／讀取、OMML 公式編解碼與雙向 Markdown 轉檔中，因消除 XML DOM 反射包裝與 P/Invoke 跨界呼叫，呈現顯著吞吐優勢。
- **託管 vs. 非託管記憶體透明度**：`QuestPDF` 與 `SkiaSharp` 底層依賴數十 MB 之原生 C++ `libSkiaSharp` / `HarfBuzz` 動態庫，其原生堆積配置**不會**顯示於 .NET `[MemoryDiagnoser]` 的 `Allocated` 欄位中；相對地，`Morion.Document` 與 `Morion.Document.Graphics` 100% 運行於純託管 .NET 10 記憶體（`AllowUnsafeBlocks=false`、0 原生 DLL），所有字型子集化、DEFLATE 壓縮與光柵緩衝皆完整受 .NET GC 與 `ArrayPool<T>` 追蹤且跨對比場景幾何平均託管配置比仍達 **`0.43×`**。
- **完整 Office 主題結構、Mermaid 圖表光柵化與極簡裸 XML 權衡**：在小型 OOXML 建立基準中，`OpenXml SDK` 手寫基準僅輸出最精簡裸 XML 節點，而 `MorionDocument.CreateWord()` / `CreatePresentation()` 自動輸出完整 Fluent 佈景主題、樣式表與母片（通過 Microsoft 365 `OpenXmlValidator` 零錯誤驗證）。同理，在 `Markdown_ToWord_RichDoc` 中，`Morion.Document.Markdown` 會將內嵌 Mermaid 流程圖自動排版並透過純軟引擎光柵化為高解析 PNG 圖檔嵌入 `.docx`、同時將 LaTeX 轉為原生 OMML 數學物件（而 `Markdig + OpenXml` 對照組僅將 Mermaid 當作純文字程式碼段落輸出）；在 `Reverse_PdfToMarkdown` 中，Morion 完整重建標題層級、粗斜體、GFM 表格與超連結（`PdfPig` 僅擷取扁平純文字）；而在 `Math_Omml_Encode_12Presets` 中，Morion 執行完整 LaTeX 語法解析至 OMML AST（`9.344 μs`，與僅包裝既有 XML 字串之對照組達 `1.03×` 持平且託管配置僅 `0.34×`）。

### 8.2 權衡風險評估與最終結論

- **高併發擴展性觀察**：`--batch-throughput` 實測顯示 Morion 所有文件產生器、串流讀寫器、525 公式引擎與純軟 PDF 光柵化器皆無全域互斥鎖瓶頸（`Lock Contentions = 0.0000`），在多核心平行批次負載下具備優異的線性吞吐擴展性。
- **最終判定**：**[x] 採用 Candidate（`Morion.Document` / `Morion.Document.Graphics` / `Morion.Document.Markdown` v1.0.0）** — 同時滿足 NativeAOT 單一執行檔部署、零原生二進位相依、公開標準一致性與卓越的速度／GC 綜合效率。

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
