using Android.Content;
using Android.Provider;
using Android.Views;
using Android.Widget;
using KeePassLib;
using KeePassLib.Keys;
using Lockwren.Services;
using static Android.Views.ViewGroup.LayoutParams;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

// Bringing entries in from other apps' files, and giving them out
public sealed partial class MainActivity
{
	private const int MaxCsv = 64 * 1024 * 1024; // As on the desktop

	private void TransferMenu(OpenVault v)
	{
		LinearLayout l = U.Column(2, U.Pad(U.Heading(T("Import or export"), 21), 12, 0, 12, 8));
		void Add(string strIcon, string str, Action f, string strNote) => l.AddView(U.Item(strIcon, str, () => { CloseSheet(); Leave(() => { if(Editing || m_whole != null) ShowMain(); f(); }); }, strNote: strNote), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		Add("download", T("Import passwords from a CSV file"), () => ImportCsv(v), T("From a browser or another password manager"));
		Add("database", T("Import another KeePass database"), () => ImportDatabase(v), T("Copies its entries, or merges another copy of this file"));
		Add("ext", T("Export to CSV"), () => ExportCsv(v), T("Not encrypted: only to move to another app"));
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}

	/// <summary>Shows what was brought in.</summary>
	private void AfterImport(OpenVault v, PwGroup pg) => SaveThen(v, () => ShowAll(Show.Group, pg));

	private void ImportCsv(OpenVault v) => Run(async () =>
	{
		if(await PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
		string strFile = PhoneFile.NameOf(this, uri);
		(List<string[]> rows, bool bNotUtf8) = await Task.Run(() => (OpenVault.ReadCsv(new PhoneFile(this, uri.ToString()!).Read(MaxCsv), out bool b), b));
		string strFormat = CsvTransfer.DescribeFormat(rows[0]), strGroup = OpenVault.ImportName(strFormat == "CSV" ? Path.GetFileNameWithoutExtension(strFile) : strFormat);
		if(await AskAsync(T("Import passwords?"),
			N(rows.Count - 1, "{1} looks like a {2} export with {0} entry. They'll go into a new group, “{3}”, so you can check them before moving them where you want.",
				"{1} looks like a {2} export with {0} entries. They'll go into a new group, “{3}”, so you can check them before moving them where you want.", strFile, strFormat, strGroup) +
			(bNotUtf8 ? "\n\n" + T("The file isn't in UTF-8, so it was read in the older text encoding this computer uses: check that accented and other special characters came through.") : ""),
			T("Import"), T("Cancel")) != 0 || !Session.IsOpen(v)) return;
		await v.BackUpAsync();
		if(!Session.IsOpen(v)) return;
		CsvImportResult r = CsvTransfer.Import(v.Database, rows, strGroup);
		rows.Clear();
		AfterImport(v, r.Group);
		if(await AskAsync(T("Delete the CSV file now"),
			N(r.Entries, "Imported {0} entry. {1} isn't encrypted: anyone who opens it can read every password in it.", "Imported {0} entries. {1} isn't encrypted: anyone who opens it can read every password in it.", strFile),
			T("Delete the file"), T("Keep it")) != 0) return;
		Say(await Task.Run(() => Remove(uri)) ? T("{0} is deleted. Your cloud app may still have it in its trash.", strFile) : T("The app that keeps {0} doesn’t let Lockwren delete it. Delete it there yourself.", strFile));
	});

	private bool Remove(Android.Net.Uri uri)
	{
		try { return DocumentsContract.DeleteDocument(ContentResolver!, uri); }
		catch(Exception) { return false; }
	}

	private void ImportDatabase(OpenVault v) => Run(async () =>
	{
		if(await PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
		string strFile = PhoneFile.NameOf(this, uri);
		if(v.Info.Uri == uri.ToString()) { await AskAsync(T("Couldn't import"), T("That's the database you have open."), T("OK")); return; }
		string strTemp = Path.Combine(CacheDir!.AbsolutePath, "import-" + Guid.NewGuid().ToString("N")); // Encrypted, like the file
		PwDatabase? other = null;
		try
		{
			await Task.Run(() => File.WriteAllBytes(strTemp, new PhoneFile(this, uri.ToString()!).Read()));
			if(!await Task.Run(() => KdfCost.Read(strTemp) is not KdfCost.Cost c || Allow(c))) return;
			if(!await AskKeyAsync(T("Open {0}", strFile), T("Enter the master password of the database to import, and its key file if it has one."), T("Open"), true, true, async key =>
			{
				try { other = await Task.Run(() => OpenVault.OpenOther(strTemp, key())); return null; }
				catch(InvalidCompositeKeyException) { return T("The master password or key file is wrong."); }
			}) || other == null || !Session.IsOpen(v)) return;

			if(DatabaseImport.IsSameDatabase(v.Database, other))
			{
				if(await AskAsync(T("Merge with this copy?"), T("{0} is another copy of this database. Merging keeps the newer version of each entry, with the older one in its history, and adds what's only in one of them.", strFile), T("Merge"), T("Cancel")) != 0 || !Session.IsOpen(v)) return;
				await v.BackUpAsync();
				if(!Session.IsOpen(v)) return;
				v.Database.MergeIn(other, PwMergeMethod.Synchronize);
				SaveThen(v, () => ShowAll(Show.All));
				Say(T("Merged {0}.", strFile));
				return;
			}
			string strGroup = OpenVault.ImportName(Path.GetFileNameWithoutExtension(strFile));
			if(await AskAsync(T("Import this database?"), N(other.RootGroup.GetEntriesCount(true), "Its entries ({0}, not counting its recycle bin) will be copied into a new group, “{1}”. {2} itself isn't changed.",
				"Its entries ({0}, not counting its recycle bin) will be copied into a new group, “{1}”. {2} itself isn't changed.", strGroup, strFile), T("Import"), T("Cancel")) != 0 || !Session.IsOpen(v)) return;
			bool bKeep = false;
			if(DatabaseImport.CountAutoTypeSettings(other) is int nRules and > 0)
			{
				int n = await AskAsync(T("Keep its auto-type rules?"), N(nRules, "{1} has an auto-type rule or sequence. They decide what auto-type types, and into which windows. Keep them only if you made this database yourself; left out, its entries type the usual username and password, and only when you choose.",
					"{1} has {0} auto-type rules and sequences. They decide what auto-type types, and into which windows. Keep them only if you made this database yourself; left out, its entries type the usual username and password, and only when you choose.", strFile),
					T("Leave them out"), T("Keep them"), T("Cancel"));
				if(n is not (0 or 1) || !Session.IsOpen(v)) return;
				bKeep = n == 1;
			}
			await v.BackUpAsync();
			if(!Session.IsOpen(v)) return;
			(PwGroup pg, int nAdded) = DatabaseImport.AddCopyOf(v.Database, other, strGroup);
			if(!bKeep) DatabaseImport.RemoveAutoTypeSettings(pg);
			AfterImport(v, pg);
			Say(N(nAdded, "Imported {0} entry.", "Imported {0} entries."));
		}
		finally
		{
			other?.Close();
			try { File.Delete(strTemp); } catch(IOException) { }
		}
	});

	private void ExportCsv(OpenVault v) => Run(async () =>
	{
		if(await AskAsync(T("Export without encryption?"),
			T("The CSV file will hold every password in this database as plain text. Anyone who gets the file, or a copy of it, can read them all. Delete the file as soon as you've used it.\n\nOnly the main fields and one-time codes go in: custom fields, attachments, passkeys and history are left out. To move everything, copy the database file itself.\n\nDon't open it in Excel or another spreadsheet: a password starting with = or + can run there as a formula."),
			T("Continue"), T("Cancel")) != 0 || !Session.IsOpen(v)) return;

		// Whoever holds an unlocked phone shouldn't be able to walk off with everything
		CompositeKey keyNow = v.Database.MasterKey;
		bool bPassword = MasterKeyChange.HasPassword(keyNow);
		if(bPassword)
		{
			if(!await AskKeyAsync(T("Confirm it's you"), T("Enter the master password to export."), T("Export"), true, false, null, async str => await MasterKeyChange.CheckCurrentPasswordAsync(keyNow, str) ? null : T("The master password is wrong."))) return;
		}
		else if(!await AskKeyAsync(T("Confirm it's you"), T("This database has no master password. Choose its key file to export."), T("Export"), false, true,
			async key => (await Task.Run(key)).EqualsValue(keyNow) ? null : T("That isn't this database's key file."))) return;
		if(!Session.IsOpen(v)) return;

		string strName = SafeFileName(Path.GetFileNameWithoutExtension(v.Info.Name) + " export.csv");
		if(await PickAsync(Intent.ActionCreateDocument, strName) is not Android.Net.Uri uri) return;
		if(!Session.IsOpen(v)) { await Task.Run(() => Remove(uri)); return; } // Locked meanwhile: nothing goes out
		(byte[] pb, int n) = v.WriteCsv();
		try { await WaitingAsync(() => Task.Run(() => new PhoneFile(this, uri.ToString()!).Write(pb)), T("Saving…")); }
		catch(Exception ex)
		{
			// Part of the passwords isn't left lying around
			bool bGone = await Task.Run(() => Remove(uri));
			await AskAsync(T("Couldn't export"), bGone ? T("{0} The unfinished file was deleted.", ex.Message) : T("{0} Part of the passwords may be in {1}: delete it.", ex.Message, PhoneFile.NameOf(this, uri)), T("OK"));
			return;
		}
		finally { Array.Clear(pb); }
		Say(N(n, "Exported {0} entry to {1}. Delete it when you're done.", "Exported {0} entries to {1}. Delete it when you're done.", PhoneFile.NameOf(this, uri)));
	});

	/// <summary>Asks for a master password, a key file or both, until they're
	/// right. False if the user gave up.</summary>
	/// <param name="fKey">Tries the key, which is slow to make, and gives what's wrong or null.</param>
	/// <param name="fPassword">Tries the password alone, in place of fKey.</param>
	private Task<bool> AskKeyAsync(string strTitle, string strText, string strButton, bool bPassword, bool bKeyFile, Func<Func<CompositeKey>, Task<string?>>? fKey, Func<string, Task<string?>>? fPassword = null, VaultInfo? used = null)
	{
		var tcs = new TaskCompletionSource<bool>();
		Ui.Input box = U.PasswordBox(T("Master password"));
		TextView error = U.Label("", 15, U.Warn), file = null!, button = null!;
		error.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
		VaultInfo f = used ?? new VaultInfo();
		bool bBusy = false;
		async void Try()
		{
			if(bBusy) return;
			string str = box.Text;
			if(str.Length == 0 && f.KeyUri == null) { error.Text = bPassword ? T("Enter the master password.") : T("Choose the key file."); return; }
			bBusy = true;
			error.Text = "";
			button.Text = T("Checking…");
			string? strWrong;
			try { strWrong = fPassword != null ? await fPassword(str) : await fKey!(() => Session.MakeKey(str, f)); }
			catch(Exception ex) { strWrong = ex.Message; }
			bBusy = false;
			if(strWrong == null && !tcs.Task.IsCompleted) { CloseSheet(); tcs.TrySetResult(true); return; }
			error.Text = strWrong ?? "";
			button.Text = strButton;
			box.Box.SelectAll();
		}
		button = U.Button(strButton, Ui.Kind.Primary, Try);
		box.Box.ImeOptions = (Android.Views.InputMethods.ImeAction)((int)Android.Views.InputMethods.ImeAction.Done | (int)Android.Views.InputMethods.ImeFlags.NoPersonalizedLearning);
		box.Box.EditorAction += (_, a) => { a.Handled = true; Try(); };
		LinearLayout l = U.Column(14, U.Heading(strTitle, 21), U.Label(strText, 15, U.Subtle));
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		if(bPassword) Add(box.View);
		if(bKeyFile) Add(file = U.Button(f.KeyName != null ? T("Key file: {0}", f.KeyName) : T("Choose key file"), bPassword ? Ui.Kind.Text : Ui.Kind.Plain, () => Run(async () =>
		{
			if(await PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
			f.KeyUri = uri.ToString();
			file.Text = T("Key file: {0}", f.KeyName = PhoneFile.NameOf(this, uri));
		}), null, 48));
		Add(error);
		Add(button);
		// Also when the sheet goes because Lockwren locked
		ShowSheet(U.Pad(l, 24, 10, 24, 0)).DismissEvent += (_, _) => tcs.TrySetResult(false);
		if(bPassword) U.ShowKeyboard(box.Box);
		return tcs.Task;
	}
}
