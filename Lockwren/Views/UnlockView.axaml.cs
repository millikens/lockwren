using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Lockwren.Services;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

public partial class UnlockView : UserControl
{
	/// <summary>The app version, as set in the project file (e.g. 26.3.0).</summary>
	private static string AppVersion => typeof(UnlockView).Assembly.GetName().Version?.ToString(3) ?? string.Empty;

	private static FilePickerFileType Kdbx() => new FilePickerFileType(T("KeePass database"))
	{
		Patterns = new[] { "*.kdbx" }
	};

	private readonly AppSettings m_settings;
	private string? m_strPath;
	private string? m_strKeyFile;
	private bool m_bCreate;
	private bool m_bBusy;

	private Func<CompositeKey, bool>? m_fResume;

	public event Action<PwDatabase, string>? Unlocked;

	/// <summary>Raised in place of Unlocked by a screen that covers an open database.</summary>
	public event Action? Resumed;

	/// <summary>The form opening another database was cancelled.</summary>
	public event Action? Cancelled;

	/// <summary>Why a file can't be opened here (it's open already), or null.</summary>
	public Func<string, string?>? CheckPath { get; set; }

	// ---- Opening another database in the window ------------------------

	private sealed class InPlace
	{
		public required string HomeName;
		public bool FixedPath, OfferRemember;
		public string? Heading, Sub, Button;
	}
	private InPlace? m_inPlace;
	private KeePassLib.Security.ProtectedString? m_psTyped;

	/// <summary>Makes this the form that opens another database beside
	/// strHomeName, in place of the entry list: no brand panel, Cancel in
	/// place of "New to Lockwren?". bFixedPath: only that database (a locked
	/// one in the sidebar). strHeading, strSub, strButton replace the usual words.</summary>
	public void ShowInPlace(string strHomeName, string? strPath, bool bCreate = false, bool bFixedPath = false,
		bool bOfferRemember = false, string? strHeading = null, string? strSub = null, string? strButton = null)
	{
		m_inPlace = new InPlace
		{
			HomeName = strHomeName, FixedPath = bFixedPath, OfferRemember = bOfferRemember && !bCreate,
			Heading = strHeading, Sub = strSub, Button = strButton
		};
		m_bCreate = bCreate;
		m_strPath = strPath != null ? Path.GetFullPath(strPath) : null;
		m_strKeyFile = null; // The first database's key file isn't this one's
		BrandPanel.IsVisible = false;
		RootGrid.ColumnDefinitions[0].Width = new GridLength(0);
		UpdateUi();
	}

	public bool IsInPlace => m_inPlace != null;
	public string? SelectedPath => m_strPath;

	/// <summary>"Open it with … from now on" was ticked.</summary>
	public bool Remember => m_inPlace?.OfferRemember == true && RememberCheck.IsChecked == true;

	/// <summary>The master password just typed, kept only while Unlocked is
	/// raised and only if Remember is ticked, to save it in the first database.</summary>
	public KeePassLib.Security.ProtectedString? TypedPassword => m_psTyped;

	/// <summary>Keep the typed password while Unlocked is raised even without
	/// Remember: to update an AutoOpen entry whose password stopped working.</summary>
	public bool KeepTypedPassword { get; set; }

	/// <summary>The key file used, if any.</summary>
	public string? KeyFilePath => m_strKeyFile;

	/// <summary>Which databases open with the selected one, shown under the
	/// picker ("Also opens: Team – Acme"); kept in the settings, as the
	/// database itself can't be read yet.</summary>
	private void UpdateAlsoOpens()
	{
		List<string>? l = null;
		if(m_inPlace == null && !m_bCreate && m_strPath != null) m_settings.AlsoOpens.TryGetValue(FullPath(m_strPath), out l);
		AlsoOpensText.IsVisible = l is { Count: > 0 };
		AlsoOpensText.Text = l is { Count: > 0 } ? T("Also opens: {0}", string.Join(", ", l)) : string.Empty;
	}

	private string PrimaryText(bool bBusy) =>
		bBusy ? (m_bCreate ? T("Creating…") : T("Unlocking…")) :
		m_inPlace?.Button ?? (m_inPlace != null ? (m_bCreate ? T("Create and add") : T("Unlock and add")) :
		m_bCreate ? T("Create database") : T("Unlock"));

	/// <summary>Makes this the lock screen of a database that is still open
	/// because it has changes that aren't saved yet. fKeyIsRight checks the
	/// master key against the open database's.</summary>
	public void CoverOpenDatabase(string strPath, Func<CompositeKey, bool> fKeyIsRight)
	{
		m_strPath = strPath;
		m_fResume = fKeyIsRight;
		UpdateUi();
	}

	/// <summary>The covered database has been saved and closed; from here on
	/// this is the ordinary unlock screen.</summary>
	public void EndCover()
	{
		m_fResume = null;
		UpdateUi();
	}

	public UnlockView() : this(new AppSettings(), null) { }

	/// <param name="strPath">Database to preselect, e.g. from the command line.</param>
	private readonly Avalonia.Threading.DispatcherTimer m_idleClear;

	public UnlockView(AppSettings s, string? strPath)
	{
		InitializeComponent();
		m_settings = s;
		if(strPath != null) m_strPath = Path.GetFullPath(strPath);
		else if(File.Exists(s.LastDatabasePath)) m_strPath = s.LastDatabasePath;
		if(File.Exists(s.LastKeyFilePath)) m_strKeyFile = s.LastKeyFilePath;
		if(s.RecentDatabases.Count == 0 && File.Exists(s.LastDatabasePath)) s.RecentDatabases.Add(s.LastDatabasePath!);

		VersionText.Text = T("Version {0} · Based on KeePass {1}", AppVersion, PwDefs.VersionString) + "\n" + T("Free and open source (GPL)");
		Check1.Data = Icons.Check;
		Check2.Data = Icons.Check;
		Check3.Data = Icons.Check;
		DatabaseIcon.Data = Icons.Database;
		ChevronIcon.Data = Icons.ChevronDown;
		KeyIcon.Data = Icons.Key;
		KeyFileIcon.Data = Icons.Key;
		RevealIcon.Data = Icons.Eye;
		QuickUnlockIcon.Data = OperatingSystem.IsMacOS() ? Icons.Fingerprint : Icons.FaceScan;

		// A password typed and then left there (the user called away) is
		// cleared after a minute, rather than waiting for anyone to press Enter
		m_idleClear = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
		m_idleClear.Tick += (_, _) =>
		{
			m_idleClear.Stop();
			if(m_bBusy) return;
			PasswordBox.Text = string.Empty;
			ConfirmBox.Text = string.Empty;
		};
		void Typed() { m_idleClear.Stop(); if(!string.IsNullOrEmpty(PasswordBox.Text) || !string.IsNullOrEmpty(ConfirmBox.Text)) m_idleClear.Start(); }
		PasswordBox.TextChanged += (_, _) => { HideError(); UpdateNewStrength(); Typed(); };
		ConfirmBox.TextChanged += (_, _) => { HideError(); Typed(); };
		DetachedFromVisualTree += (_, _) => m_idleClear.Stop();
		// Focus once the window is really shown; focus set while it is still
		// opening is lost
		Loaded += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => PasswordBox.Focus(),
			Avalonia.Threading.DispatcherPriority.Input);
		// Escape cancels opening another database
		KeyDown += (_, e) =>
		{
			if(e.Key == Avalonia.Input.Key.Escape && m_inPlace != null && !m_bBusy) { e.Handled = true; Cancelled?.Invoke(); }
		};
		UpdateUi();
	}

	private void UpdateUi()
	{
		bool bCover = m_fResume != null;
		Heading.Text = m_bCreate ? T("Create a database") : T("Welcome back");
		Subheading.Text = m_bCreate
			? T("Choose where to save it and pick a master password. It's the only password you'll need to remember.")
			: bCover ? T("Locked with unsaved changes. Enter your master password to carry on where you were.")
			: T("Enter your master password to unlock your database.");
		SwitchModeRow.IsVisible = SwitchModeLine.IsVisible = !bCover;
		DatabaseLabel.Text = m_bCreate ? T("Save as") : T("Database");
		ConfirmPanel.IsVisible = m_bCreate;
		PrimaryButton.Content = PrimaryText(false);
		SwitchModePrompt.Text = m_bCreate ? T("Already have a database?") : T("New to Lockwren?");
		SwitchModeButton.Content = m_bCreate ? T("Open it instead") : T("Create a database");
		SwitchModePrompt.IsVisible = m_inPlace == null;
		RememberPanel.IsVisible = m_inPlace?.OfferRemember == true;
		if(m_inPlace is InPlace ip)
		{
			Heading.Text = ip.Heading ?? (m_bCreate ? T("Create another database") : T("Open another database"));
			Subheading.Text = ip.Sub ?? (m_bCreate
				? T("It opens beside {0}. Choose where to save it and pick its master password.", ip.HomeName)
				: T("It opens beside {0}, and search covers it too. Enter its master password.", ip.HomeName));
			SwitchModeButton.Content = T("Cancel");
			RememberText.Text = T("Open it with {0} from now on", ip.HomeName);
			RememberNote.Text = T("Its master password is saved in {0}, so whoever can open {0} can open this database too.", ip.HomeName);
		}
		UpdateAlsoOpens();

		FileNameText.Text = m_strPath != null ? Path.GetFileName(m_strPath)
			: (m_bCreate ? T("Choose a location…") : T("Choose a database…"));
		FilePathText.Text = m_strPath != null ? Path.GetDirectoryName(m_strPath)
			: (m_bCreate ? T("A new .kdbx file") : T("Open a .kdbx file"));
		ChevronIcon.IsVisible = !m_bCreate && !bCover && m_inPlace?.FixedPath != true;

		KeyFileRow.IsVisible = m_strKeyFile != null;
		AddKeyFileButton.IsVisible = m_strKeyFile == null;
		KeyFileText.Text = m_strKeyFile != null ? Path.GetFileName(m_strKeyFile) : string.Empty;
		UpdateNewStrength();
		UpdateQuickUnlock();
	}

	/// <summary>Offers Windows Hello or Touch ID if a key is kept for this
	/// database; says why not if it has expired.</summary>
	private void UpdateQuickUnlock()
	{
		QuickUnlock.KeptState st = QuickUnlock.KeptState.None;
		if(!m_bCreate && m_strPath != null && QuickUnlock.IsOn(m_settings))
		{
			try { st = QuickUnlock.State(m_strPath); }
			catch(Exception) { } // Never in the way of the master password
		}
		QuickUnlockButton.IsVisible = st == QuickUnlock.KeptState.Ready;
		QuickUnlockText.Text = T("Unlock with {0}", QuickUnlock.Name);
		// Its words are inside a panel, which screen readers don't look into
		Avalonia.Automation.AutomationProperties.SetName(QuickUnlockButton, QuickUnlockText.Text);
		// Over unsaved changes, that's still said first
		if(st == QuickUnlock.KeptState.Expired)
			Subheading.Text = m_fResume != null ? Subheading.Text + "\n" + QuickUnlock.ExpiredMessage : QuickUnlock.ExpiredMessage;
	}

	private void UpdateNewStrength()
	{
		if(!m_bCreate) return;
		uint u = PasswordStrength.EstimateBits(PasswordBox.Text);
		NewStrengthText.Text = PasswordStrength.Describe(u);
		NewStrengthBar.Value = PasswordStrength.Fraction(u);
	}

	private void OnRevealChanged(object? sender, RoutedEventArgs e)
	{
		bool bShow = RevealToggle.IsChecked == true;
		PasswordBox.PasswordChar = bShow ? '\0' : '•';
		ConfirmBox.PasswordChar = bShow ? '\0' : '•';
		RevealIcon.Data = bShow ? Icons.EyeOff : Icons.Eye;
		ToolTip.SetTip(RevealToggle, bShow ? T("Hide password") : T("Show password"));
	}

	/// <summary>Unlock mode: menu of recent databases plus Browse.
	/// Create mode: straight to the save dialog.</summary>
	private void OnDatabaseButton(object? sender, RoutedEventArgs e)
	{
		if(m_bBusy || m_fResume != null || m_inPlace?.FixedPath == true) return;
		if(m_bCreate) { ChooseFileAsync(); return; }

		var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
		foreach(string strRecent in m_settings.RecentDatabases.Where(File.Exists).Where(s => CheckPath?.Invoke(s) == null))
		{
			var mi = new MenuItem
			{
				Header = new StackPanel
				{
					Children =
					{
						new TextBlock { Text = Path.GetFileName(strRecent), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
						new TextBlock { Text = Path.GetDirectoryName(strRecent), Classes = { "caption" } }
					}
				},
				Icon = new Avalonia.Controls.Shapes.Path { Data = Icons.Database, Classes = { "icon" } }
			};
			mi.Click += (_, _) => SelectDatabase(strRecent);
			menu.Items.Add(mi);
		}
		if(menu.Items.Count > 0) menu.Items.Add(new Separator());
		var miBrowse = new MenuItem { Header = T("Browse for a database…") };
		miBrowse.Click += (_, _) => ChooseFileAsync();
		menu.Items.Add(miBrowse);

		menu.ShowAt(DatabaseButton);
	}

	private void SelectDatabase(string strPath)
	{
		m_strPath = strPath;
		HideError();
		UpdateUi();
		PasswordBox.Focus();
	}

	private async void ChooseFileAsync()
	{
		IStorageProvider? sp = TopLevel.GetTopLevel(this)?.StorageProvider;
		if(sp == null) return;

		string? strPath;
		if(m_bCreate)
		{
			IStorageFile? f = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
			{
				Title = T("Create database"),
				SuggestedFileName = "Passwords.kdbx",
				DefaultExtension = "kdbx",
				FileTypeChoices = new[] { Kdbx() }
			});
			strPath = f?.TryGetLocalPath();
		}
		else
		{
			IReadOnlyList<IStorageFile> l = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
			{
				Title = T("Open database"),
				AllowMultiple = false,
				FileTypeFilter = new[] { Kdbx(), AllFiles }
			});
			strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
		}

		if(strPath != null) SelectDatabase(strPath);
	}

	private async void OnChooseKeyFile(object? sender, RoutedEventArgs e)
	{
		if(m_bBusy) return;
		IStorageProvider? sp = TopLevel.GetTopLevel(this)?.StorageProvider;
		if(sp == null) return;

		IReadOnlyList<IStorageFile> l = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = T("Choose key file"),
			AllowMultiple = false
		});
		string? strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
		if(strPath == null) return;

		m_strKeyFile = strPath;
		UpdateUi();
	}

	private void OnRemoveKeyFile(object? sender, RoutedEventArgs e)
	{
		if(m_bBusy) return;
		m_strKeyFile = null;
		UpdateUi();
	}

	private void OnSwitchMode(object? sender, RoutedEventArgs e)
	{
		if(m_bBusy) return;
		if(m_inPlace != null) { Cancelled?.Invoke(); return; }
		m_bCreate = !m_bCreate;
		m_strPath = m_bCreate ? null : m_settings.RecentDatabases.FirstOrDefault(File.Exists);
		PasswordBox.Text = string.Empty;
		ConfirmBox.Text = string.Empty;
		HideError();
		UpdateUi();
	}

	private async void OnPrimary(object? sender, RoutedEventArgs e)
	{
		if(m_bBusy) return;
		if(m_strPath == null) { ShowError(m_bCreate ? T("Choose where to save the new database.") : T("Choose a database to open.")); return; }

		string strPassword = PasswordBox.Text ?? string.Empty;
		if(m_bCreate)
		{
			if(strPassword.Length == 0 && m_strKeyFile == null) { ShowError(T("Enter a master password.")); return; }
			if(strPassword != (ConfirmBox.Text ?? string.Empty)) { ShowError(T("The two passwords don't match.")); return; }
		}

		CompositeKey key;
		try { key = BuildKey(strPassword); }
		catch(Exception ex) { ShowError(T("Couldn't read the key file: {0}", ex.Message)); return; }

		// Saved in the first database only if asked to; otherwise not kept
		m_psTyped = Remember || (KeepTypedPassword && m_inPlace != null) ? new KeePassLib.Security.ProtectedString(true, strPassword) : null;
		try { await UnlockWithAsync(m_strPath, key, true); }
		finally { m_psTyped = null; }
	}

	/// <summary>Windows Hello or Touch ID gives back the key kept for this
	/// database, which then opens as with the master password.</summary>
	private async void OnQuickUnlock(object? sender, RoutedEventArgs e)
	{
		if(m_bBusy || m_bCreate || m_strPath == null) return;
		string strPath = m_strPath;
		HideError();
		nint hWnd = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle ?? 0;
		SetBusy(true);
		CompositeKey key;
		try { key = await QuickUnlock.UnlockAsync(strPath, hWnd); }
		catch(Exception ex)
		{
			SetBusy(false);
			UpdateUi(); // What was kept may be gone now
			if(ex is not QuickUnlockCancelledException)
				ShowError(ex is QuickUnlockException ? ex.Message : T("{0} didn't work: {1}", QuickUnlock.Name, ex.Message));
			PasswordBox.Focus();
			return;
		}
		SetBusy(false);
		if(m_strPath != strPath) return; // Another database was chosen meanwhile
		await UnlockWithAsync(strPath, key, false);
	}

	/// <param name="bTyped">The master password (or key file) was entered,
	/// rather than given back by Windows Hello or Touch ID.</param>
	private async Task UnlockWithAsync(string strPath, CompositeKey key, bool bTyped)
	{
		if(m_fResume != null)
		{
			if(m_fResume(key))
			{
				m_nWrong = 0;
				PasswordBox.Text = string.Empty;
				if(bTyped && QuickUnlock.IsOn(m_settings))
				{
					SetBusy(true);
					await KeepForQuickUnlockAsync(strPath, key);
					SetBusy(false);
				}
				Resumed?.Invoke();
			}
			else if(bTyped) await WrongKeyAsync();
			else KeptKeyIsOld(strPath);
			return;
		}

		if(CheckPath?.Invoke(strPath) is string strCantOpen) { ShowError(strCantOpen); return; }

		if(!m_bCreate && TopLevel.GetTopLevel(this) is Window wOwner)
		{
			// A file asking for hours of key derivation, or more memory than there is
			SetBusy(true);
			string? strWarning = await Task.Run(() => KdfCost.Warning(strPath));
			SetBusy(false);
			string strOpenAnyway = T("Open anyway");
			if(strWarning != null && await Dialogs.AskCarefullyAsync(wOwner, T("This file could take very long to open"),
				strWarning + "\n\n" + T("Open it anyway?"), T("Don't open"), strOpenAnyway) != strOpenAnyway) return;
		}

		SetBusy(true);
		PwDatabase pd = new PwDatabase();
		try
		{
			IOConnectionInfo ioc = DatabaseFile.GetConnection(strPath);
			if(m_bCreate) await Task.Run(() => CreateDatabase(pd, ioc, key, strPath));
			else await Task.Run(() => DatabaseFile.OpenAndHash(pd, ioc, key));
		}
		catch(InvalidCompositeKeyException)
		{
			SetBusy(false);
			if(bTyped) await WrongKeyAsync();
			else KeptKeyIsOld(strPath);
			return;
		}
		catch(Exception ex)
		{
			SetBusy(false);
			ShowError(ex.Message);
			return;
		}

		// Another database doesn't take the first one's place at the next start
		m_settings.AddRecent(strPath, m_inPlace == null);
		if(bTyped && m_inPlace == null) m_settings.LastKeyFilePath = m_strKeyFile;
		m_settings.Save();
		if(bTyped) await KeepForQuickUnlockAsync(strPath, key);

		m_nWrong = 0;
		PasswordBox.Text = string.Empty;
		ConfirmBox.Text = string.Empty;
		SetBusy(false);
		Unlocked?.Invoke(pd, strPath);
	}

	/// <summary>With quick unlock on, keeps the key that just opened the
	/// database, so Windows Hello or Touch ID can open it next time. Starts
	/// its two weeks over. It's only a convenience: failing changes nothing.</summary>
	private async Task KeepForQuickUnlockAsync(string strPath, CompositeKey key)
	{
		if(!QuickUnlock.IsOn(m_settings)) return;
		try { await Task.Run(() => QuickUnlock.Remember(strPath, key)); }
		catch(Exception) { }
	}

	/// <summary>The kept key didn't open the database: its master key was
	/// changed since, here or elsewhere. Forgotten; the password is needed.</summary>
	private void KeptKeyIsOld(string strPath)
	{
		try { QuickUnlock.Forget(strPath); } catch(Exception) { }
		UpdateUi();
		ShowError(T("The master key has changed since {0} last opened this database. Enter the master password.", QuickUnlock.Name));
		PasswordBox.Focus();
	}

	private int m_nWrong;

	/// <summary>Says the key is wrong, after a wait that doubles with each
	/// wrong try (up to half a minute). The lock screen's check is a quick
	/// comparison, not the file's slow key derivation: without the wait,
	/// a program driving this box could try guesses as fast as it can type.</summary>
	private async Task WrongKeyAsync()
	{
		++m_nWrong;
		if(m_nWrong > 2)
		{
			SetBusy(true);
			await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(m_nWrong - 3, 5))));
			SetBusy(false);
		}
		ShowWrongKey();
	}

	/// <summary>A message on the lock screen, such as why a database was closed.</summary>
	public void ShowNotice(string strText) => ErrorText.Text = strText;

	private void ShowWrongKey()
	{
		ShowError(m_strKeyFile != null ? T("The master password or key file is wrong.") : T("The master password is wrong."));
		PasswordBox.SelectAll();
		PasswordBox.Focus();
	}

	private static string FullPath(string strPath)
	{
		try { return Path.GetFullPath(strPath); }
		catch(Exception) { return strPath; }
	}

	private CompositeKey BuildKey(string strPassword)
	{
		var key = new CompositeKey();
		if(strPassword.Length > 0 || m_strKeyFile == null)
		{
			byte[] pb = System.Text.Encoding.UTF8.GetBytes(strPassword);
			try { key.AddUserKey(new KcpPassword(pb, false)); } // Keeps the key, not the password
			finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(pb); }
		}
		if(m_strKeyFile != null) key.AddUserKey(new KcpKeyFile(m_strKeyFile));
		return key;
	}

	private static void CreateDatabase(PwDatabase pd, IOConnectionInfo ioc, CompositeKey key, string strPath)
	{
		pd.New(ioc, key);
		DatabaseFile.UseSafeSaves(pd);
		string strName = Path.GetFileNameWithoutExtension(strPath);
		pd.Name = strName;
		pd.RootGroup.Name = strName;

		// Argon2id, KeePass's default memory and iteration settings
		pd.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();

		// Named in the user's language, as KeePass does for its new databases
		foreach(string strGroup in new[] { T("General"), T("Email"), T("Banking"), T("Shopping"), T("Work") })
			pd.RootGroup.AddGroup(new PwGroup(true, true, strGroup, PwIcon.Folder), true);

		pd.Save(null);
	}

	/// <summary>Blocks input while opening without greying anything out,
	/// so the screen does not flash.</summary>
	private void SetBusy(bool b)
	{
		m_bBusy = b;
		PrimaryButton.Content = PrimaryText(b);
		PasswordBox.IsReadOnly = b;
		ConfirmBox.IsReadOnly = b;
	}

	private void ShowError(string strMessage)
	{
		ErrorText.Text = strMessage;
		PasswordBox.Classes.Set("error", true);
	}

	private void HideError()
	{
		ErrorText.Text = string.Empty;
		PasswordBox.Classes.Set("error", false);
	}
}
