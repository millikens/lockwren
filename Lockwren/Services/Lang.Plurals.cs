namespace Lockwren.Services;

// The languages and their plural rules: no Avalonia or KeePassLib here, as
// Tools/Lockwren.Strings uses this file too.
public static partial class Lang
{
	/// <summary>The languages Lockwren comes in: code, and the language's
	/// own name for itself.</summary>
	public static readonly (string Code, string Name)[] Languages =
	{
		("en", "English"),
		("cs", "Čeština"),
		("da", "Dansk"),
		("de", "Deutsch"),
		("es", "Español"),
		("eo", "Esperanto"),
		("fr", "Français"),
		("hr", "Hrvatski"),
		("it", "Italiano"),
		("sw", "Kiswahili"),
		("hu", "Magyar"),
		("nl", "Nederlands"),
		("nb", "Norsk bokmål"),
		("pl", "Polski"),
		("pt-BR", "Português (Brasil)"),
		("pt-PT", "Português (Portugal)"),
		("ro", "Română"),
		("sk", "Slovenčina"),
		("fi", "Suomi"),
		("sv", "Svenska"),
		("tlh", "tlhIngan Hol"), // Klingon, for fun
		("tr", "Türkçe"),
		("el", "Ελληνικά"),
		("bg", "Български"),
		("ru", "Русский"),
		("uk", "Українська"),
		("ja", "日本語"),
		("zh-Hans", "简体中文")
	};

	/// <summary>Which plural form a count takes in a language, by the
	/// Unicode CLDR rules for whole numbers: "one", "few", "many" or "other"
	/// (and "two" in Slovenian, which Lockwren doesn't have yet).</summary>
	public static string PluralCategory(string strCode, long n)
	{
		long n10 = Math.Abs(n) % 10, n100 = Math.Abs(n) % 100;
		switch(strCode)
		{
			case "ja": case "zh-Hans":
			case "tlh": // Klingon nouns take no plural ending after a number
				return "other";
			case "fr": case "pt-BR":
				return (n == 0 || n == 1) ? "one" : "other";
			case "cs": case "sk":
				return (n == 1) ? "one" : ((n >= 2 && n <= 4) ? "few" : "other");
			case "pl":
				if(n == 1) return "one";
				return (n10 >= 2 && n10 <= 4 && !(n100 >= 12 && n100 <= 14)) ? "few" : "many";
			case "ru": case "uk":
				if(n10 == 1 && n100 != 11) return "one";
				return (n10 >= 2 && n10 <= 4 && !(n100 >= 12 && n100 <= 14)) ? "few" : "many";
			case "hr":
				if(n10 == 1 && n100 != 11) return "one";
				return (n10 >= 2 && n10 <= 4 && !(n100 >= 12 && n100 <= 14)) ? "few" : "other";
			case "ro":
				if(n == 1) return "one";
				return (n == 0 || (n100 >= 1 && n100 <= 19)) ? "few" : "other"; // 0, 2-19, 101-119...
			default: // English and most of Europe
				return (n == 1) ? "one" : "other";
		}
	}

	/// <summary>The plural forms a language's file gives for each counted text.</summary>
	public static string[] PluralCategories(string strCode) => strCode switch
	{
		"ja" or "zh-Hans" or "tlh" => new[] { "other" },
		"cs" or "sk" or "hr" or "ro" => new[] { "one", "few", "other" },
		"pl" or "ru" or "uk" => new[] { "one", "few", "many" },
		_ => new[] { "one", "other" }
	};
}
