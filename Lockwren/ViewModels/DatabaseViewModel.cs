using System.Collections.ObjectModel;
using Avalonia.Threading;
using Lockwren.Services;
using KeePassLib;
using static Lockwren.Services.Lang;

namespace Lockwren.ViewModels;

public enum EntrySort { Name, RecentlyModified }

public sealed class DatabaseViewModel : ObservableObject
{
	private readonly List<EntryItem> m_lAll = new List<EntryItem>();
	private NavItem? m_navSelected;
	private EntryItem? m_entrySelected;
	private string m_strSearch = string.Empty;
	private bool m_bModified;
	private EntrySort m_sort = EntrySort.Name;
	private string? m_strStatus;

	public PwDatabase Database { get; }
	public string FilePath { get; }

	public ObservableCollection<NavItem> Nav { get; } = new ObservableCollection<NavItem>();
	public ObservableCollection<EntryItem> Entries { get; } = new ObservableCollection<EntryItem>();
	public IReadOnlyList<string> SortOptions { get; } = new[] { T("Sort: Name"), T("Sort: Recently modified") };

	public string DatabaseName => string.IsNullOrEmpty(Database.Name) ? Path.GetFileNameWithoutExtension(FilePath) : Database.Name;
	public string FileName => Path.GetFileName(FilePath);
	public string WindowTitle => (m_bModified ? "*" : string.Empty) + FileName + " – Lockwren";

	public DatabaseViewModel(PwDatabase pd, string strPath)
	{
		Database = pd;
		FilePath = strPath;
		DatabaseFile.UseSafeSaves(pd);
		m_pbFileHash = DatabaseFile.HashAtOpen(pd) ?? pd.HashOfFileOnDisk;
		m_saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
		m_saveTimer.Tick += (_, _) => { m_saveTimer.Stop(); _ = AutoSaveAsync(); };
		m_retryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
		m_retryTimer.Tick += (_, _) => { m_retryTimer.Stop(); _ = AutoSaveAsync(); };
		m_undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
		m_undoTimer.Tick += (_, _) => { m_undoTimer.Stop(); SetUndo(null, null); };
		m_statusTimer = new DispatcherTimer();
		m_statusTimer.Tick += (_, _) => { m_statusTimer.Stop(); StatusMessage = null; };
		Reload();
	}

	// ---- Saving --------------------------------------------------------

	private readonly DispatcherTimer m_saveTimer;
	private readonly DispatcherTimer m_retryTimer; // After a failed automatic save
	private byte[]? m_pbFileHash; // The file as last read or written here
	private bool m_bConflict;
	private bool m_bClosed;
	private ulong m_uChange; // Bumped by every change, so a save knows if it caught them all
	private Task? m_tSaving; // The file being written
	// Done once the save has also taken in the result, which can come after
	// m_tSaving is done: the UI thread may run other work first
	private Task m_tSaved = Task.CompletedTask;
	private bool m_bAutoSave;
	private string? m_strSaveError;

	/// <summary>Write the file about a second after each change (a burst of
	/// changes, like dragging several entries, is written once).</summary>
	public bool AutoSave
	{
		get => m_bAutoSave;
		set
		{
			if(!Set(ref m_bAutoSave, value)) return;
			RaiseSaveState();
			if(value && m_bModified) m_saveTimer.Start();
			else { m_saveTimer.Stop(); m_retryTimer.Stop(); }
		}
	}

	public bool IsSaving => m_tSaving != null;
	public string? SaveError => m_strSaveError;

	/// <summary>The file was changed by something else since it was read or
	/// written here. Automatic saves stop until the user decides what to do.</summary>
	public bool IsConflict => m_bConflict;

	/// <summary>An automatic save found such a change.</summary>
	public event Action? ConflictFound;

	/// <summary>The toolbar's save button: "Save" when saving by hand; with
	/// auto-save it reports the state instead.</summary>
	public string SaveLabel =>
		!m_bAutoSave ? T("Save") :
		m_strSaveError != null ? T("Retry save") :
		m_bModified ? T("Saving…") : T("Saved");
	public bool CanSave => m_bModified || m_strSaveError != null;
	public bool ShowSavedTick => m_bAutoSave && !m_bModified && m_strSaveError == null;
	public string SaveTip =>
		m_strSaveError != null ? T("Couldn't save: {0}", m_strSaveError) :
		m_bAutoSave ? T("Changes are saved automatically (Ctrl+S saves now)") : T("Save changes (Ctrl+S)");

	private void RaiseSaveState()
	{
		Raise(nameof(SaveLabel)); Raise(nameof(CanSave)); Raise(nameof(SaveTip));
		Raise(nameof(IsSaving)); Raise(nameof(SaveError)); Raise(nameof(ShowSavedTick));
	}

	/// <summary>Writes the file on a worker thread; call from the UI thread.
	/// It saves a copy of the tree taken now, so editing can carry on while
	/// it's written. Waits for a save already under way first. Throws
	/// DatabaseChangedException, writing nothing, if the file was changed
	/// by something else.</summary>
	public async Task SaveAsync()
	{
		m_saveTimer.Stop();
		m_retryTimer.Stop();
		// The one before has to finish first: this one checks the file against
		// what that one wrote
		while(!m_tSaved.IsCompleted) await m_tSaved;
		if(m_bClosed || (!m_bModified && m_strSaveError == null)) return;

		ulong uChange = m_uChange;
		PwDatabase pd = Database;
		pd.MaintainBackups(); // Here, so the save's own pass over the live tree changes nothing
		PwGroup pgSnapshot = pd.RootGroup.CloneDeep();

		byte[]? pbExpected = m_pbFileHash;
		Task<byte[]?> t = Task.Run(() => DatabaseFile.Write(pd, pgSnapshot, pbExpected));
		var tcsSaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		m_tSaving = t;
		m_tSaved = tcsSaved.Task;
		RaiseSaveState();
		try
		{
			m_pbFileHash = await t;
			m_strSaveError = null;
			m_bConflict = false;
			if(m_uChange == uChange) IsModified = false; // Else a newer change is still to be written
		}
		catch(Exception ex)
		{
			m_strSaveError = ex.Message;
			m_bConflict = ex is DatabaseChangedException;
			throw;
		}
		finally
		{
			if(m_tSaving == t) m_tSaving = null;
			RaiseSaveState();
			tcsSaved.SetResult();
		}
	}

	private int m_nPaused;

	/// <summary>Holds automatic saves (and their retries) while something
	/// changes the database in steps that have to be saved together, such
	/// as a new master key; they start again when the last pause ends.</summary>
	public void PauseAutoSave(bool bPause)
	{
		m_nPaused += bPause ? 1 : -1;
		if(m_nPaused == 0 && m_bAutoSave && (m_bModified || m_strSaveError != null) && !m_bClosed && !m_bConflict) m_saveTimer.Start();
	}

	/// <summary>Waits for a save under way, if any; its outcome is the save's business.</summary>
	public async Task WhenSavedAsync()
	{
		// Until IsSaving is false, and not just until the file is written:
		// waiting less let closing find it still saving, and try again forever
		while(!m_tSaved.IsCompleted) await m_tSaved;
	}

	private async Task AutoSaveAsync()
	{
		if(!m_bAutoSave || m_bConflict || m_bClosed || m_nPaused > 0) return;
		string? strErrorBefore = m_strSaveError;
		try { await SaveAsync(); }
		catch(DatabaseChangedException) { ConflictFound?.Invoke(); }
		catch(Exception ex)
		{
			if(ex.Message != strErrorBefore) StatusMessage = T("Couldn't save: {0}", ex.Message);
			if(!m_bClosed) m_retryTimer.Start(); // E.g. a network drive that comes back
		}
	}

	/// <summary>Takes over what was changed in the file elsewhere, as classic
	/// KeePass's Synchronize does: the newer version of each entry wins and the
	/// other is kept in its history. Nothing is written yet.</summary>
	public async Task MergeFromDiskAsync()
	{
		var pdOther = new PwDatabase();
		try
		{
			byte[]? pbBefore = null;
			await Task.Run(() =>
			{
				// The whole file, hashed before reading it: see DatabaseFile.OpenAndHash
				pbBefore = DatabaseFile.Hash(Database.IOConnectionInfo.Path);
				pdOther.Open(Database.IOConnectionInfo, Database.MasterKey, null);
				DatabaseImport.CheckDepth(pdOther.RootGroup);
			});
			Database.MergeIn(pdOther, PwMergeMethod.Synchronize);
			m_pbFileHash = pbBefore ?? pdOther.HashOfFileOnDisk;
		}
		finally { pdOther.Close(); }
		m_bConflict = false;
		IsModified = true;
		Reload();
	}

	/// <summary>Lets the next save replace what was changed elsewhere.</summary>
	public async Task IgnoreDiskChangesAsync()
	{
		string strPath = Database.IOConnectionInfo.Path;
		m_pbFileHash = await Task.Run(() => DatabaseFile.Hash(strPath));
		m_bConflict = false;
	}

	/// <summary>Closes the database and lets go of everything read from it.</summary>
	public void Close()
	{
		m_bClosed = true;
		foreach(DispatcherTimer t in new[] { m_saveTimer, m_retryTimer, m_undoTimer, m_statusTimer }) t.Stop();
		m_undoNext = null;
		SetUndo(null, null);
		SelectedEntry = null;
		m_navSelected = null;
		m_lAll.Clear();
		Entries.Clear();
		Nav.Clear();
		m_strSearch = string.Empty;
		// A save still writing needs the database (its key, its settings) until it's done
		if(m_tSaving is { IsCompleted: false } tSaving)
			tSaving.ContinueWith(_ => Dispatcher.UIThread.Post(Database.Close), TaskScheduler.Default);
		else Database.Close();
	}

	// ---- Undo ----------------------------------------------------------

	private readonly DispatcherTimer m_undoTimer;
	private Action? m_undoNext; // Set by the last change that can be undone
	private Action? m_undo;     // Offered in the status bar
	private string? m_strUndoMessage;

	/// <summary>Shows a status message for the change just made, with an Undo
	/// link for a few seconds if that change can be undone.</summary>
	public void OfferUndo(string strMessage)
	{
		Action? a = m_undoNext;
		m_undoNext = null;
		SetUndo(a, a != null ? strMessage : null);
		StatusMessage = null; // So the same message again (e.g. a second move) restarts its timer
		StatusMessage = strMessage;
		if(a != null) { m_undoTimer.Stop(); m_undoTimer.Start(); }
	}

	public bool CanUndo => m_undo != null;
	public bool ShowUndo => m_undo != null && m_strStatus == m_strUndoMessage;

	public bool Undo()
	{
		Action? a = m_undo;
		if(a == null) return false;
		SetUndo(null, null);
		a();
		IsModified = true;
		Reload();
		StatusMessage = T("Undone.");
		return true;
	}

	private void SetUndo(Action? a, string? strMessage)
	{
		m_undo = a;
		m_strUndoMessage = strMessage;
		if(a == null) m_undoTimer.Stop();
		Raise(nameof(CanUndo));
		Raise(nameof(ShowUndo));
	}

	/// <summary>Puts an entry back in pg at position i.</summary>
	private static void PutEntry(PwEntry pe, PwGroup pg, int i)
	{
		pe.ParentGroup?.Entries.Remove(pe);
		pg.AddEntry(pe, true, true);
		pg.Entries.Remove(pe);
		pg.Entries.Insert((uint)Math.Clamp(i, 0, (int)pg.Entries.UCount), pe);
	}

	/// <summary>Puts a group back in pgParent at position i.</summary>
	private static void PutGroup(PwGroup pg, PwGroup pgParent, int i, PwUuid puPrevParent)
	{
		pg.ParentGroup?.Groups.Remove(pg);
		pgParent.AddGroup(pg, true, true);
		pgParent.Groups.Remove(pg);
		pgParent.Groups.Insert((uint)Math.Clamp(i, 0, (int)pgParent.Groups.UCount), pg);
		pg.PreviousParentGroup = puPrevParent;
	}

	public NavItem? SelectedNav
	{
		get => m_navSelected;
		set
		{
			if(value != null && !value.IsSelectable) return; // Headers
			if(Set(ref m_navSelected, value)) { if(value != null && m_strSearch.Length > 0) SearchText = string.Empty; else ApplyFilter(); }
		}
	}

	public EntryItem? SelectedEntry
	{
		get => m_entrySelected;
		set
		{
			if(!Set(ref m_entrySelected, value)) return;
			Raise(nameof(HasSelection));
			Raise(nameof(ShowEmptyDetails));
			Raise(nameof(CanEmptyOrDelete));
		}
	}

	private bool m_bEditing;
	/// <summary>True while the details panel is an editor; the rest of the
	/// window is disabled until it is saved or cancelled.</summary>
	public bool IsEditing
	{
		get => m_bEditing;
		set { if(Set(ref m_bEditing, value)) { Raise(nameof(IsBrowsing)); Raise(nameof(ShowEmptyDetails)); } }
	}
	public bool IsBrowsing => !m_bEditing;

	public bool HasSelection => m_entrySelected != null;
	public bool ShowEmptyDetails => m_entrySelected == null && !m_bEditing;
	public bool CanEmptyOrDelete => m_entrySelected != null;

	public string SearchText
	{
		get => m_strSearch;
		set { if(Set(ref m_strSearch, value ?? string.Empty)) ApplyFilter(); }
	}

	public int SortIndex
	{
		get => (int)m_sort;
		set { if(value >= 0 && Set(ref m_sort, (EntrySort)value)) ApplyFilter(); }
	}

	public bool IsModified
	{
		get => m_bModified;
		set
		{
			// A new change: the undo on offer no longer applies, and with
			// auto-save the file is written a moment later
			if(value)
			{
				++m_uChange;
				m_undoNext = null;
				SetUndo(null, null);
				if(m_bAutoSave) { m_saveTimer.Stop(); m_saveTimer.Start(); }
			}
			if(Set(ref m_bModified, value)) { Raise(nameof(WindowTitle)); RaiseSaveState(); }
		}
	}

	public string ListTitle { get; private set; } = T("All entries");
	public string ListCountText { get; private set; } = string.Empty;
	public bool IsListEmpty => Entries.Count == 0;
	public string EmptyText => m_strSearch.Length > 0 ? T("Nothing matches “{0}”.", m_strSearch) : T("No entries here yet.");

	public string? StatusMessage
	{
		get => m_strStatus;
		set
		{
			if(!Set(ref m_strStatus, value)) return;
			if(value != null)
			{
				m_strToast = value;
				Raise(nameof(ToastText));
				// Fades away on its own; one with Undo stays as long as Undo works
				m_statusTimer.Stop();
				m_statusTimer.Interval = TimeSpan.FromSeconds(ShowUndo ? 15 : 5);
				m_statusTimer.Start();
			}
			else m_statusTimer.Stop();
			Raise(nameof(HasStatus));
			Raise(nameof(ShowUndo));
		}
	}

	private readonly DispatcherTimer m_statusTimer;
	private string m_strToast = string.Empty;
	/// <summary>The last message, kept while the notification fades out.</summary>
	public string ToastText => m_strToast;
	public bool HasStatus => !string.IsNullOrEmpty(m_strStatus);

	public PwGroup? RecycleBin =>
		Database.RecycleBinEnabled ? Database.RootGroup.FindGroup(Database.RecycleBinUuid, true) : null;

	/// <summary>Group that new entries go into for the current view.</summary>
	public PwGroup TargetGroup =>
		m_navSelected?.Kind == NavKind.Group && m_navSelected.Group != null ? m_navSelected.Group : Database.RootGroup;

	/// <summary>Rebuilds everything from the database (after edits).</summary>
	public void Reload()
	{
		PwUuid? puSelected = m_entrySelected?.Entry.Uuid;
		NavKind kSelected = m_navSelected?.Kind ?? NavKind.All;
		PwUuid? puGroup = m_navSelected?.Group?.Uuid;

		PwGroup? pgBin = RecycleBin;
		DateTime dtNow = DateTime.UtcNow;
		m_lAll.Clear();
		foreach(PwEntry pe in Database.RootGroup.GetEntries(true))
			m_lAll.Add(new EntryItem(pe, pgBin != null && IsInGroup(pe.ParentGroup, pgBin), dtNow));

		// Reused: same password on two or more live entries
		foreach(var g in m_lAll.Where(e => !e.IsRecycled && e.PasswordTag != null).GroupBy(e => e.PasswordTag).ToList())
		{
			bool bReused = g.Count() > 1;
			foreach(EntryItem e in g) e.IsReused = bReused;
		}
		foreach(EntryItem e in m_lAll) e.PasswordTag = null; // Not needed any more

		Nav.Clear();
		var live = m_lAll.Where(e => !e.IsRecycled).ToList();
		Nav.Add(new NavItem(NavKind.All, T("All entries"), Icons.All) { Count = live.Count });

		Nav.Add(new NavItem(NavKind.Header, T("Groups")));
		PwGroup pgRoot = Database.RootGroup;
		Nav.Add(new NavItem(NavKind.Group, string.IsNullOrEmpty(pgRoot.Name) ? DatabaseName : pgRoot.Name, Icons.Folder, pgRoot)
			{ Count = (int)pgRoot.Entries.UCount });
		AddGroups(pgRoot, 1, pgBin);

		Nav.Add(new NavItem(NavKind.Header, T("Needs attention")));
		Nav.Add(new NavItem(NavKind.Expiring, T("Expiring soon"), Icons.Clock) { Count = live.Count(e => e.NeedsAttention) });
		Nav.Add(new NavItem(NavKind.Weak, T("Weak passwords"), Icons.Warning) { Count = live.Count(e => e.IsWeak) });
		Nav.Add(new NavItem(NavKind.Reused, T("Reused passwords"), Icons.Reused) { Count = live.Count(e => e.IsReused) });

		if(pgBin != null)
		{
			Nav.Add(new NavItem(NavKind.Header, string.Empty));
			Nav.Add(new NavItem(NavKind.RecycleBin, T("Recycle bin"), Icons.Trash, pgBin) { Count = m_lAll.Count(e => e.IsRecycled) });
		}

		NavItem? navRestore = Nav.FirstOrDefault(n => n.Kind == kSelected &&
			(kSelected != NavKind.Group || n.Group?.Uuid.Equals(puGroup) == true)) ?? Nav[0];
		m_navSelected = navRestore;
		Raise(nameof(SelectedNav));
		ApplyFilter(puSelected);
		Raise(nameof(DatabaseName));
	}

	private void AddGroups(PwGroup pgParent, int nDepth, PwGroup? pgBin)
	{
		foreach(PwGroup pg in pgParent.Groups)
		{
			if(pgBin != null && pg == pgBin) continue;
			Nav.Add(new NavItem(NavKind.Group, pg.Name, Icons.Folder, pg, nDepth) { Count = pg.Entries.UCount > 0 ? (int)pg.Entries.UCount : 0 });
			AddGroups(pg, nDepth + 1, pgBin);
		}
	}

	private static bool IsInGroup(PwGroup? pg, PwGroup pgAncestor)
	{
		for(; pg != null; pg = pg.ParentGroup)
			if(pg == pgAncestor) return true;
		return false;
	}

	public void ApplyFilter(PwUuid? puKeepSelected = null)
	{
		puKeepSelected ??= m_entrySelected?.Entry.Uuid;
		IEnumerable<EntryItem> q;
		if(m_strSearch.Length > 0)
		{
			q = m_lAll.Where(e => !e.IsRecycled && e.Matches(m_strSearch.Trim()));
			ListTitle = T("Search results");
		}
		else
		{
			NavItem nav = m_navSelected ?? Nav[0];
			ListTitle = nav.Label;
			q = nav.Kind switch
			{
				NavKind.Group => m_lAll.Where(e => e.Entry.ParentGroup == nav.Group),
				NavKind.Expiring => m_lAll.Where(e => !e.IsRecycled && e.NeedsAttention),
				NavKind.Weak => m_lAll.Where(e => !e.IsRecycled && e.IsWeak),
				NavKind.Reused => m_lAll.Where(e => !e.IsRecycled && e.IsReused),
				NavKind.RecycleBin => m_lAll.Where(e => e.IsRecycled),
				_ => m_lAll.Where(e => !e.IsRecycled)
			};
		}

		q = m_sort == EntrySort.RecentlyModified
			? q.OrderByDescending(e => e.Modified)
			: q.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase);

		Entries.Clear();
		foreach(EntryItem e in q) Entries.Add(e);

		ListCountText = N(Entries.Count, "{0} item", "{0} items");
		Raise(nameof(ListTitle));
		Raise(nameof(ListCountText));
		Raise(nameof(IsListEmpty));
		Raise(nameof(EmptyText));

		SelectedEntry = (puKeepSelected != null ? Entries.FirstOrDefault(e => e.Entry.Uuid.Equals(puKeepSelected)) : null)
			?? Entries.FirstOrDefault();
	}

	// ---- Groups --------------------------------------------------------

	public void SelectGroup(PwGroup pg)
	{
		NavItem? nav = Nav.FirstOrDefault(n => n.Kind == NavKind.Group && n.Group == pg);
		if(nav != null) SelectedNav = nav;
	}

	public PwGroup AddGroup(PwGroup pgParent, string strName)
	{
		var pg = new PwGroup(true, true, strName, PwIcon.Folder);
		pgParent.AddGroup(pg, true, true);
		IsModified = true;
		Reload();
		SelectGroup(pg);
		return pg;
	}

	public void RenameGroup(PwGroup pg, string strName)
	{
		if(pg.Name == strName) return;
		pg.Name = strName;
		pg.Touch(true, false);
		IsModified = true;
		Reload();
	}

	/// <summary>True if deleting the group removes it for good rather than
	/// moving it to the recycle bin.</summary>
	public bool IsGroupDeletePermanent(PwGroup pg)
	{
		PwGroup? pgBin = RecycleBin;
		return !Database.RecycleBinEnabled || (pgBin != null && (pg == pgBin || pg.IsContainedIn(pgBin)));
	}

	/// <summary>Moves the group (with everything in it) to the recycle bin,
	/// or deletes it for good. The top-level group can't be deleted.</summary>
	public void DeleteGroup(PwGroup pg)
	{
		PwGroup? pgParent = pg.ParentGroup;
		if(pgParent == null || pg == Database.RootGroup) return;
		int iOld = pgParent.Groups.IndexOf(pg);
		PwUuid puPrev = pg.PreviousParentGroup;
		uint uDeleted = Database.DeletedObjects.UCount;

		try
		{
			if(IsGroupDeletePermanent(pg))
			{
				// Record what goes (so other copies drop it when synchronised)
				// without emptying the group, which a failure couldn't undo
				var lGone = new List<PwUuid>();
				pg.TraverseTree(TraversalMethod.PreOrder, g => { lGone.Add(g.Uuid); return true; }, e => { lGone.Add(e.Uuid); return true; });
				lGone.Add(pg.Uuid);
				pgParent.Groups.Remove(pg);
				DateTime dtNow = DateTime.UtcNow;
				foreach(PwUuid pu in lGone) Database.DeletedObjects.Add(new PwDeletedObject(pu, dtNow));
				m_undoNext = null;
			}
			else
			{
				PwGroup pgBin = EnsureRecycleBin();
				pgParent.Groups.Remove(pg);
				pgBin.AddGroup(pg, true, true);
				pg.Touch(false);
				m_undoNext = () => PutGroup(pg, pgParent, iOld, puPrev);
			}
		}
		catch(Exception)
		{
			// Half done would lose the group, or record entries as deleted
			// that are still there: put it all back as it was
			while(Database.DeletedObjects.UCount > uDeleted)
				Database.DeletedObjects.RemoveAt(Database.DeletedObjects.UCount - 1);
			PutGroup(pg, pgParent, iOld, puPrev);
			Reload();
			throw;
		}
		IsModified = true;
		Reload();
	}

	/// <summary>True if the group can go inside pgNewParent: not the top-level
	/// group or the recycle bin, and not into itself or its own subgroups.</summary>
	public bool CanMoveGroup(PwGroup pg, PwGroup pgNewParent)
	{
		if(pg == Database.RootGroup || pg.ParentGroup == null || pg == RecycleBin) return false;
		return pgNewParent != pg && !pgNewParent.IsContainedIn(pg);
	}

	/// <summary>Moves a group to pgNewParent at position iIndex among its
	/// subgroups (-1 = at the end). Returns false if the move isn't allowed.</summary>
	public bool MoveGroup(PwGroup pg, PwGroup pgNewParent, int iIndex = -1)
	{
		if(!CanMoveGroup(pg, pgNewParent)) return false;
		PwGroup pgOld = pg.ParentGroup;
		int iOld = pgOld.Groups.IndexOf(pg);
		PwUuid puPrev = pg.PreviousParentGroup;

		pgOld.Groups.Remove(pg);
		if(pgOld == pgNewParent && iIndex > iOld) --iIndex;

		try { pgNewParent.AddGroup(pg, true, true); } // Takes ownership, checks depth
		catch(Exception)
		{
			pgOld.Groups.Insert((uint)Math.Max(0, iOld), pg); // Too deep: put it back
			return false;
		}
		pgNewParent.Groups.Remove(pg);
		int n = (int)pgNewParent.Groups.UCount;
		pgNewParent.Groups.Insert((uint)(iIndex < 0 || iIndex > n ? n : iIndex), pg);

		if(pgOld != pgNewParent) pg.PreviousParentGroup = pgOld.Uuid;
		pgNewParent.IsExpanded = true;
		IsModified = true;
		m_undoNext = () => PutGroup(pg, pgOld, iOld, puPrev);
		Reload();
		SelectGroup(pg);
		return true;
	}

	/// <summary>Moves a group one place up or down among its visible
	/// siblings (the recycle bin is skipped, as it isn't shown there).</summary>
	public bool MoveGroupBy(PwGroup pg, int iDelta)
	{
		PwGroup? pgParent = pg.ParentGroup;
		if(pgParent == null) return false;
		int iSibling = FindVisibleSibling(pg, iDelta);
		if(iSibling < 0) return false;
		return MoveGroup(pg, pgParent, iDelta < 0 ? iSibling : iSibling + 1);
	}

	public bool CanMoveGroupBy(PwGroup pg, int iDelta) =>
		CanMoveGroup(pg, pg.ParentGroup ?? pg) && FindVisibleSibling(pg, iDelta) >= 0;

	private int FindVisibleSibling(PwGroup pg, int iDelta)
	{
		PwGroup? pgParent = pg.ParentGroup;
		if(pgParent == null) return -1;
		PwGroup? pgBin = RecycleBin;
		int n = (int)pgParent.Groups.UCount;
		for(int i = pgParent.Groups.IndexOf(pg) + iDelta; i >= 0 && i < n; i += iDelta)
			if(pgParent.Groups.GetAt((uint)i) != pgBin) return i;
		return -1;
	}

	/// <summary>Sorts the group's direct subgroups by name.</summary>
	public void SortSubgroups(PwGroup pg)
	{
		if(pg.Groups.UCount < 2) return;
		List<PwGroup> lOld = pg.Groups.ToList();
		pg.SortSubGroups(false);
		IsModified = true;
		m_undoNext = () =>
		{
			pg.Groups.Clear();
			foreach(PwGroup pgSub in lOld) if(pgSub.ParentGroup == pg) pg.Groups.Add(pgSub);
		};
		Reload();
	}

	/// <summary>Moves an entry to another group (drag and drop).</summary>
	public void MoveEntry(EntryItem item, PwGroup pgTarget)
	{
		PwEntry pe = item.Entry;
		PwGroup? pgSource = pe.ParentGroup;
		if(pgSource == null || pgSource == pgTarget) return;

		int iOld = pgSource.Entries.IndexOf(pe);
		pgSource.Entries.Remove(pe);
		pgTarget.AddEntry(pe, true, true); // Also updates LocationChanged
		IsModified = true;
		m_undoNext = () => PutEntry(pe, pgSource, iOld);
		Reload();
	}

	/// <summary>Moves the entry to the recycle bin, or deletes it for good
	/// if it is already there or the bin is off. Returns true if deleted for good.</summary>
	public bool DeleteEntry(EntryItem item)
	{
		PwEntry pe = item.Entry;
		PwGroup? pgParent = pe.ParentGroup;
		if(pgParent == null) return false;

		bool bPermanent = !Database.RecycleBinEnabled || item.IsRecycled;
		int iOld = pgParent.Entries.IndexOf(pe);
		if(bPermanent)
		{
			pgParent.Entries.Remove(pe);
			Database.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, DateTime.UtcNow));
		}
		else
		{
			PwGroup pgBin = EnsureRecycleBin();
			pgParent.Entries.Remove(pe);
			pgBin.AddEntry(pe, true, true);
			pe.Touch(false);
		}

		m_entrySelected = null;
		IsModified = true;
		if(!bPermanent) m_undoNext = () => PutEntry(pe, pgParent, iOld);
		Reload();
		return bPermanent;
	}

	private PwGroup EnsureRecycleBin()
	{
		PwGroup? pg = RecycleBin;
		if(pg != null) return pg;

		pg = new PwGroup(true, true, T("Recycle Bin"), PwIcon.TrashBin) // Named in the user's language, as KeePass does; found by its UUID
		{
			EnableAutoType = false,
			EnableSearching = false,
			IsExpanded = false
		};
		Database.RootGroup.AddGroup(pg, true);
		Database.RecycleBinUuid = pg.Uuid;
		Database.RecycleBinChanged = DateTime.UtcNow;
		return pg;
	}
}
