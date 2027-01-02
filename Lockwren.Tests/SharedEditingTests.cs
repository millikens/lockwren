using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using KeePassLib;
using KeePassLib.Security;
using KeePassLib.Serialization;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lockwren.Views;

// Several people editing one shared file (issue #28). All data here is made up.
internal static partial class Program
{
	private static async Task SharedEditingTests()
	{
		ConflictCopies.UseRecycleBin = false; // Made-up copies needn't go to the user's recycle bin
		await Test("Shared file: saves merge what others saved, in every order, losing no edit", SharedSaveOrders);
		await Test("Shared file: edits in the same second and a wrong clock lose nothing", SharedTiesAndClocks);
		await Test("Shared file: three windows saving at the same moment lose nothing", SharedThreeWindows);
		await Test("Shared file: a save waits for a live lock, takes over one left by a crash, whatever the clocks say", SharedLocks);
		await Test("Shared file: a lock that can't be read or removed is waited for, and the save gives up instead of hanging", SharedLockStuck);
		await Test("Shared file: KeePass saving at the same time, ignoring the lock, loses nothing once Lockwren saves", SharedWithKeePass);
		await Test("Shared file: what others save shows up by itself, watched or not, and waits for unsaved changes", SharedLiveChanges);
		await Test("Shared file: saving an entry someone else changed or deleted meanwhile asks first", SharedEditWarning);
		await Test("Shared file: every open database is watched", SharedLiveSecondDatabase);
		await Test("Shared file: a closed window stops looking at its file, even for a change reported late", SharedClosedWindowLate);
		await Test("Sync copies: the names each service gives them are recognised, and nothing else", SharedCopyNames);
		await Test("Sync copies: offered when found, merged and saved, then removed; others left alone", SharedCopies);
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
			pd.RootGroup.AddEntry(NewEntry(strTitle), true);
			// As KeePass saves: to "<file>.tmp", always that name, then in place of the file
			string strTemp = strPath + ".tmp";
			using(FileStream fs = File.Create(strTemp))
				new KdbxFile(pd).Save(fs, null, KdbxFormat.Default, null);
			File.Move(strTemp, strPath, true);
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

	/// <summary>A lock file that is there but can't be read, because another
	/// program has it open and doesn't share it, is waited for like a live
	/// one and never taken over, however long it stays the same: the save
	/// gives up after a while, says so, and writes nothing. On Windows the
	/// same goes for an abandoned lock that can't be removed. Neither wait
	/// keeps the processor busy.</summary>
	private static async Task SharedLockStuck()
	{
		string strPath = Create("lock-stuck");
		string strLock = SaveLock.PathFor(strPath);
		DatabaseViewModel vm = OpenVm(strPath);
		byte[] pbBefore = File.ReadAllBytes(strPath);
		TimeSpan tStale = SaveLock.StaleAfter, tGiveUp = SaveLock.GiveUpAfter;
		SaveLock.StaleAfter = TimeSpan.FromSeconds(0.5);
		SaveLock.GiveUpAfter = TimeSpan.FromSeconds(2.5);
		Task tSave = Task.CompletedTask;
		FileStream? fsHeld = null;

		async Task GivesUp(string strWhat)
		{
			var p = System.Diagnostics.Process.GetCurrentProcess();
			TimeSpan tUsed = p.TotalProcessorTime;
			var sw = System.Diagnostics.Stopwatch.StartNew();
			tSave = vm.SaveAsync();
			await Task.WhenAny(tSave, Task.Delay(TimeSpan.FromSeconds(20)));
			TimeSpan tWaited = sw.Elapsed;
			p.Refresh();
			tUsed = p.TotalProcessorTime - tUsed;
			Check(tSave.IsCompleted, $"still waiting for {strWhat} after {tWaited.TotalSeconds:0} s, with {tUsed.TotalSeconds:0.0} s of processor time used");
			string strSaid = tSave.Exception?.InnerException is IOException ex ? ex.Message : "nothing: " + tSave.Status;
			Check(strSaid == Path.GetFileName(strPath) + " is being saved somewhere else. Lockwren will try again in a moment.", $"with {strWhat}, the save said: {strSaid}");
			Check(tWaited >= TimeSpan.FromSeconds(2), "didn't wait for " + strWhat);
			Check(tUsed < tWaited / 2, $"kept the processor busy waiting for {strWhat}: {tUsed.TotalSeconds:0.0} s in {tWaited.TotalSeconds:0.0} s");
			Check(File.Exists(strLock) && pbBefore.AsSpan().SequenceEqual(File.ReadAllBytes(strPath)) && vm.IsModified && vm.SaveError == strSaid,
				$"took over {strWhat}, or wrote the file");
		}

		try
		{
			WriteLock(strPath, TimeSpan.Zero);
			AddEntry(vm, "Behind a lock");

			// There, but not to be read
			fsHeld = new FileStream(strLock, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
			bool bReadable = true;
			try { new FileStream(strLock, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete).Dispose(); }
			catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { bReadable = false; }
			if(bReadable) throw new SkipException("a file another program holds can still be read here");
			await GivesUp("a lock that can't be read");
			fsHeld.Dispose();

			// Readable and long the same, but not to be removed
			if(OperatingSystem.IsWindows())
			{
				fsHeld = new FileStream(strLock, FileMode.Open, FileAccess.Read, FileShare.Read);
				await GivesUp("an abandoned lock that can't be removed");
				fsHeld.Dispose();
			}

			// Let go of: it's abandoned like any other, and the save goes through
			fsHeld = null;
			tSave = vm.SaveAsync();
			await tSave;
			Check(Titles(strPath).Contains("Behind a lock") && !File.Exists(strLock) && !vm.IsModified && vm.SaveError == null, "not saved once the lock was let go");
		}
		finally
		{
			fsHeld?.Dispose();
			try { await Task.WhenAny(tSave, Task.Delay(TimeSpan.FromSeconds(10))); _ = tSave.Exception; } catch(Exception) { }
			SaveLock.StaleAfter = tStale;
			SaveLock.GiveUpAfter = tGiveUp;
			vm.Close();
		}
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
					catch(Exception ex) when(ex is IOException or UnauthorizedAccessException && nTry < 50) { Thread.Sleep(30); }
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

	/// <summary>Changes the password of an entry in the file, as another
	/// copy of Lockwren would, or deletes it for good.</summary>
	private static void ChangeElsewhere(string strPath, string strTitle, string? strPassword)
	{
		PwDatabase pd = Open(strPath);
		PwEntry pe = Entry(pd, strTitle);
		if(strPassword != null)
		{
			pe.CreateBackup(pd);
			pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, strPassword));
			pe.Touch(true, false);
		}
		else
		{
			pe.ParentGroup.Entries.Remove(pe);
			pd.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, DateTime.UtcNow));
		}
		pd.UseFileTransactions = true;
		pd.Save(null);
		pd.Close();
	}

	private static bool Has(DatabaseViewModel vm, string strTitle) =>
		vm.Database.RootGroup.GetEntries(true).Any(pe => pe.Strings.ReadSafe(PwDefs.TitleField) == strTitle);

	/// <summary>A window closed without closing its database (a confirmed
	/// close) lets go of its file. macOS reports changes late: one that
	/// arrives after the close, restarting the check, mustn't read the file
	/// (keeping others from writing it there) or merge into it what's open.</summary>
	private static async Task SharedClosedWindowLate()
	{
		string strPath = Create("closed");
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPath);
		SetField(w, "m_bCloseConfirmed", true);
		w.Close();
		await Settle();
		AddElsewhere(strPath, "After the close");
		byte[] pbAfter = File.ReadAllBytes(strPath);

		// What a change reported late did: the check, soon, and the check itself
		var t = (Avalonia.Threading.DispatcherTimer)Field(vm, "m_checkTimer")!;
		t.Interval = TimeSpan.FromMilliseconds(100);
		t.Start();
		await vm.CheckForChangesAsync();
		await Task.Delay(1500);
		Check(!Has(vm, "After the close") && !t.IsEnabled, "still looking at the file");
		Check(pbAfter.AsSpan().SequenceEqual(File.ReadAllBytes(strPath)), "the file was written");
	}

	/// <summary>What others save shows up here by itself when nothing here is
	/// unsaved, without saving anything; also when the folder can't be
	/// watched (a network drive), by checking every few seconds. With
	/// something unsaved here it waits for the save. A copy that wrote over
	/// this one's entries gets them back.</summary>
	private static async Task SharedLiveChanges()
	{
		string strPath = Create("live");
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPath);
		AddElsewhere(strPath, "From the phone");
		byte[] pbPhone = File.ReadAllBytes(strPath);
		await Until(() => Has(vm, "From the phone"), "not shown");
		Check(vm.StatusMessage == "Included 1 change made elsewhere." && !vm.IsModified, "status: " + vm.StatusMessage);
		await Task.Delay(1500);
		Check(pbPhone.AsSpan().SequenceEqual(File.ReadAllBytes(strPath)), "saved for nothing");

		// Not watched: found by the regular check
		TimeSpan tBefore = DatabaseViewModel.CheckInterval;
		DatabaseViewModel.CheckInterval = TimeSpan.FromSeconds(1);
		try
		{
			((FileSystemWatcher?)Field(vm, "m_watcher"))?.Dispose();
			AddElsewhere(strPath, "Found by checking");
			await Until(() => Has(vm, "Found by checking"), "not found without the watcher", 10000);
		}
		finally { DatabaseViewModel.CheckInterval = tBefore; }

		// Something unsaved here (saving by hand): it waits, and saving includes it
		vm.AutoSave = false;
		AddEntry(vm, "Unsaved here");
		AddElsewhere(strPath, "Saved meanwhile");
		await Until(() => vm.StatusMessage == "live.kdbx was changed elsewhere. Saving here includes those changes.", "not told: " + vm.StatusMessage);
		Check(!Has(vm, "Saved meanwhile"), "merged with changes unsaved");
		await vm.SaveAsync();
		Check(Titles(strPath).IsSupersetOf(new[] { "Unsaved here", "Saved meanwhile" }) && Has(vm, "Saved meanwhile"), "not merged by the save");
		vm.AutoSave = true;

		// Something that doesn't merge wrote over the file without this one's entry
		PwDatabase pd = Open(strPath);
		PwEntry peGone = Entry(pd, "Unsaved here");
		peGone.ParentGroup.Entries.Remove(peGone);
		pd.RootGroup.AddEntry(NewEntry("From KeePass"), true);
		pd.Save(null);
		pd.Close();
		await Until(() => Has(vm, "From KeePass"), "not merged");
		await Until(() => !vm.IsModified && Titles(strPath).IsSupersetOf(new[] { "Unsaved here", "From KeePass" }), "not saved back");
		await CloseWindow(w);
	}

	/// <summary>Editing an entry that someone else changes meanwhile: saving
	/// asks first. "Save mine" keeps theirs in the history, "Use theirs" ends
	/// the editing; one deleted elsewhere can be kept.</summary>
	private static async Task SharedEditWarning()
	{
		string strPath = Create("edit-warn");
		Age(strPath);
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);

		BeginEdit(w);
		ChangeElsewhere(strPath, "First", "Theirs-Made-Up-1");
		await Until(() => vm.StatusMessage == "Included 1 change made elsewhere.", "not merged while editing");
		Check(vm.IsEditing && p.IsEditing, "the editor closed");
		Find<TextBox>(p, "PasswordBox").Text = "Mine-Made-Up-1";
		p.Save();
		Window d = await Dialog(w);
		Check(d.Title == "Changed somewhere else", d.Title ?? string.Empty);
		d.Close("Save mine");
		await Until(() => !vm.IsEditing && !vm.IsModified, "not saved");
		PwEntry pe = Entry(Open(strPath), "First");
		Check(pe.Strings.ReadSafe(PwDefs.PasswordField) == "Mine-Made-Up-1" && Passwords(pe).Contains("Theirs-Made-Up-1"), "theirs not kept in the history");

		// Use theirs: editing ends, and theirs stays
		BeginEdit(w);
		ChangeElsewhere(strPath, "First", "Theirs-Made-Up-2");
		await Until(() => Entry(vm.Database, "First").Strings.ReadSafe(PwDefs.PasswordField) == "Theirs-Made-Up-2", "not merged while editing");
		Find<TextBox>(p, "PasswordBox").Text = "Mine-Made-Up-2";
		p.Save();
		d = await Dialog(w);
		d.Close("Use theirs");
		await Until(() => !vm.IsEditing, "still editing");
		Check(!vm.IsModified && Entry(Open(strPath), "First").Strings.ReadSafe(PwDefs.PasswordField) == "Theirs-Made-Up-2", "theirs not kept");

		// Deleted elsewhere while editing: kept if asked. (A deletion in the same
		// second as the last change loses to it, as the file keeps whole seconds.)
		await Task.Delay(1100);
		BeginEdit(w);
		ChangeElsewhere(strPath, "First", null);
		await Until(() => !Has(vm, "First"), "the deletion not merged while editing");
		Find<TextBox>(p, "PasswordBox").Text = "Mine-Made-Up-3";
		p.Save();
		d = await Dialog(w);
		Check(d.Title == "Deleted somewhere else", d.Title ?? string.Empty);
		d.Close("Save mine");
		await Until(() => !vm.IsEditing && !vm.IsModified, "not saved");
		await Task.Delay(500);
		Check(Titles(strPath).Contains("First") && Entry(Open(strPath), "First").Strings.ReadSafe(PwDefs.PasswordField) == "Mine-Made-Up-3", "not kept");
		await CloseWindow(w);
	}

	/// <summary>Every database open in a window is watched: a teammate's
	/// change shows up in the team's, named.</summary>
	private static async Task SharedLiveSecondDatabase()
	{
		string strPersonal = Create("personal-live"), strTeam = CreateTeam("team-live");
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPersonal);
		DatabaseViewModel vmTeam = await OpenTeam(w, vm, strTeam);
		var pd = new PwDatabase();
		pd.Open(IOConnectionInfo.FromPath(strTeam), Key(TeamMaster), null);
		pd.RootGroup.AddEntry(NewEntry("From a teammate"), true);
		pd.Save(null);
		pd.Close();
		await Until(() => Has(vmTeam, "From a teammate"), "not shown");
		Check(vm.StatusMessage == "Included 1 change made elsewhere in Team – Acme.", "status: " + vm.StatusMessage);
		Check(vm.Entries.Any(e => e.Title == "From a teammate"), "not in the list");
		Check(!vm.IsModified && !vmTeam.IsModified, "saved for nothing");
		await CloseWindow(w);
	}

	/// <summary>Conflict copies are recognised by the names each sync service
	/// gives them, and other files beside the database aren't.</summary>
	private static Task SharedCopyNames()
	{
		string[] vCopies =
		{
			"Passwords (conflicted copy).kdbx",                              // Dropbox
			"Passwords (Ana's conflicted copy 2026-12-01).kdbx",
			"Passwords (Ana's conflicted copy 2026-12-01 (1)).kdbx",
			"Passwords (conflicted copy 2026-12-01 101530).kdbx",            // Nextcloud
			"Passwords_conflict-20261201-101530.kdbx",                       // ownCloud
			"Passwords.sync-conflict-20261201-101530-ABCDEFG.kdbx",          // Syncthing
			"Passwords.sync-conflict-20261201-101530.kdbx",
			"Passwords-DESKTOP-7GH2K4L.kdbx",                                // OneDrive: a name Windows made up
			"Passwords-DESKTOP-7GH2K4L-2.kdbx",
			"Passwords-LAPTOP-5RK2M9QD.kdbx",
			"Passwords-WIN-8KQ2L1B7H3M.kdbx",
			"Passwords-ANAS-PC.kdbx",                                        // OneDrive: this computer's name
			"Passwords-Anas-PC.kdbx",
			"Passwords-ANAS-PC-2.kdbx",
			"Passwords (saved elsewhere).kdbx",                              // Lockwren
			"Passwords (saved elsewhere 2).kdbx",
			"Passwords.kdbx.1a2b3c4d.replaced"
		};
		string[] vOthers =
		{
			"Passwords.kdbx", "Passwords-old.kdbx", "Passwords-2024.kdbx", "Passwords backup.kdbx", "Passwords2.kdbx",
			"Other (conflicted copy).kdbx", "Passwords.kdbx.lock", "Passwords (conflicted copy).kdbx.tmp", "Passwords.kdbx.tmp",
			// Backups someone named, which look like a computer's name added
			"Passwords-BACKUP.kdbx", "Passwords-OLD.kdbx", "Passwords-WORK.kdbx", "Passwords-2026-Q4.kdbx", "Passwords-USB.kdbx",
			"Passwords-OLD-PC.kdbx", "Passwords-DESKTOP.kdbx", "Passwords-LAPTOP.kdbx", "Passwords-DESKTOP-ARCHIVE.kdbx",
			"Passwords-LAPTOP-PERSONAL.kdbx", "Passwords-BACKUP-2.kdbx", "Passwords-ANAS-PC-OLD.kdbx",
			// Another computer's name that someone chose: can't be told from those
			"Passwords-JANES-PC.kdbx", "Passwords-SURFACE-7.kdbx",
			// Not quite a name Windows makes up
			"Passwords-DESKTOP-7GH2K4.kdbx", "Passwords-DESKTOP-7GH2K4LM.kdbx", "Passwords-desktop-7gh2k4l.kdbx", "Passwords-LAPTOP-5RK2M9Q.kdbx"
		};
		string strComputer = ConflictCopies.ThisComputer;
		try
		{
			ConflictCopies.ThisComputer = "ANAS-PC";
			foreach(string s in vCopies) Check(ConflictCopies.IsCopyName("Passwords.kdbx", s), "not a copy: " + s);
			foreach(string s in vOthers) Check(!ConflictCopies.IsCopyName("Passwords.kdbx", s), "taken for a copy: " + s);
			Check(!ConflictCopies.IsCopyName("Team.kdbx", "Team-ACME.kdbx"), "taken for a copy: Team-ACME.kdbx");

			// This computer's own name doesn't count if it reads like a word
			foreach(string s in new[] { "WORK", "HOME", "BACKUP", "OLD" })
			{
				ConflictCopies.ThisComputer = s;
				Check(!ConflictCopies.IsCopyName("Passwords.kdbx", $"Passwords-{s}.kdbx"), $"on a computer named {s}, taken for a copy: Passwords-{s}.kdbx");
				Check(!ConflictCopies.IsCopyName("Passwords.kdbx", "Passwords-ANAS-PC.kdbx"), "another computer's name counted");
				Check(ConflictCopies.IsCopyName("Passwords.kdbx", "Passwords-DESKTOP-7GH2K4L.kdbx"), "not a copy any more: Passwords-DESKTOP-7GH2K4L.kdbx");
			}
		}
		finally { ConflictCopies.ThisComputer = strComputer; }
		return Task.CompletedTask;
	}

	/// <summary>Makes a copy of the database as a sync service would, with
	/// an entry of its own.</summary>
	private static string MakeCopy(string strPath, string strName, string strTitle)
	{
		string strCopy = Path.Combine(Path.GetDirectoryName(strPath)!, strName);
		File.Copy(strPath, strCopy);
		AddElsewhere(strCopy, strTitle);
		return strCopy;
	}

	/// <summary>Opening a database with copies from Dropbox, OneDrive and
	/// Syncthing beside it offers to merge them; merging saves everything in
	/// them and removes them. One with another master password, and another
	/// database named like a copy, are left alone, and the user is told.
	/// Backups of the database that its owner named, much as OneDrive names
	/// its copies, aren't asked about, merged or touched.</summary>
	private static async Task SharedCopies()
	{
		string strDir = Path.Combine(g_strDir, "sync");
		Directory.CreateDirectory(strDir);
		string strPath = Path.Combine(strDir, "Passwords.kdbx");
		File.Move(Create("sync-passwords"), strPath);

		// Backups: the same database with the same master password, each with
		// something the database no longer has. Nothing is asked about them
		string[] vBackups = new[] { "Passwords-BACKUP.kdbx", "Passwords-OLD.kdbx", "Passwords-WORK.kdbx", "Passwords-2026-Q4.kdbx" }
			.Select(s => MakeCopy(strPath, s, "Only in a backup")).ToArray();
		byte[][] vBackupBytes = vBackups.Select(File.ReadAllBytes).ToArray();
		bool BackupsUntouched() => vBackups.Select((s, i) => File.Exists(s) && File.ReadAllBytes(s).AsSpan().SequenceEqual(vBackupBytes[i])).All(b => b);
		Check(ConflictCopies.Find(strPath).Count == 0, "a backup was taken for a copy: " + string.Join(", ", ConflictCopies.Find(strPath).Select(Path.GetFileName)));
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPath);
		await Task.Delay(1500);
		Check(w.OwnedWindows.Count == 0, "asked about a backup");
		await CloseWindow(w);

		string[] vGood =
		{
			MakeCopy(strPath, "Passwords (Ana's conflicted copy 2026-12-01).kdbx", "From Dropbox"),
			MakeCopy(strPath, "Passwords-DESKTOP-7GH2K4L.kdbx", "From OneDrive"),
			MakeCopy(strPath, "Passwords.sync-conflict-20261201-101530-ABCDEFG.kdbx", "From Syncthing")
		};
		string strOtherKey = MakeCopy(strPath, "Passwords_conflict-20261201-101530.kdbx", "Other key");
		PwDatabase pd = Open(strOtherKey);
		pd.MasterKey = Key("Someone-Else-Made-Up-1");
		pd.Save(null);
		pd.Close();
		string strNotACopy = Path.Combine(strDir, "Passwords (conflicted copy).kdbx");
		File.Move(Create("sync-another"), strNotACopy);
		File.WriteAllText(Path.Combine(strDir, "Passwords-older.kdbx"), "not a copy");

		// Not now: nothing changes, and it isn't asked again while open
		(w, vm, _) = await OpenWindow(strPath);
		Window d = await Dialog(w);
		Check(d.Title == "Copies made by a sync service", d.Title ?? string.Empty);
		string strText = string.Join("\n", d.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
		Check(vGood.All(s => strText.Contains(Path.GetFileName(s))) && !strText.Contains("Passwords-older.kdbx"), "the copies aren't listed: " + strText);
		Check(!vBackups.Any(s => strText.Contains(Path.GetFileName(s))), "a backup is listed as a copy: " + strText);
		d.Close("Not now");
		await Task.Delay(1500);
		Check(w.OwnedWindows.Count == 0 && vGood.All(File.Exists) && !vm.IsModified, "changed something");
		await CloseWindow(w);

		// Merge
		(w, vm, _) = await OpenWindow(strPath);
		d = await Dialog(w);
		d.Close("Merge");
		d = await Dialog(w);
		Check(d.Title == "Some copies weren't merged", d.Title ?? string.Empty);
		strText = string.Join("\n", d.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
		Check(strText.Contains("Passwords_conflict-20261201-101530.kdbx: It has a different master password or key file.") &&
			strText.Contains("Passwords (conflicted copy).kdbx: It's a different database."), "not told why: " + strText);
		d.Close(null);
		Check(Titles(strPath).IsSupersetOf(new[] { "First", "From Dropbox", "From OneDrive", "From Syncthing" }), "not saved");
		Check(!Titles(strPath).Contains("Other key"), "merged the wrong one");
		Check(vGood.All(s => !File.Exists(s)), "a merged copy is still there");
		Check(File.Exists(strOtherKey) && File.Exists(strNotACopy) && File.Exists(Path.Combine(strDir, "Passwords-older.kdbx")), "removed one it couldn't merge");
		Check(vm.StatusMessage == "Merged 3 copies made by a sync service, and removed them.", "status: " + vm.StatusMessage);
		Check(BackupsUntouched(), "changed or removed a backup");
		Check(!Titles(strPath).Contains("Only in a backup") && !Has(vm, "Only in a backup"), "merged a backup");

		// One made while it's open is found too
		string strLater = MakeCopy(strPath, "Passwords (conflicted copy 2026-12-02 090000).kdbx", "From Nextcloud");
		d = await Dialog(w);
		d.Close("Merge");
		await Until(() => !File.Exists(strLater), "not merged");
		Check(Titles(strPath).Contains("From Nextcloud") && Has(vm, "From Nextcloud"), "not saved");
		// The copy is gone a moment before the window is done with it, and
		// closing a window that's still busy asks instead
		await Until(() => vm.StatusMessage == "Merged 1 copy made by a sync service, and removed it." && (int)Field(w, "m_nBusy")! == 0, "still busy");
		await CloseWindow(w);
	}
}
