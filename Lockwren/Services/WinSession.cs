using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Lockwren.Services;

/// <summary>Reports when Windows is locked, the user is switched, the
/// computer goes to sleep or its display turns off.</summary>
[SupportedOSPlatform("windows")]
internal static class WinSession
{
	private const uint WM_POWERBROADCAST = 0x0218;
	private const uint WM_WTSSESSION_CHANGE = 0x02B1;
	private const int PBT_APMSUSPEND = 0x0004;
	private const int PBT_POWERSETTINGCHANGE = 0x8013;
	private const int WTS_CONSOLE_DISCONNECT = 0x2;
	private const int WTS_REMOTE_DISCONNECT = 0x4;
	private const int WTS_SESSION_LOCK = 0x7;
	private const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0;

	// The display of this session went off (0), on (1) or dimmed (2)
	private static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

	[DllImport("wtsapi32.dll", SetLastError = true)]
	private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, uint dwFlags);
	[DllImport("user32.dll", SetLastError = true)]
	private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, in Guid guid, uint uFlags);
	[DllImport("user32.dll", SetLastError = true)]
	private static extern IntPtr RegisterSuspendResumeNotification(IntPtr hRecipient, uint uFlags);

	[StructLayout(LayoutKind.Sequential)]
	private struct POWERBROADCAST_SETTING
	{
		public Guid PowerSetting;
		public uint DataLength;
		public uint Data; // First 4 bytes of the data; enough for the display state
	}

	public static void Watch(Window w, Action aLeaving)
	{
		IntPtr hWnd = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
		if(hWnd == IntPtr.Zero) return;

		Win32Properties.AddWndProcHookCallback(w, (IntPtr _, uint uMsg, IntPtr wParam, IntPtr lParam, ref bool _) =>
		{
			int n = (int)(wParam.ToInt64() & 0xFFFF);
			bool bLeaving = uMsg switch
			{
				WM_WTSSESSION_CHANGE => n is WTS_SESSION_LOCK or WTS_CONSOLE_DISCONNECT or WTS_REMOTE_DISCONNECT,
				WM_POWERBROADCAST when n == PBT_APMSUSPEND => true,
				// Modern Standby PCs never send the suspend message: the
				// display turning off is the sign the user has gone
				WM_POWERBROADCAST when n == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero =>
					Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam) is var s &&
					s.PowerSetting == GUID_CONSOLE_DISPLAY_STATE && s.DataLength >= 4 && s.Data == 0,
				_ => false
			};
			if(bLeaving) aLeaving();
			return IntPtr.Zero;
		});

		// Both end with the window
		RegisterPowerSettingNotification(hWnd, GUID_CONSOLE_DISPLAY_STATE, DEVICE_NOTIFY_WINDOW_HANDLE);
		RegisterSuspendResumeNotification(hWnd, DEVICE_NOTIFY_WINDOW_HANDLE);

		// Right after sign-in the session service may not be ready yet:
		// keep trying for a few minutes rather than never hearing of a lock
		if(WTSRegisterSessionNotification(hWnd, 0)) return; // This session only; ends with the window
		int nTries = 0;
		var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
		t.Tick += (_, _) =>
		{
			if(WTSRegisterSessionNotification(hWnd, 0) || ++nTries >= 60 || !w.IsVisible) t.Stop();
		};
		t.Start();
	}
}
