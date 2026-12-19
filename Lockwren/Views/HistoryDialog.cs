using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>
/// An entry's earlier versions: pick one to see it, copy its password, or
/// restore it. Passwords and hidden fields stay as dots until shown, and
/// are only read then, as in the entry panel.
/// </summary>
public static class HistoryDialog
{
	private const string Mask = "••••••••••••";

	/// <summary>True if a version was restored (the caller saves and shows it).</summary>
	public static Task<bool> ShowAsync(Window owner, PwEntry pe, PwDatabase pd)
	{
		List<PwEntry> lVersions = EntryHistory.Versions(pe);
		string strTitle = pe.Strings.ReadSafe(PwDefs.TitleField);
		var w = new Window
		{
			Title = T("History"),
			Width = 780,
			Height = 540,
			MinWidth = 600,
			MinHeight = 400,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		// The versions, newest first, each with what it changed
		var list = new ListBox { Name = "VersionList", SelectionMode = SelectionMode.Single };
		Avalonia.Automation.AutomationProperties.SetName(list, T("History"));
		for(int i = 0; i < lVersions.Count; ++i)
		{
			PwEntry v = lVersions[i];
			string strWhen = When(v.LastModificationTime);
			var item = new StackPanel { Spacing = 2, Margin = new Thickness(2, 4) };
			item.Children.Add(new TextBlock
			{
				Text = i == 0 ? T("Current version") : strWhen,
				FontWeight = i == 0 ? FontWeight.SemiBold : FontWeight.Normal,
				TextTrimming = TextTrimming.CharacterEllipsis
			});
			string strSecond = i == 0 ? strWhen : string.Empty;
			if(i > 0 || lVersions.Count > 1)
			{
				List<string> lChanged = i + 1 < lVersions.Count ? EntryHistory.Changes(v, lVersions[i + 1]) : new();
				if(i > 0 && lChanged.Count > 0) strSecond = T("Changed: {0}", List(lChanged));
				else if(i == 0 && lChanged.Count > 0) strSecond = strWhen + " · " + T("Changed: {0}", List(lChanged));
			}
			if(strSecond.Length > 0)
				item.Children.Add(new TextBlock { Text = strSecond, Classes = { "caption" }, TextWrapping = TextWrapping.Wrap });
			list.Items.Add(new ListBoxItem { Content = item });
		}
		var empty = new TextBlock
		{
			Text = T("No earlier versions yet. Each time you save a change to this entry, the version before it is kept here."),
			TextWrapping = TextWrapping.Wrap, Classes = { "caption" }, Margin = new Thickness(4, 12, 4, 0),
			IsVisible = lVersions.Count == 1
		};
		var left = new DockPanel();
		DockPanel.SetDock(empty, Dock.Bottom);
		left.Children.Add(empty);
		left.Children.Add(list);

		// The chosen version's fields
		var details = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 16, RowSpacing = 10 };
		var reveal = new ToggleButton { Classes = { "iconButton" }, VerticalAlignment = VerticalAlignment.Center };
		var revealIcon = new Avalonia.Controls.Shapes.Path { Classes = { "icon" }, Data = Icons.Eye };
		reveal.Content = revealIcon;
		ToolTip.SetTip(reveal, T("Show password"));
		Avalonia.Automation.AutomationProperties.SetName(reveal, T("Show password"));
		var copy = new Button { Classes = { "iconButton" }, VerticalAlignment = VerticalAlignment.Center,
			Content = new Avalonia.Controls.Shapes.Path { Classes = { "icon" }, Data = Icons.Copy } };
		ToolTip.SetTip(copy, T("Copy password"));
		Avalonia.Automation.AutomationProperties.SetName(copy, T("Copy password"));

		var restore = new Button { Content = T("Restore this version"), Classes = { "accent" }, IsEnabled = false };
		var close = new Button { Content = T("Close"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
		close.Click += (_, _) => w.Close(false);

		PwEntry? shown = null;
		void Show()
		{
			int iSel = Math.Max(0, list.SelectedIndex);
			shown = lVersions[iSel];
			restore.IsEnabled = iSel > 0;
			bool bShow = reveal.IsChecked == true;
			revealIcon.Data = bShow ? Icons.EyeOff : Icons.Eye;
			ToolTip.SetTip(reveal, bShow ? T("Hide password") : T("Show password"));
			details.Children.Clear();
			details.RowDefinitions.Clear();

			void Row(string strLabel, Control value)
			{
				int iRow = details.RowDefinitions.Count;
				details.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
				var label = new TextBlock { Text = strLabel, Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
				Grid.SetRow(label, iRow);
				Grid.SetRow(value, iRow);
				Grid.SetColumn(value, 1);
				details.Children.Add(label);
				details.Children.Add(value);
			}
			Control Text(string str) => new SelectableTextBlock { Text = str, TextWrapping = TextWrapping.Wrap };
			// Hidden values are read only when shown
			Control Hidden(ProtectedString ps, params Control[] vExtra)
			{
				var tb = new SelectableTextBlock
				{
					Text = ps.IsEmpty ? string.Empty : (bShow ? Secrets.Read(ps) : Mask),
					FontFamily = (FontFamily)Application.Current!.FindResource("KpMono")!,
					TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
				};
				if(vExtra.Length == 0) return tb;
				var row = new DockPanel();
				var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
				foreach(Control c in vExtra) { (c.Parent as Panel)?.Children.Remove(c); buttons.Children.Add(c); }
				DockPanel.SetDock(buttons, Dock.Right);
				row.Children.Add(buttons);
				row.Children.Add(tb);
				return row;
			}

			Row(T("Title"), Text(shown.Strings.ReadSafe(PwDefs.TitleField)));
			Row(T("Username"), Text(shown.Strings.ReadSafe(PwDefs.UserNameField)));
			ProtectedString psPassword = shown.Strings.GetSafe(PwDefs.PasswordField);
			copy.IsEnabled = reveal.IsEnabled = !psPassword.IsEmpty;
			Row(T("Password"), Hidden(psPassword, reveal, copy));
			Row(T("Website"), Text(shown.Strings.ReadSafe(PwDefs.UrlField)));
			Row(T("Notes"), Text(shown.Strings.ReadSafe(PwDefs.NotesField)));
			Row(T("Tags"), Text(string.Join(", ", shown.Tags)));
			Row(T("Expires"), Text(shown.Expires ? ShortDate(shown.ExpiryTime.ToLocalTime()) : T("Never")));
			foreach(var kv in shown.Strings.Where(kv => !PwDefs.IsStandardField(kv.Key) && !Totp.IsTotpField(kv.Key) && !Passkey.IsPasskeyField(kv.Key))
				.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase))
				Row(kv.Key, kv.Value.IsProtected ? Hidden(kv.Value) : Text(kv.Value.ReadString()));
			if(shown.Strings.Any(kv => Totp.IsTotpField(kv.Key))) Row(T("One-time code"), Text("✓"));
			if(Passkey.FromEntry(shown) is Passkey k)
				Row(T("Passkey"), Text(k.UserName.Length > 0 ? T("{0} on {1}", k.UserName, k.RelyingParty) : k.RelyingParty));
			if(shown.Binaries.UCount > 0)
				Row(T("Attachments"), Text(string.Join("\n", shown.Binaries.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)
					.Select(kv => $"{kv.Key} ({EntryPanel.FormatSize(kv.Value.Length)})"))));
		}

		list.SelectionChanged += (_, _) => { reveal.IsChecked = false; Show(); };
		reveal.IsCheckedChanged += (_, _) => Show();
		copy.Click += async (_, _) =>
		{
			if(shown == null) return;
			ProtectedString ps = shown.Strings.GetSafe(PwDefs.PasswordField);
			// For the main window, which outlives this one and clears it later
			if(!ps.IsEmpty) await SecureClipboard.Instance.CopyAsync(owner, Secrets.Read(ps), T("Password"));
		};
		restore.Click += async (_, _) =>
		{
			if(shown == null || shown == pe) return;
			PwEntry v = shown;
			string? strAnswer = await Dialogs.AskAsync(w, T("Restore this version"),
				T("“{0}” goes back to how it was on {1}. The version you have now is kept in its history, so you can switch back.",
					strTitle, When(v.LastModificationTime)), T("Restore"), T("Cancel"));
			if(strAnswer != T("Restore")) return;
			EntryHistory.Restore(pe, v, pd);
			w.Close(true);
		};

		var header = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 14) };
		header.Children.Add(new TextBlock { Text = T("History"), FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
		header.Children.Add(new TextBlock { Text = strTitle, Classes = { "caption" }, TextTrimming = TextTrimming.CharacterEllipsis });

		var right = new Border
		{
			BorderBrush = owner.TryFindResource("KpBorder", owner.ActualThemeVariant, out object? oBorder) ? oBorder as IBrush : null, BorderThickness = new Thickness(1, 0, 0, 0),
			Padding = new Thickness(20, 0, 0, 0),
			Child = new ScrollViewer { Content = details, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
		};
		var body = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*"), ColumnSpacing = 20 };
		Grid.SetColumn(right, 1);
		body.Children.Add(left);
		body.Children.Add(right);

		var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
		buttons.Children.Add(restore);
		buttons.Children.Add(close);

		var root = new DockPanel { Margin = new Thickness(24) };
		DockPanel.SetDock(header, Dock.Top);
		DockPanel.SetDock(buttons, Dock.Bottom);
		root.Children.Add(header);
		root.Children.Add(buttons);
		root.Children.Add(body);
		w.Content = root;
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape) w.Close(false); };

		list.SelectedIndex = 0;
		Show();
		w.Opened += (_, _) => list.Focus();
		return w.ShowDialog<bool>(owner);
	}

	private static string When(DateTime dtUtc)
	{
		DateTime dt = dtUtc.ToLocalTime();
		return ShortDate(dt) + " " + dt.ToString("HH:mm");
	}
}
