using KeePassLib;
using KeePassLib.Interfaces;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>Moving and deleting, as the desktop app does it.</summary>
internal sealed partial class OpenVault
{
	public bool IsRecycled(PwEntry pe) => IsIn(pe, Bin(Database));

	/// <summary>What's in the recycle bin, by title.</summary>
	public List<PwEntry> Recycled() => Bin(Database)?.GetEntries(true).OrderBy(Title, StringComparer.CurrentCultureIgnoreCase).ToList() ?? new();

	private PwGroup EnsureBin()
	{
		if(Bin(Database) is PwGroup pg) return pg;
		pg = new PwGroup(true, true, T("Recycle Bin"), PwIcon.TrashBin) { EnableAutoType = false, EnableSearching = false, IsExpanded = false };
		Database.RootGroup.AddGroup(pg, true);
		Database.RecycleBinUuid = pg.Uuid;
		Database.RecycleBinChanged = DateTime.UtcNow;
		return pg;
	}

	/// <summary>True if deleting it can't be undone: there's no bin, or it's in it.</summary>
	public bool IsDeletePermanent(PwEntry pe) => !Database.RecycleBinEnabled || IsRecycled(pe);
	public bool IsDeletePermanent(PwGroup pg) => !Database.RecycleBinEnabled || (Bin(Database) is PwGroup pgBin && (pg == pgBin || pg.IsContainedIn(pgBin)));

	/// <summary>Moves an entry to the recycle bin, or deletes it for good.</summary>
	public void Delete(PwEntry pe)
	{
		m_undo = null;
		if(IsDeletePermanent(pe))
		{
			pe.ParentGroup?.Entries.Remove(pe);
			Database.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, DateTime.UtcNow));
			return;
		}
		Move(pe, EnsureBin());
		pe.Touch(false);
	}

	public void Move(PwEntry pe, PwGroup pg)
	{
		m_undo = null;
		if(pe.ParentGroup == pg) return;
		PwGroup? pgOld = pe.ParentGroup;
		int i = pgOld?.Entries.IndexOf(pe) ?? 0;
		pgOld?.Entries.Remove(pe);
		pg.AddEntry(pe, true, true);
		if(pgOld != null) m_undo = () => PutBack(pe, pgOld, i);
		// Only a file that's in KeePass's newest format already has room for it
		if(pgOld != null && !IsBinOrInIt(pgOld)) m_from[pe.Uuid.ToHexString()] = pgOld.Uuid;
	}

	// ---- Several at once ----------------------------------------------------

	private void Each(IEnumerable<PwEntry> l, Action<PwEntry> f)
	{
		var undo = new List<Func<bool>>();
		foreach(PwEntry pe in l.ToList()) { m_undo = null; f(pe); if(TakeUndo() is Func<bool> u) undo.Add(u); }
		undo.Reverse(); // So that each finds its place again
		m_undo = undo.Count == 0 ? null : () => { bool b = false; foreach(Func<bool> u in undo) b |= u(); return b; };
	}

	public void Move(IEnumerable<PwEntry> l, PwGroup pg) => Each(l, pe => Move(pe, pg));
	public void Delete(IEnumerable<PwEntry> l) => Each(l, Delete);
	public void Restore(IEnumerable<PwEntry> l) => Each(l, pe => Restore(pe));

	private bool IsBinOrInIt(PwGroup pg) => Bin(Database) is PwGroup pgBin && (pg == pgBin || pg.IsContainedIn(pgBin));

	/// <summary>Where entries were before they were moved, while the database is open.</summary>
	private readonly Dictionary<string, PwUuid> m_from = new();

	/// <summary>Takes an entry out of the recycle bin: to where it was, if that's known, or else the top.</summary>
	public PwGroup Restore(PwEntry pe)
	{
		PwUuid pu = m_from.TryGetValue(pe.Uuid.ToHexString(), out PwUuid? puFrom) ? puFrom : pe.PreviousParentGroup;
		PwGroup? pg = pu.IsZero ? null : Database.RootGroup.Uuid.Equals(pu) ? Database.RootGroup : Database.RootGroup.FindGroup(pu, true);
		if(pg == null || IsBinOrInIt(pg)) pg = Database.RootGroup;
		Move(pe, pg);
		return pg;
	}

	/// <summary>A copy beside it, with an ID and dates of its own.</summary>
	public PwEntry Duplicate(PwEntry pe)
	{
		PwEntry peNew = pe.Duplicate();
		peNew.History.Clear();
		Set(peNew, PwDefs.TitleField, T("{0} – copy", Title(pe)));
		// Two entries with the same passkey would be one too many
		foreach(string str in peNew.Strings.GetKeys().Where(Passkey.IsPasskeyField).ToList()) peNew.Strings.Remove(str);
		(pe.ParentGroup ?? Database.RootGroup).AddEntry(peNew, true, true);
		return peNew;
	}

	// ---- Groups ----------------------------------------------------------

	public PwGroup AddGroup(PwGroup pgParent, string strName)
	{
		var pg = new PwGroup(true, true, strName, PwIcon.Folder);
		pgParent.AddGroup(pg, true, true);
		return pg;
	}

	public void Rename(PwGroup pg, string strName)
	{
		if(pg.Name == strName) return;
		pg.Name = strName;
		pg.Touch(true, false);
	}

	public bool CanMove(PwGroup pg, PwGroup pgTo) => pg != Database.RootGroup && pg.ParentGroup != null && pg != Bin(Database) && pgTo != pg && !pgTo.IsContainedIn(pg);

	public bool Move(PwGroup pg, PwGroup pgTo)
	{
		m_undo = null;
		if(!CanMove(pg, pgTo)) return false;
		return pg.ParentGroup == pgTo || Put(pg, pgTo, -1);
	}

	/// <summary>Moves a group to a place among the others there (-1: the end),
	/// and notes how to take that back.</summary>
	private bool Put(PwGroup pg, PwGroup pgTo, int iTo)
	{
		PwGroup pgOld = pg.ParentGroup;
		int i = pgOld.Groups.IndexOf(pg);
		pgOld.Groups.Remove(pg);
		try { pgTo.AddGroup(pg, true, true); }
		catch(Exception) { pgOld.Groups.Insert((uint)Math.Max(0, i), pg); return false; } // Too deep
		Place(pgTo.Groups, pg, iTo);
		m_undo = () => IsHere(pg) && IsHere(pgOld) && CanMove(pg, pgOld) && Put(pg, pgOld, i);
		return true;
	}

	private static void Place<T>(KeePassLib.Collections.PwObjectList<T> l, T o, int i) where T : class, IDeepCloneable<T>
	{
		if(i < 0 || i + 1 >= l.UCount) return; // It's at the end already
		l.Remove(o);
		l.Insert((uint)i, o);
	}

	// ---- The order of the groups ------------------------------------------

	private int Beside(PwGroup pg, int nBy)
	{
		if(pg.ParentGroup is not PwGroup pgParent || !CanMove(pg, pgParent)) return -1;
		PwGroup? pgBin = Bin(Database); // Not shown among the others
		for(int i = pgParent.Groups.IndexOf(pg) + nBy; i >= 0 && i < pgParent.Groups.UCount; i += nBy)
			if(pgParent.Groups.GetAt((uint)i) != pgBin) return i;
		return -1;
	}

	/// <param name="nBy">-1 for up, 1 for down.</param>
	public bool CanMoveBy(PwGroup pg, int nBy) => Beside(pg, nBy) >= 0;
	public bool MoveBy(PwGroup pg, int nBy) => Beside(pg, nBy) is int i and >= 0 && Put(pg, pg.ParentGroup, i);

	public bool CanSort(PwGroup pg) => pg.Groups.Count(g => g != Bin(Database)) > 1;

	/// <summary>Sorts the groups right inside this one by name.</summary>
	public void Sort(PwGroup pg)
	{
		List<PwGroup> old = pg.Groups.ToList();
		pg.SortSubGroups(false);
		m_undo = () =>
		{
			// What was added since stays, at the end
			List<PwGroup> now = pg.Groups.ToList();
			pg.Groups.Clear();
			foreach(PwGroup g in old.Where(now.Contains).Concat(now.Where(g => !old.Contains(g)))) pg.Groups.Add(g);
			return true;
		};
	}

	// ---- Taking it back ----------------------------------------------------

	private Func<bool>? m_undo;

	/// <summary>Takes back the last move or deletion, or null if that can't be
	/// done. It gives false if the place is gone since.</summary>
	public Func<bool>? TakeUndo() { Func<bool>? f = m_undo; m_undo = null; return f; }

	private bool IsHere(PwGroup? pg) => pg != null && (pg == Database.RootGroup || Database.RootGroup.FindGroup(pg.Uuid, true) == pg);

	private bool PutBack(PwEntry pe, PwGroup pg, int i)
	{
		if(!IsHere(pg) || !IsHere(pe.ParentGroup) || pe.ParentGroup.Entries.IndexOf(pe) < 0) return false;
		Move(pe, pg);
		Place(pg.Entries, pe, i);
		return true;
	}

	/// <summary>Puts a copy into another database, with its history, attachments and icon.</summary>
	public PwEntry CopyTo(PwEntry pe, OpenVault to, PwGroup pg)
	{
		PwEntry peNew = pe.Duplicate();
		foreach(PwEntry p in peNew.History.Append(peNew))
			if(!p.CustomIconUuid.IsZero) p.CustomIconUuid = Database.GetCustomIconIndex(p.CustomIconUuid) is int i and >= 0 ? to.KeepIcon(Database.CustomIcons[i].ImageDataPng) : PwUuid.Zero;
		// What it refers to isn't there
		foreach(string strKey in peNew.Strings.GetKeys())
		{
			ProtectedString ps = peNew.Strings.GetSafe(strKey);
			string str = Secrets.Read(ps), strFull = FieldRefs.Resolve(pe, str);
			if(strFull != str) peNew.Strings.Set(strKey, Secrets.Protect(ps.IsProtected, strFull));
		}
		pg.AddEntry(peNew, true, true);
		to.m_undo = () =>
		{
			if(!to.IsHere(peNew.ParentGroup) || !peNew.ParentGroup.Entries.Remove(peNew)) return false;
			to.Database.DeletedObjects.Add(new PwDeletedObject(peNew.Uuid, DateTime.UtcNow)); // It may have been saved
			return true;
		};
		return peNew;
	}

	/// <summary>Moves a group with all that's in it to the recycle bin, or deletes it for good.</summary>
	public void Delete(PwGroup pg)
	{
		m_undo = null;
		if(pg == Database.RootGroup || pg.ParentGroup is not PwGroup pgParent) return;
		if(!IsDeletePermanent(pg)) { if(Move(pg, EnsureBin())) pg.Touch(false); return; }
		var l = new List<PwUuid>();
		pg.TraverseTree(TraversalMethod.PreOrder, g => { l.Add(g.Uuid); return true; }, e => { l.Add(e.Uuid); return true; });
		l.Add(pg.Uuid);
		pgParent.Groups.Remove(pg);
		foreach(PwUuid pu in l) Database.DeletedObjects.Add(new PwDeletedObject(pu, DateTime.UtcNow)); // So other copies drop it too
	}

	public void EmptyBin()
	{
		if(Bin(Database) is not PwGroup pg) return;
		foreach(PwGroup pgSub in pg.Groups.ToList()) Delete(pgSub);
		foreach(PwEntry pe in pg.Entries.ToList()) Delete(pe);
	}

	/// <summary>Keeps a picture in the database once, however many entries use it.</summary>
	public PwUuid KeepIcon(byte[] pbPng)
	{
		if(Database.GetCustomIconIndex(pbPng) is int i and >= 0) return Database.CustomIcons[i].Uuid;
		var pu = new PwUuid(true);
		Database.CustomIcons.Add(new PwCustomIcon(pu, pbPng)); // No name or date: the file would need its newest format
		Database.UINeedsIconUpdate = true;
		return pu;
	}

	// ---- Both have changed -------------------------------------------------

	/// <summary>What each side has that the other doesn't, as entry titles.</summary>
	public async Task<(List<string> Here, List<string> There)> CompareAsync()
	{
		string strTemp = CopyPath + ".compare";
		var pd = new PwDatabase();
		await m_lock.WaitAsync();
		try
		{
			await Task.Run(() =>
			{
				WriteWhole(strTemp, m_remote.Read());
				OpenOther(pd, strTemp);
				DatabaseImport.CheckDepth(pd.RootGroup);
			});
			List<string> here = new(), there = new();
			Dictionary<string, PwEntry> mine = ById(Database), theirs = ById(pd);
			string Name(PwEntry pe) => Title(pe) is { Length: > 0 } str ? str : T("(no name)");
			// The file keeps whole seconds
			long Time(PwEntry pe) => pe.LastModificationTime.Ticks / TimeSpan.TicksPerSecond;
			foreach((string strId, PwEntry pe) in mine)
			{
				if(!theirs.TryGetValue(strId, out PwEntry? peTheirs))
				{
					if(pd.DeletedObjects.FirstOrDefault(d => d.Uuid.Equals(pe.Uuid)) is not PwDeletedObject del || del.DeletionTime < pe.LastModificationTime) here.Add(Name(pe));
					else there.Add(T("{0} (deleted)", Name(pe)));
				}
				else if(Time(pe) > Time(peTheirs)) here.Add(Name(pe));
				else if(Time(pe) < Time(peTheirs)) there.Add(Name(peTheirs));
			}
			foreach((string strId, PwEntry pe) in theirs)
			{
				if(mine.ContainsKey(strId)) continue;
				if(Database.DeletedObjects.Any(d => d.Uuid.Equals(pe.Uuid) && d.DeletionTime >= pe.LastModificationTime)) here.Add(T("{0} (deleted)", Name(pe)));
				else there.Add(Name(pe));
			}
			return (here, there);
		}
		finally
		{
			if(pd.IsOpen) pd.Close();
			try { File.Delete(strTemp); } catch(IOException) { }
			m_lock.Release();
		}
	}

	private static Dictionary<string, PwEntry> ById(PwDatabase pd)
	{
		var d = new Dictionary<string, PwEntry>();
		foreach(PwEntry pe in pd.RootGroup.GetEntries(true)) d[pe.Uuid.ToHexString()] = pe;
		return d;
	}

	// ---- The master password --------------------------------------------------

	private CompositeKey? m_keyOld;

	/// <summary>Opens the user's file as it was changed elsewhere. After the
	/// key was changed here, that one still has the old key.</summary>
	private void OpenOther(PwDatabase pd, string strPath)
	{
		try { pd.Open(IOConnectionInfo.FromPath(strPath), Database.MasterKey, null); }
		catch(InvalidCompositeKeyException) when(m_keyOld != null) { pd.Open(IOConnectionInfo.FromPath(strPath), m_keyOld, null); }
	}

	/// <summary>Changes the key and saves. If that can't be saved here, the old one stays.</summary>
	public async Task ChangeKeyAsync(CompositeKey key)
	{
		CompositeKey keyOld = Database.MasterKey;
		DateTime dtOld = Database.MasterKeyChanged;
		bool bForce = Database.MasterKeyChangeForceOnce;
		Database.MasterKey = key;
		Database.MasterKeyChanged = DateTime.UtcNow;
		Database.MasterKeyChangeForceOnce = false;
		m_keyOld = keyOld;
		try { await SaveAsync(); }
		catch(Exception)
		{
			m_keyOld = null;
			Database.MasterKey = keyOld; Database.MasterKeyChanged = dtOld; Database.MasterKeyChangeForceOnce = bForce;
			throw;
		}
	}
}
