using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>Picks an icon for an entry: one of Lockwren's plain icons, or any
/// of the logos the user imported.</summary>
public static class IconPickDialog
{
	/// <summary>A row; screen readers hear its name. It's also found by
	/// other words for it and by its websites.</summary>
	private sealed record Row(string Name, string[] Words, List<string> Sites, Func<EntryIcon?> Icon)
	{
		public override string ToString() => Name;
	}

	/// <summary>The icon, or null if cancelled.</summary>
	public static Task<EntryIcon?> ShowAsync(Window owner)
	{
		var w = new Window
		{
			Title = T("Choose an icon"),
			Width = 420,
			Height = 500,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		List<Row> lAll = GenericIcons.All.Select(g => new Row(g.Name, g.Own.Union(g.English).ToArray(), [], () => GenericIcons.Icon(g)))
			.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
			.Concat(BrandLogos.Imported.Select(b => new Row(b.Name, [b.Name], b.Domains, () => BrandLogos.Icon(b)))).ToList();
		var search = new TextBox { Name = "IconSearchBox", PlaceholderText = T("Search icons"), Margin = new Thickness(0, 0, 0, 10) };
		AutomationProperties.SetName(search, T("Search icons"));
		var list = new ListBox
		{
			Name = "IconList", ItemsSource = lAll,
			ItemTemplate = new FuncDataTemplate<Row>((r, _) =>
			{
				if(r == null) return null;
				EntryIcon? icon = r.Icon(); // Only the rows in view are made
				var row = new DockPanel { Margin = new Thickness(2) };
				row.Children.Add(new Border
				{
					Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 12, 0), Background = icon?.Background,
					Child = new Image { Source = icon?.Image, Width = 21, Height = 21 }
				});
				row.Children.Add(new TextBlock { Text = r.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
				return row;
			})
		};
		AutomationProperties.SetName(list, T("Choose an icon"));
		var none = new TextBlock { Text = T("No icons found."), Classes = { "caption" }, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(4, 8) };
		AutomationProperties.SetLiveSetting(none, AutomationLiveSetting.Polite);

		var ok = new Button { Content = T("Use icon"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true, IsEnabled = false };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = T("Cancel"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
		void Choose()
		{
			if(list.SelectedItem is Row r && r.Icon() is EntryIcon icon) w.Close(icon);
		}

		list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedItem is Row r && r.Icon() != null;
		search.TextChanged += (_, _) =>
		{
			string str = (search.Text ?? string.Empty).Trim();
			CompareInfo ci = CultureInfo.CurrentCulture.CompareInfo;
			List<Row> l = str.Length == 0 ? lAll : lAll.Where(r =>
				r.Words.Any(s => ci.IndexOf(s, str, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0) ||
				r.Sites.Any(d => d.StartsWith(str, StringComparison.OrdinalIgnoreCase))).ToList();
			list.ItemsSource = l;
			none.IsVisible = l.Count == 0;
			// Those that start with it are likelier than those with it somewhere inside
			list.SelectedItem = str.Length == 0 ? null : l.FirstOrDefault(r => ci.IsPrefix(r.Name, str, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)) ?? l.FirstOrDefault();
			if(list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
		};
		// Straight from the search box into the list
		search.KeyDown += (_, e) =>
		{
			if(e.Key != Key.Down || list.ItemCount == 0) return;
			if(list.SelectedIndex < 0) list.SelectedIndex = 0;
			list.ScrollIntoView(list.SelectedIndex);
			(list.ContainerFromIndex(list.SelectedIndex) as Control)?.Focus(NavigationMethod.Directional);
			e.Handled = true;
		};
		list.DoubleTapped += (_, e) => { if((e.Source as Visual)?.FindListBoxItem() == true) Choose(); };
		ok.Click += (_, _) => Choose();
		cancel.Click += (_, _) => w.Close(null);
		w.KeyDown += (_, e) => { if(e.Key == Key.Escape) w.Close(null); };
		w.Opened += (_, _) => search.Focus();

		var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
		buttons.Children.Add(cancel);
		buttons.Children.Add(ok);
		var root = new DockPanel { Margin = new Thickness(24) };
		var heading = new TextBlock { Text = T("Choose an icon"), Classes = { "heading" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
		foreach(Control c in new Control[] { heading, search, none }) { DockPanel.SetDock(c, Dock.Top); root.Children.Add(c); }
		DockPanel.SetDock(buttons, Dock.Bottom);
		root.Children.Add(buttons);
		root.Children.Add(list);
		w.Content = root;
		return w.ShowDialog<EntryIcon?>(owner);
	}

	/// <summary>Whether this is part of a row, not the list's scroll bar.</summary>
	private static bool FindListBoxItem(this Visual v)
	{
		for(Visual? p = v; p != null; p = Avalonia.VisualTree.VisualExtensions.GetVisualParent(p))
			if(p is ListBoxItem) return true;
		return false;
	}
}
