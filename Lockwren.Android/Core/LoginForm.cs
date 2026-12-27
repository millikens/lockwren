using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;

namespace Lockwren.Droid;

/// <summary>One text field on another app's screen, as Android describes it.</summary>
internal sealed class FormField
{
	public object? Id;
	/// <summary>The website of the frame it's in, as the app says; null in an ordinary app.</summary>
	public string? Domain, Scheme;
	public string[] Hints = [];
	/// <summary>From the web page: the input's type, autocomplete, and name or id.</summary>
	public string HtmlType = "", HtmlAutocomplete = "", HtmlName = "";
	public bool IsPasswordInput, IsEmailInput, IsFocused;
	public string? Text;
}

/// <summary>Who is asking for a login: a website in a browser, or an app.</summary>
internal sealed record LoginTarget(string App, string? Url)
{
	/// <summary>How KeePass apps on Android write down which app an entry is for.</summary>
	public string Address => Url ?? "androidapp://" + App;
	public string Name => Url != null ? BrowserUrl.Host(Url) ?? Url : App;

	/// <summary>Any app can claim to show any website, and would then be
	/// offered its login. So that's believed only of browsers. (This goes by
	/// the app's name; a release should check who signed it too.)</summary>
	private static readonly HashSet<string> g_browsers = new(StringComparer.Ordinal)
	{
		"com.android.chrome", "com.chrome.beta", "com.chrome.dev", "com.chrome.canary", "org.chromium.chrome",
		"org.mozilla.firefox", "org.mozilla.firefox_beta", "org.mozilla.fenix", "org.mozilla.focus", "org.mozilla.klar",
		"com.microsoft.emmx", "com.brave.browser", "com.brave.browser_beta", "com.sec.android.app.sbrowser", "com.sec.android.app.sbrowser.beta",
		"com.opera.browser", "com.opera.mini.native", "com.opera.gx", "com.vivaldi.browser", "com.duckduckgo.mobile.android",
		"com.kiwibrowser.browser", "org.torproject.torbrowser", "org.cromite.cromite", "app.vanadium.browser", "com.ecosia.android"
	};

	public static bool IsBrowser(string strApp) => g_browsers.Contains(strApp);
}

/// <summary>The sign-in fields among those on a screen.</summary>
internal sealed class LoginForm
{
	public FormField? Username, Password;
	public required LoginTarget Target;

	public static LoginForm? Find(IReadOnlyList<FormField> fields, string strApp)
	{
		FormField? pass = fields.FirstOrDefault(f => f.IsFocused && IsPassword(f)) ??
			fields.FirstOrDefault(IsPassword);
		FormField? focus = fields.FirstOrDefault(f => f.IsFocused);
		// The focused field may be in another site's frame: that one is asked for
		if(pass != null && focus != null && !SameSite(pass, focus)) pass = fields.FirstOrDefault(f => IsPassword(f) && SameSite(f, focus));

		FormField? user;
		if(pass != null)
		{
			var before = fields.TakeWhile(f => f != pass).Where(f => SameSite(f, pass) && !IsPassword(f) && !IsOther(f)).ToList();
			user = before.LastOrDefault(IsUsername) ?? before.LastOrDefault();
		}
		else user = focus != null && IsUsername(focus) ? focus : focus == null ? fields.FirstOrDefault(IsUsername) : null; // First of two steps
		FormField? f = pass ?? user;
		if(f == null) return null;

		string? strUrl = null;
		if(!string.IsNullOrEmpty(f.Domain))
		{
			if(!LoginTarget.IsBrowser(strApp)) return null; // An app showing a website: neither can be trusted to say which
			// Not every browser says whether the page is encrypted; those that do are believed
			strUrl = (f.Scheme is "http" ? "http://" : "https://") + f.Domain;
			if(BrowserUrl.Host(strUrl) == null) return null;
		}
		else if(LoginTarget.IsBrowser(strApp)) return null; // Its own address bar and settings
		return new LoginForm { Username = user, Password = pass, Target = new LoginTarget(strApp, strUrl) };
	}

	private static bool SameSite(FormField a, FormField b) =>
		string.Equals(a.Domain ?? "", b.Domain ?? "", StringComparison.OrdinalIgnoreCase) && (a.Scheme ?? "") == (b.Scheme ?? "");

	private static bool Hint(FormField f, params string[] v) => f.Hints.Any(h => v.Contains(h, StringComparer.OrdinalIgnoreCase));
	private static bool Auto(FormField f, params string[] v) => f.HtmlAutocomplete.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(h => v.Contains(h, StringComparer.OrdinalIgnoreCase));

	/// <summary>Codes, cards and searches: never a username or password.</summary>
	private static bool IsOther(FormField f) =>
		Auto(f, "one-time-code", "cc-number", "cc-csc", "cc-exp", "cc-name") || Hint(f, "smsOTPCode", "creditCardNumber", "creditCardSecurityCode") ||
		f.HtmlType is "search" or "number" or "checkbox" or "radio" or "hidden" or "submit" || f.HtmlName.Contains("otp", StringComparison.OrdinalIgnoreCase);

	private static bool IsPassword(FormField f) => !IsOther(f) &&
		(Hint(f, "password", "current-password", "newPassword", "new-password") || Auto(f, "current-password", "new-password") || f.HtmlType == "password" || f.IsPasswordInput);

	private static bool IsUsername(FormField f) => !IsOther(f) && !IsPassword(f) &&
		(Hint(f, "username", "emailAddress", "email", "newUsername") || Auto(f, "username", "email") || f.HtmlType == "email" || f.IsEmailInput ||
		 new[] { "user", "login", "email" }.Any(s => f.HtmlName.Contains(s, StringComparison.OrdinalIgnoreCase)));

	/// <summary>The entries saved for whoever is asking, best first.</summary>
	public static List<PwEntry> Entries(PwDatabase pd, LoginTarget t)
	{
		if(t.Url != null) return BrowserUrl.Find(pd, t.Url, false);
		PwGroup? pgBin = OpenVault.Bin(pd);
		DateTime dtNow = DateTime.UtcNow;
		return pd.RootGroup.GetEntries(true)
			.Where(pe => !(pe.Expires && pe.ExpiryTime <= dtNow) && !OpenVault.IsIn(pe, pgBin) && Addresses(pe).Any(s => IsApp(s, t.App)))
			.OrderBy(pe => pe.Strings.ReadSafe(PwDefs.TitleField), StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	private static bool IsApp(string str, string strApp) => string.Equals(str.Trim().TrimEnd('/'), "androidapp://" + strApp, StringComparison.OrdinalIgnoreCase);

	public static IEnumerable<string> Addresses(PwEntry pe)
	{
		yield return pe.Strings.ReadSafe(PwDefs.UrlField);
		foreach(KeyValuePair<string, ProtectedString> kv in pe.Strings)
			if(kv.Key.StartsWith("KP2A_URL", StringComparison.Ordinal)) yield return Secrets.Read(kv.Value);
	}

	/// <summary>Writes down that the entry is for this app or site too.</summary>
	public static void Remember(PwEntry pe, LoginTarget t)
	{
		if(Addresses(pe).Any(s => string.Equals(s, t.Address, StringComparison.OrdinalIgnoreCase))) return;
		if(pe.Strings.GetSafe(PwDefs.UrlField).IsEmpty) { pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, t.Address)); return; }
		string strKey = "KP2A_URL";
		for(int i = 1; pe.Strings.Exists(strKey); ++i) strKey = "KP2A_URL_" + i;
		pe.Strings.Set(strKey, new ProtectedString(false, t.Address));
	}
}
