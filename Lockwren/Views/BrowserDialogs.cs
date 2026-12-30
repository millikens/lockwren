using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeePassLib;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>The questions browser integration asks.</summary>
public static class BrowserDialogs
{
	/// <summary>Which entries a site may fill in, and whether to remember the
	/// answer. Only a click on Allow or Deny is remembered: Esc or closing the
	/// window means "not now".</summary>
	internal static async Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> AskAccessAsync(Window owner, string strHost, string? strFormHost,
		IReadOnlyList<PwEntry> l, Func<PwEntry, string?>? databaseOf = null)
	{
		var w = NewWindow(T("Allow access?"), 480);
		var checks = new List<(CheckBox Box, PwEntry Entry)>();
		var list = new StackPanel { Spacing = 6 };
		foreach(PwEntry pe in l)
		{
			string strUser = pe.Strings.ReadSafe(PwDefs.UserNameField);
			string strTitle = pe.Strings.ReadSafe(PwDefs.TitleField);
			string? strEntryHost = BrowserUrl.Host(pe.Strings.ReadSafe(PwDefs.UrlField));
			var text = new StackPanel();
			text.Children.Add(new TextBlock { Text = strUser.Length > 0 ? $"{strTitle} · {strUser}" : strTitle, TextTrimming = TextTrimming.CharacterEllipsis });
			if(databaseOf?.Invoke(pe) is string strDb)
				text.Children.Add(new TextBlock { Text = T("In {0}", strDb), Opacity = 0.7, Classes = { "small" }, TextTrimming = TextTrimming.CharacterEllipsis });
			if(strEntryHost != null && strEntryHost != strHost)
				text.Children.Add(new TextBlock { Text = T("Saved for {0}", strEntryHost), Opacity = 0.7, Classes = { "small" }, TextTrimming = TextTrimming.CharacterEllipsis });
			var cb = new CheckBox { IsChecked = l.Count == 1, Content = text };
			checks.Add((cb, pe));
			list.Children.Add(cb);
		}
		var remember = new CheckBox { IsChecked = false, Content = T("Remember my answer for {0}", strHost) };

		var allow = Button(T("Allow"), false);
		allow.Classes.Add("accent");
		var deny = Button(T("Deny"), false);
		IReadOnlyList<PwEntry> Chosen() => checks.Where(c => c.Box.IsChecked == true).Select(c => c.Entry).ToList();
		DateTime dtOpened = DateTime.MaxValue;
		w.Opened += (_, _) => dtOpened = DateTime.UtcNow;
		bool Ready() => DateTime.UtcNow - dtOpened >= Dialogs.InputGrace;
		allow.Click += (_, _) => { if(Ready()) w.Close(true); };
		deny.Click += (_, _) => { if(Ready()) w.Close(false); };
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape) { w.Close(null); e.Handled = true; } };

		w.Content = Panel(
			Heading(T("Allow access?")),
			Text(T("{0} wants to fill in a login from this database. Choose which it may use:", strHost)),
			Warning(new TextBlock
			{
				Text = T("Its login form sends what you type to {0}, another website.", strFormHost),
				TextWrapping = TextWrapping.Wrap, IsVisible = strFormHost != null
			}),
			new ScrollViewer { Content = list, MaxHeight = 260 },
			remember,
			Buttons(deny, allow));

		Dialogs.FitScreen(w);
		bool? bAllow = await w.ShowDialog<bool?>(owner);
		if(bAllow == null) return (Array.Empty<PwEntry>(), false);
		return (bAllow == true ? Chosen() : Array.Empty<PwEntry>(), remember.IsChecked == true);
	}

	/// <summary>Which passkey to sign in with; null if cancelled.</summary>
	internal static Task<Passkey?> PickPasskeyAsync(Window owner, string strSite, IReadOnlyList<Passkey> l, Func<PwEntry, string?>? databaseOf = null)
	{
		var w = NewWindow(T("Sign in with a passkey"), 460);
		var list = new ListBox { MaxHeight = 280 };
		Avalonia.Automation.AutomationProperties.SetName(list, w.Title);
		TypeToFind.Attach(list, TypeToFind.FirstLine);
		foreach(Passkey k in l)
		{
			var item = new StackPanel { Spacing = 2, Margin = new Thickness(2, 4), Tag = k };
			item.Children.Add(new TextBlock { Text = k.UserName.Length > 0 ? k.UserName : T("(no username)"), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
			string strEntry = k.Entry.Strings.ReadSafe(PwDefs.TitleField);
			if(databaseOf?.Invoke(k.Entry) is string strDb) strEntry = T("{0} · in {1}", strEntry, strDb);
			item.Children.Add(new TextBlock { Text = strEntry, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
			list.Items.Add(item);
		}
		list.SelectedIndex = 0;
		var ok = Button(T("Sign in"), false);
		ok.Classes.Add("accent");
		var cancel = Button(T("Cancel"), false);
		DateTime dtOpened = DateTime.MaxValue;
		void Choose() { if(DateTime.UtcNow - dtOpened >= Dialogs.InputGrace && list.SelectedItem is StackPanel { Tag: Passkey k }) w.Close(k); }
		ok.Click += (_, _) => Choose();
		list.DoubleTapped += (_, _) => Choose();
		cancel.Click += (_, _) => w.Close(null);
		w.KeyDown += (_, e) =>
		{
			if(e.Key == Key.Escape) { w.Close(null); e.Handled = true; }
			else if(e.Key == Key.Enter) { Choose(); e.Handled = true; }
		};
		w.Opened += (_, _) => { dtOpened = DateTime.UtcNow; list.Focus(); (list.ContainerFromIndex(0) as Control)?.Focus(); };
		w.Content = Panel(
			Heading(T("Sign in with a passkey?")),
			Text(l.Count == 1 ? T("{0} wants to sign you in with your passkey.", strSite) : T("{0} wants to sign you in. Choose the passkey to use:", strSite)),
			list,
			Buttons(cancel, ok));
		Dialogs.FitScreen(w);
		return w.ShowDialog<Passkey?>(owner);
	}

	/// <summary>Switching browser integration on and off, and the browsers
	/// this database knows.</summary>
	/// <param name="strProblem">Why it isn't working although switched on, or null.</param>
	/// <param name="disconnected">A browser was disconnected: end its session now.</param>
	internal static Task ShowSettingsAsync(Window owner, AppSettings s, PwDatabase? pd, Func<bool, string?> setEnabled, Action changed,
		string? strProblem, Action disconnected)
	{
		var w = NewWindow(T("Browser integration"), 520);

		// Where it can't work the box is off, whatever the settings say (they
		// may be an installer build's)
		var enable = new CheckBox { IsChecked = s.BrowserIntegration && BrowserRegistration.IsSupported, Content = T("Let browsers fill in logins from Lockwren"), IsEnabled = BrowserRegistration.IsSupported };
		var status = Text(string.Empty);
		status.Opacity = 0.8;
		var problem = Text(strProblem ?? string.Empty);
		problem.Bind(TextBlock.ForegroundProperty, problem.GetResourceObservable("KpBad"));
		Avalonia.Automation.AutomationProperties.SetLiveSetting(problem, Avalonia.Automation.AutomationLiveSetting.Assertive);
		problem.IsVisible = strProblem != null && s.BrowserIntegration;

		void ShowStatus()
		{
			if(!BrowserRegistration.IsSupported) { status.Text = BrowserRegistration.NotSupported; return; }
			bool bOther = !s.BrowserIntegration && BrowserRegistration.OtherAppRegistered();
			status.Text = s.BrowserIntegration
				? T("On. In Chrome, Edge, Brave, Vivaldi or Firefox, install the KeePassXC-Browser extension, open it and choose Connect.")
				: bOther
					? T("KeePassXC is set up for your browsers now. Switching this on lets Lockwren answer the extension instead; switching it off again gives it back to KeePassXC.")
					: T("Uses the KeePassXC-Browser extension, with Lockwren answering it in KeePassXC's place.");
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
			connected.Children.Add(new TextBlock { Text = T("Browsers connected to this database"), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
			if(names.Count == 0) { connected.Children.Add(Text(T("None yet."))); return; }
			foreach(string strName in names)
			{
				string strWhen = pd.CustomData.Get(BrowserProtocol.CreatedPrefix + strName) ?? string.Empty;
				var remove = new Button { Content = T("Disconnect"), VerticalAlignment = VerticalAlignment.Center };
				remove.Click += (_, _) =>
				{
					pd.CustomData.Remove(BrowserProtocol.KeyPrefix + strName);
					pd.CustomData.Remove(BrowserProtocol.CreatedPrefix + strName);
					changed();
					disconnected();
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
						new TextBlock { Text = strWhen.Length > 0 ? T("Connected {0}", strWhen) : string.Empty, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, IsVisible = strWhen.Length > 0 }
					}
				});
				connected.Children.Add(row);
			}
		}
		ShowConnected();

		// The sites each entry was allowed or refused for, kept in the entries
		var sites = new StackPanel { Spacing = 6 };
		void ShowSites()
		{
			sites.Children.Clear();
			if(pd == null) return;
			int n = pd.RootGroup.GetEntries(true).Count(pe => pe.CustomData.Exists(BrowserProtocol.EntrySettings));
			sites.Children.Add(new TextBlock { Text = T("Remembered answers"), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
			if(n == 0) { sites.Children.Add(Text(T("None. Lockwren asks each time a site wants a login."))); return; }
			var forget = new Button { Content = T("Forget all"), VerticalAlignment = VerticalAlignment.Center };
			forget.Click += (_, _) =>
			{
				foreach(PwEntry pe in pd.RootGroup.GetEntries(true)) pe.CustomData.Remove(BrowserProtocol.EntrySettings);
				changed();
				ShowSites();
			};
			var row = new DockPanel();
			DockPanel.SetDock(forget, Dock.Right);
			row.Children.Add(forget);
			row.Children.Add(Text(N(n, "{0} entry has sites it may or may not be filled in on. Forgetting them makes Lockwren ask again.",
				"{0} entries have sites it may or may not be filled in on. Forgetting them makes Lockwren ask again.")));
			sites.Children.Add(row);
		}
		ShowSites();

		var close = Button(T("Close"), true);
		close.Click += (_, _) => w.Close();
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape) { w.Close(); e.Handled = true; } };
		w.Content = Panel(Heading(T("Browser integration")), enable, status, problem, connected, sites, Buttons(close));
		Dialogs.FitScreen(w);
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

	private static TextBlock Heading(string s) => new() { Text = s, Classes = { "heading" }, TextWrapping = TextWrapping.Wrap };
	private static TextBlock Text(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap };
	private static TextBlock Warning(TextBlock t) { t.Bind(TextBlock.ForegroundProperty, t.GetResourceObservable("KpWarn")); return t; }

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
