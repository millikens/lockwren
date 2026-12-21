using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Threading;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using static Lockwren.Services.Lang;

namespace Lockwren;

/// <summary>The global auto-type shortcut (Windows).</summary>
public partial class MainWindow
{
	/// <summary>How long a press made while locked waits for the unlock.
	/// Much later, typing a password would come as a surprise.</summary>
	private static readonly TimeSpan PendingAutoTypeLimit = TimeSpan.FromMinutes(2);

	private IntPtr m_hPendingAutoType;
	private DateTime m_dtPendingAutoType;
	private string? m_strHotkeyProblem;

	[SupportedOSPlatform("windows")]
	private void RegisterAutoTypeHotkey()
	{
		string strHotkey = m_settings.AutoTypeHotkey?.Trim() ?? string.Empty;
		if(strHotkey.Length == 0) return;
		m_strHotkeyProblem = WinHotkey.Register(this, strHotkey, h => Dispatcher.UIThread.Post(() => _ = OnAutoTypeHotkeyAsync(h)));
		if(m_strHotkeyProblem != null && m_vm != null) m_vm.StatusMessage = m_strHotkeyProblem;
	}

	/// <summary>Shown once a database is open, where there's a status line.</summary>
	private void ReportHotkeyProblem(DatabaseViewModel vm)
	{
		if(m_strHotkeyProblem == null) return;
		vm.StatusMessage = m_strHotkeyProblem;
		m_strHotkeyProblem = null;
	}

	[SupportedOSPlatform("windows")]
	private async Task OnAutoTypeHotkeyAsync(IntPtr hTarget)
	{
		if(WinAutoType.IsTyping || m_nBusy > 0 || OwnedWindows.Count > 0) return;
		if(hTarget == IntPtr.Zero || WinAutoType.IsLockwren(hTarget))
		{
			BringToFront();
			if(m_vm != null && m_cover == null)
				m_vm.StatusMessage = T("Press {0} in the window you want to type into.", m_settings.AutoTypeHotkey);
			return;
		}
		if(m_vm == null || m_cover != null || m_view == null)
		{
			// Unlock first, then carry on
			m_hPendingAutoType = hTarget;
			m_dtPendingAutoType = DateTime.UtcNow;
			BringToFront();
			return;
		}
		await AutoTypeMatchingAsync(m_vm, m_view, hTarget);
	}

	/// <summary>After an unlock, types into the window the shortcut was
	/// pressed in, if that was recent.</summary>
	private void ContinuePendingAutoType()
	{
		if(!OperatingSystem.IsWindows()) return;
		IntPtr h = m_hPendingAutoType;
		m_hPendingAutoType = IntPtr.Zero;
		if(h == IntPtr.Zero || DateTime.UtcNow - m_dtPendingAutoType > PendingAutoTypeLimit || !WinAutoType.Exists(h)) return;
		Dispatcher.UIThread.Post(() =>
		{
			if(OperatingSystem.IsWindows() && m_vm != null && m_view != null && m_cover == null) _ = AutoTypeMatchingAsync(m_vm, m_view, h);
		}, DispatcherPriority.Background);
	}

	/// <summary>Types the entry that fits the window; lFound gives the
	/// candidates when they were found another way (a browser's site), and
	/// those are always asked about.</summary>
	[SupportedOSPlatform("windows")]
	private async Task AutoTypeMatchingAsync(DatabaseViewModel vm, DatabaseView view, IntPtr hTarget, List<AutoTypeCandidate>? lFound = null)
	{
		string strTitle = WinAutoType.GetWindowTitle(hTarget);
		// Every open database (issue #29)
		List<AutoTypeCandidate> l = lFound ?? OpenVms.SelectMany(v => AutoTypeMatch.Find(v.Database, strTitle)).ToList();
		if(l.Count == 0)
		{
			BringToFront();
			vm.StatusMessage = T("No entry matches “{0}”. Select one and use Auto-type.", strTitle);
			return;
		}

		AutoTypeCandidate? c = l.Count == 1 && l[0].TypeWithoutAsking(m_autoTypeTrust) ? l[0] : null;
		if(c == null)
		{
			BringToFront();
			c = await AutoTypePickDialog.ShowAsync(this, strTitle, WinAutoType.ProgramName(hTarget), l, m_autoTypeTrust, DatabaseLabel);
			if(c == null || m_vm != vm || m_view != view || m_cover != null) return; // Cancelled, or locked meanwhile
			if(!WinAutoType.Exists(hTarget)) { vm.StatusMessage = T("The window to type into has closed."); return; }
			if(WinAutoType.GetWindowTitle(hTarget) != strTitle)
			{
				vm.StatusMessage = T("Nothing typed: the window changed while you were choosing. Try again.");
				return;
			}
		}
		if(!WinAutoType.Exists(hTarget)) { vm.StatusMessage = T("The window to type into has closed."); return; }
		await view.TypeIntoAsync(hTarget, c.Entry, c.Sequence);
	}

	private void BringToFront()
	{
		if(WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
		Activate();
	}
}
