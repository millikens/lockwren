using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>Asks for the setup key or otpauth:// link a site gives when
/// turning on two-factor sign-in, and shows the code it makes so it can be
/// checked against the site before saving.</summary>
public static class OtpSetupDialog
{
	/// <summary>The settings, or null if cancelled. The caller owns the result.</summary>
	public static Task<TotpSettings?> ShowAsync(Window owner, string strTitle)
	{
		var w = new Window
		{
			Title = T("Set up one-time code"),
			SizeToContent = SizeToContent.Height,
			Width = 460,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		var key = new TextBox
		{
			PasswordChar = '•', // Kept from input methods and accessibility tools until shown
			Classes = { "secret" }, // And from input methods when shown too
			IsUndoEnabled = false,
			PlaceholderText = T("Setup key or otpauth:// link"),
			FontFamily = (FontFamily)Application.Current!.FindResource("KpMono")!
		};
		Avalonia.Automation.AutomationProperties.SetName(key, T("Setup key"));
		var show = new CheckBox { Content = T("Show key") };
		show.IsCheckedChanged += (_, _) => key.PasswordChar = show.IsChecked == true ? '\0' : '•';

		var digits = new ComboBox { ItemsSource = new[] { "6", "7", "8" }, SelectedIndex = 0, MinWidth = 90 };
		var period = new ComboBox { ItemsSource = new[] { "30", "60" }, SelectedIndex = 0, MinWidth = 90 };
		var alg = new ComboBox { ItemsSource = new[] { "SHA-1", "SHA-256", "SHA-512" }, SelectedIndex = 0, MinWidth = 110 };
		var options = new Grid
		{
			ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"),
			RowDefinitions = new RowDefinitions("Auto,Auto"),
			ColumnSpacing = 12, RowSpacing = 4
		};
		void Opt(string strLabel, Control c, int iCol)
		{
			var tb = new TextBlock { Text = strLabel, Classes = { "caption" } };
			Grid.SetColumn(tb, iCol);
			Grid.SetColumn(c, iCol);
			Grid.SetRow(c, 1);
			options.Children.Add(tb);
			options.Children.Add(c);
		}
		Opt(T("Digits"), digits, 0);
		Opt(T("Seconds"), period, 1);
		Opt(T("Algorithm"), alg, 2);
		var expander = new Expander
		{
			Header = new TextBlock { Text = T("Options (only if the site says so)"), TextWrapping = TextWrapping.Wrap },
			Content = options,
			HorizontalAlignment = HorizontalAlignment.Stretch
		};
		Avalonia.Automation.AutomationProperties.SetName(expander, T("Options (only if the site says so)"));

		var preview = new TextBlock { FontSize = 22, FontWeight = FontWeight.SemiBold, FontFamily = key.FontFamily };
		var previewNote = new TextBlock { Classes = { "caption" }, TextWrapping = TextWrapping.Wrap };
		var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
		Avalonia.Automation.AutomationProperties.SetLiveSetting(error, Avalonia.Automation.AutomationLiveSetting.Assertive); // Said by screen readers when it appears
		if(owner.TryFindResource("KpBad", owner.ActualThemeVariant, out object? oBad) && oBad is IBrush brBad)
			error.Foreground = brBad;

		var ok = new Button { Content = T("Use code"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = T("Cancel"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };

		bool bFromLink = false;
		TotpSettings? Read()
		{
			string strKey = key.Text ?? string.Empty;
			TotpSettings? s = Totp.Parse(strKey, out string? strError);
			bFromLink = strKey.TrimStart().StartsWith("otpauth:", StringComparison.OrdinalIgnoreCase);
			if(s != null && !bFromLink)
			{
				s.Digits = 6 + digits.SelectedIndex;
				s.Period = period.SelectedIndex == 1 ? 60 : 30;
				s.Algorithm = (TotpAlgorithm)alg.SelectedIndex;
			}
			error.Text = strKey.Trim().Length == 0 ? string.Empty : strError ?? string.Empty;
			error.IsVisible = error.Text.Length > 0;
			return s;
		}

		void Update()
		{
			TotpSettings? s = Read();
			options.IsEnabled = !bFromLink;
			ToolTip.SetTip(options, bFromLink ? T("The link sets these") : null);
			ok.IsEnabled = s != null;
			if(s == null) { preview.Text = "— — —"; previewNote.Text = T("The code appears here."); return; }
			try
			{
				preview.Text = Totp.Format(Totp.Generate(s));
				previewNote.Text = T("Changes in {0} s. Check it matches what the site asks for.", Totp.SecondsLeft(s));
			}
			finally { s.Clear(); }
		}

		key.TextChanged += (_, _) => Update();
		foreach(ComboBox cb in new[] { digits, period, alg }) cb.SelectionChanged += (_, _) => Update();
		var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
		timer.Tick += (_, _) => Update();

		ok.Click += (_, _) => { if(Read() is TotpSettings s) w.Close(s); };
		cancel.Click += (_, _) => w.Close(null);
		w.KeyDown += (s, e) => { if(e.Key == Key.Escape) w.Close(null); };
		w.Opened += (_, _) => { Update(); timer.Start(); key.Focus(); };
		w.Closed += (_, _) => { timer.Stop(); key.Text = string.Empty; };

		string strEntryTitle = strTitle.Trim();
		w.Content = new StackPanel
		{
			Margin = new Thickness(24),
			Spacing = 10,
			Children =
			{
				new TextBlock { Text = T("Set up one-time code"), FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
				new TextBlock
				{
					Text = strEntryTitle.Length > 0
						? T("When you turn on two-factor sign-in for {0}, the site shows a QR code. Choose “Can't scan it?” or “Enter a key manually” to see the setup key, and paste it here. An otpauth:// link works too.", strEntryTitle)
						: T("When you turn on two-factor sign-in, the site shows a QR code. Choose “Can't scan it?” or “Enter a key manually” to see the setup key, and paste it here. An otpauth:// link works too."),
					TextWrapping = TextWrapping.Wrap
				},
				key,
				show,
				expander,
				new Border
				{
					Background = owner.TryFindResource("KpMonoBg", owner.ActualThemeVariant, out object? oBg) ? oBg as IBrush : null,
					CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 10), Margin = new Thickness(0, 4, 0, 0),
					Child = new StackPanel { Spacing = 2, Children = { preview, previewNote } }
				},
				error,
				new StackPanel
				{
					Orientation = Orientation.Horizontal, Spacing = 8,
					HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0),
					Children = { cancel, ok }
				}
			}
		};

		return w.ShowDialog<TotpSettings?>(owner);
	}
}
