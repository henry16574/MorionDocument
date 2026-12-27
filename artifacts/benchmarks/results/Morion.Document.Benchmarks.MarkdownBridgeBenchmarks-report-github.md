```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10253)
AMD Ryzen 7 9800X3D 4.70GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  Job-IJPESX : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4

IterationCount=5  LaunchCount=1  WarmupCount=3  

```
| Method                            | Categories                   | Mean          | Error         | StdDev      | Median        | P95           | Ratio | RatioSD | Rank | Gen0     | Completed Work Items | Lock Contentions | Gen1     | Gen2    | Allocated  | Alloc Ratio |
|---------------------------------- |----------------------------- |--------------:|--------------:|------------:|--------------:|--------------:|------:|--------:|-----:|---------:|---------------------:|-----------------:|---------:|--------:|-----------:|------------:|
| Markdown_ToWorkbook_Morion        | Markdown_ToExcel_Pptx_CSharp |    573.774 μs |   116.8288 μs |  30.3401 μs |    554.634 μs |    609.054 μs |     ? |       ? |    2 |  23.4375 |                    - |                - |   7.8125 |       - | 1335.55 KB |           ? |
| Markdown_ToPresentation_Morion    | Markdown_ToExcel_Pptx_CSharp |    360.667 μs |   363.4281 μs |  94.3811 μs |    315.774 μs |    488.543 μs |     ? |       ? |    1 |   3.9063 |                    - |                - |        - |       - |  232.95 KB |           ? |
| Markdown_ToCSharp_Morion          | Markdown_ToExcel_Pptx_CSharp |    732.799 μs |   481.8186 μs | 125.1268 μs |    736.612 μs |    874.381 μs |     ? |       ? |    3 |  11.7188 |                    - |                - |   3.9063 |       - |  587.35 KB |           ? |
|                                   |                              |               |               |             |               |               |       |         |      |          |                      |                  |          |         |            |             |
| Markdown_ToHtml_Large_Markdig     | Markdown_ToHtml_LargeSpec    |    515.994 μs |   145.4072 μs |  37.7618 μs |    504.259 μs |    558.194 μs |  1.00 |    0.09 |    2 |  21.4844 |                    - |                - |  15.6250 |  5.8594 | 1031.34 KB |        1.00 |
| Markdown_ToHtml_Large_Morion      | Markdown_ToHtml_LargeSpec    |    250.878 μs |    38.9816 μs |  10.1234 μs |    251.644 μs |    262.708 μs |  0.49 |    0.04 |    1 |  18.0664 |                    - |                - |  10.2539 |  1.9531 |  912.92 KB |        0.89 |
|                                   |                              |               |               |             |               |               |       |         |      |          |                      |                  |          |         |            |             |
| Markdown_ToHtml_Markdig           | Markdown_ToHtml_RichDoc      |      9.610 μs |     0.6704 μs |   0.1038 μs |      9.621 μs |      9.711 μs |  1.00 |    0.01 |    1 |   0.5493 |                    - |                - |   0.0153 |       - |   27.06 KB |        1.00 |
| Markdown_ToHtml_Morion            | Markdown_ToHtml_RichDoc      |     13.327 μs |     2.7706 μs |   0.7195 μs |     13.147 μs |     14.114 μs |  1.39 |    0.07 |    2 |   0.9308 |                    - |                - |        - |       - |   46.34 KB |        1.71 |
|                                   |                              |               |               |             |               |               |       |         |      |          |                      |                  |          |         |            |             |
| Markdown_ToPdf_MarkdigQuestPdf    | Markdown_ToPdf_RichDoc       |  1,656.000 μs |   273.6577 μs |  42.3488 μs |  1,665.540 μs |  1,692.006 μs |  1.00 |    0.03 |    2 |   3.9063 |                    - |                - |        - |       - |  197.17 KB |        1.00 |
| Markdown_ToPdf_Morion             | Markdown_ToPdf_RichDoc       |    248.650 μs |   211.4906 μs |  54.9234 μs |    239.052 μs |    320.493 μs |  0.15 |    0.03 |    1 |   4.8828 |                    - |                - |        - |       - |  259.13 KB |        1.31 |
|                                   |                              |               |               |             |               |               |       |         |      |          |                      |                  |          |         |            |             |
| Markdown_ToWord_MarkdigOpenXmlSdk | Markdown_ToWord_RichDoc      |     72.531 μs |     7.0007 μs |   1.8181 μs |     72.065 μs |     74.408 μs |  1.00 |    0.03 |    1 |   2.4414 |                    - |                - |        - |       - |  131.75 KB |        1.00 |
| Markdown_ToWord_Morion            | Markdown_ToWord_RichDoc      |    252.198 μs |   304.1403 μs |  78.9843 μs |    221.592 μs |    355.978 μs |  3.48 |    1.00 |    2 |   2.9297 |                    - |                - |        - |       - |  171.77 KB |        1.30 |
|                                   |                              |               |               |             |               |               |       |         |      |          |                      |                  |          |         |            |             |
| Reverse_DocxToMd_OpenXmlSdk       | Reverse_DocxToMarkdown       |  5,307.815 μs |   696.4326 μs | 180.8613 μs |  5,319.413 μs |  5,485.682 μs |  1.00 |    0.04 |    2 |  62.5000 |                    - |                - |  39.0625 |       - | 3373.51 KB |        1.00 |
| Reverse_DocxToMd_Morion           | Reverse_DocxToMarkdown       |  1,743.682 μs |   803.5413 μs | 208.6771 μs |  1,700.331 μs |  1,950.777 μs |  0.33 |    0.04 |    1 |  54.6875 |                    - |                - |  39.0625 |  7.8125 | 3024.87 KB |        0.90 |
|                                   |                              |               |               |             |               |               |       |         |      |          |                      |                  |          |         |            |             |
| Reverse_PdfToMd_PdfPig            | Reverse_PdfToMarkdown        | 13,056.025 μs | 1,949.1733 μs | 506.1941 μs | 12,871.572 μs | 13,690.200 μs |  1.00 |    0.05 |    2 | 375.0000 |                    - |                - | 281.2500 | 93.7500 | 18747.9 KB |        1.00 |
| Reverse_PdfToMd_Morion            | Reverse_PdfToMarkdown        |  2,858.219 μs |    80.5103 μs |  20.9083 μs |  2,866.509 μs |  2,879.680 μs |  0.22 |    0.01 |    1 |  70.3125 |                    - |                - |  54.6875 |       - |  3535.8 KB |        0.19 |
