using KeePassLib;
using KeePassLib.Collections;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>Brings another KeePass database's entries into this one.</summary>
public static class DatabaseImport
{
	private const int MaxGroupDepth = 64;

	/// <summary>Refuses a tree nested deeper than any real database. Copying
	/// or merging it, and every later walk through the tree, recurses per
	/// level: a crafted file thousands of groups deep would overflow the stack
	/// and end the program, losing unsaved changes. Checked without recursing.</summary>
	public static void CheckDepth(PwGroup pgRoot)
	{
		var stack = new Stack<(PwGroup, int)>();
		stack.Push((pgRoot, 0));
		while(stack.Count > 0)
		{
			(PwGroup pgAt, int nDepth) = stack.Pop();
			if(nDepth > MaxGroupDepth)
				throw new InvalidDataException(N(MaxGroupDepth, "Its groups are nested more than {0} level deep, too deep to bring in.",
					"Its groups are nested more than {0} levels deep, too deep to bring in."));
			foreach(PwGroup pgSub in pgAt.Groups) stack.Push((pgSub, nDepth + 1));
		}
	}

	/// <summary>True if the other file is a copy of this database (same root
	/// group), so its entries should be synchronised rather than added.</summary>
	public static bool IsSameDatabase(PwDatabase pd, PwDatabase pdOther) =>
		pd.RootGroup.Uuid.Equals(pdOther.RootGroup.Uuid);

	/// <summary>How many window rules and custom sequences the database's
	/// entries and groups carry (outside the recycle bin). From a database
	/// someone else made, those decide what auto-type types where.</summary>
	public static int CountAutoTypeSettings(PwDatabase pd)
	{
		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		// The walk below skips the root group itself, whose sequence the
		// imported group inherits
		int n = string.IsNullOrWhiteSpace(pd.RootGroup.DefaultAutoTypeSequence) ? 0 : 1;
		pd.RootGroup.TraverseTree(TraversalMethod.PreOrder,
			// (Returning false would stop the whole walk, so the bin is skipped by hand)
			g => { if((pgBin == null || !g.IsContainedIn(pgBin) && g != pgBin) && !string.IsNullOrWhiteSpace(g.DefaultAutoTypeSequence)) ++n; return true; },
			e =>
			{
				if(pgBin != null && e.IsContainedIn(pgBin)) return true;
				n += e.AutoType.AssociationsCount;
				if(!string.IsNullOrWhiteSpace(e.AutoType.DefaultSequence)) ++n;
				return true;
			});
		return n;
	}

	/// <summary>Removes window rules and custom sequences from the group and
	/// everything in it (history included), so its entries type the usual
	/// login and only when chosen.</summary>
	public static void RemoveAutoTypeSettings(PwGroup pg)
	{
		static void Clear(PwEntry e)
		{
			e.AutoType.DefaultSequence = string.Empty;
			while(e.AutoType.AssociationsCount > 0) e.AutoType.RemoveAt(0);
		}
		pg.TraverseTree(TraversalMethod.PreOrder,
			g => { g.DefaultAutoTypeSequence = string.Empty; return true; },
			e =>
			{
				Clear(e);
				foreach(PwEntry h in e.History) Clear(h);
				return true;
			});
		pg.DefaultAutoTypeSequence = string.Empty;
	}

	/// <summary>Copies everything outside the other database's recycle bin
	/// into a new group under the root, with new IDs so nothing clashes.
	/// This database's own settings (name, recycle bin and so on) are left
	/// alone. Returns the new group and the number of entries.</summary>
	public static (PwGroup Group, int Entries) AddCopyOf(PwDatabase pd, PwDatabase pdOther, string strGroupName)
	{
		CheckDepth(pdOther.RootGroup);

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
			e => { hsUsed.Add(e.CustomIconUuid); foreach(PwEntry peOld in e.History) hsUsed.Add(peOld.CustomIconUuid); return true; });
		pd.RootGroup.AddGroup(pg, true);
		foreach(PwCustomIcon ci in pdOther.CustomIcons)
			if(hsUsed.Contains(ci.Uuid) && pd.GetCustomIconIndex(ci.Uuid) < 0) pd.CustomIcons.Add(ci);
		pg.Touch(true, false);
		return (pg, (int)pg.GetEntriesCount(true));
	}
}
