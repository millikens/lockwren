<#
  AN EXPERIMENT, NOT TO SHIP. The Build workflow runs this on a Windows
  runner, one -Step at a time, after "Install the Store package and start
  Lockwren" has left Lockwren running from its package with browser
  integration on in its settings.

  It asks whether the Store build can work with the KeePassXC-Browser
  extension while its package asks only for runFullTrust:

    restart        Lockwren again, told to report (Lockwren/Services/StoreSpike.cs)
    outside-proxy  1. A proxy outside the package, where the installer build
                   leaves one: does it reach Lockwren in the package?
    alias          2. The package's own proxy, through its app execution
                   alias: does a program outside start it, and does it then
                   reach Lockwren? What does the package ask for?
    manifest       3. A manifest the packaged Lockwren wrote in AppData: can a
                   program outside read it, and is its path free of the version?
    registry       The whole chain from a .reg file, and for information
                   4. where registry writes from the packaged Lockwren land
    update         A later version over this one: does the registration hold?
    finish         Nothing answers once Lockwren is closed; uninstall

  The browser's part is played by Tools/Lockwren.BrowserProbe, an ordinary
  program outside the package. Each step prints what it found and adds a
  line to the run's summary; a "no" to its own question fails the step.
  Windows PowerShell 5.1 (the Appx cmdlets need it).
#>
param(
  [Parameter(Mandatory)]
  [ValidateSet('restart', 'outside-proxy', 'alias', 'manifest', 'registry', 'update', 'finish')] [string] $Step,
  [string] $Probe = '_probe\Lockwren.BrowserProbe.exe',
  # The installer build, staged: its proxy is the one put outside the package
  [string] $Stage = '_stage',
  # For update: the test-signed package of a later version
  [string] $NextPackage
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$name = 'Lockwren.LockwrenPasswordManager'
$pkg = Get-AppxPackage -Name $name
if (-not $pkg) { throw 'The Store package is not installed' }
$family = $pkg.PackageFamilyName
$hostName = 'org.keepassxc.keepassxc_browser'
$browserKeys = 'Google\Chrome', 'Microsoft\Edge', 'Chromium', 'Mozilla' |
  ForEach-Object { "Software\$_\NativeMessagingHosts\$hostName" }
$Probe = (Resolve-Path $Probe).Path

# Where the installer build keeps its proxy and manifests, and where Windows
# puts what the package writes there
$realFolder = Join-Path $env:LOCALAPPDATA 'Lockwren\browser'
$privateFolder = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalCache\Local\Lockwren\browser"
$outsideProxy = Join-Path $realFolder 'proxy-outside\lockwren-proxy.exe'
$alias = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\lockwren-proxy.exe'
$manifest = Join-Path $privateFolder "${hostName}_chrome.json"
$trigger = Join-Path $env:APPDATA 'Lockwren\store-spike.txt'
$report = Join-Path $env:RUNNER_TEMP 'lockwren-store-spike.txt'

function Say([string] $text) {
  Write-Host $text
  if ($env:GITHUB_STEP_SUMMARY) { [IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, "$text`n`n", (New-Object Text.UTF8Encoding $false)) }
}
function Answer([string] $question, [bool] $yes, [string] $text) {
  Say "**$question $(if ($yes) { 'Yes.' } else { 'No.' })** $text"
}
# Runs the browser stand-in; true if it ended with PASS
function Test-Browser {
  Write-Host ''
  Write-Host "> Lockwren.BrowserProbe $args"
  & $Probe @args | Out-Host
  return $LASTEXITCODE -eq 0
}
function Read-Report {
  try { if (Test-Path $report) { return @(Get-Content $report -ErrorAction Stop) } } catch { }
  return @()
}
function Get-Reported([string] $key) {
  $line = Read-Report | Where-Object { $_ -like "$key=*" } | Select-Object -Last 1
  if ($line) { return $line.Substring($key.Length + 1) }
  return '(not reported)'
}
function Start-Lockwren {
  Start-Process "shell:AppsFolder\$family!Lockwren"
  for ($i = 0; $i -lt 30 -and -not (Get-Process Lockwren -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
  $p = Get-Process Lockwren -ErrorAction SilentlyContinue | Select-Object -First 1
  if (-not $p) { throw "Lockwren didn't start from the package" }
  return $p
}
function Stop-Lockwren {
  Get-Process Lockwren -ErrorAction SilentlyContinue | Stop-Process -Force
  for ($i = 0; $i -lt 20 -and (Get-Process Lockwren -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
}
function Get-Asked {
  @((Get-AppxPackageManifest $pkg).Package.Capabilities.ChildNodes |
    Where-Object { $_ -is [Xml.XmlElement] } | ForEach-Object { $_.GetAttribute('Name') }) -join ', '
}
# What a program inside the package sees under a registry key
function Get-SeenInPackage([string] $key) {
  $seen = Join-Path $env:RUNNER_TEMP "lockwren-spike-seen-$([Guid]::NewGuid().ToString('N')).txt"
  Invoke-CommandInDesktopPackage -PackageFamilyName $family -AppId Lockwren -PreventBreakaway `
    -Command "$env:SystemRoot\System32\cmd.exe" -Args "/c (reg query `"$key`" /s & echo finished) > `"$seen`" 2>&1"
  for ($i = 0; $i -lt 30; $i++) {
    try { if ((Test-Path $seen) -and ((Get-Content -Raw $seen -ErrorAction Stop) -match 'finished')) { break } } catch { }
    Start-Sleep 1
  }
  if (Test-Path $seen) { return (Get-Content -Raw $seen) }
  return ''
}

switch ($Step) {
  'restart' {
    Stop-Lockwren
    Remove-Item $report -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText($trigger, $report)
    $p = Start-Lockwren
    for ($i = 0; $i -lt 60; $i++) {
      $lines = Read-Report
      if (($lines -like 'done=*') -and ($lines -like 'browser-server=*')) { break }
      Start-Sleep 1
    }
    Write-Host "Lockwren $($pkg.Version), process $($p.Id), reports:"
    Read-Report | ForEach-Object { Write-Host "  $_" }
    if (-not ((Read-Report) -like 'done=*')) { throw "Lockwren in the package didn't report" }
    $server = Get-Reported 'browser-server'
    Say "The packaged Lockwren $($pkg.Version) read the settings written outside its package (browser integration: $(Get-Reported 'settings-browser-integration')) and its browser pipe is: $server."
    if ($server -ne 'listening') { throw "The Store build isn't answering browsers: $server" }
    foreach ($k in $browserKeys) { if (Test-Path "HKCU:\$k") { throw "$k is in the real registry: the Store build registered with a browser" } }
    if (Test-Path $realFolder) { throw "The Store build wrote to the real $realFolder" }
  }

  'outside-proxy' {
    New-Item -ItemType Directory -Force (Split-Path $outsideProxy) | Out-Null
    Copy-Item (Join-Path $Stage 'lockwren-proxy.exe') $outsideProxy -Force
    $cmd = Test-Browser --host $outsideProxy --launch cmd --package none
    $direct = Test-Browser --host $outsideProxy --launch direct --package none
    Answer '1. Does a proxy outside the package reach Lockwren running from the package?' ($cmd -and $direct) `
      "The installer build's ``lockwren-proxy.exe``, copied to ``%LOCALAPPDATA%\Lockwren\browser\proxy-outside`` from outside the package and started as Chrome starts it (through ``cmd.exe`` with named pipes: $(if ($cmd) { 'answered' } else { 'no answer' })) and as Firefox does (directly: $(if ($direct) { 'answered' } else { 'no answer' }))."
    if (-not ($cmd -and $direct)) { throw 'A proxy outside the package did not reach Lockwren' }
  }

  'alias' {
    $asks = Get-Asked
    Write-Host "The package asks for: $asks"
    $there = [IO.File]::Exists($alias)
    Write-Host "Alias $alias exists: $there"
    if ($there) {
      & "$env:SystemRoot\System32\cmd.exe" /c "dir `"$alias`" & fsutil reparsepoint query `"$alias`" 2>&1" | Select-Object -First 14 | Out-Host
    } else {
      Get-ChildItem (Split-Path $alias) -Force | Format-Table Name, Attributes, Length | Out-Host
    }
    $cmd = $there -and (Test-Browser --host $alias --launch cmd --package $name)
    $direct = $there -and (Test-Browser --host $alias --launch direct --package $name)
    Answer '2. Does the alias start the package''s proxy for a program outside, and does it reach Lockwren?' ($cmd -and $direct) `
      "``%LOCALAPPDATA%\Microsoft\WindowsApps\lockwren-proxy.exe`` $(if ($there) { 'is there after installing' } else { 'is NOT there after installing' }). Through ``cmd.exe`` with named pipes, as Chrome: $(if ($cmd) { 'answered' } else { 'no answer' }). Directly, as Firefox: $(if ($direct) { 'answered' } else { 'no answer' }). The package asks for: ``$asks``."
    if ($asks -ne 'runFullTrust') { throw "The package asks for: $asks" }
    if (-not ($cmd -and $direct)) { throw 'The alias did not start a proxy that reaches Lockwren' }
  }

  'manifest' {
    Write-Host "Lockwren wrote, as it sees the path: $(Get-Reported 'manifest-written')"
    $there = Test-Path $manifest
    Write-Host "Outside the package it is at $manifest : $there"
    if (-not $there) {
      Get-ChildItem (Join-Path $env:LOCALAPPDATA "Packages\$family") -Recurse -Force -Filter '*.json' -ErrorAction SilentlyContinue |
        ForEach-Object { Write-Host "  found $($_.FullName)" }
    }
    $real = Join-Path $realFolder (Split-Path -Leaf $manifest)
    if (Test-Path $real) { throw "The manifest reached the real AppData: $real" }
    $versionFree = ($manifest -notlike "*$($pkg.Version)*") -and ($family -notlike "*$($pkg.Version)*")
    Write-Host "Package full name $($pkg.PackageFullName), family name $family, path free of the version: $versionFree"
    $read = $false
    if ($there) {
      Get-Content -Raw $manifest | Out-Host
      # From the manifest to the alias to Lockwren
      $read = Test-Browser --manifest $manifest --launch cmd --package $name
    }
    Answer '3. Can a program outside the package read a manifest the packaged Lockwren wrote, at a path without the version?' ($there -and $read -and $versionFree) `
      "Written by Lockwren to ``%LOCALAPPDATA%\Lockwren\browser``, found outside at ``%LOCALAPPDATA%\Packages\$family\LocalCache\Local\Lockwren\browser`` (there: $there; not in the real folder; path free of the version $($pkg.Version): $versionFree). Read from there and followed to the alias: $(if ($read) { 'Lockwren answered' } else { 'no answer' })."

    # For information: two other places for what a browser has to find
    Write-Host ''
    Write-Host "A copy of the proxy written by Lockwren: $(Get-Reported 'copy-written')"
    $copyManifest = Join-Path $privateFolder "${hostName}_copy.json"
    $copy = (Test-Path $copyManifest) -and (Test-Browser --manifest $copyManifest --launch cmd --package none)
    Say "For information: a copy of the proxy that the packaged Lockwren wrote beside that manifest (so in ``LocalCache``), started from outside as an ordinary program: $(if ($copy) { 'Lockwren answered' } else { 'no answer' })."
    Write-Host "A manifest in the package's own data folder: $(Get-Reported 'localstate-written')"
    $stateManifest = Join-Path $env:LOCALAPPDATA "Packages\$family\LocalState\browser\${hostName}_chrome.json"
    $state = (Test-Path $stateManifest) -and (Test-Browser --manifest $stateManifest --launch cmd --package $name)
    Say "For information: a manifest that Lockwren wrote by full path to its own ``Packages\$family\LocalState\browser``, read from outside at that same path: $(if ($state) { 'Lockwren answered' } else { 'not there, or no answer' })."
    if (-not ($there -and $read -and $versionFree)) { throw 'The manifest written by the package is not usable from outside' }
  }

  'registry' {
    # What a .reg file would hold: written and imported outside the package
    $reg = Join-Path $env:RUNNER_TEMP 'lockwren-browsers.reg'
    $value = $manifest.Replace('\', '\\')
    $text = "Windows Registry Editor Version 5.00`r`n"
    foreach ($k in $browserKeys[0..1]) { $text += "`r`n[HKEY_CURRENT_USER\$k]`r`n@=`"$value`"`r`n" }
    [IO.File]::WriteAllText($reg, $text, [Text.Encoding]::Unicode)
    Write-Host $text
    # reg says how it went on its error stream, so through cmd
    & "$env:SystemRoot\System32\cmd.exe" /c "reg import `"$reg`" 2>&1" | Out-Host
    $chrome = Test-Browser --registry chrome --launch cmd --package $name
    $edge = Test-Browser --registry edge --launch direct --package $name
    Answer 'The whole chain: registry key from a .reg file, manifest written by the package, alias, Lockwren?' ($chrome -and $edge) `
      "A ``.reg`` file imported outside the package named the manifest in ``LocalCache`` for Chrome and Edge. From Chrome's key, as Chrome starts a host: $(if ($chrome) { 'Lockwren answered' } else { 'no answer' }). From Edge's key, started directly: $(if ($edge) { 'Lockwren answered' } else { 'no answer' })."
    Write-Host "Chrome's key as the packaged Lockwren saw it at its start (before this step wrote it): $(Get-Reported 'chrome-key-seen')"

    # 4. For information: where registry writes made from the package landed
    Write-Host ''
    $inside = Get-SeenInPackage 'HKCU\Software\LockwrenSpike'
    Write-Host "HKCU\Software\LockwrenSpike as a program inside the package sees it:"
    Write-Host $inside
    $rows = foreach ($w in @(
        @{ Key = 'Api'; By = 'Lockwren itself (the registry API)'; Report = 'reg-api' },
        @{ Key = 'CreateProcess'; By = '`reg.exe` started by Lockwren (CreateProcess)'; Report = 'reg-createprocess' },
        @{ Key = 'ShellExecute'; By = '`reg.exe` started by Lockwren (ShellExecute)'; Report = 'reg-shellexecute' })) {
      $inReal = Test-Path "HKCU:\Software\LockwrenSpike\$($w.Key)"
      $inPackage = $inside -match "LockwrenSpike\\$($w.Key)\b"
      $where = if ($inReal) { 'the REAL registry' } elseif ($inPackage) { "the package's private registry" } else { 'nowhere' }
      Write-Host "$($w.By): $(Get-Reported $w.Report); landed in $where"
      "| $($w.By) | $(Get-Reported $w.Report) | $where |"
    }
    Say ("**4. For information: where do registry writes from the packaged Lockwren land?**`n`n| Written by | Result | Landed in |`n|---|---|---|`n" + ($rows -join "`n"))
    $apiReal = Test-Path 'HKCU:\Software\LockwrenSpike\Api'
    if (Test-Path 'HKCU:\Software\LockwrenSpike') { Remove-Item 'HKCU:\Software\LockwrenSpike' -Recurse -Force }
    if ($apiReal) { throw "Lockwren's own registry write reached the real registry" }
    if (-not ($chrome -and $edge)) { throw 'The chain from the registry did not reach Lockwren' }
  }

  'update' {
    if (-not $NextPackage) { throw 'No later package given' }
    # Without the report: the later version only answers, and rewrites nothing
    Stop-Lockwren
    Remove-Item $trigger -ErrorAction SilentlyContinue
    $before = (Get-FileHash $manifest).Hash
    $written = (Get-Item $manifest).LastWriteTimeUtc
    Add-AppxPackage (Resolve-Path $NextPackage).Path
    $now = Get-AppxPackage -Name $name
    Write-Host "Updated $($pkg.PackageFullName) to $($now.PackageFullName)"
    if ([version] $now.Version -le [version] $pkg.Version) { throw "The package wasn't updated: still $($now.Version)" }
    $same = (Test-Path $manifest) -and ((Get-FileHash $manifest).Hash -eq $before) -and ((Get-Item $manifest).LastWriteTimeUtc -eq $written)
    $aliasThere = [IO.File]::Exists($alias)
    Write-Host "The manifest is where it was, unchanged: $same. The alias is there: $aliasThere"
    $p = Start-Lockwren
    Start-Sleep 5
    if ($p.Path -notlike "$($now.InstallLocation)*") { throw "Lockwren ran from $($p.Path), not from the updated package" }
    $chrome = Test-Browser --registry chrome --launch cmd --package "${name}_$($now.Version)"
    Answer 'After an update, does the same registration still work?' ($same -and $aliasThere -and $chrome) `
      "Version $($now.Version) installed over $($pkg.Version). The registry key, the manifest (unchanged: $same) and the alias (there: $aliasThere) were left as they were; from Chrome's key: $(if ($chrome) { "Lockwren $($now.Version) answered, through the proxy of $($now.Version)" } else { 'no answer' })."
    foreach ($k in $browserKeys[2..3]) { if (Test-Path "HKCU:\$k") { throw "$k is in the real registry: the Store build registered with a browser" } }
    if (-not ($same -and $aliasThere -and $chrome)) { throw 'The registration did not survive the update' }
  }

  'finish' {
    Stop-Lockwren
    # Nothing but Lockwren answers: with it closed, both proxies stay silent
    $outside = (Test-Path $outsideProxy) -and (Test-Browser --host $outsideProxy --launch cmd --expect silence)
    $aliased = [IO.File]::Exists($alias) -and (Test-Browser --host $alias --launch cmd --expect silence)
    Say "Control: with Lockwren closed, nothing answers through the proxy outside the package ($outside) or through the alias ($aliased)."

    # What is in the real AppData and registry is only what these steps put
    # there from outside the package
    $files = @(Get-ChildItem $realFolder -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
    Write-Host "In the real ${realFolder}: $($files -join ', ')"
    $strays = @($files | Where-Object { $_ -ne $outsideProxy })
    if ($strays) { throw "The package wrote to the real AppData: $($strays -join ', ')" }
    foreach ($k in $browserKeys[2..3]) { if (Test-Path "HKCU:\$k") { throw "$k is in the real registry: the Store build registered with a browser" } }

    $full = $pkg.PackageFullName
    Remove-AppxPackage $full
    if (Get-AppxPackage -Name $name) { throw 'The package is still installed' }
    $left = foreach ($k in $browserKeys[0..1]) { if (Test-Path "HKCU:\$k") { "HKCU\$k" } }
    Say "After uninstalling: the alias is $(if ([IO.File]::Exists($alias)) { 'still there' } else { 'gone' }), the manifest in ``LocalCache`` is $(if (Test-Path $manifest) { 'still there' } else { 'gone' }), and the registry keys written from outside stay behind, naming a manifest that is no longer there: $(@($left) -join ', ')."
    foreach ($k in $browserKeys) { Remove-Item "HKCU:\$k" -Force -ErrorAction SilentlyContinue }
    Remove-Item (Join-Path $env:LOCALAPPDATA 'Lockwren') -Recurse -Force -ErrorAction SilentlyContinue
    if (-not ($outside -and $aliased)) { throw 'Something answered with Lockwren closed, or a proxy was missing' }
    'Checked and uninstalled cleanly'
  }
}
exit 0
