using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using static Lockwren.Services.Lang;

namespace Lockwren;

public partial class MainWindow : Window
{
	private readonly AppSettings m_settings;
	private readonly AutoTypeTrust m_autoTypeTrust;
	private string? m_strInitialPath;
	private readonly DispatcherTimer m_autoLockTimer;
	private DatabaseViewModel? m_vm;
	private DatabaseView? m_view;
	private UnlockView? m_cover; // Shown over a database that is still open
	// The last input, twice: by the tick count, which a time change can't
	// move but which stops while macOS and Linux sleep, and by the clock,
	// which keeps counting through sleep. Auto-lock goes by the longer.
	private long m_lLastInput = Environment.TickCount64;
	private DateTime m_dtLastInput = DateTime.UtcNow;
	private bool m_bCloseConfirmed;
	private bool m_bClosed;
	private bool m_bAskingToQuit;
	private int m_nBusy; // Locking, closing or merging: the window ignores input
	private bool m_bResolving;

	public MainWindow() : this(AppSettings.Load(), null) { }

	public MainWindow(AppSettings s, string? strInitialPath)
	{
		m_settings = s;
		m_autoTypeTrust = new AutoTypeTrust(s);
		g_bExcludeOthers = s.ProtectFromCapture;
		BrandLogos.Show = s.ShowLogos;
		GenericIcons.Show = s.ShowGenericIcons;
		m_strInitialPath = strInitialPath;
		InitializeComponent();
		ShowUnlock();

		// Any keyboard or mouse activity postpones auto-lock
		AddHandler(KeyDownEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
		AddHandler(TextInputEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
		AddHandler(PointerMovedEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
		AddHandler(PointerPressedEvent, OnAnyInput, RoutingStrategies.Tunnel, true);

		m_autoLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
		m_autoLockTimer.Tick += async (s, e) => await CheckAutoLockAsync();
		m_autoLockTimer.Start();
		Opened += (_, _) => StartBrowserIntegration();
		Opened += (_, _) => ProtectWindows(); // Screen capture: Windows and macOS

		if(OperatingSystem.IsWindows())
			Opened += (_, _) =>
			{
				if(OperatingSystem.IsWindows())
				{
					WinSession.Watch(this, LeftBySystem);
					WinAutoType.Watch(); // Remembers the window auto-type should type into
					RegisterAutoTypeHotkey();
				}
			};
		// The same on a Mac and on Linux, told on the system's own thread
		void Leaving(string _) => Dispatcher.UIThread.Post(LeftBySystem);
		if(OperatingSystem.IsMacOS()) Opened += (_, _) => { if(OperatingSystem.IsMacOS()) MacNative.WatchSession(Leaving); };
		if(OperatingSystem.IsLinux()) Opened += (_, _) => { if(OperatingSystem.IsLinux()) _ = LinuxSession.WatchAsync(Leaving); };
	}

	/// <summary>The computer was locked, went to sleep or switched user.</summary>
	private void LeftBySystem()
	{
		if(m_settings.LockWithSystem) _ = LockUnattendedAsync();
	}

	private static bool g_bWindowsProtected;

	/// <summary>Every Lockwren window (dialogs too) stays out of screen
	/// capture if that's on, and on Windows shows the app's icon in taskbar
	/// previews.</summary>
	private void ProtectWindows()
	{
		if(!CanExcludeFromCapture) return;
		if(OperatingSystem.IsWindows()) WinWindow.HidePreviews(this);
		ExcludeFromCapture(this, m_settings.ProtectFromCapture);
		if(g_bWindowsProtected) return;
		g_bWindowsProtected = true;
		Control.LoadedEvent.AddClassHandler<Window>((w, _) =>
		{
			if(OperatingSystem.IsWindows()) WinWindow.HidePreviews(w);
			bool bExclude = (w as MainWindow)?.m_settings.ProtectFromCapture ??
				(w.Owner as MainWindow)?.m_settings.ProtectFromCapture ?? g_bExcludeOthers;
			ExcludeFromCapture(w, bExclude);
		});
		// Flyouts such as the password generator are windows of their own
		Control.LoadedEvent.AddClassHandler<Avalonia.Controls.Primitives.PopupRoot>((p, _) => ExcludeFromCapture(p, g_bExcludeOthers));
	}

	/// <summary>Windows and macOS can keep a window out of screen capture; Linux can't.</summary>
	public static bool CanExcludeFromCapture => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

	private static void ExcludeFromCapture(TopLevel w, bool bExclude)
	{
		if(OperatingSystem.IsWindows()) WinWindow.ExcludeFromCapture(w, bExclude);
		else if(OperatingSystem.IsMacOS()) MacNative.ExcludeFromCapture(w, bExclude);
	}

	private static bool g_bExcludeOthers = true;

	private async Task ShowSettingsAsync()
	{
		if(m_vm == null || m_nBusy > 0) return;
		bool bQuickWasOn = m_settings.QuickUnlock;
		var logosBefore = BrandLogos.All;
		if(!await SettingsDialog.ShowAsync(this, m_settings)) return;
		bool bIcons = BrandLogos.All != logosBefore || BrandLogos.Show != m_settings.ShowLogos || GenericIcons.Show != m_settings.ShowGenericIcons;
		BrandLogos.Show = m_settings.ShowLogos;
		GenericIcons.Show = m_settings.ShowGenericIcons;
		if(bIcons && m_vm is { IsEditing: false }) m_vm.Reload(); // New icons, or none any more
		// Quick unlock just switched on: this database can use it from now
		if(!bQuickWasOn && m_settings.QuickUnlock && m_vm is DatabaseViewModel vm && m_cover == null)
		{
			try
			{
				await Task.Run(() => QuickUnlock.Remember(vm.FilePath, vm.Database.MasterKey));
				vm.StatusMessage = T("{0} can unlock this database from now on.", QuickUnlock.Name);
			}
			catch(Exception ex) { vm.StatusMessage = T("{0} didn't work: {1}", QuickUnlock.Name, ex.Message); }
		}
		g_bExcludeOthers = m_settings.ProtectFromCapture;
		if(CanExcludeFromCapture)
		{
			ExcludeFromCapture(this, m_settings.ProtectFromCapture);
			foreach(Window w in OwnedWindows) ExcludeFromCapture(w, m_settings.ProtectFromCapture);
		}
		NoteInput();
	}

	private async Task CheckAutoLockAsync()
	{
		if(m_vm == null) return;
		if(m_cover != null) { await FinishCoverAsync(); return; } // Saving may work by now
		if(m_settings.AutoLockMinutes <= 0) return;
		double dIdle = Math.Max((Environment.TickCount64 - m_lLastInput) / 60000.0, (DateTime.UtcNow - m_dtLastInput).TotalMinutes);
		if(dIdle >= m_settings.AutoLockMinutes) await LockUnattendedAsync();
	}

	private void NoteInput()
	{
		m_lLastInput = Environment.TickCount64;
		m_dtLastInput = DateTime.UtcNow;
	}

	private void OnAnyInput(object? sender, RoutedEventArgs e)
	{
		NoteInput();
		if(m_nBusy > 0) e.Handled = true;
	}

	/// <summary>While busy, clicks and keys do nothing, so no change can be
	/// made after the last save and then be lost. Dialogs still work.</summary>
	private void SetBusy(bool b)
	{
		m_nBusy += b ? 1 : -1;
		Host.IsHitTestVisible = m_nBusy == 0;
	}

	private void ShowUnlock()
	{
		var v = new UnlockView(m_settings, m_strInitialPath);
		m_strInitialPath = null;
		v.Unlocked += OpenDatabase;
		Host.Content = v;
		Title = "Lockwren";
	}

	/// <summary>Shows an already unlocked database.</summary>
	public void OpenDatabase(PwDatabase pd, string strPath)
	{
		var vm = new DatabaseViewModel(pd, strPath) { AutoSave = m_settings.AutoSave };
		m_vm = vm;
		vm.PropertyChanged += (s, e) =>
		{
			if(m_vm != vm) return;
			if(e.PropertyName == nameof(DatabaseViewModel.WindowTitle)) { if(m_cover == null) Title = vm.WindowTitle; }
			else if(e.PropertyName == nameof(DatabaseViewModel.AutoSave) && m_settings.AutoSave != vm.AutoSave)
			{
				m_settings.AutoSave = vm.AutoSave;
				m_settings.Save();
			}
			else if(e.PropertyName == nameof(DatabaseViewModel.IsEditing) && !vm.IsEditing && (m_conflicts.Count > 0 || m_copies.Count > 0))
				Dispatcher.UIThread.Post(() => { AskAboutConflict(); AskAboutCopies(); }); // Waited for the editor to close
		};
		WatchConflicts(vm);
		Title = vm.WindowTitle;

		m_view = new DatabaseView(vm) { ResolveConflict = ResolveConflictAsync, AutoTypeTrust = m_autoTypeTrust };
		m_view.LockRequested += LockAsync;
		m_view.ChangeMasterKeyRequested += ChangeMasterKeyAsync;
		m_view.TransferRequested += strWhat => strWhat switch
		{
			"import-csv" => ImportCsvAsync(),
			"import-kdbx" => ImportDatabaseAsync(),
			"export-csv" => ExportCsvAsync(),
			"browser" => ShowBrowserSettingsAsync(),
			"settings" => ShowSettingsAsync(),
			_ => Task.CompletedTask
		};
		SetUpDatabases(vm, m_view);
		FollowAutoOpen(vm); // The user unlocked it: what its AutoOpen group lists opens with it
		Host.Content = m_view;
		NoteInput();
		ReportHotkeyProblem(vm);
		ContinuePendingAutoType();
		UpdateBrowsers();

		_ = AfterOpenAsync(vm);
	}

	/// <summary>An automatic save of this database found the file changed
	/// elsewhere and couldn't merge it; or a sync service left copies of it.</summary>
	private void WatchConflicts(DatabaseViewModel vm)
	{
		vm.ConflictFound += () => { m_conflicts.Add(vm); AskAboutConflict(); };
		vm.CopiesFound += l => { m_copies[vm] = (m_copies.TryGetValue(vm, out List<string>? lOld) ? lOld : new List<string>()).Union(l).ToList(); AskAboutCopies(); };
		_ = vm.LookForCopiesAsync(); // Copies there already are offered once it's open
	}

	/// <summary>Every database open in the window, the home first.</summary>
	private IEnumerable<DatabaseViewModel> OpenVms => m_vm?.OpenDatabases ?? Enumerable.Empty<DatabaseViewModel>();
	private bool AnyModified => OpenVms.Any(v => v.IsModified);
	private bool IsOpen(DatabaseViewModel vm) => OpenVms.Contains(vm);

	private async Task AfterOpenAsync(DatabaseViewModel vm)
	{
		await CheckKeySettingsAsync(vm);
		// A save that wrote in place and never finished leaves its copy of the
		// version before; the user may need it, so it's never just deleted
		if(!IsOpen(vm) || m_cover != null || DatabaseFile.LeftoverCopy(vm.FilePath) is not string strCopy) return;
		await Dialogs.AskAsync(this, T("A save didn't finish"),
			T("Lockwren found {0} next to this database: a copy of it kept while saving, left behind because that save didn't finish. If this database is missing something, the copy may have it: it opens like any database (rename it to end in .kdbx). Once you're sure nothing is missing, you can delete it.",
				Path.GetFileName(strCopy)),
			T("OK"));
	}

	/// <summary>Offers to raise key settings that make guessing the master
	/// password too cheap, as classic KeePass does.</summary>
	private async Task CheckKeySettingsAsync(DatabaseViewModel vm)
	{
		if(!m_settings.WarnWeakKeySettings) return;
		KdfParameters p = vm.Database.KdfParameters;
		if(KdfPool.Get(p.KdfUuid)?.AreParametersWeak(p) != true) return;

		string strStrengthen = T("Strengthen"), strDontAsk = T("Don't ask again");
		string? strChoice = await Dialogs.AskAsync(this, T("Strengthen this database?"),
			T("Its settings make it easier than it should be to guess the master password if someone gets hold of the file. Lockwren can switch it to the current recommended settings. Your master password stays the same; other apps that open this file need to support KDBX 4 (KeePass 2.35 or later)."),
			strStrengthen, T("Not now"), strDontAsk);
		if(strChoice == strStrengthen && IsOpen(vm))
		{
			vm.Database.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();
			vm.IsModified = true;
			vm.StatusMessage = T("Key settings strengthened.");
		}
		else if(strChoice == strDontAsk)
		{
			m_settings.WarnWeakKeySettings = false;
			m_settings.Save();
		}
	}

	// ---- Master key ----------------------------------------------------

	/// <summary>Saves what's pending with the old key, asks for the new one,
	/// then saves with it straight away.</summary>
	private async Task ChangeMasterKeyAsync()
	{
		DatabaseViewModel? vm = m_vm?.CurrentDatabase;
		if(vm == null || vm.IsEditing || m_cover != null || m_nBusy > 0) return;

		// Settle the file first: a merge after the change would need the old key
		if(!await SaveBeforeKeyChangeAsync(vm)) return;

		MasterKeyChoice? c = await MasterKeyDialog.ShowAsync(this, vm.Database.MasterKey, Path.GetFileNameWithoutExtension(vm.FileName));
		if(c == null || !IsOpen(vm) || m_cover != null) return; // Cancelled, or locked meanwhile

		string? strError = await ApplyMasterKeyAsync(vm, c.Key);
		if(strError != null)
		{
			await Dialogs.ShowErrorAsync(this, T("The master key wasn't changed"),
				T("{0} The database still opens with the old key.", strError));
			return;
		}
		if(vm.IsHome)
		{
			m_settings.LastKeyFilePath = c.KeyFilePath; // The unlock screen offers it next time
			m_settings.Save();
		}
		vm.StatusMessage = T("Master key changed and saved.");
	}

	private async Task<bool> SaveBeforeKeyChangeAsync(DatabaseViewModel vm)
	{
		if(!vm.CanSave) return true;
		try { await vm.SaveAsync(); return true; }
		catch(DatabaseChangedException) { return await ResolveConflictAsync(vm); }
		catch(Exception ex)
		{
			await Dialogs.ShowErrorAsync(this, T("Save your changes first"),
				T("Lockwren saves your changes before changing the master key, and that didn't work: {0}", ex.Message));
			return false;
		}
	}

	/// <summary>Uses the new key and saves. If the save fails, the old key is
	/// put back, so the file and the open database still agree. Returns what
	/// went wrong, or null.</summary>
	internal async Task<string?> ApplyMasterKeyAsync(DatabaseViewModel vm, CompositeKey key)
	{
		PwDatabase pd = vm.Database;
		CompositeKey keyOld = pd.MasterKey;
		DateTime dtOld = pd.MasterKeyChanged;
		SetBusy(true);
		// No automatic save may write in between with a key about to be taken back
		vm.PauseAutoSave(true);
		try
		{
			await vm.WhenSavedAsync();
			pd.MasterKey = key;
			pd.MasterKeyChanged = DateTime.UtcNow;
			vm.IsModified = true;
			await vm.SaveAsync();
		}
		catch(Exception ex)
		{
			pd.MasterKey = keyOld;
			pd.MasterKeyChanged = dtOld;
			return ex is DatabaseChangedException ? T("The file was changed somewhere else, and that version couldn't be merged. Try again.") : ex.Message;
		}
		finally { vm.PauseAutoSave(false); SetBusy(false); }

		// Windows Hello or Touch ID gets the new key; the old one is no use now
		if(QuickUnlock.IsOn(m_settings))
		{
			try { await Task.Run(() => QuickUnlock.Remember(vm.FilePath, key)); }
			catch(Exception) { try { QuickUnlock.Forget(vm.FilePath); } catch(Exception) { } }
		}
		return null;
	}

	// ---- Locking and closing -------------------------------------------

	/// <summary>Closes the database; asks first if there are unsaved changes.</summary>
	public async Task<bool> LockAsync()
	{
		if(m_vm == null) return true;
		if(m_nBusy > 0) return false;
		SetBusy(true);
		try
		{
			if(!await ConfirmUnsavedAsync("lock")) return false;
			// The screen first: clearing the clipboard can take a moment of retries
			CloseDatabase();
			ShowUnlock();
			await SecureClipboard.Instance.ClearNowAsync();
			return true;
		}
		finally { SetBusy(false); }
	}

	private void CloseDatabase()
	{
		// What opens with it next time, as it is now (an AutoOpen entry may have gone)
		if(m_vm != null) { RememberOpenBeside(); RecordAlsoOpens(); }
		if(OperatingSystem.IsWindows()) WinAutoType.Cancel();
		DatabaseViewModel? vm = m_vm;
		List<DatabaseViewModel> lOpen = OpenVms.ToList();
		m_vm = null;
		m_view = null;
		m_cover = null;
		m_addForm = null;
		m_addSlot = null;
		m_conflicts.Clear();
		m_copies.Clear();
		foreach(DatabaseViewModel v in lOpen) if(v != vm) v.Close();
		vm?.Close();
		UpdateBrowsers();

		// Plain text that was on screen is now garbage; don't leave it lying
		// around until memory happens to run short
		Dispatcher.UIThread.Post(() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true),
			DispatcherPriority.Background);
	}

	/// <summary>Locks without asking anything, as nobody may be there to
	/// answer: the lock screen goes up at once. If there's nothing left to
	/// save the database is closed behind it; otherwise it stays open there,
	/// with the changes kept, until the master password is entered.</summary>
	private async Task LockUnattendedAsync()
	{
		if(m_vm == null || m_cover != null) return;

		if(OperatingSystem.IsWindows()) WinAutoType.Cancel(); // A sequence's delays mustn't outlast the lock
		foreach(Window w in OwnedWindows.ToArray()) w.Close(null); // Same as Cancel
		for(int i = 0; i < 100 && m_nBusy > 0; ++i) await Task.Delay(50);
		DatabaseViewModel? vm = m_vm;
		if(vm == null || m_view == null || m_cover != null) return;

		DatabaseView view = m_view;
		view.HideSecrets();
		HideAddForm(); // A master password half typed into it goes too
		if(vm.IsEditing && !view.HasUnsavedEdit) view.CancelEdit();

		var cover = new UnlockView(m_settings, vm.FilePath);
		cover.CoverOpenDatabase(vm.FilePath, key => vm.Database.MasterKey.EqualsValue(key));
		cover.Unlocked += OpenDatabase;
		cover.Resumed += () =>
		{
			m_cover = null;
			Host.Content = view;
			FollowSelection(); // A locked database selected before shows its form again
			Title = vm.WindowTitle;
			NoteInput();
			AskAboutConflict();
			AskAboutCopies();
			ContinuePendingAutoType();
			UpdateBrowsers();
		};
		m_cover = cover;
		Host.Content = cover;
		Title = "Lockwren";
		UpdateBrowsers();

		await SecureClipboard.Instance.ClearNowAsync();
		await FinishCoverAsync();
		_ = RecoverWhenCoveredLongAsync(vm, cover);
	}

	private static readonly TimeSpan CoverLimit = TimeSpan.FromHours(1);

	/// <summary>A database left open behind the lock screen keeps its key in
	/// memory, and anyone at the computer can keep guessing the password. After
	/// an hour, try saving once more; if that still can't be done, write the
	/// changes to an encrypted copy beside the file (same master key) and
	/// close the database. An entry still being edited can't be kept.</summary>
	private async Task RecoverWhenCoveredLongAsync(DatabaseViewModel vm, UnlockView cover)
	{
		await Task.Delay(CoverLimit);
		if(m_vm != vm || m_cover != cover) return;
		await FinishCoverAsync();
		if(m_vm != vm || m_cover != cover || m_nBusy > 0) return;

		// Every database with changes left gets its copy, each locked with its own key
		var lCopies = new List<string>();
		foreach(DatabaseViewModel v in OpenVms.Where(v => v.IsModified).ToList())
		{
			string strBase = v.FilePath.EndsWith(".kdbx", StringComparison.OrdinalIgnoreCase) ? v.FilePath[..^5] : v.FilePath;
			string strCopy = strBase + " (unsaved changes).kdbx";
			for(int i = 2; File.Exists(strCopy); ++i) strCopy = $"{strBase} (unsaved changes {i}).kdbx";

			SetBusy(true);
			v.PauseAutoSave(true);
			try
			{
				await v.WhenSavedAsync();
				PwDatabase pd = v.Database;
				await Task.Run(() => pd.SaveAs(IOConnectionInfo.FromPath(strCopy), false, null));
			}
			catch(Exception) { return; } // Stays covered: closing now would lose the changes
			finally { v.PauseAutoSave(false); SetBusy(false); }
			if(m_vm != vm || m_cover != cover) return;
			lCopies.Add(strCopy);
		}
		if(lCopies.Count == 0) return;

		bool bLostEdit = vm.IsEditing && m_view?.HasUnsavedEdit == true;
		CloseDatabase();
		cover.EndCover();
		string strCopy0 = lCopies[0];
		if(lCopies.Count > 1)
			cover.ShowNotice(T("Changes that couldn't be saved are in copies next to the databases, each named “… (unsaved changes).kdbx” and locked with its database's own master password. Open them to bring the changes back."));
		else cover.ShowNotice(bLostEdit
			? T("Changes that couldn't be saved are in “{0}” next to the database, locked with the same master password. Open it to bring them back. The entry that was being edited isn't in it.",
				Path.GetFileName(strCopy0))
			: T("Changes that couldn't be saved are in “{0}” next to the database, locked with the same master password. Open it to bring them back.",
				Path.GetFileName(strCopy0)));
	}

	/// <summary>Closes the database behind the lock screen once everything is saved.</summary>
	private async Task FinishCoverAsync()
	{
		DatabaseViewModel? vm = m_vm;
		UnlockView? cover = m_cover;
		if(vm == null || cover == null || vm.IsEditing) return;

		foreach(DatabaseViewModel v in OpenVms.ToList())
		{
			if(!v.IsModified || !v.AutoSave || v.IsConflict) continue;
			try { await v.SaveAsync(); }
			catch(DatabaseChangedException) { m_conflicts.Add(v); }
			catch(Exception) { } // Stays covered; tried again later
			if(m_vm != vm || m_cover != cover) return;
		}
		if(AnyModified || m_vm != vm || m_cover != cover) return;

		CloseDatabase();
		cover.EndCover();
	}

	/// <summary>True if the database can be closed: everything is saved, or
	/// the user chose to let the changes go.</summary>
	/// <param name="only">Just this database, when closing one of several.</param>
	private async Task<bool> ConfirmUnsavedAsync(string strAction, DatabaseViewModel? only = null)
	{
		bool bLock = strAction == "lock"; // Else "close"
		var failed = new HashSet<DatabaseViewModel>();
		var letGo = new HashSet<DatabaseViewModel>(); // "Don't save"
		while(m_vm != null)
		{
			if(m_vm.IsEditing && only == null)
			{
				if(m_view?.HasUnsavedEdit == true)
				{
					string strDiscard = T("Discard");
					string? strEdit = await Dialogs.AskAsync(this, T("Discard your edits?"),
						bLock ? T("You are editing an entry. If you lock now, the changes to it are lost.")
							: T("You are editing an entry. If you close now, the changes to it are lost."),
						strDiscard, T("Keep editing"));
					if(strEdit != strDiscard) return false;
				}
				m_view?.CancelEdit();
			}
			// Each database with changes in turn
			DatabaseViewModel? vm = OpenVms.FirstOrDefault(v => v.IsModified && !letGo.Contains(v) && (only == null || v == only));
			if(vm == null) return true;
			bool bAutoSaveFailed = failed.Contains(vm);

			// Auto-save: write what's pending now; only ask if that fails
			if(!vm.AutoSave || bAutoSaveFailed)
			{
				string strSave = T("Save"), strDontSave = T("Don't save");
				string? strChoice = await Dialogs.AskAsync(this, T("Save changes?"),
					bLock ? T("{0} has unsaved changes. Save them before you lock?", vm.FileName)
						: T("{0} has unsaved changes. Save them before you close?", vm.FileName),
					strSave, strDontSave, T("Cancel"));
				if(strChoice == strDontSave) { letGo.Add(vm); continue; }
				if(strChoice != strSave) return false;
			}

			try { await vm.SaveAsync(); } // Then round again, in case something changed meanwhile
			catch(DatabaseChangedException)
			{
				if(!await ResolveConflictAsync(vm)) failed.Add(vm);
			}
			catch(Exception ex)
			{
				if(!vm.AutoSave || bAutoSaveFailed)
				{
					await Dialogs.ShowErrorAsync(this, T("Couldn't save"), ex.Message);
					return false;
				}
				failed.Add(vm);
			}
		}
		return true;
	}

	protected override void OnClosed(EventArgs e)
	{
		m_bClosed = true;
		// A running timer is held by the dispatcher, and it holds this window
		m_autoLockTimer.Stop();
		// A window closed without closing its databases (a confirmed close)
		// mustn't go on reading and merging their files
		foreach(DatabaseViewModel v in OpenVms) v.StopWatching();
		base.OnClosed(e);
	}

	protected override async void OnClosing(WindowClosingEventArgs e)
	{
		base.OnClosing(e);
		if(m_bCloseConfirmed) return;

		if(OpenVms.FirstOrDefault(v => v.IsSaving) is DatabaseViewModel vmSaving)
		{
			// Let the save finish first: the process ending mid-write would lose it
			e.Cancel = true;
			SetBusy(true);
			try { await vmSaving.WhenSavedAsync(); }
			finally { SetBusy(false); }
			Close();
			return;
		}
		if(m_nBusy > 0)
		{
			// Opening or merging a file can take very long (and can't be
			// stopped); quitting mustn't have to wait for it
			e.Cancel = true;
			if(m_bAskingToQuit) return;
			m_bAskingToQuit = true;
			string strQuitAnyway = T("Quit");
			string? strQuit = await Dialogs.AskAsync(this, T("Quit while Lockwren is busy?"),
				T("Lockwren is still working, for example opening or merging a file. Quit anyway? Changes that aren't saved yet are lost."),
				T("Keep working"), strQuitAnyway);
			m_bAskingToQuit = false;
			if(strQuit != strQuitAnyway || OpenVms.Any(v => v.IsSaving)) return;
			await SecureClipboard.Instance.ClearNowAsync();
			m_bCloseConfirmed = true;
			Close();
			return;
		}
		if(m_vm == null || (!AnyModified && !m_vm.IsEditing))
		{
			Task<bool> t = SecureClipboard.Instance.ClearAsync();
			if(t.IsCompletedSuccessfully && t.Result) return;
		}

		e.Cancel = true; // Until it's all done; the process could end first
		SetBusy(true);
		try
		{
			if(!await ConfirmUnsavedAsync("close")) return;
			await SecureClipboard.Instance.ClearNowAsync();
			m_bCloseConfirmed = true;
		}
		finally { SetBusy(false); }
		Close();
	}

	// ---- File changed elsewhere ----------------------------------------

	// Databases whose automatic save found the file changed elsewhere
	private readonly HashSet<DatabaseViewModel> m_conflicts = new();

	/// <summary>Asks about a change an automatic save came across, once the
	/// user isn't in the middle of something.</summary>
	private async void AskAboutConflict()
	{
		while(m_conflicts.Count > 0)
		{
			if(m_vm == null || m_vm.IsEditing || m_cover != null || m_nBusy > 0 || m_bAskingCopies || m_bCloseConfirmed || m_bClosed) return; // Not on a window that's going
			DatabaseViewModel vm = m_conflicts.First();
			m_conflicts.Remove(vm);
			if(IsOpen(vm) && vm.IsConflict && !await ResolveConflictAsync(vm)) return;
		}
	}

	private async Task<bool> ResolveConflictAsync(DatabaseViewModel vm)
	{
		if(!IsOpen(vm) || m_bResolving || m_bCloseConfirmed || m_bClosed) return false;
		m_bResolving = true;
		SetBusy(true);
		try
		{
			string strMerge = T("Merge"), strOverwrite = T("Overwrite"), strTryAgain = T("Try again"), strNotNow = T("Not now");
			while(IsOpen(vm))
			{
				// Saving merges what was saved elsewhere by itself; this is
				// only asked when that couldn't be done
				DatabaseChangedException c = vm.Conflict ?? new DatabaseChangedException();
				string strLost = T("Overwriting replaces the file with what you have here, and what was changed elsewhere is lost.");
				string? strChoice = c.Problem switch
				{
					MergeProblem.OtherKey => await Dialogs.AskCarefullyAsync(this, T("Couldn't merge the changes made elsewhere"),
						T("{0} was saved somewhere else with a different master password or key file, so it can't be merged with your changes. If someone changed the master password, ask them for the new one. Your changes stay here until you decide.", vm.FileName)
							+ "\n\n" + strLost,
						strNotNow, strOverwrite),
					MergeProblem.Damaged => await Dialogs.AskCarefullyAsync(this, T("Couldn't merge the changes made elsewhere"),
						T("{0} was saved somewhere else, but that version can't be read, so it can't be merged with your changes: {1}", vm.FileName, c.Detail ?? c.Message)
							+ "\n\n" + strLost,
						strNotNow, strOverwrite),
					// The other version's settings may have been changed to hold
					// Lockwren for hours while it's opened
					MergeProblem.Costly => await Dialogs.AskCarefullyAsync(this, T("This file could take very long to open"),
						T("{0} was saved somewhere else with different key settings. {1}\n\nMerge it with your changes anyway?", vm.FileName, c.Detail ?? string.Empty)
							+ "\n\n" + strLost,
						strNotNow, strMerge, strOverwrite),
					_ => await Dialogs.AskAsync(this, T("This file keeps changing"),
						T("{0} keeps being saved somewhere else, so your changes couldn't be saved yet. Try again in a moment.", vm.FileName),
						strTryAgain, strNotNow)
				};
				try
				{
					if(strChoice == strMerge) await vm.MergeFromDiskAsync();
					else if(strChoice == strOverwrite) await vm.IgnoreDiskChangesAsync();
					else if(strChoice != strTryAgain) return false;

					await vm.SaveAsync();
					vm.StatusMessage = strChoice == strOverwrite ? T("Saved.") : T("Merged and saved.");
					return true;
				}
				catch(DatabaseChangedException) { } // Still can't merge: ask again, about the new problem
				catch(Exception ex)
				{
					await Dialogs.ShowErrorAsync(this, strChoice == strMerge ? T("Couldn't merge") : T("Couldn't save"), ex.Message);
					return false;
				}
			}
			return false;
		}
		finally
		{
			m_bResolving = false;
			SetBusy(false);
		}
	}

	// ---- Copies made by sync services ----------------------------------

	// Databases with copies a sync service made, not asked about yet
	private readonly Dictionary<DatabaseViewModel, List<string>> m_copies = new();
	private bool m_bAskingCopies;

	/// <summary>Offers to merge the copies a sync service made of a database
	/// (see ConflictCopies), once the user isn't in the middle of something.</summary>
	private async void AskAboutCopies()
	{
		if(m_bAskingCopies) return;
		m_bAskingCopies = true;
		try
		{
			while(m_copies.Count > 0)
			{
				if(m_vm == null || m_vm.IsEditing || m_cover != null || m_nBusy > 0 || m_bResolving || m_bCloseConfirmed || m_bClosed) return;
				(DatabaseViewModel vm, List<string> l) = m_copies.First();
				m_copies.Remove(vm);
				l = l.Where(File.Exists).ToList();
				if(!IsOpen(vm) || l.Count == 0) continue;

				string strMerge = T("Merge");
				string strList = string.Join("\n", l.Select(s => "• " + Path.GetFileName(s)));
				string? strChoice = await Dialogs.AskAsync(this, T("Copies made by a sync service"),
					N(l.Count, "A sync service such as OneDrive, Dropbox or Syncthing made a copy of {1} when it was saved on two computers at once:\n\n{2}\n\nMerge it into {1}? The copy is removed once it's merged.",
						"A sync service such as OneDrive, Dropbox or Syncthing made {0} copies of {1} when it was saved on two computers at once:\n\n{2}\n\nMerge them into {1}? The copies are removed once they're merged.",
						vm.FileName, strList),
					strMerge, T("Not now"));
				if(strChoice != strMerge || !IsOpen(vm)) continue;

				List<(string Path, string Why)> lFailed;
				SetBusy(true);
				try { lFailed = await vm.MergeCopiesAsync(l); }
				catch(DatabaseChangedException)
				{
					// Merged, but the save couldn't merge the file itself: asked
					// about as usual; the copies stay until it's saved
					m_conflicts.Add(vm);
					continue;
				}
				catch(Exception ex)
				{
					await Dialogs.ShowErrorAsync(this, T("Couldn't save"), ex.Message);
					continue;
				}
				finally { SetBusy(false); }
				if(lFailed.Count > 0)
					await Dialogs.ShowErrorAsync(this, T("Some copies weren't merged"),
						T("These were left as they are:\n\n{0}", string.Join("\n", lFailed.Select(f => "• " + T("{0}: {1}", Path.GetFileName(f.Path), f.Why)))));
			}
		}
		finally
		{
			m_bAskingCopies = false;
			if(m_conflicts.Count > 0) AskAboutConflict();
		}
	}
}
