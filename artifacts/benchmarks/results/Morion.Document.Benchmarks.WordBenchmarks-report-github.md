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
| Word_Create_200Rows_OpenXmlSdk | Word_Create_Large_200Rows     | 2,156.85 μs | 1,430.059 μs | 371.382 μs | 1,988.89 μs | 2,626.31 μs |  1.02 |    0.22 |    2 | 121.0938 |                    - |                - | 121.0938 | 121.0938 | 1569.88 KB |        1.00 |
| Word_Create_200Rows_Morion     | Word_Create_Large_200Rows     |    75.52 μs |     4.409 μs |   1.145 μs |    75.96 μs |    76.62 μs |  0.04 |    0.01 |    1 |   1.5869 |                    - |                - |   0.2441 |        - |   79.26 KB |        0.05 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Create_20Rows_OpenXmlSdk  | Word_Create_Report_20Rows     |   267.63 μs |    97.062 μs |  25.207 μs |   270.83 μs |   296.13 μs |  1.01 |    0.12 |    2 |   4.8828 |                    - |                - |   1.9531 |        - |  246.61 KB |        1.00 |
| Word_Create_20Rows_Morion      | Word_Create_Report_20Rows     |    23.64 μs |     3.535 μs |   0.918 μs |    23.32 μs |    24.63 μs |  0.09 |    0.01 |    1 |   0.5188 |                    - |                - |        - |        - |    26.7 KB |        0.11 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Merge_5Docs_OpenXmlSdk    | Word_Merge_5Documents         | 4,040.85 μs | 1,070.969 μs | 278.127 μs | 3,867.10 μs | 4,358.58 μs |  1.00 |    0.09 |    2 |  31.2500 |                    - |                - |  15.6250 |        - | 1783.68 KB |        1.00 |
| Word_Merge_5Docs_Morion        | Word_Merge_5Documents         |   861.74 μs |   445.262 μs |  68.905 μs |   876.37 μs |   919.12 μs |  0.21 |    0.02 |    1 |  35.1563 |                    - |                - |  23.4375 |        - | 1834.76 KB |        1.03 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Read_200Rows_OpenXmlSdk   | Word_Read_ExtractText_200Rows | 5,091.78 μs | 2,460.575 μs | 639.004 μs | 5,233.66 μs | 5,767.07 μs |  1.01 |    0.17 |    2 |  31.2500 |                    - |                - |        - |        - | 2297.92 KB |        1.00 |
| Word_Read_200Rows_Morion       | Word_Read_ExtractText_200Rows | 1,421.04 μs | 1,368.074 μs | 355.285 μs | 1,252.49 μs | 1,814.42 μs |  0.28 |    0.07 |    1 |  46.8750 |                    - |                - |  31.2500 |        - | 2602.98 KB |        1.13 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Read_20Rows_OpenXmlSdk    | Word_Read_ExtractText_20Rows  | 1,050.90 μs |   246.221 μs |  63.943 μs | 1,050.25 μs | 1,129.88 μs |  1.00 |    0.08 |    2 |   7.8125 |                    - |                - |        - |        - |  502.02 KB |        1.00 |
| Word_Read_20Rows_Morion        | Word_Read_ExtractText_20Rows  |   299.17 μs |    66.765 μs |  17.339 μs |   305.90 μs |   314.54 μs |  0.29 |    0.02 |    1 |   9.7656 |                    - |                - |   3.9063 |        - |  527.48 KB |        1.05 |
|                                |                               |             |              |            |             |             |       |         |      |          |                      |                  |          |          |            |             |
| Word_Template_Bind_OpenXmlSdk  | Word_Template_Bind_25Items    |   597.86 μs | 1,594.227 μs | 246.708 μs |   506.32 μs |   897.53 μs |  1.11 |    0.53 |    2 |   3.9063 |                    - |                - |        - |        - |  372.84 KB |        1.00 |
| Word_Template_Bind_Morion      | Word_Template_Bind_25Items    |   199.89 μs |    59.455 μs |  15.440 μs |   201.04 μs |   215.39 μs |  0.37 |    0.11 |    1 |   7.8125 |                    - |                - |   1.9531 |        - |  405.81 KB |        1.09 |
