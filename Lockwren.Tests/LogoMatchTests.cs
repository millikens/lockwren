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

// Which entries get an imported logo. The brands and logos are made up (MadeUpBrands).
internal static partial class Program
{
	private static Task LogoMatching()
	{
		using Disposer brands = MadeUpBrands();
		Check(BrandLogos.For("https://circle.com") == null, "a logo without any imported");
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath), ["square"] = Logo(SquarePath) });
		EntryIcon? circle = BrandLogos.For("https://circle.com"), square = BrandLogos.For("https://shop.circle.com");
		if(circle == null || square == null || circle == square) throw new TestException("no logos, or the same for both");

		foreach(string str in new[] { "circle.com", "http://circle.com/", " HTTPS://WWW.Circle.COM/login?x=1 ", "https://a.b.circle.com:8443", "https://circle.com.",
			"https://user:pass@circle.com", "circle.com/shop.circle.com", "https://circle.example.com", "https://github.com/someone" })
			Check(BrandLogos.For(str) == circle, "no logo for " + str);
		foreach(string str in new[] { "https://shop.circle.com", "https://eu.shop.circle.com", "https://www.pythonanywhere.com" })
			Check(BrandLogos.For(str) == square, "not the most exact match for " + str);
		foreach(string str in new[] { "", " ", "https://", "circle", "com", "https://circle.example.org", "https://circle.com.example.org", "https://notcircle.com",
			"https://circle-com.example.org", "https://example.com", "https://circle.com@example.org", "https://example.org/circle.com", "https://example.org?u=circle.com",
			"https://example.org#circle.com", "https://circle.co", "https://c\u0456rcle.com", "https://192.168.1.1", "https://[::1]", "cmd://circle.com", "file://circle.com/x",
			"androidapp://com.circle", "{REF:A@I:00}", "https://someone.github.io", "https://pythonanywhere.com", "https://someone.pythonanywhere.com", "https://a..circle..com" })
			Check(BrandLogos.For(str) == null, "a logo for " + str);

		// A site under a public suffix isn't the owner's of the name above it, even if that's on the list
		BrandLogos.Brands = BrandLogos.Brands.Select(b => b.Slug == "square" ? b with { Domains = ["amazonaws.com"] } : b).ToList();
		Check(BrandLogos.For("https://made-up-portal.amazonaws.com") != null, "no logo for the owner's own site");
		Check(BrandLogos.For("https://s3.amazonaws.com") == null && BrandLogos.For("https://someone.s3.amazonaws.com") == null, "a logo for a site anyone can have");

		// In the brand's color, on what it stands out on, in its own 24 x 24 box
		static Color? Fill(EntryIcon i) => (((i.Image as DrawingImage)?.Drawing as GeometryDrawing)?.Brush as ISolidColorBrush)?.Color;
		static Color? Behind(EntryIcon i) => (i.Background as ISolidColorBrush)?.Color;
		Check(Fill(circle) == Color.Parse("#003366") && Behind(circle) == Colors.White, "a dark logo isn't its color on white");
		Check(Fill(square) == Color.Parse("#FFFC00") && Behind(square) != Colors.White, "a light logo isn't its color on dark");
		Check(square.Image.Size == new Avalonia.Size(24, 24), "a logo is stretched to its edges");

		// As SVG draws it: a smooth curve after a line starts straight out, and overlapping parts don't make holes
		static Geometry Shape(string str) => ((GeometryDrawing)((DrawingImage)EntryIcon.FromPath(str, Colors.Black).Image).Drawing!).Geometry!;
		foreach((string strSmooth, string strFull) in new[]
		{
			("M2 2c0 9 1 9 2 9h9s0 9 9 9V2z", "M2 2c0 9 1 9 2 9h9c0 0 0 9 9 9V2z"),
			("M2 2C2 11 3 11 4 11H13S13 20 22 20V2Z", "M2 2C2 11 3 11 4 11H13C13 11 13 20 22 20V2Z"),
			("M2 2q0 9 9 9h2t9 9V2z", "M2 2q0 9 9 9h2q0 0 9 9V2z"),
			("M2 2c0 9 1 9 5 9s9 9 15 9V2z", "M2 2c0 9 1 9 5 9c4 0 9 9 15 9V2z")
		})
			for(double x = 0.5; x < 24; ++x)
				for(double y = 0.5; y < 24; ++y)
					Check(Shape(strSmooth).FillContains(new Avalonia.Point(x, y)) == Shape(strFull).FillContains(new Avalonia.Point(x, y)), $"{strSmooth} is bent at {x}, {y}");
		Check(Shape("M2 2h14v14H2zM8 8h14v14H8z").FillContains(new Avalonia.Point(12, 12)), "a hole where two parts overlap");
		return Task.CompletedTask;
	}

	private static async Task LogosShown()
	{
		using Disposer brands = MadeUpBrands();
		var pickBefore = SettingsDialog.PickLogoFile;
		string strPath = Create("logos-shown");
		PwDatabase pd = Open(strPath);
		var puOwn = new PwUuid(true);
		var puBad = new PwUuid(true);
		pd.CustomIcons.Add(new PwCustomIcon(puOwn, Png(32, 32, (_, _) => Colors.Navy)));
		pd.CustomIcons.Add(new PwCustomIcon(puBad, new byte[] { 1, 2, 3 }));
		void Add(string strTitle, string strUrl, PwUuid puIcon)
		{
			PwEntry pe = NewEntry(strTitle);
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
			pe.CustomIconUuid = puIcon;
			pd.RootGroup.AddEntry(pe, true);
		}
		Add("Site", "https://www.circle.com", PwUuid.Zero);
		Add("Own icon", "https://circle.com", puOwn);
		Add("Damaged icon", "https://circle.com", puBad);
		Add("Lookalike", "https://circle.com.example.org", PwUuid.Zero);
		pd.Save(null);
		byte[] pbBefore = File.ReadAllBytes(strPath);

		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);
		try
		{
			EntryItem Item(string str) => vm.Entries.First(e => e.Title == str);
			IImage? Avatar() => Find<Image>(p, "AvatarIcon").Source;
			vm.SelectedEntry = Item("Site");
			await Task.Delay(50);
			Check(Item("Site").Icon == null && Avatar() == null, "a logo before any import");

			// Imported while the entry is on screen: shown at once
			SettingsDialog.PickLogoFile = _ => Task.FromResult<(string, Stream)?>(("made-up.zip",
				new MemoryStream(Zip(("icons/circle.svg", Svg(CirclePath)), ("icons/square.svg", Svg(SquarePath))))));
			var tShow = (Task)Call(w, "ShowSettingsAsync")!;
			Window d = await Dialog(w);
			foreach(string str in new[] { "ChooseLogosButton", "OK" })
			{
				d.GetVisualDescendants().OfType<Button>().Single(b => b.Name == str || b.Content as string == str).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
				await Task.Delay(150);
			}
			await tShow;
			await Task.Delay(100);

			EntryIcon circle = BrandLogos.For("https://circle.com")!, square = BrandLogos.For("https://shop.circle.com")!;
			Check(vm.SelectedEntry?.Title == "Site" && Avatar() == circle.Image, "details: no logo straight after importing");
			var row = (Control)Find<ListBox>((Control)Host(w)!, "EntryList").ContainerFromItem(Item("Site"))!;
			Check(row.GetVisualDescendants().OfType<Image>().Single().Source == circle.Image && Item("Site").ToString() == "Site", "list: no logo straight after importing");
			Check(Item("Own icon").Icon is EntryIcon own && own != circle, "a logo in place of the entry's own icon");
			Check(Item("Damaged icon").Icon == circle, "no logo where the entry's own icon is damaged");
			Check(Item("Lookalike").Icon == null, "a logo for a lookalike");

			// It follows the website while it's typed, and goes back on Cancel
			BeginEdit(w);
			Find<TextBox>(p, "UrlBox").Text = "https://shop.circle.com";
			await Task.Delay(50);
			Check(Avatar() == square.Image, "the logo doesn't follow the website being typed");
			Call(Host(w)!, "CancelEdit");
			await Task.Delay(50);
			Check(Avatar() == circle.Image, "the logo didn't come back after Cancel");

			// Nothing of this goes into the database
			Check(!vm.IsModified && vm.Database.CustomIcons.Count == 2 && Item("Site").Entry.CustomIconUuid.IsZero &&
				pbBefore.AsSpan().SequenceEqual(File.ReadAllBytes(strPath)), "the database was changed");
		}
		finally { SettingsDialog.PickLogoFile = pickBefore; }
		await CloseWindow(w);
	}

	private static async Task LogosOffAndRemoved()
	{
		using Disposer brands = MadeUpBrands();
		var pickBefore = SettingsDialog.PickLogoFile;
		string strPath = Create("logos-off");
		PwDatabase pd = Open(strPath);
		var puOwn = new PwUuid(true);
		pd.CustomIcons.Add(new PwCustomIcon(puOwn, Png(32, 32, (_, _) => Colors.Navy)));
		foreach(string str in new[] { "Site", "Own icon" })
		{
			PwEntry pe = NewEntry(str);
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, "https://circle.com"));
			if(str == "Own icon") pe.CustomIconUuid = puOwn;
			pd.RootGroup.AddEntry(pe, true);
		}
		pd.Save(null);
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath), ["square"] = Logo(SquarePath) });

		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);
		try
		{
			SettingsDialog.PickLogoFile = _ => Task.FromResult<(string, Stream)?>(("made-up.zip", new MemoryStream(Zip(("icons/square.svg", Svg(SquarePath))))));
			EntryItem Item(string str) => vm.Entries.First(e => e.Title == str);
			bool Shown() => Item("Site").Icon != null && Find<Image>(p, "AvatarIcon").Source != null;
			bool Hidden() => Item("Site").Icon == null && Find<Image>(p, "AvatarIcon").Source == null && Item("Own icon").Icon != null;
			Window d = null!;
			T Part<T>(string str) where T : Control => d.GetVisualDescendants().OfType<T>().Single(c => c.Name == str || (c as Button)?.Content as string == str);
			async Task Click(string str) { Part<Button>(str).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(150); }
			// Opens Settings, does something, and leaves with OK or Cancel
			async Task Settings(string strEnd, Func<Task> act)
			{
				var tShow = (Task)Call(w, "ShowSettingsAsync")!;
				d = await Dialog(w);
				await act();
				await Click(strEnd);
				await tShow;
				await Task.Delay(100);
			}
			Task SetShow(bool b) { Part<CheckBox>("ShowLogosBox").IsChecked = b; return Task.CompletedTask; }
			string State() => Part<TextBlock>("LogosState").Text!;

			vm.SelectedEntry = Item("Site");
			await Task.Delay(50);
			Check(Shown() && new AppSettings().ShowLogos, "logos aren't shown at first");

			// Off: hidden at once, but kept
			await Settings("Cancel", () => SetShow(false));
			Check(Shown(), "Cancel hid the logos");
			await Settings("OK", () => SetShow(false));
			Check(Hidden() && vm.SelectedEntry?.Title == "Site", "logos still shown, or the entry's own icon hidden");
			Check(!AppSettings.Load().ShowLogos && BrandLogos.All.Count == 2 && File.Exists(BrandLogos.FilePath), "not saved, or the logos were lost");
			await Settings("OK", () => { Check(Part<CheckBox>("ShowLogosBox").IsChecked == false, "the box doesn't show it's off"); return SetShow(true); });
			Check(Shown() && AppSettings.Load().ShowLogos, "logos not shown again");

			// Remove: only on OK
			await Settings("Cancel", async () =>
			{
				await Click("RemoveLogosButton");
				Check(State() == "Logos are removed when you click OK." && !Part<Button>("RemoveLogosButton").IsEnabled, "no word that they'll be removed");
			});
			Check(Shown() && File.Exists(BrandLogos.FilePath), "Cancel removed the logos");
			// Then another file: only its logos are left
			await Settings("OK", async () =>
			{
				await Click("RemoveLogosButton");
				await Click("ChooseLogosButton");
				Check(State() == "1 logo found. Click OK to keep it." && Part<Button>("RemoveLogosButton").IsEnabled, "the new file isn't taken after Remove");
			});
			Check(Hidden() && string.Join(" ", BrandLogos.All.Keys) == "square", "the old logos were kept");

			BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath) });
			vm.Reload();
			await Task.Delay(50);
			Check(Shown(), "no logo to remove");
			await Settings("OK", async () =>
			{
				await Click("RemoveLogosButton");
				// In use, so Windows won't delete it: said, and the window stays
				if(OperatingSystem.IsWindows())
				{
					using(File.Open(BrandLogos.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read)) await Click("OK");
					Check(d.IsVisible && BrandLogos.All.Count == 2 &&
						d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && (t.Text ?? "").Contains("Couldn't save")), "no word that the logos couldn't be removed");
				}
			});
			Check(Hidden() && BrandLogos.All.Count == 0 && !File.Exists(BrandLogos.FilePath), "not removed on OK");
			await Settings("Cancel", async () =>
			{
				Check(State() == "No logos imported yet." && !Part<Button>("RemoveLogosButton").IsEnabled, "Remove offered with nothing to remove");
				await Click("ChooseLogosButton"); // Thinking better of a file just chosen
				await Click("RemoveLogosButton");
				Check(State() == "No logos imported yet.", "a chosen file isn't let go");
			});
			Check(!vm.IsModified && vm.Database.CustomIcons.Count == 1, "the database was changed");
		}
		finally { SettingsDialog.PickLogoFile = pickBefore; }
		await CloseWindow(w);
	}
}
