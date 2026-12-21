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
		};

		if(m_settings.OpenBeside.TryGetValue(KeyOf(vm.FilePath), out List<string>? l))
			foreach(string strPath in l.ToList())
				if(!DatabaseSlot.SamePath(strPath, vm.FilePath)) vm.AddLocked(strPath);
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
		if(slot != null) { if(m_addSlot != slot || m_addForm == null) ShowAddForm(slot); }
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
	private bool OfferRemember(DatabaseSlot? slot) => false;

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
		DatabaseViewModel vm = m_vm.AddDatabase(pd, strPath, slot);
		slot = m_vm.SlotOf(vm)!;
		WatchConflicts(vm);
		HideAddForm();
		AfterAdding(v, slot);
		m_vm.SelectedNav = m_vm.Nav.FirstOrDefault(n => n.Slot == slot) ?? m_vm.SelectedNav;
		RememberOpenBeside();
		UpdateBrowsers();
		m_vm.OfferUndo(T("{0} is open. Search and Needs attention now cover every open database.", vm.DatabaseName),
			() => _ = CloseOtherAsync(slot));
		m_view?.FocusEntries();
		_ = AfterOpenAsync(vm);
	}

	/// <summary>More to do once the form has opened a database (step 4).</summary>
	private void AfterAdding(UnlockView v, DatabaseSlot slot) { }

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
