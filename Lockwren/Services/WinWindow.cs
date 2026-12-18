using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace Lockwren.Services;

/// <summary>Keeps what the window shows out of places other than the window.</summary>
[SupportedOSPlatform("windows")]
internal static class WinWindow
{
	private const int DWMWA_FORCE_ICONIC_REPRESENTATION = 7;
	private const int DWMWA_DISALLOW_PEEK = 11;
	private const uint WDA_NONE = 0x0, WDA_MONITOR = 0x1, WDA_EXCLUDEFROMCAPTURE = 0x11;

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr hWnd, int nAttribute, in int nValue, int cbValue);
	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint uAffinity);

	/// <summary>The taskbar thumbnail and Peek show the app's icon, never a
	/// picture of the window: Windows keeps the picture from before the window
	/// was minimised, which can show passwords long after Lockwren locked.</summary>
	public static void HidePreviews(TopLevel w)
	{
		IntPtr hWnd = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
		if(hWnd == IntPtr.Zero) return;
		DwmSetWindowAttribute(hWnd, DWMWA_FORCE_ICONIC_REPRESENTATION, 1, sizeof(int));
		DwmSetWindowAttribute(hWnd, DWMWA_DISALLOW_PEEK, 1, sizeof(int));
	}

	/// <summary>Leaves the window out of screenshots, screen recordings and
	/// screen sharing (it shows as empty there), or lets them see it again.</summary>
	public static void ExcludeFromCapture(TopLevel w, bool bExclude)
	{
		IntPtr hWnd = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
		if(hWnd == IntPtr.Zero) return;
		if(!bExclude) { SetWindowDisplayAffinity(hWnd, WDA_NONE); return; }
		// Windows 10 before version 2004 only knows the older, black-box form
		if(!SetWindowDisplayAffinity(hWnd, WDA_EXCLUDEFROMCAPTURE)) SetWindowDisplayAffinity(hWnd, WDA_MONITOR);
	}
}
