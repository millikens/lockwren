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
	Costly,
	/// <summary>It isn't a copy of this database, but another one.</summary>
	NotACopy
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

/// <summary>The new file is in place, but reading it back gave something
/// else: damaged, or saved again elsewhere at once. Saving again merges
/// whatever is there now with what was written.</summary>
public sealed class WrittenDifferentException(string strMessage, byte[] pbWritten, string? strUnmerged) : IOException(strMessage)
{
	/// <summary>The hash of what was written.</summary>
	public byte[] Written { get; } = pbWritten;
	/// <summary>As DatabaseFile.Written.Unmerged.</summary>
	public string? Unmerged { get; } = strUnmerged;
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

	/// <summary>Moves a version that couldn't be merged to a name of its own
	/// beside the database, which opens like any database.</summary>
	public static string KeepAside(string strFile, string strDatabase)
	{
		string strBase = Path.Combine(Path.GetDirectoryName(strDatabase) ?? string.Empty, Path.GetFileNameWithoutExtension(strDatabase));
		string strTo = strBase + " (saved elsewhere).kdbx";
		for(int i = 2; File.Exists(strTo); ++i) strTo = $"{strBase} (saved elsewhere {i}).kdbx";
		File.Move(strFile, strTo);
		return strTo;
	}

	/// <summary>Another program has the file open just now (Windows only lets
	/// a file be replaced, or sometimes read, while nothing else has it open;
	/// one being replaced can't be opened at all for a moment). Also a real
	/// lack of rights, so it's only tried again a limited number of times.</summary>
	public static bool IsBusy(Exception ex) =>
		ex is UnauthorizedAccessException || ex is IOException && ex is not FileNotFoundException &&
		(ex.HResult & 0xFFFF) is 32 or 33 or 6800; // Sharing or lock violation; in another program's transaction (TxF)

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

	/// <summary>What a save wrote: the new file's hash, and the version it
	/// replaced if that was saved by someone else in the very last moment
	/// (a file to merge, and then delete), else null.</summary>
	public readonly record struct Written(byte[] Hash, string? Unmerged);

	/// <summary>Writes the snapshot.</summary>
	/// <param name="pbExpected">Hash of the file as last read or written; the
	/// save is refused if the file is now different. Null skips the check.</param>
	public static Written Write(PwDatabase pd, PwGroup pgSnapshot, byte[]? pbExpected)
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

		// The file replaced is kept for a moment, to be checked below
		string? strReplaced = strCopy != null || pbNow == null ? null : strPath + "." + Guid.NewGuid().ToString("N")[..8] + ".replaced";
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
				try { pd.SaveSnapshot(pgSnapshot, null, fCheck, strReplaced); break; }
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
		catch(Exception) when(strReplaced != null && File.Exists(strReplaced))
		{
			// The old file was moved aside, and another program saved a new
			// one in its place at that moment: nothing was replaced. The
			// version moved aside is the one checked (or else is kept, as
			// another version to merge); saving again merges the new one.
			byte[]? pbReplaced = null;
			try { pbReplaced = Hash(strReplaced); } catch(Exception) { }
			if(pbReplaced != null && pbReplaced.AsSpan().SequenceEqual(pbNow)) { try { File.Delete(strReplaced); } catch(Exception) { } }
			else { try { KeepAside(strReplaced, strPath); } catch(Exception) { } }
			throw new DatabaseChangedException();
		}

		// Between that check and the replacing, a program that ignores the
		// lock (KeePass, KeePassXC) may still have saved: then what was
		// replaced isn't what was checked, and is handed back to be merged
		string? strUnmerged = null;
		if(strReplaced != null && File.Exists(strReplaced))
		{
			byte[]? pbReplaced = null;
			try { pbReplaced = Hash(strReplaced); } catch(Exception) { }
			if(pbReplaced != null && pbReplaced.AsSpan().SequenceEqual(pbNow)) { try { File.Delete(strReplaced); } catch(Exception) { } }
			else strUnmerged = strReplaced;
		}

		// Read it back: what's on the disk must be what was written. The new
		// file is in place by now, so say so: this isn't "nothing was saved"
		byte[]? pbWritten = Hash(strPath);
		if(pbWritten == null || !pbWritten.AsSpan().SequenceEqual(pd.HashOfFileOnDisk))
		{
			string strMessage = T("The file was saved, but reading it back gave something different: it may be damaged, or a sync program changed it at once. Keep Lockwren open and save again.");
			throw new WrittenDifferentException(strCopy != null ? T("{0} The previous version is kept in {1}.", strMessage, strCopy) : strMessage,
				pd.HashOfFileOnDisk, strUnmerged);
		}
		if(strCopy != null) { try { File.Delete(strCopy); } catch(Exception) { } }
		return new Written(pbWritten, strUnmerged);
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
