using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KeePassLib;
using KeePassLib.Security;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

public enum TotpAlgorithm { Sha1, Sha256, Sha512 }

/// <summary>How to make an entry's one-time codes. Holds the secret, so
/// keep it only as long as needed and call <see cref="Clear" />.</summary>
public sealed class TotpSettings
{
	public byte[] Secret = Array.Empty<byte>();
	public int Digits = 6;
	public int Period = 30;
	public TotpAlgorithm Algorithm = TotpAlgorithm.Sha1;
	public bool Steam; // Steam Guard: 5 letters and digits

	public void Clear() => CryptographicOperations.ZeroMemory(Secret);
}

/// <summary>
/// Time-based one-time codes (RFC 6238). Reads the ways KeePass apps store
/// them: KeePassXC's and most mobile apps' "otp" field holding an otpauth://
/// link, KeePass 2's own TimeOtp-* fields, and KeePassXC's older
/// "TOTP Seed" / "TOTP Settings". Writes both "otp" and TimeOtp-*, so both
/// families of apps show the code.
/// </summary>
public static class Totp
{
	public const string OtpField = "otp";
	private const string TimeOtpPrefix = "TimeOtp-";
	private const string SecretField = TimeOtpPrefix + "Secret";
	private const string SecretHexField = SecretField + "-Hex";
	private const string SecretBase32Field = SecretField + "-Base32";
	private const string SecretBase64Field = SecretField + "-Base64";
	private const string LengthField = TimeOtpPrefix + "Length";
	private const string PeriodField = TimeOtpPrefix + "Period";
	private const string AlgorithmField = TimeOtpPrefix + "Algorithm";
	private const string LegacySeedField = "TOTP Seed";
	private const string LegacySettingsField = "TOTP Settings";

	private const string SteamAlphabet = "23456789BCDFGHJKMNPQRTVWXY";
	private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

	/// <summary>Fields this class looks after. They aren't shown as custom
	/// fields: the one-time code row stands for them.</summary>
	public static bool IsTotpField(string strKey) =>
		strKey == OtpField || strKey == LegacySeedField || strKey == LegacySettingsField ||
		strKey.StartsWith(TimeOtpPrefix, StringComparison.Ordinal);

	public static bool HasTotp(PwEntry? pe) => pe != null && pe.Strings.GetKeys().Any(IsTotpField);

	/// <summary>The entry's settings, or null if it has none or they can't
	/// be read.</summary>
	public static TotpSettings? FromEntry(PwEntry? pe)
	{
		if(pe == null) return null;
		try
		{
			string strUri = Read(pe, OtpField);
			TotpSettings? s = strUri.Length > 0 ? Parse(strUri, out _) : null;
			if(s != null) return s;

			s = FromTimeOtp(pe);
			if(s != null) return s;

			string strSeed = Read(pe, LegacySeedField);
			if(strSeed.Length > 0)
			{
				if(strSeed.StartsWith("otpauth:", StringComparison.OrdinalIgnoreCase)) return Parse(strSeed, out _);
				var t = new TotpSettings { Secret = DecodeBase32(strSeed) ?? throw new FormatException() };
				string[] v = Read(pe, LegacySettingsField).Split(';');
				if(v.Length >= 1 && int.TryParse(v[0], out int nPeriod)) t.Period = nPeriod;
				if(v.Length >= 2)
				{
					if(v[1] == "S") t.Steam = true;
					else if(int.TryParse(v[1], out int nDigits)) t.Digits = nDigits;
				}
				return Valid(t);
			}
		}
		catch(Exception) { }
		return null;
	}

	private static TotpSettings? FromTimeOtp(PwEntry pe)
	{
		byte[]? pb = null;
		string str;
		if((str = Read(pe, SecretField)).Length > 0) pb = Encoding.UTF8.GetBytes(str);
		else if((str = Read(pe, SecretHexField)).Length > 0) pb = Convert.FromHexString(str.Replace(" ", string.Empty));
		else if((str = Read(pe, SecretBase32Field)).Length > 0) pb = DecodeBase32(str);
		else if((str = Read(pe, SecretBase64Field)).Length > 0) pb = Convert.FromBase64String(str);
		if(pb == null) return null;

		var s = new TotpSettings { Secret = pb };
		if(int.TryParse(Read(pe, LengthField), out int n) && n > 0) s.Digits = n;
		if(int.TryParse(Read(pe, PeriodField), out n) && n > 0) s.Period = n;
		s.Algorithm = Read(pe, AlgorithmField) switch
		{
			"HMAC-SHA-256" => TotpAlgorithm.Sha256,
			"HMAC-SHA-512" => TotpAlgorithm.Sha512,
			_ => TotpAlgorithm.Sha1
		};
		return Valid(s);
	}

	private static string Read(PwEntry pe, string strKey)
	{
		ProtectedString? ps = pe.Strings.Get(strKey);
		return ps == null ? string.Empty : Secrets.Read(ps).Trim();
	}

	private static TotpSettings? Valid(TotpSettings s)
	{
		if(s.Secret.Length == 0 || s.Digits < (s.Steam ? 5 : 6) || s.Digits > 8 || s.Period < 1 || s.Period > 3600)
		{
			s.Clear();
			return null;
		}
		return s;
	}

	/// <summary>Reads what a site gives when setting up two-factor sign-in:
	/// an otpauth:// link (from a QR code) or the setup key itself.</summary>
	public static TotpSettings? Parse(string strInput, out string? strError)
	{
		strError = null;
		string s = strInput.Trim();
		if(s.Length == 0) { strError = T("Paste the setup key or otpauth:// link."); return null; }

		if(s.StartsWith("key=", StringComparison.OrdinalIgnoreCase)) return ParseKeeOtp(s, out strError);
		if(!s.StartsWith("otpauth:", StringComparison.OrdinalIgnoreCase))
		{
			byte[]? pb = DecodeBase32(s);
			if(pb == null || pb.Length == 0) { strError = T("That isn't a setup key. It should be letters A–Z and digits 2–7."); return null; }
			if(pb.Length < 10) // 80 bits, the shortest sites use; shorter is likely a partial paste
			{
				CryptographicOperations.ZeroMemory(pb);
				strError = T("That key is too short. Setup keys are at least 16 characters long.");
				return null;
			}
			return new TotpSettings { Secret = pb };
		}

		if(!Uri.TryCreate(s, UriKind.Absolute, out Uri? u)) { strError = T("That otpauth:// link can't be read."); return null; }
		if(!u.Host.Equals("totp", StringComparison.OrdinalIgnoreCase))
		{
			strError = u.Host.Equals("hotp", StringComparison.OrdinalIgnoreCase)
				? T("This is a counter-based (HOTP) code. Only time-based codes are supported.")
				: T("That otpauth:// link isn't for a time-based code.");
			return null;
		}

		var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach(string strPart in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int i = strPart.IndexOf('=');
			if(i <= 0) continue;
			d[Uri.UnescapeDataString(strPart[..i])] = Uri.UnescapeDataString(strPart[(i + 1)..].Replace('+', ' '));
		}

		var t = new TotpSettings();
		if(!d.TryGetValue("secret", out string? strSecret) || DecodeBase32(strSecret) is not byte[] pbSecret || pbSecret.Length == 0)
		{
			strError = T("The link has no valid secret.");
			return null;
		}
		t.Secret = pbSecret;
		if(d.TryGetValue("digits", out string? strDigits) && int.TryParse(strDigits, out int nDigits)) t.Digits = nDigits;
		if(d.TryGetValue("period", out string? strPeriod) && int.TryParse(strPeriod, out int nPeriod)) t.Period = nPeriod;
		if(d.TryGetValue("algorithm", out string? strAlg))
		{
			switch(strAlg.Replace("-", string.Empty).ToUpperInvariant())
			{
				case "SHA1": break;
				case "SHA256": t.Algorithm = TotpAlgorithm.Sha256; break;
				case "SHA512": t.Algorithm = TotpAlgorithm.Sha512; break;
				default: t.Clear(); strError = T("The algorithm “{0}” isn't supported.", strAlg); return null;
			}
		}
		// Steam codes are 5 characters, whatever the digits say
		if(d.TryGetValue("encoder", out string? strEnc) && strEnc.Equals("steam", StringComparison.OrdinalIgnoreCase)) { t.Steam = true; t.Digits = 5; }

		if(Valid(t) == null) { strError = T("The link asks for a code length or period that isn't supported."); return null; }
		return t;
	}

	/// <summary>The code for a moment (now if not given).</summary>
	public static string Generate(TotpSettings s, DateTime? odtUtc = null)
	{
		long lUnix = new DateTimeOffset(odtUtc ?? DateTime.UtcNow).ToUnixTimeSeconds();
		byte[] pbCounter = new byte[8];
		System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(pbCounter, lUnix / s.Period);

		byte[] pbHash = s.Algorithm switch
		{
			TotpAlgorithm.Sha256 => HMACSHA256.HashData(s.Secret, pbCounter),
			TotpAlgorithm.Sha512 => HMACSHA512.HashData(s.Secret, pbCounter),
			_ => HMACSHA1.HashData(s.Secret, pbCounter)
		};
		int o = pbHash[^1] & 0xF;
		uint u = (uint)(((pbHash[o] & 0x7F) << 24) | (pbHash[o + 1] << 16) | (pbHash[o + 2] << 8) | pbHash[o + 3]);
		CryptographicOperations.ZeroMemory(pbHash);

		if(s.Steam)
		{
			var sb = new StringBuilder(5);
			for(int i = 0; i < 5; ++i) { sb.Append(SteamAlphabet[(int)(u % (uint)SteamAlphabet.Length)]); u /= (uint)SteamAlphabet.Length; }
			return sb.ToString();
		}
		uint uMod = (uint)Math.Pow(10, s.Digits);
		return (u % uMod).ToString(CultureInfo.InvariantCulture).PadLeft(s.Digits, '0');
	}

	/// <summary>Seconds until the code changes.</summary>
	public static int SecondsLeft(TotpSettings s, DateTime? odtUtc = null)
	{
		long lUnix = new DateTimeOffset(odtUtc ?? DateTime.UtcNow).ToUnixTimeSeconds();
		return s.Period - (int)(lUnix % s.Period);
	}

	/// <summary>"123 456" for reading; copying uses the plain code.</summary>
	public static string Format(string strCode) => strCode.Length switch
	{
		6 => strCode[..3] + " " + strCode[3..],
		8 => strCode[..4] + " " + strCode[4..],
		_ => strCode
	};

	/// <summary>Replaces whatever one-time code fields the entry has.</summary>
	public static void WriteToEntry(PwEntry pe, TotpSettings s, string strIssuer, string strAccount)
	{
		RemoveFromEntry(pe);
		string strSecret = EncodeBase32(s.Secret);

		var sb = new StringBuilder("otpauth://totp/");
		string strLabel = strIssuer.Length > 0 && strAccount.Length > 0 ? strIssuer + ":" + strAccount : strIssuer + strAccount;
		sb.Append(Uri.EscapeDataString(strLabel.Length > 0 ? strLabel : "Lockwren"));
		sb.Append("?secret=").Append(strSecret);
		sb.Append("&period=").Append(s.Period.ToString(CultureInfo.InvariantCulture));
		sb.Append("&digits=").Append(s.Digits.ToString(CultureInfo.InvariantCulture));
		if(s.Algorithm != TotpAlgorithm.Sha1) sb.Append("&algorithm=").Append(s.Algorithm == TotpAlgorithm.Sha256 ? "SHA256" : "SHA512");
		if(strIssuer.Length > 0) sb.Append("&issuer=").Append(Uri.EscapeDataString(strIssuer));
		if(s.Steam) sb.Append("&encoder=steam");
		pe.Strings.Set(OtpField, Secrets.Protect(true, sb.ToString()));

		if(s.Steam) return; // KeePass 2 has no Steam codes
		pe.Strings.Set(SecretBase32Field, Secrets.Protect(true, strSecret));
		if(s.Digits != 6) pe.Strings.Set(LengthField, new ProtectedString(false, s.Digits.ToString(CultureInfo.InvariantCulture)));
		if(s.Period != 30) pe.Strings.Set(PeriodField, new ProtectedString(false, s.Period.ToString(CultureInfo.InvariantCulture)));
		if(s.Algorithm != TotpAlgorithm.Sha1)
			pe.Strings.Set(AlgorithmField, new ProtectedString(false, s.Algorithm == TotpAlgorithm.Sha256 ? "HMAC-SHA-256" : "HMAC-SHA-512"));
	}

	public static void RemoveFromEntry(PwEntry pe)
	{
		foreach(string strKey in pe.Strings.GetKeys().Where(IsTotpField).ToList()) pe.Strings.Remove(strKey);
	}

	/// <summary>KeeOtp's format, in the "otp" field as KeeOtp and KeePassXC's
	/// import write it: key=BASE32&amp;size=6&amp;step=30&amp;otpHashMode=Sha256.</summary>
	private static TotpSettings? ParseKeeOtp(string s, out string? strError)
	{
		strError = T("That KeeOtp setting can't be read.");
		var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach(string strPart in s.Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int i = strPart.IndexOf('=');
			if(i <= 0) return null;
			d[Uri.UnescapeDataString(strPart[..i])] = Uri.UnescapeDataString(strPart[(i + 1)..]);
		}
		if(d.TryGetValue("type", out string? strType) && !strType.Equals("totp", StringComparison.OrdinalIgnoreCase)) return null;
		if(!d.TryGetValue("key", out string? strKey) || DecodeBase32(strKey) is not byte[] pb || pb.Length == 0) return null;
		var t = new TotpSettings { Secret = pb };
		if(d.TryGetValue("size", out string? strSize) && int.TryParse(strSize, out int nDigits)) t.Digits = nDigits;
		if(d.TryGetValue("step", out string? strStep) && int.TryParse(strStep, out int nPeriod)) t.Period = nPeriod;
		if(d.TryGetValue("otpHashMode", out string? strMode))
		{
			switch(strMode.ToUpperInvariant())
			{
				case "SHA1": break;
				case "SHA256": t.Algorithm = TotpAlgorithm.Sha256; break;
				case "SHA512": t.Algorithm = TotpAlgorithm.Sha512; break;
				default: t.Clear(); return null;
			}
		}
		if(Valid(t) == null) return null;
		strError = null;
		return t;
	}

	/// <summary>RFC 4648 Base32; spaces, dashes and case are ignored, and
	/// padding is allowed at the end only. Null if it isn't Base32.</summary>
	public static byte[]? DecodeBase32(string str)
	{
		var l = new List<byte>(str.Length * 5 / 8);
		int nBuffer = 0, nBits = 0;
		bool bPadding = false;
		foreach(char ch in str)
		{
			if(ch == ' ' || ch == '-') continue;
			if(ch == '=') { bPadding = true; continue; }
			if(bPadding) return null; // As in "key=SECRET": not a key
			int v = Base32Alphabet.IndexOf(char.ToUpperInvariant(ch));
			if(v < 0) return null;
			nBuffer = (nBuffer << 5) | v;
			nBits += 5;
			if(nBits >= 8)
			{
				nBits -= 8;
				l.Add((byte)(nBuffer >> nBits));
				nBuffer &= (1 << nBits) - 1;
			}
		}
		return l.ToArray();
	}

	public static string EncodeBase32(byte[] pb)
	{
		var sb = new StringBuilder((pb.Length * 8 + 4) / 5);
		int nBuffer = 0, nBits = 0;
		foreach(byte b in pb)
		{
			nBuffer = (nBuffer << 8) | b;
			nBits += 8;
			while(nBits >= 5)
			{
				nBits -= 5;
				sb.Append(Base32Alphabet[(nBuffer >> nBits) & 31]);
			}
			nBuffer &= (1 << nBits) - 1;
		}
		if(nBits > 0) sb.Append(Base32Alphabet[(nBuffer << (5 - nBits)) & 31]);
		return sb.ToString();
	}
}
