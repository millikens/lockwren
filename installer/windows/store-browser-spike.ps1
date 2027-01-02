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
    browser        Real browsers (Edge, Firefox and Chrome): do they reach
                   Lockwren in the package, and by which of the three ways?
    finish         Nothing answers once Lockwren is closed; uninstall

  Up to the browser step the browser's part is played by
  Tools/Lockwren.BrowserProbe, an ordinary program outside the package. The
  browser step starts the browsers themselves, each with a new profile and a
  test add-on made here, which asks for Lockwren's key as KeePassXC-Browser
  does when it starts. Each step prints what it found and adds a line to the
  run's summary; a "no" to its own question fails the step. The one "no"
  that was found is only reported: Firefox doesn't start an alias.
  Windows PowerShell 5.1 (the Appx cmdlets need it).
#>
param(
  [Parameter(Mandatory)]
  [ValidateSet('restart', 'outside-proxy', 'alias', 'manifest', 'registry', 'update', 'browser', 'finish')] [string] $Step,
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

# ---- The browser step: a real browser with a test add-on ----

# Fixes the test extension's ID in Chrome and Edge, which the manifest from
# Lockwren/Services/StoreSpike.cs allows. A public key only: nothing is
# signed with it, and its private half wasn't kept
$checkKey = 'MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA1jzjy1FQQmSEwXZCLwuLfluy69AMkUpFJxPfbLvKvYYH9teKnMGLYw+o4Iwjr9QdMseu9/3JR2uFyDhZAJrLzvwkdRdUROi1Qmc2Y5s6ODGhdRf19jK1JIYEMDrry6JV58UxU0jFsgKpbW+X1lWwaiGhCH0pf8NnYoCOGlB1WgL4HuF0dM5pF5sTD2USTZRCNNEAZM8He9p++A+5dj+1LpNnxq3oMQmJpM7NYkaHhNZRNA2D9rik90kq3Aq1nDJV6NqU8IyT5vPfgHoX0O0dpdHfO27Vk8xUZK3ZvizKNK/A/sWycLz0wjEf0iuY7OEv1Xi+axcX8x7FqNSC9aghxQIDAQAB'
# In Firefox a temporary add-on takes the ID its manifest gives:
# KeePassXC-Browser's own, which Lockwren's manifest for Firefox allows
$checkFirefoxId = 'keepassxc-browser@keepassxc.org'
# Two more host names, registered by the step: for the copy of the proxy
# that the packaged Lockwren wrote to its own AppData, and for the proxy
# outside the package. And one that nothing registers
$copyHost = 'org.lockwren.check_copy'
$outsideHost = 'org.lockwren.check_outside'
$missingHost = 'org.lockwren.check_missing'

# The add-on: asks each host for Lockwren's key, and tells the listener in
# this script what came back. A message sent before the proxy has found
# Lockwren is dropped, so it asks again. After an answer it keeps the host
# open for a few seconds, for the step to look at the host's process
$checkScript = @'
const HOSTS = [__HOSTS__];
const report = (o) => fetch('http://127.0.0.1:__PORT__/?r=' + encodeURIComponent(JSON.stringify(o))).catch(() => {});
const random = (n) => btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(n))));
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
function ask(host) {
  return new Promise((resolve) => {
    let port = null, timer = null, settled = false, sent = 0;
    const finish = (result) => {
      if (settled) return;
      settled = true;
      clearInterval(timer);
      resolve({ port, result });
    };
    try {
      port = chrome.runtime.connectNative(host);
      port.onMessage.addListener((m) => finish({ reply: m }));
      port.onDisconnect.addListener((p) => {
        const e = chrome.runtime.lastError || (p && p.error);
        finish({ error: (e && e.message) || 'the host closed without answering' });
      });
      const send = () => {
        if (sent >= 6) return finish({ error: 'no answer to ' + sent + ' messages' });
        sent++;
        try {
          port.postMessage({ action: 'change-public-keys', publicKey: random(32), nonce: random(24), clientID: 'browser-check' });
        } catch (e) { finish({ error: String(e) }); }
      };
      send();
      timer = setInterval(send, 2000);
    } catch (e) { finish({ error: String(e) }); }
  });
}
(async () => {
  await report({ stage: 'loaded', browser: navigator.userAgent, id: chrome.runtime.id });
  for (const host of HOSTS) {
    const { port, result } = await ask(host);
    await report(Object.assign({ stage: 'result', host }, result));
    if (result.reply) await wait(5000);
    try { if (port) port.disconnect(); } catch (e) { }
  }
  await report({ stage: 'done' });
})();
'@

# Asked of Firefox itself, not of the add-on: what its own process launcher,
# the one that starts native messaging hosts, makes of a program
$launcherScript = @'
const [path, done] = arguments;
(async () => {
  const out = {};
  try { const s = await IOUtils.stat(path); out.stat = s.type + ', ' + s.size + ' bytes'; } catch (e) { out.stat = String(e); }
  try {
    const { Subprocess } = ChromeUtils.importESModule('resource://gre/modules/Subprocess.sys.mjs');
    const p = await Subprocess.call({ command: path, arguments: [], stderr: 'pipe' });
    out.call = 'started';
    try { p.kill(); } catch (e) { }
  } catch (e) { out.call = String(e); }
  done(out);
})();
'@
# What it said, by program
$script:firefoxSays = @{}

function Get-Field($object, [string] $field) {
  if ($null -eq $object) { return $null }
  $p = $object.PSObject.Properties[$field]
  if ($p) { return $p.Value }
  return $null
}
# The ID Chrome and Edge give an extension with this key in its manifest
function Get-ExtensionId([string] $publicKey) {
  $hash = [Security.Cryptography.SHA256]::Create().ComputeHash([Convert]::FromBase64String($publicKey))
  -join ($hash[0..15] | ForEach-Object { [char](97 + ($_ -shr 4)); [char](97 + ($_ -band 15)) })
}
function Find-Browser([string] $relative) {
  foreach ($root in $env:ProgramFiles, ${env:ProgramFiles(x86)}) {
    if ($root -and (Test-Path (Join-Path $root $relative))) { return (Join-Path $root $relative) }
  }
  return $null
}
function Set-HostKey([string] $key, [string] $value) {
  [Microsoft.Win32.Registry]::SetValue("HKEY_CURRENT_USER\$key", '', $value)
  Write-Host "HKCU\$key = $value"
}
function New-CheckExtension([string] $dir, [int] $port, [string[]] $hosts, [bool] $firefox) {
  New-Item -ItemType Directory -Force $dir | Out-Null
  $utf8 = New-Object Text.UTF8Encoding $false
  $script = $checkScript.Replace('__PORT__', "$port").Replace('__HOSTS__', (($hosts | ForEach-Object { "'$_'" }) -join ', '))
  [IO.File]::WriteAllText((Join-Path $dir 'background.js'), $script, $utf8)
  $about = if ($firefox) {
    @{ manifest_version = 2; name = 'Lockwren browser check'; version = '1.0'
       browser_specific_settings = @{ gecko = @{ id = $checkFirefoxId } }
       permissions = @('nativeMessaging', 'http://127.0.0.1/*'); background = @{ scripts = @('background.js') } }
  } else {
    @{ manifest_version = 3; name = 'Lockwren browser check'; version = '1.0'; key = $checkKey
       permissions = @('nativeMessaging'); host_permissions = @('http://127.0.0.1/*'); background = @{ service_worker = 'background.js' } }
  }
  [IO.File]::WriteAllText((Join-Path $dir 'manifest.json'), ($about | ConvertTo-Json -Depth 5), $utf8)
}
# The running programs of that name: where each runs from and what started it
function Get-HostProcesses([string] $image) {
  @(Get-CimInstance Win32_Process -Filter "Name = '$image'" | ForEach-Object {
    $path = $_.ExecutablePath
    if (-not $path) { try { $path = (Get-Process -Id $_.ProcessId -ErrorAction Stop).Path } catch { } }
    $text = "$path"
    $parent = $_.ParentProcessId
    for ($i = 0; $i -lt 2 -and $parent; $i++) {
      $above = Get-CimInstance Win32_Process -Filter "ProcessId = $parent"
      if (-not $above) { break }
      $text += ", started by $($above.Name)"
      $parent = $above.ParentProcessId
    }
    $text
  })
}
# What the add-on reports, until it says it is done. Stops early if the
# add-on never says it was loaded
function Receive-Reports([Net.Sockets.TcpListener] $listener, [int] $loadSeconds = 60, [int] $seconds = 150, [string] $image = 'lockwren-proxy.exe') {
  $got = New-Object Collections.ArrayList
  $start = Get-Date
  while (((Get-Date) - $start).TotalSeconds -lt $seconds) {
    if (-not $listener.Pending()) {
      if ($got.Count -eq 0 -and ((Get-Date) - $start).TotalSeconds -gt $loadSeconds) { break }
      Start-Sleep -Milliseconds 100
      continue
    }
    $client = $listener.AcceptTcpClient()
    $o = $null
    try {
      $stream = $client.GetStream()
      $stream.ReadTimeout = 5000
      $line = (New-Object IO.StreamReader($stream, [Text.Encoding]::ASCII)).ReadLine()
      $ok = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nAccess-Control-Allow-Origin: *`r`nContent-Length: 0`r`nConnection: close`r`n`r`n")
      $stream.Write($ok, 0, $ok.Length)
      if ($line -match '^GET /\?r=(\S+) ') { $o = [Uri]::UnescapeDataString($Matches[1]) | ConvertFrom-Json }
    } catch { Write-Host "  (a report couldn't be read: $($_.Exception.Message))" } finally { $client.Close() }
    if (-not $o) { continue }
    if (Get-Field $o 'reply') { $o | Add-Member -NotePropertyName processes -NotePropertyValue @(Get-HostProcesses $image) }
    Write-Host "  $($o | ConvertTo-Json -Compress -Depth 5)"
    [void] $got.Add($o)
    if ((Get-Field $o 'stage') -eq 'done') { break }
  }
  return $got
}
function Stop-Browser([string] $exe, [string] $profile) {
  Get-CimInstance Win32_Process -Filter "Name = '$(Split-Path -Leaf $exe)'" |
    Where-Object { $_.CommandLine -and $_.CommandLine.Contains($profile) } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
# One command over a browser's debugging pipe: JSON ended by a zero byte, each way
function Send-DebuggingPipe([IO.Stream] $to, [IO.Stream] $from, $message) {
  $bytes = [Text.Encoding]::UTF8.GetBytes(($message | ConvertTo-Json -Compress -Depth 5) + [char] 0)
  $to.Write($bytes, 0, $bytes.Length)
  $to.Flush()
  $said = New-Object IO.MemoryStream
  $one = New-Object byte[] 1
  $until = (Get-Date).AddSeconds(30)
  while ((Get-Date) -lt $until) {
    $read = $from.ReadAsync($one, 0, 1)
    if (-not $read.Wait(30000)) { break }
    if ($read.Result -le 0) { return 'the browser closed the pipe' }
    if ($one[0] -ne 0) { $said.WriteByte($one[0]); continue }
    $text = [Text.Encoding]::UTF8.GetString($said.ToArray())
    $said.SetLength(0)
    if ($text -match "`"id`":$($message.id)\b") { return $text }
  }
  return 'no answer in 30 s'
}
# Chrome or Edge with the test extension, in a new profile. Edge takes an
# extension named on its command line. Chrome no longer does: it is handed
# the extension over its debugging pipe (Extensions.loadUnpacked)
function Test-Chromium([string] $exe, [string[]] $hosts, [bool] $overPipe) {
  $work = Join-Path $env:RUNNER_TEMP "lockwren-browser-check\$([Guid]::NewGuid().ToString('N'))"
  $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
  $listener.Start()
  $toBrowser = $null
  $fromBrowser = $null
  try {
    New-CheckExtension "$work\extension" $listener.LocalEndpoint.Port $hosts $false
    $a = "--user-data-dir=`"$work\profile`" --no-first-run --no-default-browser-check --disable-sync --headless=new"
    if ($overPipe) {
      $toBrowser = New-Object IO.Pipes.AnonymousPipeServerStream ([IO.Pipes.PipeDirection]::Out), ([IO.HandleInheritability]::Inheritable)
      $fromBrowser = New-Object IO.Pipes.AnonymousPipeServerStream ([IO.Pipes.PipeDirection]::In), ([IO.HandleInheritability]::Inheritable)
      $start = New-Object Diagnostics.ProcessStartInfo $exe
      $start.Arguments = "--remote-debugging-pipe --remote-debugging-io-pipes=$($toBrowser.GetClientHandleAsString()),$($fromBrowser.GetClientHandleAsString()) --enable-unsafe-extension-debugging $a about:blank"
      $start.UseShellExecute = $false
      Write-Host "> $exe $($start.Arguments)"
      [void] [Diagnostics.Process]::Start($start)
      $toBrowser.DisposeLocalCopyOfClientHandle()
      $fromBrowser.DisposeLocalCopyOfClientHandle()
      $said = try {
        Send-DebuggingPipe $toBrowser $fromBrowser @{ id = 1; method = 'Extensions.loadUnpacked'; params = @{ path = "$work\extension" } }
      } catch { "failed: $($_.Exception.Message)" }
      Write-Host "  asked over the debugging pipe to load the extension: $said"
      if ($said -notmatch '"result"') { return @() }
    } else {
      $a += " --load-extension=`"$work\extension`" --disable-features=DisableLoadExtensionCommandLineSwitch about:blank"
      Write-Host "> $exe $a"
      Start-Process $exe -ArgumentList $a
    }
    return @(Receive-Reports $listener)
  } finally {
    $listener.Stop()
    if ($toBrowser) { $toBrowser.Dispose() }
    if ($fromBrowser) { $fromBrowser.Dispose() }
    Stop-Browser $exe "$work\profile"
  }
}
# Firefox is told what to do over its Marionette port: length:[0, id, command, parameters]
function Read-Marionette([IO.Stream] $stream) {
  $digits = ''
  while ($true) {
    $b = $stream.ReadByte()
    if ($b -lt 0) { throw 'Firefox closed the connection' }
    if ($b -eq 58) { break }
    $digits += [char] $b
  }
  $buffer = New-Object byte[] ([int] $digits)
  $read = 0
  while ($read -lt $buffer.Length) {
    $n = $stream.Read($buffer, $read, $buffer.Length - $read)
    if ($n -le 0) { throw 'Firefox closed the connection' }
    $read += $n
  }
  return [Text.Encoding]::UTF8.GetString($buffer)
}
function Send-Marionette([IO.Stream] $stream, [int] $id, [string] $command, $parameters) {
  $body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject @(0, $id, $command, $parameters) -Compress -Depth 6))
  $head = [Text.Encoding]::ASCII.GetBytes("$($body.Length):")
  $stream.Write($head, 0, $head.Length)
  $stream.Write($body, 0, $body.Length)
  $stream.Flush()
  return Read-Marionette $stream
}
# Firefox with the test add-on installed as a temporary one, in a new
# profile. Afterwards its own process launcher is asked about each program
function Test-Firefox([string] $exe, [string[]] $hosts, [string[]] $programs) {
  $work = Join-Path $env:RUNNER_TEMP "lockwren-browser-check\$([Guid]::NewGuid().ToString('N'))"
  $profile = "$work\profile"
  New-Item -ItemType Directory -Force $profile | Out-Null
  $free = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
  $free.Start(); $marionette = $free.LocalEndpoint.Port; $free.Stop()
  [IO.File]::WriteAllText("$profile\user.js", @"
user_pref("marionette.port", $marionette);
user_pref("browser.shell.checkDefaultBrowser", false);
user_pref("datareporting.policy.dataSubmissionEnabled", false);
user_pref("app.update.enabled", false);
"@)
  $listener = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), 0
  $listener.Start()
  $client = $null
  try {
    New-CheckExtension "$work\extension" $listener.LocalEndpoint.Port $hosts $true
    $a = @('-marionette', '-no-remote', '-headless', '-profile', "`"$profile`"")
    Write-Host "> $exe $a"
    # Lets the launcher be asked afterwards; the add-on's part doesn't need it
    $env:MOZ_REMOTE_ALLOW_SYSTEM_ACCESS = '1'
    try { Start-Process $exe -ArgumentList $a } finally { Remove-Item Env:\MOZ_REMOTE_ALLOW_SYSTEM_ACCESS }
    for ($i = 0; $i -lt 180 -and -not $client; $i++) {
      try { $client = New-Object Net.Sockets.TcpClient('127.0.0.1', $marionette) } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $client) { throw "Firefox's Marionette port didn't open" }
    $stream = $client.GetStream()
    $stream.ReadTimeout = 120000
    Write-Host "  Firefox: $(Read-Marionette $stream)"
    $session = Send-Marionette $stream 1 'WebDriver:NewSession' @{}
    Write-Host "  session: $($session.Substring(0, [Math]::Min(100, $session.Length)))"
    Write-Host "  add-on: $(Send-Marionette $stream 2 'Addon:Install' @{ path = "$work\extension"; temporary = $true })"
    $reports = @(Receive-Reports $listener)
    try {
      [void] (Send-Marionette $stream 3 'Marionette:SetContext' @{ value = 'chrome' })
      $n = 4
      foreach ($program in $programs) {
        $said = Send-Marionette $stream $n 'WebDriver:ExecuteAsyncScript' @{ script = $launcherScript; args = @($program); scriptTimeout = 30000 }
        $n++
        Write-Host "  Firefox's own launcher, asked about ${program}: $said"
        $parsed = ConvertFrom-Json $said
        $value = Get-Field $parsed[3] 'value'
        if ($value) { $script:firefoxSays[$program] = $value }
      }
    } catch { Write-Host "  Firefox's own launcher couldn't be asked: $($_.Exception.Message)" }
    return $reports
  } catch {
    Write-Host "  Firefox couldn't be driven: $($_.Exception.Message)"
    return @()
  } finally {
    if ($client) { $client.Close() }
    $listener.Stop()
    Stop-Browser $exe $profile
  }
}
# What the add-on found for one host name: @{ Yes; Text }
function Get-Route($reports, [string] $asked) {
  $r = @($reports | Where-Object { (Get-Field $_ 'stage') -eq 'result' -and (Get-Field $_ 'host') -eq $asked }) | Select-Object -First 1
  if (-not $r) { return @{ Yes = $false; Text = 'no report from the add-on' } }
  $reply = Get-Field $r 'reply'
  if (-not $reply) { return @{ Yes = $false; Text = 'no answer: "' + "$(Get-Field $r 'error')".TrimEnd('.') + '"' } }
  $yes = ((Get-Field $reply 'action') -eq 'change-public-keys') -and ((Get-Field $reply 'success') -eq 'true') -and [bool] (Get-Field $reply 'publicKey')
  $text = if ($yes) { "Lockwren answered with its key, as KeePassXC $(Get-Field $reply 'version')" } else { 'an answer, but not the one asked for: ' + ($reply | ConvertTo-Json -Compress) }
  $ran = @(Get-Field $r 'processes' | Where-Object { $_ } | ForEach-Object { '`' + $_ + '`' })
  if ($ran) { $text += '; the proxy ran as ' + ($ran -join ' and ') }
  return @{ Yes = $yes; Text = $text }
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

  'browser' {
    if (-not (Get-Process Lockwren -ErrorAction SilentlyContinue)) { Start-Lockwren | Out-Null; Start-Sleep 5 }
    Write-Host "Lockwren $($pkg.Version) runs from $((Get-Process Lockwren | Select-Object -First 1).Path)"
    $id = Get-ExtensionId $checkKey
    $origin = "chrome-extension://$id/"
    $work = Join-Path $env:RUNNER_TEMP 'lockwren-browser-check'
    New-Item -ItemType Directory -Force $work | Out-Null
    $utf8 = New-Object Text.UTF8Encoding $false

    # What the packaged Lockwren wrote for the browsers, both naming the alias
    $firefoxManifest = Join-Path $privateFolder "${hostName}_firefox.json"
    $allows = (Test-Path $manifest) -and (@((Get-Content -Raw $manifest | ConvertFrom-Json).allowed_origins) -contains $origin)
    Write-Host "The manifest the package wrote allows the test extension ${id}: $allows"
    Write-Host "The manifest the package wrote for Firefox is there: $(Test-Path $firefoxManifest)"
    if (Test-Path $firefoxManifest) { Get-Content -Raw $firefoxManifest | Out-Host }

    # Two more host names, registered here: for the copy of the proxy that
    # the packaged Lockwren wrote to its own AppData, and for the proxy
    # outside the package
    if (-not (Test-Path $outsideProxy)) {
      New-Item -ItemType Directory -Force (Split-Path $outsideProxy) | Out-Null
      Copy-Item (Join-Path $Stage 'lockwren-proxy.exe') $outsideProxy -Force
    }
    $copyProxy = Join-Path $privateFolder 'proxy-spike\lockwren-proxy.exe'
    Write-Host "The copy of the proxy the package wrote is there: $(Test-Path $copyProxy)"
    $files = @{}
    foreach ($more in @{ Name = $copyHost; Path = $copyProxy }, @{ Name = $outsideHost; Path = $outsideProxy }) {
      $about = @{ name = $more.Name; description = 'Lockwren, for the browser check'; path = $more.Path; type = 'stdio' }
      $chromeFile = Join-Path $work "$($more.Name)_chrome.json"
      $firefoxFile = Join-Path $work "$($more.Name)_firefox.json"
      [IO.File]::WriteAllText($chromeFile, (($about + @{ allowed_origins = @($origin) }) | ConvertTo-Json), $utf8)
      [IO.File]::WriteAllText($firefoxFile, (($about + @{ allowed_extensions = @($checkFirefoxId) }) | ConvertTo-Json), $utf8)
      $files[$more.Name] = @{ Chrome = $chromeFile; Firefox = $firefoxFile }
      Get-Content -Raw $chromeFile | Out-Host
    }

    # The registry, written here outside the package as a connector or a
    # .reg file would. Chrome's and Edge's keys for Lockwren's own host name
    # are the ones the registry step's .reg file left
    $mozilla = 'Software\Mozilla\NativeMessagingHosts'
    if (Test-Path "HKCU:\$mozilla\$hostName") { throw "$mozilla\$hostName is in the real registry: the Store build registered with a browser" }
    $mine = @()
    $problems = @()
    try {
      foreach ($vendor in 'Microsoft\Edge', 'Google\Chrome') {
        $root = "Software\$vendor\NativeMessagingHosts"
        if (-not (Test-Path "HKCU:\$root\$hostName")) { Set-HostKey "$root\$hostName" $manifest }
        foreach ($more in $copyHost, $outsideHost) {
          Set-HostKey "$root\$more" ($files[$more].Chrome)
          $mine += "$root\$more"
        }
      }
      Set-HostKey "$mozilla\$hostName" $firefoxManifest
      $mine += "$mozilla\$hostName"
      foreach ($more in $copyHost, $outsideHost) {
        Set-HostKey "$mozilla\$more" ($files[$more].Firefox)
        $mine += "$mozilla\$more"
      }

      $hosts = $hostName, $copyHost, $outsideHost, $missingHost
      foreach ($browser in @(
          @{ Name = 'Microsoft Edge'; Exe = (Find-Browser 'Microsoft\Edge\Application\msedge.exe'); Kind = 'switch'; Needed = $true },
          @{ Name = 'Mozilla Firefox'; Exe = (Find-Browser 'Mozilla Firefox\firefox.exe'); Kind = 'firefox'; Needed = $true },
          @{ Name = 'Google Chrome'; Exe = (Find-Browser 'Google\Chrome\Application\chrome.exe'); Kind = 'pipe'; Needed = $false })) {
        Write-Host ''
        if (-not $browser.Exe) {
          Say "$($browser.Name) isn't on this runner, so it wasn't checked."
          if ($browser.Needed) { $problems += "$($browser.Name) isn't installed" }
          continue
        }
        $label = "$($browser.Name) $((Get-Item $browser.Exe).VersionInfo.ProductVersion)"
        Write-Host "== $label"
        $firefox = $browser.Kind -eq 'firefox'
        if ($firefox) {
          $reports = @(Test-Firefox $browser.Exe $hosts @($alias, $copyProxy, $outsideProxy))
          $loadedHow = 'installed as a temporary add-on'
        } else {
          $overPipe = $browser.Kind -eq 'pipe'
          $reports = @(Test-Chromium $browser.Exe $hosts $overPipe)
          if (-not $reports) {
            Write-Host 'Nothing from the add-on; trying the other way of loading it'
            $overPipe = -not $overPipe
            $reports = @(Test-Chromium $browser.Exe $hosts $overPipe)
          }
          $loadedHow = if ($overPipe) { 'loaded over the debugging pipe' } else { 'loaded from the command line' }
        }
        $loaded = @($reports | Where-Object { (Get-Field $_ 'stage') -eq 'loaded' }) | Select-Object -First 1
        if (-not $loaded) {
          Say "$(if ($browser.Needed) { '**Not checked:**' } else { 'For information:' }) $label didn't load the test add-on, so it wasn't checked."
          if ($browser.Needed) { $problems += "$($browser.Name) didn't load the test add-on" }
          continue
        }
        Write-Host "The add-on runs as $(Get-Field $loaded 'id') in $(Get-Field $loaded 'browser')"
        $byAlias = Get-Route $reports $hostName
        $byCopy = Get-Route $reports $copyHost
        $byOutside = Get-Route $reports $outsideHost
        $missing = Get-Route $reports $missingHost
        $key = if ($firefox) { 'a key written outside the package' } else { 'the key the `.reg` file wrote' }
        $aliasText = "A test add-on in $label (headless, in a new profile, $loadedHow) asked for ``$hostName`` by name, as KeePassXC-Browser does when it starts. Through $key, the manifest the package wrote and the alias: $($byAlias.Text)."
        $says = $script:firefoxSays[$alias]
        if ($firefox -and $says) {
          $aliasText += ' Asked directly, Firefox''s own process launcher says of the alias: `' + "$(Get-Field $says 'call')".Replace('`', "'") + '` (and of reading the file''s details: `' + "$(Get-Field $says 'stat')".Replace('`', "'") + '`).'
        }
        Answer "Does $label itself reach Lockwren in the package, through the alias?" $byAlias.Yes $aliasText
        Answer "Does $label itself reach Lockwren in the package, through a copy of the proxy in the package's own AppData?" $byCopy.Yes "The same add-on asked for a second host name, whose key and manifest were written outside the package and name the copy of the proxy that the packaged Lockwren wrote (in ``LocalCache``): $($byCopy.Text)."
        Answer "Does $label itself reach Lockwren in the package, through a proxy outside the package?" $byOutside.Yes "A third host name, whose key and manifest name the proxy outside the package: $($byOutside.Text)."
        Say "Control: asked for a host name that nothing registers, the add-on in $label got $($missing.Text)."
        # Firefox doesn't start an alias: that "no" is the finding, and is only reported
        if (-not $byAlias.Yes -and -not $firefox) { $problems += "$($browser.Name) didn't reach Lockwren through the alias" }
        if (-not $byCopy.Yes) { $problems += "$($browser.Name) didn't reach Lockwren through the copy of the proxy" }
        if (-not $byOutside.Yes) { $problems += "$($browser.Name) didn't reach Lockwren through the proxy outside the package" }
        if ($missing.Yes) { $problems += "$($browser.Name) got an answer from a host that isn't registered" }
      }
    } finally {
      foreach ($k in $mine) { Remove-Item "HKCU:\$k" -Force -ErrorAction SilentlyContinue }
      Get-Process lockwren-proxy -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    if ($problems) { throw ($problems -join '; ') }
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
