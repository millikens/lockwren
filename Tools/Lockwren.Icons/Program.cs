using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

// Writes Lockwren/Data/icons.json: the drawings of the icons that are listed in
// Lockwren/Services/GenericIcons.cs, from a copy of Tabler Icons.
//
//   Lockwren.Icons <tabler-icons folder>

if(args.Length != 1 || !Directory.Exists(Path.Combine(args[0], "icons", "outline")))
{
	Console.WriteLine("Usage: Lockwren.Icons <tabler-icons folder>");
	return 1;
}
string strRoot = Directory.GetCurrentDirectory();
while(!File.Exists(Path.Combine(strRoot, "Lockwren.slnx")))
	strRoot = Path.GetDirectoryName(strRoot) ?? throw new InvalidOperationException("Run this inside the Lockwren repository.");

string strVersion = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[0], "package.json"))).RootElement.GetProperty("version").GetString()!;
var icons = new SortedDictionary<string, string>(StringComparer.Ordinal);
int nErrors = 0;
foreach(Match m in Regex.Matches(File.ReadAllText(Path.Combine(strRoot, "Lockwren", "Services", "GenericIcons.cs")), "\\bnew\\(\"([a-z0-9-]+)\", \""))
{
	string strId = m.Groups[1].Value, strFile = Path.Combine(args[0], "icons", "outline", strId + ".svg");
	if(strId.StartsWith("brand-", StringComparison.Ordinal) || !File.Exists(strFile))
	{
		Console.WriteLine(strId + (File.Exists(strFile) ? " is a brand's logo" : " isn't in Tabler Icons"));
		++nErrors;
		continue;
	}
	string strSvg = Regex.Replace(File.ReadAllText(strFile), "<!--.*?-->", string.Empty, RegexOptions.Singleline);
	// A dot this small is filled by its own outline
	strSvg = Regex.Replace(strSvg, "(<path d=\"M[0-9. ]+(?:a\\.5 \\.5 0 1 0 -?1 0){2}\") fill=\"currentColor\" />", "$1 />");
	// Lines only, all alike, so the path data says everything
	MatchCollection paths = Regex.Matches(strSvg, "<path d=\"([MLHVCSQTAZmlhvcsqtaz0-9eE+\\-., ]+)\" />");
	if(paths.Count == 0 || paths.Count != Regex.Count(strSvg, "<(?!/|svg\\b)") || !strSvg.Contains("viewBox=\"0 0 24 24\"") || !strSvg.Contains("stroke-width=\"2\""))
	{
		Console.WriteLine(strId + " isn't drawn the way Lockwren draws it");
		++nErrors;
		continue;
	}
	icons[strId] = string.Concat(paths.Select(p => FromStart(p.Groups[1].Value)));
}
if(nErrors > 0) return 1;

using var ms = new MemoryStream();
using(var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, IndentCharacter = '\t', IndentSize = 1, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
{
	w.WriteStartObject();
	w.WriteString("_about", "From Tabler Icons, MIT license (ThirdParty/Tabler/LICENSE), by Tools/Lockwren.Icons. Don't edit.");
	w.WriteString("version", strVersion);
	w.WriteStartObject("icons");
	foreach((string strId, string strPath) in icons) w.WriteString(strId, strPath);
	w.WriteEndObject();
	w.WriteEndObject();
}
File.WriteAllText(Path.Combine(strRoot, "Lockwren", "Data", "icons.json"), Encoding.UTF8.GetString(ms.ToArray()) + "\n");
Console.WriteLine($"{icons.Count} icons from Tabler Icons {strVersion}");
return 0;

// A path can start with a relative move, which counts from the origin only as
// long as it's the first. Points that follow it are lines from there.
static string FromStart(string str)
{
	const string Number = @"[+-]?(?:\d+\.?\d*|\.\d+)";
	Match m = Regex.Match(str, @"\Am\s*(" + Number + @")\s*,?\s*(" + Number + @")[\s,]*");
	if(!m.Success) return str;
	string strRest = str[m.Length..];
	return $"M{m.Groups[1].Value} {m.Groups[2].Value}" + (strRest.Length > 0 && !char.IsAsciiLetter(strRest[0]) ? "l" : "") + strRest;
}
