<#
.SYNOPSIS
    Builds TinyHands as a Windows package (MSIX), the format the Microsoft Store uses.
.DESCRIPTION
    Writes publish/TinyHands.msix, and the same files unpacked in publish/package for trying it out:
        Add-AppxPackage -Register publish/package/AppxManifest.xml    (needs Developer Mode)
    The package is not signed. The Store signs the packages it hands out; nobody else can install this file.

    Without parameters it builds a test package with a made-up identity and the version in Directory.Build.props.
    For the Store, pass the identity that Partner Center shows under Product identity.
#>
param(
    [string]$Version,
    [string]$IdentityName = 'TinyHands.Test',
    [string]$Publisher = 'CN=TinyHands Test',
    [string]$PublisherDisplayName = 'TinyHands Test',
    [string]$DisplayName = 'TinyHands (test package)'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true # stop when a tool fails
$root = Split-Path $PSScriptRoot # the repository
if (-not $Version) { $Version = dotnet msbuild "$root/src/TinyHands" -getProperty:Version }
if ($Version -notmatch '^[1-9]\d*\.\d+\.\d+$') { throw "Version must look like 1.2.3 and not start with 0 (a Store rule)." }

# makeappx and makepri come with the Windows SDK, or with Visual Studio.
$sdk = Get-Item "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe",
    "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Shared\NuGetPackages\microsoft.windows.sdk.buildtools\*\bin\*\x64\makeappx.exe" -ErrorAction Ignore |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
if (-not $sdk) { throw 'makeappx.exe not found. Install the Windows SDK: winget install Microsoft.WindowsSDK.10.0.26100' }

$publish = Join-Path $root 'publish'
$layout = Join-Path $publish 'package'
$work = Join-Path $publish 'package-work'
$msix = Join-Path $publish 'TinyHands.msix'
# -Force, because Windows adds a hidden folder to a package that was installed from there.
foreach ($folder in $layout, $work) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }

dotnet publish "$root/src/TinyHands" -c Release -r win-x64 --self-contained -p:Version=$Version -o $layout
& "$PSScriptRoot/check-shipped.ps1" -Folder $layout

# The manifest, with this package's identity filled in.
$manifest = Get-Content "$root/packaging/msix/AppxManifest.xml" -Raw
$values = @{
    IdentityName = $IdentityName; Publisher = $Publisher; PublisherDisplayName = $PublisherDisplayName
    DisplayName = $DisplayName; Version = "$Version.0" # the Store keeps the fourth number for itself
}
foreach ($name in $values.Keys) {
    $manifest = $manifest.Replace("{$name}", [Security.SecurityElement]::Escape($values[$name]))
}
Set-Content "$layout/AppxManifest.xml" $manifest

# The logos, and resources.pri: the list Windows uses to choose a logo of the right size.
Copy-Item "$root/packaging/msix/Images" "$layout/Images" -Recurse
New-Item $work/files -ItemType Directory | Out-Null
Copy-Item "$root/packaging/msix/Images" "$work/files/Images" -Recurse
& $sdk/makepri.exe createconfig /cf $work/priconfig.xml /dq en-US /o | Out-Null
$config = [xml](Get-Content $work/priconfig.xml)
$packaging = $config.SelectSingleNode('/resources/packaging')
if ($packaging) { [void]$packaging.ParentNode.RemoveChild($packaging) } # one list for all sizes, not one each
$config.Save("$work/priconfig.xml")
& $sdk/makepri.exe new /pr $work/files /cf $work/priconfig.xml /mn $layout/AppxManifest.xml /of $layout/resources.pri /o | Out-Null

# makeappx also checks the manifest and that every file it names is there.
& $sdk/makeappx.exe pack /d $layout /p $msix /o | Select-Object -Last 1
Remove-Item $work -Recurse
Write-Host "Built $msix ($([math]::Round((Get-Item $msix).Length / 1MB)) MB, unsigned)"
