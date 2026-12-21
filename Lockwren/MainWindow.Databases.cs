using Avalonia.Platform.Storage;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using KeePassLib;
using static Lockwren.Services.Lang;

namespace Lockwren;

/// <summary>Several databases in one window (issue #29): opening another
/// beside the first, unlocking those shown locked, closing one.</summary>
public partial class MainWindow
{
	private UnlockView? m_addForm;      // The form in place of the list, if shown
	private DatabaseSlot? m_addSlot;    // The locked database it opens, if any
	private bool m_bAddSlotNew;         // That place was made for the form: Cancel takes it away

	/// <summary>Wires up what the database view asks of the window, and puts
	/// back, locked, the databases that were open beside this one last time.</summary>
	private void SetUpDatabases(DatabaseViewModel vm, DatabaseView view)
	{
		view.OpenAnotherRequested += strPath => _ = OpenAnotherAsync(strPath);
		view.NewDatabaseRequested += () => ShowAddForm(null, bCreate: true);
		view.CloseRequested += slot => _ = CloseOtherAsync(slot);
		view.RecentFiles = () => m_settings.RecentDatabases.Where(File.Exists);
		vm.PropertyChanged += (_, e) =>
		{
			if(e.PropertyName == nameof(DatabaseViewModel.SelectedLockedSlot) && m_vm == vm) FollowSelection();
			if(e.PropertyName == nameof(DatabaseViewModel.SelectedNav) && m_vm == vm) NoteBrowserDatabase();
		};

		if(m_settings.OpenBeside.TryGetValue(KeyOf(vm.FilePath), out List<string>? l))
			foreach(string strPath in l.ToList())
				if(!DatabaseSlot.SamePath(strPath, vm.FilePath)) vm.AddLocked(strPath);
	}

	// The database the browser extension was last told about
	private PwDatabase? m_pdBrowserLast;

	/// <summary>Selecting another database changes the one the extension
	/// connects to: "database-unlocked" makes it ask for the hash again.</summary>
	private void NoteBrowserDatabase()
	{
		PwDatabase? pd = ((IBrowserHost)this).Database;
		if(pd == null || pd == m_pdBrowserLast) return;
		bool bChanged = m_pdBrowserLast != null && m_vm?.IsMulti == true;
		m_pdBrowserLast = pd;
		if(bChanged && m_bBrowserUnlocked) m_browserServer?.Broadcast(BrowserProtocol.Notice(true));
	}

	private static string KeyOf(string strPath)
	{
		try { return Path.GetFullPath(strPath); }
		catch(Exception) { return strPath; }
	}

	private bool IsPathOpen(string strPath) => m_vm?.Slots.Any(s => s.IsOpen && s.IsPath(strPath)) == true;

	/// <summary>Remembers which databases are beside the first one, to put
	/// them back next time. Those its AutoOpen group opens aren't listed:
	/// that group brings them back.</summary>
	private void RememberOpenBeside()
	{
		if(m_vm == null) return;
		string strKey = KeyOf(m_vm.FilePath);
		var l = m_vm.Slots.Skip(1).Where(s => s.AutoOpenEntry == null).Select(s => KeyOf(s.FilePath)).ToList();
		if(l.Count > 0) m_settings.OpenBeside[strKey] = l;
		else m_settings.OpenBeside.Remove(strKey);
		m_settings.Save();
	}

	/// <summary>Database &gt; Open another database or a recent file: a
	/// locked place for it in the sidebar at once, selected, which shows the
	/// form. strPath null: choose the file first.</summary>
	private async Task OpenAnotherAsync(string? strPath)
	{
		if(m_vm == null || m_cover != null || m_vm.IsEditing) return;
		if(strPath == null)
		{
			IReadOnlyList<IStorageFile> l = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
			{
				Title = T("Open another database"),
				AllowMultiple = false,
				FileTypeFilter = new[] { new FilePickerFileType(T("KeePass database")) { Patterns = new[] { "*.kdbx" } },
					FilePickerFileTypes.All }
			});
			strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
			if(strPath == null || m_vm == null || m_cover != null) return;
		}

		DatabaseSlot? slot = m_vm.Slots.FirstOrDefault(s => s.IsPath(strPath));
		if(slot?.IsOpen == true)
		{
			m_vm.SelectedNav = m_vm.Nav.FirstOrDefault(n => n.Slot == slot) ?? m_vm.SelectedNav;
			m_vm.StatusMessage = T("{0} is open already.", slot.Name);
			return;
		}
		bool bNew = slot == null;
		slot ??= m_vm.AddLocked(strPath);
		ShowAddForm(slot, bNewSlot: bNew);
		m_vm.SelectedNav = m_vm.Nav.FirstOrDefault(n => n.Slot == slot); // Keeps the form, as it's this one's
	}

	/// <summary>The form follows the sidebar: a locked database's section
	/// shows it; moving away from it puts the list back.</summary>
	private void FollowSelection()
	{
		if(m_vm == null) return;
		DatabaseSlot? slot = m_vm.SelectedLockedSlot;
		// One its AutoOpen entry opens: with that entry's password, not the form
		if(slot is { AutoOpenEntry: not null, State: SlotState.Locked }) { HideAddForm(); _ = OpenClickedAsync(slot); }
		else if(slot != null) { if(m_addSlot != slot || m_addForm == null) ShowAddForm(slot); }
		else if(m_addForm != null && m_addSlot != null) HideAddForm();
	}

	/// <summary>Today's unlock form, in place of the list and details: for a
	/// locked database in the sidebar, or (slot null) one to choose or create.</summary>
	/// <param name="bNewSlot">The slot was made for this form: it's "Open
	/// another database", and Cancel takes it away again.</param>
	private void ShowAddForm(DatabaseSlot? slot, bool bCreate = false, bool bNewSlot = false)
	{
		if(m_vm == null || m_view == null || m_cover != null || m_vm.IsEditing) return;
		HideAddForm();
		var v = new UnlockView(m_settings, null);
		string strHome = m_vm.DatabaseName;
		if(slot?.State == SlotState.Failed)
			v.ShowInPlace(strHome, slot.FilePath, bFixedPath: true,
				strHeading: T("{0} didn't open", slot.Name),
				strSub: slot.Problem,
				strButton: T("Unlock and update"));
		else if(slot != null && !bCreate)
			v.ShowInPlace(strHome, slot.FilePath, bFixedPath: true, bOfferRemember: OfferRemember(slot),
				strHeading: bNewSlot ? null : T("Unlock {0}", slot.Name),
				strSub: bNewSlot ? null : T("It's locked. Enter its master password to open it beside {0}.", strHome));
		else v.ShowInPlace(strHome, null, bCreate, bOfferRemember: OfferRemember(null));
		v.KeepTypedPassword = slot is { State: SlotState.Failed, AutoOpenEntry: not null };
		v.CheckPath = p => IsPathOpen(p) ? T("{0} is open already.", Path.GetFileName(p)) : null;
		v.Unlocked += (pd, strPath) => AddOpened(v, pd, strPath);
		v.Cancelled += () => CancelAddForm(v);
		m_addForm = v;
		m_addSlot = slot;
		m_bAddSlotNew = bNewSlot;
		m_view.ShowForm(v);
	}

	/// <summary>Whether the form offers to open the database with the first
	/// one from now on (issue #29, step 4).</summary>
	private bool OfferRemember(DatabaseSlot? slot) => slot == null || slot.AutoOpenEntry == null;

	private void HideAddForm()
	{
		m_addForm = null;
		m_addSlot = null;
		m_bAddSlotNew = false;
		m_view?.ShowForm(null);
	}

	private void CancelAddForm(UnlockView v)
	{
		if(m_addForm != v || m_vm == null) return;
		DatabaseSlot? slot = m_addSlot;
		bool bNew = m_bAddSlotNew;
		HideAddForm();
		if(slot != null && bNew && !slot.IsOpen) m_vm.RemoveDatabase(slot);
		if(m_vm.SelectedNav?.Slot is { IsOpen: false }) m_vm.SelectedNav = m_vm.Nav[0];
		m_view?.FocusEntries();
	}

	/// <summary>The form opened a database: it joins the window, selected,
	/// and a message says so, with Undo.</summary>
	private void AddOpened(UnlockView v, PwDatabase pd, string strPath)
	{
		if(m_vm == null || m_addForm != v || m_cover != null || IsPathOpen(strPath)) { pd.Close(); return; }
		DatabaseSlot? slot = m_addSlot;
		bool bWasFailed = slot?.State == SlotState.Failed;
		if(slot != null) slot.Problem = null;
		DatabaseViewModel vm = m_vm.AddDatabase(pd, strPath, slot);
		slot = m_vm.SlotOf(vm)!;
		WatchConflicts(vm);
		HideAddForm();
		string? strUpdated = AfterAdding(v, slot, bWasFailed);
		m_vm.SelectedNav = m_vm.Nav.FirstOrDefault(n => n.Slot == slot) ?? m_vm.SelectedNav;
		RememberOpenBeside();
		UpdateBrowsers();
		if(strUpdated != null) m_vm.StatusMessage = strUpdated;
		else m_vm.OfferUndo(T("{0} is open. Search and Needs attention now cover every open database.", vm.DatabaseName),
			() => _ = CloseOtherAsync(slot));
		// The user unlocked it themselves: its AutoOpen group is followed too
		if(slot.AutoOpenEntry == null) FollowAutoOpen(vm);
		m_view?.FocusEntries();
		_ = AfterOpenAsync(vm);
	}

	/// <summary>Once the form has opened a database: "Open it with … from
	/// now on" adds an AutoOpen entry to the first database; a database whose
	/// saved password stopped working gets the new one saved. Returns the
	/// message to show instead of the usual one, if any.</summary>
	private string? AfterAdding(UnlockView v, DatabaseSlot slot, bool bWasFailed)
	{
		if(m_vm == null || slot.Vm is not DatabaseViewModel vm) return null;
		if(bWasFailed && slot is { AutoOpenEntry: PwEntry pe, AutoOpenSource: DatabaseViewModel src } && src.Database.IsOpen &&
			v.TypedPassword is KeePassLib.Security.ProtectedString ps)
		{
			pe.CreateBackup(src.Database);
			pe.Strings.Set(PwDefs.PasswordField, ps.WithProtection(true));
			if(v.KeyFilePath != null)
				pe.Strings.Set(PwDefs.UserNameField, new KeePassLib.Security.ProtectedString(false, AutoOpen.Relative(v.KeyFilePath, src.FilePath)));
			pe.Touch(true, false);
			m_vm.Changed(src);
			return T("{0} is open, and the master password saved in {1} is updated.", vm.DatabaseName, src.DatabaseName);
		}
		if(v.Remember && v.TypedPassword is KeePassLib.Security.ProtectedString psNew && slot.AutoOpenEntry == null)
		{
			DatabaseViewModel home = m_vm;
			slot.AutoOpenEntry = AutoOpen.Add(home.Database, home.FilePath, vm.DatabaseName, vm.FilePath, psNew, v.KeyFilePath);
			slot.AutoOpenSource = home;
			m_vm.Changed(home);
			m_vm.Reload();
			RecordAlsoOpens();
		}
		return null;
	}

	// ---- AutoOpen (issue #29, step 4) ----------------------------------

	/// <summary>Opens what the AutoOpen group of a database the user unlocked
	/// themselves lists. Those opened this way aren't followed: no chains, no
	/// loops. Network paths wait, untouched, until the user agrees.</summary>
	private void FollowAutoOpen(DatabaseViewModel source)
	{
		if(m_vm == null) return;
		List<AutoOpenTarget> l;
		try { l = AutoOpen.Find(source.Database, source.FilePath, Environment.MachineName); }
		catch(Exception) { return; }
		foreach(AutoOpenTarget t in l)
		{
			if(m_vm.Slots.Any(s => s.IsPath(t.Path) && (s.IsOpen || s.IsOpening || s.AutoOpenEntry != null))) continue;
			DatabaseSlot slot = m_vm.Slots.FirstOrDefault(s => s.IsPath(t.Path)) ?? m_vm.AddLocked(t.Path);
			slot.AutoOpenEntry = t.Entry;
			slot.AutoOpenSource = source;
			slot.Problem = null;
			slot.NeedsConsent = t.OnNetwork && !m_settings.AllowedNetworkAutoOpen.Contains(AutoOpen.ConsentId(source.FilePath, t));
			if(!t.WaitForClick && !slot.NeedsConsent) _ = OpenWithEntryAsync(slot, t);
		}
		m_vm.Reload();
		RememberOpenBeside();
		RecordAlsoOpens();
	}

	/// <summary>Remembers the names of the databases the first one opens, for
	/// the unlock screen's "Also opens", as it can't read them while locked.</summary>
	private void RecordAlsoOpens()
	{
		if(m_vm == null) return;
		DatabaseViewModel home = m_vm;
		var l = m_vm.Slots.Where(s => s.AutoOpenSource == home).Select(s => s.Name).ToList();
		string strKey = KeyOf(home.FilePath);
		if(l.Count > 0) m_settings.AlsoOpens[strKey] = l;
		else m_settings.AlsoOpens.Remove(strKey);
		m_settings.Save();
	}

	/// <summary>A database its AutoOpen entry leaves locked, or on another
	/// computer, was clicked: asked about first if on the network, then
	/// opened with the entry's password.</summary>
	private async Task OpenClickedAsync(DatabaseSlot slot)
	{
		if(m_vm == null || slot.IsOpening || slot.AutoOpenSource is not DatabaseViewModel src || !src.Database.IsOpen) return;
		AutoOpenTarget? t = AutoOpen.Find(src.Database, src.FilePath, Environment.MachineName)
			.FirstOrDefault(x => x.Entry == slot.AutoOpenEntry);
		if(t == null) { ShowAddForm(slot); return; } // The entry no longer opens it: the form
		if(slot.NeedsConsent)
		{
			string strOpen = T("Open");
			string strServer = AutoOpen.Server(t.OnNetwork && AutoOpen.IsOnNetwork(t.Path) ? t.Path : t.KeyFile ?? t.Path);
			string? strChoice = await Dialogs.AskCarefullyAsync(this, T("Open a database on another computer?"),
				T("{0} is on {1}. Opening it makes Windows sign in to {1}, which sends it your Windows user name and a scrambled form of your Windows password that whoever runs {1} could try to crack. Open it only if you trust {1}.",
					slot.Name, strServer),
				T("Don't open"), strOpen);
			if(strChoice != strOpen || m_vm == null || !m_vm.Slots.Contains(slot)) return;
			m_settings.AllowedNetworkAutoOpen.Add(AutoOpen.ConsentId(src.FilePath, t));
			m_settings.Save();
			slot.NeedsConsent = false;
		}
		await OpenWithEntryAsync(slot, t);
		if(m_vm?.SelectedNav?.Slot == slot && slot.IsOpen) m_vm.SelectedNav = m_vm.Nav.FirstOrDefault(n => n.Slot == slot);
		else if(m_vm?.SelectedNav?.Slot == slot) FollowSelection(); // Didn't open: the form, to unlock and update
	}

	/// <summary>Opens a database with its AutoOpen entry's password and key
	/// file, without a form; if that doesn't work, it shows as not opened.</summary>
	private async Task OpenWithEntryAsync(DatabaseSlot slot, AutoOpenTarget t)
	{
		if(m_vm == null) return;
		DatabaseViewModel home = m_vm;
		slot.IsOpening = true;
		home.Reload();
		var pd = new PwDatabase();
		string? strProblem = null;
		string strSource = slot.AutoOpenSource?.DatabaseName ?? home.DatabaseName;
		try
		{
			await Task.Run(() =>
			{
				if(KdfCost.Warning(t.Path) != null) throw new AutoOpenException(T("It would take very long to open. Click it to open it anyway."));
				DatabaseFile.OpenAndHash(pd, DatabaseFile.GetConnection(t.Path), AutoOpen.KeyOf(t));
			});
		}
		catch(KeePassLib.Keys.InvalidCompositeKeyException)
		{
			strProblem = T("The master password saved in {0} doesn't open it any more: it may have been changed. Enter the new one to open it and save it in {0}.", strSource);
		}
		catch(AutoOpenException ex) { strProblem = ex.Message; }
		catch(Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
		{
			strProblem = T("It isn't at {0} any more. Enter its master password to open it there, or close it.", t.Path);
		}
		catch(Exception ex) { strProblem = ex.Message; }
		slot.IsOpening = false;
		if(m_vm != home || !home.Slots.Contains(slot) || slot.IsOpen || slot.AutoOpenSource?.Database.IsOpen != true)
		{
			if(pd.IsOpen) pd.Close();
			return;
		}
		if(strProblem != null)
		{
			slot.Problem = strProblem;
			home.Reload();
			return;
		}
		DatabaseViewModel vm = home.AddDatabase(pd, t.Path, slot);
		WatchConflicts(vm);
		UpdateBrowsers();
		RecordAlsoOpens();
		_ = AfterOpenAsync(vm);
	}

	private sealed class AutoOpenException(string strMessage) : Exception(strMessage);

	/// <summary>Closes a database opened beside the first one, after saving
	/// or asking about its changes as locking does.</summary>
	private async Task CloseOtherAsync(DatabaseSlot slot)
	{
		if(m_vm == null || slot == m_vm.Slots[0] || m_nBusy > 0 || m_vm.IsEditing) return;
		string strName = slot.Name;
		if(slot.Vm is DatabaseViewModel vm)
		{
			SetBusy(true);
			try { if(!await ConfirmUnsavedAsync("close", vm)) return; }
			finally { SetBusy(false); }
			if(m_vm == null || slot.Vm != vm) return;
		}
		if(m_addSlot == slot) HideAddForm();
		m_vm.RemoveDatabase(slot);
		RememberOpenBeside();
		UpdateBrowsers();
		m_vm.StatusMessage = T("{0} is closed.", strName);
	}
}
