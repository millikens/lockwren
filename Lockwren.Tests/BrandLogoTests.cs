using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.Services;
using Lockwren.Views;

// Importing a Simple Icons file. The logos here are made up: no real one is in the source.
internal static partial class Program
{
	private const string CirclePath = "M12 0a12 12 0 1 0 0 24 12 12 0 0 0 0-24z", SquarePath = "M2 2h20v20H2z";

	private const string TrianglePath = "M12 2l10 20H2z";

	private static BrandLogos.Logo Logo(string strPath, string strName = "Made up", string strHex = "00AA00") => new(strName, strHex, strPath);

	private static string Svg(string strPath) =>
		$"<svg role=\"img\" viewBox=\"0 0 24 24\" xmlns=\"http://www.w3.org/2000/svg\"><title>Made up</title><path d=\"{strPath}\"/></svg>";

	private static byte[] Zip(params (string Name, string Text)[] vFiles)
	{
		using var ms = new MemoryStream();
		using(var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
			foreach((string strName, string strText) in vFiles)
			{
				using Stream s = zip.CreateEntry(strName, CompressionLevel.Fastest).Open();
				s.Write(Encoding.UTF8.GetBytes(strText));
			}
		return ms.ToArray();
	}

	/// <summary>A list with two made-up brands, and a file of its own to keep
	/// logos in, until disposed.</summary>
	private static Disposer MadeUpBrands()
	{
		IReadOnlyList<BrandLogos.Brand> listBefore = BrandLogos.Brands;
		string strFileBefore = BrandLogos.FilePath;
		static string Sha(string str) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(str)));
		BrandLogos.Brands = new BrandLogos.Brand[]
		{
			new("circle", "Circle Bank", "003366", ["circle.example.com", "circle.com", "github.com"], Sha(CirclePath)),
			new("square", "Square Café", "FFFC00", ["shop.circle.com", "www.pythonanywhere.com"], Sha(SquarePath))
		};
		BrandLogos.FilePath = Path.Combine(Directory.CreateDirectory(Path.Combine(g_strDir, Guid.NewGuid().ToString("N"))).FullName, "logos.json");
		BrandLogos.Show = true;
		return new Disposer(() => { BrandLogos.Show = true; BrandLogos.Brands = listBefore; BrandLogos.FilePath = strFileBefore; });
	}

	private static async Task LogoFileChecks()
	{
		Check(BrandLogos.Brands.Count > 1000 && BrandLogos.Brands.All(b => b.Sha256.Length == 64 && b.Hex.Length == 6 && b.Domains.Count > 0), "the brand list isn't built in");
		Check(System.Text.RegularExpressions.Regex.IsMatch(BrandLogos.DownloadUri.AbsoluteUri,
			@"\Ahttps://github\.com/simple-icons/simple-icons/archive/refs/tags/\d+\.\d+\.\d+\.zip\z"), "wrong download address");

		using Disposer brands = MadeUpBrands();
		static async Task<string> Read(params (string, string)[] v) =>
			string.Join(" ", (await BrandLogos.ReadAsync(new MemoryStream(Zip(v)))).Keys.Order());

		Check(await Read(("simple-icons-1.2.3/icons/circle.svg", Svg(CirclePath)), ("simple-icons-1.2.3/icons/square.svg", Svg(SquarePath)),
			("simple-icons-1.2.3/README.md", "Hello")) == "circle square", "GitHub's file isn't read");
		Check(await Read(("icons/circle.svg", Svg(CirclePath))) == "circle", "a file without the outer folder isn't read");

		// Not on the list, another drawing, or another brand's
		Check(await Read(("icons/triangle.svg", Svg(CirclePath)), ("icons/circle.svg", Svg(SquarePath)), ("icons/square.svg", Svg(SquarePath + " "))) == "",
			"a logo was taken that isn't the one on the list");
		// With the file's own names and colors, every logo in it can be chosen. A website still gets only the one on the list
		static string Names(string str) => "[{\"title\":\"Tri & Angle+\",\"hex\":\"FF0000\"},{\"title\":\"Other\",\"slug\":\"circle\",\"hex\":\"00FF00\"}" + str + "]";
		foreach((string strFile, string strNames) in new[] { ("x/data/simple-icons.json", Names("")), ("x/_data/simple-icons.json", "{\"icons\":" + Names("") + "}") })
		{
			var v = new[] { (strFile, strNames), ("x/icons/triandangleplus.svg", Svg(TrianglePath)), ("x/icons/circle.svg", Svg(SquarePath)), ("x/icons/square.svg", Svg(SquarePath)), ("x/icons/nameless.svg", Svg(SquarePath)) };
			BrandLogos.Keep(await BrandLogos.ReadAsync(new MemoryStream(Zip(v))), true);
			BrandLogos.FilePath = BrandLogos.FilePath;
			Check(string.Join(", ", BrandLogos.Imported.Select(b => b.Name + " " + b.Hex)) == "Other 00FF00, Square Café FFFC00, Tri & Angle+ FF0000",
				"not every logo can be chosen: " + string.Join(", ", BrandLogos.Imported));
			Check(BrandLogos.Imported.All(b => BrandLogos.Icon(b) != null), "a logo can't be drawn");
			Check(BrandLogos.For("https://circle.com") == null && BrandLogos.For("https://shop.circle.com") != null, "a website got a drawing that isn't the one on the list, or lost its own");
		}
		// The one on the list stays when a file has it redrawn, and comes back when a file has it
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath) });
		Check(BrandLogos.For("https://circle.com") != null, "the right drawing didn't replace another");
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(SquarePath) });
		Check(BrandLogos.For("https://circle.com") != null, "a redrawn logo took the place of the one on the list");
		BrandLogos.Remove();
		// Names and colors are checked, and only drawings are taken
		var dOdd = await BrandLogos.ReadAsync(new MemoryStream(Zip(("data/simple-icons.json", Names(",5,{\"title\":7},{\"title\":\"a\",\"hex\":\"red\"},{\"title\":\"b\\u202Ec\\n\",\"slug\":\"b\",\"hex\":\"123456\"},{\"title\":\"" +
			new string('d', 101) + "\",\"slug\":\"d\",\"hex\":\"123456\"}")), ("icons/a.svg", Svg(SquarePath)), ("icons/b.svg", Svg(SquarePath)), ("icons/d.svg", Svg(SquarePath)), ("icons/triandangleplus.svg", Svg("M0 0<x>")))));
		Check(dOdd.Count == 1 && dOdd["b"].Name == "bc", "an odd name, color or drawing was taken: " + string.Join(", ", dOdd));
		Check(await Read(("data/simple-icons.json", "[{"), ("icons/circle.svg", Svg(CirclePath)), ("icons/a.svg", Svg(SquarePath))) == "circle", "damaged names keep the listed logos from being read");

		// Names that lead elsewhere
		Check(await Read(("../icons/../circle.svg", Svg(CirclePath)), ("a/b/icons/circle.svg", Svg(CirclePath)), ("/icons/circle.svg.exe", Svg(CirclePath)),
			("icons\\circle.svg", Svg(CirclePath)), ("icons/CIRCLE.svg", Svg(CirclePath))) == "", "a file was read from somewhere else");
		// One try for each brand, and nothing huge
		Check(await Read(("icons/circle.svg", "x"), ("icons/circle.svg", Svg(CirclePath))) == "", "a second file for the same brand was read");
		Check(await Read(("icons/circle.svg", Svg(CirclePath) + new string(' ', BrandLogos.MaxLogoBytes)), ("icons/square.svg", Svg(SquarePath))) == "square",
			"a huge logo was read, or kept the others from being read");
		Check(await Read(("icons/circle.svg", ""), ("icons/square.svg", "<path d=\"M2 2")) == "", "an unfinished logo was read");
		// Only the path is kept, whatever else the file has
		Dictionary<string, BrandLogos.Logo> dScript = await BrandLogos.ReadAsync(new MemoryStream(Zip(("icons/circle.svg", "<svg><script>alert(1)</script>" + Svg(CirclePath)))));
		Check(dScript.Single().Value.Path == CirclePath, "more than the path was kept");

		await Throws<InvalidDataException>(() => BrandLogos.ReadAsync(new MemoryStream("not a zip"u8.ToArray())));
		await Throws<InvalidDataException>(() => BrandLogos.ReadAsync(new MemoryStream(new byte[BrandLogos.MaxFileBytes + 1])));
		byte[] pb = Zip(("icons/circle.svg", Svg(CirclePath)), ("icons/square.svg", Svg(SquarePath)));
		await Throws<InvalidDataException>(() => BrandLogos.ReadAsync(new MemoryStream(pb[..(pb.Length / 2)])));
		// Damaged anywhere: refused or without that logo, never a wrong one or another kind of error
		for(int i = 0; i < pb.Length; ++i)
		{
			byte[] pbBad = (byte[])pb.Clone();
			pbBad[i] ^= 0x55;
			try
			{
				foreach((string strSlug, BrandLogos.Logo l) in await BrandLogos.ReadAsync(new MemoryStream(pbBad)))
					Check(l.Path == (strSlug == "circle" ? CirclePath : SquarePath), $"a wrong logo with byte {i} changed");
			}
			catch(InvalidDataException) { }
		}

		// Kept, added to, and checked again when read back
		Check(BrandLogos.All.Count == 0, "logos before any import");
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath) });
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["square"] = Logo(SquarePath) });
		BrandLogos.FilePath = BrandLogos.FilePath; // Forgets what's in memory
		Check(BrandLogos.All.Count == 2 && BrandLogos.All["circle"].Path == CirclePath, "logos not kept, or the earlier ones lost");
		Check(Directory.GetFiles(Path.GetDirectoryName(BrandLogos.FilePath)!).Length == 1, "a temporary file is left");
		File.WriteAllText(BrandLogos.FilePath, File.ReadAllText(BrandLogos.FilePath).Replace("M2 2h20", "M2 2h10"));
		BrandLogos.FilePath = BrandLogos.FilePath;
		Check(BrandLogos.For("https://circle.com") != null && BrandLogos.For("https://www.pythonanywhere.com") == null, "a drawing changed in Lockwren's own file is used for its website");
		foreach(string str in new[] { "{", "null", "[1]", "{\"circle\":null}", "{\"circle\":\"" + CirclePath + "\"}", "{\"circle\":{\"Name\":\"x\",\"Hex\":\"red\",\"Path\":\"M0 0\"}}", "{\"circle\":{}}" })
		{
			File.WriteAllText(BrandLogos.FilePath, str);
			BrandLogos.FilePath = BrandLogos.FilePath;
			Check(BrandLogos.All.Count == 0, "a damaged file isn't taken as empty: " + str);
		}
	}

	private static async Task LogoImportInSettings()
	{
		using Disposer brands = MadeUpBrands();
		var pickBefore = SettingsDialog.PickLogoFile;
		(MainWindow w, _, _) = await OpenWindow(Create("logos"));
		try
		{
			byte[]? pbFile = null;
			SettingsDialog.PickLogoFile = _ => Task.FromResult<(string, Stream)?>(pbFile == null ? null : ("made-up.zip", new MemoryStream(pbFile)));
			Window d = null!;
			async Task<Task> Show() { var t = (Task)Call(w, "ShowSettingsAsync")!; d = await Dialog(w); return t; }
			string State() => d.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "LogosState").Text!;
			bool Shows(string str) => d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && (t.Text ?? "").Contains(str));
			async Task Click(string strButton)
			{
				d.GetVisualDescendants().OfType<Button>().Single(b => b.Name == strButton || b.Content as string == strButton)
					.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
				await Task.Delay(150);
			}

			Task tShow = await Show();
			Check(State() == "No logos imported yet.", "wrong at first: " + State());
			await Click("ChooseLogosButton"); // Nothing chosen
			Check(State() == "No logos imported yet." && !Shows("found no logos"), "choosing no file changed something");
			foreach(byte[] pb in new[] { "not a zip"u8.ToArray(), Zip(("readme.txt", "Hello")) })
			{
				pbFile = pb;
				await Click("ChooseLogosButton");
				Check(Shows("found no logos it can use in made-up.zip"), "no word about a file without logos");
			}
			pbFile = Zip(("icons/circle.svg", Svg(CirclePath)), ("icons/square.svg", Svg(SquarePath)));
			await Click("ChooseLogosButton");
			Check(State() == "2 logos found. Click OK to keep them." && !Shows("found no logos"), "logos not found: " + State());
			await Click("Cancel");
			await tShow;
			Check(BrandLogos.All.Count == 0 && !File.Exists(BrandLogos.FilePath), "kept without OK");

			tShow = await Show();
			await Click("ChooseLogosButton");
			// It can't be written: said, and the window stays
			Directory.CreateDirectory(BrandLogos.FilePath);
			await Click("OK");
			Check(d.IsVisible && Shows("Couldn't save"), "no word that the logos couldn't be saved");
			Directory.Delete(BrandLogos.FilePath);
			await Click("OK");
			await tShow;
			Check(BrandLogos.All.Count == 2 && File.Exists(BrandLogos.FilePath), "not kept on OK");

			tShow = await Show();
			Check(State() == "2 logos imported.", "the imported logos aren't counted: " + State());
			await Click("Cancel");
			await tShow;
		}
		finally { SettingsDialog.PickLogoFile = pickBefore; }
		await CloseWindow(w);
	}
}
