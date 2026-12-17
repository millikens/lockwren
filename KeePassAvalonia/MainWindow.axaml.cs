using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KeePassAvalonia.Services;
using KeePassAvalonia.ViewModels;
using KeePassAvalonia.Views;
using KeePassLib;

namespace KeePassAvalonia;

public partial class MainWindow : Window
{
	private readonly AppSettings m_settings;
	private string? m_strInitialPath;
	private readonly DispatcherTimer m_autoLockTimer;
	private DatabaseViewModel? m_vm;
	private DateTime m_dtLastInput = DateTime.UtcNow;
	private bool m_bCloseConfirmed;

	public MainWindow() : this(AppSettings.Load(), null) { }

	public MainWindow(AppSettings s, string? strInitialPath)
	{
		m_settings = s;
		m_strInitialPath = strInitialPath;
		InitializeComponent();
		ShowUnlock();

		// Any keyboard or mouse activity postpones auto-lock
		AddHandler(KeyDownEvent, (s, e) => m_dtLastInput = DateTime.UtcNow, RoutingStrategies.Tunnel, true);
		AddHandler(PointerMovedEvent, (s, e) => m_dtLastInput = DateTime.UtcNow, RoutingStrategies.Tunnel, true);
		AddHandler(PointerPressedEvent, (s, e) => m_dtLastInput = DateTime.UtcNow, RoutingStrategies.Tunnel, true);

		m_autoLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
		m_autoLockTimer.Tick += async (s, e) =>
		{
			// With unsaved changes, auto-lock waits rather than discarding them
			if(m_vm == null || m_vm.IsModified || m_vm.IsEditing || m_settings.AutoLockMinutes <= 0) return;
			if(OwnedWindows.Count > 0) return; // A dialog is open
			if((DateTime.UtcNow - m_dtLastInput).TotalMinutes >= m_settings.AutoLockMinutes)
				await LockAsync();
		};
		m_autoLockTimer.Start();
	}

	private void ShowUnlock()
	{
		var v = new UnlockView(m_settings, m_strInitialPath);
		m_strInitialPath = null;
		v.Unlocked += OpenDatabase;
		Host.Content = v;
		Title = "KeePass";
	}

	/// <summary>Shows an already unlocked database.</summary>
	public void OpenDatabase(PwDatabase pd, string strPath)
	{
		m_vm = new DatabaseViewModel(pd, strPath) { AutoSave = m_settings.AutoSave };
		m_vm.PropertyChanged += (s, e) =>
		{
			if(m_vm == null) return;
			if(e.PropertyName == nameof(DatabaseViewModel.WindowTitle)) Title = m_vm.WindowTitle;
			else if(e.PropertyName == nameof(DatabaseViewModel.AutoSave) && m_settings.AutoSave != m_vm.AutoSave)
			{
				m_settings.AutoSave = m_vm.AutoSave;
				m_settings.Save();
			}
		};
		Title = m_vm.WindowTitle;

		var v = new DatabaseView(m_vm);
		v.LockRequested += LockAsync;
		Host.Content = v;
		m_dtLastInput = DateTime.UtcNow;
	}

	/// <summary>Closes the database; asks first if there are unsaved changes.</summary>
	public async Task<bool> LockAsync()
	{
		if(m_vm == null) return true;
		if(!await ConfirmUnsavedAsync("lock")) return false;

		await SecureClipboard.Instance.ClearAsync();
		m_vm.Database.Close();
		m_vm = null;
		ShowUnlock();
		return true;
	}

	private async Task<bool> ConfirmUnsavedAsync(string strAction)
	{
		if(m_vm != null && m_vm.IsEditing)
		{
			string? strEdit = await Dialogs.AskAsync(this, "Discard your edits?",
				$"You are editing an entry. If you {strAction} now, the changes to it are lost.",
				"Discard", "Keep editing");
			if(strEdit != "Discard") return false;
		}
		if(m_vm == null || !m_vm.IsModified) return true;

		// Auto-save: write what's pending now; only ask if that fails
		if(m_vm.AutoSave)
		{
			try { await m_vm.SaveAsync(); return true; }
			catch(Exception) { } // Falls through to the question, which shows the error if saving fails again
		}

		string? strChoice = await Dialogs.AskAsync(this, "Save changes?",
			$"{m_vm.FileName} has unsaved changes. Save them before you {strAction}?",
			"Save", "Don't save", "Cancel");
		if(strChoice == "Save")
		{
			try { await m_vm.SaveAsync(); }
			catch(Exception ex)
			{
				await Dialogs.ShowErrorAsync(this, "Couldn't save", ex.Message);
				return false;
			}
			return true;
		}
		return strChoice == "Don't save";
	}

	protected override async void OnClosing(WindowClosingEventArgs e)
	{
		base.OnClosing(e);
		if(m_bCloseConfirmed || m_vm == null || (!m_vm.IsModified && !m_vm.IsEditing)) { await SecureClipboard.Instance.ClearAsync(); return; }

		e.Cancel = true;
		if(!await ConfirmUnsavedAsync("close")) return;
		m_bCloseConfirmed = true;
		await SecureClipboard.Instance.ClearAsync();
		Close();
	}
}
