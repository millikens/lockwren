<#
  The Build workflow runs this on a Windows runner, one -Step at a time,
  after "Install the Store package and start Lockwren" has installed the
  test-signed Store package. It checks that the Store build works with
  browsers while its package asks only for runFullTrust
  (Lockwren/Services/BrowserRegistration.cs, StoreBuild):

    registered  Lockwren, started with browser integration on: are the four
                browsers' keys in the real registry, naming manifests and a
                copy of the proxy in the package's own folder? Is another
                app's registration kept? Does a stand-in for a browser get
                an answer?
    browser     The browsers themselves (Edge, Firefox and Chrome), each with
                a new profile and a test add-on: do they reach Lockwren?
    update      A later version installed over this one: does the
                registration still work?
    finish      Nothing answers once Lockwren is closed. Switched off, the
                registration goes and the other app's is put back. Uninstall

  The stand-in is Tools/Lockwren.BrowserProbe, an ordinary program outside
  the package that finds and starts the host as a browser does. The test
  add-on asks for Lockwren's key as KeePassXC-Browser does when it starts.
  Each step prints what it found and adds a line to the run's summary; a
  "no" to its question fails the step.
  Windows PowerShell 5.1 (the Appx cmdlets need it).
#>
param(
  [Parameter(Mandatory)]
  [ValidateSet('registered', 'browser', 'update', 'finish')] [string] $Step,
  [string] $Probe = '_probe\Lockwren.BrowserProbe.exe',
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
$browsers = @(
  @{ Name = 'chrome'; Key = "Software\Google\Chrome\NativeMessagingHosts\$hostName" },
  @{ Name = 'edge'; Key = "Software\Microsoft\Edge\NativeMessagingHosts\$hostName" },
  @{ Name = 'chromium'; Key = "Software\Chromium\NativeMessagingHosts\$hostName" },
  @{ Name = 'firefox'; Key = "Software\Mozilla\NativeMessagingHosts\$hostName" })
$Probe = (Resolve-Path $Probe).Path
$utf8 = New-Object Text.UTF8Encoding $false

# The package's own folder in the profile, and where in it the Store build
# keeps its manifests and its copy of the proxy. The installer build keeps
# its own in the real folder, which the Store build has to leave alone
$packageFolder = Join-Path $env:LOCALAPPDATA "Packages\$family"
$folder = Join-Path $packageFolder 'LocalCache\Lockwren\browser'
$realFolder = Join-Path $env:LOCALAPPDATA 'Lockwren'
$settings = Join-Path $env:APPDATA 'Lockwren\settings.json'
# A stand-in for KeePassXC, registered with one browser before Lockwren is
$otherManifest = Join-Path $env:RUNNER_TEMP 'lockwren-other-app\org.keepassxc.keepassxc_browser.json'
$otherKey = $browsers[2].Key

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
function Get-KeyValue([string] $key) {
  $k = Get-Item -LiteralPath "HKCU:\$key" -ErrorAction SilentlyContinue
  if ($k) { return $k.GetValue('') }
  return $null
}
# What a program inside the package sees under a registry key
function Get-SeenInPackage([string] $key) {
  $seen = Join-Path $env:RUNNER_TEMP "lockwren-seen-$([Guid]::NewGuid().ToString('N')).txt"
  Invoke-CommandInDesktopPackage -PackageFamilyName $family -AppId Lockwren -PreventBreakaway `
    -Command "$env:SystemRoot\System32\cmd.exe" -Args "/c (reg query `"$key`" /s & echo finished) > `"$seen`" 2>&1"
  for ($i = 0; $i -lt 30; $i++) {
    try { if ((Test-Path $seen) -and ((Get-Content -Raw $seen -ErrorAction Stop) -match 'finished')) { break } } catch { }
    Start-Sleep 1
  }
  if (Test-Path $seen) { return (Get-Content -Raw $seen) }
  return ''
}
# What each browser's key says in the real registry: the manifest it names,
# the program that names, and whether both are the Store build's own
function Get-Registration {
  foreach ($b in $browsers) {
    $value = Get-KeyValue $b.Key
    $about = $null
    if ($value -and (Test-Path -LiteralPath $value)) { try { $about = Get-Content -Raw -LiteralPath $value | ConvertFrom-Json } catch { } }
    $path = Get-Field $about 'path'
    $ours = [bool] ($value -and $value.StartsWith("$folder\") -and $path -and $path.StartsWith("$folder\proxy-") -and (Test-Path -LiteralPath $path))
    New-Object psobject -Property @{ Name = $b.Name; Key = $b.Key; Manifest = $value; About = $about; Proxy = $path; Ours = $ours }
  }
}
function Show-Registration($registration) {
  foreach ($r in $registration) { Write-Host "HKCU\$($r.Key) = $($r.Manifest)`n    starts $($r.Proxy) (the Store build's own: $($r.Ours))" }
}
# The settings as the packaged Lockwren last saved them. It changes the file
# written outside the package in place; a new one would be in its own folder
function Read-Settings {
  foreach ($file in (Join-Path $packageFolder 'LocalCache\Roaming\Lockwren\settings.json'), $settings) {
    if (Test-Path $file) { try { return (Get-Content -Raw $file -ErrorAction Stop | ConvertFrom-Json) } catch { } }
  }
  return $null
}

# ---- The browser step: a real browser with a test add-on ----

# Fixes the test extension's ID in Chrome and Edge. Lockwren's manifests
# allow KeePassXC-Browser only, so for these two the step registers a host
# name of its own, whose manifest allows this ID and names Lockwren's copy of
# the proxy. A public key only: nothing is signed with it, and its private
# half wasn't kept
$checkKey = 'MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA1jzjy1FQQmSEwXZCLwuLfluy69AMkUpFJxPfbLvKvYYH9teKnMGLYw+o4Iwjr9QdMseu9/3JR2uFyDhZAJrLzvwkdRdUROi1Qmc2Y5s6ODGhdRf19jK1JIYEMDrry6JV58UxU0jFsgKpbW+X1lWwaiGhCH0pf8NnYoCOGlB1WgL4HuF0dM5pF5sTD2USTZRCNNEAZM8He9p++A+5dj+1LpNnxq3oMQmJpM7NYkaHhNZRNA2D9rik90kq3Aq1nDJV6NqU8IyT5vPfgHoX0O0dpdHfO27Vk8xUZK3ZvizKNK/A/sWycLz0wjEf0iuY7OEv1Xi+axcX8x7FqNSC9aghxQIDAQAB'
# In Firefox a temporary add-on takes the ID its manifest gives:
# KeePassXC-Browser's own, which Lockwren's manifest for Firefox allows. So
# Firefox is checked through Lockwren's own key and manifest
$checkFirefoxId = 'keepassxc-browser@keepassxc.org'
$checkHost = 'org.lockwren.check'
# And a host name that nothing registers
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
# Firefox with the test add-on installed as a temporary one, in a new profile
function Test-Firefox([string] $exe, [string[]] $hosts) {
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
    Start-Process $exe -ArgumentList $a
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
    return @(Receive-Reports $listener)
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
  'registered' {
    Stop-Lockwren
    # Another app is registered with one browser, as KeePassXC would be
    New-Item -ItemType Directory -Force (Split-Path $otherManifest) | Out-Null
    $other = @{ name = $hostName; description = 'A stand-in for KeePassXC'; path = 'C:\KeePassXC\keepassxc-proxy.exe'; type = 'stdio' }
    [IO.File]::WriteAllText($otherManifest, ($other | ConvertTo-Json), $utf8)
    Set-HostKey $otherKey $otherManifest
    # Browser integration on, in settings written outside the package as an
    # installer build leaves them. Settings the package saved for itself at
    # its first start would be read instead, so those go
    $own = Join-Path $packageFolder 'LocalCache\Roaming\Lockwren\settings.json'
    if (Test-Path $own) { Write-Host "Removing the settings Lockwren's first start left in its package"; Remove-Item $own -Force }
    New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
    [IO.File]::WriteAllText($settings, '{ "BrowserIntegration": true }')
    $p = Start-Lockwren
    $registration = @()
    for ($i = 0; $i -lt 60; $i++) {
      $registration = @(Get-Registration)
      if (-not ($registration | Where-Object { -not $_.Ours })) { break }
      Start-Sleep 1
    }
    Write-Host "Lockwren $($pkg.Version), process $($p.Id), runs from $($p.Path)"
    Show-Registration $registration
    $all = -not ($registration | Where-Object { -not $_.Ours })
    if (-not $all) {
      # What would explain it
      Write-Host "In the package's folder:"
      Get-ChildItem $packageFolder -Recurse -Force -File -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notlike '*\AC\*' } |
        Select-Object -First 60 | ForEach-Object { Write-Host "  $($_.FullName)" }
      Write-Host "Chrome's key as a program inside the package sees it:"
      Write-Host (Get-SeenInPackage "HKCU\$($browsers[0].Key)")
      Write-Host "The settings: $(Read-Settings | ConvertTo-Json -Compress -Depth 4)"
    }
    $origins = @(Get-Field $registration[0].About 'allowed_origins') -join ' '
    $extensions = @(Get-Field $registration[3].About 'allowed_extensions') -join ' '
    Write-Host "Chrome's manifest allows: $origins. Firefox's allows: $extensions"
    $allowed = ($origins -eq 'chrome-extension://pdffhmdngciaglkoonimfcmckehcpafo/ chrome-extension://oboonakemofpalcgghocfoadofidjkkk/') -and ($extensions -eq $checkFirefoxId)
    $versionFree = $folder -notlike "*$($pkg.Version)*"
    Answer 'Is the Store build registered with the browsers?' ($all -and $allowed -and $versionFree) `
      "Started from its package with browser integration on, Lockwren $($pkg.Version) wrote the keys of Chrome, Edge, Chromium and Firefox in the real registry (all four there and its own: $all). Each names a manifest in ``%LOCALAPPDATA%\Packages\$family\LocalCache\Lockwren\browser``, a path without the version ($versionFree), and the manifests name a copy of ``lockwren-proxy.exe`` beside them and allow KeePassXC-Browser only ($allowed). The package's private registry held other values for the same keys, from the step before."

    # The other app's registration, kept in the settings to put back later
    $kept = $null
    for ($i = 0; $i -lt 15 -and -not $kept; $i++) {
      $kept = Get-Field (Get-Field (Read-Settings) 'BrowserReplaced') 'chromium'
      if (-not $kept) { Start-Sleep 1 }
    }
    Write-Host "Kept for Chromium: $kept"
    Answer 'Is another app''s registration kept?' ($kept -eq $otherManifest) `
      "Chromium's key named a stand-in for KeePassXC before Lockwren started. Lockwren read it from the real registry and kept it in its settings, to put back when browser integration is switched off."

    # Nothing else of the Store build's is outside its package
    $stray = Test-Path (Join-Path $realFolder 'browser')
    $exports = @(Get-ChildItem (Join-Path $packageFolder 'TempState') -Filter 'lockwren-key-*' -Force -ErrorAction SilentlyContinue)
    Write-Host "A browser folder in the real AppData: $stray. Files left from reading the registry: $($exports.Count)"

    $answers = foreach ($b in $browsers) {
      $launch = if ($b.Name -eq 'firefox') { 'direct' } else { 'cmd' }
      $yes = Test-Browser --registry $b.Name --launch $launch --package none
      New-Object psobject -Property @{ Name = $b.Name; Yes = $yes }
    }
    $reached = -not ($answers | Where-Object { -not $_.Yes })
    Answer 'Does a stand-in for a browser reach Lockwren through that registration?' $reached `
      ("A program outside the package started from each browser's key, read the manifest, started the copy of the proxy (through ``cmd.exe`` with named pipes as Chrome does, directly as Firefox does) and asked for Lockwren's key: " +
        (($answers | ForEach-Object { "$($_.Name) $(if ($_.Yes) { 'answered' } else { 'no answer' })" }) -join ', ') + '. The proxy ran as an ordinary program, outside the package.')

    if ($p.HasExited) { throw "Lockwren exited soon after starting ($($p.ExitCode))" }
    if ($p.Path -notlike "$($pkg.InstallLocation)*") { throw "Lockwren ran from $($p.Path), not from the package" }
    if ($stray) { throw "The Store build wrote to the real $realFolder\browser" }
    if ($exports) { throw "Files from reading the registry were left behind: $($exports.FullName -join ', ')" }
    if (-not ($all -and $allowed -and $versionFree)) { throw 'The Store build is not registered with the browsers as it should be' }
    if ($kept -ne $otherManifest) { throw "The other app's registration was not kept" }
    if (-not $reached) { throw 'The registration did not lead to Lockwren' }
  }

  'browser' {
    if (-not (Get-Process Lockwren -ErrorAction SilentlyContinue)) { Start-Lockwren | Out-Null; Start-Sleep 5 }
    Write-Host "Lockwren $($pkg.Version) runs from $((Get-Process Lockwren | Select-Object -First 1).Path)"
    $registration = @(Get-Registration)
    Show-Registration $registration
    if (-not ($registration[0].Ours -and $registration[3].Ours)) { throw 'Lockwren is not registered with Chrome and Firefox, so there is nothing for a browser to find' }
    $id = Get-ExtensionId $checkKey
    $work = Join-Path $env:RUNNER_TEMP 'lockwren-browser-check'
    New-Item -ItemType Directory -Force $work | Out-Null

    # For Chrome and Edge: a host name of the check's own. Its manifest allows
    # the test extension and names the copy of the proxy that Lockwren's own
    # manifest names
    $checkManifest = Join-Path $work "$checkHost.json"
    $about = @{ name = $checkHost; description = 'Lockwren, for the browser check'; path = $registration[0].Proxy; type = 'stdio'; allowed_origins = @("chrome-extension://$id/") }
    [IO.File]::WriteAllText($checkManifest, ($about | ConvertTo-Json), $utf8)
    Get-Content -Raw $checkManifest | Out-Host

    $mine = @()
    $problems = @()
    try {
      foreach ($vendor in 'Microsoft\Edge', 'Google\Chrome') {
        Set-HostKey "Software\$vendor\NativeMessagingHosts\$checkHost" $checkManifest
        $mine += "Software\$vendor\NativeMessagingHosts\$checkHost"
      }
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
        $asked = if ($firefox) { $hostName } else { $checkHost }
        if ($firefox) {
          $reports = @(Test-Firefox $browser.Exe @($asked, $missingHost))
          $loadedHow = 'installed as a temporary add-on'
        } else {
          $overPipe = $browser.Kind -eq 'pipe'
          $reports = @(Test-Chromium $browser.Exe @($asked, $missingHost) $overPipe)
          if (-not $reports) {
            Write-Host 'Nothing from the add-on; trying the other way of loading it'
            $overPipe = -not $overPipe
            $reports = @(Test-Chromium $browser.Exe @($asked, $missingHost) $overPipe)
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
        $route = Get-Route $reports $asked
        $missing = Get-Route $reports $missingHost
        $how = if ($firefox) {
          "asked for ``$hostName`` by name, as KeePassXC-Browser does when it starts. Firefox found it through the key and the manifest that Lockwren wrote from its package"
        } else {
          "asked for a host name of the check's own, whose manifest names the copy of the proxy that Lockwren's manifest names (Lockwren's own manifest allows KeePassXC-Browser only, and the test add-on has another ID in this browser)"
        }
        Answer "Does $label itself reach Lockwren in the Store package?" $route.Yes "A test add-on in $label (headless, in a new profile, $loadedHow) ${how}: $($route.Text)."
        Say "Control: asked for a host name that nothing registers, the add-on in $label got $($missing.Text)."
        if (-not $route.Yes) { $problems += "$($browser.Name) didn't reach Lockwren" }
        if ($missing.Yes) { $problems += "$($browser.Name) got an answer from a host that isn't registered" }
      }
    } finally {
      foreach ($k in $mine) { Remove-Item "HKCU:\$k" -Force -ErrorAction SilentlyContinue }
      Get-Process lockwren-proxy -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    if ($problems) { throw ($problems -join '; ') }
  }

  'update' {
    if (-not $NextPackage) { throw 'No later package given' }
    Stop-Lockwren
    $before = @(Get-Registration)
    if ($before | Where-Object { -not $_.Ours }) { throw 'Lockwren was not registered before the update' }
    $hashes = $before | ForEach-Object { (Get-FileHash -LiteralPath $_.Manifest).Hash }
    Add-AppxPackage (Resolve-Path $NextPackage).Path
    $now = Get-AppxPackage -Name $name
    Write-Host "Updated $($pkg.PackageFullName) to $($now.PackageFullName)"
    if ([version] $now.Version -le [version] $pkg.Version) { throw "The package wasn't updated: still $($now.Version)" }
    # Before the new version has started: what the old one registered
    $after = @(Get-Registration)
    Show-Registration $after
    $held = -not ($after | Where-Object { -not $_.Ours })
    if ($held) {
      for ($i = 0; $i -lt $after.Count; $i++) {
        if ($after[$i].Manifest -ne $before[$i].Manifest -or (Get-FileHash -LiteralPath $after[$i].Manifest).Hash -ne $hashes[$i]) { $held = $false }
      }
    }
    $p = Start-Lockwren
    Start-Sleep 5
    if ($p.Path -notlike "$($now.InstallLocation)*") { throw "Lockwren ran from $($p.Path), not from the updated package" }
    $chrome = Test-Browser --registry chrome --launch cmd --package none
    $firefox = Test-Browser --registry firefox --launch direct --package none
    $again = @(Get-Registration)
    $whole = -not ($again | Where-Object { -not $_.Ours })
    Answer 'After an update, does the registration still work?' ($held -and $whole -and $chrome -and $firefox) `
      "Version $($now.Version) installed over $($pkg.Version). Before the new version had started, the keys, the manifests and the copy of the proxy were as the old one left them ($held). With Lockwren $($now.Version) started, from Chrome's key: $(if ($chrome) { 'answered' } else { 'no answer' }); from Firefox's: $(if ($firefox) { 'answered' } else { 'no answer' })."
    if (-not ($held -and $whole -and $chrome -and $firefox)) { throw 'The registration did not survive the update' }
  }

  'finish' {
    Stop-Lockwren
    $problems = @()
    # Nothing but Lockwren answers: with it closed, the proxy stays silent
    $silent = Test-Browser --registry chrome --launch cmd --expect silence
    Say "Control: with Lockwren closed, nothing answers through Chrome's key ($silent)."
    if (-not $silent) { $problems += 'something answered with Lockwren closed' }

    # Switched off. Database > Browser integration does it in the window; here
    # the packaged Lockwren is run with --unregister-browsers, which is the
    # same code
    Invoke-CommandInDesktopPackage -PackageFamilyName $family -AppId Lockwren `
      -Command (Join-Path $pkg.InstallLocation 'Lockwren.exe') -Args '--unregister-browsers'
    $ownFiles = Join-Path $packageFolder 'LocalCache\Lockwren'
    for ($i = 0; $i -lt 60; $i++) {
      if (-not (Get-KeyValue $browsers[0].Key) -and -not (Test-Path $ownFiles)) { break }
      Start-Sleep 1
    }
    foreach ($b in $browsers) { Write-Host "HKCU\$($b.Key) = $(Get-KeyValue $b.Key)" }
    $left = @($browsers | Where-Object { $_.Key -ne $otherKey -and (Test-Path "HKCU:\$($_.Key)") } | ForEach-Object { "HKCU\$($_.Key)" })
    $back = (Get-KeyValue $otherKey) -eq $otherManifest
    $files = Test-Path $ownFiles
    Write-Host "Keys left: $($left -join ', '). The other app's is back: $back. Lockwren's files are still there: $files"
    Answer 'Switched off, is the registration taken out and the other app''s put back?' (-not $left -and $back -and -not $files) `
      "The packaged Lockwren, told to unregister, removed its keys from the real registry (left: $($left.Count)), gave Chromium's key back to the stand-in for KeePassXC ($back) and deleted its manifests and its copy of the proxy ($(-not $files))."
    if ($left -or -not $back -or $files) { $problems += 'switching off did not leave the browsers as they were' }

    Remove-AppxPackage $pkg.PackageFullName
    if (Get-AppxPackage -Name $name) { throw 'The package is still installed' }
    Write-Host "The package's folder is still there after uninstalling: $(Test-Path $packageFolder)"
    foreach ($b in $browsers) { Remove-Item "HKCU:\$($b.Key)" -Force -ErrorAction SilentlyContinue }
    Remove-Item (Split-Path $otherManifest) -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Split-Path $settings) -Recurse -Force -ErrorAction SilentlyContinue
    if ($problems) { throw ($problems -join '; ') }
    'Checked and uninstalled cleanly'
  }
}
exit 0
