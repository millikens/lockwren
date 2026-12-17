using System.Text.Json;

namespace KeePassAvalonia.Services;

/// <summary>Small per-user settings file; never holds secrets.</summary>
public sealed class AppSettings
{
	public string? LastDatabasePath { get; set; }
	public string? LastKeyFilePath { get; set; }

	/// <summary>Most recently opened first.</summary>
	public List<string> RecentDatabases { get; set; } = new List<string>();
	public int AutoLockMinutes { get; set; } = 5;

	/// <summary>Write the file a moment after each change.</summary>
	public bool AutoSave { get; set; } = true;

	/// <summary>System (follow the OS), Light or Dark.</summary>
	public string Theme { get; set; } = "System";

	private static string FilePath => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"KeePassAvalonia", "settings.json");

	public static AppSettings Load()
	{
		try
		{
			if(File.Exists(FilePath))
				return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
		}
		catch(Exception) { } // Corrupt or unreadable: start fresh
		return new AppSettings();
	}

	public void AddRecent(string strPath)
	{
		RecentDatabases.RemoveAll(s => string.Equals(s, strPath, StringComparison.OrdinalIgnoreCase));
		RecentDatabases.Insert(0, strPath);
		if(RecentDatabases.Count > 6) RecentDatabases.RemoveRange(6, RecentDatabases.Count - 6);
		LastDatabasePath = strPath;
	}

	public void Save()
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			File.WriteAllText(FilePath, JsonSerializer.Serialize(this,
				new JsonSerializerOptions { WriteIndented = true }));
		}
		catch(Exception) { } // Settings are a convenience only
	}
}
