namespace Lockwren.ViewModels;

/// <summary>The one thing CsvTransfer needs from the desktop's list: a name
/// for an entry that has only a website.</summary>
internal static class EntryItem
{
	public static string GetHost(string strUrl)
	{
		string s = strUrl.Trim();
		if(s.Length == 0) return "";
		if(!Uri.TryCreate(s.Contains("://") ? s : "https://" + s, UriKind.Absolute, out Uri? u) || u.Host.Length == 0) return s;
		return u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
	}
}
