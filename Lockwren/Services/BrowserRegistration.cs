using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// Tells browsers to start lockwren-proxy for the KeePassXC-Browser
/// extension (a native messaging host). The extension only knows KeePassXC's
/// host name, so Lockwren registers under it; whatever was registered before
/// (KeePassXC) is kept and put back when this is switched off.
/// </summary>
internal static class BrowserRegistration
{
	public const string HostName = "org.keepassxc.keepassxc_browser";

	private static readonly string[] g_vChromeOrigins =
	{
		"chrome-extension://pdffhmdngciaglkoonimfcmckehcpafo/", // Chrome Web Store
		"chrome-extension://oboonakemofpalcgghocfoadofidjkkk/"  // Edge Add-ons
	};
	private const string FirefoxId = "keepassxc-browser@keepassxc.org";

	/// <summary>One place a browser looks: a registry key on Windows, a
	/// folder elsewhere. Brave and Vivaldi read Chrome's.</summary>
	private sealed record Target(string Id, string Names, bool Firefox, string WinKey, string LinuxDir, string MacDir);

	private static readonly Target[] g_vTargets =
	{
		new("chrome", "Chrome, Brave, Vivaldi", false, @"Software\Google\Chrome\NativeMessagingHosts\" + HostName,
			".config/google-chrome/NativeMessagingHosts", "Library/Application Support/Google/Chrome/NativeMessagingHosts"),
		new("edge", "Edge", false, @"Software\Microsoft\Edge\NativeMessagingHosts\" + HostName,
			".config/microsoft-edge/NativeMessagingHosts", "Library/Application Support/Microsoft Edge/NativeMessagingHosts"),
		new("chromium", "Chromium", false, @"Software\Chromium\NativeMessagingHosts\" + HostName,
			".config/chromium/NativeMessagingHosts", "Library/Application Support/Chromium/NativeMessagingHosts"),
		new("firefox", "Firefox", true, @"Software\Mozilla\NativeMessagingHosts\" + HostName,
			".mozilla/native-messaging-hosts", "Library/Application Support/Mozilla/NativeMessagingHosts"),
		// Brave and Vivaldi have folders of their own outside Windows
		new("brave", "Brave", false, string.Empty,
			".config/BraveSoftware/Brave-Browser/NativeMessagingHosts", "Library/Application Support/BraveSoftware/Brave-Browser/NativeMessagingHosts"),
		new("vivaldi", "Vivaldi", false, string.Empty,
			".config/vivaldi/NativeMessagingHosts", "Library/Application Support/Vivaldi/NativeMessagingHosts"),
	};

	/// <summary>Browsers installed as a Flatpak, by their Flatpak ID: each has
	/// its own folder under ~/.var/app, and can't start a program outside its
	/// sandbox. Lockwren puts a manifest there that starts a small script, which
	/// asks Flatpak to start the proxy outside (flatpak-spawn --host). That only
	/// works once the user lets the browser do so (see the guide), since it
	/// lets the browser start any program.</summary>
	internal sealed record FlatpakBrowser(string AppId, string Name, bool Firefox, string Dir);

	internal static readonly FlatpakBrowser[] FlatpakBrowsers =
	{
		new("org.mozilla.firefox", "Firefox", true, ".mozilla/native-messaging-hosts"),
		new("com.google.Chrome", "Chrome", false, "config/google-chrome/NativeMessagingHosts"),
		new("org.chromium.Chromium", "Chromium", false, "config/chromium/NativeMessagingHosts"),
		new("com.microsoft.Edge", "Edge", false, "config/microsoft-edge/NativeMessagingHosts"),
		new("com.brave.Browser", "Brave", false, "config/BraveSoftware/Brave-Browser/NativeMessagingHosts"),
		new("com.vivaldi.Vivaldi", "Vivaldi", false, "config/vivaldi/NativeMessagingHosts"),
	};

	private static string FlatpakHome(FlatpakBrowser b) => Path.Combine(Home, ".var", "app", b.AppId);
	private static string FlatpakManifest(FlatpakBrowser b) => Path.Combine(FlatpakHome(b), b.Dir, HostName + ".json");
	private static string FlatpakScript(FlatpakBrowser b) => Path.Combine(FlatpakHome(b), "data", "lockwren", "lockwren-proxy.sh");

	/// <summary>The Flatpak browsers on this computer.</summary>
	public static IEnumerable<FlatpakBrowser> FlatpakBrowsersHere() =>
		OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? Array.Empty<FlatpakBrowser>() : FlatpakBrowsers.Where(b => Directory.Exists(FlatpakHome(b)));

	/// <summary>Whether to register for a browser: it's there. Ubuntu's
	/// Firefox is a Snap, which starts the proxy through a desktop portal
	/// that reads ~/.mozilla, even though its profile is under ~/snap.</summary>
	private static bool BrowserHere(Target t, string strDir) =>
		Directory.Exists(Path.GetDirectoryName(strDir)) ||
		(t.Firefox && OperatingSystem.IsLinux() && Directory.Exists(Path.Combine(Home, "snap", "firefox")));

	private static string ProxyExe => OperatingSystem.IsWindows() ? "lockwren-proxy.exe" : "lockwren-proxy";

	/// <summary>The proxy as shipped, beside Lockwren.</summary>
	private static string ShippedProxy => Path.Combine(AppContext.BaseDirectory, ProxyExe);

	/// <summary>The files the proxy needs to run when it uses an installed .NET
	/// (a development build). Installers ship it as one self-contained file,
	/// without its runtimeconfig.json, so then only the program is copied.</summary>
	private static readonly string[] g_vProxyFiles = { "lockwren-proxy.dll", "lockwren-proxy.runtimeconfig.json", "lockwren-proxy.deps.json" };

	// The copy browsers start; set by Enable
	private static string? g_strProxyCopy;

	/// <summary>What the browsers are told to start: Lockwren's own copy of the
	/// proxy in the user's profile, so the browsers don't run a program from
	/// wherever Lockwren happens to be (a download folder, a USB stick).</summary>
	public static string ProxyPath => g_strProxyCopy ?? ShippedProxy;

	private static string ManifestFolder => FolderForTests ?? Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lockwren", "browser");

	/// <summary>For tests: the registry keys go under this key, and the files
	/// into this folder, so a test leaves the real ones alone.</summary>
	internal static string KeyPrefix { get; set; } = string.Empty;
	internal static string? FolderForTests { get; set; }

	private static string Key(Target t) => KeyPrefix + t.WinKey;

	/// <summary>The Microsoft Store's build. Windows keeps what a Store app
	/// writes to AppData and the registry to itself, except for the browsers'
	/// four keys, which its package asks for (installer/windows/msix). So this
	/// build writes those keys and no files: the manifests and the proxy they
	/// name are the ones in its package, which only Windows can change.</summary>
	internal static bool StoreBuild { get; set; } =
#if LOCKWREN_STORE
		true;
#else
		false;
#endif

	/// <summary>Whether browsers can be connected here. Before Windows 11 a
	/// package can't ask for single keys.</summary>
	public static bool IsSupported => !StoreBuild || Environment.OSVersion.Version.Build >= 22000;

	internal static string NotSupported => T("The Microsoft Store version of Lockwren needs Windows 11 to work with browsers.");

	/// <summary>For tests: the package's folder.</summary>
	internal static string? PackageForTests { get; set; }

	/// <summary>The manifest a browser on Windows is pointed to.</summary>
	private static string WinManifest(Target t) => StoreBuild
		? Path.Combine(PackageForTests ?? AppContext.BaseDirectory, $"{HostName}_{(t.Firefox ? "firefox" : "chrome")}.json")
		: Path.Combine(ManifestFolder, $"{HostName}_{t.Id}.json");

	private static string Home => HomeForTests ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

	/// <summary>For tests: the home folder browsers' folders are looked for in.</summary>
	internal static string? HomeForTests { get; set; }

	internal static string Manifest(bool bFirefox, string? strPath = null)
	{
		var o = new JsonObject
		{
			["name"] = HostName,
			["description"] = "Lockwren, answering for KeePassXC (browser integration)",
			["path"] = strPath ?? ProxyPath,
			["type"] = "stdio"
		};
		if(bFirefox) o["allowed_extensions"] = new JsonArray(FirefoxId);
		else o["allowed_origins"] = new JsonArray(g_vChromeOrigins.Select(s => (JsonNode)s).ToArray());
		return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
	}

	/// <summary>Registers Lockwren for every browser, keeping what was there.
	/// Run at each start while on, so a moved Lockwren is found. Returns
	/// null, or what went wrong.</summary>
	public static string? Enable(AppSettings s)
	{
		if(!IsSupported) return NotSupported;
		if(!File.Exists(ShippedProxy)) return T("lockwren-proxy is missing from Lockwren's folder.");
		try
		{
			if(!StoreBuild) g_strProxyCopy = CopyProxy();
			if(OperatingSystem.IsWindows())
			{
				if(!StoreBuild) Directory.CreateDirectory(ManifestFolder);
				foreach(Target t in g_vTargets.Where(t => t.WinKey.Length > 0))
				{
					string strFile = WinManifest(t);
					if(!StoreBuild) File.WriteAllText(strFile, Manifest(t.Firefox));
					else if(!File.Exists(strFile)) throw new FileNotFoundException(null, strFile);
					using RegistryKey k = Registry.CurrentUser.CreateSubKey(Key(t));
					string? strOld = k.GetValue(null) as string;
					if(!string.IsNullOrEmpty(strOld) && !IsOurs(strOld) && !s.BrowserReplaced.ContainsKey(t.Id))
						s.BrowserReplaced[t.Id] = strOld;
					k.SetValue(null, strFile);
				}
			}
			else
			{
				foreach(Target t in g_vTargets)
				{
					string strDir = Path.Combine(Home, OperatingSystem.IsMacOS() ? t.MacDir : t.LinuxDir);
					// Only for browsers that are there
					if(!BrowserHere(t, strDir)) continue;
					WriteManifest(Path.Combine(strDir, HostName + ".json"), Manifest(t.Firefox));
				}
				foreach(FlatpakBrowser b in FlatpakBrowsersHere())
				{
					string strScript = FlatpakScript(b);
					Directory.CreateDirectory(Path.GetDirectoryName(strScript)!);
					// The proxy's path, quoted for the shell
					File.WriteAllText(strScript, "#!/bin/sh\n# Written by Lockwren: starts its browser proxy outside this browser's sandbox\n" +
						"exec flatpak-spawn --host '" + ProxyPath.Replace("'", "'\\''") + "' \"$@\"\n");
					if(!OperatingSystem.IsWindows()) File.SetUnixFileMode(strScript, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
					WriteManifest(FlatpakManifest(b), Manifest(b.Firefox, strScript));
				}
			}
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			return T("Couldn't register with the browsers: {0}", ex.Message);
		}
		return null;
	}

	/// <summary>Puts a manifest in place, keeping one from another app beside it.</summary>
	private static void WriteManifest(string strFile, string strJson)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(strFile)!);
		if(File.Exists(strFile) && !IsOurs(strFile) && !File.Exists(strFile + ".before-lockwren"))
			File.Move(strFile, strFile + ".before-lockwren");
		File.WriteAllText(strFile, strJson);
	}

	private static void RemoveManifest(string strFile)
	{
		if(!File.Exists(strFile) || !IsOurs(strFile)) return;
		File.Delete(strFile);
		if(File.Exists(strFile + ".before-lockwren")) File.Move(strFile + ".before-lockwren", strFile);
	}

	/// <summary>Copies the proxy into the profile, in a folder named after its
	/// contents: a browser still running an older copy doesn't stop a newer
	/// one going in, and older copies are cleared once nothing runs them.</summary>
	private static string CopyProxy()
	{
		bool bSingleFile = !File.Exists(Path.Combine(AppContext.BaseDirectory, "lockwren-proxy.runtimeconfig.json"));
		string[] vFiles = bSingleFile ? new[] { ProxyExe } : g_vProxyFiles.Prepend(ProxyExe).ToArray();
		using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
		foreach(string f in vFiles)
		{
			string strSrc = Path.Combine(AppContext.BaseDirectory, f);
			if(!File.Exists(strSrc)) throw new IOException(T("lockwren-proxy is incomplete in Lockwren's folder: {0} is missing.", f));
			sha.AppendData(System.Text.Encoding.UTF8.GetBytes(f));
			sha.AppendData(File.ReadAllBytes(strSrc));
		}
		string strName = "proxy-" + Convert.ToHexString(sha.GetHashAndReset())[..16].ToLowerInvariant();
		string strDir = Path.Combine(ManifestFolder, strName);
		string strExe = Path.Combine(strDir, ProxyExe);
		if(!File.Exists(strExe))
		{
			// Put together beside it, then moved into place whole
			string strTmp = strDir + ".tmp-" + Environment.ProcessId;
			if(Directory.Exists(strTmp)) Directory.Delete(strTmp, true);
			Directory.CreateDirectory(strTmp);
			foreach(string f in vFiles) File.Copy(Path.Combine(AppContext.BaseDirectory, f), Path.Combine(strTmp, f));
			if(!OperatingSystem.IsWindows())
				File.SetUnixFileMode(Path.Combine(strTmp, ProxyExe), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			if(Directory.Exists(strDir)) Directory.Delete(strDir, true); // Incomplete from before
			Directory.Move(strTmp, strDir);
		}
		foreach(string strOld in Directory.GetDirectories(ManifestFolder, "proxy-*"))
		{
			if(string.Equals(strOld, strDir, StringComparison.OrdinalIgnoreCase)) continue;
			try { Directory.Delete(strOld, true); }
			catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { } // Still running; next time
		}
		return strExe;
	}

	/// <summary>Takes Lockwren out and puts back what it replaced.</summary>
	public static void Disable(AppSettings s)
	{
		try
		{
			if(OperatingSystem.IsWindows())
			{
				foreach(Target t in g_vTargets.Where(t => t.WinKey.Length > 0))
				{
					using(RegistryKey? k = Registry.CurrentUser.OpenSubKey(Key(t), true))
					{
						if(k != null && k.GetValue(null) is string strNow && IsOurs(strNow))
						{
							if(s.BrowserReplaced.TryGetValue(t.Id, out string? strOld)) k.SetValue(null, strOld);
							else { k.Close(); Registry.CurrentUser.DeleteSubKeyTree(Key(t), false); }
						}
					}
					if(!StoreBuild) File.Delete(WinManifest(t));
				}
			}
			else
			{
				foreach(Target t in g_vTargets)
				{
					RemoveManifest(Path.Combine(Home, OperatingSystem.IsMacOS() ? t.MacDir : t.LinuxDir, HostName + ".json"));
				}
				foreach(FlatpakBrowser b in FlatpakBrowsersHere())
				{
					RemoveManifest(FlatpakManifest(b));
					string strScript = FlatpakScript(b);
					if(File.Exists(strScript)) File.Delete(strScript);
					string strDir = Path.GetDirectoryName(strScript)!;
					if(Directory.Exists(strDir) && !Directory.EnumerateFileSystemEntries(strDir).Any()) Directory.Delete(strDir);
				}
			}
			s.BrowserReplaced.Clear();
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
		// The Store's build makes none; any there are the installer build's
		if(!StoreBuild) RemoveProxyCopies();
	}

	/// <summary>Deletes the copies of the proxy, and Lockwren's folders in
	/// the profile once they're empty. A copy a browser is still running
	/// stays; the next Enable or Disable clears it.</summary>
	private static void RemoveProxyCopies()
	{
		try
		{
			if(!Directory.Exists(ManifestFolder)) return;
			foreach(string strDir in Directory.GetDirectories(ManifestFolder, "proxy-*"))
			{
				try { Directory.Delete(strDir, true); }
				catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { } // Still running
			}
			if(Directory.EnumerateFileSystemEntries(ManifestFolder).Any()) return;
			Directory.Delete(ManifestFolder);
			string? strParent = Path.GetDirectoryName(ManifestFolder);
			if(strParent != null && !Directory.EnumerateFileSystemEntries(strParent).Any()) Directory.Delete(strParent);
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
	}

	/// <summary>For the Windows uninstaller (Lockwren.exe --unregister-browsers):
	/// takes Lockwren out of the browsers, putting back what it replaced, and
	/// deletes its files in the profile. Settings are left as they are, so a
	/// reinstall carries on as before.</summary>
	public static void Unregister() => Disable(AppSettings.Load());

	/// <summary>Whether another app (KeePassXC) is registered now, for a
	/// warning before switching on.</summary>
	public static bool OtherAppRegistered()
	{
		try
		{
			if(OperatingSystem.IsWindows())
			{
				foreach(Target t in g_vTargets.Where(t => t.WinKey.Length > 0))
				{
					using RegistryKey? k = Registry.CurrentUser.OpenSubKey(Key(t));
					if(k?.GetValue(null) is string str && str.Length > 0 && !IsOurs(str)) return true;
				}
				return false;
			}
			return g_vTargets.Select(t => Path.Combine(Home, OperatingSystem.IsMacOS() ? t.MacDir : t.LinuxDir, HostName + ".json"))
				.Concat(FlatpakBrowsersHere().Select(FlatpakManifest))
				.Any(f => File.Exists(f) && !IsOurs(f));
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
	}

	/// <summary>A manifest file that starts lockwren-proxy.</summary>
	private static bool IsOurs(string strManifest)
	{
		// The Store package's folder is new with each version and goes when it's
		// uninstalled, so what's registered may not be there any more
		if(strManifest.Contains(@"\WindowsApps\Lockwren.LockwrenPasswordManager_", StringComparison.OrdinalIgnoreCase)) return true;
		try
		{
			if(!File.Exists(strManifest)) return false;
			string? strPath = (JsonNode.Parse(File.ReadAllText(strManifest)) as JsonObject)?["path"]?.GetValue<string>();
			return strPath != null && Path.GetFileNameWithoutExtension(strPath).Equals("lockwren-proxy", StringComparison.OrdinalIgnoreCase);
		}
		catch(Exception ex) when(ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { return false; }
	}
}
