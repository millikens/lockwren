using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

// Plays a browser's part towards Lockwren, on Windows:
//
//   Lockwren.BrowserProbe (--registry chrome|edge|chromium|firefox | --manifest <file> | --host <program>)
//                         [--launch cmd|direct] [--expect answer|silence] [--package <name>|none]
//
// --registry  start where a browser starts: the key under HKEY_CURRENT_USER
//             that names the manifest file
// --manifest  start from a manifest file
// --host      start from the program itself
// --launch    cmd, as Chrome and Edge start a host: through cmd.exe, with its
//             input and output redirected to two named pipes (the default);
//             direct, as Firefox does, and Chrome with its policy
//             NativeHostsExecutablesLaunchDirectly: the program itself, with
//             inherited pipes
// --expect    answer: Lockwren has to answer the key exchange (the default);
//             silence: nothing may answer (Lockwren isn't running)
// --package   the host has to run inside the package of that name, or with
//             "none" as an ordinary program
//
// Prints what it finds and ends with PASS (exit code 0) or FAIL (1).

const string HostName = "org.keepassxc.keepassxc_browser";
const string Origin = "chrome-extension://pdffhmdngciaglkoonimfcmckehcpafo/"; // KeePassXC-Browser, Chrome Web Store

if(!OperatingSystem.IsWindows()) { Console.WriteLine("FAIL: this tool is for Windows"); return 1; }

string? strRegistry = null, strManifest = null, strHost = null, strPackage = null;
string strLaunch = "cmd", strExpect = "answer";
for(int i = 0; i < args.Length; ++i)
{
	string? Next() => i + 1 < args.Length ? args[++i] : null;
	switch(args[i])
	{
		case "--registry": strRegistry = Next(); break;
		case "--manifest": strManifest = Next(); break;
		case "--host": strHost = Next(); break;
		case "--launch": strLaunch = Next() ?? string.Empty; break;
		case "--expect": strExpect = Next() ?? string.Empty; break;
		case "--package": strPackage = Next(); break;
		default: return Fail("unknown argument " + args[i]);
	}
}
if((strRegistry ?? strManifest ?? strHost) == null || strLaunch is not ("cmd" or "direct") || strExpect is not ("answer" or "silence"))
	return Fail("usage: (--registry <browser> | --manifest <file> | --host <program>) [--launch cmd|direct] [--expect answer|silence] [--package <name>|none]");

// ---- Finding the host, as a browser does ---------------------------------

if(strRegistry != null)
{
	string? strKey = strRegistry switch
	{
		"chrome" => @"Software\Google\Chrome\NativeMessagingHosts\",
		"edge" => @"Software\Microsoft\Edge\NativeMessagingHosts\",
		"chromium" => @"Software\Chromium\NativeMessagingHosts\",
		"firefox" => @"Software\Mozilla\NativeMessagingHosts\",
		_ => null
	};
	if(strKey == null) return Fail("unknown browser " + strRegistry);
	using RegistryKey? k = Registry.CurrentUser.OpenSubKey(strKey + HostName);
	strManifest = k?.GetValue(null) as string;
	Console.WriteLine($@"registry: HKCU\{strKey}{HostName} = {strManifest ?? "(not there)"}");
	if(string.IsNullOrEmpty(strManifest)) return Fail("the browser's registry key doesn't name a manifest");
}

if(strManifest != null)
{
	JsonObject? o;
	try { o = JsonNode.Parse(File.ReadAllText(strManifest)) as JsonObject; }
	catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
	{
		return Fail($"the manifest {strManifest} can't be read: {ex.Message}");
	}
	Console.WriteLine($"manifest: {strManifest} read, {new FileInfo(strManifest).Length} bytes");
	string? strName = o?["name"]?.GetValue<string>(), strType = o?["type"]?.GetValue<string>();
	strHost = o?["path"]?.GetValue<string>();
	bool bAllowed = (o?["allowed_origins"] as JsonArray)?.Any(n => n?.GetValue<string>() == Origin) == true ||
		(o?["allowed_extensions"] as JsonArray)?.Count > 0;
	Console.WriteLine($"manifest: name={strName} type={strType} path={strHost} extension allowed={bAllowed}");
	if(strName != HostName || strType != "stdio" || string.IsNullOrEmpty(strHost) || !bAllowed) return Fail("the manifest isn't one a browser would accept");
	// On Windows the path may be relative to the manifest's folder
	if(!Path.IsPathRooted(strHost)) strHost = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(strManifest))!, strHost);
}

// Chrome gives up before starting anything if the path isn't there
bool bExists = File.Exists(strHost);
string strAttributes;
try { strAttributes = File.GetAttributes(strHost!).ToString(); }
catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { strAttributes = ex.Message; }
Console.WriteLine($"host: {strHost} exists={bExists} attributes={strAttributes}");
if(!bExists) return Fail("the host program isn't there");

// ---- Starting it ----------------------------------------------------------

DateTime dtStart = DateTime.Now;
Process process;
Stream toHost, fromHost;
string strFolder = Path.GetDirectoryName(strHost!)!;
if(strLaunch == "direct")
{
	var psi = new ProcessStartInfo(strHost!)
	{
		RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = strFolder
	};
	psi.ArgumentList.Add(Origin);
	psi.ArgumentList.Add("--parent-window=0");
	Console.WriteLine($"launch: \"{strHost}\" {Origin} --parent-window=0, with inherited pipes");
	try { process = Process.Start(psi)!; }
	catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return Fail("the host didn't start: " + ex.Message); }
	toHost = process.StandardInput.BaseStream;
	fromHost = process.StandardOutput.BaseStream;
}
else
{
	// As Chrome's native_process_launcher_win.cc does it
	string strToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
	string strIn = "chrome.nativeMessaging.in." + strToken, strOut = "chrome.nativeMessaging.out." + strToken;
	var pipeIn = new NamedPipeServerStream(strIn, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
	var pipeOut = new NamedPipeServerStream(strOut, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
	string strCmd = Environment.GetEnvironmentVariable("COMSPEC") is { Length: > 0 } s ? s : Path.Combine(Environment.SystemDirectory, "cmd.exe");
	string strArgs = $"/d /s /c \"\"{strHost}\" {Origin} --parent-window=0 < \\\\.\\pipe\\{strIn} > \\\\.\\pipe\\{strOut}\"";
	Console.WriteLine($"launch: {strCmd} {strArgs}");
	try { process = Process.Start(new ProcessStartInfo(strCmd, strArgs) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = strFolder })!; }
	catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return Fail("cmd.exe didn't start: " + ex.Message); }
	Task connected = Task.WhenAll(pipeIn.WaitForConnectionAsync(), pipeOut.WaitForConnectionAsync());
	if(await Task.WhenAny(connected, Task.Delay(10000)) != connected || connected.IsFaulted)
	{
		string strWhy = process.HasExited ? $"cmd.exe ended with exit code {process.ExitCode}" : "cmd.exe is still running";
		End(process);
		return Fail("the pipes weren't opened: " + strWhy);
	}
	toHost = pipeIn;
	fromHost = pipeOut;
}

// ---- The key exchange -----------------------------------------------------

bool bSilence = strExpect == "silence";
JsonObject? reply = null;
string strEnded = string.Empty;
Task<byte[]?> read = ReadAsync(fromHost);
// The proxy drops a message when Lockwren isn't listening and looks again on
// the next, so a few are sent
for(int i = 0; i < (bSilence ? 3 : 8) && reply == null && strEnded.Length == 0; ++i)
{
	try
	{
		Task write = WriteAsync(toHost, Encoding.UTF8.GetBytes(new JsonObject
		{
			["action"] = "change-public-keys",
			["publicKey"] = Convert.ToBase64String(X25519DiffieHellman.GenerateKey().ExportPublicKey()),
			["nonce"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)),
			["clientID"] = "browser-probe"
		}.ToJsonString()));
		// Chrome's pipes hold nothing back, so a host that doesn't read stops the write
		if(await Task.WhenAny(write, Task.Delay(5000)) != write) { strEnded = "the host isn't reading its input"; break; }
		await write;
	}
	catch(Exception ex) when(ex is IOException or ObjectDisposedException) { strEnded = "the host closed its input: " + ex.Message; break; }
	if(await Task.WhenAny(read, Task.Delay(2000)) != read) continue;
	byte[]? pb;
	try { pb = await read; }
	catch(Exception ex) when(ex is IOException or InvalidDataException) { strEnded = "reading from the host failed: " + ex.Message; break; }
	if(pb == null) { strEnded = "the host closed its output"; break; }
	try { reply = JsonNode.Parse(pb) as JsonObject; }
	catch(JsonException) { strEnded = "the host sent something that isn't JSON"; }
}

// Which program answered, and whether Windows runs it inside a package
bool bPackageOk = strPackage == null;
foreach(Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(strHost!)))
{
	try
	{
		if(p.StartTime < dtStart.AddSeconds(-2)) continue;
		(string strPath, string? strFullName) = Identity(p.Id);
		Console.WriteLine($"host process {p.Id}: {strPath}, {(strFullName == null ? "not in a package" : "in package " + strFullName)}");
		if(strPackage == "none" ? strFullName == null : strFullName?.StartsWith(strPackage + "_", StringComparison.OrdinalIgnoreCase) == true) bPackageOk = true;
	}
	catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
	finally { p.Dispose(); }
}

bool bAnswered = reply != null && reply["action"]?.GetValue<string>() == "change-public-keys" &&
	reply["success"]?.GetValue<string>() == "true" && reply["publicKey"] != null;
if(reply != null)
	Console.WriteLine($"reply: action={reply["action"]} success={reply["success"]} version={reply["version"]} publicKey={(reply["publicKey"] != null ? "given" : "missing")}" +
		(reply["errorCode"] != null ? $" errorCode={reply["errorCode"]} error={reply["error"]}" : string.Empty));
else Console.WriteLine("reply: none" + (strEnded.Length > 0 ? " (" + strEnded + ")" : string.Empty));

// The browser closes: the host ends with it
try { toHost.Dispose(); } catch(IOException) { }
bool bEnded = process.WaitForExit(5000);
Console.WriteLine(bEnded ? $"closing: the host ended with the browser (exit code {process.ExitCode})" : "closing: the host was still running after 5 s, and was stopped");
End(process);

if(bSilence) return bAnswered ? Fail("something answered, and nothing should have") : Pass("nothing answered, as expected");
if(!bAnswered) return Fail("Lockwren didn't answer the key exchange");
if(!bPackageOk) return Fail(strPackage == "none" ? "the host ran inside a package" : "the host didn't run inside the package " + strPackage);
return Pass("Lockwren answered the key exchange");

// ---- Helpers --------------------------------------------------------------

static int Pass(string str) { Console.WriteLine("PASS: " + str); return 0; }
static int Fail(string str) { Console.WriteLine("FAIL: " + str); return 1; }

static void End(Process p)
{
	try { if(!p.HasExited) p.Kill(true); }
	catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
}

// A message as browsers frame it: its length in four bytes, then UTF-8 JSON
static async Task WriteAsync(Stream s, byte[] pb)
{
	var v = new byte[4 + pb.Length];
	BinaryPrimitives.WriteInt32LittleEndian(v, pb.Length);
	pb.CopyTo(v, 4);
	await s.WriteAsync(v);
	await s.FlushAsync();
}

static async Task<byte[]?> ReadAsync(Stream s)
{
	var pbLen = new byte[4];
	if(!await FillAsync(s, pbLen)) return null;
	int n = BinaryPrimitives.ReadInt32LittleEndian(pbLen);
	if(n < 0 || n > 1024 * 1024) throw new InvalidDataException("a message of " + n + " bytes");
	var pb = new byte[n];
	return await FillAsync(s, pb) ? pb : null;
}

static async Task<bool> FillAsync(Stream s, byte[] pb)
{
	for(int i = 0; i < pb.Length;)
	{
		int n = await s.ReadAsync(pb.AsMemory(i));
		if(n == 0) return false;
		i += n;
	}
	return true;
}

// The program a process runs, and its package if it has one
static (string Path, string? Package) Identity(int nPid)
{
	const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
	IntPtr h = Native.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, nPid);
	if(h == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
	try
	{
		var sbPath = new StringBuilder(1024);
		uint nPath = (uint)sbPath.Capacity;
		string strPath = Native.QueryFullProcessImageName(h, 0, sbPath, ref nPath) ? sbPath.ToString() : "(unknown path)";
		uint nName = 0;
		// 122: the buffer is too small, so there is a name; 15700: no package
		if(Native.GetPackageFullName(h, ref nName, null) != 122) return (strPath, null);
		var sbName = new StringBuilder((int)nName);
		return (strPath, Native.GetPackageFullName(h, ref nName, sbName) == 0 ? sbName.ToString() : null);
	}
	finally { Native.CloseHandle(h); }
}

internal static class Native
{
	[DllImport("kernel32.dll", SetLastError = true)]
	public static extern IntPtr OpenProcess(uint dwAccess, bool bInherit, int nPid);
	[DllImport("kernel32.dll")]
	public static extern bool CloseHandle(IntPtr h);
	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	public static extern bool QueryFullProcessImageName(IntPtr h, uint dwFlags, StringBuilder sb, ref uint n);
	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	public static extern int GetPackageFullName(IntPtr h, ref uint n, StringBuilder? sb);
}
