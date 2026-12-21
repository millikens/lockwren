using System.Security.Cryptography;
using KeePassLib;
using KeePassLib.Serialization;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>Why what was saved elsewhere couldn't be merged in on its own.</summary>
public enum MergeProblem
{
	None,
	/// <summary>It opens with another master password or key file.</summary>
	OtherKey,
	/// <summary>It can't be read: damaged, or not a database.</summary>
	Damaged,
	/// <summary>Its key settings would take very long to open (see KdfCost).</summary>
	Costly
}

/// <summary>The file on disk is not the one this app last read or wrote.
/// Saving merges such a change in; this is thrown when it couldn't.</summary>
public sealed class DatabaseChangedException : IOException
{
	public DatabaseChangedException() : base(T("The file was changed by another program or device.")) { }

	public DatabaseChangedException(MergeProblem problem, string? strDetail = null) : this()
	{
		Problem = problem;
		Detail = strDetail;
	}

	public MergeProblem Problem { get; }
	/// <summary>More about the problem, such as the reading error.</summary>
	public string? Detail { get; }
}

/// <summary>Writes database files so that a crash, a full disk or a change
/// made elsewhere can't cost the user their data.</summary>
public static class DatabaseFile
{
	/// <summary>Where the file really is: replacing a link would turn it into
	/// a plain file and leave its target out of date.</summary>
	public static IOConnectionInfo GetConnection(string strPath)
	{
		try
		{
			if(File.ResolveLinkTarget(strPath, true) is { Exists: true } fi) strPath = fi.FullName;
		}
		catch(Exception) { } // Not a link, or unreadable: opening it reports the problem
		return IOConnectionInfo.FromPath(strPath);
	}

	/// <summary>Makes saves write a new file and then swap it in, instead of
	/// overwriting the only copy. Call after Open or New, which reset this.</summary>
	public static void UseSafeSaves(PwDatabase pd) => pd.UseFileTransactions = true;

	/// <summary>SHA-256 of the file, or null if there is none. Throws if it
	/// is there but can't be read.</summary>
	public static byte[]? Hash(string strPath)
	{
		try
		{
			using var fs = new FileStream(strPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			return SHA256.HashData(fs);
		}
		catch(FileNotFoundException) { return null; }
	}

	/// <summary>Writes the snapshot and returns the hash of the new file.</summary>
	/// <param name="pbExpected">Hash of the file as last read or written; the
	/// save is refused if the file is now different. Null skips the check.</param>
	public static byte[]? Write(PwDatabase pd, PwGroup pgSnapshot, byte[]? pbExpected)
	{
		string strPath = pd.IOConnectionInfo.Path;

		byte[]? pbNow = Hash(strPath);
		if(pbNow != null && pbExpected != null && !pbNow.AsSpan().SequenceEqual(pbExpected))
			throw new DatabaseChangedException();

		// KeePassLib writes some special files (reparse points, e.g. of cloud
		// storage) in place; keep a copy next to them until the save worked
		string? strCopy = null;
		if(pbNow != null && (!pd.UseFileTransactions ||
			(File.GetAttributes(strPath) & FileAttributes.ReparsePoint) != 0))
		{
			strCopy = strPath + ".saving.bak";
			File.Copy(strPath, strCopy, true);
		}

		try
		{
			// Writing can take a while (key derivation): just before the new
			// file replaces the old one, check again that nothing else saved
			// it meanwhile. (A file written in place can't be checked so.)
			Action? fCheck = strCopy != null ? null : () =>
			{
				byte[]? pbBefore = Hash(strPath);
				bool bSame = pbBefore == null ? pbNow == null : pbNow != null && pbBefore.AsSpan().SequenceEqual(pbNow);
				if(!bSame) throw new DatabaseChangedException();
			};
			// The deleted-objects list is still read from the live database; a
			// change on the UI thread at that exact moment makes the write fail
			// before the file is replaced, so try again
			for(int i = 0; ; ++i)
			{
				try { pd.SaveSnapshot(pgSnapshot, null, fCheck); break; }
				catch(InvalidOperationException) when(i < 2) { }
			}
		}
		catch(Exception ex) when(strCopy != null)
		{
			try { File.Copy(strCopy, strPath, true); }
			catch(Exception) { throw new IOException(T("{0} The previous version is kept in {1}.", ex.Message, strCopy), ex); }
			try { File.Delete(strCopy); } catch(Exception) { }
			throw;
		}

		// Read it back: what's on the disk must be what was written. The new
		// file is in place by now, so say so: this isn't "nothing was saved"
		byte[]? pbWritten = Hash(strPath);
		if(pbWritten == null || !pbWritten.AsSpan().SequenceEqual(pd.HashOfFileOnDisk))
		{
			string strMessage = T("The file was saved, but reading it back gave something different: it may be damaged, or a sync program changed it at once. Keep Lockwren open and save again.");
			throw new IOException(strCopy != null ? T("{0} The previous version is kept in {1}.", strMessage, strCopy) : strMessage);
		}
		if(strCopy != null) { try { File.Delete(strCopy); } catch(Exception) { } }
		return pbWritten;
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PwDatabase, byte[]> g_tHashAtOpen = new();

	/// <summary>Opens the file, noting the SHA-256 of all of it first. KeePassLib's
	/// own hash covers only the bytes it read, so a file with anything after
	/// its last block would look changed at every save. Hashed before reading:
	/// a change landing in between then shows as a conflict, rather than being
	/// taken as already read and overwritten.</summary>
	public static void OpenAndHash(PwDatabase pd, IOConnectionInfo ioc, KeePassLib.Keys.CompositeKey key)
	{
		byte[]? pb = ioc.IsLocalFile() ? Hash(ioc.Path) : null;
		pd.Open(ioc, key, null);
		if(pb != null) g_tHashAtOpen.AddOrUpdate(pd, pb);
	}

	/// <summary>The hash OpenAndHash noted for this database, if any.</summary>
	public static byte[]? HashAtOpen(PwDatabase pd) => g_tHashAtOpen.TryGetValue(pd, out byte[]? pb) ? pb : null;

	/// <summary>The copy a save keeps beside a file it writes in place, left
	/// behind if that save never finished; null if there's none.</summary>
	public static string? LeftoverCopy(string strPath)
	{
		string strCopy = strPath + ".saving.bak";
		return File.Exists(strCopy) ? strCopy : null;
	}
}
