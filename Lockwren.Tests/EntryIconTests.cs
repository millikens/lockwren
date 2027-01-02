using System.Buffers.Binary;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using KeePassLib;
using KeePassLib.Security;

// Entries' own icons, stored in the database. The pictures are made here.
internal static partial class Program
{
	private static Task EntryIconChecks()
	{
		static bool IsWhite(EntryIcon? i) => (i?.Background as ISolidColorBrush)?.Color == Colors.White;
		byte[] pbGood = Png(32, 32, (_, _) => Colors.Navy);
		Check(IsWhite(EntryIcon.Load(pbGood)), "a dark icon isn't shown on white");
		Check(EntryIcon.Load(Png(32, 32, (x, _) => x < 16 ? Colors.White : Colors.Transparent)) is EntryIcon light && !IsWhite(light),
			"a white icon isn't shown on dark");
		Check(IsWhite(EntryIcon.Load(Png(32, 32, (_, _) => Color.FromArgb(60, 0, 0, 128)))), "a faint dark icon is taken for a light one");
		Check(IsWhite(EntryIcon.Load(Png(32, 32, (_, _) => Colors.Red))), "red and blue are mixed up");
		Check(EntryIcon.Load(Png(32, 32, (_, _) => Colors.Transparent)) == null, "an empty icon is shown");

		// Larger than needed: made smaller, in the same shape. Larger than allowed: not read
		Check(EntryIcon.Load(Png(512, 256, (_, _) => Colors.Navy))?.Image.Size == new Size(128, 64), "a wide icon isn't made smaller");
		Check(EntryIcon.Load(Png(256, 512, (_, _) => Colors.Navy))?.Image.Size == new Size(64, 128), "a tall icon isn't made smaller");
		Check(EntryIcon.Load(Png(16, 16, (_, _) => Colors.Navy))?.Image.Size == new Size(16, 16), "a small icon is changed");
		Check(EntryIcon.Load(Png(EntryIcon.MaxPixels, EntryIcon.MaxPixels, (_, _) => Colors.Navy)) != null, "the largest size allowed isn't");
		Check(EntryIcon.Load(Png(EntryIcon.MaxPixels + 1, 4, (_, _) => Colors.Navy)) == null, "too wide an icon is read");
		Check(EntryIcon.Load(Png(4, EntryIcon.MaxPixels + 1, (_, _) => Colors.Navy)) == null, "too tall an icon is read");
		Check(EntryIcon.Load(pbGood.Concat(new byte[EntryIcon.MaxBytes]).ToArray()) == null, "too large a file is read");

		// Damaged, at every length and with any one byte changed: never an exception
		for(int i = 0; i < pbGood.Length; ++i)
		{
			Check(EntryIcon.Load(pbGood[..i]) == null, $"an icon cut off after {i} bytes is shown");
			byte[] pbBad = (byte[])pbGood.Clone();
			pbBad[i] ^= 0x55;
			Check(EntryIcon.Load(pbBad) == null, $"an icon with byte {i} changed is shown");
		}
		// A part that says it's far longer than the file
		byte[] pbLong = (byte[])pbGood.Clone();
		BinaryPrimitives.WriteUInt32BigEndian(pbLong.AsSpan(33), uint.MaxValue);
		Check(EntryIcon.Load(pbLong) == null, "a part longer than the file is read");
		Check(EntryIcon.Load("GIF89a not a PNG at all"u8.ToArray()) == null, "another kind of file is read");
		return Task.CompletedTask;
	}

	private static async Task EntryIconsShown()
	{
		string strPath = Create("icons");
		var puLogo = new PwUuid(true);
		var puBad = new PwUuid(true);
		PwDatabase pd = Open(strPath);
		pd.CustomIcons.Add(new PwCustomIcon(puLogo, Png(64, 64, (_, _) => Colors.Navy)));
		pd.CustomIcons.Add(new PwCustomIcon(puBad, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5 }));
		void Add(string strUser, PwUuid pu)
		{
			PwEntry pe = NewEntry("Same title");
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(false, strUser));
			pe.CustomIconUuid = pu;
			pd.RootGroup.AddEntry(pe, true);
		}
		Add("logo", puLogo); Add("logo too", puLogo); Add("bad", puBad); Add("missing", new PwUuid(true)); Add("none", PwUuid.Zero);
		pd.Save(null);

		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);
		EntryItem Item(string strUser) => vm.Entries.First(e => e.UserName == strUser);
		Check(Item("logo").Icon != null && ReferenceEquals(Item("logo").Icon, Item("logo too").Icon), "entries don't share one copy of an icon");

		var list = Find<ListBox>((Control)Host(w)!, "EntryList");
		var avatar = Find<Border>(p, "Avatar");
		foreach(string strUser in new[] { "logo", "bad", "missing", "none", "logo too" }) // All have one title: only the icon tells them apart
		{
			bool bLogo = strUser.StartsWith("logo", StringComparison.Ordinal);
			EntryItem item = Item(strUser);
			var row = (Control)list.ContainerFromItem(item)!;
			Image img = row.GetVisualDescendants().OfType<Image>().Single();
			TextBlock letter = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "S");
			Check((img.Source != null) == bLogo && letter.IsVisible == !bLogo, $"list: wrong picture for \"{strUser}\"");
			Check(AutomationProperties.GetAccessibilityView(img) == AccessibilityView.Raw && item.ToString() == "Same title",
				"screen readers are told more than the entry's name");

			vm.SelectedEntry = item;
			await Task.Delay(50);
			Check((Find<Image>(p, "AvatarIcon").Source != null) == bLogo && Find<TextBlock>(p, "AvatarText").IsVisible == !bLogo,
				$"details: wrong picture for \"{strUser}\"");
			Check(avatar.Background == (bLogo ? item.Icon!.Background : item.AvatarBrush), $"details: wrong background for \"{strUser}\"");
		}

		// A new entry has no icon yet, even straight after one that has
		p.BeginNew(vm.Database.RootGroup);
		Check(Find<Image>(p, "AvatarIcon").Source == null && Find<TextBlock>(p, "AvatarText").IsVisible, "a new entry shows the last one's icon");
		p.EndEdit();
		await CloseWindow(w);

		// Looking changes nothing: the damaged icon is still in the file
		Check(Open(strPath).CustomIcons.Count == 2, "an icon was removed");
	}

	private static byte[] Png(int w, int h, Func<int, int, Color> f)
	{
		using var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
		using(ILockedFramebuffer fb = bmp.Lock())
		{
			for(int y = 0; y < h; ++y)
				for(int x = 0; x < w; ++x)
					System.Runtime.InteropServices.Marshal.WriteInt32(fb.Address, y * fb.RowBytes + x * 4, (int)f(x, y).ToUInt32());
		}
		using var ms = new MemoryStream();
		bmp.Save(ms, PngBitmapEncoderOptions.Default);
		return ms.ToArray();
	}
}
