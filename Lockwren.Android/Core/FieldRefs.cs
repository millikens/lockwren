using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;

namespace Lockwren.Droid;

/// <summary>
/// KeePass's field references: "{REF:P@I:…}" stands for the password (P) of
/// the entry with an ID (I). Any field can be asked for, and looked for by,
/// with KeePass's letters: T title, U username, P password, A address,
/// N notes, I ID and, to look by only, O the user's own fields.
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

	/// <summary>The text with what it refers to put in. What can't be found stays as it is.</summary>
	public static string Resolve(PwEntry pe, string str)
	{
		if(!Has(str)) return str;
		int n = MostAtAll;
		return Resolve(Root(pe), str, MostDeep, ref n);
	}

	/// <summary>The entry a field's text comes from, if it's one reference and nothing else.</summary>
	public static PwEntry? Source(PwEntry pe, string str) =>
		Next(str, 0) is var (i, nEnd, _, cBy, strFind) && i == 0 && nEnd == str.Length ? Find(Root(pe), cBy, strFind) : null;

	private static PwGroup? Root(PwEntry pe)
	{
		PwGroup? pg = pe.ParentGroup;
		while(pg?.ParentGroup != null) pg = pg.ParentGroup;
		return pg;
	}

	private static string Resolve(PwGroup? root, string str, int nDeep, ref int nLeft)
	{
		if(root == null || nDeep == 0) return str;
		int nFrom = 0;
		while(Next(str, nFrom) is var (i, nEnd, cWant, cBy, strFind) && nLeft-- > 0)
		{
			string? strValue = Find(root, cBy, strFind) is PwEntry pe ? Get(pe, cWant) : null;
			if(strValue == null) { nFrom = nEnd; continue; }
			if(Has(strValue)) strValue = Resolve(root, strValue, nDeep - 1, ref nLeft);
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

	private static PwEntry? Find(PwGroup? root, char cBy, string str)
	{
		if(root == null) return null;
		IEnumerable<PwEntry> all = root.GetEntries(true);
		if(cBy == 'I') return all.FirstOrDefault(pe => string.Equals(pe.Uuid.ToHexString(), str.Trim(), StringComparison.OrdinalIgnoreCase));
		IEnumerable<string> Values(PwEntry pe) => cBy == 'O' ? EntryDraft.CustomFields(pe).Select(kv => Secrets.Read(kv.Value)) : [Get(pe, cBy) ?? ""];
		if(cBy != 'O' && Field(cBy) == null) return null;
		if(all.FirstOrDefault(pe => Values(pe).Any(s => string.Equals(s, str, StringComparison.OrdinalIgnoreCase))) is PwEntry peSame) return peSame;
		// KeePass takes the first that has the text in it. Which that is could
		// be anyone's guess, and it may be a password: only if there's just one
		return all.Where(pe => Values(pe).Any(s => s.Contains(str, StringComparison.OrdinalIgnoreCase))).Take(2).ToList() is [PwEntry one] ? one : null;
	}
}
