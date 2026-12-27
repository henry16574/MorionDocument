param(
    [int]$Trials = 3,
    [switch]$SkipE2E
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$pubRoot = Join-Path $repoRoot '.verify_parity_publish'
$shotsRoot = Join-Path $repoRoot '.verify_parity_screenshots'
$resultsDir = Join-Path $PSScriptRoot 'results'
New-Item -ItemType Directory -Force -Path $resultsDir | Out-Null

$apps = @(
    @{ app = 'Document'; slug = 'document'; winuiExe = 'Morion.Office.Document.exe'; aeroExe = 'Morion.Office.Document.AeroUi.exe'; linuxDll = 'Morion.Office.Document.AeroUi.dll' },
    @{ app = 'SpreadSheet'; slug = 'spreadsheet'; winuiExe = 'Morion.Office.SpreadSheet.exe'; aeroExe = 'Morion.Office.SpreadSheet.AeroUi.exe'; linuxDll = 'Morion.Office.SpreadSheet.AeroUi.dll' },
    @{ app = 'Presentation'; slug = 'presentation'; winuiExe = 'Morion.Office.Presentation.exe'; aeroExe = 'Morion.Office.Presentation.AeroUi.exe'; linuxDll = 'Morion.Office.Presentation.AeroUi.dll' },
    @{ app = 'PDFEditor'; slug = 'pdfeditor'; winuiExe = 'Morion.Office.PDFEditor.exe'; aeroExe = 'Morion.Office.PDFEditor.AeroUi.exe'; linuxDll = 'Morion.Office.PDFEditor.AeroUi.dll' },
    @{ app = 'Markdown'; slug = 'markdown'; winuiExe = 'Morion.Office.Markdown.exe'; aeroExe = 'Morion.Office.Markdown.AeroUi.exe'; linuxDll = 'Morion.Office.Markdown.AeroUi.dll' }
)

function Get-FootprintStats([string]$dir, [string]$mainFile) {
    if (-not (Test-Path $dir)) { throw "Missing publish directory: $dir" }
    $all = Get-ChildItem $dir -Recurse -File
    $deploy = $all | Where-Object { $_.Extension -notin '.pdb', '.xml', '.pri.bak' }
    $mainPath = Join-Path $dir $mainFile
    if (-not (Test-Path $mainPath)) { throw "Missing main binary: $mainPath" }
    $mainBytes = (Get-Item $mainPath).Length
    $totalDeployBytes = ($deploy | Measure-Object -Property Length -Sum).Sum
    $dllFiles = @($deploy | Where-Object { $_.Extension -eq '.dll' })
    $dllTotalBytes = ($dllFiles | Measure-Object -Property Length -Sum).Sum
    $skiaFiles = @($deploy | Where-Object { $_.Name -match 'SkiaSharp|HarfBuzz' })
    $hasRuntimesDir = Test-Path (Join-Path $dir 'runtimes')
    return [ordered]@{
        directory = $dir
        mainFile = $mainFile
        mainBytes = [long]$mainBytes
        deployFileCount = @($deploy).Count
        deployTotalBytes = [long]$totalDeployBytes
        dllCount = $dllFiles.Count
        dllTotalBytes = [long]$dllTotalBytes
        skiaHarfBuzzCount = $skiaFiles.Count
        hasRuntimesFolder = $hasRuntimesDir
    }
}

function Get-Median([double[]]$values) {
    $sorted = $values | Sort-Object
    $n = $sorted.Count
    if ($n -eq 0) { return 0.0 }
    if (($n % 2) -eq 1) { return [double]$sorted[[int][Math]::Floor($n / 2.0)] }
    return ([double]$sorted[($n / 2) - 1] + [double]$sorted[$n / 2]) / 2.0
}

function Invoke-ColdStartTrial([string]$exePath, [string]$outJson, [string]$readyFile, [int]$timeoutSec = 90) {
    if (Test-Path $outJson) { Remove-Item $outJson -Force }
    if (Test-Path $readyFile) { Remove-Item $readyFile -Force }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exePath
    $psi.WorkingDirectory = Split-Path -Parent $exePath
    $psi.Arguments = "--benchmark `"$outJson`" --ready-file `"$readyFile`""
    $psi.UseShellExecute = $false

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $proc) { throw "Failed to start $exePath" }

    $ttffWallMs = -1.0
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    while (-not $proc.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        if ($ttffWallMs -lt 0 -and (Test-Path $readyFile)) {
            $ttffWallMs = $sw.Elapsed.TotalMilliseconds
        }
        Start-Sleep -Milliseconds 15
    }

    if (-not $proc.HasExited) {
        $proc.Kill($true)
        throw "Benchmark timed out after ${timeoutSec}s: $exePath"
    }

    $totalRunMs = $sw.Elapsed.TotalMilliseconds
    if ($ttffWallMs -lt 0 -and (Test-Path $readyFile)) {
        $ttffWallMs = $totalRunMs
    }

    if ($proc.ExitCode -ne 0) {
        throw "Benchmark exited with code $($proc.ExitCode): $exePath"
    }
    if (-not (Test-Path $outJson)) {
        throw "Missing benchmark JSON: $outJson"
    }

    $data = Get-Content $outJson -Raw | ConvertFrom-Json
    return [ordered]@{
        externalWallTtffMs = [Math]::Round($ttffWallMs, 2)
        totalWallRunMs = [Math]::Round($totalRunMs, 2)
        report = $data
    }
}

function Invoke-VerifyGuiRun([string]$exePath, [string]$argsString, [string]$workDir, [int]$timeoutSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exePath
    $psi.WorkingDirectory = $workDir
    $psi.Arguments = $argsString
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    $peakWs = [long]0
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $proc) { throw "Failed to start E2E $exePath $argsString" }

    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    while (-not $proc.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        try {
            $proc.Refresh()
            if ($proc.PeakWorkingSet64 -gt $peakWs) { $peakWs = $proc.PeakWorkingSet64 }
        } catch {}
        Start-Sleep -Milliseconds 30
    }

    if (-not $proc.HasExited) {
        $proc.Kill($true)
        throw "E2E timed out: $exePath $argsString"
    }

    $elapsedMs = $sw.Elapsed.TotalMilliseconds
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    if ($proc.ExitCode -ne 0) {
        throw "E2E failed ($($proc.ExitCode)) for $exePath $argsString`nSTDOUT: $stdout`nSTDERR: $stderr"
    }

    return [ordered]@{
        passed = $true
        elapsedMs = [Math]::Round($elapsedMs, 2)
        peakWorkingSetBytes = [long]$peakWs
    }
}

function Convert-ToWslPath([string]$winPath) {
    $full = [System.IO.Path]::GetFullPath($winPath)
    $drive = $full.Substring(0, 1).ToLowerInvariant()
    $rest = $full.Substring(2).Replace('\', '/')
    return "/mnt/$drive$rest"
}

Write-Host '=== Step 1: Single-RID (win-x64 / linux-x64) Deployment Footprints ==='
Write-Host 'NOTE: Comparing single-format trimmed NativeAOT (EnableMinimalAot=true, zero-Skia) against multi-format untrimmed WinUI 3 + Windows App SDK + SkiaSharp.'
$footprints = [ordered]@{}
foreach ($a in $apps) {
    $winuiDir = Join-Path (Join-Path $pubRoot 'winui-x64') $a.app
    $aeroWinDir = Join-Path (Join-Path $pubRoot 'aeroui-aot-x64') $a.app
    $aeroLinuxDir = Join-Path (Join-Path $pubRoot 'aeroui-linux-x64') $a.app
    $aeroCsproj = Join-Path $repoRoot ("apps\Morion.Office.$($a.app).AeroUi\Morion.Office.$($a.app).AeroUi.csproj")
    $hasMinimalAot = (Test-Path $aeroCsproj) -and ((Get-Content $aeroCsproj -Raw) -match 'EnableMinimalAot')

    $fpWin = Get-FootprintStats $winuiDir $a.winuiExe
    $fpAero = Get-FootprintStats $aeroWinDir $a.aeroExe
    $fpLinux = Get-FootprintStats $aeroLinuxDir $a.linuxDll

    $fpWin['footprintProfile'] = 'Multi-format untrimmed WinUI 3 + Windows App SDK + SkiaSharp/HarfBuzz (JIT)'
    $fpAero['footprintProfile'] = if ($hasMinimalAot) { 'Single-format trimmed NativeAOT (EnableMinimalAot=true, zero-Skia)' } else { 'Trimmed NativeAOT (zero-Skia, no EnableMinimalAot switch)' }
    $fpLinux['footprintProfile'] = if ($hasMinimalAot) { 'Single-format trimmed Linux x64 (EnableMinimalAot=true, zero-Skia)' } else { 'Linux x64 deployment (zero-Skia, no EnableMinimalAot switch)' }

    if ($fpAero.skiaHarfBuzzCount -ne 0 -or $fpLinux.skiaHarfBuzzCount -ne 0) {
        throw "SkiaSharp/HarfBuzz contamination found in $($a.app) AeroUi publish folder!"
    }

    $footprints["winui-$($a.slug)"] = $fpWin
    $footprints["aeroui-aot-$($a.slug)"] = $fpAero
    $footprints["aeroui-linux-$($a.slug)"] = $fpLinux

    $aeroProfileTag = if ($hasMinimalAot) { 'single-format EnableMinimalAot=true' } else { 'no EnableMinimalAot' }
    Write-Host ("  [{0}] WinUI (multi-format untrimmed) win-x64={1:N2} MB (Skia={2}) | AeroUi AOT ({3}) win-x64={4:N2} MB (exe={5:N2} MB, Skia={6}) | AeroUi linux-x64={7:N2} MB" -f `
        $a.app, ($fpWin.deployTotalBytes / 1MB), $fpWin.skiaHarfBuzzCount, $aeroProfileTag, ($fpAero.deployTotalBytes / 1MB), ($fpAero.mainBytes / 1MB), $fpAero.skiaHarfBuzzCount, ($fpLinux.deployTotalBytes / 1MB))
}

Write-Host "=== Step 2: Live Window GPU Benchmark ($Trials Cold-Start Trials per App) ==="
$allTrials = [ordered]@{}
$medians = [ordered]@{}

foreach ($a in $apps) {
    foreach ($fw in @('winui', 'aeroui')) {
        $key = "$fw-$($a.slug)"
        $dir = if ($fw -eq 'winui') { Join-Path (Join-Path $pubRoot 'winui-x64') $a.app } else { Join-Path (Join-Path $pubRoot 'aeroui-aot-x64') $a.app }
        $exeName = if ($fw -eq 'winui') { $a.winuiExe } else { $a.aeroExe }
        $exePath = Join-Path $dir $exeName

        Write-Host "Running $Trials trials for $key ..."
        $trialList = @()
        for ($i = 1; $i -le $Trials; $i++) {
            $outJson = Join-Path $resultsDir "$key-trial-$i.json"
            $readyFile = Join-Path $resultsDir "$key-ready-$i.txt"
            $t = Invoke-ColdStartTrial $exePath $outJson $readyFile
            if (-not $t.report.verification.passed) {
                throw "Benchmark verification failed on $key trial $i"
            }
            $trialList += $t
            $pacingTag = if ($t.report.PSObject.Properties.Name -contains 'presentationPacing') { [string]$t.report.presentationPacing } else { 'unspecified' }
            $presentedLabel = if ($fw -eq 'winui') { 'VsyncPresentedFPS' } else { 'SyncPresentedFPS' }
            Write-Host ("  [{0} #{1}] Backend={2}, Runtime={3}, Pacing={4}, TTFF={5:N2} ms, UncappedCpuBuildMs={6:N2}, {7}={8:N1}, IdleWS={9:N1} MB, PeakWS={10:N1} MB" -f `
                $key, $i, $t.report.backend, $t.report.runtime, $pacingTag, $t.externalWallTtffMs, `
                [double]$t.report.workloads.uncappedWorkRender.latencyAvgMs, `
                $presentedLabel, `
                [double]$t.report.workloads.livePresentedRender.opsPerSec, `
                ([double]$t.report.coldIdle.workingSetBytes / 1MB), `
                ([double]$t.report.postStress.peakWorkingSetBytes / 1MB))
            Start-Sleep -Milliseconds 500
        }
        $allTrials[$key] = $trialList

        $wlMedians = [ordered]@{}
        $wlNames = $trialList[0].report.workloads.PSObject.Properties.Name
        foreach ($wn in $wlNames) {
            $wlMedians[$wn] = [ordered]@{
                ops = [int]$trialList[0].report.workloads.$wn.ops
                elapsedMs = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.elapsedMs })), 3)
                opsPerSec = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.opsPerSec })), 2)
                cpuTimeMs = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.cpuTimeMs })), 3)
                allocBytes = [long](Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.allocBytes }))
                gen0 = [int](Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.gen0 }))
                gen1 = [int](Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.gen1 }))
                gen2 = [int](Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.gen2 }))
                latencyAvgMs = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.latencyAvgMs })), 4)
                latencyP50Ms = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.latencyP50Ms })), 4)
                latencyP95Ms = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.latencyP95Ms })), 4)
                latencyP99Ms = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.latencyP99Ms })), 4)
                latencyMaxMs = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.$wn.latencyMaxMs })), 4)
            }
        }

        $isWinUi = $fw -eq 'winui'
        $presentedAvgMsMedian = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.workloads.livePresentedRender.latencyAvgMs })), 4)
        $medians[$key] = [ordered]@{
            framework = $trialList[0].report.framework
            sample = $trialList[0].report.sample
            runtime = $trialList[0].report.runtime
            backend = $trialList[0].report.backend
            presentationPacing = if ($trialList[0].report.PSObject.Properties.Name -contains 'presentationPacing') { [string]$trialList[0].report.presentationPacing } else { if ($isWinUi) { 'CompositionTarget.Rendering (VSync-paced)' } else { 'Uncapped synchronous RenderFrameNow() (no VSync wait)' } }
            uncappedCpuBuildMs = $wlMedians['uncappedWorkRender'].latencyAvgMs
            vsyncPresentedMs = if ($isWinUi) { $presentedAvgMsMedian } else { $null }
            syncPresentedMs = if (-not $isWinUi) { $presentedAvgMsMedian } else { $null }
            externalWallTtffMs = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.externalWallTtffMs })), 2)
            internalStartupMs = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.internalStartupMs })), 2)
            coldIdleWorkingSetBytes = [long](Get-Median ($trialList | ForEach-Object { [double]$_.report.coldIdle.workingSetBytes }))
            coldIdlePrivateBytes = [long](Get-Median ($trialList | ForEach-Object { [double]$_.report.coldIdle.privateMemoryBytes }))
            coldIdleManagedHeapBytes = [long](Get-Median ($trialList | ForEach-Object { [double]$_.report.coldIdle.managedHeapBytes }))
            coldIdleThreads = [int](Get-Median ($trialList | ForEach-Object { [double]$_.report.coldIdle.threads }))
            coldIdleHandles = [int](Get-Median ($trialList | ForEach-Object { [double]$_.report.coldIdle.handles }))
            coldIdleModules = [int](Get-Median ($trialList | ForEach-Object { [double]$_.report.coldIdle.loadedModules }))
            idleCpuMs = [Math]::Round((Get-Median ($trialList | ForEach-Object { [double]$_.report.idleCpu.cpuTimeMs })), 3)
            postStressWorkingSetBytes = [long](Get-Median ($trialList | ForEach-Object { [double]$_.report.postStress.workingSetBytes }))
            peakWorkingSetBytes = [long](Get-Median ($trialList | ForEach-Object { [double]$_.report.postStress.peakWorkingSetBytes }))
            peakPrivateBytes = [long](Get-Median ($trialList | ForEach-Object { [double]$_.report.postStress.peakPrivateMemoryBytes }))
            workloads = $wlMedians
        }
    }
}

$e2e = [ordered]@{}
if (-not $SkipE2E) {
    Write-Host '=== Step 3: E2E --verify-gui & Fluent 2 Screenshot Capture ==='
    Write-Host 'NOTE: WinUI --verify-gui runs live windowed; AeroUi --verify-gui runs headless (OfficeAeroAppHost). Do not compute direct cross-mode speedups.'
    foreach ($a in $apps) {
        $winShotDir = Join-Path (Join-Path $shotsRoot 'winui') $a.app
        $aeroWinShotDir = Join-Path (Join-Path $shotsRoot 'aeroui-win') $a.app
        $aeroLinuxShotDir = Join-Path (Join-Path $shotsRoot 'aeroui-linux') $a.app
        New-Item -ItemType Directory -Force -Path $winShotDir, $aeroWinShotDir, $aeroLinuxShotDir | Out-Null

        $winExe = Join-Path (Join-Path (Join-Path $pubRoot 'winui-x64') $a.app) $a.winuiExe
        $aeroWinExe = Join-Path (Join-Path (Join-Path $pubRoot 'aeroui-aot-x64') $a.app) $a.aeroExe
        $aeroLinuxDir = Join-Path (Join-Path $pubRoot 'aeroui-linux-x64') $a.app

        $e2eWinUi = Invoke-VerifyGuiRun $winExe "--verify-gui --screenshots `"$winShotDir`"" (Split-Path -Parent $winExe)
        $e2eAeroWin = Invoke-VerifyGuiRun $aeroWinExe "--verify-gui --screenshots `"$aeroWinShotDir`"" (Split-Path -Parent $aeroWinExe)

        $wslDll = Convert-ToWslPath (Join-Path $aeroLinuxDir $a.linuxDll)
        $wslShots = Convert-ToWslPath $aeroLinuxShotDir
        $e2eAeroLinux = Invoke-VerifyGuiRun 'wsl.exe' "-d Ubuntu-24.04 -- dotnet `"$wslDll`" --verify-gui --screenshots `"$wslShots`"" $repoRoot

        $e2eWinUi['executionMode'] = 'live-windowed'
        $e2eAeroWin['executionMode'] = 'headless-windowless'
        $e2eAeroLinux['executionMode'] = 'headless-windowless'

        $e2e["winui-$($a.slug)"] = $e2eWinUi
        $e2e["aeroui-aot-$($a.slug)"] = $e2eAeroWin
        $e2e["aeroui-linux-$($a.slug)"] = $e2eAeroLinux

        Write-Host ("  [{0} E2E] WinUI (windowed)={1:N0} ms | AeroUi Win (headless)={2:N0} ms | AeroUi Linux (headless)={3:N0} ms" -f `
            $a.app, $e2eWinUi.elapsedMs, $e2eAeroWin.elapsedMs, $e2eAeroLinux.elapsedMs)
    }
}

$summary = [ordered]@{
    generatedAt = [DateTime]::Now.ToString('O')
    trials = $Trials
    footprints = $footprints
    medians = $medians
    e2e = $e2e
    rawTrials = $allTrials
}

$summaryPath = Join-Path $resultsDir 'office-parity-summary.json'
$summary | ConvertTo-Json -Depth 12 | Set-Content -Path $summaryPath -Encoding UTF8
Write-Host "Summary written to $summaryPath"
