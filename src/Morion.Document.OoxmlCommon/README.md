# Morion.Document.OoxmlCommon

Shared **.NET 10 NativeAOT** Open XML infrastructure for Word, PowerPoint, and Excel packages — OPC packaging, validation, inspection, DrawingML media, charts, SmartArt, OMML, and theme XML codecs.

## Install

```powershell
dotnet add package Morion.Document.OoxmlCommon --version 1.0.0
```

- **Dependencies**: `Morion.Document.Core` only (`0` external NuGet packages)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Lossless OPC ZIP & Flat-OPC packaging (`OpcPackageWriter`, `FlatOpcXmlConverter`), custom properties (`OoxmlCustomPropertiesCodec`), SHA-512 `OoxmlProtectionCrypto`, and `OoxmlThumbnailCodec`.
- Strict non-macro rejection (`OoxmlFormatCatalog`, rejects all 11 macro/binary formats) plus `OoxmlPackageValidator` and `OoxmlPackageInspector`.
- Shared DrawingML media/SVG fallback, Chart/ChartEx (`cx:*`) writers & readers, 5-part SmartArt (`SmartArtXmlCodec`), and ECMA-376 OMML codec (`OmmlXmlCodec`).
- Zero-reflection Mustache `TemplateDataModel` / `TemplateDataBinder` and `OoxmlThemePackageExtensions` (C# 14 `extension(OoxmlTheme)` adding `Load`, `LoadFromOfficeFile`, `ToThmxBytes`, `SaveThmx`, `ToThemeXml` + `EnsureRegistered()`).

## Quick Start

```csharp
using Morion.Document;
using Morion.Document.Styling;

OoxmlThemePackageExtensions.EnsureRegistered();
OoxmlTheme theme = OoxmlTheme.Load("corporate.thmx");
byte[] thmxBytes = theme.ToThmxBytes();

OoxmlValidationReport report = OoxmlPackageValidator.Validate("report.docx");
```
