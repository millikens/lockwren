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

	public static Task ShowErrorAsync(Window owner, string strTitle, string strMessage) =>
		AskAsync(owner, strTitle, strMessage, "OK");
}
