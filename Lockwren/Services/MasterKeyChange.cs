using System.Security.Cryptography;
using System.Text;
using KeePassLib.Keys;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>Checks and builds a new master key, the same way the unlock
/// screen builds one: a password, a key file, or both.</summary>
public static class MasterKeyChange
{
	// A key given back by Windows Hello or Touch ID holds the same parts under
	// types of its own (see QuickUnlock): they're checked the same way

	private static IUserKey? PasswordPart(CompositeKey key) => key.UserKeys.FirstOrDefault(k => k is KcpPassword or KeptPassword);
	private static IUserKey? KeyFilePart(CompositeKey key) => key.UserKeys.FirstOrDefault(k => k is KcpKeyFile or KeptKeyFile);

	public static bool HasPassword(CompositeKey key) => PasswordPart(key) != null;

	public static bool HasKeyFile(CompositeKey key) => KeyFilePart(key) != null;

	/// <summary>The key file the key uses, if any.</summary>
	public static string? KeyFilePath(CompositeKey key) => KeyFilePart(key) switch
	{
		KcpKeyFile kf => kf.Path,
		KeptKeyFile kf => kf.Path,
		_ => null
	};

	/// <summary>True if the typed password is the key's current one. A key
	/// with no password has nothing to check.</summary>
	public static bool IsCurrentPassword(CompositeKey key, string strPassword)
	{
		if(PasswordPart(key) is not IUserKey kpOld) return true;
		KcpPassword kpNew = MakePassword(strPassword);
		return kpOld.KeyData.Equals(kpNew.KeyData, false);
	}

	/// <summary>True if the file is the key file in this key (or the key has
	/// none to compare with).</summary>
	public static bool IsCurrentKeyFile(CompositeKey key, string? strKeyFile)
	{
		if(KeyFilePart(key) is not IUserKey kfOld) return true;
		if(strKeyFile == null) return false;
		try { return kfOld.KeyData.Equals(new KcpKeyFile(strKeyFile).KeyData, false); }
		catch(Exception) { return false; } // Not a key file at all
	}

	private static int g_nWrong;

	/// <summary>Like IsCurrentPassword, but a wrong password is answered only
	/// after a wait that doubles with each wrong try (up to half a minute):
	/// this is a quick comparison, not the file's slow key derivation, so
	/// guesses would otherwise cost nothing.</summary>
	public static async Task<bool> CheckCurrentPasswordAsync(CompositeKey key, string strPassword)
	{
		if(IsCurrentPassword(key, strPassword)) { g_nWrong = 0; return true; }
		++g_nWrong;
		if(g_nWrong > 2) await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(g_nWrong - 3, 5))));
		return false;
	}

	/// <summary>Builds the new key, or returns what's wrong (key is then null).
	/// A weak password is allowed here; the caller asks about it.</summary>
	public static string? Build(CompositeKey keyCurrent, string strCurrent, string strNew, string strConfirm,
		string? strKeyFile, out CompositeKey? key)
	{
		key = null;
		if(HasPassword(keyCurrent) && !IsCurrentPassword(keyCurrent, strCurrent))
			return strCurrent.Length == 0 ? T("Enter your current master password.") : T("The current master password is wrong.");
		if(strNew.Length == 0 && strKeyFile == null) return T("Enter a new master password, or use a key file.");
		if(strNew != strConfirm) return T("The two new passwords don't match.");

		var k = new CompositeKey();
		if(strNew.Length > 0) k.AddUserKey(MakePassword(strNew));
		if(strKeyFile != null)
		{
			try { k.AddUserKey(new KcpKeyFile(strKeyFile)); }
			catch(Exception ex) { return T("Couldn't read the key file: {0}", ex.Message); }
		}
		if(k.EqualsValue(keyCurrent)) return T("That's the master key you have now. Choose a new password or key file.");

		key = k;
		return null;
	}

	/// <summary>Keeps the hashed key, not the password, as the unlock screen does.</summary>
	private static KcpPassword MakePassword(string str)
	{
		byte[] pb = Encoding.UTF8.GetBytes(str);
		try { return new KcpPassword(pb, false); }
		finally { CryptographicOperations.ZeroMemory(pb); }
	}

	/// <summary>Writes a new random key file (KeePass's .keyx format). Never
	/// over another file: that could be the key another database needs, and
	/// overwriting it would lock that database for good. Written beside it
	/// first and moved into place whole, then read back.</summary>
	public static void CreateKeyFile(string strPath)
	{
		strPath = Path.GetFullPath(strPath);
		if(File.Exists(strPath) || Directory.Exists(strPath))
			throw new IOException(T("A file with that name is already there. Key files are never replaced, in case a database needs it. Choose a new name."));
		string strTmp = Path.Combine(Path.GetDirectoryName(strPath)!, "." + Path.GetFileName(strPath) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
		try
		{
			// Linux and macOS: the owner's alone, rather than the default
			// mode that lets every user of the computer read it
			if(!OperatingSystem.IsWindows())
				using(new FileStream(strTmp, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write,
					UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite })) { }
			KcpKeyFile.Create(strTmp, null);
			_ = new KcpKeyFile(strTmp, true); // Reads back as a key
			File.Move(strTmp, strPath, false); // Fails if something appeared there meanwhile
		}
		finally
		{
			try { if(File.Exists(strTmp)) File.Delete(strTmp); }
			catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
		}
	}
}
