using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KeePassAvalonia.Views;

/// <summary>Small modal message and question dialogs.</summary>
public static class Dialogs
{
	/// <summary>Returns the chosen button text, or null if dismissed.
	/// The first button is the default.</summary>
	public static Task<string?> AskAsync(Window owner, string strTitle, string strMessage, params string[] vButtons)
	{
		var w = new Window
		{
			Title = strTitle,
			SizeToContent = SizeToContent.WidthAndHeight,
			MaxWidth = 520,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		var buttons = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Spacing = 8,
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0, 20, 0, 0)
		};
		for(int i = 0; i < vButtons.Length; ++i)
		{
			string strButton = vButtons[i];
			var b = new Button { Content = strButton, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
			if(i == 0) { b.Classes.Add("accent"); b.IsDefault = true; }
			b.Click += (s, e) => w.Close(strButton);
			buttons.Children.Add(b);
		}

		w.Content = new StackPanel
		{
			Margin = new Thickness(24),
			Children =
			{
				new TextBlock { Text = strTitle, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) },
				new TextBlock { Text = strMessage, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
				buttons
			}
		};
		w.KeyDown += (s, e) => { if(e.Key == Key.Escape) w.Close(null); };

		return w.ShowDialog<string?>(owner);
	}

	/// <summary>Asks for a single line of text. Returns the trimmed text,
	/// or null if cancelled.</summary>
	public static Task<string?> PromptAsync(Window owner, string strTitle, string strLabel,
		string strInitial, string strOk)
	{
		var w = new Window
		{
			Title = strTitle,
			SizeToContent = SizeToContent.Height,
			Width = 420,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		var tb = new TextBox { Text = strInitial };
		var ok = new Button { Content = strOk, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = "Cancel", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };

		void UpdateOk() => ok.IsEnabled = !string.IsNullOrWhiteSpace(tb.Text);
		tb.TextChanged += (_, _) => UpdateOk();
		UpdateOk();
		ok.Click += (_, _) => { if(ok.IsEnabled) w.Close(tb.Text!.Trim()); };
		cancel.Click += (_, _) => w.Close(null);

		w.Content = new StackPanel
		{
			Margin = new Thickness(24),
			Spacing = 8,
			Children =
			{
				new TextBlock { Text = strTitle, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) },
				new TextBlock { Text = strLabel },
				tb,
				new StackPanel
				{
					Orientation = Orientation.Horizontal, Spacing = 8,
					HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
					Children = { cancel, ok }
				}
			}
		};
		w.KeyDown += (s, e) => { if(e.Key == Key.Escape) w.Close(null); };
		w.Opened += (_, _) => { tb.Focus(); tb.SelectAll(); };

		return w.ShowDialog<string?>(owner);
	}

	public static Task ShowErrorAsync(Window owner, string strTitle, string strMessage) =>
		AskAsync(owner, strTitle, strMessage, "OK");
}
