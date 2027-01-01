# Morion.Document.Pdf

Standalone pure **.NET 10 NativeAOT** PDF 1.7 / 2.0 engine with **zero OOXML dependencies** and **zero external NuGet dependencies** — composable layout, HTML5 + CSS3 → PDF, PDF/A (`1b`–`4e`), PDF/UA-1/2, PAdES (`B-B`..`B-LTA`), content-stripping redaction, OCR, XFA, and C# codegen.

## Install

```powershell
dotnet add package Morion.Document.Pdf --version 1.2.0
```

- **Dependencies**: `Morion.Document.Core` only (**zero OOXML**, `0` external NuGet packages; standalone DLL total **`~1.86 MB`** / `1,899.5 KB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Clean unified static facade: **`MorionPdf`** (`Create`, `Open`, `Inspect`, `ExtractText`, `ConvertHtmlToPdf`, `ConvertToCSharp`, `Merge`, `Split`, `ExtractPages`, `RotatePages`, `Linearize`, `ExportPagesToSvg`, `Overlay`, `Underlay`, `ApplyTextPatches`, `ApplyRedactions`, `ApplyAnnotations`, `ApplyEquations`, `FillForm`, `FlattenXfa`, `MakeSearchableAsync`, `AuditConformance`, `SignWithCertificate`, `VerifySignatures`, `AppendLtvValidationData`, `RasterizePagesAsync`, and `Async` variants).
- QuestPDF-style composable layout (`Compose`, `Column`, `Row`, `Grid`, `LayoutTable`, `FlowTable`, `MultiColumn`, `Layers`, `Canvas`, `QrCode`, `Barcode`, vector `Svg`, `OptionalLayer` OCG).
- Pure-managed TTF & OTF CFF font subsetting with `GSUB`/`GPOS`/BiDi shaping, PDF/A (`1b`–`4e`), PDF/UA-1/2, Factur-X, and Annex F linearization.
- JSON themes work standalone; to load non-JSON `.thmx`/Office themes, reference `Morion.Document.OoxmlCommon` and pass `OoxmlTheme.Load(path)` or call `OoxmlThemePackageExtensions.EnsureRegistered()`.

## Quick Start

```csharp
using Morion.Document.Pdf;

byte[] pdf = MorionPdf.Create()
    .WithMetadata(m => m.Title("Standalone PDF Report").Author("Morion"))
    .WithPdfAConformance(PdfAConformanceLevel.PdfA3a)
    .Compose(body => body.Column(col =>
    {
        col.Item().Text("Pure PDF — Zero OOXML, Zero External Deps", t => t.Bold().FontSize(16));
        col.Item().FlowTable(t => t
            .AddHeaderRow("Metric", "Value")
            .AddRow("Footprint", "~1.86 MB"));
    }, spacingPt: 10))
    .ToBytes();

PdfConformanceAuditReport audit = MorionPdf.AuditConformance(pdf, PdfConformanceProfile.PdfA3a);
```
