using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;

namespace Lockwren.Droid;

/// <summary>
/// Databases that one unlock opens together: the entries in the first one's
/// AutoOpen group, as on the desktop and in KeePassXC. Those name a file by
/// its path, and a phone has none; so here an entry means the file of that
/// name the user has opened on this phone before. Nothing else is opened.
/// </summary>
internal static class OpensWith
{
	internal sealed record Target(PwEntry Entry, VaultInfo File, bool WaitForClick);

	private const string DeviceField = "IfDevice"; // KeePassXC's

	/// <summary>The name at the end of a path of any system.</summary>
	internal static string FileName(string strUrl)
	{
		string s = strUrl.Trim();
		if(s.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) s = Uri.UnescapeDataString(s);
		return s[(s.LastIndexOfAny(['/', '\\', '}']) + 1)..]; // "{DB_DIR}team.kdbx" too
	}

	private static VaultInfo? FileOf(string strUrl, VaultInfo home, IEnumerable<VaultInfo> files)
	{
		string strName = FileName(strUrl);
		if(strName.Length == 0) return null;
		// Two files of one name: it can't be known which
		return files.Where(f => string.Equals(f.Name, strName, StringComparison.OrdinalIgnoreCase)).Take(2).ToList() is [VaultInfo f] && f != home ? f : null;
	}

	/// <param name="strDevice">This phone's name, from DeviceName, for entries that are only for some devices.</param>
	public static List<Target> Find(OpenVault home, IEnumerable<VaultInfo> files, string strDevice)
	{
		var l = new List<Target>();
		if(AutoOpen.FindGroup(home.Database) is not PwGroup pg) return l;
		List<VaultInfo> all = files.ToList();
		foreach(PwEntry pe in pg.Entries)
		{
			if(pe.Expires && pe.ExpiryTime <= DateTime.UtcNow) continue;
			if(!AutoOpen.AppliesTo(pe.Strings.ReadSafe(DeviceField), strDevice)) continue;
			if(FileOf(pe.Strings.ReadSafe(PwDefs.UrlField), home.Info, all) is not VaultInfo f || l.Any(t => t.File == f)) continue;
			if(pe.Strings.GetSafe(PwDefs.PasswordField).IsEmpty && f.KeyUri == null) continue;
			l.Add(new Target(pe, f, pe.CustomData.Get(AutoOpen.ModeKey) == AutoOpen.WaitForClickValue));
		}
		return l;
	}

	/// <summary>Whether an entry could mean this file and no other.</summary>
	public static bool CanAdd(OpenVault home, VaultInfo f, IEnumerable<VaultInfo> files) => FileOf(f.Name, home.Info, files.Contains(f) ? files : files.Append(f)) == f;

	/// <summary>Makes f open with home from now on, on this phone only: a
	/// computer would look for it beside home's file, where it needn't be.</summary>
	public static void Add(OpenVault home, VaultInfo f, string strName, string strPassword, string strDevice)
	{
		PwGroup? pg = AutoOpen.FindGroup(home.Database);
		if(pg == null) home.Database.RootGroup.AddGroup(pg = new PwGroup(true, true, AutoOpen.GroupName, PwIcon.FolderOpen), true);
		var pe = new PwEntry(true, true);
		home.Set(pe, PwDefs.TitleField, strName);
		home.Set(pe, PwDefs.UrlField, f.Name);
		pe.Strings.Set(PwDefs.PasswordField, Secrets.Protect(true, strPassword));
		if(f.KeyName != null) home.Set(pe, PwDefs.UserNameField, f.KeyName);
		pe.Strings.Set(DeviceField, new ProtectedString(false, strDevice));
		pg.AddEntry(pe, true);
	}

	/// <summary>The phone's name as an entry can hold it: a comma would make it two.</summary>
	public static string DeviceName(string str) => str.Replace(',', ' ').Trim().TrimStart('!').Trim() is { Length: > 0 } s ? s : "Android";
}
