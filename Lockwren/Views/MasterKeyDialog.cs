using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using KeePassLib.Keys;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Views;

/// <summary>What the user chose: the new key and the key file it uses.</summary>
public sealed record MasterKeyChoice(CompositeKey Key, string? KeyFilePath);

/// <summary>Asks for the current master password, then a new password, a
/// key file, or both. Nothing is changed here; the caller applies the key.</summary>
public static class MasterKeyDialog
{
	public static Task<MasterKeyChoice?> ShowAsync(Window owner, CompositeKey keyCurrent, string strDbName)
	{
		var w = new Window
		{
			Title = T("Change master key"),
			SizeToContent = SizeToContent.Height,
			Width = 480,
			MaxHeight = 560, // A small laptop screen; the rest scrolls
			CanResize = false,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterOwner
		};

		TextBox Secret(string strName)
		{
			var tb = new TextBox { PasswordChar = '•', IsUndoEnabled = false, Classes = { "secret" } };
			Avalonia.Automation.AutomationProperties.SetName(tb, strName);
			return tb;
		}
		bool bHasPassword = MasterKeyChange.HasPassword(keyCurrent);
		TextBox current = Secret(T("Current master password"));
		TextBox newPw = Secret(T("New master password"));
		TextBox confirm = Secret(T("Confirm new master password"));
		var show = new CheckBox { Content = T("Show new password") };
		show.IsCheckedChanged += (_, _) =>
		{
			char ch = show.IsChecked == true ? '\0' : '•';
			newPw.PasswordChar = ch;
			confirm.PasswordChar = ch;
			confirm.IsEnabled = show.IsChecked != true; // Visible, so it needn't be typed twice
		};
		var strength = new TextBlock { Classes = { "caption" } };
		newPw.TextChanged += (_, _) =>
		{
			uint u = PasswordStrength.EstimateBits(newPw.Text);
			strength.Text = u > 0 ? PasswordStrength.Describe(u) : T("Leave empty to use only a key file.");
		};
		strength.Text = T("Leave empty to use only a key file.");

		// Key file: starts as the one in use, if any
		string? strKeyFile = MasterKeyChange.KeyFilePath(keyCurrent);
		var keyFileText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
		var choose = new Button { Content = T("Choose…") };
		var create = new Button { Content = T("Create new…") };
		var remove = new Button { Content = T("Remove") };
		var keyFileNote = new TextBlock { Classes = { "caption" }, TextWrapping = TextWrapping.Wrap };
		void UpdateKeyFile()
		{
			keyFileText.Text = strKeyFile != null ? Path.GetFileName(strKeyFile) : T("None");
			ToolTip.SetTip(keyFileText, strKeyFile);
			remove.IsVisible = strKeyFile != null;
			keyFileNote.IsVisible = strKeyFile != null;
			keyFileNote.Text = T("Keep a copy of the key file somewhere safe, apart from the database. Without it the database can't be opened.");
		}
		UpdateKeyFile();

		choose.Click += async (_, _) =>
		{
			IReadOnlyList<IStorageFile> l = await w.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
			{
				Title = T("Choose key file"),
				AllowMultiple = false
			});
			string? strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
			if(strPath != null && w.IsVisible) { strKeyFile = strPath; UpdateKeyFile(); }
		};
		create.Click += async (_, _) =>
		{
			IStorageFile? f = await w.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
			{
				Title = T("Create key file"),
				SuggestedFileName = (strDbName.Length > 0 ? strDbName : "Database") + ".keyx",
				DefaultExtension = "keyx",
				ShowOverwritePrompt = false // Refused below instead: a key file is never replaced
			});
			string? strPath = f?.TryGetLocalPath();
			if(strPath == null || !w.IsVisible) return; // Closed meanwhile (locked)
			try
			{
				MasterKeyChange.CreateKeyFile(strPath);
				strKeyFile = strPath;
				UpdateKeyFile();
			}
			catch(Exception ex) { await Dialogs.ShowErrorAsync(w, T("Couldn't create the key file"), ex.Message); }
		};
		remove.Click += (_, _) => { strKeyFile = null; UpdateKeyFile(); };

		var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
		Avalonia.Automation.AutomationProperties.SetLiveSetting(error, Avalonia.Automation.AutomationLiveSetting.Assertive); // Said by screen readers when it appears
		if(owner.TryFindResource("KpBad", owner.ActualThemeVariant, out object? oBad) && oBad is IBrush brBad)
			error.Foreground = brBad;

		var ok = new Button { Content = T("Change master key"), HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
		ok.Classes.Add("accent");
		var cancel = new Button { Content = T("Cancel"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };

		bool bAsking = false;
		ok.Click += async (_, _) =>
		{
			if(bAsking) return;
			string strNew = newPw.Text ?? string.Empty;
			string strConfirm = show.IsChecked == true ? strNew : confirm.Text ?? string.Empty;
			string strCurrent = current.Text ?? string.Empty;
			if(MasterKeyChange.HasPassword(keyCurrent) && strCurrent.Length > 0)
			{
				bAsking = true;
				ok.IsEnabled = false;
				bool bRight = await MasterKeyChange.CheckCurrentPasswordAsync(keyCurrent, strCurrent);
				ok.IsEnabled = true;
				bAsking = false;
				if(!w.IsVisible) return;
				if(!bRight)
				{
					error.Text = T("The current master password is wrong.");
					error.IsVisible = true;
					return;
				}
			}
			string? strError = MasterKeyChange.Build(keyCurrent, current.Text ?? string.Empty, strNew, strConfirm,
				strKeyFile, out CompositeKey? key);
			error.Text = strError ?? string.Empty;
			error.IsVisible = strError != null;
			if(key == null) return;

			uint uBits = PasswordStrength.EstimateBits(strNew);
			if(strKeyFile == null && uBits < PasswordStrength.WeakBelowBits)
			{
				bAsking = true;
				string strUseIt = T("Use it anyway");
				string? strChoice = await Dialogs.AskAsync(w, T("Use a weak master password?"),
					T("This password could be guessed quickly by someone who gets a copy of the database file. A longer one, such as four or five random words, is much safer."),
					T("Choose another"), strUseIt);
				bAsking = false;
				if(strChoice != strUseIt) { newPw.Focus(); newPw.SelectAll(); return; }
			}
			w.Close(new MasterKeyChoice(key, strKeyFile));
		};
		cancel.Click += (_, _) => w.Close(null);
		w.KeyDown += (s, e) => { if(e.Key == Key.Escape && !bAsking) w.Close(null); };
		w.Opened += (_, _) => (bHasPassword ? current : newPw).Focus();
		w.Closed += (_, _) => { foreach(TextBox tb in new[] { current, newPw, confirm }) tb.Text = string.Empty; };

		TextBlock Label(string s) => new TextBlock { Text = s, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
		var panel = new StackPanel { Margin = new Thickness(24, 24, 24, 0), Spacing = 6 };
		panel.Children.Add(new TextBlock { Text = T("Change master key"), FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
		panel.Children.Add(new TextBlock
		{
			Text = T("Lockwren saves with the new key straight away; if that save fails, the old key stays. Copies of the file made before now, such as backups or synced copies, still open with the old key."),
			TextWrapping = TextWrapping.Wrap
		});
		if(bHasPassword) { panel.Children.Add(Label(T("Current master password"))); panel.Children.Add(current); }
		panel.Children.Add(Label(T("New master password")));
		panel.Children.Add(newPw);
		panel.Children.Add(strength);
		panel.Children.Add(Label(T("Confirm new master password")));
		panel.Children.Add(confirm);
		panel.Children.Add(show);
		panel.Children.Add(Label(T("Key file (optional)")));
		var keyRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
		var keyButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { choose, create, remove } };
		Grid.SetColumn(keyButtons, 1);
		keyRow.Children.Add(keyFileText);
		keyRow.Children.Add(keyButtons);
		panel.Children.Add(keyRow);
		panel.Children.Add(keyFileNote);
		// The error and the buttons stay in sight below the options, which scroll
		var bottom = new StackPanel { Margin = new Thickness(24, 8, 24, 24), Spacing = 6 };
		bottom.Children.Add(error);
		bottom.Children.Add(new StackPanel
		{
			Orientation = Orientation.Horizontal, Spacing = 8,
			HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0),
			Children = { cancel, ok }
		});
		var root = new DockPanel();
		DockPanel.SetDock(bottom, Dock.Bottom);
		root.Children.Add(bottom);
		root.Children.Add(new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
		w.Content = root;

		return w.ShowDialog<MasterKeyChoice?>(owner);
	}
}
