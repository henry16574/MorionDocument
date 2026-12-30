![Morion Document Banner](https://raw.githubusercontent.com/henry16574/MorionDocument/main/docs/assets/morion_document_banner.png)

**English** | [繁體中文](https://github.com/henry16574/MorionDocument/blob/main/README.zh-TW.md) | [Changelog](https://github.com/henry16574/MorionDocument/blob/main/CHANGELOG.md) | [Benchmarks (Markdown)](https://github.com/henry16574/MorionDocument/blob/main/BENCHMARKS.md) | [Documentation Website](https://henry16574.github.io/MorionDocument/) | [Tutorials & Migration](https://henry16574.github.io/MorionDocument/tutorials.html) | [Interactive Benchmarks](https://henry16574.github.io/MorionDocument/benchmarks.html) | [API Reference](https://henry16574.github.io/MorionDocument/api.html) | [OOXML SDK Coverage Audit](https://github.com/henry16574/MorionDocument/blob/main/docs/ooxml-sdk-coverage-audit.md)

![Version 1.1.0](https://flat.badgen.net/badge/version/1.1.0/10B981) ![.NET 10](https://flat.badgen.net/badge/.NET/10.0/512BD4) ![NativeAOT](https://flat.badgen.net/badge/NativeAOT/ready/059669) ![Zero Unsafe](https://flat.badgen.net/badge/unsafe/0%20blocks/2DD4BF) ![Core Zero External Deps](https://flat.badgen.net/badge/zero%20external%20deps/9%2F10%20pkgs/16A34A) ![Tests 2,279 Passed](https://flat.badgen.net/badge/tests/2%2C279%20passed/34D399) [![License MITNC-1.0](https://flat.badgen.net/badge/license/MITNC-1.0/047857)](https://github.com/henry16574/MorionDocument/blob/main/LICENSE) ![Built with Gemini Neon](https://img.shields.io/badge/Built%20with-Gemini%20Neon-8E75B2?style=flat-square&logo=googlegemini&logoColor=white) [![Support .Morion. ❤️](https://img.shields.io/badge/Support%20.Morion.%20%E2%9D%A4%EF%B8%8F-FF5E5B?style=flat-square&logo=ko-fi&logoColor=white)](https://ko-fi.com/morionl)

# Morion Document

**Morion Document** (`Morion.Document` NuGet ecosystem) is a standalone, zero-unsafe, pure **.NET 10 NativeAOT** Office Open XML (`.docx`, `.dotx`, `.xml`, `.xlsx`, `.xltx`, `.pptx`, `.potx`, `.ppsx`, `.sldx`, `.thmx`), ISO PDF 1.7 / 2.0, and CommonMark / GFM / Mermaid document engine structured as a **10-package modular architecture** (**`9 / 10` packages have `0` external NuGet dependencies**, including `Morion.Document.Markdown.Core` and `Morion.Document.Markdown`), paired with a swappable zero-Skia `Morion.Graphics` rasterization bridge (`Morion.Document.Graphics`, refs `Pdf` only).

Built with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<IsAotCompatible>true</IsAotCompatible>`, `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, and `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>` across all 10 distributable libraries — 100% pure managed C#, zero native runtime binaries required.

> **Note:** **Verified on Windows (`win-x64`, `.NET 10.0.16`); core libraries target portable `net10.0` BCL with zero native OS dependencies.** Raster pixel decoding/encoding, resizing, artistic image effects, and PDF page rasterization are cleanly isolated in `Morion.Document.Graphics` (defaulting to `Morion.Graphics 1.1.1`, auto-registered at compile time via `Morion.Graphics.SourceGen` + non-overwriting `RegisterIfUnset()`; opt out via `<MorionAutoRegister>false</MorionAutoRegister>`, or swap anytime via `MorionDocumentGraphicsBootstrap.Register(...)`). Calling raster operations without `Morion.Document.Graphics` or a custom `DocumentGraphicsRegistry` provider throws `NotSupportedException`.

---

## Release Highlights (`v1.1.0`)

`v1.1.0` is a backward-compatible maintenance, memory-efficiency, security, and correctness release across all **10 modular NuGet packages** (preserving all `Morion.Document.*` namespaces; full details in **[CHANGELOG.md](https://github.com/henry16574/MorionDocument/blob/main/CHANGELOG.md)** and **[OOXML SDK 3.5.1 Coverage Audit](https://github.com/henry16574/MorionDocument/blob/main/docs/ooxml-sdk-coverage-audit.md)**):

- **Memory Optimization, `Morion.Graphics 1.1.1` Sync & 3-Cycle Deep Audit**: Cuts PDF allocations up to **-82.3%** (`Pdf_Report_500Rows` `12.57 MB → 2.23 MB`, `Pdf_Invoice_1Page` `814.9 KB → 228.1 KB`), switches `GraphicsRenderWorkspacePool` to a bounded `Lock`-protected pool with `PdfGraphics.ReleasePooledWorkspaces()`, upgrades to **`Morion.Graphics 1.1.1`** (default `PackageReference` + opt-in `-p:UseLocalMorionGraphics=true`), and resolves **`350+` confirmed hidden defects** across 3 rotated-eyes audit cycles (`2,279 / 2,279` tests passing).

- **Full Offline Non-Macro OOXML SDK 3.5.1 Parity**: PresentationML hits **`16 / 16` (`100.0%`)** PPT-specific `OpenXmlPart`s Write & Read (`0` stubs) with `PresentationReader` (`MorionDocument.ReadPresentation`); WordprocessingML reaches `41 / 58` W / `38 / 58` R (**`92.2%` `w:*` R/W parity**); SpreadsheetML reaches `53 / 83` W / `46 / 83` R (**`85.9%` `x:*` R/W parity**) with `7+1` `RdRichValue*` parts; SmartArt (`dgm:*`/`dsp:*`) and Extended Charts (`cx:*` + 3D/Surface/OfPie/PivotCharts) are wired across Word, Excel, and PowerPoint alongside `OoxmlCustomPropertiesCodec`, `OoxmlProtectionCrypto`, `OoxmlThumbnailCodec`, lossless `TemplatePackage`, and **`0` `OpenXmlValidator` errors** (`Office2021`/`Microsoft365`).
- **525-Function Excel 365 AST Engine & Forward-Only Streaming**: Offline evaluation across 12 categories (`LAMBDA`, `LET`, `MAP`, `REDUCE`, `SCAN`, `XLOOKUP`, `FILTER`, `SORTBY`, `UNIQUE`, `GROUPBY`, `PIVOTBY`), `_xlfn.`/`_xlws.`/`_xlpm.` + `xl/metadata.xml` (`XLDAPR` & `XLRICHVALUE`) compatibility, zero-ZIP cross-sheet evaluation, and `50,000+`-row `StreamingWorkbookWriter` / `StreamingWorkbookReader`.
- **Composable PDF 1.7 / 2.0 Engine & Enterprise Compliance**: QuestPDF-style `Compose` layout, pure-managed HTML5 + CSS3 → PDF, TTF/OTF CFF font subsetting + `GSUB`/`GPOS`/BiDi shaping, PDF/A (`1b`–`4e`), PDF/UA-1/2, Factur-X, Annex F linearization, pure-BCL X.509/CMS PAdES (`B-B`..`B-LTA`), physical content-stripping `ApplyPdfRedactions`, pluggable `IPdfOcrEngine` (`3 Tr`), XXE-safe XFA flatten, bidirectional PDF ⇄ OOXML, and `MorionDocument.ConvertToCSharp`.
- **Modular 10-Package Split & Zero-External-Dep Markdown Core**: Dedicated standalone facades (`MorionWord`, `MorionPresentation`, `MorionSpreadsheet`, `MorionPdf`, `MorionMarkdown`) keep **Pure PDF** (`Core` + `Pdf`) in **`1.90 MB`** (`1,947.5 KB`, zero OOXML), single-format OOXML in **`1.68 MB`** (Word) / **`2.00 MB`** (PPT) / **`2.72 MB`** (Excel), and **`Morion.Document.Markdown.Core`** in **`574.0 KB`** (`0` deps, CommonMark + GFM + 13-family Mermaid SVG). `Morion.Document.Graphics` (`75.0 KB`, refs `Pdf` only + `Morion.Graphics 1.1.1`) adds `PdfGraphics` and pixel-diff heatmaps; `Morion.Document.Markdown` (`339.5 KB`, **`0` external deps**) bridges Markdown/LaTeX/Mermaid ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C#.

---

## NuGet Packages (`v1.1.0`)

All 10 distributable libraries share version **`1.1.0`** under the **MIT + NO CLAUDE License (`MITNC-1.0`)** and preserve all existing `Morion.Document.*` namespaces (**`9 / 10` packages have zero external NuGet dependencies**).

| # | Package | Direct Dependencies | `.cs` | DLL Size | Description | Install (`v1.1.0`) |
| :---: | :--- | :--- | ---: | ---: | :--- | :--- |
| 1 | **`Morion.Document.Core`** | *None* (`0` external) | `25` | `352.0 KB` | Pure-BCL shared primitives, colors, metadata, enums, image contracts, chart/theme/math AST & C# helpers | `dotnet add package Morion.Document.Core --version 1.1.0` |
| 2 | **`Morion.Document.OoxmlCommon`** | `Core` | `51` | `472.5 KB` | OPC ZIP/Flat-OPC, XML security, validator, inspector, DrawingML media, shared charts, SmartArt, OMML & themes | `dotnet add package Morion.Document.OoxmlCommon --version 1.1.0` |
| 3 | **`Morion.Document.Wordprocessing`** | `Core`, `OoxmlCommon` | `63` | `898.5 KB` | Standalone `MorionWord` facade: `.docx`/`.dotx`/Flat-OPC creation, reading, templates, merger, Track Changes & converters | `dotnet add package Morion.Document.Wordprocessing --version 1.1.0` |
| 4 | **`Morion.Document.Presentation`** | `Core`, `OoxmlCommon` | `64` | `1,218.5 KB` | Standalone `MorionPresentation` facade: `.pptx`/`.potx`/`.ppsx`/`.sldx` (`16/16` PPT parts), `PresentationReader`, audit & converters | `dotnet add package Morion.Document.Presentation --version 1.1.0` |
| 5 | **`Morion.Document.Spreadsheet`** | `Core`, `OoxmlCommon` | `130` | `1,964.5 KB` | Standalone `MorionSpreadsheet` facade: `.xlsx`/`.xltx`, 525-fn Excel 365 AST evaluator, forward-only streaming & converters | `dotnet add package Morion.Document.Spreadsheet --version 1.1.0` |
| 6 | **`Morion.Document.Pdf`** | **`Core` only** *(zero OOXML)* | `129` | `1,595.5 KB` | Standalone `MorionPdf` facade: PDF 1.7/2.0 `Compose`, HTML5→PDF, CFF/TTF shaping, PDF/A, PDF/UA, PAdES, redaction & XFA | `dotnet add package Morion.Document.Pdf --version 1.1.0` |
| 7 | **`Morion.Document`** *(umbrella)* | All 6 packages above | `39` | `277.0 KB` | Unified `MorionDocument` façade, OOXML ⇄ PDF, HTML5/C# exporters & `PdfWordTableExtensions` bridge | `dotnet add package Morion.Document --version 1.1.0` |
| 8 | **`Morion.Document.Graphics`** | **`Pdf` only** + `Morion.Graphics` | `10` | `75.0 KB` | Zero-Skia swappable imaging codec/effects, SVG & PDF rasterizer (`PdfGraphics`) + pixel-diff heatmaps | `dotnet add package Morion.Document.Graphics --version 1.1.0` |
| 9 | **`Morion.Document.Markdown.Core`** | *None* (`0` external) | `34` | `574.0 KB` | Standalone `MorionMarkdown` facade: CommonMark 0.31, GFM, 13-family Mermaid SVG, inline color-code pills & XSS-safe HTML5 | `dotnet add package Morion.Document.Markdown.Core --version 1.1.0` |
| 10 | **`Morion.Document.Markdown`** | `Morion.Document`, `Markdown.Core` | `21` | `339.5 KB` | Bidirectional bridge (`0` external deps): CommonMark / GFM / LaTeX / 13-family Mermaid SVG ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C# | `dotnet add package Morion.Document.Markdown --version 1.1.0` |

> **Total Release DLL footprint (all 10 packages):** **7.58 MB** (`7,767.0 KB` / `7,953,408 bytes`, `566` `.cs` files, `34` namespaces, `988` public types, `9,444` public members). Standalone footprints: **Pure PDF** (`Core`+`Pdf`) `1,947.5 KB` (~`1.90 MB`), **Word** `1,723.0 KB` (~`1.68 MB`), **PPT** `2,043.0 KB` (~`2.00 MB`), **Excel** `2,789.0 KB` (~`2.72 MB`), **Markdown.Core** `574.0 KB` (~`0.56 MB`). C# 14 `extension(...)` compatibility bridges (`OoxmlTheme`, `OoxmlPackageInspector`, `PdfWordTableExtensions`) preserve 100% source compatibility without upward coupling.

---

## Architecture & Core Capabilities

- **Word Authoring, Templates & Revisions (`Morion.Document.Word`, `Templates`)**: Fluent `.docx` / `.dotx` / Flat OPC `.xml` creation (`WordDocumentBuilder`), styled tables (`WordTablePreset`), dual-mode TOC (`IndexOnly` / `StaticContent`), 4-way writing direction (vertical / RTL), headers/footers, text/image watermarks, ECMA-376 OMML math equations, 8 kinds of `w:sdt` content controls + `CustomXmlPart`, modern threaded comments (`w15`/`w16cex`/`people`), `WordFontObfuscator` (`FontPart`), `GlossaryDocumentPart`, `DocumentTasksPart`, `WebSettingsPart`, `StylesWithEffectsPart`, `MailMergeRecipientDataPart`, `w:altChunk`, bibliography `b:Sources`, zero-reflection Mustache data binding (`TemplateDataModel` + `WordTemplateEditor`), relationship-safe `WordDocumentMerger`, and native OOXML Track Changes (`w:ins` / `w:del` / 7 `*PrChange` / `MoveFrom` / `MoveTo`).
- **Excel 365 525-Function Engine & Streaming (`Morion.Document.Spreadsheet`)**: Fluent workbooks (`WorkbookBuilder`) with automatic cached `<v>` evaluation on save, `_xlfn.`/`xl/metadata.xml` (`XLDAPR` + `XLRICHVALUE`) compatibility, `7+1` `RdRichValue*` rich data type parts, `x14:sparklineGroups`, Slicers, Timelines, advanced PivotTables & PivotCharts (`c:pivotSource`), `ChartsheetPart`, conditional formatting `<dxfs>`, enterprise A1 notation & formula reference rewriter (`A1CellAddress`, `A1Range`, `A1FormulaReferenceRewriter`), autofill, low-memory forward-only streaming for 50,000+ rows (`StreamingWorkbookWriter` / `StreamingWorkbookReader`), zero-ZIP in-memory cross-sheet evaluation (`SpreadsheetFormulaEvaluator.EvaluateAllFormulas`), and a 525-function Excel 365 AST parser & 12-category catalog (`SpreadsheetFormulaParser` / `SpreadsheetFormulaCatalog`, including `LAMBDA`, `LET`, `MAP`, `REDUCE`, `SCAN`, `XLOOKUP`, `FILTER`, `SORTBY`, `UNIQUE`, `GROUPBY`, `PIVOTBY`).
- **PowerPoint Decks, Shared Charts V3, SmartArt & Math (`Presentation`, `Charts`, `Diagrams`, `Equations`)**: Semantic slide specs (Bento Cards, KPI, Timeline, Two-Column, Chart Sidebar), structured `PresentationReader` (`MorionDocument.ReadPresentation`) covering `16/16` PPT-specific parts (`0` stubs, incl. `SlideSyncDataPart`, `p:photoAlbum`, `p:tagLst`, `p188` comments, `HandoutMasterPart`, `TableStylesPart`), all `187` `prstGeom` + `a:custGeom`, `p14`/`p15`/`p159:morph` transitions & `p:timing`, recursive `<p:grpSp>` grouped shapes, `<a:schemeClr>` & `.thmx` DrawingML theme binding, `.sldx` single-slide codec, 3D/Surface/OfPie/PivotCharts + `ExtendedChartPart` (`cx:*`) + embedded `.xlsx` data, 5-part SmartArt (`dgm:*`/`dsp:*`) across Word/Excel/PPT (`SmartArtXmlCodec`), bidirectional LaTeX ⇄ Math AST ⇄ ECMA-376 OMML (`MathLatexParser`, `OmmlXmlCodec`, `<m:oMath>` & `<a14:m>`), lossless `TemplatePackage`, `OoxmlCustomPropertiesCodec`, SHA-512 `OoxmlProtectionCrypto`, `OoxmlThumbnailCodec`, and deterministic WCAG 2.1 contrast auditing (`AuditPresentationLayout`).
- **PDF 1.7 / 2.0 Layout & Enterprise Compliance (`Morion.Document.Pdf`)**: QuestPDF-style composable layout (`Compose`, `Column`, `Row`, `Grid`, `LayoutTable`, `MultiColumn`, `Layers`, `Inlined`, `Decoration`, `Canvas`, `QrCode`, `Barcode`, vector `Svg` w/ gradients & drop-shadow filters, `OptionalLayer` OCG), pure-managed HTML5 + CSS3 → PDF (`ConvertHtmlToPdf`), TTF & OTF CFF font subsetting with `GSUB`/`GPOS`/BiDi shaping, full PDF/A (`1b`–`4e`) & PDF/UA-1/2 generation + `AuditPdfConformance`, Factur-X / ZUGFeRD, ISO 32000-1 Annex F linearization, per-page SVG export, lossless text patches, physical content-stripping redaction (`ApplyPdfRedactions`), pure-BCL X.509/CMS RSA & ECDSA signing + cryptographic verification (`SignPdfWithCertificate`, `VerifyPdfSignatures`, LTV `/DSS`, `/VRI`, `/DocTimeStamp`), pluggable `IPdfOcrEngine` `3 Tr` searchable PDF, XXE-safe XFA inspect/fill/flatten, and bidirectional PDF ⇄ DOCX / PPTX / XLSX conversion.
- **Zero-Skia Rasterization & Bidirectional Markdown Bridges (`Morion.Document.Graphics`, `Morion.Document.Markdown`, `Export`)**: Swappable zero-Skia imaging codecs, artistic blend/tone effects, PDF page rasterization (`PdfGraphics.ToPngAsync`, `RasterizePagesAsync`), and red/green visual regression heatmaps (`ComparePagesAsync`) powered by `Morion.Graphics 1.1.1`; bidirectional CommonMark / GFM / LaTeX / 13-family Mermaid SVG ⇄ PDF / DOCX / PPTX / XLSX / HTML5 / C# (`MorionMarkdownDocument`); and reverse compilation of existing OOXML & PDF documents into compilable Fluent C# classes (`MorionDocument.ConvertToCSharp`).

### Advanced OOXML Public API Map (Builder / Reader / Editor)

| Package | Builder / Codec APIs | Reader APIs | Editor APIs |
| :--- | :--- | :--- | :--- |
| **Shared** (`OoxmlCommon` + `Core`) | `DocumentMetadata` / `OoxmlCustomPropertiesCodec`, `OoxmlProtectionCrypto`, `OoxmlThumbnailCodec`, `ChartBuilder` (`With3DView`, `WithOfPieSplitPosition`, `WithPivotSource`, `AddUserShape`, `WithDefaultStyleParts`, `AddSecondarySeries`), `ExtendedChartXmlWriter`, `ChartStyleXmlWriter`, `SmartArtXmlCodec.BuildParts`, `OmmlXmlCodec` | `OoxmlChartReader.ReadUserShapes`, `ExtendedChartXmlReader`, `SmartArtXmlCodec` (`ReadDiagram`, `ReadNodes`, `ExtractPlainTextLines`) | `SmartArtXmlCodec.UpdateNodeText` |
| **Word** (`Wordprocessing`) | `AddContentControl`, `AddCustomXmlPart`, `AddLegacyFormField`, `AddThreadedComment`, `AddCommentReply`, `AddPerson`, `AddEmbeddedFont` / `WordFontObfuscator`, `AddGlossaryEntry`, `AddDocumentTask`, `WithWebSettings`, `WithStylesWithEffects`, `WithSectionPrinterSettings`, `WithCoverPageProperties`, `AddAltChunkHtml`, `AddBibliographySource`, `WithMailMerge` / `AddMailMergeRecipient`, `AddDrawingShape`, `AddDrawingShapeGroup`, `AddSmartArt`, `AddExtendedChart`, `WithDocumentProtection`, `WithWriteProtection`, `BeginEditableRange` | `WordReadDocument` (`ContentControls`, `CustomXmlParts`, `LegacyFormFields`, `ThreadedComments`, `People`, `EmbeddedFonts`, `GlossaryEntries`, `Tasks`, `WebSettings`, `CoverPageProperties`, `AltChunks`, `BibliographySources`, `MailMerge`, `Shapes`, `SmartArtDiagrams`, `ExtendedCharts`, `DocumentSettings`) | `WordTemplateEditor` (`SetContentControlValue`, `SetContentControlChecked`, `AddCommentReply`, `ResolveComment`, `UpdateSmartArtNodeText`) |
| **Excel** (`Spreadsheet`) | `WithRichData`, `AddSparklineGroup`, `AddSlicer`, `AddTimeline`, `AddPivotTable`, `AddPivotChart`, `AddChartSheet`, `AddExtendedChart`, `AddSmartArt`, `AddThreadedComment`, `AddExternalLink`, `AddConnection`, `AddQueryTable`, `WithXmlMappings`, `AddSingleCellTableEntry`, `AddNamedSheetView`, `WithSortMap`, `WithPrinterSettings`, `AddOleObject`, `AddScenario`, `AddCustomSheetView`, `WithDataConsolidate`, `WithPhoneticProperties`, `AddCellWatch`, `AddIgnoredError`, `AddExtendedConditionalFormatting`, `AddExtendedDataValidation`, `AddShape`, `AddShapeGroup` | `WorkbookReadData` / `WorksheetReadData` (`RichData`, `DynamicArrayCells`, `SparklineGroups`, `Slicers`, `Timelines`, `PivotTables`, `ChartSheets`, `ExtendedCharts`, `SmartArtDiagrams`, `ThreadedComments`, `ExternalLinks`, `Connections`, `QueryTables`, `XmlMaps`, `NamedSheetViews`, `Scenarios`, `CustomSheetViews`, `CellWatches`, `IgnoredErrors`, `Shapes`, `OleObjects`) | `WorkbookTemplateEditor` (`SetRichValue`, `AddSparklineGroup`, `AddThreadedComment`, `ResolveThreadedComment`, `AddExtendedChart`, `AddSmartArt`, `UpdateSmartArtNodeText`) |
| **PowerPoint** (`Presentation`) | `WithHandoutMaster`, `WithShowProperties`, `WithViewProperties`, `AddComment`, `AddModernComment`, `AddTag`, `WithSlideSyncData`, `AddGroup`, `AddShape`, `AddConnector`, `WithTransition`, `AddAnimation`, `AddMotionPathAnimation`, `AddAudio`, `AddVideo`, `AddSection`, `AddCustomShow`, `WithPhotoAlbum`, `WithKinsoku`, `WithWriteProtectionPassword`, `WithThemeOverride`, `AddEmbeddedFont`, `AddOleObject`, `AddSmartArt`, `AddExtendedChart` | `PresentationReader.Read` → `PresentationReadDocument` / `PresentationReadSlide` (`HandoutMaster`, `ShowProperties`, `ViewProperties`, `Comments`, `Tags`, `SlideSyncData`, `Groups`, `Shapes`, `Connectors`, `Transition`, `Animations`, `MediaItems`, `Sections`, `CustomShows`, `PhotoAlbum`, `ThemeOverride`, `EmbeddedFonts`, `OleObjects`, `SmartArtDiagrams`, `ExtendedCharts`) | `PresentationTemplateEditor` (`AddModernComment`, `AddSlideTag`, `SetSlideSyncData`, `SetViewProperties`, `SetThemeOverride`, `UpdateSmartArtNodeText`) |

> **Lossless Pass-Through Note:** Niche parts without a dedicated `TemplateEditor` mutator (`GlossaryDocumentPart`, `DocumentTasksPart`, `WebSettingsPart`, `MailMerge`, `Bibliography`, `Slicer`, `Timeline`, `XmlMaps`, `QueryTable`, `ChartSheet`, `PhotoAlbum`, `CustomShow`, `HandoutMaster`) provide **Builder + Reader** APIs and are preserved losslessly byte-for-byte via `TemplatePackage` when editing other parts of an existing file.

---

## Verification Status & Security Policy

| Suite / Environment | Status |
| :--- | :--- |
| **`Morion.Document.Tests`** | Verified on Windows `win-x64` Release (`0` warnings; `1,459` passed, `0` failed, `0` skipped; `0` `OpenXmlValidator` errors across `Office2021` / `Microsoft365`). |
| **`Morion.Document.Graphics.Tests`** | Verified on Windows `win-x64` Release (`0` warnings; `98` passed, `0` failed, `0` skipped; zero-Skia raster, pixel-diff & 4-tier Cross-ISA fallback matrix). |
| **`Morion.Document.Markdown.Tests`** | Verified on Windows `win-x64` Release (`0` warnings; `90` passed, `0` failed, `0` skipped; forward & reverse Markdown/Mermaid/LaTeX tests). |
| **`Morion.Document.Markdown.Core.Tests`** | Verified on Windows `win-x64` Release (`0` warnings; `168` passed, `0` failed, `0` skipped; standalone 0-dep isolation + 13 Mermaid families + `PublishAot=true` smoke `2.49 MB`). |
| **`Morion.Document.Pdf.StandaloneTests`** | Verified on Windows `win-x64` Release (`0` warnings; `163` passed, `0` failed, `0` skipped; zero OOXML/umbrella isolation + `PublishAot=true` smoke verified). |
| **`Morion.Document.Spreadsheet.StandaloneTests`** | Verified on Windows `win-x64` Release (`0` warnings; `72` passed, `0` failed, `0` skipped; zero PDF/Word/PPT/umbrella isolation + `PublishAot=true` smoke verified). |
| **`Morion.Document.Wordprocessing.StandaloneTests`** | Verified on Windows `win-x64` Release (`0` warnings; `57` passed, `0` failed, `0` skipped; zero PDF/PPT/Excel/umbrella isolation + `PublishAot=true` smoke verified). |
| **`Morion.Document.Presentation.StandaloneTests`** | Verified on Windows `win-x64` Release (`0` warnings; `167` passed, `0` failed, `0` skipped; zero PDF/Word/Excel/umbrella isolation + `PublishAot=true` smoke verified). |
| **`Morion.Document.Graphics.StandaloneTests`** | Verified on Windows `win-x64` Release (`0` warnings; `5` passed, `0` failed, `0` skipped; `Pdf`-only SourceGen auto-registration isolation). |
| **Total Solution Test Suites (`9`)** | **`2,279 / 2,279` passed** (`0` warnings, `0` failed, `0` skipped) with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<IsAotCompatible>true</IsAotCompatible>`, and `<AllowUnsafeBlocks>false</AllowUnsafeBlocks>`. |
| **Cross-Platform Portability** | All 10 distributable libraries target portable `net10.0` BCL with zero native binaries or OS-specific P/Invokes. |

> **Security Policy:** All 11 macro-enabled and legacy binary formats (`.docm`, `.dotm`, `.xlsm`, `.xltm`, `.xlam`, `.pptm`, `.potm`, `.ppam`, `.ppsm`, `.sldm`, `.xlsb`) and any archive containing `vbaProject.bin` / `vbaData.xml` are strictly rejected (`NotSupportedException`), and every XML/SVG/XFA parser enforces `DtdProcessing.Prohibit` with `XmlResolver = null`.

---

## Latest Benchmark Highlights (`2026-12-30`)

Measured on **AMD Ryzen 7 9800X3D** (8C/16T, 4.70 GHz, Windows 11, `.NET 10.0.16` X64 RyuJIT `x86-64-v4`, `BenchmarkDotNet v0.15.8`, `WarmupCount=3`, `IterationCount=5`, `[MemoryDiagnoser]` + `[ThreadingDiagnoser]`, `Median P50` + `P95`) against **`DocumentFormat.OpenXml 3.5.1`**, **`QuestPDF 2026.9.2`**, **`UglyToad.PdfPig 1.7.0`**, **`SkiaSharp 4.156.0`** CPU, and **`Markdig 0.40.0`**. Full methodology, parity checks, and raw tables are available in **[BENCHMARKS.md](https://github.com/henry16574/MorionDocument/blob/main/BENCHMARKS.md)** and **[Interactive Benchmarks](https://henry16574.github.io/MorionDocument/benchmarks.html)**.

- **Overall Speed Across All 7 Domains (`37` head-to-head scenarios / `86` BDN methods)**: Faster or at parity on **`35 / 37`** compared scenarios — **`5.12×` overall geometric mean speedup** with **`63%` lower managed allocations (`Alloc Ratio` GeoMean = `0.37×`)** (peaking at **`52.22×`** `Pdf_Read_1Page_Invoice`, **`27.25×`** `Pdf_Dashboard_12Cards`, **`22.87×`** `Word_Create_Large_200Rows`, **`20.49×`** `Pdf_Read_100Rows_Report`, **`11.79×`** `PdfRasterize_Dashboard_300Dpi_Rgba32`), steady-state `Lock Contentions = 0.0000`, and **`0` native DLLs**.
- **Composable PDF 1.7/2.0 & Zero-Skia PDF Rasterization**: `Morion.Document` PDF sweeps **`8 / 8` scenarios** (**`13.01×` GeoMean**, **`0.34×` alloc**: `Read 1p` **`52.22×`** [`0.02×` alloc], `12-card Dashboard` **`27.25×`** [`82.11 μs` vs `2.24 ms`, **`0.50×` alloc**], `Read 100r` **`20.49×`** [`0.06×` alloc], `Invoice 1p` **`11.20×`** [**`0.87×` alloc**], `Report 100r/500r` **`7.19×`/`7.17×`** [`1.02×`/`1.18×` alloc], `CJK Font` **`5.86×`**). `Morion.Document.Graphics` sweeps **`5 / 5` scenarios** vs `SkiaSharp 4.156` CPU (**`4.46×` GeoMean**, `0.59×` alloc: `300 DPI RGBA32` **`11.79×`**, `150 DPI PNG` **`6.37×`** [`11.137 ms` vs `70.967 ms`], `96 DPI PNG` **`4.49×`**, `PixelDiff` **`3.35×`** [`0.04×` alloc]).
- **OOXML, Multi-Core Throughput (`--batch-throughput`) & Fidelity (`--fidelity`)**: Word **`6.67×` GeoMean** (`6/6`, **`0.44×` alloc**); Excel **`4.99×` GeoMean** (`6/6`, **`87%` less memory** [`0.13×` Alloc Ratio; `10k StreamWrite` **`6.11×`** at **`0.04×` alloc**]); PowerPoint **`3.78×` GeoMean** (`4/4`, **`0.31×` alloc**); Math & OMML **`3.36×` GeoMean** (`2/2`, **`0.20×` alloc**); Markdown **`1.85×` GeoMean** (`0.87×` alloc; `MD→PDF` **`6.66×`**, `PDF→MD` **`4.57×`**); 16-core batch throughput reaches **`11,068.7 ops/s`** PDF Invoice (**`90.5 MB`**, less than QuestPDF's `102.2 MB`, `GC 1/0/0`), **`23,453.3 ops/s`** Word Report (`GC 0/0/0`), **`5,970.0 ops/s`** Excel 1k Stream (`15.7×` less RAM, `GC 0/0/0`), **`38,012.7 ops/s`** 525-Formula, **`675.4 pages/s`** 150 DPI PDF Raster, and **`128,422.5 ops/s`** Markdown→HTML5 (`1.39×` vs Markdig 1T); **`24 / 24 PASS`** fidelity & standards gates (**`57 / 57` official vectors**).

![Morion Document v1.1.0 3-Panel Speedup Bar Chart Across All 7 Domains](https://raw.githubusercontent.com/henry16574/MorionDocument/main/docs/assets/benchmark_speedup_en.svg)

#### Per-Domain Geometric Mean Speedup & Memory Efficiency Breakdown (Full Tables in [BENCHMARKS.md](https://github.com/henry16574/MorionDocument/blob/main/BENCHMARKS.md))

| Domain Category (`n` compared) | Morion GeoMean Speedup | Speedup Range | Faster / Parity | GeoMean `Alloc Ratio` | Representative Workloads & Baselines |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **PDF 1.7 / 2.0 Engine** (`8`) | **`13.01×`** | `5.86–52.22×` | `8/8` | **`0.34×`** | vs `QuestPDF` / `PdfPig`: `Read 1p` (**`52.22×`**, `154.73 μs`, **`0.02×` alloc**), `Dashboard` (**`27.25×`**, `82.11 μs`, **`0.50×` alloc**), `Read 100r` (**`20.49×`**, `0.06×` alloc), `Invoice 1p` (**`11.20×`**, **`0.87×` alloc**), `Report 500r` (**`7.17×`**, `1.18×` alloc) |
| **Word (.docx) Engine** (`6`) | **`6.67×`** | `2.94–22.87×` | `6/6` | **`0.44×`** | vs `Open XML SDK`: `Create 200r` (**`22.87×`**, `73.23 μs`, **`0.05×` alloc**), `Create 20r` (**`9.73×`**, **`0.11×` alloc**), `Read 20r` (**`5.74×`**, `1.02×` alloc), `Read 200r` (**`2.94×`**, `1.08×` alloc, `0` Gen2 GC) |
| **Excel & 525-Formula** (`6`) | **`4.99×`** | `2.77–7.97×` | `6/6` | **`0.13×`** | vs `Open XML SDK`: `Create 500r` (**`7.97×`**, **`0.05×` alloc**), `Create 100r` (**`6.13×`**, **`0.11×` alloc**), `StreamWrite 10k` (**`6.11×`**, **`0.04×` alloc**), `Read 500r` (**`4.04×`**); 525-fn 50 cells **`26.03 μs`** |
| **Graphics Raster & Diff** (`5`) | **`4.46×`** | `1.57–11.79×` | `5/5` | **`0.59×`** | vs `SkiaSharp 4.x` CPU: `300 DPI RGBA32` (**`11.79×`**, `3.225 ms`), `150 DPI PNG` (**`6.37×`**, `11.137 ms`), `96 DPI PNG` (**`4.49×`**), `PixelDiff` (**`3.35×`**, **`0.04×` alloc**) |
| **PowerPoint (.pptx)** (`4`) | **`3.78×`** | `3.19–4.54×` | `4/4` | **`0.31×`** | vs `Open XML SDK`: `Create 30s` (**`4.54×`**, **`0.12×` alloc**), `Read 10 Slides` (**`4.14×`**, `0.75×` alloc), `Read 30s` (**`3.40×`**), `Create 10s` (**`3.19×`**, **`0.15×` alloc**) |
| **Math & OMML Equations** (`2`) | **`3.36×`** | `1.03–10.95×` | `2/2` | **`0.20×`** | vs `OpenXml.Math`: `OMML→LaTeX 12 Presets` (**`10.95×`**, `16.486 μs`, **`0.12×` alloc**); single-pass `LaTeX→OMML` (**`1.03×`**, `9.344 μs`, **`0.34×` alloc**); standalone PDF Vector Math `172.5 μs` |
| **Bidirectional Markdown** (`6`) | **`1.85×`** | `0.29–6.66×` | `4/6` | **`0.87×`** | vs `Markdig` / `QuestPDF` / `OpenXml` / `PdfPig`: `MD→PDF` (**`6.66×`**), `PDF→MD` (**`4.57×`**, `2.86 ms`, **`0.19×` alloc**), `DOCX→MD` (**`3.04×`**), `12-Sec GFM→HTML5` (**`2.06×`**) |
| **Overall Compared (`37`)** | **`5.12×`** | — | **`35/37`** | **`0.37×`** | `6` suites · `44` total scenarios · `86` BenchmarkDotNet measurements |

---

## Quick Start

### Standalone Single-Package Quick Start (No Umbrella Required)

```csharp
// Pure PDF only (dotnet add package Morion.Document.Pdf --version 1.1.0, ~1.90 MB, zero OOXML)
using Morion.Document.Pdf;

byte[] purePdf = MorionPdf.Create()
    .WithMetadata(m => m.Title("Standalone Invoice").Author("Morion"))
    .Compose(body => body.Column(col =>
    {
        col.Item().Text("Pure PDF — Zero OOXML", t => t.Bold().FontSize(16));
        col.Item().FlowTable(t => t
            .AddHeaderRow("Metric", "Value")
            .AddRow("Footprint", "~1.90 MB"));
    }, spacingPt: 10))
    .ToBytes();
PdfConformanceAuditReport pdfAudit = MorionPdf.AuditConformance(purePdf, PdfConformanceProfile.PdfA3a);

// Word only (dotnet add package Morion.Document.Wordprocessing --version 1.1.0, ~1.68 MB)
using Morion.Document.Word;

byte[] pureDocx = MorionWord.Create()
    .WithTheme("FluentLight")
    .AddTitle("Standalone Word Brief")
    .AddParagraph("Zero PDF, Excel, or PowerPoint assemblies loaded.")
    .ToBytes();
```

### 1. Word (`.docx`) Authoring, Zero-Reflection Templates & Native Track Changes

```csharp
using Morion.Document;
using Morion.Document.Templates;
using Morion.Document.Word;

byte[] templateDocx = MorionDocument.CreateWord()
    .WithMetadata(m => m.Title("Quarterly Architecture Brief").Author("Morion"))
    .WithTheme("FluentLight")
    .AddTitle("Quarterly Architecture Brief — {{Customer}}")
    .AddParagraph("Pure .NET 10 NativeAOT OOXML engine with zero external dependencies.")
    .AddTable(t => t
        .Style(WordTablePreset.FluentCard)
        .AddHeaderRow("Component", "Status", "Footprint")
        .AddRow("Morion.Document", "GA v1.1.0", "0 External Deps")
        .AddRow("Morion.Document.Graphics", "GA v1.1.0", "Zero-Skia Bridge"))
    .ToBytes();

TemplateDataModel model = TemplateDataModel.Create().Set("Customer", "Contoso Ltd.");
byte[] docx = MorionDocument.OpenWordTemplate(templateDocx).BindData(model).ToBytes();

byte[] tracked = MorionDocument.RecordWordTrackedParagraphChange(
    docx, paragraphIndex: 1, "Approved revised clause.", "Reviewer", DateTimeOffset.UtcNow);
byte[] accepted = MorionDocument.AcceptAllWordRevisions(tracked);
```

### 2. Excel 365 525-Function Zero-ZIP Evaluation & Forward-Only Streaming

```csharp
using Morion.Document;
using Morion.Document.Spreadsheet;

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

using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook("telemetry.xlsx"))
{
    writer.BeginSheet("Telemetry", "RowId", "Metric", "Value");
    for (int i = 1; i <= 50_000; i++) writer.WriteRow(i, "latency_ms", i * 0.25);
    writer.Finish();
}
```

### 3. Composable PDF (`PDF/A-3a`, `PDF/UA-1`, OCG) & Zero-Skia `PdfGraphics` Rasterization

```csharp
using Morion.Document;
using Morion.Document.Graphics;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Html;

byte[] pdf = MorionDocument.CreatePdf()
    .WithMetadata(m => m.Title("Enterprise Audit Report").Author("Morion"))
    .WithPdfAConformance(PdfAConformanceLevel.PdfA3a)
    .WithPdfUaConformance("en-US", enable: true)
    .WithLinearization(true)
    .DefineLayer("guides", "Designer Guides", visibleByDefault: true)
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

PdfConformanceAuditReport audit = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfUa1);
byte[] htmlPdf = MorionDocument.ConvertHtmlToPdf(
    "<h1 style=\"color:#047857\">Invoice</h1><p>Pure-managed HTML5 + CSS3.</p>",
    new HtmlToPdfOptions { AutoBookmarksFromHeadings = true });
byte[] pngPage = await PdfGraphics.ToPngAsync(pdf, page: 1, dpi: 150.0);
```

---

## Feature Support Comparison (Morion Document vs Open XML SDK vs QuestPDF)

Legend: `◯` Full / Built-in support · `△` Partial / Extra package or manual low-level code · `✕` Not supported

| Feature | Morion Document | Open XML SDK | QuestPDF |
| :--- | :---: | :---: | :---: |
| Pure Managed C# (Zero Native Runtime Binaries) | ◯ | ◯ | ✕ (Bundles native Skia/HarfBuzz) |
| Core Zero External NuGet Dependencies | ◯ (`Morion.Document`) | △ (`System.IO.Packaging`) | ✕ |
| NativeAOT & Trimming Safe (`AllowUnsafeBlocks=false`) | ◯ | △ (Reflection in parts/codegen) | ✕ (Native C++ dependencies) |
| Fluent Word / Excel / PowerPoint Creation & Reading | ◯ | △ (Low-level XML DOM only) | ✕ |
| Native Word Track Changes (`w:ins` / `w:del`) & Mustache Binding | ◯ | △ (Manual XML manipulation) | ✕ |
| 525-Function Excel 365 AST Engine & Zero-ZIP Evaluation | ◯ | ✕ | ✕ |
| Low-Memory Forward-Only Excel Streaming | ◯ | △ (`OpenXmlWriter` / `Reader`) | ✕ |
| Cross-Format LaTeX ⇄ ECMA-376 OMML & Vector PDF Math | ◯ | △ (Raw OMML classes only) | ✕ |
| Composable PDF 1.7 / 2.0 Layout & Pure-Managed HTML5 → PDF | ◯ | ✕ | △ (Composable layout; no HTML5) |
| PDF/A (`1b`–`4e`), PDF/UA-1/2 Auditor, OCG, PAdES & Redaction | ◯ | ✕ | △ (PDF/A & tagging; no PAdES/redaction) |
| Bidirectional OOXML ⇄ PDF & Document → C# Codegen | ◯ | ✕ | ✕ |
| Bidirectional Markdown / 13-Family Mermaid / LaTeX Bridge | ◯ (`Morion.Document.Markdown`) | ✕ | ✕ |
| Swappable Zero-Skia PDF Rasterizer & Pixel-Diff Heatmaps | ◯ (`Morion.Document.Graphics`) | ✕ | △ (Native Skia image export) |

---

## Support

If you find Morion Document useful, consider supporting its development: [Support .Morion. ❤️](https://ko-fi.com/morionl)

---

## License

Licensed under the [MIT + NO CLAUDE License (MITNC-1.0)](https://github.com/henry16574/MorionDocument/blob/main/LICENSE) (`LicenseRef-MITNC-1.0`). Copyright (c) 2026 Morion.
