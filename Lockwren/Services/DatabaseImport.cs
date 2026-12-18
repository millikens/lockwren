using KeePassLib;

namespace Lockwren.Services;

/// <summary>Brings another KeePass database's entries into this one.</summary>
public static class DatabaseImport
{
	/// <summary>True if the other file is a copy of this database (same root
	/// group), so its entries should be synchronised rather than added.</summary>
	public static bool IsSameDatabase(PwDatabase pd, PwDatabase pdOther) =>
		pd.RootGroup.Uuid.Equals(pdOther.RootGroup.Uuid);

	/// <summary>Copies everything outside the other database's recycle bin
	/// into a new group under the root, with new IDs so nothing clashes.
	/// This database's own settings (name, recycle bin and so on) are left
	/// alone. Returns the new group and the number of entries.</summary>
	public static (PwGroup Group, int Entries) AddCopyOf(PwDatabase pd, PwDatabase pdOther, string strGroupName)
	{
		PwGroup pg = pdOther.RootGroup.CloneDeep();
		if(pdOther.RecycleBinEnabled && pg.FindGroup(pdOther.RecycleBinUuid, true) is PwGroup pgBin)
			pgBin.ParentGroup?.Groups.Remove(pgBin);

		pg.Uuid = new PwUuid(true);
		pg.CreateNewItemUuids(true, true, true);
		pg.Name = strGroupName;
		pg.IconId = PwIcon.Folder;
		pg.CustomIconUuid = PwUuid.Zero;

		// Custom icons the copied entries and groups use
		var hsUsed = new HashSet<PwUuid>();
		pg.TraverseTree(TraversalMethod.PreOrder, g => { hsUsed.Add(g.CustomIconUuid); return true; },
			e => { hsUsed.Add(e.CustomIconUuid); return true; });
		foreach(PwCustomIcon ci in pdOther.CustomIcons)
			if(hsUsed.Contains(ci.Uuid) && pd.GetCustomIconIndex(ci.Uuid) < 0) pd.CustomIcons.Add(ci);

		pd.RootGroup.AddGroup(pg, true);
		pg.Touch(true, false);
		return (pg, (int)pg.GetEntriesCount(true));
	}
}
