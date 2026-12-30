(() => {
  "use strict";

  const API_DATA = window.MORION_API_DATA || null;

  function formatBytes(bytes) {
    if (typeof bytes !== "number" || !Number.isFinite(bytes) || bytes <= 0) return "—";
    if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
    if (bytes >= 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${bytes} B`;
  }

  // Dynamically sync DLL sizes and type/member counts from api-data.js if available
  const apiPkgMap = new Map();
  let totalDllBytes = 7953408;
  let totalTypes = 988;
  let totalNamespaces = 34;
  let totalMembers = 9444;

  if (API_DATA && Array.isArray(API_DATA.packages) && Array.isArray(API_DATA.types)) {
    let sumBytes = 0;
    for (const p of API_DATA.packages) {
      apiPkgMap.set(p.id, p);
      if (typeof p.dllBytes === "number" && p.dllBytes > 0) sumBytes += p.dllBytes;
    }
    if (sumBytes > 0) totalDllBytes = sumBytes;
    totalTypes = API_DATA.types.length;
    totalNamespaces = Array.isArray(API_DATA.namespaces) ? API_DATA.namespaces.length : 34;
    totalMembers = API_DATA.types.reduce(
      (acc, ty) => acc + ty.ctors.length + ty.props.length + ty.methods.length + ty.events.length + ty.fields.length + ty.enumValues.length,
      0
    );
  }

  const totalSizeStr = formatBytes(totalDllBytes);
  const coreOnlyBytes = apiPkgMap.get("Morion.Document.Core")?.dllBytes || 360448;
  const ooxmlBytes = apiPkgMap.get("Morion.Document.OoxmlCommon")?.dllBytes || 483840;
  const wordBytes = apiPkgMap.get("Morion.Document.Wordprocessing")?.dllBytes || 920064;
  const presBytes = apiPkgMap.get("Morion.Document.Presentation")?.dllBytes || 1247744;
  const sheetBytes = apiPkgMap.get("Morion.Document.Spreadsheet")?.dllBytes || 2011648;
  const pdfBytes = apiPkgMap.get("Morion.Document.Pdf")?.dllBytes || 1633792;
  const umbrellaBytes = apiPkgMap.get("Morion.Document")?.dllBytes || 283648;
  const gfxBytes = apiPkgMap.get("Morion.Document.Graphics")?.dllBytes || 76800;
  const mdCoreBytes = apiPkgMap.get("Morion.Document.Markdown.Core")?.dllBytes || 587776;
  const mdBytes = apiPkgMap.get("Morion.Document.Markdown")?.dllBytes || 347648;
  const purePdfFootprint = formatBytes(coreOnlyBytes + pdfBytes);

  const I18N = {
    en: {
      pageTitle: "Morion Document v1.1.0 — Pure .NET 10 NativeAOT Document & Office Engine",
      "nav.overview": "Overview",
      "nav.packages": "Packages",
      "nav.tutorials": "Tutorials",
      "nav.benchmarks": "Benchmarks",
      "nav.apiDocs": "API Docs",
      "nav.formats": "Formats",
      "nav.searchPlaceholder": "Search DOCX, 525-fn, PDF/A, PAdES...",
      "hero.eyebrow": "PURE .NET 10 NATIVEAOT · ZERO CORE EXTERNAL DEPS · ZERO UNSAFE · BUILT WITH GEMINI NEON",
      "hero.title": "Pure .NET 10 Office Open XML & PDF 1.7/2.0 Engine, Engineered for NativeAOT.",
      "hero.subtitle": "Zero-dependency OOXML (.docx/.xlsx/.pptx/.thmx) & composable PDF 1.7/2.0 core with a 525-function Excel 365 AST evaluator, Track Changes, PDF/A & PDF/UA, PAdES signing, zero-Skia Morion.Graphics rasterizer, and bidirectional Markdown/Mermaid/LaTeX bridge.",
      "hero.kpiVersion": `v1.1.0 · ${totalSizeStr} DLLs`,
      "hero.kpiDeps": "0 Native DLLs · 0 Unsafe",
      "hero.kpiApi": `9 Suites · ${totalTypes} Types · 0 Fail`,
      "hero.kpiAot": "525 Excel Fns · PDF/A & UA",
      "hero.ctaTutorials": "Tutorials & Migration",
      "hero.ctaBenchmarks": "Benchmarks",
      "hero.ctaApi": "API Reference",
      "hero.ctaCookbook": "C# Quick Start",
      "hero.ctaReadme": "Open README",
      "common.copy": "Copy",
      "common.copied": "Copied!",
      "common.copyCode": "Copy C#",
      "whatsNew.title": "Release Highlights (v1.1.0)",
      "whatsNew.subtitle": `Maintenance, memory-efficiency, security & correctness release across 10 modular pure-managed .NET 10 NativeAOT NuGet packages (${totalSizeStr} total Release DLLs, 0 unsafe blocks, 9/10 zero external NuGet deps).`,
      "packages.title": "Modular NuGet Architecture (10 Packages · v1.1.0)",
      "packages.subtitle": `All 10 pure-managed Release DLLs total ${totalSizeStr} (Pure PDF ${purePdfFootprint}, zero OOXML; Markdown.Core ${formatBytes(mdCoreBytes)}, 0 deps) with AllowUnsafeBlocks=false and IsAotCompatible=true.`,
      "features.title": "Open XML SDK & QuestPDF Parity Matrix",
      "features.subtitle": "Filter by document domain or search Word, Excel 365, PowerPoint, PDF/A, PAdES, Markdown, or zero-Skia rasterization.",
      "features.searchPlaceholder": "Filter rows...",
      "features.colCategory": "Domain",
      "features.colCapability": "Capability",
      "features.colImpl": "Morion Document Implementation",
      "features.colFallback": "Architecture & Safety",
      "features.noResults": "No matching capabilities found for the current filter.",
      "cookbook.title": "C# Developer Cookbook",
      "cookbook.subtitle": "Concise examples verified against Morion Document v1.1.0 public APIs. See Tutorials for full guides & Open XML SDK / QuestPDF migration.",
      "gallery.title": "Supported Formats & Companion Editor Ecosystem",
      "gallery.subtitle": "10 non-macro ECMA-376 Open XML formats, ISO 32000 PDF 1.7/2.0, bidirectional Markdown/Mermaid/LaTeX, and the sibling Morion Office editor suite.",
      "pack.title": "Build, Test, Benchmark & NuGet v1.1.0 Packaging",
      "pack.subtitle": "Build MorionDocument.sln with TreatWarningsAsErrors=true, pack all 10 packages in topological order, run all 9 cross-platform & isolation MSTest suites, execute BenchmarkDotNet runs, and regenerate docs data.",
      "pack.commandsHeading": "CLI Workflow (PowerShell)",
      "pack.outputsHeading": "Generated v1.1.0 NuGet Artifacts & Companion Suites",
      "pack.note": "All 10 core, format, umbrella, Markdown & Graphics libraries target net10.0 (C# 14) with AllowUnsafeBlocks=false, IsAotCompatible=true, and deterministic .snupkg symbol packages.",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.tutorials": "Tutorials & Migration",
      "footer.benchmarks": "Benchmarks",
      "footer.api": "API Reference",
      "footer.changelog": "Changelog",
      "footer.readmeEn": "README (English)",
      "footer.readmeZh": "README (繁體中文)",
      "footer.license": "MITNC-1.0 License"
    },
    "zh-TW": {
      pageTitle: "Morion Document v1.1.0 — 純 .NET 10 NativeAOT 文件與 Office 引擎",
      "nav.overview": "總覽首頁",
      "nav.packages": "套件架構",
      "nav.tutorials": "教學與遷移",
      "nav.benchmarks": "效能基準",
      "nav.apiDocs": "API 文件",
      "nav.formats": "格式支援",
      "nav.searchPlaceholder": "搜尋 DOCX、525 函式、PDF/A、PAdES...",
      "hero.eyebrow": "純 .NET 10 NATIVEAOT · 核心零外部 NUGET 相依 · 零 UNSAFE · BUILT WITH GEMINI NEON",
      "hero.title": "專為 NativeAOT 打造的純 .NET 10 Office Open XML 與 PDF 1.7/2.0 統一文件引擎。",
      "hero.subtitle": "零外部相依 OOXML（.docx/.xlsx/.pptx/.thmx）與可組合 PDF 1.7/2.0 核心：內建 525 函式 Excel 365 AST 求值器、追蹤修訂、PDF/A 與 PDF/UA、PAdES 簽章驗簽、零 Skia Morion.Graphics 光柵化與雙向 Markdown/Mermaid/LaTeX 橋接。",
      "hero.kpiVersion": `v1.1.0 · 總計 ${totalSizeStr} DLL`,
      "hero.kpiDeps": "零原生動態庫 · 零 Unsafe",
      "hero.kpiApi": `9 測試集 · ${totalTypes} 型別 · 0 失敗`,
      "hero.kpiAot": "525 Excel 函式 · PDF/A & UA",
      "hero.ctaTutorials": "教學與遷移指南",
      "hero.ctaBenchmarks": "效能基準報表",
      "hero.ctaApi": "API 參考文件",
      "hero.ctaCookbook": "C# 快速範例",
      "hero.ctaReadme": "閱讀 README",
      "common.copy": "複製",
      "common.copied": "已複製！",
      "common.copyCode": "複製 C# 碼",
      "whatsNew.title": "v1.1.0 核心亮點與版本摘要",
      "whatsNew.subtitle": `維護、記憶體大幅最佳化、Morion.Graphics 1.1.1 同步與三輪深度稽核更新，涵蓋全部 10 個模組化純託管 .NET 10 NativeAOT NuGet 套件（Release DLL 總計 ${totalSizeStr}、零 unsafe、9/10 套件零外部 NuGet 相依）。`,
      "packages.title": "模組化 NuGet 套件架構（10 套件 · v1.1.0）",
      "packages.subtitle": `全部 10 個純託管 Release DLL 合計 ${totalSizeStr}（純 PDF 僅 ${purePdfFootprint}、零 OOXML；Markdown.Core ${formatBytes(mdCoreBytes)}、零相依），全面啟用 AllowUnsafeBlocks=false 與 IsAotCompatible=true。`,
      "features.title": "Open XML SDK 與 QuestPDF 功能對標矩陣",
      "features.subtitle": "依文件領域篩選或搜尋 Word、Excel 365、PowerPoint、PDF/A、PAdES、Markdown 與零 Skia 光柵化能力。",
      "features.searchPlaceholder": "篩選項目...",
      "features.colCategory": "領域",
      "features.colCapability": "功能項目",
      "features.colImpl": "Morion Document 實作",
      "features.colFallback": "架構與安全設計",
      "features.noResults": "找不到符合目前篩選條件的項目。",
      "cookbook.title": "C# 開發者實戰範例",
      "cookbook.subtitle": "所有範例皆對齊 Morion Document v1.1.0 真實公開 API；完整教學與 Open XML SDK / QuestPDF 遷移對照請見「教學與遷移」頁面。",
      "gallery.title": "支援格式矩陣與 DocumentEditor 編輯器生態系",
      "gallery.subtitle": "涵蓋 10 種無巨集 ECMA-376 Open XML 格式、ISO 32000 PDF 1.7/2.0、雙向 Markdown/Mermaid/LaTeX，以及兄弟工作區 Morion Office 編輯套件。",
      "pack.title": "建置、測試、效能基準與 NuGet v1.1.0 打包指南",
      "pack.subtitle": "以 TreatWarningsAsErrors=true 建置解決方案、依拓樸順序封裝全部 10 套件、執行全部 9 組 MSTest 與隔離測試套件、BenchmarkDotNet 評測，並更新文件資料。",
      "pack.commandsHeading": "CLI 建置與評測指令（PowerShell）",
      "pack.outputsHeading": "產出之 v1.1.0 NuGet 套件與編輯器家族",
      "pack.note": "全部 10 個核心、格式、傘狀、Markdown 與 Graphics 函式庫皆鎖定 net10.0（C# 14）、AllowUnsafeBlocks=false、IsAotCompatible=true，並附帶決定性 .snupkg 符號套件。",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.tutorials": "教學與遷移",
      "footer.benchmarks": "效能基準",
      "footer.api": "API 參考文件",
      "footer.changelog": "版本更新日誌",
      "footer.readmeEn": "README（英文版）",
      "footer.readmeZh": "README（繁體中文）",
      "footer.license": "MITNC-1.0 授權條款"
    }
  };

  const WHATS_NEW = [
    {
      titleEn: "1. Full Offline OOXML SDK 3.5.1 Parity",
      titleZh: "1. 全離線非巨集 OOXML SDK 3.5.1 對齊",
      badge: "0 Schema Errors",
      descEn: "16/16 (100%) PPT-specific parts W&R (0 stubs) with PresentationReader; Word 41/58 W / 38/58 R (92.2% w:* R/W); Excel 53/83 W / 46/83 R (85.9% x:* R/W) + 7+1 RdRichValue* parts; cross-format SmartArt (dgm:*) & Extended Charts (cx:* + 3D/Surface/OfPie/PivotCharts).",
      descZh: "PPT 專屬 Part 達 16/16（100%）讀寫全齊且 0 存根並新增 PresentationReader；Word 41/58 W / 38/58 R（w:* 對等 92.2%）；Excel 53/83 W / 46/83 R（x:* 對等 85.9%）並支援 7+1 個 RdRichValue*；跨三格式 SmartArt 與擴充圖表全線接通。",
      tags: ["16/16 PPT Parts", "SmartArt + ChartEx", "R/W Parity"]
    },
    {
      titleEn: "2. 525-Function Excel 365 & 50k Streaming",
      titleZh: "2. Excel 365 525 函式引擎與五萬列串流",
      badge: "Zero-ZIP Eval",
      descEn: "Offline AST evaluator across 12 categories (LAMBDA, LET, XLOOKUP, FILTER, GROUPBY, PIVOTBY), _xlfn./xl/metadata.xml (XLDAPR + XLRICHVALUE) compatibility, zero-ZIP cross-sheet evaluation, and forward-only StreamingWorkbookWriter/Reader.",
      descZh: "離線涵蓋 12 分類 525 函式（LAMBDA、LET、XLOOKUP、FILTER、GROUPBY、PIVOTBY）、_xlfn./xl/metadata.xml 動態陣列與富資料相容輸出、零 ZIP 跨表求值，以及五萬列以上低記憶體正向串流。",
      tags: ["525 Functions", "XLDAPR / _xlfn.", "XmlReader Stream"]
    },
    {
      titleEn: "3. Composable PDF 1.7/2.0 & Compliance",
      titleZh: "3. 可組合 PDF 1.7/2.0 排版與企業合規",
      badge: "PDF/A & PAdES",
      descEn: "QuestPDF-style Compose, pure-managed HTML5+CSS3→PDF, TTF/OTF CFF GSUB/GPOS/BiDi shaping, PDF/A (1b–4e), PDF/UA-1/2, Factur-X, pure-BCL X.509/CMS PAdES (B-B..B-LTA), physical content-stripping redaction, OCR 3 Tr, XFA flatten & PDF ⇄ OOXML.",
      descZh: "QuestPDF 風格 Compose 排版、純託管 HTML5+CSS3 轉 PDF、TTF/OTF CFF 塑形、PDF/A 全世代與 PDF/UA-1/2、Factur-X、純 BCL X.509/CMS PAdES 簽章驗簽、實體剝離密文、可插拔 OCR、XFA 平面化與雙向 PDF ⇄ OOXML。",
      tags: ["HTML5 → PDF", "PAdES B-B..B-LTA", "True Redaction"]
    },
    {
      titleEn: "4. 10-Package Modular Split & Zero-External-Dep Markdown Core",
      titleZh: "4. 十套件模組化拆分與零外部相依 Markdown Core",
      badge: "9/10 Zero Deps",
      descEn: "Standalone Pure PDF (Core + Pdf) ships in 1.86 MB (zero OOXML) and Markdown.Core in 565.0 KB (0 deps, CommonMark/GFM/13-family Mermaid). Morion.Document.Graphics (63.5 KB, Pdf only) adds PdfGraphics; Markdown (334.5 KB, 0 external deps) bridges Markdown/LaTeX/Mermaid.",
      descZh: "獨立純 PDF（Core + Pdf）僅 1.86 MB（零 OOXML），Markdown.Core 僅 565.0 KB（零相依、支援 CommonMark／GFM／13 家族 Mermaid）。Graphics（63.5 KB、僅相依 Pdf）提供光柵；Markdown（334.5 KB、零外部相依）提供雙向轉換。",
      tags: ["2,279 Pass", "5/5 NativeAOT", "9/10 Zero Deps"]
    }
  ];

  function renderWhatsNew() {
    const grid = document.getElementById("whatsNewGrid");
    if (!grid) return;
    grid.innerHTML = WHATS_NEW.map((item) => {
      const title = lang === "zh-TW" ? item.titleZh : item.titleEn;
      const desc = lang === "zh-TW" ? item.descZh : item.descEn;
      return `<article class="glass-card pkg-card"><div class="pkg-card-top"><h3 class="pkg-name">${escapeHtml(title)}</h3><span class="pkg-badge">${escapeHtml(item.badge)}</span></div><p class="pkg-summary">${escapeHtml(desc)}</p><div class="pkg-tags">${item.tags.map((tag) => `<span class="tag-chip">${escapeHtml(tag)}</span>`).join("")}</div></article>`;
    }).join("");
  }

  const PACKAGES = [
    {
      id: "Morion.Document.Core",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(coreOnlyBytes),
      dllBytes: coreOnlyBytes,
      typeCount: apiPkgMap.get("Morion.Document.Core")?.typeCount || 98,
      badge: "Base · 0 Deps",
      descEn: "Pure-BCL zero-dependency shared primitives, colors, metadata, enums, image codec/effect contracts, chart/theme/math AST models & C# codegen helpers.",
      descZh: "純 BCL 零相依共用原語、色彩、中繼資料、列舉、影像編解碼契約、圖表／主題／數學 AST 模型與 C# 程式碼生成輔助。",
      tagsEn: ["0 External Deps", `DLL ${formatBytes(coreOnlyBytes)}`, "unsafe=false"],
      tagsZh: ["0 外部相依", `DLL ${formatBytes(coreOnlyBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.OoxmlCommon",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(ooxmlBytes),
      dllBytes: ooxmlBytes,
      typeCount: apiPkgMap.get("Morion.Document.OoxmlCommon")?.typeCount || 53,
      badge: "Core only",
      descEn: "Shared OPC ZIP/Flat-OPC, XML security, validator, inspector, DrawingML media, shared charts/ChartEx, SmartArt, OMML codec, OoxmlTheme package extensions & template binder.",
      descZh: "共用 OPC ZIP／Flat-OPC、XML 安全防線、驗證與檢視器、DrawingML 媒體、共用圖表／ChartEx、SmartArt、OMML 編解碼、主題封裝擴充與套版綁定器。",
      tagsEn: ["Refs: Core", `DLL ${formatBytes(ooxmlBytes)}`, "unsafe=false"],
      tagsZh: ["相依：Core", `DLL ${formatBytes(ooxmlBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.Wordprocessing",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(wordBytes),
      dllBytes: wordBytes,
      typeCount: apiPkgMap.get("Morion.Document.Wordprocessing")?.typeCount || 158,
      badge: "Word · 1.64 MB",
      descEn: "Standalone Word (.docx/.dotx/Flat-OPC) authoring, reading, templates, Track Changes, merger, HTML5 & C# converters with MorionWord facade.",
      descZh: "獨立 Word（.docx/.dotx/Flat-OPC）建檔、讀取、套版、追蹤修訂、合併、HTML5 與 C# 轉換器暨 MorionWord 統一入口。",
      tagsEn: ["Core + OoxmlCommon", `DLL ${formatBytes(wordBytes)}`, "unsafe=false"],
      tagsZh: ["Core + OoxmlCommon", `DLL ${formatBytes(wordBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.Presentation",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(presBytes),
      dllBytes: presBytes,
      typeCount: apiPkgMap.get("Morion.Document.Presentation")?.typeCount || 157,
      badge: "PPT · 1.96 MB",
      descEn: "Standalone PowerPoint (.pptx/.potx/.ppsx/.sldx, 16/16 PPT parts), PresentationReader, slide inspector extension, WCAG 2.1 layout audit, merger & MorionPresentation facade.",
      descZh: "獨立 PowerPoint（.pptx/.potx/.ppsx/.sldx、16/16 PPT Part）、PresentationReader、投影片檢視擴充、WCAG 2.1 版面稽核、合併與 MorionPresentation 入口。",
      tagsEn: ["Core + OoxmlCommon", `DLL ${formatBytes(presBytes)}`, "unsafe=false"],
      tagsZh: ["Core + OoxmlCommon", `DLL ${formatBytes(presBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.Spreadsheet",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(sheetBytes),
      dllBytes: sheetBytes,
      typeCount: apiPkgMap.get("Morion.Document.Spreadsheet")?.typeCount || 255,
      badge: "Excel · 2.63 MB",
      descEn: "Standalone Excel (.xlsx/.xltx) engine with 525-function Excel 365 AST evaluator, forward-only 50k+ streaming, A1 rewriter, templates, merger & MorionSpreadsheet facade.",
      descZh: "獨立 Excel（.xlsx/.xltx）引擎：525 函式 Excel 365 AST 求值器、五萬列正向串流、A1 公式改寫、套版、合併與 MorionSpreadsheet 入口。",
      tagsEn: ["Core + OoxmlCommon", `DLL ${formatBytes(sheetBytes)}`, "unsafe=false"],
      tagsZh: ["Core + OoxmlCommon", `DLL ${formatBytes(sheetBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.Pdf",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(pdfBytes),
      dllBytes: pdfBytes,
      typeCount: apiPkgMap.get("Morion.Document.Pdf")?.typeCount || 144,
      badge: "Zero OOXML · 1.86 MB",
      descEn: "Standalone PDF 1.7/2.0 engine (refs Core only, zero OOXML): MorionPdf facade, Compose layout, HTML5→PDF, CFF/TTF shaping, PDF/A (1b–4e), PDF/UA-1/2, PAdES, redaction, OCR & XFA.",
      descZh: "獨立 PDF 1.7/2.0 引擎（僅相依 Core、零 OOXML）：MorionPdf 入口、Compose 排版、HTML5→PDF、CFF/TTF 塑形、PDF/A、PDF/UA-1/2、PAdES、真密文、OCR 與 XFA。",
      tagsEn: ["Refs: Core only", `DLL ${formatBytes(pdfBytes)}`, "unsafe=false"],
      tagsZh: ["僅相依 Core", `DLL ${formatBytes(pdfBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(umbrellaBytes),
      dllBytes: umbrellaBytes,
      typeCount: apiPkgMap.get("Morion.Document")?.typeCount || 9,
      badge: "Umbrella · All 6",
      descEn: "Unified MorionDocument façade referencing all 6 sub-packages, providing cross-format OOXML ⇄ PDF conversion, HTML5/C# exporters & PdfWordTableExtensions bridge.",
      descZh: "統一 MorionDocument 傘狀入口（引用上述全部 6 子套件），提供跨格式 OOXML ⇄ PDF 轉檔、HTML5／C# 匯出與 PdfWordTableExtensions 相容橋接。",
      tagsEn: ["0 External Deps", `DLL ${formatBytes(umbrellaBytes)}`, "unsafe=false"],
      tagsZh: ["0 外部相依", `DLL ${formatBytes(umbrellaBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.Graphics",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(gfxBytes),
      dllBytes: gfxBytes,
      typeCount: apiPkgMap.get("Morion.Document.Graphics")?.typeCount || 10,
      badge: "Pdf only · Zero-Skia",
      descEn: "Swappable zero-Skia imaging codec, artistic raster effects, SVG & PDF page rasterizer bridge (refs Pdf only + Morion.Graphics 1.1.1, SourceGen + RegisterIfUnset) with pixel-diff heatmaps.",
      descZh: "零 Skia 可抽換影像編解碼、濾鏡、SVG 與 PDF 頁面光柵化橋接（僅相依 Pdf + Morion.Graphics 1.1.1，SourceGen + RegisterIfUnset 自動註冊）與像素差異熱力圖。",
      tagsEn: ["Refs: Pdf only", `DLL ${formatBytes(gfxBytes)}`, "unsafe=false"],
      tagsZh: ["僅相依 Pdf", `DLL ${formatBytes(gfxBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.Markdown.Core",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(mdCoreBytes),
      dllBytes: mdCoreBytes,
      typeCount: apiPkgMap.get("Morion.Document.Markdown.Core")?.typeCount || 86,
      badge: "0 Deps · Mermaid",
      descEn: "Pure-BCL zero-dependency CommonMark 0.31, GFM, 13-family Mermaid vector SVG, fenced code blocks, inline color-code pills & XSS-safe HTML5 engine (MorionMarkdown facade).",
      descZh: "純 BCL 零外部相依 CommonMark 0.31、GFM、13 家族 Mermaid 向量 SVG、程式碼區塊、行內色碼膠囊與防 XSS HTML5 引擎（MorionMarkdown 入口）。",
      tagsEn: ["0 External Deps", `DLL ${formatBytes(mdCoreBytes)}`, "unsafe=false"],
      tagsZh: ["0 外部相依", `DLL ${formatBytes(mdCoreBytes)}`, "unsafe=false"]
    },
    {
      id: "Morion.Document.Markdown",
      tfm: "net10.0",
      unsafe: false,
      dllSize: formatBytes(mdBytes),
      dllBytes: mdBytes,
      typeCount: apiPkgMap.get("Morion.Document.Markdown")?.typeCount || 18,
      badge: "0 Ext Deps · Bridge",
      descEn: "Bidirectional NativeAOT bridge connecting Morion.Document.Markdown.Core and Morion.Document (0 external NuGet deps): CommonMark / GFM / LaTeX Math / 13-family Mermaid vector SVG ⇄ PDF/DOCX/PPTX/XLSX/HTML5/C#.",
      descZh: "串接 Morion.Document.Markdown.Core 與 Morion.Document 之雙向 NativeAOT 橋接（零外部 NuGet 相依）：CommonMark / GFM / LaTeX / 13 家族 Mermaid 向量 SVG ⇄ PDF/DOCX/PPTX/XLSX/HTML5/C#。",
      tagsEn: ["0 External Deps", `DLL ${formatBytes(mdBytes)}`, "unsafe=false"],
      tagsZh: ["0 外部相依", `DLL ${formatBytes(mdBytes)}`, "unsafe=false"]
    }
  ];

  const CATEGORIES = [
    { key: "all", en: "All", zh: "全部" },
    { key: "word", en: "Word & Revisions", zh: "Word 與追蹤修訂" },
    { key: "excel", en: "Excel 365 & Streaming", zh: "Excel 365 與串流" },
    { key: "pptx", en: "PowerPoint & Math", zh: "PowerPoint 與公式" },
    { key: "pdf", en: "PDF 1.7/2.0 & Enterprise", zh: "PDF 1.7/2.0 與企業合規" },
    { key: "bridges", en: "Graphics & Markdown", zh: "影像與 Markdown 橋接" },
    { key: "security", en: "Security & NativeAOT", zh: "安全防線與 NativeAOT" }
  ];

  const MATRIX_ROWS = [
    {
      cat: "word",
      capEn: "Fluent Word Authoring, 4-Way Direction & Dual-Mode TOC",
      capZh: "流暢式 Word 建檔、四向書寫與雙模式目錄",
      implEn: "<code>WordDocumentBuilder</code> (<code>.docx</code>/<code>.dotx</code>/Flat OPC <code>.xml</code>), <code>WordTablePreset</code>, 4-way vertical/RTL writing direction, image/text watermarks, and <code>IndexOnly</code> / <code>StaticContent</code> TOC.",
      implZh: "<code>WordDocumentBuilder</code>（<code>.docx</code>/<code>.dotx</code>/Flat OPC <code>.xml</code>）、<code>WordTablePreset</code>、直書/RTL 四向書寫、圖片/文字浮水印與雙模式目錄。",
      fbEn: "Strict ECMA-376 child-element schema order; zero OpenXml SDK dependency.",
      fbZh: "嚴守 ECMA-376 子節點順序規範，零 Open XML SDK 執行期相依。"
    },
    {
      cat: "word",
      capEn: "Native Track Changes, Content Controls, Threaded Comments & Fonts",
      capZh: "原生追蹤修訂、內容控制項、執行緒註解與混淆字型",
      implEn: "<code>w:ins</code>/<code>w:del</code>/7 <code>*PrChange</code>/<code>MoveFrom</code>/<code>MoveTo</code>, <code>AddContentControl</code> (8 <code>w:sdt</code> kinds + <code>CustomXmlPart</code>), <code>AddThreadedComment</code>/<code>AddCommentReply</code>/<code>ResolveComment</code>, <code>AddEmbeddedFont</code> (<code>WordFontObfuscator</code>), <code>AddGlossaryEntry</code>, <code>AddDocumentTask</code>, <code>WithWebSettings</code>, <code>WithCoverPageProperties</code>, <code>AddAltChunkHtml</code>, <code>AddBibliographySource</code>, <code>WithMailMerge</code>, <code>AddDrawingShape</code>/<code>AddDrawingShapeGroup</code> &amp; <code>TemplateDataModel</code>.",
      implZh: "<code>w:ins</code>/<code>w:del</code>/7 種 <code>*PrChange</code>/<code>MoveFrom</code>/<code>MoveTo</code>、<code>AddContentControl</code>（8 類 <code>w:sdt</code> + <code>CustomXmlPart</code>）、<code>AddThreadedComment</code>/<code>AddCommentReply</code>/<code>ResolveComment</code>、<code>AddEmbeddedFont</code>（<code>WordFontObfuscator</code>）、<code>AddGlossaryEntry</code>、<code>AddDocumentTask</code>、<code>WithWebSettings</code>、<code>WithCoverPageProperties</code>、<code>AddAltChunkHtml</code>、<code>AddBibliographySource</code>、<code>WithMailMerge</code>、<code>AddDrawingShape</code>/<code>AddDrawingShapeGroup</code> 與 <code>TemplateDataModel</code>。",
      fbEn: "<code>92.2%</code> <code>w:*</code> R/W parity (261/283); 0 reflection &amp; span lookups.",
      fbZh: "<code>w:*</code> 讀寫對等度 <code>92.2%</code>（261/283）；零反射且採 Span 查鍵。"
    },
    {
      cat: "excel",
      capEn: "525-Function Excel 365 AST, Rich Data & Dynamic Arrays",
      capZh: "525 函式 Excel 365 AST、富資料型別與動態陣列",
      implEn: "<code>SpreadsheetFormulaParser</code>/<code>Catalog</code> (525 fns incl. <code>LAMBDA</code>/<code>LET</code>/<code>XLOOKUP</code>/<code>GROUPBY</code>), <code>WithRichData</code> (<code>7+1</code> <code>RdRichValue*</code> + <code>xl/metadata.xml</code> <code>XLDAPR</code>/<code>XLRICHVALUE</code>), <code>AddSparklineGroup</code>, <code>AddSlicer</code>, <code>AddTimeline</code>, <code>AddPivotTable</code>/<code>AddPivotChart</code>, <code>AddChartSheet</code>, <code>AddNamedSheetView</code>, <code>AddThreadedComment</code> &amp; <code>SetRichValue</code>.",
      implZh: "<code>SpreadsheetFormulaParser</code>/<code>Catalog</code>（525 函式）、<code>WithRichData</code>（<code>7+1</code> <code>RdRichValue*</code> + <code>xl/metadata.xml</code>）、<code>AddSparklineGroup</code>、<code>AddSlicer</code>、<code>AddTimeline</code>、<code>AddPivotTable</code>/<code>AddPivotChart</code>、<code>AddChartSheet</code>、<code>AddNamedSheetView</code>、<code>AddThreadedComment</code> 與 <code>SetRichValue</code>。",
      fbEn: "<code>85.9%</code> <code>x:*</code> R/W parity; deterministic <code>#CIRC!</code> &amp; bounds guards.",
      fbZh: "<code>x:*</code> 讀寫對等度 <code>85.9%</code>；內建 <code>#CIRC!</code> 循環與陣列上限保護。"
    },
    {
      cat: "excel",
      capEn: "Forward-Only Streaming & Enterprise A1 Range Rewriter",
      capZh: "低記憶體正向串流與企業級 A1 範圍公式改寫",
      implEn: "<code>StreamingWorkbookWriter</code> / <code>StreamingWorkbookReader</code> for 50,000+ rows without DOM bloat, plus <code>A1Range</code>, <code>A1FormulaReferenceRewriter</code>, autofill &amp; <code>&lt;dxfs&gt;</code> conditional formats.",
      implZh: "<code>StreamingWorkbookWriter</code>／<code>StreamingWorkbookReader</code> 支援五萬列以上零 DOM 膨脹串流，搭配 <code>A1Range</code>、公式平移改寫、自動填滿與條件格式。",
      fbEn: "<code>XmlWriter</code>/<code>XmlReader</code> direct stream pipeline; unboxed <code>StreamingCellValue</code>.",
      fbZh: "<code>XmlWriter</code>／<code>XmlReader</code> 直寫壓縮流與無裝箱 <code>StreamingCellValue</code>。"
    },
    {
      cat: "pptx",
      capEn: "16/16 PPT Parts, PresentationReader, Transitions & Themes",
      capZh: "16/16 PPT 專屬 Part、PresentationReader、轉場與主題",
      implEn: "<code>PresentationReader.Read</code> (<code>16/16</code> PPT parts, <code>0</code> stubs), <code>WithViewProperties</code>, <code>WithShowProperties</code>, <code>WithHandoutMaster</code>, <code>WithPhotoAlbum</code>, <code>AddCustomShow</code>, <code>WithSlideSyncData</code>, <code>AddTag</code>, <code>AddModernComment</code>, <code>AddGroup</code>, <code>WithTransition(SlideTransitionKind.Morph)</code>, <code>AddAnimation</code>/<code>AddMotionPathAnimation</code>, <code>AddAudio</code>/<code>AddVideo</code> &amp; <code>.thmx</code>.",
      implZh: "<code>PresentationReader.Read</code>（<code>16/16</code> PPT 專屬 Part、<code>0</code> 存根）、<code>WithViewProperties</code>、<code>WithShowProperties</code>、<code>WithHandoutMaster</code>、<code>WithPhotoAlbum</code>、<code>AddCustomShow</code>、<code>WithSlideSyncData</code>、<code>AddTag</code>、<code>AddModernComment</code>、<code>AddGroup</code>、<code>WithTransition(SlideTransitionKind.Morph)</code>、<code>AddAnimation</code>/<code>AddMotionPathAnimation</code>、<code>AddAudio</code>/<code>AddVideo</code> 與 <code>.thmx</code>。",
      fbEn: "Unified placeholder inheritance + WCAG 2.1 AA contrast &amp; overlap audit.",
      fbZh: "統一母片／版面佔位符繼承解析與 WCAG 2.1 AA 對比度稽核。"
    },
    {
      cat: "pptx",
      capEn: "Charts V3 / ChartEx, Cross-Format SmartArt & OMML Math",
      capZh: "圖表 V3／ChartEx、跨三格式 SmartArt 與 OMML 公式",
      implEn: "<code>ChartBuilder</code> (<code>With3DView</code>/<code>WithOfPieSplitPosition</code>/<code>WithPivotSource</code>/<code>AddUserShape</code>/<code>WithDefaultStyleParts</code>) + <code>AddExtendedChart</code> (<code>cx:*</code>) + <code>ChartStyleXmlWriter</code>, 5-part SmartArt via <code>AddSmartArt</code>/<code>SmartArtXmlCodec</code> across Word/Excel/PPT, plus <code>MathLatexParser</code>/<code>OmmlXmlCodec</code> &amp; vector PDF math.",
      implZh: "<code>ChartBuilder</code>（<code>With3DView</code>／<code>WithOfPieSplitPosition</code>／<code>WithPivotSource</code>／<code>AddUserShape</code>／<code>WithDefaultStyleParts</code>）+ <code>AddExtendedChart</code>（<code>cx:*</code>）+ <code>ChartStyleXmlWriter</code>、跨三格式 <code>AddSmartArt</code>/<code>SmartArtXmlCodec</code>，及雙向 LaTeX ⇄ OMML 與 PDF 向量數學。",
      fbEn: "<code>85.9%</code> <code>c:*</code> R/W parity; bounded recursion (<code>MaxDepth = 64</code>).",
      fbZh: "<code>c:*</code> 讀寫對等度 <code>85.9%</code>；遞迴深度防禦（<code>MaxDepth = 64</code>）。"
    },
    {
      cat: "pdf",
      capEn: "Composable PDF 1.7/2.0 Layout, HTML5+CSS3 & Vector SVG/QR",
      capZh: "可組合 PDF 1.7/2.0 排版、HTML5+CSS3 與向量 SVG/條碼",
      implEn: "<code>Compose</code> (<code>Column</code>, <code>Row</code>, <code>Grid</code>, <code>LayoutTable</code>, <code>MultiColumn</code>, <code>Layers</code>, <code>Canvas</code>, <code>QrCode</code>, <code>Barcode</code>, <code>Svg</code>, <code>OptionalLayer</code> OCG) &amp; <code>ConvertHtmlToPdf</code>.",
      implZh: "QuestPDF 風格 <code>Compose</code> 容器排版、原生向量 SVG／QR／Code128／OCG 可選圖層，以及純託管 <code>ConvertHtmlToPdf</code>。",
      fbEn: "TTF/OTF CFF subsetting with <code>GSUB</code>/<code>GPOS</code>/BiDi shaping; 0 native Skia/HarfBuzz.",
      fbZh: "內建 TTF/OTF CFF 字型子集與 <code>GSUB</code>/<code>GPOS</code>/BiDi 塑形，零原生 Skia/HarfBuzz。"
    },
    {
      cat: "pdf",
      capEn: "PDF/A, PDF/UA-1/2, PAdES B-B..B-LTA, Redaction & Bidirectional OOXML",
      capZh: "PDF/A、PDF/UA-1/2、PAdES 長期簽章、真密文與雙向 OOXML",
      implEn: "PDF/A (<code>1b</code>–<code>4e</code>), PDF/UA-1/2, Factur-X, Annex F linearization, <code>AuditPdfConformance</code>, pure-BCL X.509/CMS signing &amp; verification (<code>/DSS</code>, <code>/VRI</code>, <code>/DocTimeStamp</code>), content-stripping <code>ApplyPdfRedactions</code>, OCR <code>3 Tr</code>, XFA flatten, and PDF ⇄ DOCX/PPTX/XLSX.",
      implZh: "全世代 PDF/A（<code>1b</code>–<code>4e</code>）、PDF/UA-1/2、Factur-X、線性化、合規稽核、純 BCL X.509/CMS 簽章驗簽、真內容剝離密文、可插拔 OCR、XFA 平面化與 PDF ⇄ OOXML 雙向轉檔。",
      fbEn: "Physical operator stripping on redaction; AES-128/256 encryption &amp; tamper detection.",
      fbZh: "密文實體剝離底層文字串流不留殘跡；支援 AES-128/256 加密與簽章竄改偵測。"
    },
    {
      cat: "bridges",
      capEn: "Zero-Skia Rasterization & Pixel-Diff Bridge (Morion.Document.Graphics)",
      capZh: "零 Skia 光柵化與像素差異橋接（Morion.Document.Graphics）",
      implEn: "<code>PdfGraphics.ToPngAsync</code>, <code>ToJpegAsync</code>, <code>RasterizePagesAsync</code>, <code>ComparePagesAsync</code> red/green heatmaps, <code>MorionGraphicsImageCodecProvider</code> &amp; <code>MorionGraphicsImageEffectProvider</code>.",
      implZh: "<code>PdfGraphics.ToPngAsync</code>、<code>RasterizePagesAsync</code>、<code>ComparePagesAsync</code> 像素差異熱力圖，以及可抽換影像編解碼與特效提供者。",
      fbEn: "Compile-time <code>Morion.Graphics.SourceGen</code> + non-overwriting <code>RegisterIfUnset()</code>.",
      fbZh: "編譯期 <code>Morion.Graphics.SourceGen</code> + 不覆寫自訂實作之 <code>RegisterIfUnset()</code>。"
    },
    {
      cat: "bridges",
      capEn: "Bidirectional Markdown / Mermaid / LaTeX & C# Fluent Codegen",
      capZh: "雙向 Markdown／Mermaid／LaTeX 橋接與 C# 程式碼反編譯",
      implEn: "<code>MorionMarkdownDocument</code> (CommonMark/GFM/LaTeX/13-family Mermaid ⇄ PDF/DOCX/PPTX/XLSX/HTML5/C#) &amp; <code>MorionDocument.ConvertToCSharp</code>.",
      implZh: "<code>MorionMarkdownDocument</code>（CommonMark/GFM/LaTeX/13 家族 Mermaid ⇄ PDF/DOCX/PPTX/XLSX/HTML5/C#）與 <code>MorionDocument.ConvertToCSharp</code>。",
      fbEn: "Asset path-traversal defense &amp; XSS-safe HTML5 URL scheme filtering.",
      fbZh: "反向匯出內建路徑穿越防禦，HTML5 匯出強制過濾危險 URL 協定防堵 XSS。"
    },
    {
      cat: "security",
      capEn: "Lossless Packaging, Protection Crypto, Macro Rejection & NativeAOT",
      capZh: "無損封裝、保護雜湊、巨集拒斥與純安全 NativeAOT",
      implEn: "Lossless byte/timestamp-preserving <code>TemplatePackage</code>, <code>OoxmlCustomPropertiesCodec</code>, SHA-512 <code>OoxmlProtectionCrypto</code>, <code>OoxmlThumbnailCodec</code>, rejects all 11 macro/binary formats, <code>DtdProcessing.Prohibit</code> &amp; <code>AllowUnsafeBlocks=false</code>.",
      implZh: "位元組與時間戳無損保留 <code>TemplatePackage</code>、<code>OoxmlCustomPropertiesCodec</code>、SHA-512 <code>OoxmlProtectionCrypto</code>、<code>OoxmlThumbnailCodec</code>、拒斥 11 種含巨集與二進位格式及 <code>AllowUnsafeBlocks=false</code>。",
      fbEn: "<code>FrozenDictionary</code> + SIMD <code>SearchValues</code> hot paths across all parsers.",
      fbZh: "解析器熱路徑全面採用 <code>FrozenDictionary</code> 與 SIMD <code>SearchValues</code>。"
    }
  ];

  const COOKBOOK = [
    {
      id: "word",
      labelEn: "Word & Revisions",
      labelZh: "Word 與追蹤修訂",
      titleEn: "Fluent Word (.docx) Creation & Native OOXML Track Changes",
      titleZh: "流暢式 Word（.docx）建檔與原生追蹤修訂",
      captionEn: "Build themed OOXML documents with styled tables and record/accept native <w:ins> and <w:del> revisions.",
      captionZh: "建立套用 Fluent 主題與表格樣式之標準 .docx，並寫入、讀取與接受原生 <w:ins>/<w:del> 追蹤修訂。",
      code: `using Morion.Document;
using Morion.Document.Word;

byte[] docx = MorionDocument.CreateWord()
    .WithMetadata(m => m.Title("Quarterly Architecture Brief").Author("Morion"))
    .WithTheme("FluentLight")
    .AddTitle("Quarterly Architecture Brief")
    .AddHeading("1. Executive Highlights", level: 1)
    .AddParagraph("Pure .NET 10 NativeAOT OOXML generation with zero external dependencies.")
    .AddTable(t => t
        .Style(WordTablePreset.FluentCard)
        .AddHeaderRow("Component", "Status", "Footprint")
        .AddRow("Morion.Document", "GA v1.1.0", "0 External Deps")
        .AddRow("Morion.Document.Graphics", "GA v1.1.0", "Zero-Skia Bridge"))
    .ToBytes();

byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
    docx, paragraphIndex: 1, "Approved revised specification clause.", "Reviewer", DateTimeOffset.UtcNow);
IReadOnlyList<WordTrackedRevision> revisions = MorionDocument.ReadWordRevisions(tracked);
byte[] accepted = MorionDocument.AcceptAllWordRevisions(tracked);`
    },
    {
      id: "excel",
      labelEn: "Excel 525-Fn & Stream",
      labelZh: "Excel 525 函式與串流",
      titleEn: "525-Function Excel 365 Zero-ZIP Evaluation & Forward-Only Streaming",
      titleZh: "Excel 365 525 函式零 ZIP 求值與五萬列低記憶體串流",
      captionEn: "Evaluate cross-sheet Excel 365 formulas directly in memory and stream 50,000+ rows without XDocument DOM bloat.",
      captionZh: "免解壓縮直接在記憶體完成跨工作表公式重算，並以正向串流讀寫超大型試算表。",
      code: `using Morion.Document;
using Morion.Document.Spreadsheet;

// 1. Zero-ZIP in-memory cross-sheet Excel 365 evaluation (525 functions)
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
var values = SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets); // Summary!A1 == 60

// 2. Low-memory forward-only streaming writer & reader
using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook("telemetry.xlsx"))
{
    writer.BeginSheet("Telemetry", "RowId", "Metric", "LatencyMs");
    for (int i = 1; i <= 50_000; i++)
        writer.WriteRow(i, "p99_dispatch", i * 0.25);
    writer.Finish();
}

using StreamingWorkbookReader reader = MorionDocument.OpenStreamingWorkbookReader("telemetry.xlsx");
foreach (SpreadsheetRowData row in reader.StreamReadRows("Telemetry", hasHeaderRow: true))
{
    // Forward-only XML stream consumption
}`
    },
    {
      id: "pptx",
      labelEn: "PowerPoint & Math",
      labelZh: "PowerPoint 與數學式",
      titleEn: "Semantic Slide Decks, LaTeX Equations & WCAG 2.1 Layout Auditing",
      titleZh: "語意簡報建立、LaTeX 數學公式與 WCAG 2.1 版面稽核",
      captionEn: "Generate scheme-bound widescreen decks with native <a14:m> math and deterministic overlap/contrast checks.",
      captionZh: "建立原生主題色彩繫結與 <a14:m> 數學公式簡報，並執行版面溢位與對比度稽核。",
      code: `using Morion.Document;
using Morion.Document.Presentation;

byte[] pptx = MorionDocument.CreatePresentation()
    .WithTheme("FluentDark")
    .AddTitleSlide(s => s
        .Title("Morion Document v1.1.0")
        .Subtitle("Pure .NET 10 NativeAOT Office & PDF Engine")
        .WithSpeakerNotes("Architecture overview deck."))
    .AddSlide(s => s
        .Title("Core Engineering Guarantees")
        .AddBullets([
            "Zero external NuGet dependencies in Morion.Document",
            "AllowUnsafeBlocks=false & IsAotCompatible=true across all packages",
            "525-function Excel 365 AST & ISO PDF/A + PDF/UA compliance"
        ], xInches: 0.7, yInches: 1.4, wInches: 11.9, hInches: 2.8)
        .AddEquation(@"\int_{0}^{1} x^2 \, dx = \frac{1}{3}", 0.7, 4.5, 5.5, 1.2))
    .ToBytes();

PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptx);`
    },
    {
      id: "pdf",
      labelEn: "Composable PDF/A & UA",
      labelZh: "可組合 PDF/A 與簽章",
      titleEn: "Composable PDF Layout, OCG Layers, PDF/A-3a + PDF/UA-1 & Preflight Audit",
      titleZh: "可組合 PDF 排版、OCG 圖層、PDF/A-3a + PDF/UA-1 與合規預檢",
      captionEn: "Compose tagged multi-layer archival PDFs with OpenType features, QR codes, and built-in ISO preflight auditing.",
      captionZh: "以流暢式容器建立具無障礙結構標籤與 OCG 圖層之 PDF/A-3a 檔案，並立即執行 ISO 合規預檢。",
      code: `using Morion.Document;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;

byte[] pdf = MorionDocument.CreatePdf()
    .WithMetadata(m => m.Title("Enterprise Audit Report").Author("Morion"))
    .WithPdfAConformance(PdfAConformanceLevel.PdfA3a)
    .WithPdfUaConformance("en-US", enable: true)
    .WithLinearization(true)
    .DefineLayer("guides", "Reviewer Guides", visibleByDefault: true)
    .Compose(body => body.Column(col =>
    {
        col.Item().SemanticHeading(1).Text("Invoice Summary",
            t => t.Bold().FontSize(18).FontFeature("smcp").FontFeature("tnum"));
        col.Item().OptionalLayer("guides").SemanticParagraph()
            .Text("Managed OCG optional content layer.");
        col.Item().KeepTogether(card => card
            .Padding(12).Border(1, "#CBD5E1").Background("#F8FAFC")
            .Text("Total Due: $10,000.00"));
    }, spacingPt: 10))
    .ToBytes();

PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfUa1);`
    },
    {
      id: "graphics",
      labelEn: "Zero-Skia PdfGraphics",
      labelZh: "零 Skia PDF 光柵化",
      titleEn: "Zero-Skia PDF Page Rasterization & Visual Pixel-Diff Heatmaps",
      titleZh: "零 Skia PDF 頁面光柵化與像素差異熱力圖（Morion.Document.Graphics）",
      captionEn: "Referencing Morion.Document.Graphics auto-registers Morion.Graphics via SourceGen + RegisterIfUnset() — zero native Skia binaries.",
      captionZh: "引用 Morion.Document.Graphics 後由 SourceGen + RegisterIfUnset() 自動掛載純託管 Morion.Graphics 光柵後端。",
      code: `using Morion.Document;
using Morion.Document.Graphics;
using Morion.Document.Pdf.Html;
using Morion.Document.Pdf.Rendering;

// Auto-registered at compile time via Morion.Graphics.SourceGen + RegisterIfUnset()
byte[] pdf = MorionDocument.ConvertHtmlToPdf(
    "<h1 style=\"color:#047857\">Morion Document</h1><p>Pure-managed HTML5 + CSS3 to PDF.</p>",
    new HtmlToPdfOptions { AutoBookmarksFromHeadings = true });

// Render page 1 to PNG at 150 DPI without libSkiaSharp
byte[] page1Png = await PdfGraphics.ToPngAsync(pdf, page: 1, dpi: 150.0);

// Rasterize all pages or compute visual regression pixel-diff heatmaps
IReadOnlyList<PdfRasterizedPage> pages = await PdfGraphics.RasterizePagesAsync(
    pdf, new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.Png });
PdfImagePixelDiffResult diff = await PdfGraphics.ComparePagesAsync(pdf, pdf, page: 1, dpi: 150.0);`
    },
    {
      id: "markdown",
      labelEn: "Markdown & C# Codegen",
      labelZh: "Markdown 與 C# 反編譯",
      titleEn: "Bidirectional Markdown / Mermaid / LaTeX Bridge & Document-to-C# Export",
      titleZh: "雙向 Markdown／Mermaid／LaTeX 橋接與文件反編譯 C# 程式碼",
      captionEn: "Convert GFM + 13-family Mermaid + LaTeX into PDF/DOCX/PPTX/XLSX, round-trip back to Markdown, or reverse-compile into C#.",
      captionZh: "將含 Mermaid 圖表與 LaTeX 公式之 Markdown 轉為向量 PDF 或 OOXML、反向萃取 Markdown，或反編譯為可編譯 C# 類別。",
      code: `using Morion.Document;
using Morion.Document.Export;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;

// 1. Markdown (CommonMark + GFM + LaTeX + 13-family Mermaid SVG) -> PDF & Word
byte[] mdPdf = MorionMarkdownDocument.ConvertMarkdownToPdf(MarkdownBridgeGoldenSamples.RichMarkdownSample);
byte[] mdDocx = MorionMarkdownDocument.ConvertMarkdownToWord(MarkdownBridgeGoldenSamples.RichMarkdownSample);

// 2. Reverse-extract Word / PDF / PowerPoint / Excel back to clean Markdown
DocumentToMarkdownResult roundTrip = MorionMarkdownDocument.ConvertToMarkdown(mdDocx);

// 3. Reverse-compile any OOXML or PDF document into compilable C# Fluent code
DocumentCSharpExportResult cs = MorionDocument.ConvertToCSharp(mdDocx, new DocumentCSharpExportOptions
{
    CodeStyle = DocumentCSharpCodeStyle.CompleteClass,
    ImageMode = DocumentCSharpImageMode.ExternalFileReference,
    Namespace = "GeneratedDocuments",
    ClassName = "ArchitectureBriefFactory"
});`
    },
    {
      id: "ooxml-advanced",
      labelEn: "Advanced OOXML APIs",
      labelZh: "進階 OOXML API",
      titleEn: "Word SDT/Comments/Tasks/SmartArt, Excel Rich Data/Sparklines/Slicers & PPT 16/16 Parts",
      titleZh: "Word SDT／註解／工作／SmartArt、Excel Rich Data／走勢圖／切片器與 PPT 16/16 Part",
      captionEn: "Compile-verified fluent Builder + Reader round-trip using concrete Morion Document v1.1.0 OOXML APIs.",
      captionZh: "經編譯驗證之 Morion Document v1.1.0 進階 OOXML Builder + Reader 實戰範例。",
      code: `using Morion.Document;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

byte[] docx = MorionDocument.CreateWord()
    .AddContentControl(cc => { cc.Kind = WordContentControlKind.DropDownList; cc.Tag = "status"; cc.AddListItem("Approved", "approved"); })
    .AddParagraph("Contract terms.")
    .AddThreadedComment("Contract terms", c => { c.Author = "Alice"; c.Text = "Verified."; }, out _)
    .AddDocumentTask(t => { t.Title = "Sign off"; t.AssigneeName = "Bob"; })
    .AddSmartArt(d => { d.Layout = SmartArtLayoutKind.BasicProcess; d.Nodes.Add(new SmartArtNode("1", "Draft")); })
    .ToBytes();
WordReadDocument wordRead = MorionDocument.ReadWordDocument(docx);

byte[] xlsx = MorionDocument.CreateWorkbook()
    .WithRichData(rd => rd.AddKeyValueRecord("Item", [("Name", ExcelRichValueKeyType.String, "Core")], "Core"))
    .AddSheet("Q4", ws => ws
        .AddTable(["Region", "Q1", "Q2"], [["APAC", 10, 14]])
        .AddExcelTable("SalesTbl", "A1:C2")
        .AddSparklineGroup(sg => sg.Add("B2:C2", "D2"))
        .AddSlicer(s => { s.Name = "Reg"; s.TargetName = "SalesTbl"; s.SourceFieldName = "Region"; s.TableColumnIndex1Based = 1; })
        .AddExtendedChart(new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Waterfall,
            Title = "Delta",
            Series = { new ExtendedChartSeries { Name = "S1", Categories = ["Q1", "Q2"], Values = [10, 4] } }
        }))
    .ToBytes();
WorkbookReadData wbRead = MorionDocument.ReadWorkbook(xlsx);

byte[] pptx = MorionDocument.CreatePresentation()
    .WithViewProperties(v => v.LastView(PresentationViewKind.SlideView))
    .WithHandoutMaster(include: true, headerText: "Morion")
    .AddSlide(s => s
        .Title("Roadmap")
        .WithTransition(SlideTransitionKind.Morph)
        .AddGroup("Cards", 0.7, 1.4, 5.5, 2.0, g => g.AddShape(ShapeKind.RoundedRectangle, 0, 0, 5.5, 2.0))
        .AddModernComment("Alice", "LGTM")
        .WithSlideSyncData("srv-01"))
    .ToBytes();
PresentationReadDocument presRead = PresentationReader.Read(pptx);
_ = (wordRead.ContentControls.Count, wbRead["Q4"].SparklineGroups.Count, presRead.Slides[0].Groups.Count);`
    }
  ];

  const FORMAT_CARDS = [
    {
      ext: ".docx · .dotx · .xml",
      titleEn: "Word & Flat OPC XML",
      titleZh: "Word 文件、範本與 Flat OPC",
      descEn: "Fluent sections, 8 w:sdt kinds, threaded comments, WordFontObfuscator, Glossary/Tasks/WebSettings, MailMerge, SmartArt, ChartEx, OMML math, Track Changes, and 92.2% w:* R/W parity.",
      descZh: "流暢式節、8 類 w:sdt 控制項、現代執行緒註解、混淆字型、Glossary／Tasks／WebSettings、MailMerge、SmartArt、ChartEx、追蹤修訂與 92.2% w:* 讀寫對等。"
    },
    {
      ext: ".xlsx · .xltx",
      titleEn: "Excel 365 & 525-Function Engine",
      titleZh: "Excel 365 與 525 函式引擎",
      descEn: "DOM & 50k+ streaming, 525 fns with _xlfn./xl/metadata.xml (XLDAPR + XLRICHVALUE), 7+1 RdRichValue* parts, Sparklines, Slicers, Timelines, PivotCharts, SmartArt, and 85.9% x:* R/W parity.",
      descZh: "DOM 與五萬列串流、525 函式暨 _xlfn.／xl/metadata.xml 動態陣列相容、7+1 RdRichValue*、走勢圖、切片器、時間軸、PivotCharts、SmartArt 與 85.9% x:* 讀寫對等。"
    },
    {
      ext: ".pptx · .potx · .ppsx · .sldx · .thmx",
      titleEn: "PowerPoint & DrawingML Themes",
      titleZh: "PowerPoint 簡報與 DrawingML 主題",
      descEn: "16/16 PPT-specific parts W&R (0 stubs), PresentationReader, 187 prstGeom, p14/p15/p159:morph, p:timing, MediaDataPart, SmartArt, ChartEx, 3D charts, .sldx, .thmx & WCAG 2.1 audit.",
      descZh: "16/16 PPT 專屬 Part 讀寫全齊（0 存根）、PresentationReader、187 種幾何圖形、p14/p15/p159:morph 切換、動畫、影音、SmartArt、擴充與 3D 圖表、.sldx／.thmx 與 WCAG 2.1 稽核。"
    },
    {
      ext: ".pdf (1.7 / 2.0 · PDF/A · PDF/UA)",
      titleEn: "ISO PDF, PAdES & Redaction",
      titleZh: "ISO PDF 排版、PAdES 與真密文",
      descEn: "Composable layout, HTML5+CSS3→PDF, TTF/OTF CFF GSUB/GPOS/BiDi shaping, PDF/A-1b..4e, PDF/UA-1/2, Factur-X, Annex F linearization, PAdES B-B..B-LTA signing, true redaction, OCR 3 Tr & XFA flatten.",
      descZh: "可組合容器排版、HTML5+CSS3 轉 PDF、PDF/A 全世代與 PDF/UA 合規預檢、PAdES 簽章驗簽、實體內容剝離密文、可插拔 OCR 與 XFA 平面化。"
    },
    {
      ext: ".md ⇄ PDF / OOXML / HTML5 / C#",
      titleEn: "Markdown, Mermaid & Zero-Skia Raster",
      titleZh: "雙向 Markdown 與零 Skia 光柵橋接",
      descEn: "CommonMark/GFM, LaTeX math, and 13-family Mermaid vector SVG bidirectional conversion (Morion.Document.Markdown), paired with Morion.Graphics PDF rasterization & pixel-diff heatmaps.",
      descZh: "CommonMark/GFM、LaTeX 與 13 家族 Mermaid 向量 SVG 雙向轉換，結合 Morion.Graphics 驅動之零 Skia PDF 光柵化與像素差異比對。"
    },
    {
      ext: "Sibling: Morion Office",
      titleEn: "Sibling Multi-Format Office Suite",
      titleZh: "兄弟工作區多格式 Office 套件",
      descEn: "Morion.DocumentEditor.* (Abstractions, Core, Rendering, WinUI 3 Ribbon, zero-Skia AeroUi) and standalone Morion.Office.* desktop apps live in the sibling Morion Office workspace.",
      descZh: "多格式編輯器套件（Abstractions、Core、Rendering、WinUI 3 Ribbon、零 Skia AeroUi）與獨立桌面應用已拆分為兄弟工作區 Morion Office。"
    }
  ];

  const PACK_COMMANDS = [
    {
      labelEn: "Build Solution (Release, Warnings as Errors)",
      labelZh: "建置解決方案（Release，警告視為錯誤）",
      cmd: "dotnet build .\\MorionDocument.sln -c Release --nologo"
    },
    {
      labelEn: "Run All 9 MSTest & Standalone Isolation Suites (2,279 / 2,279 PASS)",
      labelZh: "執行全部 9 組 MSTest 與獨立隔離測試套件（2,279 / 2,279 通過）",
      cmd: "dotnet test .\\MorionDocument.sln -c Release --no-build --nologo"
    },
    {
      labelEn: "Pack All 10 NuGet Packages (Topological Order) & Run All Tests",
      labelZh: "依拓樸順序封裝全部 10 個 NuGet 套件（v1.1.0）並執行全部測試",
      cmd: "powershell -ExecutionPolicy Bypass -File .\\scripts\\Pack-And-Test.ps1 -Configuration Release"
    },
    {
      labelEn: "Verify Parity (86/86), Fidelity Gates (24/24 PASS) & Batch Concurrency",
      labelZh: "驗證基準對等（86/86）、保真度閘門（24/24 通過）與多核吞吐量",
      cmd: "dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release -- --verify; dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --no-build -- --fidelity; dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --no-build -- --batch-throughput"
    },
    {
      labelEn: "Run All 6 BenchmarkDotNet Speed & Allocation Suites (86 Measurements)",
      labelZh: "執行全 6 組 BenchmarkDotNet 速度與配置基準（86 項實測）",
      cmd: "dotnet run --project .\\benchmarks\\Morion.Document.Benchmarks\\Morion.Document.Benchmarks.csproj -c Release --no-build -- --filter *"
    },
    {
      labelEn: "Regenerate Interactive API Reference & Benchmark Docs Data",
      labelZh: "重新產生互動式 API 參考資料與效能基準圖表",
      cmd: "powershell -ExecutionPolicy Bypass -File .\\docs\\generate-api-data.ps1; powershell -ExecutionPolicy Bypass -File .\\docs\\generate-benchmarks-data.ps1"
    }
  ];

  const ARTIFACT_ITEMS = [
    ...PACKAGES.map((p) => ({
      name: `${p.id}.1.1.0.nupkg`,
      tag: `DLL ${p.dllSize} · ${p.typeCount} types · .snupkg`
    })),
    {
      name: "Sibling: ../Morion Office (Morion.DocumentEditor.* & Morion.Office.*)",
      tag: "Standalone Multi-Format Editor & Desktop Suite"
    }
  ];

  // State
  let lang = resolveInitialLang();
  let activePkgId = "Morion.Document";
  let activeCategory = "all";
  let searchQuery = "";
  let activeTabId = "word";

  function resolveInitialLang() {
    const params = new URLSearchParams(window.location.search);
    const q = params.get("lang");
    if (q === "zh-TW" || q === "en") return q;
    const saved = safeGetStorage("morion.lang");
    if (saved === "zh-TW" || saved === "en") return saved;
    return "en";
  }

  function safeGetStorage(key) {
    try { return window.localStorage.getItem(key); } catch { return null; }
  }

  function safeSetStorage(key, val) {
    try { window.localStorage.setItem(key, val); } catch { /* ignore file:// storage restrictions */ }
  }

  function applyTheme(theme) {
    document.documentElement.setAttribute("data-theme", theme);
    const ico = document.getElementById("themeIcon");
    if (ico) ico.textContent = theme === "dark" ? "☀" : "☾";
    safeSetStorage("morion.theme", theme);
  }

  function t(key) {
    return (I18N[lang] && I18N[lang][key]) || I18N.en[key] || key;
  }

  function escapeHtml(str) {
    return String(str)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;");
  }

  function highlightCSharp(code) {
    const escaped = escapeHtml(code);
    const tokenRe = /(\/\/[^\n]*|\/\*[\s\S]*?\*\/|"""[\s\S]*?"""|@"(?:[^"]|"")*"|"(?:[^"\\]|\\.)*"|\b(?:using|var|new|true|false|null|default|await|async|for|foreach|in|out|ref|const|static|void|if|else|bool|byte|int|double|float|string|DateTimeOffset|IReadOnlyList|MorionDocument|MorionMarkdownDocument|WordTablePreset|WordTrackedRevision|WordContentControlKind|WordReadDocument|InMemoryWorksheet|SpreadsheetReadValueType|SpreadsheetFormulaEvaluator|StreamingWorkbookWriter|StreamingWorkbookReader|SpreadsheetRowData|WorkbookReadData|ExcelRichValueKeyType|SmartArtLayoutKind|SmartArtNode|ExtendedChartModel|ExtendedChartSeries|ExtendedChartType|PresentationLayoutAuditReport|PresentationReader|PresentationReadDocument|PresentationViewKind|SlideTransitionKind|ShapeKind|PdfAConformanceLevel|PdfConformanceProfile|PdfConformanceAuditReport|HtmlToPdfOptions|PdfGraphics|PdfRasterizedPage|PdfRasterizationOptions|PdfRasterImageFormat|PdfImagePixelDiffResult|MarkdownBridgeGoldenSamples|DocumentToMarkdownResult|DocumentCSharpExportResult|DocumentCSharpExportOptions|DocumentCSharpCodeStyle|DocumentCSharpImageMode)\b|\b\d+(?:_\d+)*(?:\.\d+)?f?\b)/g;

    const kwSet = new Set(["using", "var", "new", "true", "false", "null", "default", "await", "async", "for", "foreach", "in", "out", "ref", "const", "static", "void", "if", "else", "bool", "byte", "int", "double", "float", "string"]);
    return escaped.replace(tokenRe, (m) => {
      if (m.startsWith("//") || m.startsWith("/*")) return `<span class="tok-cmt">${m}</span>`;
      if (m.startsWith('"') || m.startsWith('@"')) return `<span class="tok-str">${m}</span>`;
      if (/^\d/.test(m)) return `<span class="tok-num">${m}</span>`;
      if (kwSet.has(m)) return `<span class="tok-kw">${m}</span>`;
      return `<span class="tok-type">${m}</span>`;
    });
  }

  function applyTranslations() {
    document.documentElement.lang = lang === "zh-TW" ? "zh-Hant" : "en";
    document.title = t("pageTitle");

    const kpiTestsVal = document.getElementById("kpiTestsVal");
    if (kpiTestsVal) kpiTestsVal.textContent = lang === "zh-TW" ? "2,279 通過" : "2,279 Pass";
    const kpiPkgVal = document.getElementById("kpiPkgVal");
    if (kpiPkgVal) kpiPkgVal.textContent = lang === "zh-TW" ? "10 個套件" : "10 Packages";

    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const key = el.getAttribute("data-i18n");
      if (key) el.textContent = t(key);
    });

    document.querySelectorAll("[data-i18n-placeholder]").forEach((el) => {
      const key = el.getAttribute("data-i18n-placeholder");
      if (key) el.setAttribute("placeholder", t(key));
    });

    const langLabel = document.getElementById("langLabel");
    if (langLabel) langLabel.textContent = lang === "zh-TW" ? "English" : "繁體中文";

    const readmeLink = document.getElementById("readmeLink");
    if (readmeLink) readmeLink.setAttribute("href", lang === "zh-TW" ? "https://github.com/henry16574/MorionDocument/blob/main/README.zh-TW.md" : "https://github.com/henry16574/MorionDocument/blob/main/README.md");

    const footerChangelogLink = document.getElementById("footerChangelogLink");
    if (footerChangelogLink) footerChangelogLink.setAttribute("href", lang === "zh-TW" ? "https://github.com/henry16574/MorionDocument/blob/main/CHANGELOG.zh-TW.md" : "https://github.com/henry16574/MorionDocument/blob/main/CHANGELOG.md");

    const q = `?lang=${lang}`;
    const pageLinks = [
      ["navTutorialsLink", `tutorials.html${q}`],
      ["heroTutorialsLink", `tutorials.html${q}`],
      ["footerTutorialsLink", `tutorials.html${q}`],
      ["navBenchmarksLink", `benchmarks.html${q}`],
      ["heroBenchmarksLink", `benchmarks.html${q}`],
      ["footerBenchmarksLink", `benchmarks.html${q}`],
      ["navApiLink", `api.html${q}`],
      ["heroApiLink", `api.html${q}`],
      ["footerApiLink", `api.html${q}`]
    ];
    pageLinks.forEach(([id, href]) => {
      const el = document.getElementById(id);
      if (el) el.setAttribute("href", href);
    });
  }

  function renderInstallWidget() {
    const pkg = PACKAGES.find((p) => p.id === activePkgId) || PACKAGES[0];
    document.querySelectorAll("#installTabs .install-tab").forEach((btn) => {
      const isAct = btn.getAttribute("data-pkg") === pkg.id;
      btn.classList.toggle("active", isAct);
      btn.setAttribute("aria-selected", String(isAct));
    });

    document.getElementById("pkgTfmChip").textContent = `TFM: ${pkg.tfm}`;
    document.getElementById("pkgUnsafeChip").textContent = `unsafe: ${pkg.unsafe}`;
    const sizeChip = document.getElementById("pkgSizeChip");
    if (sizeChip) sizeChip.textContent = `DLL: ${pkg.dllSize}`;
    document.getElementById("pkgInstallDesc").textContent = lang === "zh-TW" ? pkg.descZh : pkg.descEn;
    document.getElementById("cliCmdText").textContent = `dotnet add package ${pkg.id} --version 1.1.0`;
    document.getElementById("xmlCmdText").textContent = `<PackageReference Include="${pkg.id}" Version="1.1.0" />`;
  }

  function renderPackagesGrid() {
    const grid = document.getElementById("pkgCardsGrid");
    grid.innerHTML = PACKAGES.map((p) => {
      const desc = lang === "zh-TW" ? p.descZh : p.descEn;
      const tags = lang === "zh-TW" ? p.tagsZh : p.tagsEn;
      return `
        <article class="glass-card pkg-card">
          <div class="pkg-card-top">
            <h3 class="pkg-name">${escapeHtml(p.id)}</h3>
            <span class="pkg-badge">${escapeHtml(p.badge)}</span>
          </div>
          <p class="pkg-summary">${escapeHtml(desc)}</p>
          <div class="pkg-tags">
            ${tags.map((tag) => `<span class="tag-chip">${escapeHtml(tag)}</span>`).join("")}
            <span class="tag-chip">${p.typeCount} ${lang === "zh-TW" ? "公開型別" : "Public Types"}</span>
          </div>
        </article>`;
    }).join("");
  }

  function renderCategoryPills() {
    const host = document.getElementById("categoryPills");
    host.innerHTML = CATEGORIES.map((c) => {
      const label = lang === "zh-TW" ? c.zh : c.en;
      const act = c.key === activeCategory ? "active" : "";
      return `<button type="button" class="filter-pill ${act}" data-cat="${c.key}">${escapeHtml(label)}</button>`;
    }).join("");

    host.querySelectorAll(".filter-pill").forEach((btn) => {
      btn.addEventListener("click", () => {
        activeCategory = btn.getAttribute("data-cat") || "all";
        renderCategoryPills();
        renderParityMatrix();
      });
    });
  }

  function renderParityMatrix() {
    const q = searchQuery.trim().toLowerCase();
    const catMap = Object.fromEntries(CATEGORIES.map((c) => [c.key, lang === "zh-TW" ? c.zh : c.en]));
    const filtered = MATRIX_ROWS.filter((row) => {
      if (activeCategory !== "all" && row.cat !== activeCategory) return false;
      if (!q) return true;
      const hay = [
        catMap[row.cat],
        row.capEn, row.capZh,
        row.implEn, row.implZh,
        row.fbEn, row.fbZh
      ].join(" ").toLowerCase();
      return hay.includes(q);
    });

    const tbody = document.getElementById("parityBody");
    const empty = document.getElementById("matrixEmpty");
    const count = document.getElementById("matrixCount");
    count.textContent = `${filtered.length} / ${MATRIX_ROWS.length}`;

    if (filtered.length === 0) {
      tbody.innerHTML = "";
      empty.classList.remove("hidden");
      return;
    }

    empty.classList.add("hidden");
    tbody.innerHTML = filtered.map((row) => {
      const cap = lang === "zh-TW" ? row.capZh : row.capEn;
      const impl = lang === "zh-TW" ? row.implZh : row.implEn;
      const fb = lang === "zh-TW" ? row.fbZh : row.fbEn;
      return `
        <tr>
          <td><span class="cat-badge">${escapeHtml(catMap[row.cat] || row.cat)}</span></td>
          <td><strong>${escapeHtml(cap)}</strong></td>
          <td>${impl}</td>
          <td>${fb}</td>
        </tr>`;
    }).join("");
  }

  function renderCookbook() {
    const tabsEl = document.getElementById("cookbookTabs");
    tabsEl.innerHTML = COOKBOOK.map((item) => {
      const label = lang === "zh-TW" ? item.labelZh : item.labelEn;
      const act = item.id === activeTabId ? "active" : "";
      return `<button type="button" role="tab" aria-selected="${item.id === activeTabId}" class="cookbook-tab ${act}" data-tab="${item.id}">${escapeHtml(label)}</button>`;
    }).join("");

    tabsEl.querySelectorAll(".cookbook-tab").forEach((btn) => {
      btn.addEventListener("click", () => {
        activeTabId = btn.getAttribute("data-tab") || COOKBOOK[0].id;
        renderCookbook();
      });
    });

    const current = COOKBOOK.find((c) => c.id === activeTabId) || COOKBOOK[0];
    document.getElementById("cookbookTitle").textContent = lang === "zh-TW" ? current.titleZh : current.titleEn;
    document.getElementById("cookbookCaption").textContent = lang === "zh-TW" ? current.captionZh : current.captionEn;
    document.getElementById("cookbookCode").innerHTML = highlightCSharp(current.code);
  }

  function renderFormats() {
    const grid = document.getElementById("galleryGrid");
    grid.innerHTML = FORMAT_CARDS.map((item) => {
      const title = lang === "zh-TW" ? item.titleZh : item.titleEn;
      const desc = lang === "zh-TW" ? item.descZh : item.descEn;
      return `
        <article class="glass-card gallery-card">
          <div class="format-card-head">
            <span class="format-ext-pill">${escapeHtml(item.ext)}</span>
          </div>
          <div class="gallery-meta">
            <h3>${escapeHtml(title)}</h3>
            <p>${escapeHtml(desc)}</p>
          </div>
        </article>`;
    }).join("");
  }

  function renderPackSection() {
    const cmds = document.getElementById("packCommands");
    cmds.innerHTML = PACK_COMMANDS.map((c, idx) => `
      <div class="cmd-box">
        <div class="cmd-label">${escapeHtml(lang === "zh-TW" ? c.labelZh : c.labelEn)}</div>
        <div class="cmd-row">
          <code id="packCmd_${idx}">${escapeHtml(c.cmd)}</code>
          <button class="copy-btn" type="button" data-copy-target="packCmd_${idx}">${escapeHtml(t("common.copy"))}</button>
        </div>
      </div>`).join("");

    const list = document.getElementById("packArtifacts");
    list.innerHTML = ARTIFACT_ITEMS.map((item) => `
      <li>
        <span>${escapeHtml(item.name)}</span>
        <span class="artifact-tag">${escapeHtml(item.tag)}</span>
      </li>`).join("");
  }

  function copyText(text, btn) {
    const done = () => {
      if (!btn) return;
      const orig = btn.textContent;
      btn.textContent = t("common.copied");
      window.setTimeout(() => { btn.textContent = orig; }, 1400);
    };
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(done).catch(() => fallbackCopy(text, done));
    } else {
      fallbackCopy(text, done);
    }
  }

  function fallbackCopy(text, done) {
    const ta = document.createElement("textarea");
    ta.value = text;
    ta.style.position = "fixed";
    ta.style.opacity = "0";
    document.body.appendChild(ta);
    ta.select();
    try { document.execCommand("copy"); } catch { /* ignore */ }
    document.body.removeChild(ta);
    done();
  }

  function renderAll() {
    applyTranslations();
    renderInstallWidget();
    renderWhatsNew();
    renderPackagesGrid();
    renderCategoryPills();
    renderParityMatrix();
    renderCookbook();
    renderFormats();
    renderPackSection();
  }

  // Event Bindings
  applyTheme(safeGetStorage("morion.theme") || "dark");

  document.getElementById("langToggle").addEventListener("click", () => {
    lang = lang === "zh-TW" ? "en" : "zh-TW";
    safeSetStorage("morion.lang", lang);
    try {
      const url = new URL(window.location.href);
      url.searchParams.set("lang", lang);
      window.history.replaceState({}, "", url.toString());
    } catch { /* ignore opaque file:// origin edge cases */ }
    renderAll();
  });

  document.getElementById("themeToggle").addEventListener("click", () => {
    const cur = document.documentElement.getAttribute("data-theme") || "dark";
    applyTheme(cur === "dark" ? "light" : "dark");
  });

  document.querySelectorAll("#installTabs .install-tab").forEach((btn) => {
    btn.addEventListener("click", () => {
      activePkgId = btn.getAttribute("data-pkg") || "Morion.Document";
      renderInstallWidget();
    });
  });

  document.body.addEventListener("click", (e) => {
    const btn = e.target.closest(".copy-btn");
    if (!btn) return;
    const targetId = btn.getAttribute("data-copy-target");
    const target = targetId ? document.getElementById(targetId) : null;
    if (target) copyText(target.textContent || "", btn);
  });

  document.getElementById("copyCodeBtn").addEventListener("click", (e) => {
    const cur = COOKBOOK.find((c) => c.id === activeTabId) || COOKBOOK[0];
    copyText(cur.code, e.currentTarget);
  });

  const globalSearch = document.getElementById("globalSearch");
  const matrixSearch = document.getElementById("matrixSearch");
  function syncSearch(val) {
    searchQuery = val;
    if (globalSearch.value !== val) globalSearch.value = val;
    if (matrixSearch.value !== val) matrixSearch.value = val;
    renderParityMatrix();
  }
  globalSearch.addEventListener("input", (e) => syncSearch(e.target.value));
  matrixSearch.addEventListener("input", (e) => syncSearch(e.target.value));

  renderAll();
})();
