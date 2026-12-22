<#
  Downloads the hand pictures and tap sounds from the original TinyHand for macOS
  (https://github.com/nilbuild/tinyhand, MIT License, (c) 2026 Kamran Ahmed) into the assets folder at the top of the repository.
  TinyHands for Windows runs without them (built-in "Classic" hand, laser dot and a
  synthesized tap sound); with them you get all 36 hands and 15 sounds. About 65 MB.
#>
param(
    [string]$Commit = "69c5afc08f010a51f0b4154158d73f91d30508ae"
)
$ErrorActionPreference = "Stop"
$base = "https://raw.githubusercontent.com/nilbuild/tinyhand/$Commit/assets"
$assets = Join-Path (Split-Path $PSScriptRoot) "assets"
New-Item -ItemType Directory -Force (Join-Path $assets "sounds") | Out-Null

$hands = "lavender glove coral plush robot pink blue mint lemon black chrome holo fuzzy wood marble terrazzo glass jelly pastel pixel lowpoly knit skeleton astro space monster water lava grass cactus choco cloud mech neon leaf cookie".Split(" ")
$sounds = "thock click tock clack typewriter snap wood pop boop blip coin pew squeak quack chirp".Split(" ")

$jobs = @()
foreach ($h in $hands) { $jobs += @{ Url = "$base/hand_$h.png"; Out = Join-Path $assets "hand_$h.png" } }
foreach ($s in $sounds) { $jobs += @{ Url = "$base/sounds/tap_$s.wav"; Out = Join-Path $assets "sounds\tap_$s.wav" } }

$jobs | ForEach-Object -ThrottleLimit 8 -Parallel {
    if (-not (Test-Path $_.Out)) {
        # GitHub now and then refuses one of so many quick downloads; a moment later it works.
        Invoke-WebRequest -Uri $_.Url -OutFile $_.Out -UseBasicParsing -MaximumRetryCount 5 -RetryIntervalSec 5
        Write-Host "fetched $(Split-Path $_.Out -Leaf)"
    }
}
Write-Host "Done. Rebuild to copy the assets next to TinyHands.exe."
