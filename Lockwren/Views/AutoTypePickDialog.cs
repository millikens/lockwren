using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeePassLib;
using Lockwren.Services;

namespace Lockwren.Views;

/// <summary>Asks which entry to type when several fit the window.</summary>
public static class AutoTypePickDialog
{
	public static Task<AutoTypeCandidate?> ShowAsync(Window owner, string strWindow, IReadOnlyList<AutoTypeCandidate> l)
	{
		var w = new Window
		{
			Title = "Choose an entry",
			SizeToContent = SizeToContent.Height,
			Width = 460,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		var list = new ListBox { MaxHeight = 320 };
		foreach(AutoTypeCandidate c in l)
		{
			PwEntry pe = c.Entry;
			string strUser = pe.Strings.ReadSafe(PwDefs.UserNameField);
			string strGroup = pe.ParentGroup?.ParentGroup != null ? pe.ParentGroup.Name : string.Empty;
			var item = new StackPanel { Spacing = 2, Margin = new Thickness(2, 4), Tag = c };
			item.Children.Add(new TextBlock { Text = pe.Strings.ReadSafe(PwDefs.TitleField), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
			string strDetail = string.Join(" · ", new[] { strUser, strGroup }.Where(s => s.Length > 0));
			if(strDetail.Length > 0) item.Children.Add(new TextBlock { Text = strDetail, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
			list.Items.Add(item);
		}
		list.SelectedIndex = 0;

		var ok = new Button { Content = "Type", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = "Cancel", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };

		void Choose()
		{
			if(list.SelectedItem is StackPanel { Tag: AutoTypeCandidate c }) w.Close(c);
		}
		ok.Click += (_, _) => Choose();
		list.DoubleTapped += (_, _) => Choose();
		cancel.Click += (_, _) => w.Close(null);
		w.KeyDown += (_, e) =>
		{
			if(e.Key == Key.Escape) { w.Close(null); e.Handled = true; }
			else if(e.Key == Key.Enter) { Choose(); e.Handled = true; }
		};
		w.Opened += (_, _) =>
		{
			list.Focus();
			(list.ContainerFromIndex(0) as Control)?.Focus();
		};

		var panel = new StackPanel { Margin = new Thickness(24), Spacing = 8 };
		panel.Children.Add(new TextBlock { Text = "Which entry?", FontSize = 18, FontWeight = FontWeight.SemiBold });
		panel.Children.Add(new TextBlock { Text = $"Several entries fit “{strWindow}”. Lockwren will type the one you choose there.", TextWrapping = TextWrapping.Wrap });
		panel.Children.Add(list);
		panel.Children.Add(new StackPanel
		{
			Orientation = Orientation.Horizontal, Spacing = 8,
			HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
			Children = { cancel, ok }
		});
		w.Content = panel;

		return w.ShowDialog<AutoTypeCandidate?>(owner);
	}
}
