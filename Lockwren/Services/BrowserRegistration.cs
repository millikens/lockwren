using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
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

	/// <summary>Where the manifests and the copy of the proxy go. The Store
	/// build's are in its package's own folder, named by the path every
	/// program sees (see StoreBuild).</summary>
	private static string ManifestFolder => FolderForTests ??
		(StoreBuild && g_packageFolder.Value is string strPackage
			? Path.Combine(strPackage, "LocalCache", "Lockwren", "browser")
			: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lockwren", "browser"));

	/// <summary>For tests: the registry keys go under this key, and the files
	/// into this folder, so a test leaves the real ones alone.</summary>
	internal static string KeyPrefix { get; set; } = string.Empty;
	internal static string? FolderForTests { get; set; }

	private static string Key(Target t) => KeyPrefix + t.WinKey;

	/// <summary>The Microsoft Store's build. Windows keeps what a Store app
	/// itself writes to the registry and to AppData in a copy only the app
	/// sees, and its package asks for no way around that
	/// (installer/windows/msix). Browsers would never find a registration
	/// made that way, so this build registers differently:
	/// - The browsers' keys are read and written by reg.exe, started from
	///   here. Windows runs a program that a packaged app starts as an
	///   ordinary program, outside the package, so reg.exe sees the registry
	///   the browsers see.
	/// - The manifests and the copy of the proxy are in the package's own
	///   folder in the profile, named by its full path, which is the same
	///   for every program. Windows deletes them with the app.</summary>
	internal static bool StoreBuild { get; set; } =
#if LOCKWREN_STORE
		true;
#else
		false;
#endif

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
		if(!File.Exists(ShippedProxy)) return T("lockwren-proxy is missing from Lockwren's folder.");
		try
		{
			g_strProxyCopy = CopyProxy();
			if(OperatingSystem.IsWindows())
			{
				Directory.CreateDirectory(ManifestFolder);
				Target[] vTargets = g_vTargets.Where(t => t.WinKey.Length > 0).ToArray();
				string?[] vOld = KeyValues(vTargets.Select(Key).ToArray());
				var lSet = new List<(string Key, string Value)>();
				for(int i = 0; i < vTargets.Length; ++i)
				{
					Target t = vTargets[i];
					string strFile = Path.Combine(ManifestFolder, $"{HostName}_{t.Id}.json");
					File.WriteAllText(strFile, Manifest(t.Firefox));
					string? strOld = vOld[i];
					if(!string.IsNullOrEmpty(strOld) && !IsOurs(strOld) && !s.BrowserReplaced.ContainsKey(t.Id))
						s.BrowserReplaced[t.Id] = strOld;
					// The Store build starts a program for each key it writes,
					// so it leaves one that's right as it is
					if(!StoreBuild || strOld != strFile) lSet.Add((Key(t), strFile));
				}
				SetKeyValues(lSet);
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
				Target[] vTargets = g_vTargets.Where(t => t.WinKey.Length > 0).ToArray();
				string?[] vNow = KeyValues(vTargets.Select(Key).ToArray());
				var lSet = new List<(string Key, string Value)>();
				var lDelete = new List<string>();
				for(int i = 0; i < vTargets.Length; ++i)
				{
					// Ours is told by its manifest, so before the manifests go
					if(vNow[i] is not string strNow || !IsOurs(strNow)) continue;
					if(s.BrowserReplaced.TryGetValue(vTargets[i].Id, out string? strOld)) lSet.Add((Key(vTargets[i]), strOld));
					else lDelete.Add(Key(vTargets[i]));
				}
				SetKeyValues(lSet);
				DeleteKeys(lDelete);
				foreach(Target t in vTargets)
				{
					string strFile = Path.Combine(ManifestFolder, $"{HostName}_{t.Id}.json");
					if(File.Exists(strFile)) File.Delete(strFile);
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
		RemoveProxyCopies();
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
				return KeyValues(g_vTargets.Where(t => t.WinKey.Length > 0).Select(Key).ToArray())
					.Any(str => !string.IsNullOrEmpty(str) && !IsOurs(str));
			return g_vTargets.Select(t => Path.Combine(Home, OperatingSystem.IsMacOS() ? t.MacDir : t.LinuxDir, HostName + ".json"))
				.Concat(FlatpakBrowsersHere().Select(FlatpakManifest))
				.Any(f => File.Exists(f) && !IsOurs(f));
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
	}

	/// <summary>A manifest file that starts lockwren-proxy.</summary>
	private static bool IsOurs(string strManifest)
	{
		try
		{
			if(!File.Exists(strManifest)) return false;
			string? strPath = (JsonNode.Parse(File.ReadAllText(strManifest)) as JsonObject)?["path"]?.GetValue<string>();
			return strPath != null && Path.GetFileNameWithoutExtension(strPath).Equals("lockwren-proxy", StringComparison.OrdinalIgnoreCase);
		}
		catch(Exception ex) when(ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { return false; }
	}

	// ---- The browsers' registry keys ----
	// What each key names is its default value: the path of a manifest.

	/// <summary>What each key names now; null for a key that isn't there.</summary>
	[SupportedOSPlatform("windows")]
	internal static string?[] KeyValues(string[] vKeys)
	{
		if(!StoreBuild)
			return vKeys.Select(strKey =>
			{
				using RegistryKey? k = Registry.CurrentUser.OpenSubKey(strKey);
				return k?.GetValue(null) as string;
			}).ToArray();

		// reg.exe writes each key to a file: what it prints instead is in the
		// system's language, and loses letters its code page doesn't have.
		// A key that isn't there is an error to reg.exe, and so is a file it
		// couldn't write. So of each key it gave no good file for, reg.exe is
		// asked whether it is there, and one that is there is tried once more
		var vValues = new string?[vKeys.Length];
		int[] vFailed = Export(vKeys, Enumerable.Range(0, vKeys.Length).ToArray(), vValues, out _);
		if(vFailed.Length == 0) return vValues;
		(int Code, string Said)[] vThere = Reg(vFailed.Select(i => new[] { "query", @"HKCU\" + vKeys[i] }).ToArray());
		int[] vAgain = vFailed.Where((_, j) => vThere[j].Code == 0).ToArray();
		if(vAgain.Length > 0 && Export(vKeys, vAgain, vValues, out string strSaid).Length > 0)
			throw new IOException(strSaid.Length > 0 ? strSaid : "reg.exe");
		return vValues;
	}

	/// <summary>Has reg.exe write each of these keys to a file, and reads the
	/// key's value from it. Returns the keys it gave no good file for, and
	/// what it said of the first.</summary>
	private static int[] Export(string[] vKeys, int[] vWhich, string?[] vValues, out string strSaid)
	{
		// Where this build and reg.exe see the same folder. Each reg.exe has
		// a folder of its own, for its file and as its TEMP. reg.exe writes
		// a key to a file in TEMP first, under a name it takes from the
		// clock, so two that start together can take the same file there:
		// one then fails, or gives an empty file, or the other's key
		string strBase = Path.Combine(g_packageFolder.Value is string strPackage ? Path.Combine(strPackage, "TempState") : Path.GetTempPath(),
			"lockwren-key-" + Guid.NewGuid().ToString("N"));
		string[] vDirs = vWhich.Select(i => $"{strBase}-{i}").ToArray();
		string[] vFiles = vDirs.Select(strDir => Path.Combine(strDir, "key.reg")).ToArray();
		var lFailed = new List<int>();
		strSaid = string.Empty;
		try
		{
			foreach(string strDir in vDirs) Directory.CreateDirectory(strDir);
			(int Code, string Said)[] v = Reg(vWhich.Select((i, j) => new[] { "export", @"HKCU\" + vKeys[i], vFiles[j], "/y" }).ToArray(), vDirs);
			for(int j = 0; j < vWhich.Length; ++j)
			{
				if(v[j].Code == 0 && Exported(vFiles[j], vKeys[vWhich[j]], out string? strValue)) vValues[vWhich[j]] = strValue;
				else
				{
					if(lFailed.Count == 0) strSaid = v[j].Said;
					lFailed.Add(vWhich[j]);
				}
			}
		}
		finally
		{
			foreach(string strDir in vDirs)
			{
				try { if(Directory.Exists(strDir)) Directory.Delete(strDir, true); }
				catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
			}
		}
		return lFailed.ToArray();
	}

	private static bool Exported(string strFile, string strKey, out string? strValue)
	{
		strValue = null;
		try { return File.Exists(strFile) && ReadExported(File.ReadAllText(strFile), strKey, out strValue); }
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return false; }
	}

	[SupportedOSPlatform("windows")]
	private static void SetKeyValues(IReadOnlyList<(string Key, string Value)> l)
	{
		if(StoreBuild)
		{
			RegOrThrow(l.Select(x => new[] { "add", @"HKCU\" + x.Key, "/ve", "/t", "REG_SZ", "/d", x.Value, "/f" }).ToArray());
			return;
		}
		foreach((string strKey, string strValue) in l)
		{
			using RegistryKey k = Registry.CurrentUser.CreateSubKey(strKey);
			k.SetValue(null, strValue);
		}
	}

	[SupportedOSPlatform("windows")]
	private static void DeleteKeys(IReadOnlyList<string> l)
	{
		if(StoreBuild)
		{
			RegOrThrow(l.Select(strKey => new[] { "delete", @"HKCU\" + strKey, "/f" }).ToArray());
			return;
		}
		foreach(string strKey in l) Registry.CurrentUser.DeleteSubKeyTree(strKey, false);
	}

	/// <summary>Reads the text of a file that reg.exe exported a key to.
	/// False if it isn't that key's file, whole: then nothing in it counts.
	/// The value is the key's default value, or null if it has none or it
	/// isn't text. Keys below the key follow it in the file, and are left
	/// out.</summary>
	internal static bool ReadExported(string strExported, string strKey, out string? strValue)
	{
		strValue = null;
		// reg.exe ends each key, and so the file, with an empty line
		if(!strExported.EndsWith("\r\n\r\n", StringComparison.Ordinal)) return false;
		bool bKey = false;
		foreach(string strRaw in strExported.Split('\n'))
		{
			string strLine = strRaw.TrimEnd('\r');
			if(strLine.StartsWith('['))
			{
				if(bKey) break;
				if(!strLine.Equals(@"[HKEY_CURRENT_USER\" + strKey + "]", StringComparison.OrdinalIgnoreCase)) return false;
				bKey = true;
				continue;
			}
			if(!bKey || strLine.Length < 4 || !strLine.StartsWith("@=\"", StringComparison.Ordinal) || !strLine.EndsWith('"')) continue;
			// A backslash or a quotation mark has a backslash before it
			var sb = new StringBuilder();
			for(int i = 3; i < strLine.Length - 1; ++i)
			{
				if(strLine[i] == '\\' && i + 1 < strLine.Length - 1) ++i;
				sb.Append(strLine[i]);
			}
			strValue = sb.ToString();
			break;
		}
		return bKey;
	}

	// ---- The Microsoft Store's build: reg.exe, and the package's folder ----

	private const int RegTimeoutMs = 15000;

	/// <summary>Runs reg.exe once for each set of arguments, all at the same
	/// time, and waits for them. Returns each one's exit code and what it
	/// said went wrong. With folders, each reg.exe has its own as its TEMP.</summary>
	private static (int Code, string Said)[] Reg(IReadOnlyList<string[]> lArgs, IReadOnlyList<string>? lTemp = null)
	{
		var vRun = new Process?[lArgs.Count];
		var vSaid = new StringBuilder[lArgs.Count];
		var vDone = new (int Code, string Said)[lArgs.Count];
		try
		{
			for(int i = 0; i < lArgs.Count; ++i)
			{
				// By its full path, so nothing else called reg is started
				var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"))
				{
					UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
				};
				foreach(string strArg in lArgs[i]) psi.ArgumentList.Add(strArg);
				if(lTemp != null) psi.Environment["TMP"] = psi.Environment["TEMP"] = lTemp[i];
				var p = new Process { StartInfo = psi };
				StringBuilder sb = vSaid[i] = new StringBuilder();
				p.OutputDataReceived += (_, _) => { };
				p.ErrorDataReceived += (_, e) => { if(e.Data != null) { lock(sb) sb.AppendLine(e.Data); } };
				vRun[i] = p;
				try { p.Start(); }
				catch(System.ComponentModel.Win32Exception ex) { throw new IOException("reg.exe: " + ex.Message, ex); }
				p.BeginOutputReadLine();
				p.BeginErrorReadLine();
			}
			for(int i = 0; i < lArgs.Count; ++i)
			{
				Process p = vRun[i]!;
				if(!p.WaitForExit(RegTimeoutMs))
				{
					try { p.Kill(); }
					catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
					throw new IOException("reg.exe");
				}
				p.WaitForExit(); // Until all it said has arrived
				lock(vSaid[i]) vDone[i] = (p.ExitCode, vSaid[i].ToString().Trim());
				// reg.exe ends with 0 when it did what it was asked and 1 when it
				// didn't; anything else means it never got that far
				if(vDone[i].Code is not (0 or 1)) throw new IOException($"reg.exe (0x{vDone[i].Code:X8})");
			}
		}
		finally
		{
			foreach(Process? p in vRun) p?.Dispose();
		}
		return vDone;
	}

	private static void RegOrThrow(IReadOnlyList<string[]> lArgs)
	{
		if(lArgs.Count == 0) return;
		foreach((int nCode, string strSaid) in Reg(lArgs))
		{
			if(nCode != 0) throw new IOException(strSaid.Length > 0 ? strSaid : "reg.exe (" + nCode + ")");
		}
	}

	/// <summary>The package's own folder in the user's profile, or null when
	/// Lockwren isn't running from a package (the installer's build, the
	/// tests, or the Store build started from where it was built).</summary>
	private static readonly Lazy<string?> g_packageFolder = new(() =>
	{
		if(!OperatingSystem.IsWindows()) return null;
		try
		{
			uint n = 0;
			// 122 is ERROR_INSUFFICIENT_BUFFER, with the length needed; a
			// program outside a package gets APPMODEL_ERROR_NO_PACKAGE
			if(GetCurrentPackageFamilyName(ref n, null) != 122 || n == 0) return null;
			var v = new char[n];
			if(GetCurrentPackageFamilyName(ref n, v) != 0) return null;
			string strFamily = new string(v).TrimEnd('\0');
			if(strFamily.Length == 0) return null;
			return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", strFamily);
		}
		catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
	});

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetCurrentPackageFamilyName(ref uint nLength, [Out] char[]? vName);
}
