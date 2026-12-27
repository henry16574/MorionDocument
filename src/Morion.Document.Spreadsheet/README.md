# Morion.Document.Spreadsheet

Standalone pure **.NET 10 NativeAOT** SpreadsheetML (`.xlsx`, `.xltx`) engine featuring a **525-function Excel 365 AST evaluator**, low-memory forward-only streaming (`50,000+` rows), enterprise A1 range tooling, templates, merging, and HTML5/C# export.

## Install

```powershell
dotnet add package Morion.Document.Spreadsheet --version 1.0.0
```

- **Dependencies**: `Morion.Document.Core`, `Morion.Document.OoxmlCommon` (`0` external NuGet packages; standalone DLL total **`~2.63 MB`** / `2,692.5 KB`)
- **Safety**: `net10.0` · C# 14 · `AllowUnsafeBlocks=false` · `IsAotCompatible=true` · `MITNC-1.0`

## Key Capabilities

- Clean unified static facade: **`MorionSpreadsheet`** (`Create`, `OpenTemplate`, `Edit`, `Read`, `ReadRows<T>`, `ReadRange`, `CreateStreamingWriter`, `OpenStreamingReader`, `EvaluateAllFormulas`, `EvaluateFormula`, `Merge`, `ConvertToHtml`, `ConvertToCSharp`, `ApplyThemeToFile`, and `Async` variants).
- Offline 525-function Excel 365 engine (`LAMBDA`, `LET`, `MAP`, `REDUCE`, `SCAN`, `XLOOKUP`, `FILTER`, `SORTBY`, `UNIQUE`, `GROUPBY`, `PIVOTBY`) with `_xlfn.`/`xl/metadata.xml` (`XLDAPR` + `XLRICHVALUE`) and `7+1` `RdRichValue*` parts.
- Forward-only `StreamingWorkbookWriter` / `StreamingWorkbookReader` with unboxed `StreamingCellValue` and zero `XDocument` DOM bloat.
- Enterprise `A1CellAddress`, `A1Range`, `A1FormulaReferenceRewriter`, autofill, `<dxfs>` conditional formats, PivotTables/PivotCharts, Sparklines, Slicers, and Timelines.

## Advanced OOXML API Summary

| Feature Area | Builder (`WorkbookBuilder` / `WorksheetBuilder`) | Reader (`WorkbookReadData` / `WorksheetReadData`) | Editor (`WorkbookTemplateEditor`) |
| :--- | :--- | :--- | :--- |
| Rich Data & Dynamic Arrays | `WithRichData`, `AddFormulaCompatibilityPrefixes` | `RichData`, `DynamicArrayCells` | `SetRichValue` |
| Sparklines, Slicers & Timelines | `AddSparklineGroup`, `AddSlicer`, `AddTimeline` | `SparklineGroups`, `Slicers`, `Timelines` | `AddSparklineGroup` |
| Pivot, ChartSheets, ChartEx & SmartArt | `AddPivotTable`, `AddPivotChart`, `AddChartSheet`, `AddExtendedChart`, `AddSmartArt` | `PivotTables`, `ChartSheets`, `ExtendedCharts`, `SmartArtDiagrams` | `AddExtendedChart`, `AddSmartArt`, `UpdateSmartArtNodeText` |
| Comments, Views & Controls | `AddThreadedComment`, `AddNamedSheetView`, `AddScenario`, `AddCustomSheetView`, `AddCellWatch`, `AddIgnoredError` | `ThreadedComments`, `NamedSheetViews`, `Scenarios`, `CustomSheetViews`, `CellWatches`, `IgnoredErrors` | `AddThreadedComment`, `ResolveThreadedComment` |
| External Data, Maps & Shapes | `AddExternalLink`, `AddConnection`, `AddQueryTable`, `WithXmlMappings`, `AddSingleCellTableEntry`, `WithSortMap`, `WithPrinterSettings`, `AddOleObject`, `WithDataConsolidate`, `WithPhoneticProperties`, `AddExtendedConditionalFormatting`, `AddExtendedDataValidation`, `AddShape`, `AddShapeGroup` | `ExternalLinks`, `Connections`, `QueryTables`, `XmlMaps`, `Shapes`, `OleObjects` | *Lossless pass-through via `TemplatePackage`* |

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

## Advanced Example

```csharp
using Morion.Document.Charts;
using Morion.Document.Spreadsheet;

var chartEx = new ExtendedChartModel
{
    ChartType = ExtendedChartType.Waterfall,
    Title = "FY26 Bridge"
};
chartEx.Series.Add(new ExtendedChartSeries
{
    Name = "Revenue",
    Categories = ["Start", "Expansion", "Churn", "End"],
    Values = [100, 40, -15, 125],
    SubtotalIndices = [0, 3]
});

byte[] xlsx = MorionSpreadsheet.Create()
    .WithRichData(rd => rd.AddTypeInfo("Product"))
    .AddSheet("Metrics", ws => ws
        .AddHeaderRow("Month", "M1", "M2", "M3", "Trend")
        .AddRow("Alpha", 12, 18, 25, null)
        .AddSparklineGroup(g =>
        {
            g.Type = ExcelSparklineType.Line;
            g.Items.Add(new ExcelSparklineItem("B2:D2", "E2"));
        })
        .AddExtendedChart(chartEx, "G2", "N16"))
    .ToBytes();

WorkbookReadData read = MorionSpreadsheet.Read(xlsx);
int sparklines = read.Sheets[0].SparklineGroups.Count;
```
