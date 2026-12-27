# Morion.Document.Spreadsheet

Standalone pure **.NET 10 NativeAOT** SpreadsheetML (`.xlsx`, `.xltx`) engine featuring a **525-function Excel 365 AST evaluator**, low-memory forward-only streaming (`50,000+` rows), enterprise A1 range tooling, templates, merging, and HTML5/C# export.

## Install

```powershell
dotnet add package Morion.Document.Spreadsheet --version 1.0.0
```

- **Dependencies**: `Morion.Document.Core`, `Morion.Document.OoxmlCommon` (`0` external NuGet packages; standalone DLL total **`~2.63 MB`** / `2,691.0 KB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Clean unified static facade: **`MorionSpreadsheet`** (`Create`, `OpenTemplate`, `Edit`, `Read`, `ReadRows<T>`, `ReadRange`, `CreateStreamingWriter`, `OpenStreamingReader`, `EvaluateAllFormulas`, `EvaluateFormula`, `Merge`, `ConvertToHtml`, `ConvertToCSharp`, `ApplyThemeToFile`, and `Async` variants).
- Offline 525-function Excel 365 engine (`LAMBDA`, `LET`, `MAP`, `REDUCE`, `SCAN`, `XLOOKUP`, `FILTER`, `SORTBY`, `UNIQUE`, `GROUPBY`, `PIVOTBY`) with `_xlfn.`/`xl/metadata.xml` (`XLDAPR` + `XLRICHVALUE`) and `7+1` `RdRichValue*` parts.
- Forward-only `StreamingWorkbookWriter` / `StreamingWorkbookReader` with unboxed `StreamingCellValue` and zero `XDocument` DOM bloat.
- Enterprise `A1CellAddress`, `A1Range`, `A1FormulaReferenceRewriter`, autofill, `<dxfs>` conditional formats, PivotTables/PivotCharts, Sparklines, Slicers, and Timelines.

## Quick Start

```csharp
using Morion.Document.Spreadsheet;

byte[] xlsx = MorionSpreadsheet.Create()
    .AddSheet("Sales", ws => ws
        .AddHeaderRow("Item", "Qty", "Price", "Total")
        .AddRow("Node", 4, 250.0, null)
        .Cell("D2", c => c.Formula("=B2*C2")))
    .ToBytes();

WorkbookReadData data = MorionSpreadsheet.Read(xlsx);
```
