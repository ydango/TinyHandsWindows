<#
  Downloads the hand pictures and tap sounds from the original TinyHand for macOS
  (https://github.com/nilbuild/tinyhand, MIT License, (c) 2026 Kamran Ahmed) into the assets folder at the top of the repository.
  TinyHands for Windows runs without them (built-in "Classic" hand, laser dot and a
  synthesized tap sound); with them you get all 36 hands and 15 sounds.

  Downloads about 62 MB and keeps about 18 MB. Most of each picture is see-through, but still has colours stored
  there that nobody can see. Clearing those lets the file compress far better, and what you do see stays exactly the same.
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

Add-Type -TypeDefinition @'
public static class SeeThrough
{
    // Four bytes a pixel: blue, green, red and alpha. Alpha 0 is fully see-through.
    public static void Clear(byte[] pixels)
    {
        for (int i = 0; i < pixels.Length; i += 4)
            if (pixels[i + 3] == 0) pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
    }
}
'@

$jobs = @()
foreach ($h in $hands) { $jobs += @{ Url = "$base/hand_$h.png"; Out = Join-Path $assets "hand_$h.png" } }
foreach ($s in $sounds) { $jobs += @{ Url = "$base/sounds/tap_$s.wav"; Out = Join-Path $assets "sounds\tap_$s.wav" } }

$jobs | ForEach-Object -ThrottleLimit 8 -Parallel {
    $ErrorActionPreference = "Stop"
    if (-not (Test-Path $_.Out)) {
        $download = "$($_.Out).download" # so that stopping halfway doesn't leave a broken file behind
        # GitHub now and then refuses one of so many quick downloads; a moment later it works.
        Invoke-WebRequest -Uri $_.Url -OutFile $download -UseBasicParsing -MaximumRetryCount 5 -RetryIntervalSec 5
        if ($_.Out.EndsWith(".png")) {
            $picture = [System.Drawing.Bitmap]::new($download)
            $all = [System.Drawing.Rectangle]::new(0, 0, $picture.Width, $picture.Height)
            $smaller = [System.Drawing.Bitmap]::new($picture.Width, $picture.Height, "Format32bppArgb")
            $from = $picture.LockBits($all, "ReadOnly", "Format32bppArgb")
            $to = $smaller.LockBits($all, "WriteOnly", "Format32bppArgb")
            $pixels = [byte[]]::new($from.Stride * $from.Height)
            [System.Runtime.InteropServices.Marshal]::Copy($from.Scan0, $pixels, 0, $pixels.Length)
            [SeeThrough]::Clear($pixels)
            [System.Runtime.InteropServices.Marshal]::Copy($pixels, 0, $to.Scan0, $pixels.Length)
            $picture.UnlockBits($from)
            $smaller.UnlockBits($to)
            $picture.Dispose() # lets go of the file
            $smaller.Save($download, [System.Drawing.Imaging.ImageFormat]::Png)
            $smaller.Dispose()
        }
        Move-Item $download $_.Out
        Write-Host "fetched $(Split-Path $_.Out -Leaf)"
    }
}
Write-Host "Done. Rebuild to copy the assets next to TinyHands.exe."
