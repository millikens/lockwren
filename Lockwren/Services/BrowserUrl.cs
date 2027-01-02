using System.Text.Json;
using System.Text.Json.Nodes;
using KeePassLib;

namespace Lockwren.Services;

/// <summary>Which entries belong to a web page, best first.</summary>
internal static class BrowserUrl
{
	/// <summary>The page's host name in lower case, or null if the address
	/// isn't a web address. An address without a scheme is taken as https.</summary>
	public static string? Host(string strUrl)
	{
		Uri? u = Parse(strUrl);
		return u != null && u.Host.Length > 0 ? u.IdnHost.ToLowerInvariant() : null;
	}

	/// <summary>The names a site can be known by, the most exact first:
	/// www.example.com, then example.com. It stops at a public suffix: anyone
	/// can have a site under one, whoever owns the name above it.</summary>
	public static IEnumerable<string> OwnNames(string strUrl)
	{
		if(Host(strUrl)?.TrimEnd('.') is not string strHost) yield break;
		for(; !PublicSuffix.IsPublicSuffix(strHost); strHost = strHost[(strHost.IndexOf('.') + 1)..]) yield return strHost;
	}

	internal static Uri? Parse(string strUrl)
	{
		strUrl = strUrl.Trim();
		if(strUrl.Length == 0) return null;
		if(!strUrl.Contains("://", StringComparison.Ordinal)) strUrl = "https://" + strUrl;
		// Web pages only: cmd://, file:// and the like aren't sites
		return Uri.TryCreate(strUrl, UriKind.Absolute, out Uri? u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u : null;
	}

	/// <summary>The entries whose address fits the page, best match first.
	/// The recycle bin, expired entries and hidden ones are left out, as are
	/// entries in a group KeePassXC hides from browsers or keeps for another
	/// connection (strConnection: the asking browser's connection name).</summary>
	public static List<PwEntry> Find(PwDatabase pd, string strUrl, bool bHttpAuth, string? strConnection = null)
	{
		Uri? uSite = Parse(strUrl);
		if(uSite == null || uSite.Host.Length == 0) return new List<PwEntry>();
		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		DateTime dtNow = DateTime.UtcNow;

		var l = new List<(PwEntry Entry, int Score)>();
		foreach(PwEntry pe in pd.RootGroup.GetEntries(true))
		{
			if(pgBin != null && (pe.ParentGroup == pgBin || pe.ParentGroup?.IsContainedIn(pgBin) == true)) continue;
			if(pe.Expires && pe.ExpiryTime <= dtNow) continue;
			if(IsTrue(pe, "BrowserHideEntry") || GroupSetting(pe, "BrowserHideEntries") is "true" or "1") continue;
			if(bHttpAuth ? IsTrue(pe, "BrowserNotHttpAuth") : IsTrue(pe, "BrowserOnlyHttpAuth")) continue;
			string? strOnly = GroupSetting(pe, "BrowserRestrictKey");
			if(strOnly != null && !string.Equals(strOnly, strConnection, StringComparison.Ordinal)) continue;

			int nBest = 0;
			foreach(string strEntryUrl in Urls(pe)) nBest = Math.Max(nBest, Score(strEntryUrl, uSite));
			if(nBest > 0) l.Add((pe, nBest));
		}
		return l.OrderByDescending(t => t.Score)
			.ThenBy(t => t.Entry.Strings.ReadSafe(PwDefs.TitleField), StringComparer.CurrentCultureIgnoreCase)
			.Select(t => t.Entry).ToList();
	}

	private static bool IsTrue(PwEntry pe, string strKey) => pe.CustomData.Get(strKey) == "true";

	/// <summary>A KeePassXC group setting, from the entry's group or the
	/// nearest group above that has it; null if none does.</summary>
	private static string? GroupSetting(PwEntry pe, string strKey)
	{
		for(PwGroup? pg = pe.ParentGroup; pg != null; pg = pg.ParentGroup)
		{
			string? s = pg.CustomData.Get(strKey);
			if(!string.IsNullOrEmpty(s) && s != "inherit" && s != "-1") return s;
		}
		return null;
	}

	/// <summary>The entry's address and any extra ones (KeePass2Android's
	/// KP2A_URL fields, which KeePassXC reads too).</summary>
	private static IEnumerable<string> Urls(PwEntry pe)
	{
		string strUrl = pe.Strings.ReadSafe(PwDefs.UrlField);
		if(strUrl.Length > 0) yield return strUrl;
		foreach(KeyValuePair<string, KeePassLib.Security.ProtectedString> kv in pe.Strings)
			if(kv.Key.StartsWith("KP2A_URL", StringComparison.Ordinal) && !kv.Value.IsEmpty) yield return kv.Value.ReadString();
	}

	/// <summary>100 the same page, 90 the same apart from the query, 85 a page
	/// below it, 80 the same site, 60 a subdomain of the entry's site; 0 no
	/// match. Only the page's own address counts: where its form sends the
	/// login is checked separately, as a restriction, never as a match. An
	/// https entry doesn't fit a plain http page (the login would go out
	/// unencrypted), and a page on a port of its own needs that port in the
	/// entry.</summary>
	internal static int Score(string strEntryUrl, Uri uSite)
	{
		if(strEntryUrl.IndexOfAny("<>^`{|}".ToCharArray()) >= 0) return 0;
		Uri? u = Parse(strEntryUrl);
		if(u == null || u.Host.Length == 0) return 0;
		string strHost = u.IdnHost.ToLowerInvariant();
		if(!strHost.Contains('.') && strHost != "localhost") return 0;
		// "co.uk" or "github.io" alone is everyone's, not a site
		bool bDns = u.HostNameType == UriHostNameType.Dns;
		if(bDns && strHost != "localhost" && PublicSuffix.IsPublicSuffix(strHost)) return 0;
		if(u.Scheme == Uri.UriSchemeHttps && uSite.Scheme != Uri.UriSchemeHttps) return 0;
		if(u.IsDefaultPort ? !uSite.IsDefaultPort : u.Port != uSite.Port) return 0;

		string strPage = uSite.IdnHost.ToLowerInvariant();
		int n = strPage == strHost ? 80 : bDns && strPage.EndsWith("." + strHost, StringComparison.Ordinal) ? 60 : 0;
		if(n < 80) return n;

		string strEntryPage = u.GetLeftPart(UriPartial.Path).TrimEnd('/');
		string strSitePage = uSite.GetLeftPart(UriPartial.Path).TrimEnd('/');
		if(string.Equals(u.AbsoluteUri.TrimEnd('/'), uSite.AbsoluteUri.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return 100;
		if(u.Query.Length == 0 && string.Equals(strEntryPage, strSitePage, StringComparison.OrdinalIgnoreCase))
			return u.AbsolutePath.Length > 1 ? 90 : n;
		if(u.AbsolutePath.Length > 1 && strSitePage.StartsWith(strEntryPage + "/", StringComparison.OrdinalIgnoreCase)) return 85;
		return n;
	}

	/// <summary>Whether a form that sends its login to strFormHost stays with
	/// the entry's own site (the same host, or a subdomain of the entry's).</summary>
	internal static bool FormStaysOnSite(PwEntry pe, string strFormHost) => Urls(pe).Any(s =>
	{
		string? h = Host(s);
		return h != null && !PublicSuffix.IsPublicSuffix(h) && (strFormHost == h || strFormHost.EndsWith("." + h, StringComparison.Ordinal));
	});
}

/// <summary>Which sites an entry may be filled on, kept in the entry as
/// KeePassXC keeps it: {"Allow":[...],"Deny":[...],"Realm":""}.</summary>
internal sealed class BrowserEntryConfig
{
	public List<string> Allowed { get; } = new();
	public List<string> Denied { get; } = new();
	public string Realm { get; set; } = string.Empty;

	public static BrowserEntryConfig Load(PwEntry pe)
	{
		var c = new BrowserEntryConfig();
		string str = pe.CustomData.Get(BrowserProtocol.EntrySettings);
		if(string.IsNullOrEmpty(str)) return c;
		try
		{
			if(JsonNode.Parse(str) is not JsonObject o) return c;
			if(o["Allow"] is JsonArray a) c.Allowed.AddRange(a.Select(n => n?.GetValue<string>() ?? string.Empty).Where(s => s.Length > 0));
			if(o["Deny"] is JsonArray d) c.Denied.AddRange(d.Select(n => n?.GetValue<string>() ?? string.Empty).Where(s => s.Length > 0));
			if(o["Realm"] is JsonValue r && r.TryGetValue(out string? s)) c.Realm = s;
		}
		catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or FormatException) { }
		return c;
	}

	public void Save(PwEntry pe)
	{
		var o = new JsonObject
		{
			["Allow"] = new JsonArray(Allowed.Select(s => (JsonNode)s).ToArray()),
			["Deny"] = new JsonArray(Denied.Select(s => (JsonNode)s).ToArray()),
			["Realm"] = Realm
		};
		pe.CustomData.Set(BrowserProtocol.EntrySettings, o.ToJsonString());
	}

	public bool IsAllowed(string strHost) => Allowed.Contains(strHost, StringComparer.OrdinalIgnoreCase);
	public bool IsDenied(string strHost) => Denied.Contains(strHost, StringComparer.OrdinalIgnoreCase);

	public void Allow(string strHost)
	{
		Denied.RemoveAll(s => string.Equals(s, strHost, StringComparison.OrdinalIgnoreCase));
		if(!IsAllowed(strHost)) Allowed.Add(strHost);
	}

	public void Deny(string strHost)
	{
		Allowed.RemoveAll(s => string.Equals(s, strHost, StringComparison.OrdinalIgnoreCase));
		if(!IsDenied(strHost)) Denied.Add(strHost);
	}
}
