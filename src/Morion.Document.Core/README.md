# Morion.Document.Core

Pure **.NET 10 NativeAOT** foundation package for the `Morion.Document` ecosystem with **zero external dependencies** and zero OOXML/PDF format overhead.

## Install

```powershell
dotnet add package Morion.Document.Core --version 1.2.0
```

- **Dependencies**: None (`0` external NuGet packages, `0` project references)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Shared primitives, colors (`DocumentColor`), document metadata (`DocumentMetadata`), and enums (`WordTablePreset`, `WordTocDisplayMode`, `SlideTransitionKind`).
- Zero-dependency image inspection & pluggable graphics contracts (`OoxmlImageHelper`, `IDocumentImageCodecProvider`, `IDocumentImageEffectProvider`, `DocumentGraphicsRegistry`, `SvgMediaHelper`).
- Shared Chart, Theme (`OoxmlTheme`, `OoxmlThemeBuilder`, `OoxmlThemePresets`), and Math AST (`MathLatexParser`, `MathAstSerializer`) models plus `DocumentCSharpExportModels`.
- Strict XML security helpers (`OoxmlXmlSecurity`, `DtdProcessing.Prohibit`, `XmlResolver = null`).

## Quick Start

```csharp
using Morion.Document.Equations;
using Morion.Document.Styling;

OoxmlTheme theme = OoxmlThemePresets.FluentLight;
MathRowNode equation = MathLatexParser.Parse(@"E = mc^2");
string latex = MathAstSerializer.ToLatex(equation);
```
