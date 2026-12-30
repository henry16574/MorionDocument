(() => {
  "use strict";

  const API_DATA = window.MORION_API_DATA || null;
  function formatBytes(bytes) {
    if (typeof bytes !== "number" || !Number.isFinite(bytes) || bytes <= 0) return "—";
    if (bytes >= 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
    if (bytes >= 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${bytes} B`;
  }

  const pkgBytes = new Map();
  if (API_DATA && Array.isArray(API_DATA.packages)) {
    for (const p of API_DATA.packages) pkgBytes.set(p.id, p.dllBytes);
  }
  const coreOnlySizeStr = formatBytes(pkgBytes.get("Morion.Document.Core") || 360448);
  const ooxmlSizeStr = formatBytes(pkgBytes.get("Morion.Document.OoxmlCommon") || 483840);
  const wordSizeStr = formatBytes(pkgBytes.get("Morion.Document.Wordprocessing") || 920064);
  const presSizeStr = formatBytes(pkgBytes.get("Morion.Document.Presentation") || 1247744);
  const sheetSizeStr = formatBytes(pkgBytes.get("Morion.Document.Spreadsheet") || 2011648);
  const pdfSizeStr = formatBytes(pkgBytes.get("Morion.Document.Pdf") || 1633792);
  const umbrellaSizeStr = formatBytes(pkgBytes.get("Morion.Document") || 283648);
  const gfxSizeStr = formatBytes(pkgBytes.get("Morion.Document.Graphics") || 76800);
  const mdCoreSizeStr = formatBytes(pkgBytes.get("Morion.Document.Markdown.Core") || 587776);
  const mdSizeStr = formatBytes(pkgBytes.get("Morion.Document.Markdown") || 347648);

  const I18N = {
    en: {
      pageTitle: "Tutorials & Open XML / QuestPDF Migration — Morion Document v1.1.0",
      "nav.overview": "Overview",
      "nav.tutorials": "Tutorials",
      "nav.benchmarks": "Benchmarks",
      "nav.apiDocs": "API Docs",
      "nav.searchPlaceholder": "Search OpenXml, QuestPDF...",
      "hero.eyebrow": "CODE-FIRST TUTORIALS · OPEN XML SDK & QUESTPDF MIGRATION GUIDE",
      "hero.title": "Tutorials & Open XML / QuestPDF Migration Guide",
      "hero.subtitle": "Concise, verified C# examples across all 10 modular Morion Document v1.1.0 packages, plus a searchable Open XML SDK / QuestPDF API map and side-by-side migration recipes.",
      "jump.quickstart": "Quick-Start Tutorials (6)",
      "jump.mapping": "Open XML / QuestPDF API Map",
      "jump.recipes": "Before / After Recipes (7)",
      "jump.checklist": "Checklist & Key Differences",
      "qs.title": "A. Quick-Start Tutorials",
      "qs.subtitle": "Six concise, code-first lessons verified directly against Morion Document v1.1.0 public APIs.",
      "map.title": "B1. Open XML SDK & QuestPDF → Morion Document API Mapping",
      "map.subtitle": "Search any Open XML SDK or QuestPDF type or filter by domain to find the exact Morion Document equivalent.",
      "map.searchPlaceholder": "Filter WordprocessingDocument, OpenXmlWriter, QuestPDF...",
      "map.colCategory": "Domain",
      "map.colSkia": "Open XML SDK / QuestPDF API",
      "map.colMorion": "Morion Document Equivalent",
      "map.colPkg": "Package",
      "map.colNote": "Migration Note",
      "map.empty": "No matching APIs found.",
      "recipes.title": "B2. Side-by-Side Migration Recipes",
      "recipes.subtitle": "Compare real Open XML SDK and QuestPDF code against idiomatic Morion Document C# equivalents.",
      "recipes.beforeLabel": "BEFORE · Open XML SDK / QuestPDF",
      "recipes.afterLabel": "AFTER · Morion Document",
      "check.title": "B3. Migration Checklist & Key Differences",
      "check.subtitle": "Five concise architectural differences to check when migrating from Open XML SDK or QuestPDF.",
      "common.copy": "Copy",
      "common.copied": "Copied!",
      "common.copyCode": "Copy C#",
      "pkgTbl.pkg": "Package",
      "pkgTbl.size": "DLL Size",
      "pkgTbl.role": "Concise Role",
      "pkgTbl.bootstrap": "Bootstrap / Entry",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.overview": "Overview",
      "footer.benchmarks": "Benchmarks",
      "footer.api": "API Reference",
      "footer.readmeEn": "README (English)",
      "footer.readmeZh": "README (繁體中文)"
    },
    "zh-TW": {
      pageTitle: "教學與 Open XML / QuestPDF 遷移指南 — Morion Document v1.1.0",
      "nav.overview": "總覽首頁",
      "nav.tutorials": "教學與遷移",
      "nav.benchmarks": "效能基準",
      "nav.apiDocs": "API 文件",
      "nav.searchPlaceholder": "搜尋 OpenXml、QuestPDF...",
      "hero.eyebrow": "程式碼優先教學 · OPEN XML SDK 與 QUESTPDF 遷移指南",
      "hero.title": "開發教學與 Open XML / QuestPDF 遷移指南",
      "hero.subtitle": "涵蓋全部 10 個模組化 Morion Document v1.1.0 套件之精簡實戰範例，以及可即時搜尋的 Open XML SDK／QuestPDF API 對照表與前後對比範例。",
      "jump.quickstart": "快速入門教學（6 篇）",
      "jump.mapping": "Open XML / QuestPDF 對照表",
      "jump.recipes": "前後遷移範例（7 組）",
      "jump.checklist": "遷移檢查表與核心差異",
      "qs.title": "A. 快速入門教學",
      "qs.subtitle": "六個精簡、程式碼優先的實作單元，皆完全對應 Morion Document v1.1.0 真實公開 API。",
      "map.title": "B1. Open XML SDK & QuestPDF → Morion Document API 對照表",
      "map.subtitle": "依領域篩選或搜尋既有 Open XML SDK／QuestPDF 型別，立即查得 Morion Document 對應入口。",
      "map.searchPlaceholder": "篩選 WordprocessingDocument、OpenXmlWriter、QuestPDF...",
      "map.colCategory": "領域",
      "map.colSkia": "Open XML SDK / QuestPDF API",
      "map.colMorion": "Morion Document 對應項目",
      "map.colPkg": "所屬套件",
      "map.colNote": "遷移簡註",
      "map.empty": "找不到符合條件的 API 項目。",
      "recipes.title": "B2. Before / After 遷移實戰對比",
      "recipes.subtitle": "左右對照 Open XML SDK／QuestPDF 與 Morion Document 慣用寫法，支援一鍵複製。",
      "recipes.beforeLabel": "遷移前 · Open XML SDK / QuestPDF",
      "recipes.afterLabel": "遷移後 · Morion Document",
      "check.title": "B3. 遷移檢查表與關鍵差異",
      "check.subtitle": "從 Open XML SDK 或 QuestPDF 轉換時必須確認的五項架構差異。",
      "common.copy": "複製",
      "common.copied": "已複製！",
      "common.copyCode": "複製 C# 碼",
      "pkgTbl.pkg": "NuGet 套件",
      "pkgTbl.size": "DLL 大小",
      "pkgTbl.role": "簡述職責",
      "pkgTbl.bootstrap": "註冊／入口",
      "footer.copy": "Copyright (c) 2026 Morion · MITNC-1.0 License",
      "footer.overview": "總覽首頁",
      "footer.benchmarks": "效能基準",
      "footer.api": "API 參考文件",
      "footer.readmeEn": "README（英文版）",
      "footer.readmeZh": "README（繁體中文）"
    }
  };

  const PACKAGE_MATRIX = [
    {
      pkg: "Morion.Document.Core",
      size: coreOnlySizeStr,
      en: "Pure-BCL zero-dependency primitives, colors, metadata, enums, image contracts, chart/theme/math AST models & C# helpers",
      zh: "純 BCL 零相依共用原語、色彩、中繼資料、列舉、影像契約、圖表／主題／數學 AST 模型與 C# 輔助",
      entry: "OoxmlTheme / DocumentMetadata"
    },
    {
      pkg: "Morion.Document.OoxmlCommon",
      size: ooxmlSizeStr,
      en: "Shared OPC ZIP/Flat-OPC, XML security, validator, inspector, DrawingML media, charts/ChartEx, SmartArt, OMML & theme extensions",
      zh: "共用 OPC ZIP／Flat-OPC、XML 安全、驗證／檢視器、DrawingML 媒體、圖表／ChartEx、SmartArt、OMML 與主題擴充",
      entry: "OoxmlPackageValidator / OoxmlTheme"
    },
    {
      pkg: "Morion.Document.Wordprocessing",
      size: wordSizeStr,
      en: "Standalone Word (.docx/.dotx/Flat-OPC) authoring, reader, templates, Track Changes, merger & HTML5/C# converters",
      zh: "獨立 Word（.docx/.dotx/Flat-OPC）建檔、讀取、套版、追蹤修訂、合併與 HTML5／C# 轉換器",
      entry: "MorionWord.*"
    },
    {
      pkg: "Morion.Document.Presentation",
      size: presSizeStr,
      en: "Standalone PowerPoint (.pptx/.potx/.ppsx/.sldx, 16/16 PPT parts), reader, slide inspector, WCAG 2.1 audit & converters",
      zh: "獨立 PowerPoint（.pptx/.potx/.ppsx/.sldx、16/16 PPT Part）、讀取器、檢視擴充、WCAG 2.1 稽核與轉換器",
      entry: "MorionPresentation.*"
    },
    {
      pkg: "Morion.Document.Spreadsheet",
      size: sheetSizeStr,
      en: "Standalone Excel (.xlsx/.xltx), 525-fn Excel 365 AST evaluator, forward-only 50k+ streaming, A1 engine & converters",
      zh: "獨立 Excel（.xlsx/.xltx）、525 函式 Excel 365 AST 求值器、五萬列正向串流、A1 引擎與轉換器",
      entry: "MorionSpreadsheet.*"
    },
    {
      pkg: "Morion.Document.Pdf",
      size: pdfSizeStr,
      en: "Standalone PDF 1.7/2.0 (refs Core only, zero OOXML): Compose, HTML5→PDF, PDF/A, PDF/UA, PAdES, redaction, OCR & XFA",
      zh: "獨立 PDF 1.7/2.0（僅相依 Core、零 OOXML）：Compose、HTML5→PDF、PDF/A、PDF/UA、PAdES、真密文、OCR 與 XFA",
      entry: "MorionPdf.*"
    },
    {
      pkg: "Morion.Document",
      size: umbrellaSizeStr,
      en: "Unified umbrella façade referencing all 6 sub-packages, cross-format OOXML ⇄ PDF & PdfWordTableExtensions bridge",
      zh: "統一傘狀入口（引用全部 6 子套件）、跨格式 OOXML ⇄ PDF 與 PdfWordTableExtensions 相容橋接",
      entry: "MorionDocument.*"
    },
    {
      pkg: "Morion.Document.Graphics",
      size: gfxSizeStr,
      en: "Zero-Skia swappable imaging codec/effects & PDF page rasterizer bridge (refs Pdf only + Morion.Graphics 1.1.1)",
      zh: "零 Skia 可抽換影像編解碼／特效與 PDF 光柵化橋接（僅相依 Pdf + Morion.Graphics 1.1.1）",
      entry: "Auto (RegisterIfUnset) / PdfGraphics"
    },
    {
      pkg: "Morion.Document.Markdown.Core",
      size: mdCoreSizeStr,
      en: "Pure-BCL zero-dependency CommonMark 0.31, GFM, 13-family Mermaid vector SVG, inline color-code pills & XSS-safe HTML5",
      zh: "純 BCL 零外部相依 CommonMark 0.31、GFM、13 家族 Mermaid 向量 SVG、行內色碼膠囊與防 XSS HTML5 引擎",
      entry: "MorionMarkdown.*"
    },
    {
      pkg: "Morion.Document.Markdown",
      size: mdSizeStr,
      en: "Bidirectional CommonMark / GFM / LaTeX / 13-family Mermaid SVG ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C# bridge (0 external deps)",
      zh: "雙向 CommonMark / GFM / LaTeX / 13 家族 Mermaid SVG ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C# 橋接（零外部相依）",
      entry: "MorionMarkdownDocument.*"
    }
  ];

  const LESSONS = [
    {
      id: "setup",
      step: "01",
      tabEn: "Packages & SourceGen",
      tabZh: "套件選型與自動註冊",
      titleEn: "1. Package Selection & Compile-Time Graphics Bridge Auto-Registration",
      titleZh: "1. 套件選型與編譯期零 Skia 光柵橋接自動註冊（SourceGen）",
      summaryEn: "Install Morion.Document alone for pure-BCL OOXML + PDF vector generation, and add Morion.Document.Graphics or Morion.Document.Markdown only when rasterization or Markdown conversion is needed.",
      summaryZh: "僅需純向量 OOXML 與 PDF 時單獨安裝 Morion.Document（嚴格 0 外部相依）；需要點陣光柵化或 Markdown 雙向轉檔時再選配橋接套件。",
      pkgs: ["Morion.Document", "Morion.Document.Graphics", "Morion.Document.Markdown"],
      showPkgTable: true,
      code: `using Morion.Document;
using Morion.Document.Graphics;
using Morion.Document.Media;

// 1. Zero boilerplate:
//    Referencing Morion.Document.Graphics auto-registers Morion.Graphics 1.1.1 providers
//    at compile time via Morion.Graphics.SourceGen + MorionDocumentGraphicsBootstrap.RegisterIfUnset().
//    Custom providers registered manually in DocumentGraphicsRegistry are NEVER overwritten.

// 2. Inspect image headers without decoding pixels (built into Morion.Document)
OoxmlImageInfo info = OoxmlImageHelper.Inspect(File.ReadAllBytes("diagram.png"));
Console.WriteLine($"{info.Extension} {info.WidthPx}x{info.HeightPx}");

// 3. Optional manual provider swap or reset anytime:
MorionDocumentGraphicsBootstrap.ResetToDefaults();

// 4. Opt out of compile-time auto-registration in your .csproj if desired:
//    <PropertyGroup><MorionAutoRegister>false</MorionAutoRegister></PropertyGroup>`,
      notesEn: [
        { title: "Strict Zero Core Dependencies", text: "<code>Morion.Document</code> has <strong>0 external NuGet dependencies</strong> and <code>AllowUnsafeBlocks=false</code>." },
        { title: "Pluggable Raster Boundary", text: "Calling raster pixel operations without <code>Morion.Document.Graphics</code> (or a custom <code>DocumentGraphicsRegistry</code> provider) throws a clear <code>NotSupportedException</code>." },
        { title: "Zero Native Binaries", text: "Even with <code>Morion.Document.Graphics</code> enabled, rasterization runs on pure-managed <code>Morion.Graphics</code> — no <code>libSkiaSharp</code> required." }
      ],
      notesZh: [
        { title: "核心嚴格零外部相依", text: "<code>Morion.Document</code> 維持 <strong>0 外部 NuGet 相依</strong> 與 <code>AllowUnsafeBlocks=false</code>。" },
        { title: "明確點陣解耦邊界", text: "未安裝 <code>Morion.Document.Graphics</code>（且未手動註冊 <code>DocumentGraphicsRegistry</code>）時呼叫點陣操作會明確拋出 <code>NotSupportedException</code>。" },
        { title: "零原生動態庫", text: "安裝 <code>Morion.Document.Graphics</code> 後全由純託管 <code>Morion.Graphics</code> 執行，無須部署任何 <code>libSkiaSharp</code>。" }
      ]
    },
    {
      id: "word",
      step: "02",
      tabEn: "Word, Templates & Revisions",
      tabZh: "Word、套版與追蹤修訂",
      titleEn: "2. Word (.docx) Authoring, Zero-Reflection Templates & Track Changes",
      titleZh: "2. Word（.docx）建檔、零反射 Mustache 套版與原生追蹤修訂",
      summaryEn: "Create themed Word documents with 4-way writing direction, bind Mustache templates without reflection, and manage native <w:ins>/<w:del> revisions.",
      summaryZh: "建立支援四向書寫與樣式表格之 Word 文件、以零反射 TemplateDataModel 進行資料繫結，並管理原生追蹤修訂。",
      pkgs: ["Morion.Document"],
      code: `using Morion.Document;
using Morion.Document.Templates;
using Morion.Document.Word;

// 1. Fluent Word (.docx) authoring with Mustache placeholders
byte[] templateDocx = MorionDocument.CreateWord()
    .WithMetadata(m => m.Title("Service Agreement").Author("Morion"))
    .WithTheme("FluentLight")
    .AddTitle("Service Agreement — {{Customer}}")
    .AddParagraph("Approved SLA tier for {{Customer}}.")
    .AddTable(t => t
        .Style(WordTablePreset.FluentCard)
        .AddHeaderRow("Item", "Quantity")
        .AddRow("{{#Items}}{{Name}}", "{{Qty}}{{/Items}}"))
    .ToBytes();

// 2. NativeAOT zero-reflection Mustache data binding
TemplateDataModel model = TemplateDataModel.Create()
    .Set("Customer", "Contoso Ltd.")
    .SetList("Items", list => list
        .AddItem(i => i.Set("Name", "Compute Node").Set("Qty", "4"))
        .AddItem(i => i.Set("Name", "NVMe Array").Set("Qty", "2")));

byte[] boundDocx = MorionDocument.OpenWordTemplate(templateDocx)
    .BindData(model)
    .ToBytes();

// 3. Record, inspect, and accept/reject native OOXML Track Changes (w:ins / w:del)
byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
    boundDocx, paragraphIndex: 1, "Updated enterprise SLA tier.", "LegalReviewer", DateTimeOffset.UtcNow);
IReadOnlyList<WordTrackedRevision> revs = MorionDocument.ReadWordRevisions(tracked);
byte[] finalized = MorionDocument.AcceptAllWordRevisions(tracked);`,
      notesEn: [
        { title: "Split-Run Safe Binding", text: "<code>WordTemplateEditor</code> coalesces placeholders split across multiple <code>&lt;w:r&gt;</code> runs and supports conditionals and table row loops." },
        { title: "ECMA-376 Schema Valid", text: "Generated, bound, and revision-accepted packages maintain strict OpenXML XSD child-element ordering." }
      ],
      notesZh: [
        { title: "跨 Run 安全套版", text: "<code>WordTemplateEditor</code> 自動處理被拆散於多個 <code>&lt;w:r&gt;</code> 的佔位符，並支援條件區塊與表格列迴圈。" },
        { title: "符合 ECMA-376 Schema", text: "建檔、套版與接受／拒絕追蹤修訂後的封裝皆嚴格遵守 OpenXML XSD 子元素順序。" }
      ]
    },
    {
      id: "excel",
      step: "03",
      tabEn: "Excel 525-Fn & Streaming",
      tabZh: "Excel 525 函式與串流",
      titleEn: "3. Excel 365 525-Function Engine, A1 Ranges & Forward-Only Streaming",
      titleZh: "3. Excel 365 525 函式求值、A1 範圍編輯與五萬列正向串流",
      summaryEn: "Build workbooks with automatic cached <v> calculation, evaluate LAMBDA/LET/XLOOKUP in memory, edit A1 ranges, and stream 50,000+ rows.",
      summaryZh: "建立自動重算 <v> 快取之活頁簿、於純記憶體求值 LAMBDA/XLOOKUP、批次編輯 A1 範圍，並串流讀寫超大型試算表。",
      pkgs: ["Morion.Document"],
      code: `using Morion.Document;
using Morion.Document.Spreadsheet;

// 1. Fluent workbook with automatic formula recalculation (<v> + fullCalcOnLoad="1")
byte[] xlsx = MorionDocument.CreateWorkbook()
    .WithTheme("FluentLight")
    .AddSheet("Sales", ws => ws
        .AddHeaderRow("Product", "Qty", "UnitPrice", "LineTotal")
        .AddRow("Enterprise License", 8, 250.0, null)
        .Cell("D2", c => c.Formula("=B2*C2").NumberFormat("$#,##0.00"))
        .AutoFitColumns())
    .ToBytes();

// 2. Search 525-function catalog & parse Excel 365 AST
FormulaParseResult ast = SpreadsheetFormulaParser.Parse("=LET(x, SEQUENCE(4,1,10,5), SUM(x))");
IReadOnlyList<SpreadsheetFormulaFunctionInfo> matches = SpreadsheetFormulaCatalog.Search("XLOOKUP");

// 3. Edit A1 ranges, column widths & <dxfs> conditional formatting
byte[] updatedXlsx = MorionDocument.OpenWorkbookTemplate(xlsx)
    .SetRangeValues("Sales!A3:C3", new object?[][] { ["Support Add-on", 8, 75.0] })
    .AutofillRange("Sales", "D2:D2", "D2:D3")
    .AddConditionalFormatRule("Sales", new SpreadsheetConditionalFormatRule(
        "cf-1", "D2:D10", SpreadsheetConditionalFormatKind.CellIsGreaterThan, "500", null, "#DCFCE7", "#166534"))
    .ToBytes();

// 4. Low-memory forward-only streaming for 50,000+ rows
using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook("metrics.xlsx"))
{
    writer.BeginSheet("Metrics", "Id", "Tag", "Value");
    for (int i = 1; i <= 50_000; i++)
        writer.WriteRow(i, "throughput", i * 1.5);
    writer.Finish();
}`,
      notesEn: [
        { title: "100% Catalog Parity", text: "<code>SpreadsheetFormulaCatalog.AllFunctions</code> is locked 1:1 to all <strong>525</strong> functions in <code>SpreadsheetFormulaEvaluator</code>." },
        { title: "Zero DOM Bloat Streaming", text: "<code>StreamingWorkbookWriter</code> & <code>StreamingWorkbookReader</code> stream straight through <code>XmlWriter</code>/<code>XmlReader</code>." }
      ],
      notesZh: [
        { title: "525 函式 100% 對齊", text: "<code>SpreadsheetFormulaCatalog.AllFunctions</code> 與求值器註冊之 <strong>525</strong> 個 Excel 365 函式雙向嚴格對齊。" },
        { title: "零 DOM 記憶體膨脹", text: "<code>StreamingWorkbookWriter</code> 與 <code>StreamingWorkbookReader</code> 直接串流讀寫壓縮項目，不載入整棵 XML 樹。" }
      ]
    },
    {
      id: "pptx-math",
      step: "04",
      tabEn: "PowerPoint & OMML Math",
      tabZh: "PowerPoint 與數學公式",
      titleEn: "4. Semantic PowerPoint Decks, LaTeX ⇄ OMML Math & WCAG 2.1 Audit",
      titleZh: "4. 語意 PowerPoint 簡報、LaTeX ⇄ OMML 數學公式與 WCAG 2.1 稽核",
      summaryEn: "Author scheme-bound widescreen presentations with native <a14:m> math equations, .thmx theme switching, and deterministic layout auditing.",
      summaryZh: "建立綁定 DrawingML 主題色票之寬螢幕簡報、嵌入 LaTeX/OMML 原生公式，並執行版面重疊與無障礙對比度稽核。",
      pkgs: ["Morion.Document"],
      code: `using System.Xml.Linq;
using Morion.Document;
using Morion.Document.Equations;
using Morion.Document.Presentation;

// 1. Parse LaTeX into an immutable Math AST and ECMA-376 OMML XML
MathRowNode parsedMath = MathLatexParser.Parse(@"E = \frac{mc^2}{\sqrt{1 - v^2/c^2}}");
XElement omml = OmmlXmlCodec.ToOmmlElement(parsedMath);
string roundTripLatex = MathAstSerializer.ToLatex(OmmlXmlCodec.FromOmmlElement(omml));

// 2. Build a semantic PowerPoint deck with native <a14:m> equation & charts
byte[] pptx = MorionDocument.CreatePresentation()
    .WithTheme("FluentDark")
    .AddTitleSlide(s => s
        .Title("Q4 Systems Review")
        .Subtitle("NativeAOT Document Pipeline"))
    .AddSlide(s => s
        .Title("Relativistic Energy & Throughput")
        .AddBullets([
            "Scheme-bound DrawingML colors switch cleanly across .thmx files",
            "Recursive <p:grpSp> groups audited for overlap and WCAG 2.1 contrast"
        ], xInches: 0.7, yInches: 1.4, wInches: 11.9, hInches: 2.2)
        .AddEquation(@"E = \frac{mc^2}{\sqrt{1 - v^2/c^2}}", 0.8, 3.9, 6.0, 1.4))
    .ToBytes();

// 3. Deterministic geometry & contrast audit
PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptx);`,
      notesEn: [
        { title: "Three-Format Math & SmartArt", text: "One LaTeX input renders as Word <code>&lt;m:oMath&gt;</code>, PowerPoint <code>&lt;a14:m&gt;</code>, and pure vector 2D paths in PDF; <code>SmartArtXmlCodec</code> wires 5-part diagrams across Word, Excel, and PowerPoint." },
        { title: "16/16 PPT Parts & PresentationReader", text: "Read back full slide trees, inheritance, charts, SmartArt, comments, and transitions via <code>MorionDocument.ReadPresentation</code>." }
      ],
      notesZh: [
        { title: "跨三格式公式與 SmartArt", text: "同一組 LaTeX 可輸出為 Word <code>&lt;m:oMath&gt;</code>、簡報 <code>&lt;a14:m&gt;</code> 與 PDF 向量路徑；<code>SmartArtXmlCodec</code> 統一接通 Word、Excel 與 PowerPoint。" },
        { title: "16/16 PPT 專屬 Part 與讀取器", text: "透過 <code>MorionDocument.ReadPresentation</code> 完整讀回母片繼承、圖表、SmartArt、註解與轉場效果。" }
      ]
    },
    {
      id: "pdf-bridges",
      step: "05",
      tabEn: "PDF/A, PAdES & Bridges",
      tabZh: "PDF/A、簽章與雙橋接",
      titleEn: "5. Enterprise PDF/A + PAdES, Content-Stripping Redaction & Bridges",
      titleZh: "5. 企業級 PDF/A + PAdES 簽章、真內容剝離密文與雙橋接實戰",
      summaryEn: "Compose archival PDFs, sign & verify X.509/CMS signatures, strip redacted text streams, rasterize via PdfGraphics, and round-trip Markdown.",
      summaryZh: "建立合規 PDF/A 檔案、執行純 BCL X.509 數位簽章與驗簽、實體剝離機密文字、以 PdfGraphics 光柵化，並雙向轉換 Markdown。",
      pkgs: ["Morion.Document", "Morion.Document.Graphics", "Morion.Document.Markdown"],
      code: `using System.Security.Cryptography.X509Certificates;
using Morion.Document;
using Morion.Document.Graphics;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Pdf;

// 1. Markdown (CommonMark + GFM + LaTeX + 13-family Mermaid SVG) -> PDF
byte[] pdf = MorionMarkdownDocument.ConvertMarkdownToPdf(MarkdownBridgeGoldenSamples.RichMarkdownSample);

// 2. Physical content-stripping redaction (removes underlying PDF text operators)
byte[] redacted = MorionDocument.ApplyPdfRedactions(pdf, [
    new PdfRedactionBox(PageNumber: 1, NormalizedLeft: 0.10, NormalizedTop: 0.12,
        NormalizedWidth: 0.25, NormalizedHeight: 0.04, FillColorHex: "#000000", OverlayText: "REDACTED")
]);

// 3. Pure-BCL X.509 / CMS PAdES signing & cryptographic verification
//    (pass any X509Certificate2 with a private key)
// byte[] signed = MorionDocument.SignPdfWithCertificate(redacted, signerCert,
//     new PdfCertificateSignOptions { Reason = "Compliance Approval", IncludePadesEssCertIdV2 = true });
// PdfDocumentSignatureVerificationReport verify = MorionDocument.VerifyPdfSignatures(signed);

// 4. Zero-Skia PDF page rasterization & pixel-diff regression check
byte[] pagePng = await PdfGraphics.ToPngAsync(redacted, page: 1, dpi: 150.0);
PdfImagePixelDiffResult diff = await PdfGraphics.ComparePagesAsync(pdf, redacted, page: 1, dpi: 150.0);`,
      notesEn: [
        { title: "True Content-Stripping Redaction", text: "<code>ApplyPdfRedactions</code> removes covered PDF text operators from content streams so secret text cannot be copy-pasted or extracted." },
        { title: "Pure-BCL PAdES B-B..B-LTA", text: "X.509/CMS RSA & ECDSA signing, <code>/DSS</code>, <code>/VRI</code>, and <code>/DocTimeStamp</code> run entirely on <code>System.Security.Cryptography</code>." }
      ],
      notesZh: [
        { title: "真正內容剝離式密文", text: "<code>ApplyPdfRedactions</code> 會從底層 PDF 內容串流實體移除被遮蔽範圍內的文字運算子，杜絕複製或解壓洩密。" },
        { title: "純 BCL PAdES 長期簽章", text: "X.509/CMS RSA 與 ECDSA 簽章、驗簽、<code>/DSS</code> 與 <code>/DocTimeStamp</code> 皆完全基於 .NET 10 BCL 實作。" }
      ]
    },
    {
      id: "ooxml-advanced",
      step: "06",
      tabEn: "Advanced OOXML Parts",
      tabZh: "進階 OOXML 標籤與 Part",
      titleEn: "6. Advanced OOXML Parts & Tags (SDT, Rich Data, SmartArt, ChartEx, PPT 16/16)",
      titleZh: "6. 進階 OOXML 標籤與 Part 實戰（SDT、Rich Data、SmartArt、ChartEx、PPT 16/16）",
      summaryEn: "Compile-verified fluent Builder + Reader round-trip for Word SDT/comments/tasks/glossary/altChunk/SmartArt, Excel Rich Data/sparklines/slicers/ChartEx/named views, and PowerPoint 16/16 parts.",
      summaryZh: "經編譯驗證之 Word（SDT／註解／工作／名詞庫／altChunk／SmartArt）、Excel（Rich Data／走勢圖／切片器／ChartEx／命名檢視）與 PowerPoint 16/16 專屬 Part 讀寫範例。",
      pkgs: ["Morion.Document", "Morion.Document.Wordprocessing", "Morion.Document.Spreadsheet", "Morion.Document.Presentation"],
      code: `using Morion.Document;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

// 1. Word: SDT content control, threaded comments, tasks, glossary, altChunk, cover/web settings, SmartArt
byte[] docx = MorionDocument.CreateWord()
    .WithCoverPageProperties(c => { c.Abstract = "Architecture overview"; c.PublishDate = "2026-12-28"; })
    .WithWebSettings(w => { w.OptimizeForBrowser = true; w.AllowPng = true; })
    .AddContentControl(cc =>
    {
        cc.Kind = WordContentControlKind.DropDownList;
        cc.Tag = "status";
        cc.Alias = "Approval Status";
        cc.AddListItem("Draft", "draft").AddListItem("Approved", "approved");
    })
    .AddParagraph("Section body for review.")
    .AddThreadedComment("Section body", c => { c.Author = "Alice"; c.Text = "Please verify SLA."; }, out int commentId)
    .AddCommentReply(commentId, "Bob", "Verified against contract.", isResolved: true)
    .AddDocumentTask(t => { t.Title = "Finalize SLA"; t.AssigneeName = "Bob"; t.PercentComplete = 100; })
    .AddGlossaryEntry("Disclaimer", "Confidential internal document.")
    .AddAltChunkHtml("<p>Embedded HTML snippet.</p>")
    .AddSmartArt(d =>
    {
        d.Layout = SmartArtLayoutKind.BasicProcess;
        d.Nodes.Add(new SmartArtNode("1", "Draft"));
        d.Nodes.Add(new SmartArtNode("2", "Review"));
    })
    .ToBytes();
WordReadDocument wordRead = MorionDocument.ReadWordDocument(docx);
_ = (wordRead.ContentControls.Count, wordRead.ThreadedComments.Count, wordRead.Tasks.Count, wordRead.SmartArtDiagrams.Count);

// 2. Excel: Rich Data, Sparklines, Slicer, Extended Chart, Threaded Comment, Named Sheet View
byte[] xlsx = MorionDocument.CreateWorkbook()
    .WithRichData(rd => rd.AddKeyValueRecord("Product",
        [("Name", ExcelRichValueKeyType.String, "Morion"), ("Tier", ExcelRichValueKeyType.Int32, "1")], "Morion"))
    .AddSheet("Sales", ws => ws
        .AddTable(["Region", "Q1", "Q2", "Q3"], [["APAC", 10, 14, 19], ["EMEA", 12, 11, 16]])
        .AddExcelTable("SalesTbl", "A1:D3")
        .AddSparklineGroup(sg => sg.Add("B2:D2", "E2").Add("B3:D3", "E3"))
        .AddSlicer(s => { s.Name = "RegionSlicer"; s.TargetName = "SalesTbl"; s.SourceFieldName = "Region"; s.TableColumnIndex1Based = 1; })
        .AddExtendedChart(new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Waterfall,
            Title = "Quarterly Delta",
            Series = { new ExtendedChartSeries { Name = "Delta", Categories = ["Q1", "Q2", "Q3"], Values = [10, 4, 5] } }
        }, fromCell: "F2", toCell: "L16")
        .AddThreadedComment("B2", "Strong APAC growth.", "Alice")
        .AddNamedSheetView(v => { v.Name = "APAC View"; v.AddFilter("A1:D3", 0); }))
    .ToBytes();
WorkbookReadData wbRead = MorionDocument.ReadWorkbook(xlsx);
WorksheetReadData wsRead = wbRead["Sales"];
_ = (wbRead.RichData, wsRead.SparklineGroups.Count, wsRead.Slicers.Count, wsRead.ExtendedCharts.Count, wsRead.ThreadedComments.Count);

// 3. PowerPoint: View/Show Properties, Handout Master, Morph, Group, Modern Comment, Tag, SyncData, SmartArt
byte[] pptx = MorionDocument.CreatePresentation()
    .WithViewProperties(v => v.LastView(PresentationViewKind.SlideView).AddSlideGuide(isHorizontal: true, positionEighthPoints: 2160))
    .WithShowProperties(s => s.ShowType(PresentationShowType.Present).LoopContinuously(true))
    .WithHandoutMaster(include: true, headerText: "Morion Deck", footerText: "Confidential")
    .AddSlide(s => s
        .Title("Architecture")
        .WithTransition(SlideTransitionKind.Morph)
        .AddGroup("SummaryGroup", 0.7, 1.4, 5.5, 2.0, g => g.AddShape(ShapeKind.RoundedRectangle, 0, 0, 5.5, 2.0))
        .AddModernComment("Alice", "Confirm diagram labels.")
        .AddTag("owner", "platform-team")
        .WithSlideSyncData("srv-slide-01")
        .AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
        {
            d.Nodes.Add(new SmartArtNode("1", "Build"));
            d.Nodes.Add(new SmartArtNode("2", "Verify"));
        }, 6.6, 1.4, 5.9, 2.5))
    .ToBytes();
PresentationReadDocument presRead = PresentationReader.Read(pptx);
PresentationReadSlide slide1 = presRead.Slides[0];
_ = (presRead.ViewProperties, presRead.HandoutMaster, slide1.Groups.Count, slide1.Comments.Count, slide1.Tags.Count, slide1.SlideSyncData);`,
      notesEn: [
        { title: "Umbrella or Standalone", text: "Each domain also works standalone via <code>MorionWord</code>, <code>MorionSpreadsheet</code>, and <code>MorionPresentation</code> without referencing the umbrella package." },
        { title: "Lossless Template Passthrough", text: "Niche parts without a dedicated <code>TemplateEditor</code> mutator (such as <code>GlossaryDocumentPart</code>, <code>DocumentTasksPart</code>, <code>WebSettingsPart</code>, <code>SlicersPart</code>, <code>HandoutMasterPart</code>) preserve raw bytes and timestamps via <code>TemplatePackage</code>." }
      ],
      notesZh: [
        { title: "傘狀或獨立套件皆可呼叫", text: "上述三大領域亦可單獨透過 <code>MorionWord</code>、<code>MorionSpreadsheet</code> 與 <code>MorionPresentation</code> 呼叫，無須引用傘狀套件。" },
        { title: "無損範本透傳保留", text: "未設專用 <code>TemplateEditor</code> 變更方法之冷門 Part（如 <code>GlossaryDocumentPart</code>、<code>DocumentTasksPart</code>、<code>WebSettingsPart</code>、<code>SlicersPart</code>、<code>HandoutMasterPart</code>），編輯既有檔案時經 <code>TemplatePackage</code> 原位元組無損保留。" }
      ]
    }
  ];

  const MAP_CATEGORIES = [
    { key: "all", en: "All", zh: "全部" },
    { key: "word", en: "Word (OpenXml)", zh: "Word (OpenXml)" },
    { key: "excel", en: "Excel (OpenXml)", zh: "Excel (OpenXml)" },
    { key: "pptx", en: "PowerPoint (OpenXml)", zh: "PowerPoint (OpenXml)" },
    { key: "pdf", en: "PDF Layout (QuestPDF)", zh: "PDF 排版 (QuestPDF)" },
    { key: "enterprise", en: "PDF Enterprise & Raster", zh: "PDF 企業合規與光柵" },
    { key: "markdown", en: "Markdown & Codegen", zh: "Markdown 與反編譯" }
  ];

  const API_MAPPINGS = [
    { cat: "word", skia: "WordprocessingDocument.Create", morion: "MorionDocument.CreateWord()", pkg: "Morion.Document", noteEn: "Emits complete styles, theme, settings, and relationships automatically.", noteZh: "自動輸出完整樣式、主題、設定與 OPC 關聯部件，免手寫 XML DOM。" },
    { cat: "word", skia: "WordprocessingDocument.Open (Read)", morion: "MorionDocument.ReadWordDocument(...) / ExtractText(...)", pkg: "Morion.Document", noteEn: "Structured WordReadDocument (paragraphs, runs, tables, TOC, headers/footers) with XXE & macro defense.", noteZh: "直接取得結構化 WordReadDocument（段落、表格、目錄、頁首頁尾），內建防 XXE 與拒斥巨集。" },
    { cat: "word", skia: "Manual <w:ins> / <w:del> XML", morion: "RecordWordTrackedParagraphChange / AcceptAllWordRevisions", pkg: "Morion.Document", noteEn: "First-class Track Changes read, record, per-id decision, accept-all, and reject-all APIs.", noteZh: "一等公民追蹤修訂讀取、記錄、逐筆審核與全數接受／拒絕 API。" },
    { cat: "word", skia: "Custom MailMerge / XML Replace", morion: "MorionDocument.OpenWordTemplate(...) + TemplateDataModel", pkg: "Morion.Document", noteEn: "NativeAOT zero-reflection Mustache binding across split runs, loops, conditionals & images.", noteZh: "零反射 NativeAOT 安全 Mustache 套版，支援跨 Run 合併、條件、表格列迴圈與圖片替換。" },
    { cat: "word", skia: "OpenXmlValidator", morion: "MorionDocument.Validate(...)", pkg: "Morion.Document", noteEn: "Built-in zero-reflection OPC + ECMA-376 schema rules & macro rejection validator.", noteZh: "內建零反射 OPC 結構、ECMA-376 規則與巨集攔截驗證器。" },
    { cat: "word", skia: "SdtBlock / Content Controls", morion: "AddContentControl / WordTemplateEditor.SetContentControlValue", pkg: "Morion.Document.Wordprocessing", noteEn: "Supports 8 w:sdt kinds (text, dropdown, date, image, checkbox, repeating section) + CustomXmlPart.", noteZh: "支援 8 類 w:sdt 內容控制項（文字、下拉、日期、圖片、核取、重複節）與 CustomXmlPart。" },
    { cat: "word", skia: "w15 / w16cex / people Threaded Comments", morion: "AddThreadedComment / AddCommentReply / WordTemplateEditor.ResolveComment", pkg: "Morion.Document.Wordprocessing", noteEn: "Full author/people registry, reply threads, and resolved status persisted & read back via WordReadDocument.ThreadedComments.", noteZh: "完整支援作者名冊、多層回覆與已解決狀態，可由 WordReadDocument.ThreadedComments 讀回。" },
    { cat: "word", skia: "FontPart (ODTTF Obfuscated Fonts)", morion: "AddEmbeddedFont / WordFontObfuscator", pkg: "Morion.Document.Wordprocessing", noteEn: "ECMA-376 Part 2 §14.2.7 XOR-GUID font obfuscation/de-obfuscation with zero unsafe code.", noteZh: "純託管實作 ECMA-376 Part 2 §14.2.7 反向 GUID XOR 字型混淆與還原。" },
    { cat: "word", skia: "Glossary / Tasks / WebSettings / Effects / CoverPage / altChunk / b:Sources / MailMerge", morion: "AddGlossaryEntry / AddDocumentTask / WithWebSettings / WithStylesWithEffects / WithCoverPageProperties / AddAltChunkHtml / AddBibliographySource / WithMailMerge", pkg: "Morion.Document.Wordprocessing", noteEn: "Builder + Reader coverage; preserved byte-for-byte via TemplatePackage when editing other parts.", noteZh: "具完整 Builder + Reader 支援；原地編輯其他 Part 時經 TemplatePackage 原位元組無損保留。" },
    { cat: "word", skia: "wps:wsp / wpg:wgp Drawing Shapes", morion: "AddDrawingShape / AddDrawingShapeGroup", pkg: "Morion.Document.Wordprocessing", noteEn: "Native WordprocessingML shapes and grouped vector shapes with read-back.", noteZh: "支援原生 WordprocessingML 圖形與群組向量圖形寫入與讀回。" },
    { cat: "word", skia: "w:documentProtection / w:permStart", morion: "WithDocumentProtection / BeginEditableRange", pkg: "Morion.Document.Wordprocessing", noteEn: "SHA-512 spinCount protection and editable range markers.", noteZh: "支援 SHA-512 spinCount 文件保護與可編輯範圍標記。" },
    { cat: "excel", skia: "SpreadsheetDocument.Create", morion: "MorionDocument.CreateWorkbook()", pkg: "Morion.Document", noteEn: "Fluent sheets, typed cells, styles, tables, charts, pivot tables & auto-evaluated <v> cache.", noteZh: "流暢式建表、型別儲存格、圖表、樞紐分析表，並於存檔時自動重算全部公式 <v> 快取。" },
    { cat: "excel", skia: "SpreadsheetDocument.Open (Read)", morion: "MorionDocument.ReadWorkbook(...) / ReadWorkbookRange(...)", pkg: "Morion.Document", noteEn: "Reads sharedStrings, inlineStr, numbers, dates, formulas, column widths & conditional formats.", noteZh: "完整還原共用字串、數值、日期、公式、欄寬列高與條件格式。" },
    { cat: "excel", skia: "RdRichValue* (7+1) + xl/metadata.xml", morion: "WithRichData / WorkbookTemplateEditor.SetRichValue / RichData / DynamicArrayCells", pkg: "Morion.Document.Spreadsheet", noteEn: "Full offline 7+1 RdRichValue* parts + xl/metadata.xml (XLDAPR & XLRICHVALUE) read/write/edit.", noteZh: "完整離線支援 7+1 RdRichValue* 與 xl/metadata.xml（XLDAPR + XLRICHVALUE）讀寫與原地編輯。" },
    { cat: "excel", skia: "x14:sparklineGroups / SlicersPart / TimeLinePart", morion: "AddSparklineGroup / AddSlicer / AddTimeline", pkg: "Morion.Document.Spreadsheet", noteEn: "Sparklines (Line/Column/WinLoss), table/pivot slicers, and date timelines read back on WorksheetReadData.", noteZh: "支援走勢圖、切片器與時間軸寫入，並可自 WorksheetReadData 完整讀回。" },
    { cat: "excel", skia: "PivotTable / PivotChart / ChartsheetPart", morion: "AddPivotTable / AddPivotChart / AddChartSheet", pkg: "Morion.Document.Spreadsheet", noteEn: "PivotTable definitions, PivotCharts (c:pivotSource), and standalone chartsheets.", noteZh: "支援樞紐分析表、PivotChart（c:pivotSource）與獨立圖表工作表。" },
    { cat: "excel", skia: "ExternalWorkbook / Connections / QueryTable / xmlMaps / NamedSheetViews / Scenario / Consolidate / CellWatch", morion: "AddExternalLink / AddConnection / AddQueryTable / WithXmlMappings / AddNamedSheetView / AddScenario / WithDataConsolidate / AddCellWatch", pkg: "Morion.Document.Spreadsheet", noteEn: "Builder + Reader parity across enterprise SpreadsheetML metadata parts; TemplatePackage preserves untouched parts.", noteZh: "企業級 SpreadsheetML 中繼資料 Part 皆具 Builder + Reader；編輯時經 TemplatePackage 無損透傳。" },
    { cat: "excel", skia: "OpenXmlWriter / OpenXmlReader", morion: "CreateStreamingWorkbook / OpenStreamingWorkbookReader", pkg: "Morion.Document", noteEn: "Low-memory forward-only streaming for 50,000+ rows with typed mapper delegates.", noteZh: "五萬列以上超大型活頁簿正向串流讀寫，大幅降低記憶體配置。" },
    { cat: "excel", skia: "(No Formula Engine in OpenXml SDK)", morion: "SpreadsheetFormulaEvaluator + SpreadsheetFormulaCatalog", pkg: "Morion.Document", noteEn: "Built-in 525-function Excel 365 AST parser & zero-ZIP cross-sheet evaluator (LAMBDA/LET/XLOOKUP).", noteZh: "內建 525 函式 Excel 365 AST 解析器與零 ZIP 跨表記憶體求值引擎。" },
    { cat: "excel", skia: "Manual Cell Reference String Math", morion: "A1CellAddress / A1Range / A1FormulaReferenceRewriter", pkg: "Morion.Document", noteEn: "Enterprise A1 parser, range intersection, autofill, and insert/delete row/col formula shifting.", noteZh: "企業級 A1 座標解析、範圍運算、自動填滿與插入／刪除行列自動公式平移。" },
    { cat: "pptx", skia: "PresentationDocument.Create", morion: "MorionDocument.CreatePresentation()", pkg: "Morion.Document", noteEn: "Fluent & semantic slides (Bento, KPI, Timeline, Two-Column) with native <a:schemeClr> themes.", noteZh: "流暢式與語意版型投影片，原生綁定 <a:schemeClr> 主題色彩與母片。" },
    { cat: "pptx", skia: "PresentationDocument.Open (Read)", morion: "MorionDocument.ReadPresentation(...) / PresentationReader", pkg: "Morion.Document", noteEn: "16/16 PPT-specific parts (0 stubs) with unified slide → layout → master placeholder inheritance.", noteZh: "涵蓋全部 16/16 PPT 專屬 Part（0 存根），統一解析投影片→版面→母片繼承鏈。" },
    { cat: "pptx", skia: "DiagramDataPart / SmartArt", morion: "SmartArtDiagramModel / SmartArtXmlCodec", pkg: "Morion.Document", noteEn: "5-part SmartArt (dgm:* + dsp:*, 5 layouts) wired across Word, Excel, and PowerPoint.", noteZh: "5-Part SmartArt（dgm:* + dsp:*，5 種版面）跨 Word、Excel 與 PowerPoint 三格式全線接通。" },
    { cat: "pptx", skia: "p:grpSp / a:custGeom / p:cxnSp", morion: "AddGroup / AddShape / AddConnector", pkg: "Morion.Document.Presentation", noteEn: "Recursive grouped shapes, 187 prstGeom + custom geometry, and connectors with affine transform parsing.", noteZh: "遞迴群組元件、187 種幾何與自訂路徑及連接線，含仿射座標解析。" },
    { cat: "pptx", skia: "p14 / p15 / p159:morph, p:timing & MediaDataPart", morion: "WithTransition / AddAnimation / AddMotionPathAnimation / AddAudio / AddVideo", pkg: "Morion.Document.Presentation", noteEn: "Morph/modern transitions, motion-path animations, and embedded audio/video media parts.", noteZh: "支援 Morph 等現代轉場、移動路徑動畫與內嵌影音 MediaDataPart。" },
    { cat: "pptx", skia: "p188 Comments / p:tagLst / SlideSyncDataPart", morion: "AddModernComment / AddTag / WithSlideSyncData / PresentationTemplateEditor.AddModernComment / SetSlideSyncData", pkg: "Morion.Document.Presentation", noteEn: "Full 16/16 PPT-specific part read/write and in-place editing.", noteZh: "完整支援 16/16 PPT 專屬 Part 讀寫與原地範本編輯。" },
    { cat: "pptx", skia: "ViewProperties / PresentationProperties / HandoutMaster / PhotoAlbum / CustomShow", morion: "WithViewProperties / WithShowProperties / WithHandoutMaster / WithPhotoAlbum / AddCustomShow", pkg: "Morion.Document.Presentation", noteEn: "Builder + Reader parity (guides, gridSpacing, show props, handout headers/footers, photo albums, custom shows).", noteZh: "完整 Builder + Reader 對齊（輔助線、格線間距、放映設定、講義母片、相簿與自訂放映）。" },
    { cat: "pptx", skia: "c:bar3DChart / c:surfaceChart / c:ofPieChart / c:userShapes / cs:chartStyle", morion: "ChartBuilder.With3DView / WithOfPieSplitPosition / WithPivotSource / AddUserShape / WithDefaultStyleParts / OoxmlChartReader.ReadUserShapes / ChartStyleXmlWriter", pkg: "Morion.Document.OoxmlCommon", noteEn: "Shared Charts V3 across Word, Excel, and PowerPoint including ChartEx (cx:*) & embedded .xlsx.", noteZh: "跨 Word／Excel／PowerPoint 共用之 Charts V3 引擎，含 ChartEx（cx:*）與內嵌 .xlsx 資料。" },
    { cat: "pptx", skia: "CustomFilePropertiesPart / ThumbnailPart", morion: "OoxmlCustomPropertiesCodec / OoxmlThumbnailCodec", pkg: "Morion.Document", noteEn: "Typed custom properties & zero-allocation thumbnail sniffing across Word, Excel, and PowerPoint.", noteZh: "跨三格式支援強型別自訂屬性與零配置格式偵測縮圖編解碼。" },
    { cat: "pptx", skia: "DocumentProtection / SheetProtection", morion: "OoxmlProtectionCrypto (SHA-512 spinCount)", pkg: "Morion.Document", noteEn: "Zero-allocation pure-BCL SHA-512/384/256 iterative spinCount hashing & constant-time verification.", noteZh: "零配置純 BCL SHA-512/384/256 迭代 spinCount 雜湊與常數時間驗密。" },
    { cat: "pptx", skia: "Manual DrawingML Layout Checks", morion: "MorionDocument.AuditPresentationLayout(...)", pkg: "Morion.Document", noteEn: "Deterministic slide bounds overflow, shape overlap, and WCAG 2.1 contrast auditing.", noteZh: "決定性投影片出界、元件重疊與 WCAG 2.1 文字對比度自動稽核。" },
    { cat: "pptx", skia: "Manual OMML <m:oMath> / <a14:m>", morion: "MathLatexParser + OmmlXmlCodec + AddEquation(latex)", pkg: "Morion.Document", noteEn: "Bidirectional LaTeX ⇄ Math AST ⇄ OMML across Word, PowerPoint, and vector PDF.", noteZh: "雙向 LaTeX ⇄ Math AST ⇄ OMML，統一支援 Word、PowerPoint 與純向量 PDF。" },
    { cat: "pdf", skia: "QuestPDF Document.Create(...)", morion: "MorionDocument.CreatePdf().Compose(...)", pkg: "Morion.Document", noteEn: "100% pure managed C# (zero native Skia/HarfBuzz binaries) with NativeAOT support.", noteZh: "100% 純託管 C#（免部署原生 Skia/HarfBuzz 動態庫），原生相容 NativeAOT。" },
    { cat: "pdf", skia: "IContainer.Column / Row / Table", morion: "PdfLayoutContainer.Column / Row / Grid / LayoutTable", pkg: "Morion.Document", noteEn: "Familiar RelativeItem/ConstantItem/AutoItem, KeepTogether, ShowOnce, MultiColumn & Layers.", noteZh: "熟悉的彈性列欄、跨頁重複表頭 LayoutTable、KeepTogether、多欄續流與圖層。" },
    { cat: "pdf", skia: "TextDescriptor / FontManager", morion: "PdfTextSpanBuilder + PdfDocumentBuilder.RegisterFont", pkg: "Morion.Document", noteEn: "TTF & OTF CFF subsetting, FontFallback, GSUB/GPOS OpenType features, and UAX #9 BiDi.", noteZh: "純託管 TTF/OTF CFF 字型子集嵌入、多字型回退鏈、GSUB/GPOS 與雙向文字塑形。" },
    { cat: "pdf", skia: "(External HTML-to-PDF Browser)", morion: "MorionDocument.ConvertHtmlToPdf(html, HtmlToPdfOptions)", pkg: "Morion.Document", noteEn: "Pure-managed HTML5 + CSS3 paginated PDF compiler with zero headless browser dependency.", noteZh: "純託管 HTML5 + CSS3 分頁 PDF 編譯器，無須安裝任何無頭瀏覽器。" },
    { cat: "enterprise", skia: "QuestPDF PDF/A & Tagging", morion: "WithPdfAConformance / WithPdfUaConformance / AuditPdfConformance", pkg: "Morion.Document", noteEn: "PDF/A (1b–4e), PDF/UA-1/2, Factur-X, OCG layers, Annex F linearization & built-in ISO auditor.", noteZh: "支援 PDF/A 全世代、PDF/UA-1/2、Factur-X、OCG 圖層、線性化與內建 ISO 合規預檢器。" },
    { cat: "enterprise", skia: "(External PKCS#7 / Redaction Tool)", morion: "SignPdfWithCertificate / VerifyPdfSignatures / ApplyPdfRedactions", pkg: "Morion.Document", noteEn: "Pure-BCL X.509/CMS PAdES B-B..B-LTA signing & true content-stripping PDF redaction.", noteZh: "純 BCL X.509/CMS PAdES 長期簽章驗簽，以及實體剝離底層文字串流之真密文功能。" },
    { cat: "enterprise", skia: "QuestPDF GenerateImages (Skia)", morion: "PdfGraphics.ToPngAsync / RasterizePagesAsync / ComparePagesAsync", pkg: "Morion.Document.Graphics", noteEn: "Zero-Skia pure-managed rasterization & red/green pixel-diff heatmaps via Morion.Graphics.", noteZh: "透過純託管 Morion.Graphics 進行零 Skia 頁面光柵化與像素差異熱力圖回歸比對。" },
    { cat: "markdown", skia: "(Markdig + Mermaid CLI + Pandoc)", morion: "MorionMarkdownDocument.ConvertMarkdownToPdf / ToWord / ConvertToMarkdown", pkg: "Morion.Document.Markdown", noteEn: "Offline pure-.NET 10 CommonMark/GFM + LaTeX + 13-family Mermaid SVG ⇄ PDF/OOXML/HTML5/C#.", noteZh: "離線純 .NET 10 雙向轉換 CommonMark/GFM、LaTeX 與 13 家族 Mermaid 向量圖表。" },
    { cat: "markdown", skia: "OpenXml SDK Productivity Tool Codegen", morion: "MorionDocument.ConvertToCSharp(bytes, DocumentCSharpExportOptions)", pkg: "Morion.Document", noteEn: "Reverse-compiles existing DOCX/XLSX/PPTX/PDF files into clean, readable Fluent C# classes.", noteZh: "將現有 DOCX/XLSX/PPTX/PDF 檔案反編譯為乾淨可讀、可直接編譯之 Fluent C# 程式碼。" }
  ];

  const RECIPES = [
    {
      id: "word-report",
      tabEn: "1. Word Report",
      tabZh: "1. Word 報告建檔",
      titleEn: "Word Document & Styled Table Creation",
      titleZh: "建立含標題與樣式表格之 Word（.docx）報告",
      summaryEn: "Replace verbose Open XML SDK part creation and raw WML DOM construction with MorionDocument.CreateWord().",
      summaryZh: "以流暢式 MorionDocument.CreateWord() 取代繁瑣的 Open XML SDK 部件組裝與底層 XML 節點堆疊。",
      before: `using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

using var ms = new MemoryStream();
using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
{
    MainDocumentPart main = doc.AddMainDocumentPart();
    main.Document = new Document(new Body(
        new Paragraph(new Run(new Text("Quarterly Architecture Brief"))),
        new Table(
            new TableRow(
                new TableCell(new Paragraph(new Run(new Text("Component")))),
                new TableCell(new Paragraph(new Run(new Text("Status"))))),
            new TableRow(
                new TableCell(new Paragraph(new Run(new Text("OOXML Core")))),
                new TableCell(new Paragraph(new Run(new Text("GA")))))
        )));
    main.Document.Save();
}
byte[] docx = ms.ToArray();`,
      after: `using Morion.Document;
using Morion.Document.Word;

byte[] docx = MorionDocument.CreateWord()
    .WithMetadata(m => m.Title("Quarterly Architecture Brief").Author("Morion"))
    .WithTheme("FluentLight")
    .AddTitle("Quarterly Architecture Brief")
    .AddTable(t => t
        .Style(WordTablePreset.FluentCard)
        .AddHeaderRow("Component", "Status")
        .AddRow("OOXML Core", "GA"))
    .ToBytes();`
    },
    {
      id: "excel-stream",
      tabEn: "2. Excel 50k Stream",
      tabZh: "2. Excel 五萬列串流",
      titleEn: "Low-Memory Forward-Only Excel Streaming (Write & Read)",
      titleZh: "五萬列超大型 Excel 低記憶體正向串流讀寫",
      summaryEn: "Replace manual OpenXmlWriter element tags with zero-DOM StreamingWorkbookWriter and StreamingWorkbookReader.",
      summaryZh: "以 StreamingWorkbookWriter 與 StreamingWorkbookReader 取代手動撰寫 OpenXmlWriter 標籤與屬性。",
      before: `using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

using var doc = SpreadsheetDocument.Create("telemetry.xlsx", SpreadsheetDocumentType.Workbook);
WorkbookPart wbPart = doc.AddWorkbookPart();
WorksheetPart wsPart = wbPart.AddNewPart<WorksheetPart>();

using (OpenXmlWriter writer = OpenXmlWriter.Create(wsPart))
{
    writer.WriteStartElement(new Worksheet());
    writer.WriteStartElement(new SheetData());
    for (int i = 1; i <= 50_000; i++)
    {
        writer.WriteStartElement(new Row());
        writer.WriteElement(new Cell { DataType = CellValues.Number, CellValue = new CellValue(i) });
        writer.WriteElement(new Cell { DataType = CellValues.Number, CellValue = new CellValue(i * 0.25) });
        writer.WriteEndElement();
    }
    writer.WriteEndElement();
    writer.WriteEndElement();
}`,
      after: `using Morion.Document;
using Morion.Document.Spreadsheet;

using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook("telemetry.xlsx"))
{
    writer.BeginSheet("Telemetry", "RowId", "LatencyMs");
    for (int i = 1; i <= 50_000; i++)
        writer.WriteRow(i, i * 0.25);
    writer.Finish();
}

using StreamingWorkbookReader reader = MorionDocument.OpenStreamingWorkbookReader("telemetry.xlsx");
foreach (SpreadsheetRowData row in reader.StreamReadRows("Telemetry", hasHeaderRow: true))
{
    double latency = row.TryGetDouble("LatencyMs", out double v) ? v : 0.0;
}`
    },
    {
      id: "excel-formula",
      tabEn: "3. Excel 525-Fn Eval",
      tabZh: "3. Excel 525 函式求值",
      titleEn: "Excel 365 Formula Evaluation & A1 Range Updates",
      titleZh: "Excel 365 525 函式自動求值與 A1 範圍更新",
      summaryEn: "Open XML SDK stores formula strings without calculating <v>; Morion Document evaluates all 525 Excel 365 functions offline.",
      summaryZh: "Open XML SDK 僅寫入公式字串而不計算 <v>；Morion Document 內建 525 函式離線重算與 A1 範圍編輯。",
      before: `// Open XML SDK does NOT include a formula calculation engine:
// Writing CellFormula("=SUM(B2:B10)") leaves cached CellValue (<v>) stale or empty
// unless Excel desktop or a separate calculation library opens and saves the file.

cell.CellFormula = new CellFormula("=B2*C2");
cell.CellValue = null; // Stale / missing cached value for downstream PDF or readers!`,
      after: `using Morion.Document;
using Morion.Document.Spreadsheet;

// 1. WorkbookBuilder & WorkbookTemplateEditor auto-evaluate cached <v> values on save
byte[] xlsx = MorionDocument.CreateWorkbook()
    .AddSheet("Invoice", ws => ws
        .AddHeaderRow("Item", "Qty", "Price", "Total")
        .AddRow("Node", 4, 250.0, null)
        .Cell("D2", c => c.Formula("=B2*C2")))
    .ToBytes(); // D2 cached <v> is automatically evaluated to 1000!

// 2. Or evaluate existing .xlsx bytes / in-memory sheets directly
byte[] recalculated = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsx);`
    },
    {
      id: "pdf-compose",
      tabEn: "4. QuestPDF → Compose",
      tabZh: "4. QuestPDF 排版遷移",
      titleEn: "QuestPDF Composable Layout → Zero-Native MorionDocument.CreatePdf()",
      titleZh: "QuestPDF 可組合排版 → 零原生依賴 MorionDocument.CreatePdf()",
      summaryEn: "Keep the familiar composable Column/Row/Header/Footer mental model while dropping native Skia & HarfBuzz binaries.",
      summaryZh: "保留直覺的 Column/Row/Header/Footer 可組合排版模式，同時徹底擺脫原生 C++ Skia 與 HarfBuzz 動態庫。",
      before: `using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;

byte[] pdf = Document.Create(container =>
{
    container.Page(page =>
    {
        page.Margin(36);
        page.Header().Text("Enterprise Invoice").Bold().FontSize(18);
        page.Content().Column(col =>
        {
            col.Spacing(10);
            col.Item().Padding(12).Background("#F8FAFC")
                .Text("Total Due: $10,000.00");
        });
        page.Footer().AlignCenter().Text(x =>
        {
            x.CurrentPageNumber();
            x.Span(" / ");
            x.TotalPages();
        });
    });
}).GeneratePdf();`,
      after: `using Morion.Document;
using Morion.Document.Pdf;

// 100% pure managed C# (.NET 10 NativeAOT, zero native binaries)
byte[] pdf = MorionDocument.CreatePdf()
    .WithMargins(36)
    .WithPdfAConformance(PdfAConformanceLevel.PdfA3a)
    .WithPdfUaConformance("en-US", enable: true)
    .WithHeader(h => h.Text("Enterprise Invoice", t => t.Bold().FontSize(18)))
    .WithFooter("Page {PageNumber} / {TotalPages}", TextAlignment.Center, includePageNumbers: true)
    .Compose(body => body.Column(col =>
    {
        col.Item().SemanticParagraph().Padding(12).Background("#F8FAFC")
            .Text("Total Due: $10,000.00");
    }, spacingPt: 10))
    .ToBytes();`
    },
    {
      id: "pdf-raster",
      tabEn: "5. Zero-Skia Raster",
      tabZh: "5. 零 Skia PDF 光柵化",
      titleEn: "PDF Page Rasterization & Visual Regression Pixel-Diff",
      titleZh: "PDF 頁面光柵化與視覺回歸像素差異比對",
      summaryEn: "Render PDF pages to PNG/JPEG and compute pixel-diff heatmaps in pure C# via Morion.Document.Graphics.",
      summaryZh: "透過 Morion.Document.Graphics 以純託管 C# 將 PDF 頁面輸出為 PNG/JPEG，並計算紅綠像素差異熱力圖。",
      before: `// Typical .NET PDF rasterization requires native PDFium, Ghostscript,
// or SkiaSharp native runtimes per target OS/RID (win-x64, linux-x64, osx-arm64),
// complicating NativeAOT single-file publishing and container images.`,
      after: `using Morion.Document.Graphics;
using Morion.Document.Pdf.Rendering;

// Auto-registered via Morion.Graphics.SourceGen + RegisterIfUnset() (zero native DLLs!)
byte[] page1Png = await PdfGraphics.ToPngAsync(pdfBytes, page: 1, dpi: 150.0);

IReadOnlyList<PdfRasterizedPage> allPages = await PdfGraphics.RasterizePagesAsync(
    pdfBytes, new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.Png });

PdfImagePixelDiffResult diff = await PdfGraphics.ComparePagesAsync(
    baselinePdfBytes, candidatePdfBytes, page: 1, dpi: 150.0);`
    },
    {
      id: "markdown-bridge",
      tabEn: "6. Markdown ⇄ Docs",
      tabZh: "6. Markdown 雙向橋接",
      titleEn: "Markdown + Mermaid + LaTeX ⇄ PDF / OOXML / C# Pipeline",
      titleZh: "Markdown + Mermaid + LaTeX ⇄ PDF / OOXML / C# 雙向管線",
      summaryEn: "Replace external Node.js Mermaid CLI + Pandoc chains with offline pure-.NET 10 MorionMarkdownDocument.",
      summaryZh: "以純 .NET 10 離線執行之 MorionMarkdownDocument 取代外部 Node.js Mermaid CLI 與 Pandoc 組合管線。",
      before: `// Traditional Markdown -> PDF/DOCX with Mermaid & LaTeX requires:
// 1. Spawning Node.js / Chromium (@mermaid-js/mermaid-cli) to rasterize diagrams
// 2. Spawning Pandoc / LaTeX / LibreOffice subprocesses for DOCX & PDF export
// 3. Separate scraper tools to extract Markdown back from PDF or DOCX`,
      after: `using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;

string md = MarkdownBridgeGoldenSamples.RichMarkdownSample;

// Forward: CommonMark + GFM + LaTeX + 13-family vector Mermaid -> PDF / DOCX / PPTX / XLSX
byte[] pdf = MorionMarkdownDocument.ConvertMarkdownToPdf(md);
byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(md);
byte[] pptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(md);

// Reverse: extract clean Markdown (preserving tables, headings & OMML->LaTeX)
DocumentToMarkdownResult extracted = MorionMarkdownDocument.ConvertToMarkdown(docx);`
    },
    {
      id: "ooxml-advanced-parts",
      tabEn: "7. Advanced OOXML Parts",
      tabZh: "7. 進階 OOXML Part",
      titleEn: "Word SDT & SmartArt + PowerPoint ViewProperties & Morph Transition",
      titleZh: "Word SDT／SmartArt 與 PowerPoint ViewProperties／Morph 轉場",
      summaryEn: "Replace hundreds of lines of manual SdtBlock, DiagramDataPart, and ViewPropertiesPart XML wiring with fluent Builders and typed Readers.",
      summaryZh: "以流暢式 Builder 與強型別 Reader 取代手動組裝 SdtBlock、DiagramDataPart 與 ViewPropertiesPart 之繁雜 XML。",
      before: `// Open XML SDK requires manual XML DOM construction and relationship IDs:
// 1. Word SDT dropdown: new SdtBlock(new SdtProperties(new Tag(), new SdtContentDropDownList(...)))
// 2. SmartArt: manually create 5 linked parts (dgm:data, layout, quickStyle, colors, dsp:drawing)
//    with matching Relationship IDs and ECMA-376 DrawingML anchor bounds.
// 3. PowerPoint ViewPropertiesPart: manually build PresentationViewProperties,
//    NormalViewProperties, SlideViewProperties, CommonSlideViewProperties, GuideList,
//    and manually add p159:morph mc:AlternateContent markup onto each slide XML.`,
      after: `using Morion.Document;
using Morion.Document.Diagrams;
using Morion.Document.Presentation;
using Morion.Document.Word;

byte[] docx = MorionDocument.CreateWord()
    .AddContentControl(cc => { cc.Kind = WordContentControlKind.DropDownList; cc.Tag = "env"; cc.AddListItem("Prod", "prod"); })
    .AddSmartArt(d => { d.Layout = SmartArtLayoutKind.BasicProcess; d.Nodes.Add(new SmartArtNode("1", "Step 1")); })
    .ToBytes();
WordReadDocument wordRead = MorionDocument.ReadWordDocument(docx);

byte[] pptx = MorionDocument.CreatePresentation()
    .WithViewProperties(v => v.LastView(PresentationViewKind.SlideView).AddSlideGuide(isHorizontal: true, positionEighthPoints: 2160))
    .AddSlide(s => s.Title("Overview").WithTransition(SlideTransitionKind.Morph))
    .ToBytes();
PresentationReadDocument presRead = PresentationReader.Read(pptx);`
    }
  ];

  const CHECKLIST = [
    {
      num: "01",
      titleEn: "Zero Native Binaries & AllowUnsafeBlocks=false",
      titleZh: "零原生動態庫與 AllowUnsafeBlocks=false",
      descEn: "Unlike QuestPDF or PDFium wrappers, all 10 <code>Morion.Document.*</code> packages are 100% safe managed C# (<code>AllowUnsafeBlocks=false</code>, <code>IsAotCompatible=true</code>) with zero native <code>.dll</code>/<code>.so</code>/<code>.dylib</code> files.",
      descZh: "不同於內附原生 C++ Skia/HarfBuzz 的套件，全部 10 個 <code>Morion.Document.*</code> 套件皆為 100% 安全純託管 C#（<code>AllowUnsafeBlocks=false</code>、<code>IsAotCompatible=true</code>）。"
    },
    {
      num: "02",
      titleEn: "Zero-Reflection NativeAOT Data Binding",
      titleZh: "零反射 NativeAOT 資料繫結與強型別映射",
      descEn: "Instead of runtime <code>PropertyInfo</code> reflection, use <code>TemplateDataModel</code> for Mustache binding and explicit mapper delegates <code>StreamReadRows(sheet, row => ...)</code> for streaming Excel reads.",
      descZh: "全面屏除執行期屬性反射：Mustache 套版使用顯式值樹 <code>TemplateDataModel</code>，試算表串流強型別讀取採用顯式委派 <code>StreamReadRows(sheet, row => ...)</code>。"
    },
    {
      num: "03",
      titleEn: "Opt-In Zero-Skia Raster Bridge (RegisterIfUnset)",
      titleZh: "選配式零 Skia 光柵橋接（RegisterIfUnset）",
      descEn: "Core <code>Morion.Document</code> stays dependency-free. Add <code>Morion.Document.Graphics</code> whenever raster image effects or <code>PdfGraphics.ToPngAsync</code> are needed — <code>Morion.Graphics.SourceGen</code> auto-registers it at compile time.",
      descZh: "核心 <code>Morion.Document</code> 保持零外部相依；當需要點陣濾鏡或 <code>PdfGraphics.ToPngAsync</code> 時加入 <code>Morion.Document.Graphics</code>，即由 <code>Morion.Graphics.SourceGen</code> 於編譯期自動註冊。"
    },
    {
      num: "04",
      titleEn: "Strict 10 Non-Macro Formats & XXE Protection",
      titleZh: "嚴守 10 種無巨集格式與 XXE 安全防線",
      descEn: "Legacy binary and macro-enabled formats (<code>.docm</code>, <code>.xlsm</code>, <code>.pptm</code>, <code>.xlsb</code>) or any ZIP containing <code>vbaProject.bin</code> are rejected by design, and every XML parser enforces <code>DtdProcessing.Prohibit</code>.",
      descZh: "含巨集與舊版二進位格式（<code>.docm</code>、<code>.xlsm</code>、<code>.pptm</code>、<code>.xlsb</code>）或內含 <code>vbaProject.bin</code> 之封裝一律拒斥，且所有 XML 解析器強制停用 DTD/XXE。"
    },
    {
      num: "05",
      titleEn: "Auto-Evaluated Excel <v> Cache & Physical PDF Redaction",
      titleZh: "自動重算 Excel <v> 快取與實體剝離 PDF 密文",
      descEn: "Workbooks automatically evaluate all 525 Excel 365 functions into cached <code>&lt;v&gt;</code> tags before saving or exporting to PDF, and <code>ApplyPdfRedactions</code> physically strips redacted text operators from PDF streams.",
      descZh: "活頁簿於存檔與匯出 PDF 前自動以 525 函式引擎重算所有公式 <code>&lt;v&gt;</code> 快取；<code>ApplyPdfRedactions</code> 則實體剝離底層文字串流，確保機密零殘留。"
    }
  ];

  // State
  let lang = resolveInitialLang();
  let activeLessonId = LESSONS[0].id;
  let activeMapCat = "all";
  let mapQuery = "";
  let activeRecipeId = RECIPES[0].id;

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
    try { window.localStorage.setItem(key, val); } catch { /* ignore file:// restrictions */ }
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
    const tokenRe = /(\/\/[^\n]*|"""[\s\S]*?"""|@"(?:[^"]|"")*"|"(?:[^"\\]|\\.)*"|\b(?:using|var|new|true|false|null|default|await|async|for|foreach|in|out|ref|const|static|void|if|else|bool|byte|int|double|float|string|Console|File|MemoryStream|DateTimeOffset|IReadOnlyList|XElement|X509Certificate2|MorionDocument|MorionMarkdownDocument|MorionDocumentGraphicsBootstrap|OoxmlImageHelper|OoxmlImageInfo|WordTablePreset|WordTrackedRevision|WordContentControlKind|WordReadDocument|TemplateDataModel|FormulaParseResult|SpreadsheetFormulaParser|SpreadsheetFormulaCatalog|SpreadsheetFormulaFunctionInfo|SpreadsheetFormulaEvaluator|SpreadsheetConditionalFormatRule|SpreadsheetConditionalFormatKind|StreamingWorkbookWriter|StreamingWorkbookReader|SpreadsheetRowData|WorkbookReadData|WorksheetReadData|ExcelRichValueKeyType|MathRowNode|MathLatexParser|OmmlXmlCodec|MathAstSerializer|PresentationLayoutAuditReport|PresentationReader|PresentationReadDocument|PresentationReadSlide|PresentationViewKind|PresentationShowType|SlideTransitionKind|ShapeKind|SmartArtXmlCodec|SmartArtLayoutKind|SmartArtNode|ExtendedChartModel|ExtendedChartSeries|ExtendedChartType|OoxmlCustomPropertiesCodec|OoxmlProtectionCrypto|OoxmlThumbnailCodec|PdfAConformanceLevel|PdfRedactionBox|PdfCertificateSignOptions|PdfDocumentSignatureVerificationReport|PdfGraphics|PdfRasterizedPage|PdfRasterizationOptions|PdfRasterImageFormat|PdfImagePixelDiffResult|MarkdownBridgeGoldenSamples|DocumentToMarkdownResult|TextAlignment|WordprocessingDocument|WordprocessingDocumentType|MainDocumentPart|SpreadsheetDocument|SpreadsheetDocumentType|WorkbookPart|WorksheetPart|OpenXmlWriter|Document|Body|Paragraph|Run|Text|Table|TableRow|TableCell|Worksheet|SheetData|Row|Cell|CellValues|CellValue|CellFormula|LicenseType)\b|\b\d+(?:_\d+)*(?:\.\d+)?f?\b)/g;

    const kwSet = new Set(["using", "var", "new", "true", "false", "null", "default", "await", "async", "for", "foreach", "in", "out", "ref", "const", "static", "void", "if", "else", "bool", "byte", "int", "double", "float", "string"]);
    return escaped.replace(tokenRe, (m) => {
      if (m.startsWith("//")) return `<span class="tok-cmt">${m}</span>`;
      if (m.startsWith('"') || m.startsWith('@"')) return `<span class="tok-str">${m}</span>`;
      if (/^\d/.test(m)) return `<span class="tok-num">${m}</span>`;
      if (kwSet.has(m)) return `<span class="tok-kw">${m}</span>`;
      return `<span class="tok-type">${m}</span>`;
    });
  }

  function applyTranslations() {
    document.documentElement.lang = lang === "zh-TW" ? "zh-Hant" : "en";
    document.title = t("pageTitle");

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

    const q = `?lang=${lang}`;
    const links = [
      ["brandHomeLink", `index.html${q}`],
      ["navOverview", `index.html${q}`],
      ["navTutorials", `tutorials.html${q}`],
      ["navBenchmarks", `benchmarks.html${q}`],
      ["navApi", `api.html${q}`],
      ["footerOverview", `index.html${q}`],
      ["footerBenchmarks", `benchmarks.html${q}`],
      ["footerApi", `api.html${q}`]
    ];
    links.forEach(([id, href]) => {
      const el = document.getElementById(id);
      if (el) el.setAttribute("href", href);
    });
  }

  function renderLessons() {
    const tabsEl = document.getElementById("lessonTabs");
    tabsEl.innerHTML = LESSONS.map((l) => {
      const label = lang === "zh-TW" ? l.tabZh : l.tabEn;
      const act = l.id === activeLessonId ? "active" : "";
      return `<button type="button" role="tab" aria-selected="${l.id === activeLessonId}" class="lesson-tab ${act}" data-lesson="${l.id}"><span class="lesson-step-num">${l.step}</span>${escapeHtml(label)}</button>`;
    }).join("");

    tabsEl.querySelectorAll(".lesson-tab").forEach((btn) => {
      btn.addEventListener("click", () => {
        activeLessonId = btn.getAttribute("data-lesson") || LESSONS[0].id;
        renderLessons();
      });
    });

    const cur = LESSONS.find((l) => l.id === activeLessonId) || LESSONS[0];
    document.getElementById("lessonTitle").textContent = lang === "zh-TW" ? cur.titleZh : cur.titleEn;
    document.getElementById("lessonSummary").textContent = lang === "zh-TW" ? cur.summaryZh : cur.summaryEn;
    document.getElementById("lessonPkgs").innerHTML = cur.pkgs
      .map((p) => `<span class="pkg-pill-chip">${escapeHtml(p)}</span>`)
      .join("");

    const extraEl = document.getElementById("lessonExtra");
    if (cur.showPkgTable) {
      extraEl.innerHTML = `
        <div class="pkg-mini-wrap">
          <table class="pkg-mini-table">
            <thead>
              <tr>
                <th>${escapeHtml(t("pkgTbl.pkg"))}</th>
                <th>${escapeHtml(t("pkgTbl.size"))}</th>
                <th>${escapeHtml(t("pkgTbl.role"))}</th>
                <th>${escapeHtml(t("pkgTbl.bootstrap"))}</th>
              </tr>
            </thead>
            <tbody>
              ${PACKAGE_MATRIX.map((r) => `
                <tr>
                  <td><code>${escapeHtml(r.pkg)}</code></td>
                  <td><span class="pkg-tag-sm">${escapeHtml(r.size)}</span></td>
                  <td>${escapeHtml(lang === "zh-TW" ? r.zh : r.en)}</td>
                  <td><code>${escapeHtml(r.entry)}</code></td>
                </tr>`).join("")}
            </tbody>
          </table>
        </div>`;
    } else {
      extraEl.innerHTML = "";
    }

    document.getElementById("lessonCode").innerHTML = highlightCSharp(cur.code);

    const notes = lang === "zh-TW" ? cur.notesZh : cur.notesEn;
    document.getElementById("lessonNotes").innerHTML = notes
      .map((n) => `<div class="note-tile"><strong>${escapeHtml(n.title)}</strong><span>${n.text}</span></div>`)
      .join("");
  }

  function renderMapPills() {
    const host = document.getElementById("mapCategoryPills");
    host.innerHTML = MAP_CATEGORIES.map((c) => {
      const label = lang === "zh-TW" ? c.zh : c.en;
      const act = c.key === activeMapCat ? "active" : "";
      return `<button type="button" class="filter-pill ${act}" data-cat="${c.key}">${escapeHtml(label)}</button>`;
    }).join("");

    host.querySelectorAll(".filter-pill").forEach((btn) => {
      btn.addEventListener("click", () => {
        activeMapCat = btn.getAttribute("data-cat") || "all";
        renderMapPills();
        renderMapTable();
      });
    });
  }

  function renderMapTable() {
    const q = mapQuery.trim().toLowerCase();
    const catMap = Object.fromEntries(MAP_CATEGORIES.map((c) => [c.key, lang === "zh-TW" ? c.zh : c.en]));
    const rows = API_MAPPINGS.filter((r) => {
      if (activeMapCat !== "all" && r.cat !== activeMapCat) return false;
      if (!q) return true;
      const hay = [catMap[r.cat], r.skia, r.morion, r.pkg, r.noteEn, r.noteZh].join(" ").toLowerCase();
      return hay.includes(q);
    });

    document.getElementById("mapCount").textContent = `${rows.length} / ${API_MAPPINGS.length}`;
    const tbody = document.getElementById("mapTableBody");
    const empty = document.getElementById("mapEmpty");

    if (rows.length === 0) {
      tbody.innerHTML = "";
      empty.classList.remove("hidden");
      return;
    }

    empty.classList.add("hidden");
    tbody.innerHTML = rows.map((r) => `
      <tr>
        <td><span class="cat-badge">${escapeHtml(catMap[r.cat] || r.cat)}</span></td>
        <td><code class="skia-type">${escapeHtml(r.skia)}</code></td>
        <td><code class="morion-type">${escapeHtml(r.morion)}</code></td>
        <td><span class="pkg-tag-sm">${escapeHtml(r.pkg)}</span></td>
        <td>${escapeHtml(lang === "zh-TW" ? r.noteZh : r.noteEn)}</td>
      </tr>`).join("");
  }

  function renderRecipes() {
    const tabsEl = document.getElementById("recipeTabs");
    tabsEl.innerHTML = RECIPES.map((r) => {
      const label = lang === "zh-TW" ? r.tabZh : r.tabEn;
      const act = r.id === activeRecipeId ? "active" : "";
      return `<button type="button" role="tab" aria-selected="${r.id === activeRecipeId}" class="recipe-tab ${act}" data-recipe="${r.id}">${escapeHtml(label)}</button>`;
    }).join("");

    tabsEl.querySelectorAll(".recipe-tab").forEach((btn) => {
      btn.addEventListener("click", () => {
        activeRecipeId = btn.getAttribute("data-recipe") || RECIPES[0].id;
        renderRecipes();
      });
    });

    const cur = RECIPES.find((r) => r.id === activeRecipeId) || RECIPES[0];
    document.getElementById("recipeTitle").textContent = lang === "zh-TW" ? cur.titleZh : cur.titleEn;
    document.getElementById("recipeSummary").textContent = lang === "zh-TW" ? cur.summaryZh : cur.summaryEn;
    document.getElementById("recipeBeforeCode").innerHTML = highlightCSharp(cur.before);
    document.getElementById("recipeAfterCode").innerHTML = highlightCSharp(cur.after);
  }

  function renderChecklist() {
    const grid = document.getElementById("checklistGrid");
    grid.innerHTML = CHECKLIST.map((item) => `
      <article class="glass-card check-card">
        <div class="check-head">
          <span class="check-num">${item.num}</span>
          <h3>${escapeHtml(lang === "zh-TW" ? item.titleZh : item.titleEn)}</h3>
        </div>
        <p>${lang === "zh-TW" ? item.descZh : item.descEn}</p>
      </article>`).join("");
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
    renderLessons();
    renderMapPills();
    renderMapTable();
    renderRecipes();
    renderChecklist();
  }

  // Event bindings
  applyTheme(safeGetStorage("morion.theme") || "dark");

  document.getElementById("langToggle").addEventListener("click", () => {
    lang = lang === "zh-TW" ? "en" : "zh-TW";
    safeSetStorage("morion.lang", lang);
    try {
      const url = new URL(window.location.href);
      url.searchParams.set("lang", lang);
      window.history.replaceState({}, "", url.toString());
    } catch { /* ignore opaque file:// origin */ }
    renderAll();
  });

  document.getElementById("themeToggle").addEventListener("click", () => {
    const cur = document.documentElement.getAttribute("data-theme") || "dark";
    applyTheme(cur === "dark" ? "light" : "dark");
  });

  document.getElementById("copyLessonBtn").addEventListener("click", (e) => {
    const cur = LESSONS.find((l) => l.id === activeLessonId) || LESSONS[0];
    copyText(cur.code, e.currentTarget);
  });

  document.getElementById("copyBeforeBtn").addEventListener("click", (e) => {
    const cur = RECIPES.find((r) => r.id === activeRecipeId) || RECIPES[0];
    copyText(cur.before, e.currentTarget);
  });

  document.getElementById("copyAfterBtn").addEventListener("click", (e) => {
    const cur = RECIPES.find((r) => r.id === activeRecipeId) || RECIPES[0];
    copyText(cur.after, e.currentTarget);
  });

  const topMapSearch = document.getElementById("topMapSearch");
  const mapSearch = document.getElementById("mapSearch");
  function syncMapSearch(val) {
    mapQuery = val;
    if (topMapSearch.value !== val) topMapSearch.value = val;
    if (mapSearch.value !== val) mapSearch.value = val;
    renderMapTable();
  }
  topMapSearch.addEventListener("input", (e) => syncMapSearch(e.target.value));
  mapSearch.addEventListener("input", (e) => syncMapSearch(e.target.value));

  renderAll();
})();
