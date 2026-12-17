using System.Text.Json;

namespace KeePassAvalonia.Services;

/// <summary>Small per-user settings file; never holds secrets.</summary>
public sealed class AppSettings
{
	public string? LastDatabasePath { get; set; }
	public string? LastKeyFilePath { get; set; }
	public int AutoLockMinutes { get; set; } = 5;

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
