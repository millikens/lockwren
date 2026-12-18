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

	internal static Uri? Parse(string strUrl)
	{
		strUrl = strUrl.Trim();
		if(strUrl.Length == 0) return null;
		if(!strUrl.Contains("://", StringComparison.Ordinal)) strUrl = "https://" + strUrl;
		// Web pages only: cmd://, file:// and the like aren't sites
		return Uri.TryCreate(strUrl, UriKind.Absolute, out Uri? u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u : null;
	}

	/// <summary>The entries whose address fits the page, best match first.
	/// The recycle bin, expired entries and hidden ones are left out.</summary>
	public static List<PwEntry> Find(PwDatabase pd, string strUrl, string strSubmitUrl, bool bHttpAuth)
	{
		Uri? uSite = Parse(strUrl);
		if(uSite == null || uSite.Host.Length == 0) return new List<PwEntry>();
		Uri? uForm = strSubmitUrl.Length > 0 ? Parse(strSubmitUrl) : null;
		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		DateTime dtNow = DateTime.UtcNow;

		var l = new List<(PwEntry Entry, int Score)>();
		foreach(PwEntry pe in pd.RootGroup.GetEntries(true))
		{
			if(pgBin != null && (pe.ParentGroup == pgBin || pe.ParentGroup?.IsContainedIn(pgBin) == true)) continue;
			if(pe.Expires && pe.ExpiryTime <= dtNow) continue;
			if(IsTrue(pe, "BrowserHideEntry")) continue;
			if(bHttpAuth ? IsTrue(pe, "BrowserNotHttpAuth") : IsTrue(pe, "BrowserOnlyHttpAuth")) continue;

			int nBest = 0;
			foreach(string strEntryUrl in Urls(pe)) nBest = Math.Max(nBest, Score(strEntryUrl, uSite, uForm));
			if(nBest > 0) l.Add((pe, nBest));
		}
		return l.OrderByDescending(t => t.Score)
			.ThenBy(t => t.Entry.Strings.ReadSafe(PwDefs.TitleField), StringComparer.CurrentCultureIgnoreCase)
			.Select(t => t.Entry).ToList();
	}

	private static bool IsTrue(PwEntry pe, string strKey) => pe.CustomData.Get(strKey) == "true";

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
	/// below it, 80 the same site, 70 the form's site, 60 a subdomain of
	/// the entry's site, 50 of the form's; 0 no match.</summary>
	internal static int Score(string strEntryUrl, Uri uSite, Uri? uForm)
	{
		if(strEntryUrl.IndexOfAny("<>^`{|}".ToCharArray()) >= 0) return 0;
		Uri? u = Parse(strEntryUrl);
		if(u == null || u.Host.Length == 0) return 0;
		string strHost = u.IdnHost.ToLowerInvariant();
		if(!strHost.Contains('.') && strHost != "localhost") return 0;
		// A port in the entry has to be the page's
		bool bPortGiven = !u.IsDefaultPort;

		int Of(Uri uPage, int nSame, int nSub)
		{
			if(bPortGiven && u.Port != uPage.Port) return 0;
			string strPage = uPage.IdnHost.ToLowerInvariant();
			if(strPage == strHost) return nSame;
			return strPage.EndsWith("." + strHost, StringComparison.Ordinal) ? nSub : 0;
		}

		int n = Math.Max(Of(uSite, 80, 60), uForm != null ? Of(uForm, 70, 50) : 0);
		if(n < 80 || Of(uSite, 80, 60) != 80) return n;

		string strEntryPage = u.GetLeftPart(UriPartial.Path).TrimEnd('/');
		string strSitePage = uSite.GetLeftPart(UriPartial.Path).TrimEnd('/');
		if(string.Equals(u.AbsoluteUri.TrimEnd('/'), uSite.AbsoluteUri.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return 100;
		if(u.Query.Length == 0 && string.Equals(strEntryPage, strSitePage, StringComparison.OrdinalIgnoreCase))
			return u.AbsolutePath.Length > 1 ? 90 : n;
		if(u.AbsolutePath.Length > 1 && strSitePage.StartsWith(strEntryPage + "/", StringComparison.OrdinalIgnoreCase)) return 85;
		return n;
	}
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
		catch(Exception ex) when(ex is JsonException or InvalidOperationException) { }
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
