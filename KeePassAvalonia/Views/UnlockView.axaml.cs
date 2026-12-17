using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KeePassAvalonia.Services;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Serialization;

namespace KeePassAvalonia.Views;

public partial class UnlockView : UserControl
{
	private static readonly FilePickerFileType g_kdbx = new FilePickerFileType("KeePass database")
	{
		Patterns = new[] { "*.kdbx" }
	};

	private readonly AppSettings m_settings;
	private string? m_strPath;
	private string? m_strKeyFile;
	private bool m_bCreate;

	public event Action<PwDatabase, string>? Unlocked;

	public UnlockView() : this(new AppSettings(), null) { }

	/// <param name="strPath">Database to preselect, e.g. from the command line.</param>
	public UnlockView(AppSettings s, string? strPath)
	{
		InitializeComponent();
		m_settings = s;
		if(strPath != null) m_strPath = Path.GetFullPath(strPath);
		else if(File.Exists(s.LastDatabasePath)) m_strPath = s.LastDatabasePath;
		if(File.Exists(s.LastKeyFilePath)) m_strKeyFile = s.LastKeyFilePath;

		PasswordBox.TextChanged += (_, _) => { HideError(); UpdateNewStrength(); };
		ConfirmBox.TextChanged += (_, _) => HideError();
		// Focus once the window is really shown; focus set while it is still
		// opening is lost
		Loaded += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => PasswordBox.Focus(),
			Avalonia.Threading.DispatcherPriority.Input);
		UpdateUi();
	}

	private void UpdateUi()
	{
		Heading.Text = m_bCreate ? "Create a database" : "Unlock database";
		ConfirmPanel.IsVisible = m_bCreate;
		PrimaryButton.Content = m_bCreate ? "Create" : "Unlock";
		SwitchModeButton.Content = m_bCreate ? "Open an existing database instead" : "Create a new database…";
		ChooseFileButton.Content = m_strPath == null ? (m_bCreate ? "Choose…" : "Open…") : "Change…";

		FileNameText.Text = m_strPath != null ? Path.GetFileName(m_strPath) : "No database selected";
		FilePathText.Text = m_strPath != null ? Path.GetDirectoryName(m_strPath) : "Choose a .kdbx file to unlock";

		KeyFileRow.IsVisible = m_strKeyFile != null;
		AddKeyFileButton.IsVisible = m_strKeyFile == null;
		KeyFileText.Text = m_strKeyFile != null ? "Key file: " + Path.GetFileName(m_strKeyFile) : string.Empty;
		UpdateNewStrength();
	}

	private void UpdateNewStrength()
	{
		if(!m_bCreate) return;
		uint u = PasswordStrength.EstimateBits(PasswordBox.Text);
		NewStrengthText.Text = PasswordStrength.Describe(u);
	}

	private void OnRevealChanged(object? sender, RoutedEventArgs e)
	{
		char ch = RevealToggle.IsChecked == true ? '\0' : '•';
		PasswordBox.PasswordChar = ch;
		ConfirmBox.PasswordChar = ch;
		RevealToggle.Content = RevealToggle.IsChecked == true ? "Hide" : "Show";
	}

	private async void OnChooseFile(object? sender, RoutedEventArgs e)
	{
		IStorageProvider? sp = TopLevel.GetTopLevel(this)?.StorageProvider;
		if(sp == null) return;

		string? strPath;
		if(m_bCreate)
		{
			IStorageFile? f = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
			{
				Title = "Create database",
				SuggestedFileName = "Passwords.kdbx",
				DefaultExtension = "kdbx",
				FileTypeChoices = new[] { g_kdbx }
			});
			strPath = f?.TryGetLocalPath();
		}
		else
		{
			IReadOnlyList<IStorageFile> l = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
			{
				Title = "Open database",
				AllowMultiple = false,
				FileTypeFilter = new[] { g_kdbx, FilePickerFileTypes.All }
			});
			strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
		}

		if(strPath == null) return;
		m_strPath = strPath;
		HideError();
		UpdateUi();
		PasswordBox.Focus();
	}

	private async void OnChooseKeyFile(object? sender, RoutedEventArgs e)
	{
		IStorageProvider? sp = TopLevel.GetTopLevel(this)?.StorageProvider;
		if(sp == null) return;

		IReadOnlyList<IStorageFile> l = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = "Choose key file",
			AllowMultiple = false
		});
		string? strPath = l.Count > 0 ? l[0].TryGetLocalPath() : null;
		if(strPath == null) return;

		m_strKeyFile = strPath;
		UpdateUi();
	}

	private void OnRemoveKeyFile(object? sender, RoutedEventArgs e)
	{
		m_strKeyFile = null;
		UpdateUi();
	}

	private void OnSwitchMode(object? sender, RoutedEventArgs e)
	{
		m_bCreate = !m_bCreate;
		m_strPath = m_bCreate ? null : (File.Exists(m_settings.LastDatabasePath) ? m_settings.LastDatabasePath : null);
		PasswordBox.Text = string.Empty;
		ConfirmBox.Text = string.Empty;
		HideError();
		UpdateUi();
	}

	private async void OnPrimary(object? sender, RoutedEventArgs e)
	{
		if(m_strPath == null) { ShowError(m_bCreate ? "Choose where to save the new database." : "Choose a database to open."); return; }

		string strPassword = PasswordBox.Text ?? string.Empty;
		if(m_bCreate)
		{
			if(strPassword.Length == 0 && m_strKeyFile == null) { ShowError("Enter a master password."); return; }
			if(strPassword != (ConfirmBox.Text ?? string.Empty)) { ShowError("The two passwords don't match."); return; }
		}

		CompositeKey key;
		try { key = BuildKey(strPassword); }
		catch(Exception ex) { ShowError("Couldn't read the key file: " + ex.Message); return; }

		SetBusy(true);
		string strPath = m_strPath;
		PwDatabase pd = new PwDatabase();
		try
		{
			IOConnectionInfo ioc = IOConnectionInfo.FromPath(strPath);
			if(m_bCreate) await Task.Run(() => CreateDatabase(pd, ioc, key, strPath));
			else await Task.Run(() => pd.Open(ioc, key, null));
		}
		catch(InvalidCompositeKeyException)
		{
			SetBusy(false);
			ShowError(m_strKeyFile != null ? "The master password or key file is wrong." : "The master password is wrong.");
			PasswordBox.SelectAll();
			PasswordBox.Focus();
			return;
		}
		catch(Exception ex)
		{
			SetBusy(false);
			ShowError(ex.Message);
			return;
		}

		m_settings.LastDatabasePath = strPath;
		m_settings.LastKeyFilePath = m_strKeyFile;
		m_settings.Save();

		PasswordBox.Text = string.Empty;
		ConfirmBox.Text = string.Empty;
		SetBusy(false);
		Unlocked?.Invoke(pd, strPath);
	}

	private CompositeKey BuildKey(string strPassword)
	{
		var key = new CompositeKey();
		if(strPassword.Length > 0 || m_strKeyFile == null) key.AddUserKey(new KcpPassword(strPassword));
		if(m_strKeyFile != null) key.AddUserKey(new KcpKeyFile(m_strKeyFile));
		return key;
	}

	private static void CreateDatabase(PwDatabase pd, IOConnectionInfo ioc, CompositeKey key, string strPath)
	{
		pd.New(ioc, key);
		string strName = Path.GetFileNameWithoutExtension(strPath);
		pd.Name = strName;
		pd.RootGroup.Name = strName;

		// Argon2id, KeePass's default memory and iteration settings
		pd.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();

		foreach(string strGroup in new[] { "General", "Email", "Banking", "Shopping", "Work" })
			pd.RootGroup.AddGroup(new PwGroup(true, true, strGroup, PwIcon.Folder), true);

		pd.Save(null);
	}

	private void SetBusy(bool b)
	{
		Busy.IsVisible = b;
		PrimaryButton.IsEnabled = !b;
		PasswordBox.IsEnabled = !b;
		ConfirmBox.IsEnabled = !b;
		ChooseFileButton.IsEnabled = !b;
		SwitchModeButton.IsEnabled = !b;
	}

	private void ShowError(string strMessage)
	{
		ErrorText.Text = strMessage;
		ErrorText.IsVisible = true;
	}

	private void HideError() => ErrorText.IsVisible = false;
}
