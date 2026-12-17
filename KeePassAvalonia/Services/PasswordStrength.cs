using KeePassLib.Cryptography;

namespace KeePassAvalonia.Services;

public enum StrengthLevel { None, VeryWeak, Weak, Fair, Strong, VeryStrong }

public static class PasswordStrength
{
	/// <summary>Below this many bits a password is listed as weak.</summary>
	public const uint WeakBelowBits = 60;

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
		StrengthLevel.None => "No password",
		StrengthLevel.VeryWeak => "Very weak · could be guessed in seconds",
		StrengthLevel.Weak => "Weak · could be guessed in days",
		StrengthLevel.Fair => "Fair · would take years to guess",
		StrengthLevel.Strong => "Strong · would take centuries to guess",
		_ => "Very strong · would take centuries to guess"
	};

	public static string ShortLabel(uint uBits) => Level(uBits) switch
	{
		StrengthLevel.None => "No password",
		StrengthLevel.VeryWeak => "Very weak",
		StrengthLevel.Weak => "Weak",
		StrengthLevel.Fair => "Fair",
		StrengthLevel.Strong => "Strong",
		_ => "Very strong"
	};

	/// <summary>0..1 for the strength bar.</summary>
	public static double Fraction(uint uBits) => Math.Min(uBits, 128u) / 128.0;
}
