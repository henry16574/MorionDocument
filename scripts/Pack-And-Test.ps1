#requires -Version 5.1
param(
    [string]$Configuration = "Release",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$feedDir = if (-not [string]::IsNullOrWhiteSpace($env:MORION_LOCAL_NUPKG_FEED)) {
    [System.IO.Path]::GetFullPath($env:MORION_LOCAL_NUPKG_FEED)
}
else {
    [System.IO.Path]::GetFullPath((Join-Path $repoRoot "..\MorionData\local-nupkgs"))
}
New-Item -ItemType Directory -Force -Path $feedDir | Out-Null

function Clear-NuGetPackageCache {
    param([string]$PackageId, [string]$Version)
    $cacheDir = Join-Path $env:USERPROFILE ".nuget\packages\$($PackageId.ToLowerInvariant())\$Version"
    if (Test-Path $cacheDir) {
        Remove-Item -LiteralPath $cacheDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$propsPath = Join-Path $repoRoot "Directory.Build.props"
$pkgVersion = "1.1.0"
if (Test-Path $propsPath) {
    [xml]$propsXml = Get-Content -Path $propsPath -Encoding UTF8
    foreach ($pg in @($propsXml.Project.PropertyGroup)) {
        if ($null -ne $pg -and $pg.PSObject.Properties["Version"] -and -not [string]::IsNullOrWhiteSpace($pg.Version)) {
            $pkgVersion = $pg.Version.Trim()
            break
        }
    }
}

$docPackTargets = @(
    @{ Proj = "src\Morion.Document.Core\Morion.Document.Core.csproj"; Id = "Morion.Document.Core"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.OoxmlCommon\Morion.Document.OoxmlCommon.csproj"; Id = "Morion.Document.OoxmlCommon"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.Wordprocessing\Morion.Document.Wordprocessing.csproj"; Id = "Morion.Document.Wordprocessing"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.Presentation\Morion.Document.Presentation.csproj"; Id = "Morion.Document.Presentation"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.Spreadsheet\Morion.Document.Spreadsheet.csproj"; Id = "Morion.Document.Spreadsheet"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.Pdf\Morion.Document.Pdf.csproj"; Id = "Morion.Document.Pdf"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document\Morion.Document.csproj"; Id = "Morion.Document"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.Graphics\Morion.Document.Graphics.csproj"; Id = "Morion.Document.Graphics"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.Markdown.Core\Morion.Document.Markdown.Core.csproj"; Id = "Morion.Document.Markdown.Core"; Ver = $pkgVersion },
    @{ Proj = "src\Morion.Document.Markdown\Morion.Document.Markdown.csproj"; Id = "Morion.Document.Markdown"; Ver = $pkgVersion }
)

foreach ($t in $docPackTargets) {
    $fullProj = Join-Path $repoRoot $t.Proj
    Write-Host "==> Packing $($t.Id) ($Configuration) -> $feedDir" -ForegroundColor Cyan
    & dotnet pack $fullProj -c $Configuration -p:PackageOutputPath="$feedDir" --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet pack failed for $($t.Id) (exit=$LASTEXITCODE)"
    }
    Clear-NuGetPackageCache -PackageId $t.Id -Version $t.Ver
}

if (-not $SkipTests) {
    $testProjs = @(
        "tests\Morion.Document.Tests\Morion.Document.Tests.csproj",
        "tests\Morion.Document.Graphics.Tests\Morion.Document.Graphics.Tests.csproj",
        "tests\Morion.Document.Markdown.Tests\Morion.Document.Markdown.Tests.csproj",
        "tests\Morion.Document.Markdown.Core.Tests\Morion.Document.Markdown.Core.Tests.csproj",
        "tests\Morion.Document.Pdf.StandaloneTests\Morion.Document.Pdf.StandaloneTests.csproj",
        "tests\Morion.Document.Spreadsheet.StandaloneTests\Morion.Document.Spreadsheet.StandaloneTests.csproj",
        "tests\Morion.Document.Wordprocessing.StandaloneTests\Morion.Document.Wordprocessing.StandaloneTests.csproj",
        "tests\Morion.Document.Presentation.StandaloneTests\Morion.Document.Presentation.StandaloneTests.csproj",
        "tests\Morion.Document.Graphics.StandaloneTests\Morion.Document.Graphics.StandaloneTests.csproj"
    )
    foreach ($tp in $testProjs) {
        $fullTest = Join-Path $repoRoot $tp
        if (-not (Test-Path $fullTest)) {
            Write-Host "==> Skipping missing test project: $tp" -ForegroundColor Yellow
            continue
        }
        Write-Host "==> Testing $(Split-Path -Leaf $fullTest) ($Configuration)..." -ForegroundColor Cyan
        & dotnet test $fullTest -c $Configuration --disable-build-servers
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet test failed for $tp (exit=$LASTEXITCODE)"
        }
    }
}

Write-Host "Morion Document Pack-And-Test complete." -ForegroundColor Green
