param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$ResultsDir = "",
    [string]$FidelityReportPath = "",
    [string]$OutputPath = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($ResultsDir)) {
    $ResultsDir = Join-Path $RepoRoot "artifacts\benchmarks\results"
}
if ([string]::IsNullOrWhiteSpace($FidelityReportPath)) {
    $FidelityReportPath = Join-Path $RepoRoot "artifacts\benchmarks\fidelity-report.json"
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $PSScriptRoot "benchmarks-data.js"
}

$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$inv = [System.Globalization.CultureInfo]::InvariantCulture

function Read-Utf8Text {
    param([string]$Path)
    return [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
}

function Parse-DoubleInvariant {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    $clean = $Text.Trim().Replace(",", "")
    if ($clean -eq "-" -or $clean -eq "NA" -or $clean -eq "N/A" -or $clean -eq "?" -or $clean -eq "Infinity" -or $clean -eq "INF" -or $clean -eq "NaN") {
        return $null
    }
    $val = 0.0
    if ([double]::TryParse($clean, [System.Globalization.NumberStyles]::Float, $inv, [ref]$val)) {
        if (-not [double]::IsNaN($val) -and -not [double]::IsInfinity($val)) {
            return $val
        }
    }
    return $null
}

function Parse-ZeroableMetric {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return 0.0 }
    $trimmed = $Text.Trim()
    if ($trimmed -eq "-" -or $trimmed -eq "0") { return 0.0 }
    $parsed = Parse-DoubleInvariant $trimmed
    if ($null -eq $parsed) { return 0.0 }
    return [Math]::Round($parsed, 4)
}

function Format-TimeUs {
    param([double]$Us, [string]$Raw, [string]$RawUnit)
    if ($Us -ge 1000000.0) {
        return ([string]::Format($inv, "{0:N2} s", $Us / 1000000.0))
    }
    if ($Us -ge 1000.0) {
        if ($RawUnit -eq "ms") {
            return $Raw
        }
        return ([string]::Format($inv, "{0:N2} ms", $Us / 1000.0))
    }
    if ($Us -ge 1.0) {
        if ($RawUnit -in @("μs", "µs", "us")) {
            return $Raw.Replace("µs", "μs").Replace(" us", " μs")
        }
        return ([string]::Format($inv, "{0:N2} μs", $Us))
    }
    if ($RawUnit -eq "ns") {
        return $Raw
    }
    return ([string]::Format($inv, "{0:N1} ns", $Us * 1000.0))
}

function Parse-TimeToUs {
    param([string]$Raw)
    if ([string]::IsNullOrWhiteSpace($Raw)) {
        return @{ us = $null; display = "-"; raw = "" }
    }
    $trimmed = $Raw.Trim()
    if ($trimmed -eq "-" -or $trimmed -eq "NA" -or $trimmed -eq "N/A" -or $trimmed -eq "?") {
        return @{ us = $null; display = "-"; raw = $trimmed }
    }

    $m = [regex]::Match($trimmed, '^([0-9][0-9,\.]*)\s*(ns|μs|µs|us|ms|s)$')
    if (-not $m.Success) {
        return @{ us = $null; display = $trimmed; raw = $trimmed }
    }

    $num = Parse-DoubleInvariant $m.Groups[1].Value
    if ($null -eq $num) {
        return @{ us = $null; display = $trimmed; raw = $trimmed }
    }

    $unit = $m.Groups[2].Value
    $us = switch ($unit) {
        "ns" { $num / 1000.0 }
        "μs" { $num }
        "µs" { $num }
        "us" { $num }
        "ms" { $num * 1000.0 }
        "s"  { $num * 1000000.0 }
        default { $null }
    }

    if ($null -eq $us -or [double]::IsNaN($us) -or [double]::IsInfinity($us)) {
        return @{ us = $null; display = $trimmed; raw = $trimmed }
    }

    $display = Format-TimeUs -Us $us -Raw $trimmed -RawUnit $unit
    return @{
        us      = [Math]::Round($us, 6)
        display = $display
        raw     = $trimmed.Replace("µs", "μs").Replace(" us", " μs")
    }
}

function Parse-AllocatedBytes {
    param([string]$Raw)
    if ([string]::IsNullOrWhiteSpace($Raw)) {
        return @{ bytes = $null; display = "-"; raw = "" }
    }
    $trimmed = $Raw.Trim()
    if ($trimmed -eq "-" -or $trimmed -eq "0 B") {
        return @{ bytes = 0.0; display = "0 B"; raw = $trimmed }
    }
    if ($trimmed -eq "NA" -or $trimmed -eq "N/A") {
        return @{ bytes = $null; display = "-"; raw = $trimmed }
    }

    $m = [regex]::Match($trimmed, '^([0-9][0-9,\.]*)\s*(B|KB|MB|GB)$', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if (-not $m.Success) {
        return @{ bytes = $null; display = $trimmed; raw = $trimmed }
    }

    $num = Parse-DoubleInvariant $m.Groups[1].Value
    if ($null -eq $num) {
        return @{ bytes = $null; display = $trimmed; raw = $trimmed }
    }

    $unit = $m.Groups[2].Value.ToUpperInvariant()
    $bytes = switch ($unit) {
        "B"  { $num }
        "KB" { $num * 1024.0 }
        "MB" { $num * 1024.0 * 1024.0 }
        "GB" { $num * 1024.0 * 1024.0 * 1024.0 }
        default { $null }
    }

    if ($null -eq $bytes -or [double]::IsNaN($bytes) -or [double]::IsInfinity($bytes)) {
        return @{ bytes = $null; display = $trimmed; raw = $trimmed }
    }

    $display = if ($bytes -eq 0) {
        "0 B"
    } elseif ($bytes -lt 1024.0) {
        [string]::Format($inv, "{0:N0} B", $bytes)
    } elseif ($bytes -lt (1024.0 * 1024.0)) {
        [string]::Format($inv, "{0:N1} KB", $bytes / 1024.0)
    } else {
        [string]::Format($inv, "{0:N2} MB", $bytes / (1024.0 * 1024.0))
    }

    return @{
        bytes   = [Math]::Round($bytes, 2)
        display = $display
        raw     = $trimmed
    }
}

function Resolve-SpeedGroup {
    param([string]$Suite, [string]$Category)

    if ($Suite -eq "PresentationAndMathBenchmarks") {
        if ($Category -match '^Math_') { return "math" }
        return "presentation"
    }

    switch ($Suite) {
        "PdfBenchmarks"              { return "pdf" }
        "WordBenchmarks"             { return "word" }
        "SpreadsheetBenchmarks"      { return "spreadsheet" }
        "DocumentGraphicsBenchmarks" { return "graphics" }
        "MarkdownBridgeBenchmarks"   { return "markdown" }
    }

    if ($Category -match '^PdfRaster|^PdfPixelDiff') { return "graphics" }
    if ($Category -match '^Pdf_') { return "pdf" }
    if ($Category -match '^Word_') { return "word" }
    if ($Category -match '^Excel_') { return "spreadsheet" }
    if ($Category -match '^PowerPoint_') { return "presentation" }
    if ($Category -match '^Math_') { return "math" }
    return "markdown"
}

function Resolve-ScaleInfo {
    param([string]$Category)
    switch ($Category) {
        "Pdf_Invoice_1Page"                    { return @{ isScale = $true; tier = "Small · 1p (25 rows)" } }
        "Pdf_Report_100Rows"                   { return @{ isScale = $true; tier = "Medium · 100 rows" } }
        "Pdf_Report_500Rows"                   { return @{ isScale = $true; tier = "Large · 500 rows" } }
        "Pdf_Read_1Page_Invoice"               { return @{ isScale = $true; tier = "Small · 1p" } }
        "Pdf_Read_100Rows_Report"              { return @{ isScale = $true; tier = "Medium · 100 rows" } }
        "Pdf_Read_500Rows_Report"              { return @{ isScale = $true; tier = "Large · 500 rows" } }
        "Word_Create_Report_20Rows"            { return @{ isScale = $true; tier = "Medium · 20 rows" } }
        "Word_Create_Large_200Rows"            { return @{ isScale = $true; tier = "Large · 200 rows" } }
        "Word_Read_ExtractText_20Rows"         { return @{ isScale = $true; tier = "Medium · 20 rows" } }
        "Word_Read_ExtractText_200Rows"        { return @{ isScale = $true; tier = "Large · 200 rows" } }
        "Excel_Create_100Rows"                 { return @{ isScale = $true; tier = "Small · 100 rows" } }
        "Excel_Create_500Rows"                 { return @{ isScale = $true; tier = "Medium · 500 rows" } }
        "Excel_Read_500Rows"                   { return @{ isScale = $true; tier = "Medium · 500 rows" } }
        "Excel_StreamWrite_1kRows"             { return @{ isScale = $true; tier = "Medium · 1,000 rows" } }
        "Excel_StreamWrite_10kRows"            { return @{ isScale = $true; tier = "Large · 10,000 rows" } }
        "Excel_StreamRead_10kRows"             { return @{ isScale = $true; tier = "Large · 10,000 rows" } }
        "Excel_Formula_Eval_50Cells"           { return @{ isScale = $true; tier = "Small · 50 formulas" } }
        "Excel_Formula_Eval_1000Cells"         { return @{ isScale = $true; tier = "Large · 1,000 formulas" } }
        "PowerPoint_Create_10Slides"           { return @{ isScale = $true; tier = "Medium · 10 slides" } }
        "PowerPoint_Create_30Slides"           { return @{ isScale = $true; tier = "Large · 30 slides" } }
        "PowerPoint_Read_10Slides"             { return @{ isScale = $true; tier = "Medium · 10 slides" } }
        "PowerPoint_Read_30Slides"             { return @{ isScale = $true; tier = "Large · 30 slides" } }
        "PdfRasterize_Invoice_96Dpi_Png"       { return @{ isScale = $true; tier = "Small · 96 DPI" } }
        "PdfRasterize_Invoice_150Dpi_Png"      { return @{ isScale = $true; tier = "Medium · 150 DPI" } }
        "PdfRasterize_Dashboard_150Dpi_Jpeg"   { return @{ isScale = $true; tier = "Medium · 150 DPI JPEG" } }
        "PdfRasterize_Dashboard_300Dpi_Rgba32" { return @{ isScale = $true; tier = "Large · 300 DPI" } }
        "Markdown_ToHtml_RichDoc"              { return @{ isScale = $true; tier = "Small · Rich Doc" } }
        "Markdown_ToHtml_LargeSpec"            { return @{ isScale = $true; tier = "Large · 12-Sec Spec" } }
        default                                { return @{ isScale = $false; tier = "" } }
    }
}

function Classify-Engine {
    param([string]$Suite, [string]$Method)
    if ($Method -match '_MorionGraphics$') {
        return @{ id = "morion-gfx"; label = "Morion.Document.Graphics"; isMorion = $true }
    }
    if ($Suite -eq "MarkdownBridgeBenchmarks" -and $Method -match '_Morion$') {
        return @{ id = "morion-md"; label = "Morion.Document.Markdown"; isMorion = $true }
    }
    if ($Method -match '_Morion$') {
        return @{ id = "morion-core"; label = "Morion.Document"; isMorion = $true }
    }
    if ($Method -match '_MarkdigQuestPdf$') {
        return @{ id = "questpdf"; label = "Markdig + QuestPDF"; isMorion = $false }
    }
    if ($Method -match '_MarkdigOpenXmlSdk$') {
        return @{ id = "openxml"; label = "Markdig + OpenXml"; isMorion = $false }
    }
    if ($Method -match '_OpenXmlSdk$') {
        return @{ id = "openxml"; label = "Open XML SDK"; isMorion = $false }
    }
    if ($Method -match '_QuestPDF$') {
        return @{ id = "questpdf"; label = "QuestPDF"; isMorion = $false }
    }
    if ($Method -match '_PdfPig$') {
        return @{ id = "pdfpig"; label = "PdfPig"; isMorion = $false }
    }
    if ($Method -match '_SkiaSharp$') {
        return @{ id = "skia"; label = "SkiaSharp CPU"; isMorion = $false }
    }
    if ($Method -match '_Markdig$') {
        return @{ id = "markdig"; label = "Markdig"; isMorion = $false }
    }
    return @{ id = "morion-core"; label = "Morion.Document"; isMorion = $true }
}

function Get-JobScore {
    param($Row)
    $score = 0
    $job = ""
    if ($Row.PSObject.Properties.Name -contains "Job") {
        $job = [string]$Row.Job
    }
    if ($job -ne "ShortRun") { $score += 1000 }
    if ($Row.PSObject.Properties.Name -contains "IterationCount") {
        $ic = Parse-DoubleInvariant ([string]$Row.IterationCount)
        if ($null -ne $ic) { $score += [int]$ic }
    }
    return $score
}

function Parse-EnvironmentFromMarkdown {
    param([string]$Dir)
    $envInfo = [ordered]@{
        bdnVersion      = $null
        os              = $null
        cpu             = $null
        dotnetSdk       = $null
        runtime         = $null
        jobConfig       = $null
        rawSummaryBlock = $null
        sourceFile      = $null
    }

    if (-not (Test-Path $Dir)) { return $envInfo }
    $mdFiles = @(Get-ChildItem -Path $Dir -Filter "*-report-github.md" -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending)
    foreach ($md in $mdFiles) {
        $text = Read-Utf8Text $md.FullName
        $fenceMatch = [regex]::Match($text, '(?s)```[^\r\n]*\r?\n(.*?)\r?\n```')
        if ($fenceMatch.Success -and [string]::IsNullOrWhiteSpace($envInfo.rawSummaryBlock)) {
            $envInfo.rawSummaryBlock = $fenceMatch.Groups[1].Value.Trim()
        }

        $lines = $text -split "`r?`n"
        foreach ($line in $lines) {
            $t = $line.Trim()
            if ($t -match '^BenchmarkDotNet\s+(v[^\s,]+),\s*(.+)$') {
                $envInfo.bdnVersion = "BenchmarkDotNet $($Matches[1])"
                $envInfo.os = $Matches[2].Trim()
            } elseif ($t -match 'GHz|CPU|Intel|AMD|Apple|ARM' -and $t -match 'logical|physical|cores' -and $null -eq $envInfo.cpu) {
                $envInfo.cpu = $t
            } elseif ($t -match '^\.NET SDK\s+(.+)$' -and $null -eq $envInfo.dotnetSdk) {
                $envInfo.dotnetSdk = $t
            } elseif ($t -match '^\[Host\]\s*:\s*(.+)$' -and $null -eq $envInfo.runtime) {
                $envInfo.runtime = $Matches[1].Trim()
            } elseif (($t -match 'IterationCount=\d+' -or $t -match '^DefaultJob\s*:') -and $null -eq $envInfo.jobConfig) {
                $envInfo.jobConfig = ($t -replace '\s{2,}', ' · ')
            }
        }
        if ($null -ne $envInfo.cpu -and $null -ne $envInfo.os) {
            $envInfo.sourceFile = $md.Name
            break
        }
    }
    return $envInfo
}

function Parse-BatchThroughputReport {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path $Path)) { return $null }
    $text = Read-Utf8Text $Path
    $lines = $text -split "`r?`n"

    $meta = [ordered]@{
        date         = $null
        logicalCores = $null
        runtime      = $null
        source       = "artifacts/benchmarks/results/BatchDocumentThroughput-report.md"
    }
    $rows = [System.Collections.Generic.List[object]]::new()

    foreach ($line in $lines) {
        $t = $line.Trim()
        if ($t -match 'Date:\s*`([^`]+)`') { $meta.date = $Matches[1].Trim() }
        if ($t -match 'Logical cores:\s*`([^`]+)`') { $meta.logicalCores = $Matches[1].Trim() }
        if ($t -match 'Runtime:\s*`([^`]+)`(?:\s*\(`?([^`)]+)`?\))?') {
            $meta.runtime = if ($Matches[2]) { "$($Matches[1].Trim()) ($($Matches[2].Trim()))" } else { $Matches[1].Trim() }
        }

        if ($t -match '^\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|\s*([^|]+)\|') {
            $workload = $Matches[1].Trim()
            $scenario = $Matches[2].Trim()
            if ($workload -eq "Workload" -or $workload -match '^-+$' -or $workload -match '^:?-') { continue }

            $rows.Add([ordered]@{
                workload    = $workload
                scenario    = $scenario
                totalMs     = Parse-DoubleInvariant $Matches[3]
                msPerOp     = Parse-DoubleInvariant $Matches[4]
                throughput  = Parse-DoubleInvariant $Matches[5]
                speedup     = $Matches[6].Trim()
                cpuMs       = Parse-DoubleInvariant $Matches[7]
                activeCores = Parse-DoubleInvariant $Matches[8]
                allocMb     = Parse-DoubleInvariant $Matches[9]
                gc          = $Matches[10].Trim()
            })
        }
    }

    if ($rows.Count -eq 0) { return $null }
    return [ordered]@{
        date         = $meta.date
        logicalCores = $meta.logicalCores
        runtime      = $meta.runtime
        source       = $meta.source
        environment  = "$($meta.runtime) · $($meta.logicalCores) logical cores · 1T vs All-Core Parallel"
        rows         = [object[]]$rows.ToArray()
    }
}

function ConvertTo-CleanJson {
    param($Object)
    $rawJson = $Object | ConvertTo-Json -Depth 12 -Compress
    $evaluator = [System.Text.RegularExpressions.MatchEvaluator]{
        param($m)
        $tok = $m.Value
        if ($tok.Length -eq 6 -and $tok.StartsWith("\u")) {
            $code = [Convert]::ToInt32($tok.Substring(2, 4), 16)
            if (($code -ge 0x00A0 -and $code -le 0xD7FF) -or ($code -ge 0xE000 -and $code -le 0xFFFD)) {
                return [char]$code
            }
        }
        return $tok
    }
    return [regex]::Replace($rawJson, '\\(?:["\\/bfnrt]|u[0-9a-fA-F]{4})', $evaluator)
}

# Standard BenchmarkDotNet columns that are NOT [Params] columns
$bdnStandardCols = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
@(
    'Method','Job','AnalyzeLaunchVariance','EvaluateOverhead','MaxAbsoluteError','MaxRelativeError',
    'MinInvokeCount','MinIterationTime','OutlierMode','Affinity','EnvironmentVariables','Jit',
    'LargeAddressAware','Platform','PowerPlanMode','Runtime','AllowVeryLargeObjects','Concurrent',
    'CpuGroups','Force','HeapAffinitizeMask','HeapCount','NoAffinitize','RetainVm','Server',
    'Arguments','BuildConfiguration','Clock','EngineFactory','NuGetReferences','Toolchain',
    'IsMutator','InvocationCount','IterationCount','IterationTime','LaunchCount','MaxIterationCount',
    'MaxWarmupIterationCount','MemoryRandomization','MinIterationCount','MinWarmupIterationCount',
    'RunStrategy','UnrollFactor','WarmupCount','Categories','Mean','Error','StdDev','Median',
    'Min','Max','Q1','Q3','P80','P85','P90','P95','P99','P100','Ratio','RatioSD','Rank',
    'Gen0','Gen1','Gen2','Allocated','Alloc Ratio','Completed Work Items','Lock Contentions',
    'Exceptions','Op/s','Baseline'
) | ForEach-Object { [void]$bdnStandardCols.Add($_) }

$groupMeta = @(
    [ordered]@{ id = "pdf";          en = "PDF Engine";             zh = "PDF 排版與解析" },
    [ordered]@{ id = "word";         en = "Word (.docx)";           zh = "Word 文件引擎" },
    [ordered]@{ id = "spreadsheet";  en = "Excel & 525 Formulas";   zh = "Excel 與 525 公式" },
    [ordered]@{ id = "presentation"; en = "PowerPoint (.pptx)";     zh = "PowerPoint 簡報" },
    [ordered]@{ id = "math";         en = "Math & OMML";            zh = "數學公式與 OMML" },
    [ordered]@{ id = "graphics";     en = "Graphics Raster & Diff"; zh = "純軟光柵化與比對" },
    [ordered]@{ id = "markdown";     en = "Markdown Bridge";        zh = "雙向 Markdown 橋接" }
)

$csvFiles = @()
if (Test-Path $ResultsDir) {
    $csvFiles = @(Get-ChildItem -Path $ResultsDir -Filter "*-report.csv" -File | Sort-Object Name)
}

$scenariosById = [ordered]@{}
$suitesSeen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$latestCsvTime = $null

# Seed from existing benchmarks-data.js so partial --filter runs merge cleanly
if (Test-Path $OutputPath) {
    try {
        $existingRaw = Read-Utf8Text $OutputPath
        $em = [regex]::Match($existingRaw, 'window\.MORION_BENCHMARK_DATA\s*=\s*([\s\S]*);\s*$')
        if ($em.Success) {
            $existingData = $em.Groups[1].Value | ConvertFrom-Json
            if ($null -ne $existingData -and $null -ne $existingData.speed -and $null -ne $existingData.speed.scenarios) {
                foreach ($esc in @($existingData.speed.scenarios)) {
                    $eid = [string]$esc.id
                    if ([string]::IsNullOrWhiteSpace($eid)) { continue }
                    $rowList = [System.Collections.Generic.List[object]]::new()
                    foreach ($er in @($esc.rows)) {
                        $rowList.Add([ordered]@{
                            method                     = [string]$er.method
                            engine                     = [string]$er.engine
                            engineLabel                = [string]$er.engineLabel
                            isMorion                   = [bool]$er.isMorion
                            isBaseline                 = [bool]$er.isBaseline
                            meanUs                     = $er.meanUs
                            meanRaw                    = [string]$er.meanRaw
                            meanDisplay                = [string]$er.meanDisplay
                            errorUs                    = $er.errorUs
                            errorDisplay               = [string]$er.errorDisplay
                            stdDevUs                   = $er.stdDevUs
                            stdDevDisplay              = [string]$er.stdDevDisplay
                            medianUs                   = $er.medianUs
                            medianDisplay              = [string]$er.medianDisplay
                            p95Us                      = $er.p95Us
                            p95Display                 = [string]$er.p95Display
                            ratio                      = $er.ratio
                            ratioSd                    = $er.ratioSd
                            speedup                    = $er.speedup
                            isStatisticallySignificant = $er.isStatisticallySignificant
                            gen0                       = $er.gen0
                            gen1                       = $er.gen1
                            gen2                       = $er.gen2
                            allocatedBytes             = $er.allocatedBytes
                            allocatedDisplay           = [string]$er.allocatedDisplay
                            allocRatio                 = $er.allocRatio
                            completedWorkItems         = $er.completedWorkItems
                            lockContentions            = $er.lockContentions
                            job                        = [string]$er.job
                        })
                    }
                    $scenariosById[$eid] = [ordered]@{
                        id                 = $eid
                        scenario           = [string]$esc.scenario
                        category           = [string]$esc.category
                        suite              = [string]$esc.suite
                        group              = [string]$esc.group
                        isScalability      = [bool]$esc.isScalability
                        scaleTier          = [string]$esc.scaleTier
                        hasBaseline        = [bool]$esc.hasBaseline
                        bestMorionSpeedup  = $esc.bestMorionSpeedup
                        morionAllocRatio   = $esc.morionAllocRatio
                        isSignificantDiff  = $esc.isSignificantDiff
                        sourceFile         = [string]$esc.sourceFile
                        rows               = [object[]]$rowList.ToArray()
                    }
                    [void]$suitesSeen.Add([string]$esc.suite)
                }
            }
        }
    } catch {
        Write-Warning "Could not seed from existing ${OutputPath}: $($_.Exception.Message)"
    }
}

foreach ($csvFile in $csvFiles) {
    $suiteName = $csvFile.BaseName -replace '^Morion\.Document\.Benchmarks\.', '' -replace '-report$', ''

    $csvText = Read-Utf8Text $csvFile.FullName
    $lines = @($csvText -split "`r?`n" | Where-Object { $_.Trim() -ne "" })
    if ($lines.Count -lt 2) { continue }

    $rows = @($lines | ConvertFrom-Csv)
    if ($rows.Count -eq 0) { continue }

    if ($null -eq $latestCsvTime -or $csvFile.LastWriteTimeUtc -gt $latestCsvTime) {
        $latestCsvTime = $csvFile.LastWriteTimeUtc
    }

    $colNames = @($rows[0].PSObject.Properties.Name)
    $paramCols = @($colNames | Where-Object { -not $bdnStandardCols.Contains($_) })

    $bestRowByKey = [ordered]@{}
    $bestScoreByKey = @{}
    foreach ($r in $rows) {
        $method = [string]$r.Method
        if ([string]::IsNullOrWhiteSpace($method)) { continue }

        $cat = if ($colNames -contains "Categories") { [string]$r.Categories } else { "" }
        if ([string]::IsNullOrWhiteSpace($cat)) { $cat = $suiteName }

        $paramParts = [System.Collections.Generic.List[string]]::new()
        foreach ($pc in $paramCols) {
            $pv = [string]$r.$pc
            if (-not [string]::IsNullOrWhiteSpace($pv)) {
                $paramParts.Add("$pc=$pv")
            }
        }
        $paramStr = ($paramParts -join ", ")
        $key = "$cat|$method|$paramStr"
        $score = Get-JobScore $r

        if (-not $bestRowByKey.Contains($key) -or $score -gt $bestScoreByKey[$key]) {
            $bestRowByKey[$key] = @{ row = $r; category = $cat; params = $paramStr }
            $bestScoreByKey[$key] = $score
        }
    }

    $scenarioBuckets = [ordered]@{}
    foreach ($entry in $bestRowByKey.Values) {
        $scKey = if ([string]::IsNullOrWhiteSpace($entry.params)) { $entry.category } else { "$($entry.category) ($($entry.params))" }
        if (-not $scenarioBuckets.Contains($scKey)) {
            $scenarioBuckets[$scKey] = [System.Collections.Generic.List[object]]::new()
        }
        $scenarioBuckets[$scKey].Add($entry)
    }

    [void]$suitesSeen.Add($suiteName)

    foreach ($scKey in $scenarioBuckets.Keys) {
        $bucket = $scenarioBuckets[$scKey]
        $catName = $bucket[0].category
        $groupId = Resolve-SpeedGroup -Suite $suiteName -Category $catName
        $scaleInfo = Resolve-ScaleInfo -Category $catName
        $scenarioId = "$suiteName::$scKey"

        $mergedRowsByMethod = [ordered]@{}
        if ($scenariosById.Contains($scenarioId)) {
            foreach ($oldRow in @($scenariosById[$scenarioId].rows)) {
                $mergedRowsByMethod[[string]$oldRow.method] = $oldRow
            }
        }

        foreach ($item in $bucket) {
            $r = $item.row
            $method = [string]$r.Method
            $eng = Classify-Engine -Suite $suiteName -Method $method
            $mean = Parse-TimeToUs ([string]$r.Mean)
            $err = if ($colNames -contains "Error") { Parse-TimeToUs ([string]$r.Error) } else { @{ us = $null; display = "-"; raw = "" } }
            $sd = if ($colNames -contains "StdDev") { Parse-TimeToUs ([string]$r.StdDev) } else { @{ us = $null; display = "-"; raw = "" } }
            $med = if ($colNames -contains "Median") { Parse-TimeToUs ([string]$r.Median) } else { @{ us = $null; display = "-"; raw = "" } }
            $p95 = if ($colNames -contains "P95") { Parse-TimeToUs ([string]$r.P95) } else { @{ us = $null; display = "-"; raw = "" } }
            $alloc = if ($colNames -contains "Allocated") { Parse-AllocatedBytes ([string]$r.Allocated) } else { @{ bytes = $null; display = "-"; raw = "" } }
            $csvRatio = if ($colNames -contains "Ratio") { Parse-DoubleInvariant ([string]$r.Ratio) } else { $null }
            $csvRatioSd = if ($colNames -contains "RatioSD") { Parse-DoubleInvariant ([string]$r.RatioSD) } else { $null }
            $csvAllocRatio = if ($colNames -contains "Alloc Ratio") { Parse-DoubleInvariant ([string]$r.'Alloc Ratio') } else { $null }
            $gen0 = if ($colNames -contains "Gen0") { Parse-ZeroableMetric ([string]$r.Gen0) } else { 0.0 }
            $gen1 = if ($colNames -contains "Gen1") { Parse-ZeroableMetric ([string]$r.Gen1) } else { 0.0 }
            $gen2 = if ($colNames -contains "Gen2") { Parse-ZeroableMetric ([string]$r.Gen2) } else { 0.0 }
            $workItems = if ($colNames -contains "Completed Work Items") { Parse-ZeroableMetric ([string]$r.'Completed Work Items') } else { 0.0 }
            $lockCont = if ($colNames -contains "Lock Contentions") { Parse-ZeroableMetric ([string]$r.'Lock Contentions') } else { 0.0 }
            $jobName = if ($colNames -contains "Job") { [string]$r.Job } else { "" }
            $csvBaseFlag = ($colNames -contains "Baseline") -and (([string]$r.Baseline) -match '^(Yes|True)$')

            $mergedRowsByMethod[$method] = [ordered]@{
                method                     = $method
                engine                     = $eng.id
                engineLabel                = $eng.label
                isMorion                   = [bool]$eng.isMorion
                isBaseline                 = [bool]$csvBaseFlag
                meanUs                     = $mean.us
                meanRaw                    = $mean.raw
                meanDisplay                = $mean.display
                errorUs                    = $err.us
                errorDisplay               = $err.display
                stdDevUs                   = $sd.us
                stdDevDisplay              = $sd.display
                medianUs                   = $med.us
                medianDisplay              = $med.display
                p95Us                      = $p95.us
                p95Display                 = $p95.display
                ratio                      = $csvRatio
                ratioSd                    = $csvRatioSd
                speedup                    = $null
                isStatisticallySignificant = $null
                gen0                       = $gen0
                gen1                       = $gen1
                gen2                       = $gen2
                allocatedBytes             = $alloc.bytes
                allocatedDisplay           = $alloc.display
                allocRatio                 = $csvAllocRatio
                completedWorkItems         = $workItems
                lockContentions            = $lockCont
                job                        = $jobName
            }
        }

        $scenariosById[$scenarioId] = [ordered]@{
            id                 = $scenarioId
            scenario           = $scKey
            category           = $catName
            suite              = $suiteName
            group              = $groupId
            isScalability      = [bool]$scaleInfo.isScale
            scaleTier          = [string]$scaleInfo.tier
            hasBaseline        = $false
            bestMorionSpeedup  = $null
            morionAllocRatio   = $null
            isSignificantDiff  = $null
            sourceFile         = $csvFile.Name
            rows               = [object[]]@($mergedRowsByMethod.Values)
        }
    }
}

# Recompute baselines, ratios, statistical significance, and global counters
$scenariosList = [System.Collections.Generic.List[object]]::new()
$totalSpeedRows = 0
$fasterCount = 0
$comparedCount = 0

foreach ($sc in $scenariosById.Values) {
    $parsedRows = @($sc.rows)
    $baselineRow = $null
    foreach ($pr in $parsedRows) {
        if ($pr.isBaseline -and $null -ne $pr.meanUs -and $pr.meanUs -gt 0 -and $null -eq $baselineRow) {
            $baselineRow = $pr
        }
    }
    if ($null -eq $baselineRow) {
        foreach ($pr in $parsedRows) {
            if (-not $pr.isMorion -and $null -ne $pr.meanUs -and $pr.meanUs -gt 0 -and $null -eq $baselineRow) {
                $baselineRow = $pr
            }
        }
    }

    $hasBaseline = ($null -ne $baselineRow)
    $bestMorionSpeedup = $null
    $morionAllocRatio = $null
    $bestSig = $null

    foreach ($pr in $parsedRows) {
        $pr.isBaseline = $false
        $pr.speedup = $null
        if ($hasBaseline) {
            if ([object]::ReferenceEquals($pr, $baselineRow)) {
                $pr.isBaseline = $true
                $pr.ratio = 1.0
                $pr.ratioSd = 0.0
                $pr.speedup = 1.0
                $pr.allocRatio = 1.0
                $pr.isStatisticallySignificant = $true
            } elseif ($null -ne $pr.meanUs -and $pr.meanUs -gt 0) {
                $sp = [Math]::Round($baselineRow.meanUs / $pr.meanUs, 2)
                $rat = [Math]::Round($pr.meanUs / $baselineRow.meanUs, 2)
                $pr.ratio = $rat
                $pr.speedup = $sp

                $errA = if ($null -ne $pr.errorUs) { [double]$pr.errorUs } else { 0.0 }
                $errB = if ($null -ne $baselineRow.errorUs) { [double]$baselineRow.errorUs } else { 0.0 }
                $maxErr = [Math]::Max($errA, $errB)
                $isSig = ([Math]::Abs([double]$pr.meanUs - [double]$baselineRow.meanUs) -gt $maxErr)
                $pr.isStatisticallySignificant = $isSig

                if ($null -eq $pr.allocRatio -and $null -ne $pr.allocatedBytes -and $null -ne $baselineRow.allocatedBytes -and [double]$baselineRow.allocatedBytes -gt 0) {
                    $pr.allocRatio = [Math]::Round([double]$pr.allocatedBytes / [double]$baselineRow.allocatedBytes, 2)
                }

                if ($pr.isMorion) {
                    if ($null -eq $bestMorionSpeedup -or $sp -gt $bestMorionSpeedup) {
                        $bestMorionSpeedup = $sp
                        $morionAllocRatio = $pr.allocRatio
                        $bestSig = $isSig
                    }
                }
            }
        }
        $totalSpeedRows++
    }

    if ($hasBaseline) {
        $comparedCount++
        if ($null -ne $bestMorionSpeedup -and $bestMorionSpeedup -ge 1.0) {
            $fasterCount++
        }
    }

    $sc.hasBaseline = $hasBaseline
    $sc.bestMorionSpeedup = $bestMorionSpeedup
    $sc.morionAllocRatio = $morionAllocRatio
    $sc.isSignificantDiff = $bestSig
    $scenariosList.Add($sc)
}

$groupOrder = @{}
for ($gi = 0; $gi -lt $groupMeta.Count; $gi++) {
    $groupOrder[$groupMeta[$gi].id] = $gi
}

$orderedScenarios = @($scenariosList | Sort-Object `
    @{ Expression = { if ($groupOrder.ContainsKey($_.group)) { $groupOrder[$_.group] } else { 99 } } }, `
    @{ Expression = { $_.suite } }, `
    @{ Expression = { $_.scenario } })

$envMeta = Parse-EnvironmentFromMarkdown -Dir $ResultsDir

# --- 2. Parse Fidelity & Public Standards Conformance from fidelity-report.json ---
$fidelityObj = [ordered]@{
    available   = $false
    generatedAt = $null
    environment = [ordered]@{
        os               = $null
        runtime          = $null
        openXmlVersion   = $null
        questPdfVersion  = $null
        skiaSharpVersion = $null
        markdigVersion   = $null
    }
    summary     = [ordered]@{ total = 0; passed = 0; failed = 0 }
    cases       = @()
}

$conformanceObj = [ordered]@{
    available     = $false
    suitesTotal   = 0
    suitesPassed  = 0
    suitesFailed  = 0
    vectorsTotal  = 0
    vectorsPassed = 0
    suites        = @()
}

if (Test-Path $FidelityReportPath) {
    $fidRaw = Read-Utf8Text $FidelityReportPath
    $fidJson = $fidRaw | ConvertFrom-Json

    $fidelityObj.available = $true
    if ($fidJson.PSObject.Properties.Name -contains "generatedAt") {
        $fidelityObj.generatedAt = [string]$fidJson.generatedAt
    }
    if ($fidJson.PSObject.Properties.Name -contains "environment" -and $null -ne $fidJson.environment) {
        $fe = $fidJson.environment
        $fidelityObj.environment = [ordered]@{
            os               = if ($fe.PSObject.Properties.Name -contains "os") { [string]$fe.os } else { $null }
            runtime          = if ($fe.PSObject.Properties.Name -contains "runtime") { [string]$fe.runtime } else { $null }
            openXmlVersion   = if ($fe.PSObject.Properties.Name -contains "openXmlVersion") { [string]$fe.openXmlVersion } else { $null }
            questPdfVersion  = if ($fe.PSObject.Properties.Name -contains "questPdfVersion") { [string]$fe.questPdfVersion } else { $null }
            skiaSharpVersion = if ($fe.PSObject.Properties.Name -contains "skiaSharpVersion") { [string]$fe.skiaSharpVersion } else { $null }
            markdigVersion   = if ($fe.PSObject.Properties.Name -contains "markdigVersion") { [string]$fe.markdigVersion } else { $null }
        }
    }

    $casesOut = [System.Collections.Generic.List[object]]::new()
    $fidPassed = 0
    $fidFailed = 0

    if ($fidJson.PSObject.Properties.Name -contains "fidelityCases" -and $null -ne $fidJson.fidelityCases) {
        foreach ($fc in @($fidJson.fidelityCases)) {
            $metrics = [string]$fc.metrics
            $status = ([string]$fc.status).ToUpperInvariant()
            if ($status -eq "PASS") { $fidPassed++ } else { $fidFailed++ }

            $psnrNum = $null
            $psnrDisplay = $null
            if ($fc.PSObject.Properties.Name -contains "psnrDb" -and $null -ne $fc.psnrDb) {
                $pStr = [string]$fc.psnrDb
                if ($pStr -match '^(INF|Infinity)$') {
                    $psnrDisplay = "∞ dB"
                } else {
                    $pv = Parse-DoubleInvariant $pStr
                    if ($null -ne $pv) {
                        if ($pv -ge 999.0) {
                            $psnrDisplay = "∞ dB"
                        } else {
                            $psnrNum = [Math]::Round($pv, 2)
                            $psnrDisplay = [string]::Format($inv, "{0:F2} dB", $psnrNum)
                        }
                    }
                }
            }
            if ($null -eq $psnrDisplay -and $metrics -match 'PSNR\s*=\s*(INF|∞|Infinity)') {
                $psnrDisplay = "∞ dB"
            } elseif ($null -eq $psnrDisplay -and $metrics -match 'PSNR\s*=\s*([0-9]+(?:\.[0-9]+)?)') {
                $pv = Parse-DoubleInvariant $Matches[1]
                if ($null -ne $pv) {
                    $psnrNum = [Math]::Round($pv, 2)
                    $psnrDisplay = [string]::Format($inv, "{0:F2} dB", $psnrNum)
                }
            }

            $ssimNum = $null
            if ($fc.PSObject.Properties.Name -contains "ssim" -and $null -ne $fc.ssim) {
                $sv = Parse-DoubleInvariant ([string]$fc.ssim)
                if ($null -ne $sv) { $ssimNum = [Math]::Round($sv, 5) }
            }
            if ($null -eq $ssimNum -and $metrics -match 'SSIM\s*=\s*([0-9]+(?:\.[0-9]+)?)') {
                $sv = Parse-DoubleInvariant $Matches[1]
                if ($null -ne $sv) { $ssimNum = [Math]::Round($sv, 5) }
            }

            $cat = if ($fc.PSObject.Properties.Name -contains "category" -and -not [string]::IsNullOrWhiteSpace([string]$fc.category)) {
                ([string]$fc.category).ToLowerInvariant()
            } else {
                "pdf"
            }

            $casesOut.Add([ordered]@{
                name        = [string]$fc.name
                category    = $cat
                target      = [string]$fc.target
                status      = $status
                metrics     = $metrics
                psnrDb      = $psnrNum
                psnrDisplay = $psnrDisplay
                ssim        = $ssimNum
            })
        }
    }

    $fidelityObj.cases = [object[]]$casesOut.ToArray()
    $fidelityObj.summary = [ordered]@{
        total  = $casesOut.Count
        passed = $fidPassed
        failed = $fidFailed
    }

    $suitesOut = [System.Collections.Generic.List[object]]::new()
    $confPassed = 0
    $confFailed = 0
    $vecTotal = 0
    $vecPassed = 0

    if ($fidJson.PSObject.Properties.Name -contains "conformanceSuites" -and $null -ne $fidJson.conformanceSuites) {
        foreach ($cs in @($fidJson.conformanceSuites)) {
            $status = ([string]$cs.status).ToUpperInvariant()
            if ($status -eq "PASS") { $confPassed++ } else { $confFailed++ }

            $vt = 0
            $vp = 0
            if ($cs.PSObject.Properties.Name -contains "vectorsTotal" -and $null -ne $cs.vectorsTotal) {
                $vt = [int]$cs.vectorsTotal
            }
            if ($cs.PSObject.Properties.Name -contains "vectorsPassed" -and $null -ne $cs.vectorsPassed) {
                $vp = [int]$cs.vectorsPassed
            }
            $vecTotal += $vt
            $vecPassed += $vp

            $suitesOut.Add([ordered]@{
                name          = [string]$cs.name
                standard      = [string]$cs.standard
                reference     = [string]$cs.reference
                vectorsTotal  = $vt
                vectorsPassed = $vp
                status        = $status
                metrics       = [string]$cs.metrics
            })
        }
    }

    $conformanceObj = [ordered]@{
        available     = ($suitesOut.Count -gt 0)
        suitesTotal   = $suitesOut.Count
        suitesPassed  = $confPassed
        suitesFailed  = $confFailed
        vectorsTotal  = $vecTotal
        vectorsPassed = $vecPassed
        suites        = [object[]]$suitesOut.ToArray()
    }
}

# --- 3. Parse Multi-Core Batch Concurrency Report ---
$batchReportPath = Join-Path $ResultsDir "BatchDocumentThroughput-report.md"
$batchThroughput = Parse-BatchThroughputReport -Path $batchReportPath

# --- 4. Assemble Final Payload & Write UTF-8 JS ---
$payload = [ordered]@{
    schemaVersion = 1
    generatedAt   = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", $inv)
    latestCsvAt   = if ($null -ne $latestCsvTime) { $latestCsvTime.ToString("yyyy-MM-ddTHH:mm:ssZ", $inv) } else { $null }
    environment   = $envMeta
    speed         = [ordered]@{
        totalMeasurements = $totalSpeedRows
        totalScenarios    = $scenariosList.Count
        totalSuites       = $suitesSeen.Count
        comparedScenarios = $comparedCount
        morionFasterCount = $fasterCount
        groups            = $groupMeta
        scenarios         = [object[]]$orderedScenarios
        batchThroughput   = $batchThroughput
    }
    fidelity      = $fidelityObj
    conformance   = $conformanceObj
}

$jsonBody = ConvertTo-CleanJson -Object $payload
$jsOutput = "// Auto-generated by docs/generate-benchmarks-data.ps1 from real BenchmarkDotNet CSVs and fidelity-report.json.`n" +
            "// Do not edit by hand; re-run powershell -ExecutionPolicy Bypass -File docs/generate-benchmarks-data.ps1`n" +
            "window.MORION_BENCHMARK_DATA = " + $jsonBody + ";`n"

[System.IO.File]::WriteAllText($OutputPath, $jsOutput, $utf8NoBom)

Write-Host "Generated $OutputPath"
Write-Host ("  Speed:       {0} measurements across {1} scenarios ({2} suites); Morion >= Baseline on {3}/{4} compared scenarios" -f $totalSpeedRows, $scenariosList.Count, $suitesSeen.Count, $fasterCount, $comparedCount)
Write-Host ("  Fidelity:    available={0}, {1}/{2} PASS ({3} FAIL)" -f $fidelityObj.available, $fidelityObj.summary.passed, $fidelityObj.summary.total, $fidelityObj.summary.failed)
Write-Host ("  Conformance: available={0}, {1}/{2} suites PASS ({3}/{4} vectors)" -f $conformanceObj.available, $conformanceObj.suitesPassed, $conformanceObj.suitesTotal, $conformanceObj.vectorsPassed, $conformanceObj.vectorsTotal)
Write-Host ("  Batch Stress:{0} rows ({1})" -f $(if ($batchThroughput) { $batchThroughput.rows.Count } else { 0 }), $(if ($batchThroughput) { $batchThroughput.source } else { "none" }))

if ($comparedCount -gt 0) {
    $readmeChartsScript = Join-Path $PSScriptRoot "generate-readme-charts.ps1"
    if (Test-Path $readmeChartsScript) {
        & $readmeChartsScript -DataJsPath $OutputPath -AssetsDir (Join-Path $PSScriptRoot "assets")
    }

    $mdReportScript = Join-Path $PSScriptRoot "generate-benchmarks-markdown.ps1"
    if (Test-Path $mdReportScript) {
        & $mdReportScript -DataJsPath $OutputPath -RepoRoot $RepoRoot
    }
}
