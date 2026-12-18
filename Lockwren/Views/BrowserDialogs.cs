using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeePassLib;
using Lockwren.Services;

namespace Lockwren.Views;

/// <summary>The questions browser integration asks.</summary>
public static class BrowserDialogs
{
	/// <summary>Which entries a site may fill in, and whether to remember it.</summary>
	internal static async Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> AskAccessAsync(Window owner, string strHost, IReadOnlyList<PwEntry> l)
	{
		var w = NewWindow("Allow access?", 460);
		var checks = new List<(CheckBox Box, PwEntry Entry)>();
		var list = new StackPanel { Spacing = 4 };
		foreach(PwEntry pe in l)
		{
			string strUser = pe.Strings.ReadSafe(PwDefs.UserNameField);
			string strTitle = pe.Strings.ReadSafe(PwDefs.TitleField);
			var cb = new CheckBox
			{
				IsChecked = true,
				Content = new TextBlock
				{
					Text = strUser.Length > 0 ? $"{strTitle} · {strUser}" : strTitle,
					TextTrimming = TextTrimming.CharacterEllipsis
				}
			};
			checks.Add((cb, pe));
			list.Children.Add(cb);
		}
		var remember = new CheckBox { IsChecked = true, Content = $"Remember for {strHost}" };

		var allow = Button("Allow", true);
		var deny = Button("Deny", false);
		IReadOnlyList<PwEntry> Chosen() => checks.Where(c => c.Box.IsChecked == true).Select(c => c.Entry).ToList();
		allow.Click += (_, _) => w.Close(true);
		deny.Click += (_, _) => w.Close(false);
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape) { w.Close(false); e.Handled = true; } };

		w.Content = Panel(
			Heading("Allow access?"),
			Text($"{strHost} wants to fill in a login from this database. Choose which it may use:"),
			new ScrollViewer { Content = list, MaxHeight = 260 },
			remember,
			Buttons(deny, allow));

		bool bAllow = await w.ShowDialog<bool>(owner);
		return (bAllow ? Chosen() : Array.Empty<PwEntry>(), remember.IsChecked == true);
	}

	/// <summary>Which passkey to sign in with; null if cancelled.</summary>
	internal static Task<Passkey?> PickPasskeyAsync(Window owner, string strRpId, IReadOnlyList<Passkey> l)
	{
		var w = NewWindow("Sign in with a passkey", 460);
		var list = new ListBox { MaxHeight = 280 };
		foreach(Passkey k in l)
		{
			var item = new StackPanel { Spacing = 2, Margin = new Thickness(2, 4), Tag = k };
			item.Children.Add(new TextBlock { Text = k.UserName.Length > 0 ? k.UserName : "(no username)", FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
			item.Children.Add(new TextBlock { Text = k.Entry.Strings.ReadSafe(PwDefs.TitleField), Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
			list.Items.Add(item);
		}
		list.SelectedIndex = 0;
		var ok = Button("Sign in", true);
		var cancel = Button("Cancel", false);
		void Choose() { if(list.SelectedItem is StackPanel { Tag: Passkey k }) w.Close(k); }
		ok.Click += (_, _) => Choose();
		list.DoubleTapped += (_, _) => Choose();
		cancel.Click += (_, _) => w.Close(null);
		w.KeyDown += (_, e) =>
		{
			if(e.Key == Key.Escape) { w.Close(null); e.Handled = true; }
			else if(e.Key == Key.Enter) { Choose(); e.Handled = true; }
		};
		w.Opened += (_, _) => { list.Focus(); (list.ContainerFromIndex(0) as Control)?.Focus(); };
		w.Content = Panel(
			Heading("Sign in with a passkey?"),
			Text(l.Count == 1 ? $"{strRpId} wants to sign you in with your passkey." : $"{strRpId} wants to sign you in. Choose the passkey to use:"),
			list,
			Buttons(cancel, ok));
		return w.ShowDialog<Passkey?>(owner);
	}

	/// <summary>Switching browser integration on and off, and the browsers
	/// this database knows.</summary>
	internal static Task ShowSettingsAsync(Window owner, AppSettings s, PwDatabase? pd, Func<bool, string?> setEnabled, Action changed)
	{
		var w = NewWindow("Browser integration", 520);

		var enable = new CheckBox { IsChecked = s.BrowserIntegration, Content = "Let browsers fill in logins from Lockwren" };
		var status = Text(string.Empty);
		status.Opacity = 0.8;
		var problem = Text(string.Empty);
		problem.Foreground = Brushes.IndianRed;
		problem.IsVisible = false;

		void ShowStatus()
		{
			bool bOther = !s.BrowserIntegration && BrowserRegistration.OtherAppRegistered();
			status.Text = s.BrowserIntegration
				? "On. In Chrome, Edge, Brave, Vivaldi or Firefox, install the KeePassXC-Browser extension, open it and choose Connect."
				: bOther
					? "KeePassXC is set up for your browsers now. Switching this on lets Lockwren answer the extension instead; switching it off again gives it back to KeePassXC."
					: "Uses the KeePassXC-Browser extension, with Lockwren answering it in KeePassXC's place.";
		}
		ShowStatus();
		enable.IsCheckedChanged += (_, _) =>
		{
			bool bOn = enable.IsChecked == true;
			if(bOn == s.BrowserIntegration) return;
			string? strError = setEnabled(bOn);
			problem.Text = strError ?? string.Empty;
			problem.IsVisible = strError != null;
			if(strError != null) enable.IsChecked = s.BrowserIntegration;
			ShowStatus();
		};

		var connected = new StackPanel { Spacing = 6 };
		void ShowConnected()
		{
			connected.Children.Clear();
			if(pd == null) return;
			var names = pd.CustomData.Select(kv => kv.Key)
				.Where(k => k.StartsWith(BrowserProtocol.KeyPrefix, StringComparison.Ordinal))
				.Select(k => k[BrowserProtocol.KeyPrefix.Length..]).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
			connected.Children.Add(new TextBlock { Text = "Browsers connected to this database", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 0) });
			if(names.Count == 0) { connected.Children.Add(Text("None yet.")); return; }
			foreach(string strName in names)
			{
				string strWhen = pd.CustomData.Get(BrowserProtocol.CreatedPrefix + strName) ?? string.Empty;
				var remove = new Button { Content = "Disconnect", VerticalAlignment = VerticalAlignment.Center };
				remove.Click += (_, _) =>
				{
					pd.CustomData.Remove(BrowserProtocol.KeyPrefix + strName);
					pd.CustomData.Remove(BrowserProtocol.CreatedPrefix + strName);
					changed();
					ShowConnected();
				};
				var row = new DockPanel();
				DockPanel.SetDock(remove, Dock.Right);
				row.Children.Add(remove);
				row.Children.Add(new StackPanel
				{
					VerticalAlignment = VerticalAlignment.Center,
					Children =
					{
						new TextBlock { Text = strName, TextTrimming = TextTrimming.CharacterEllipsis },
						new TextBlock { Text = strWhen.Length > 0 ? "Connected " + strWhen : string.Empty, Opacity = 0.7, IsVisible = strWhen.Length > 0 }
					}
				});
				connected.Children.Add(row);
			}
		}
		ShowConnected();

		var close = Button("Close", true);
		close.Click += (_, _) => w.Close();
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape) { w.Close(); e.Handled = true; } };
		w.Content = Panel(Heading("Browser integration"), enable, status, problem, connected, Buttons(close));
		return w.ShowDialog(owner);
	}

	private static Window NewWindow(string strTitle, double dWidth) => new()
	{
		Title = strTitle,
		SizeToContent = SizeToContent.Height,
		Width = dWidth,
		CanResize = false,
		ShowInTaskbar = false,
		WindowStartupLocation = WindowStartupLocation.CenterOwner
	};

	private static TextBlock Heading(string s) => new() { Text = s, FontSize = 18, FontWeight = FontWeight.SemiBold };
	private static TextBlock Text(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap };

	private static Button Button(string s, bool bDefault)
	{
		var b = new Button { Content = s, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = bDefault };
		if(bDefault) b.Classes.Add("accent");
		return b;
	}

	private static StackPanel Buttons(params Button[] v)
	{
		var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
		foreach(Button b in v) p.Children.Add(b);
		return p;
	}

	private static StackPanel Panel(params Control[] v)
	{
		var p = new StackPanel { Margin = new Thickness(24), Spacing = 8 };
		foreach(Control c in v) p.Children.Add(c);
		return p;
	}
}
