using Avalonia;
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

// Giving an entry an icon in the editor. The pictures are made here.
internal static partial class Program
{
	private static async Task IconPictures()
	{
		static SKBitmap Read(byte[]? pb) => SKBitmap.Decode(pb ?? throw new TestException("a good picture is refused"));
		// Red, green, blue and black quarters, to see which way up it is
		static byte[] Quarters(int w, int h, SKEncodedImageFormat fmt)
		{
			using var bmp = new SKBitmap(w, h);
			using(var c = new SKCanvas(bmp))
				foreach((int x, int y, SKColor col) in new[] { (0, 0, SKColors.Red), (1, 0, SKColors.Lime), (0, 1, SKColors.Blue), (1, 1, SKColors.Black) })
					using(var paint = new SKPaint { Color = col }) c.DrawRect(x * w / 2f, y * h / 2f, w / 2f, h / 2f, paint);
			return SKImage.FromBitmap(bmp).Encode(fmt, 100).ToArray();
		}
		static string At(SKBitmap b, double x, double y)
		{
			SKColor c = b.GetPixel((int)(x * b.Width), (int)(y * b.Height));
			return c.Alpha < 20 ? "-" : c.Red > 200 && c.Green < 60 ? "R" : c.Green > 200 && c.Red < 60 ? "G" : c.Blue > 200 && c.Red < 60 ? "B" : c.Red + c.Green + c.Blue < 90 ? "K" : c.ToString();
		}
		static string Corners(SKBitmap b) => At(b, 0.25, 0.25) + At(b, 0.75, 0.25) + At(b, 0.25, 0.75) + At(b, 0.75, 0.75);

		foreach(SKEncodedImageFormat fmt in new[] { SKEncodedImageFormat.Png, SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Webp })
		{
			byte[] pb = IconPicture.Make(Quarters(600, 600, fmt))!;
			using SKBitmap b = Read(pb);
			Check(b.Width == 128 && b.Height == 128 && Corners(b) == "RGBK", $"{fmt}: {b.Width} × {b.Height}, {Corners(b)}");
			Check(EntryIcon.Load(pb) != null && pb.AsSpan().SequenceEqual(IconPicture.Make(Quarters(600, 600, fmt))), $"{fmt}: not shown, or not the same each time");
		}
		using(SKBitmap b = Read(IconPicture.Make(Quarters(20, 20, SKEncodedImageFormat.Png)))) Check(b.Width == 20 && b.Height == 20, "a small picture is made larger");
		// Kept in shape, in the middle of a square
		using(SKBitmap b = Read(IconPicture.Make(Quarters(400, 200, SKEncodedImageFormat.Png))))
			Check(b.Width == 128 && b.Height == 128 && At(b, 0.25, 0.1) == "-" && At(b, 0.25, 0.9) == "-" && At(b, 0.25, 0.35) == "R" && At(b, 0.75, 0.65) == "K", "a wide picture is stretched or off center");
		using(SKBitmap b = Read(IconPicture.Make(Quarters(2000, 2, SKEncodedImageFormat.Png)))) Check(b.Width == 128 && b.Height == 128, "a very wide picture");

		// GIF and BMP, by hand: one red pixel
		byte[] pbGif = Convert.FromHexString("47494638396101000100800000FF0000FFFFFF2C00000000010001000002024401003B");
		byte[] pbBmp = Convert.FromHexString("424D3A0000000000000036000000280000000100000001000000010018000000000004000000000000000000000000000000000000000000FF00");
		foreach(byte[] pb in new[] { pbGif, pbBmp }) using(SKBitmap b = Read(IconPicture.Make(pb))) Check(At(b, 0, 0) == "R", "GIF or BMP: " + At(b, 0, 0));

		// A photo's note of which way up it goes (EXIF, 1 to 8): the picture's corners in each case
		byte[] pbJpeg = Quarters(64, 64, SKEncodedImageFormat.Jpeg);
		string[] vUpright = { "RGBK", "GRKB", "KBGR", "BKRG", "RBGK", "BRKG", "KGBR", "GKRB" };
		for(int i = 1; i <= 8; ++i)
		{
			byte[] pbExif = Convert.FromHexString("FFE1002245786966000049492A00080000000100120103000100000000000000" + "00000000");
			pbExif[28] = (byte)i;
			byte[] pbTurned = pbJpeg[..2].Concat(pbExif).Concat(pbJpeg[2..]).ToArray();
			byte[] pbIcon = IconPicture.Make(pbTurned)!;
			using SKBitmap b = Read(pbIcon);
			Check(Corners(b) == vUpright[i - 1], $"orientation {i}: {Corners(b)}, not {vUpright[i - 1]}");
			Check(pbIcon.AsSpan().IndexOf("Exif"u8) < 0 && pbIcon.AsSpan().IndexOf("eXIf"u8) < 0, "the photo's notes are kept");
		}

		// Not a picture, cut short, empty, or claiming to be huge
		byte[] pbPng = Quarters(64, 64, SKEncodedImageFormat.Png);
		Check(IconPicture.Make("<svg/>"u8.ToArray()) == null && IconPicture.Make(Array.Empty<byte>()) == null, "something else is taken for a picture");
		// Cut short: refused, unless only what follows the last of the picture is missing
		byte[] pbWhole = IconPicture.Make(pbPng)!;
		for(int i = 0; i < pbPng.Length; ++i)
			Check(IconPicture.Make(pbPng[..i]) is not byte[] pb || (i > pbPng.Length - 24 && pb.AsSpan().SequenceEqual(pbWhole)), $"part of a picture, cut off after {i} bytes, is used");
		Check(IconPicture.Make(pbJpeg[..(pbJpeg.Length / 2)]) == null, "half a photo is used");
		for(int i = 0; i < pbPng.Length; ++i) { byte[] pb = (byte[])pbPng.Clone(); pb[i] ^= 0x55; IconPicture.Make(pb); } // Whatever comes out, no exception
		byte[] pbHuge = (byte[])pbBmp.Clone();
		BitConverter.GetBytes(15000).CopyTo(pbHuge, 18);
		BitConverter.GetBytes(15000).CopyTo(pbHuge, 22);
		Check(IconPicture.Make(pbHuge) == null, "a picture that says it's huge is read");
		Check(await IconPicture.ReadAsync(new MemoryStream(new byte[IconPicture.MaxFileBytes + 1])) == null, "too large a file is read");
		Check(await IconPicture.ReadAsync(new MemoryStream(pbPng)) != null, "a good file is refused");
	}

	private static async Task IconInEditor()
	{
		var pickBefore = EntryPanel.PickPicture;
		using Disposer brands = MadeUpBrands();
		string strPath = Create("icon-edit");
		PwDatabase pd = Open(strPath);
		foreach(string str in new[] { "One", "Two" }) pd.RootGroup.AddEntry(NewEntry(str), true);
		pd.Save(null);
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);
		try
		{
			byte[]? pbFile = Png(300, 300, (_, _) => Colors.Navy);
			EntryPanel.PickPicture = _ => Task.FromResult<(string, Stream)?>(pbFile == null ? null : ("photo.png", new MemoryStream(pbFile)));
			EntryItem Item(string str) => vm.Entries.First(e => e.Title == str);
			IImage? Avatar() => Find<Image>(p, "AvatarIcon").Source;
			async Task Menu(string strItem)
			{
				var b = Find<Button>(p, "IconButton");
				b.Flyout!.ShowAt(b);
				await Task.Delay(100);
				var item = (MenuItem)((MenuFlyout)b.Flyout).Items.OfType<MenuItem>().Single(m => m.Name == strItem);
				Check(item.IsEnabled && item.IsVisible, strItem + " can't be used");
				item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
				b.Flyout.Hide();
				await Task.Delay(300);
			}
			async Task Edit(string str) { vm.SelectedEntry = Item(str); await Task.Delay(50); BeginEdit(w); await Task.Delay(50); }
			async Task Save() { p.Save(); await Task.Delay(100); }
			int Icons() => vm.Database.CustomIcons.Count;

			// Shown while editing, stored only on Save
			await Edit("One");
			var button = Find<Button>(p, "IconButton");
			button.Flyout!.ShowAt(button);
			await Task.Delay(100);
			Check(Find<MenuItem>(p, "IconPickItem").IsVisible && !Find<MenuItem>(p, "IconAutomaticItem").IsEnabled, "no icons to choose from, or something to undo");
			button.Flyout.Hide();
			await Menu("IconFileItem");
			Check(Avatar() != null && Icons() == 0 && p.HasUnsavedEdit, "not shown, or stored before Save");
			Call(Host(w)!, "CancelEdit");
			await Task.Delay(50);
			Check(Avatar() == null && Icons() == 0 && Item("One").Entry.History.UCount == 0 && !vm.IsModified, "Cancel kept it");

			await Edit("One");
			await Menu("IconFileItem");
			await Save();
			PwEntry peOne = Item("One").Entry;
			Check(Icons() == 1 && peOne.CustomIconUuid.Equals(vm.Database.CustomIcons[0].Uuid) && Avatar() != null && Item("One").IconImage != null, "not kept on Save");
			Check(peOne.History.UCount == 1 && string.Join(" ", EntryHistory.Changes(peOne, peOne.History.GetAt(0))) == "Icon", "history doesn't say the icon changed");

			// The same again changes nothing; another entry shares it
			await Edit("One");
			await Menu("IconFileItem");
			Check(!p.HasUnsavedEdit, "the same picture counts as a change");
			await Save();
			await Edit("Two");
			await Menu("IconFileItem");
			await Save();
			Check(Icons() == 1 && peOne.History.UCount == 1 && Item("Two").Entry.CustomIconUuid.Equals(peOne.CustomIconUuid), "the same picture is stored twice");

			// Nothing chosen, or no picture: as it was
			await Edit("One");
			pbFile = null;
			await Menu("IconFileItem");
			Check(!Find<TextBlock>(p, "ErrorText").IsVisible && !p.HasUnsavedEdit, "choosing no file did something");
			foreach(byte[] pb in new[] { "not a picture"u8.ToArray(), Png(20, 20, (_, _) => Colors.Transparent) })
			{
				pbFile = pb;
				await Menu("IconFileItem");
				Check(Find<TextBlock>(p, "ErrorText") is { IsVisible: true, Text: string str } && str.StartsWith("Lockwren can't use “photo.png” as an icon.") && !p.HasUnsavedEdit && Avatar() != null,
					"no word about a file that isn't a picture, or the icon was lost");
			}

			// Back to automatic, and then to the version before
			await Menu("IconAutomaticItem");
			Check(Avatar() == null && p.HasUnsavedEdit, "the letter isn't shown for the automatic icon");
			await Save();
			Check(peOne.CustomIconUuid.IsZero && Item("One").Icon == null && Icons() == 1, "still has its own icon, or the other entry lost it");
			EntryHistory.Restore(peOne, peOne.History.GetAt(1), vm.Database);
			Check(!peOne.CustomIconUuid.IsZero && vm.Database.GetCustomIconIndex(peOne.CustomIconUuid) >= 0, "restoring doesn't bring the icon back");

			// A new entry
			Call(Host(w)!, "OnNewEntry", null, new RoutedEventArgs());
			await Task.Delay(50);
			Check(!p.HasUnsavedEdit && Avatar() == null, "a new entry starts with an icon");
			pbFile = Png(50, 50, (_, _) => Colors.Red);
			await Menu("IconFileItem");
			Check(p.HasUnsavedEdit, "a new entry's icon would be lost without asking");
			Find<TextBox>(p, "TitleBox").Text = "Three";
			await Save();
			Check(Icons() == 2 && Item("Three").IconImage != null, "a new entry's icon wasn't kept");

			await Until(() => !vm.IsModified, "not saved");
		}
		finally { EntryPanel.PickPicture = pickBefore; }
		await CloseWindow(w);
		PwDatabase pdNow = Open(strPath);
		Check(pdNow.CustomIcons.Count == 2 && pdNow.CustomIcons.All(c => EntryIcon.Load(c.ImageDataPng) != null) &&
			pdNow.RootGroup.GetEntries(true).Count(e => pdNow.GetCustomIconIndex(e.CustomIconUuid) >= 0) == 3, "not in the file");
	}

	private static async Task IconPicked()
	{
		using Disposer brands = MadeUpBrands();
		BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath), ["square"] = Logo(SquarePath), ["triangle"] = Logo(TrianglePath, "Zebra Tools") });
		string strPath = Create("icon-logo");
		PwDatabase pd = Open(strPath);
		pd.RootGroup.AddEntry(NewEntry("Site"), true);
		pd.Save(null);
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);
		vm.SelectedEntry = vm.Entries.First(e => e.Title == "Site");
		await Task.Delay(50);
		BeginEdit(w);

		async Task<Window> Pick() { Call(p, "OnIconPick", null, new RoutedEventArgs()); return await Dialog(w); }
		T Part<T>(Window d) where T : Control => d.GetVisualDescendants().OfType<T>().First();
		Button Named(Window d, string str) => d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == str);
		string Rows(Window d) => string.Join(", ", Part<ListBox>(d).Items.Select(i => i!.ToString()));
		string strAll = string.Join(", ", GenericIcons.All.Select(g => g.Name).Order(StringComparer.CurrentCultureIgnoreCase)) + ", Circle Bank, Square Café, Zebra Tools";

		Window d = await Pick();
		Check(Rows(d) == strAll && !Named(d, "Use icon").IsEnabled, "not every plain icon and then every logo, by name: " + Rows(d));
		// By name, by other words and by website
		foreach((string strSearch, string strFound) in new[] { ("BANK", "Bank, Credit card, Savings, Circle Bank"), ("cafe", "Coffee, Square Café"), ("shop.circle", "Square Café"), ("zebra", "Zebra Tools"),
			("car window", "Car door"), ("carport", "Garage"), ("zzz", ""), ("", strAll) })
		{
			Part<TextBox>(d).Text = strSearch;
			await Task.Delay(50);
			Check(Rows(d) == strFound && Named(d, "Use icon").IsEnabled == (strSearch.Length > 0 && strFound.Length > 0), $"searching for \"{strSearch}\" finds {Rows(d)}");
		}
		Named(d, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		await Task.Delay(100);
		Check(!p.HasUnsavedEdit, "Cancel chose a logo");

		d = await Pick();
		Part<TextBox>(d).Text = "square";
		await Task.Delay(50);
		Named(d, "Use icon").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		await Task.Delay(100);
		p.Save();
		await Task.Delay(100);
		EntryIcon? icon = vm.Entries.First(e => e.Title == "Site").Icon;
		Check(vm.Database.CustomIcons.Count == 1 && icon != null, "the logo isn't the entry's own icon");
		Check((icon!.Background as ISolidColorBrush)?.Color != Colors.White, "a light logo is on white once it's stored");
		using(SKBitmap b = SKBitmap.Decode(vm.Database.CustomIcons[0].ImageDataPng))
			Check(b.Width == 128 && b.Height == 128 && b.GetPixel(64, 64) == new SKColor(0xFF, 0xFC, 0) && b.GetPixel(4, 64).Alpha == 0 && b.GetPixel(14, 64).Alpha == 255, "its color, shape or margins changed");
		// It's the entry's now: hiding or removing the imported logos doesn't touch it
		BrandLogos.Remove();
		vm.Reload();
		Check(vm.Entries.First(e => e.Title == "Site").Icon != null, "the icon went with the imported logos");

		// A plain one is kept the same way, and stays when they no longer appear by themselves
		vm.SelectedEntry = vm.Entries.First(e => e.Title == "Site");
		await Task.Delay(50);
		BeginEdit(w);
		d = await Pick();
		Part<TextBox>(d).Text = "garage";
		await Task.Delay(50);
		Named(d, "Use icon").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		await Task.Delay(100);
		p.Save();
		await Task.Delay(100);
		GenericIcons.Show = false;
		vm.Reload();
		GenericIcons.Show = true;
		icon = vm.Entries.First(e => e.Title == "Site").Icon;
		Check(icon != null && (icon.Background as ISolidColorBrush)?.Color == Colors.White, "the plain icon isn't the entry's own, or isn't on white");
		await CloseWindow(w);
	}
}
