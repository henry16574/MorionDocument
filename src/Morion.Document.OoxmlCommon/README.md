# Morion.Document.OoxmlCommon

Shared **.NET 10 NativeAOT** Open XML infrastructure for Word, PowerPoint, and Excel packages — OPC packaging, validation, inspection, DrawingML media, charts, SmartArt, OMML, and theme XML codecs.

## Install

```powershell
dotnet add package Morion.Document.OoxmlCommon --version 1.1.0
```

- **Dependencies**: `Morion.Document.Core` only (`0` external NuGet packages; `Core` + `OoxmlCommon` **`813.0 KB`**)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Lossless OPC ZIP & Flat-OPC packaging (`OpcPackageWriter`, `FlatOpcXmlConverter`), custom properties (`OoxmlCustomPropertiesCodec`), SHA-512 `OoxmlProtectionCrypto`, and `OoxmlThumbnailCodec`.
- Strict non-macro rejection (`OoxmlFormatCatalog`, rejects all 11 macro/binary formats) plus `OoxmlPackageValidator` and `OoxmlPackageInspector`.
- Shared DrawingML media/SVG fallback, Chart/ChartEx (`cx:*`) writers & readers, 5-part SmartArt (`SmartArtXmlCodec`), and ECMA-376 OMML codec (`OmmlXmlCodec`).
- Zero-reflection Mustache `TemplateDataModel` / `TemplateDataBinder` and `OoxmlThemePackageExtensions` (C# 14 `extension(OoxmlTheme)` adding `Load`, `LoadFromOfficeFile`, `ToThmxBytes`, `SaveThmx`, `ToThemeXml` + `EnsureRegistered()`).

## Advanced OOXML API Summary

| Codec / Builder | Key Public Methods |
| :--- | :--- |
| `DocumentMetadata` / `OoxmlCustomPropertiesCodec` | `ReadCustomProperties`, `WriteCustomPropertiesXml`, `ReadExtendedProperties`, `WriteExtendedPropertiesXml` |
| `OoxmlProtectionCrypto` | `ComputePasswordHash`, `VerifyPasswordHash`, `ComputeLegacyXorHash`, `ComputeLegacyXorVerifier` |
| `OoxmlThumbnailCodec` | `ResolveThumbnailPartPath`, `ReadThumbnail` |
| `ChartBuilder` *(in `Core`)* | `With3DView`, `WithOfPieSplitPosition`, `WithPivotSource`, `AddUserShape`, `WithDefaultStyleParts`, `AddSecondarySeries` |
| `ExtendedChartXmlWriter` / `Reader` & `ChartStyleXmlWriter` / `OoxmlChartReader` | `BuildChartExXml`, `ExtendedChartXmlReader.Read`, `ChartStyleXmlWriter.BuildDefaultChartStyleXml`, `OoxmlChartReader.ReadUserShapes` |
| `SmartArtXmlCodec` & `OmmlXmlCodec` | `BuildParts`, `ReadNodes`, `UpdateNodeText`, `ExtractPlainTextLines`, `OmmlXmlCodec` |

## Quick Start

```csharp
using Morion.Document;
using Morion.Document.Styling;

OoxmlThemePackageExtensions.EnsureRegistered();
OoxmlTheme theme = OoxmlTheme.Load("corporate.thmx");
byte[] thmxBytes = theme.ToThmxBytes();

OoxmlValidationReport report = OoxmlPackageValidator.Validate("report.docx");
```

## Advanced Example

```csharp
using Morion.Document;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

OoxmlProtectionHash hash = OoxmlProtectionCrypto.ComputePasswordHash("P@ssw0rd!", spinCount: 100_000);
bool verified = OoxmlProtectionCrypto.VerifyPasswordHash("P@ssw0rd!", hash);

var diagram = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess };
diagram.Nodes.Add(new SmartArtNode("1", "Ingest"));
diagram.Nodes.Add(new SmartArtNode("2", "Validate"));
SmartArtPackageParts smartArtParts = SmartArtXmlCodec.BuildParts(diagram);

var chartEx = new ExtendedChartModel { ChartType = ExtendedChartType.Funnel, Title = "Pipeline" };
chartEx.Series.Add(new ExtendedChartSeries { Name = "Leads", Categories = ["Raw", "Qualified"], Values = [120, 45] });
string chartExXml = ExtendedChartXmlWriter.BuildChartExXml(chartEx);
```
