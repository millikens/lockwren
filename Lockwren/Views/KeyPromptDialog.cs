using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>A typed password and, if offered, a key file.</summary>
public sealed record KeyPromptResult(string Password, string? KeyFilePath);

/// <summary>Asks for a password (masked), and optionally a key file: to open
/// another database, or to confirm the master password before exporting.</summary>
public static class KeyPromptDialog
{
	public static Task<KeyPromptResult?> ShowAsync(Window owner, string strTitle, string strMessage, string strOk,
		bool bOfferKeyFile, Func<KeyPromptResult, Task<string?>>? fCheck = null)
	{
		var w = new Window
		{
			Title = strTitle,
			SizeToContent = SizeToContent.Height,
			Width = 440,
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		var pw = new TextBox { PasswordChar = '•', IsUndoEnabled = false, Classes = { "secret" } };
		Avalonia.Automation.AutomationProperties.SetName(pw, T("Password"));
		string? strKeyFile = null;
		var keyFileText = new TextBlock { Text = T("No key file"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
		var choose = new Button { Content = T("Choose key file…") };
		choose.Click += async (_, _) =>
		{
			IReadOnlyList<IStorageFile> l = await w.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
			{
				Title = T("Choose key file"),
				AllowMultiple = false
			});
			string? strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
			if(strPath == null || !w.IsVisible) return; // Closed meanwhile (locked)
			strKeyFile = strPath;
			keyFileText.Text = Path.GetFileName(strPath);
			ToolTip.SetTip(keyFileText, strPath);
		};

		var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
		Avalonia.Automation.AutomationProperties.SetLiveSetting(error, Avalonia.Automation.AutomationLiveSetting.Assertive); // Said by screen readers when it appears
		if(owner.TryFindResource("KpBad", owner.ActualThemeVariant, out object? oBad) && oBad is IBrush brBad)
			error.Foreground = brBad;

		var ok = new Button { Content = strOk, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = T("Cancel"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };

		bool bChecking = false;
		ok.Click += async (_, _) =>
		{
			if(bChecking) return;
			var r = new KeyPromptResult(pw.Text ?? string.Empty, strKeyFile);
			if(fCheck != null)
			{
				bChecking = true;
				ok.IsEnabled = false;
				string? strError;
				try { strError = await fCheck(r); }
				finally { bChecking = false; ok.IsEnabled = true; }
				if(strError != null)
				{
					error.Text = strError;
					error.IsVisible = true;
					pw.SelectAll();
					pw.Focus();
					return;
				}
			}
			w.Close(r);
		};
		cancel.Click += (_, _) => { if(!bChecking) w.Close(null); };
		w.KeyDown += (s, e) => { if(e.Key == Key.Escape && !bChecking) w.Close(null); };
		w.Opened += (_, _) => pw.Focus();
		w.Closed += (_, _) => pw.Text = string.Empty;

		var panel = new StackPanel { Margin = new Thickness(24), Spacing = 8 };
		panel.Children.Add(new TextBlock { Text = strTitle, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
		panel.Children.Add(new TextBlock { Text = strMessage, TextWrapping = TextWrapping.Wrap });
		panel.Children.Add(new TextBlock { Text = T("Master password"), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
		panel.Children.Add(pw);
		if(bOfferKeyFile)
		{
			var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
			Grid.SetColumn(choose, 1);
			row.Children.Add(keyFileText);
			row.Children.Add(choose);
			panel.Children.Add(row);
		}
		panel.Children.Add(error);
		panel.Children.Add(new StackPanel
		{
			Orientation = Orientation.Horizontal, Spacing = 8,
			HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
			Children = { cancel, ok }
		});
		w.Content = panel;

		return w.ShowDialog<KeyPromptResult?>(owner);
	}
}
