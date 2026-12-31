using KeePassLib.Cryptography;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

public enum StrengthLevel { None, VeryWeak, Weak, Fair, Strong, VeryStrong }

public static class PasswordStrength
{
	/// <summary>Below this many bits a password is listed as weak.</summary>
	public const uint WeakBelowBits = 60;

	/// <summary>Gives KeePassLib its list of common passwords, as KeePass does at
	/// start. Without it, "password1" and the like are rated far too strong.</summary>
	public static void LoadCommonPasswords()
	{
		using Stream? s = typeof(PasswordStrength).Assembly.GetManifestResourceStream("MostPopularPasswords.txt.gz");
		if(s == null) return;
		using var ms = new MemoryStream();
		s.CopyTo(ms);
		PopularPasswords.Add(ms.ToArray(), true);
	}

	public static uint EstimateBits(string? strPassword)
	{
		if(string.IsNullOrEmpty(strPassword)) return 0;
		char[] v = strPassword.ToCharArray();
		try { return QualityEstimation.EstimatePasswordBits(v); }
		finally { Array.Clear(v); }
	}

	public static StrengthLevel Level(uint uBits) => uBits switch
	{
		0 => StrengthLevel.None,
		< 36 => StrengthLevel.VeryWeak,
		< WeakBelowBits => StrengthLevel.Weak,
		< 80 => StrengthLevel.Fair,
		< 112 => StrengthLevel.Strong,
		_ => StrengthLevel.VeryStrong
	};

	public static string Describe(uint uBits) => Level(uBits) switch
	{
		StrengthLevel.None => T("No password"),
		StrengthLevel.VeryWeak => T("Very weak · could be guessed in seconds"),
		StrengthLevel.Weak => T("Weak · could be guessed in days"),
		StrengthLevel.Fair => T("Fair · would take years to guess"),
		StrengthLevel.Strong => T("Strong · would take centuries to guess"),
		_ => T("Very strong · would take centuries to guess")
	};

	public static string ShortLabel(uint uBits) => Level(uBits) switch
	{
		StrengthLevel.None => T("No password"),
		StrengthLevel.VeryWeak => T("Very weak"),
		StrengthLevel.Weak => T("Weak"),
		StrengthLevel.Fair => T("Fair"),
		StrengthLevel.Strong => T("Strong"),
		_ => T("Very strong")
	};

	/// <summary>0..1 for the strength bar.</summary>
	public static double Fraction(uint uBits) => Math.Min(uBits, 128u) / 128.0;
}
