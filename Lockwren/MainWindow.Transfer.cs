using System.Text;
using Avalonia.Platform.Storage;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;

namespace Lockwren;

/// <summary>Import and export, from the Database menu.</summary>
public partial class MainWindow
{
	private const long MaxCsvBytes = 64L * 1024 * 1024;

	private static readonly FilePickerFileType g_csv = new FilePickerFileType("CSV file") { Patterns = new[] { "*.csv" } };
	private static readonly FilePickerFileType g_kdbxFile = new FilePickerFileType("KeePass database") { Patterns = new[] { "*.kdbx" } };

	/// <summary>The open database, if nothing else is going on.</summary>
	private DatabaseViewModel? ReadyForTransfer() =>
		m_vm is { IsEditing: false } vm && m_cover == null && m_nBusy == 0 ? vm : null;

	private static string ImportGroupName(string strFrom) => $"Imported from {strFrom} {DateTime.Now:d MMM yyyy}";

	// ---- CSV import ----------------------------------------------------

	private async Task ImportCsvAsync()
	{
		if(ReadyForTransfer() is not DatabaseViewModel vm) return;
		IReadOnlyList<IStorageFile> l = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Import passwords from a CSV file",
			AllowMultiple = false,
			FileTypeFilter = new[] { g_csv, FilePickerFileTypes.All }
		});
		if(l.Count == 0 || m_vm != vm) return;
		IStorageFile f = l[0];

		List<string[]> lRows;
		try
		{
			if((await f.GetBasicPropertiesAsync()).Size > MaxCsvBytes)
			{
				await Dialogs.ShowErrorAsync(this, "Couldn't import", $"{f.Name} is too large to be a password export.");
				return;
			}
			await using Stream s = await f.OpenReadAsync();
			using var sr = new StreamReader(s, Encoding.UTF8, true);
			lRows = CsvTransfer.Parse(await sr.ReadToEndAsync());
		}
		catch(Exception ex) { await Dialogs.ShowErrorAsync(this, "Couldn't import", ex.Message); return; }

		if(CsvTransfer.Check(lRows) is string strProblem)
		{
			await Dialogs.ShowErrorAsync(this, "Couldn't import", strProblem);
			return;
		}

		string strFormat = CsvTransfer.DescribeFormat(lRows[0]);
		string strGroup = ImportGroupName(strFormat == "CSV" ? Path.GetFileNameWithoutExtension(f.Name) : strFormat);
		int n = lRows.Count - 1;
		string? strChoice = await Dialogs.AskAsync(this, "Import passwords?",
			$"{f.Name} looks like a {strFormat} export with {(n == 1 ? "1 entry" : $"{n} entries")}. " +
			$"They'll go into a new group, “{strGroup}”, so you can check them before moving them where you want.",
			"Import", "Cancel");
		if(strChoice != "Import" || m_vm != vm || vm.IsEditing) return;

		CsvImportResult r = CsvTransfer.Import(vm.Database, lRows, strGroup);
		lRows.Clear();
		AfterImport(vm, r.Group);
		await Dialogs.AskAsync(this, "Delete the CSV file now",
			$"Imported {(r.Entries == 1 ? "1 entry" : $"{r.Entries} entries")}. {f.Name} isn't encrypted: anyone who opens it can read " +
			"every password in it. Delete it, and empty the Recycle Bin or Trash afterwards.", "OK");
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
			Title = "Import another KeePass database",
			AllowMultiple = false,
			FileTypeFilter = new[] { g_kdbxFile, FilePickerFileTypes.All }
		});
		string? strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
		if(strPath == null || m_vm != vm) return;
		if(string.Equals(Path.GetFullPath(strPath), Path.GetFullPath(vm.FilePath), StringComparison.OrdinalIgnoreCase))
		{
			await Dialogs.ShowErrorAsync(this, "Couldn't import", "That's the database you have open.");
			return;
		}

		PwDatabase? pdOther = null;
		KeyPromptResult? k = await KeyPromptDialog.ShowAsync(this, "Open " + Path.GetFileName(strPath),
			"Enter the master password of the database to import, and its key file if it has one.", "Open", true,
			async r =>
			{
				try { pdOther = await OpenOtherAsync(strPath, r); return null; }
				catch(InvalidCompositeKeyException)
				{
					return r.KeyFilePath != null ? "The master password or key file is wrong." : "The master password is wrong.";
				}
				catch(Exception ex) { return ex.Message; }
			});
		if(k == null || pdOther == null) { pdOther?.Close(); return; }

		try
		{
			if(m_vm != vm || vm.IsEditing || m_cover != null) return; // Locked meanwhile
			if(DatabaseImport.IsSameDatabase(vm.Database, pdOther))
			{
				string? strChoice = await Dialogs.AskAsync(this, "Merge with this copy?",
					$"{Path.GetFileName(strPath)} is another copy of this database. Merging keeps the newer version of each entry, " +
					"with the older one in its history, and adds what's only in one of them.", "Merge", "Cancel");
				if(strChoice != "Merge" || m_vm != vm || vm.IsEditing) return;
				vm.Database.MergeIn(pdOther, PwMergeMethod.Synchronize);
				vm.IsModified = true;
				vm.Reload();
				vm.StatusMessage = "Merged " + Path.GetFileName(strPath) + ".";
			}
			else
			{
				string strGroup = ImportGroupName(Path.GetFileNameWithoutExtension(strPath));
				uint n = pdOther.RootGroup.GetEntriesCount(true);
				string? strChoice = await Dialogs.AskAsync(this, "Import this database?",
					$"Its entries ({n}, not counting its recycle bin) will be copied into a new group, “{strGroup}”. " +
					$"{Path.GetFileName(strPath)} itself isn't changed.", "Import", "Cancel");
				if(strChoice != "Import" || m_vm != vm || vm.IsEditing) return;
				(PwGroup pg, int nAdded) = DatabaseImport.AddCopyOf(vm.Database, pdOther, strGroup);
				AfterImport(vm, pg);
				vm.StatusMessage = $"Imported {(nAdded == 1 ? "1 entry" : $"{nAdded} entries")}.";
			}
		}
		finally { pdOther.Close(); }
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
		return pd;
	});

	// ---- CSV export ------------------------------------------------------

	private async Task ExportCsvAsync()
	{
		if(ReadyForTransfer() is not DatabaseViewModel vm) return;
		string? strChoice = await Dialogs.AskAsync(this, "Export without encryption?",
			"The CSV file will hold every password in this database as plain text. Anyone who gets the file, or a copy of it, " +
			"can read them all. Attachments and history aren't included. Delete the file as soon as you've used it.",
			"Continue", "Cancel");
		if(strChoice != "Continue" || m_vm != vm) return;

		// Whoever is at an unlocked computer shouldn't be able to walk off with everything
		CompositeKey key = vm.Database.MasterKey;
		if(MasterKeyChange.HasPassword(key))
		{
			KeyPromptResult? r = await KeyPromptDialog.ShowAsync(this, "Confirm it's you",
				"Enter the master password to export.", "Export", false,
				x => Task.FromResult(MasterKeyChange.IsCurrentPassword(key, x.Password) ? null : "The master password is wrong."));
			if(r == null || m_vm != vm) return;
		}

		IStorageFile? f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
		{
			Title = "Export to CSV",
			SuggestedFileName = Path.GetFileNameWithoutExtension(vm.FileName) + " export.csv",
			DefaultExtension = "csv",
			FileTypeChoices = new[] { g_csv },
			ShowOverwritePrompt = true
		});
		if(f == null || m_vm != vm) return;

		try
		{
			int n;
			await using(Stream s = await f.OpenWriteAsync())
			await using(var w = new StreamWriter(s, new UTF8Encoding(false)))
				n = CsvTransfer.Export(vm.Database, w);
			vm.StatusMessage = $"Exported {(n == 1 ? "1 entry" : $"{n} entries")} to {f.Name}. Delete it when you're done.";
		}
		catch(Exception ex) { await Dialogs.ShowErrorAsync(this, "Couldn't export", ex.Message); }
	}
}
