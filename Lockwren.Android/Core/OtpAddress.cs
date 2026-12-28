namespace Lockwren.Droid;

/// <summary>Who a one-time code is for, as its otpauth:// address says it.</summary>
internal static class OtpAddress
{
	/// <summary>Such as "GitHub" and "me@example.com"; empty if it doesn't say.</summary>
	public static (string Issuer, string User) Names(string strUri)
	{
		if(!Uri.TryCreate(strUri, UriKind.Absolute, out Uri? u)) return ("", "");
		static string Clean(string str)
		{
			try { str = Uri.UnescapeDataString(str.Replace('+', ' ')); } catch(UriFormatException) { }
			str = string.Concat(str.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)).Trim();
			return str.Length > 200 ? str[..200] : str;
		}
		string strLabel = Uri.UnescapeDataString(u.AbsolutePath.TrimStart('/')), strIssuer = "";
		int i = strLabel.IndexOf(':');
		if(i >= 0) { strIssuer = strLabel[..i]; strLabel = strLabel[(i + 1)..]; }
		foreach(string str in u.Query.TrimStart('?').Split('&'))
			if(str.StartsWith("issuer=", StringComparison.OrdinalIgnoreCase)) return (Clean(str[7..]), Plain(strLabel));
		return (Plain(strIssuer), Plain(strLabel));

		// A plus in the path is a plus: me+shop@example.com
		static string Plain(string str) => Clean(str.Replace("%", "%25").Replace("+", "%2B"));
	}
}
