using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lockwren.Services;

// Collects every text in the app into Lockwren/Translations/en.json and
// checks each language file beside it. See Lockwren/Translations/README.md.
//
//   Lockwren.Strings            update en.json, then check the languages
//   Lockwren.Strings --check    change nothing; fail if en.json is out of date
//   Lockwren.Strings --list=f   also write every text with where it's used (TSV)
//
// Exits with 1 if anything needs fixing.

string strRoot = FindRoot();
string strTrlDir = Path.Combine(strRoot, "Lockwren", "Translations");
bool bCheck = args.Contains("--check");
string? strList = args.FirstOrDefault(a => a.StartsWith("--list=", StringComparison.Ordinal))?[7..];

var texts = new Texts();
int nErrors = 0;

// The app's code and XAML
foreach(string strFile in Directory.EnumerateFiles(Path.Combine(strRoot, "Lockwren"), "*.*", SearchOption.AllDirectories)
	.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
		!f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
	.OrderBy(f => f, StringComparer.Ordinal))
{
	string strRel = Path.GetRelativePath(strRoot, strFile).Replace('\\', '/');
	if(strFile.EndsWith(".cs", StringComparison.Ordinal))
		nErrors += Scan.CSharp(File.ReadAllText(strFile), strRel, texts);
	else if(strFile.EndsWith(".axaml", StringComparison.Ordinal))
		nErrors += Scan.Xaml(File.ReadAllText(strFile), strRel, texts);
}

// What Avalonia's controls show by themselves (Lang.TranslateAvalonia)
{
	string strLang = Path.Combine(strRoot, "Lockwren", "Services", "Lang.cs");
	foreach(Match m in Regex.Matches(File.ReadAllText(strLang), "\\(\"String\\w+\",\\s*\"((?:[^\"\\\\]|\\\\.)*)\"\\)"))
		texts.Add(Scan.Unescape(m.Groups[1].Value), null, "Avalonia (Lockwren/Services/Lang.cs)");
}

// KeePassLib's own messages (Lang.TranslateKeePassLib)
{
	string strKLRes = Path.Combine(strRoot, "KeePassLib", "Resources", "KLRes.Generated.cs");
	foreach(Match m in Regex.Matches(File.ReadAllText(strKLRes), "m_str(\\w+) =\\s*@\"((?:[^\"]|\"\")*)\";"))
		texts.Add(m.Groups[2].Value.Replace("\"\"", "\""), null, "KeePassLib KLRes." + m.Groups[1].Value);
}

// The plain icons' names and words (GenericIcons.All)
{
	string strIcons = Path.Combine(strRoot, "Lockwren", "Services", "GenericIcons.cs");
	foreach(Match m in Regex.Matches(File.ReadAllText(strIcons), "\\bnew\\(\"([a-z0-9-]+)\", \"((?:[^\"\\\\]|\\\\.)*)\""))
		texts.Add(Scan.Unescape(m.Groups[2].Value), null, "icon " + m.Groups[1].Value + " (Lockwren/Services/GenericIcons.cs)");
}
nErrors += texts.Errors;

// en.json: every text, in the order the code has them
string strEnPath = Path.Combine(strTrlDir, "en.json");
string strEn = texts.ToJson();
// Git can check it out with Windows line endings: those don't count
string strEnOld = File.Exists(strEnPath) ? File.ReadAllText(strEnPath).Replace("\r\n", "\n") : string.Empty;
if(strEn != strEnOld)
{
	if(bCheck) { Console.WriteLine("en.json is out of date: run dotnet run --project Tools/Lockwren.Strings"); ++nErrors; }
	else { File.WriteAllText(strEnPath, strEn, new UTF8Encoding(false)); Console.WriteLine("Updated en.json"); }
}
Console.WriteLine($"{texts.Count} texts ({texts.PluralCount} with counts)");

if(strList != null)
{
	var sb = new StringBuilder("text\tone form\tused in\n");
	foreach(Text t in texts.All)
		sb.Append(Tsv(t.Key)).Append('\t').Append(Tsv(t.One ?? "")).Append('\t').Append(string.Join("; ", t.Where)).Append('\n');
	File.WriteAllText(strList, sb.ToString(), new UTF8Encoding(false));
}

// The languages
foreach(string strFile in Directory.EnumerateFiles(strTrlDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
{
	string strCode = Path.GetFileNameWithoutExtension(strFile);
	if(strCode == "en") continue;
	nErrors += Check.Language(strCode, strFile, texts);
}

Console.WriteLine(nErrors == 0 ? "No problems" : $"{nErrors} problem(s)");
return (nErrors == 0) ? 0 : 1;

static string Tsv(string str) => str.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");

static string FindRoot()
{
	for(string? str = Directory.GetCurrentDirectory(); str != null; str = Path.GetDirectoryName(str))
		if(File.Exists(Path.Combine(str, "Lockwren.slnx"))) return str;
	throw new InvalidOperationException("Run this inside the Lockwren repository.");
}

internal sealed class Text
{
	public required string Key; // The English, or its "other" form for counts
	public string? One;         // The "one" form, for counts
	public List<string> Where = new();
}

internal sealed class Texts
{
	private readonly Dictionary<string, Text> m_d = new();
	private readonly List<Text> m_l = new();
	public int Errors;

	public int Count => m_l.Count;
	public int PluralCount => m_l.Count(t => t.One != null);
	public IEnumerable<Text> All => m_l;
	public Text? Get(string strKey) => m_d.TryGetValue(strKey, out Text? t) ? t : null;

	public void Add(string strKey, string? strOne, string strWhere)
	{
		if(strKey.Length == 0) { Console.WriteLine($"{strWhere}: empty text"); ++Errors; return; }
		if(m_d.TryGetValue(strKey, out Text? t))
		{
			if((t.One == null) != (strOne == null))
			{
				Console.WriteLine($"{strWhere}: “{strKey}” is used both with and without a count ({t.Where[0]})");
				++Errors;
			}
			else if((strOne != null) && (t.One != strOne))
			{
				Console.WriteLine($"{strWhere}: “{strKey}” has another one form than at {t.Where[0]}");
				++Errors;
			}
			t.Where.Add(strWhere);
			return;
		}
		t = new Text { Key = strKey, One = strOne };
		t.Where.Add(strWhere);
		m_d[strKey] = t;
		m_l.Add(t);
	}

	public string ToJson()
	{
		using var ms = new MemoryStream();
		using(var w = new Utf8JsonWriter(ms, new JsonWriterOptions
		{
			Indented = true, IndentCharacter = '\t', IndentSize = 1,
			Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
		}))
		{
			w.WriteStartObject();
			w.WriteString("_about", "Every text in Lockwren, made from the code by Tools/Lockwren.Strings. Don't edit: see README.md.");
			foreach(Text t in m_l)
			{
				if(t.One == null) w.WriteString(t.Key, t.Key);
				else
				{
					w.WriteStartObject(t.Key);
					w.WriteString("one", t.One);
					w.WriteString("other", t.Key);
					w.WriteEndObject();
				}
			}
			w.WriteEndObject();
		}
		return Encoding.UTF8.GetString(ms.ToArray()).Replace("\r\n", "\n") + "\n";
	}
}

internal static class Scan
{
	/// <summary>Finds T("...") and N(n, "...", "...") calls, skipping
	/// comments and other strings.</summary>
	public static int CSharp(string str, string strFile, Texts texts)
	{
		int nErrors = 0;
		int i = 0;
		while(i < str.Length)
		{
			char ch = str[i];
			if(ch == '/' && At(str, i + 1) == '/') { i = str.IndexOf('\n', i); if(i < 0) break; continue; }
			if(ch == '/' && At(str, i + 1) == '*') { i = str.IndexOf("*/", i + 2, StringComparison.Ordinal); if(i < 0) break; i += 2; continue; }
			if(ch == '"' || ch == '\'' || ((ch == '@' || ch == '$') && (At(str, i + 1) == '"' || At(str, i + 2) == '"')))
			{
				i = SkipLiteral(str, i);
				continue;
			}
			if(ch == 'T' || ch == 'N')
			{
				char chPrev = At(str, i - 1);
				bool bStart = !(char.IsLetterOrDigit(chPrev) || chPrev == '_' || chPrev == '.') ||
					(chPrev == '.' && i >= 5 && str.Substring(i - 5, 5) == "Lang.");
				int j = i + 1;
				if(bStart && !(char.IsLetterOrDigit(At(str, j)) || At(str, j) == '_'))
				{
					while(j < str.Length && char.IsWhiteSpace(str[j])) ++j;
					if(At(str, j) == '(')
					{
						string strWhere = $"{strFile}:{Line(str, i)}";
						nErrors += (ch == 'T') ? CallT(str, j + 1, strWhere, texts) : CallN(str, j + 1, strWhere, texts);
					}
				}
			}
			++i;
		}
		return nErrors;
	}

	private static int CallT(string str, int i, string strWhere, Texts texts)
	{
		i = SkipSpace(str, i);
		if(At(str, i) == '"')
		{
			texts.Add(ReadLiteral(str, ref i), null, strWhere);
			return 0;
		}
		if(At(str, i) == '$' || At(str, i) == '@')
		{
			Console.WriteLine($"{strWhere}: T() needs a plain string literal, not $\"...\" or @\"...\"");
			return 1;
		}
		return 0; // T(variable): Lang's own code
	}

	private static int CallN(string str, int i, string strWhere, Texts texts)
	{
		// The count: anything up to the first comma outside brackets
		int nDepth = 0;
		for(; i < str.Length; ++i)
		{
			char ch = str[i];
			if(ch == '"' || ch == '\'') { i = SkipLiteral(str, i) - 1; continue; }
			if(ch == '(' || ch == '[' || ch == '{') ++nDepth;
			else if(ch == ')' || ch == ']' || ch == '}') { if(nDepth-- == 0) return 0; }
			else if(ch == ',' && nDepth == 0) break;
		}
		i = SkipSpace(str, i + 1);
		if(At(str, i) != '"')
		{
			if(At(str, i) == '$' || At(str, i) == '@')
			{
				Console.WriteLine($"{strWhere}: N() needs plain string literals");
				return 1;
			}
			return 0; // N(long n, string strOne...): Lang's own code
		}
		string strOne = ReadLiteral(str, ref i);
		i = SkipSpace(str, i);
		if(At(str, i) != ',') { Console.WriteLine($"{strWhere}: N() needs two forms"); return 1; }
		i = SkipSpace(str, i + 1);
		if(At(str, i) != '"') { Console.WriteLine($"{strWhere}: N() needs plain string literals"); return 1; }
		string strOther = ReadLiteral(str, ref i);
		texts.Add(strOther, strOne, strWhere);
		return 0;
	}

	/// <summary>{l:T '...'} in XAML.</summary>
	public static int Xaml(string str, string strFile, Texts texts)
	{
		int nErrors = 0;
		foreach(Match m in Regex.Matches(str, @"\{l:T\s+'((?:[^'\\]|\\.)*)'\s*\}"))
			texts.Add(XmlDecode(Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")), null, $"{strFile}:{Line(str, m.Index)}");
		foreach(Match m in Regex.Matches(str, @"\{l:T\s+[^'\s]"))
		{
			Console.WriteLine($"{strFile}:{Line(str, m.Index)}: quote the text: {{l:T 'like this'}}");
			++nErrors;
		}
		return nErrors;
	}

	private static string XmlDecode(string str) => Regex.Replace(str, "&(#x[0-9A-Fa-f]+|#[0-9]+|amp|lt|gt|quot|apos);", m =>
	{
		string e = m.Groups[1].Value;
		return e switch
		{
			"amp" => "&", "lt" => "<", "gt" => ">", "quot" => "\"", "apos" => "'",
			_ => char.ConvertFromUtf32(e.StartsWith("#x") ? int.Parse(e[2..], NumberStyles.HexNumber) : int.Parse(e[1..]))
		};
	});

	private static char At(string str, int i) => (i >= 0 && i < str.Length) ? str[i] : '\0';
	private static int SkipSpace(string str, int i) { while(i < str.Length && char.IsWhiteSpace(str[i])) ++i; return i; }
	private static int Line(string str, int i) { int n = 1; for(int j = 0; j < i; ++j) if(str[j] == '\n') ++n; return n; }

	/// <summary>Index just past a string or char literal starting at i.</summary>
	private static int SkipLiteral(string str, int i)
	{
		bool bVerbatim = false;
		while(str[i] == '@' || str[i] == '$') { if(str[i] == '@') bVerbatim = true; ++i; }
		if(str[i] == '"' && At(str, i + 1) == '"' && At(str, i + 2) == '"') // Raw """..."""
		{
			int iEnd = str.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
			return (iEnd < 0) ? str.Length : iEnd + 3;
		}
		char chQuote = str[i++];
		while(i < str.Length)
		{
			char ch = str[i];
			if(!bVerbatim && ch == '\\') { i += 2; continue; }
			if(ch == chQuote)
			{
				if(bVerbatim && At(str, i + 1) == '"') { i += 2; continue; }
				return i + 1;
			}
			if(ch == '\n' && !bVerbatim) return i; // Unterminated
			++i;
		}
		return i;
	}

	private static string ReadLiteral(string str, ref int i)
	{
		int iStart = i;
		i = SkipLiteral(str, i);
		return Unescape(str.Substring(iStart + 1, i - iStart - 2));
	}

	public static string Unescape(string str)
	{
		if(str.IndexOf('\\') < 0) return str;
		var sb = new StringBuilder();
		for(int i = 0; i < str.Length; ++i)
		{
			if(str[i] != '\\' || i + 1 >= str.Length) { sb.Append(str[i]); continue; }
			char ch = str[++i];
			switch(ch)
			{
				case 'n': sb.Append('\n'); break;
				case 'r': sb.Append('\r'); break;
				case 't': sb.Append('\t'); break;
				case '0': sb.Append('\0'); break;
				case 'u': sb.Append((char)int.Parse(str.Substring(i + 1, 4), NumberStyles.HexNumber)); i += 4; break;
				case 'U': sb.Append(char.ConvertFromUtf32(int.Parse(str.Substring(i + 1, 8), NumberStyles.HexNumber))); i += 8; break;
				default: sb.Append(ch); break; // \" \' \\
			}
		}
		return sb.ToString();
	}
}

internal static class Check
{
	private static readonly Regex g_rxPlaceholder = new(@"(?<!\{)\{(\d+)(?:[,:][^}]*)?\}");

	private static SortedSet<string> Placeholders(string str) =>
		new(g_rxPlaceholder.Matches(str.Replace("{{", "").Replace("}}", "")).Select(m => m.Groups[1].Value));

	public static int Language(string strCode, string strFile, Texts texts)
	{
		var lProblems = new List<string>();
		int nTranslated = 0;
		string strName = Path.GetFileName(strFile);
		if(!Lang.Languages.Any(l => l.Code == strCode))
			lProblems.Add($"{strCode} isn't in Lang.Languages");

		JsonDocument doc;
		try
		{
			doc = JsonDocument.Parse(File.ReadAllText(strFile), new JsonDocumentOptions
				{ AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
		}
		catch(JsonException ex) { Console.WriteLine($"{strName}: not valid JSON: {ex.Message}"); return 1; }

		string[] vCategories = Lang.PluralCategories(strCode);
		// May "one" leave out the number? Only if it means exactly 1.
		bool bOneIsOne = Enumerable.Range(0, 200).All(n => (Lang.PluralCategory(strCode, n) == "one") == (n == 1));
		int nLeftover = 0;
		using(doc)
		{
			foreach(JsonProperty p in doc.RootElement.EnumerateObject())
			{
				if(p.Name.StartsWith('_')) continue;
				Text? t = texts.Get(p.Name);
				if(t == null) { ++nLeftover; continue; }
				SortedSet<string> sWanted = Placeholders(t.Key);
				if(t.One == null)
				{
					if(p.Value.ValueKind != JsonValueKind.String) { lProblems.Add($"“{Short(t.Key)}” needs a text, not forms"); continue; }
					string str = p.Value.GetString() ?? string.Empty;
					if(str.Length == 0) continue;
					CheckOne(t.Key, str, sWanted, false, lProblems);
				}
				else
				{
					if(p.Value.ValueKind != JsonValueKind.Object) { lProblems.Add($"“{Short(t.Key)}” needs the forms {string.Join(", ", vCategories)}"); continue; }
					var dForms = p.Value.EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetString() ?? string.Empty);
					foreach(string strCat in vCategories)
					{
						if(!dForms.TryGetValue(strCat, out string? str) || str.Length == 0) lProblems.Add($"“{Short(t.Key)}” has no “{strCat}” form");
						else CheckOne(t.Key, str, sWanted, strCat == "one" && bOneIsOne, lProblems);
					}
					foreach(string strCat in dForms.Keys.Except(vCategories))
						lProblems.Add($"“{Short(t.Key)}” has a form “{strCat}”, which {strCode} doesn't use");
				}
				++nTranslated;
			}
		}

		Console.WriteLine($"{strName}: {nTranslated} of {texts.Count} translated" +
			(nLeftover > 0 ? $", {nLeftover} no longer used" : "") +
			(lProblems.Count > 0 ? $", {lProblems.Count} problem(s):" : ""));
		foreach(string str in lProblems) Console.WriteLine("    " + str);
		return lProblems.Count;
	}

	private static void CheckOne(string strEnglish, string str, SortedSet<string> sWanted, bool bMayDropCount, List<string> lProblems)
	{
		SortedSet<string> sHave = Placeholders(str);
		var sNeed = new SortedSet<string>(sWanted);
		if(bMayDropCount) { sNeed.Remove("0"); sHave.Remove("0"); }
		if(!sNeed.SetEquals(sHave))
			lProblems.Add($"“{Short(strEnglish)}”: placeholders {Show(sHave)} instead of {Show(sNeed)}");
		// Auto-type syntax such as {USERNAME} or {TAB} is kept exactly
		var lNamed = g_rxNamed.Matches(strEnglish).Select(m => m.Value).Order().ToList();
		if(!lNamed.SequenceEqual(g_rxNamed.Matches(str).Select(m => m.Value).Order()))
			lProblems.Add($"“{Short(strEnglish)}”: keep {string.Join(" ", lNamed.DefaultIfEmpty("no {WORD}s"))} exactly as in English");
		if(IsFormat(strEnglish) && !IsFormat(str))
			lProblems.Add($"“{Short(strEnglish)}”: braces that aren't {{0}}-style placeholders (write {{{{ or }}}} for a brace)");
		if(str.Trim() != str && strEnglish.Trim() == strEnglish)
			lProblems.Add($"“{Short(strEnglish)}”: spaces at the start or end");
	}

	private static readonly Regex g_rxNamed = new(@"\{[A-Za-z][^{}]*\}");

	private static bool IsFormat(string str)
	{
		try { string.Format(CultureInfo.InvariantCulture, str, new object[10]); return true; }
		catch(FormatException) { return false; }
	}

	private static string Show(SortedSet<string> s) => s.Count == 0 ? "none" : string.Join(" ", s.Select(x => "{" + x + "}"));
	private static string Short(string str) => str.Length > 60 ? str[..57] + "..." : str;
}
