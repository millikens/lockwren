using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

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

	public static string ProxyPath => Path.Combine(AppContext.BaseDirectory,
		OperatingSystem.IsWindows() ? "lockwren-proxy.exe" : "lockwren-proxy");

	private static string ManifestFolder => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lockwren", "browser");

	private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

	internal static string Manifest(bool bFirefox)
	{
		var o = new JsonObject
		{
			["name"] = HostName,
			["description"] = "Lockwren, answering for KeePassXC (browser integration)",
			["path"] = ProxyPath,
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
		if(!File.Exists(ProxyPath)) return "lockwren-proxy is missing from Lockwren's folder.";
		try
		{
			if(OperatingSystem.IsWindows())
			{
				Directory.CreateDirectory(ManifestFolder);
				foreach(Target t in g_vTargets.Where(t => t.WinKey.Length > 0))
				{
					string strFile = Path.Combine(ManifestFolder, $"{HostName}_{t.Id}.json");
					File.WriteAllText(strFile, Manifest(t.Firefox));
					using RegistryKey k = Registry.CurrentUser.CreateSubKey(t.WinKey);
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
					if(!Directory.Exists(Path.GetDirectoryName(strDir))) continue;
					Directory.CreateDirectory(strDir);
					string strFile = Path.Combine(strDir, HostName + ".json");
					if(File.Exists(strFile) && !IsOurs(strFile) && !File.Exists(strFile + ".before-lockwren"))
						File.Move(strFile, strFile + ".before-lockwren");
					File.WriteAllText(strFile, Manifest(t.Firefox));
				}
			}
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			return "Couldn't register with the browsers: " + ex.Message;
		}
		return null;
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
					using(RegistryKey? k = Registry.CurrentUser.OpenSubKey(t.WinKey, true))
					{
						if(k != null && k.GetValue(null) is string strNow && IsOurs(strNow))
						{
							if(s.BrowserReplaced.TryGetValue(t.Id, out string? strOld)) k.SetValue(null, strOld);
							else { k.Close(); Registry.CurrentUser.DeleteSubKeyTree(t.WinKey, false); }
						}
					}
					File.Delete(Path.Combine(ManifestFolder, $"{HostName}_{t.Id}.json"));
				}
			}
			else
			{
				foreach(Target t in g_vTargets)
				{
					string strFile = Path.Combine(Home, OperatingSystem.IsMacOS() ? t.MacDir : t.LinuxDir, HostName + ".json");
					if(!File.Exists(strFile) || !IsOurs(strFile)) continue;
					File.Delete(strFile);
					if(File.Exists(strFile + ".before-lockwren")) File.Move(strFile + ".before-lockwren", strFile);
				}
			}
			s.BrowserReplaced.Clear();
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
	}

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
					using RegistryKey? k = Registry.CurrentUser.OpenSubKey(t.WinKey);
					if(k?.GetValue(null) is string str && str.Length > 0 && !IsOurs(str)) return true;
				}
				return false;
			}
			return g_vTargets.Select(t => Path.Combine(Home, OperatingSystem.IsMacOS() ? t.MacDir : t.LinuxDir, HostName + ".json"))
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
}
