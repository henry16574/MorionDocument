(() => {
  "use strict";

  const DATA = window.MORION_API_DATA;
  if (!DATA) return;

  const NS_INFO = {
    "Morion.Document": {
      en: "Unified MorionDocument static facade, DocumentMetadata, format inspection/validation models, and shared document presets.",
      zh: "統一 MorionDocument 靜態入口門面、DocumentMetadata、格式檢視與驗證結果模型及共用版面預設列舉。"
    },
    "Morion.Document.Charts": {
      en: "Fluent ChartBuilder, 2D/3D/Surface/OfPie/PivotCharts, ExtendedChart (cx:*), embedded .xlsx data, chart styles/drawings, and SVG chart rendering.",
      zh: "流暢式 ChartBuilder、2D／3D／曲面／複合圓餅／PivotCharts、擴充圖表（cx:*）、內嵌 .xlsx 資料、樣式與繪圖 Part 及 SVG 渲染。"
    },
    "Morion.Document.Core": {
      en: "Core OOXML package utilities including OoxmlThumbnailCodec with zero-allocation format sniffing and XXE/ZipSlip/ZipBomb protection.",
      zh: "核心 OOXML 封裝公用元件，含零配置格式偵測與 XXE／ZipSlip／ZipBomb 防護之 OoxmlThumbnailCodec。"
    },
    "Morion.Document.Diagrams": {
      en: "Cross-format 5-part SmartArt diagram engine (SmartArtDiagramModel, SmartArtXmlCodec, SmartArtLayoutKind) shared across Word, Excel, and PowerPoint.",
      zh: "跨 Word、Excel 與 PowerPoint 三大格式共用之 5-Part SmartArt 圖表引擎（SmartArtDiagramModel、SmartArtXmlCodec、SmartArtLayoutKind）。"
    },
    "Morion.Document.Equations": {
      en: "Pure-managed LaTeX ⇄ Math AST ⇄ ECMA-376 OMML bidirectional mathematical equation engine, presets, and symbol catalog.",
      zh: "純託管 LaTeX ⇄ Math AST ⇄ ECMA-376 OMML 雙向數學公式引擎、經典公式預設與符號型錄。"
    },
    "Morion.Document.Export": {
      en: "OOXML-to-HTML5 exporter (OoxmlHtmlExporter) and Document-to-C# Fluent code reverse compiler (DocumentCSharpExporter).",
      zh: "OOXML 轉乾淨 HTML5 匯出器（OoxmlHtmlExporter）與文件反編譯為可編譯 C# Fluent 程式碼工具（DocumentCSharpExporter）。"
    },
    "Morion.Document.Graphics": {
      en: "Zero-Skia Morion.Graphics rasterization bridge: PdfGraphics, MorionPdfRasterizer, pixel-diff heatmaps, and SourceGen bootstrap.",
      zh: "零 Skia Morion.Graphics 光柵化橋接套件：PdfGraphics、MorionPdfRasterizer、像素差異熱力圖與 SourceGen 自動註冊入口。"
    },
    "Morion.Document.Markdown": {
      en: "Bidirectional MorionMarkdownDocument facade connecting CommonMark / GFM / Mermaid / LaTeX with PDF, Word, Excel, PowerPoint, HTML5, and C#.",
      zh: "雙向 MorionMarkdownDocument 門面，串接 CommonMark / GFM / Mermaid / LaTeX 與 PDF、Word、Excel、PowerPoint、HTML5 及 C#。"
    },
    "Morion.Document.Markdown.Contracts": {
      en: "Forward & reverse Markdown conversion options, outline/statistics models, asset extraction modes, and golden samples.",
      zh: "正向與反向 Markdown 轉檔選項、大綱與統計資訊模型、圖片資產抽取模式及標準測試樣本。"
    },
    "Morion.Document.Markdown.Core": {
      en: "Zero-dependency MorionMarkdown static facade and pipeline orchestrating CommonMark/GFM parsing, 13-family Mermaid SVG rendering, and HTML5 output.",
      zh: "零相依 MorionMarkdown 靜態門面與管線，協調 CommonMark／GFM 解析、13 家族 Mermaid 向量 SVG 與 HTML5 輸出。"
    },
    "Morion.Document.Markdown.Core.ColorCodes": {
      en: "Inline color-code literal parsing and swatch pill HTML rendering (MarkdownColorCodeEngine, MarkdownColorPillHtmlRenderer, ColorCodeFormat).",
      zh: "行內色碼字面值解析與色塊膠囊 HTML 渲染（MarkdownColorCodeEngine、MarkdownColorPillHtmlRenderer、ColorCodeFormat）。"
    },
    "Morion.Document.Markdown.Core.Contracts": {
      en: "Core Markdown parse/render option records, color-pill settings, and golden sample contracts for Morion.Document.Markdown.Core.",
      zh: "Morion.Document.Markdown.Core 解析／渲染選項紀錄、色碼膠囊設定與標準測試樣本契約。"
    },
    "Morion.Document.Markdown.Core.Mermaid": {
      en: "Mermaid diagram AST models, theme definitions, and 13-family vector SVG diagram contracts.",
      zh: "Mermaid 圖表 AST 模型、佈景主題定義與 13 家族向量 SVG 圖表契約。"
    },
    "Morion.Document.Markdown.Core.Mermaid.Layout": {
      en: "Pure-managed layout engines positioning Mermaid flowcharts, sequence, class, state, ER, Gantt, mindmap, timeline, and chart nodes.",
      zh: "純託管 Mermaid 版面引擎，負責流程圖、循序圖、類別圖、狀態圖、ER 圖、甘特圖、心智圖、時間軸與統計圖表定位。"
    },
    "Morion.Document.Markdown.Core.Mermaid.Parsing": {
      en: "Offline parsers converting Mermaid diagram source text into typed AST models across all 13 diagram families.",
      zh: "離線 Mermaid 圖表語法解析器，將文字原始碼轉為全部 13 家族強型別 AST 模型。"
    },
    "Morion.Document.Markdown.Core.Mermaid.Rendering": {
      en: "Pure-managed SVG renderers producing standalone vector graphics for all 13 Mermaid diagram families.",
      zh: "純託管 SVG 渲染器，為全部 13 家族 Mermaid 圖表產生獨立向量圖形。"
    },
    "Morion.Document.Markdown.Core.Parsing": {
      en: "Zero-reflection CommonMark 0.31 and GitHub Flavored Markdown (GFM) block and inline parsers.",
      zh: "零反射 CommonMark 0.31 與 GitHub Flavored Markdown（GFM）區塊與行內解析器。"
    },
    "Morion.Document.Markdown.Core.Rendering": {
      en: "XSS-safe HTML5 renderer emitting escaped text, sanitized URLs, tables, fenced code blocks, and inline color-code pills.",
      zh: "防 XSS HTML5 渲染器，輸出跳脫文字、安全 URL、表格、程式碼區塊與行內色碼膠囊。"
    },
    "Morion.Document.Markdown.Core.Syntax": {
      en: "Immutable MarkdownDocument AST node types for headings, paragraphs, lists, tables, fenced code blocks, links, math, and Mermaid fences.",
      zh: "不可變 MarkdownDocument AST 節點型別，涵蓋標題、段落、清單、表格、程式碼區塊、連結、數學與 Mermaid 區塊。"
    },
    "Morion.Document.Markdown.Workspace": {
      en: "Markdown workspace helper utilities for live preview, outline extraction, and document statistics.",
      zh: "Markdown 工作區輔助元件，提供大綱解析與文件字數／區塊統計。"
    },
    "Morion.Document.Media": {
      en: "Zero-dependency image header inspection (PNG/JPEG/BMP/GIF/WebP/SVG), artistic blend/tone options, and DocumentGraphicsRegistry.",
      zh: "零相依影像標頭檢測（PNG/JPEG/BMP/GIF/WebP/SVG）、藝術混合與色調選項及 DocumentGraphicsRegistry 註冊中心。"
    },
    "Morion.Document.Merge": {
      en: "Relationship-safe WordDocumentMerger, WorkbookMerger, PresentationMerger, and OoxmlMergeOptions.",
      zh: "確保關聯與樣式不衝突之 Word 文件、Excel 活頁簿與 PowerPoint 簡報合併器。"
    },
    "Morion.Document.Pdf": {
      en: "PDF 1.7 / 2.0 PdfDocumentBuilder, reader, PDF/A & PDF/UA conformance auditor, PAdES X.509/CMS signing, redaction, patches, OCG layers, and Factur-X.",
      zh: "PDF 1.7 / 2.0 建立與讀取、PDF/A 與 PDF/UA 合規稽核、PAdES X.509/CMS 簽章驗簽、真密文剝離、無損補丁、OCG 圖層與 Factur-X。"
    },
    "Morion.Document.Pdf.Fonts": {
      en: "OpenType / TrueType / CFF font parsing, glyph subsetting, GSUB/GPOS shaping features, and ToUnicode CMap generation.",
      zh: "OpenType / TrueType / CFF 字型解析、字形子集裁剪、GSUB/GPOS 排版特性與 ToUnicode CMap 產生。"
    },
    "Morion.Document.Pdf.Html": {
      en: "Pure-managed HTML5 + CSS3 to paginated PDF compiler options and stylesheet configuration.",
      zh: "純託管 HTML5 + CSS3 轉分頁向量 PDF 編譯選項與樣式組態。"
    },
    "Morion.Document.Pdf.Layout": {
      en: "QuestPDF-style composable PDF layout containers (Column, Row, Grid, LayoutTable, MultiColumn, Layers, Canvas, RichText, SVG, QR, Barcode).",
      zh: "QuestPDF 風格可組合 PDF 排版容器（Column、Row、Grid、LayoutTable、MultiColumn、Layers、Canvas、富文字、SVG、QR 與條碼）。"
    },
    "Morion.Document.Pdf.Ocr": {
      en: "Pluggable IPdfOcrEngine contract, bounding-box word tokens, and dual-layer invisible text (3 Tr) searchable PDF options.",
      zh: "可插拔 IPdfOcrEngine 辨識介面、文字座標模型與雙層隱形文字（3 Tr）可搜尋 PDF 選項。"
    },
    "Morion.Document.Pdf.Rendering": {
      en: "Zero-dependency IPdfPageRasterizer, IPdfRenderCanvas, PdfRasterizationOptions, and PdfImagePixelDiffResult contracts.",
      zh: "零相依 IPdfPageRasterizer、IPdfRenderCanvas、PDF 頁面光柵化選項與像素差異結果契約。"
    },
    "Morion.Document.Pdf.Xfa": {
      en: "XXE-safe XFA form inspection, XML dataset field filling, and static AcroForm/PDF flattening models.",
      zh: "防範 XXE 之 XFA 表單結構檢視、資料集欄位填寫與靜態 PDF 平面化選項。"
    },
    "Morion.Document.Presentation": {
      en: "Fluent PresentationBuilder, PresentationReader (16/16 PPT parts, 0 stubs), semantic specs, p14/p15/p159:morph, PhotoAlbum, SlideSyncData, .sldx & WCAG 2.1 audit.",
      zh: "流暢式 PresentationBuilder、PresentationReader（16/16 PPT 專屬 Part、0 存根）、語意版型、p14/p15/p159:morph、PhotoAlbum、SlideSyncData、.sldx 與 WCAG 2.1 稽核。"
    },
    "Morion.Document.Spreadsheet": {
      en: "WorkbookBuilder/Reader, 50k+ streaming, A1Range & formula rewriter, 525-fn Excel 365 AST, _xlfn./xl/metadata.xml, 7+1 RdRichValue*, Sparklines, Slicers, Timelines & PivotCharts.",
      zh: "WorkbookBuilder／Reader、五萬列串流、A1 範圍與公式改寫、525 函式 Excel 365 AST、_xlfn.／xl/metadata.xml、7+1 RdRichValue*、走勢圖、切片器、時間軸與 PivotCharts。"
    },
    "Morion.Document.Styling": {
      en: "Fluent light/dark palettes, DrawingML OoxmlTheme (.thmx) builder/codec, typography presets, and page geometry helpers.",
      zh: "Fluent 深淺色票、DrawingML OoxmlTheme（.thmx）主題建構與編解碼、字體階層及頁面幾何輔助。"
    },
    "Morion.Document.Templates": {
      en: "Zero-reflection TemplateDataModel Mustache data binding plus WordTemplateEditor, WorkbookTemplateEditor, and PresentationTemplateEditor.",
      zh: "零反射 TemplateDataModel 資料繫結模型，以及 Word、Excel 與 PowerPoint 非破壞範本編輯器。"
    },
    "Morion.Document.Word": {
      en: "WordDocumentBuilder/Reader (92.2% w:* R/W), 8 w:sdt kinds, threaded comments, WordFontObfuscator, Glossary/Tasks/WebSettings, MailMerge, TOC, 4-way dir & Track Changes.",
      zh: "WordDocumentBuilder／Reader（92.2% w:* 讀寫對等）、8 類 w:sdt、執行緒註解、混淆字型、Glossary／Tasks／WebSettings、MailMerge、目錄、四向書寫與追蹤修訂。"
    }
  };

  const PKG_SHORT_LABELS = {
    "Morion.Document.Core": "Core",
    "Morion.Document.OoxmlCommon": "OoxmlCommon",
    "Morion.Document.Wordprocessing": "Word",
    "Morion.Document.Presentation": "Presentation",
    "Morion.Document.Spreadsheet": "Spreadsheet",
    "Morion.Document.Pdf": "Pdf",
    "Morion.Document": "Umbrella",
    "Morion.Document.Graphics": "Graphics",
    "Morion.Document.Markdown.Core": "Markdown.Core",
    "Morion.Document.Markdown": "Markdown"
  };

  const CORE_ENTRY_IDS = [
    "Morion.Document.MorionDocument",
    "Morion.Document.Word.MorionWord",
    "Morion.Document.Presentation.MorionPresentation",
    "Morion.Document.Spreadsheet.MorionSpreadsheet",
    "Morion.Document.Pdf.MorionPdf",
    "Morion.Document.OoxmlCustomPropertiesCodec",
    "Morion.Document.OoxmlProtectionCrypto",
    "Morion.Document.Core.OoxmlThumbnailCodec",
    "Morion.Document.Styling.OoxmlThemePackageExtensions",
    "Morion.Document.PresentationSlideInspector",
    "Morion.Document.Pdf.PdfWordTableExtensions",
    "Morion.Document.Charts.ExtendedChartXmlWriter",
    "Morion.Document.Diagrams.SmartArtXmlCodec",
    "Morion.Document.Word.WordDocumentBuilder",
    "Morion.Document.Word.WordDocumentReader",
    "Morion.Document.Spreadsheet.WorkbookBuilder",
    "Morion.Document.Spreadsheet.WorkbookReader",
    "Morion.Document.Spreadsheet.StreamingWorkbookWriter",
    "Morion.Document.Spreadsheet.StreamingWorkbookReader",
    "Morion.Document.Spreadsheet.SpreadsheetFormulaEvaluator",
    "Morion.Document.Spreadsheet.SpreadsheetFormulaParser",
    "Morion.Document.Spreadsheet.SpreadsheetFormulaCatalog",
    "Morion.Document.Spreadsheet.A1Range",
    "Morion.Document.Presentation.PresentationBuilder",
    "Morion.Document.Presentation.PresentationReader",
    "Morion.Document.Pdf.PdfDocumentBuilder",
    "Morion.Document.Pdf.Layout.PdfLayoutContainer",
    "Morion.Document.Pdf.Html.HtmlToPdfOptions",
    "Morion.Document.Templates.TemplateDataModel",
    "Morion.Document.Templates.WordTemplateEditor",
    "Morion.Document.Templates.WorkbookTemplateEditor",
    "Morion.Document.Export.DocumentCSharpExportOptions",
    "Morion.Document.Graphics.PdfGraphics",
    "Morion.Document.Graphics.MorionDocumentGraphicsBootstrap",
    "Morion.Document.Graphics.MorionPdfRasterizer",
    "Morion.Document.Markdown.Core.MorionMarkdown",
    "Morion.Document.Markdown.MorionMarkdownDocument",
    "Morion.Document.Markdown.Contracts.DocumentToMarkdownResult"
  ];

  const I18N = {
    en: {
      pageTitle: "API Reference — Morion Document v1.1.0",
      "nav.overview": "Overview",
      "nav.tutorials": "Tutorials",
      "nav.benchmarks": "Benchmarks",
      "nav.apiRef": "API Reference",
      "search.placeholder": "Search types, methods... (/)",
      "sidebar.filterPlaceholder": "Filter namespaces or types...",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.readmeEn": "README (EN)",
      "footer.readmeZh": "README (繁中)",
      "overview.title": "Morion Document API Reference",
      "overview.subtitle": "Auto-generated from v1.1.0 source declarations, XML documentation comments, and Release metadata across all 10 modular pure-managed NuGet packages (AllowUnsafeBlocks=false, zero native binaries, 9/10 zero external NuGet deps, zero OOXML in Pdf/Graphics/Markdown.Core).",
      "overview.kpiPkg": "NuGet Packages",
      "overview.kpiNs": "Namespaces",
      "overview.kpiTypes": "Public Types",
      "overview.kpiMembers": "Public Members",
      "overview.kpiDll": "Total Release DLL",
      "overview.pkgHeading": "10 NuGet Packages & Release DLL Sizes",
      "overview.pkgNote": "Pure-managed Release DLL sizes on disk (zero native runtime binaries required). Click any package to filter the sidebar.",
      "overview.coreHeading": "Core & Bridge Entry Points",
      "overview.nsHeading": "Namespaces",
      "ns.types": "Types",
      "ns.typeCol": "Type",
      "ns.kindCol": "Kind",
      "ns.summaryCol": "Summary",
      "type.inherits": "Inherits:",
      "type.implements": "Implements:",
      "type.copyUsing": "Copy using",
      "type.copyDecl": "Copy Declaration",
      "type.memberFilter": "Filter members...",
      "sec.ctors": "Constructors",
      "sec.props": "Properties",
      "sec.methods": "Methods",
      "sec.events": "Events",
      "sec.fields": "Fields & Constants",
      "sec.enumValues": "Enum Members",
      "sec.all": "All",
      "common.copy": "Copy",
      "common.copied": "Copied!",
      "common.noSummary": "Self-descriptive signature (no extra XML summary).",
      "common.noMembers": "No matching members in this type.",
      "pkg.all": "All"
    },
    "zh-TW": {
      pageTitle: "API 文件 — Morion Document v1.1.0",
      "nav.overview": "總覽首頁",
      "nav.tutorials": "教學與遷移",
      "nav.benchmarks": "效能基準",
      "nav.apiRef": "API 文件",
      "search.placeholder": "搜尋型別、方法、屬性... (/)",
      "sidebar.filterPlaceholder": "篩選命名空間或型別...",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.readmeEn": "README（英文）",
      "footer.readmeZh": "README（繁中）",
      "overview.title": "Morion Document API 參考文件",
      "overview.subtitle": "自 v1.1.0 原始碼宣告、XML 文件註解與 Release 組件自動產生，完整涵蓋全部 10 個模組化純託管 NuGet 套件之公開型別、成員與 DLL 大小（AllowUnsafeBlocks=false、零原生動態庫、9/10 套件零外部 NuGet 相依）。",
      "overview.kpiPkg": "NuGet 套件數",
      "overview.kpiNs": "命名空間數",
      "overview.kpiTypes": "公開型別數",
      "overview.kpiMembers": "公開成員總數",
      "overview.kpiDll": "Release DLL 總大小",
      "overview.pkgHeading": "10 個 NuGet 套件與 Release DLL 大小",
      "overview.pkgNote": "純託管 Release DLL 實際檔案大小（無須任何原生執行期動態庫）。點擊套件卡片可篩選左側導覽樹。",
      "overview.coreHeading": "核心與橋接入口型別",
      "overview.nsHeading": "命名空間目錄",
      "ns.types": "個型別",
      "ns.typeCol": "型別名稱",
      "ns.kindCol": "類型",
      "ns.summaryCol": "說明摘要",
      "type.inherits": "繼承自：",
      "type.implements": "實作介面：",
      "type.copyUsing": "複製 using",
      "type.copyDecl": "複製宣告",
      "type.memberFilter": "篩選成員...",
      "sec.ctors": "建構函式",
      "sec.props": "屬性",
      "sec.methods": "方法",
      "sec.events": "事件",
      "sec.fields": "欄位與常數",
      "sec.enumValues": "列舉成員",
      "sec.all": "全部",
      "common.copy": "複製",
      "common.copied": "已複製！",
      "common.noSummary": "（此項目具語意化命名簽章，無額外 XML 摘要。）",
      "common.noMembers": "目前篩選條件下沒有符合的成員。",
      "pkg.all": "全部"
    }
  };

  // Indexes
  const pkgMap = new Map();
  const typeMap = new Map();
  const nsMap = new Map();
  const pkgTypeGroups = new Map();
  let totalMembers = 0;
  let totalDllBytes = 0;

  for (const pkgObj of DATA.packages) {
    pkgMap.set(pkgObj.id, pkgObj);
    if (typeof pkgObj.dllBytes === "number" && Number.isFinite(pkgObj.dllBytes)) {
      totalDllBytes += pkgObj.dllBytes;
    }
  }

  for (const ty of DATA.types) {
    typeMap.set(ty.id, ty);
    if (!nsMap.has(ty.ns)) nsMap.set(ty.ns, []);
    nsMap.get(ty.ns).push(ty);

    if (!pkgTypeGroups.has(ty.pkg)) pkgTypeGroups.set(ty.pkg, new Map());
    const nsBucket = pkgTypeGroups.get(ty.pkg);
    if (!nsBucket.has(ty.ns)) nsBucket.set(ty.ns, []);
    nsBucket.get(ty.ns).push(ty);

    totalMembers += ty.ctors.length + ty.props.length + ty.methods.length + ty.events.length + ty.fields.length + ty.enumValues.length;
  }

  const searchIndex = [];
  for (const ty of DATA.types) {
    searchIndex.push({
      kindLabel: ty.kind,
      name: ty.name,
      sub: `${ty.ns} · ${ty.pkg}`,
      hash: `#${encodeURIComponent(ty.id)}`,
      hay: `${ty.name} ${ty.id} ${ty.ns} ${ty.pkg}`.toLowerCase()
    });

    const addMembers = (arr, label) => {
      for (const m of arr) {
        searchIndex.push({
          kindLabel: label,
          name: `${ty.name}.${m.name}`,
          sub: m.sig || `${ty.ns}`,
          hash: `#${encodeURIComponent(ty.id)}::${encodeURIComponent(m.name)}`,
          hay: `${ty.name}.${m.name} ${m.name}`.toLowerCase()
        });
      }
    };
    addMembers(ty.props, "Prop");
    addMembers(ty.methods, "Method");
    addMembers(ty.events, "Event");
    addMembers(ty.fields, "Field");
    addMembers(ty.enumValues, "Enum");
  }

  // State
  let lang = resolveInitialLang();
  let activePkgFilter = "all";
  let sidebarFilterText = "";
  let memberTab = "all";
  let memberSearchText = "";
  const openNamespaces = new Set([
    "Morion.Document::Morion.Document",
    "Morion.Document::Morion.Document.Pdf",
    "Morion.Document::Morion.Document.Spreadsheet",
    "Morion.Document.Graphics::Morion.Document.Graphics",
    "Morion.Document.Markdown::Morion.Document.Markdown"
  ]);

  function resolveInitialLang() {
    const q = new URLSearchParams(window.location.search).get("lang");
    if (q === "zh-TW" || q === "en") return q;
    const saved = safeGetStorage("morion.lang");
    if (saved === "zh-TW" || saved === "en") return saved;
    return "en";
  }

  function safeGetStorage(key) {
    try { return window.localStorage.getItem(key); } catch { return null; }
  }

  function safeSetStorage(key, val) {
    try { window.localStorage.setItem(key, val); } catch { /* ignore */ }
  }

  function t(key) {
    return (I18N[lang] && I18N[lang][key]) || I18N.en[key] || key;
  }

  function formatBytes(bytes) {
    if (typeof bytes !== "number" || !Number.isFinite(bytes) || bytes <= 0) return "—";
    if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
    if (bytes >= 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${bytes} B`;
  }

  function formatExactBytes(bytes) {
    if (typeof bytes !== "number" || !Number.isFinite(bytes) || bytes <= 0) return "";
    return `${bytes.toLocaleString("en-US")} bytes`;
  }

  function escapeHtml(str) {
    return String(str)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function getKindChar(kind) {
    if (kind === "interface") return { ch: "I", cls: "kind-i" };
    if (kind === "enum") return { ch: "E", cls: "kind-e" };
    if (kind === "delegate") return { ch: "D", cls: "kind-d" };
    if (kind.includes("struct")) return { ch: "S", cls: "kind-s" };
    return { ch: "C", cls: "kind-c" };
  }

  // Build simple lookup from short type name -> full Morion type ID for signature & cref cross-linking
  const shortNameToId = new Map();
  for (const ty of DATA.types) {
    const simple = ty.name.split("<")[0];
    if (!shortNameToId.has(simple)) shortNameToId.set(simple, ty.id);
    else shortNameToId.set(simple, null); // ambiguous short name
  }

  function formatXmlSummary(raw) {
    if (!raw) return `<span class="footer-muted">${escapeHtml(t("common.noSummary"))}</span>`;
    let out = escapeHtml(raw);
    out = out.replace(/\[\[([^|\]]+)\|([^\]]+)\]\]/g, (_, cref, label) => {
      const cleanCref = cref.includes(":") ? cref.slice(cref.indexOf(":") + 1) : cref;
      const paren = cleanCref.indexOf("(");
      const baseRef = (paren >= 0 ? cleanCref.slice(0, paren) : cleanCref).replace(/`+\d+/g, "");
      if (typeMap.has(baseRef)) {
        return `<a class="cref-link" href="#${encodeURIComponent(baseRef)}">${escapeHtml(label)}</a>`;
      }
      const byShort = shortNameToId.get(baseRef);
      if (byShort && typeMap.has(byShort)) {
        return `<a class="cref-link" href="#${encodeURIComponent(byShort)}">${escapeHtml(label)}</a>`;
      }
      const lastDot = baseRef.lastIndexOf(".");
      if (lastDot > 0) {
        const ownerType = baseRef.slice(0, lastDot);
        const memName = baseRef.slice(lastDot + 1);
        const resolvedOwner = typeMap.has(ownerType) ? ownerType : shortNameToId.get(ownerType);
        if (resolvedOwner && typeMap.has(resolvedOwner)) {
          return `<a class="cref-link" href="#${encodeURIComponent(resolvedOwner)}::${encodeURIComponent(memName)}">${escapeHtml(label)}</a>`;
        }
      }
      return `<code>${escapeHtml(label)}</code>`;
    });
    out = out.replace(/`([^`]+)`/g, (_, code) => `<code>${code}</code>`);
    return out;
  }

  function formatSignatureHtml(sig) {
    const escaped = escapeHtml(sig);
    const kwSet = new Set(["public", "static", "sealed", "abstract", "readonly", "ref", "record", "class", "struct", "interface", "enum", "delegate", "event", "const", "virtual", "override", "in", "out", "params", "this", "get", "set", "init", "void", "bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal", "char", "string", "object", "nint", "nuint", "true", "false", "null", "default"]);
    const tokenRe = /("(?:[^"\\]|\\.)*"|\b[A-Za-z_][A-Za-z0-9_.]*\b|\b\d+(?:\.\d+)?f?\b)/g;
    return escaped.replace(tokenRe, (tok) => {
      if (tok.startsWith('"')) return `<span class="tok-str">${tok}</span>`;
      if (/^\d/.test(tok)) return `<span class="tok-num">${tok}</span>`;
      if (kwSet.has(tok)) return `<span class="tok-kw">${tok}</span>`;
      const id = shortNameToId.get(tok) || (typeMap.has(tok) ? tok : null);
      if (id) {
        return `<a class="sig-link" href="#${encodeURIComponent(id)}">${tok}</a>`;
      }
      return tok;
    });
  }

  function parseRoute() {
    const raw = (window.location.hash || "").replace(/^#/, "");
    if (!raw) return { view: "overview" };
    if (raw.startsWith("ns:")) {
      return { view: "ns", ns: decodeURIComponent(raw.slice(3)) };
    }
    const sep = raw.indexOf("::");
    if (sep >= 0) {
      return {
        view: "type",
        typeId: decodeURIComponent(raw.slice(0, sep)),
        member: decodeURIComponent(raw.slice(sep + 2))
      };
    }
    return { view: "type", typeId: decodeURIComponent(raw), member: null };
  }

  function applyTheme(theme) {
    document.documentElement.setAttribute("data-theme", theme);
    const ico = document.getElementById("themeIcon");
    if (ico) ico.textContent = theme === "dark" ? "☀" : "☾";
    safeSetStorage("morion.theme", theme);
  }

  function setHref(id, href) {
    const el = document.getElementById(id);
    if (el) el.href = href;
  }

  function applyTranslations() {
    document.documentElement.lang = lang === "zh-TW" ? "zh-Hant" : "en";
    document.title = t("pageTitle");

    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const k = el.getAttribute("data-i18n");
      if (k) el.textContent = t(k);
    });
    document.querySelectorAll("[data-i18n-placeholder]").forEach((el) => {
      const k = el.getAttribute("data-i18n-placeholder");
      if (k) el.setAttribute("placeholder", t(k));
    });

    const langLabel = document.getElementById("langLabel");
    if (langLabel) langLabel.textContent = lang === "zh-TW" ? "English" : "繁體中文";

    const qSuffix = `?lang=${lang}`;
    setHref("overviewBrandLink", `index.html${qSuffix}`);
    setHref("navOverview", `index.html${qSuffix}`);
    setHref("navTutorials", `tutorials.html${qSuffix}`);
    setHref("navBenchmarks", `benchmarks.html${qSuffix}`);
    setHref("navApi", `api.html${qSuffix}`);
    setHref("footerOverview", `index.html${qSuffix}`);
    setHref("footerTutorials", `tutorials.html${qSuffix}`);
    setHref("footerBenchmarks", `benchmarks.html${qSuffix}`);
  }

  function getPkgShortLabel(pkgId) {
    if (PKG_SHORT_LABELS[pkgId]) return PKG_SHORT_LABELS[pkgId];
    return pkgId.replace(/^Morion\.Document\./, "");
  }

  function renderSidebarPills() {
    const host = document.getElementById("sidebarPkgPills");
    const pills = [
      {
        id: "all",
        label: t("pkg.all"),
        title: `${DATA.packages.length} packages · ${DATA.types.length} types · ${formatBytes(totalDllBytes)}`
      },
      ...DATA.packages.map((p) => ({
        id: p.id,
        label: getPkgShortLabel(p.id),
        title: `${p.id} · ${p.typeCount} ${t("ns.types")} · ${formatBytes(p.dllBytes)} (${formatExactBytes(p.dllBytes)})`
      }))
    ];

    host.innerHTML = pills.map((p) => {
      const act = activePkgFilter === p.id ? "active" : "";
      return `<button type="button" class="pkg-pill ${act}" data-pkg="${escapeHtml(p.id)}" title="${escapeHtml(p.title)}">${escapeHtml(p.label)}</button>`;
    }).join("");

    host.querySelectorAll(".pkg-pill").forEach((btn) => {
      btn.addEventListener("click", () => {
        activePkgFilter = btn.getAttribute("data-pkg") || "all";
        renderSidebarPills();
        renderSidebarTree();
      });
    });
  }

  function renderSidebarTree() {
    const tree = document.getElementById("apiTree");
    const route = parseRoute();
    const filter = sidebarFilterText.trim().toLowerCase();

    if (route.view === "type" && typeMap.has(route.typeId)) {
      const ty = typeMap.get(route.typeId);
      openNamespaces.add(`${ty.pkg}::${ty.ns}`);
    } else if (route.view === "ns" && route.ns) {
      for (const pkgObj of DATA.packages) {
        const nsBucket = pkgTypeGroups.get(pkgObj.id);
        if (nsBucket && nsBucket.has(route.ns)) {
          openNamespaces.add(`${pkgObj.id}::${route.ns}`);
        }
      }
    }

    let html = "";
    for (const pkgObj of DATA.packages) {
      if (activePkgFilter !== "all" && pkgObj.id !== activePkgFilter) continue;
      const nsBucket = pkgTypeGroups.get(pkgObj.id);
      if (!nsBucket) continue;

      let pkgHtml = "";
      for (const [ns, types] of nsBucket.entries()) {
        const matchingTypes = filter
          ? types.filter((ty) => ty.name.toLowerCase().includes(filter) || ns.toLowerCase().includes(filter) || pkgObj.id.toLowerCase().includes(filter))
          : types;
        if (matchingTypes.length === 0) continue;

        const nsKey = `${pkgObj.id}::${ns}`;
        const isOpen = filter.length > 0 || activePkgFilter !== "all" || openNamespaces.has(nsKey);
        const isNsAct = route.view === "ns" && route.ns === ns;
        pkgHtml += `
          <div class="ns-group ${isOpen ? "open" : ""}" data-ns-key="${escapeHtml(nsKey)}">
            <button type="button" class="ns-toggle ${isNsAct ? "active" : ""}" data-ns-key-btn="${escapeHtml(nsKey)}">
              <span class="ns-toggle-left">
                <span class="ns-caret">▸</span>
                <span class="ns-name-txt" title="${escapeHtml(ns)}">${escapeHtml(ns)}</span>
              </span>
              <span class="ns-count">${matchingTypes.length}</span>
            </button>
            <div class="ns-types">
              ${matchingTypes.map((ty) => {
                const kb = getKindChar(ty.kind);
                const act = route.view === "type" && route.typeId === ty.id ? "active" : "";
                return `
                  <a class="type-link ${act}" href="#${encodeURIComponent(ty.id)}" title="${escapeHtml(ty.fullName)}">
                    <span class="kind-badge ${kb.cls}">${kb.ch}</span>
                    <span class="type-link-name">${escapeHtml(ty.name)}</span>
                  </a>`;
              }).join("")}
            </div>
          </div>`;
      }

      if (pkgHtml) {
        const sizeLabel = formatBytes(pkgObj.dllBytes);
        const sizeTitle = pkgObj.dllBytes ? `Release DLL: ${formatExactBytes(pkgObj.dllBytes)}` : pkgObj.id;
        html += `
          <div class="tree-pkg-header" title="${escapeHtml(sizeTitle)}">
            <span class="tree-pkg-name">${escapeHtml(pkgObj.id)}</span>
            <span class="tree-pkg-size">${escapeHtml(sizeLabel)}</span>
          </div>${pkgHtml}`;
      }
    }

    tree.innerHTML = html || `<div class="footer-muted" style="padding:12px;">${escapeHtml(t("common.noMembers"))}</div>`;

    tree.querySelectorAll(".ns-toggle").forEach((btn) => {
      btn.addEventListener("click", () => {
        const nsKey = btn.getAttribute("data-ns-key-btn");
        if (!nsKey) return;
        if (openNamespaces.has(nsKey)) openNamespaces.delete(nsKey);
        else openNamespaces.add(nsKey);
        const grp = btn.closest(".ns-group");
        if (grp) grp.classList.toggle("open", openNamespaces.has(nsKey));
      });
    });

    tree.querySelectorAll(".type-link").forEach((a) => {
      a.addEventListener("click", () => closeMobileSidebar());
    });
  }

  function renderOverview() {
    const content = document.getElementById("apiContent");

    const pkgCards = DATA.packages.map((p) => {
      const sizeStr = formatBytes(p.dllBytes);
      const exactStr = formatExactBytes(p.dllBytes);
      const isAct = activePkgFilter === p.id ? "active" : "";
      return `
        <button type="button" class="glass-card pkg-footprint-card ${isAct}" data-select-pkg="${escapeHtml(p.id)}" title="${escapeHtml(`${p.id} · ${exactStr}`)}">
          <div class="pkg-fp-top">
            <strong>${escapeHtml(p.id)}</strong>
            <span class="dll-size-pill">${escapeHtml(sizeStr)}</span>
          </div>
          <div class="pkg-fp-meta">
            <span>${p.typeCount} ${escapeHtml(t("ns.types"))}</span>
            <span class="pkg-fp-bytes">${escapeHtml(exactStr)}</span>
          </div>
        </button>`;
    }).join("");

    const coreCards = CORE_ENTRY_IDS.filter((id) => typeMap.has(id)).map((id) => {
      const ty = typeMap.get(id);
      const kb = getKindChar(ty.kind);
      return `
        <a class="glass-card quick-card" href="#${encodeURIComponent(ty.id)}">
          <div class="quick-card-top">
            <span class="kind-badge ${kb.cls}">${kb.ch}</span>
            <span title="${escapeHtml(ty.name)}">${escapeHtml(ty.name)}</span>
          </div>
          <p>${ty.summary ? escapeHtml(ty.summary.replace(/\[\[[^|\]]+\|([^\]]+)\]\]/g, "$1").replace(/`/g, "")) : escapeHtml(ty.ns)}</p>
        </a>`;
    }).join("");

    const nsCards = DATA.namespaces.map((ns) => {
      const count = (nsMap.get(ns) || []).length;
      const desc = NS_INFO[ns] ? (lang === "zh-TW" ? NS_INFO[ns].zh : NS_INFO[ns].en) : "";
      return `
        <a class="glass-card ns-card" href="#ns:${encodeURIComponent(ns)}">
          <div class="ns-card-head">
            <strong>${escapeHtml(ns)}</strong>
            <span class="api-pill">${count} ${escapeHtml(t("ns.types"))}</span>
          </div>
          <p>${escapeHtml(desc)}</p>
        </a>`;
    }).join("");

    content.innerHTML = `
      <div class="glass-card api-header-card">
        <div class="api-title-row">
          <div class="api-title-left">
            <h1 class="api-h1">${escapeHtml(t("overview.title"))}</h1>
            <span class="api-pill">v${escapeHtml(DATA.version || "1.1.0")} · Pure .NET 10 NativeAOT</span>
          </div>
        </div>
        <p class="api-summary">${escapeHtml(t("overview.subtitle"))}</p>
      </div>

      <div class="api-kpi-grid">
        <div class="kpi-card glass-subtle">
          <strong class="kpi-val">${DATA.packages.length}</strong>
          <span class="kpi-lbl">${escapeHtml(t("overview.kpiPkg"))}</span>
        </div>
        <div class="kpi-card glass-subtle">
          <strong class="kpi-val">${DATA.namespaces.length}</strong>
          <span class="kpi-lbl">${escapeHtml(t("overview.kpiNs"))}</span>
        </div>
        <div class="kpi-card glass-subtle">
          <strong class="kpi-val">${DATA.types.length}</strong>
          <span class="kpi-lbl">${escapeHtml(t("overview.kpiTypes"))}</span>
        </div>
        <div class="kpi-card glass-subtle">
          <strong class="kpi-val">${totalMembers.toLocaleString("en-US")}</strong>
          <span class="kpi-lbl">${escapeHtml(t("overview.kpiMembers"))}</span>
        </div>
        <div class="kpi-card glass-subtle" title="${escapeHtml(`Total Release DLL size across all ${DATA.packages.length} packages: ${formatExactBytes(totalDllBytes)}`)}">
          <strong class="kpi-val">${escapeHtml(formatBytes(totalDllBytes))}</strong>
          <span class="kpi-lbl">${escapeHtml(t("overview.kpiDll"))}</span>
        </div>
      </div>

      <h2 class="api-section-h2">${escapeHtml(t("overview.pkgHeading"))}</h2>
      <p class="api-section-note">${escapeHtml(t("overview.pkgNote"))}</p>
      <div class="pkg-footprint-grid">${pkgCards}</div>

      <h2 class="api-section-h2">${escapeHtml(t("overview.coreHeading"))}</h2>
      <div class="quick-grid">${coreCards}</div>

      <h2 class="api-section-h2">${escapeHtml(t("overview.nsHeading"))}</h2>
      <div class="ns-grid">${nsCards}</div>
    `;

    content.querySelectorAll("[data-select-pkg]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const pkgId = btn.getAttribute("data-select-pkg") || "all";
        activePkgFilter = activePkgFilter === pkgId ? "all" : pkgId;
        renderSidebarPills();
        renderSidebarTree();
        renderOverview();
      });
    });
  }

  function renderNamespaceView(ns) {
    const types = nsMap.get(ns) || [];
    const desc = NS_INFO[ns] ? (lang === "zh-TW" ? NS_INFO[ns].zh : NS_INFO[ns].en) : "";
    const pkgs = [...new Set(types.map((ty) => ty.pkg))];
    const pkgLabel = pkgs.length > 0 ? pkgs.join(", ") : "Morion.Document";
    const pkgBadgesHtml = pkgs.map((pkgId) => {
      const pObj = pkgMap.get(pkgId);
      const sz = pObj && pObj.dllBytes ? ` · ${formatBytes(pObj.dllBytes)}` : "";
      const title = pObj && pObj.dllBytes ? `Release DLL: ${formatExactBytes(pObj.dllBytes)}` : pkgId;
      return `<span class="meta-chip" title="${escapeHtml(title)}">${escapeHtml(pkgId)}${escapeHtml(sz)}</span>`;
    }).join("");
    const content = document.getElementById("apiContent");

    content.innerHTML = `
      <div class="breadcrumb">
        <a href="#">${escapeHtml(t("nav.apiRef"))}</a>
        <span>›</span>
        <span>${escapeHtml(pkgLabel)}</span>
        <span>›</span>
        <strong>${escapeHtml(ns)}</strong>
      </div>

      <div class="glass-card api-header-card">
        <div class="api-title-row">
          <div class="api-title-left">
            <h1 class="api-h1 api-mono-h1">${escapeHtml(ns)}</h1>
            <span class="api-pill">${types.length} ${escapeHtml(t("ns.types"))}</span>
            ${pkgBadgesHtml}
          </div>
          <button type="button" class="copy-btn" data-copy-raw="using ${escapeHtml(ns)};">${escapeHtml(t("type.copyUsing"))}</button>
        </div>
        <p class="api-summary">${escapeHtml(desc)}</p>
      </div>

      <div class="glass-card table-wrap">
        <table class="type-table">
          <thead>
            <tr>
              <th>${escapeHtml(t("ns.typeCol"))}</th>
              <th>${escapeHtml(t("ns.kindCol"))}</th>
              <th>${escapeHtml(t("ns.summaryCol"))}</th>
            </tr>
          </thead>
          <tbody>
            ${types.map((ty) => {
              const kb = getKindChar(ty.kind);
              return `
                <tr>
                  <td>
                    <a class="type-cell-link" href="#${encodeURIComponent(ty.id)}">
                      <span class="kind-badge ${kb.cls}">${kb.ch}</span>
                      <span>${escapeHtml(ty.name)}</span>
                    </a>
                  </td>
                  <td><span class="api-pill">${escapeHtml(ty.kind)}</span></td>
                  <td>${formatXmlSummary(ty.summary)}</td>
                </tr>`;
            }).join("")}
          </tbody>
        </table>
      </div>
    `;
  }

  function renderTypeView(typeId, focusMember) {
    const ty = typeMap.get(typeId);
    if (!ty) {
      renderOverview();
      return;
    }

    const content = document.getElementById("apiContent");
    const kb = getKindChar(ty.kind);
    const pkgObj = pkgMap.get(ty.pkg);
    const pkgSizeSuffix = pkgObj && pkgObj.dllBytes ? ` · ${formatBytes(pkgObj.dllBytes)}` : "";
    const pkgTitle = pkgObj && pkgObj.dllBytes ? `Release DLL: ${formatExactBytes(pkgObj.dllBytes)}` : ty.pkg;

    const sections = [
      { key: "ctors", label: t("sec.ctors"), items: ty.ctors },
      { key: "props", label: t("sec.props"), items: ty.props },
      { key: "methods", label: t("sec.methods"), items: ty.methods },
      { key: "events", label: t("sec.events"), items: ty.events },
      { key: "fields", label: t("sec.fields"), items: ty.fields },
      { key: "enumValues", label: t("sec.enumValues"), items: ty.enumValues }
    ].filter((s) => s.items.length > 0);

    const availableTabs = new Set(sections.map((s) => s.key));
    if (memberTab !== "all" && !availableTabs.has(memberTab)) memberTab = "all";

    let inheritHtml = "";
    if (ty.baseType || (ty.interfaces && ty.interfaces.length > 0)) {
      const basePart = ty.baseType
        ? `<span>${escapeHtml(t("type.inherits"))} ${ty.baseTypeId ? `<a class="cref-link" href="#${encodeURIComponent(ty.baseTypeId)}">${escapeHtml(ty.baseType)}</a>` : `<code>${escapeHtml(ty.baseType)}</code>`}</span>`
        : "";
      const ifacePart = ty.interfaces.length > 0
        ? `<span>${escapeHtml(t("type.implements"))} ${ty.interfaces.map((i) => i.id ? `<a class="cref-link" href="#${encodeURIComponent(i.id)}">${escapeHtml(i.name)}</a>` : `<code>${escapeHtml(i.name)}</code>`).join(", ")}</span>`
        : "";
      inheritHtml = `<div class="inherit-row">${basePart}${ifacePart}</div>`;
    }

    const memberPillsHtml = sections.length > 1
      ? `<div class="member-pills">
           <button type="button" class="filter-pill ${memberTab === "all" ? "active" : ""}" data-mtab="all">${escapeHtml(t("sec.all"))}</button>
           ${sections.map((s) => `<button type="button" class="filter-pill ${memberTab === s.key ? "active" : ""}" data-mtab="${s.key}">${escapeHtml(s.label)} (${s.items.length})</button>`).join("")}
         </div>`
      : `<div></div>`;

    const q = memberSearchText.trim().toLowerCase();
    let sectionsHtml = "";
    for (const sec of sections) {
      if (memberTab !== "all" && memberTab !== sec.key) continue;
      const items = q
        ? sec.items.filter((m) => (m.name || "").toLowerCase().includes(q) || (m.sig || "").toLowerCase().includes(q) || (m.summary || "").toLowerCase().includes(q))
        : sec.items;
      if (items.length === 0) continue;

      sectionsHtml += `<h2 class="api-section-h2">${escapeHtml(sec.label)}</h2>`;
      for (const m of items) {
        if (sec.key === "enumValues") {
          const isFocus = focusMember && focusMember.toLowerCase() === m.name.toLowerCase();
          sectionsHtml += `
            <div class="glass-card member-card ${isFocus ? "member-focus" : ""}" data-member="${escapeHtml(m.name)}">
              <div class="member-head">
                <span class="member-name">${escapeHtml(m.name)} = <span class="tok-num">${escapeHtml(m.value)}</span></span>
                <button type="button" class="copy-btn" data-copy-raw="${escapeHtml(`${ty.name}.${m.name}`)}">${escapeHtml(t("common.copy"))}</button>
              </div>
              <p class="member-summary">${formatXmlSummary(m.summary)}</p>
            </div>`;
          continue;
        }

        const mName = m.name || ty.name;
        const cleanFocus = focusMember ? focusMember.split("<")[0].toLowerCase() : null;
        const isFocus = cleanFocus && mName.split("<")[0].toLowerCase() === cleanFocus;
        const paramsHtml = m.params && m.params.length > 0
          ? `<div class="member-params">${m.params.map((p) => {
              const typeHtml = p.typeId
                ? `<a class="cref-link" href="#${encodeURIComponent(p.typeId)}">${escapeHtml(p.type)}</a>`
                : escapeHtml(p.type);
              const defStr = p.defaultVal ? ` = ${escapeHtml(p.defaultVal)}` : "";
              return `<span class="param-chip">${p.modifier ? `<span class="tok-kw">${escapeHtml(p.modifier)}</span> ` : ""}${typeHtml} <strong>${escapeHtml(p.name)}</strong>${defStr}</span>`;
            }).join("")}</div>`
          : "";

        sectionsHtml += `
          <div class="glass-card member-card ${isFocus ? "member-focus" : ""}" data-member="${escapeHtml(mName)}">
            <div class="member-head">
              <span class="member-name">${escapeHtml(mName)}</span>
              <div class="member-tags">
                ${m.isStatic ? `<span class="static-tag">static</span>` : ""}
                <button type="button" class="copy-btn" data-copy-raw="${escapeHtml(m.sig)}">${escapeHtml(t("common.copy"))}</button>
              </div>
            </div>
            <div class="member-sig">${formatSignatureHtml(m.sig)}</div>
            ${paramsHtml}
            <p class="member-summary">${formatXmlSummary(m.summary)}</p>
          </div>`;
      }
    }

    if (!sectionsHtml) {
      sectionsHtml = `<div class="glass-subtle" style="padding:20px; text-align:center; color:var(--text-muted);">${escapeHtml(t("common.noMembers"))}</div>`;
    }

    content.innerHTML = `
      <div class="breadcrumb">
        <a href="#">${escapeHtml(t("nav.apiRef"))}</a>
        <span>›</span>
        <span>${escapeHtml(ty.pkg)}</span>
        <span>›</span>
        <a href="#ns:${encodeURIComponent(ty.ns)}">${escapeHtml(ty.ns)}</a>
        <span>›</span>
        <strong>${escapeHtml(ty.name)}</strong>
      </div>

      <div class="glass-card api-header-card">
        <div class="api-title-row">
          <div class="api-title-left">
            <span class="kind-badge ${kb.cls}">${kb.ch}</span>
            <h1 class="api-h1 api-mono-h1">${escapeHtml(ty.name)}</h1>
            <span class="api-pill">${escapeHtml(ty.kind)}</span>
            <span class="meta-chip" title="${escapeHtml(pkgTitle)}">${escapeHtml(ty.pkg)}${escapeHtml(pkgSizeSuffix)}</span>
          </div>
          <button type="button" class="copy-btn" data-copy-raw="using ${escapeHtml(ty.ns)};">${escapeHtml(t("type.copyUsing"))}</button>
        </div>

        <p class="api-summary">${formatXmlSummary(ty.summary)}</p>
        ${inheritHtml}

        <div class="decl-box">
          <code>${formatSignatureHtml(ty.decl)}</code>
          <button type="button" class="copy-btn" data-copy-raw="${escapeHtml(ty.decl)}">${escapeHtml(t("type.copyDecl"))}</button>
        </div>
      </div>

      <div class="member-filter-bar glass-subtle">
        ${memberPillsHtml}
        <input id="memberSearchInput" type="search" class="matrix-search" value="${escapeHtml(memberSearchText)}" placeholder="${escapeHtml(t("type.memberFilter"))}" />
      </div>

      <div id="memberSectionsHost">${sectionsHtml}</div>
    `;

    content.querySelectorAll("[data-mtab]").forEach((btn) => {
      btn.addEventListener("click", () => {
        memberTab = btn.getAttribute("data-mtab") || "all";
        renderTypeView(typeId, null);
      });
    });

    const mInput = document.getElementById("memberSearchInput");
    if (mInput) {
      mInput.addEventListener("input", (e) => {
        memberSearchText = e.target.value;
        const caret = e.target.selectionStart;
        renderTypeView(typeId, null);
        const again = document.getElementById("memberSearchInput");
        if (again) {
          again.focus();
          again.setSelectionRange(caret, caret);
        }
      });
    }

    if (focusMember) {
      const targetEl = content.querySelector(".member-focus");
      if (targetEl) targetEl.scrollIntoView({ behavior: "smooth", block: "center" });
    }
  }

  function renderMain() {
    const route = parseRoute();
    if (route.view === "ns") {
      renderNamespaceView(route.ns);
    } else if (route.view === "type") {
      renderTypeView(route.typeId, route.member);
    } else {
      renderOverview();
    }
    renderSidebarTree();
  }

  // Global Instant Search Popover
  const searchInput = document.getElementById("apiGlobalSearch");
  const searchPop = document.getElementById("searchResultsPop");
  function updateSearchPop(q) {
    const clean = q.trim().toLowerCase();
    if (!clean) {
      searchPop.classList.add("hidden");
      searchPop.innerHTML = "";
      return;
    }

    const hits = [];
    for (let i = 0; i < searchIndex.length; i++) {
      if (searchIndex[i].hay.includes(clean)) hits.push(searchIndex[i]);
    }
    hits.sort((a, b) => {
      const aExact = a.name.toLowerCase().startsWith(clean) ? 0 : 1;
      const bExact = b.name.toLowerCase().startsWith(clean) ? 0 : 1;
      if (aExact !== bExact) return aExact - bExact;
      const aIsType = !a.hash.includes("::") ? 0 : 1;
      const bIsType = !b.hash.includes("::") ? 0 : 1;
      return aIsType - bIsType;
    });

    if (hits.length === 0) {
      searchPop.innerHTML = `<div class="footer-muted" style="padding:10px;">${escapeHtml(t("common.noMembers"))}</div>`;
      searchPop.classList.remove("hidden");
      return;
    }

    searchPop.innerHTML = hits.slice(0, 18).map((h) => `
      <button type="button" class="search-hit" data-hash="${h.hash}">
        <span class="search-hit-main">
          <span class="search-hit-title">${escapeHtml(h.name)}</span>
          <span class="search-hit-sub">${escapeHtml(h.sub)}</span>
        </span>
        <span class="search-hit-kind">${escapeHtml(h.kindLabel)}</span>
      </button>`).join("");
    searchPop.classList.remove("hidden");

    searchPop.querySelectorAll(".search-hit").forEach((btn) => {
      btn.addEventListener("click", () => {
        const h = btn.getAttribute("data-hash");
        searchPop.classList.add("hidden");
        if (h) window.location.hash = h;
      });
    });
  }

  function closeMobileSidebar() {
    document.getElementById("apiSidebar").classList.remove("open");
    document.getElementById("sidebarBackdrop").classList.add("hidden");
  }

  function copyRaw(text, btn) {
    const done = () => {
      if (!btn) return;
      const orig = btn.textContent;
      btn.textContent = t("common.copied");
      window.setTimeout(() => { btn.textContent = orig; }, 1200);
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

  // Event Wiring
  applyTheme(safeGetStorage("morion.theme") || "dark");
  applyTranslations();
  renderSidebarPills();
  renderMain();

  window.addEventListener("hashchange", () => {
    memberTab = "all";
    memberSearchText = "";
    renderMain();
    window.scrollTo({ top: 0, behavior: "instant" });
  });

  document.getElementById("langToggle").addEventListener("click", () => {
    lang = lang === "zh-TW" ? "en" : "zh-TW";
    safeSetStorage("morion.lang", lang);
    try {
      const url = new URL(window.location.href);
      url.searchParams.set("lang", lang);
      window.history.replaceState({}, "", url.toString());
    } catch { /* ignore */ }
    applyTranslations();
    renderSidebarPills();
    renderMain();
  });

  document.getElementById("themeToggle").addEventListener("click", () => {
    const cur = document.documentElement.getAttribute("data-theme") || "dark";
    applyTheme(cur === "dark" ? "light" : "dark");
  });

  document.getElementById("sidebarFilter").addEventListener("input", (e) => {
    sidebarFilterText = e.target.value;
    renderSidebarTree();
  });

  document.getElementById("sidebarToggle").addEventListener("click", () => {
    const sb = document.getElementById("apiSidebar");
    const bd = document.getElementById("sidebarBackdrop");
    const open = sb.classList.toggle("open");
    bd.classList.toggle("hidden", !open);
  });
  document.getElementById("sidebarBackdrop").addEventListener("click", closeMobileSidebar);

  searchInput.addEventListener("input", (e) => updateSearchPop(e.target.value));
  searchInput.addEventListener("focus", (e) => { if (e.target.value.trim()) updateSearchPop(e.target.value); });

  document.addEventListener("click", (e) => {
    if (!e.target.closest(".api-search-box")) searchPop.classList.add("hidden");
  });

  document.addEventListener("keydown", (e) => {
    if (e.key === "/" && document.activeElement !== searchInput && document.activeElement?.tagName !== "INPUT") {
      e.preventDefault();
      searchInput.focus();
    } else if (e.key === "Escape") {
      searchPop.classList.add("hidden");
      closeMobileSidebar();
    }
  });

  document.body.addEventListener("click", (e) => {
    const btn = e.target.closest("[data-copy-raw]");
    if (!btn) return;
    copyRaw(btn.getAttribute("data-copy-raw") || "", btn);
  });
})();
