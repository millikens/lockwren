using System.Security.Cryptography;
using System.Text;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Security;

namespace Lockwren.Services;

/// <summary>A database an AutoOpen entry opens: where, with what key file,
/// and whether it waits to be clicked.</summary>
public sealed record AutoOpenTarget(PwEntry Entry, string Path, string? KeyFile, bool OnNetwork, bool WaitForClick);

/// <summary>Databases opened by entries in another one's AutoOpen group, as
/// KeePassXC does (issue #29): the entry's URL is the file, its password the
/// master password and its user name the key file. Unlike KeePassXC, only a
/// database the user unlocked themselves is followed, never one opened this
/// way, so there are no chains and no loops.</summary>
public static class AutoOpen
{
	public const string GroupName = "AutoOpen";

	/// <summary>Entry custom data: "click" leaves the database locked in the
	/// sidebar until it's clicked. KeePassXC doesn't know it, and opens it.</summary>
	public const string ModeKey = "Lockwren.AutoOpen", WaitForClickValue = "click";

	public static PwGroup? FindGroup(PwDatabase pd) =>
		pd.RootGroup.Groups.FirstOrDefault(g => g.Name == GroupName);

	/// <summary>The databases pd's AutoOpen group opens on this computer.
	/// Reads only the entries: no file is touched.</summary>
	public static List<AutoOpenTarget> Find(PwDatabase pd, string strDbPath, string strDevice)
	{
		var l = new List<AutoOpenTarget>();
		PwGroup? pg = FindGroup(pd);
		if(pg == null) return l;
		foreach(PwEntry pe in pg.Entries)
		{
			if(pe.Expires && pe.ExpiryTime <= DateTime.UtcNow) continue;
			string strUrl = pe.Strings.ReadSafe(PwDefs.UrlField).Trim();
			string strUser = pe.Strings.ReadSafe(PwDefs.UserNameField).Trim();
			if(strUrl.Length == 0 || (strUser.Length == 0 && pe.Strings.GetSafe(PwDefs.PasswordField).IsEmpty)) continue;
			if(!AppliesTo(pe.Strings.ReadSafe("IfDevice"), strDevice)) continue;
			string? strPath = ResolvePath(strUrl, strDbPath);
			if(strPath == null) continue;
			string? strKeyFile = strUser.Length > 0 ? ResolvePath(strUser, strDbPath) : null;
			l.Add(new AutoOpenTarget(pe, strPath, strKeyFile, IsOnNetwork(strPath) || (strKeyFile != null && IsOnNetwork(strKeyFile)),
				pe.CustomData.Get(ModeKey) == WaitForClickValue));
		}
		return l;
	}

	/// <summary>KeePassXC's IfDevice: names, separated by commas, of the
	/// computers to open it on; "!name" never on that one. Empty: everywhere.</summary>
	public static bool AppliesTo(string strIfDevice, string strDevice)
	{
		if(string.IsNullOrWhiteSpace(strIfDevice)) return true;
		bool b = false;
		foreach(string strRaw in strIfDevice.Split(','))
		{
			string s = strRaw.Trim();
			if(s.StartsWith('!'))
			{
				if(string.Equals(s[1..].Trim(), strDevice, StringComparison.OrdinalIgnoreCase)) return false;
				b = true; // Listed only computers it's not for: every other one
			}
			else if(string.Equals(s, strDevice, StringComparison.OrdinalIgnoreCase)) b = true;
		}
		return b;
	}

	/// <summary>The file a URL or key file path names: "kdbx://" and
	/// "file://" taken off, {DB_DIR} filled in, and a relative path taken
	/// from the folder of the database holding the entry. Null: not a file
	/// (a web address, say). Works on the text only.</summary>
	public static string? ResolvePath(string strUrl, string strDbPath)
	{
		string strDir = Path.GetDirectoryName(Path.GetFullPath(strDbPath)) ?? string.Empty;
		string s = strUrl.Trim();
		if(s.StartsWith("kdbx://", StringComparison.OrdinalIgnoreCase)) s = s[7..];
		s = s.Replace("{DB_DIR}", strDir, StringComparison.OrdinalIgnoreCase);
		if(s.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
		{
			if(!Uri.TryCreate(s, UriKind.Absolute, out Uri? u) || !u.IsFile) return null;
			s = u.LocalPath;
		}
		else if(s.Contains("://")) return null;
		if(s.Length == 0) return null;
		try { return Path.GetFullPath(Path.IsPathRooted(s) ? s : Path.Combine(strDir, s)); }
		catch(Exception) { return null; }
	}

	/// <summary>On another computer: opening it would make Windows sign in
	/// there, sending a scrambled form of the user's Windows password.</summary>
	public static bool IsOnNetwork(string strPath) =>
		strPath.StartsWith(@"\\", StringComparison.Ordinal) && !strPath.StartsWith(@"\\?\", StringComparison.Ordinal) &&
			!strPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
		strPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) || strPath.StartsWith(@"\\.\UNC\", StringComparison.OrdinalIgnoreCase) ||
		strPath.StartsWith("//", StringComparison.Ordinal);

	/// <summary>The computer a network path is on, for the question.</summary>
	public static string Server(string strPath)
	{
		string s = strPath.Replace('/', '\\').TrimStart('\\');
		if(s.StartsWith(@"?\UNC\", StringComparison.OrdinalIgnoreCase) || s.StartsWith(@".\UNC\", StringComparison.OrdinalIgnoreCase)) s = s[6..];
		int i = s.IndexOf('\\');
		return i < 0 ? s : s[..i];
	}

	/// <summary>Kept in the settings once the user agreed to open a network
	/// path from this database: a hash, so the settings don't list them.</summary>
	public static string ConsentId(string strDbPath, AutoOpenTarget t)
	{
		string s = Path.GetFullPath(strDbPath).ToLowerInvariant() + "\n" + t.Path.ToLowerInvariant() + "\n" + (t.KeyFile ?? string.Empty).ToLowerInvariant();
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
	}

	/// <summary>The key the entry holds. Reads the key file, if any.</summary>
	public static CompositeKey KeyOf(AutoOpenTarget t)
	{
		var key = new CompositeKey();
		ProtectedString ps = t.Entry.Strings.GetSafe(PwDefs.PasswordField);
		if(!ps.IsEmpty || t.KeyFile == null)
		{
			byte[] pb = ps.ReadUtf8();
			try { key.AddUserKey(new KcpPassword(pb, false)); }
			finally { CryptographicOperations.ZeroMemory(pb); }
		}
		if(t.KeyFile != null) key.AddUserKey(new KcpKeyFile(t.KeyFile));
		return key;
	}

	/// <summary>How an entry names a file: relative to the database holding
	/// it where they share a drive, as KeePassXC reads it; otherwise in full.</summary>
	public static string Relative(string strPath, string strDbPath)
	{
		string strDir = Path.GetDirectoryName(Path.GetFullPath(strDbPath)) ?? string.Empty;
		string strFull = Path.GetFullPath(strPath);
		if(IsOnNetwork(strFull) || !string.Equals(Path.GetPathRoot(strFull), Path.GetPathRoot(strDir), StringComparison.OrdinalIgnoreCase))
			return strFull;
		return Path.GetRelativePath(strDir, strFull).Replace('\\', '/');
	}

	/// <summary>Adds an entry to pd's AutoOpen group (made if missing) that
	/// opens strPath with this password and key file.</summary>
	public static PwEntry Add(PwDatabase pd, string strDbPath, string strName, string strPath, ProtectedString psPassword, string? strKeyFile)
	{
		PwGroup? pg = FindGroup(pd);
		if(pg == null)
		{
			pg = new PwGroup(true, true, GroupName, PwIcon.FolderOpen);
			pd.RootGroup.AddGroup(pg, true);
		}
		var pe = new PwEntry(true, true);
		pe.Strings.Set(PwDefs.TitleField, new ProtectedString(pd.MemoryProtection.ProtectTitle, strName));
		pe.Strings.Set(PwDefs.UrlField, new ProtectedString(pd.MemoryProtection.ProtectUrl, Relative(strPath, strDbPath)));
		pe.Strings.Set(PwDefs.PasswordField, psPassword.WithProtection(true));
		if(strKeyFile != null)
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(pd.MemoryProtection.ProtectUserName, Relative(strKeyFile, strDbPath)));
		pg.AddEntry(pe, true);
		return pe;
	}
}
