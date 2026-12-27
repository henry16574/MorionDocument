# Morion.Document.Wordprocessing

Standalone pure **.NET 10 NativeAOT** WordprocessingML (`.docx`, `.dotx`, Flat OPC `.xml`) engine — authoring, reading, zero-reflection Mustache templates, native Track Changes, merging, and HTML5/C# export without loading PDF, Excel, or PowerPoint.

## Install

```powershell
dotnet add package Morion.Document.Wordprocessing --version 1.0.0
```

- **Dependencies**: `Morion.Document.Core`, `Morion.Document.OoxmlCommon` (`0` external NuGet packages; standalone DLL total **`~1.64 MB`** / `1,674.5 KB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Clean unified static facade: **`MorionWord`** (`Create`, `OpenTemplate`, `Edit`, `Read`, `Merge`, `ConvertToHtml`, `ConvertToCSharp`, `ApplyThemeToFile`, and `Async` variants).
- Styled tables (`WordTablePreset`), dual-mode TOC (`IndexOnly` / `StaticContent`), 4-way writing direction, watermarks, 8 `w:sdt` content control kinds, modern threaded comments, `WordFontObfuscator`, and OMML equations.
- First-class native Track Changes (`ReadRevisions`, `RecordTrackedParagraphChange`, `ApplyRevisionDecisions`, `AcceptAllRevisions`, `RejectAllRevisions`).
- Strict macro/XXE rejection (`DtdProcessing.Prohibit`, rejects `.docm`/`.dotm`).

## Quick Start

```csharp
using Morion.Document.Word;

byte[] docx = MorionWord.Create()
    .WithTheme("FluentLight")
    .AddTitle("Quarterly Architecture Brief")
    .AddParagraph("Standalone WordprocessingML generation with zero external deps.")
    .ToBytes();

byte[] tracked = MorionWord.RecordTrackedParagraphChange(
    docx, paragraphIndex: 1, "Approved revised clause.", "Reviewer", DateTimeOffset.UtcNow);
byte[] accepted = MorionWord.AcceptAllRevisions(tracked);
```
