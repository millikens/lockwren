using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Lockwren.Services;
using Lockwren.ViewModels;
using KeePassLib;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

public partial class DatabaseView : UserControl
{
	private readonly DatabaseViewModel? m_vm;

	public event Func<Task<bool>>? LockRequested;

	/// <summary>Asks what to do about a file that was changed elsewhere;
	/// true if the changes are saved now.</summary>
	public Func<DatabaseViewModel, Task<bool>>? ResolveConflict { get; set; }

	/// <summary>Unusual auto-type sequences accepted on this computer; also
	/// told about ones saved in the editor.</summary>
	public AutoTypeTrust? AutoTypeTrust
	{
		get => DetailsPanel.AutoTypeTrust;
		set => DetailsPanel.AutoTypeTrust = value;
	}

	public bool HasUnsavedEdit => DetailsPanel.HasUnsavedEdit;
	public void CancelEdit() => DetailsPanel.Cancel();

	/// <summary>Before the lock screen covers this view.</summary>
	public void HideSecrets()
	{
		m_pointer?.Capture(null);
		DetailsPanel.HideSecrets();
	}

	public DatabaseView() { InitializeComponent(); }

	public DatabaseView(DatabaseViewModel vm)
	{
		InitializeComponent();
		m_vm = vm;
		DataContext = vm;
		SearchIcon.Data = Icons.Search;
		NewGroupIcon.Data = Icons.Plus;
		CommandBar.SizeChanged += (_, _) => FitCommandBar();
		AutoTypeButton.IsVisible = OperatingSystem.IsWindows(); // Windows only so far

		// Typing a name jumps to it; the list's headings are passed over
		TypeToFind.Attach(NavList, o => o is NavItem { IsSelectable: true } n ? n.Label : null);
		TypeToFind.Attach(EntryList);
		NavList.AddHandler(KeyDownEvent, OnNavKeyDown, RoutingStrategies.Tunnel);

		// The details panel shows the selected entry and edits it in place
		ShowSelected();
		vm.PropertyChanged += (_, e) =>
		{
			if(e.PropertyName == nameof(DatabaseViewModel.SelectedEntry)) ShowSelected();
			// "Lock all" and "Search all databases" are longer: refit once they show
			else if(e.PropertyName is nameof(DatabaseViewModel.SearchHint) or nameof(DatabaseViewModel.LockLabel))
				Avalonia.Threading.Dispatcher.UIThread.Post(FitCommandBar, Avalonia.Threading.DispatcherPriority.Loaded);
			// Screen readers say each new notice, but not the clipboard's countdown
			else if(e.PropertyName == nameof(DatabaseViewModel.StatusMessage) && vm.StatusMessage is string strNotice && !m_bCountdown)
				Announcer.Say(ToastText, strNotice, false);
		};
		DetailsPanel.EditRequested += () => OnEdit(this, new RoutedEventArgs());
		DetailsPanel.DeleteRequested += () => OnDelete(this, new RoutedEventArgs());
		DetailsPanel.CopyUserNameRequested += () => _ = CopyUserNameAsync();
		DetailsPanel.CopyPasswordRequested += () => _ = CopyPasswordAsync();
		DetailsPanel.CopyUrlRequested += () => OnCopyUrl(this, new RoutedEventArgs());
		DetailsPanel.OpenUrlRequested += () => _ = OpenUrlAsync();
		DetailsPanel.CopyFieldRequested += (strValue, strName) => _ = CopyAsync(strValue, strName);
		DetailsPanel.StatusRequested += ShowStatus;
		DetailsPanel.Saved += EndEdit;
		DetailsPanel.Cancelled += () => EndEdit(null);
		DetailsPanel.HistoryRequested += ShowHistory;
		DetailsPanel.ConfirmChangedElsewhere = ConfirmChangedElsewhereAsync;

		// Drag entries onto sidebar groups (handledEventsToo: the list items
		// handle pointer presses for selection themselves)
		EntryList.AddHandler(PointerPressedEvent, OnEntryPointerPressed, RoutingStrategies.Tunnel, true);
		EntryList.AddHandler(PointerMovedEvent, OnEntryPointerMoved, RoutingStrategies.Tunnel, true);
		EntryList.AddHandler(PointerReleasedEvent, OnEntryPointerReleased, RoutingStrategies.Tunnel, true);
		EntryList.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct, true);

		// Drag groups to reorder them or put them inside other groups
		NavList.AddHandler(PointerPressedEvent, OnNavPointerPressed, RoutingStrategies.Tunnel, true);
		NavList.AddHandler(PointerMovedEvent, OnNavPointerMoved, RoutingStrategies.Tunnel, true);
		NavList.AddHandler(PointerReleasedEvent, OnNavPointerReleased, RoutingStrategies.Tunnel, true);
		NavList.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct, true);

		AttachedToVisualTree += (_, _) =>
		{
			SecureClipboard.Instance.StatusChanged += OnClipboardStatus;
			TextSize.Changed += OnTextSizeChanged;
			if(OperatingSystem.IsWindows()) WinAutoType.TargetChanged += UpdateAutoTypeTarget;
			// The shortcuts are the window's: they still work when nothing in it has focus
			if(TopLevel.GetTopLevel(this) is Window w)
			{
				m_wActivated = w;
				w.Activated += OnWindowActivated;
				w.AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
			}
			UpdateAutoTypeTarget();
		};
		// Focus once the view is really shown: focus set as it's put in the window
		// is lost, and with nothing focused Ctrl+L and the other keys don't reach it
		Loaded += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(FocusEntries, Avalonia.Threading.DispatcherPriority.Input);
		DetachedFromVisualTree += (_, _) =>
		{
			SecureClipboard.Instance.StatusChanged -= OnClipboardStatus;
			TextSize.Changed -= OnTextSizeChanged;
			if(OperatingSystem.IsWindows()) WinAutoType.TargetChanged -= UpdateAutoTypeTarget;
			// Already detached here, so the window can't be looked up again: without
			// the one remembered, the handler would keep this view (and its
			// database) alive after closing
			if(m_wActivated != null)
			{
				m_wActivated.Activated -= OnWindowActivated;
				m_wActivated.RemoveHandler(KeyDownEvent, OnPreviewKeyDown);
				m_wActivated = null;
			}
		};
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
			DragGhostInitial.IsVisible = m_dragItem.ShowInitial;
			DragGhostIcon.Source = m_dragItem.IconImage;
			DragGhostAvatar.Background = m_dragItem.AvatarBackground;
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
		// Ctrl (Option on a Mac) copies instead, as in a file manager
		bool bCopy = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt);
		e.Pointer.Capture(null); // Raises capture lost, which ends the drag
		EndDrag();
		e.Handled = true;

		if(item != null && nav != null) DropEntry(item, nav, bCopy);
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
		// Only into its own database's recycle bin
		if(nav.Kind == NavKind.RecycleBin && nav.Owner != null && nav.Owner != m_dragItem.Owner) return null;
		if(nav.Kind == NavKind.Database && nav.Slot?.Vm?.Database.RootGroup == m_dragItem.Entry.ParentGroup) return null;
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
		m_dragGroup = null;
		m_pointer = null;
		DragGhost.IsVisible = false;
		DropLine.IsVisible = false;
		m_groupDrop = GroupDrop.None;
		m_groupTarget = null;
		SetDropTarget(null);
	}

	private void ShowGhost(string strText, string strInitial, IBrush brAvatar)
	{
		DragGhostText.Text = strText;
		DragGhostInitial.Text = strInitial;
		DragGhostAvatar.Background = brAvatar;
		DragGhost.IsVisible = true;
	}

	private void MoveGhost(PointerEventArgs e)
	{
		Point ptLayer = e.GetPosition(DragLayer);
		Canvas.SetLeft(DragGhost, ptLayer.X + 14);
		Canvas.SetTop(DragGhost, ptLayer.Y + 10);
	}

	// ---- Dragging groups -----------------------------------------------

	private enum GroupDrop { None, Inside, Before, After, RecycleBin }

	private static readonly IBrush GroupGhostBrush = new SolidColorBrush(Color.Parse("#5B6B80"));
	private NavItem? m_dragGroup;
	private GroupDrop m_groupDrop;
	private NavItem? m_groupTarget;

	private void OnNavPointerPressed(object? sender, PointerPressedEventArgs e)
	{
		m_dragGroup = null;
		if(m_vm == null || !e.GetCurrentPoint(NavList).Properties.IsLeftButtonPressed) return;

		NavItem? nav = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as NavItem;
		if(nav?.Kind != NavKind.Group || nav.Group == null || nav.Group.ParentGroup == null) return;
		m_dragGroup = nav;
		m_ptDragStart = e.GetPosition(this);
	}

	private void OnNavPointerMoved(object? sender, PointerEventArgs e)
	{
		if(m_dragGroup == null) return;

		if(!m_bDragging)
		{
			if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { m_dragGroup = null; return; }
			Point pt = e.GetPosition(this);
			if(Math.Abs(pt.X - m_ptDragStart.X) < DragThreshold && Math.Abs(pt.Y - m_ptDragStart.Y) < DragThreshold) return;

			m_bDragging = true;
			m_pointer = e.Pointer;
			e.Pointer.Capture(NavList);
			string strName = m_dragGroup.Label;
			ShowGhost(strName, strName.Length > 0 ? strName.Substring(0, 1).ToUpperInvariant() : "?", GroupGhostBrush);
		}

		MoveGhost(e);
		UpdateGroupDrop(e.GetPosition(NavList));
		e.Handled = true;
	}

	private void OnNavPointerReleased(object? sender, PointerReleasedEventArgs e)
	{
		if(!m_bDragging || m_dragGroup == null) { m_dragGroup = null; return; }

		NavItem dragged = m_dragGroup;
		NavItem? nav = m_groupTarget;
		GroupDrop mode = m_groupDrop;
		e.Pointer.Capture(null); // Ends the drag
		EndDrag();
		e.Handled = true;

		if(nav != null && mode != GroupDrop.None) DropGroup(dragged, nav, mode);
	}

	/// <summary>Works out where the group would land: the top or bottom edge
	/// of a row puts it before or after that group, the middle puts it inside.</summary>
	private void UpdateGroupDrop(Point ptInNav)
	{
		NavItem? navTarget = null;
		GroupDrop mode = GroupDrop.None;
		ListBoxItem? lbi = null;

		if(m_vm != null && m_dragGroup?.Group is PwGroup pg && ptInNav.X >= 0 && ptInNav.Y >= 0 &&
			ptInNav.X <= NavList.Bounds.Width && ptInNav.Y <= NavList.Bounds.Height)
		{
			lbi = (NavList.InputHitTest(ptInNav) as Visual)?.FindAncestorOfType<ListBoxItem>(true);
			NavItem? nav = lbi?.DataContext as NavItem;

			if(nav?.Kind == NavKind.RecycleBin && (nav.Owner == null || nav.Owner == m_vm.OwnerOf(pg))) { navTarget = nav; mode = GroupDrop.RecycleBin; }
			else if(nav?.Kind == NavKind.Group && nav.Group is PwGroup pgT && pgT != pg && lbi != null)
			{
				PwGroup? pgTParent = pgT.ParentGroup;
				Point? ptRow = NavList.TranslatePoint(ptInNav, lbi);
				double f = (ptRow?.Y ?? 0) / Math.Max(1, lbi.Bounds.Height);
				PwGroup? pgTBin = m_vm.OwnerOf(pgT).RecycleBin;
				bool bHasChildren = pgT.Groups.Any(g => g != pgTBin);

				if(pgTParent != null && f < 0.3) mode = GroupDrop.Before;
				else if(pgTParent != null && f > 0.7 && !bHasChildren) mode = GroupDrop.After;
				else mode = GroupDrop.Inside;

				if(mode == GroupDrop.Inside)
				{
					// Dropping into its current group would only move it to the end
					if(!m_vm.CanMoveGroup(pg, pgT) || pgT == pg.ParentGroup) mode = GroupDrop.None;
				}
				else if(pgTParent == null || !m_vm.CanMoveGroup(pg, pgTParent) || IsSamePlace(pg, pgT, mode))
					mode = GroupDrop.None;

				if(mode != GroupDrop.None) navTarget = nav;
			}
		}

		m_groupDrop = mode;
		SetDropTarget(mode is GroupDrop.Inside or GroupDrop.RecycleBin ? navTarget : null);

		bool bLine = mode is GroupDrop.Before or GroupDrop.After && lbi != null && navTarget != null;
		DropLine.IsVisible = bLine;
		if(bLine && lbi != null && lbi.TranslatePoint(new Point(0, 0), DragLayer) is Point ptTop)
		{
			double dIndent = 12 + navTarget!.Indent.Left;
			Canvas.SetLeft(DropLine, ptTop.X + dIndent);
			Canvas.SetTop(DropLine, ptTop.Y + (mode == GroupDrop.Before ? -1 : lbi.Bounds.Height - 1));
			DropLine.Width = Math.Max(20, lbi.Bounds.Width - dIndent - 4);
		}
		m_groupTarget = navTarget;
	}

	/// <summary>True if putting pg before/after pgT leaves it where it is.</summary>
	private bool IsSamePlace(PwGroup pg, PwGroup pgT, GroupDrop mode)
	{
		if(m_vm == null || pg.ParentGroup != pgT.ParentGroup) return false;
		PwGroup? pgBin = m_vm.OwnerOf(pg).RecycleBin;
		var lVisible = pg.ParentGroup!.Groups.Where(g => g != pgBin).ToList();
		int iPg = lVisible.IndexOf(pg), iT = lVisible.IndexOf(pgT);
		return mode == GroupDrop.Before ? iT == iPg + 1 : iT == iPg - 1;
	}

	private void DropGroup(NavItem dragged, NavItem nav, GroupDrop mode)
	{
		if(m_vm == null || dragged.Group is not PwGroup pg) return;
		string strName = pg.Name;

		if(mode == GroupDrop.RecycleBin) { _ = DeleteGroupAsync(pg); return; }
		if(nav.Group is not PwGroup pgT) return;

		bool bMoved;
		if(mode == GroupDrop.Inside) bMoved = m_vm.MoveGroup(pg, pgT);
		else
		{
			PwGroup pgParent = pgT.ParentGroup;
			int iT = pgParent.Groups.IndexOf(pgT);
			bMoved = m_vm.MoveGroup(pg, pgParent, mode == GroupDrop.Before ? iT : iT + 1);
		}

		if(!bMoved) ShowStatus(T("“{0}” can't go there.", strName));
		else if(mode == GroupDrop.Inside) ShowUndoable(T("Moved group “{0}” into {1}.", strName, nav.Label));
		else ShowUndoable(T("Moved group “{0}”.", strName));
	}

	private void DropEntry(EntryItem item, NavItem nav, bool bCopy = false)
	{
		if(m_vm == null) return;
		if(nav.Kind == NavKind.RecycleBin && !bCopy)
		{
			m_vm.DeleteEntry(item);
			ShowUndoable(T("Moved “{0}” to the recycle bin.", item.Title));
		}
		// A database's own row: its top group
		else if((nav.Group ?? nav.Slot?.Vm?.Database.RootGroup) is PwGroup pg && nav.Kind != NavKind.RecycleBin)
			MoveOrCopy(item, pg, bCopy);
		FocusEntries();
	}

	/// <summary>Moves or copies an entry into a group, in its own database
	/// or another, and says where, with Undo.</summary>
	private void MoveOrCopy(EntryItem item, PwGroup pg, bool bCopy)
	{
		if(m_vm == null) return;
		DatabaseViewModel to = m_vm.OwnerOf(pg);
		bool bAcross = to != (item.Owner ?? m_vm.OwnerOf(item.Entry));
		string strWhere = pg.ParentGroup == null ? to.DatabaseName :
			bAcross ? T("{0} in {1}", pg.Name, to.DatabaseName) : pg.Name;
		string strTitle = item.Title;
		if(bCopy)
		{
			m_vm.CopyEntry(item, pg);
			ShowUndoable(T("Copied “{0}” to {1}.", strTitle, strWhere));
		}
		else
		{
			if(pg == item.Entry.ParentGroup) return;
			m_vm.MoveEntry(item, pg);
			ShowUndoable(T("Moved “{0}” to {1}.", strTitle, strWhere));
		}
	}

	/// <summary>With several databases open: Move to and Copy to, each
	/// listing every open database and its groups.</summary>
	private void OnEntryContextRequested(object? sender, ContextRequestedEventArgs e)
	{
		if(m_vm is not { IsMulti: true } || DetailsPanel.IsEditing) return;
		ListBoxItem? lbi = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true);
		if(lbi?.DataContext is not EntryItem item) return;
		m_vm.SelectedEntry = item;
		e.Handled = true;

		MenuItem Targets(string strHeader, bool bCopy)
		{
			var mi = new MenuItem { Header = strHeader };
			foreach(DatabaseViewModel vm in m_vm.OpenDatabases)
			{
				var miDb = new MenuItem { Header = vm.DatabaseName };
				PwGroup? pgBin = vm.RecycleBin;
				void Add(PwGroup pg, int nDepth)
				{
					bool bHere = pg == item.Entry.ParentGroup && !bCopy;
					var miG = new MenuItem
					{
						Header = new string(' ', nDepth * 3) + (pg.ParentGroup == null ? T("{0} (top level)", pg.Name) : pg.Name),
						IsEnabled = !bHere
					};
					Avalonia.Automation.AutomationProperties.SetName(miG, pg.ParentGroup == null ? T("{0} (top level)", pg.Name) : pg.Name);
					miG.Click += (_, _) => { MoveOrCopy(item, pg, bCopy); FocusEntries(); };
					miDb.Items.Add(miG);
					foreach(PwGroup pgChild in pg.Groups)
						if(pgChild != pgBin) Add(pgChild, nDepth + 1);
				}
				Add(vm.Database.RootGroup, 0);
				mi.Items.Add(miDb);
			}
			return mi;
		}
		var menu = new ContextMenu();
		menu.Items.Add(Targets(T("Move to"), false));
		menu.Items.Add(Targets(T("Copy to"), true));
		menu.Open(lbi);
	}

	// --------------------------------------------------------------------

	private Window? Owner => TopLevel.GetTopLevel(this) as Window;

	/// <summary>The details panel shows the selected entry, from whichever database it's in.</summary>
	private void ShowSelected()
	{
		if(m_vm == null || DetailsPanel.IsEditing) return; // A merge from elsewhere reloads the list while editing
		EntryItem? item = m_vm.SelectedEntry;
		{ DatabaseViewModel vmOwner = item?.Owner ?? m_vm; DetailsPanel.Init(vmOwner.Database, m_vm.IsMulti ? vmOwner.DatabaseName : null); }
		DetailsPanel.ShowEntry(item?.Entry);
	}
	private EntryItem? Selected => m_vm?.SelectedEntry;

	private bool m_bCountdown;

	private void OnClipboardStatus(string? strStatus)
	{
		if(m_vm == null) return;
		m_bCountdown = !SecureClipboard.Instance.IsNewStatus;
		try
		{
			// A new copy while the last one counts down: shown, and said, again
			if(!m_bCountdown && m_vm.StatusMessage == strStatus) m_vm.StatusMessage = null;
			m_vm.StatusMessage = strStatus;
		}
		finally { m_bCountdown = false; }
	}

	private void ShowStatus(string strMessage)
	{
		if(m_vm != null && !SecureClipboard.Instance.IsPending) m_vm.StatusMessage = strMessage;
	}

	/// <summary>Status for a change that can be undone: it carries an Undo link
	/// (and Ctrl+Z works) for a few seconds.</summary>
	private void ShowUndoable(string strMessage) => m_vm?.OfferUndo(strMessage);

	/// <summary>Focuses the selected row, or the first: the list itself can't
	/// take focus. With no rows, the search box.</summary>
	internal void FocusEntries()
	{
		if(EntryList.ItemCount > 0)
		{
			int i = Math.Max(EntryList.SelectedIndex, 0);
			EntryList.ScrollIntoView(i);
			if(EntryList.ContainerFromIndex(i) is Control c && c.Focus()) return;
		}
		SearchBox.Focus();
	}

	private void OnUndo(object? sender, RoutedEventArgs e) { m_vm?.Undo(); FocusEntries(); }

	private async void OnPreviewKeyDown(object? sender, KeyEventArgs e)
	{
		bool bCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
		bool bInText = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;

		// While editing, the editor gets the keys; only save and lock reach here
		if(DetailsPanel.IsEditing)
		{
			if(bCtrl && e.Key == Key.S) { DetailsPanel.Save(); e.Handled = true; }
			else if(bCtrl && e.Key == Key.L && LockRequested != null) { e.Handled = true; await LockRequested(); }
			return;
		}

		if(bCtrl)
		{
			switch(e.Key)
			{
				case Key.F: SearchBox.Focus(); SearchBox.SelectAll(); break;
				case Key.N: OnNewEntry(this, e); break;
				case Key.B: await CopyUserNameAsync(); break;
				case Key.T: await CopyOtpAsync(); break;
				case Key.V when !bInText: await AutoTypeAsync(); break;
				case Key.C when !bInText: await CopyPasswordAsync(); break;
				case Key.U: await OpenUrlAsync(); break;
				case Key.S: await SaveAsync(); break;
				case Key.Z when !bInText: if(m_vm == null || !m_vm.Undo()) return; break;
				case Key.L: if(LockRequested != null) await LockRequested(); break;
				// ⌘Delete, as in the Finder: a Mac's Delete key is Backspace
				case Key.Back when OperatingSystem.IsMacOS() && !bInText && Selected != null: OnDelete(this, e); break;
				default: return;
			}
			e.Handled = true;
			return;
		}

		if(e.Key == Key.Escape && m_bDragging)
		{
			m_navDrop = null;
			m_groupTarget = null;
			m_pointer?.Capture(null); // Ends the drag without dropping
			e.Handled = true;
		}
		else if(e.Key == Key.Escape && SearchBox.IsFocused && m_vm != null)
		{
			m_vm.SearchText = string.Empty;
			FocusEntries();
			e.Handled = true;
		}
		else if(e.Key == Key.Down && SearchBox.IsFocused)
		{
			FocusEntries();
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

	/// <summary>Raised from the Database menu; the window does the work.</summary>
	public event Func<Task>? ChangeMasterKeyRequested;
	private void OnChangeMasterKey(object? sender, RoutedEventArgs e) => ChangeMasterKeyRequested?.Invoke();

	/// <summary>Import or export, named by the menu item's tag.</summary>
	public event Func<string, Task>? TransferRequested;
	private void OnTransfer(object? sender, RoutedEventArgs e)
	{
		if(sender is MenuItem { Tag: string strWhat }) TransferRequested?.Invoke(strWhat);
	}

	// ---- Several databases ---------------------------------------------

	/// <summary>Open another database beside this one: a file's path, or
	/// null to browse for one.</summary>
	public event Action<string?>? OpenAnotherRequested;
	public event Action? NewDatabaseRequested;
	/// <summary>Close a database opened beside the first one.</summary>
	public event Action<DatabaseSlot>? CloseRequested;

	/// <summary>Recent databases, for the Database menu.</summary>
	public Func<IEnumerable<string>>? RecentFiles { get; set; }

	/// <summary>Shows a form (opening another database) in place of the list
	/// and details, or takes it away with null.</summary>
	public void ShowForm(Control? c)
	{
		FormHost.Content = c;
		FormHost.IsVisible = c != null;
		// Out of sight and out of the Tab order while the form is over them
		ListPane.IsVisible = DetailsPane.IsVisible = c == null;
	}

	public Control? Form => FormHost.Content as Control;

	private readonly List<object> m_lMenuAdded = new();

	/// <summary>The Database menu starts with opening another database and
	/// recent files; its other items are for the database in view, named
	/// when several are open; it ends with closing that one.</summary>
	private void OnDatabaseMenuOpening(object? sender, EventArgs e)
	{
		if(m_vm == null) return;
		if(sender is not MenuFlyout menu) return;
		foreach(object o in m_lMenuAdded) menu.Items.Remove(o);
		m_lMenuAdded.Clear();

		int i = 0;
		void Insert(object o, bool bAtEnd = false)
		{
			if(bAtEnd) menu.Items.Add(o);
			else menu.Items.Insert(i++, o);
			m_lMenuAdded.Add(o);
		}
		MenuItem Item(string strHeader, Avalonia.Media.Geometry? icon, Action a)
		{
			var mi = new MenuItem { Header = strHeader };
			if(icon != null) mi.Icon = new Avalonia.Controls.Shapes.Path { Data = icon, Classes = { "icon" } };
			mi.Click += (_, _) => a();
			return mi;
		}

		Insert(Item(T("Open another database…"), Icons.Database, () => OpenAnotherRequested?.Invoke(null)));
		Insert(Item(T("New database…"), Icons.Plus, () => NewDatabaseRequested?.Invoke()));
		foreach(string strRecent in (RecentFiles?.Invoke() ?? Enumerable.Empty<string>())
			.Where(s => !m_vm.Slots.Any(slot => slot.IsPath(s))).Take(4))
		{
			var mi = new MenuItem
			{
				Header = new StackPanel
				{
					Children =
					{
						new TextBlock { Text = Path.GetFileName(strRecent), TextTrimming = TextTrimming.CharacterEllipsis },
						new TextBlock { Text = Path.GetDirectoryName(strRecent), Classes = { "caption" }, TextTrimming = TextTrimming.PathSegmentEllipsis, MaxWidth = 300 }
					}
				}
			};
			// Screen readers get the file's name, not the panel's
			AutomationProperties.SetName(mi, Path.GetFileName(strRecent));
			string strPath = strRecent;
			mi.Click += (_, _) => OpenAnotherRequested?.Invoke(strPath);
			Insert(mi);
		}
		Insert(new Separator());

		// With several open, the items below are for the one in view: say which
		if(m_vm.IsMulti)
			Insert(new MenuItem { Header = m_vm.CurrentDatabase.DatabaseName, IsEnabled = false, FontWeight = FontWeight.SemiBold });

		DatabaseSlot? slot = m_vm.SlotOf(m_vm.CurrentDatabase);
		if(slot != null && slot != m_vm.Slots[0])
		{
			Insert(new Separator(), true);
			Insert(Item(T("Close {0}", slot.Name), null, () => CloseRequested?.Invoke(slot)), true);
		}
	}

	/// <summary>The chevron on a database's row folds its groups away or shows them.</summary>
	private void OnToggleSection(object? sender, PointerPressedEventArgs e)
	{
		e.Handled = true;
		if(m_vm != null && (sender as Control)?.DataContext is NavItem { Slot: DatabaseSlot slot }) ToggleSection(slot);
	}

	private void ToggleSection(DatabaseSlot slot)
	{
		if(m_vm == null) return;
		m_vm.ToggleExpanded(slot);
		Announcer.Say(NavList, slot.IsExpanded ? T("Groups in {0} shown", slot.Name) : T("Groups in {0} hidden", slot.Name), false);
	}

	/// <summary>Left and Right on a database's row fold and unfold it, as in a tree.</summary>
	private void OnNavKeyDown(object? sender, KeyEventArgs e)
	{
		if(m_vm?.SelectedNav is not { Kind: NavKind.Database, Slot: { IsOpen: true } slot }) return;
		if((e.Key == Key.Left && slot.IsExpanded) || (e.Key == Key.Right && !slot.IsExpanded))
		{
			ToggleSection(slot);
			e.Handled = true;
		}
	}

	private async void OnCopyUrl(object? sender, RoutedEventArgs e)
	{
		if(Selected != null) await CopyAsync(Selected.Url, T("Website"), T("This entry has no website."));
	}

	private async Task CopyUserNameAsync()
	{
		if(Selected != null) await CopyAsync(Selected.UserName, T("Username"), T("This entry has no username."));
	}

	private async Task CopyPasswordAsync()
	{
		if(Selected == null) return;
		await CopyAsync(Secrets.ReadPassword(Selected.Entry), T("Password"), T("This entry has no password."));
	}

	private void OnAutoType(object? sender, RoutedEventArgs e) => _ = AutoTypeAsync();

	private Window? m_wActivated;

	private void OnWindowActivated(object? sender, EventArgs e) => UpdateAutoTypeTarget(); // Its title may have changed meanwhile

	/// <summary>Names the window auto-type will type into on its button, so
	/// typing into the wrong one is easy to catch beforehand.</summary>
	private void UpdateAutoTypeTarget()
	{
		string strTitle = OperatingSystem.IsWindows() ? ShortTitle(WinAutoType.TargetTitle) : string.Empty;
		AutoTypeText.Text = strTitle.Length > 0 ? T("Auto-type into {0}", strTitle) : T("Auto-type");
		ToolTip.SetTip(AutoTypeButton, strTitle.Length > 0
			? T("Type the username and password into “{0}” (Ctrl+V)", OperatingSystem.IsWindows() ? WinAutoType.TargetTitle : string.Empty)
			: T("Click in the window to type into, then come back here (Ctrl+V)"));
		FitCommandBar();
	}

	// Larger or smaller labels: fitted again once they're laid out
	private void OnTextSizeChanged() =>
		Avalonia.Threading.Dispatcher.UIThread.Post(FitCommandBar, Avalonia.Threading.DispatcherPriority.Background);

	private const double SearchWidth = 340, SearchMinWidth = 180, SearchLeastWidth = 120;
	private readonly Dictionary<Button, object?> m_dTips = new();

	/// <summary>Keeps the command bar on screen when its labels are long (some
	/// languages) or the window is narrow: the copy, open and auto-type buttons
	/// then show just their icons, with the label in the tooltip, and the
	/// search box gets narrower.</summary>
	private void FitCommandBar()
	{
		double dRoom = CommandBar.Bounds.Width;
		if(dRoom <= 0) return;
		// The search box wants room for its hint, such as "Search all entries (Ctrl+F)"
		var hint = new TextBlock { Text = SearchBox.PlaceholderText, FontSize = SearchBox.FontSize, FontFamily = SearchBox.FontFamily };
		hint.Measure(Size.Infinity);
		double dHint = Math.Max(SearchMinWidth, hint.DesiredSize.Width + 72); // With the icon and padding
		double dWant = Math.Max(SearchWidth, dHint);
		List<TextBlock> Labels(string strClass) => CommandButtons.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains(strClass)).ToList();
		List<TextBlock> vLabels = Labels("optional"), vLast = Labels("lastResort");
		// Sizes are kept from the last layout: remeasure from each label up
		double MeasureButtons()
		{
			foreach(TextBlock t in vLabels.Concat(vLast))
				for(Visual? v = t; v != null && v != CommandBar; v = v.GetVisualParent()) (v as Layoutable)?.InvalidateMeasure();
			CommandButtons.Measure(Size.Infinity);
			return CommandButtons.DesiredSize.Width;
		}
		void ShowLabels(List<TextBlock> l, bool bShow)
		{
			foreach(TextBlock t in l)
			{
				if(t.FindAncestorOfType<Button>() is not Button b) continue;
				AutomationProperties.SetName(b, t.Text);
				t.IsVisible = bShow;
				// Their tooltips already say it all
				if(b == AutoTypeButton || b == DatabaseMenuButton) continue;
				if(!m_dTips.ContainsKey(b)) m_dTips[b] = ToolTip.GetTip(b); // The shortcut, such as Ctrl+B
				ToolTip.SetTip(b, bShow ? m_dTips[b] : t.Text + " (" + m_dTips[b] + ")");
			}
		}
		ShowLabels(vLabels, true);
		ShowLabels(vLast, true);
		double dButtons = MeasureButtons();
		// First the labels of buttons with icons people know; then, with large
		// text, the rest; and then the search box goes onto a line of its own
		bool bCompact = dButtons + 12 + dHint > dRoom;
		if(bCompact) { ShowLabels(vLabels, false); dButtons = MeasureButtons(); }
		bool bLast = bCompact && dButtons + 12 + SearchLeastWidth > dRoom;
		if(bLast) { ShowLabels(vLast, false); dButtons = MeasureButtons(); }
		bool bOwnLine = dButtons + 12 + SearchLeastWidth > dRoom;
		Grid.SetRow(SearchBox, bOwnLine ? 1 : 0);
		Grid.SetColumn(SearchBox, bOwnLine ? 0 : 2);
		Grid.SetColumnSpan(SearchBox, bOwnLine ? 3 : 1);
		SearchBox.Margin = bOwnLine ? new Thickness(0, 8, 0, 0) : default;
		// Narrower if it must, its hint ending in "…"; on its own line, as wide as the bar
		SearchBox.Width = bOwnLine ? double.NaN : Math.Min(dWant, Math.Max(dRoom - dButtons - 12, Math.Min(SearchMinWidth, SearchLeastWidth)));
	}

	/// <summary>"Inbox - Mail - Firefox" → "Firefox": titles usually end with
	/// the program's name, which is the part worth showing on a button.</summary>
	internal static string ShortTitle(string strTitle)
	{
		strTitle = strTitle.Trim();
		foreach(string strSep in new[] { " — ", " – ", " - ", " | " })
		{
			int i = strTitle.LastIndexOf(strSep, StringComparison.Ordinal);
			if(i > 0 && strTitle.Length - i - strSep.Length > 0) return strTitle[(i + strSep.Length)..].Trim();
		}
		return strTitle;
	}

	/// <summary>Types the selected entry into the window used before
	/// Lockwren, following the entry's auto-type sequence.</summary>
	private async Task AutoTypeAsync()
	{
		if(Selected == null) return;
		if(!OperatingSystem.IsWindows()) { ShowStatus(T("Auto-type works on Windows only so far.")); return; }
		if(WinAutoType.IsTyping) return;
		PwEntry pe = Selected.Entry;
		if(!AutoTypeSequence.IsEnabled(pe)) { ShowStatus(T("Auto-type is switched off for this entry.")); return; }

		IntPtr hTarget = WinAutoType.Target;
		if(hTarget == IntPtr.Zero)
		{
			ShowStatus(T("Click in the window to type into first, then come back and auto-type."));
			return;
		}
		string strSeq = AutoTypeSequence.For(pe);
		if(!AutoTypeSequence.IsDefault(strSeq) && AutoTypeTrust?.IsTrusted(pe, strSeq) != true)
		{
			// Something other than the usual login, not yet accepted here: show
			// it first (it may have come with a database someone else made)
			if(TopLevel.GetTopLevel(this) is not Window w) return;
			string strTitle = WinAutoType.GetWindowTitle(hTarget);
			if(await AutoTypePickDialog.ShowAsync(w, strTitle, WinAutoType.ProgramName(hTarget),
				new[] { new AutoTypeCandidate(pe, strSeq) }, AutoTypeTrust) == null) return;
			if(Selected?.Entry != pe || WinAutoType.GetWindowTitle(hTarget) != strTitle) return;
		}
		await TypeIntoAsync(hTarget, pe, strSeq);
	}

	/// <summary>Types the entry into the window with the sequence, and says
	/// how it went in the status line.</summary>
	[System.Runtime.Versioning.SupportedOSPlatform("windows")]
	internal async Task TypeIntoAsync(IntPtr hTarget, PwEntry pe, string strSequence)
	{
		List<AtAction>? l = AutoTypeSequence.Parse(strSequence, out string? strError);
		if(l == null) { ShowStatus(T("Can't auto-type: {0}", strError)); return; }
		string strTitle = WinAutoType.GetWindowTitle(hTarget);
		ShowStatus(T("Typing into “{0}”…", strTitle));
		strError = await WinAutoType.TypeAsync(hTarget, pe, l);
		ShowStatus(strError ?? T("Typed {0} into “{1}”.", pe.Strings.ReadSafe(PwDefs.TitleField), strTitle));
	}

	private async Task CopyOtpAsync()
	{
		if(Selected == null) return;
		TotpSettings? s = Totp.FromEntry(Selected.Entry);
		if(s == null) { ShowStatus(T("This entry has no one-time code.")); return; }
		string strCode;
		try { strCode = Totp.Generate(s); }
		finally { s.Clear(); }
		await CopyAsync(strCode, T("One-time code"), T("This entry has no one-time code."));
	}

	/// <summary>strNone: what to say if there's nothing to copy; without
	/// it, strWhat (such as a custom field's name) goes into a general
	/// sentence.</summary>
	private async Task CopyAsync(string strText, string strWhat, string? strNone = null)
	{
		TopLevel? top = TopLevel.GetTopLevel(this);
		if(top == null) return;
		if(string.IsNullOrEmpty(strText)) { ShowStatus(strNone ?? T("“{0}” is empty.", strWhat)); return; }
		await SecureClipboard.Instance.CopyAsync(top, strText, strWhat);
	}

	private async Task OpenUrlAsync()
	{
		if(Selected == null) return;
		string strUrl = Selected.Url.Trim();
		if(strUrl.Length == 0) { ShowStatus(T("This entry has no website.")); return; }
		if(!strUrl.Contains("://")) strUrl = "https://" + strUrl;

		// Only web links: KeePass URL fields can also hold commands (cmd://)
		if(!Uri.TryCreate(strUrl, UriKind.Absolute, out Uri? u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
		{
			ShowStatus(T("Only http and https links open from here; copy the address instead."));
			return;
		}

		TopLevel? top = TopLevel.GetTopLevel(this);
		if(top != null) await top.Launcher.LaunchUriAsync(u);
	}

	private async Task SaveAsync()
	{
		if(m_vm == null || !m_vm.CanSave) return;
		bool bFailed = false;
		await m_vm.SaveAllAsync(async (vm, ex) =>
		{
			bFailed = true;
			if(ex is DatabaseChangedException) { if(ResolveConflict != null) await ResolveConflict(vm); }
			else if(Owner != null)
				await Dialogs.ShowErrorAsync(Owner, m_vm.IsMulti ? T("Couldn't save {0}", vm.DatabaseName) : T("Couldn't save"), ex.Message);
		});
		if(!bFailed && !m_vm.AutoSave) ShowStatus(T("Saved."));
	}

	private void OnEntryDoubleTapped(object? sender, TappedEventArgs e) => OnEdit(sender, e);

	// Screen readers call the sort box by the order it shows, such as "Sort: Name"
	private void OnSortChanged(object? sender, SelectionChangedEventArgs e) =>
		Avalonia.Automation.AutomationProperties.SetName(SortBox, SortBox.SelectedItem as string);

	private void OnNewEntry(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null || m_vm.IsEditing) return;
		BeginEdit(null);
	}

	private void OnEdit(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null || m_vm.IsEditing || Selected == null) return;
		BeginEdit(Selected.Entry);
	}

	// ---- Editing in the details panel ----------------------------------

	/// <summary>Turns the details panel into the editor, in place. The list,
	/// sidebar and command bar are disabled until it's saved or cancelled,
	/// as they were behind the old dialog.</summary>
	private void BeginEdit(PwEntry? pe)
	{
		if(m_vm == null) return;
		m_vm.StatusMessage = null;
		m_vm.IsEditing = true;
		{ DatabaseViewModel vmOwner = pe != null ? m_vm.OwnerOf(pe) : m_vm.OwnerOf(m_vm.TargetGroup); DetailsPanel.Init(vmOwner.Database, m_vm.IsMulti ? vmOwner.DatabaseName : null); }
		if(pe == null) DetailsPanel.BeginNew(m_vm.TargetGroup);
		else DetailsPanel.BeginEdit(m_vm.TargetGroup);
	}

	private void EndEdit(PwEntry? peSaved)
	{
		if(m_vm == null) return;
		bool bNew = DetailsPanel.IsNew;
		DetailsPanel.EndEdit();
		m_vm.IsEditing = false;
		if(peSaved != null) AfterEdit(peSaved, bNew);
		ShowSelected(); // Saved values, or back to what it was
		FocusEntries();
	}

	/// <summary>The entry being edited was changed or deleted somewhere else
	/// meanwhile. True to save this version anyway (the other one is kept in
	/// its history); "Use theirs" ends the editing without saving.</summary>
	private async Task<bool> ConfirmChangedElsewhereAsync(PwEntry pe, bool bGone)
	{
		if(Owner is not Window w) return true;
		string strTitle = pe.Strings.ReadSafe(PwDefs.TitleField);
		string strSave = T("Save mine"), strTheirs = bGone ? T("Discard mine") : T("Use theirs");
		string? strChoice = bGone
			? await Dialogs.AskAsync(w, T("Deleted somewhere else"),
				T("“{0}” was deleted somewhere else while you were editing it. Save your version to keep it?", strTitle),
				strSave, strTheirs, T("Keep editing"))
			: await Dialogs.AskAsync(w, T("Changed somewhere else"),
				T("“{0}” was changed somewhere else while you were editing it. Save your version? The other one is kept in the entry's history.", strTitle),
				strSave, strTheirs, T("Keep editing"));
		if(strChoice == strTheirs) DetailsPanel.Cancel();
		return strChoice == strSave;
	}

	private void AfterEdit(PwEntry pe, bool bNew)
	{
		if(m_vm == null) return;
		m_vm.Changed(m_vm.OwnerOf(pe));
		m_vm.Reload();
		EntryItem? item = m_vm.Entries.FirstOrDefault(i => i.Entry == pe);
		if(item != null) m_vm.SelectedEntry = item;
		if(bNew && item == null) // Added somewhere the current view doesn't show
			ShowStatus(T("Added “{0}” to {1}.", pe.Strings.ReadSafe(PwDefs.TitleField), pe.ParentGroup?.Name));
	}

	private async void ShowHistory(PwEntry pe)
	{
		if(m_vm == null || Owner is not Window w || m_vm.IsEditing) return;
		if(!await HistoryDialog.ShowAsync(w, pe, m_vm.OwnerOf(pe).Database) || m_vm == null) return;
		AfterEdit(pe, false);
		ShowSelected();
		ShowStatus(T("Restored an earlier version of “{0}”. The version it replaced is in its history.", pe.Strings.ReadSafe(PwDefs.TitleField)));
	}

	private async void OnDelete(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null || Owner == null || Selected == null) return;
		EntryItem item = Selected;

		bool bPermanent = m_vm.IsEntryDeletePermanent(item);
		if(bPermanent)
		{
			string strDelete = T("Delete");
			string? strChoice = await Dialogs.AskAsync(Owner, T("Delete permanently?"),
				T("“{0}” will be deleted for good when you save. This can't be undone.", item.Title), strDelete, T("Cancel"));
			if(strChoice != strDelete) return;
		}

		m_vm.DeleteEntry(item);
		ShowUndoable(bPermanent ? T("Deleted “{0}”.", item.Title) : T("Moved “{0}” to the recycle bin.", item.Title));
		FocusEntries();
	}

	// ---- Groups --------------------------------------------------------

	/// <summary>New groups go inside the selected group, or at the top level.</summary>
	private void OnNewGroup(object? sender, RoutedEventArgs e)
	{
		if(m_vm == null) return;
		NavItem? nav = m_vm.SelectedNav;
		_ = NewGroupAsync(nav?.Kind == NavKind.Group && nav.Group != null ? nav.Group : m_vm.CurrentDatabase.Database.RootGroup);
	}

	private async Task NewGroupAsync(PwGroup pgParent)
	{
		if(m_vm == null || Owner == null) return;
		bool bTop = pgParent.ParentGroup == null;
		string? strName = await Dialogs.PromptAsync(Owner, T("New group"),
			bTop ? T("Name") : T("Name (inside {0})", pgParent.Name), T("New group"), T("Create"));
		if(strName == null) return;

		m_vm.AddGroup(pgParent, strName);
		ShowStatus(T("Created group “{0}”.", strName));
	}

	private async Task RenameGroupAsync(PwGroup pg)
	{
		if(m_vm == null || Owner == null) return;
		string? strName = await Dialogs.PromptAsync(Owner, T("Rename group"), T("Name"), pg.Name, T("Rename"));
		if(strName == null) return;
		m_vm.RenameGroup(pg, strName);
	}

	private async Task DeleteGroupAsync(PwGroup pg)
	{
		if(m_vm == null || Owner == null) return;
		uint uEntries = pg.GetEntriesCount(true);
		uint uGroups = (uint)pg.GetGroups(true).UCount;

		// One sentence for each case; with both counts, each is a counted
		// phrase of its own, as one sentence can't follow two counts
		bool bPermanent = m_vm.IsGroupDeletePermanent(pg);
		string strMessage;
		if(uEntries > 0 && uGroups > 0)
		{
			string strEntries = N(uEntries, "{0} entry", "{0} entries");
			string strGroups = N(uGroups, "{0} group", "{0} groups");
			strMessage = bPermanent
				? T("“{0}” and the {1} and {2} in it will be deleted for good when you save. This can't be undone.", pg.Name, strEntries, strGroups)
				: T("“{0}” and the {1} and {2} in it will be moved to the recycle bin.", pg.Name, strEntries, strGroups);
		}
		else if(uEntries > 0)
			strMessage = bPermanent
				? N(uEntries, "“{1}” and the {0} entry in it will be deleted for good when you save. This can't be undone.",
					"“{1}” and the {0} entries in it will be deleted for good when you save. This can't be undone.", pg.Name)
				: N(uEntries, "“{1}” and the {0} entry in it will be moved to the recycle bin.",
					"“{1}” and the {0} entries in it will be moved to the recycle bin.", pg.Name);
		else if(uGroups > 0)
			strMessage = bPermanent
				? N(uGroups, "“{1}” and the {0} group in it will be deleted for good when you save. This can't be undone.",
					"“{1}” and the {0} groups in it will be deleted for good when you save. This can't be undone.", pg.Name)
				: N(uGroups, "“{1}” and the {0} group in it will be moved to the recycle bin.",
					"“{1}” and the {0} groups in it will be moved to the recycle bin.", pg.Name);
		else
			strMessage = bPermanent
				? T("“{0}” will be deleted for good when you save. This can't be undone.", pg.Name)
				: T("“{0}” will be moved to the recycle bin.", pg.Name);
		string strDelete = T("Delete");
		string? strChoice = await Dialogs.AskAsync(Owner, bPermanent ? T("Delete group permanently?") : T("Delete group?"),
			strMessage, strDelete, T("Cancel"));
		if(strChoice != strDelete) return;

		m_vm.DeleteGroup(pg);
		ShowUndoable(bPermanent ? T("Deleted group “{0}”.", pg.Name) : T("Moved group “{0}” to the recycle bin.", pg.Name));
	}

	private void OnNavContextRequested(object? sender, ContextRequestedEventArgs e)
	{
		if(m_vm == null) return;
		NavItem? nav = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as NavItem;
		PwGroup pgRoot = m_vm.CurrentDatabase.Database.RootGroup;

		var menu = new ContextMenu();
		void Add(string strHeader, Func<Task> f, bool bEnabled = true)
		{
			var mi = new MenuItem { Header = strHeader, IsEnabled = bEnabled };
			mi.Click += (_, _) => _ = f();
			menu.Items.Add(mi);
		}

		if(nav is { Kind: NavKind.Database, Slot: DatabaseSlot slot })
		{
			m_vm.SelectedNav = nav;
			if(!slot.IsOpen) Add(T("Unlock…"), () => { m_vm.SelectedNav = nav; return Task.CompletedTask; });
			else
			{
				PwGroup pgTop = slot.Vm!.Database.RootGroup;
				Add(T("New group…"), () => NewGroupAsync(pgTop));
				Add(slot.IsExpanded ? T("Hide groups") : T("Show groups"), () => { ToggleSection(slot); return Task.CompletedTask; });
			}
			if(slot is { AutoOpenEntry: not null, AutoOpenSource: DatabaseViewModel src })
			{
				menu.Items.Add(new Separator());
				Add(slot.WaitsForClick ? T("Unlock with {0}", src.DatabaseName) : T("Stay locked until clicked"),
					() => { m_vm.SetWaitsForClick(slot, !slot.WaitsForClick); return Task.CompletedTask; });
				Add(T("Stop opening with {0}", src.DatabaseName), () =>
				{
					string strName = slot.Name, strSrc = src.DatabaseName;
					if(m_vm.StopAutoOpen(slot)) ShowUndoable(T("{0} won't open with {1} any more.", strName, strSrc));
					return Task.CompletedTask;
				});
			}
			if(slot != m_vm.Slots[0])
			{
				menu.Items.Add(new Separator());
				Add(T("Close {0}", slot.Name), () => { CloseRequested?.Invoke(slot); return Task.CompletedTask; });
			}
		}
		else if(nav?.Kind == NavKind.Group && nav.Group != null)
		{
			PwGroup pg = nav.Group;
			m_vm.SelectedNav = nav;
			Add(T("New group inside…"), () => NewGroupAsync(pg));
			Add(T("Rename…"), () => RenameGroupAsync(pg));
			menu.Items.Add(new Separator());
			Add(T("Move up"), () => { if(m_vm.MoveGroupBy(pg, -1)) ShowUndoable(T("Moved group “{0}” up.", pg.Name)); return Task.CompletedTask; }, m_vm.CanMoveGroupBy(pg, -1));
			Add(T("Move down"), () => { if(m_vm.MoveGroupBy(pg, 1)) ShowUndoable(T("Moved group “{0}” down.", pg.Name)); return Task.CompletedTask; }, m_vm.CanMoveGroupBy(pg, 1));
			Add(T("Sort subgroups A–Z"), () =>
			{
				m_vm.SortSubgroups(pg);
				ShowUndoable(T("Sorted the groups in {0}.", nav.Label));
				return Task.CompletedTask;
			}, pg.Groups.Count(g => g != m_vm.RecycleBin) > 1);
			menu.Items.Add(new Separator());
			Add(T("Delete group…"), () => DeleteGroupAsync(pg), pg.ParentGroup != null);
		}
		else Add(T("New group…"), () => NewGroupAsync(pgRoot));

		menu.Open(NavList);
		e.Handled = true;
	}
}
