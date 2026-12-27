using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>Lockwren's own settings (not the database's).</summary>
public static class SettingsDialog
{
	private static string Percent(double d) => (d / 100).ToString("P0", CultureInfo.CurrentCulture);

	/// <summary>Auto-lock choices in minutes; 0 is never.</summary>
	private static readonly int[] g_vAutoLock = { 1, 2, 5, 10, 15, 30, 60, 0 };

	private static string AutoLockText(int nMinutes) => nMinutes switch
	{
		0 => T("Never"),
		60 => N(1, "{0} hour", "{0} hours"),
		_ => N(nMinutes, "{0} minute", "{0} minutes")
	};

	/// <summary>Asks for the Simple Icons file: its name and contents, or null
	/// if none was chosen. Set by the tests.</summary>
	internal static Func<Window, Task<(string Name, Stream Contents)?>> PickLogoFile { get; set; } = async w =>
	{
		IReadOnlyList<IStorageFile> l = await w.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Simple Icons",
			AllowMultiple = false,
			FileTypeFilter = new[] { new FilePickerFileType("ZIP") { Patterns = new[] { "*.zip" } }, AllFiles }
		});
		return l.Count == 0 ? null : (l[0].Name, await l[0].OpenReadAsync());
	};

	/// <summary>Shows the settings; returns true if anything was changed (and saved).</summary>
	public static async Task<bool> ShowAsync(Window owner, AppSettings s)
	{
		bool bWindows = OperatingSystem.IsWindows();
		bool bCapture = MainWindow.CanExcludeFromCapture;
		var w = new Window
		{
			Title = T("Settings"),
			SizeToContent = SizeToContent.Height,
			Width = 520,
			// Fits a 1366 × 768 laptop screen at 125%; more options scroll
			MaxHeight = 560,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		// The language: the system's, or one chosen here
		var vLanguages = new List<string> { T("Same as the system") };
		vLanguages.AddRange(Languages.Select(l => l.Name));
		var language = new ComboBox { Name = "LanguageBox", ItemsSource = vLanguages, MinWidth = 200 };
		int iLanguage = Array.FindIndex(Languages, l => string.Equals(l.Code, s.Language, StringComparison.OrdinalIgnoreCase));
		language.SelectedIndex = iLanguage + 1; // Not found (-1): the system's
		var languageNote = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap, Opacity = 0.8, IsVisible = false,
			Text = T("Lockwren uses the new language from its next start.")
		};
		language.SelectionChanged += (_, _) => languageNote.IsVisible = (language.SelectedIndex != iLanguage + 1);

		// The size of text: the system's, or one chosen here
		var vSizes = TextSize.Choices.Select(n => n == 0
			? T("Same as the system ({0})", Percent(TextSize.SystemFactor * 100)) : Percent(n)).ToList();
		var textSize = new ComboBox { Name = "TextSizeBox", ItemsSource = vSizes, MinWidth = 140,
			// Onto two lines with large text rather than cut off
			ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((str, _) => new TextBlock { Text = str, TextWrapping = TextWrapping.Wrap }) };
		textSize.SelectedIndex = Math.Max(0, Array.IndexOf(TextSize.Choices, s.TextSize));

		var autoLock = new ComboBox { Name = "AutoLockBox", ItemsSource = g_vAutoLock.Select(AutoLockText).ToList(), MinWidth = 140 };
		int iLock = Array.IndexOf(g_vAutoLock, s.AutoLockMinutes);
		if(iLock < 0) { iLock = Array.FindIndex(g_vAutoLock, x => x > s.AutoLockMinutes && x != 0); if(iLock < 0) iLock = 6; }
		autoLock.SelectedIndex = iLock;

		var lockWithSystem = new CheckBox { IsChecked = s.LockWithSystem, Content = T("Lock when the computer is locked, goes to sleep or its screen turns off") };
		var capture = new CheckBox { IsChecked = s.ProtectFromCapture, Content = T("Hide Lockwren from screenshots, screen recording and screen sharing") };
		// Windows Hello or Touch ID, where there is one
		bool bQuick = QuickUnlock.IsAvailable;
		var quick = new CheckBox { Name = "QuickUnlockBox", IsChecked = bQuick && s.QuickUnlock, Content = T("Unlock with {0}", QuickUnlock.Name) };
		var quickNote = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(28, -6, 0, 0),
			Text = T("Once the master password has opened a database, {0} can unlock it on this computer. You'll still need the master password every two weeks, and after it changes.", QuickUnlock.Name)
		};
		var weak = new CheckBox { IsChecked = s.WarnWeakKeySettings, Content = T("Offer to strengthen databases whose key settings are weak") };
		var hotkey = new TextBox { Text = s.AutoTypeHotkey, Width = 160, HorizontalAlignment = HorizontalAlignment.Left, PlaceholderText = T("None") };
		var hotkeyNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Text = T("Such as Ctrl+Alt+A. Empty switches it off. A new shortcut works from the next start.") };

		// Unusual sequences accepted on this computer; forgetting them (on OK) asks again
		bool bForgetSequences = false;
		int nTrusted = s.TrustedAutoTypeSequences.Count;
		var trustedNote = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center,
			Text = nTrusted == 0 ? T("No unusual sequences are typed without asking.") :
				N(nTrusted, "{0} unusual sequence is typed without asking on this computer.",
					"{0} unusual sequences are typed without asking on this computer.")
		};
		var forgetSequences = new Button { Content = T("Forget"), IsEnabled = nTrusted > 0, VerticalAlignment = VerticalAlignment.Center };
		forgetSequences.Click += (_, _) =>
		{
			bForgetSequences = true;
			forgetSequences.IsEnabled = false;
			trustedNote.Text = T("Forgotten when you click OK: Lockwren will ask before typing them.");
		};
		var trustedRow = new DockPanel();
		DockPanel.SetDock(forgetSequences, Dock.Right);
		trustedRow.Children.Add(forgetSequences);
		trustedRow.Children.Add(trustedNote);
		var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
		error.Bind(TextBlock.ForegroundProperty, error.GetResourceObservable("KpBad"));
		AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive); // Said by screen readers when it appears

		// Logos from the user's own Simple Icons file; kept on OK
		IReadOnlyDictionary<string, BrandLogos.Logo>? newLogos = null;
		var logosLabel = new TextBlock { Text = T("Logos"), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
		var logosNote = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap, Opacity = 0.8,
			Text = T("Lockwren can show brand logos from Simple Icons, a free collection. It doesn't include them or download them itself: get the file with your browser, then choose it here.")
		};
		var logosOwners = new TextBlock
		{
			TextWrapping = TextWrapping.Wrap, Opacity = 0.8,
			Text = T("Logos belong to their owners, who have no connection with Lockwren.")
		};
		int nLogos = BrandLogos.All.Count;
		var logosState = new TextBlock
		{
			Name = "LogosState", TextWrapping = TextWrapping.Wrap,
			Text = nLogos == 0 ? T("No logos imported yet.") : N(nLogos, "{0} logo imported.", "{0} logos imported.")
		};
		AutomationProperties.SetLiveSetting(logosState, AutomationLiveSetting.Polite); // Said when a file has been read
		var getLogos = new Button { Name = "GetLogosButton", Content = T("Download in browser") };
		ToolTip.SetTip(getLogos, BrandLogos.DownloadUri.AbsoluteUri);
		getLogos.Click += async (_, _) => await w.Launcher.LaunchUriAsync(BrandLogos.DownloadUri);
		var chooseLogos = new Button { Name = "ChooseLogosButton", Content = T("Choose…") };
		AutomationProperties.SetHelpText(chooseLogos, logosNote.Text);
		// Removed on OK. Choosing a file after this keeps only that file's logos
		bool bRemoveLogos = false;
		var removeLogos = new Button { Name = "RemoveLogosButton", Content = T("Remove logos"), IsEnabled = nLogos > 0 };
		removeLogos.Click += (_, _) =>
		{
			bRemoveLogos = nLogos > 0;
			newLogos = null;
			logosState.Text = bRemoveLogos ? T("Logos are removed when you click OK.") : T("No logos imported yet.");
			if(removeLogos.IsFocused) chooseLogos.Focus(); // It's about to be switched off: the keyboard stays here
			removeLogos.IsEnabled = false;
		};
		var showLogos = new CheckBox { Name = "ShowLogosBox", IsChecked = s.ShowLogos, Content = T("Show logos beside entries") };
		var showGeneric = new CheckBox { Name = "ShowGenericBox", IsChecked = s.ShowGenericIcons, Content = T("Show plain icons that fit an entry's title or website") };
		var logosRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
		logosRow.Children.Add(getLogos);
		logosRow.Children.Add(chooseLogos);
		logosRow.Children.Add(removeLogos);

		var ok = new Button { Content = T("OK"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = T("Cancel"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };

		// Screen readers name each box by the words beside or above it
		var languageRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 }; // The box under its label if they don't fit side by side
		var languageLabel = new TextBlock { Text = T("Language"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
		AutomationProperties.SetLabeledBy(language, languageLabel);
		languageRow.Children.Add(languageLabel);
		languageRow.Children.Add(language);

		var sizeRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 }; // The box under its label if they don't fit side by side
		var sizeLabel = new TextBlock { Text = T("Text size"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
		AutomationProperties.SetLabeledBy(textSize, sizeLabel);
		sizeRow.Children.Add(sizeLabel);
		sizeRow.Children.Add(textSize);

		var lockRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 }; // The box under its label if they don't fit side by side
		var lockLabel = new TextBlock { Text = T("Lock after no use for"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
		AutomationProperties.SetLabeledBy(autoLock, lockLabel);
		lockRow.Children.Add(lockLabel);
		lockRow.Children.Add(autoLock);
		var hotkeyLabel = new TextBlock { Text = T("Auto-type"), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
		AutomationProperties.SetLabeledBy(hotkey, hotkeyLabel);
		AutomationProperties.SetHelpText(hotkey, hotkeyNote.Text);

		var panel = new StackPanel { Margin = new Thickness(20, 20, 20, 0), Spacing = 10 };
		panel.Children.Add(new TextBlock { Text = T("Settings"), Classes = { "heading" }, TextWrapping = TextWrapping.Wrap });
		panel.Children.Add(languageRow);
		panel.Children.Add(languageNote);
		panel.Children.Add(sizeRow);
		panel.Children.Add(lockRow);
		panel.Children.Add(lockWithSystem);
		if(bCapture) panel.Children.Add(capture);
		if(bQuick)
		{
			panel.Children.Add(quick);
			panel.Children.Add(quickNote);
		}
		if(bWindows)
		{
			panel.Children.Add(hotkeyLabel);
			panel.Children.Add(hotkey);
			panel.Children.Add(hotkeyNote);
			panel.Children.Add(trustedRow);
		}
		panel.Children.Add(weak);
		foreach(Control c in new Control[] { logosLabel, logosNote, logosOwners, logosRow, logosState, showLogos, showGeneric }) panel.Children.Add(c);
		var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
		buttons.Children.Add(ok);
		buttons.Children.Add(cancel);
		// Always in view, below the options however far they're scrolled
		var bottom = new StackPanel { Margin = new Thickness(20, 12, 20, 20), Spacing = 10 };
		bottom.Children.Add(error);
		bottom.Children.Add(buttons);
		var root = new DockPanel();
		DockPanel.SetDock(bottom, Dock.Bottom);
		root.Children.Add(bottom);
		root.Children.Add(new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
		w.Content = root;

		bool bChanged = false, bWorking = false;
		chooseLogos.Click += async (_, _) =>
		{
			if(bWorking) return;
			bWorking = true; // OK waits until the file has been read
			bool bCanRemove = removeLogos.IsEnabled;
			chooseLogos.IsEnabled = removeLogos.IsEnabled = ok.IsEnabled = false;
			string strName = string.Empty;
			try
			{
				if(await PickLogoFile(w) is not (string, Stream) file) return;
				strName = file.Name;
				Dictionary<string, BrandLogos.Logo> d;
				await using(file.Contents) d = await BrandLogos.ReadAsync(file.Contents);
				if(d.Count == 0) throw new InvalidDataException();
				newLogos = d;
				bCanRemove = true;
				error.IsVisible = false;
				logosState.Text = N(d.Count, "{0} logo found. Click OK to keep it.", "{0} logos found. Click OK to keep them.");
			}
			catch(Exception ex)
			{
				error.Text = ex is InvalidDataException ? T("Lockwren found no logos it can use in {0}. Choose the ZIP file that “{1}” gets.", strName, getLogos.Content) : ex.Message;
				error.IsVisible = true;
			}
			finally { bWorking = false; chooseLogos.IsEnabled = ok.IsEnabled = true; removeLogos.IsEnabled = bCanRemove; }
		};
		ok.Click += async (_, _) =>
		{
			if(bWorking) return;
			string strHotkey = (hotkey.Text ?? string.Empty).Trim();
			if(OperatingSystem.IsWindows() && strHotkey.Length > 0 && WinHotkey.Parse(strHotkey) == null)
			{
				error.Text = T("“{0}” isn't a shortcut Lockwren can use. It needs Ctrl or Alt and a letter, digit or F-key.", strHotkey);
				error.IsVisible = true;
				hotkey.Focus();
				return;
			}

			if(newLogos != null || bRemoveLogos)
			{
				try
				{
					if(newLogos != null) BrandLogos.Keep(newLogos, bRemoveLogos);
					else BrandLogos.Remove();
					newLogos = null;
					bRemoveLogos = false;
				}
				catch(Exception ex)
				{
					error.Text = T("Couldn't save: {0}", ex.Message);
					error.IsVisible = true;
					return;
				}
			}

			// Switching quick unlock on: Windows Hello or Touch ID gets ready
			// first, and may ask for a face or finger to do it
			bool bQuickOn = bQuick && quick.IsChecked == true;
			if(bQuickOn && !s.QuickUnlock)
			{
				bWorking = true;
				ok.IsEnabled = false;
				error.IsVisible = false;
				try { await QuickUnlock.SetUpAsync(w.TryGetPlatformHandle()?.Handle ?? 0); }
				catch(Exception ex)
				{
					quick.IsChecked = false;
					error.Text = ex is QuickUnlockCancelledException ? T("{0} wasn't set up, so it stays off.", QuickUnlock.Name)
						: ex is QuickUnlockException ? ex.Message : T("{0} didn't work: {1}", QuickUnlock.Name, ex.Message);
					error.IsVisible = true;
					return;
				}
				finally { bWorking = false; ok.IsEnabled = true; }
				if(!w.IsVisible) return; // Closed meanwhile (locked): nothing is changed
			}
			if(bQuick && s.QuickUnlock != bQuickOn)
			{
				s.QuickUnlock = bQuickOn;
				// Off: nothing kept is left behind
				if(!bQuickOn) { try { QuickUnlock.ForgetAll(); } catch(Exception) { } }
			}
			s.Language = (language.SelectedIndex > 0) ? Languages[language.SelectedIndex - 1].Code : string.Empty;
			s.TextSize = TextSize.Choices[Math.Max(0, textSize.SelectedIndex)];
			TextSize.Choose(s.TextSize);
			s.AutoLockMinutes = g_vAutoLock[Math.Max(0, autoLock.SelectedIndex)];
			s.ShowLogos = showLogos.IsChecked == true;
			s.ShowGenericIcons = showGeneric.IsChecked == true;
			s.WarnWeakKeySettings = weak.IsChecked == true;
			s.LockWithSystem = lockWithSystem.IsChecked == true;
			if(bWindows) s.AutoTypeHotkey = strHotkey;
			if(bCapture) s.ProtectFromCapture = capture.IsChecked == true;
			if(bForgetSequences) s.TrustedAutoTypeSequences.Clear();
			s.Save();
			bChanged = true;
			w.Close();
		};
		// Not while Windows Hello or Touch ID is being set up: OK carries on after it
		cancel.Click += (_, _) => { if(!bWorking) w.Close(); };
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape && !bWorking) w.Close(); };

		await w.ShowDialog(owner);
		return bChanged;
	}
}
