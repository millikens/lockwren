using System.Security.Cryptography;
using KeePassLib.Cryptography.PasswordGenerator;
using KeePassLib.Security;
using Lockwren.Services;

namespace Lockwren.Droid;

/// <summary>Makes passwords: random ones as on the desktop, or made-up words
/// that are easy to read off a phone and type somewhere else.</summary>
internal static class EasyPassword
{
	// No c, q, w, x or y, which are easily misheard, and no l, which looks like I or 1
	private const string Consonants = "bdfghjkmnprstvz", Vowels = "aeiou";

	/// <summary>Such as "mabide-Tokiru-47-senavo-pikuva": 12 syllables of 75
	/// each, and two digits, about 81 bits in all.</summary>
	public static string Words()
	{
		var v = new string[4];
		for(int i = 0; i < v.Length; ++i)
			v[i] = string.Concat(Enumerable.Range(0, 3).Select(_ => $"{RandomNumberGenerator.GetItems<char>(Consonants, 1)[0]}{RandomNumberGenerator.GetItems<char>(Vowels, 1)[0]}"));
		v[1] = char.ToUpperInvariant(v[1][0]) + v[1][1..];
		return $"{v[0]}-{v[1]}-{RandomNumberGenerator.GetInt32(10, 100)}-{v[2]}-{v[3]}";
	}

	/// <summary>What a random password is made of.</summary>
	public sealed class Options { public int Length = 20; public bool Upper = true, Lower = true, Digits = true, Symbols = true, NoLookAlikes = true; }

	public static string Random(Options? o = null)
	{
		o ??= new Options();
		var cs = new PwCharSet();
		foreach((bool b, string str) in new[] { (o.Upper, PwCharSet.UpperCase), (o.Lower, PwCharSet.LowerCase), (o.Digits, PwCharSet.Digits), (o.Symbols, PwCharSet.Special) }) if(b) cs.Add(str);
		if(cs.Size == 0) cs.Add(PwCharSet.LowerCase);
		var prof = new PwProfile { GeneratorType = PasswordGeneratorType.CharSet, Length = (uint)o.Length, CharSet = cs, ExcludeLookAlike = o.NoLookAlikes };
		if(PwGenerator.Generate(out ProtectedString ps, prof, null, null) != PwgError.Success) throw new InvalidOperationException("No password made.");
		return Secrets.Read(ps);
	}
}
