<#
  Runs the tests and shows how much of the code they ran. Fails if a test fails, or if the normal tests
  run less than the minimum of the logic classes. The classes that talk to Windows (toolbar, hooks,
  overlay) are shown but have no minimum: they are kept thin, and are checked by running the app.

    .\scripts\coverage.ps1            # build, test, report
    .\scripts\coverage.ps1 -Details   # also list every file
    .\scripts\coverage.ps1 -EndToEnd  # also run the end-to-end tests, which take over the mouse
#>
param(
    [string]$Configuration = "Debug",
    [switch]$NoBuild,
    [switch]$Details,
    [switch]$EndToEnd,
    [double]$Minimum = 90
)
$ErrorActionPreference = "Stop"

# Paths under src/TinyHands that hold decisions rather than Windows calls. A new file in Pointer/ counts by itself.
$logic = "Pointer/*", "Input/ClickRouter.cs", "Input/ShiftTapDetector.cs",
    "App/Command.cs", "App/SingleInstance.cs", "App/StateFile.cs", "App/BusyFile.cs"

$root = Split-Path $PSScriptRoot # the repository
$results = Join-Path $root "TestResults/coverage"
if (Test-Path $results) { Remove-Item $results -Recurse -Force } # last run's reports

# Runs tests, and writes their results and coverage report to a folder of their own.
function Invoke-Tests([string]$Name, [string[]]$MoreArgs) {
    dotnet test (Join-Path $root "TinyHands.slnx") -c $Configuration --collect "Code Coverage;Format=cobertura" `
        --logger "trx;LogFileName=$Name.trx" --results-directory (Join-Path $results $Name) @MoreArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

# Adds a report to $Files: file -> line number -> was it run? A line can appear more than once (lambdas, partial classes).
function Read-Report([string]$Name, [hashtable]$Files) {
    $report = Get-ChildItem (Join-Path $results $Name) -Recurse -Filter *.cobertura.xml | Select-Object -First 1
    if (-not $report) { throw "The $Name tests ran, but no coverage report was written." }
    foreach ($class in ([xml](Get-Content $report.FullName -Raw)).SelectNodes("//class")) {
        $path = $class.filename.Replace("\", "/")
        if ($path -notmatch "(?:^|/)src/TinyHands/(?!obj/)(.+)$" -or $path -like "*DevTools*") { continue }
        $file = $Matches[1]
        if (-not $Files.ContainsKey($file)) { $Files[$file] = @{} }
        foreach ($line in $class.SelectNodes(".//line")) {
            $number = [int]$line.number
            $Files[$file][$number] = $Files[$file][$number] -or ([long]$line.hits -gt 0)
        }
    }
    if ($Files.Count -eq 0) { throw "The $Name coverage report has no TinyHands files in it." }
}

function Get-Percent([hashtable]$Files, [string[]]$Paths) {
    $run = 0; $total = 0
    foreach ($path in $Paths) {
        $run += @($Files[$path].Values | Where-Object { $_ }).Count
        $total += $Files[$path].Count
    }
    100 * $run / [Math]::Max(1, $total)
}

$before = $env:TINYHANDS_E2E_TESTS
try {
    $env:TINYHANDS_E2E_TESTS = $null
    Invoke-Tests "normal" $(if ($NoBuild) { "--no-build" })
    if ($EndToEnd) {
        $env:TINYHANDS_E2E_TESTS = 1
        Invoke-Tests "end-to-end" "--no-build", "--filter", "TestCategory=EndToEnd", "--logger", "console;verbosity=normal"
    }
}
finally { $env:TINYHANDS_E2E_TESTS = $before }

$normal = @{}
Read-Report "normal" $normal
if ($EndToEnd) {
    $both = @{}
    Read-Report "normal" $both
    Read-Report "end-to-end" $both
}

$all = @($normal.Keys | Sort-Object)
$logicFiles = @($all | Where-Object { $file = $_; $logic | Where-Object { $file -like $_ } })

$groups = @([pscustomobject]@{ Name = "**Logic classes** (minimum $Minimum%)"; Paths = $logicFiles })
$groups += $all | Group-Object { $_.Split("/")[0] } | ForEach-Object { [pscustomobject]@{ Name = "$($_.Name)/"; Paths = $_.Group } }
$groups += [pscustomobject]@{ Name = "Everything"; Paths = $all }
if ($Details) { $groups += $all | Sort-Object { Get-Percent $normal $_ } | ForEach-Object { [pscustomobject]@{ Name = $_; Paths = @($_) } } }

$table = @("| Code | Lines | Run by normal tests |", "|---|--:|--:|")
if ($EndToEnd) { $table[0] += " With end-to-end tests |"; $table[1] += "--:|" }
foreach ($group in $groups) {
    $lines = 0
    foreach ($path in $group.Paths) { $lines += $normal[$path].Count }
    $row = "| $($group.Name) | $lines | $([Math]::Floor((Get-Percent $normal $group.Paths)))% |"
    if ($EndToEnd) { $row += " $([Math]::Floor((Get-Percent $both $group.Paths)))% |" }
    $table += $row
}
$table = $table -join "`n"
Write-Host "`n$table`n"
if ($env:GITHUB_STEP_SUMMARY) { "## Test coverage`n`n$table`n" | Add-Content $env:GITHUB_STEP_SUMMARY } # shown on the build's page

# Only the normal tests count here. The end-to-end tests run a lot of code without checking what it decides.
$logicPercent = Get-Percent $normal $logicFiles
if ($logicPercent -lt $Minimum) {
    Write-Host ("The normal tests run {0:0.0}% of the logic classes; the minimum is {1}%. Run .\scripts\coverage.ps1 -Details to see which files." -f $logicPercent, $Minimum)
    exit 1
}
exit 0
