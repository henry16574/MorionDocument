# Morion.Document Batch Multi-Core Throughput Report

- Date: `2026-12-30`
- Logical cores: `16`
- Runtime: `.NET 10.0.16` (`X64`)

| Workload | Scenario | Total (ms) | ms/op | Throughput (ops/s) | Speedup | CPU (ms) | Active Cores | Alloc (MB) | GC (0/1/2) |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| PDF Invoice (25 items × 400) | Seq 1T: QuestPDF | 1852.2 | 4.6306 | 216.0 | 1.00× | 2421.9 | 1.31 | 102.1 | 2/0/0 |
| PDF Invoice (25 items × 400) | Seq 1T: Morion.Document | 524.6 | 1.3116 | 762.4 | 3.53× | 734.4 | 1.40 | 96.6 | 2/0/0 |
| PDF Invoice (25 items × 400) | Par All: QuestPDF | 824.8 | 2.0621 | 484.9 | 2.25× | 3562.5 | 4.32 | 102.2 | 2/0/0 |
| PDF Invoice (25 items × 400) | Par All: Morion.Document | 36.1 | 0.0903 | 11068.7 | 51.25× | 421.9 | 11.67 | 90.5 | 1/0/0 |
| Word Report (20 rows × 1,000) | Seq 1T: OpenXml SDK | 1317.2 | 1.3172 | 759.2 | 1.00× | 1718.8 | 1.30 | 242.7 | 5/0/0 |
| Word Report (20 rows × 1,000) | Seq 1T: Morion.Document | 114.9 | 0.1149 | 8703.7 | 11.46× | 109.4 | 0.95 | 26.2 | 0/0/0 |
| Word Report (20 rows × 1,000) | Par All: OpenXml SDK | 56.8 | 0.0568 | 17613.0 | 23.20× | 593.8 | 10.46 | 232.6 | 5/2/0 |
| Word Report (20 rows × 1,000) | Par All: Morion.Document | 42.6 | 0.0426 | 23453.3 | 30.89× | 265.6 | 6.23 | 26.4 | 0/0/0 |
| Excel Stream (1k rows × 200) | Seq 1T: OpenXml SDK | 1010.4 | 5.0520 | 197.9 | 1.00× | 1515.6 | 1.50 | 616.1 | 10/2/1 |
| Excel Stream (1k rows × 200) | Seq 1T: Morion.Document | 258.7 | 1.2933 | 773.2 | 3.91× | 281.2 | 1.09 | 72.3 | 1/0/0 |
| Excel Stream (1k rows × 200) | Par All: OpenXml SDK | 96.0 | 0.4798 | 2084.2 | 10.53× | 1156.2 | 12.05 | 585.6 | 10/5/1 |
| Excel Stream (1k rows × 200) | Par All: Morion.Document | 33.5 | 0.1675 | 5970.0 | 30.16× | 593.8 | 17.72 | 39.3 | 0/0/0 |
| Excel Formulas (50 cells × 1,000) | Seq 1T: Morion Formula Engine | 240.1 | 0.2401 | 4164.9 | 1.00× | 359.4 | 1.50 | 34.9 | 0/0/0 |
| Excel Formulas (50 cells × 1,000) | Par All: Morion Formula Engine | 26.3 | 0.0263 | 38012.7 | 9.13× | 375.0 | 14.25 | 34.9 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Seq 1T: SkiaSharp CPU | 4375.8 | 54.6972 | 18.3 | 1.00× | 4531.2 | 1.04 | 22.7 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Seq 1T: Morion.Document.Graphics | 831.8 | 10.3975 | 96.2 | 5.26× | 1093.8 | 1.31 | 26.1 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Par All: SkiaSharp CPU | 488.5 | 6.1057 | 163.8 | 8.96× | 6921.9 | 14.17 | 22.7 | 0/0/0 |
| PDF Raster 150 DPI PNG (× 80) | Par All: Morion.Document.Graphics | 118.4 | 1.4806 | 675.4 | 36.94× | 1656.2 | 13.98 | 530.9 | 1/1/1 |
| Markdown → HTML5 (× 2,000) | Seq 1T: Markdig 0.40 | 162.6 | 0.0813 | 12298.7 | 1.00× | 171.9 | 1.06 | 44.7 | 0/0/0 |
| Markdown → HTML5 (× 2,000) | Seq 1T: Morion.Document.Markdown | 116.9 | 0.0585 | 17106.3 | 1.39× | 109.4 | 0.94 | 91.0 | 1/0/0 |
| Markdown → HTML5 (× 2,000) | Par All: Markdig 0.40 | 18.7 | 0.0094 | 106946.2 | 8.70× | 265.6 | 14.20 | 45.6 | 0/0/0 |
| Markdown → HTML5 (× 2,000) | Par All: Morion.Document.Markdown | 15.6 | 0.0078 | 128422.5 | 10.44× | 250.0 | 16.05 | 91.9 | 1/0/0 |
