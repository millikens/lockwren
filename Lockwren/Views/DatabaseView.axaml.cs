using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Lockwren.Services;
using Lockwren.ViewModels;
using KeePassLib;

namespace Lockwren.Views;

public partial class DatabaseView : UserControl
{
	private readonly DatabaseViewModel? m_vm;

	public event Func<Task<bool>>? LockRequested;

	/// <summary>Asks what to do about a file that was changed elsewhere;
	/// true if the changes are saved now.</summary>
	public Func<Task<bool>>? ResolveConflict { get; set; }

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

		AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

		// The details panel shows the selected entry and edits it in place
		DetailsPanel.Init(vm.Database);
		DetailsPanel.ShowEntry(vm.SelectedEntry?.Entry);
		vm.PropertyChanged += (_, e) =>
		{
			if(e.PropertyName == nameof(DatabaseViewModel.SelectedEntry)) DetailsPanel.ShowEntry(vm.SelectedEntry?.Entry);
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
			if(OperatingSystem.IsWindows()) WinAutoType.TargetChanged += UpdateAutoTypeTarget;
			if(TopLevel.GetTopLevel(this) is Window w) { m_wActivated = w; w.Activated += OnWindowActivated; }
			UpdateAutoTypeTarget();
			EntryList.Focus();
		};
		DetachedFromVisualTree += (_, _) =>
		{
			SecureClipboard.Instance.StatusChanged -= OnClipboardStatus;
			if(OperatingSystem.IsWindows()) WinAutoType.TargetChanged -= UpdateAutoTypeTarget;
			// Already detached here, so the window can't be looked up again: without
			// the one remembered, the handler would keep this view (and its
			// database) alive after closing
			if(m_wActivated != null) { m_wActivated.Activated -= OnWindowActivated; m_wActivated = null; }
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
		if(nav?.Kind != NavKind.Group || nav.Group == null || nav.Group == m_vm.Database.RootGroup) return;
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

			if(nav?.Kind == NavKind.RecycleBin) { navTarget = nav; mode = GroupDrop.RecycleBin; }
			else if(nav?.Kind == NavKind.Group && nav.Group is PwGroup pgT && pgT != pg && lbi != null)
			{
				PwGroup? pgTParent = pgT.ParentGroup;
				Point? ptRow = NavList.TranslatePoint(ptInNav, lbi);
				double f = (ptRow?.Y ?? 0) / Math.Max(1, lbi.Bounds.Height);
				bool bHasChildren = pgT.Groups.Any(g => g != m_vm.RecycleBin);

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
		PwGroup? pgBin = m_vm.RecycleBin;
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

		if(!bMoved) ShowStatus($"“{strName}” can't go there.");
		else if(mode == GroupDrop.Inside) ShowUndoable($"Moved group “{strName}” into {nav.Label}.");
		else ShowUndoable($"Moved group “{strName}”.");
	}

	private void DropEntry(EntryItem item, NavItem nav)
	{
		if(m_vm == null) return;
		if(nav.Kind == NavKind.RecycleBin)
		{
			m_vm.DeleteEntry(item);
			ShowUndoable($"Moved “{item.Title}” to the recycle bin.");
		}
		else if(nav.Group != null)
		{
			m_vm.MoveEntry(item, nav.Group);
			ShowUndoable($"Moved “{item.Title}” to {nav.Label}.");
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

	/// <summary>Status for a change that can be undone: it carries an Undo link
	/// (and Ctrl+Z works) for a few seconds.</summary>
	private void ShowUndoable(string strMessage) => m_vm?.OfferUndo(strMessage);

	private void OnUndo(object? sender, RoutedEventArgs e) { m_vm?.Undo(); EntryList.Focus(); }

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

	/// <summary>Raised from the Database menu; the window does the work.</summary>
	public event Func<Task>? ChangeMasterKeyRequested;
	private void OnChangeMasterKey(object? sender, RoutedEventArgs e) => ChangeMasterKeyRequested?.Invoke();

	/// <summary>Import or export, named by the menu item's tag.</summary>
	public event Func<string, Task>? TransferRequested;
	private void OnTransfer(object? sender, RoutedEventArgs e)
	{
		if(sender is MenuItem { Tag: string strWhat }) TransferRequested?.Invoke(strWhat);
	}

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
		await CopyAsync(Secrets.ReadPassword(Selected.Entry), "Password");
	}

	private void OnAutoType(object? sender, RoutedEventArgs e) => _ = AutoTypeAsync();

	private Window? m_wActivated;

	private void OnWindowActivated(object? sender, EventArgs e) => UpdateAutoTypeTarget(); // Its title may have changed meanwhile

	/// <summary>Names the window auto-type will type into on its button, so
	/// typing into the wrong one is easy to catch beforehand.</summary>
	private void UpdateAutoTypeTarget()
	{
		string strTitle = OperatingSystem.IsWindows() ? ShortTitle(WinAutoType.TargetTitle) : string.Empty;
		AutoTypeText.Text = strTitle.Length > 0 ? $"Auto-type into {strTitle}" : "Auto-type";
		ToolTip.SetTip(AutoTypeButton, strTitle.Length > 0
			? $"Type the username and password into “{(OperatingSystem.IsWindows() ? WinAutoType.TargetTitle : string.Empty)}” (Ctrl+V)"
			: "Click in the window to type into, then come back here (Ctrl+V)");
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
		if(!OperatingSystem.IsWindows()) { ShowStatus("Auto-type works on Windows only so far."); return; }
		if(WinAutoType.IsTyping) return;
		PwEntry pe = Selected.Entry;
		if(!AutoTypeSequence.IsEnabled(pe)) { ShowStatus("Auto-type is switched off for this entry."); return; }

		IntPtr hTarget = WinAutoType.Target;
		if(hTarget == IntPtr.Zero)
		{
			ShowStatus("Click in the window to type into first, then come back and auto-type.");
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
		if(l == null) { ShowStatus("Can't auto-type: " + strError); return; }
		string strTitle = WinAutoType.GetWindowTitle(hTarget);
		ShowStatus($"Typing into “{strTitle}”…");
		strError = await WinAutoType.TypeAsync(hTarget, pe, l);
		ShowStatus(strError ?? $"Typed {pe.Strings.ReadSafe(PwDefs.TitleField)} into “{strTitle}”.");
	}

	private async Task CopyOtpAsync()
	{
		if(Selected == null) return;
		TotpSettings? s = Totp.FromEntry(Selected.Entry);
		if(s == null) { ShowStatus("This entry has no one-time code."); return; }
		string strCode;
		try { strCode = Totp.Generate(s); }
		finally { s.Clear(); }
		await CopyAsync(strCode, "One-time code");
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
		if(m_vm == null || !m_vm.CanSave) return;
		try
		{
			await m_vm.SaveAsync();
			if(!m_vm.AutoSave) ShowStatus("Saved.");
		}
		catch(DatabaseChangedException)
		{
			if(ResolveConflict != null) await ResolveConflict();
		}
		catch(Exception ex)
		{
			if(Owner != null) await Dialogs.ShowErrorAsync(Owner, "Couldn't save", ex.Message);
		}
	}

	private void OnEntryDoubleTapped(object? sender, TappedEventArgs e) => OnEdit(sender, e);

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
		DetailsPanel.ShowEntry(m_vm.SelectedEntry?.Entry); // Saved values, or back to what it was
		EntryList.Focus();
	}

	private void AfterEdit(PwEntry pe, bool bNew)
	{
		if(m_vm == null) return;
		m_vm.IsModified = true;
		m_vm.Reload();
		EntryItem? item = m_vm.Entries.FirstOrDefault(i => i.Entry == pe);
		if(item != null) m_vm.SelectedEntry = item;
		if(bNew && item == null) // Added somewhere the current view doesn't show
			ShowStatus($"Added “{pe.Strings.ReadSafe(PwDefs.TitleField)}” to {pe.ParentGroup?.Name}.");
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
		ShowUndoable(bPermanent ? $"Deleted “{item.Title}”." : $"Moved “{item.Title}” to the recycle bin.");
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
		ShowUndoable(bPermanent ? $"Deleted group “{pg.Name}”." : $"Moved group “{pg.Name}” to the recycle bin.");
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
			Add("Move up", () => { if(m_vm.MoveGroupBy(pg, -1)) ShowUndoable($"Moved group “{pg.Name}” up."); return Task.CompletedTask; }, m_vm.CanMoveGroupBy(pg, -1));
			Add("Move down", () => { if(m_vm.MoveGroupBy(pg, 1)) ShowUndoable($"Moved group “{pg.Name}” down."); return Task.CompletedTask; }, m_vm.CanMoveGroupBy(pg, 1));
			Add("Sort subgroups A–Z", () =>
			{
				m_vm.SortSubgroups(pg);
				ShowUndoable($"Sorted the groups in {nav.Label}.");
				return Task.CompletedTask;
			}, pg.Groups.Count(g => g != m_vm.RecycleBin) > 1);
			menu.Items.Add(new Separator());
			Add("Delete group…", () => DeleteGroupAsync(pg), pg != pgRoot);
		}
		else Add("New group…", () => NewGroupAsync(pgRoot));

		menu.Open(NavList);
		e.Handled = true;
	}
}
