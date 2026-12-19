using System.Text.RegularExpressions;
using KeePassLib;
using KeePassLib.Collections;

namespace Lockwren.Services;

/// <summary>How an entry came to fit a window.</summary>
public enum AutoTypeMatchKind
{
	/// <summary>A window rule on the entry</summary>
	Rule,
	/// <summary>The entry's title in the window title</summary>
	Title,
	/// <summary>The entry's website in the window title</summary>
	Host,
	/// <summary>Found another way (a browser naming its site)</summary>
	Other
}

/// <summary>An entry that fits a window, the sequence to type for it, and how
/// it fit (with the window rule, if it was one).</summary>
public sealed record AutoTypeCandidate(PwEntry Entry, string Sequence, AutoTypeMatchKind Kind = AutoTypeMatchKind.Other, string Rule = "")
{
	/// <summary>
	/// Whether it may be typed without asking: an entry's own window rule
	/// naming the window specifically (not "*" or a bit of one), with the
	/// standard sequence or one accepted on this computer. Title and website
	/// matches are guesses (a page chooses its own title, and "Google" is in
	/// every Chrome window's), and any other sequence could type something
	/// other than a login, so those are shown first.
	/// </summary>
	public bool TypeWithoutAsking(AutoTypeTrust? trust = null) =>
		Kind == AutoTypeMatchKind.Rule && AutoTypeMatch.IsSpecificRule(Rule) &&
		(AutoTypeSequence.IsDefault(Sequence) || trust?.IsTrusted(Entry, Sequence) == true);
}

/// <summary>
/// Finds the entries that fit a window title, as KeePass does:
/// - a window rule on the entry ("Untitled - Notepad", "*Sign in*", or
///   //regular expression//), which may bring its own sequence;
/// - the entry's title appearing in the window title as whole words;
/// - the host of the entry's website appearing in the window title.
/// The browser's own name at the end of a title is left out, so an entry
/// called "Google" doesn't fit every Chrome window. Entries in the recycle
/// bin, expired ones and ones with auto-type switched off are left out.
/// Case is ignored throughout.
/// </summary>
public static class AutoTypeMatch
{
	/// <summary>Longer titles are cut; nothing real needs more, and it keeps
	/// matching quick whatever a program calls its window.</summary>
	public const int MaxTitle = 1024;

	private static readonly string[] g_vBrowsers =
	{
		"Google Chrome", "Chrome", "Chromium", "Microsoft Edge", "Microsoft\u200b Edge", "Edge", "Mozilla Firefox", "Firefox",
		"Firefox Developer Edition", "Firefox Nightly", "Brave", "Vivaldi", "Opera", "LibreWolf", "Waterfox", "Tor Browser",
		"Arc", "Floorp", "Zen Browser", "Personal - Microsoft\u200b Edge", "Work - Microsoft\u200b Edge"
	};

	public static List<AutoTypeCandidate> Find(PwDatabase pd, string strWindow)
	{
		var l = new List<AutoTypeCandidate>();
		strWindow = Clip(strWindow);
		if(strWindow.Length == 0) return l;

		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		DateTime dtNow = DateTime.UtcNow;
		pd.RootGroup.TraverseTree(TraversalMethod.PreOrder, null, pe =>
		{
			if(pgBin != null && pe.IsContainedIn(pgBin)) return true;
			if(pe.Expires && pe.ExpiryTime <= dtNow) return true;
			if(!AutoTypeSequence.IsEnabled(pe)) return true;
			if(Match(pe, strWindow) is AutoTypeCandidate c) l.Add(c);
			return true;
		});
		return l;
	}

	private static string Clip(string s)
	{
		s = s.Trim();
		return s.Length > MaxTitle ? s[..MaxTitle] : s;
	}

	/// <summary>The entry with its sequence if it fits the window, else null.</summary>
	public static AutoTypeCandidate? Match(PwEntry pe, string strWindow)
	{
		strWindow = Clip(strWindow);
		foreach(AutoTypeAssociation a in pe.AutoType.Associations)
			if(WindowMatches(a.WindowName, strWindow))
				return new AutoTypeCandidate(pe, string.IsNullOrWhiteSpace(a.Sequence) ? AutoTypeSequence.For(pe) : a.Sequence,
					AutoTypeMatchKind.Rule, a.WindowName);

		string strPage = WithoutBrowserName(strWindow);
		string strTitle = pe.Strings.ReadSafe(PwDefs.TitleField).Trim();
		if(strTitle.Length >= 3 && ContainsWords(strPage, strTitle))
			return new AutoTypeCandidate(pe, AutoTypeSequence.For(pe), AutoTypeMatchKind.Title);

		string? strHost = Host(pe.Strings.ReadSafe(PwDefs.UrlField));
		if(strHost != null && ContainsHost(strPage, strHost))
			return new AutoTypeCandidate(pe, AutoTypeSequence.For(pe), AutoTypeMatchKind.Host);
		return null;
	}

	/// <summary>"Inbox – Google Chrome" → "Inbox": the browser's name says
	/// nothing about the site.</summary>
	public static string WithoutBrowserName(string strWindow)
	{
		foreach(string strSep in new[] { " — ", " – ", " - ", " | " })
		{
			int i = strWindow.LastIndexOf(strSep, StringComparison.Ordinal);
			if(i <= 0) continue;
			string strTail = strWindow[(i + strSep.Length)..].Trim();
			if(g_vBrowsers.Any(b => strTail.Equals(b, StringComparison.OrdinalIgnoreCase)))
				return WithoutBrowserName(strWindow[..i].TrimEnd());
		}
		return strWindow;
	}

	/// <summary>True if s holds strPart with no letter or digit straight
	/// before or after it: "Bank" fits "My Bank login", not "Bankrupt".</summary>
	public static bool ContainsWords(string s, string strPart)
	{
		for(int i = s.IndexOf(strPart, StringComparison.OrdinalIgnoreCase); i >= 0;
			i = s.IndexOf(strPart, i + 1, StringComparison.OrdinalIgnoreCase))
		{
			int j = i + strPart.Length;
			if((i == 0 || !char.IsLetterOrDigit(s[i - 1])) && (j == s.Length || !char.IsLetterOrDigit(s[j]))) return true;
		}
		return false;
	}

	/// <summary>Like ContainsWords, but a dot or hyphen followed by more of a
	/// name also continues a host: "paypal.com" doesn't fit
	/// "paypal.com.check.example" or "my-paypal.com".</summary>
	private static bool ContainsHost(string s, string strHost)
	{
		static bool IsHostChar(char c) => char.IsLetterOrDigit(c) || c is '.' or '-';
		for(int i = s.IndexOf(strHost, StringComparison.OrdinalIgnoreCase); i >= 0;
			i = s.IndexOf(strHost, i + 1, StringComparison.OrdinalIgnoreCase))
		{
			int j = i + strHost.Length;
			bool bStart = i == 0 || !IsHostChar(s[i - 1]);
			bool bEnd = j == s.Length || !IsHostChar(s[j]) ||
				(s[j] is '.' or '-' && (j + 1 == s.Length || !char.IsLetterOrDigit(s[j + 1]))); // "paypal.com." ends a sentence
			if(bStart && bEnd) return true;
		}
		return false;
	}

	/// <summary>A rule that names a window: a wildcard rule with at least four
	/// other characters. A regular expression or a rule like "*" could fit
	/// any window.</summary>
	public static bool IsSpecificRule(string strRule)
	{
		strRule = strRule.Trim();
		if(strRule.StartsWith("//", StringComparison.Ordinal)) return false;
		return strRule.Count(c => c != '*' && !char.IsWhiteSpace(c)) >= 4;
	}

	/// <summary>A window rule: the whole title, with * for anything, or a
	/// regular expression between //…//.</summary>
	public static bool WindowMatches(string strRule, string strWindow)
	{
		strRule = strRule.Trim();
		strWindow = Clip(strWindow);
		if(strRule.Length == 0) return false;
		if(strRule.Length > 4 && strRule.StartsWith("//", StringComparison.Ordinal) && strRule.EndsWith("//", StringComparison.Ordinal))
		{
			try
			{
				return Regex.IsMatch(strWindow, strRule[2..^2], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
					TimeSpan.FromMilliseconds(100));
			}
			catch(ArgumentException) { return false; } // Not a valid expression
			catch(RegexMatchTimeoutException) { return false; }
		}
		return Glob(strRule, strWindow);
	}

	/// <summary>* matches anything, everything else itself (case ignored).
	/// Greedy with one remembered star, so it never goes back further than
	/// the last star: quick whatever the rule and title.</summary>
	private static bool Glob(string p, string s)
	{
		int ip = 0, js = 0, iStar = -1, jMark = 0;
		while(js < s.Length)
		{
			if(ip < p.Length && p[ip] == '*') { iStar = ip++; jMark = js; }
			else if(ip < p.Length && char.ToUpperInvariant(p[ip]) == char.ToUpperInvariant(s[js])) { ++ip; ++js; }
			else if(iStar >= 0) { ip = iStar + 1; js = ++jMark; }
			else return false;
		}
		while(ip < p.Length && p[ip] == '*') ++ip;
		return ip == p.Length;
	}

	/// <summary>"https://www.example.com/login" → "example.com"; null when
	/// there's no usable host (too short to mean anything in a title).</summary>
	private static string? Host(string strUrl)
	{
		strUrl = strUrl.Trim();
		if(strUrl.Length == 0) return null;
		if(!strUrl.Contains("://", StringComparison.Ordinal)) strUrl = "https://" + strUrl;
		if(!Uri.TryCreate(strUrl, UriKind.Absolute, out Uri? u) || u.Host.Length == 0) return null;
		string s = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
		return s.Contains('.') && s.Length >= 4 ? s : null;
	}
}
