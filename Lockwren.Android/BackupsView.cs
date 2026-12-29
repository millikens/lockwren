using Android.Content;
using Android.Widget;
using KeePassLib;
using KeePassLib.Keys;
using Lockwren.Services;
using static Android.Views.ViewGroup.LayoutParams;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

// The earlier states of a file that are kept on this phone
public sealed partial class MainActivity
{
	private void ShowBackups(VaultInfo f)
	{
		List<Backup> all = Backups.Of(Session.Files, f);
		LinearLayout l = U.Column(2, U.Pad(U.Column(4, U.Heading(T("Backups of {0}", f.Name), 21),
			U.Label(T("Lockwren keeps one each time you open this file, and before it merges, imports or empties the recycle bin. They’re encrypted, only on this phone, and open with the master password they had then."), 14, U.Subtle)), 12, 0, 12, 8));
		void Add(string strIcon, string str, Action a, string? strNote = null) => l.AddView(U.Item(strIcon, str, () => { CloseSheet(); a(); }, strNote: strNote), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		foreach(Backup b in all) Add("history", When(b.WhenUtc), () => BackupMenu(f, b), FormatSize(b.Size));
		if(all.Count == 0) l.AddView(U.Pad(U.Label(T("No backups yet."), 16, U.Subtle), 12, 8, 12, 8));
		else Add("trash", T("Delete all of them"), () => Run(async () =>
		{
			if(await AskAsync(T("Delete the backups of {0}?", f.Name), T("The file itself stays as it is. The backups can’t be brought back."), T("Delete"), T("Cancel")) != 0) return;
			await Task.Run(() => Backups.DeleteAll(Session.Files, f));
			Say(T("The backups are deleted."));
		}));
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}

	private void BackupMenu(VaultInfo f, Backup b)
	{
		LinearLayout l = U.Column(2, U.Pad(U.Column(2, U.Heading(When(b.WhenUtc), 21), U.Label(f.Name + " · " + FormatSize(b.Size), 14, U.Subtle)), 12, 0, 12, 8));
		void Add(string strIcon, string str, Action a, string strNote) => l.AddView(U.Item(strIcon, str, () => { CloseSheet(); a(); }, strNote: strNote), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		Add("undo", T("Go back to this one"), () => Leave(() => { if(Editing) ShowMain(); Run(() => GoBackAsync(f, b)); }), T("What’s there now is kept as a backup first"));
		Add("download", T("Save it as a file of its own"), () => Run(async () =>
		{
			string strName = SafeFileName(Path.GetFileNameWithoutExtension(f.Name) + " " + b.WhenUtc.ToLocalTime().ToString("yyyy-MM-dd HHmm") + ".kdbx");
			if(await PickAsync(Intent.ActionCreateDocument, strName) is not Android.Net.Uri uri) return;
			await WaitingAsync(() => Task.Run(() => new PhoneFile(this, uri.ToString()!).Write(File.ReadAllBytes(b.Path))), T("Saving…"));
			Say(T("Saved"));
		}), T("To look something up in it. It stays encrypted."));
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}

	private async Task GoBackAsync(VaultInfo f, Backup b)
	{
		byte[] pb = await Task.Run(() => File.ReadAllBytes(b.Path)); // Newer ones may push it out meanwhile
		if(!await Task.Run(() => KdfCost.Read(b.Path) is not KdfCost.Cost c || Allow(c))) return;

		// It has to open before it takes the file's place: with the key there is
		// now, or with the one it had then
		CompositeKey? key = Session.VaultFor(f)?.Database.MasterKey;
		int nEntries = 0;
		void Try(CompositeKey k)
		{
			PwDatabase pd = OpenVault.OpenOther(b.Path, k);
			nEntries = (int)pd.RootGroup.GetEntriesCount(true);
			pd.Close();
		}
		if(key != null)
		{
			CompositeKey k = key;
			try { await WaitingAsync(() => Task.Run(() => Try(k)), T("Looking at the backup…")); }
			catch(InvalidCompositeKeyException) { key = null; }
		}
		var used = new VaultInfo { KeyUri = f.KeyUri, KeyName = f.KeyName };
		bool bAsked = key == null;
		if(bAsked && !await AskKeyAsync(T("Open the backup"), T("Enter the master password this file had on {0}.", When(b.WhenUtc)), T("Open"), true, true, async fMake =>
		{
			void Make() { CompositeKey k = fMake(); Try(k); key = k; }
			try { await Task.Run(Make); return null; }
			catch(InvalidCompositeKeyException) { }
			if(used.KeyUri != null)
			{
				// It may be from before there was a key file
				(string? strUri, string? strName) = (used.KeyUri, used.KeyName);
				used.KeyUri = used.KeyName = null;
				try { await Task.Run(Make); return null; }
				catch(InvalidCompositeKeyException) { }
				finally { if(key == null) (used.KeyUri, used.KeyName) = (strUri, strName); }
			}
			return T("The master password or key file is wrong.");
		}, null, used)) return;
		if(key == null) return;

		if(await AskAsync(T("Go back to this backup?"), N(nEntries, "It’s from {1} and has {0} entry, counting the recycle bin. It takes the place of what’s in {2} now, on your other devices too. That is kept as a backup first.",
			"It’s from {1} and has {0} entries, counting the recycle bin. It takes the place of what’s in {2} now, on your other devices too. That is kept as a backup first.", When(b.WhenUtc), f.Name), T("Go back"), T("Cancel")) != 0) return;

		if(Session.VaultFor(f) is OpenVault v)
		{
			if(f == Session.Vault?.Info) Session.Lock(); else Session.Close(f, false);
			await v.CloseAsync(); // Also waits for a save under way
		}
		await WaitingAsync(() => Task.Run(() => OpenVault.PutBack(Session.Files, f, new PhoneFile(this, f.Uri), pb)), T("Going back…"));
		if(bAsked)
		{
			if(used.KeyUri != f.KeyUri && used.KeyUri != null) used.KeyName = PhoneFile.Keep(this, Android.Net.Uri.Parse(used.KeyUri)!).Name;
			f.KeyUri = used.KeyUri; f.KeyName = used.KeyName;
			Session.Files.Save();
			QuickUnlock.Forget(Session.Files.CopyOf(f));
		}
		CompositeKey keyNow = key;
		await WaitingAsync(() => Session.Vault == null ? Session.OpenAsync(f, () => keyNow, _ => true) : Session.OpenBesideAsync(f, () => keyNow, _ => true));
		if(bAsked) Remember(f, keyNow);
		if(Session.VaultFor(f) is not OpenVault vNew) return;
		await vNew.SendAsync();
		if(!Session.IsOpen(vNew)) return;
		ShowMain();
		if(vNew.SaveError != null || vNew.Conflict) AfterSave(vNew);
		else await AskAsync(T("You’re back at the backup"), T("The version you had before is in the list of backups, so you can change your mind."), T("OK"));
	}
}
