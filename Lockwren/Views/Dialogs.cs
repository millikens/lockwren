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

	/// <summary>The tallest a dialog gets: it fits a small laptop screen (1366
	/// × 768 at 125%) even with large text.</summary>
	public const double MaxHeight = 560;

	/// <summary>Keeps a dialog laid out as one panel, with its buttons last,
	/// within a small screen: with large text or a long language, what's
	/// above the buttons scrolls, and the buttons stay in sight.</summary>
	public static void FitScreen(Window w)
	{
		w.MaxHeight = MaxHeight;
		if(w.Content is not StackPanel p || p.Children.Count < 2) return;
		Control buttons = p.Children[^1];
		w.Content = null;
		p.Children.RemoveAt(p.Children.Count - 1);
		// A row of buttons goes onto two lines rather than off the side
		if(buttons is StackPanel { Orientation: Orientation.Horizontal } row)
		{
			var wrap = new WrapPanel { ItemSpacing = row.Spacing, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = row.Margin };
			while(row.Children.Count > 0)
			{
				Control c = row.Children[0];
				row.Children.RemoveAt(0);
				wrap.Children.Add(c);
			}
			buttons = wrap;
		}
		Thickness m = p.Margin;
		p.Margin = new Thickness(m.Left, m.Top, m.Right, 0);
		var bottom = new Border { Padding = new Thickness(m.Left, p.Spacing, m.Right, m.Bottom), Child = buttons };
		var root = new DockPanel();
		DockPanel.SetDock(bottom, Dock.Bottom);
		root.Children.Add(bottom);
		root.Children.Add(new ScrollViewer { Content = p, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
		w.Content = root;
	}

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
				new TextBlock { Text = strTitle, Classes = { "heading" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) },
				new TextBlock { Text = strMessage, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
				buttons
			}
		};
		w.KeyDown += (s, e) => { if(e.Key == Key.Escape) w.Close(null); };

		FitScreen(w);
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
				new TextBlock { Text = strTitle, Classes = { "heading" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) },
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

		FitScreen(w);
		return w.ShowDialog<string?>(owner);
	}

	public static Task ShowErrorAsync(Window owner, string strTitle, string strMessage) =>
		AskAsync(owner, strTitle, strMessage, T("OK"));
}
