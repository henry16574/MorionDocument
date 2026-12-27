# Morion.Document Batch Multi-Core Throughput Report

- Date: `2026-12-27`
- Logical cores: `16`
- Runtime: `.NET 10.0.16` (`X64`)

| Workload | Scenario | Total (ms) | ms/op | Throughput (ops/s) | Speedup | CPU (ms) | Active Cores | Alloc (MB) | GC (0/1/2) |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| PDF Invoice (25 items × 400) | Seq 1T: QuestPDF | 1751.3 | 4.3781 | 228.4 | 1.00× | 2156.2 | 1.23 | 102.1 | 2/0/0 |
| PDF Invoice (25 items × 400) | Seq 1T: Morion.Document | 628.2 | 1.5705 | 636.8 | 2.79× | 812.5 | 1.29 | 329.8 | 6/0/0 |
| PDF Invoice (25 items × 400) | Par All: QuestPDF | 708.5 | 1.7713 | 564.6 | 2.47× | 2500.0 | 3.53 | 102.2 | 2/0/0 |
| PDF Invoice (25 items × 400) | Par All: Morion.Document | 48.1 | 0.1203 | 8312.7 | 36.39× | 500.0 | 10.39 | 319.0 | 7/4/0 |
| Word Report (20 rows × 1,000) | Seq 1T: OpenXml SDK | 1366.2 | 1.3662 | 732.0 | 1.00× | 1656.2 | 1.21 | 243.5 | 5/0/0 |
| Word Report (20 rows × 1,000) | Seq 1T: Morion.Document | 112.9 | 0.1129 | 8857.8 | 12.10× | 109.4 | 0.97 | 26.2 | 0/0/0 |
| Word Report (20 rows × 1,000) | Par All: OpenXml SDK | 177.2 | 0.1772 | 5643.7 | 7.71× | 1593.8 | 8.99 | 243.3 | 5/2/0 |
| Word Report (20 rows × 1,000) | Par All: Morion.Document | 41.8 | 0.0418 | 23895.4 | 32.65× | 265.6 | 6.35 | 26.4 | 0/0/0 |
| Excel Stream (1k rows × 200) | Seq 1T: OpenXml SDK | 1026.1 | 5.1307 | 194.9 | 1.00× | 1531.2 | 1.49 | 616.1 | 10/2/1 |
| Excel Stream (1k rows × 200) | Seq 1T: Morion.Document | 263.3 | 1.3165 | 759.6 | 3.90× | 328.1 | 1.25 | 62.2 | 0/0/0 |
| Excel Stream (1k rows × 200) | Par All: OpenXml SDK | 82.6 | 0.4129 | 2421.9 | 12.43× | 1203.1 | 14.57 | 585.6 | 10/6/1 |
| Excel Stream (1k rows × 200) | Par All: Morion.Document | 35.5 | 0.1777 | 5629.0 | 28.88× | 359.4 | 10.11 | 39.2 | 0/0/0 |
| Excel Formulas (50 cells × 1,000) | Seq 1T: Morion Formula Engine | 203.8 | 0.2038 | 4906.7 | 1.00× | 250.0 | 1.23 | 34.9 | 0/0/0 |
| Excel Formulas (50 cells × 1,000) | Par All: Morion Formula Engine | 23.0 | 0.0230 | 43552.3 | 8.88× | 250.0 | 10.89 | 34.9 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Seq 1T: SkiaSharp CPU | 4457.2 | 55.7154 | 17.9 | 1.00× | 4359.4 | 0.98 | 22.7 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Seq 1T: Morion.Document.Graphics | 760.6 | 9.5073 | 105.2 | 5.86× | 1000.0 | 1.31 | 26.1 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Par All: SkiaSharp CPU | 508.5 | 6.3562 | 157.3 | 8.77× | 6453.1 | 12.69 | 22.7 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Par All: Morion.Document.Graphics | 130.9 | 1.6365 | 611.1 | 34.05× | 1859.4 | 14.20 | 531.0 | 1/1/1 |
| Markdown → HTML5 (× 2,000) | Seq 1T: Markdig 0.40 | 156.9 | 0.0785 | 12746.7 | 1.00× | 187.5 | 1.20 | 44.6 | 0/0/0 |
| Markdown → HTML5 (× 2,000) | Seq 1T: Morion.Document.Markdown | 115.7 | 0.0578 | 17288.9 | 1.36× | 125.0 | 1.08 | 90.8 | 1/0/0 |
| Markdown → HTML5 (× 2,000) | Par All: Markdig 0.40 | 23.2 | 0.0116 | 86078.5 | 6.75× | 265.6 | 11.43 | 45.2 | 0/0/0 |
| Markdown → HTML5 (× 2,000) | Par All: Morion.Document.Markdown | 17.1 | 0.0086 | 116667.1 | 9.15× | 296.9 | 17.32 | 91.7 | 1/0/0 |
