using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>Small modal message and question dialogs.</summary>
public static class Dialogs
{
	/// <summary>Keys and clicks this soon after a careful question opens are
	/// ignored: a question that pops up by itself (a browser asking) mustn't
	/// be answered by an Enter or a click meant for something else.</summary>
	public static readonly TimeSpan InputGrace = TimeSpan.FromMilliseconds(600);

	/// <summary>Returns the chosen button text, or null if dismissed.
	/// The first button is the default.</summary>
	public static Task<string?> AskAsync(Window owner, string strTitle, string strMessage, params string[] vButtons) =>
		AskAsync(owner, strTitle, strMessage, false, vButtons);

	/// <summary>A question nobody started: no default button (Enter does
	/// nothing), and nothing counts until it has been up a moment. The
	/// message is shown as it is, so put anything a website chose on its own
	/// line and keep it short.</summary>
	public static Task<string?> AskCarefullyAsync(Window owner, string strTitle, string strMessage, params string[] vButtons) =>
		AskAsync(owner, strTitle, strMessage, true, vButtons);

	private static Task<string?> AskAsync(Window owner, string strTitle, string strMessage, bool bCareful, string[] vButtons)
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
		DateTime dtOpened = DateTime.MaxValue;
		w.Opened += (_, _) => dtOpened = DateTime.UtcNow;
		for(int i = 0; i < vButtons.Length; ++i)
		{
			string strButton = vButtons[i];
			var b = new Button { Content = strButton, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
			if(i == 0) { b.Classes.Add("accent"); b.IsDefault = !bCareful; }
			b.Click += (s, e) => { if(!bCareful || DateTime.UtcNow - dtOpened >= InputGrace) w.Close(strButton); };
			buttons.Children.Add(b);
		}

		w.Content = new StackPanel
		{
			Margin = new Thickness(24),
			Children =
			{
				new TextBlock { Text = strTitle, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) },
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
		DateTime dtOpened = DateTime.MaxValue;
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
		var cancel = new Button { Content = T("Cancel"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };

		void UpdateOk() => ok.IsEnabled = !string.IsNullOrWhiteSpace(tb.Text);
		tb.TextChanged += (_, _) => UpdateOk();
		UpdateOk();
		ok.Click += (_, _) => { if(ok.IsEnabled && DateTime.UtcNow - dtOpened >= InputGrace) w.Close(tb.Text!.Trim()); };
		cancel.Click += (_, _) => w.Close(null);

		var label = new TextBlock { Text = strLabel, TextWrapping = TextWrapping.Wrap };
		Avalonia.Automation.AutomationProperties.SetLabeledBy(tb, label); // What screen readers call the box
		w.Content = new StackPanel
		{
			Margin = new Thickness(24),
			Spacing = 8,
			Children =
			{
				new TextBlock { Text = strTitle, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) },
				label,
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
		w.Opened += (_, _) => { dtOpened = DateTime.UtcNow; tb.Focus(); tb.SelectAll(); };

		return w.ShowDialog<string?>(owner);
	}

	public static Task ShowErrorAsync(Window owner, string strTitle, string strMessage) =>
		AskAsync(owner, strTitle, strMessage, T("OK"));
}
