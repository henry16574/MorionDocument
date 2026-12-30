param(
    [string]$DataJsPath = "",
    [string]$AssetsDir = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($DataJsPath)) {
    $DataJsPath = Join-Path $PSScriptRoot "benchmarks-data.js"
}
if ([string]::IsNullOrWhiteSpace($AssetsDir)) {
    $AssetsDir = Join-Path $PSScriptRoot "assets"
}

if (-not (Test-Path $DataJsPath)) {
    throw "Benchmark data JS not found: $DataJsPath"
}
if (-not (Test-Path $AssetsDir)) {
    New-Item -ItemType Directory -Path $AssetsDir -Force | Out-Null
}

Add-Type -AssemblyName System.Web.Extensions
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$inv = [System.Globalization.CultureInfo]::InvariantCulture

$raw = [System.IO.File]::ReadAllText($DataJsPath, [System.Text.Encoding]::UTF8)
$idx = $raw.IndexOf('{')
$end = $raw.LastIndexOf('}')
if ($idx -lt 0 -or $end -le $idx) {
    throw "Invalid JSON payload inside $DataJsPath"
}

$ser = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$ser.MaxJsonLength = 64MB
$data = $ser.DeserializeObject($raw.Substring($idx, $end - $idx + 1))
$compared = @($data['speed']['scenarios'] | Where-Object { $_['hasBaseline'] -eq $true })
if ($compared.Count -eq 0) {
    Write-Warning "No compared scenarios found in $DataJsPath; skipping SVG chart generation until BenchmarkDotNet runs."
    return
}

$totalCompared = $compared.Count
$fasterCount = @($compared | Where-Object { [double]$_['bestMorionSpeedup'] -ge 1.0 }).Count

function Get-GeoMean {
    param([double[]]$Values)
    if ($Values.Length -eq 0) { return 1.0 }
    $sumLog = 0.0
    foreach ($v in $Values) {
        $sumLog += [Math]::Log([Math]::Max(0.001, $v))
    }
    return [Math]::Exp($sumLog / $Values.Length)
}

function Format-SpeedupLabel {
    param([double]$Value)
    if ($Value -lt 1.0) {
        return [string]::Format($inv, "{0:0.00}×", $Value)
    }
    if ($Value -ge 10.0) {
        return [string]::Format($inv, "{0:0.1}×", $Value)
    }
    return [string]::Format($inv, "{0:0.00}×", $Value)
}

function Format-RangeShort {
    param([double]$MinVal, [double]$MaxVal)
    $minStr = if ($MinVal -lt 1.0) { [string]::Format($inv, "{0:0.00}", $MinVal) } elseif ($MinVal -lt 10.0) { [string]::Format($inv, "{0:0.0}", $MinVal) } else { [string]::Format($inv, "{0:0}", $MinVal) }
    $maxStr = if ($MaxVal -lt 1.0) { [string]::Format($inv, "{0:0.00}", $MaxVal) } elseif ($MaxVal -lt 10.0) { [string]::Format($inv, "{0:0.0}", $MaxVal) } else { [string]::Format($inv, "{0:0}", $MaxVal) }
    if ($minStr -eq $maxStr) {
        return "${minStr}×"
    }
    return "${minStr}–${maxStr}×"
}

function Format-UsCompact {
    param([double]$Us)
    if ($Us -ge 1000000.0) {
        return [string]::Format($inv, "{0:0.00} s", $Us / 1000000.0)
    }
    if ($Us -ge 1000.0) {
        return [string]::Format($inv, "{0:0.00} ms", $Us / 1000.0)
    }
    if ($Us -ge 100.0) {
        return [string]::Format($inv, "{0:0} μs", $Us)
    }
    if ($Us -ge 1.0) {
        return [string]::Format($inv, "{0:0.1} μs", $Us)
    }
    return [string]::Format($inv, "{0:0} ns", $Us * 1000.0)
}

function Escape-Xml {
    param([string]$Text)
    return $Text.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Get-BestMorionRow {
    param([hashtable]$Scenario)
    $rows = @($Scenario['rows'] | Where-Object { $_['isMorion'] -eq $true -and $null -ne $_['meanUs'] })
    if ($rows.Count -eq 0) { return $null }
    return ($rows | Sort-Object { [double]$_['meanUs'] } | Select-Object -First 1)
}

function Get-BaselineRow {
    param([hashtable]$Scenario)
    $rows = @($Scenario['rows'] | Where-Object { $_['isBaseline'] -eq $true -and $null -ne $_['meanUs'] })
    if ($rows.Count -eq 0) { return $null }
    return $rows[0]
}

# --- Panel 1 Data: Category GeoMean across all 7 domains ---
$domainDefs = @(
    @{ id = 'pdf';          en1 = 'PDF 1.7/2.0'; en2 = 'vs Quest/Pig'; zh1 = 'PDF 引擎';     zh2 = '對比 Quest/Pig' }
    @{ id = 'graphics';     en1 = 'Zero-Skia';   en2 = 'Raster & Diff'; zh1 = '純軟光柵化';  zh2 = '對比 SkiaSharp' }
    @{ id = 'word';         en1 = 'Word';        en2 = '(.docx)';      zh1 = 'Word 文件';    zh2 = '(.docx)' }
    @{ id = 'spreadsheet';  en1 = 'Excel &';     en2 = '10k Stream';   zh1 = 'Excel 試算表'; zh2 = '與萬列串流' }
    @{ id = 'presentation'; en1 = 'PowerPoint';  en2 = '(.pptx)';      zh1 = 'PowerPoint';   zh2 = '簡報引擎' }
    @{ id = 'math';         en1 = 'Math &';      en2 = 'OMML';         zh1 = '數學公式';     zh2 = '與 OMML' }
    @{ id = 'markdown';     en1 = 'Markdown';    en2 = 'Bridge';       zh1 = '雙向橋接';     zh2 = 'Markdown' }
)

$catStats = New-Object System.Collections.Generic.List[hashtable]
foreach ($def in $domainDefs) {
    $items = @($compared | Where-Object { [string]$_['group'] -eq $def.id })
    if ($items.Count -eq 0) { continue }
    $vals = [double[]]@($items | ForEach-Object { [double]$_['bestMorionSpeedup'] })
    $geo = Get-GeoMean $vals
    $minV = ($vals | Measure-Object -Minimum).Minimum
    $maxV = ($vals | Measure-Object -Maximum).Maximum
    $catStats.Add(@{
        id        = $def.id
        en1       = $def.en1
        en2       = $def.en2
        zh1       = $def.zh1
        zh2       = $def.zh2
        count     = $items.Count
        geo       = $geo
        rangeStr  = Format-RangeShort -MinVal $minV -MaxVal $maxV
        isOverall = $false
    })
}

$sortedCats = @($catStats | Sort-Object -Property { [double]$_['geo'] } -Descending)
$catStats = New-Object System.Collections.Generic.List[hashtable]
foreach ($c in $sortedCats) { $catStats.Add($c) }

$allVals = [double[]]@($compared | ForEach-Object { [double]$_['bestMorionSpeedup'] })
$overallGeo = Get-GeoMean $allVals
$catStats.Add(@{
    id        = 'overall'
    en1       = 'Overall'
    en2       = "($totalCompared tests)"
    zh1       = '總幾何平均'
    zh2       = "($totalCompared 場景)"
    count     = $totalCompared
    geo       = $overallGeo
    rangeStr  = "$fasterCount/$totalCompared"
    isOverall = $true
})

# --- Scenario Display Labels for Panels 2 & 3 ---
$scenarioLabels = @{
    'Pdf_Invoice_1Page'                    = @{ en = 'PDF Invoice 1p (vs QuestPDF)';        zh = 'PDF 單頁發票 (vs QuestPDF)' }
    'Pdf_Report_100Rows'                   = @{ en = 'PDF Report 100r (vs QuestPDF)';       zh = 'PDF 100 列報表 (vs QuestPDF)' }
    'Pdf_Report_500Rows'                   = @{ en = 'PDF Report 500r (vs QuestPDF)';       zh = 'PDF 500 列報表 (vs QuestPDF)' }
    'Pdf_Dashboard_12Cards'                = @{ en = 'PDF KPI Dashboard (vs QuestPDF)';     zh = 'PDF 儀表板卡片 (vs QuestPDF)' }
    'Pdf_Unicode_Cjk_EmbeddedFont'         = @{ en = 'PDF CJK Subset Font (vs QuestPDF)';   zh = 'PDF 繁中子集字型 (vs QuestPDF)' }
    'Pdf_Read_1Page_Invoice'               = @{ en = 'PDF Read 1p (vs PdfPig)';             zh = 'PDF 單頁解析 (vs PdfPig)' }
    'Pdf_Read_100Rows_Report'              = @{ en = 'PDF Read 100r (vs PdfPig)';           zh = 'PDF 100 列解析 (vs PdfPig)' }
    'Pdf_Read_500Rows_Report'              = @{ en = 'PDF Read 500r (vs PdfPig)';           zh = 'PDF 500 列解析 (vs PdfPig)' }
    'PdfRasterize_Invoice_96Dpi_Png'       = @{ en = 'Raster 96 DPI PNG (vs SkiaSharp)';    zh = '96 DPI PNG 光柵化 (vs Skia)' }
    'PdfRasterize_Invoice_150Dpi_Png'      = @{ en = 'Raster 150 DPI PNG (vs SkiaSharp)';   zh = '150 DPI PNG 光柵化 (vs Skia)' }
    'PdfRasterize_Dashboard_150Dpi_Jpeg'   = @{ en = 'Raster 150 DPI JPEG (vs SkiaSharp)';  zh = '150 DPI JPEG 光柵化 (vs Skia)' }
    'PdfRasterize_Dashboard_300Dpi_Rgba32' = @{ en = 'Raster 300 DPI RGBA (vs SkiaSharp)';  zh = '300 DPI RGBA 光柵化 (vs Skia)' }
    'PdfPixelDiff_150Dpi_Heatmap'          = @{ en = 'PixelDiff 150 DPI (vs SkiaSharp)';    zh = '150 DPI 像素差異熱圖 (vs Skia)' }
    'Word_Create_Report_20Rows'            = @{ en = 'Word Create 20r (vs OpenXml)';        zh = 'Word 建立 20 列 (vs OpenXml)' }
    'Word_Create_Large_200Rows'            = @{ en = 'Word Create 200r (vs OpenXml)';       zh = 'Word 建立 200 列 (vs OpenXml)' }
    'Word_Read_ExtractText_200Rows'        = @{ en = 'Word Read 200r (vs OpenXml)';         zh = 'Word 讀取 200 列 (vs OpenXml)' }
    'Word_Merge_5Documents'                = @{ en = 'Word Merge 5 Docs (vs OpenXml)';      zh = 'Word 合併 5 份文件 (vs OpenXml)' }
    'Word_Template_Bind_25Items'           = @{ en = 'Word Mustache 25r (vs OpenXml)';      zh = 'Word 範本綁定 25 列 (vs OpenXml)' }
    'Excel_Create_500Rows'                 = @{ en = 'Excel DOM 500r (vs OpenXml)';         zh = 'Excel DOM 500 列 (vs OpenXml)' }
    'Excel_Read_500Rows'                   = @{ en = 'Excel Read 500r (vs OpenXml)';        zh = 'Excel 讀取 500 列 (vs OpenXml)' }
    'Excel_StreamWrite_10kRows'            = @{ en = 'Excel StreamWrite 10k (vs OpenXml)';  zh = 'Excel 萬列串流寫入 (vs OpenXml)' }
    'Excel_StreamRead_10kRows'             = @{ en = 'Excel StreamRead 10k (vs OpenXml)';   zh = 'Excel 萬列串流讀取 (vs OpenXml)' }
    'PowerPoint_Create_30Slides'           = @{ en = 'PPTX Create 30s (vs OpenXml)';        zh = 'PPTX 建立 30 頁 (vs OpenXml)' }
    'PowerPoint_Read_30Slides'             = @{ en = 'PPTX Read 30s (vs OpenXml)';          zh = 'PPTX 讀取 30 頁 (vs OpenXml)' }
    'Math_Omml_Encode_12Presets'           = @{ en = 'OMML 12 Equations (vs OpenXml)';      zh = 'OMML 12 組公式轉換 (vs OpenXml)' }
    'Markdown_ToHtml_LargeSpec'            = @{ en = 'MD → HTML5 Large (vs Markdig)';       zh = 'MD → HTML5 大型規格 (vs Markdig)' }
    'Markdown_ToPdf_RichDoc'               = @{ en = 'MD → PDF Rich (vs Markdig+Quest)';    zh = 'MD → PDF 複合排版 (vs QuestPDF)' }
    'Markdown_ToWord_RichDoc'              = @{ en = 'MD → Word Rich (vs Markdig+OXML)';    zh = 'MD → Word 複合排版 (vs OpenXml)' }
    'Reverse_DocxToMarkdown'               = @{ en = 'DOCX → Markdown (vs OpenXml)';        zh = 'DOCX → Markdown 逆向 (vs OpenXml)' }
    'Reverse_PdfToMarkdown'                = @{ en = 'PDF → Markdown (vs PdfPig)';          zh = 'PDF → Markdown 逆向 (vs PdfPig)' }
}

function Build-PanelRows {
    param([object[]]$SourceScenarios, [string[]]$PreferredNames, [string]$SummaryEn, [string]$SummaryZh)
    $selected = New-Object System.Collections.Generic.List[hashtable]
    $byName = @{}
    foreach ($sc in $SourceScenarios) {
        $byName[[string]$sc['scenario']] = $sc
    }

    foreach ($pn in $PreferredNames) {
        if ($byName.ContainsKey($pn)) {
            $sc = $byName[$pn]
            $mo = Get-BestMorionRow $sc
            $ba = Get-BaselineRow $sc
            if ($null -ne $mo -and $null -ne $ba) {
                $lbl = if ($scenarioLabels.ContainsKey($pn)) { $scenarioLabels[$pn] } else { @{ en = $pn; zh = $pn } }
                $sp = [double]$ba['meanUs'] / [Math]::Max(0.001, [double]$mo['meanUs'])
                $selected.Add(@{
                    scenario  = $pn
                    en        = $lbl.en
                    zh        = $lbl.zh
                    moUs      = [double]$mo['meanUs']
                    baseUs    = [double]$ba['meanUs']
                    speedup   = $sp
                    isSummary = $false
                })
            }
        }
    }

    if ($selected.Count -eq 0) {
        foreach ($sc in ($SourceScenarios | Select-Object -First 10)) {
            $mo = Get-BestMorionRow $sc
            $ba = Get-BaselineRow $sc
            if ($null -eq $mo -or $null -eq $ba) { continue }
            $nm = [string]$sc['scenario']
            $lbl = if ($scenarioLabels.ContainsKey($nm)) { $scenarioLabels[$nm] } else { @{ en = $nm; zh = $nm } }
            $sp = [double]$ba['meanUs'] / [Math]::Max(0.001, [double]$mo['meanUs'])
            $selected.Add(@{
                scenario  = $nm
                en        = $lbl.en
                zh        = $lbl.zh
                moUs      = [double]$mo['meanUs']
                baseUs    = [double]$ba['meanUs']
                speedup   = $sp
                isSummary = $false
            })
        }
    }

    $sorted = @($selected | Sort-Object -Property { [double]$_['speedup'] } -Descending)
    $outList = New-Object System.Collections.Generic.List[hashtable]
    foreach ($r in $sorted) { $outList.Add($r) }

    # Compute GeoMean across ALL compared scenarios in SourceScenarios (zero cherry-picking)
    $allPanelVals = [double[]]@($SourceScenarios | ForEach-Object { [double]$_['bestMorionSpeedup'] })
    $allPanelWins = @($allPanelVals | Where-Object { $_ -ge 1.0 }).Count
    $panelGeo = Get-GeoMean $allPanelVals
    $outList.Add(@{
        scenario  = 'Panel_GeoMean'
        en        = "$SummaryEn ($allPanelWins/$($allPanelVals.Length))"
        zh        = "$SummaryZh ($allPanelWins/$($allPanelVals.Length))"
        moUs      = 0.0
        baseUs    = 0.0
        speedup   = $panelGeo
        winCount  = $allPanelWins
        totCount  = $allPanelVals.Length
        isSummary = $true
    })
    return $outList
}

$pdfGfxCompared = @($compared | Where-Object { [string]$_['group'] -in @('pdf', 'graphics') })
$panel2Preferred = @(
    'Pdf_Invoice_1Page', 'Pdf_Report_100Rows', 'Pdf_Report_500Rows', 'Pdf_Dashboard_12Cards',
    'Pdf_Unicode_Cjk_EmbeddedFont', 'Pdf_Read_1Page_Invoice', 'Pdf_Read_500Rows_Report',
    'PdfRasterize_Invoice_96Dpi_Png', 'PdfRasterize_Invoice_150Dpi_Png',
    'PdfRasterize_Dashboard_300Dpi_Rgba32', 'PdfPixelDiff_150Dpi_Heatmap'
)
$panel2Rows = Build-PanelRows -SourceScenarios $pdfGfxCompared -PreferredNames $panel2Preferred `
    -SummaryEn "PDF & Graphics GeoMean" -SummaryZh "PDF 與光柵化幾何平均"

$ooxmlMdCompared = @($compared | Where-Object { [string]$_['group'] -in @('word', 'spreadsheet', 'presentation', 'math', 'markdown') })
$panel3Preferred = @(
    'Word_Create_Report_20Rows', 'Word_Create_Large_200Rows', 'Word_Read_ExtractText_200Rows',
    'Word_Template_Bind_25Items', 'Excel_Create_500Rows', 'Excel_StreamWrite_10kRows',
    'Excel_StreamRead_10kRows', 'PowerPoint_Create_30Slides', 'Math_Omml_Encode_12Presets',
    'Markdown_ToHtml_LargeSpec', 'Markdown_ToPdf_RichDoc', 'Reverse_DocxToMarkdown'
)
$panel3Rows = Build-PanelRows -SourceScenarios $ooxmlMdCompared -PreferredNames $panel3Preferred `
    -SummaryEn "OOXML & Markdown GeoMean" -SummaryZh "OOXML 與橋接幾何平均"

function Choose-NiceAxisMax {
    param([double]$MaxObserved)
    if ($MaxObserved -le 2.5)  { return 3.0 }
    if ($MaxObserved -le 3.8)  { return 4.0 }
    if ($MaxObserved -le 5.6)  { return 6.0 }
    if ($MaxObserved -le 7.6)  { return 8.0 }
    if ($MaxObserved -le 11.5) { return 12.0 }
    if ($MaxObserved -le 15.5) { return 16.0 }
    if ($MaxObserved -le 23.0) { return 24.0 }
    if ($MaxObserved -le 31.0) { return 32.0 }
    return [Math]::Ceiling($MaxObserved / 10.0) * 10.0
}

function Build-SpeedupSvg {
    param([string]$Lang)

    $isZh = ($Lang -eq 'zh-TW')
    $W = 980
    $rowPitch = 26.5

    $p1Left = 74.0
    $p1Right = 950.0
    $p1Top = 122.0
    $p1Bottom = 308.0
    $p1Height = $p1Bottom - $p1Top

    # Dynamic log2 range for Panel 1
    $catGeoVals = [double[]]@($catStats | ForEach-Object { [double]$_['geo'] })
    $maxCatGeo = ($catGeoVals | Measure-Object -Maximum).Maximum
    $minCatGeo = ($catGeoVals | Measure-Object -Minimum).Minimum
    $p1MinPow = if ($minCatGeo -lt 0.5) { -2.0 } else { -1.0 }
    $p1MaxPow = if ($maxCatGeo -gt 16.0) { 5.0 } elseif ($maxCatGeo -gt 8.0) { 4.0 } else { 3.0 }
    $p1MinVal = [Math]::Pow(2.0, $p1MinPow)
    $p1MaxVal = [Math]::Pow(2.0, $p1MaxPow)
    $p1PowSpan = $p1MaxPow - $p1MinPow

    function ValToY1 {
        param([double]$v)
        $clamped = [Math]::Max($p1MinVal, [Math]::Min($p1MaxVal, $v))
        $norm = ([Math]::Log($clamped, 2.0) - $p1MinPow) / $p1PowSpan
        return $p1Bottom - ($norm * $p1Height)
    }

    # Panel 2 coordinates
    $p2HeaderY = 396.0
    $p2RowsStartY = 460.0
    $p2BarLeft = 248.0
    $p2BarRight = 716.0
    $p2BarW = $p2BarRight - $p2BarLeft
    $p2MaxObs = (@($panel2Rows | ForEach-Object { [double]$_['speedup'] }) | Measure-Object -Maximum).Maximum
    $p2MaxVal = Choose-NiceAxisMax $p2MaxObs

    function ValToX2 {
        param([double]$v)
        $clamped = [Math]::Max(0.0, [Math]::Min($p2MaxVal, $v))
        return $p2BarLeft + (($clamped / $p2MaxVal) * $p2BarW)
    }

    $p2BottomY = $p2RowsStartY + ($panel2Rows.Count * $rowPitch) + 18.0
    $div23Y = $p2BottomY + 14.0

    # Panel 3 coordinates
    $p3HeaderY = $div23Y + 24.0
    $p3RowsStartY = $p3HeaderY + 64.0
    $p3BarLeft = 248.0
    $p3BarRight = 716.0
    $p3BarW = $p3BarRight - $p3BarLeft
    $p3MaxObs = (@($panel3Rows | ForEach-Object { [double]$_['speedup'] }) | Measure-Object -Maximum).Maximum
    $p3MaxVal = Choose-NiceAxisMax $p3MaxObs

    function ValToX3 {
        param([double]$v)
        $clamped = [Math]::Max(0.0, [Math]::Min($p3MaxVal, $v))
        return $p3BarLeft + (($clamped / $p3MaxVal) * $p3BarW)
    }

    $p3BottomY = $p3RowsStartY + ($panel3Rows.Count * $rowPitch) + 18.0
    $footerY1 = $p3BottomY + 24.0
    $footerY2 = $footerY1 + 17.0
    $H = [int][Math]::Ceiling($footerY2 + 18.0)

    $cpuShort = if ($data['environment'] -and $data['environment']['cpu']) {
        ([string]$data['environment']['cpu']).Split(',')[0].Trim()
    } else {
        "x64 RyuJIT"
    }
    $overallStr = Format-SpeedupLabel $overallGeo
    $p2SumRow = $panel2Rows[$panel2Rows.Count - 1]
    $p3SumRow = $panel3Rows[$panel3Rows.Count - 1]

    $title = if ($isZh) {
        "Morion Document v1.1.0 效能基準 — 純 .NET 10 NativeAOT 對比 Open XML SDK / QuestPDF / PdfPig / SkiaSharp / Markdig"
    } else {
        "Morion Document v1.1.0 Benchmarks — Pure .NET 10 NativeAOT vs Open XML SDK / QuestPDF / PdfPig / SkiaSharp / Markdig"
    }
    $subtitle = if ($isZh) {
        "$cpuShort · .NET 10 Release · BenchmarkDotNet（全部 $totalCompared 個對比場景：$fasterCount/$totalCompared 快於或持平外部基準 · 總幾何平均 $overallStr）"
    } else {
        "$cpuShort · .NET 10 Release · BenchmarkDotNet ($fasterCount/$totalCompared compared scenarios >= external baseline · Overall GeoMean $overallStr)"
    }

    $p1Title = if ($isZh) {
        "1. 七大文件領域幾何平均加速比（全部 $totalCompared 個外部基準對比場景 · log₂ 刻度 · 1.0× = 外部基準）"
    } else {
        "1. Category Geometric Mean Speedup Across All 7 Domains (All $totalCompared Compared Scenarios · log₂ scale · 1.0× = Baseline)"
    }
    $p2Title = if ($isZh) {
        "2. PDF 1.7/2.0 排版解析與零 Skia 光柵化：Morion 對比 QuestPDF / PdfPig / SkiaSharp CPU（1.0× = 外部基準）"
    } else {
        "2. PDF 1.7/2.0 Engine & Zero-Skia Graphics Rasterizer: Morion vs QuestPDF / PdfPig / SkiaSharp CPU (1.0× = Baseline)"
    }
    $p3Title = if ($isZh) {
        "3. OOXML（Word / Excel 萬列串流 / PPTX / OMML）與雙向 Markdown 橋接：Morion 對比 Open XML SDK / Markdig"
    } else {
        "3. OOXML (Word / Excel 10k Stream / PPTX / OMML) & Markdown Bridge: Morion vs Open XML SDK / Markdig"
    }

    $legMorion = if ($isZh) { "Morion 純 .NET 10 引擎 (較快 ≥ 1.0×)" } else { "Morion Pure .NET 10 (Faster ≥ 1.0×)" }
    $legSlower = if ($isZh) { "外部基準較快 (< 1.0×)" } else { "External Baseline Faster (< 1.0×)" }
    $legBase   = if ($isZh) { "外部基準函式庫 (1.0× Baseline)" } else { "External Baseline Library (1.0×)" }
    $colTimeHdr = if ($isZh) { "Morion vs 基準耗時" } else { "Morion vs Baseline Time" }

    $footer1 = if ($isZh) {
        "註：所有數據皆由 BenchmarkDotNet (-c Release, [MemoryDiagnoser], [ThreadingDiagnoser]) 實測產出；所有輸出皆通過 OpenXmlValidator (Microsoft365) 與 PSNR/SSIM 保真度硬閘門。"
    } else {
        "Note: All figures measured via BenchmarkDotNet (-c Release, [MemoryDiagnoser], [ThreadingDiagnoser]); outputs verified via Microsoft365 OpenXmlValidator & PSNR/SSIM fidelity gates."
    }
    $footer2 = if ($isZh) {
        "完整 6 大套件明細（含 Median P50、P95、StdDev、Gen0/1/2、Alloc Ratio、多核心批次吞吐量與 Trade-off 分析）請見 BENCHMARKS.zh-TW.md 與 docs/benchmarks.html。"
    } else {
        "Full 6-suite tables (including Median P50, P95, StdDev, Gen0/1/2, Alloc Ratio, multi-core concurrency scaling & Trade-off analysis) are in BENCHMARKS.md & docs/benchmarks.html."
    }

    $fontStack = if ($isZh) {
        "'Segoe UI', 'Microsoft JhengHei UI', 'PingFang TC', 'Noto Sans TC', system-ui, -apple-system, sans-serif"
    } else {
        "'Segoe UI', -apple-system, BlinkMacSystemFont, 'Inter', 'Helvetica Neue', Arial, sans-serif"
    }

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine("<svg xmlns=""http://www.w3.org/2000/svg"" viewBox=""0 0 $W $H"" width=""$W"" height=""$H"" role=""img"" aria-label=""$(Escape-Xml $title)"">")
    [void]$sb.AppendLine("  <defs>")
    [void]$sb.AppendLine("    <linearGradient id=""bgGrad"" x1=""0"" y1=""0"" x2=""1"" y2=""1"">")
    [void]$sb.AppendLine("      <stop offset=""0%"" stop-color=""#071018"" />")
    [void]$sb.AppendLine("      <stop offset=""100%"" stop-color=""#0D1824"" />")
    [void]$sb.AppendLine("    </linearGradient>")
    [void]$sb.AppendLine("    <linearGradient id=""emGradV"" x1=""0"" y1=""0"" x2=""0"" y2=""1"">")
    [void]$sb.AppendLine("      <stop offset=""0%"" stop-color=""#34D399"" />")
    [void]$sb.AppendLine("      <stop offset=""100%"" stop-color=""#059669"" />")
    [void]$sb.AppendLine("    </linearGradient>")
    [void]$sb.AppendLine("    <linearGradient id=""ambGradV"" x1=""0"" y1=""0"" x2=""0"" y2=""1"">")
    [void]$sb.AppendLine("      <stop offset=""0%"" stop-color=""#FBBF24"" />")
    [void]$sb.AppendLine("      <stop offset=""100%"" stop-color=""#B45309"" />")
    [void]$sb.AppendLine("    </linearGradient>")
    [void]$sb.AppendLine("    <linearGradient id=""winGradH"" x1=""0"" y1=""0"" x2=""1"" y2=""0"">")
    [void]$sb.AppendLine("      <stop offset=""0%"" stop-color=""#059669"" />")
    [void]$sb.AppendLine("      <stop offset=""100%"" stop-color=""#34D399"" />")
    [void]$sb.AppendLine("    </linearGradient>")
    [void]$sb.AppendLine("    <linearGradient id=""loseGradH"" x1=""0"" y1=""0"" x2=""1"" y2=""0"">")
    [void]$sb.AppendLine("      <stop offset=""0%"" stop-color=""#B45309"" />")
    [void]$sb.AppendLine("      <stop offset=""100%"" stop-color=""#F59E0B"" />")
    [void]$sb.AppendLine("    </linearGradient>")
    [void]$sb.AppendLine("    <linearGradient id=""overallBg"" x1=""0"" y1=""0"" x2=""0"" y2=""1"">")
    [void]$sb.AppendLine("      <stop offset=""0%"" stop-color=""#10B981"" stop-opacity=""0.15"" />")
    [void]$sb.AppendLine("      <stop offset=""100%"" stop-color=""#047857"" stop-opacity=""0.06"" />")
    [void]$sb.AppendLine("    </linearGradient>")
    [void]$sb.AppendLine("    <linearGradient id=""sumBg"" x1=""0"" y1=""0"" x2=""1"" y2=""0"">")
    [void]$sb.AppendLine("      <stop offset=""0%"" stop-color=""#059669"" stop-opacity=""0.18"" />")
    [void]$sb.AppendLine("      <stop offset=""100%"" stop-color=""#34D399"" stop-opacity=""0.08"" />")
    [void]$sb.AppendLine("    </linearGradient>")
    [void]$sb.AppendLine("  </defs>")
    [void]$sb.AppendLine("  <style>")
    [void]$sb.AppendLine("    text { font-family: $fontStack; }")
    [void]$sb.AppendLine("    .title { font-size: 16.5px; font-weight: 700; fill: #F8FAFC; letter-spacing: -0.2px; }")
    [void]$sb.AppendLine("    .subtitle { font-size: 11.5px; fill: #94A3B8; }")
    [void]$sb.AppendLine("    .sec-title { font-size: 12.5px; font-weight: 700; fill: #E2E8F0; }")
    [void]$sb.AppendLine("    .legend { font-size: 11px; font-weight: 600; fill: #CBD5E1; }")
    [void]$sb.AppendLine("    .axis-lbl { font-size: 10.5px; fill: #64748B; font-weight: 600; }")
    [void]$sb.AppendLine("    .cat-main { font-size: 11.5px; font-weight: 700; fill: #E2E8F0; }")
    [void]$sb.AppendLine("    .cat-sub { font-size: 10.5px; fill: #94A3B8; }")
    [void]$sb.AppendLine("    .cat-range { font-size: 10px; fill: #64748B; }")
    [void]$sb.AppendLine("    .val-em { font-size: 11.5px; font-weight: 700; fill: #6EE7B7; }")
    [void]$sb.AppendLine("    .val-win { font-size: 11px; font-weight: 700; fill: #6EE7B7; }")
    [void]$sb.AppendLine("    .val-lose { font-size: 11px; font-weight: 700; fill: #FCD34D; }")
    [void]$sb.AppendLine("    .row-lbl { font-size: 10.8px; font-weight: 600; fill: #E2E8F0; }")
    [void]$sb.AppendLine("    .row-lbl-sum { font-size: 11px; font-weight: 700; fill: #F8FAFC; }")
    [void]$sb.AppendLine("    .time-col { font-size: 10.5px; font-weight: 600; fill: #94A3B8; }")
    [void]$sb.AppendLine("    .time-col-sum { font-size: 10.5px; font-weight: 700; fill: #6EE7B7; }")
    [void]$sb.AppendLine("    .base-tag { font-size: 10.5px; font-weight: 700; fill: #FBBF24; }")
    [void]$sb.AppendLine("    .footer { font-size: 10px; fill: #64748B; }")
    [void]$sb.AppendLine("  </style>")

    [void]$sb.AppendLine("  <rect x=""1"" y=""1"" width=""$($W - 2)"" height=""$($H - 2)"" rx=""16"" fill=""url(#bgGrad)"" stroke=""#1E293B"" stroke-width=""1.5"" />")
    [void]$sb.AppendLine("  <text x=""28"" y=""34"" class=""title"">$(Escape-Xml $title)</text>")
    [void]$sb.AppendLine("  <text x=""28"" y=""54"" class=""subtitle"">$(Escape-Xml $subtitle)</text>")

    # ================= PANEL 1: CATEGORY GEOMEAN (VERTICAL LOG2) =================
    [void]$sb.AppendLine("  <text x=""28"" y=""80"" class=""sec-title"">$(Escape-Xml $p1Title)</text>")

    $p1LegY = 100.0
    [void]$sb.AppendLine("  <rect x=""28"" y=""$([string]::Format($inv, '{0:0.0}', $p1LegY - 8.5))"" width=""13"" height=""9"" rx=""2.5"" fill=""url(#emGradV)"" />")
    [void]$sb.AppendLine("  <text x=""47"" y=""$([string]::Format($inv, '{0:0.0}', $p1LegY))"" class=""legend"">$(Escape-Xml $legMorion)</text>")
    [void]$sb.AppendLine("  <line x1=""284"" y1=""$([string]::Format($inv, '{0:0.0}', $p1LegY - 4.0))"" x2=""300"" y2=""$([string]::Format($inv, '{0:0.0}', $p1LegY - 4.0))"" stroke=""#F59E0B"" stroke-width=""2"" stroke-dasharray=""4,3"" />")
    [void]$sb.AppendLine("  <text x=""306"" y=""$([string]::Format($inv, '{0:0.0}', $p1LegY))"" class=""legend"">$(Escape-Xml $legBase)</text>")

    for ($pw = [int]$p1MinPow; $pw -le [int]$p1MaxPow; $pw++) {
        $tv = [Math]::Pow(2.0, $pw)
        $ty = ValToY1 $tv
        $tyStr = [string]::Format($inv, "{0:0.0}", $ty)
        $lbl = if ($tv -lt 1.0) { [string]::Format($inv, "{0:0.##}×", $tv) } else { [string]::Format($inv, "{0:0}×", $tv) }
        if ($tv -eq 1.0) {
            [void]$sb.AppendLine("  <line x1=""$p1Left"" y1=""$tyStr"" x2=""$p1Right"" y2=""$tyStr"" stroke=""#F59E0B"" stroke-width=""1.5"" stroke-dasharray=""6,4"" opacity=""0.9"" />")
            [void]$sb.AppendLine("  <text x=""$($p1Left - 10)"" y=""$([string]::Format($inv, '{0:0.0}', $ty + 3.5))"" text-anchor=""end"" class=""base-tag"">1.0×</text>")
        } elseif ($pw -eq [int]$p1MinPow) {
            [void]$sb.AppendLine("  <line x1=""$p1Left"" y1=""$tyStr"" x2=""$p1Right"" y2=""$tyStr"" stroke=""#334155"" stroke-width=""1.2"" />")
            [void]$sb.AppendLine("  <text x=""$($p1Left - 10)"" y=""$([string]::Format($inv, '{0:0.0}', $ty + 3.5))"" text-anchor=""end"" class=""axis-lbl"">$lbl</text>")
        } else {
            [void]$sb.AppendLine("  <line x1=""$p1Left"" y1=""$tyStr"" x2=""$p1Right"" y2=""$tyStr"" stroke=""#1E293B"" stroke-width=""1"" />")
            [void]$sb.AppendLine("  <text x=""$($p1Left - 10)"" y=""$([string]::Format($inv, '{0:0.0}', $ty + 3.5))"" text-anchor=""end"" class=""axis-lbl"">$lbl</text>")
        }
    }

    $nonOverallCount = [Math]::Max(1, $catStats.Count - 1)
    $catAreaW = 740.0
    $catSlotW = $catAreaW / $nonOverallCount
    $dividerX = $p1Left + $catAreaW + 10.0
    $overallLeft = $dividerX + 12.0
    $overallW = $p1Right - $overallLeft

    [void]$sb.AppendLine("  <line x1=""$([string]::Format($inv, '{0:0.0}', $dividerX))"" y1=""$($p1Top - 4)"" x2=""$([string]::Format($inv, '{0:0.0}', $dividerX))"" y2=""$($p1Bottom + 56)"" stroke=""#334155"" stroke-width=""1"" stroke-dasharray=""4,4"" />")
    [void]$sb.AppendLine("  <rect x=""$([string]::Format($inv, '{0:0.0}', $overallLeft))"" y=""$($p1Top - 4)"" width=""$([string]::Format($inv, '{0:0.0}', $overallW))"" height=""$([string]::Format($inv, '{0:0.0}', $p1Height + 60))"" rx=""10"" fill=""url(#overallBg)"" stroke=""#065F46"" stroke-width=""1"" />")

    for ($i = 0; $i -lt $catStats.Count; $i++) {
        $cat = $catStats[$i]
        $cx = if ($cat.isOverall) { $overallLeft + ($overallW / 2.0) } else { $p1Left + (($i + 0.5) * $catSlotW) }
        $cxStr = [string]::Format($inv, "{0:0.0}", $cx)
        $gVal = [double]$cat.geo
        $barY = ValToY1 $gVal
        $barH = [Math]::Max(4.0, $p1Bottom - $barY)
        $bw = if ($cat.isOverall) { 44.0 } else { 38.0 }
        $barX = $cx - ($bw / 2.0)
        $barFill = if ($gVal -ge 1.0) { "url(#emGradV)" } else { "url(#ambGradV)" }
        $valLbl = Format-SpeedupLabel $gVal

        [void]$sb.AppendLine("  <rect x=""$([string]::Format($inv, '{0:0.0}', $barX))"" y=""$([string]::Format($inv, '{0:0.0}', $barY))"" width=""$([string]::Format($inv, '{0:0.0}', $bw))"" height=""$([string]::Format($inv, '{0:0.0}', $barH))"" rx=""5"" fill=""$barFill"" />")
        [void]$sb.AppendLine("  <text x=""$cxStr"" y=""$([string]::Format($inv, '{0:0.0}', $barY - 6.5))"" text-anchor=""middle"" class=""val-em"">$valLbl</text>")

        $l1 = if ($isZh) { $cat.zh1 } else { $cat.en1 }
        $l2 = if ($isZh) { $cat.zh2 } else { $cat.en2 }
        $rangeLine = if ($cat.isOverall) {
            if ($isZh) { "$fasterCount/$totalCompared ≥ 基準" } else { "$fasterCount/$totalCompared >= base" }
        } else {
            "($($cat.rangeStr))"
        }
        [void]$sb.AppendLine("  <text x=""$cxStr"" y=""326"" text-anchor=""middle"" class=""cat-main"">$(Escape-Xml $l1)</text>")
        [void]$sb.AppendLine("  <text x=""$cxStr"" y=""341"" text-anchor=""middle"" class=""cat-sub"">$(Escape-Xml $l2)</text>")
        [void]$sb.AppendLine("  <text x=""$cxStr"" y=""356"" text-anchor=""middle"" class=""cat-range"">$(Escape-Xml $rangeLine)</text>")
    }

    $yBase1Str = [string]::Format($inv, "{0:0.0}", (ValToY1 1.0))
    [void]$sb.AppendLine("  <line x1=""$p1Left"" y1=""$yBase1Str"" x2=""$p1Right"" y2=""$yBase1Str"" stroke=""#F59E0B"" stroke-width=""1.5"" stroke-dasharray=""6,4"" opacity=""0.80"" />")
    [void]$sb.AppendLine("  <line x1=""28"" y1=""374"" x2=""952"" y2=""374"" stroke=""#1E293B"" stroke-width=""1.2"" />")

    # Helper to render horizontal comparison panels (Panel 2 & Panel 3)
    function Render-HorizontalPanel {
        param(
            [string]$SecTitle,
            [double]$HeaderY,
            [double]$RowsStartY,
            [double]$BarLeft,
            [double]$BarW,
            [double]$AxisMax,
            [System.Collections.Generic.List[hashtable]]$Rows
        )

        [void]$sb.AppendLine("  <text x=""28"" y=""$([string]::Format($inv, '{0:0.0}', $HeaderY))"" class=""sec-title"">$(Escape-Xml $SecTitle)</text>")
        $legY = $HeaderY + 20.0
        [void]$sb.AppendLine("  <rect x=""28"" y=""$([string]::Format($inv, '{0:0.0}', $legY - 8.5))"" width=""13"" height=""9"" rx=""2.5"" fill=""url(#winGradH)"" />")
        [void]$sb.AppendLine("  <text x=""47"" y=""$([string]::Format($inv, '{0:0.0}', $legY))"" class=""legend"">$(Escape-Xml $legMorion)</text>")
        [void]$sb.AppendLine("  <rect x=""284"" y=""$([string]::Format($inv, '{0:0.0}', $legY - 8.5))"" width=""13"" height=""9"" rx=""2.5"" fill=""url(#loseGradH)"" />")
        [void]$sb.AppendLine("  <text x=""303"" y=""$([string]::Format($inv, '{0:0.0}', $legY))"" class=""legend"">$(Escape-Xml $legSlower)</text>")
        [void]$sb.AppendLine("  <line x1=""514"" y1=""$([string]::Format($inv, '{0:0.0}', $legY - 4.0))"" x2=""530"" y2=""$([string]::Format($inv, '{0:0.0}', $legY - 4.0))"" stroke=""#F59E0B"" stroke-width=""2"" stroke-dasharray=""4,3"" />")
        [void]$sb.AppendLine("  <text x=""536"" y=""$([string]::Format($inv, '{0:0.0}', $legY))"" class=""legend"">$(Escape-Xml $legBase)</text>")

        $gridTop = $RowsStartY - 8.0
        $gridBottom = $RowsStartY + ($Rows.Count * $rowPitch) + 10.0

        $step = if ($AxisMax -le 4.0) { 0.5 } elseif ($AxisMax -le 8.0) { 1.0 } elseif ($AxisMax -le 16.0) { 2.0 } elseif ($AxisMax -le 32.0) { 4.0 } else { [Math]::Round($AxisMax / 8.0) }
        for ($xt = 0.0; $xt -le ($AxisMax + 0.001); $xt += $step) {
            $xx = $BarLeft + (($xt / $AxisMax) * $BarW)
            $xxStr = [string]::Format($inv, "{0:0.0}", $xx)
            $xtLbl = if ($step -lt 1.0) { [string]::Format($inv, "{0:0.0}×", $xt) } else { [string]::Format($inv, "{0:0}×", $xt) }
            if ([Math]::Abs($xt - 1.0) -lt 0.01) {
                [void]$sb.AppendLine("  <line x1=""$xxStr"" y1=""$([string]::Format($inv, '{0:0.0}', $gridTop))"" x2=""$xxStr"" y2=""$([string]::Format($inv, '{0:0.0}', $gridBottom))"" stroke=""#F59E0B"" stroke-width=""1.6"" stroke-dasharray=""5,3"" opacity=""0.95"" />")
                [void]$sb.AppendLine("  <text x=""$xxStr"" y=""$([string]::Format($inv, '{0:0.0}', $gridTop - 7.0))"" text-anchor=""middle"" class=""base-tag"">1.0×</text>")
            } else {
                $strokeCol = if ($xt -eq 0.0) { "#334155" } else { "#1E293B" }
                [void]$sb.AppendLine("  <line x1=""$xxStr"" y1=""$([string]::Format($inv, '{0:0.0}', $gridTop))"" x2=""$xxStr"" y2=""$([string]::Format($inv, '{0:0.0}', $gridBottom))"" stroke=""$strokeCol"" stroke-width=""1"" />")
                [void]$sb.AppendLine("  <text x=""$xxStr"" y=""$([string]::Format($inv, '{0:0.0}', $gridTop - 7.0))"" text-anchor=""middle"" class=""axis-lbl"">$xtLbl</text>")
            }
        }
        if ($step -gt 1.0) {
            $xx1 = $BarLeft + ((1.0 / $AxisMax) * $BarW)
            $xx1Str = [string]::Format($inv, "{0:0.0}", $xx1)
            [void]$sb.AppendLine("  <line x1=""$xx1Str"" y1=""$([string]::Format($inv, '{0:0.0}', $gridTop))"" x2=""$xx1Str"" y2=""$([string]::Format($inv, '{0:0.0}', $gridBottom))"" stroke=""#F59E0B"" stroke-width=""1.6"" stroke-dasharray=""5,3"" opacity=""0.95"" />")
        }
        [void]$sb.AppendLine("  <text x=""874"" y=""$([string]::Format($inv, '{0:0.0}', $gridTop - 7.0))"" text-anchor=""middle"" class=""axis-lbl"">$(Escape-Xml $colTimeHdr)</text>")

        $valLabels = New-Object System.Collections.Generic.List[string]
        for ($k = 0; $k -lt $Rows.Count; $k++) {
            $row = $Rows[$k]
            $ry = $RowsStartY + ($k * $rowPitch)
            if ($row.isSummary) {
                $ry += 7.0
                [void]$sb.AppendLine("  <line x1=""28"" y1=""$([string]::Format($inv, '{0:0.0}', $ry - 5.0))"" x2=""952"" y2=""$([string]::Format($inv, '{0:0.0}', $ry - 5.0))"" stroke=""#334155"" stroke-width=""1"" stroke-dasharray=""4,4"" />")
                [void]$sb.AppendLine("  <rect x=""24"" y=""$([string]::Format($inv, '{0:0.0}', $ry - 1.5))"" width=""932"" height=""26"" rx=""7"" fill=""url(#sumBg)"" stroke=""#047857"" stroke-width=""1"" />")
            }

            $label = if ($isZh) { $row.zh } else { $row.en }
            $lblCls = if ($row.isSummary) { "row-lbl-sum" } else { "row-lbl" }
            [void]$sb.AppendLine("  <text x=""$([string]::Format($inv, '{0:0.0}', $BarLeft - 10.0))"" y=""$([string]::Format($inv, '{0:0.0}', $ry + 15.0))"" text-anchor=""end"" class=""$lblCls"">$(Escape-Xml $label)</text>")

            $spVal = [double]$row.speedup
            $clampedSp = [Math]::Max(0.0, [Math]::Min($AxisMax, $spVal))
            $bw = [Math]::Max(4.0, ($clampedSp / $AxisMax) * $BarW)
            $barFill = if ($spVal -ge 1.0) { "url(#winGradH)" } else { "url(#loseGradH)" }
            $valCls = if ($spVal -ge 1.0) { "val-win" } else { "val-lose" }

            [void]$sb.AppendLine("  <rect x=""$BarLeft"" y=""$([string]::Format($inv, '{0:0.0}', $ry + 4.0))"" width=""$([string]::Format($inv, '{0:0.0}', $bw))"" height=""14"" rx=""3.5"" fill=""$barFill"" />")
            $valLabels.Add("  <text x=""$([string]::Format($inv, '{0:0.0}', $BarLeft + $bw + 7.0))"" y=""$([string]::Format($inv, '{0:0.0}', $ry + 15.0))"" paint-order=""stroke"" stroke=""#071018"" stroke-width=""4"" stroke-linejoin=""round"" class=""$valCls"">$(Format-SpeedupLabel $spVal)</text>")

            if ($row.isSummary) {
                $sumRight = if ($isZh) { "$($row.winCount) / $($row.totCount) 場景快於或持平基準" } else { "Morion >= baseline on $($row.winCount) / $($row.totCount)" }
                [void]$sb.AppendLine("  <text x=""946"" y=""$([string]::Format($inv, '{0:0.0}', $ry + 15.0))"" text-anchor=""end"" class=""time-col-sum"">$(Escape-Xml $sumRight)</text>")
            } else {
                $tStr = "$(Format-UsCompact $row.moUs) vs $(Format-UsCompact $row.baseUs)"
                [void]$sb.AppendLine("  <text x=""946"" y=""$([string]::Format($inv, '{0:0.0}', $ry + 15.0))"" text-anchor=""end"" class=""time-col"">$(Escape-Xml $tStr)</text>")
            }
        }

        $xBase = $BarLeft + ((1.0 / $AxisMax) * $BarW)
        $xBaseStr = [string]::Format($inv, "{0:0.0}", $xBase)
        [void]$sb.AppendLine("  <line x1=""$xBaseStr"" y1=""$([string]::Format($inv, '{0:0.0}', $gridTop))"" x2=""$xBaseStr"" y2=""$([string]::Format($inv, '{0:0.0}', $gridBottom))"" stroke=""#F59E0B"" stroke-width=""1.5"" stroke-dasharray=""5,3"" opacity=""0.85"" />")
        foreach ($vl in $valLabels) {
            [void]$sb.AppendLine($vl)
        }
    }

    # ================= PANEL 2: PDF & ZERO-SKIA GRAPHICS =================
    Render-HorizontalPanel -SecTitle $p2Title -HeaderY $p2HeaderY -RowsStartY $p2RowsStartY `
        -BarLeft $p2BarLeft -BarW $p2BarW -AxisMax $p2MaxVal -Rows $panel2Rows

    [void]$sb.AppendLine("  <line x1=""28"" y1=""$([string]::Format($inv, '{0:0.0}', $div23Y))"" x2=""952"" y2=""$([string]::Format($inv, '{0:0.0}', $div23Y))"" stroke=""#1E293B"" stroke-width=""1.2"" />")

    # ================= PANEL 3: OOXML & MARKDOWN BRIDGE =================
    Render-HorizontalPanel -SecTitle $p3Title -HeaderY $p3HeaderY -RowsStartY $p3RowsStartY `
        -BarLeft $p3BarLeft -BarW $p3BarW -AxisMax $p3MaxVal -Rows $panel3Rows

    [void]$sb.AppendLine("  <text x=""28"" y=""$([string]::Format($inv, '{0:0.0}', $footerY1))"" class=""footer"">$(Escape-Xml $footer1)</text>")
    [void]$sb.AppendLine("  <text x=""28"" y=""$([string]::Format($inv, '{0:0.0}', $footerY2))"" class=""footer"">$(Escape-Xml $footer2)</text>")
    [void]$sb.AppendLine("</svg>")
    return $sb.ToString()
}

$enPath = Join-Path $AssetsDir "benchmark_speedup_en.svg"
$zhPath = Join-Path $AssetsDir "benchmark_speedup_zh_tw.svg"

[System.IO.File]::WriteAllText($enPath, (Build-SpeedupSvg -Lang 'en'), $utf8NoBom)
[System.IO.File]::WriteAllText($zhPath, (Build-SpeedupSvg -Lang 'zh-TW'), $utf8NoBom)

Write-Host "Generated 3-panel README benchmark bar charts:"
Write-Host "  EN:    $enPath"
Write-Host "  zh-TW: $zhPath"
Write-Host ("  Overall ({0} compared scenarios): GeoMean = {1:F2}x ({2}/{0} >= baseline)" -f $totalCompared, $overallGeo, $fasterCount)
