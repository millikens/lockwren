using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KeePassLib;
using Lockwren.Services;

namespace Lockwren.Views;

/// <summary>
/// Asks before auto-type types: which entry, if several fit, and whether to
/// type at all when the match was a guess (a title or website in the window
/// title) or the entry types something other than the usual login. Shows the
/// window and program it would go to, and any unusual sequence in full.
/// </summary>
public static class AutoTypePickDialog
{
	/// <summary>Keys pressed this soon after it opens are ignored, so typing
	/// already under way (or a program pressing Enter) can't answer it.</summary>
	private static readonly TimeSpan InputGrace = TimeSpan.FromMilliseconds(500);

	public static Task<AutoTypeCandidate?> ShowAsync(Window owner, string strWindow, string strProgram, IReadOnlyList<AutoTypeCandidate> l,
		AutoTypeTrust? trust = null)
	{
		var w = new Window
		{
			Title = l.Count == 1 ? "Auto-type" : "Choose an entry",
			SizeToContent = SizeToContent.Height,
			Width = 480,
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
			// With one entry, why it was picked is said below instead
			string strDetail = string.Join(" · ", new[] { strUser, strGroup, l.Count > 1 ? Why(c) : string.Empty }.Where(s => s.Length > 0));
			if(strDetail.Length > 0) item.Children.Add(new TextBlock { Text = strDetail, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
			if(!AutoTypeSequence.IsDefault(c.Sequence))
			{
				// Orange until accepted on this computer
				bool bTrusted = trust?.IsTrusted(pe, c.Sequence) == true;
				var seq = new TextBlock
				{
					Text = "Types: " + Shorten(c.Sequence) + (bTrusted ? "  (approved on this computer)" : string.Empty),
					FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), FontSize = 12, TextWrapping = TextWrapping.Wrap
				};
				if(bTrusted) seq.Opacity = 0.7;
				else seq.Foreground = Brushes.DarkOrange;
				item.Children.Add(seq);
			}
			list.Items.Add(item);
		}

		// Why it asks about the chosen entry, and the offer to stop asking
		// about its sequence (which can't stop a guess being asked about)
		var reasons = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
		var remember = new CheckBox { IsChecked = false, IsVisible = false };
		AutoTypeCandidate? Selected() => list.SelectedItem is StackPanel { Tag: AutoTypeCandidate c } ? c : null;
		list.SelectionChanged += (_, _) =>
		{
			AutoTypeCandidate? c = Selected();
			bool bUnapproved = c != null && !AutoTypeSequence.IsDefault(c.Sequence) && trust?.IsTrusted(c.Entry, c.Sequence) != true;
			string? strGuess = c == null ? null : Guess(c);
			var lWhy = new List<string>();
			if(strGuess != null && l.Count == 1) lWhy.Add(strGuess);
			if(bUnapproved) lWhy.Add("It types something other than the usual username, Tab, password, Enter.");
			reasons.Text = lWhy.Count == 0 ? string.Empty : "Asking because:" + string.Concat(lWhy.Select(s => Environment.NewLine + "• " + s));
			reasons.IsVisible = lWhy.Count > 0;

			remember.IsChecked = false;
			remember.IsVisible = trust != null && bUnapproved;
			remember.Content = strGuess == null ? "Don't ask about this sequence again on this computer" :
				"Approve this sequence on this computer (guesses are still checked with you)";
		};
		list.SelectedIndex = 0;

		var ok = new Button { Content = "Type", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = "Cancel", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };

		DateTime dtOpened = DateTime.MaxValue;
		bool TooSoon() => DateTime.UtcNow - dtOpened < InputGrace;
		void Choose()
		{
			if(TooSoon()) return;
			if(Selected() is not AutoTypeCandidate c) return;
			if(remember.IsVisible && remember.IsChecked == true) trust?.Trust(c.Entry, c.Sequence);
			w.Close(c);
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
			dtOpened = DateTime.UtcNow;
			list.Focus();
			(list.ContainerFromIndex(0) as Control)?.Focus();
		};

		// The window's title as the program sets it (Notepad names a new file
		// after its first line), so say that's what it is
		string strWhere = (strProgram.Length > 0 ? $"the {strProgram} window" : "the window") + $" titled “{Shorten(strWindow)}”";
		var panel = new StackPanel { Margin = new Thickness(24), Spacing = 8 };
		panel.Children.Add(new TextBlock { Text = l.Count == 1 ? "Type this login?" : "Which entry?", FontSize = 18, FontWeight = FontWeight.SemiBold });
		panel.Children.Add(new TextBlock
		{
			Text = l.Count == 1 ? $"Lockwren will type it into {strWhere}." : $"Several entries fit {strWhere}. Lockwren will type the one you choose there.",
			TextWrapping = TextWrapping.Wrap
		});
		panel.Children.Add(list);
		panel.Children.Add(reasons);
		panel.Children.Add(remember);
		panel.Children.Add(new StackPanel
		{
			Orientation = Orientation.Horizontal, Spacing = 8,
			HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
			Children = { cancel, ok }
		});
		w.Content = panel;

		return w.ShowDialog<AutoTypeCandidate?>(owner);
	}

	private static string Why(AutoTypeCandidate c) => c.Kind switch
	{
		AutoTypeMatchKind.Rule => "window rule “" + Shorten(c.Rule, 40) + "”",
		AutoTypeMatchKind.Title => "its title is in the window's title",
		AutoTypeMatchKind.Host => "its website is in the window's title",
		_ => string.Empty
	};

	/// <summary>Why the entry is only a guess for the window, or null if it
	/// isn't one (a window rule naming the window, or picked by hand).</summary>
	private static string? Guess(AutoTypeCandidate c) => c.Kind switch
	{
		AutoTypeMatchKind.Title => $"Lockwren guessed this entry because its title, “{Shorten(c.Entry.Strings.ReadSafe(PwDefs.TitleField), 40)}”, " +
			"is in the window's title. Guesses are always checked with you.",
		AutoTypeMatchKind.Host => "Lockwren guessed this entry because its website is in the window's title. Guesses are always checked with you.",
		AutoTypeMatchKind.Rule when !AutoTypeMatch.IsSpecificRule(c.Rule) =>
			$"Its window rule, “{Shorten(c.Rule, 40)}”, could fit almost any window.",
		_ => null
	};

	private static string Shorten(string s, int nMax = 200)
	{
		s = s.ReplaceLineEndings(" ");
		return s.Length > nMax ? s[..nMax] + "…" : s;
	}
}
