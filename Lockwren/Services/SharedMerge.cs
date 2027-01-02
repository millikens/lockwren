using KeePassLib;

namespace Lockwren.Services;

/// <summary>
/// Merges a copy of a database saved elsewhere into the open one, as
/// KeePass's Synchronize does: the newer version of each entry wins and the
/// other goes into its history; deletions are kept, so deleted entries don't
/// come back. Merging the same changes twice, or in either order, gives the
/// same result, so when every save merges first, everyone's copy converges.
/// On top of KeePassLib's merge, this makes sure no version of an entry is
/// dropped: see SeparateTies and KeepEveryVersion.
/// </summary>
public static class SharedMerge
{
	// Two versions of an entry are the same if these don't tell them apart
	private const PwCompareOptions Content = PwCompareOptions.NullEmptyEquivStd | PwCompareOptions.IgnoreParentGroup |
		PwCompareOptions.IgnoreTimes | PwCompareOptions.IgnoreHistory | PwCompareOptions.NormalizeNewLines;

	/// <summary>What a merge did: how many entries and groups it added,
	/// removed, changed or moved here; and whether the copy merged in lacks
	/// something this one has (so this one has to be saved for it).</summary>
	public readonly record struct Result(int Changes, bool OtherBehind);

	/// <summary>Merges pdOther into pd.</summary>
	public static Result Merge(PwDatabase pd, PwDatabase pdOther)
	{
		Dictionary<PwUuid, ItemVersion> dBefore = Versions(pd), dOther = Versions(pdOther);
		Dictionary<PwUuid, List<PwEntry>> dAll = EveryVersion(pd, pdOther);
		SeparateTies(pd, pdOther);
		pd.MergeIn(pdOther, PwMergeMethod.Synchronize);
		KeepEveryVersion(pd, dAll);
		Dictionary<PwUuid, ItemVersion> dAfter = Versions(pd);
		bool bBehind = dAfter.Count != dOther.Count || dAfter.Any(kv => !dOther.TryGetValue(kv.Key, out ItemVersion v) || v != kv.Value);
		return new Result(CountChanges(dBefore, dAfter), bBehind);
	}

	private static DateTime WholeSecond(DateTime dt) =>
		new DateTime(dt.Ticks - dt.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);

	private static Dictionary<PwUuid, PwEntry> ByUuid(PwDatabase pd)
	{
		var d = new Dictionary<PwUuid, PwEntry>();
		foreach(PwEntry pe in pd.RootGroup.GetEntries(true)) d[pe.Uuid] = pe;
		return d;
	}

	/// <summary>The merge keeps the newer of two versions of an entry. But
	/// the file keeps times in whole seconds: two different versions from the
	/// same second could be neither newer, and the one from the file would
	/// be dropped. So it is made a second newer; it wins here, and this one
	/// goes into its history.</summary>
	private static void SeparateTies(PwDatabase pd, PwDatabase pdOther)
	{
		Dictionary<PwUuid, PwEntry> dLocal = ByUuid(pd);
		foreach(PwEntry pe in pdOther.RootGroup.GetEntries(true))
		{
			if(!dLocal.TryGetValue(pe.Uuid, out PwEntry? peLocal)) continue;
			DateTime dtSecond = WholeSecond(pe.LastModificationTime);
			if(dtSecond != WholeSecond(peLocal.LastModificationTime) || peLocal.EqualsEntry(pe, Content, MemProtCmpMode.None)) continue;
			pe.LastModificationTime = dtSecond.AddSeconds(1);
		}
	}

	/// <summary>Every version of each entry that's in both and differs
	/// somewhere: each side's current one and its history.</summary>
	private static Dictionary<PwUuid, List<PwEntry>> EveryVersion(PwDatabase pd, PwDatabase pdOther)
	{
		Dictionary<PwUuid, PwEntry> dLocal = ByUuid(pd);
		var d = new Dictionary<PwUuid, List<PwEntry>>();
		foreach(PwEntry pe in pdOther.RootGroup.GetEntries(true))
		{
			if(!dLocal.TryGetValue(pe.Uuid, out PwEntry? peLocal) || SameHistory(pe, peLocal)) continue;
			var l = new List<PwEntry>();
			foreach(PwEntry p in new[] { peLocal, pe })
			{
				l.Add(p.CloneDeep());
				foreach(PwEntry h in p.History) l.Add(h.CloneDeep());
			}
			d[pe.Uuid] = l;
		}
		return d;
	}

	/// <summary>Quick check that two copies of an entry have had the same changes.</summary>
	private static bool SameHistory(PwEntry a, PwEntry b)
	{
		if(a.LastModificationTime != b.LastModificationTime || a.History.UCount != b.History.UCount) return false;
		for(uint u = 0; u < a.History.UCount; ++u)
			if(a.History.GetAt(u).LastModificationTime != b.History.GetAt(u).LastModificationTime) return false;
		return a.EqualsEntry(b, Content, MemProtCmpMode.None);
	}

	/// <summary>KeePassLib merges history by time: two versions from the same
	/// second (the file keeps no finer) take one place, and one is dropped,
	/// while one version at two times is kept twice, and the copies push
	/// real versions out of the history once it's full. So the history of
	/// each entry that was merged is made again: every version either side
	/// had, each once, at its own time, each at a second of its own.</summary>
	private static void KeepEveryVersion(PwDatabase pd, Dictionary<PwUuid, List<PwEntry>> dAll)
	{
		if(dAll.Count == 0) return;
		Dictionary<PwUuid, PwEntry> dNow = ByUuid(pd);
		foreach(KeyValuePair<PwUuid, List<PwEntry>> kv in dAll)
		{
			if(!dNow.TryGetValue(kv.Key, out PwEntry? pe)) continue; // Deleted
			var lKeep = new List<PwEntry>();
			foreach(PwEntry h in pe.History)
				if(!lKeep.Any(k => k.EqualsEntry(h, Content, MemProtCmpMode.None))) lKeep.Add(h);
			foreach(PwEntry v in kv.Value)
			{
				// Each side's current version is either what's current now or belongs in the history
				if(pe.EqualsEntry(v, Content, MemProtCmpMode.None) || lKeep.Any(k => k.EqualsEntry(v, Content, MemProtCmpMode.None))) continue;
				PwEntry peBack = v.CloneDeep();
				peBack.History.Clear();
				lKeep.Add(peBack);
			}

			// Oldest first, as KeePass keeps it; none sharing a second
			lKeep.Sort((a, b) => a.LastModificationTime.CompareTo(b.LastModificationTime));
			var seconds = new HashSet<DateTime>();
			pe.History.Clear();
			foreach(PwEntry h in lKeep)
			{
				DateTime dt = WholeSecond(h.LastModificationTime);
				if(seconds.Contains(dt))
				{
					while(seconds.Contains(dt)) dt = dt.AddSeconds(1);
					h.LastModificationTime = dt;
				}
				seconds.Add(dt);
				pe.History.Add(h);
			}
		}
	}

	private readonly record struct ItemVersion(DateTime Modified, DateTime Moved, PwUuid? Parent);

	/// <summary>When each entry and group was last changed and where it is, to
	/// the second, as the file keeps it.</summary>
	private static Dictionary<PwUuid, ItemVersion> Versions(PwDatabase pd)
	{
		var d = new Dictionary<PwUuid, ItemVersion>();
		pd.RootGroup.TraverseTree(TraversalMethod.PreOrder,
			pg => { d[pg.Uuid] = new ItemVersion(WholeSecond(pg.LastModificationTime), WholeSecond(pg.LocationChanged), pg.ParentGroup?.Uuid); return true; },
			pe => { d[pe.Uuid] = new ItemVersion(WholeSecond(pe.LastModificationTime), WholeSecond(pe.LocationChanged), pe.ParentGroup?.Uuid); return true; });
		return d;
	}

	/// <summary>Entries and groups that are new, gone, changed or moved.</summary>
	private static int CountChanges(Dictionary<PwUuid, ItemVersion> dBefore, Dictionary<PwUuid, ItemVersion> dAfter) =>
		dAfter.Count(kv => !dBefore.TryGetValue(kv.Key, out ItemVersion v) || v != kv.Value) +
		dBefore.Keys.Count(pu => !dAfter.ContainsKey(pu));
}
