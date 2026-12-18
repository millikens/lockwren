using System.Security.Cryptography;
using System.Text;
using KeePassLib.Keys;

namespace Lockwren.Services;

/// <summary>Checks and builds a new master key, the same way the unlock
/// screen builds one: a password, a key file, or both.</summary>
public static class MasterKeyChange
{
	public static bool HasPassword(CompositeKey key) => key.ContainsType(typeof(KcpPassword));

	/// <summary>The key file the key uses, if any.</summary>
	public static string? KeyFilePath(CompositeKey key) => (key.GetUserKey(typeof(KcpKeyFile)) as KcpKeyFile)?.Path;

	/// <summary>True if the typed password is the key's current one. A key
	/// with no password has nothing to check.</summary>
	public static bool IsCurrentPassword(CompositeKey key, string strPassword)
	{
		if(key.GetUserKey(typeof(KcpPassword)) is not KcpPassword kpOld) return true;
		KcpPassword kpNew = MakePassword(strPassword);
		return kpOld.KeyData.Equals(kpNew.KeyData, false);
	}

	/// <summary>Builds the new key, or returns what's wrong (key is then null).
	/// A weak password is allowed here; the caller asks about it.</summary>
	public static string? Build(CompositeKey keyCurrent, string strCurrent, string strNew, string strConfirm,
		string? strKeyFile, out CompositeKey? key)
	{
		key = null;
		if(HasPassword(keyCurrent) && !IsCurrentPassword(keyCurrent, strCurrent))
			return strCurrent.Length == 0 ? "Enter your current master password." : "The current master password is wrong.";
		if(strNew.Length == 0 && strKeyFile == null) return "Enter a new master password, or use a key file.";
		if(strNew != strConfirm) return "The two new passwords don't match.";

		var k = new CompositeKey();
		if(strNew.Length > 0) k.AddUserKey(MakePassword(strNew));
		if(strKeyFile != null)
		{
			try { k.AddUserKey(new KcpKeyFile(strKeyFile)); }
			catch(Exception ex) { return "Couldn't read the key file: " + ex.Message; }
		}
		if(k.EqualsValue(keyCurrent)) return "That's the master key you have now. Choose a new password or key file.";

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

	/// <summary>Writes a new random key file (KeePass's .keyx format).</summary>
	public static void CreateKeyFile(string strPath) => KcpKeyFile.Create(strPath, null);
}
