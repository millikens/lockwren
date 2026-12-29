using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;

namespace Lockwren.Droid;

/// <summary>
/// KeePass's field references: "{REF:P@I:…}" stands for the password (P) of
/// the entry with an ID (I). Any field can be asked for, and looked for by,
/// with KeePass's letters: T title, U username, P password, A address,
/// N notes, I ID and, to look by only, O the user's own fields.
///
/// A reference only reaches an entry that shares a login address (a website or
/// app) with the one doing the referring, or any entry when the referrer has no
/// login address of its own. Without this, an entry that arrives from somewhere
/// untrusted — an imported file, a login saved for another app or site, an entry
/// built from a passkey request — could plant "{REF:P@T:My Bank}" in a field
/// Lockwren later reads to fill, copy or show, and walk off with an unrelated
/// entry's secret (see the security review, LW-A02). Keeping a reference within
/// the referrer's own site or app still lets the feature do what it's for:
/// share one password among the entries of a single service.
/// </summary>
internal static class FieldRefs
{
	private const string Start = "{REF:";
	private const int MostDeep = 8, MostAtAll = 64; // A file could be made to never end

	public static bool Has(string str) => str.Contains(Start, StringComparison.OrdinalIgnoreCase);

	/// <summary>The password is another entry's, and is judged there.</summary>
	public static bool IsPassword(PwEntry pe)
	{
		char[] v = pe.Strings.GetSafe(PwDefs.PasswordField).ReadChars();
		try { return v.AsSpan().Contains(Start, StringComparison.OrdinalIgnoreCase); }
		finally { Array.Clear(v); }
	}

	/// <summary>The text with what it refers to put in. What can't be found, or
	/// is in an entry the referrer isn't allowed to reach, stays as it is.</summary>
	public static string Resolve(PwEntry pe, string str)
	{
		if(!Has(str)) return str;
		int n = MostAtAll;
		return Resolve(Root(pe), str, MostDeep, ref n, Reach(pe));
	}

	/// <summary>The entry a field's text comes from, if it's one reference and
	/// nothing else, and the referrer is allowed to reach it.</summary>
	public static PwEntry? Source(PwEntry pe, string str) =>
		Next(str, 0) is var (i, nEnd, _, cBy, strFind) && i == 0 && nEnd == str.Length ? Find(Root(pe), cBy, strFind, Reach(pe)) : null;

	private static PwGroup? Root(PwEntry pe)
	{
		PwGroup? pg = pe.ParentGroup;
		while(pg?.ParentGroup != null) pg = pg.ParentGroup;
		return pg;
	}

	/// <summary>The login addresses (website or app) an entry is saved for, trimmed.</summary>
	private static HashSet<string> Addresses(PwEntry pe)
	{
		var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach(string str in LoginForm.Addresses(pe))
			if(str.Trim().TrimEnd('/') is { Length: > 0 } s) set.Add(s);
		return set;
	}

	/// <summary>Which entries a reference in <paramref name="pe"/> is allowed to
	/// reach: those sharing one of its login addresses, or every entry when it has
	/// none (an entry with no site or app of its own is never filled for another).
	/// The referrer is judged once, so a chain can't hop out through an entry it is
	/// allowed to reach.</summary>
	private static Func<PwEntry, bool> Reach(PwEntry pe)
	{
		HashSet<string> mine = Addresses(pe);
		if(mine.Count == 0) return _ => true;
		return other => ReferenceEquals(other, pe) || Addresses(other).Overlaps(mine);
	}

	private static string Resolve(PwGroup? root, string str, int nDeep, ref int nLeft, Func<PwEntry, bool> reach)
	{
		if(root == null || nDeep == 0) return str;
		int nFrom = 0;
		while(Next(str, nFrom) is var (i, nEnd, cWant, cBy, strFind) && nLeft-- > 0)
		{
			string? strValue = Find(root, cBy, strFind, reach) is PwEntry pe ? Get(pe, cWant) : null;
			if(strValue == null) { nFrom = nEnd; continue; }
			if(Has(strValue)) strValue = Resolve(root, strValue, nDeep - 1, ref nLeft, reach);
			str = str[..i] + strValue + str[nEnd..];
			nFrom = i + strValue.Length; // What was put in isn't looked at again
		}
		return str;
	}

	private static (int Start, int End, char Want, char By, string Find)? Next(string str, int nFrom)
	{
		for(int i; (i = str.IndexOf(Start, nFrom, StringComparison.OrdinalIgnoreCase)) >= 0; nFrom = i + Start.Length)
		{
			int n = i + Start.Length, nEnd = str.IndexOf('}', n);
			if(nEnd < 0) return null;
			if(nEnd - n < 5 || str[n + 1] != '@' || str[n + 3] != ':') continue;
			return (i, nEnd + 1, char.ToUpperInvariant(str[n]), char.ToUpperInvariant(str[n + 2]), str[(n + 4)..nEnd]);
		}
		return null;
	}

	private static string? Field(char c) => c switch { 'T' => PwDefs.TitleField, 'U' => PwDefs.UserNameField, 'P' => PwDefs.PasswordField, 'A' => PwDefs.UrlField, 'N' => PwDefs.NotesField, _ => null };

	private static string? Get(PwEntry pe, char c) => c == 'I' ? pe.Uuid.ToHexString() : Field(c) is string str ? Secrets.Read(pe.Strings.GetSafe(str)) : null;

	private static PwEntry? Find(PwGroup? root, char cBy, string str, Func<PwEntry, bool> reach)
	{
		if(root == null) return null;
		IEnumerable<PwEntry> all = root.GetEntries(true).Where(reach);
		if(cBy == 'I') return all.FirstOrDefault(pe => string.Equals(pe.Uuid.ToHexString(), str.Trim(), StringComparison.OrdinalIgnoreCase));
		IEnumerable<string> Values(PwEntry pe) => cBy == 'O' ? EntryDraft.CustomFields(pe).Select(kv => Secrets.Read(kv.Value)) : [Get(pe, cBy) ?? ""];
		if(cBy != 'O' && Field(cBy) == null) return null;
		if(all.FirstOrDefault(pe => Values(pe).Any(s => string.Equals(s, str, StringComparison.OrdinalIgnoreCase))) is PwEntry peSame) return peSame;
		// KeePass takes the first that has the text in it. Which that is could
		// be anyone's guess, and it may be a password: only if there's just one
		return all.Where(pe => Values(pe).Any(s => s.Contains(str, StringComparison.OrdinalIgnoreCase))).Take(2).ToList() is [PwEntry one] ? one : null;
	}
}
