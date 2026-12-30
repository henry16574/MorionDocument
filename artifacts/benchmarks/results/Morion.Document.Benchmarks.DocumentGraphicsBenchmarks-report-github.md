```

BenchmarkDotNet v0.15.8, Windows 11 (10.0.26300.10253)
AMD Ryzen 7 9800X3D 4.70GHz, 1 CPU, 16 logical and 8 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  Job-IJPESX : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4

IterationCount=5  LaunchCount=1  WarmupCount=3  

```
| Method                                    | Categories                           | Mean      | Error      | StdDev    | Median    | P95       | Ratio | RatioSD | Rank | Gen0     | Completed Work Items | Lock Contentions | Gen1     | Gen2     | Allocated   | Alloc Ratio |
|------------------------------------------ |------------------------------------- |----------:|-----------:|----------:|----------:|----------:|------:|--------:|-----:|---------:|---------------------:|-----------------:|---------:|---------:|------------:|------------:|
| PixelDiff_150Dpi_SkiaSharp                | PdfPixelDiff_150Dpi_Heatmap          | 25.385 ms |  3.0509 ms | 0.7923 ms | 25.522 ms | 26.091 ms |  1.00 |    0.04 |    2 |        - |                    - |                - |        - |        - |  3010.22 KB |        1.00 |
| PixelDiff_150Dpi_MorionGraphics           | PdfPixelDiff_150Dpi_Heatmap          |  7.571 ms |  1.1184 ms | 0.2905 ms |  7.665 ms |  7.868 ms |  0.30 |    0.01 |    1 |        - |                    - |                - |        - |        - |    117.3 KB |        0.04 |
|                                           |                                      |           |            |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_DashboardJpeg_SkiaSharp         | PdfRasterize_Dashboard_150Dpi_Jpeg   | 13.660 ms |  5.2241 ms | 0.8084 ms | 13.917 ms | 14.268 ms |  1.00 |    0.08 |    2 |        - |                    - |                - |        - |        - |   124.69 KB |        1.00 |
| Rasterize_DashboardJpeg_MorionGraphics    | PdfRasterize_Dashboard_150Dpi_Jpeg   |  8.680 ms |  0.6959 ms | 0.1807 ms |  8.796 ms |  8.814 ms |  0.64 |    0.04 |    1 |        - |                    - |                - |        - |        - |   172.02 KB |        1.38 |
|                                           |                                      |           |            |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_Dashboard300Rgba_SkiaSharp      | PdfRasterize_Dashboard_300Dpi_Rgba32 | 38.035 ms |  5.6575 ms | 1.4692 ms | 38.707 ms | 39.471 ms |  1.00 |    0.05 |    2 | 153.8462 |                    - |                - | 153.8462 | 153.8462 | 34002.91 KB |        1.00 |
| Rasterize_Dashboard300Rgba_MorionGraphics | PdfRasterize_Dashboard_300Dpi_Rgba32 |  3.225 ms |  1.0342 ms | 0.1600 ms |  3.194 ms |  3.410 ms |  0.08 |    0.00 |    1 | 234.3750 |                    - |                - | 234.3750 | 234.3750 | 33988.86 KB |        1.00 |
|                                           |                                      |           |            |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_Invoice150_SkiaSharp            | PdfRasterize_Invoice_150Dpi_Png      | 70.967 ms | 13.2429 ms | 2.0494 ms | 71.475 ms | 72.686 ms |  1.00 |    0.04 |    2 |        - |                    - |                - |        - |        - |   290.18 KB |        1.00 |
| Rasterize_Invoice150_MorionGraphics       | PdfRasterize_Invoice_150Dpi_Png      | 11.137 ms |  0.9548 ms | 0.2479 ms | 11.122 ms | 11.444 ms |  0.16 |    0.01 |    1 |        - |                    - |                - |        - |        - |   330.37 KB |        1.14 |
|                                           |                                      |           |            |           |           |           |       |         |      |          |                      |                  |          |          |             |             |
| Rasterize_Invoice96_SkiaSharp             | PdfRasterize_Invoice_96Dpi_Png       | 23.329 ms |  1.8937 ms | 0.4918 ms | 23.130 ms | 23.946 ms |  1.00 |    0.03 |    2 |        - |                    - |                - |        - |        - |   171.84 KB |        1.00 |
| Rasterize_Invoice96_MorionGraphics        | PdfRasterize_Invoice_96Dpi_Png       |  5.196 ms |  0.6483 ms | 0.1684 ms |  5.263 ms |  5.355 ms |  0.22 |    0.01 |    1 |        - |                    - |                - |        - |        - |   191.22 KB |        1.11 |
