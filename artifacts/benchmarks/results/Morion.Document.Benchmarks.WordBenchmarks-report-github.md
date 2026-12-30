```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10253)
AMD Ryzen 7 9800X3D 4.70GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  Job-IJPESX : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4

IterationCount=5  LaunchCount=1  WarmupCount=3  

```
| Method                         | Categories                    | Mean        | Error        | StdDev     | Median      | P95         | Ratio | RatioSD | Rank | Gen0     | Completed Work Items | Lock Contentions | Gen1     | Gen2     | Allocated  | Alloc Ratio |
|------------------------------- |------------------------------ |------------:|-------------:|-----------:|------------:|------------:|------:|--------:|-----:|---------:|---------------------:|-----------------:|---------:|---------:|-----------:|------------:|
| Word_Create_200Rows_OpenXmlSdk | Word_Create_Large_200Rows     | 1,675.02 μs |   223.985 μs |  34.662 μs | 1,661.28 μs | 1,716.92 μs |  1.00 |    0.03 |    2 | 109.3750 |                    - |                - | 109.3750 | 109.3750 | 1569.87 KB |        1.00 |
| Word_Create_200Rows_Morion     | Word_Create_Large_200Rows     |    73.23 μs |     1.044 μs |   0.162 μs |    73.20 μs |    73.41 μs |  0.04 |    0.00 |    1 |   1.5869 |                    - |                - |   0.2441 |        - |   79.26 KB |        0.05 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Create_20Rows_OpenXmlSdk  | Word_Create_Report_20Rows     |   226.38 μs |    12.523 μs |   3.252 μs |   226.99 μs |   230.20 μs |  1.00 |    0.02 |    2 |   4.8828 |                    - |                - |   1.9531 |        - |  246.61 KB |        1.00 |
| Word_Create_20Rows_Morion      | Word_Create_Report_20Rows     |    23.26 μs |     0.425 μs |   0.110 μs |    23.32 μs |    23.35 μs |  0.10 |    0.00 |    1 |   0.5188 |                    - |                - |        - |        - |    26.7 KB |        0.11 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Merge_5Docs_OpenXmlSdk    | Word_Merge_5Documents         | 3,779.60 μs |   908.382 μs | 235.904 μs | 3,883.93 μs | 3,983.30 μs |  1.00 |    0.08 |    2 |  31.2500 |                    - |                - |  15.6250 |        - | 1783.67 KB |        1.00 |
| Word_Merge_5Docs_Morion        | Word_Merge_5Documents         |   834.06 μs |   437.783 μs |  67.747 μs |   836.68 μs |   903.36 μs |  0.22 |    0.02 |    1 |  35.1563 |                    - |                - |  23.4375 |        - | 1834.76 KB |        1.03 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Read_200Rows_OpenXmlSdk   | Word_Read_ExtractText_200Rows | 3,417.17 μs |    34.982 μs |   5.414 μs | 3,417.69 μs | 3,422.16 μs |  1.00 |    0.00 |    2 |  46.8750 |                    - |                - |  31.2500 |        - |  2297.7 KB |        1.00 |
| Word_Read_200Rows_Morion       | Word_Read_ExtractText_200Rows | 1,163.23 μs |   868.609 μs | 225.575 μs | 1,058.68 μs | 1,459.56 μs |  0.34 |    0.06 |    1 |  46.8750 |                    - |                - |  31.2500 |        - | 2486.77 KB |        1.08 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Read_20Rows_OpenXmlSdk    | Word_Read_ExtractText_20Rows  | 1,044.83 μs |   894.000 μs | 138.347 μs | 1,003.29 μs | 1,211.05 μs |  1.01 |    0.16 |    2 |   7.8125 |                    - |                - |        - |        - |  502.02 KB |        1.00 |
| Word_Read_20Rows_Morion        | Word_Read_ExtractText_20Rows  |   182.10 μs |   119.757 μs |  18.533 μs |   175.28 μs |   204.61 μs |  0.18 |    0.03 |    1 |   9.7656 |                    - |                - |   3.9063 |        - |  514.54 KB |        1.02 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Template_Bind_OpenXmlSdk  | Word_Template_Bind_25Items    |   980.61 μs | 1,768.072 μs | 459.163 μs | 1,010.04 μs | 1,472.23 μs |  1.23 |    0.82 |    2 |   3.9063 |                    - |                - |        - |        - |  363.27 KB |        1.00 |
| Word_Template_Bind_Morion      | Word_Template_Bind_25Items    |   189.84 μs |    67.774 μs |  17.601 μs |   186.43 μs |   209.49 μs |  0.24 |    0.12 |    1 |   7.8125 |                    - |                - |   1.9531 |        - |  405.81 KB |        1.12 |
