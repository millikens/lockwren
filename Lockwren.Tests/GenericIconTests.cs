using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using KeePassLib;
using KeePassLib.Security;
using SkiaSharp;

// The plain icons that come with Lockwren (GenericIcons)
internal static partial class Program
{
	private static Task PlainIconData()
	{
		Check(GenericIcons.All.Select(g => g.Id).Order(StringComparer.Ordinal).SequenceEqual(GenericIcons.Paths.Keys.Order(StringComparer.Ordinal)), "the drawings aren't those of the list: run Tools/Lockwren.Icons");
		foreach(GenericIcons.Generic g in GenericIcons.All)
		{
			byte[] pb = GenericIcons.Icon(g).ToPng();
			Check((EntryIcon.Load(pb)?.Background as ISolidColorBrush)?.Color == Colors.White, g.Id + " is empty, or can't be seen");
			// As Skia's own SVG reader has it
			using SKPath path = SKPath.ParseSvgPathData(GenericIcons.Paths[g.Id]);
			using var bmp = new SKBitmap(EntryIcon.KeptPixels, EntryIcon.KeptPixels);
			using(var c = new SKCanvas(bmp))
			using(var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 2, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, IsAntialias = true })
			{
				c.Scale(EntryIcon.KeptPixels / 24f);
				c.DrawPath(path, paint);
			}
			using SKBitmap drawn = SKBitmap.Decode(pb);
			int nOff = 0;
			for(int y = 0; y < bmp.Height; ++y)
				for(int x = 0; x < bmp.Width; ++x)
					if(Math.Abs(bmp.GetPixel(x, y).Alpha - drawn.GetPixel(x, y).Alpha) > 100) ++nOff;
			Check(nOff < 10, $"{g.Id} is drawn wrong: {nOff} pixels differ");
			Avalonia.Rect rc = ((GeometryDrawing)((DrawingImage)GenericIcons.Icon(g).Image).Drawing!).Geometry!.Bounds;
			Check(rc is { X: >= 0.9, Y: >= 0.9, Right: <= 23.1, Bottom: <= 23.1 } && Math.Max(rc.Width, rc.Height) > 9, $"{g.Id} is outside its box, or tiny: {rc}");
		}

		var brands = BrandLogos.Brands.SelectMany(b => b.Domains).ToHashSet();
		var sites = GenericIcons.Businesses.SelectMany(b => b.Sites.Split(' ')).ToList();
		Check(sites.Distinct().Count() == sites.Count, "a website is listed twice");
		foreach(string str in sites)
			Check(BrowserUrl.OwnNames(str).FirstOrDefault() == str && !brands.Contains(str), str + " isn't a site of its own, or is a brand's");

		try
		{
			foreach((string strCode, _) in Lang.Languages.Select(l => (l.Code, 0)))
			{
				Lang.Load(strCode);
				foreach(GenericIcons.Generic g in GenericIcons.All)
				{
					Check(g.Own.Length > 0 && g.Own.All(s => GenericIcons.Normalize(s).Length > 0), $"{strCode}: {g.Id} has no name, or an empty word");
					// What the user sees in the list also gets the icon in a title
					if(g.By != GenericIcons.By.Hand && strCode != "tlh") Check(GenericIcons.ByTitle(g.Name) == g, $"{strCode}: \"{g.Name}\" gets {GenericIcons.ByTitle(g.Name)?.Id}, not {g.Id}");
				}
				var same = GenericIcons.All.GroupBy(g => g.Name).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
				Check(same.Count == 0, $"{strCode}: two icons are called " + string.Join(", ", same));
			}
		}
		finally { Lang.Load("en"); }
		return Task.CompletedTask;
	}

	private static Task PlainIconMatching()
	{
		static void Titles(params (string Title, string? Id)[] v)
		{
			foreach((string strTitle, string? strId) in v)
				Check(GenericIcons.ByTitle(strTitle)?.Id == strId, $"{Lang.Code}: \"{strTitle}\" gets {GenericIcons.ByTitle(strTitle)?.Id ?? "none"}, not {strId ?? "none"}");
		}

		Titles(("Garage", "car-garage"), ("GARAGE DOOR", "car-garage"), ("Garage-door opener (left)", "car-garage"), ("Car window", "car-door"), ("My car", "car"), ("Car insurance", "umbrella"),
			("Amazon shopping", "shopping-cart"), ("Home Wi-Fi", "wifi"), ("home wifi", "wifi"), ("Home", "home"), ("Work email", "mail"), ("City Bank", "building-bank"), ("Bank account", "building-bank"),
			("Café", "coffee"), ("CAFE", "coffee"), ("Driver's license", "id"), ("Drivers license", "id"), ("Windows license key", "license"), ("Router\u00A0admin", "router"), ("2FA codes", "auth-2fa"),
			// Part of a word, a word that says little, or none at all
			("Oscar", null), ("Carmen", null), ("Bankruptcy", null), ("Doorway", null), ("Homer", null), ("Scatter", null), ("Google account", null), ("Netflix password", null), ("Key", null), ("App", null),
			("", null), (" -- ", null), ("Bill", null), ("\uD800", null), ("🚗", null), ("PayPal", null));
		Check(GenericIcons.ByTitle(new string('a', 100_000) + " car") == null, "a huge title is read to its end");

		try
		{
			Lang.Load("de");
			Titles(("Garagentor", "car-garage"), ("Zahnarzt Müller", "dental"), ("ZAHNARZT", "dental"), ("Strom", "bolt"), ("Garage door", "car-garage"), ("Stromboli", null));
			Lang.Load("fr");
			Titles(("Porte de garage", "car-garage"), ("Voiture", "car"), ("Assurance voiture", "umbrella"), ("L’assurance", "umbrella"), ("electricite", "bolt"), ("Boîte aux lettres", "mailbox"));
			Lang.Load("tr");
			Titles(("IŞIK", "bulb"), ("ışık", "bulb"), ("SİGORTA", "umbrella"));
			Lang.Load("ru");
			Titles(("Машина", "car"), ("Машинист", null), ("мой гараж", "car-garage"));
			// No spaces between words, but not just any place it occurs
			Lang.Load("ja");
			Titles(("三井住友銀行", "building-bank"), ("本", "book"), ("日本", null), ("ドローン", "drone"), ("住宅ローン", "building-estate"), ("ガスト", null), ("東京ガス", "flame"), ("ＷｉーＦｉ", null), ("Ｗｉ-Ｆｉ", "wifi"),
				("山田株式会社", null), ("クレジットカード", "credit-card"), ("ｶﾒﾗ", "camera"));
			Lang.Load("zh-Hans");
			Titles(("招商银行", "building-bank"), ("我的信用卡", "credit-card"), ("车库门", "car-garage"), ("中国移动公司", null));
		}
		finally { Lang.Load("en"); }
		Titles(("Garagentor", null), ("Garage", "car-garage"));

		foreach((string strUrl, string? strId) in new (string, string?)[]
		{
			("https://www.amazon.com/gp/css", "shopping-cart"), ("amazon.de", "shopping-cart"), ("https://console.aws.amazon.com", "cloud"), ("https://smile.amazon.co.uk", "shopping-cart"), ("https://outlook.live.com", "mail"), ("https://login.live.com", "app-window"),
			("https://amazon.com.example.org", null), ("https://notamazon.com", null), ("https://amazon.example.com", null), ("https://example.org/amazon.com", null), ("https://amazon.com@example.org", null), ("https://amazon.co", null),
			("https://\u0430mazon.com", null), ("https://bucket.s3.amazonaws.com", null), ("file://amazon.com/x", null), ("", null), ("https://10.0.0.1", null)
		})
			Check(GenericIcons.BySite(strUrl)?.Id == strId, $"{strUrl} gets {GenericIcons.BySite(strUrl)?.Id ?? "none"}, not {strId ?? "none"}");
		return Task.CompletedTask;
	}

	private static async Task PlainIconsShown()
	{
		using Disposer brands = MadeUpBrands();
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath) });
		string strPath = Create("plain-icons");
		PwDatabase pd = Open(strPath);
		void Add(string strTitle, string strUrl = "", string strNotes = "", PwUuid? pu = null)
		{
			PwEntry pe = NewEntry(strTitle);
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
			pe.Strings.Set(PwDefs.NotesField, new ProtectedString(false, strNotes));
			if(pu != null) pe.CustomIconUuid = pu;
			pd.RootGroup.AddEntry(pe, true);
		}
		var puOwn = new PwUuid(true);
		pd.CustomIcons.Add(new PwCustomIcon(puOwn, Png(32, 32, (_, _) => Colors.Navy)));
		Add("Garage door");
		Add("My cat", "https://www.amazon.com");
		Add("Garage bank", "https://circle.com");
		Add("Garage own", "https://www.amazon.com", "", puOwn);
		Add("Nothing", "https://example.org", "garage door, car, bank");
		pd.Save(null);
		byte[] pbBefore = File.ReadAllBytes(strPath);

		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);
		EntryIcon? Of(string str) => vm.Entries.First(e => e.Title == str).Icon;
		EntryIcon Plain(string strId) => GenericIcons.Icon(GenericIcons.All.Single(g => g.Id == strId));
		Check(Of("Garage door") == Plain("car-garage"), "no garage by the title");
		Check(Of("My cat") == Plain("shopping-cart"), "the website doesn't go before the title");
		Check(Of("Garage bank") == BrandLogos.For("https://circle.com"), "the logo doesn't go first");
		Check(Of("Garage own") is EntryIcon own && own != Plain("car-garage") && own != Plain("shopping-cart"), "the entry's own icon doesn't go first");
		Check(Of("Nothing") == null, "an icon for what's in the notes");

		// While typing, and Cancel brings the old one back
		IImage? Avatar() => Find<Image>(p, "AvatarIcon").Source;
		vm.SelectedEntry = vm.Entries.First(e => e.Title == "Nothing");
		await Task.Delay(50);
		BeginEdit(w);
		Find<TextBox>(p, "TitleBox").Text = "My dentist";
		await Task.Delay(50);
		Check(Avatar() == Plain("dental").Image, "no icon while the title is typed");
		Call(Host(w)!, "CancelEdit");
		await Task.Delay(50);
		Check(Avatar() == null, "Cancel kept the icon");

		async Task SetShow(bool b)
		{
			Call(w, "ShowSettingsAsync");
			Window d = await Dialog(w);
			d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ShowGenericBox").IsChecked = b;
			d.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			await Until(() => !d.IsVisible, "Settings didn't close");
			await Task.Delay(100);
		}
		Check(new AppSettings().ShowGenericIcons, "off at first");
		await SetShow(false);
		Check(!AppSettings.Load().ShowGenericIcons && Of("Garage door") == null && Of("My cat") == null && Of("Garage bank") != null && Of("Garage own") != null, "still shown, or something else went too");
		await SetShow(true);
		Check(AppSettings.Load().ShowGenericIcons && Of("Garage door") != null, "not shown again");

		Check(!vm.IsModified && vm.Database.CustomIcons.Count == 1 && File.ReadAllBytes(strPath).AsSpan().SequenceEqual(pbBefore), "the database was changed");
		await CloseWindow(w);
	}
}
