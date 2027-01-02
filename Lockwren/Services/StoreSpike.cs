#if LOCKWREN_STORE
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Lockwren.Services;

/// <summary>
/// AN EXPERIMENT, NOT TO SHIP: take this file out, and its two callers,
/// before anything from this branch is released.
///
/// The Build workflow asks whether the Store build can work with browsers
/// while its package asks only for full trust. Some of the answers need the
/// packaged Lockwren itself to do something, and this is where it does it.
/// Nothing happens unless the file store-spike.txt is beside the settings,
/// holding the path of a file to write what happened to.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class StoreSpike
{
	private static readonly object g_lock = new();
	private static string? g_strLog;
	private static bool g_bRead;

	private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

	// The workflow's browser step loads a test extension of its own in Chrome
	// and Edge (installer/windows/store-browser-spike.ps1). This is its ID,
	// allowed beside KeePassXC-Browser's in the manifests written here.
	private const string TestOrigin = "chrome-extension://kkdnlghajngndlnbafffekodhniedebe/";

	private static string ChromeManifest(string strPath)
	{
		JsonNode o = JsonNode.Parse(BrowserRegistration.Manifest(false, strPath))!;
		o["allowed_origins"]!.AsArray().Add((JsonNode)TestOrigin);
		return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
	}

	/// <summary>The file to report to, or null when the experiment isn't asked for.</summary>
	private static string? LogFile
	{
		get
		{
			lock(g_lock)
			{
				if(g_bRead) return g_strLog;
				g_bRead = true;
				try
				{
					string strTrigger = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "store-spike.txt");
					if(File.Exists(strTrigger)) g_strLog = File.ReadAllText(strTrigger).Trim();
				}
				catch(Exception) { }
				return string.IsNullOrEmpty(g_strLog) ? g_strLog = null : g_strLog;
			}
		}
	}

	/// <summary>One line of the report: name=value.</summary>
	public static void Log(string strName, string? strValue)
	{
		if(LogFile is not string strFile) return;
		lock(g_lock)
		{
			try { File.AppendAllText(strFile, strName + "=" + (strValue ?? string.Empty).ReplaceLineEndings(" ") + Environment.NewLine); }
			catch(Exception) { }
		}
	}

	private static void Try(string strName, Func<string?> f)
	{
		try { Log(strName, f()); }
		catch(Exception ex) { Log(strName, "FAILED " + ex.GetType().Name + ": " + ex.Message); }
	}

	/// <summary>Called once as Lockwren starts.</summary>
	public static void Run()
	{
		if(LogFile == null) return;
		Log("process", Environment.ProcessPath);
		string strFamily = string.Empty;
		Try("package-family", () => strFamily = PackageFamilyName() ?? string.Empty);
		Try("settings-file-seen", () => AppSettings.FilePath + " exists=" + File.Exists(AppSettings.FilePath));
		Try("settings-browser-integration", () => AppSettings.Load().BrowserIntegration.ToString());

		// The proxy's alias (AppxManifest.xml), as seen from inside the package
		string strAlias = Path.Combine(Local, "Microsoft", "WindowsApps", "lockwren-proxy.exe");
		Try("alias-seen", () => strAlias + " exists=" + File.Exists(strAlias));

		// A registration made from outside the package, as seen from inside
		Try("chrome-key-seen", () =>
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey(@"Software\Google\Chrome\NativeMessagingHosts\" + BrowserRegistration.HostName);
			return k?.GetValue(null) as string ?? "(none)";
		});

		// Question 3: a manifest written where the installer build writes its
		// own. Windows keeps the write to the package; the workflow looks for
		// the file from outside. It names the alias.
		string strFolder = Path.Combine(Local, "Lockwren", "browser");
		string strManifest = Path.Combine(strFolder, BrowserRegistration.HostName + "_chrome.json");
		Try("manifest-written", () =>
		{
			Directory.CreateDirectory(strFolder);
			File.WriteAllText(strManifest, ChromeManifest(strAlias));
			return strManifest;
		});
		// And Firefox's, for the browser step
		Try("firefox-manifest-written", () =>
		{
			string strFile = Path.Combine(strFolder, BrowserRegistration.HostName + "_firefox.json");
			Directory.CreateDirectory(strFolder);
			File.WriteAllText(strFile, BrowserRegistration.Manifest(true, strAlias));
			return strFile;
		});

		// The same, with a copy of the proxy beside it for the browser to start
		// as an ordinary program. The path the manifest names has to be the
		// one programs outside the package see.
		Try("copy-written", () =>
		{
			if(strFamily.Length == 0) return "skipped: no package";
			string strCopy = Path.Combine(strFolder, "proxy-spike", "lockwren-proxy.exe");
			Directory.CreateDirectory(Path.GetDirectoryName(strCopy)!);
			File.Copy(Path.Combine(AppContext.BaseDirectory, "lockwren-proxy.exe"), strCopy, true);
			string strOutside = Path.Combine(Local, "Packages", strFamily, "LocalCache", "Local", "Lockwren", "browser", "proxy-spike", "lockwren-proxy.exe");
			File.WriteAllText(Path.Combine(strFolder, BrowserRegistration.HostName + "_copy.json"), ChromeManifest(strOutside));
			return strCopy + " named as " + strOutside;
		});

		// And in the package's own data folder, by its real path
		Try("localstate-written", () =>
		{
			if(strFamily.Length == 0) return "skipped: no package";
			string strState = Path.Combine(Local, "Packages", strFamily, "LocalState", "browser");
			Directory.CreateDirectory(strState);
			string strFile = Path.Combine(strState, BrowserRegistration.HostName + "_chrome.json");
			File.WriteAllText(strFile, ChromeManifest(strAlias));
			return strFile;
		});

		// Question 4, for information: where registry writes land. First by
		// Lockwren itself, then by reg.exe started from Lockwren in two ways.
		Try("reg-api", () =>
		{
			using RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\LockwrenSpike\Api");
			k.SetValue(null, "check");
			return "written";
		});
		string strReg = Path.Combine(Environment.SystemDirectory, "reg.exe");
		Try("reg-createprocess", () => Start(new ProcessStartInfo(strReg, @"add HKCU\Software\LockwrenSpike\CreateProcess /ve /d check /f")
			{ UseShellExecute = false, CreateNoWindow = true }));
		Try("reg-shellexecute", () => Start(new ProcessStartInfo(strReg, @"add HKCU\Software\LockwrenSpike\ShellExecute /ve /d check /f")
			{ UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }));
		Log("done", "1");
	}

	private static string Start(ProcessStartInfo psi)
	{
		using Process? p = Process.Start(psi);
		if(p == null) return "not started";
		return p.WaitForExit(15000) ? "exit code " + p.ExitCode : "still running after 15 s";
	}

	private static string? PackageFamilyName()
	{
		uint n = 0;
		int r = GetCurrentPackageFamilyName(ref n, null);
		if(r != 122) return null; // ERROR_INSUFFICIENT_BUFFER; 15700 means no package
		var sb = new StringBuilder((int)n);
		return GetCurrentPackageFamilyName(ref n, sb) == 0 ? sb.ToString() : null;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetCurrentPackageFamilyName(ref uint packageFamilyNameLength, StringBuilder? packageFamilyName);
}
#endif
