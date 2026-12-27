```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10253)
AMD Ryzen 7 9800X3D 4.70GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  Job-IJPESX : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4

IterationCount=5  LaunchCount=1  WarmupCount=3  

```
| Method                                    | Categories                           | Mean      | Error     | StdDev    | Median    | P95       | Ratio | RatioSD | Rank | Gen0     | Completed Work Items | Lock Contentions | Gen1     | Gen2     | Allocated   | Alloc Ratio |
|------------------------------------------ |------------------------------------- |----------:|----------:|----------:|----------:|----------:|------:|--------:|-----:|---------:|---------------------:|-----------------:|---------:|---------:|------------:|------------:|
| PixelDiff_150Dpi_SkiaSharp                | PdfPixelDiff_150Dpi_Heatmap          | 26.259 ms | 2.3570 ms | 0.6121 ms | 26.118 ms | 27.010 ms |  1.00 |    0.03 |    2 |        - |                    - |                - |        - |        - |  3010.91 KB |        1.00 |
| PixelDiff_150Dpi_MorionGraphics           | PdfPixelDiff_150Dpi_Heatmap          |  7.435 ms | 0.3830 ms | 0.0995 ms |  7.442 ms |  7.551 ms |  0.28 |    0.01 |    1 |        - |                    - |                - |        - |        - |   117.38 KB |        0.04 |
|                                           |                                      |           |           |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_DashboardJpeg_SkiaSharp         | PdfRasterize_Dashboard_150Dpi_Jpeg   | 13.317 ms | 2.2235 ms | 0.3441 ms | 13.428 ms | 13.575 ms |  1.00 |    0.03 |    2 |        - |                    - |                - |        - |        - |   123.53 KB |        1.00 |
| Rasterize_DashboardJpeg_MorionGraphics    | PdfRasterize_Dashboard_150Dpi_Jpeg   |  7.009 ms | 1.5105 ms | 0.3923 ms |  7.177 ms |  7.409 ms |  0.53 |    0.03 |    1 |        - |                    - |                - |        - |        - |   170.83 KB |        1.38 |
|                                           |                                      |           |           |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_Dashboard300Rgba_SkiaSharp      | PdfRasterize_Dashboard_300Dpi_Rgba32 | 25.958 ms | 2.6851 ms | 0.4155 ms | 26.028 ms | 26.333 ms |  1.00 |    0.02 |    2 | 218.7500 |                    - |                - | 218.7500 | 218.7500 | 34003.08 KB |        1.00 |
| Rasterize_Dashboard300Rgba_MorionGraphics | PdfRasterize_Dashboard_300Dpi_Rgba32 |  3.048 ms | 0.1992 ms | 0.0517 ms |  3.058 ms |  3.101 ms |  0.12 |    0.00 |    1 | 242.1875 |                    - |                - | 242.1875 | 242.1875 | 33988.88 KB |        1.00 |
|                                           |                                      |           |           |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_Invoice150_SkiaSharp            | PdfRasterize_Invoice_150Dpi_Png      | 54.084 ms | 4.8091 ms | 0.7442 ms | 54.162 ms | 54.766 ms |  1.00 |    0.02 |    2 |        - |                    - |                - |        - |        - |   290.54 KB |        1.00 |
| Rasterize_Invoice150_MorionGraphics       | PdfRasterize_Invoice_150Dpi_Png      |  8.174 ms | 0.4070 ms | 0.1057 ms |  8.190 ms |  8.294 ms |  0.15 |    0.00 |    1 |        - |                    - |                - |        - |        - |    330.9 KB |        1.14 |
|                                           |                                      |           |           |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_Invoice96_SkiaSharp             | PdfRasterize_Invoice_96Dpi_Png       | 23.374 ms | 3.0909 ms | 0.4783 ms | 23.510 ms | 23.752 ms |  1.00 |    0.03 |    2 |        - |                    - |                - |        - |        - |   171.98 KB |        1.00 |
| Rasterize_Invoice96_MorionGraphics        | PdfRasterize_Invoice_96Dpi_Png       |  4.310 ms | 0.1745 ms | 0.0270 ms |  4.314 ms |  4.335 ms |  0.18 |    0.00 |    1 |        - |                    - |                - |        - |        - |   190.66 KB |        1.11 |
