using System.Security.Cryptography;
using System.Text;
using Avalonia.Platform.Storage;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using static Lockwren.Services.Lang;

namespace Lockwren;

/// <summary>Import and export, from the Database menu.</summary>
public partial class MainWindow
{
	private const long MaxCsvBytes = 64L * 1024 * 1024;

	// Made when used, so the names are in the language in use
	private static FilePickerFileType CsvFileType => new FilePickerFileType(T("CSV file")) { Patterns = new[] { "*.csv" } };
	private static FilePickerFileType KdbxFileType => new FilePickerFileType(T("KeePass database")) { Patterns = new[] { "*.kdbx" } };

	/// <summary>The open database, if nothing else is going on.</summary>
	private DatabaseViewModel? ReadyForTransfer() =>
		m_vm is { IsEditing: false } vm && m_cover == null && m_nBusy == 0 ? vm.CurrentDatabase : null;

	private static string ImportGroupName(string strFrom) => T("Imported from {0} {1}", strFrom, ShortDate(DateTime.Now));

	// ---- CSV import ----------------------------------------------------

	private async Task ImportCsvAsync()
	{
		if(ReadyForTransfer() is not DatabaseViewModel vm) return;
		IReadOnlyList<IStorageFile> l = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = T("Import passwords from a CSV file"),
			AllowMultiple = false,
			FileTypeFilter = new[] { CsvFileType, AllFiles }
		});
		if(l.Count == 0 || !IsOpen(vm) || m_cover != null) return; // Locked meanwhile
		IStorageFile f = l[0];

		List<string[]> lRows;
		bool bNotUtf8 = false;
		try
		{
			if((await f.GetBasicPropertiesAsync()).Size > MaxCsvBytes)
			{
				await Dialogs.ShowErrorAsync(this, T("Couldn't import"), T("{0} is too large to be a password export.", f.Name));
				return;
			}
			byte[] pb;
			await using(Stream s = await f.OpenReadAsync())
			using(var ms = new MemoryStream())
			{
				await s.CopyToAsync(ms);
				pb = ms.ToArray();
				CryptographicOperations.ZeroMemory(ms.GetBuffer());
			}
			try { lRows = CsvTransfer.Parse(CsvTransfer.Decode(pb, out bNotUtf8)); }
			finally { CryptographicOperations.ZeroMemory(pb); }
		}
		catch(Exception ex) { await Dialogs.ShowErrorAsync(this, T("Couldn't import"), ex.Message); return; }

		if(CsvTransfer.Check(lRows) is string strProblem)
		{
			await Dialogs.ShowErrorAsync(this, T("Couldn't import"), strProblem);
			return;
		}

		string strFormat = CsvTransfer.DescribeFormat(lRows[0]);
		string strGroup = ImportGroupName(strFormat == "CSV" ? Path.GetFileNameWithoutExtension(f.Name) : strFormat);
		int n = lRows.Count - 1;
		string strImport = T("Import");
		string? strChoice = await Dialogs.AskAsync(this, T("Import passwords?"),
			N(n, "{1} looks like a {2} export with {0} entry. They'll go into a new group, “{3}”, so you can check them before moving them where you want.",
				"{1} looks like a {2} export with {0} entries. They'll go into a new group, “{3}”, so you can check them before moving them where you want.",
				f.Name, strFormat, strGroup) +
			(bNotUtf8 ? "\n\n" + T("The file isn't in UTF-8, so it was read in the older text encoding this computer uses: check that accented and other special characters came through.") : ""),
			strImport, T("Cancel"));
		if(strChoice != strImport || !IsOpen(vm) || vm.IsEditing) return;

		CsvImportResult r = CsvTransfer.Import(vm.Database, lRows, strGroup);
		lRows.Clear();
		AfterImport(vm, r.Group);
		await Dialogs.AskAsync(this, T("Delete the CSV file now"),
			N(r.Entries, "Imported {0} entry. {1} isn't encrypted: anyone who opens it can read every password in it. Delete it, and empty the Recycle Bin or Trash afterwards.",
				"Imported {0} entries. {1} isn't encrypted: anyone who opens it can read every password in it. Delete it, and empty the Recycle Bin or Trash afterwards.",
				f.Name),
			T("OK"));
	}

	private static void AfterImport(DatabaseViewModel vm, PwGroup pg)
	{
		vm.IsModified = true;
		vm.Reload();
		vm.SelectGroup(pg);
	}

	// ---- Merging another database ----------------------------------------

	private async Task ImportDatabaseAsync()
	{
		if(ReadyForTransfer() is not DatabaseViewModel vm) return;
		IReadOnlyList<IStorageFile> l = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = T("Import another KeePass database"),
			AllowMultiple = false,
			FileTypeFilter = new[] { KdbxFileType, AllFiles }
		});
		string? strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
		if(strPath == null || !IsOpen(vm) || m_cover != null) return;
		if(string.Equals(Path.GetFullPath(strPath), Path.GetFullPath(vm.FilePath), StringComparison.OrdinalIgnoreCase))
		{
			await Dialogs.ShowErrorAsync(this, T("Couldn't import"), T("That's the database you have open."));
			return;
		}
		if(!await AcceptKdfCostAsync(strPath, vm.Database) || !IsOpen(vm)) return;

		PwDatabase? pdOther = null;
		KeyPromptResult? k = await KeyPromptDialog.ShowAsync(this, T("Open {0}", Path.GetFileName(strPath)),
			T("Enter the master password of the database to import, and its key file if it has one."), T("Open"), true,
			async r =>
			{
				try { pdOther = await OpenOtherAsync(strPath, r); return null; }
				catch(InvalidCompositeKeyException)
				{
					return r.KeyFilePath != null ? T("The master password or key file is wrong.") : T("The master password is wrong.");
				}
				catch(Exception ex) { return ex.Message; }
			});
		if(k == null || pdOther == null) { pdOther?.Close(); return; }

		try
		{
			if(!IsOpen(vm) || vm.IsEditing || m_cover != null) return; // Locked meanwhile
			if(DatabaseImport.IsSameDatabase(vm.Database, pdOther))
			{
				string strMerge = T("Merge");
				string? strChoice = await Dialogs.AskAsync(this, T("Merge with this copy?"),
					T("{0} is another copy of this database. Merging keeps the newer version of each entry, with the older one in its history, and adds what's only in one of them.",
						Path.GetFileName(strPath)), strMerge, T("Cancel"));
				if(strChoice != strMerge || !IsOpen(vm) || vm.IsEditing) return;
				vm.Database.MergeIn(pdOther, PwMergeMethod.Synchronize);
				vm.IsModified = true;
				vm.Reload();
				vm.StatusMessage = T("Merged {0}.", Path.GetFileName(strPath));
			}
			else
			{
				string strGroup = ImportGroupName(Path.GetFileNameWithoutExtension(strPath));
				uint n = pdOther.RootGroup.GetEntriesCount(true);
				string strImport = T("Import");
				string? strChoice = await Dialogs.AskAsync(this, T("Import this database?"),
					N(n, "Its entries ({0}, not counting its recycle bin) will be copied into a new group, “{1}”. {2} itself isn't changed.",
						"Its entries ({0}, not counting its recycle bin) will be copied into a new group, “{1}”. {2} itself isn't changed.",
						strGroup, Path.GetFileName(strPath)), strImport, T("Cancel"));
				if(strChoice != strImport || !IsOpen(vm) || vm.IsEditing) return;
				bool bKeepAutoType = false;
				int nAt = DatabaseImport.CountAutoTypeSettings(pdOther);
				if(nAt > 0)
				{
					string strKeep = T("Keep them"), strCancel = T("Cancel");
					string? strAt = await Dialogs.AskAsync(this, T("Keep its auto-type rules?"),
						N(nAt, "{1} has an auto-type rule or sequence. They decide what auto-type types, and into which windows. Keep them only if you made this database yourself; left out, its entries type the usual username and password, and only when you choose.",
							"{1} has {0} auto-type rules and sequences. They decide what auto-type types, and into which windows. Keep them only if you made this database yourself; left out, its entries type the usual username and password, and only when you choose.",
							Path.GetFileName(strPath)),
						T("Leave them out"), strKeep, strCancel);
					if(strAt == null || strAt == strCancel || !IsOpen(vm) || vm.IsEditing || m_cover != null) return;
					bKeepAutoType = strAt == strKeep;
				}
				(PwGroup pg, int nAdded) = DatabaseImport.AddCopyOf(vm.Database, pdOther, strGroup);
				if(!bKeepAutoType) DatabaseImport.RemoveAutoTypeSettings(pg);
				AfterImport(vm, pg);
				vm.StatusMessage = N(nAdded, "Imported {0} entry.", "Imported {0} entries.");
			}
		}
		finally { pdOther.Close(); }
	}

	/// <summary>Asks before opening a file whose key derivation would take very
	/// long or use too much memory (see KdfCost); true to go ahead.</summary>
	internal async Task<bool> AcceptKdfCostAsync(string strPath, PwDatabase? pdCompare)
	{
		string? strWarning = await Task.Run(() => KdfCost.Warning(strPath, pdCompare));
		if(strWarning == null) return true;
		string strOpenAnyway = T("Open anyway");
		return await Dialogs.AskCarefullyAsync(this, T("This file could take very long to open"), T("{0}\n\nOpen it anyway?", strWarning),
			T("Don't open"), strOpenAnyway) == strOpenAnyway;
	}

	private static Task<PwDatabase> OpenOtherAsync(string strPath, KeyPromptResult r) => Task.Run(() =>
	{
		var key = new CompositeKey();
		if(r.Password.Length > 0 || r.KeyFilePath == null)
		{
			byte[] pb = Encoding.UTF8.GetBytes(r.Password);
			try { key.AddUserKey(new KcpPassword(pb, false)); }
			finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(pb); }
		}
		if(r.KeyFilePath != null) key.AddUserKey(new KcpKeyFile(r.KeyFilePath));
		var pd = new PwDatabase();
		pd.Open(IOConnectionInfo.FromPath(strPath), key, null);
		try { DatabaseImport.CheckDepth(pd.RootGroup); }
		catch(Exception) { pd.Close(); throw; }
		return pd;
	});

	// ---- CSV export ------------------------------------------------------

	private async Task ExportCsvAsync()
	{
		if(ReadyForTransfer() is not DatabaseViewModel vm) return;
		string strContinue = T("Continue");
		string? strChoice = await Dialogs.AskAsync(this, T("Export without encryption?"),
			T("The CSV file will hold every password in this database as plain text. Anyone who gets the file, or a copy of it, can read them all. Delete the file as soon as you've used it.\n\nOnly the main fields and one-time codes go in: custom fields, attachments, passkeys and history are left out. To move everything, copy the database file itself.\n\nDon't open it in Excel or another spreadsheet: a password starting with = or + can run there as a formula."),
			strContinue, T("Cancel"));
		if(strChoice != strContinue || !IsOpen(vm)) return;

		// Whoever is at an unlocked computer shouldn't be able to walk off with everything
		CompositeKey key = vm.Database.MasterKey;
		if(MasterKeyChange.HasPassword(key))
		{
			KeyPromptResult? r = await KeyPromptDialog.ShowAsync(this, T("Confirm it's you"),
				T("Enter the master password to export."), T("Export"), false,
				async x => await MasterKeyChange.CheckCurrentPasswordAsync(key, x.Password) ? null : T("The master password is wrong."));
			if(r == null || !IsOpen(vm)) return;
		}
		else if(MasterKeyChange.HasKeyFile(key))
		{
			// No password to ask for: the key file then
			KeyPromptResult? r = await KeyPromptDialog.ShowAsync(this, T("Confirm it's you"),
				T("This database has no master password. Choose its key file to export."), T("Export"), true,
				x => Task.FromResult(MasterKeyChange.IsCurrentKeyFile(key, x.KeyFilePath) ? null : T("That isn't this database's key file.")));
			if(r == null || !IsOpen(vm) || m_cover != null) return;
		}

		IStorageFile? f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
		{
			Title = T("Export to CSV"),
			SuggestedFileName = Path.GetFileNameWithoutExtension(vm.FileName) + " export.csv",
			DefaultExtension = "csv",
			FileTypeChoices = new[] { CsvFileType },
			ShowOverwritePrompt = true
		});
		if(f == null || !IsOpen(vm) || m_cover != null) return; // Never export from behind the lock screen

		try
		{
			int n;
			await using(Stream s = await f.OpenWriteAsync())
			await using(var w = new StreamWriter(s, new UTF8Encoding(false)))
				n = CsvTransfer.Export(vm.Database, w);
			vm.StatusMessage = N(n, "Exported {0} entry to {1}. Delete it when you're done.", "Exported {0} entries to {1}. Delete it when you're done.", f.Name);
		}
		catch(Exception ex)
		{
			// Don't leave part of the passwords lying around in plain text
			bool bDeleted = false;
			try { await f.DeleteAsync(); bDeleted = true; } catch(Exception) { }
			await Dialogs.ShowErrorAsync(this, T("Couldn't export"), bDeleted
				? T("{0} The unfinished file was deleted.", ex.Message)
				: T("{0} Part of the passwords may be in {1}: delete it.", ex.Message, f.Name));
		}
	}
}
