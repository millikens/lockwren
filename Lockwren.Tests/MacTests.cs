using Avalonia.Input.Platform;
using Avalonia.Controls;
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

		// Secure Event Input switches on and off
		bool bBefore = MacNative.IsSecureInputOn;
		MacNative.SetSecureInput(true);
		Check(MacNative.IsSecureInputOn, "Secure Event Input didn't turn on");
		MacNative.SetSecureInput(false);
		Check(MacNative.IsSecureInputOn == bBefore, "Secure Event Input didn't turn off");
		await CloseWindow(w);
	}
}
