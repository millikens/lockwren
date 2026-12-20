using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// Copies secrets and clears them from the clipboard after a delay, but
/// only if the clipboard still holds what this app put there. All copying in
/// the app goes through here, including Ctrl+C in text boxes.
/// </summary>
public sealed class SecureClipboard
{
	public const int ClearAfterSeconds = 12;

	private readonly DispatcherTimer m_timer;
	private TopLevel? m_top;
	private int m_nSecondsLeft;
	private string m_strWhat = string.Empty;
	private uint m_uWinSequence;

	// Recognises our text without keeping it (HMAC of its UTF-16 bytes)
	private static readonly byte[] g_pbTagKey = RandomNumberGenerator.GetBytes(32);
	private byte[]? m_pbOwnTag;

	public static SecureClipboard Instance { get; } = new SecureClipboard();

	/// <summary>Status text to show, or null when nothing is pending.</summary>
	public event Action<string?>? StatusChanged;

	/// <summary>False while StatusChanged only counts down the seconds of a
	/// copy already reported, which screen readers shouldn't say each time.</summary>
	public bool IsNewStatus { get; private set; }

	private SecureClipboard()
	{
		m_timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
		m_timer.Tick += async (s, e) =>
		{
			if(--m_nSecondsLeft > 0) { Report(false); return; }
			if(!await ClearAsync()) m_timer.Start(); // Clipboard busy: try again in a second
		};
	}

	public bool IsPending => m_timer.IsEnabled;

	/// <summary>Sends copy and cut in every text box through this class.</summary>
	public static void RouteTextBoxes()
	{
		TextBox.CopyingToClipboardEvent.AddClassHandler<TextBox>((tb, e) => { e.Handled = true; CopySelection(tb, false); });
		TextBox.CuttingToClipboardEvent.AddClassHandler<TextBox>((tb, e) => { e.Handled = true; CopySelection(tb, true); });
		SelectableTextBlock.CopyingToClipboardEvent.AddClassHandler<SelectableTextBlock>((tb, e) =>
		{
			e.Handled = true;
			if(TopLevel.GetTopLevel(tb) is TopLevel top && !string.IsNullOrEmpty(tb.SelectedText))
				_ = Instance.CopyAsync(top, tb.SelectedText, T("Text"));
		});
	}

	private static async void CopySelection(TextBox tb, bool bCut)
	{
		if(tb.PasswordChar != default || TopLevel.GetTopLevel(tb) is not TopLevel top) return;
		string str = tb.SelectedText;
		if(string.IsNullOrEmpty(str)) return;
		// Cut removes the text only once it is safely on the clipboard
		if(await Instance.CopyAsync(top, str, T("Text")) && bCut && !tb.IsReadOnly) tb.SelectedText = string.Empty;
	}

	/// <summary>Returns false, with nothing copied, if the clipboard can't be
	/// used or (on Windows) can't be told to keep the text out of its history.</summary>
	public async Task<bool> CopyAsync(TopLevel top, string strText, string strWhat)
	{
		// A popup such as the password generator can close before the text is cleared
		if(top is not Window && Avalonia.Application.Current?.ApplicationLifetime is
			Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: Window wMain })
			top = wMain;

		uint uSequence = 0;
		byte[]? pbTag = null;
		if(OperatingSystem.IsWindows())
		{
			IntPtr hWnd = top.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
			if(!WinClipboard.TrySetText(hWnd, strText, out uSequence)) return Failed(strWhat);
		}
		else if(OperatingSystem.IsMacOS())
		{
			// Written directly, so it stays on this Mac (no Universal Clipboard)
			if(!MacNative.TrySetClipboardText(strText)) return Failed(strWhat);
		}
		else
		{
			IClipboard? cb = top.Clipboard;
			if(cb == null) return Failed(strWhat);
			try { await cb.SetDataAsync(Concealed(strText)); }
			catch(Exception) { return Failed(strWhat); }
		}
		pbTag = Tag(strText);

		m_top = top;
		m_uWinSequence = uSequence;
		m_pbOwnTag = pbTag;
		m_strWhat = strWhat;
		m_nSecondsLeft = ClearAfterSeconds;
		m_timer.Stop();
		m_timer.Start();
		Report(true);
		return true;
	}

	private bool Failed(string strWhat)
	{
		IsNewStatus = true;
		StatusChanged?.Invoke(T("{0} not copied: another program is using the clipboard. Try again.", strWhat));
		return false;
	}

	private static byte[] Tag(string str)
	{
		byte[] pb = Encoding.Unicode.GetBytes(str);
		try { return Tag(pb); }
		finally { CryptographicOperations.ZeroMemory(pb); }
	}

	private static byte[] Tag(byte[] pbUtf16) => HMACSHA256.HashData(g_pbTagKey, pbUtf16);

	/// <summary>The text, marked for clipboard managers that honour it (KDE's
	/// Klipper) as a secret to leave out of their history. macOS has its own
	/// way: MacNative.TrySetClipboardText.</summary>
	private static DataTransfer Concealed(string strText)
	{
		var item = new DataTransferItem();
		item.SetText(strText);
		item.Set(DataFormat.CreateBytesPlatformFormat("x-kde-passwordManagerHint"), Encoding.ASCII.GetBytes("secret"));
		var dt = new DataTransfer();
		dt.Add(item);
		return dt;
	}

	/// <summary>Clears the clipboard now if it still holds our text. Returns
	/// false if that has to be tried again.</summary>
	public async Task<bool> ClearAsync()
	{
		m_timer.Stop();
		TopLevel? top = m_top;

		try
		{
			if(m_uWinSequence != 0 && OperatingSystem.IsWindows())
			{
				byte[]? pbTag = m_pbOwnTag;
				if(!WinClipboard.ClearIfOurs(top?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero, m_uWinSequence,
					pb => pbTag != null && CryptographicOperations.FixedTimeEquals(Tag(pb), pbTag))) return false;
			}
			else if(m_pbOwnTag != null && top?.Clipboard != null)
			{
				string? strNow = await top.Clipboard.TryGetTextAsync();
				if(strNow != null && CryptographicOperations.FixedTimeEquals(Tag(strNow), m_pbOwnTag))
					await top.Clipboard.ClearAsync();
			}
		}
		catch(Exception) { return false; }

		m_pbOwnTag = null;
		m_uWinSequence = 0;
		StatusChanged?.Invoke(null);
		return true;
	}

	/// <summary>Clears the clipboard before locking or closing: a few tries,
	/// then (while the app keeps running) the timer carries on.</summary>
	public async Task ClearNowAsync()
	{
		for(int i = 0; i < 5; ++i)
		{
			if(await ClearAsync()) return;
			await Task.Delay(200);
		}
		m_nSecondsLeft = 1;
		m_timer.Start();
	}

	private void Report(bool bNew)
	{
		IsNewStatus = bNew;
		StatusChanged?.Invoke(T("{0} copied · clipboard clears in {1} s", m_strWhat, m_nSecondsLeft));
	}
}
