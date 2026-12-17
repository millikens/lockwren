using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;

namespace KeePassAvalonia.Services;

/// <summary>
/// Copies secrets and clears them from the clipboard after a delay, but
/// only if the clipboard still holds what this app put there.
/// </summary>
public sealed class SecureClipboard
{
	public const int ClearAfterSeconds = 12;

	private readonly DispatcherTimer m_timer;
	private TopLevel? m_top;
	private int m_nSecondsLeft;
	private string m_strWhat = string.Empty;
	private uint m_uWinSequence;
	private string? m_strOwnText; // Non-Windows only: needed to recognise our text

	public static SecureClipboard Instance { get; } = new SecureClipboard();

	/// <summary>Status text to show, or null when nothing is pending.</summary>
	public event Action<string?>? StatusChanged;

	private SecureClipboard()
	{
		m_timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
		m_timer.Tick += async (s, e) =>
		{
			if(--m_nSecondsLeft > 0) { Report(); return; }
			await ClearAsync();
		};
	}

	public bool IsPending => m_timer.IsEnabled;

	public async Task CopyAsync(TopLevel top, string strText, string strWhat)
	{
		m_top = top;
		m_strOwnText = null;
		m_uWinSequence = 0;

		bool bDone = false;
		if(OperatingSystem.IsWindows())
		{
			IntPtr hWnd = top.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
			bDone = WinClipboard.TrySetText(hWnd, strText, out m_uWinSequence);
		}

		if(!bDone)
		{
			IClipboard? cb = top.Clipboard;
			if(cb == null) return;
			await cb.SetTextAsync(strText);
			m_strOwnText = strText;
		}

		m_strWhat = strWhat;
		m_nSecondsLeft = ClearAfterSeconds;
		m_timer.Stop();
		m_timer.Start();
		Report();
	}

	/// <summary>Clears the clipboard now if it still holds our text.</summary>
	public async Task ClearAsync()
	{
		m_timer.Stop();
		TopLevel? top = m_top;

		try
		{
			if(m_uWinSequence != 0 && OperatingSystem.IsWindows())
			{
				if(WinClipboard.GetClipboardSequenceNumber() == m_uWinSequence)
					WinClipboard.Clear(top?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
			}
			else if(m_strOwnText != null && top?.Clipboard != null)
			{
				string? strNow = await top.Clipboard.TryGetTextAsync();
				if(strNow == m_strOwnText) await top.Clipboard.ClearAsync();
			}
		}
		catch(Exception) { } // Clipboard busy or gone; nothing else to do
		finally
		{
			m_strOwnText = null;
			m_uWinSequence = 0;
			StatusChanged?.Invoke(null);
		}
	}

	private void Report() =>
		StatusChanged?.Invoke($"{m_strWhat} copied · clipboard clears in {m_nSecondsLeft} s");
}
