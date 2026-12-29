using System.Globalization;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>An earlier state of a file, kept on this phone. Encrypted, like the file.</summary>
internal sealed record Backup(string Path, DateTime WhenUtc, long Size);

/// <summary>
/// Earlier states of each file, in the app's own folder: from each time it was
/// opened, and from just before a merge, an import or anything else that
/// changes much at once. The last few are kept, and one a day before those.
/// </summary>
internal static class Backups
{
	public const int Most = 12;
	private const int Newest = 5;
	private const long MostBytes = 200L * 1024 * 1024; // Of the older ones
	private const string Format = "yyyyMMdd-HHmmss-fff";
	private static readonly object g_lock = new(); // Several databases save at once

	public static List<Backup> Of(VaultList l, VaultInfo f)
	{
		var all = new List<Backup>();
		var di = new DirectoryInfo(l.BackupsOf(f));
		if(!di.Exists) return all;
		foreach(FileInfo fi in di.GetFiles("*.kdbx"))
			if(DateTime.TryParseExact(Path.GetFileNameWithoutExtension(fi.Name), Format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime dt)) all.Add(new Backup(fi.FullName, dt, fi.Length));
		return all.OrderByDescending(b => b.WhenUtc).ToList();
	}

	/// <summary>Keeps a state, unless it's kept already. A full phone isn't to
	/// stop what the user is doing, so it gives false rather than throw.</summary>
	public static bool Keep(VaultList l, VaultInfo f, byte[] pb, DateTime? now = null)
	{
		try
		{
			lock(g_lock)
			{
				List<Backup> old = Of(l, f);
				if(pb.Length == 0 || old.Any(b => b.Size == pb.Length && File.ReadAllBytes(b.Path).AsSpan().SequenceEqual(pb))) return true;
				DateTime dt = now ?? DateTime.UtcNow;
				Directory.CreateDirectory(l.BackupsOf(f));
				string strPath;
				while(File.Exists(strPath = Path.Combine(l.BackupsOf(f), dt.ToString(Format, CultureInfo.InvariantCulture) + ".kdbx"))) dt = dt.AddMilliseconds(1);
				OpenVault.WriteWhole(strPath, pb);
				List<Backup> all = Of(l, f);
				foreach(Backup b in all.Except(ToKeep(all))) File.Delete(b.Path);
			}
			return true;
		}
		catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return false; }
	}

	/// <param name="all">The newest first.</param>
	internal static List<Backup> ToKeep(List<Backup> all)
	{
		List<Backup> keep = all.Take(Newest).ToList();
		long cb = 0;
		DateTime day = keep.Count > 0 ? keep[^1].WhenUtc.Date : default;
		foreach(Backup b in all.Skip(Newest))
		{
			if(b.WhenUtc.Date == day) continue;
			if(keep.Count == Most || (cb += b.Size) > MostBytes) break;
			keep.Add(b);
			day = b.WhenUtc.Date;
		}
		return keep;
	}

	public static void DeleteAll(VaultList l, VaultInfo f)
	{
		lock(g_lock) if(Directory.Exists(l.BackupsOf(f))) Directory.Delete(l.BackupsOf(f), true);
	}
}

internal sealed partial class OpenVault
{
	/// <summary>Keeps the state that was last saved.</summary>
	public async Task BackUpAsync()
	{
		await m_lock.WaitAsync();
		try { await Task.Run(KeepCopy); }
		finally { m_lock.Release(); }
	}

	private void KeepCopy()
	{
		try { Backups.Keep(m_list, Info, File.ReadAllBytes(CopyPath)); }
		catch(IOException) { }
	}

	private static void KeepOrThrow(VaultList l, VaultInfo f, byte[] pb)
	{
		if(!Backups.Keep(l, f, pb)) throw new IOException(T("The version there is now couldn’t be kept as a backup, so nothing was changed. The phone may be full."));
	}

	/// <summary>Puts an earlier state in place of the file, which is kept as a
	/// backup itself. The database must be closed; opening it again sends the
	/// state on to the user's file. Slow.</summary>
	public static void PutBack(VaultList l, VaultInfo f, IRemoteFile r, byte[] pb)
	{
		string strCopy = l.CopyOf(f);
		// Without room for what's there now, it isn't thrown away
		if(File.Exists(strCopy)) KeepOrThrow(l, f, File.ReadAllBytes(strCopy));
		byte[]? pbTheirs = null;
		try { pbTheirs = r.Read(); } catch(Exception) { } // Offline: it's sent later, and looked at then
		if(pbTheirs != null) KeepOrThrow(l, f, pbTheirs);
		WriteWhole(strCopy, pb); // First: stopped in between, nothing old is sent as if it were new
		if(pbTheirs != null) f.BaseHash = Hash(pbTheirs);
		f.Unsaved = true;
		l.Save();
	}
}
