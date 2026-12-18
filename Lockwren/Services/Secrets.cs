using System.Security.Cryptography;
using System.Text;
using KeePassLib;
using KeePassLib.Cryptography;
using KeePassLib.Security;

namespace Lockwren.Services;

/// <summary>
/// Reads and writes protected fields without undoing their protection.
/// ProtectedString.ReadString keeps the plain text and drops the encrypted
/// copy, and strings built from a string are never encrypted, so neither is
/// used for passwords here.
/// </summary>
internal static class Secrets
{
	// Only comparable within this run; useless for guessing passwords without it
	private static readonly byte[] g_pbCompareKey = RandomNumberGenerator.GetBytes(32);

	public static string ReadPassword(PwEntry? pe)
	{
		if(pe == null) return string.Empty;
		char[] v = pe.Strings.GetSafe(PwDefs.PasswordField).ReadChars();
		try { return new string(v); }
		finally { Array.Clear(v); }
	}

	/// <summary>Reads any field without dropping its encrypted copy.</summary>
	public static string Read(ProtectedString ps)
	{
		char[] v = ps.ReadChars();
		try { return new string(v); }
		finally { Array.Clear(v); }
	}

	public static uint EstimateBits(PwEntry? pe)
	{
		if(pe == null) return 0;
		byte[] pb = pe.Strings.GetSafe(PwDefs.PasswordField).ReadUtf8();
		try { return pb.Length == 0 ? 0 : QualityEstimation.EstimatePasswordBits(pb); }
		finally { CryptographicOperations.ZeroMemory(pb); }
	}

	/// <summary>Equal for equal passwords, to find reused ones.</summary>
	public static string CompareTag(byte[] pbPassword) =>
		Convert.ToBase64String(HMACSHA256.HashData(g_pbCompareKey, pbPassword));

	public static ProtectedString Protect(bool bProtect, string str)
	{
		if(!bProtect) return new ProtectedString(false, str);
		byte[] pb = Encoding.UTF8.GetBytes(str);
		try { return new ProtectedString(true, pb); }
		finally { CryptographicOperations.ZeroMemory(pb); }
	}
}
