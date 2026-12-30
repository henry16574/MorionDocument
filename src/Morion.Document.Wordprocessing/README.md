# Morion.Document.Wordprocessing

Standalone pure **.NET 10 NativeAOT** WordprocessingML (`.docx`, `.dotx`, Flat OPC `.xml`) engine — authoring, reading, zero-reflection Mustache templates, native Track Changes, merging, and HTML5/C# export without loading PDF, Excel, or PowerPoint.

## Install

```powershell
dotnet add package Morion.Document.Wordprocessing --version 1.1.0
```

- **Dependencies**: `Morion.Document.Core`, `Morion.Document.OoxmlCommon` (`0` external NuGet packages; standalone DLL total **`~1.64 MB`** / `1,675.5 KB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Clean unified static facade: **`MorionWord`** (`Create`, `OpenTemplate`, `Edit`, `Read`, `Merge`, `ConvertToHtml`, `ConvertToCSharp`, `ApplyThemeToFile`, and `Async` variants).
- Styled tables (`WordTablePreset`), dual-mode TOC (`IndexOnly` / `StaticContent`), 4-way writing direction, watermarks, 8 `w:sdt` content control kinds, modern threaded comments, `WordFontObfuscator`, and OMML equations.
- First-class native Track Changes (`ReadRevisions`, `RecordTrackedParagraphChange`, `ApplyRevisionDecisions`, `AcceptAllRevisions`, `RejectAllRevisions`).
- Strict macro/XXE rejection (`DtdProcessing.Prohibit`, rejects `.docm`/`.dotm`).

## Advanced OOXML API Summary

| Feature Area | Builder (`WordDocumentBuilder`) | Reader (`WordReadDocument`) | Editor (`WordTemplateEditor`) |
| :--- | :--- | :--- | :--- |
| Content Controls & Custom XML | `AddContentControl`, `AddCustomXmlPart`, `AddLegacyFormField` | `ContentControls`, `CustomXmlParts`, `LegacyFormFields` | `SetContentControlValue`, `SetContentControlChecked` |
| Threaded Comments & People | `AddThreadedComment`, `AddCommentReply`, `AddPerson` | `ThreadedComments`, `People` | `AddCommentReply`, `ResolveComment` |
| Fonts, Glossary & Tasks | `AddEmbeddedFont` (`WordFontObfuscator`), `AddGlossaryEntry`, `AddDocumentTask` | `EmbeddedFonts`, `GlossaryEntries`, `Tasks` | *Lossless pass-through via `TemplatePackage`* |
| Layout, HTML Chunk & Merge | `WithWebSettings`, `WithStylesWithEffects`, `WithSectionPrinterSettings`, `WithCoverPageProperties`, `AddAltChunkHtml`, `AddBibliographySource`, `WithMailMerge`, `AddMailMergeRecipient` | `WebSettings`, `CoverPageProperties`, `AltChunks`, `BibliographySources`, `MailMerge` | *Lossless pass-through via `TemplatePackage`* |
| Shapes, SmartArt & ChartEx | `AddDrawingShape`, `AddDrawingShapeGroup`, `AddSmartArt`, `AddExtendedChart` | `Shapes`, `SmartArtDiagrams`, `ExtendedCharts` | `UpdateSmartArtNodeText` |
| Protection & Revisions | `WithDocumentProtection`, `WithWriteProtection`, `BeginEditableRange` | `DocumentSettings`, `TrackedRevisions` | `MorionWord.ReadRevisions` / `AcceptAllRevisions` |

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

## Advanced Example

```csharp
using Morion.Document.Diagrams;
using Morion.Document.Word;

var smartArt = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess };
smartArt.Nodes.Add(new SmartArtNode("1", "Draft"));
smartArt.Nodes.Add(new SmartArtNode("2", "Review"));
smartArt.Nodes.Add(new SmartArtNode("3", "Publish"));

byte[] docx = MorionWord.Create()
    .AddContentControl(c =>
    {
        c.Kind = WordContentControlKind.DropDownList;
        c.Tag = "status";
        c.TextValue = "Draft";
        c.AddListItem("Draft").AddListItem("Approved");
    })
    .AddThreadedComment("Review clause", new WordThreadedCommentOptions { Author = "Alice", Text = "Looks solid." }, out _)
    .AddDocumentTask(t => { t.Title = "Finalize appendix"; t.PercentComplete = 50; })
    .AddSmartArt(smartArt)
    .ToBytes();

WordReadDocument read = MorionWord.Read(docx);
byte[] updated = MorionWord.Edit(docx)
    .SetContentControlValue("status", "Approved")
    .UpdateSmartArtNodeText(nodeIndex: 2, "Released")
    .ToBytes();
```
