using System.Collections.ObjectModel;
using Avalonia.Threading;
using Lockwren.Services;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using KeePassLib.Utility;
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
	public string WindowTitle => (AnyModified ? "*" : string.Empty) + FileName + " – Lockwren";

	// ---- Several databases ---------------------------------------------
	// The first database opened is the home: it holds the window's sidebar,
	// list and selection, made from every database open beside it. Each
	// database keeps its own file, saving, key and settings.

	private readonly DatabaseViewModel? m_home;
	private readonly List<DatabaseSlot> m_lSlots = new List<DatabaseSlot>();

	public DatabaseViewModel Home => m_home ?? this;
	public bool IsHome => m_home == null;

	/// <summary>Every database in the window, open or locked; the home is first.</summary>
	public List<DatabaseSlot> Slots => Home.m_lSlots;
	public bool IsMulti => Slots.Count > 1;
	public IEnumerable<DatabaseViewModel> OpenDatabases => Slots.Where(s => s.Vm != null).Select(s => s.Vm!);
	public DatabaseSlot? SlotOf(DatabaseViewModel vm) => Slots.FirstOrDefault(s => s.Vm == vm);

	/// <summary>The database that holds the group (the home if none does).</summary>
	public DatabaseViewModel OwnerOf(PwGroup pg)
	{
		PwGroup pgRoot = pg;
		while(pgRoot.ParentGroup != null) pgRoot = pgRoot.ParentGroup;
		foreach(DatabaseViewModel vm in OpenDatabases)
			if(vm.Database.RootGroup == pgRoot) return vm;
		return Home;
	}

	public DatabaseViewModel OwnerOf(PwEntry pe) => pe.ParentGroup != null ? OwnerOf(pe.ParentGroup) : Home;

	/// <summary>Records a change to a database; any undo on offer lapses.</summary>
	public void Changed(DatabaseViewModel owner) => owner.IsModified = true;

	/// <summary>The databases whose save state the toolbar shows: all of them, from the home.</summary>
	private IEnumerable<DatabaseViewModel> SaveScope => IsHome ? OpenDatabases.DefaultIfEmpty(this) : new[] { this };
	private bool AnyModified => SaveScope.Any(v => v.m_bModified);
	private string? FirstSaveError => SaveScope.Select(v => v.m_strSaveError).FirstOrDefault(s => s != null);

	/// <summary>Saves every database with changes; Ctrl+S and the toolbar.
	/// onError is told of each that fails, and the others are still saved.</summary>
	public async Task SaveAllAsync(Func<DatabaseViewModel, Exception, Task> onError)
	{
		foreach(DatabaseViewModel vm in OpenDatabases.ToList())
		{
			if(!vm.m_bModified && vm.m_strSaveError == null) continue;
			try { await vm.SaveAsync(); }
			catch(Exception ex) { await onError(vm, ex); }
		}
	}

	/// <summary>Opens another database beside this one.</summary>
	public DatabaseViewModel AddDatabase(PwDatabase pd, string strPath, DatabaseSlot? slot = null)
	{
		var vm = new DatabaseViewModel(pd, strPath, Home) { AutoSave = Home.AutoSave };
		slot ??= Slots.FirstOrDefault(s => !s.IsOpen && s.IsPath(strPath));
		if(slot != null && Slots.Contains(slot)) { slot.Vm = vm; slot.Problem = null; }
		else Slots.Add(new DatabaseSlot(strPath, vm));
		Home.Reload();
		Home.Raise(nameof(IsMulti));
		return vm;
	}

	/// <summary>A place in the sidebar for a database not unlocked yet.</summary>
	public DatabaseSlot AddLocked(string strPath)
	{
		DatabaseSlot? slot = Slots.FirstOrDefault(s => s.IsPath(strPath));
		if(slot != null) return slot;
		slot = new DatabaseSlot(strPath);
		Slots.Add(slot);
		Home.Reload();
		Home.Raise(nameof(IsMulti));
		return slot;
	}

	/// <summary>Closes a database opened beside the home, or takes a locked
	/// one out of the sidebar. bKeepPlace leaves it there, locked.</summary>
	public void RemoveDatabase(DatabaseSlot slot, bool bKeepPlace = false)
	{
		if(slot == Slots[0]) return;
		DatabaseViewModel? vm = slot.Vm;
		slot.Vm = null;
		if(!bKeepPlace) Slots.Remove(slot);
		if(vm != null && SelectedEntry?.Owner == vm) SelectedEntry = null;
		vm?.Close();
		Home.Reload();
		Home.Raise(nameof(IsMulti));
	}

	/// <summary>A locked database's section is selected: the window shows
	/// its unlock form in place of the list.</summary>
	public DatabaseSlot? SelectedLockedSlot =>
		m_navSelected is { Kind: NavKind.Database, Slot: { IsOpen: false } s } ? s : null;

	/// <summary>The database new entries and groups go into for the current
	/// view: the selected section's, else the home.</summary>
	public DatabaseViewModel CurrentDatabase =>
		m_navSelected?.Slot?.Vm ?? m_navSelected?.Owner ??
		(m_navSelected?.Group is PwGroup pg ? OwnerOf(pg) : this);

	public DatabaseViewModel(PwDatabase pd, string strPath) : this(pd, strPath, null) { }

	private DatabaseViewModel(PwDatabase pd, string strPath, DatabaseViewModel? home)
	{
		m_home = home;
		if(home == null) m_lSlots.Add(new DatabaseSlot(strPath, this));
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
		m_checkTimer = new DispatcherTimer();
		m_checkTimer.Tick += (_, _) => { m_checkTimer.Stop(); m_checkTimer.Interval = CheckInterval; if(m_bWatching) { m_checkTimer.Start(); _ = CheckForChangesAsync(); } };
		StartWatching();
		if(home == null) Reload();
	}

	// ---- Saving --------------------------------------------------------

	private readonly DispatcherTimer m_saveTimer;
	private readonly DispatcherTimer m_retryTimer; // After a failed automatic save
	private byte[]? m_pbFileHash; // The file as last read or written here
	private DatabaseChangedException? m_conflict; // Why the last save couldn't merge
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
			if(IsHome) foreach(DatabaseViewModel vm in OpenDatabases) if(vm != this) vm.AutoSave = value;
			RaiseSaveState();
			if(value && m_bModified) m_saveTimer.Start();
			else { m_saveTimer.Stop(); m_retryTimer.Stop(); }
		}
	}

	public bool IsSaving => m_tSaving != null;
	public string? SaveError => m_strSaveError;

	/// <summary>The file was changed by something else since it was read or
	/// written here, and that couldn't be merged in (another master key, a
	/// damaged file). Automatic saves stop until the user decides what to do.</summary>
	public bool IsConflict => m_conflict != null;

	/// <summary>Why the change elsewhere couldn't be merged, while IsConflict.</summary>
	public DatabaseChangedException? Conflict => m_conflict;

	/// <summary>An automatic save found such a change it couldn't merge.</summary>
	public event Action? ConflictFound;

	/// <summary>The toolbar's save button: "Save" when saving by hand; with
	/// auto-save it reports the state instead.</summary>
	public string SaveLabel =>
		!m_bAutoSave ? T("Save") :
		FirstSaveError != null ? T("Retry save") :
		AnyModified ? T("Saving…") : T("Saved");
	public bool CanSave => AnyModified || FirstSaveError != null;
	public bool ShowSavedTick => m_bAutoSave && !AnyModified && FirstSaveError == null;
	public string SaveTip =>
		FirstSaveError is string strError ? T("Couldn't save: {0}", strError) :
		m_bAutoSave ? T("Changes are saved automatically (Ctrl+S saves now)") : T("Save changes (Ctrl+S)");

	private void RaiseSaveState()
	{
		Raise(nameof(SaveLabel)); Raise(nameof(CanSave)); Raise(nameof(SaveTip));
		Raise(nameof(IsSaving)); Raise(nameof(SaveError)); Raise(nameof(ShowSavedTick));
		if(m_home != null) { m_home.RaiseSaveState(); m_home.Raise(nameof(WindowTitle)); }
	}

	// Someone saving again and again could keep a save merging forever
	private const int MaxMerges = 10;
	private const int MaxBusy = 40; // Tries while another program has the file open

	/// <summary>Writes the file on a worker thread; call from the UI thread.
	/// It saves a copy of the tree taken now, so editing can carry on while
	/// it's written. Waits for a save already under way first. If the file
	/// was saved elsewhere since it was read or written here, that version is
	/// merged in first (see MergeFromDiskAsync), without asking. Throws
	/// DatabaseChangedException, writing nothing, if it can't be merged.</summary>
	public async Task SaveAsync()
	{
		m_saveTimer.Stop();
		m_retryTimer.Stop();
		// The one before has to finish first: this one checks the file against
		// what that one wrote
		while(!m_tSaved.IsCompleted) await m_tSaved;
		if(m_bClosed || (!m_bModified && m_strSaveError == null)) return;

		var tcsSaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		m_tSaving = m_tSaved = tcsSaved.Task;
		RaiseSaveState();
		int nIncluded = 0, nBusy = 0;
		bool bBusy = false;
		try
		{
			for(int nMerges = 0; ; ++nMerges)
			{
				PwDatabase pd = Database;
				string strPath = pd.IOConnectionInfo.Path;
				bool bLocal = pd.IOConnectionInfo.IsLocalFile();
				// Held from reading what's there to writing the result, so that
				// other copies of Lockwren wait their turn
				SaveLock? lk = bLocal ? await Task.Run(() => SaveLock.Acquire(strPath)) : null;
				try
				{
					if(m_bClosed) return;
					// Saved elsewhere since it was read or written here: take that in first
					if(m_pbFileHash is byte[] pbKnown && bLocal &&
						await Task.Run(() => DatabaseFile.Hash(strPath)) is byte[] pbNow && !pbNow.AsSpan().SequenceEqual(pbKnown))
					{
						nIncluded += (await MergeInAsync(false)).Changes;
						if(m_bClosed) return;
					}

					ulong uChange = m_uChange;
					pd.MaintainBackups(); // Here, so the save's own pass over the live tree changes nothing
					PwGroup pgSnapshot = pd.RootGroup.CloneDeep();
					byte[]? pbExpected = m_pbFileHash;
					try
					{
						DatabaseFile.Written w = await Task.Run(() => DatabaseFile.Write(pd, pgSnapshot, pbExpected));
						m_pbFileHash = w.Hash;
						if(w.Unmerged == null)
						{
							if(m_uChange == uChange) IsModified = false; // Else a newer change is still to be written
							break;
						}
						// Saved elsewhere in the very last moment, and replaced:
						// take that in, and write again
						nIncluded += await MergeReplacedAsync(w.Unmerged);
						if(m_bClosed) return;
						if(nMerges >= MaxMerges) throw new DatabaseChangedException();
					}
					// Saved meanwhile by something that ignores the lock, such as
					// KeePass or KeePassXC: round again, merging that too
					catch(DatabaseChangedException ex) when(ex.Problem == MergeProblem.None && nMerges < MaxMerges && !m_bClosed) { }
					// Saved again elsewhere at once: round again, merging what's there
					catch(WrittenDifferentException ex) when(nMerges < MaxMerges && !m_bClosed)
					{
						m_pbFileHash = ex.Written;
						if(ex.Unmerged != null) nIncluded += await MergeReplacedAsync(ex.Unmerged);
					}
				}
				// Another program has the file open for a moment, such as one saving it
				// or a virus scanner: try again shortly
				// (On Windows, replacing a file another program has open is "access denied")
				catch(Exception ex) when(DatabaseFile.IsBusy(ex) && ++nBusy < MaxBusy && !m_bClosed) { bBusy = true; }
				finally { if(lk != null) await Task.Run(lk.Dispose); }
				if(bBusy) { bBusy = false; --nMerges; await Task.Delay(Random.Shared.Next(50, 250)); }
			}
			m_strSaveError = null;
			m_conflict = null;
		}
		catch(Exception ex)
		{
			m_strSaveError = ex.Message;
			m_conflict = ex as DatabaseChangedException;
			throw;
		}
		finally
		{
			m_tSaving = null;
			RaiseSaveState();
			tcsSaved.SetResult();
		}
		if(nIncluded > 0) ReportIncluded(nIncluded);
	}

	/// <summary>Tells the user that changes made elsewhere are now here.</summary>
	private void ReportIncluded(int n) =>
		Home.StatusMessage = Home.IsMulti
			? N(n, "Included {0} change made elsewhere in {1}.", "Included {0} changes made elsewhere in {1}.", DatabaseName)
			: N(n, "Included {0} change made elsewhere.", "Included {0} changes made elsewhere.");

	private int m_nPaused;

	/// <summary>Holds automatic saves (and their retries) while something
	/// changes the database in steps that have to be saved together, such
	/// as a new master key; they start again when the last pause ends.</summary>
	public void PauseAutoSave(bool bPause)
	{
		m_nPaused += bPause ? 1 : -1;
		if(m_nPaused == 0 && m_bAutoSave && (m_bModified || m_strSaveError != null) && !m_bClosed && m_conflict == null) m_saveTimer.Start();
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
		if(!m_bAutoSave || m_conflict != null || m_bClosed || m_nPaused > 0) return;
		string? strErrorBefore = m_strSaveError;
		try { await SaveAsync(); }
		catch(DatabaseChangedException) { ConflictFound?.Invoke(); }
		catch(Exception ex)
		{
			if(ex.Message != strErrorBefore) Home.StatusMessage = IsHome ? T("Couldn't save: {0}", ex.Message) : T("Couldn't save {0}: {1}", DatabaseName, ex.Message);
			if(!m_bClosed) m_retryTimer.Start(); // E.g. a network drive that comes back
		}
	}

	/// <summary>Takes over what was changed in the file elsewhere, as classic
	/// KeePass's Synchronize does: the newer version of each entry wins and the
	/// other is kept in its history; deletions are kept. Nothing is written
	/// yet. The user asked for it, so a file with costly key settings is read too.
	/// Throws DatabaseChangedException with the problem if it can't be merged.</summary>
	public async Task MergeFromDiskAsync()
	{
		int n;
		try { n = (await MergeInAsync(true)).Changes; }
		catch(DatabaseChangedException ex) { m_conflict = ex; throw; }
		m_conflict = null;
		IsModified = true;
		if(n > 0) ReportIncluded(n);
	}

	/// <summary>Reads the file and merges it into the open database on the UI
	/// thread. Returns what changed here (see SharedMerge.Result). With
	/// strFrom, another file is merged (a copy of this database), and the
	/// hash of the database file isn't touched; bCopy refuses another database.</summary>
	private async Task<SharedMerge.Result> MergeInAsync(bool bAllowCostly, string? strFrom = null, bool bCopy = false)
	{
		PwDatabase pd = Database;
		IOConnectionInfo ioc = strFrom != null ? IOConnectionInfo.FromPath(strFrom) : pd.IOConnectionInfo;
		CompositeKey key = pd.MasterKey;
		(PwDatabase? pdOther, byte[]? pbHash) = await Task.Run(() => ReadForMerge(ioc, key, pd, bAllowCostly));
		if(pdOther == null) { if(strFrom == null) m_pbFileHash = null; return new SharedMerge.Result(0, true); } // The file is gone: the save puts it back
		try
		{
			if(m_bClosed || !pd.IsOpen) return default;
			if(bCopy && !pdOther.RootGroup.Uuid.Equals(pd.RootGroup.Uuid)) throw new DatabaseChangedException(MergeProblem.NotACopy);
			SharedMerge.Result r = SharedMerge.Merge(pd, pdOther);
			if(strFrom == null) m_pbFileHash = pbHash ?? pdOther.HashOfFileOnDisk;
			if(r.Changes > 0)
			{
				Home.ClearUndo(); // What it would put back may have changed
				Reload();
			}
			return r;
		}
		finally { pdOther.Close(); }
	}

	/// <summary>A version saved elsewhere in the very last moment before a
	/// save replaced it (see DatabaseFile.Write): merged in, then deleted.
	/// One that can't be merged is kept beside the database, and the user told.</summary>
	private async Task<int> MergeReplacedAsync(string strReplaced)
	{
		try
		{
			int n = (await MergeInAsync(false, strReplaced, true)).Changes;
			await Task.Run(() => File.Delete(strReplaced));
			return n;
		}
		catch(Exception ex) when(ex is DatabaseChangedException || !File.Exists(FilePath))
		{
			string strKept = await Task.Run(() => DatabaseFile.KeepAside(strReplaced, FilePath));
			Home.StatusMessage = T("A version of {0} saved elsewhere at the same moment couldn't be merged. It's kept as {1}.", FileName, Path.GetFileName(strKept));
			return 0;
		}
	}

	/// <summary>Opens the file on disk with the open database's key, for a
	/// merge. Null if there's no file. A file that can't be read is tried
	/// again a few times: a program that writes in place may be half-way.</summary>
	private static (PwDatabase?, byte[]?) ReadForMerge(IOConnectionInfo ioc, CompositeKey key, PwDatabase pdCompare, bool bAllowCostly)
	{
		string strPath = ioc.Path;
		for(int i = 0; ; ++i)
		{
			// Settings that would hold Lockwren for hours wait for the user
			if(!bAllowCostly && KdfCost.Warning(strPath, pdCompare) is string strCost)
				throw new DatabaseChangedException(MergeProblem.Costly, strCost);

			var pdOther = new PwDatabase();
			try
			{
				// The whole file, hashed before reading it: see DatabaseFile.OpenAndHash
				byte[]? pbHash = DatabaseFile.Hash(strPath);
				if(pbHash == null) return (null, null);
				pdOther.Open(ioc, key, null);
				DatabaseImport.CheckDepth(pdOther.RootGroup);
				return (pdOther, pbHash);
			}
			catch(InvalidCompositeKeyException)
			{
				pdOther.Close();
				throw new DatabaseChangedException(MergeProblem.OtherKey);
			}
			catch(Exception ex) when(IsDamaged(ex))
			{
				pdOther.Close();
				if(i >= 3) throw new DatabaseChangedException(MergeProblem.Damaged, ex.Message);
				Thread.Sleep(250 * (i + 1));
			}
			catch(Exception) { pdOther.Close(); throw; } // Can't reach it: a save error, tried again later
		}
	}

	/// <summary>The file was read, but isn't a database this key opens
	/// properly; not just out of reach, like a network drive that's gone.</summary>
	private static bool IsDamaged(Exception ex) =>
		ex is not (UnauthorizedAccessException or OperationCanceledException) &&
		(ex is not IOException || ex is EndOfStreamException || ex is InvalidDataException);

	// ---- Copies made by sync services ----------------------------------

	private readonly HashSet<string> m_copiesOffered = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>Copies of the file that a sync service made (see
	/// ConflictCopies) were found next to it; each is told once.</summary>
	public event Action<IReadOnlyList<string>>? CopiesFound;

	/// <summary>Looks for copies of the file a sync service made; also done
	/// with every check for changes.</summary>
	public async Task LookForCopiesAsync()
	{
		if(m_bClosed || !Database.IOConnectionInfo.IsLocalFile()) return;
		string strPath = Database.IOConnectionInfo.Path;
		List<string> l = await Task.Run(() => ConflictCopies.Find(strPath));
		l.RemoveAll(s => !m_copiesOffered.Add(s));
		if(l.Count > 0 && !m_bClosed) CopiesFound?.Invoke(l);
	}

	/// <summary>Merges copies made by a sync service into the database, saves
	/// it, and then removes them. Returns those that couldn't be merged, each
	/// with why; they are left as they are.</summary>
	public async Task<List<(string Path, string Why)>> MergeCopiesAsync(IReadOnlyList<string> lCopies)
	{
		var lMerged = new List<string>();
		var lFailed = new List<(string, string)>();
		await WhenSavedAsync();
		foreach(string strCopy in lCopies)
		{
			if(m_bClosed) return lFailed;
			if(!File.Exists(strCopy)) continue; // Removed meanwhile, perhaps merged on another computer
			try
			{
				await MergeInAsync(false, strCopy, true);
				lMerged.Add(strCopy);
			}
			catch(DatabaseChangedException ex)
			{
				lFailed.Add((strCopy, ex.Problem switch
				{
					MergeProblem.OtherKey => T("It has a different master password or key file."),
					MergeProblem.Costly => T("Its key settings would take very long to open."),
					MergeProblem.NotACopy => T("It's a different database."),
					_ => T("It can't be read: {0}", ex.Detail ?? ex.Message)
				}));
			}
			catch(Exception ex) { lFailed.Add((strCopy, ex.Message)); }
		}
		if(lMerged.Count == 0) return lFailed;

		// Only once all of it is saved do the copies go
		IsModified = true;
		await SaveAsync();
		var lRemoved = new List<string>();
		await Task.Run(() =>
		{
			foreach(string s in lMerged)
			{
				try { ConflictCopies.Remove(s); lRemoved.Add(s); }
				catch(Exception ex) { lock(lFailed) lFailed.Add((s, T("It was merged, but couldn't be removed: {0}", ex.Message))); }
			}
		});
		Home.StatusMessage = Home.IsMulti
			? N(lRemoved.Count, "Merged {0} copy made by a sync service into {1}, and removed it.", "Merged {0} copies made by a sync service into {1}, and removed them.", DatabaseName)
			: N(lRemoved.Count, "Merged {0} copy made by a sync service, and removed it.", "Merged {0} copies made by a sync service, and removed them.");
		return lFailed;
	}

	/// <summary>Lets the next save replace what was changed elsewhere.</summary>
	public async Task IgnoreDiskChangesAsync()
	{
		string strPath = Database.IOConnectionInfo.Path;
		m_pbFileHash = await Task.Run(() => DatabaseFile.Hash(strPath));
		m_conflict = null;
	}

	// ---- Changes made elsewhere ----------------------------------------
	// The file is watched, and checked every few seconds as well (network
	// drives don't always report changes). What others saved is merged in
	// at once when nothing here is unsaved; otherwise the next save does it.

	/// <summary>How often the file is checked, besides being watched.</summary>
	internal static TimeSpan CheckInterval { get; set; } = TimeSpan.FromSeconds(5);

	private readonly DispatcherTimer m_checkTimer;
	private FileSystemWatcher? m_watcher;
	private (long, DateTime)? m_stat; // The file's size and time when last checked
	private byte[]? m_pbNotTaken;     // A version that couldn't be merged in, or wasn't yet: told once
	private bool m_bChecking;
	private bool m_bWatching; // Until StopWatching: an event or check already on its way then does nothing

	private void StartWatching()
	{
		m_bWatching = true;
		m_checkTimer.Interval = CheckInterval;
		m_checkTimer.Start();
		if(!Database.IOConnectionInfo.IsLocalFile()) return;
		try
		{
			string strPath = Database.IOConnectionInfo.Path;
			// The file, and copies of it a sync service makes beside it
			var w = new FileSystemWatcher(Path.GetDirectoryName(strPath)!, Path.GetFileNameWithoutExtension(strPath) + "*")
			{
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
			};
			// Soon after it's reported, when the program saving it is likely done
			FileSystemEventHandler h = (_, _) => Dispatcher.UIThread.Post(() =>
			{
				if(!m_bWatching) return;
				m_checkTimer.Stop();
				m_checkTimer.Interval = TimeSpan.FromMilliseconds(300);
				m_checkTimer.Start();
			});
			w.Changed += h;
			w.Created += h;
			w.Renamed += (s, e) => h(s, e);
			w.EnableRaisingEvents = true;
			m_watcher = w;
		}
		catch(Exception) { } // Can't be watched there: checking every few seconds still works
	}

	/// <summary>Stops looking at the file for changes made elsewhere: when
	/// the database closes, or its window does.</summary>
	public void StopWatching()
	{
		m_bWatching = false;
		m_checkTimer.Stop();
		m_watcher?.Dispose();
		m_watcher = null;
	}

	/// <summary>Looks whether the file was saved elsewhere; with nothing
	/// unsaved here, takes those changes in. Also what the watcher and the
	/// timer call.</summary>
	public async Task CheckForChangesAsync()
	{
		if(m_bChecking || !m_bWatching || m_bClosed || m_conflict != null || m_nPaused > 0 || !m_tSaved.IsCompleted) return;
		string strPath = Database.IOConnectionInfo.Path;
		if(!Database.IOConnectionInfo.IsLocalFile()) return;
		m_bChecking = true;
		try
		{
			await LookForCopiesAsync();
			(long, DateTime)? stat = await Task.Run(() =>
			{
				var fi = new FileInfo(strPath);
				return fi.Exists ? (fi.Length, fi.LastWriteTimeUtc) : ((long, DateTime)?)null;
			});
			if(stat == m_stat || !m_bWatching) return;
			byte[]? pb = await Task.Run(() => DatabaseFile.Hash(strPath));
			m_stat = stat;
			if(pb == null || m_pbFileHash == null || pb.AsSpan().SequenceEqual(m_pbFileHash) ||
				(m_pbNotTaken != null && pb.AsSpan().SequenceEqual(m_pbNotTaken)) || !m_bWatching) return;

			if(m_bModified || m_strSaveError != null)
			{
				// The next save merges it; with auto-save that's in a moment
				m_pbNotTaken = pb;
				if(!m_bAutoSave) Home.StatusMessage = T("{0} was changed elsewhere. Saving here includes those changes.", FileName);
				return;
			}
			await TakeInChangesAsync(pb);
		}
		catch(Exception) { } // Tried again at the next check
		finally { m_bChecking = false; }
	}

	/// <summary>Merges what was saved elsewhere into the open database, which
	/// has nothing unsaved; saves wait meanwhile.</summary>
	private async Task TakeInChangesAsync(byte[] pbSeen)
	{
		// A save, or a change, may have come meanwhile: it merges then
		if(!m_tSaved.IsCompleted || m_bModified || !m_bWatching) return;
		var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		m_tSaved = tcs.Task;
		try
		{
			SharedMerge.Result r = await MergeInAsync(false);
			// This one has something the file lacks (it was written by something
			// that doesn't merge): save it back
			if(r.OtherBehind) IsModified = true;
			if(r.Changes > 0) ReportIncluded(r.Changes);
		}
		catch(DatabaseChangedException ex)
		{
			// Can't be merged: said once, and asked about only when saving
			m_pbNotTaken = pbSeen;
			Home.StatusMessage = ex.Problem switch
			{
				MergeProblem.OtherKey => T("{0} was saved elsewhere with a different master password or key file. Lock it and open it again to see those changes.", FileName),
				MergeProblem.Costly => T("{0} was saved elsewhere with key settings that would take very long to open, so those changes aren't shown here.", FileName),
				_ => T("{0} was saved elsewhere, but that version can't be read: {1}", FileName, ex.Detail ?? ex.Message)
			};
		}
		finally { tcs.SetResult(); }
	}

	/// <summary>Closes the database and lets go of everything read from it.</summary>
	public void Close()
	{
		m_bClosed = true;
		foreach(DispatcherTimer t in new[] { m_saveTimer, m_retryTimer, m_undoTimer, m_statusTimer }) t.Stop();
		StopWatching();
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
	private DatabaseViewModel[] m_undoNextOwners = Array.Empty<DatabaseViewModel>();
	private DatabaseViewModel[] m_undoOwners = Array.Empty<DatabaseViewModel>();

	/// <summary>What undoes the change just made, and the databases it changes back.</summary>
	private void SetUndoNext(Action a, params DatabaseViewModel[] owners)
	{
		m_undoNext = a;
		m_undoNextOwners = owners;
	}

	private void ClearUndo()
	{
		m_undoNext = null;
		SetUndo(null, null);
	}

	/// <summary>Offers to undo something that isn't a change to a database,
	/// such as opening another one.</summary>
	public void OfferUndo(string strMessage, Action undo)
	{
		SetUndoNext(undo);
		OfferUndo(strMessage);
	}

	/// <summary>Shows a status message for the change just made, with an Undo
	/// link for a few seconds if that change can be undone.</summary>
	public void OfferUndo(string strMessage)
	{
		Action? a = m_undoNext;
		m_undoNext = null;
		DatabaseViewModel[] owners = m_undoNextOwners;
		SetUndo(a, a != null ? strMessage : null);
		m_undoOwners = owners;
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
		DatabaseViewModel[] owners = m_undoOwners;
		foreach(DatabaseViewModel vm in owners) vm.IsModified = true;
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
			if(Set(ref m_navSelected, value)) { if(value != null && m_strSearch.Length > 0) SearchText = string.Empty; else ApplyFilter(); Raise(nameof(SelectedLockedSlot)); }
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
		get => m_home?.IsEditing ?? m_bEditing;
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
				Home.ClearUndo();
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
		get => m_home != null ? m_home.StatusMessage : m_strStatus;
		set
		{
			if(m_home != null) { m_home.StatusMessage = value; return; } // The window shows the home's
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

	/// <summary>Group that new entries go into for the current view: the
	/// selected group, the top of the selected database, or the home's top.</summary>
	public PwGroup TargetGroup =>
		m_navSelected?.Kind == NavKind.Group && m_navSelected.Group != null ? m_navSelected.Group :
		m_navSelected?.Kind == NavKind.Database && m_navSelected.Slot?.Vm is DatabaseViewModel vm ? vm.Database.RootGroup :
		Database.RootGroup;

	/// <summary>The search box's hint: it searches every open database.</summary>
	public string SearchHint => IsMulti ? T("Search all databases (Ctrl+F)") : T("Search all entries (Ctrl+F)");

	/// <summary>The toolbar's Lock locks every database.</summary>
	public string LockLabel => IsMulti ? T("Lock all") : T("Lock");

	/// <summary>Rebuilds everything from the database (after edits). With
	/// several databases open, the home builds it from all of them.</summary>
	public void Reload()
	{
		if(m_home != null) { m_home.Reload(); return; }

		PwUuid? puSelected = m_entrySelected?.Entry.Uuid;
		DatabaseViewModel? vmSelected = m_entrySelected?.Owner;
		NavKind kSelected = m_navSelected?.Kind ?? NavKind.All;
		PwUuid? puGroup = m_navSelected?.Group?.Uuid;
		DatabaseSlot? slotSelected = m_navSelected?.Slot;
		DatabaseViewModel? vmNav = m_navSelected?.Owner;

		bool bMulti = IsMulti;
		DateTime dtNow = DateTime.UtcNow;
		m_lAll.Clear();
		foreach(DatabaseViewModel vm in OpenDatabases)
		{
			PwGroup? pgVmBin = vm.RecycleBin;
			string? strLabel = bMulti ? vm.DatabaseName : null;
			foreach(PwEntry pe in vm.Database.RootGroup.GetEntries(true))
				m_lAll.Add(new EntryItem(pe, pgVmBin != null && IsInGroup(pe.ParentGroup, pgVmBin), dtNow) { Owner = vm, DatabaseLabel = strLabel });
		}

		// Reused: same password on two or more live entries, in any open database
		foreach(var g in m_lAll.Where(e => !e.IsRecycled && e.PasswordTag != null).GroupBy(e => e.PasswordTag).ToList())
		{
			bool bReused = g.Count() > 1;
			foreach(EntryItem e in g) e.IsReused = bReused;
		}
		foreach(EntryItem e in m_lAll) e.PasswordTag = null; // Not needed any more

		Nav.Clear();
		var live = m_lAll.Where(e => !e.IsRecycled).ToList();
		Nav.Add(new NavItem(NavKind.All, T("All entries"), Icons.All) { Count = live.Count });

		if(!bMulti)
		{
			PwGroup? pgBin = RecycleBin;
			Nav.Add(new NavItem(NavKind.Header, T("Groups")));
			PwGroup pgRoot = Database.RootGroup;
			Nav.Add(new NavItem(NavKind.Group, string.IsNullOrEmpty(pgRoot.Name) ? DatabaseName : pgRoot.Name, Icons.Folder, pgRoot)
				{ Count = (int)pgRoot.Entries.UCount });
			AddGroups(pgRoot, 1, pgBin, null);
			AddAttention(live);

			if(pgBin != null)
			{
				Nav.Add(new NavItem(NavKind.Header, string.Empty));
				Nav.Add(new NavItem(NavKind.RecycleBin, T("Recycle bin"), Icons.Trash, pgBin) { Count = m_lAll.Count(e => e.IsRecycled) });
			}
		}
		else
		{
			// Each database is a section of its own, with its groups and recycle bin
			foreach(DatabaseSlot slot in Slots)
			{
				DatabaseViewModel? vm = slot.Vm;
				Nav.Add(new NavItem(NavKind.Database, slot.Name, vm != null ? Icons.Database : Icons.Lock)
				{
					Slot = slot, Owner = vm, Detail = slot.Detail(DatabaseName),
					Count = vm != null ? live.Count(e => e.Owner == vm) : 0
				});
				if(vm == null || !slot.IsExpanded) continue;

				PwGroup? pgBin = vm.RecycleBin;
				PwGroup pgRoot = vm.Database.RootGroup;
				Nav.Add(new NavItem(NavKind.Group, string.IsNullOrEmpty(pgRoot.Name) ? vm.DatabaseName : pgRoot.Name, Icons.Folder, pgRoot, 1)
					{ Owner = vm, Count = (int)pgRoot.Entries.UCount });
				AddGroups(pgRoot, 2, pgBin, vm);
				if(pgBin != null)
					Nav.Add(new NavItem(NavKind.RecycleBin, T("Recycle bin"), Icons.Trash, pgBin, 1)
						{ Owner = vm, Count = m_lAll.Count(e => e.IsRecycled && e.Owner == vm) });
			}
			AddAttention(live);
		}

		NavItem? navRestore = Nav.FirstOrDefault(n => n.Kind == kSelected && kSelected switch
		{
			NavKind.Group => n.Group?.Uuid.Equals(puGroup) == true && (vmNav == null || n.Owner == null || n.Owner == vmNav),
			NavKind.Database => n.Slot == slotSelected,
			NavKind.RecycleBin => vmNav == null || n.Owner == null || n.Owner == vmNav,
			_ => true
		});
		// A database's section that's gone (closed, or now the only one): its top group, else All entries
		navRestore ??= kSelected == NavKind.Database && slotSelected?.Vm is DatabaseViewModel vmGone
			? Nav.FirstOrDefault(n => n.Kind == NavKind.Group && n.Group == vmGone.Database.RootGroup) : null;
		m_navSelected = navRestore ?? Nav[0];
		Raise(nameof(SelectedNav));
		ApplyFilter(puSelected, vmSelected);
		Raise(nameof(DatabaseName));
		Raise(nameof(SelectedLockedSlot));
		Raise(nameof(SearchHint));
		Raise(nameof(LockLabel));
		Raise(nameof(IsMulti));
	}

	private void AddAttention(List<EntryItem> live)
	{
		Nav.Add(new NavItem(NavKind.Header, T("Needs attention")));
		Nav.Add(new NavItem(NavKind.Expiring, T("Expiring soon"), Icons.Clock) { Count = live.Count(e => e.NeedsAttention) });
		Nav.Add(new NavItem(NavKind.Weak, T("Weak passwords"), Icons.Warning) { Count = live.Count(e => e.IsWeak) });
		Nav.Add(new NavItem(NavKind.Reused, T("Reused passwords"), Icons.Reused) { Count = live.Count(e => e.IsReused) });
	}

	private void AddGroups(PwGroup pgParent, int nDepth, PwGroup? pgBin, DatabaseViewModel? owner)
	{
		foreach(PwGroup pg in pgParent.Groups)
		{
			if(pgBin != null && pg == pgBin) continue;
			Nav.Add(new NavItem(NavKind.Group, pg.Name, Icons.Folder, pg, nDepth)
				{ Owner = owner, Count = pg.Entries.UCount > 0 ? (int)pg.Entries.UCount : 0 });
			AddGroups(pg, nDepth + 1, pgBin, owner);
		}
	}

	/// <summary>Folds a database's section to one line, or opens it again.</summary>
	public void ToggleExpanded(DatabaseSlot slot)
	{
		slot.IsExpanded = !slot.IsExpanded;
		// Folding away the group that's selected selects the database instead
		if(!slot.IsExpanded && m_navSelected?.Owner == slot.Vm && m_navSelected?.Kind != NavKind.Database)
			m_navSelected = Nav.FirstOrDefault(n => n.Slot == slot);
		Reload();
	}

	private static bool IsInGroup(PwGroup? pg, PwGroup pgAncestor)
	{
		for(; pg != null; pg = pg.ParentGroup)
			if(pg == pgAncestor) return true;
		return false;
	}

	public void ApplyFilter(PwUuid? puKeepSelected = null, DatabaseViewModel? vmKeepSelected = null)
	{
		if(puKeepSelected == null) { puKeepSelected = m_entrySelected?.Entry.Uuid; vmKeepSelected = m_entrySelected?.Owner; }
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
				NavKind.Database => m_lAll.Where(e => !e.IsRecycled && nav.Slot?.Vm != null && e.Owner == nav.Slot.Vm),
				NavKind.Expiring => m_lAll.Where(e => !e.IsRecycled && e.NeedsAttention),
				NavKind.Weak => m_lAll.Where(e => !e.IsRecycled && e.IsWeak),
				NavKind.Reused => m_lAll.Where(e => !e.IsRecycled && e.IsReused),
				NavKind.RecycleBin => m_lAll.Where(e => e.IsRecycled && (nav.Owner == null || e.Owner == nav.Owner)),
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

		SelectedEntry = (puKeepSelected != null ? Entries.FirstOrDefault(e => e.Entry.Uuid.Equals(puKeepSelected) &&
				(vmKeepSelected == null || e.Owner == vmKeepSelected)) : null)
			?? Entries.FirstOrDefault();
	}

	// ---- Groups --------------------------------------------------------

	public void SelectGroup(PwGroup pg)
	{
		if(m_home != null) { m_home.SelectGroup(pg); return; }
		NavItem? nav = Nav.FirstOrDefault(n => n.Kind == NavKind.Group && n.Group == pg);
		if(nav != null) SelectedNav = nav;
	}

	public PwGroup AddGroup(PwGroup pgParent, string strName)
	{
		var pg = new PwGroup(true, true, strName, PwIcon.Folder);
		pgParent.AddGroup(pg, true, true);
		Changed(OwnerOf(pgParent));
		Reload();
		SelectGroup(pg);
		return pg;
	}

	public void RenameGroup(PwGroup pg, string strName)
	{
		if(pg.Name == strName) return;
		pg.Name = strName;
		pg.Touch(true, false);
		Changed(OwnerOf(pg));
		Reload();
	}

	/// <summary>True if deleting the group removes it for good rather than
	/// moving it to the recycle bin.</summary>
	public bool IsGroupDeletePermanent(PwGroup pg)
	{
		DatabaseViewModel owner = OwnerOf(pg);
		PwGroup? pgBin = owner.RecycleBin;
		return !owner.Database.RecycleBinEnabled || (pgBin != null && (pg == pgBin || pg.IsContainedIn(pgBin)));
	}

	/// <summary>Moves the group (with everything in it) to the recycle bin,
	/// or deletes it for good. The top-level group can't be deleted.</summary>
	public void DeleteGroup(PwGroup pg)
	{
		DatabaseViewModel owner = OwnerOf(pg);
		PwDatabase pd = owner.Database;
		PwGroup? pgParent = pg.ParentGroup;
		if(pgParent == null || pg == pd.RootGroup) return;
		int iOld = pgParent.Groups.IndexOf(pg);
		PwUuid puPrev = pg.PreviousParentGroup;
		uint uDeleted = pd.DeletedObjects.UCount;
		Action? undo = null;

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
				foreach(PwUuid pu in lGone) pd.DeletedObjects.Add(new PwDeletedObject(pu, dtNow));
			}
			else
			{
				PwGroup pgBin = owner.EnsureRecycleBin();
				pgParent.Groups.Remove(pg);
				pgBin.AddGroup(pg, true, true);
				pg.Touch(false);
				undo = () => PutGroup(pg, pgParent, iOld, puPrev);
			}
		}
		catch(Exception)
		{
			// Half done would lose the group, or record entries as deleted
			// that are still there: put it all back as it was
			while(pd.DeletedObjects.UCount > uDeleted)
				pd.DeletedObjects.RemoveAt(pd.DeletedObjects.UCount - 1);
			PutGroup(pg, pgParent, iOld, puPrev);
			Reload();
			throw;
		}
		Changed(owner);
		if(undo != null) SetUndoNext(undo, owner);
		Reload();
	}

	/// <summary>True if the group can go inside pgNewParent: in the same
	/// database, not the top-level group or the recycle bin, and not into
	/// itself or its own subgroups.</summary>
	public bool CanMoveGroup(PwGroup pg, PwGroup pgNewParent)
	{
		DatabaseViewModel owner = OwnerOf(pg);
		if(OwnerOf(pgNewParent) != owner) return false;
		if(pg == owner.Database.RootGroup || pg.ParentGroup == null || pg == owner.RecycleBin) return false;
		return pgNewParent != pg && !pgNewParent.IsContainedIn(pg);
	}

	/// <summary>Moves a group to pgNewParent at position iIndex among its
	/// subgroups (-1 = at the end). Returns false if the move isn't allowed.</summary>
	public bool MoveGroup(PwGroup pg, PwGroup pgNewParent, int iIndex = -1)
	{
		if(!CanMoveGroup(pg, pgNewParent)) return false;
		DatabaseViewModel owner = OwnerOf(pg);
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
		Changed(owner);
		SetUndoNext(() => PutGroup(pg, pgOld, iOld, puPrev), owner);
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
		PwGroup? pgBin = OwnerOf(pg).RecycleBin;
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
		DatabaseViewModel owner = OwnerOf(pg);
		Changed(owner);
		SetUndoNext(() =>
		{
			pg.Groups.Clear();
			foreach(PwGroup pgSub in lOld) if(pgSub.ParentGroup == pg) pg.Groups.Add(pgSub);
		}, owner);
		Reload();
	}

	/// <summary>Moves an entry to another group (drag and drop). A group in
	/// another database gets a copy, and this one goes from where it was.</summary>
	public void MoveEntry(EntryItem item, PwGroup pgTarget)
	{
		PwEntry pe = item.Entry;
		PwGroup? pgSource = pe.ParentGroup;
		if(pgSource == null || pgSource == pgTarget) return;
		DatabaseViewModel owner = OwnerOf(pgSource);
		if(OwnerOf(pgTarget) != owner) { MoveEntryAcross(item, pgTarget); return; }

		int iOld = pgSource.Entries.IndexOf(pe);
		pgSource.Entries.Remove(pe);
		pgTarget.AddEntry(pe, true, true); // Also updates LocationChanged
		Changed(owner);
		SetUndoNext(() => PutEntry(pe, pgSource, iOld), owner);
		Reload();
	}

	/// <summary>Puts a copy of the entry into a group of another database
	/// (or the same one): a new entry, with its history, attachments and icon.
	/// Returns the copy.</summary>
	public PwEntry CopyEntry(EntryItem item, PwGroup pgTarget)
	{
		DatabaseViewModel from = item.Owner ?? OwnerOf(item.Entry), to = OwnerOf(pgTarget);
		PwEntry peNew = item.Entry.Duplicate();
		CopyIcon(peNew, from.Database, to.Database);
		pgTarget.AddEntry(peNew, true, true);
		Changed(to);
		SetUndoNext(() => peNew.ParentGroup?.Entries.Remove(peNew), to);
		Reload();
		return peNew;
	}

	/// <summary>Moving to another database: the entry is copied there (with
	/// a new UUID, its dates and history kept) and taken out of this one,
	/// recorded as deleted so that other copies of this file drop it too.</summary>
	private void MoveEntryAcross(EntryItem item, PwGroup pgTarget)
	{
		PwEntry pe = item.Entry;
		PwGroup pgSource = pe.ParentGroup;
		DatabaseViewModel from = OwnerOf(pgSource), to = OwnerOf(pgTarget);
		PwEntry peNew = pe.CloneDeep();
		peNew.SetUuid(new PwUuid(true), true);
		CopyIcon(peNew, from.Database, to.Database);
		pgTarget.AddEntry(peNew, true, true);

		int iOld = pgSource.Entries.IndexOf(pe);
		pgSource.Entries.Remove(pe);
		var del = new PwDeletedObject(pe.Uuid, DateTime.UtcNow);
		from.Database.DeletedObjects.Add(del);

		Changed(from);
		Changed(to);
		SetUndoNext(() =>
		{
			peNew.ParentGroup?.Entries.Remove(peNew);
			from.Database.DeletedObjects.Remove(del);
			PutEntry(pe, pgSource, iOld);
		}, from, to);
		if(m_entrySelected?.Entry == pe) m_entrySelected = null;
		Reload();
		EntryItem? itemNew = Entries.FirstOrDefault(e => e.Entry == peNew);
		if(itemNew != null) SelectedEntry = itemNew;
	}

	/// <summary>An entry's own icon goes with it to another database, and so
	/// do those its earlier versions had.</summary>
	private static void CopyIcon(PwEntry pe, PwDatabase pdFrom, PwDatabase pdTo)
	{
		foreach(PwEntry peOld in pe.History) CopyIcon(peOld, pdFrom, pdTo);
		if(pdFrom == pdTo || pe.CustomIconUuid.Equals(PwUuid.Zero)) return;
		if(pdTo.GetCustomIconIndex(pe.CustomIconUuid) >= 0) return;
		int i = pdFrom.GetCustomIconIndex(pe.CustomIconUuid);
		if(i < 0) { pe.CustomIconUuid = PwUuid.Zero; return; }
		PwCustomIcon ic = pdFrom.CustomIcons[i];
		pdTo.CustomIcons.Add(new PwCustomIcon(ic.Uuid, ic.ImageDataPng) { Name = ic.Name, LastModificationTime = ic.LastModificationTime });
		pdTo.UINeedsIconUpdate = true;
	}

	/// <summary>Moves the entry to the recycle bin, or deletes it for good
	/// if it is already there or the bin is off. Returns true if deleted for good.</summary>
	public bool DeleteEntry(EntryItem item)
	{
		PwEntry pe = item.Entry;
		PwGroup? pgParent = pe.ParentGroup;
		if(pgParent == null) return false;
		DatabaseViewModel owner = OwnerOf(pgParent);

		bool bPermanent = !owner.Database.RecycleBinEnabled || item.IsRecycled;
		int iOld = pgParent.Entries.IndexOf(pe);
		if(bPermanent)
		{
			pgParent.Entries.Remove(pe);
			owner.Database.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, DateTime.UtcNow));
		}
		else
		{
			PwGroup pgBin = owner.EnsureRecycleBin();
			pgParent.Entries.Remove(pe);
			pgBin.AddEntry(pe, true, true);
			pe.Touch(false);
		}

		m_entrySelected = null;
		Changed(owner);
		if(!bPermanent) SetUndoNext(() => PutEntry(pe, pgParent, iOld), owner);
		Reload();
		return bPermanent;
	}

	/// <summary>Whether the database an AutoOpen entry opens is unlocked with
	/// the one the entry is in, or waits in the sidebar until it's clicked.</summary>
	public void SetWaitsForClick(DatabaseSlot slot, bool bWait)
	{
		if(slot.AutoOpenEntry is not PwEntry pe || slot.AutoOpenSource is not DatabaseViewModel src) return;
		pe.CreateBackup(src.Database);
		if(bWait) pe.CustomData.Set(Services.AutoOpen.ModeKey, Services.AutoOpen.WaitForClickValue);
		else pe.CustomData.Remove(Services.AutoOpen.ModeKey);
		pe.Touch(true, false);
		Changed(src);
		Reload();
	}

	/// <summary>Stops a database opening with another: its AutoOpen entry
	/// goes to the recycle bin, with Undo. It stays open for now.</summary>
	public bool StopAutoOpen(DatabaseSlot slot)
	{
		EntryItem? item = m_lAll.FirstOrDefault(e => e.Entry == slot.AutoOpenEntry);
		if(item == null || slot.AutoOpenSource is not DatabaseViewModel src || item.Entry.ParentGroup is not PwGroup pgParent) return false;
		PwEntry pe = item.Entry;
		int iOld = pgParent.Entries.IndexOf(pe);
		slot.AutoOpenEntry = null;
		slot.AutoOpenSource = null;
		slot.NeedsConsent = false;
		if(!DeleteEntry(item))
			SetUndoNext(() => // Back in its group, and opening the database again
			{
				PutEntry(pe, pgParent, iOld);
				if(Slots.Contains(slot)) { slot.AutoOpenEntry = pe; slot.AutoOpenSource = src; }
			}, src);
		return true;
	}

	/// <summary>True if deleting the entry removes it for good.</summary>
	public bool IsEntryDeletePermanent(EntryItem item) =>
		!(item.Owner ?? OwnerOf(item.Entry)).Database.RecycleBinEnabled || item.IsRecycled;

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
