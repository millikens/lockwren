using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lockwren.Services;

// Builds Lockwren/Data/brands.json from logos.txt (which logo, for which
// websites) and a copy of Simple Icons. The drawings themselves stay out: only a
// fingerprint of each is kept. Never goes online. See README.md.
//
//   Lockwren.Logos <simple-icons folder>   write brands.json
//   Lockwren.Logos --check                 change nothing; fail if the two don't fit
//
// Exits with 1 if anything needs fixing.

string strRoot = FindRoot();
string strListPath = Path.Combine(strRoot, "Tools", "Lockwren.Logos", "logos.txt");
string strDataPath = Path.Combine(strRoot, "Lockwren", "Data", "brands.json");
if(args.Length != 1) { Console.WriteLine("Usage: Lockwren.Logos <simple-icons folder> | --check"); return 1; }

int nErrors = 0;
void Error(string str) { Console.WriteLine("ERROR " + str); ++nErrors; }

if(!PublicSuffix.Loaded) { Error("the public suffix list is missing"); return 1; }
SortedDictionary<string, List<string>> list = ReadList();

if(args[0] == "--check") Check();
else Build(args[0]);

Console.WriteLine($"{list.Count} brands, {list.Values.Sum(v => v.Count)} domains, {nErrors} errors");
return nErrors == 0 ? 0 : 1;

SortedDictionary<string, List<string>> ReadList()
{
	var d = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
	var owners = new Dictionary<string, string>(StringComparer.Ordinal);
	int nLine = 0;
	foreach(string strLine in File.ReadLines(strListPath))
	{
		++nLine;
		string str = strLine.Trim();
		if(str.Length == 0 || str[0] == '#') continue;
		string[] v = str.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		string strSlug = v[0];
		if(v.Length < 2) { Error($"line {nLine}: {strSlug} has no domain"); continue; }
		if(!d.TryAdd(strSlug, [.. v[1..]])) { Error($"line {nLine}: {strSlug} is listed twice"); continue; }
		foreach(string strDomain in v[1..])
		{
			if(!Regex.IsMatch(strDomain, @"\A([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z][a-z0-9-]*[a-z0-9]\z"))
				Error($"line {nLine}: {strDomain} isn't a plain lower-case domain");
			else if(PublicSuffix.IsPublicSuffix(strDomain))
				Error($"line {nLine}: anyone can have a site under {strDomain}");
			if(!owners.TryAdd(strDomain, strSlug)) Error($"line {nLine}: {strDomain} already belongs to {owners[strDomain]}");
		}
	}
	return d;
}

void Build(string strSource)
{
	using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(strSource, "data", "simple-icons.json")));
	using JsonDocument docPkg = JsonDocument.Parse(File.ReadAllText(Path.Combine(strSource, "package.json")));
	var icons = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
	foreach(JsonElement e in doc.RootElement.EnumerateArray())
		icons[e.TryGetProperty("slug", out JsonElement s) ? s.GetString()! : Slug(e.GetProperty("title").GetString()!)] = e;

	var logos = new List<Logo>();
	foreach((string strSlug, List<string> vDomains) in list)
	{
		string strSvg = Path.Combine(strSource, "icons", strSlug + ".svg");
		if(!icons.TryGetValue(strSlug, out JsonElement e) || !File.Exists(strSvg)) { Error($"{strSlug}: not in Simple Icons"); continue; }

		// Only logos without a license of their own, or in the public domain:
		// others ask for a notice, or forbid changes or commercial use
		string? strLicense = e.TryGetProperty("license", out JsonElement l) ? l.GetProperty("type").GetString() : null;
		if(strLicense is not (null or "CC0-1.0")) { Error($"{strSlug}: its license is {strLicense}"); continue; }

		// Every icon is one path in a 24 x 24 box; anything else isn't taken
		Match m = Regex.Match(File.ReadAllText(strSvg).Trim(),
			"\\A<svg role=\"img\" viewBox=\"0 0 24 24\" xmlns=\"http://www.w3.org/2000/svg\"><title>[^<]*</title><path d=\"([^\"]+)\"/></svg>\\z");
		if(!m.Success) { Error($"{strSlug}: not a single 24 x 24 path"); continue; }

		// The fingerprint is of the path alone, so line ends don't matter
		logos.Add(new Logo(strSlug, e.GetProperty("title").GetString()!, e.GetProperty("hex").GetString()!, vDomains,
			Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(m.Groups[1].Value)))));
	}
	if(nErrors > 0) return;

	// One logo a line, so a change shows as one
	var sb = new StringBuilder("{\n");
	sb.Append("\"source\": ").Append(Json("https://github.com/simple-icons/simple-icons")).Append(",\n");
	sb.Append("\"version\": ").Append(Json(docPkg.RootElement.GetProperty("version").GetString()!)).Append(",\n");
	sb.Append("\"brands\": [\n");
	sb.AppendJoin(",\n", logos.Select(x => JsonSerializer.Serialize(x, Options())));
	sb.Append("\n]\n}\n");
	File.WriteAllText(strDataPath, sb.ToString(), new UTF8Encoding(false));
	Console.WriteLine($"Wrote {strDataPath} ({new FileInfo(strDataPath).Length / 1024} KB)");
	Check();
}

void Check()
{
	if(!File.Exists(strDataPath)) { Error("Lockwren/Data/brands.json is missing"); return; }
	using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(strDataPath));
	var logos = doc.RootElement.GetProperty("brands").Deserialize<List<Logo>>(Options())!;
	var bySlug = logos.ToDictionary(x => x.Slug, StringComparer.Ordinal);
	foreach((string strSlug, List<string> vDomains) in list)
		if(!bySlug.Remove(strSlug, out Logo? x) || !x.Domains.SequenceEqual(vDomains)) Error($"{strSlug}: brands.json is out of date");
	foreach(string strSlug in bySlug.Keys) Error($"{strSlug}: in brands.json but not in logos.txt");
	foreach(Logo x in logos)
	{
		if(x.Name.Length == 0 || !Regex.IsMatch(x.Hex, @"\A[0-9A-F]{6}\z")) Error($"{x.Slug}: bad name or color");
		if(!Regex.IsMatch(x.Sha256, @"\A[0-9a-f]{64}\z")) Error($"{x.Slug}: bad fingerprint");
	}
}

static JsonSerializerOptions Options() => new()
{
	PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
	Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
};

static string Json(string str) => JsonSerializer.Serialize(str);

// As Simple Icons makes a file name from a title (titleToSlug in its sdk.mjs)
static string Slug(string strTitle)
{
	string str = strTitle.ToLowerInvariant();
	foreach((string strFrom, string strTo) in new[] { ("+", "plus"), (".", "dot"), ("&", "and"), ("đ", "d"), ("ħ", "h"),
		("ı", "i"), ("ĸ", "k"), ("ŀ", "l"), ("ł", "l"), ("ß", "ss"), ("ŧ", "t"), ("ø", "o") })
		str = str.Replace(strFrom, strTo, StringComparison.Ordinal);
	return Regex.Replace(str.Normalize(NormalizationForm.FormD), "[^a-z0-9]", string.Empty);
}

static string FindRoot()
{
	for(DirectoryInfo? di = new(AppContext.BaseDirectory); di != null; di = di.Parent)
		if(File.Exists(Path.Combine(di.FullName, "Lockwren.slnx"))) return di.FullName;
	throw new UnreachableException("Run this from Lockwren's source folder");
}

internal sealed record Logo(string Slug, string Name, string Hex, List<string> Domains, string Sha256);
