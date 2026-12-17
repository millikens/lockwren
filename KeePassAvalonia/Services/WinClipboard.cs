using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace KeePassAvalonia.Services;

/// <summary>
/// Win32 clipboard access that marks copied secrets so Windows keeps them
/// out of clipboard history (Win+V), cloud clipboard sync and clipboard
/// monitors, as classic KeePass does.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WinClipboard
{
	private const uint CF_UNICODETEXT = 13;
	private const uint GMEM_MOVEABLE = 0x0002;

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool OpenClipboard(IntPtr hWndNewOwner);
	[DllImport("user32.dll")]
	private static extern bool CloseClipboard();
	[DllImport("user32.dll")]
	private static extern bool EmptyClipboard();
	[DllImport("user32.dll", SetLastError = true)]
	private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern uint RegisterClipboardFormatW(string lpszFormat);
	[DllImport("user32.dll")]
	public static extern uint GetClipboardSequenceNumber();
	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern IntPtr GlobalLock(IntPtr hMem);
	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GlobalUnlock(IntPtr hMem);
	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern IntPtr GlobalFree(IntPtr hMem);

	private static bool Open(IntPtr hWnd)
	{
		// Another process may hold the clipboard briefly
		for(int i = 0; i < 20; ++i)
		{
			if(OpenClipboard(hWnd)) return true;
			Thread.Sleep(15);
		}
		return false;
	}

	/// <param name="hWnd">Owner window; must not be zero, otherwise
	/// SetClipboardData fails after EmptyClipboard.</param>
	public static bool TrySetText(IntPtr hWnd, string strText, out uint uSequence)
	{
		uSequence = 0;
		if(hWnd == IntPtr.Zero || !Open(hWnd)) return false;

		byte[] pb = Encoding.Unicode.GetBytes(strText + "\0");
		try
		{
			if(!EmptyClipboard()) return false;

			// The text goes on last, and only if every exclusion is in place
			byte[] pbZero = new byte[4];
			foreach(string strFormat in new[] { "ExcludeClipboardContentFromMonitorProcessing",
				"CanIncludeInClipboardHistory", "CanUploadToCloudClipboard", "Clipboard Viewer Ignore" })
				if(!SetBytes(RegisterClipboardFormatW(strFormat), pbZero)) { EmptyClipboard(); return false; }
			if(!SetBytes(CF_UNICODETEXT, pb)) { EmptyClipboard(); return false; }
		}
		finally
		{
			Array.Clear(pb);
			CloseClipboard();
		}

		uSequence = GetClipboardSequenceNumber();
		return true;
	}

	public static bool Clear(IntPtr hWnd)
	{
		if(!Open(hWnd)) return false;
		try { return EmptyClipboard(); }
		finally { CloseClipboard(); }
	}

	private static bool SetBytes(uint uFormat, byte[] pb)
	{
		if(uFormat == 0) return false;

		IntPtr h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)pb.Length);
		if(h == IntPtr.Zero) return false;

		IntPtr p = GlobalLock(h);
		if(p == IntPtr.Zero) { GlobalFree(h); return false; }
		Marshal.Copy(pb, 0, p, pb.Length);
		GlobalUnlock(h);

		// On success the system owns the memory
		if(SetClipboardData(uFormat, h) == IntPtr.Zero) { GlobalFree(h); return false; }
		return true;
	}
}
