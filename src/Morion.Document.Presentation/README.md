# Morion.Document.Presentation

Standalone pure **.NET 10 NativeAOT** PresentationML (`.pptx`, `.potx`, `.ppsx`, `.sldx`) engine covering **`16 / 16` PPT-specific OpenXML parts** (`0` stubs) with slide inspection, WCAG 2.1 layout auditing, merging, and HTML5/C# export.

## Install

```powershell
dotnet add package Morion.Document.Presentation --version 1.0.0
```

- **Dependencies**: `Morion.Document.Core`, `Morion.Document.OoxmlCommon` (`0` external NuGet packages; standalone DLL total **`~1.96 MB`** / `2,002.0 KB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Clean unified static facade: **`MorionPresentation`** (`Create`, `CreateBlankTemplate`, `OpenTemplate`, `Edit`, `Read`, `InspectSlides`, `AuditLayout`, `Merge`, `ConvertToHtml`, `ConvertToCSharp`, `ApplyThemeToFile`, and `Async` variants).
- Semantic slide specs, all `187` `prstGeom` + `a:custGeom`, `p14`/`p15`/`p159:morph` transitions, `p:timing` animations, recursive `<p:grpSp>` groups, `.thmx` scheme colors, SmartArt, ChartEx, and `<a14:m>` math equations.
- Structured `PresentationReader` and C# 14 `extension(OoxmlPackageInspector)` via `PresentationSlideInspector.InspectPresentationSlides(...)`.
- Deterministic overlap, overflow, and WCAG 2.1 AA contrast auditing (`AuditLayout`).

## Quick Start

```csharp
using Morion.Document.Presentation;

byte[] pptx = MorionPresentation.Create()
    .WithTheme("FluentDark")
    .AddTitleSlide(s => s.Title("Morion Presentation").Subtitle("v1.0.0 · 16/16 PPT Parts"))
    .ToBytes();

PresentationLayoutAuditReport audit = MorionPresentation.AuditLayout(pptx);
PresentationSlidesInspectionReport slides = MorionPresentation.InspectSlides(pptx);
```
