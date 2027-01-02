using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Lockwren.Services;

/// <summary>
/// The copies a sync service makes of a database when it was saved on two
/// computers before they had synced, found next to it. A lock file can't
/// prevent those, but each copy can be merged in and then removed.
///
/// Each service names them its own way:
/// - Dropbox: "Passwords (Ana's conflicted copy 2026-12-01).kdbx", or
///   "Passwords (conflicted copy).kdbx"
/// - Nextcloud: "Passwords (conflicted copy 2026-12-01 101530).kdbx";
///   ownCloud and older Nextcloud "Passwords_conflict-20261201-101530.kdbx"
/// - Syncthing: "Passwords.sync-conflict-20261201-101530-ABCDEFG.kdbx"
/// - OneDrive: the name of the computer the copy was made on added,
///   "Passwords-DESKTOP-7GH2K4L.kdbx". A backup someone named themselves,
///   "Passwords-BACKUP.kdbx", looks the same, and must never be merged and
///   removed on a guess: only some computer names count (see IsCopyName)
/// - Lockwren itself: "Passwords (saved elsewhere).kdbx", a version saved
///   by a program that ignores the lock at the moment Lockwren saved, which
///   couldn't be merged then (see DatabaseFile.Write); and a version kept
///   aside by a save that never finished, "Passwords.kdbx.1a2b3c4d.replaced"
/// </summary>
public static class ConflictCopies
{
	/// <summary>The copies of the database next to it, oldest first.</summary>
	public static List<string> Find(string strDatabase)
	{
		string? strDir = Path.GetDirectoryName(strDatabase);
		string strName = Path.GetFileName(strDatabase);
		if(string.IsNullOrEmpty(strDir) || !Directory.Exists(strDir)) return new List<string>();
		string strStem = Path.GetFileNameWithoutExtension(strDatabase);
		try
		{
			return Directory.EnumerateFiles(strDir, strStem + "*")
				.Where(s => IsCopyName(strName, Path.GetFileName(s)))
				.OrderBy(s => File.GetLastWriteTimeUtc(s))
				.ToList();
		}
		catch(Exception) { return new List<string>(); } // Can't be listed: nothing to offer
	}

	/// <summary>This computer's name, which OneDrive adds to the copies it
	/// makes here. The tests set it.</summary>
	internal static string ThisComputer { get; set; } = Environment.MachineName;

	// The names Windows gives a computer nobody named, each 15 characters long.
	// With a digit in the made-up part, as nine in ten have: "DESKTOP-ARCHIVE"
	// could be someone's words
	private const string MadeUpNames = @"DESKTOP-(?=[A-Z]*\d)[A-Z0-9]{7}|LAPTOP-(?=[A-Z]*\d)[A-Z0-9]{8}|WIN-(?=[A-Z]*\d)[A-Z0-9]{11}";

	/// <summary>The computer names that mark a OneDrive copy, as a pattern.
	/// OneDrive adds the name of the computer the copy was made on, and
	/// "Passwords-BACKUP.kdbx" or "Passwords-2026-Q4.kdbx" could as well be a
	/// backup its owner named. So a name only counts if nobody would type it:
	/// one Windows made up, or this computer's own, unless that reads like a
	/// word (WORK, HOME). A copy made on another computer with a name someone
	/// chose isn't found; it's left alone, and can be merged by hand.</summary>
	private static string OneDriveNames()
	{
		string strOwn = ThisComputer;
		bool bOwn = strOwn.Length > 1 && strOwn.Any(c => c == '-' || char.IsAsciiDigit(c));
		return bOwn ? $"{MadeUpNames}|(?i:{Regex.Escape(strOwn)})" : MadeUpNames;
	}

	/// <summary>True if strCandidate is named as a sync service names a copy
	/// of strDatabase (both file names, without folders).</summary>
	public static bool IsCopyName(string strDatabase, string strCandidate)
	{
		if(strCandidate.Equals(strDatabase, StringComparison.OrdinalIgnoreCase)) return false;
		string strStem = Regex.Escape(Path.GetFileNameWithoutExtension(strDatabase));
		string strExt = Regex.Escape(Path.GetExtension(strDatabase));
		string strFile = Regex.Escape(strDatabase);
		string[] vPatterns =
		{
			// Dropbox, Nextcloud: "(… conflicted copy …)"
			$@"^{strStem} \([^()]*conflicted copy[^()]*(\(\d+\))?\){strExt}$",
			// ownCloud, older Nextcloud
			$@"^{strStem}_conflict-\d{{8}}-\d{{6}}{strExt}$",
			// Syncthing
			$@"^{strStem}\.sync-conflict-\d{{8}}-\d{{6}}(-[A-Z0-9]{{7}})?{strExt}$",
			// OneDrive: a computer's name, then perhaps a number
			$@"^{strStem}-(?:{OneDriveNames()})(-\d+)?{strExt}$",
			// Lockwren
			$@"^{strStem} \(saved elsewhere( \d+)?\){strExt}$",
			$@"^{strFile}\.[0-9a-f]{{8}}\.replaced$"
		};
		return vPatterns.Any(p => Regex.IsMatch(strCandidate, p, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
	}

	/// <summary>Off in the tests, whose copies would fill the recycle bin.</summary>
	internal static bool UseRecycleBin { get; set; } = true;

	/// <summary>Removes a copy once it is merged: to the recycle bin on
	/// Windows, where there is one, in case it wasn't a copy after all.</summary>
	public static void Remove(string strPath)
	{
		if(OperatingSystem.IsWindows() && UseRecycleBin)
		{
			var op = new SHFILEOPSTRUCT
			{
				wFunc = FO_DELETE,
				pFrom = Path.GetFullPath(strPath) + "\0\0",
				fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
			};
			try { if(SHFileOperationW(ref op) == 0 && !File.Exists(strPath)) return; }
			catch(Exception) { }
		}
		File.Delete(strPath);
	}

	private const uint FO_DELETE = 3;
	private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SHFILEOPSTRUCT
	{
		public nint hwnd;
		public uint wFunc;
		public string pFrom;
		public string? pTo;
		public ushort fFlags;
		[MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
		public nint hNameMappings;
		public string? lpszProgressTitle;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);
}
