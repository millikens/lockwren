using System.Collections.ObjectModel;
using KeePassAvalonia.Services;
using KeePassLib;

namespace KeePassAvalonia.ViewModels;

public enum EntrySort { Name, RecentlyModified }

public sealed class DatabaseViewModel : ObservableObject
{
	private readonly List<EntryItem> m_lAll = new List<EntryItem>();
	private NavItem? m_navSelected;
	private EntryItem? m_entrySelected;
	private string m_strSearch = string.Empty;
	private bool m_bModified;
	private bool m_bRevealPassword;
	private EntrySort m_sort = EntrySort.Name;
	private string? m_strStatus;

	public PwDatabase Database { get; }
	public string FilePath { get; }

	public ObservableCollection<NavItem> Nav { get; } = new ObservableCollection<NavItem>();
	public ObservableCollection<EntryItem> Entries { get; } = new ObservableCollection<EntryItem>();
	public IReadOnlyList<string> SortOptions { get; } = new[] { "Sort: Name", "Sort: Recently modified" };

	public string DatabaseName => string.IsNullOrEmpty(Database.Name) ? Path.GetFileNameWithoutExtension(FilePath) : Database.Name;
	public string FileName => Path.GetFileName(FilePath);
	public string WindowTitle => (m_bModified ? "*" : string.Empty) + FileName + " – KeePass";

	public DatabaseViewModel(PwDatabase pd, string strPath)
	{
		Database = pd;
		FilePath = strPath;
		Reload();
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
			RevealPassword = false;
			Raise(nameof(HasSelection));
			Raise(nameof(PasswordDisplay));
			Raise(nameof(CanEmptyOrDelete));
		}
	}

	public bool HasSelection => m_entrySelected != null;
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
		set { if(Set(ref m_bModified, value)) Raise(nameof(WindowTitle)); }
	}

	public bool RevealPassword
	{
		get => m_bRevealPassword;
		set { if(Set(ref m_bRevealPassword, value)) Raise(nameof(PasswordDisplay)); }
	}

	/// <summary>Only reads the password when it is revealed.</summary>
	public string PasswordDisplay
	{
		get
		{
			if(m_entrySelected == null || !m_entrySelected.HasPassword) return "—";
			return m_bRevealPassword ? m_entrySelected.Entry.Strings.ReadSafe(PwDefs.PasswordField) : "••••••••••••";
		}
	}

	public string ListTitle { get; private set; } = "All entries";
	public string ListCountText { get; private set; } = string.Empty;
	public bool IsListEmpty => Entries.Count == 0;
	public string EmptyText => m_strSearch.Length > 0 ? $"Nothing matches “{m_strSearch}”." : "No entries here yet.";

	public string? StatusMessage
	{
		get => m_strStatus;
		set { if(Set(ref m_strStatus, value)) Raise(nameof(HasStatus)); }
	}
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
		foreach(var g in m_lAll.Where(e => !e.IsRecycled && e.PasswordHash != null).GroupBy(e => e.PasswordHash))
		{
			bool bReused = g.Count() > 1;
			foreach(EntryItem e in g) e.IsReused = bReused;
		}

		Nav.Clear();
		var live = m_lAll.Where(e => !e.IsRecycled).ToList();
		Nav.Add(new NavItem(NavKind.All, "All entries", Icons.All) { Count = live.Count });

		Nav.Add(new NavItem(NavKind.Header, "Groups"));
		PwGroup pgRoot = Database.RootGroup;
		Nav.Add(new NavItem(NavKind.Group, string.IsNullOrEmpty(pgRoot.Name) ? DatabaseName : pgRoot.Name, Icons.Folder, pgRoot)
			{ Count = (int)pgRoot.Entries.UCount });
		AddGroups(pgRoot, 1, pgBin);

		Nav.Add(new NavItem(NavKind.Header, "Needs attention"));
		Nav.Add(new NavItem(NavKind.Expiring, "Expiring soon", Icons.Clock) { Count = live.Count(e => e.NeedsAttention) });
		Nav.Add(new NavItem(NavKind.Weak, "Weak passwords", Icons.Warning) { Count = live.Count(e => e.IsWeak) });
		Nav.Add(new NavItem(NavKind.Reused, "Reused passwords", Icons.Reused) { Count = live.Count(e => e.IsReused) });

		if(pgBin != null)
		{
			Nav.Add(new NavItem(NavKind.Header, string.Empty));
			Nav.Add(new NavItem(NavKind.RecycleBin, "Recycle bin", Icons.Trash, pgBin) { Count = m_lAll.Count(e => e.IsRecycled) });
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
			ListTitle = "Search results";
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

		ListCountText = Entries.Count == 1 ? "1 item" : $"{Entries.Count} items";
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

		if(IsGroupDeletePermanent(pg))
		{
			pgParent.Groups.Remove(pg);
			pg.DeleteAllObjects(Database);
			Database.DeletedObjects.Add(new PwDeletedObject(pg.Uuid, DateTime.UtcNow));
		}
		else
		{
			PwGroup pgBin = EnsureRecycleBin();
			pgParent.Groups.Remove(pg);
			pgBin.AddGroup(pg, true, true);
			pg.Touch(false);
		}
		IsModified = true;
		Reload();
	}

	/// <summary>Moves an entry to another group (drag and drop).</summary>
	public void MoveEntry(EntryItem item, PwGroup pgTarget)
	{
		PwEntry pe = item.Entry;
		PwGroup? pgSource = pe.ParentGroup;
		if(pgSource == null || pgSource == pgTarget) return;

		pgSource.Entries.Remove(pe);
		pgTarget.AddEntry(pe, true, true); // Also updates LocationChanged
		IsModified = true;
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
		Reload();
		return bPermanent;
	}

	private PwGroup EnsureRecycleBin()
	{
		PwGroup? pg = RecycleBin;
		if(pg != null) return pg;

		pg = new PwGroup(true, true, "Recycle Bin", PwIcon.TrashBin)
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

	/// <summary>Writes the file on a worker thread; call from the UI thread.</summary>
	public async Task SaveAsync()
	{
		PwDatabase pd = Database;
		await Task.Run(() => pd.Save(null));
		IsModified = false;
	}
}
