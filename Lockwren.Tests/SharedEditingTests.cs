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
}
