using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using KeePassLib;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// Auto-type on Windows: remembers which window of another program was
/// last in front, brings it back and types into it with SendInput. Text is
/// sent as Unicode characters, so it doesn't depend on the keyboard layout.
/// Typing stops if another window comes to the front part-way through, so
/// a password never lands somewhere it wasn't meant to go.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WinAutoType
{
	public const int DefaultKeyDelayMs = 10;

	private static IntPtr g_hLastOther;
	private static IntPtr g_hHook;
	private static WinEventProc? g_proc; // Kept alive while the hook is set

	/// <summary>Starts remembering the last window of another program that
	/// was in front. Call once, on the UI thread.</summary>
	public static void Watch()
	{
		if(g_hHook != IntPtr.Zero) return;
		g_proc = (_, _, hWnd, _, _, _, _) => Remember(hWnd);
		g_hHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, g_proc, 0, 0, WINEVENT_OUTOFCONTEXT);
		Remember(GetForegroundWindow());
	}

	/// <summary>Raised on the UI thread when the window auto-type would type
	/// into changes, or its title does (a browser switching tabs).</summary>
	public static event Action? TargetChanged;

	private static string g_strLastTitle = string.Empty;

	private static void Remember(IntPtr hWnd)
	{
		if(hWnd == IntPtr.Zero || IsOwn(hWnd) || !IsWindowVisible(hWnd)) return;
		string strTitle = GetWindowTitle(hWnd);
		if(strTitle.Length == 0) return;
		if(hWnd == g_hLastOther && strTitle == g_strLastTitle) return;
		g_hLastOther = hWnd;
		g_strLastTitle = strTitle;
		TargetChanged?.Invoke();
	}

	/// <summary>The target's title as it is now, or empty if there's none.</summary>
	public static string TargetTitle => Target is var h && h != IntPtr.Zero ? GetWindowTitle(h) : string.Empty;

	private static bool IsOwn(IntPtr hWnd)
	{
		GetWindowThreadProcessId(hWnd, out uint uPid);
		return uPid == (uint)Environment.ProcessId;
	}

	/// <summary>The window auto-type would type into, if it still exists.</summary>
	public static IntPtr Target => g_hLastOther != IntPtr.Zero && IsWindow(g_hLastOther) ? g_hLastOther : IntPtr.Zero;

	public static string GetWindowTitle(IntPtr hWnd)
	{
		int n = GetWindowTextLengthW(hWnd);
		if(n <= 0) return string.Empty;
		var sb = new StringBuilder(n + 1);
		GetWindowTextW(hWnd, sb, sb.Capacity);
		return sb.ToString();
	}

	/// <summary>Brings the target to the front and types the steps into it
	/// on a worker thread. Returns null when done, or what went wrong.</summary>
	/// <summary>Stops typing now (Lockwren is locking). Safe from any thread.</summary>
	public static void Cancel() => g_bCancel = true;

	private static volatile bool g_bCancel;
	private static string Stopped => T("Stopped: another window came to the front.");
	private static string Cancelled => T("Stopped: Lockwren locked.");
	private static string Blocked => T("Windows didn't let Lockwren type there. Programs running as administrator can't be typed into from Lockwren.");

	public static async Task<string?> TypeAsync(IntPtr hTarget, PwEntry pe, List<AtAction> l)
	{
		if(IsTyping) return T("Lockwren is already typing.");
		IsTyping = true;
		g_bCancel = false;
		try { return await TypeCoreAsync(hTarget, pe, l); }
		finally { IsTyping = false; }
	}

	/// <summary>True while keys are being sent (on the UI thread's say-so).</summary>
	public static bool IsTyping { get; private set; }

	/// <summary>Whether the window still exists.</summary>
	public static bool Exists(IntPtr hWnd) => hWnd != IntPtr.Zero && IsWindow(hWnd);

	/// <summary>
	/// Call as soon as a shortcut with Alt fires, while Alt is still held.
	/// The shortcut's letter never reaches the program in front, so when Alt
	/// is let go it looks like Alt pressed on its own, which opens the menu
	/// bar: typed letters then pick menu items (O for Open in Notepad). An
	/// unassigned key in between stops that, as AutoHotkey does.
	/// </summary>
	public static void MaskAltRelease()
	{
		// The Windows key let go on its own opens Start the same way
		if(!new[] { VK_MENU, VK_LWIN, VK_RWIN }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0)) return;
		SendMaskKey();
	}

	/// <summary>Presses and lets go of a key that does nothing (0xE8).</summary>
	public static void SendMaskKey()
	{
		INPUT[] v = { Key(VK_UNASSIGNED, false, false), Key(VK_UNASSIGNED, true, false) };
		SendInput((uint)v.Length, v, Marshal.SizeOf<INPUT>());
	}

	/// <summary>If the window's menu is open anyway, closes it so the typing
	/// goes into the window rather than choosing menu items.</summary>
	private static void CloseMenu(IntPtr hTarget)
	{
		uint uThread = GetWindowThreadProcessId(hTarget, out _);
		var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
		if(!GetGUIThreadInfo(uThread, ref gti) || (gti.flags & GUI_INMENUMODE) == 0) return;
		for(int i = 0; i < 3 && GetGUIThreadInfo(uThread, ref gti) && (gti.flags & GUI_INMENUMODE) != 0; ++i)
		{
			SendKey(0x1B, AtMods.None, false); // Escape, one menu level each
			Thread.Sleep(30);
		}
	}

	/// <summary>The file name of the program the window belongs to
	/// ("msedge.exe"), or empty if it can't be found.</summary>
	public static string ProgramName(IntPtr hWnd)
	{
		if(hWnd == IntPtr.Zero) return string.Empty;
		GetWindowThreadProcessId(hWnd, out uint uPid);
		try
		{
			using Process p = Process.GetProcessById((int)uPid);
			return p.ProcessName + ".exe";
		}
		catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return string.Empty; }
	}

	private static readonly HashSet<string> g_setBrowsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "vivaldi.exe", "opera.exe", "chromium.exe", "librewolf.exe",
		"waterfox.exe", "floorp.exe", "zen.exe", "arc.exe", "thorium.exe"
	};

	/// <summary>True if the window is a web browser's.</summary>
	public static bool IsBrowser(IntPtr hWnd) => g_setBrowsers.Contains(ProgramName(hWnd));

	/// <summary>True if the window belongs to Lockwren itself.</summary>
	public static bool IsLockwren(IntPtr hWnd) => hWnd != IntPtr.Zero && IsOwn(hWnd);

	private static async Task<string?> TypeCoreAsync(IntPtr hTarget, PwEntry pe, List<AtAction> l)
	{
		if(!IsWindow(hTarget)) return T("The window to type into has closed.");
		if(IsIconic(hTarget)) ShowWindow(hTarget, SW_RESTORE);
		SetForegroundWindow(hTarget);

		return await Task.Run(() =>
		{
			// Wait for the window to be in front, and for keys still held from
			// the shortcut (Ctrl of Ctrl+V) to be let go
			var sw = Stopwatch.StartNew();
			while(GetForegroundWindow() != hTarget || ModifiersDown())
			{
				if(sw.ElapsedMilliseconds > 3000)
					return GetForegroundWindow() != hTarget ? T("Couldn't bring the window to the front.") : T("Let go of Ctrl, Shift and Alt, then try again.");
				Thread.Sleep(20);
			}
			Thread.Sleep(50);
			// Newer apps (Windows 11 Notepad) show key tips when Alt is let go
			// whatever was pressed with it, and the first letters typed would
			// choose menu items. A key that does nothing, sent now, puts them
			// away; anywhere else it's ignored.
			SendMaskKey();
			Thread.Sleep(30);
			CloseMenu(hTarget);

			int nDelay = DefaultKeyDelayMs;
			foreach(AtAction a in l)
			{
				if(g_bCancel) return Cancelled;
				if(GetForegroundWindow() != hTarget) return Stopped;
				switch(a.Kind)
				{
					case AtKind.Text:
						if(TypeChars(a.Text.AsSpan(), hTarget, nDelay) is string s1) return s1;
						break;
					case AtKind.Field:
						char[] v = AutoTypeSequence.ReadField(pe, a.Text);
						try
						{
							if(AutoTypeSequence.IsSingleLineField(a.Text) && v.Any(char.IsControl))
								return LineBreakIn(a.Text);
							if(TypeChars(v, hTarget, nDelay) is string s2) return s2;
						}
						finally { Array.Clear(v); }
						break;
					case AtKind.Key: if(!SendKey(VkFor(a.Key), a.Mods, IsExtended(a.Key))) return Blocked; Thread.Sleep(nDelay); break;
					case AtKind.Char: if(!SendChar(a.Text[0], a.Mods)) return Blocked; Thread.Sleep(nDelay); break;
					case AtKind.Delay:
						for(int t = 0; t < a.Value; t += 50)
						{
							if(g_bCancel) return Cancelled;
							Thread.Sleep(Math.Min(50, a.Value - t));
						}
						break;
					case AtKind.SetDelay: nDelay = a.Value; break;
				}
			}
			return (string?)null;
		});
	}

	/// <summary>Why typing stopped at a single-line field with a line break or tab in it.</summary>
	private static string LineBreakIn(string strField) => strField switch
	{
		PwDefs.UserNameField => T("Stopped: the username has a line break or tab in it, which would be typed as Enter or Tab."),
		PwDefs.PasswordField => T("Stopped: the password has a line break or tab in it, which would be typed as Enter or Tab."),
		PwDefs.UrlField => T("Stopped: the website has a line break or tab in it, which would be typed as Enter or Tab."),
		_ => T("Stopped: the title has a line break or tab in it, which would be typed as Enter or Tab.")
	};

	/// <summary>Null when typed, else why it stopped.</summary>
	private static string? TypeChars(ReadOnlySpan<char> s, IntPtr hTarget, int nDelay)
	{
		for(int i = 0; i < s.Length; ++i)
		{
			if(g_bCancel) return Cancelled;
			if(GetForegroundWindow() != hTarget) return Stopped;
			char c = s[i];
			bool bSent;
			if(c == '\n') bSent = SendKey(VK_RETURN, AtMods.None, false);
			else if(c == '\r') bSent = (i + 1 < s.Length && s[i + 1] == '\n') || SendKey(VK_RETURN, AtMods.None, false);
			else if(c == '\t') bSent = SendKey(VK_TAB, AtMods.None, false);
			else
			{
				INPUT[] v =
				{
					Unicode(c, false), Unicode(c, true)
				};
				bSent = SendInput((uint)v.Length, v, Marshal.SizeOf<INPUT>()) == v.Length;
				Array.Clear(v);
			}
			if(!bSent) return Blocked;
			if(nDelay > 0) Thread.Sleep(nDelay);
		}
		return null;
	}

	/// <summary>A character with modifiers, such as ^a: sent as the key that
	/// makes it on the current layout.</summary>
	private static bool SendChar(char c, AtMods mods)
	{
		short s = VkKeyScanW(c);
		if(s == -1) return TypeChars(c.ToString().AsSpan(), GetForegroundWindow(), 0) == null;
		AtMods m = mods;
		if((s & 0x100) != 0) m |= AtMods.Shift;
		if((s & 0x200) != 0) m |= AtMods.Ctrl;
		if((s & 0x400) != 0) m |= AtMods.Alt;
		return SendKey((ushort)(s & 0xFF), m, false);
	}

	private static bool SendKey(ushort vk, AtMods mods, bool bExtended)
	{
		var l = new List<INPUT>();
		if(mods.HasFlag(AtMods.Ctrl)) l.Add(Key(VK_CONTROL, false, false));
		if(mods.HasFlag(AtMods.Alt)) l.Add(Key(VK_MENU, false, false));
		if(mods.HasFlag(AtMods.Shift)) l.Add(Key(VK_SHIFT, false, false));
		l.Add(Key(vk, false, bExtended));
		l.Add(Key(vk, true, bExtended));
		if(mods.HasFlag(AtMods.Shift)) l.Add(Key(VK_SHIFT, true, false));
		if(mods.HasFlag(AtMods.Alt)) l.Add(Key(VK_MENU, true, false));
		if(mods.HasFlag(AtMods.Ctrl)) l.Add(Key(VK_CONTROL, true, false));
		INPUT[] v = l.ToArray();
		return SendInput((uint)v.Length, v, Marshal.SizeOf<INPUT>()) == v.Length;
	}

	private static bool ModifiersDown() =>
		new[] { VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);

	private static ushort VkFor(AtKey k) => k switch
	{
		AtKey.Tab => VK_TAB, AtKey.Enter => VK_RETURN, AtKey.Space => 0x20, AtKey.Backspace => 0x08,
		AtKey.Delete => 0x2E, AtKey.Insert => 0x2D, AtKey.Escape => 0x1B, AtKey.Home => 0x24, AtKey.End => 0x23,
		AtKey.PageUp => 0x21, AtKey.PageDown => 0x22, AtKey.Up => 0x26, AtKey.Down => 0x28, AtKey.Left => 0x25,
		AtKey.Right => 0x27,
		_ => (ushort)(0x70 + (k - AtKey.F1)) // F1–F16
	};

	private static bool IsExtended(AtKey k) => k is AtKey.Delete or AtKey.Insert or AtKey.Home or AtKey.End or
		AtKey.PageUp or AtKey.PageDown or AtKey.Up or AtKey.Down or AtKey.Left or AtKey.Right;

	private static INPUT Key(ushort vk, bool bUp, bool bExtended) => new INPUT
	{
		type = INPUT_KEYBOARD,
		u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = (bUp ? KEYEVENTF_KEYUP : 0) | (bExtended ? KEYEVENTF_EXTENDEDKEY : 0) } }
	};

	private static INPUT Unicode(char c, bool bUp) => new INPUT
	{
		type = INPUT_KEYBOARD,
		u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE | (bUp ? KEYEVENTF_KEYUP : 0) } }
	};

	// ---- Win32 -----------------------------------------------------------

	private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
	private const uint WINEVENT_OUTOFCONTEXT = 0;
	private const int SW_RESTORE = 9;
	private const uint INPUT_KEYBOARD = 1;
	private const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;
	private const ushort VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

	private const ushort VK_UNASSIGNED = 0xE8;
	private const uint GUI_INMENUMODE = 0x4;

	[StructLayout(LayoutKind.Sequential)]
	private struct RECT { public int left, top, right, bottom; }
	[StructLayout(LayoutKind.Sequential)]
	private struct GUITHREADINFO
	{
		public int cbSize; public uint flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
		public RECT rcCaret;
	}
	[DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO gti);

	private delegate void WinEventProc(IntPtr hHook, uint uEvent, IntPtr hWnd, int idObject, int idChild, uint uThread, uint uTime);

	[StructLayout(LayoutKind.Sequential)]
	private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
	[StructLayout(LayoutKind.Sequential)]
	private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
	[StructLayout(LayoutKind.Explicit)]
	private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
	[StructLayout(LayoutKind.Sequential)]
	private struct INPUT { public uint type; public InputUnion u; }

	[DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eMin, uint eMax, IntPtr hMod, WinEventProc proc, uint pid, uint tid, uint flags);
	[DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
	[DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
	[DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
	[DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
	[DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
	[DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int n);
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint uPid);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder sb, int n);
	[DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr hWnd);
	[DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] v, int cb);
	[DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanW(char c);
}
