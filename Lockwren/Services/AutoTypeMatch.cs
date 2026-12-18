using System.Text.RegularExpressions;
using KeePassLib;
using KeePassLib.Collections;

namespace Lockwren.Services;

/// <summary>An entry that fits a window, and the sequence to type for it.</summary>
public sealed record AutoTypeCandidate(PwEntry Entry, string Sequence);

/// <summary>
/// Finds the entries that fit a window title, as KeePass does:
/// - a window rule on the entry ("Untitled - Notepad", "*Sign in*", or
///   //regular expression//), which may bring its own sequence;
/// - the entry's title appearing in the window title;
/// - the host of the entry's website appearing in the window title.
/// Entries in the recycle bin, expired ones and ones with auto-type switched
/// off are left out. Case is ignored throughout.
/// </summary>
public static class AutoTypeMatch
{
	public static List<AutoTypeCandidate> Find(PwDatabase pd, string strWindow)
	{
		var l = new List<AutoTypeCandidate>();
		strWindow = strWindow.Trim();
		if(strWindow.Length == 0) return l;

		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		DateTime dtNow = DateTime.UtcNow;
		pd.RootGroup.TraverseTree(TraversalMethod.PreOrder, null, pe =>
		{
			if(pgBin != null && pe.IsContainedIn(pgBin)) return true;
			if(pe.Expires && pe.ExpiryTime <= dtNow) return true;
			if(!AutoTypeSequence.IsEnabled(pe)) return true;
			if(Match(pe, strWindow) is string strSeq) l.Add(new AutoTypeCandidate(pe, strSeq));
			return true;
		});
		return l;
	}

	/// <summary>The sequence to type if the entry fits the window, else null.</summary>
	public static string? Match(PwEntry pe, string strWindow)
	{
		foreach(AutoTypeAssociation a in pe.AutoType.Associations)
			if(WindowMatches(a.WindowName, strWindow))
				return string.IsNullOrWhiteSpace(a.Sequence) ? AutoTypeSequence.For(pe) : a.Sequence;

		string strTitle = pe.Strings.ReadSafe(PwDefs.TitleField).Trim();
		if(strTitle.Length > 0 && strWindow.Contains(strTitle, StringComparison.OrdinalIgnoreCase))
			return AutoTypeSequence.For(pe);

		string? strHost = Host(pe.Strings.ReadSafe(PwDefs.UrlField));
		if(strHost != null && strWindow.Contains(strHost, StringComparison.OrdinalIgnoreCase))
			return AutoTypeSequence.For(pe);
		return null;
	}

	/// <summary>A window rule: the whole title, with * for anything, or a
	/// regular expression between //…//.</summary>
	public static bool WindowMatches(string strRule, string strWindow)
	{
		strRule = strRule.Trim();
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
		string strPattern = "^" + string.Join(".*", strRule.Split('*').Select(Regex.Escape)) + "$";
		return Regex.IsMatch(strWindow, strPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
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
