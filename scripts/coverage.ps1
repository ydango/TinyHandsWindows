<#
  Runs the tests and shows how much of the code they ran. Fails if a test fails, or if the logic
  classes drop below the minimum. The classes that talk to Windows (toolbar, hooks, overlay) are
  shown but have no minimum: they are kept thin, and are checked by running the app.

    .\scripts\coverage.ps1           # build, test, report
    .\scripts\coverage.ps1 -Details  # also list every file
#>
param(
    [string]$Configuration = "Debug",
    [switch]$NoBuild,
    [switch]$Details,
    [double]$Minimum = 90
)
$ErrorActionPreference = "Stop"

# Paths under src/TinyHands that hold decisions rather than Windows calls. A new file in Pointer/ counts by itself.
$logic = "Pointer/*", "Input/ClickRouter.cs", "Input/ShiftTapDetector.cs",
    "App/Command.cs", "App/SingleInstance.cs", "App/StateFile.cs"

$root = Split-Path $PSScriptRoot # the repository
$results = Join-Path $root "TestResults/coverage"
if (Test-Path $results) { Remove-Item $results -Recurse -Force } # last run's report

$testArgs = @(
    "test", (Join-Path $root "TinyHands.slnx"), "-c", $Configuration
    "--collect", "Code Coverage;Format=cobertura"
    "--logger", "trx;LogFileName=results.trx"
    "--results-directory", $results
)
if ($NoBuild) { $testArgs += "--no-build" }
dotnet @testArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$report = Get-ChildItem $results -Recurse -Filter *.cobertura.xml | Select-Object -First 1
if (-not $report) { throw "The tests ran, but no coverage report was written." }

# file -> line number -> was it run? A line can appear more than once (lambdas, partial classes).
$files = @{}
foreach ($class in ([xml](Get-Content $report.FullName -Raw)).SelectNodes("//class")) {
    $path = $class.filename.Replace("\", "/")
    if ($path -notmatch "(?:^|/)src/TinyHands/(?!obj/)(.+)$" -or $path -like "*DevTools*") { continue }
    $file = $Matches[1]
    if (-not $files.ContainsKey($file)) { $files[$file] = @{} }
    foreach ($line in $class.SelectNodes(".//line")) {
        $number = [int]$line.number
        $files[$file][$number] = $files[$file][$number] -or ([long]$line.hits -gt 0)
    }
}
if ($files.Count -eq 0) { throw "The coverage report has no TinyHands files in it." }

function Measure-Coverage([string]$Name, [string[]]$Paths) {
    $run = 0; $total = 0
    foreach ($path in $Paths) {
        $run += @($files[$path].Values | Where-Object { $_ }).Count
        $total += $files[$path].Count
    }
    [pscustomobject]@{ Name = $Name; Run = $run; Total = $total; Percent = 100 * $run / [Math]::Max(1, $total) }
}

$all = $files.Keys | Sort-Object
$logicFiles = @($all | Where-Object { $file = $_; $logic | Where-Object { $file -like $_ } })
$logicTotal = Measure-Coverage "**Logic classes** (minimum $Minimum%)" $logicFiles

$rows = @($logicTotal)
$rows += $all | Group-Object { $_.Split("/")[0] } | ForEach-Object { Measure-Coverage "$($_.Name)/" $_.Group }
$rows += Measure-Coverage "Everything" $all
if ($Details) { $rows += $all | ForEach-Object { Measure-Coverage $_ @($_) } | Sort-Object Percent }

$table = @("| Code | Lines run by tests | |", "|---|--:|--:|")
$table += $rows | ForEach-Object { "| $($_.Name) | $($_.Run) of $($_.Total) | $([Math]::Floor($_.Percent))% |" }
$table = $table -join "`n"
Write-Host "`n$table`n"
if ($env:GITHUB_STEP_SUMMARY) { "## Test coverage`n`n$table`n" | Add-Content $env:GITHUB_STEP_SUMMARY } # shown on the build's page

if ($logicTotal.Percent -lt $Minimum) {
    Write-Host ("The tests run {0:0.0}% of the logic classes; the minimum is {1}%. Run .\scripts\coverage.ps1 -Details to see which files." -f $logicTotal.Percent, $Minimum)
    exit 1
}
exit 0
