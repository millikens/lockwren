using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using KeePassLib;
using KeePassLib.Security;

// Several people editing one shared file (issue #28). All data here is made up.
internal static partial class Program
{
	private static async Task SharedEditingTests()
	{
		await Test("Shared file: saves merge what others saved, in every order, losing no edit", SharedSaveOrders);
		await Test("Shared file: edits in the same second and a wrong clock lose nothing", SharedTiesAndClocks);
		await Test("Shared file: three windows saving at the same moment lose nothing", SharedThreeWindows);
		await Test("Shared file: a save waits for a live lock, takes over one left by a crash, whatever the clocks say", SharedLocks);
		await Test("Shared file: KeePass saving at the same time, ignoring the lock, loses nothing once Lockwren saves", SharedWithKeePass);
	}

	/// <summary>The passwords an entry has had: now and in its history.</summary>
	private static HashSet<string> Passwords(PwEntry pe) =>
		pe.History.Select(h => h.Strings.ReadSafe(PwDefs.PasswordField)).Append(pe.Strings.ReadSafe(PwDefs.PasswordField)).ToHashSet();

	private static PwEntry Entry(PwDatabase pd, string strTitle) =>
		pd.RootGroup.GetEntries(true).FirstOrDefault(pe => pe.Strings.ReadSafe(PwDefs.TitleField) == strTitle)
		?? throw new TestException("no entry " + strTitle);

	/// <summary>Changes an entry's password as the editor does, keeping the
	/// version before in its history. dtWhen stands for the computer's clock.</summary>
	private static void EditPassword(DatabaseViewModel vm, string strTitle, string strPassword, DateTime? dtWhen = null)
	{
		PwEntry pe = Entry(vm.Database, strTitle);
		pe.CreateBackup(vm.Database);
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, strPassword));
		pe.Touch(true, false);
		if(dtWhen is DateTime dt) pe.LastModificationTime = dt;
		vm.IsModified = true;
	}

	/// <summary>Moves every time in the file an hour back, as if it was set
	/// up long before the changes a test makes.</summary>
	private static void Age(string strPath)
	{
		PwDatabase pd = Open(strPath);
		var t = TimeSpan.FromHours(1);
		pd.RootGroup.TraverseTree(TraversalMethod.PreOrder,
			pg => { pg.CreationTime -= t; pg.LastModificationTime -= t; pg.LocationChanged -= t; return true; },
			pe => { pe.CreationTime -= t; pe.LastModificationTime -= t; pe.LocationChanged -= t; return true; });
		pd.RootGroup.CreationTime -= t; pd.RootGroup.LastModificationTime -= t;
		pd.Save(null);
		pd.Close();
	}

	private static IEnumerable<int[]> Orders(int n) =>
		n == 1 ? new[] { new[] { 0 } } :
		Enumerable.Range(0, n).SelectMany(i => Orders(n - 1).Select(o => o.Select(j => j >= i ? j + 1 : j).Prepend(i).ToArray()));

	/// <summary>Three copies of Lockwren each add an entry and change the same
	/// one, one also deletes one; they save one after another, in each of the
	/// six orders. The file ends up with all of it, and every password the
	/// shared entry was given is in it or its history.</summary>
	private static async Task SharedSaveOrders()
	{
		foreach(int[] order in Orders(3))
		{
			string strPath = Create("orders-" + string.Join("", order));
			AddElsewhere(strPath, "Shared");
			Age(strPath);
			DatabaseViewModel[] vms = Enumerable.Range(0, 3).Select(_ => OpenVm(strPath)).ToArray();
			DateTime dt = DateTime.UtcNow;
			for(int i = 0; i < 3; ++i)
			{
				AddEntry(vms[i], "Added by " + i);
				EditPassword(vms[i], "Shared", "From " + i, dt.AddSeconds(i - 3));
			}
			vms[1].DeleteEntry(vms[1].Entries.First(e => e.Title == "First"));

			foreach(int i in order) await vms[i].SaveAsync();

			PwDatabase pd = Open(strPath);
			HashSet<string> titles = pd.RootGroup.GetEntries(true).Select(pe => pe.Strings.ReadSafe(PwDefs.TitleField)).ToHashSet();
			string strOrder = string.Join(", ", order);
			Check(titles.IsSupersetOf(new[] { "Added by 0", "Added by 1", "Added by 2", "Shared" }), "entries lost saving in order " + strOrder);
			Check(Entry(pd, "First").ParentGroup.Uuid.Equals(pd.RecycleBinUuid), "the deletion lost in order " + strOrder);
			PwEntry peShared = Entry(pd, "Shared");
			Check(Passwords(peShared).IsSupersetOf(new[] { "From 0", "From 1", "From 2" }), "an edit lost in order " + strOrder);
			Check(peShared.Strings.ReadSafe(PwDefs.PasswordField) == "From 2", "the newest edit isn't current in order " + strOrder);
			Check(vms.All(v => !v.IsModified && !v.IsConflict), "state in order " + strOrder);
			pd.Close();
			foreach(DatabaseViewModel v in vms) v.Close();
		}
	}

	/// <summary>Two people change the same entry within one second (the file
	/// keeps whole seconds), and a third, whose clock is an hour slow, changes
	/// it last. The slow clock's edit loses to the others, as its time says,
	/// but none of the three goes missing, on either computer.</summary>
	private static async Task SharedTiesAndClocks()
	{
		string strPath = Create("ties");
		AddElsewhere(strPath, "Shared");
		Age(strPath);
		DatabaseViewModel a = OpenVm(strPath), b = OpenVm(strPath), slow = OpenVm(strPath);
		DateTime dt = DateTime.UtcNow;
		dt = new DateTime(dt.Ticks - dt.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
		EditPassword(a, "Shared", "From A", dt.AddMilliseconds(100));
		EditPassword(b, "Shared", "From B", dt.AddMilliseconds(700));
		await a.SaveAsync();
		await b.SaveAsync();
		EditPassword(slow, "Shared", "From the slow clock", dt.AddHours(-1));
		await slow.SaveAsync();
		// A saves again: it takes in both of the others
		AddEntry(a, "Later");
		await a.SaveAsync();

		PwDatabase pd = Open(strPath);
		HashSet<string> pw = Passwords(Entry(pd, "Shared"));
		Check(pw.IsSupersetOf(new[] { "From A", "From B", "From the slow clock" }), "an edit lost: " + string.Join(", ", pw));
		Check(Entry(pd, "Shared").Strings.ReadSafe(PwDefs.PasswordField) != "From the slow clock", "the slow clock won");
		Check(Passwords(Entry(a.Database, "Shared")).SetEquals(pw), "A's copy differs from the file");
		pd.Close();
		foreach(DatabaseViewModel v in new[] { a, b, slow }) v.Close();
	}


	/// <summary>Adds an entry as KeePass and KeePassXC save: without looking
	/// at the lock or merging, writing a new file and swapping it in.</summary>
	private static void SaveLikeKeePass(string strPath, string strTitle)
	{
		PwDatabase pd = Open(strPath);
		try
		{
			pd.UseFileTransactions = true;
			pd.RootGroup.AddEntry(NewEntry(strTitle), true);
			pd.Save(null);
		}
		finally { pd.Close(); }
	}
	/// <summary>Writes a lock file as another computer would, in classic
	/// KeePass's format, with that computer's (wrong) time in it.</summary>
	private static void WriteLock(string strPath, TimeSpan tClock, int nBeat = 0) =>
		File.WriteAllText(SaveLock.PathFor(strPath), string.Join("\n", "KeePass Lock File", "someone-else-" + nBeat,
			(DateTime.UtcNow + tClock).ToString("yyyy-MM-ddTHH:mm:ssZ"), "", "", "") + "\n");

	/// <summary>Three windows on one file, each changing it, all saving at
	/// the same moment, three times over: everything ends up in the file and
	/// in every window, with no question asked and no lock left.</summary>
	private static async Task SharedThreeWindows()
	{
		string strPath = Create("three");
		AddElsewhere(strPath, "Shared");
		Age(strPath);
		var ws = new List<(MainWindow W, DatabaseViewModel Vm)>();
		for(int i = 0; i < 3; ++i) { (MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPath); ws.Add((w, vm)); }

		var lPasswords = new List<string>();
		for(int nRound = 0; nRound < 3; ++nRound)
		{
			for(int i = 0; i < 3; ++i)
			{
				AddEntry(ws[i].Vm, $"Window {i}, round {nRound}");
				string strPassword = $"From window {i} in round {nRound}";
				EditPassword(ws[i].Vm, "Shared", strPassword);
				lPasswords.Add(strPassword);
			}
			await Task.WhenAll(ws.Select(x => x.Vm.SaveAsync()));
		}
		// Each saves once more, and so has the others' last changes too
		foreach((_, DatabaseViewModel vm) in ws) { vm.IsModified = true; await vm.SaveAsync(); }

		PwDatabase pd = Open(strPath);
		var expected = Enumerable.Range(0, 3).SelectMany(r => Enumerable.Range(0, 3).Select(i => $"Window {i}, round {r}")).Append("Shared").ToHashSet();
		Check(expected.IsSubsetOf(pd.RootGroup.GetEntries(true).Select(pe => pe.Strings.ReadSafe(PwDefs.TitleField))), "an entry is missing from the file");
		Check(Passwords(Entry(pd, "Shared")).IsSupersetOf(lPasswords), "an edit is missing from the file: " + string.Join(" | ", Entry(pd, "Shared").History.Select(h => h.Strings.ReadSafe(PwDefs.PasswordField) + "@" + h.LastModificationTime.ToString("mm:ss"))) + " now " + Entry(pd, "Shared").Strings.ReadSafe(PwDefs.PasswordField));
		foreach((MainWindow w, DatabaseViewModel vm) in ws)
		{
			Check(expected.IsSubsetOf(vm.Database.RootGroup.GetEntries(true).Select(pe => pe.Strings.ReadSafe(PwDefs.TitleField))), "a window is missing an entry");
			Check(!vm.IsModified && !vm.IsConflict && w.OwnedWindows.Count == 0, "a window asked, or still has something to save");
		}
		Check(!File.Exists(SaveLock.PathFor(strPath)), "the lock was left behind");
		pd.Close();
		foreach((MainWindow w, _) in ws) await CloseWindow(w);
	}

	/// <summary>A save waits while another copy of Lockwren holds the lock,
	/// even one whose clock is an hour slow; a lock left by a crash, even
	/// one dated an hour ahead, is taken over after a few seconds.</summary>
	private static async Task SharedLocks()
	{
		string strPath = Create("locks");
		DatabaseViewModel vm = OpenVm(strPath);
		byte[] pbBefore = File.ReadAllBytes(strPath);

		// Another copy is saving, and keeps its lock alive
		var cts = new CancellationTokenSource();
		Task tHolder = Task.Run(async () =>
		{
			for(int n = 0; !cts.IsCancellationRequested; ++n)
			{
				WriteLock(strPath, TimeSpan.FromHours(-1), n);
				await Task.Delay(500);
			}
			File.Delete(SaveLock.PathFor(strPath));
		});
		await Task.Delay(200);
		AddEntry(vm, "Waited");
		Task tSave = vm.SaveAsync();
		await Task.Delay(TimeSpan.FromSeconds(7)); // Longer than an abandoned lock lasts
		Check(!tSave.IsCompleted && vm.IsSaving && pbBefore.AsSpan().SequenceEqual(File.ReadAllBytes(strPath)), "didn't wait for a live lock");
		cts.Cancel();
		await tHolder;
		await tSave;
		Check(Titles(strPath).Contains("Waited") && !File.Exists(SaveLock.PathFor(strPath)), "not saved once the lock was let go");

		// A crash left a lock, from a computer whose clock is an hour ahead
		WriteLock(strPath, TimeSpan.FromHours(1));
		File.WriteAllBytes(strPath + ".tmp", new byte[100]); // And half a save
		AddEntry(vm, "After the crash");
		var sw = System.Diagnostics.Stopwatch.StartNew();
		await vm.SaveAsync();
		Check(sw.Elapsed >= TimeSpan.FromSeconds(4), "didn't wait for the lock at all");
		Check(sw.Elapsed < TimeSpan.FromSeconds(30), "waited too long for an abandoned lock");
		Check(Titles(strPath).Contains("After the crash") && !File.Exists(SaveLock.PathFor(strPath)), "not saved after the crash");
		vm.Close();
	}

	/// <summary>KeePass and KeePassXC ignore the lock and don't merge: one
	/// saves again and again while Lockwren does. Lockwren's saves merge what
	/// it wrote, and once Lockwren saves last, the file has everything.</summary>
	private static async Task SharedWithKeePass()
	{
		string strPath = Create("keepass");
		DatabaseViewModel vm = OpenVm(strPath);
		Task tOther = Task.Run(() =>
		{
			for(int i = 0; i < 8; ++i)
			{
				// It reports a file that's in use, and is told to try again
				for(int nTry = 0; ; ++nTry)
				{
					try { SaveLikeKeePass(strPath, "From KeePass " + i); break; }
					catch(IOException) when(nTry < 50) { Thread.Sleep(30); }
				}
				Thread.Sleep(40);
			}
		});
		for(int i = 0; i < 8; ++i)
		{
			AddEntry(vm, "From Lockwren " + i);
			await vm.SaveAsync();
		}
		await tOther;
		AddEntry(vm, "Last");
		await vm.SaveAsync();
		HashSet<string> titles = Titles(strPath);
		Check(Enumerable.Range(0, 8).All(i => titles.Contains("From KeePass " + i) && titles.Contains("From Lockwren " + i)), "lost: " +
			string.Join(", ", Enumerable.Range(0, 8).SelectMany(i => new[] { "From KeePass " + i, "From Lockwren " + i }).Where(s => !titles.Contains(s))));
		Check(!vm.IsConflict, "conflict");
		vm.Close();
	}
}
