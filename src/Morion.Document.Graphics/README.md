# Morion.Document.Graphics

Pure `.NET 10` NativeAOT-compatible, **zero-SkiaSharp** rasterization & visual pixel-diff bridge integrating **`Morion.Document.Pdf`** (zero OOXML dependencies) and **`Morion.Graphics 1.1.1`**.

## Key Capabilities

- **Zero-Boilerplate Auto-Registration**: Declares `[assembly: MorionPluginInitializer(..., nameof(MorionDocumentGraphicsBootstrap.RegisterIfUnset))]`, discovered at compile time by `Morion.Graphics.SourceGen` (bundled inside `Morion.Graphics`). Never overwrites custom providers already registered manually. Opt out via `<MorionAutoRegister>false</MorionAutoRegister>`.
- **Swappable Default Providers**:
  - `MorionGraphicsImageCodecProvider` (`IDocumentImageCodecProvider`)
  - `MorionGraphicsImageEffectProvider` (`IDocumentImageEffectProvider`)
  - `MorionPdfRasterizer` (`IPdfPageRasterizer` & `IPdfRenderCanvas`)
  - `MorionSvgRasterizerProvider` (`IDocumentSvgRasterizerProvider`)
  - Swap any slot anytime with `MorionDocumentGraphicsBootstrap.Register(imageCodec, imageEffects, pageRasterizer, svgRasterizer)` or restore defaults with `ResetToDefaults()`.
- **`PdfGraphics`**: Concise static helpers (`ToPngAsync`, `ToJpegAsync`, `RasterizePagesAsync`, `SaveImagesAsync`, `ComparePagesAsync`) for fast image export and pure in-memory `PdfPixelDiffEngine` red/green regression heatmaps.
- **`PdfAtomicPngWriter`**: Pure managed PNG encode, temp-file + atomic replace write, and `ImageCodec`-based PNG decode helpers.
- **`PdfPixelRect`**: Zero-dependency integer rectangle bounds struct returned by `RenderSceneToRgba`.

```csharp
using Morion.Document.Graphics;

byte[] png = await PdfGraphics.ToPngAsync(pdfBytes, page: 1, dpi: 150.0);
PdfImagePixelDiffResult diff = await PdfGraphics.ComparePagesAsync(baselinePdf, candidatePdf);
```
