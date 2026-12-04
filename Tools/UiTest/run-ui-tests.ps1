<#
.SYNOPSIS
    UI fit tests for Classic Control Panel (used by the @ui-tester agent).

.DESCRIPTION
    1. Builds the app into Tools\UiTest\out\app (so a running copy or Visual Studio locking bin\ does not matter).
    2. Compiles UiFitHarness.cs with the .NET Framework C# compiler.
    3. Opens every page at several window sizes and every dialog tab, checks for clipped / hidden /
       overlapping / off-center content, trimmed text, horizontal scrollbars and binding errors.

    Results go to Tools\UiTest\out\results:
      report.md            matrix of views x sizes + every issue
      sheets\<view>.png    contact sheet per view (all sizes, issues outlined red/orange)
      shots\*.png          individual screenshots (*.issues.png = with outlines)

    Exit code: 0 = no errors, 1 = errors found, 2 = harness crashed, 3 = build failed.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Tools\UiTest\run-ui-tests.ps1
.EXAMPLE
    .\Tools\UiTest\run-ui-tests.ps1 -Views 'home,large-icons,small-icons' -Sizes 'min,1920x1080' -Scale 1.5
.EXAMPLE
    .\Tools\UiTest\run-ui-tests.ps1 -Full
#>
[CmdletBinding()]
param(
    # Comma-separated window sizes in DIPs, e.g. 'min,800x600,1920x1080'. 'min' = MainWindow MinWidth x MinHeight.
    [string]$Sizes,
    # Comma-separated view names; a trailing * matches a prefix: 'home,category:*,applet:display,dialog:*'.
    [string]$Views,
    # Screenshot scale (1.5 = 144 dpi) to inspect high-DPI rendering.
    [double]$Scale = 1.0,
    # Test every applet at every size (default: smallest and largest size only, except core pages).
    [switch]$Full,
    [switch]$NoDialogs,
    # Reuse the last build in out\app.
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$projectDir = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$outDir     = Join-Path $PSScriptRoot 'out'
$appDir     = Join-Path $outDir 'app'
$resultsDir = Join-Path $outDir 'results'

if (-not $NoBuild) {
    Write-Host "Building app -> $appDir"
    & dotnet build (Join-Path $projectDir 'ClassicControlPanel.csproj') -nologo -v q "-p:OutDir=$appDir/"
    if ($LASTEXITCODE -ne 0) { Write-Host 'App build failed.' -ForegroundColor Red; exit 3 }
}

$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fw 'csc.exe'))) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$wpf = Join-Path $fw 'WPF'
$harness = Join-Path $appDir 'UiFitHarness.exe'
Write-Host 'Compiling UiFitHarness.cs'
& (Join-Path $fw 'csc.exe') /nologo /target:exe /optimize "/out:$harness" `
    "/r:$appDir\ClassicControlPanel.exe" "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" `
    "/r:$wpf\WindowsBase.dll" /r:System.Xaml.dll (Join-Path $PSScriptRoot 'UiFitHarness.cs')
if ($LASTEXITCODE -ne 0) { Write-Host 'Harness compile failed.' -ForegroundColor Red; exit 3 }

# Use the same user-supplied icon overrides as the normal build, so screenshots match what the user sees.
$userThemes = Join-Path $projectDir 'bin\Debug\net48\Themes'
if (Test-Path $userThemes) { Copy-Item (Join-Path $userThemes '*') (Join-Path $appDir 'Themes') -Recurse -Force }

if (Test-Path $resultsDir) { Remove-Item -LiteralPath $resultsDir -Recurse -Force }
$harnessArgs = @('--out', $resultsDir, '--scale', $Scale.ToString([Globalization.CultureInfo]::InvariantCulture))
if ($Sizes)     { $harnessArgs += @('--sizes', $Sizes) }
if ($Views)     { $harnessArgs += @('--views', $Views) }
if ($Full)      { $harnessArgs += '--full' }
if ($NoDialogs) { $harnessArgs += '--no-dialogs' }

Write-Host 'Running UI fit checks'
& $harness @harnessArgs
exit $LASTEXITCODE
