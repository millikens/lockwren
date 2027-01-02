using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeePassLib;
using KeePassLib.Security;
using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;

// Screenshots for the user guide: `Lockwren.Tests --screenshots=<folder>`.
// Everything shown is a made-up sample database; nothing of the user's is read.
internal static partial class Program
{
	private const string SampleMaster = "sample only";
	private const string SampleFolder = @"C:\Users\Alex\Documents";
	private static string g_strShots = string.Empty;
	private static readonly IBrush g_brMark = new SolidColorBrush(Color.Parse("#E5484D"));
	private static ContextMenu? g_lastMenu;

	/// <summary>A numbered mark: a box around a control, or for a whole pane
	/// (Region) just the number in its corner.</summary>
	private sealed record Mark(Control Target, int Number, bool Region = false, double Pad = 4);

	private static async Task TakeScreenshots(string strDir, IEnumerable<(string, Func<Task>)> shots)
	{
		g_strShots = Directory.CreateDirectory(strDir).FullName;
		Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
		MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((m, _) => g_lastMenu = m);
		var lFailed = new List<string>();
		foreach((string strName, Func<Task> f) in shots)
		{
			try { await f(); Console.WriteLine("ok    " + strName); }
			catch(Exception ex) { lFailed.Add(strName); Console.WriteLine($"FAIL  {strName}: {ex}"); }
			CloseAll();
			Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
			await Task.Delay(150);
		}
		g_nFailed = lFailed.Count;
	}

	// The main windows ShowMain opened. The tests have no app lifetime, so
	// nothing else lists them.
	private static readonly List<Window> g_lShown = new();

	/// <summary>Every open window, each after the one that owns it.</summary>
	private static List<Window> OpenWindows()
	{
		var l = new List<Window>();
		void Add(Window w) { if(l.Contains(w)) return; l.Add(w); foreach(Window o in w.OwnedWindows) Add(o); }
		foreach(Window w in ((Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime?)Application.Current!.ApplicationLifetime)?.Windows
			?? (IReadOnlyList<Window>)g_lShown.ToList()) Add(w);
		return l;
	}

	/// <summary>Closes every window, dialogs first, without asking about
	/// unsaved changes, so each is let go.</summary>
	private static void CloseAll()
	{
		foreach(Window w in Enumerable.Reverse(OpenWindows()))
		{
			if(w is MainWindow) SetField(w, "m_bCloseConfirmed", true);
			w.Close();
		}
	}

	private static IEnumerable<(string, Func<Task>)> Shots()
	{
		yield return ("unlock", ShotUnlock);
		yield return ("create", ShotCreate);
		yield return ("main window", ShotMain);
		yield return ("main window, dark", ShotMainDark);
		yield return ("entry details", ShotDetails);
		yield return ("entry history", ShotHistory);
		yield return ("entry editor", ShotEditor);
		yield return ("entry editor, more", ShotEditorMore);
		yield return ("password generator", ShotGenerator);
		yield return ("weak passwords", ShotWeak);
		yield return ("database menu", ShotDatabaseMenu);
		yield return ("group menu", ShotGroupMenu);
		yield return ("one-time code setup", ShotOtpSetup);
		yield return ("auto-type question", ShotAutoType);
		yield return ("settings", ShotSettings);
		yield return ("browser integration", ShotBrowserSettings);
		yield return ("browser connect", ShotBrowserConnect);
		yield return ("browser access", ShotBrowserAccess);
		yield return ("passkey save", ShotPasskeySave);
		yield return ("passkey sign-in", ShotPasskeySignIn);
		yield return ("master key", ShotMasterKey);
		yield return ("lock screen", ShotLockScreen);
		yield return ("quick unlock", ShotQuickUnlock);
		yield return ("sync copies", ShotSyncCopies);
		yield return ("several databases", ShotDatabases);
		yield return ("opening another database", ShotOpenAnother);
		yield return ("database menu, several databases", ShotDatabaseMenuMulti);
		yield return ("a database that didn't open", ShotAutoOpenFailed);
		// \\server\share paths are Windows's
		if(OperatingSystem.IsWindows())
			yield return ("opening a database on another computer", ShotAutoOpenNetwork);
		yield return ("browser saving to one of several databases", ShotBrowserSaveTo);
		yield return ("entry menu, several databases", ShotEntryMenuMulti);
	}

	/// <summary>The four pictures in the README, without marks:
	/// `Lockwren.Tests --readme-screenshots=docs\screenshots`.</summary>
	private static IEnumerable<(string, Func<Task>)> ReadmeShots()
	{
		yield return ("main-light", () => ReadmeMain(ThemeVariant.Light, "main-light"));
		yield return ("main-dark", () => ReadmeMain(ThemeVariant.Dark, "main-dark"));
		yield return ("unlock", async () =>
		{
			string strPath = SampleDatabase();
			MainWindow w = await ShowMain(new AppSettings { WarnWeakKeySettings = false, RecentDatabases = { strPath } }, strPath);
			HideFolder((Control)Host(w)!);
			await Render(w, "unlock");
		});
		yield return ("weak-passwords", async () =>
		{
			(MainWindow w, DatabaseViewModel vm) = await OpenSample();
			vm.SelectedNav = vm.Nav.First(n => n.Label == Lang.T("Weak passwords"));
			await Settle();
			await Render(w, "weak-passwords");
		});
	}

	private static async Task ReadmeMain(ThemeVariant theme, string strName)
	{
		Application.Current!.RequestedThemeVariant = theme;
		(MainWindow w, DatabaseViewModel vm) = await OpenSample(880);
		Select(vm, "First Example Bank");
		await Render(w, strName);
	}

	// ---- Shots ----------------------------------------------------------

	private static async Task ShotUnlock()
	{
		string strPath = SampleDatabase();
		var s = new AppSettings { WarnWeakKeySettings = false, RecentDatabases = { strPath } };
		MainWindow w = await ShowMain(s, strPath);
		var v = (Control)Host(w)!;
		HideFolder(v);
		Find<TextBox>(v, "PasswordBox").Text = SampleMaster;
		await Render(w, "unlock", new[] { M(v, "DatabaseButton", 1), M(v, "PasswordBox", 2), M(v, "AddKeyFileButton", 3),
			M(v, "PrimaryButton", 4), M(v, "SwitchModeButton", 5) });
	}

	private static async Task ShotCreate()
	{
		MainWindow w = await ShowMain(new AppSettings { WarnWeakKeySettings = false }, null);
		var v = (Control)Host(w)!;
		Call(v, "OnSwitchMode", v, new RoutedEventArgs());
		await Settle();
		Find<TextBox>(v, "PasswordBox").Text = "plum river candle forty two";
		Find<TextBox>(v, "ConfirmBox").Text = "plum river candle forty two";
		await Render(w, "create", new[] { M(v, "DatabaseButton", 1), M(v, "PasswordBox", 2), M(v, "ConfirmPanel", 3),
			M(v, "AddKeyFileButton", 4), M(v, "PrimaryButton", 5) });
	}

	private static async Task ShotMain()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		Select(vm, "Mail");
		var v = (Control)Host(w)!;
		await Render(w, "main-window", new[]
		{
			new Mark(Text(v, "New entry"), 1), new Mark(Text(v, "Database"), 2), new Mark(Text(v, "Lock"), 3), M(v, "SearchBox", 4)
		});
	}

	private static async Task ShotMainDark()
	{
		Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		Select(vm, "Mail");
		await Render(w, "main-window-dark", Array.Empty<Mark>());
	}

	private static async Task ShotDetails()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample(1100);
		Select(vm, "Mail");
		var v = (Control)Host(w)!;
		var p = Find<EntryPanel>(v, "DetailsPanel");
		await Render(w, "entry-details", new[]
		{
			M(p, "EditButton", 1), M(p, "RevealToggle", 2), M(p, "OtpSection", 3), M(p, "OtpRevealToggle", 4), M(p, "OtpCopyButton", 5),
			M(p, "HistoryButton", 6)
		}, crop: p);
	}

	private static async Task ShotHistory()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample(1100);
		PwEntry pe = Entry(vm, "First Example Bank");
		// Two made-up earlier versions: first a different password, then no PIN
		ProtectedString psPassword = pe.Strings.Get(PwDefs.PasswordField)!, psPin = pe.Strings.Get("PIN")!, psNotes = pe.Strings.Get(PwDefs.NotesField)!;
		DateTime At(int y, int mo, int d, int h, int mi) => new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Local).ToUniversalTime();
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, "Fj7#Rw2!Nc5$"));
		pe.Strings.Remove("PIN");
		pe.Strings.Set(PwDefs.NotesField, new ProtectedString(false, "Branch: Main Street."));
		pe.LastModificationTime = At(2025, 11, 3, 18, 42);
		pe.CreateBackup(vm.Database);
		pe.Strings.Set(PwDefs.PasswordField, psPassword);
		pe.LastModificationTime = At(2026, 4, 21, 9, 15);
		pe.CreateBackup(vm.Database);
		pe.Strings.Set("PIN", psPin);
		pe.Strings.Set(PwDefs.NotesField, psNotes);
		pe.LastModificationTime = At(2026, 12, 12, 20, 7);

		_ = HistoryDialog.ShowAsync(w, pe, vm.Database);
		Window d = await Dialog(w);
		ListBox list = d.GetVisualDescendants().OfType<ListBox>().Single();
		list.SelectedIndex = 2;
		await Settle();
		Button restore = d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == Lang.T("Restore this version"));
		ToggleButton reveal = d.GetVisualDescendants().OfType<ToggleButton>().Single();
		await Render(d, "entry-history", new[] { new Mark(list, 1), new Mark(reveal, 2), new Mark(restore, 3) });
	}

	private static async Task ShotEditor()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample(1100);
		Select(vm, "First Example Bank");
		BeginEdit(w);
		var p = Find<EntryPanel>((Control)Host(w)!, "DetailsPanel");
		await Render(w, "entry-editor", new[]
		{
			M(p, "GenerateButton", 1), M(p, "SetUpOtpButton", 2), M(p, "AutoTypeBox", 3), M(p, "GroupBox", 4),
			M(p, "ExpiresSwitch", 5), M(p, "SaveButton", 6)
		}, crop: p);
	}

	private static async Task ShotEditorMore()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample(1100);
		Select(vm, "Work laptop");
		BeginEdit(w);
		var p = Find<EntryPanel>((Control)Host(w)!, "DetailsPanel");
		Find<Control>(p, "AddFileButton").BringIntoView();
		await Settle();
		await Render(w, "entry-editor-fields", new[] { M(p, "AddFieldButton", 1), M(p, "AttachmentsPanel", 2), M(p, "AddFileButton", 3) }, crop: p);
	}

	private static async Task ShotGenerator()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample(1100);
		Select(vm, "First Example Bank");
		BeginEdit(w);
		var p = Find<EntryPanel>((Control)Host(w)!, "DetailsPanel");
		Button gen = Find<Button>(p, "GenerateButton");
		gen.Flyout!.ShowAt(gen);
		await Settle();
		await Render(w, "password-generator", new[] { new Mark(gen, 1) }, new[] { PopupOf(gen.Flyout) });
	}

	private static async Task ShotWeak()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		vm.SelectedNav = vm.Nav.First(n => n.Label == Lang.T("Weak passwords"));
		await Settle();
		var v = (Control)Host(w)!;
		var nav = Find<ListBox>(v, "NavList");
		var item = (Control)nav.ContainerFromIndex(vm.Nav.ToList().FindIndex(n => n.Label == Lang.T("Weak passwords")))!;
		await Render(w, "weak-passwords", new[] { new Mark(item, 1, Pad: 2) });
	}

	private static async Task ShotDatabaseMenu()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		var b = Find<Button>((Control)Host(w)!, "DatabaseMenuButton");
		b.Flyout!.ShowAt(b);
		await Settle();
		await Render(w, "database-menu", new[] { new Mark(b, 1) }, new[] { PopupOf(b.Flyout) });
	}

	private static async Task ShotGroupMenu()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		var v = (DatabaseView)Host(w)!;
		var nav = Find<ListBox>(v, "NavList");
		int i = vm.Nav.ToList().FindIndex(n => n.Label == "Banking");
		var item = (Control)nav.ContainerFromIndex(i)!;
		g_lastMenu = null;
		Call(v, "OnNavContextRequested", nav, new ContextRequestedEventArgs { Source = item });
		await Settle();
		await Render(w, "group-menu", new[] { new Mark(item, 1) }, new[] { PopupOf(g_lastMenu!) },
			popupAt: Where(item, w) + new Point(150, item.Bounds.Height - 6));
	}

	private static async Task ShotOtpSetup()
	{
		(MainWindow w, _) = await OpenSample();
		_ = OtpSetupDialog.ShowAsync(w, "Mail");
		Window d = await Dialog(w);
		d.GetVisualDescendants().OfType<TextBox>().First().Text = "JBSWY3DPEHPK3PXP";
		await Render(d, "otp-setup");
	}

	private static async Task ShotAutoType()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		PwEntry pe = Entry(vm, "Mail");
		_ = AutoTypePickDialog.ShowAsync(w, "Sign in - Mail - Example Browser", "browser.exe",
			new[] { new AutoTypeCandidate(pe, "{USERNAME}{TAB}{TAB}{PASSWORD}{ENTER}", AutoTypeMatchKind.Title) },
			(AutoTypeTrust)Field(w, "m_autoTypeTrust")!);
		Window d = await Dialog(w);
		await Render(d, "auto-type-question");
	}

	private static async Task ShotSettings()
	{
		(MainWindow w, _) = await OpenSample();
		_ = SettingsDialog.ShowAsync(w, new AppSettings());
		Window d = await Dialog(w);
		await Render(d, "settings");
	}

	private static async Task ShotBrowserSettings()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		vm.Database.CustomData.Set(BrowserProtocol.KeyPrefix + "Edge on Alex's laptop", "sample");
		vm.Database.CustomData.Set(BrowserProtocol.CreatedPrefix + "Edge on Alex's laptop", "12/1/2026 9:30 AM");
		_ = BrowserDialogs.ShowSettingsAsync(w, new AppSettings { BrowserIntegration = true }, vm.Database, _ => null, () => { }, null, () => { });
		Window d = await Dialog(w);
		await Render(d, "browser-integration");
	}

	private static async Task ShotBrowserConnect()
	{
		(MainWindow w, _) = await OpenSample();
		_ = ((IBrowserHost)w).AskConnectionNameAsync();
		Window d = await Dialog(w);
		d.GetVisualDescendants().OfType<TextBox>().First().Text = "Edge on Alex's laptop";
		await Render(d, "browser-connect");
	}

	private static async Task ShotBrowserAccess()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		_ = ((IBrowserHost)w).AskAccessAsync("shop.example.com", null, new[] { Entry(vm, "Example Store") });
		Window d = await Dialog(w);
		await Render(d, "browser-access");
	}

	private static async Task ShotPasskeySave()
	{
		(MainWindow w, _) = await OpenSample();
		_ = ((IBrowserHost)w).ConfirmPasskeyAsync("photos.example.com", "photos.example.com", "alex@example.com", Array.Empty<Passkey>());
		Window d = await Dialog(w);
		await Render(d, "passkey-save");
	}

	private static async Task ShotPasskeySignIn()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		_ = ((IBrowserHost)w).ChoosePasskeyAsync("photos.example.com", "photos.example.com", new[] { Passkey.FromEntry(Entry(vm, "Photo Prints"))! });
		Window d = await Dialog(w);
		await Render(d, "passkey-sign-in");
	}

	private static async Task ShotMasterKey()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		_ = MasterKeyDialog.ShowAsync(w, vm.Database.MasterKey, "Family Passwords");
		Window d = await Dialog(w);
		await Render(d, "master-key");
	}

	private static async Task ShotLockScreen()
	{
		(MainWindow w, _) = await OpenSample();
		await Invoke(w, "LockUnattendedAsync");
		await Settle();
		var v = (UnlockView)Host(w)!;
		HideFolder(v);
		Unlock(v, "not the password");
		await Task.Delay(1500);
		await Render(w, "lock-screen", new[] { M(v, "PasswordBox", 1), M(v, "ErrorText", 2) });
	}

	/// <summary>The lock screen offering Windows Hello (played by FakeHello).</summary>
	private static async Task ShotQuickUnlock()
	{
		FakeHello f = UseFakeHello();
		f.Name = "Windows Hello";
		try
		{
			(MainWindow w, DatabaseViewModel vm) = await OpenSample();
			var s = (AppSettings)Field(w, "m_settings")!;
			s.QuickUnlock = true;
			s.AddRecent(vm.FilePath); // As opening it from the unlock screen does
			QuickUnlock.Remember(vm.FilePath, vm.Database.MasterKey);
			await w.LockAsync();
			await Settle();
			var v = (UnlockView)Host(w)!;
			HideFolder(v);
			await Render(w, "quick-unlock", new[] { M(v, "QuickUnlockButton", 1) });
		}
		finally { EndFakeHello(); }
	}

	/// <summary>The question about copies a sync service left beside the
	/// database. The copies are removed again, so other pictures don't ask.</summary>
	private static async Task ShotSyncCopies()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		string strStem = Path.Combine(Path.GetDirectoryName(vm.FilePath)!, Path.GetFileNameWithoutExtension(vm.FilePath));
		string[] vCopies = { strStem + " (Alex's conflicted copy 2026-12-18).kdbx", strStem + "-LAPTOP.kdbx" };
		try
		{
			foreach(string s in vCopies) File.Copy(vm.FilePath, s, true);
			await vm.LookForCopiesAsync();
			Window d = await Dialog(w);
			await Render(d, "sync-copies");
		}
		finally { foreach(string s in vCopies) File.Delete(s); }
	}

	// ---- Helpers --------------------------------------------------------

	private static Mark M(Control root, string strName, int n) => new(Find<Control>(root, strName), n);

	/// <summary>The button or label showing exactly this text, in the
	/// language the screenshots are taken in.</summary>
	private static Control Text(Control root, string strEnglish)
	{
		string str = Lang.T(strEnglish);
		return root.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible &&
			(b.Content as string == str || b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == str)))
		?? (Control?)root.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && t.Text == str)
		?? throw new TestException("no \"" + str + "\"");
	}

	private static PwEntry Entry(DatabaseViewModel vm, string strTitle) =>
		vm.Database.RootGroup.GetEntries(true).First(e => e.Strings.ReadSafe(PwDefs.TitleField) == strTitle);

	/// <summary>Shows a neutral folder instead of the temporary one.</summary>
	private static void HideFolder(Control v) => Find<TextBlock>(v, "FilePathText").Text = SampleFolder;

	private static TopLevel PopupOf(object o) =>
		TopLevel.GetTopLevel(o is PopupFlyoutBase f ? f.Popup.Child : (Visual)o) as PopupRoot ?? throw new TestException("popup not open as a window");

	private static async Task<MainWindow> ShowMain(AppSettings s, string? strPath, double dHeight = 760)
	{
		var w = new MainWindow(s, strPath)
		{
			ShowActivated = false, ShowInTaskbar = false, Width = 1280, Height = dHeight, // The width MainWindow opens at
			WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-4000, -4000)
		};
		g_lShown.Add(w);
		w.Closed += (_, _) => g_lShown.Remove(w);
		w.Show();
		await Settle();
		return w;
	}

	private static async Task<(MainWindow, DatabaseViewModel)> OpenSample(double dHeight = 760)
	{
		string strPath = SampleDatabase();
		MainWindow w = await ShowMain(new AppSettings { WarnWeakKeySettings = false }, strPath, dHeight);
		var pd = new PwDatabase();
		pd.Open(KeePassLib.Serialization.IOConnectionInfo.FromPath(strPath), Key(SampleMaster), null);
		w.OpenDatabase(pd, strPath);
		await Settle();
		return (w, (DatabaseViewModel)Field(w, "m_vm")!);
	}

	private static void Select(DatabaseViewModel vm, string strTitle) =>
		vm.SelectedEntry = vm.Entries.First(e => e.Entry.Strings.ReadSafe(PwDefs.TitleField) == strTitle);

	private static async Task Settle()
	{
		// Checking needs less time than a picture: long enough for the 0.2 s fades
		await Task.Delay(g_lLayout != null ? 150 : 350);
		await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
	}

	/// <summary>Where a control is in the window, in window units.</summary>
	private static Point Where(Visual v, TopLevel tl)
	{
		PixelPoint a = v.PointToScreen(new Point()), b = tl.PointToScreen(new Point());
		return new Point((a.X - b.X) / tl.RenderScaling, (a.Y - b.Y) / tl.RenderScaling);
	}

	/// <summary>Prints each line of text that doesn't fit the room it was
	/// given, so a long translation that gets cut off shows up.</summary>
	private static void ReportClipped(TopLevel tl, string strShot)
	{
		foreach(string s in Clipped(tl)) Console.WriteLine($"      {s} in {strShot}");
	}

	private static IEnumerable<string> Clipped(TopLevel tl)
	{
		// Faded out to nothing, as the entry panel's other mode is: not there to see
		static bool Faded(Visual v) => v.GetSelfAndVisualAncestors().Any(a => a.Opacity == 0);
		var seen = new HashSet<string>();
		foreach(TextBlock t in tl.GetVisualDescendants().OfType<TextBlock>())
		{
			string str = t.Text ?? string.Empty;
			// Text that ends in "…" when it's long (names, addresses, paths) is cut short on purpose
			if(str.Length == 0 || !t.IsEffectivelyVisible || Faded(t) || t.TextWrapping != TextWrapping.NoWrap || t.TextTrimming != TextTrimming.None ||
				!seen.Add(str)) continue;
			var ft = new FormattedText(str, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
				new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, null);
			double dNeed = ft.WidthIncludingTrailingWhitespace + t.Padding.Left + t.Padding.Right;
			if(dNeed > t.Bounds.Width + 1)
				yield return $"clipped: \"{str.Replace("\n", " / ")}\" needs {dNeed:0}, has {t.Bounds.Width:0}";
			// Or given the room, but cut off by what it's in, such as a text box's hint.
			// Something with no size yet hasn't been laid out (the first window of a
			// run on CI's Macs never gets one), so it can't say
			else if(t.GetVisualAncestors().OfType<Control>().FirstOrDefault(c => c.ClipToBounds || c is Avalonia.Controls.Presenters.ScrollContentPresenter) is Control clip &&
				clip.Bounds.Width > 0 &&
				t.TranslatePoint(new Point(), clip) is Point p && p.X + dNeed > clip.Bounds.Width + 1)
				yield return $"cut off: \"{str.Replace("\n", " / ")}\" needs {p.X + dNeed:0}, has {clip.Bounds.Width:0} in {clip.GetType().Name} {clip.Name}".TrimEnd();
		}
		foreach(Control c in tl.GetVisualDescendants().OfType<Control>().Where(c => c is Button or TextBox or ComboBox && c.IsEffectivelyVisible && !Faded(c)))
		{
			if(c.GetVisualAncestors().Any(a => a is ScrollViewer)) continue;
			if(c.TranslatePoint(new Point(c.Bounds.Width, 0), tl) is Point pRight && pRight.X > tl.ClientSize.Width + 1)
				yield return $"off the window: {c.GetType().Name} {c.Name} {(c as ContentControl)?.Content as string} " +
					$"({Avalonia.Automation.AutomationProperties.GetName(c)}, in {c.GetVisualAncestors().OfType<Control>().FirstOrDefault(x => !string.IsNullOrEmpty(x.Name))?.Name})";
		}
	}

	/// <summary>Saves the window at twice its size, with any open popups drawn
	/// where they are, numbered marks, and cut down to one control if asked.</summary>
	private static async Task Render(TopLevel tl, string strName, Mark[]? vMarks = null, TopLevel[]? vPopups = null, Control? crop = null,
		Point? popupAt = null)
	{
		await Settle();
		foreach(Control t in tl.GetVisualDescendants().OfType<Control>().Where(c => c.Name == "Toast")) t.IsVisible = false; // Status notices
		await Settle();
		if(g_lLayout != null)
		{
			// On a Mac the first window can still be sizing itself here
			for(int i = 0; i < 60 && tl.ClientSize.Width < 1; ++i) await Task.Delay(50);
			await Settle();
			CheckLayout(tl, strName);
			foreach(TopLevel pop in vPopups ?? Array.Empty<TopLevel>()) CheckLayout(pop, strName + ", menu");
			return;
		}
		ReportClipped(tl, strName);
		foreach(TopLevel pop in vPopups ?? Array.Empty<TopLevel>()) ReportClipped(pop, strName);
		const double Scale = 2;
		var dpi = new Vector(96 * Scale, 96 * Scale);
		Size size = tl.ClientSize;
		RenderTargetBitmap Snap(TopLevel t)
		{
			var b = new RenderTargetBitmap(new PixelSize((int)(t.ClientSize.Width * Scale), (int)(t.ClientSize.Height * Scale)), dpi);
			b.Render(t);
			return b;
		}
		var px = new PixelSize((int)(size.Width * Scale), (int)(size.Height * Scale));
		using RenderTargetBitmap shot = Snap(tl);
		using var full = new RenderTargetBitmap(px, dpi);
		using(DrawingContext dc = full.CreateDrawingContext())
		{
			// Source rectangles are in the bitmap's pixels, the rest in window units
			dc.DrawImage(shot, new Rect(0, 0, px.Width, px.Height), new Rect(size));
			foreach(TopLevel pop in vPopups ?? Array.Empty<TopLevel>())
			{
				using RenderTargetBitmap b = Snap(pop);
				dc.DrawImage(b, new Rect(0, 0, b.PixelSize.Width, b.PixelSize.Height), new Rect(popupAt ?? Where(pop, tl), pop.ClientSize)); // popupAt: where a menu opened at the pointer would be
			}
			foreach(Mark m in vMarks ?? Array.Empty<Mark>())
			{
				Rect r = new Rect(Where(m.Target, tl), m.Target.Bounds.Size).Intersect(new Rect(size));
				Point c;
				if(m.Region) c = new Point(r.X + r.Width / 2, r.Y + 6); // A whole pane: the number on its top edge, no box over it
				else
				{
					r = r.Inflate(m.Pad);
					dc.DrawRectangle(null, new Pen(g_brMark, 2.5), r, 6, 6);
					c = new Point(Math.Max(13, r.X), Math.Max(13, r.Y));
				}
				dc.DrawEllipse(g_brMark, new Pen(Brushes.White, 2), c, 12, 12);
				var t = new FormattedText(m.Number.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
					new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), 14, Brushes.White);
				dc.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
			}
		}
		string strFile = Path.Combine(g_strShots, strName + ".png");
		if(crop == null) { full.Save(strFile); return; }

		Rect rc = new Rect(Where(crop, tl), crop.Bounds.Size).Inflate(new Thickness(14, 14, 14, 14)).Intersect(new Rect(size));
		var pxCrop = new PixelSize((int)(rc.Width * Scale), (int)(rc.Height * Scale));
		using var cut = new RenderTargetBitmap(pxCrop, dpi);
		using(DrawingContext dc = cut.CreateDrawingContext())
			dc.DrawImage(full, new Rect(rc.X * Scale, rc.Y * Scale, rc.Width * Scale, rc.Height * Scale), new Rect(rc.Size));
		cut.Save(strFile);
	}

	// ---- The sample database ---------------------------------------------

	private static string SampleDatabase()
	{
		string strPath = Path.Combine(g_strDir, "Family Passwords.kdbx");
		var pd = new PwDatabase();
		pd.New(KeePassLib.Serialization.IOConnectionInfo.FromPath(strPath), Key(SampleMaster));
		pd.RootGroup.Name = "Family Passwords";
		PwGroup G(string s, PwIcon i) { var pg = new PwGroup(true, true, s, i); pd.RootGroup.AddGroup(pg, true); return pg; }
		PwGroup pgEmail = G("Email", PwIcon.EMail), pgBank = G("Banking", PwIcon.Money), pgShop = G("Shopping", PwIcon.Package),
			pgWork = G("Work", PwIcon.Folder), pgHome = G("Home", PwIcon.Home);

		PwEntry E(PwGroup pg, string strTitle, string strUser, string strPassword, string strUrl, string strNotes = "")
		{
			var pe = new PwEntry(true, true);
			pe.Strings.Set(PwDefs.TitleField, new ProtectedString(false, strTitle));
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(false, strUser));
			pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, strPassword));
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
			pe.Strings.Set(PwDefs.NotesField, new ProtectedString(false, strNotes));
			pg.AddEntry(pe, true);
			return pe;
		}

		PwEntry peMail = E(pgEmail, "Mail", "alex@example.com", "tR7#vQ2!mZ9$kL4p", "https://mail.example.com");
		Totp.WriteToEntry(peMail, Totp.Parse("JBSWY3DPEHPK3PXP", out _)!, "Mail", "alex@example.com");
		E(pgEmail, "Old school account", "alex.rivera", "Wq8&nB3@xF6^", "https://webmail.example.org");

		PwEntry peBank = E(pgBank, "First Example Bank", "alex.rivera", "Kp4!Ve9#Tm2$Rx7&", "https://bank.example.com",
			"Branch: Main Street. Call 555-0100 if the card is lost.");
		peBank.Strings.Set("PIN", new ProtectedString(true, "4821"));
		peBank.Expires = true;
		peBank.ExpiryTime = DateTime.UtcNow.AddDays(9);
		peBank.Tags = new List<string> { "money", "important" };
		E(pgBank, "Credit card", "alex.rivera", "Hm3$Lq8!Zs5#", "https://card.example.com");

		E(pgShop, "Example Store", "alex@example.com", "summer2024", "https://shop.example.com");
		E(pgShop, "Book Corner", "alex@example.com", "summer2024", "https://books.example.net");
		PwEntry pePhotos = E(pgShop, "Photo Prints", "alex@example.com", string.Empty, "https://photos.example.com");
		using(var k = ECDsa.Create(ECCurve.NamedCurves.nistP256))
			Passkey.Store(pePhotos, "photos.example.com", "alex@example.com", WebAuthn.B64Url(RandomNumberGenerator.GetBytes(16)),
				WebAuthn.B64Url(RandomNumberGenerator.GetBytes(16)), k.ExportPkcs8PrivateKeyPem());

		PwEntry peLaptop = E(pgWork, "Work laptop", "arivera", "Nb6@Yc1%Gd8*Jf3", string.Empty, "Recovery codes are attached.");
		peLaptop.Binaries.Set("recovery-codes.txt", new ProtectedBinary(true, Encoding.UTF8.GetBytes("1111-2222\n3333-4444\n")));
		E(pgWork, "Team chat", "arivera@work.example", "Ux5^Ps2&Wk9!", "https://chat.work.example");

		PwEntry peWifi = E(pgHome, "Home Wi-Fi", "Rivera-Home", "plum-river-candle-42", string.Empty);
		peWifi.Strings.Set("Router admin page", new ProtectedString(false, "http://192.168.1.1"));
		E(pgHome, "Streaming", "alex@example.com", "abc123", "https://tv.example.com");

		pd.Save(null);
		return strPath;
	}
	/// <summary>The sample database with a team's open beside it and another
	/// locked, as the screenshots and layout checks show them.</summary>
	private static async Task<(MainWindow, DatabaseViewModel)> OpenSampleWithTeam(double dHeight = 760)
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample(dHeight);
		string strTeam = Path.Combine(g_strDir, "Team-Acme.kdbx");
		if(!File.Exists(strTeam))
		{
			CreateTeam("Team-Acme", "Shared Wi-Fi");
			var pd = new PwDatabase();
			pd.Open(KeePassLib.Serialization.IOConnectionInfo.FromPath(strTeam), Key(TeamMaster), null);
			foreach(string s in new[] { "Office printer", "Company newsletter", "Build server" }) pd.RootGroup.AddEntry(NewEntry(s), true);
			pd.RootGroup.AddGroup(new PwGroup(true, true, "Clients", PwIcon.Folder), true);
			pd.Save(null);
			pd.Close();
		}
		await OpenTeam(w, vm, strTeam);
		vm.AddLocked(Path.Combine(g_strDir, "Family.kdbx"));
		vm.SelectedNav = vm.Nav[0];
		await Settle();
		return (w, vm);
	}

	private static async Task ShotDatabases()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSampleWithTeam();
		Select(vm, "Shared Wi-Fi");
		await Settle();
		await Render(w, "databases");
	}

	private static async Task ShotOpenAnother()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		await Run(w, "OpenAnotherAsync", Path.Combine(g_strDir, "Family.kdbx"));
		await Settle();
		await Render(w, "open-another");
	}

	private static async Task ShotDatabaseMenuMulti()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSampleWithTeam();
		vm.SelectedNav = vm.Nav.First(n => n.Kind == NavKind.Database && n.Slot?.Vm != null && n.Slot != vm.Slots[0]);
		var b = Find<Button>((Control)Host(w)!, "DatabaseMenuButton");
		b.Flyout!.ShowAt(b);
		await Settle();
		await Render(w, "database-menu-multi", new[] { new Mark(b, 1) }, new[] { PopupOf(b.Flyout) });
	}
	/// <summary>The sample database opening a team's whose saved password no longer works.</summary>
	private static async Task ShotAutoOpenFailed()
	{
		string strTeam = Path.Combine(g_strDir, "Team-Stale.kdbx");
		if(!File.Exists(strTeam)) CreateNamed("Team-Stale.kdbx", "Team – Acme", TeamMaster);
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		var pe = new PwEntry(true, true);
		pe.Strings.Set(PwDefs.TitleField, new ProtectedString(false, "Team – Acme"));
		pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strTeam));
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, "the old one"));
		DatabaseSlot slot = vm.AddLocked(strTeam);
		var target = new AutoOpenTarget(pe, strTeam, null, false, false);
		slot.AutoOpenEntry = pe;
		slot.AutoOpenSource = vm;
		await (Task)Call(w, "OpenWithEntryAsync", slot, target)!;
		vm.SelectedNav = vm.Nav.First(n => n.Slot == slot);
		await Settle();
		await Render(w, "auto-open-failed");
	}

	/// <summary>The question before opening a database on another computer.</summary>
	private static async Task ShotAutoOpenNetwork()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSample();
		string strUnc = @"\\fileserver\team\Team.kdbx";
		var pe = new PwEntry(true, true);
		pe.Strings.Set(PwDefs.TitleField, new ProtectedString(false, "Team – Acme"));
		pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUnc));
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, TeamMaster));
		AutoOpen.FindGroup(vm.Database)?.Entries.Clear();
		PwGroup pg = AutoOpen.FindGroup(vm.Database) ?? new PwGroup(true, true, AutoOpen.GroupName, PwIcon.FolderOpen);
		if(pg.ParentGroup == null) vm.Database.RootGroup.AddGroup(pg, true);
		pg.AddEntry(pe, true);
		Call(w, "FollowAutoOpen", vm);
		vm.SelectedNav = vm.Nav.First(n => n.Slot?.IsPath(strUnc) == true);
		Window d = await Dialog(w);
		await Settle();
		await Render(d, "auto-open-network");
	}
	/// <summary>A browser saving a new login, with two databases open.</summary>
	private static async Task ShotBrowserSaveTo()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSampleWithTeam();
		_ = ((IBrowserHost)w).ChooseDatabaseAsync("shop.example.com");
		Window d = await Dialog(w);
		await Settle();
		await Render(d, "browser-save-to");
	}
	/// <summary>The entry menu with several databases open, Move to opened.</summary>
	private static async Task ShotEntryMenuMulti()
	{
		(MainWindow w, DatabaseViewModel vm) = await OpenSampleWithTeam();
		var v = (DatabaseView)Host(w)!;
		Check(OpenEntryMenu(v, vm, "Book Corner", out ContextMenu? menu), "no entry menu");
		var list = Find<ListBox>(v, "EntryList");
		var item = (Control)list.ContainerFromIndex(vm.Entries.ToList().FindIndex(e => e.Title == "Book Corner"))!;
		await Settle();
		await Render(w, "entry-menu-multi", new[] { new Mark(item, 1) }, new[] { PopupOf(menu!) },
			popupAt: Where(item, w) + new Point(200, item.Bounds.Height - 6));
	}
}
