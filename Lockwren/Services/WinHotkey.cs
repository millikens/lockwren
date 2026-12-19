using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>A shortcut that works in every program, such as Ctrl+Alt+A.</summary>
[SupportedOSPlatform("windows")]
internal static class WinHotkey
{
	private const uint WM_HOTKEY = 0x0312;
	private const int HotkeyId = 0x4C57; // "LW"
	private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

	/// <summary>"Ctrl+Alt+A" → its modifiers and key. Needs at least Ctrl or
	/// Alt, so the shortcut can't steal ordinary typing. Null if unreadable.</summary>
	public static (uint Mods, uint Vk)? Parse(string strHotkey)
	{
		uint uMods = 0, uVk = 0;
		foreach(string strPart in strHotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
		{
			switch(strPart.ToUpperInvariant())
			{
				// German keyboards say Strg and Umschalt, and so do Lockwren's German texts
				case "CTRL" or "CONTROL" or "STRG": uMods |= MOD_CONTROL; continue;
				case "ALT": uMods |= MOD_ALT; continue;
				case "SHIFT" or "UMSCHALT": uMods |= MOD_SHIFT; continue;
				case "WIN": uMods |= MOD_WIN; continue;
			}
			if(uVk != 0) return null; // Two keys
			string s = strPart.ToUpperInvariant();
			if(s.Length == 1 && s[0] is (>= 'A' and <= 'Z') or (>= '0' and <= '9')) uVk = s[0];
			else if(s.Length is 2 or 3 && s[0] == 'F' && int.TryParse(s[1..], out int n) && n is >= 1 and <= 24) uVk = (uint)(0x70 + n - 1);
			else if(s is "INSERT" or "INS" or "EINFG") uVk = 0x2D;
			else if(s is "PAUSE") uVk = 0x13;
			else return null;
		}
		if(uVk == 0 || (uMods & (MOD_CONTROL | MOD_ALT)) == 0) return null;
		return (uMods, uVk);
	}

	/// <summary>Registers the shortcut for the window; aPressed gets the window
	/// that was in front when it was pressed. Returns null, or why it couldn't.</summary>
	public static string? Register(Window w, string strHotkey, Action<IntPtr> aPressed)
	{
		IntPtr hWnd = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
		if(hWnd == IntPtr.Zero) return T("The window isn't ready.");
		if(Parse(strHotkey) is not var (uMods, uVk)) return T("“{0}” isn't a shortcut Lockwren can use. It needs Ctrl or Alt and a letter, digit or F-key.", strHotkey);

		if(TypedCharacter(uMods, uVk) is string strChar)
			return T("{0} isn't used: on your keyboard it types “{1}” (AltGr is Ctrl+Alt). Choose another auto-type shortcut in Settings.", strHotkey, strChar);

		Win32Properties.AddWndProcHookCallback(w, (IntPtr _, uint uMsg, IntPtr wParam, IntPtr _, ref bool bHandled) =>
		{
			if(uMsg != WM_HOTKEY || wParam.ToInt64() != HotkeyId) return IntPtr.Zero;
			bHandled = true;
			// Only a press of the real keyboard. Another program can make the
			// shortcut fire (SendInput, or posting WM_HOTKEY) after putting up
			// a window with a convincing title.
			if(!PressedJustNow()) return IntPtr.Zero;
			aPressed(GetForegroundWindow());
			return IntPtr.Zero;
		});
		if(!RegisterHotKey(hWnd, HotkeyId, uMods | MOD_NOREPEAT, uVk))
			return T("Another program already uses {0}. Close it (classic KeePass uses the same shortcut), or choose another in Settings.", strHotkey);
		w.Closed += (_, _) => UnregisterHotKey(hWnd, HotkeyId);
		StartHook(uMods, uVk);
		return null;
	}

	/// <summary>The character Ctrl+Alt+key types on any of the installed
	/// keyboard layouts (AltGr+A is "ą" in Polish), or null. Such a shortcut
	/// would fire, and type a password, whenever that letter is typed.</summary>
	private static string? TypedCharacter(uint uMods, uint uVk)
	{
		if((uMods & (MOD_CONTROL | MOD_ALT)) != (MOD_CONTROL | MOD_ALT) || (uMods & MOD_WIN) != 0) return null;
		int n = GetKeyboardLayoutList(0, null);
		if(n <= 0) return null;
		var vLayouts = new IntPtr[n];
		n = GetKeyboardLayoutList(n, vLayouts);
		var vState = new byte[256];
		vState[0x11] = vState[0xA2] = 0x80; // Ctrl, left Ctrl
		vState[0x12] = vState[0xA5] = 0x80; // Alt, right Alt (AltGr)
		if((uMods & MOD_SHIFT) != 0) vState[0x10] = vState[0xA0] = 0x80;
		var sb = new System.Text.StringBuilder(8);
		for(int i = 0; i < n; ++i)
		{
			sb.Clear();
			uint uScan = MapVirtualKeyExW(uVk, 0, vLayouts[i]);
			// Flag 4: don't change the keyboard state (no dead keys left behind)
			int r = ToUnicodeEx(uVk, uScan, vState, sb, sb.Capacity, 4, vLayouts[i]);
			if(r > 0 && sb.Length > 0 && !char.IsControl(sb[0])) return sb.ToString(0, r);
		}
		return null;
	}

	/// <summary>True if the hook saw the shortcut pressed on the keyboard in
	/// the last second. Without the hook nothing can tell, so nothing is typed.</summary>
	private static bool PressedJustNow()
	{
		if(!g_bHookRunning) return false;
		long t = Interlocked.Read(ref g_lLastRealPress);
		return t != 0 && Environment.TickCount64 - t < 1000;
	}

	// ---- The keyboard hook ---------------------------------------------
	// A low-level keyboard hook sees the shortcut's key as it is pressed, and
	// whether it came from the keyboard or from a program (LLKHF_INJECTED).
	// It does two things, and keeps nothing else:
	// - notes when the shortcut was really pressed, so only that is acted on;
	// - hides the lone Alt. The shortcut's letter never reaches the program in
	//   front, so letting go of Alt looks like Alt pressed on its own, which
	//   opens the menu bar (and typed letters then choose menu items). A
	//   harmless key has to reach the program while Alt is still down, and
	//   WM_HOTKEY can arrive too late for that (AutoHotkey does the same).

	private static uint g_uHookMods, g_uHookVk;
	private static volatile bool g_bHookRunning;
	private static long g_lLastRealPress;
	private static LowLevelKeyboardProc? g_procHook; // Kept alive while the hook is set

	private static void StartHook(uint uMods, uint uVk)
	{
		if(g_procHook != null) return;
		g_uHookMods = uMods;
		g_uHookVk = uVk;
		g_procHook = HookProc;
		// Its own thread, so a busy UI thread can't hold up everyone's typing
		var th = new Thread(() =>
		{
			IntPtr hHook = SetWindowsHookExW(WH_KEYBOARD_LL, g_procHook, GetModuleHandleW(null), 0);
			if(hHook == IntPtr.Zero) return;
			g_bHookRunning = true;
			while(GetMessageW(out MSG _, IntPtr.Zero, 0, 0) > 0) { }
			g_bHookRunning = false;
			UnhookWindowsHookEx(hHook);
		}) { IsBackground = true, Name = "Shortcut key hook" };
		th.Start();
	}

	private static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
	{
		if(nCode >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN))
		{
			var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
			if(k.vkCode == g_uHookVk && (k.flags & LLKHF_INJECTED) == 0 && HeldMods() == g_uHookMods)
			{
				Interlocked.Exchange(ref g_lLastRealPress, Environment.TickCount64);
				if((g_uHookMods & (MOD_ALT | MOD_WIN)) != 0) WinAutoType.SendMaskKey();
			}
		}
		return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
	}

	private static uint HeldMods()
	{
		static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
		uint u = 0;
		if(Down(0x11)) u |= MOD_CONTROL;
		if(Down(0x12)) u |= MOD_ALT;
		if(Down(0x10)) u |= MOD_SHIFT;
		if(Down(0x5B) || Down(0x5C)) u |= MOD_WIN;
		return u;
	}

	private const int WH_KEYBOARD_LL = 13;
	private static readonly IntPtr WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
	private const uint LLKHF_INJECTED = 0x10;

	private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
	[StructLayout(LayoutKind.Sequential)]
	private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
	[StructLayout(LayoutKind.Sequential)]
	private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

	[DllImport("user32.dll")] private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc proc, IntPtr hMod, uint tid);
	[DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hHook);
	[DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hHook, int nCode, IntPtr wParam, IntPtr lParam);
	[DllImport("user32.dll")] private static extern int GetMessageW(out MSG m, IntPtr hWnd, uint uMin, uint uMax);
	[DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? strName);

	[DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[]? v);
	[DllImport("user32.dll")] private static extern uint MapVirtualKeyExW(uint uCode, uint uMapType, IntPtr hkl);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int ToUnicodeEx(uint vk, uint uScan, byte[] vState, System.Text.StringBuilder sb, int cch, uint uFlags, IntPtr hkl);

	[DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint uMods, uint uVk);
	[DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
	[DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
