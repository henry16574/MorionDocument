```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10253)
AMD Ryzen 7 9800X3D 4.70GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  Job-IJPESX : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4

IterationCount=5  LaunchCount=1  WarmupCount=3  

```
| Method                                | Categories                       | Mean         | Error         | StdDev      | Median       | P95          | Ratio | RatioSD | Rank | Gen0    | Completed Work Items | Lock Contentions | Gen1    | Allocated  | Alloc Ratio |
|-------------------------------------- |--------------------------------- |-------------:|--------------:|------------:|-------------:|-------------:|------:|--------:|-----:|--------:|---------------------:|-----------------:|--------:|-----------:|------------:|
| Math_Omml_ExtractRuns_OpenXmlSdk      | Math_Omml_Decode_12Presets       |   180.524 μs |    12.8890 μs |   1.9946 μs |   180.247 μs |   182.789 μs |  1.00 |    0.01 |    2 |  8.0566 |                    - |                - |  0.4883 |  397.56 KB |        1.00 |
| Math_OmmlToLatex_12Presets_Morion     | Math_Omml_Decode_12Presets       |    16.486 μs |     8.9978 μs |   2.3367 μs |    16.314 μs |    19.524 μs |  0.09 |    0.01 |    1 |  0.9308 |                    - |                - |       - |   45.88 KB |        0.12 |
|                                       |                                  |              |               |             |              |              |       |         |      |         |                      |                  |         |            |             |
| Math_Omml_ParseDom_OpenXmlSdk         | Math_Omml_Encode_12Presets       |     9.636 μs |     3.4444 μs |   0.8945 μs |     9.214 μs |    10.796 μs |  1.01 |    0.12 |    1 |  2.5635 |                    - |                - |  0.0916 |  126.09 KB |        1.00 |
| Math_LatexToOmml_12Presets_Morion     | Math_Omml_Encode_12Presets       |     9.344 μs |     0.3701 μs |   0.0573 μs |     9.339 μs |     9.407 μs |  0.98 |    0.08 |    1 |  0.8698 |                    - |                - |       - |   43.03 KB |        0.34 |
|                                       |                                  |              |               |             |              |              |       |         |      |         |                      |                  |         |            |             |
| Math_ApplyPdfEquations_Morion         | Math_PdfVectorEquations_4Presets |   172.465 μs |   179.3062 μs |  46.5652 μs |   160.033 μs |   234.994 μs |     ? |       ? |    1 |  3.9063 |                    - |                - |       - |  203.86 KB |           ? |
|                                       |                                  |              |               |             |              |              |       |         |      |         |                      |                  |         |            |             |
| PowerPoint_Create_10Slides_OpenXmlSdk | PowerPoint_Create_10Slides       |   445.455 μs |    34.9483 μs |   5.4083 μs |   445.062 μs |   450.934 μs |  1.00 |    0.02 |    2 |  9.7656 |                    - |                - |  3.9063 |     533 KB |        1.00 |
| PowerPoint_Create_10Slides_Morion     | PowerPoint_Create_10Slides       |   139.802 μs |     5.8583 μs |   0.9066 μs |   139.534 μs |   140.885 μs |  0.31 |    0.00 |    1 |  1.4648 |                    - |                - |       - |   82.24 KB |        0.15 |
|                                       |                                  |              |               |             |              |              |       |         |      |         |                      |                  |         |            |             |
| PowerPoint_Create_30Slides_OpenXmlSdk | PowerPoint_Create_30Slides       | 1,459.909 μs |   274.6857 μs |  71.3350 μs | 1,436.661 μs | 1,548.697 μs |  1.00 |    0.06 |    2 | 27.3438 |                    - |                - | 21.4844 | 1460.32 KB |        1.00 |
| PowerPoint_Create_30Slides_Morion     | PowerPoint_Create_30Slides       |   321.386 μs |    10.6376 μs |   2.7625 μs |   320.724 μs |   324.926 μs |  0.22 |    0.01 |    1 |  3.4180 |                    - |                - |       - |  169.63 KB |        0.12 |
|                                       |                                  |              |               |             |              |              |       |         |      |         |                      |                  |         |            |             |
| PowerPoint_Read_10Slides_OpenXmlSdk   | PowerPoint_Read_10Slides         | 1,901.584 μs |   270.0948 μs |  41.7975 μs | 1,894.599 μs | 1,949.212 μs |  1.00 |    0.03 |    2 | 31.2500 |                    - |                - |  7.8125 | 1877.66 KB |        1.00 |
| PowerPoint_Read_10Slides_Morion       | PowerPoint_Read_10Slides         |   459.110 μs |   136.8624 μs |  35.5427 μs |   443.860 μs |   498.308 μs |  0.24 |    0.02 |    1 | 27.3438 |                    - |                - |  1.9531 | 1399.77 KB |        0.75 |
|                                       |                                  |              |               |             |              |              |       |         |      |         |                      |                  |         |            |             |
| PowerPoint_Read_30Slides_OpenXmlSdk   | PowerPoint_Read_30Slides         | 4,368.782 μs | 1,190.7852 μs | 309.2431 μs | 4,188.461 μs | 4,775.653 μs |  1.00 |    0.09 |    2 | 78.1250 |                    - |                - | 31.2500 | 4403.69 KB |        1.00 |
| PowerPoint_Read_30Slides_Morion       | PowerPoint_Read_30Slides         | 1,285.216 μs |   874.7624 μs | 135.3705 μs | 1,330.013 μs | 1,386.061 μs |  0.30 |    0.03 |    1 | 54.6875 |                    - |                - | 39.0625 | 3035.61 KB |        0.69 |
