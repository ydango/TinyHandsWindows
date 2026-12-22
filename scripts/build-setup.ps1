<#
.SYNOPSIS
    Builds the setup program from a published TinyHands.
.DESCRIPTION
    Writes publish/TinyHands-setup.exe, which installs TinyHands for the current user. It isn't signed.
    Publish first: dotnet publish src/TinyHands -c Release -r win-x64 --self-contained -o publish/TinyHands

    Needs Inno Setup 6: winget install JRSoftware.InnoSetup
    GitHub's build machines already have it.
#>
param(
    [string]$Folder = "$PSScriptRoot/../publish/TinyHands",
    [string]$Output = "$PSScriptRoot/../publish/TinyHands-setup.exe"
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true # stop when a tool fails

$iscc = Get-Item "${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe", "$env:LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe" -ErrorAction Ignore |
    Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it: winget install JRSoftware.InnoSetup' }

& "$PSScriptRoot/check-shipped.ps1" -Folder $Folder
$Folder = (Resolve-Path $Folder).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
& $iscc /Q "/DSource=$Folder" "/O$(Split-Path $Output)" "/F$([IO.Path]::GetFileNameWithoutExtension($Output))" "$PSScriptRoot/../packaging/setup/TinyHands.iss"
Write-Host "Built $Output ($([math]::Round((Get-Item $Output).Length / 1MB)) MB, unsigned)"
