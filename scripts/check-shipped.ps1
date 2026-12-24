<#
.SYNOPSIS
    Fails if a published TinyHands contains anything besides TinyHands itself and .NET, or lacks its helper.
.DESCRIPTION
    The README promises that no third-party packages ship. This reads the list of libraries that the
    build writes next to the app, so a package that slips in is noticed. Publish first:
    dotnet publish src/TinyHands -c Release -r win-x64 --self-contained -o publish
#>
param([string]$Folder = "$PSScriptRoot/../publish")

$ErrorActionPreference = 'Stop'
$list = Join-Path $Folder 'TinyHands.deps.json'
if (-not (Test-Path $list)) { throw "$list not found. Publish TinyHands first." }

$libraries = (Get-Content $list -Raw | ConvertFrom-Json).libraries.PSObject.Properties
if (-not ($libraries.Name -like 'TinyHands/*')) { throw "$list does not list TinyHands, so it can't be checked." }

if (-not (Test-Path (Join-Path $Folder 'TinyHandsHelper.exe'))) { throw "TinyHandsHelper.exe is not in $Folder." }

# "project" is our own code and "runtimepack" is .NET. Packages and loose DLLs have other types.
$extra = @($libraries | Where-Object { $_.Value.type -notin 'project', 'runtimepack' })
if ($extra) {
    throw "These would ship with TinyHands: $($extra.Name -join ', '). " +
        "If that is intended, update 'What's in the download' in README.md, THIRD-PARTY-NOTICES.md and this check."
}
Write-Host "Nothing ships besides: $($libraries.Name -join ', ')"
