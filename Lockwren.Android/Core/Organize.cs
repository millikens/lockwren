using KeePassLib;
using KeePassLib.Interfaces;
using KeePassLib.Keys;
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
		if(pe.ParentGroup == pg) return;
		PwGroup? pgOld = pe.ParentGroup;
		pgOld?.Entries.Remove(pe);
		pg.AddEntry(pe, true, true);
		// Only a file that's in KeePass's newest format already has room for it
		if(pgOld != null && !IsBinOrInIt(pgOld)) m_from[pe.Uuid.ToHexString()] = pgOld.Uuid;
	}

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
		if(!CanMove(pg, pgTo)) return false;
		PwGroup pgOld = pg.ParentGroup;
		if(pgOld == pgTo) return true;
		int i = pgOld.Groups.IndexOf(pg);
		pgOld.Groups.Remove(pg);
		try { pgTo.AddGroup(pg, true, true); return true; }
		catch(Exception) { pgOld.Groups.Insert((uint)Math.Max(0, i), pg); return false; } // Too deep
	}

	/// <summary>Moves a group with all that's in it to the recycle bin, or deletes it for good.</summary>
	public void Delete(PwGroup pg)
	{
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
