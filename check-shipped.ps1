<#
.SYNOPSIS
    Fails if a published TinyHand contains anything besides TinyHand itself and .NET.
.DESCRIPTION
    The README promises that no third-party packages ship. This reads the list of libraries that the
    build writes next to the app, so a package that slips in is noticed. Publish first:
    dotnet publish src/TinyHand -c Release -r win-x64 --self-contained -o publish
#>
param([string]$Folder = "$PSScriptRoot/publish")

$ErrorActionPreference = 'Stop'
$list = Join-Path $Folder 'TinyHand.deps.json'
if (-not (Test-Path $list)) { throw "$list not found. Publish TinyHand first." }

$libraries = (Get-Content $list -Raw | ConvertFrom-Json).libraries.PSObject.Properties
if (-not ($libraries.Name -like 'TinyHand/*')) { throw "$list does not list TinyHand, so it can't be checked." }

# "project" is our own code and "runtimepack" is .NET. Packages and loose DLLs have other types.
$extra = @($libraries | Where-Object { $_.Value.type -notin 'project', 'runtimepack' })
if ($extra) {
    throw "These would ship with TinyHand: $($extra.Name -join ', '). " +
        "If that is intended, update 'What's in the download' in README.md, THIRD-PARTY-NOTICES.md and this check."
}
Write-Host "Nothing ships besides: $($libraries.Name -join ', ')"
