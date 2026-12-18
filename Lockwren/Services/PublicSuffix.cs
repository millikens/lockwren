using System.Globalization;

namespace Lockwren.Services;

/// <summary>
/// The Public Suffix List (publicsuffix.org): domains under which anyone can
/// have a site, such as com, co.uk or github.io. Nothing may be claimed for
/// one of them as a whole: a passkey for "github.io", or a login saved for
/// "co.uk", would otherwise go to every site below it.
/// </summary>
internal static class PublicSuffix
{
	private sealed class Rules
	{
		public readonly HashSet<string> Exact = new(StringComparer.Ordinal);
		public readonly HashSet<string> Wildcard = new(StringComparer.Ordinal); // "*.ck" kept as "ck"
		public readonly HashSet<string> Exception = new(StringComparer.Ordinal); // "!www.ck" kept as "www.ck"
	}

	private static readonly Lazy<Rules> g_rules = new(Load);

	private static Rules Load()
	{
		var r = new Rules();
		using Stream? s = typeof(PublicSuffix).Assembly.GetManifestResourceStream("public_suffix_list.dat");
		if(s == null) return r;
		var idn = new IdnMapping();
		using var sr = new StreamReader(s);
		while(sr.ReadLine() is string strLine)
		{
			// One rule a line, up to the first space; comments start with //
			string strRule = strLine.Trim();
			int i = strRule.IndexOfAny(new[] { ' ', '\t' });
			if(i >= 0) strRule = strRule[..i];
			if(strRule.Length == 0 || strRule.StartsWith("//", StringComparison.Ordinal)) continue;

			HashSet<string> set = r.Exact;
			if(strRule.StartsWith("!", StringComparison.Ordinal)) { set = r.Exception; strRule = strRule[1..]; }
			else if(strRule.StartsWith("*.", StringComparison.Ordinal)) { set = r.Wildcard; strRule = strRule[2..]; }
			try { set.Add(idn.GetAscii(strRule).ToLowerInvariant()); }
			catch(ArgumentException) { } // Not a valid name: can't match a host either
		}
		return r;
	}

	/// <summary>Whether the list was found (it's built into Lockwren).</summary>
	public static bool Loaded => g_rules.Value.Exact.Count > 0;

	/// <summary>Whether the host (ASCII, as Uri.IdnHost gives it) is a public
	/// suffix itself. A single label is one ("com", "intranet"), as the list's
	/// default rule says.</summary>
	public static bool IsPublicSuffix(string strHost)
	{
		strHost = strHost.Trim().TrimEnd('.').ToLowerInvariant();
		if(strHost.Length == 0) return true;
		int iDot = strHost.IndexOf('.');
		if(iDot < 0) return true;
		Rules r = g_rules.Value;
		if(r.Exception.Contains(strHost)) return false;
		if(r.Exact.Contains(strHost)) return true;
		return r.Wildcard.Contains(strHost[(iDot + 1)..]);
	}
}
