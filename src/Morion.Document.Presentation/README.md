# Morion.Document.Presentation

Standalone pure **.NET 10 NativeAOT** PresentationML (`.pptx`, `.potx`, `.ppsx`, `.sldx`) engine covering **`16 / 16` PPT-specific OpenXML parts** (`0` stubs) with slide inspection, WCAG 2.1 layout auditing, merging, and HTML5/C# export.

## Install

```powershell
dotnet add package Morion.Document.Presentation --version 1.1.0
```

- **Dependencies**: `Morion.Document.Core`, `Morion.Document.OoxmlCommon` (`0` external NuGet packages; standalone DLL total **`~1.96 MB`** / `2,003.5 KB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Clean unified static facade: **`MorionPresentation`** (`Create`, `CreateBlankTemplate`, `OpenTemplate`, `Edit`, `Read`, `InspectSlides`, `AuditLayout`, `Merge`, `ConvertToHtml`, `ConvertToCSharp`, `ApplyThemeToFile`, and `Async` variants).
- Semantic slide specs, all `187` `prstGeom` + `a:custGeom`, `p14`/`p15`/`p159:morph` transitions, `p:timing` animations, recursive `<p:grpSp>` groups, `.thmx` scheme colors, SmartArt, ChartEx, and `<a14:m>` math equations.
- Structured `PresentationReader` and C# 14 `extension(OoxmlPackageInspector)` via `PresentationSlideInspector.InspectPresentationSlides(...)`.
- Deterministic overlap, overflow, and WCAG 2.1 AA contrast auditing (`AuditLayout`).

## Advanced OOXML API Summary

| Feature Area | Builder (`PresentationBuilder` / `PresentationSlideBuilder`) | Reader (`PresentationReadDocument` / `PresentationReadSlide`) | Editor (`PresentationTemplateEditor`) |
| :--- | :--- | :--- | :--- |
| Deck Properties & Masters | `WithHandoutMaster`, `WithShowProperties`, `WithViewProperties`, `WithKinsoku`, `WithWriteProtectionPassword`, `AddSection`, `AddCustomShow`, `WithPhotoAlbum`, `AddEmbeddedFont` | `HandoutMaster`, `ShowProperties`, `ViewProperties`, `Sections`, `CustomShows`, `PhotoAlbum`, `EmbeddedFonts` | `SetViewProperties`, `SetThemeOverride` |
| Comments, Tags & Sync Data | `AddComment`, `AddModernComment`, `AddTag`, `WithSlideSyncData` | `Comments`, `Tags`, `SlideSyncData` | `AddModernComment`, `AddSlideTag`, `SetSlideSyncData` |
| Shapes, Groups, Motion & Media | `AddGroup`, `AddShape`, `AddConnector`, `WithTransition`, `AddAnimation`, `AddMotionPathAnimation`, `AddAudio`, `AddVideo`, `AddOleObject` | `Groups`, `Shapes`, `Connectors`, `Transition`, `Animations`, `MediaItems`, `OleObjects` | *Lossless pass-through via `TemplatePackage`* |
| SmartArt, ChartEx & Themes | `AddSmartArt`, `AddExtendedChart`, `WithThemeOverride` | `SmartArtDiagrams`, `ExtendedCharts`, `ThemeOverride` | `UpdateSmartArtNodeText`, `SetThemeOverride` |

## Quick Start

```csharp
using Morion.Document.Presentation;

byte[] pptx = MorionPresentation.Create()
    .WithTheme("FluentDark")
    .AddTitleSlide(s => s.Title("Morion Presentation").Subtitle("v1.1.0 · 16/16 PPT Parts"))
    .ToBytes();

PresentationLayoutAuditReport audit = MorionPresentation.AuditLayout(pptx);
PresentationSlidesInspectionReport slides = MorionPresentation.InspectSlides(pptx);
```

## Advanced Example

```csharp
using Morion.Document.Presentation;

byte[] pptx = MorionPresentation.Create()
    .WithViewProperties(v => v.LastView(PresentationViewKind.SlideView).ShowComments())
    .WithHandoutMaster(include: true, headerText: "Board Pack", footerText: "Confidential")
    .AddTitleSlide(s => s.Title("Executive Review").Subtitle("2026"))
    .AddSlide(s => s
        .Title("Roadmap")
        .WithTransition(SlideTransitionKind.Morph)
        .WithSlideSyncData("srv-slide-002")
        .AddTag("owner", "architecture")
        .AddModernComment("Reviewer", "Confirm Q4 milestone dates."))
    .ToBytes();

PresentationReadDocument read = MorionPresentation.Read(pptx);
byte[] edited = MorionPresentation.Edit(pptx)
    .AddSlideTag(slideNumber1Based: 2, "status", "approved")
    .ToBytes();
```
