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

	/// <summary>Merges pdOther into pd. Returns how many entries and groups
	/// that added, removed, changed or moved in pd.</summary>
	public static int Merge(PwDatabase pd, PwDatabase pdOther)
	{
		Dictionary<PwUuid, ItemVersion> dBefore = Versions(pd);
		Dictionary<PwUuid, List<PwEntry>> dAll = EveryVersion(pd, pdOther);
		SeparateTies(pd, pdOther);
		pd.MergeIn(pdOther, PwMergeMethod.Synchronize);
		KeepEveryVersion(pd, dAll);
		return CountChanges(dBefore, Versions(pd));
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

	/// <summary>KeePassLib merges history by time, and two versions from the
	/// same second (the file keeps no finer) take one place: one of them is
	/// dropped. Each version that went missing so is put back in the
	/// history, at a second of its own, so that it can't collide again.</summary>
	private static void KeepEveryVersion(PwDatabase pd, Dictionary<PwUuid, List<PwEntry>> dAll)
	{
		if(dAll.Count == 0) return;
		Dictionary<PwUuid, PwEntry> dNow = ByUuid(pd);
		foreach(KeyValuePair<PwUuid, List<PwEntry>> kv in dAll)
		{
			if(!dNow.TryGetValue(kv.Key, out PwEntry? pe)) continue; // Deleted
			var lHave = new List<PwEntry> { pe };
			foreach(PwEntry h in pe.History) lHave.Add(h);
			foreach(PwEntry v in kv.Value)
			{
				if(lHave.Any(p => p.EqualsEntry(v, Content, MemProtCmpMode.None))) continue;
				var seconds = new HashSet<DateTime>(lHave.Select(p => WholeSecond(p.LastModificationTime)));
				DateTime dt = WholeSecond(v.LastModificationTime);
				DateTime dtNewest = WholeSecond(pe.LastModificationTime).AddSeconds(-1);
				if(dt > dtNewest) dt = dtNewest; // History is older than what's current
				while(seconds.Contains(dt)) dt = dt.AddSeconds(-1);

				PwEntry peBack = v.CloneDeep();
				peBack.History.Clear();
				peBack.LastModificationTime = dt;
				uint i = 0;
				while(i < pe.History.UCount && pe.History.GetAt(i).LastModificationTime < dt) ++i;
				pe.History.Insert(i, peBack);
				lHave.Add(peBack);
			}
		}
	}

	private readonly record struct ItemVersion(DateTime Modified, DateTime Moved, PwUuid? Parent);

	/// <summary>When each entry and group was last changed and where it is.</summary>
	private static Dictionary<PwUuid, ItemVersion> Versions(PwDatabase pd)
	{
		var d = new Dictionary<PwUuid, ItemVersion>();
		pd.RootGroup.TraverseTree(TraversalMethod.PreOrder,
			pg => { d[pg.Uuid] = new ItemVersion(pg.LastModificationTime, pg.LocationChanged, pg.ParentGroup?.Uuid); return true; },
			pe => { d[pe.Uuid] = new ItemVersion(pe.LastModificationTime, pe.LocationChanged, pe.ParentGroup?.Uuid); return true; });
		return d;
	}

	/// <summary>Entries and groups that are new, gone, changed or moved.</summary>
	private static int CountChanges(Dictionary<PwUuid, ItemVersion> dBefore, Dictionary<PwUuid, ItemVersion> dAfter) =>
		dAfter.Count(kv => !dBefore.TryGetValue(kv.Key, out ItemVersion v) || v != kv.Value) +
		dBefore.Keys.Count(pu => !dAfter.ContainsKey(pu));
}
