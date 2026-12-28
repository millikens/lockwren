using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lockwren.Services;

/// <summary>
/// Brand logos from a Simple Icons file the user downloaded. Lockwren comes
/// with a list of brands only (Data/brands.json, made by Tools/Lockwren.Logos):
/// no drawings, and it never goes online for them.
///
/// Every logo in the file can be chosen by hand. A website gets one by itself
/// only if its brand is on the list and the drawing is the one the list was
/// made from, by its SHA-256: a changed file can't put a trusted logo on
/// another site. The file is untrusted, and nothing in it is unpacked to disk.
/// </summary>
internal static class BrandLogos
{
	/// <summary>The whole of Simple Icons is about 3.5 MB.</summary>
	internal const int MaxFileBytes = 16 * 1024 * 1024;
	/// <summary>The largest logo is 54 KB.</summary>
	internal const int MaxLogoBytes = 128 * 1024;
	/// <summary>There are about 3,500, of 5 MB together.</summary>
	private const int MaxLogos = 10_000, MaxAllLogos = 12 * 1024 * 1024, MaxNamesBytes = 4 * 1024 * 1024;

	private static readonly Regex g_rxLogoFile = new(@"\A(?:[^/]+/)?icons/([a-z0-9_]+)\.svg\z", RegexOptions.CultureInvariant);

	private static readonly Regex g_rxNamesFile = new(@"\A(?:[^/]+/)?_?data/simple-icons\.json\z", RegexOptions.CultureInvariant);
	private static readonly Regex g_rxHex = new(@"\A[0-9A-Fa-f]{6}\z", RegexOptions.CultureInvariant);
	private static readonly Regex g_rxPath = new(@"\A[MLHVCSQTAZmlhvcsqtaz0-9eE+\-., \t\r\n]+\z", RegexOptions.CultureInvariant);

	/// <summary>An imported logo: its name and color as the file has them, and
	/// its drawing, as the path data of a 24 × 24 picture.</summary>
	internal sealed record Logo(string Name, string Hex, string Path);
	internal sealed record Brand(string Slug, string Name, string Hex, List<string> Domains, string Sha256);
	private sealed record BrandList(string Version, List<Brand> Brands);

	private static readonly Lazy<BrandList> g_list = new(() =>
	{
		using Stream s = typeof(BrandLogos).Assembly.GetManifestResourceStream("brands.json")!;
		return JsonSerializer.Deserialize<BrandList>(s, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;
	});

	private static IReadOnlyList<Brand>? g_brands;
	private static Dictionary<string, Brand>? g_bySlug, g_byDomain;

	/// <summary>The brands. Set by the tests, which have no real logos.</summary>
	internal static IReadOnlyList<Brand> Brands
	{
		get => g_brands ?? g_list.Value.Brands;
		set { g_brands = value; g_bySlug = g_byDomain = null; Forget(); }
	}

	private static Dictionary<string, Brand> BySlug => g_bySlug ??= Brands.ToDictionary(b => b.Slug, StringComparer.Ordinal);
	private static Dictionary<string, Brand> ByDomain => g_byDomain ??=
		Brands.SelectMany(b => b.Domains, (b, str) => (Domain: str, Brand: b)).ToDictionary(x => x.Domain, x => x.Brand, StringComparer.Ordinal);

	/// <summary>Where a browser gets the file: the version the list was made
	/// from, as a logo redrawn since then wouldn't match.</summary>
	public static Uri DownloadUri => new("https://github.com/simple-icons/simple-icons/archive/refs/tags/" + g_list.Value.Version + ".zip");

	private static string g_strPath = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"Lockwren", "logos.json");

	/// <summary>Set by the tests, so they leave the user's file alone.</summary>
	internal static string FilePath
	{
		get => g_strPath;
		set { g_strPath = value; Forget(); }
	}

	private static Dictionary<string, Logo>? g_logos;
	private static HashSet<string>? g_matching; // Those that websites get by themselves
	/// <summary>The logos shown so far, by brand; entries share them.</summary>
	private static readonly Dictionary<string, EntryIcon?> g_icons = new(StringComparer.Ordinal);

	private static void Forget() { g_logos = null; g_matching = null; g_icons.Clear(); }

	/// <summary>Whether imported logos are shown. Off, they're kept, for when
	/// it's switched on again.</summary>
	public static bool Show { get; set; } = true;

	/// <summary>The imported logo for a website, or null if there's none. For
	/// the user interface's thread only.
	/// It's by the site's real name, from its end: paypal.com and
	/// www.paypal.com are PayPal's, paypal.example.com and paypal.com.example
	/// aren't. The most exact name wins, so music.youtube.com can have a logo
	/// of its own.</summary>
	public static EntryIcon? For(string strUrl)
	{
		if(!Show || All.Count == 0) return null;
		foreach(string str in BrowserUrl.OwnNames(strUrl))
			if(ByDomain.TryGetValue(str, out Brand? b) && Matching.Contains(b.Slug)) return Icon(b);
		return null;
	}

	private static HashSet<string> Matching => g_matching ??= All.Where(p => IsListed(p.Key, p.Value.Path)).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);

	/// <summary>Every imported logo, by name, to choose from. Those that no
	/// website gets by itself have no domains.</summary>
	internal static List<Brand> Imported => All
		.Select(p => Matching.Contains(p.Key) ? BySlug[p.Key] : new Brand(p.Key, p.Value.Name, p.Value.Hex, [], string.Empty))
		.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

	/// <summary>A brand's imported logo, or null if there's none.</summary>
	internal static EntryIcon? Icon(Brand b)
	{
		if(!All.ContainsKey(b.Slug)) return null;
		if(g_icons.TryGetValue(b.Slug, out EntryIcon? icon)) return icon;
#if LOCKWREN_ANDROID
		try { icon = EntryIcon.FromPath(All[b.Slug].Path, "#" + b.Hex); }
#else
		try { icon = EntryIcon.FromPath(All[b.Slug].Path, Avalonia.Media.Color.Parse("#" + b.Hex)); }
#endif
		catch(Exception) { } // It can't be drawn: the letter
		return g_icons[b.Slug] = icon;
	}

	/// <summary>The imported logos by their ID in Simple Icons. Empty if none
	/// were imported.</summary>
	internal static IReadOnlyDictionary<string, Logo> All => g_logos ??= Load();

	private static Dictionary<string, Logo> Load()
	{
		try
		{
			if(File.Exists(FilePath) && new FileInfo(FilePath).Length <= MaxFileBytes)
			{
				var d = JsonSerializer.Deserialize<Dictionary<string, Logo?>>(File.ReadAllText(FilePath));
				// Checked again: the file may have been changed
				if(d != null) return d.Where(p => p.Value is Logo l && l.Name != null && l.Hex != null && g_rxHex.IsMatch(l.Hex) && l.Path != null && g_rxPath.IsMatch(l.Path))
					.ToDictionary(p => p.Key, p => p.Value!, StringComparer.Ordinal);
			}
		}
		catch(Exception) { } // Damaged: as if there were none, until the next import
		return new Dictionary<string, Logo>(StringComparer.Ordinal);
	}

	/// <summary>Reads the logos from a Simple Icons ZIP file,
	/// keeping nothing yet. Empty if it has none. Throws InvalidDataException
	/// if it isn't a ZIP file or is too large.</summary>
	internal static async Task<Dictionary<string, Logo>> ReadAsync(Stream s)
	{
		// The size a stream says it has isn't relied on
		using var ms = new MemoryStream();
		byte[] pb = new byte[81920];
		for(int cb; (cb = await s.ReadAsync(pb)) > 0; )
		{
			if(ms.Length + cb > MaxFileBytes) throw new InvalidDataException();
			ms.Write(pb, 0, cb);
		}
		ms.Position = 0;
		return await Task.Run(() =>
		{
			try { return ReadZip(ms); }
			catch(Exception ex) when(ex is not InvalidDataException) { throw new InvalidDataException(ex.Message, ex); } // Damaged in some other way
		});
	}

	private static Dictionary<string, Logo> ReadZip(Stream s)
	{
		var d = new Dictionary<string, Logo>(StringComparer.Ordinal);
		var tried = new HashSet<string>(StringComparer.Ordinal);
		using var zip = new ZipArchive(s, ZipArchiveMode.Read);
		Dictionary<string, (string Name, string Hex)> names = ReadNames(zip);
		int cchAll = 0;
		foreach(ZipArchiveEntry e in zip.Entries)
		{
			// One try for each logo, so a file can't make this go on and on
			Match m = g_rxLogoFile.Match(e.FullName);
			if(!m.Success || tried.Count >= MaxLogos || cchAll > MaxAllLogos) continue;
			string strSlug = m.Groups[1].Value;
			// The list has the names and colors of its own brands
			bool bNamed = names.TryGetValue(strSlug, out (string Name, string Hex) n);
			if((!bNamed && !BySlug.ContainsKey(strSlug)) || !tried.Add(strSlug)) continue;
			string? strPath;
			try { strPath = ReadDrawing(e); }
			catch(Exception) { continue; } // This one is damaged, or encrypted; the others may not be
			if(strPath == null || !g_rxPath.IsMatch(strPath)) continue;
			cchAll += strPath.Length;
			if(IsListed(strSlug, strPath)) d[strSlug] = new Logo(BySlug[strSlug].Name, BySlug[strSlug].Hex, strPath);
			else if(bNamed) d[strSlug] = new Logo(n.Name, n.Hex, strPath);
		}
		return d;
	}

	/// <summary>The names and colors the file has for its logos, by ID. Empty
	/// if they can't be read; the brands on the list don't need them.</summary>
	private static Dictionary<string, (string Name, string Hex)> ReadNames(ZipArchive zip)
	{
		var d = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
		try
		{
			if(zip.Entries.FirstOrDefault(e => g_rxNamesFile.IsMatch(e.FullName)) is not ZipArchiveEntry e) return d;
			byte[] pb = new byte[MaxNamesBytes + 1];
			int cb;
			using(Stream s = e.Open()) cb = s.ReadAtLeast(pb, pb.Length, false);
			if(cb > MaxNamesBytes) return d;
			using JsonDocument doc = JsonDocument.Parse(pb.AsMemory(0, cb));
			// Versions before 14 have the list one level down
			JsonElement l = doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.GetProperty("icons") : doc.RootElement;
			static string? Text(JsonElement el, string strKey) =>
				el.TryGetProperty(strKey, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
			foreach(JsonElement el in l.EnumerateArray())
			{
				if(el.ValueKind != JsonValueKind.Object || Text(el, "title") is not string strTitle || Text(el, "hex") is not string strHex || !g_rxHex.IsMatch(strHex)) continue;
				// Nothing invisible, which could reverse or hide what's beside it
				string strName = string.Concat(strTitle.Where(c => !char.IsControl(c) &&
					char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))).Trim();
				if(strName.Length is > 0 and <= 100) d.TryAdd(Text(el, "slug") ?? Slug(strTitle), (strName, strHex));
			}
		}
		catch(Exception) { } // Damaged: what could be read
		return d;
	}

	/// <summary>A logo's ID, made from its name as Simple Icons does it.</summary>
	private static string Slug(string strTitle)
	{
		var sb = new StringBuilder(strTitle.ToLowerInvariant());
		foreach((string strFrom, string strTo) in new[] { ("+", "plus"), (".", "dot"), ("&", "and"), ("đ", "d"), ("ħ", "h"), ("ı", "i"), ("ĸ", "k"),
			("ŀ", "l"), ("ł", "l"), ("ß", "ss"), ("ŧ", "t"), ("ø", "o") }) sb.Replace(strFrom, strTo);
		return string.Concat(sb.ToString().Normalize(NormalizationForm.FormD).Where(char.IsAsciiLetterOrDigit));
	}

	/// <summary>The path data of the first path in an SVG file. No more is
	/// needed: whatever else the file has, only the path is kept.</summary>
	private static string? ReadDrawing(ZipArchiveEntry e)
	{
		byte[] pb = new byte[MaxLogoBytes + 1];
		int cb;
		using(Stream s = e.Open()) cb = s.ReadAtLeast(pb, pb.Length, false);
		if(cb > MaxLogoBytes) return null;
		string str = Encoding.UTF8.GetString(pb, 0, cb);

		const string Start = "<path d=\"";
		int i = str.IndexOf(Start, StringComparison.Ordinal);
		if(i < 0) return null;
		i += Start.Length;
		int iEnd = str.IndexOf('"', i);
		return iEnd < 0 ? null : str[i..iEnd];
	}

	private static bool IsListed(string strSlug, string? strPath) =>
		strPath != null && BySlug.TryGetValue(strSlug, out Brand? b) &&
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(strPath))) == b.Sha256;

	/// <summary>Keeps logos from ReadAsync on this computer, with those
	/// imported before or, with bReplace, instead of them. Throws if the file
	/// can't be written; then nothing has changed.</summary>
	internal static void Keep(IReadOnlyDictionary<string, Logo> logos, bool bReplace = false)
	{
		var d = new Dictionary<string, Logo>(StringComparer.Ordinal);
		if(!bReplace) foreach((string strSlug, Logo l) in All) d[strSlug] = l;
		foreach((string strSlug, Logo l) in logos)
		{
			// One redrawn since the list was made doesn't take the place of the
			// one that websites get
			if(d.TryGetValue(strSlug, out Logo? lOld) && IsListed(strSlug, lOld.Path) && !IsListed(strSlug, l.Path)) continue;
			d[strSlug] = l;
		}

		// Write beside it, then swap: a crash mid-write mustn't leave half a file
		string strTemp = FilePath + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			File.WriteAllText(strTemp, JsonSerializer.Serialize(d));
			File.Move(strTemp, FilePath, true);
		}
		catch(Exception)
		{
			try { File.Delete(strTemp); } catch(Exception) { }
			throw;
		}
		Forget();
		g_logos = d;
	}

	/// <summary>Deletes the imported logos from this computer. Throws if the
	/// file can't be deleted.</summary>
	public static void Remove()
	{
		if(File.Exists(FilePath)) File.Delete(FilePath);
		Forget();
	}
}
