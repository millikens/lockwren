using System.Security.Cryptography;
using System.Text.Json;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>The user's own file, wherever it is: in a cloud app's folder or on
/// the phone. Reading and writing it can fail at any time.</summary>
internal interface IRemoteFile
{
	byte[] Read();
	void Write(byte[] pb);
}

/// <summary>What's remembered about a database: where it is, and what was last
/// read from or written there.</summary>
internal sealed class VaultInfo
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N");
	public string Uri { get; set; } = "";
	public string Name { get; set; } = "";
	/// <summary>The app that keeps it, such as "Google Drive".</summary>
	public string Place { get; set; } = "";
	public string? KeyUri { get; set; }
	public string? KeyName { get; set; }
	/// <summary>SHA-256 of the user's file as last read or written.</summary>
	public string BaseHash { get; set; } = "";
	/// <summary>The copy here has changes the user's file doesn't have yet.</summary>
	public bool Unsaved { get; set; }
	public DateTime Opened { get; set; }
	/// <summary>The databases opened beside this one last time, by ID. Never
	/// changed in place: a save on another thread may be reading it.</summary>
	public List<string> Beside { get; set; } = new();
}

/// <summary>The databases used on this phone, the last one first.</summary>
internal sealed class VaultList
{
	public List<VaultInfo> Files { get; set; } = new();
	/// <summary>The list shows what was changed last first.</summary>
	public bool SortByDate { get; set; }
	/// <summary>Buttons to copy with, in a notification, after leaving an entry for another app.</summary>
	public bool CopyNotice { get; set; }
	private string m_strDir = "";
	private readonly object m_oLock = new(); // Several databases save at once

	public static VaultList Load(string strDir)
	{
		Directory.CreateDirectory(strDir);
		VaultList? l = null;
		try { l = JsonSerializer.Deserialize<VaultList>(File.ReadAllText(Path.Combine(strDir, "files.json"))); }
		catch(Exception ex) when(ex is IOException or JsonException) { }
		l ??= new VaultList();
		l.m_strDir = strDir;
		return l;
	}

	public void Save() { lock(m_oLock) OpenVault.WriteWhole(Path.Combine(m_strDir, "files.json"), JsonSerializer.SerializeToUtf8Bytes(this)); }

	/// <summary>The copy kept in the app's own folder: encrypted, like the file itself.</summary>
	public string CopyOf(VaultInfo f) => Path.Combine(m_strDir, f.Id + ".kdbx");

	public string BackupsOf(VaultInfo f) => Path.Combine(m_strDir, "backups", f.Id);

	public VaultInfo? Current => Files.FirstOrDefault();

	public void MakeCurrent(VaultInfo f) { lock(m_oLock) { Files.Remove(f); Files.Insert(0, f); Save(); } }

	/// <summary>Notes a database opened beside the current one, which stays first.</summary>
	public void AddBeside(VaultInfo f) { lock(m_oLock) { if(!Files.Contains(f)) Files.Insert(Math.Min(1, Files.Count), f); Save(); } }

	public void Forget(VaultInfo f)
	{
		lock(m_oLock)
		{
			Files.Remove(f);
			foreach(VaultInfo x in Files) if(x.Beside.Contains(f.Id)) x.Beside = x.Beside.Where(s => s != f.Id).ToList();
			Save();
		}
		foreach(string str in new[] { CopyOf(f), CopyOf(f) + ".prev" }) try { File.Delete(str); } catch(IOException) { }
		try { Backups.DeleteAll(this, f); } catch(IOException) { }
	}
}

/// <summary>
/// An open database. KeePassLib works on a copy in the app's own folder, and
/// a save goes there first and then to the user's file. So a cloud app that
/// is offline, or that fails halfway, can't lose a change: it's still here
/// and is sent the next time.
/// </summary>
internal sealed partial class OpenVault
{
	public PwDatabase Database { get; }
	public VaultInfo Info { get; }
	/// <summary>The user's file couldn't be read, so this is the copy from last time.</summary>
	public bool FromCopy { get; private set; }
	/// <summary>Why the last save didn't reach the user's file, or null.</summary>
	public string? SaveError { get; private set; }
	/// <summary>The user's file was changed somewhere else as well.</summary>
	public bool Conflict { get; private set; }

	private readonly VaultList m_list;
	private readonly IRemoteFile m_remote;
	private readonly SemaphoreSlim m_lock = new(1, 1);
	private byte[]? m_pbCopyHash;
	private string CopyPath => m_list.CopyOf(Info);

	private OpenVault(PwDatabase pd, VaultInfo f, VaultList l, IRemoteFile r) { Database = pd; Info = f; m_list = l; m_remote = r; }

	internal static string Hash(byte[] pb) => Convert.ToHexString(SHA256.HashData(pb));

	internal static void WriteWhole(string strPath, byte[] pb)
	{
		string strTemp = strPath + ".tmp";
		using(var fs = new FileStream(strTemp, FileMode.Create, FileAccess.Write)) { fs.Write(pb); fs.Flush(true); }
		File.Move(strTemp, strPath, true);
	}

	/// <summary>Brings the copy here up to date with the user's file, unless
	/// it has changes of its own. Returns whether the user's file could be read,
	/// and whether both have changed.</summary>
	private static (bool Read, bool Conflict) Fetch(VaultList l, VaultInfo f, IRemoteFile r)
	{
		string strCopy = l.CopyOf(f);
		bool bCopy = File.Exists(strCopy);
		byte[] pb;
		try { pb = r.Read(); }
		catch(Exception) when(bCopy) { return (false, false); }

		string strHash = Hash(pb);
		if(f.Unsaved && bCopy)
		{
			if(strHash == Hash(File.ReadAllBytes(strCopy))) { f.BaseHash = strHash; f.Unsaved = false; l.Save(); return (true, false); }
			return (true, strHash != f.BaseHash);
		}
		if(bCopy) File.Copy(strCopy, strCopy + ".prev", true);
		WriteWhole(strCopy, pb);
		f.BaseHash = strHash;
		f.Unsaved = false;
		return (true, false);
	}

	/// <summary>Opens the database. Slow; not for the UI's thread.</summary>
	/// <param name="fAllow">Asked, with how hard the file is to unlock, before
	/// that begins: it can't be stopped after.</param>
	/// <param name="bBeside">Opened beside the current one, rather than in its place.</param>
	public static OpenVault Open(VaultList l, VaultInfo f, IRemoteFile r, CompositeKey key, Func<KdfCost.Cost, bool>? fAllow = null, bool bBeside = false)
	{
		(bool bRead, bool bConflict) = Fetch(l, f, r);
		string strCopy = l.CopyOf(f);
		if(fAllow != null && KdfCost.Read(strCopy) is KdfCost.Cost cost && !fAllow(cost)) throw new OperationCanceledException();
		var pd = new PwDatabase();
		bool bOldCopy = false;
		try { DatabaseFile.OpenAndHash(pd, IOConnectionInfo.FromPath(strCopy), key); }
		catch(Exception ex) when(ex is not InvalidCompositeKeyException && bRead && !f.Unsaved && File.Exists(strCopy + ".prev"))
		{
			// Half a file, as from a cloud app that's still fetching it: the
			// copy from last time does open
			byte[] pbBad = File.ReadAllBytes(strCopy);
			File.Copy(strCopy + ".prev", strCopy, true);
			try { DatabaseFile.OpenAndHash(pd, IOConnectionInfo.FromPath(strCopy), key); bOldCopy = true; f.BaseHash = ""; } // Never saved over without asking
			catch(Exception) { WriteWhole(strCopy, pbBad); throw ex; }
		}
		DatabaseFile.UseSafeSaves(pd);
		f.Opened = DateTime.UtcNow;
		if(bBeside) l.AddBeside(f); else l.MakeCurrent(f);
		// Only now that it's known to open
		try { Backups.Keep(l, f, File.ReadAllBytes(strCopy)); } catch(IOException) { }
		return new OpenVault(pd, f, l, r) { FromCopy = !bRead || bOldCopy, Conflict = bConflict, m_pbCopyHash = DatabaseFile.HashAtOpen(pd) };
	}

	/// <summary>Makes a new database in a file just created. Slow.</summary>
	public static OpenVault Create(VaultList l, VaultInfo f, IRemoteFile r, CompositeKey key, bool bBeside = false)
	{
		f.BaseHash = Hash(r.Read());
		var pd = new PwDatabase();
		pd.New(IOConnectionInfo.FromPath(l.CopyOf(f)), key);
		pd.Name = Path.GetFileNameWithoutExtension(f.Name);
		pd.RootGroup.Name = pd.Name;
		DatabaseFile.UseSafeSaves(pd);
		pd.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();
		foreach(string str in new[] { T("General"), T("Email"), T("Banking"), T("Shopping"), T("Work") })
			pd.RootGroup.AddGroup(new PwGroup(true, true, str, PwIcon.Folder), true);
		pd.Save(null);
		f.Unsaved = true;
		f.Opened = DateTime.UtcNow;
		if(bBeside) l.AddBeside(f); else l.MakeCurrent(f);
		var v = new OpenVault(pd, f, l, r) { m_pbCopyHash = pd.HashOfFileOnDisk };
		v.Send();
		return v;
	}

	/// <summary>Saves here, then to the user's file. Call from the UI's thread,
	/// which the snapshot is taken on. Throws only if it couldn't be saved here;
	/// what happened with the user's file is in SaveError and Conflict.</summary>
	public async Task SaveAsync()
	{
		await m_lock.WaitAsync();
		try
		{
			Database.MaintainBackups();
			PwGroup pgSnapshot = Database.RootGroup.CloneDeep();
			await Task.Run(() =>
			{
				Info.Unsaved = true; // Before the write: a crash in between only means one check more
				m_list.Save();
				m_pbCopyHash = DatabaseFile.Write(Database, pgSnapshot, m_pbCopyHash);
			});
			if(!Conflict) await Task.Run(Send);
		}
		finally { m_lock.Release(); }
	}

	/// <summary>Tries again to put the changes into the user's file.</summary>
	public async Task SendAsync()
	{
		await m_lock.WaitAsync();
		try { if(Info.Unsaved && !Conflict) await Task.Run(Send); }
		finally { m_lock.Release(); }
	}

	private void Send()
	{
		try
		{
			byte[] pb = File.ReadAllBytes(CopyPath);
			string strMine = Hash(pb), strTheirs = Hash(m_remote.Read());
			if(strTheirs != strMine)
			{
				if(strTheirs != Info.BaseHash) { Conflict = true; SaveError = T("The file was changed by another program or device."); return; }
				m_remote.Write(pb);
				// What's there must be what was written; some cloud apps need a moment
				for(int i = 0; Hash(m_remote.Read()) != strMine; ++i)
				{
					if(i == 4) throw new IOException(T("The file was written, but reading it back gave something different."));
					Thread.Sleep(300);
				}
			}
			Info.BaseHash = strMine;
			Info.Unsaved = false;
			m_list.Save();
			SaveError = null;
			FromCopy = false;
		}
		catch(Exception ex) { SaveError = ex.Message; }
	}

	/// <summary>Takes in what was changed elsewhere, as the desktop app does:
	/// the newer version of an entry wins, and the other is in its history.</summary>
	public async Task MergeAsync()
	{
		string strTemp = CopyPath + ".theirs";
		var pdOther = new PwDatabase();
		await m_lock.WaitAsync();
		try
		{
			string strHash = await Task.Run(() =>
			{
				byte[] pb = m_remote.Read();
				WriteWhole(strTemp, pb);
				OpenOther(pdOther, strTemp);
				Backups.Keep(m_list, Info, pb);
				KeepCopy();
				DatabaseImport.CheckDepth(pdOther.RootGroup);
				return Hash(pb);
			});
			Database.MergeIn(pdOther, PwMergeMethod.Synchronize);
			Info.BaseHash = strHash;
			Conflict = false;
		}
		finally
		{
			if(pdOther.IsOpen) pdOther.Close();
			try { File.Delete(strTemp); } catch(IOException) { }
			m_lock.Release();
		}
		await SaveAsync();
	}

	/// <summary>Lets this phone's version replace what was changed elsewhere.</summary>
	public async Task OverwriteAsync()
	{
		await m_lock.WaitAsync();
		try { Info.BaseHash = await Task.Run(() => { byte[] pb = m_remote.Read(); KeepOrThrow(m_list, Info, pb); return Hash(pb); }); Conflict = false; }
		finally { m_lock.Release(); }
		await SaveAsync();
	}

	/// <summary>Waits for a save under way, then lets go of everything read.</summary>
	public async Task CloseAsync()
	{
		await m_lock.WaitAsync();
		try { Database.Close(); }
		finally { m_lock.Release(); }
	}

	// ---- What's in it ----------------------------------------------------

	public static PwGroup? Bin(PwDatabase pd) => pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
	public static bool IsIn(PwEntry pe, PwGroup? pg) => pg != null && (pe.ParentGroup == pg || pe.ParentGroup?.IsContainedIn(pg) == true);

	/// <summary>What to call it: its own name, or its file's.</summary>
	public string Name => Database.Name.Length > 0 ? Database.Name : Path.GetFileNameWithoutExtension(Info.Name);

	/// <summary>All entries but those in the recycle bin, by title.</summary>
	/// <remarks>The list can show them by date instead; see VaultList.SortByDate.</remarks>
	public List<PwEntry> Entries()
	{
		PwGroup? pgBin = Bin(Database);
		return Database.RootGroup.GetEntries(true).Where(pe => !IsIn(pe, pgBin))
			.OrderBy(Title, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	/// <summary>The groups with how deep they are, without the recycle bin.</summary>
	public List<(PwGroup Group, int Depth)> Groups()
	{
		var l = new List<(PwGroup, int)>();
		PwGroup? pgBin = Bin(Database);
		void Add(PwGroup pg, int n)
		{
			foreach(PwGroup pgSub in pg.Groups) if(pgSub != pgBin) { l.Add((pgSub, n)); Add(pgSub, n + 1); }
		}
		Add(Database.RootGroup, 0);
		return l;
	}

	public static string Title(PwEntry pe) => pe.Strings.ReadSafe(PwDefs.TitleField);
	// These may refer to another entry's
	public static string User(PwEntry pe) => Read(pe, PwDefs.UserNameField);
	public static string Url(PwEntry pe) => Read(pe, PwDefs.UrlField);
	public static string Password(PwEntry pe) => Read(pe, PwDefs.PasswordField);
	public static string Read(PwEntry pe, string strField) => FieldRefs.Resolve(pe, Secrets.Read(pe.Strings.GetSafe(strField)));

	public static bool IsExpiring(PwEntry pe) => pe.Expires && pe.ExpiryTime <= DateTime.UtcNow.AddDays(14);
	public static bool IsWeak(PwEntry pe) => !FieldRefs.IsPassword(pe) && Secrets.EstimateBits(pe) is > 0 and < PasswordStrength.WeakBelowBits;

	public static HashSet<PwEntry> Reused(IEnumerable<PwEntry> entries)
	{
		var d = new Dictionary<string, List<PwEntry>>();
		foreach(PwEntry pe in entries)
		{
			byte[] pb = pe.Strings.GetSafe(PwDefs.PasswordField).ReadUtf8();
			if(pb.Length == 0 || FieldRefs.IsPassword(pe)) continue; // One password, kept in one place
			string strTag = Secrets.CompareTag(pb);
			CryptographicOperations.ZeroMemory(pb);
			if(!d.TryGetValue(strTag, out List<PwEntry>? l)) d[strTag] = l = new();
			l.Add(pe);
		}
		return d.Values.Where(l => l.Count > 1).SelectMany(l => l).ToHashSet();
	}

	public static bool Matches(PwEntry pe, string strSearch)
	{
		string str = $"{Title(pe)}\n{User(pe)}\n{Url(pe)}\n{pe.Strings.ReadSafe(PwDefs.NotesField)}\n{pe.ParentGroup?.GetFullPath(" ", false)}\n{string.Join(' ', pe.Tags)}";
		return strSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(s => str.Contains(s, StringComparison.CurrentCultureIgnoreCase));
	}

	/// <summary>Changes an entry, keeping the version before in its history.</summary>
	public void Change(PwEntry pe, Action<PwEntry> f)
	{
		pe.CreateBackup(Database);
		f(pe);
		pe.Touch(true, false);
	}

	public void Set(PwEntry pe, string strField, string strValue) =>
		pe.Strings.Set(strField, Secrets.Protect(Database.MemoryProtection.GetProtection(strField), strValue));
}
