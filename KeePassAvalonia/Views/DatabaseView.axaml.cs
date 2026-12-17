using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using KeePassAvalonia.Services;
using KeePassAvalonia.ViewModels;
using KeePassLib;

namespace KeePassAvalonia.Views;

public partial class DatabaseView : UserControl
{
	private readonly DatabaseViewModel? m_vm;

	public event Func<Task<bool>>? LockRequested;

	public DatabaseView() { InitializeComponent(); }

	public DatabaseView(DatabaseViewModel vm)
	{
		InitializeComponent();
		m_vm = vm;
		DataContext = vm;
		SearchIcon.Data = Icons.Search;

		AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
		AttachedToVisualTree += (_, _) =>
		{
			SecureClipboard.Instance.StatusChanged += OnClipboardStatus;
			EntryList.Focus();
		};
		DetachedFromVisualTree += (_, _) => SecureClipboard.Instance.StatusChanged -= OnClipboardStatus;
	}

	private Window? Owner => TopLevel.GetTopLevel(this) as Window;
	private EntryItem? Selected => m_vm?.SelectedEntry;

	private void OnClipboardStatus(string? strStatus)
	{
		if(m_vm != null) m_vm.StatusMessage = strStatus;
	}

	private void ShowStatus(string strMessage)
	{
		if(m_vm != null && !SecureClipboard.Instance.IsPending) m_vm.StatusMessage = strMessage;
	}

	private async void OnPreviewKeyDown(object? sender, KeyEventArgs e)
	{
		bool bCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
		bool bInText = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;

		if(bCtrl)
		{
			switch(e.Key)
			{
				case Key.F: SearchBox.Focus(); SearchBox.SelectAll(); break;
				case Key.N: OnNewEntry(this, e); break;
				case Key.B: await CopyUserNameAsync(); break;
				case Key.C when !bInText: await CopyPasswordAsync(); break;
				case Key.U: await OpenUrlAsync(); break;
				case Key.S: await SaveAsync(); break;
				case Key.L: if(LockRequested != null) await LockRequested(); break;
				default: return;
			}
			e.Handled = true;
			return;
		}

		if(e.Key == Key.Escape && SearchBox.IsFocused && m_vm != null)
		{
			m_vm.SearchText = string.Empty;
			EntryList.Focus();
			e.Handled = true;
		}
		else if(e.Key == Key.Down && SearchBox.IsFocused)
		{
			EntryList.Focus();
			e.Handled = true;
		}
		else if(!bInText && e.Key == Key.Enter && Selected != null) { OnEdit(this, e); e.Handled = true; }
		else if(!bInText && e.Key == Key.Delete && Selected != null) { OnDelete(this, e); e.Handled = true; }
	}

	private void OnCopyUserName(object? sender, RoutedEventArgs e) => _ = CopyUserNameAsync();
	private void OnCopyPassword(object? sender, RoutedEventArgs e) => _ = CopyPasswordAsync();
	private void OnOpenUrl(object? sender, RoutedEventArgs e) => _ = OpenUrlAsync();
	private void OnSave(object? sender, RoutedEventArgs e) => _ = SaveAsync();
	private void OnLock(object? sender, RoutedEventArgs e) => LockRequested?.Invoke();

	private async void OnCopyUrl(object? sender, RoutedEventArgs e)
	{
		if(Selected != null) await CopyAsync(Selected.Url, "Website");
	}

	private async Task CopyUserNameAsync()
	{
		if(Selected != null) await CopyAsync(Selected.UserName, "Username");
	}

	private async Task CopyPasswordAsync()
	{
		if(Selected == null) return;
		await CopyAsync(Selected.Entry.Strings.ReadSafe(PwDefs.PasswordField), "Password");
	}

	private async Task CopyAsync(string strText, string strWhat)
	{
		TopLevel? top = TopLevel.GetTopLevel(this);
		if(top == null) return;
		if(string.IsNullOrEmpty(strText)) { ShowStatus($"This entry has no {strWhat.ToLowerInvariant()}."); return; }
		await SecureClipboard.Instance.CopyAsync(top, strText, strWhat);
	}

	private async Task OpenUrlAsync()
	{
		if(Selected == null) return;
		string strUrl = Selected.Url.Trim();
		if(strUrl.Length == 0) { ShowStatus("This entry has no website."); return; }
		if(!strUrl.Contains("://")) strUrl = "https://" + strUrl;

		// Only web links: KeePass URL fields can also hold commands (cmd://)
		if(!Uri.TryCreate(strUrl, UriKind.Absolute, out Uri? u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
		{
			ShowStatus("Only http and https links open from here; copy the address instead.");
			return;
		}

		TopLevel? top = TopLevel.GetTopLevel(this);
		if(top != null) await top.Launcher.LaunchUriAsync(u);
	}

	private async Task SaveAsync()
	{
		if(m_vm == null || !m_vm.IsModified) return;
		try
		{
			await m_vm.SaveAsync();
			ShowStatus("Saved.");
		}
		catch(Exception ex)
		{
			if(Owner != null) await Dialogs.ShowErrorAsync(Owner, "Couldn't save", ex.Message);
		}
	}

	private void OnEntryDoubleTapped(object? sender, TappedEventArgs e) => OnEdit(sender, e);

	private async void OnNewEntry(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null || Owner == null) return;
		var w = new EntryEditorWindow(m_vm.Database, null, m_vm.TargetGroup);
		if(await w.ShowDialog<bool>(Owner)) AfterEdit(w.ResultEntry);
	}

	private async void OnEdit(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null || Owner == null || Selected == null) return;
		var w = new EntryEditorWindow(m_vm.Database, Selected.Entry, m_vm.TargetGroup);
		if(await w.ShowDialog<bool>(Owner)) AfterEdit(w.ResultEntry);
	}

	private void AfterEdit(PwEntry? pe)
	{
		if(m_vm == null) return;
		m_vm.IsModified = true;
		m_vm.Reload();
		EntryItem? item = pe != null ? m_vm.Entries.FirstOrDefault(i => i.Entry == pe) : null;
		if(item != null) m_vm.SelectedEntry = item;
		EntryList.Focus();
	}

	private async void OnDelete(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null || Owner == null || Selected == null) return;
		EntryItem item = Selected;

		bool bPermanent = !m_vm.Database.RecycleBinEnabled || item.IsRecycled;
		if(bPermanent)
		{
			string? strChoice = await Dialogs.AskAsync(Owner, "Delete permanently?",
				$"“{item.Title}” will be deleted for good when you save. This can't be undone.", "Delete", "Cancel");
			if(strChoice != "Delete") return;
		}

		m_vm.DeleteEntry(item);
		ShowStatus(bPermanent ? $"Deleted “{item.Title}”." : $"Moved “{item.Title}” to the recycle bin.");
		EntryList.Focus();
	}
}
