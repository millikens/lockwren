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
		Check(vm.SearchHint == "Search all entries (Ctrl+F)" && vm.Entries.All(e => !e.ShowDatabaseLabel), "no database labels");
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
}
