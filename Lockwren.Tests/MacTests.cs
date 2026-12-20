using Avalonia.Input.Platform;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.Services;
using Lockwren.Views;

// What Lockwren asks of macOS itself, and when it asks. Where it asks is
// checked on every system; the asking itself only on a Mac.
internal static partial class Program
{
	/// <summary>Secure Event Input is on exactly while a password box that
	/// can be typed in has focus in the window in front, and switched once
	/// each way: left on, it stops other apps' hotkeys working.</summary>
	private static async Task SecureInputFollowsFocus()
	{
		Action<bool>? real = SecureInput.Switch;
		var lSwitched = new List<bool>();
		SecureInput.Switch = lSwitched.Add;
		try
		{
			string strPath = Create("secureinput");
			var w = new MainWindow(new AppSettings { WarnWeakKeySettings = false }, strPath)
			{
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.Manual, Position = new Avalonia.PixelPoint(-4000, -4000)
			};
			w.Show();
			w.Activate();
			await Task.Delay(250);
			if(!w.IsActive)
			{
				// Some test machines (macOS and Linux in CI) can't bring a window to the front
				await CloseWindow(w);
				throw new SkipException("a window can't be made active here");
			}
			var v = (UnlockView)Host(w)!;
			TextBox pw = Find<TextBox>(v, "PasswordBox");

			pw.Focus();
			await Task.Delay(50);
			Check(SecureInput.IsOn && w.IsActive, "not on in the master password box");
			Find<Button>(v, "PrimaryButton").Focus();
			await Task.Delay(50);
			Check(!SecureInput.IsOn, "still on after leaving the password box");
			pw.Focus();
			await Task.Delay(50);
			Check(SecureInput.IsOn, "not on again in the password box");
			pw.IsReadOnly = true;
			Check(!SecureInput.IsOn, "on while the box can't be typed in");
			pw.IsReadOnly = false;
			Check(SecureInput.IsOn, "not back once it can");

			// Unlocked: the box is gone, and so is Secure Event Input
			Unlock(v, Master);
			await Until(() => Host(w) is DatabaseView);
			await Task.Delay(50);
			Check(!SecureInput.IsOn, "still on after unlocking");
			await CloseWindow(w);

			// Unlocking makes the box read-only for a moment too, so more than
			// the six here: what matters is on, off, on, off... ending off
			Check(lSwitched.Count >= 6 && lSwitched.Count % 2 == 0 && lSwitched.Select((b, i) => b == (i % 2 == 0)).All(b => b),
				"not switched once each way: " + string.Join(",", lSwitched));
		}
		finally { SecureInput.Switch = real; }
	}

	private static async Task MacProtections()
	{
		if(!OperatingSystem.IsMacOS()) throw new SkipException("macOS only");

		// Screen capture: on by default, and off again when asked
		string strPath = Create("macprotect");
		var s = new AppSettings { WarnWeakKeySettings = false };
		Check(s.ProtectFromCapture, "not on by default");
		var w = new MainWindow(s, strPath);
		w.Show();
		await Task.Delay(300);
		try { await MacChecks(w); }
		finally { await CloseWindow(w); }
	}

	private static async Task MacChecks(MainWindow w)
	{
		Check(MacNative.IsExcludedFromCapture(w) == true, "the main window can be captured");
		var d = new Window { Width = 200, Height = 100 };
		_ = d.ShowDialog(w);
		await Task.Delay(300);
		Check(MacNative.IsExcludedFromCapture(d) == true, "a dialog can be captured");
		d.Close();
		MacNative.ExcludeFromCapture(w, false);
		Check(MacNative.IsExcludedFromCapture(w) == false, "can't be let back into capture");
		MacNative.ExcludeFromCapture(w, true);

		// Clipboard: the text arrives, marked as a secret
		const string strSecret = "Not-For-Other-Devices-1";
		Check(await SecureClipboard.Instance.CopyAsync(w, strSecret, "Password"), "not copied");
		Check(await w.Clipboard!.TryGetTextAsync() == strSecret, "the clipboard doesn't hold it");
		Check(MacNative.ClipboardHas("org.nspasteboard.ConcealedType"), "not marked as a secret");
		Check(await SecureClipboard.Instance.ClearAsync(), "not cleared");
		Check(await w.Clipboard!.TryGetTextAsync() != strSecret, "still there after clearing");

		// Secure Event Input switches on and off (the unlock screen's password
		// box may have it on already), and is left as it was
		bool bOurs = MacNative.IsSecureInputOnByLockwren;
		MacNative.SetSecureInput(false);
		bool bOthers = MacNative.IsSecureInputOn; // Another app's, if any
		MacNative.SetSecureInput(true);
		Check(MacNative.IsSecureInputOn, "Secure Event Input didn't turn on");
		MacNative.SetSecureInput(false);
		Check(MacNative.IsSecureInputOn == bOthers, "Secure Event Input didn't turn off");
		MacNative.SetSecureInput(bOurs);
	}
}

internal static partial class Program
{
	private static async Task ContrastTheme()
	{
		var app = Avalonia.Application.Current!;
		Avalonia.Media.Color? Brush(string strKey, Avalonia.Styling.ThemeVariant v) =>
			app.TryGetResource(strKey, v, out object? o) && o is Avalonia.Media.ISolidColorBrush b ? b.Color : null;
		Avalonia.Media.Color? linkBefore = Brush("KpLink", Avalonia.Styling.ThemeVariant.Light);
		try
		{
			HighContrast.Apply(ContrastDark);
			foreach(var v in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
			{
				Check(Brush("KpLink", v) == ContrastDark.Link, "links aren't the theme's colour");
				Check(Brush("KpPaneBg", v) == ContrastDark.Window && Brush("KpSubtle", v) == ContrastDark.Text, "panes or text aren't the theme's");
				Check(Brush("SystemControlHighlightListAccentLowBrush", v) == ContrastDark.Highlight, "the selected row isn't the theme's highlight");
				Check(Brush("KpWarnSelected", v) == ContrastDark.HighlightText, "a warning on a selected row isn't the highlight's text colour");
			}

			// Shown: a selected row's text takes the highlight's text colour
			string strPath = Create("contrast");
			MainWindow w = new(new AppSettings { WarnWeakKeySettings = false }, strPath);
			w.Show();
			await Task.Delay(250);
			Unlock((Lockwren.Views.UnlockView)Host(w)!, Master);
			await Until(() => Host(w) is Lockwren.Views.DatabaseView);
			await Task.Delay(250);
			var list = Find<ListBox>((Control)Host(w)!, "EntryList");
			list.SelectedIndex = 0;
			await Task.Delay(100);
			var row = (Control)list.ContainerFromIndex(0)!;
			var texts = row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) && t.Text.Length > 1).ToList();
			Check(texts.Count > 0 && texts.All(t => (t.Foreground as Avalonia.Media.ISolidColorBrush)?.Color == ContrastDark.HighlightText),
				"a selected row's text isn't the highlight's text colour");
			await CloseWindow(w);

			HighContrast.Apply(null);
			Check(Brush("KpLink", Avalonia.Styling.ThemeVariant.Light) == linkBefore, "Lockwren's own colours didn't come back");
		}
		finally { HighContrast.Apply(null); }
	}
}
