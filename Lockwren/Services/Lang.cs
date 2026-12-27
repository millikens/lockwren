using System.Globalization;
using System.Reflection;
using System.Text.Json;
#if !LOCKWREN_ANDROID // The phone app has Android's own controls
using Avalonia;
#endif

namespace Lockwren.Services;

/// <summary>Lockwren's text in the user's language. The code and the XAML
/// are written in English, and the English text is the key: T("Cancel")
/// looks it up in Translations/&lt;code&gt;.json and falls back to English
/// when a language doesn't have it (yet). See Translations/README.md.</summary>
public static partial class Lang
{
	private static Dictionary<string, string> g_dText = new();
	private static Dictionary<string, Dictionary<string, string>> g_dPlural = new();

	/// <summary>The language in use, such as "de" or "pt-BR".</summary>
	public static string Code { get; private set; } = "en";

	/// <summary>The translation of an English text, or the text itself.</summary>
	public static string T(string strEnglish) => MacKeys ? ForMac(Lookup(strEnglish)) : Lookup(strEnglish);

	private static string Lookup(string strEnglish) =>
		g_dText.TryGetValue(strEnglish, out string? str) ? str : strEnglish;

	/// <summary>Shortcuts shown the Mac way, with ⌘ (Command) for Ctrl: on a
	/// Mac both work. Tests turn it on elsewhere.</summary>
	internal static bool MacKeys { get; set; } = OperatingSystem.IsMacOS();

	/// <summary>"Search all entries (Ctrl+F)" as a Mac shows it: (⌘F), also
	/// where the translation names the key its own way, such as Strg+F.</summary>
	private static string ForMac(string str)
	{
		if(!str.Contains('+')) return str;
		str = str.Replace("Ctrl+", "⌘");
		string strCtrl = Lookup("Ctrl");
		return strCtrl == "Ctrl" ? str : str.Replace(strCtrl + "+", "⌘");
	}

	/// <summary>T, then string.Format with the arguments ({0}, {1}...).</summary>
	public static string T(string strEnglish, params object?[] vArgs) =>
		Format(T(strEnglish), strEnglish, vArgs);

	/// <summary>A text that depends on a count, which is {0}; any further
	/// arguments are {1}, {2}... English has two forms, one and other; the
	/// translation has the forms its language needs (see PluralCategory).</summary>
	public static string N(long n, string strOne, string strOther, params object?[] vArgs)
	{
		object?[] vAll = new object?[vArgs.Length + 1];
		vAll[0] = n;
		vArgs.CopyTo(vAll, 1);

		string strEnglish = (n == 1) ? strOne : strOther;
		if(g_dPlural.TryGetValue(strOther, out Dictionary<string, string>? d) &&
			(d.TryGetValue(PluralCategory(Code, n), out string? str) || d.TryGetValue("other", out str)))
			return Format(str, strEnglish, vAll);
		return Format(strEnglish, strEnglish, vAll);
	}

	private static string Format(string strFormat, string strEnglish, object?[] vArgs)
	{
		try { return string.Format(CultureInfo.CurrentCulture, strFormat, vArgs); }
		catch(FormatException) // A broken translation mustn't stop the app
		{
			try { return string.Format(CultureInfo.CurrentCulture, strEnglish, vArgs); }
			catch(FormatException) { return strEnglish; }
		}
	}

	/// <summary>A short date such as "19 Dec 2026" (or "19 Dec" without the
	/// year), with the month as the system's region writes it. Regions that
	/// put the year first (Japanese, Chinese, Hungarian...) get their own
	/// order, such as 2026年12月19日.</summary>
	public static string ShortDate(DateTime dt, bool bYear = true)
	{
		DateTimeFormatInfo f = CultureInfo.CurrentCulture.DateTimeFormat;
		if(f.ShortDatePattern.TrimStart().StartsWith('y'))
		{
			string strPattern = bYear ? f.LongDatePattern : f.MonthDayPattern;
			// Long dates can name the weekday: leave it out
			strPattern = System.Text.RegularExpressions.Regex.Replace(strPattern, @"\s*,?\s*d{4}\s*,?\s*", " ").Trim();
			return dt.ToString(strPattern, f);
		}
		return dt.ToString(bYear ? "d MMM yyyy" : "d MMM", f);
	}

	/// <summary>Names such as "Password, Notes", with the comma this language
	/// lists things with: 、 in Japanese and Chinese.</summary>
	public static string List(IEnumerable<string> items) => string.Join(Code == "ja" || Code.StartsWith("zh") ? "、" : ", ", items);

	/// <summary>A shortcut such as "Ctrl+N" with the key names this language's
	/// keyboards print: Strg+N in German. The shortcut box in Settings reads
	/// these too (WinHotkey.Parse).</summary>
	public static string Keys(string strShortcut) => MacKeys ? strShortcut.Replace("Shift+", "⇧").Replace("Ctrl+", "⌘") :
		System.Text.RegularExpressions.Regex.Replace(strShortcut, @"\b(Ctrl|Shift)\b", m => m.Value == "Ctrl" ? T("Ctrl") : T("Shift"));

#if !LOCKWREN_ANDROID
	/// <summary>The file picker's "All files" choice, in the user's language
	/// (Avalonia's own says "All").</summary>
	public static Avalonia.Platform.Storage.FilePickerFileType AllFiles => new(T("All files"))
	{
		Patterns = new[] { "*.*" },
		AppleUniformTypeIdentifiers = new[] { "public.item" },
		MimeTypes = new[] { "*/*" }
	};
#endif

	/// <summary>The language to use: the one chosen in Settings, else the
	/// system's, else English.</summary>
	public static string Resolve(string? strChosen, CultureInfo ciSystem)
	{
		if(!string.IsNullOrEmpty(strChosen))
		{
			foreach(var l in Languages)
				if(string.Equals(l.Code, strChosen, StringComparison.OrdinalIgnoreCase)) return l.Code;
		}

		for(CultureInfo ci = ciSystem; !string.IsNullOrEmpty(ci.Name); ci = ci.Parent)
		{
			string strName = ci.Name;
			foreach(var l in Languages)
				if(string.Equals(l.Code, strName, StringComparison.OrdinalIgnoreCase)) return l.Code;

			switch(strName.ToLowerInvariant())
			{
				case "pt": return "pt-BR"; // "pt" on its own is Brazil's
				case "no": case "nn": return "nb";
				case "zh-cn": case "zh-sg": return "zh-Hans";
			}
			if(strName.StartsWith("pt-", StringComparison.OrdinalIgnoreCase)) return "pt-PT";
			if(strName.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)) return "en"; // Traditional: not yet
		}
		return "en";
	}

	/// <summary>Switches to a language (a code from Languages). Call before
	/// any window is made: text is looked up when it's shown.</summary>
	public static void Load(string strCode)
	{
		var dText = new Dictionary<string, string>();
		var dPlural = new Dictionary<string, Dictionary<string, string>>();
		if(strCode != "en")
		{
			try
			{
				using Stream? s = typeof(Lang).Assembly.GetManifestResourceStream("Translations." + strCode + ".json");
				if(s == null) strCode = "en";
				else Parse(s, dText, dPlural);
			}
			catch(Exception) { strCode = "en"; dText.Clear(); dPlural.Clear(); } // Unreadable: English
		}

		g_dText = dText;
		g_dPlural = dPlural;
		Code = strCode;

		TranslateKeePassLib();
#if !LOCKWREN_ANDROID
		TranslateAvalonia();
#endif
	}

	/// <summary>Reads a language file: "English": "translation", or for
	/// texts with a count, "English other form": { "one": ..., "other": ... }.
	/// Keys starting with "_" are notes, not text.</summary>
	internal static void Parse(Stream s, Dictionary<string, string> dText,
		Dictionary<string, Dictionary<string, string>> dPlural)
	{
		using JsonDocument doc = JsonDocument.Parse(s, new JsonDocumentOptions
			{ AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
		foreach(JsonProperty p in doc.RootElement.EnumerateObject())
		{
			if(p.Name.StartsWith('_')) continue;
			if(p.Value.ValueKind == JsonValueKind.String)
			{
				string? str = p.Value.GetString();
				if(!string.IsNullOrEmpty(str)) dText[p.Name] = str;
			}
			else if(p.Value.ValueKind == JsonValueKind.Object)
			{
				var d = new Dictionary<string, string>();
				foreach(JsonProperty f in p.Value.EnumerateObject())
				{
					string? str = (f.Value.ValueKind == JsonValueKind.String) ? f.Value.GetString() : null;
					if(!string.IsNullOrEmpty(str)) d[f.Name] = str;
				}
				if(d.Count > 0) dPlural[p.Name] = d;
			}
		}
	}

	/// <summary>KeePassLib's own messages (such as a wrong master key), which
	/// reach the user as exception messages. They're in the language files
	/// like any other text, keyed by their English.</summary>
	private static void TranslateKeePassLib()
	{
		var d = new Dictionary<string, string>();
		foreach(PropertyInfo pi in typeof(KeePassLib.Resources.KLRes).GetProperties(BindingFlags.Public | BindingFlags.Static))
		{
			if(pi.PropertyType != typeof(string)) continue;
			if(!g_dEnglishKLRes.TryGetValue(pi.Name, out string? strEnglish))
			{
				strEnglish = pi.GetValue(null) as string;
				if(strEnglish == null) continue;
				g_dEnglishKLRes[pi.Name] = strEnglish; // Before any translation
			}
			d[pi.Name] = T(strEnglish);
		}
		KeePassLib.Resources.KLRes.SetTranslatedStrings(d);
	}
	private static readonly Dictionary<string, string> g_dEnglishKLRes = new();

#if !LOCKWREN_ANDROID
	/// <summary>The few texts Avalonia's controls show by themselves, such
	/// as a text box's Cut, Copy and Paste.</summary>
	private static void TranslateAvalonia()
	{
		Application? app = Application.Current;
		if(app == null) return;
		foreach(var (strKey, strEnglish) in g_vAvaloniaText)
			app.Resources[strKey] = T(strEnglish);
	}
	private static readonly (string Key, string English)[] g_vAvaloniaText =
	{
		("StringTextFlyoutCutText", "Cut"),
		("StringTextFlyoutCopyText", "Copy"),
		("StringTextFlyoutPasteText", "Paste"),
		("StringDatePickerDayText", "day"),
		("StringDatePickerMonthText", "month"),
		("StringDatePickerYearText", "year"),
		("StringTimePickerHourText", "hour"),
		("StringTimePickerMinuteText", "minute"),
		("StringScrollBarScrollHere", "Scroll Here"),
		("StringScrollBarTop", "Top"),
		("StringScrollBarBottom", "Bottom"),
		("StringScrollBarPageUp", "Page Up"),
		("StringScrollBarPageDown", "Page Down"),
		("StringScrollBarScrollUp", "Scroll Up"),
		("StringScrollBarScrollDown", "Scroll Down")
	};
#endif
}

#if !LOCKWREN_ANDROID
/// <summary>Translated text in XAML: Text="{l:T 'Open a database'}". Quote
/// the text, and write an apostrophe in it as \'.</summary>
public sealed class TExtension : Avalonia.Markup.Xaml.MarkupExtension
{
	public TExtension(string strText) { Text = strText; }

	public string Text { get; set; }

	public override object ProvideValue(IServiceProvider sp) => Lang.T(Text);
}

/// <summary>A shortcut in XAML: ToolTip.Tip="{l:Keys 'Ctrl+N'}", see Lang.Keys.</summary>
public sealed class KeysExtension : Avalonia.Markup.Xaml.MarkupExtension
{
	public KeysExtension(string strShortcut) { Shortcut = strShortcut; }

	public string Shortcut { get; set; }

	public override object ProvideValue(IServiceProvider sp) => Lang.Keys(Shortcut);
}
#endif
