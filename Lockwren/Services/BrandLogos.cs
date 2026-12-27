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
/// The file is untrusted. Nothing in it is unpacked to disk, only files named
/// after a brand on the list are read, and a drawing is kept only if it's the
/// one the list was made from, by its SHA-256.
/// </summary>
internal static class BrandLogos
{
	/// <summary>The whole of Simple Icons is about 3.5 MB.</summary>
	internal const int MaxFileBytes = 16 * 1024 * 1024;
	/// <summary>The largest logo is 54 KB.</summary>
	internal const int MaxLogoBytes = 128 * 1024;

	private static readonly Regex g_rxLogoFile = new(@"\A(?:[^/]+/)?icons/([a-z0-9_]+)\.svg\z", RegexOptions.CultureInvariant);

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

	private static Dictionary<string, string>? g_logos;
	/// <summary>The logos shown so far, by brand; entries share them.</summary>
	private static readonly Dictionary<string, EntryIcon?> g_icons = new(StringComparer.Ordinal);

	private static void Forget() { g_logos = null; g_icons.Clear(); }

	/// <summary>Whether imported logos are shown. Off, they're kept, for when
	/// it's switched on again.</summary>
	public static bool Show { get; set; } = true;

	/// <summary>The imported logo for a website, or null if there's none. For
	/// the user interface's thread only.
	/// It's by the site's real name, from its end: paypal.com and
	/// www.paypal.com are PayPal's, paypal.example.com and paypal.com.example
	/// aren't. The most exact name wins, so music.youtube.com can have a logo
	/// of its own. It stops at a public suffix: anyone can have a site under
	/// one, whoever owns the name above it.</summary>
	public static EntryIcon? For(string strUrl)
	{
		if(!Show || All.Count == 0 || BrowserUrl.Host(strUrl) is not string strHost) return null;
		strHost = strHost.TrimEnd('.');
		while(!PublicSuffix.IsPublicSuffix(strHost))
		{
			if(ByDomain.TryGetValue(strHost, out Brand? b) && All.ContainsKey(b.Slug)) return Icon(b);
			strHost = strHost[(strHost.IndexOf('.') + 1)..];
		}
		return null;
	}

	/// <summary>The brands with an imported logo, by name, to choose from.</summary>
	internal static List<Brand> Imported => Brands.Where(b => All.ContainsKey(b.Slug)).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

	/// <summary>A brand's imported logo, or null if there's none.</summary>
	internal static EntryIcon? Icon(Brand b)
	{
		if(!All.ContainsKey(b.Slug)) return null;
		if(g_icons.TryGetValue(b.Slug, out EntryIcon? icon)) return icon;
		try { icon = EntryIcon.FromPath(All[b.Slug], Avalonia.Media.Color.Parse("#" + b.Hex)); }
		catch(Exception) { } // It can't be drawn: the letter
		return g_icons[b.Slug] = icon;
	}

	/// <summary>The imported logos: each brand's drawing, as the path data of
	/// a 24 × 24 picture. Empty if none were imported.</summary>
	public static IReadOnlyDictionary<string, string> All => g_logos ??= Load();

	private static Dictionary<string, string> Load()
	{
		try
		{
			if(File.Exists(FilePath) && new FileInfo(FilePath).Length <= MaxFileBytes)
			{
				var d = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
				// Checked again: the file may have been changed, or the list since
				if(d != null) return d.Where(p => IsListed(p.Key, p.Value)).ToDictionary(StringComparer.Ordinal);
			}
		}
		catch(Exception) { } // Damaged: as if there were none, until the next import
		return new Dictionary<string, string>(StringComparer.Ordinal);
	}

	/// <summary>Reads the logos on the list from a Simple Icons ZIP file,
	/// keeping nothing yet. Empty if it has none. Throws InvalidDataException
	/// if it isn't a ZIP file or is too large.</summary>
	public static async Task<Dictionary<string, string>> ReadAsync(Stream s)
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

	private static Dictionary<string, string> ReadZip(Stream s)
	{
		var d = new Dictionary<string, string>(StringComparer.Ordinal);
		var tried = new HashSet<string>(StringComparer.Ordinal);
		using var zip = new ZipArchive(s, ZipArchiveMode.Read);
		foreach(ZipArchiveEntry e in zip.Entries)
		{
			// One try for each brand, so a file can't make this go on and on
			Match m = g_rxLogoFile.Match(e.FullName);
			if(!m.Success || !BySlug.ContainsKey(m.Groups[1].Value) || !tried.Add(m.Groups[1].Value)) continue;
			string? strPath;
			try { strPath = ReadDrawing(e); }
			catch(Exception) { continue; } // This one is damaged, or encrypted; the others may not be
			if(strPath != null && IsListed(m.Groups[1].Value, strPath)) d[m.Groups[1].Value] = strPath;
		}
		return d;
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
	public static void Keep(IReadOnlyDictionary<string, string> logos, bool bReplace = false)
	{
		var d = new Dictionary<string, string>(StringComparer.Ordinal);
		if(!bReplace) foreach((string strSlug, string strPath) in All) d[strSlug] = strPath;
		foreach((string strSlug, string strPath) in logos) d[strSlug] = strPath;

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
