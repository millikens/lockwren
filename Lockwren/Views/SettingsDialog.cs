using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Lockwren.Services;

namespace Lockwren.Views;

/// <summary>Lockwren's own settings (not the database's).</summary>
public static class SettingsDialog
{
	private static readonly (int Minutes, string Text)[] g_vAutoLock =
	{
		(1, "1 minute"), (2, "2 minutes"), (5, "5 minutes"), (10, "10 minutes"), (15, "15 minutes"),
		(30, "30 minutes"), (60, "1 hour"), (0, "Never")
	};

	/// <summary>Shows the settings; returns true if anything was changed (and saved).</summary>
	public static async Task<bool> ShowAsync(Window owner, AppSettings s)
	{
		bool bWindows = OperatingSystem.IsWindows();
		var w = new Window
		{
			Title = "Settings",
			SizeToContent = SizeToContent.Height,
			Width = 500,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		var autoLock = new ComboBox { ItemsSource = g_vAutoLock.Select(x => x.Text).ToList(), MinWidth = 140 };
		int iLock = Array.FindIndex(g_vAutoLock, x => x.Minutes == s.AutoLockMinutes);
		if(iLock < 0) { iLock = Array.FindIndex(g_vAutoLock, x => x.Minutes > s.AutoLockMinutes && x.Minutes != 0); if(iLock < 0) iLock = 6; }
		autoLock.SelectedIndex = iLock;

		var lockWithSystem = new CheckBox { IsChecked = s.LockWithSystem, Content = "Lock when the computer is locked, goes to sleep or its screen turns off" };
		var capture = new CheckBox { IsChecked = s.ProtectFromCapture, Content = "Hide Lockwren from screenshots, screen recording and screen sharing" };
		var weak = new CheckBox { IsChecked = s.WarnWeakKeySettings, Content = "Offer to strengthen databases whose key settings are weak" };
		var hotkey = new TextBox { Text = s.AutoTypeHotkey, Width = 160, HorizontalAlignment = HorizontalAlignment.Left, PlaceholderText = "None" };
		var hotkeyNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Text = "Such as Ctrl+Alt+A. Empty switches it off. A new shortcut works from the next start." };

		// Unusual sequences accepted on this computer; forgetting them (on OK) asks again
		bool bForgetSequences = false;
		int nTrusted = s.TrustedAutoTypeSequences.Count;
		var trustedNote = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center,
			Text = nTrusted == 0 ? "No unusual sequences are typed without asking." :
				$"{(nTrusted == 1 ? "1 unusual sequence is" : $"{nTrusted} unusual sequences are")} typed without asking on this computer."
		};
		var forgetSequences = new Button { Content = "Forget", IsEnabled = nTrusted > 0, VerticalAlignment = VerticalAlignment.Center };
		forgetSequences.Click += (_, _) =>
		{
			bForgetSequences = true;
			forgetSequences.IsEnabled = false;
			trustedNote.Text = "Forgotten when you click OK: Lockwren will ask before typing them.";
		};
		var trustedRow = new DockPanel();
		DockPanel.SetDock(forgetSequences, Dock.Right);
		trustedRow.Children.Add(forgetSequences);
		trustedRow.Children.Add(trustedNote);
		var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.IndianRed, IsVisible = false };

		var ok = new Button { Content = "OK", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = "Cancel", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };

		var lockRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
		lockRow.Children.Add(new TextBlock { Text = "Lock after no use for", VerticalAlignment = VerticalAlignment.Center });
		lockRow.Children.Add(autoLock);

		var panel = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
		panel.Children.Add(new TextBlock { Text = "Settings", FontSize = 18, FontWeight = FontWeight.SemiBold });
		panel.Children.Add(lockRow);
		if(bWindows)
		{
			panel.Children.Add(lockWithSystem);
			panel.Children.Add(capture);
			panel.Children.Add(new TextBlock { Text = "Auto-type", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
			panel.Children.Add(hotkey);
			panel.Children.Add(hotkeyNote);
			panel.Children.Add(trustedRow);
		}
		panel.Children.Add(weak);
		panel.Children.Add(error);
		var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
		buttons.Children.Add(ok);
		buttons.Children.Add(cancel);
		panel.Children.Add(buttons);
		w.Content = panel;

		bool bChanged = false;
		ok.Click += (_, _) =>
		{
			string strHotkey = (hotkey.Text ?? string.Empty).Trim();
			if(OperatingSystem.IsWindows() && strHotkey.Length > 0 && WinHotkey.Parse(strHotkey) == null)
			{
				error.Text = $"“{strHotkey}” isn't a shortcut Lockwren can use. It needs Ctrl or Alt and a letter, digit or F-key.";
				error.IsVisible = true;
				hotkey.Focus();
				return;
			}
			s.AutoLockMinutes = g_vAutoLock[Math.Max(0, autoLock.SelectedIndex)].Minutes;
			s.WarnWeakKeySettings = weak.IsChecked == true;
			if(bWindows)
			{
				s.LockWithSystem = lockWithSystem.IsChecked == true;
				s.ProtectFromCapture = capture.IsChecked == true;
				s.AutoTypeHotkey = strHotkey;
			}
			if(bForgetSequences) s.TrustedAutoTypeSequences.Clear();
			s.Save();
			bChanged = true;
			w.Close();
		};
		cancel.Click += (_, _) => w.Close();
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape) w.Close(); };

		await w.ShowDialog(owner);
		return bChanged;
	}
}
