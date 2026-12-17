using System.Security.Cryptography;
using KeePassLib;
using KeePassLib.Serialization;

namespace KeePassAvalonia.Services;

/// <summary>The file on disk is not the one this app last read or wrote.</summary>
public sealed class DatabaseChangedException : IOException
{
	public DatabaseChangedException() : base("The file was changed by another program or device.") { }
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
			// The deleted-objects list and history pruning are still read from
			// the live database; a change on the UI thread at that exact moment
			// makes the write fail before the file is replaced, so try again
			for(int i = 0; ; ++i)
			{
				try { pd.SaveSnapshot(pgSnapshot, null); break; }
				catch(InvalidOperationException) when(i < 2) { }
			}
		}
		catch(Exception ex) when(strCopy != null)
		{
			try { File.Copy(strCopy, strPath, true); }
			catch(Exception) { throw new IOException($"{ex.Message} The previous version is kept in {strCopy}.", ex); }
			try { File.Delete(strCopy); } catch(Exception) { }
			throw;
		}

		// Read it back: what's on the disk must be what was written
		byte[]? pbWritten = Hash(strPath);
		if(pbWritten == null || !pbWritten.AsSpan().SequenceEqual(pd.HashOfFileOnDisk))
			throw new IOException("The saved file doesn't match what was written." +
				(strCopy != null ? $" The previous version is kept in {strCopy}." : string.Empty));
		if(strCopy != null) { try { File.Delete(strCopy); } catch(Exception) { } }
		return pbWritten;
	}
}
