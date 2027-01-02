using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// A short lock around reading, merging and writing a shared database, so
/// that two copies of Lockwren don't save it at the same moment: a file next
/// to it, such as Passwords.kdbx.lock, there only while a save is under way.
///
/// It is written in classic KeePass's lock file format, which KeePass itself
/// respects when its own file locks are switched on. KeePass otherwise, and
/// KeePassXC, ignore it, so merging stays the safety net: a save still
/// checks the file just before replacing it.
///
/// A lock left by a crash expires: while held, its file is rewritten every
/// second, and one that hasn't changed for a few seconds, measured here, is
/// taken as abandoned. No clocks are compared, so a computer with a wrong
/// clock can't make a live lock look old, or an abandoned one new.
///
/// A lock that can't be read is never taken as abandoned, since there is no
/// telling whether it's still changing. That one, and an abandoned one that
/// can't be removed, are waited for like a live one, until the save gives up.
/// </summary>
public sealed class SaveLock : IDisposable
{
	private const string Header = "KeePass Lock File"; // KeePassLib.Serialization.FileLock's

	/// <summary>How long a lock may stay unchanged before it counts as abandoned.</summary>
	internal static TimeSpan StaleAfter { get; set; } = TimeSpan.FromSeconds(5);
	/// <summary>How long to wait for a lock that's being kept alive.</summary>
	internal static TimeSpan GiveUpAfter { get; set; } = TimeSpan.FromSeconds(60);
	private static readonly TimeSpan Beat = TimeSpan.FromSeconds(1);

	private readonly string m_strPath;
	private readonly string m_strId;
	private readonly Timer m_timer;
	private readonly object m_sync = new();
	private long m_nBeat;
	private bool m_bReleased;

	public static string PathFor(string strDatabase) => strDatabase + ".lock";

	private SaveLock(string strPath, string strId)
	{
		m_strPath = strPath;
		m_strId = strId;
		m_timer = new Timer(_ => KeepAlive(), null, Beat, Beat);
	}

	/// <summary>Waits for the lock and takes it; call on a worker thread.
	/// Null if no lock can be made there (such as a folder that can't be
	/// written to but the file can): the save goes ahead without one. Throws
	/// IOException if someone else keeps it for too long, or it stays there
	/// that long and can't be read or removed.</summary>
	public static SaveLock? Acquire(string strDatabase)
	{
		string strPath = PathFor(strDatabase);
		string strId = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
		var sw = Stopwatch.StartNew();
		string? strSeen = null;
		TimeSpan tSeen = TimeSpan.Zero;
		int nFailures = 0;
		while(true)
		{
			try
			{
				using(var fs = new FileStream(strPath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
				{
					byte[] pb = Content(strId, 0);
					fs.Write(pb);
				}
				return new SaveLock(strPath, strId);
			}
			catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
			{
				if(!File.Exists(strPath))
				{
					// Not because it's held: the folder can't be written to,
					// or the drive is away for a moment
					if(ex is UnauthorizedAccessException || ex is DirectoryNotFoundException) return null;
					if(++nFailures > 20) throw;
					Thread.Sleep(50);
					continue;
				}
			}

			// Someone holds it: wait, and watch for it going stale
			if(sw.Elapsed > GiveUpAfter)
				throw new IOException(T("{0} is being saved somewhere else. Lockwren will try again in a moment.", Path.GetFileName(strDatabase)));
			string? strNow = Read(strPath);
			if(strNow == null)
			{
				if(!File.Exists(strPath)) continue; // Gone just now
				// There, but it can't be read: another program has it open and
				// doesn't share it, or it isn't this user's to read. It's waited
				// for like a live one, and never taken as abandoned: that takes
				// seeing it stay the same all the while, so the count starts anew
				strSeen = null;
			}
			else if(strNow != strSeen) { strSeen = strNow; tSeen = sw.Elapsed; }
			else if(sw.Elapsed - tSeen > StaleAfter)
			{
				BreakStale(strPath, strSeen);
				// Still there: it can't be removed (or was taken just now), and is waited for too
				if(!File.Exists(strPath)) continue;
			}
			Thread.Sleep(Random.Shared.Next(50, 150));
		}
	}

	/// <summary>Removes a lock left behind, unless it's taken anew meanwhile.</summary>
	private static void BreakStale(string strPath, string strSeen)
	{
		// Moved aside first, which only one can do; if what was moved isn't the
		// abandoned one, it was taken just now, and goes back
		string strAside = strPath + "." + Guid.NewGuid().ToString("N")[..8] + ".stale";
		try { File.Move(strPath, strAside); }
		catch(Exception) { return; } // Someone else broke it, or it's gone
		try
		{
			if(Read(strAside) != strSeen) File.Move(strAside, strPath);
		}
		catch(Exception) { }
		finally { try { File.Delete(strAside); } catch(Exception) { } }
	}

	private static string? Read(string strPath)
	{
		try
		{
			using var fs = new FileStream(strPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using var sr = new StreamReader(fs, Encoding.UTF8);
			return sr.ReadToEnd();
		}
		catch(Exception) { return null; }
	}

	/// <summary>KeePass's lines (header, ID, time, user, computer, domain),
	/// with who it is left out; then a count, so that every beat changes it
	/// even if the clock doesn't move.</summary>
	private static byte[] Content(string strId, long nBeat) =>
		Encoding.UTF8.GetBytes(string.Join("\n", Header, strId,
			DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
			string.Empty, string.Empty, string.Empty, nBeat.ToString(System.Globalization.CultureInfo.InvariantCulture)) + "\n");

	private bool IsMine() => Read(m_strPath)?.Split('\n') is { Length: > 1 } v && v[1] == m_strId;

	private void KeepAlive()
	{
		lock(m_sync)
		{
			if(m_bReleased) return;
			try
			{
				// Only while it's still this one: a lock taken from us as abandoned isn't made again
				if(!IsMine()) return;
				using var fs = new FileStream(m_strPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
				byte[] pb = Content(m_strId, ++m_nBeat);
				fs.SetLength(0);
				fs.Write(pb);
			}
			catch(Exception) { } // Tried again at the next beat
		}
	}

	public void Dispose()
	{
		lock(m_sync)
		{
			if(m_bReleased) return;
			m_bReleased = true;
		}
		m_timer.Dispose();
		for(int i = 0; i < 5; ++i)
		{
			try
			{
				if(IsMine()) File.Delete(m_strPath);
				return;
			}
			catch(Exception) { Thread.Sleep(50); }
		}
	}
}
