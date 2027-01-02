using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using KeePassLib;
using KeePassLib.Security;

// Several databases open at once (issue #29). All data here is made up.
internal static partial class Program
{
	/// <summary>Step 1 restructured the window around a list of databases.
	/// With one open, everything is as it was: one place in the list, the
	/// same sidebar, and changes go to that database.</summary>
	private static async Task OneDatabaseAsBefore()
	{
		string strPath = Create("one-db");
		DatabaseViewModel vm = OpenVm(strPath);
		vm.Database.RecycleBinEnabled = true;
		vm.Database.RootGroup.AddGroup(new PwGroup(true, true, "Email", PwIcon.Folder), true);
		vm.Reload();
		Check(vm.Slots.Count == 1 && vm.Slots[0].Vm == vm && !vm.IsMulti && vm.OpenDatabases.Single() == vm, "one place in the list");
		Check(vm.Nav.Select(n => n.Label).SequenceEqual(new[] { "All entries", "Groups", vm.Database.RootGroup.Name, "Email",
			"Needs attention", "Expiring soon", "Weak passwords", "Reused passwords" }), "sidebar: " + string.Join(", ", vm.Nav.Select(n => n.Label)));
		Check(vm.Nav.All(n => n.Kind != NavKind.Database && n.Slot == null), "no database sections");
		Check(vm.SearchHint == Lang.T("Search all entries (Ctrl+F)") && vm.Entries.All(e => !e.ShowDatabaseLabel), "no database labels");
		Check(vm.WindowTitle == "one-db.kdbx – Lockwren" && vm.SaveLabel == "Save", "title and save button");

		// Deleting a group can be undone, and every change marks this database
		PwGroup pg = vm.Database.RootGroup.Groups.Single(g => g.Name == "Email");
		vm.DeleteGroup(pg);
		vm.OfferUndo("Moved group");
		Check(vm.IsModified && vm.CanUndo && vm.WindowTitle.StartsWith('*'), "change recorded, undo offered");
		await vm.SaveAsync();
		Check(vm.Undo() && pg.ParentGroup == vm.Database.RootGroup && vm.IsModified, "undone and to be saved");
		await vm.SaveAsync();
		Check(!vm.IsModified && Titles(strPath).Contains("First"), "saved");
		vm.Close();

		// The window: the same unlock, lock and title as ever
		(MainWindow w, DatabaseViewModel vmW, _) = await OpenWindow(Create("one-db-window"));
		Check(vmW.Slots.Count == 1 && Host(w) is DatabaseView, "window shows the database");
		Check(await w.LockAsync() && Host(w) is UnlockView && !vmW.Database.IsOpen, "Lock closes it");
		await CloseWindow(w);
	}
	private const string TeamMaster = "made-up team master";

	/// <summary>A database with its own master password, as a team's would be.</summary>
	private static string CreateTeam(string strName, string strTitle = "Team login")
	{
		string strPath = Path.Combine(g_strDir, strName + ".kdbx");
		var pd = new PwDatabase();
		pd.New(KeePassLib.Serialization.IOConnectionInfo.FromPath(strPath), Key(TeamMaster));
		pd.KdfParameters = new KeePassLib.Cryptography.KeyDerivation.AesKdf().GetDefaultParameters();
		pd.KdfParameters.SetUInt64(KeePassLib.Cryptography.KeyDerivation.AesKdf.ParamRounds, 10);
		pd.Name = "Team – Acme";
		pd.RootGroup.Name = "Acme";
		pd.RootGroup.AddEntry(NewEntry(strTitle), true);
		pd.Save(null);
		pd.Close();
		return strPath;
	}

	private static async Task Until(Func<bool> f, string strWhat, int nMs = 8000)
	{
		for(int i = 0; i < nMs / 50 && !f(); ++i) await Task.Delay(50);
		Check(f(), strWhat);
	}

	/// <summary>The unlock form shown in place of the list, if any.</summary>
	private static UnlockView? AddForm(MainWindow w) => ((DatabaseView)Host(w)!).Form as UnlockView;

	private static HashSet<string> TeamTitles(string strPath)
	{
		var pd = new PwDatabase();
		pd.Open(KeePassLib.Serialization.IOConnectionInfo.FromPath(strPath), Key(TeamMaster), null);
		try { return pd.RootGroup.GetEntries(true).Select(pe => pe.Strings.ReadSafe(PwDefs.TitleField)).ToHashSet(); }
		finally { pd.Close(); }
	}

	/// <summary>Unticks "Open it with … from now on": opened beside, its password not saved.</summary>
	private static UnlockView Untick(UnlockView v)
	{
		Find<CheckBox>(v, "RememberCheck").IsChecked = false;
		return v;
	}

	private static Task Run(object o, string strMethod, params object?[] v) => (Task)Call(o, strMethod, v)!;

	private static string TextOf(Control c, string strName) => Find<TextBlock>(c, strName).Text ?? string.Empty;

	/// <summary>Step 2: a team database opened beside a personal one, from the
	/// Database menu, through the unlock form in place of the list; each has
	/// its own password and file; Lock all locks both; the next unlock shows
	/// the team's locked; it's unlocked from the sidebar, and closed.</summary>
	private static async Task OpenSecondDatabase()
	{
		string strPersonal = Create("personal"), strTeam = CreateTeam("team");
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPersonal);
		var s = (AppSettings)Field(w, "m_settings")!;
		s.AddRecent(Path.GetFullPath(strPersonal)); // As unlocking it from the lock screen does

		// Database > a recent file: a locked section at once, selected, and the form in place of the list
		await Run(w, "OpenAnotherAsync", strTeam);
		Check(vm.Slots.Count == 2 && vm.Slots[1].State == SlotState.Locked && vm.SelectedLockedSlot == vm.Slots[1], "locked section, selected");
		UnlockView v = AddForm(w) ?? throw new TestException("no form");
		Check(v.IsInPlace && TextOf(v, "Heading") == "Open another database" && (string?)Find<Button>(v, "PrimaryButton").Content == "Unlock and add" &&
			(string?)Find<Button>(v, "SwitchModeButton").Content == "Cancel" && !Find<Border>(v, "BrandPanel").IsVisible, "the form opening another database");
		Check(vm.Nav.Count(n => n.Kind == NavKind.Database) == 2 && vm.LockLabel == "Lock all" && vm.SearchHint == Lang.T("Search all databases (Ctrl+F)"),
			"two sections, Lock all, search all");

		// The personal password doesn't open the team's file; the team's does
		Untick(v); // Opened beside it only: "Open it with … from now on" is step 4's
		Unlock(v, Master);
		await Until(() => TextOf(v, "ErrorText").Length > 0, "wrong password not said");
		Check(!vm.Slots[1].IsOpen && TextOf(v, "ErrorText") == "The master password is wrong.", "opened with the wrong password");
		Unlock(v, TeamMaster);
		await Until(() => vm.Slots[1].IsOpen, "team didn't open");
		DatabaseViewModel vmTeam = vm.Slots[1].Vm!;
		Check(AddForm(w) == null && vm.SelectedNav?.Slot == vm.Slots[1], "form gone, team selected");
		Check(vm.StatusMessage == "Team – Acme is open. Search and Needs attention now cover every open database." && vm.ShowUndo, "message with Undo");
		Check(s.OpenBeside[Path.GetFullPath(strPersonal)].Single() == Path.GetFullPath(strTeam), "remembered beside personal");
		Check(s.LastDatabasePath == Path.GetFullPath(strPersonal) && s.RecentDatabases.Contains(Path.GetFullPath(strTeam)), "the next start still opens personal first");

		// Opening it again only selects it
		await Run(w, "OpenAnotherAsync", strTeam);
		Check(vm.Slots.Count == 2 && vm.StatusMessage == "Team – Acme is open already.", "opened twice");

		// Each keeps its own file: a change to the team's is saved there only
		vmTeam.Database.RootGroup.AddEntry(NewEntry("Shared Wi-Fi"), true);
		vm.Changed(vmTeam);
		Check(vmTeam.IsModified && !vm.IsModified && vm.WindowTitle.StartsWith('*') && vm.SaveLabel == "Saving…", "change marked on the team's");
		await Until(() => !vmTeam.IsModified, "auto-save didn't write the team's file");
		Check(TeamTitles(strTeam).Contains("Shared Wi-Fi") && !Titles(strPersonal).Contains("Shared Wi-Fi"), "saved to the right file");
		Check(vm.SaveLabel == "Saved" && !vm.WindowTitle.StartsWith('*'), "all saved");

		// Lock all locks both; the next unlock of personal shows the team's locked
		bool bLocked = await w.LockAsync();
		Check(bLocked && Host(w) is UnlockView && !vm.Database.IsOpen,
			$"Lock all: locked {bLocked}, showing {Host(w)?.GetType().Name}, personal open {vm.Database.IsOpen}");
		// A save just ending (letting go of its lock file) closes it as it finishes
		await Until(() => !vmTeam.Database.IsOpen, "Lock all left the team's open");
		Unlock((UnlockView)Host(w)!, Master);
		await Until(() => Host(w) is DatabaseView, "personal didn't unlock");
		vm = (DatabaseViewModel)Field(w, "m_vm")!;
		Check(vm.Slots.Count == 2 && vm.Slots[1].State == SlotState.Locked && vm.Nav.Any(n => n.Slot == vm.Slots[1] && n.Detail == "Locked"),
			"team shown locked after unlocking personal");
		Check(vm.Entries.All(e => e.Owner == vm), "nothing read from the locked one");

		// Clicking it shows the form for it; it opens there
		vm.SelectedNav = vm.Nav.First(n => n.Slot == vm.Slots[1]);
		v = AddForm(w) ?? throw new TestException("no form for the locked database");
		Check(TextOf(v, "Heading") == "Unlock team" && !Find<Avalonia.Controls.Shapes.Path>(v, "ChevronIcon").IsVisible, "the locked database's form: " + TextOf(v, "Heading") + " " + Find<Avalonia.Controls.Shapes.Path>(v, "ChevronIcon").IsVisible);
		vm.SelectedNav = vm.Nav[0];
		Check(AddForm(w) == null, "moving away doesn't leave the form");
		vm.SelectedNav = vm.Nav.First(n => n.Slot == vm.Slots[1]);
		Unlock(Untick(AddForm(w)!), TeamMaster);
		await Until(() => vm.Slots[1].IsOpen, "team didn't open from the sidebar");
		Check(vm.Entries.Count == 2 && vm.Entries.Select(e => e.DatabaseLabel).ToHashSet().SetEquals(new[] { "Team – Acme" }), "team's entries, labelled");

		// Closing it: saved first, then gone, and not put back next time
		vmTeam = vm.Slots[1].Vm!;
		vmTeam.AutoSave = false;
		vmTeam.Database.RootGroup.AddEntry(NewEntry("Late change"), true);
		vm.Changed(vmTeam);
		Task tClose = Run(w, "CloseOtherAsync", vm.Slots[1]);
		Window d = await Dialog(w);
		Check(d.Title == "Save changes?", "unsaved changes not asked about: " + d.Title);
		d.Close("Save");
		await tClose;
		Check(vm.Slots.Count == 1 && !vm.IsMulti && !vmTeam.Database.IsOpen && vm.StatusMessage == "Team – Acme is closed.", "closed");
		Check(TeamTitles(strTeam).Contains("Late change") && !s.OpenBeside.ContainsKey(Path.GetFullPath(strPersonal)), "saved, and forgotten");
		Check(vm.Nav.All(n => n.Kind != NavKind.Database) && vm.LockLabel == "Lock", "back to one database");

		// Cancel takes away the place made for it
		await Run(w, "OpenAnotherAsync", strTeam);
		Call(AddForm(w)!, "OnSwitchMode", null, new Avalonia.Interactivity.RoutedEventArgs());
		Check(vm.Slots.Count == 1 && AddForm(w) == null && vm.SelectedNav == vm.Nav[0], "cancel");

		// Undo in the message closes it again
		await Run(w, "OpenAnotherAsync", strTeam);
		Unlock(Untick(AddForm(w)!), TeamMaster);
		await Until(() => vm.Slots.Count == 2 && vm.Slots[1].IsOpen, "team didn't open");
		Check(vm.Undo(), "no undo");
		await Until(() => vm.Slots.Count == 1, "undo didn't close it");
		await CloseWindow(w);
	}

	/// <summary>New database from the Database menu: made and opened beside the first.</summary>
	private static async Task NewSecondDatabase()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("personal-new"));
		string strNew = Path.Combine(g_strDir, "made-beside.kdbx");
		Call(w, "ShowAddForm", null, true, false);
		UnlockView v = AddForm(w) ?? throw new TestException("no form");
		Check(TextOf(v, "Heading") == "Create another database" && (string?)Find<Button>(v, "PrimaryButton").Content == "Create and add", "create form");
		Call(v, "SelectDatabase", strNew);
		Find<TextBox>(v, "ConfirmBox").Text = TeamMaster;
		Unlock(v, TeamMaster);
		await Until(() => vm.Slots.Count == 2 && vm.Slots[1].IsOpen, "new database not added");
		Check(File.Exists(strNew) && vm.Slots[1].Name == "made-beside" && vm.SelectedNav?.Slot == vm.Slots[1], "created and selected");
		var pdCheck = new PwDatabase();
		pdCheck.Open(KeePassLib.Serialization.IOConnectionInfo.FromPath(strNew), Key(TeamMaster), null);
		pdCheck.Close();
		await CloseWindow(w);
	}
	/// <summary>Opens the team's database beside the window's first one, as the user would.</summary>
	private static async Task<DatabaseViewModel> OpenTeam(MainWindow w, DatabaseViewModel vm, string strTeam)
	{
		await Run(w, "OpenAnotherAsync", strTeam);
		Unlock(Untick(AddForm(w) ?? throw new TestException("no form")), TeamMaster);
		await Until(() => vm.Slots.Any(s => s.IsPath(strTeam) && s.IsOpen), "team didn't open");
		return vm.Slots.First(s => s.IsPath(strTeam)).Vm!;
	}

	/// <summary>Step 2, the harder cases: the team's file changed by a teammate
	/// is merged into the team's database, named; auto-lock with the team's
	/// changes unsaved keeps both open behind the lock screen.</summary>
	private static async Task SecondDatabaseConflictsAndLock()
	{
		string strPersonal = Create("personal-c"), strTeam = CreateTeam("team-c");
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPersonal);
		DatabaseViewModel vmTeam = await OpenTeam(w, vm, strTeam);

		// A teammate saves the shared file; then a change here finds it
		var pd = new PwDatabase();
		pd.Open(KeePassLib.Serialization.IOConnectionInfo.FromPath(strTeam), Key(TeamMaster), null);
		pd.RootGroup.AddEntry(NewEntry("From a teammate"), true);
		pd.Save(null);
		pd.Close();
		vmTeam.Database.RootGroup.AddEntry(NewEntry("From here"), true);
		vm.Changed(vmTeam);
		await Until(() => !vmTeam.IsModified, "not merged and saved");
		Check(w.OwnedWindows.Count == 0, "asked");
		Check(vm.StatusMessage == "Included 1 change made elsewhere in Team – Acme.", "status names the team's database: " + vm.StatusMessage);
		Check(TeamTitles(strTeam).IsSupersetOf(new[] { "From a teammate", "From here" }), "merged");
		Check(!Titles(strPersonal).Contains("From here") && !vm.IsModified, "personal untouched");

		// Auto-lock with the team's change not saved: both stay open behind the lock screen
		vmTeam.AutoSave = false;
		vmTeam.Database.RootGroup.AddEntry(NewEntry("Unsaved"), true);
		vm.Changed(vmTeam);
		await LockUnattended(w);
		Check(Host(w) is UnlockView && vm.Database.IsOpen && vmTeam.Database.IsOpen && vmTeam.IsModified, "covered, both kept");
		Unlock((UnlockView)Host(w)!, TeamMaster);
		Check(Host(w) is UnlockView, "the team's password resumes the window");
		Unlock((UnlockView)Host(w)!, Master);
		await Until(() => Host(w) is DatabaseView, "not resumed");
		Check(vm.Slots[1].Vm == vmTeam && vmTeam.IsModified, "the team's change is still there");
		await vmTeam.SaveAsync();

		// Saved: auto-lock now closes both
		await LockUnattended(w);
		await Until(() => !vmTeam.Database.IsOpen && !vm.Database.IsOpen, "auto-lock left a database open");
		Check(TeamTitles(strTeam).Contains("Unsaved"), "saved");
		await CloseWindow(w);
	}
	private static PwEntry WithPassword(PwEntry pe, string strPassword)
	{
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, strPassword));
		return pe;
	}

	/// <summary>Step 3: All entries, search and Needs attention cover every
	/// open database, a password used in both is reused, and the list and
	/// details say which database each entry is in.</summary>
	private static async Task ViewsAcrossDatabases()
	{
		string strPersonal = Create("personal-v"), strTeam = CreateTeam("team-v");
		var pd = Open(strPersonal);
		pd.RootGroup.AddEntry(WithPassword(NewEntry("Own bank"), "kept-only-here-4417-unique"), true);
		pd.RootGroup.Entries.First(e => e.Strings.ReadSafe(PwDefs.TitleField) == "First").Strings.Set(PwDefs.PasswordField,
			new ProtectedString(true, "used-at-work-too-9921"));
		pd.Save(null);
		pd.Close();
		pd = new PwDatabase();
		pd.Open(KeePassLib.Serialization.IOConnectionInfo.FromPath(strTeam), Key(TeamMaster), null);
		var peWork = WithPassword(NewEntry("Work portal"), "used-at-work-too-9921");
		pd.RootGroup.AddEntry(peWork, true);
		var peExp = WithPassword(NewEntry("Expiring contract"), "contract-6612-unique-pw");
		peExp.Expires = true;
		peExp.ExpiryTime = DateTime.UtcNow.AddDays(3);
		pd.RootGroup.AddEntry(peExp, true);
		pd.RootGroup.AddEntry(WithPassword(NewEntry("Weak team thing"), "abc"), true);
		pd.Save(null);
		pd.Close();

		(MainWindow w, DatabaseViewModel vm, EntryPanel details) = await OpenWindow(strPersonal);
		Check(vm.Entries.All(e => !e.ShowDatabaseLabel), "no labels with one database");
		int nReusedBefore = vm.Nav.First(n => n.Kind == NavKind.Reused).Count;
		await OpenTeam(w, vm, strTeam);

		// All entries: both databases, each labelled
		vm.SelectedNav = vm.Nav.First(n => n.Kind == NavKind.All);
		Check(vm.Entries.Any(e => e.Title == "Own bank" && e.DatabaseLabel == "personal-v") &&
			vm.Entries.Any(e => e.Title == "Work portal" && e.DatabaseLabel == "Team – Acme") && vm.Entries.All(e => e.ShowDatabaseLabel),
			"all entries from both, labelled");

		// Search finds the team's entry from anywhere
		vm.SelectedNav = vm.Nav.First(n => n.Slot == vm.Slots[0]);
		vm.SearchText = "portal";
		Check(vm.Entries.Count == 1 && vm.Entries[0].Title == "Work portal" && vm.Entries[0].Owner == vm.Slots[1].Vm, "search across databases");
		vm.SearchText = "Acme"; // The team's group name finds its entries
		Check(vm.Entries.Count == 4 && vm.Entries.All(e => e.Owner == vm.Slots[1].Vm), "search by the team's group");
		Check(vm.Entries[0].ToString().EndsWith(", Team – Acme"), "screen readers hear the database: " + vm.Entries[0]);
		vm.SearchText = string.Empty;

		// Needs attention counts both; a password used in both databases is reused
		NavItem Nav(NavKind k) => vm.Nav.First(n => n.Kind == k);
		vm.SelectedNav = Nav(NavKind.Reused);
		Check(vm.Entries.Any(e => e.Title == "First") && vm.Entries.Any(e => e.Title == "Work portal") &&
			!vm.Entries.Any(e => e.Title == "Own bank"), "reused between databases: " + string.Join(", ", vm.Entries.Select(e => e.Title)));
		vm.SelectedNav = Nav(NavKind.Expiring);
		Check(vm.Entries.Any(e => e.Title == "Expiring contract" && e.DatabaseLabel == "Team – Acme"), "expiring in the team's");
		vm.SelectedNav = Nav(NavKind.Weak);
		Check(vm.Entries.Any(e => e.Title == "Weak team thing"), "weak in the team's");

		// The details say which database and group
		vm.SelectedNav = Nav(NavKind.All);
		vm.SelectedEntry = vm.Entries.First(e => e.Title == "Work portal");
		await Task.Delay(100);
		Check(Find<TextBox>(details, "GroupText").Text == "Team – Acme › Acme", "details: " + Find<TextBox>(details, "GroupText").Text);
		vm.SelectedEntry = vm.Entries.First(e => e.Title == "Own bank");
		await Task.Delay(100);
		Check(Find<TextBox>(details, "GroupText").Text == "personal-v › personal-v", "details: " + Find<TextBox>(details, "GroupText").Text);

		// Closing the team's takes its entries, labels and reuse away again
		await Run(w, "CloseOtherAsync", vm.Slots[1]);
		Check(vm.Entries.All(e => e.Owner == vm && !e.ShowDatabaseLabel) && Nav(NavKind.Reused).Count == nReusedBefore, "back to one");
		await CloseWindow(w);
	}
	/// <summary>Step 6: an entry dragged from Personal into a team group moves
	/// there, file and all, with its history and icon, and Undo brings it back;
	/// Ctrl copies; the entry menu's Move to and Copy to list every database.</summary>
	private static async Task MoveBetweenDatabases()
	{
		string strPersonal = Create("personal-m"), strTeam = CreateTeam("team-m");
		EditDatabase(strTeam, TeamMaster, pd => pd.RootGroup.AddGroup(new PwGroup(true, true, "Clients", PwIcon.Folder), true));
		PwUuid uIcon = new PwUuid(true), uIconOld = new PwUuid(true);
		EditDatabase(strPersonal, Master, pd =>
		{
			pd.CustomIcons.Add(new PwCustomIcon(uIconOld, Png(8, 8, (_, _) => Avalonia.Media.Colors.Navy)));
			pd.CustomIcons.Add(new PwCustomIcon(uIcon, Convert.FromBase64String(
				"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")));
			PwEntry pe = NewEntry("Client portal");
			pe.CustomIconUuid = uIconOld;
			pd.RootGroup.AddEntry(pe, true);
			pe.CreateBackup(pd);
			pe.CustomIconUuid = uIcon;
			pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, "second version"));
		});
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPersonal);
		var view = (DatabaseView)Host(w)!;

		// One database: no entry menu, as before
		Check(!OpenEntryMenu(view, vm, "Client portal", out _), "an entry menu with one database");

		DatabaseViewModel vmTeam = await OpenTeam(w, vm, strTeam);
		vm.SelectedNav = vm.Nav.First(n => n.Kind == NavKind.All);
		EntryItem item = vm.Entries.First(e => e.Title == "Client portal");
		PwUuid uOld = item.Entry.Uuid;
		NavItem navClients = vm.Nav.First(n => n.Label == "Clients" && n.Owner == vmTeam);

		// Dragged onto the team's Clients group
		Call(view, "DropEntry", item, navClients, false);
		PwEntry? peMoved = vmTeam.Database.RootGroup.GetEntries(true).FirstOrDefault(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Client portal");
		Check(peMoved != null && peMoved.ParentGroup?.Name == "Clients" && !peMoved.Uuid.Equals(uOld), "moved, as a new entry there");
		Check(peMoved!.History.UCount == 1 && peMoved.Strings.ReadSafe(PwDefs.PasswordField) == "second version" &&
			vmTeam.Database.GetCustomIconIndex(uIcon) >= 0 && peMoved.CustomIconUuid.Equals(uIcon) &&
			vmTeam.Database.GetCustomIconIndex(uIconOld) >= 0 && peMoved.History.GetAt(0).CustomIconUuid.Equals(uIconOld), "history and icons went with it");
		Check(vm.Database.RootGroup.FindEntry(uOld, true) == null && vm.Database.DeletedObjects.Any(d => d.Uuid.Equals(uOld)),
			"gone from Personal, recorded as deleted");
		Check(vm.StatusMessage == "Moved “Client portal” to Clients in Team – Acme." && vm.ShowUndo, "said: " + vm.StatusMessage);
		Check(vm.SelectedEntry?.Entry == peMoved, "still selected, in its new place");
		await Until(() => !vm.IsModified && !vmTeam.IsModified, "not both saved");
		Check(TeamTitles(strTeam).Contains("Client portal") && !Titles(strPersonal).Contains("Client portal"), "both files saved");

		// Undo: back in Personal as it was
		Check(vm.Undo(), "no undo");
		Check(vm.Database.RootGroup.FindEntry(uOld, true) != null && !vm.Database.DeletedObjects.Any(d => d.Uuid.Equals(uOld)) &&
			!vmTeam.Database.RootGroup.GetEntries(true).Any(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Client portal"), "undone");
		await Until(() => !vm.IsModified && !vmTeam.IsModified, "undo not saved");
		Check(Titles(strPersonal).Contains("Client portal") && !TeamTitles(strTeam).Contains("Client portal"), "undo saved to both files");

		// Ctrl-drag onto the team's database row: a copy at its top level
		item = vm.Entries.First(e => e.Title == "Client portal");
		Call(view, "DropEntry", item, vm.Nav.First(n => n.Kind == NavKind.Database && n.Owner == vmTeam), true);
		Check(vmTeam.Database.RootGroup.Entries.Any(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Client portal") &&
			vm.Database.RootGroup.FindEntry(uOld, true) != null && vm.StatusMessage == "Copied “Client portal” to Team – Acme.", "copied: " + vm.StatusMessage);
		Check(vm.Undo() && !vmTeam.Database.RootGroup.GetEntries(true).Any(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Client portal"), "copy undone");

		// The entry menu
		Check(OpenEntryMenu(view, vm, "Client portal", out ContextMenu? menu), "no entry menu with two databases");
		MenuItem miMove = menu!.Items.OfType<MenuItem>().First(), miCopy = menu.Items.OfType<MenuItem>().Last();
		Check((string?)miMove.Header == "Move to" && (string?)miCopy.Header == "Copy to", "Move to, Copy to");
		var dbs = miMove.Items.OfType<MenuItem>().ToList();
		Check(dbs.Select(m => (string?)m.Header).SequenceEqual(new[] { "personal-m", "Team – Acme" }), "every database");
		var teamGroups = dbs[1].Items.OfType<MenuItem>().Select(m => ((string?)m.Header ?? "").Trim()).ToList();
		Check(teamGroups.SequenceEqual(new[] { "Acme (top level)", "Clients" }), "its groups: " + string.Join(", ", teamGroups));
		Check(!dbs[0].Items.OfType<MenuItem>().First().IsEnabled, "where it is now can't be chosen to move to");
		MenuItem miCopyClients = miCopy.Items.OfType<MenuItem>().Last().Items.OfType<MenuItem>().Last();
		menu.Close();
		miCopyClients.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
		Check(vmTeam.Database.RootGroup.GetEntries(true).Any(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Client portal" && e.ParentGroup?.Name == "Clients"),
			"Copy to › Team – Acme › Clients");
		await CloseWindow(w);
	}

	/// <summary>A database's groups fold away and come back, each database on
	/// its own: from the menu on its row in the sidebar, by its chevron, and
	/// with Left and Right.</summary>
	private static async Task HideAndShowGroups()
	{
		string strPersonal = Create("personal-h"), strTeam = CreateTeam("team-h");
		foreach((string strPath, string strMaster, string strGroup) in new[] { (strPersonal, Master, "Own group"), (strTeam, TeamMaster, "Team group") })
		{
			var pd = new PwDatabase();
			pd.Open(KeePassLib.Serialization.IOConnectionInfo.FromPath(strPath), Key(strMaster), null);
			pd.RootGroup.AddGroup(new PwGroup(true, true, strGroup, PwIcon.Folder), true);
			pd.Save(null);
			pd.Close();
		}
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPersonal);
		await OpenTeam(w, vm, strTeam);
		var view = (DatabaseView)Host(w)!;
		var list = Find<ListBox>(view, "NavList");
		DatabaseSlot slotOwn = vm.Slots[0], slotTeam = vm.Slots[1];
		bool Shown(string strGroup) => vm.Nav.Any(n => n.Kind == NavKind.Group && n.Group?.Name == strGroup);
		NavItem Row(DatabaseSlot slot) => vm.Nav.First(n => n.Kind == NavKind.Database && n.Slot == slot);

		// Right-clicks the database's row and clicks its hide-or-show item; says what the item was called
		async Task<string> ClickInMenu(DatabaseSlot slot)
		{
			ListBoxItem? lbi = null;
			await Until(() => (lbi = list.ContainerFromIndex(vm.Nav.ToList().IndexOf(Row(slot))) as ListBoxItem) != null, "no row for " + slot.Name);
			ContextMenu? menu = null;
			using IDisposable sub = MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((m, _) => menu = m);
			Call(view, "OnNavContextRequested", list, new Avalonia.Input.ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent, Source = lbi });
			MenuItem mi = menu?.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header is "Hide groups" or "Show groups")
				?? throw new TestException("no hide-or-show item in the menu of " + slot.Name);
			string strHeader = (string)mi.Header!;
			menu!.Close();
			mi.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
			return strHeader;
		}
		// Presses a key in the sidebar; says whether the sidebar took it
		bool Press(Avalonia.Input.Key key)
		{
			var e = new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = key };
			Call(view, "OnNavKeyDown", list, e);
			return e.Handled;
		}

		Check(slotOwn.IsExpanded && slotTeam.IsExpanded && Shown("Own group") && Shown("Team group"), "both databases' groups aren't shown at first");

		// The menu: Hide groups takes the team's groups out of the sidebar and leaves everything else
		string strItem = await ClickInMenu(slotTeam);
		Check(strItem == "Hide groups" && !slotTeam.IsExpanded && !Shown("Team group"), $"Hide groups: item \"{strItem}\", team's groups still shown {Shown("Team group")}");
		Check(slotOwn.IsExpanded && Shown("Own group") && !Row(slotTeam).IsExpanded && Row(slotOwn).IsExpanded, "hiding the team's groups touched the other database");
		vm.SelectedNav = vm.Nav.First(n => n.Kind == NavKind.All);
		Check(vm.Entries.Any(e => e.Title == "Team login"), "hiding its groups hid the team's entries from All entries");

		// The same item now shows them again
		strItem = await ClickInMenu(slotTeam);
		Check(strItem == "Show groups" && slotTeam.IsExpanded && Shown("Team group"), $"Show groups: item \"{strItem}\", team's groups shown {Shown("Team group")}");

		// The chevron, with one of its groups selected: the database is selected instead
		vm.SelectedNav = vm.Nav.First(n => n.Kind == NavKind.Group && n.Group?.Name == "Team group");
		Call(view, "ToggleSection", slotTeam);
		Check(!slotTeam.IsExpanded && !Shown("Team group") && vm.SelectedNav == Row(slotTeam),
			"folding away the selected group: selected is " + vm.SelectedNav);

		// Left and Right on the database's row, as in a tree: each only when there's something to do
		Check(!Press(Avalonia.Input.Key.Left) && !slotTeam.IsExpanded, "Left on a folded database did something");
		Check(Press(Avalonia.Input.Key.Right) && slotTeam.IsExpanded && Shown("Team group"), "Right didn't show the groups");
		Check(!Press(Avalonia.Input.Key.Right) && slotTeam.IsExpanded, "Right on an open database did something");
		Check(Press(Avalonia.Input.Key.Left) && !slotTeam.IsExpanded && !Shown("Team group"), "Left didn't hide the groups");

		// The first database folds the same way, on its own; on a group's row the keys are left alone
		vm.SelectedNav = Row(slotOwn);
		Check(Press(Avalonia.Input.Key.Left) && !slotOwn.IsExpanded && !Shown("Own group") && !slotTeam.IsExpanded, "the first database didn't fold");
		Check(Press(Avalonia.Input.Key.Right) && Shown("Own group") && !Shown("Team group"), "the first database didn't unfold on its own");
		vm.SelectedNav = vm.Nav.First(n => n.Kind == NavKind.Group && n.Group?.Name == "Own group");
		Check(!Press(Avalonia.Input.Key.Left) && slotOwn.IsExpanded, "Left on a group's row folded its database");
		await CloseWindow(w);
	}

	/// <summary>Opens the entry menu on an entry's row, as a right-click does.</summary>
	private static bool OpenEntryMenu(DatabaseView view, DatabaseViewModel vm, string strTitle, out ContextMenu? menu)
	{
		menu = null;
		ContextMenu? opened = null;
		var list = Find<ListBox>(view, "EntryList");
		int i = vm.Entries.ToList().FindIndex(e => e.Title == strTitle);
		if(i < 0 || list.ContainerFromIndex(i) is not ListBoxItem lbi) throw new TestException("no row for " + strTitle);
		using IDisposable sub = MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((m, _) => opened = m);
		var e = new Avalonia.Input.ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent, Source = lbi };
		Call(view, "OnEntryContextRequested", list, e);
		menu = opened;
		return e.Handled && menu != null;
	}
	/// <summary>The command bar refits when a second database makes its texts
	/// longer ("Lock all", "Search all databases"), in a narrow window and a
	/// language with long words.</summary>
	private static async Task CommandBarFitsSecondDatabase()
	{
		foreach(string strLang in new[] { "de", "el" }) await CommandBarFits(strLang);
	}

	private static async Task CommandBarFits(string strLang)
	{
		string strPersonal = Create("personal-fit-" + strLang), strTeam = CreateTeam("team-fit-" + strLang);
		Lang.Load(strLang);
		try
		{
			(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPersonal);
			w.Width = 960;
			await Task.Delay(300);
			var view = (DatabaseView)Host(w)!;
			await OpenTeam(w, vm, strTeam);
			await Task.Delay(300);
			var bar = Find<Grid>(view, "CommandBar");
			var buttons = Find<StackPanel>(view, "CommandButtons");
			var search = Find<TextBox>(view, "SearchBox");
			Point? pButtons = buttons.TranslatePoint(new Point(buttons.Bounds.Width, 0), bar);
			Point? pSearch = search.TranslatePoint(new Point(0, 0), bar);
			Point? pEnd = search.TranslatePoint(new Point(search.Bounds.Width, 0), bar);
			Check(vm.LockLabel == Lang.T("Lock all") && vm.LockLabel != "Lock all", "not translated: " + vm.LockLabel);
			var lockButton = buttons.GetVisualDescendants().OfType<Button>().First(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == vm.LockLabel));
			Check(Avalonia.Automation.AutomationProperties.GetName(lockButton) == vm.LockLabel, "Lock all has no name for screen readers");
			Check(pButtons != null && pSearch != null && pEnd != null && pButtons.Value.X <= pSearch.Value.X + 0.5 &&
				pEnd.Value.X <= bar.Bounds.Width + 0.5,
				$"{strLang}: doesn't fit: buttons end at {pButtons?.X:0}, search from {pSearch?.X:0} to {pEnd?.X:0}, bar {bar.Bounds.Width:0}");
			await CloseWindow(w);
		}
		finally { Lang.Load("en"); }
	}
}
