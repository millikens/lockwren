using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace KeePassAvalonia.Services;

/// <summary>Reports when Windows is locked, the user is switched or the
/// computer goes to sleep.</summary>
[SupportedOSPlatform("windows")]
internal static class WinSession
{
	private const uint WM_POWERBROADCAST = 0x0218;
	private const uint WM_WTSSESSION_CHANGE = 0x02B1;
	private const int PBT_APMSUSPEND = 0x0004;
	private const int WTS_CONSOLE_DISCONNECT = 0x2;
	private const int WTS_REMOTE_DISCONNECT = 0x4;
	private const int WTS_SESSION_LOCK = 0x7;

	[DllImport("wtsapi32.dll", SetLastError = true)]
	private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, uint dwFlags);

	public static void Watch(Window w, Action aLeaving)
	{
		IntPtr hWnd = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
		if(hWnd == IntPtr.Zero) return;

		Win32Properties.AddWndProcHookCallback(w, (IntPtr _, uint uMsg, IntPtr wParam, IntPtr _, ref bool _) =>
		{
			int n = (int)(wParam.ToInt64() & 0xFFFF);
			bool bLeaving = uMsg switch
			{
				WM_WTSSESSION_CHANGE => n is WTS_SESSION_LOCK or WTS_CONSOLE_DISCONNECT or WTS_REMOTE_DISCONNECT,
				WM_POWERBROADCAST => n == PBT_APMSUSPEND,
				_ => false
			};
			if(bLeaving) aLeaving();
			return IntPtr.Zero;
		});
		WTSRegisterSessionNotification(hWnd, 0); // This session only; ends with the window
	}
}
