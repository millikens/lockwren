using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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
		NewGroupIcon.Data = Icons.Plus;

		AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

		// Drag entries onto sidebar groups (handledEventsToo: the list items
		// handle pointer presses for selection themselves)
		EntryList.AddHandler(PointerPressedEvent, OnEntryPointerPressed, RoutingStrategies.Tunnel, true);
		EntryList.AddHandler(PointerMovedEvent, OnEntryPointerMoved, RoutingStrategies.Tunnel, true);
		EntryList.AddHandler(PointerReleasedEvent, OnEntryPointerReleased, RoutingStrategies.Tunnel, true);
		EntryList.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct, true);

		AttachedToVisualTree += (_, _) =>
		{
			SecureClipboard.Instance.StatusChanged += OnClipboardStatus;
			EntryList.Focus();
		};
		DetachedFromVisualTree += (_, _) => SecureClipboard.Instance.StatusChanged -= OnClipboardStatus;
	}

	// ---- Drag and drop -------------------------------------------------

	private const double DragThreshold = 6;
	private EntryItem? m_dragItem;
	private Point m_ptDragStart;
	private bool m_bDragging;
	private IPointer? m_pointer;
	private NavItem? m_navDrop;

	private void OnEntryPointerPressed(object? sender, PointerPressedEventArgs e)
	{
		m_dragItem = null;
		if(!e.GetCurrentPoint(EntryList).Properties.IsLeftButtonPressed) return;

		ListBoxItem? lbi = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true);
		m_dragItem = lbi?.DataContext as EntryItem;
		m_ptDragStart = e.GetPosition(this);
	}

	private void OnEntryPointerMoved(object? sender, PointerEventArgs e)
	{
		if(m_dragItem == null) return;

		if(!m_bDragging)
		{
			if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { m_dragItem = null; return; }
			Point pt = e.GetPosition(this);
			if(Math.Abs(pt.X - m_ptDragStart.X) < DragThreshold && Math.Abs(pt.Y - m_ptDragStart.Y) < DragThreshold) return;

			m_bDragging = true;
			m_pointer = e.Pointer;
			e.Pointer.Capture(EntryList); // Keep getting moves outside the list
			DragGhostText.Text = m_dragItem.Title;
			DragGhostInitial.Text = m_dragItem.Initial;
			DragGhostAvatar.Background = m_dragItem.AvatarBrush;
			DragGhost.IsVisible = true;
		}

		Point ptLayer = e.GetPosition(DragLayer);
		Canvas.SetLeft(DragGhost, ptLayer.X + 14);
		Canvas.SetTop(DragGhost, ptLayer.Y + 10);
		SetDropTarget(FindDropTarget(e.GetPosition(NavList)));
		e.Handled = true;
	}

	private void OnEntryPointerReleased(object? sender, PointerReleasedEventArgs e)
	{
		if(!m_bDragging) { m_dragItem = null; return; }

		EntryItem? item = m_dragItem;
		NavItem? nav = m_navDrop;
		e.Pointer.Capture(null); // Raises capture lost, which ends the drag
		EndDrag();
		e.Handled = true;

		if(item != null && nav != null) DropEntry(item, nav);
	}

	private NavItem? FindDropTarget(Point ptInNav)
	{
		if(m_dragItem == null || ptInNav.X < 0 || ptInNav.Y < 0 ||
			ptInNav.X > NavList.Bounds.Width || ptInNav.Y > NavList.Bounds.Height) return null;

		ListBoxItem? lbi = (NavList.InputHitTest(ptInNav) as Visual)?.FindAncestorOfType<ListBoxItem>(true);
		if(lbi?.DataContext is not NavItem nav || !nav.AcceptsDrop) return null;

		// Dropping where it already is does nothing, so don't offer it
		if(nav.Kind == NavKind.Group && nav.Group == m_dragItem.Entry.ParentGroup) return null;
		if(nav.Kind == NavKind.RecycleBin && m_dragItem.IsRecycled) return null;
		return nav;
	}

	private void SetDropTarget(NavItem? nav)
	{
		if(nav == m_navDrop) return;
		if(m_navDrop != null) m_navDrop.IsDropTarget = false;
		m_navDrop = nav;
		if(nav != null) nav.IsDropTarget = true;
	}

	private void EndDrag()
	{
		if(!m_bDragging) return;
		m_bDragging = false;
		m_dragItem = null;
		m_pointer = null;
		DragGhost.IsVisible = false;
		SetDropTarget(null);
	}

	private void DropEntry(EntryItem item, NavItem nav)
	{
		if(m_vm == null) return;
		if(nav.Kind == NavKind.RecycleBin)
		{
			m_vm.DeleteEntry(item);
			ShowStatus($"Moved “{item.Title}” to the recycle bin.");
		}
		else if(nav.Group != null)
		{
			m_vm.MoveEntry(item, nav.Group);
			ShowStatus($"Moved “{item.Title}” to {nav.Label}.");
		}
		EntryList.Focus();
	}

	// --------------------------------------------------------------------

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

		if(e.Key == Key.Escape && m_bDragging)
		{
			m_navDrop = null;
			m_pointer?.Capture(null); // Ends the drag without dropping
			e.Handled = true;
		}
		else if(e.Key == Key.Escape && SearchBox.IsFocused && m_vm != null)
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

	// ---- Groups --------------------------------------------------------

	/// <summary>New groups go inside the selected group, or at the top level.</summary>
	private void OnNewGroup(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null) return;
		NavItem? nav = m_vm.SelectedNav;
		_ = NewGroupAsync(nav?.Kind == NavKind.Group && nav.Group != null ? nav.Group : m_vm.Database.RootGroup);
	}

	private async Task NewGroupAsync(PwGroup pgParent)
	{
		if(m_vm == null || Owner == null) return;
		bool bTop = pgParent == m_vm.Database.RootGroup;
		string? strName = await Dialogs.PromptAsync(Owner, "New group",
			bTop ? "Name" : $"Name (inside {pgParent.Name})", "New group", "Create");
		if(strName == null) return;

		m_vm.AddGroup(pgParent, strName);
		ShowStatus($"Created group “{strName}”.");
	}

	private async Task RenameGroupAsync(PwGroup pg)
	{
		if(m_vm == null || Owner == null) return;
		string? strName = await Dialogs.PromptAsync(Owner, "Rename group", "Name", pg.Name, "Rename");
		if(strName == null) return;
		m_vm.RenameGroup(pg, strName);
	}

	private async Task DeleteGroupAsync(PwGroup pg)
	{
		if(m_vm == null || Owner == null) return;
		uint uEntries = pg.GetEntriesCount(true);
		uint uGroups = (uint)pg.GetGroups(true).UCount;
		var lParts = new List<string>();
		if(uEntries > 0) lParts.Add(uEntries == 1 ? "1 entry" : $"{uEntries} entries");
		if(uGroups > 0) lParts.Add(uGroups == 1 ? "1 group" : $"{uGroups} groups");
		string strContents = lParts.Count > 0 ? " and the " + string.Join(" and ", lParts) + " in it" : string.Empty;

		bool bPermanent = m_vm.IsGroupDeletePermanent(pg);
		string strMessage = bPermanent
			? $"“{pg.Name}”{strContents} will be deleted for good when you save. This can't be undone."
			: $"“{pg.Name}”{strContents} will be moved to the recycle bin.";
		string? strChoice = await Dialogs.AskAsync(Owner, bPermanent ? "Delete group permanently?" : "Delete group?",
			strMessage, "Delete", "Cancel");
		if(strChoice != "Delete") return;

		m_vm.DeleteGroup(pg);
		ShowStatus(bPermanent ? $"Deleted group “{pg.Name}”." : $"Moved group “{pg.Name}” to the recycle bin.");
	}

	private void OnNavContextRequested(object? sender, ContextRequestedEventArgs e)
	{
		if(m_vm == null) return;
		NavItem? nav = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as NavItem;
		PwGroup pgRoot = m_vm.Database.RootGroup;

		var menu = new ContextMenu();
		void Add(string strHeader, Func<Task> f, bool bEnabled = true)
		{
			var mi = new MenuItem { Header = strHeader, IsEnabled = bEnabled };
			mi.Click += (_, _) => _ = f();
			menu.Items.Add(mi);
		}

		if(nav?.Kind == NavKind.Group && nav.Group != null)
		{
			PwGroup pg = nav.Group;
			m_vm.SelectedNav = nav;
			Add("New group inside…", () => NewGroupAsync(pg));
			Add("Rename…", () => RenameGroupAsync(pg));
			menu.Items.Add(new Separator());
			Add("Delete group…", () => DeleteGroupAsync(pg), pg != pgRoot);
		}
		else Add("New group…", () => NewGroupAsync(pgRoot));

		menu.Open(NavList);
		e.Handled = true;
	}
}
