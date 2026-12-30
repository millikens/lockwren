<#
  Packs a staged Store build of Lockwren (installer/stage.sh <rid> <folder>
  store) into an MSIX package for the Microsoft Store.

    installer\windows\make-msix.ps1 -Source _stage-store -Arch x64 -Version 26.3.0 -Out _msix [-TestSign]

  Makes Lockwren-<version>-win-<arch>.msix in -Out. It's unsigned: the Store
  signs what it publishes. -TestSign also makes a copy signed with a
  self-signed certificate for the Publisher below (made on first use, in
  CurrentUser\My) and exports that certificate as a .cer beside it. Windows
  installs the test copy once the .cer is in Local Machine > Trusted People.

  The identity values are the Store's for "Lockwren Password Manager", from
  Partner Center: Apps and games > Lockwren Password Manager > Product
  identity. The Store refuses a package whose identity doesn't match them.
  None of them is secret: every copy of the package carries them.

  MakeAppx, MakePri and SignTool come from Microsoft's
  Microsoft.Windows.SDK.BuildTools package on nuget.org, at a fixed version
  and checksum, downloaded once into the temp folder. Runs in Windows
  PowerShell 5.1 and PowerShell 7.
#>
param(
  [Parameter(Mandatory)] [string] $Source,
  [Parameter(Mandatory)] [ValidateSet('x64', 'arm64')] [string] $Arch,
  [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version,
  [Parameter(Mandatory)] [string] $Out,
  [string] $IdentityName = 'Lockwren.LockwrenPasswordManager',
  [string] $Publisher = 'CN=32B3FFD7-EC80-43D8-BA19-197404F7E0D2',
  [string] $PublisherDisplayName = 'Lockwren',
  [switch] $TestSign
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$here = $PSScriptRoot
$root = (Resolve-Path "$here\..\..").Path
$Source = (Resolve-Path $Source).Path
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
if (-not (Test-Path "$Source\org.keepassxc.keepassxc_browser_chrome.json")) { throw "$Source isn't a Store build: stage it with 'store'" }

# --- The SDK tools ---------------------------------------------------------
$toolsVersion = '10.0.28000.3231'
$toolsSha512 = '7E327450DC134A1F8D2F16E69B011A4E353F70DF856314745DA9D6A866795F5203BF40773335E2214FC41533F26F7CEAEC62C7B86B875760B3007043120D3D37'
$tools = Join-Path ([IO.Path]::GetTempPath()) "lockwren-sdk-buildtools-$toolsVersion"
if (-not (Test-Path "$tools\.done")) {
  if (Test-Path $tools) { Remove-Item -Recurse -Force $tools }
  New-Item -ItemType Directory -Force $tools | Out-Null
  $zip = Join-Path $tools 'package.zip'
  $url = "https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/$toolsVersion/microsoft.windows.sdk.buildtools.$toolsVersion.nupkg"
  Write-Host "Downloading Microsoft.Windows.SDK.BuildTools $toolsVersion"
  $ProgressPreference = 'SilentlyContinue'
  Invoke-WebRequest $url -OutFile $zip -UseBasicParsing
  $hash = (Get-FileHash $zip -Algorithm SHA512).Hash
  if ($hash -ne $toolsSha512) { throw "Microsoft.Windows.SDK.BuildTools has an unexpected checksum: $hash" }
  Expand-Archive $zip -DestinationPath $tools
  Remove-Item $zip
  New-Item "$tools\.done" | Out-Null
}
$bin = Get-ChildItem "$tools\bin\*\x64" -Directory | Select-Object -First 1
if (-not $bin) { throw "No bin\<version>\x64 folder in $tools" }
$makeappx = Join-Path $bin.FullName 'makeappx.exe'
$makepri = Join-Path $bin.FullName 'makepri.exe'
$signtool = Join-Path $bin.FullName 'signtool.exe'

function Invoke-Tool([string] $exe) {
  & $exe @args
  if ($LASTEXITCODE) { throw "$(Split-Path -Leaf $exe) failed ($LASTEXITCODE)" }
}

# --- The package's contents ------------------------------------------------
$layout = Join-Path $Out "layout-$Arch"
if (Test-Path $layout) { Remove-Item -Recurse -Force $layout }
New-Item -ItemType Directory -Force $layout | Out-Null
Copy-Item "$Source\*" $layout -Recurse

$manifest = (Get-Content -Raw "$here\msix\AppxManifest.xml").
  Replace('@IDENTITY_NAME@', [Security.SecurityElement]::Escape($IdentityName)).
  Replace('@PUBLISHER@', [Security.SecurityElement]::Escape($Publisher)).
  Replace('@PUBLISHER_DISPLAY_NAME@', [Security.SecurityElement]::Escape($PublisherDisplayName)).
  Replace('@VERSION@', "$Version.0").
  Replace('@ARCH@', $Arch)
[IO.File]::WriteAllText("$layout\AppxManifest.xml", $manifest, (New-Object Text.UTF8Encoding $false))

# Logos, from the icons in branding/lockwren. The taskbar and Start list use
# Square44x44Logo at the size they need (targetsize-N); "unplated" draws the
# icon as it is, without a coloured square behind it.
Add-Type -AssemblyName System.Drawing
$png = "$root\branding\lockwren\png"
$assets = Join-Path $layout 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function Save-Logo([int] $size, [string] $name) {
  $exact = "$png\lockwren-$size.png"
  $dest = Join-Path $assets $name
  if (Test-Path $exact) { Copy-Item $exact $dest; return }
  $src = [Drawing.Image]::FromFile("$png\lockwren-1024.png")
  $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = 'HighQualityBicubic'; $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $g.DrawImage($src, 0, 0, $size, $size)
  $g.Dispose(); $src.Dispose()
  $bmp.Save($dest, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

Save-Logo 50 'StoreLogo.png'
Save-Logo 44 'Square44x44Logo.png'
Save-Logo 71 'Square71x71Logo.png'
Save-Logo 150 'Square150x150Logo.png'
foreach ($z in 16, 24, 32, 48, 256) {
  Save-Logo $z "Square44x44Logo.targetsize-$z.png"
  Save-Logo $z "Square44x44Logo.targetsize-${z}_altform-unplated.png"
}

# resources.pri: the index Windows uses to pick a logo by size. Only the logos
# are indexed, so the app's own files (such as its language folders) don't
# make the package claim languages its Store listing doesn't have.
$pri = Join-Path $Out "pri-$Arch"
if (Test-Path $pri) { Remove-Item -Recurse -Force $pri }
New-Item -ItemType Directory -Force $pri | Out-Null
Copy-Item $assets $pri -Recurse
Invoke-Tool $makepri createconfig /cf "$pri\priconfig.xml" /dq en-US /pv 10.0.0 /o
Invoke-Tool $makepri new /pr $pri /cf "$pri\priconfig.xml" /mn "$layout\AppxManifest.xml" /of "$layout\resources.pri" /o
Remove-Item -Recurse -Force $pri

# --- Pack ------------------------------------------------------------------
$msix = Join-Path $Out "Lockwren-$Version-win-$Arch.msix"
Invoke-Tool $makeappx pack /d $layout /p $msix /o
Remove-Item -Recurse -Force $layout
Write-Host "Made $msix"

if ($TestSign) {
  $cert = Get-ChildItem Cert:\CurrentUser\My |
    Where-Object { $_.Subject -eq $Publisher -and $_.FriendlyName -eq 'Lockwren MSIX test' -and $_.NotAfter -gt (Get-Date) } |
    Select-Object -First 1
  if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -FriendlyName 'Lockwren MSIX test' `
      -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My `
      -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
  }
  $signed = $msix -replace '\.msix$', '-test.msix'
  Copy-Item $msix $signed -Force
  Invoke-Tool $signtool sign /q /fd SHA256 /sha1 $cert.Thumbprint $signed
  $cer = Join-Path $Out 'Lockwren-msix-test.cer'
  Export-Certificate -Cert $cert -FilePath $cer | Out-Null
  Write-Host "Made $signed, signed with $cer"
}
