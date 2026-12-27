using System.Text.Json;

namespace Lockwren.Services;

/// <summary>Small per-user settings file; never holds secrets.</summary>
public sealed class AppSettings
{
	public string? LastDatabasePath { get; set; }
	public string? LastKeyFilePath { get; set; }

	/// <summary>Most recently opened first.</summary>
	public List<string> RecentDatabases { get; set; } = new List<string>();

	/// <summary>For each database (by its path), the others that were open
	/// beside it, shown locked in its sidebar the next time it's unlocked.</summary>
	public Dictionary<string, List<string>> OpenBeside { get; set; } = new();

	/// <summary>For each database, the names of those its AutoOpen group
	/// opens, for its unlock screen ("Also opens: …"). Only names: the
	/// paths and passwords stay in the database.</summary>
	public Dictionary<string, List<string>> AlsoOpens { get; set; } = new();

	/// <summary>AutoOpen entries allowed to reach another computer (a
	/// \server\share path): SHA-256 of the database's path and the entry's.</summary>
	public List<string> AllowedNetworkAutoOpen { get; set; } = new();

	/// <summary>Where a login saved from the browser goes, with several
	/// databases open: by site ("" for any site), the database's path.</summary>
	public Dictionary<string, string> BrowserSaveTo { get; set; } = new();
	public int AutoLockMinutes { get; set; } = 5;

	/// <summary>Lock when Windows is locked or the computer goes to sleep.</summary>
	public bool LockWithSystem { get; set; } = true;

	/// <summary>Offer to strengthen databases with weak key settings.</summary>
	public bool WarnWeakKeySettings { get; set; } = true;

	/// <summary>Shortcut that auto-types the entry matching the window in
	/// front, from any program (Windows). Empty switches it off.</summary>
	public string AutoTypeHotkey { get; set; } = "Ctrl+Alt+A";

	/// <summary>Answer the KeePassXC-Browser extension, so browsers can fill
	/// in logins. Off until switched on (Database › Browser integration).</summary>
	public bool BrowserIntegration { get; set; }

	/// <summary>What was registered for each browser before Lockwren
	/// (KeePassXC), to put back when browser integration is switched off.</summary>
	public Dictionary<string, string> BrowserReplaced { get; set; } = new();

	/// <summary>Unusual auto-type sequences accepted on this computer, as
	/// hashes of entry and sequence (see AutoTypeTrust).</summary>
	public List<string> TrustedAutoTypeSequences { get; set; } = new();

	/// <summary>Leave the windows out of screenshots, recordings and screen
	/// sharing (Windows). On unless switched off in Settings.</summary>
	public bool ProtectFromCapture { get; set; } = true;

	/// <summary>Unlock with Windows Hello or Touch ID once the master password
	/// has opened a database (see QuickUnlock). Off until switched on in Settings.</summary>
	public bool QuickUnlock { get; set; }

	/// <summary>Show the logos the user imported (see BrandLogos). Icons kept
	/// in a database are shown either way.</summary>
	public bool ShowLogos { get; set; } = true;

	/// <summary>Show a plain icon for an entry that has nothing better but
	/// fits one (see GenericIcons).</summary>
	public bool ShowGenericIcons { get; set; } = true;

	/// <summary>Write the file a moment after each change.</summary>
	public bool AutoSave { get; set; } = true;

	/// <summary>System (follow the OS), Light or Dark.</summary>
	public string Theme { get; set; } = "System";

	/// <summary>A code from Lang.Languages, or empty to follow the system.</summary>
	public string Language { get; set; } = string.Empty;

	/// <summary>The size of text in percent (see TextSize.Choices), or 0 to
	/// follow the system's text size.</summary>
	public int TextSize { get; set; }

	private static readonly string g_strDefaultPath = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Lockwren", "settings.json");

	/// <summary>Where builds before the Lockwren rename kept their settings.
	/// Read once if there is no Lockwren file yet; the next save writes the new one.</summary>
	private static readonly string g_strLegacyPath = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"KeePassAvalonia", "settings.json");

	/// <summary>Set by the tests, so they leave the user's settings alone.</summary>
	internal static string FilePath { get; set; } = g_strDefaultPath;

	public static AppSettings Load()
	{
		string strPath = FilePath;
		try
		{
			if(!File.Exists(strPath) && (strPath == g_strDefaultPath) && File.Exists(g_strLegacyPath))
				strPath = g_strLegacyPath;
			if(File.Exists(strPath))
			{
				AppSettings s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(strPath)) ?? new AppSettings();
				// "null" in the file mustn't become a crash later
				s.RecentDatabases ??= new List<string>();
				s.RecentDatabases.RemoveAll(x => string.IsNullOrEmpty(x));
				s.BrowserReplaced ??= new Dictionary<string, string>();
				s.OpenBeside ??= new();
				s.AlsoOpens ??= new();
				s.AllowedNetworkAutoOpen ??= new();
				s.BrowserSaveTo ??= new();
				s.TrustedAutoTypeSequences ??= new List<string>();
				s.AutoTypeHotkey ??= string.Empty;
				s.Theme ??= "System";
				s.Language ??= string.Empty;
				s.AutoLockMinutes = Math.Clamp(s.AutoLockMinutes, 0, 24 * 60);
				return s;
			}
		}
		catch(Exception)
		{
			// Corrupt or unreadable: start fresh, but keep the file to look at
			// (it holds what browser integration replaced, to put back)
			try { if(strPath == FilePath) File.Copy(strPath, strPath + ".bad", true); } catch(Exception) { }
		}
		return new AppSettings();
	}

	/// <param name="bMakeLast">The one the next start opens with; not so
	/// for a database opened beside another, which goes second.</param>
	public void AddRecent(string strPath, bool bMakeLast = true)
	{
		RecentDatabases.RemoveAll(s => string.Equals(s, strPath, StringComparison.OrdinalIgnoreCase));
		RecentDatabases.Insert(bMakeLast || RecentDatabases.Count == 0 ? 0 : 1, strPath);
		if(RecentDatabases.Count > 6) RecentDatabases.RemoveRange(6, RecentDatabases.Count - 6);
		if(bMakeLast) LastDatabasePath = strPath;
	}

	public void Save()
	{
		string strTemp = FilePath + ".tmp";
		try
		{
			// Write beside it, then swap: a crash mid-write mustn't leave half a file
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			File.WriteAllText(strTemp, JsonSerializer.Serialize(this,
				new JsonSerializerOptions { WriteIndented = true }));
			File.Move(strTemp, FilePath, true);
		}
		catch(Exception) // Settings are a convenience only
		{
			try { File.Delete(strTemp); } catch(Exception) { }
		}
	}
}
