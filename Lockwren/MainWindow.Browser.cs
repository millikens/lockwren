using KeePassLib;
using Lockwren.Services;
using Lockwren.Views;

namespace Lockwren;

/// <summary>Browser integration: the KeePassXC-Browser extension asks, the
/// window answers (and asks the user where it has to).</summary>
public partial class MainWindow : IBrowserHost
{
	private BrowserProtocol? m_browserProtocol;
	private BrowserServer? m_browserServer;
	private bool m_bBrowserUnlocked;
	// One question at a time, however many tabs ask at once
	private readonly SemaphoreSlim m_browserAsk = new(1, 1);

	private void StartBrowserIntegration()
	{
		if(!m_settings.BrowserIntegration) return;
		// Again at each start, so a Lockwren that was moved is still found
		string? strError = BrowserRegistration.Enable(m_settings) ?? StartBrowserServer();
		m_settings.Save();
		if(strError != null && m_vm != null) m_vm.StatusMessage = strError;
	}

	private string? StartBrowserServer()
	{
		if(m_browserServer != null) return null;
		m_browserProtocol ??= new BrowserProtocol(this);
		var server = new BrowserServer(m_browserProtocol);
		string? strError = server.Start();
		if(strError != null) { server.Dispose(); return strError; }
		m_browserServer = server;
		m_bBrowserUnlocked = false;
		UpdateBrowsers();
		return null;
	}

	private string? SetBrowserIntegration(bool bOn)
	{
		if(bOn)
		{
			string? strError = BrowserRegistration.Enable(m_settings) ?? StartBrowserServer();
			if(strError != null) { BrowserRegistration.Disable(m_settings); m_settings.Save(); return strError; }
		}
		else
		{
			BrowserRegistration.Disable(m_settings);
			m_browserServer?.Dispose();
			m_browserServer = null;
		}
		m_settings.BrowserIntegration = bOn;
		m_settings.Save();
		return null;
	}

	private Task ShowBrowserSettingsAsync() =>
		BrowserDialogs.ShowSettingsAsync(this, m_settings, m_cover == null ? m_vm?.Database : null, SetBrowserIntegration,
			() => ((IBrowserHost)this).Changed());

	/// <summary>Tells connected browsers when the database locks or
	/// unlocks, so the extension updates its icon and logins.</summary>
	private void UpdateBrowsers()
	{
		bool bUnlocked = m_vm != null && m_cover == null;
		if(bUnlocked == m_bBrowserUnlocked) return;
		m_bBrowserUnlocked = bUnlocked;
		if(!bUnlocked) m_browserProtocol?.ResetSessions();
		m_browserServer?.Broadcast(BrowserProtocol.Notice(bUnlocked));
	}

	private void BringForBrowser()
	{
		BringToFront();
		// Over the browser even when Windows won't hand over the focus
		Topmost = true;
		Topmost = false;
	}

	private async Task<T> AskForBrowserAsync<T>(Func<Task<T>> ask, T denied)
	{
		await m_browserAsk.WaitAsync();
		try
		{
			if(m_vm == null || m_cover != null) return denied;
			BringForBrowser();
			return await ask();
		}
		finally { m_browserAsk.Release(); }
	}

	// ---- IBrowserHost ----------------------------------------------------

	PwDatabase? IBrowserHost.Database => m_cover == null ? m_vm?.Database : null;

	void IBrowserHost.RequestUnlock() => BringForBrowser();

	Task<string?> IBrowserHost.AskConnectionNameAsync() => AskForBrowserAsync(() => Dialogs.PromptAsync(this, "Connect a browser?",
		$"The KeePassXC-Browser extension wants to connect to {m_vm?.FileName}. Give it a name you'll recognise, such as the browser and computer:",
		"Browser", "Connect"), null);

	Task<bool> IBrowserHost.ConfirmReplaceConnectionAsync(string strName) => AskForBrowserAsync(async () =>
		await Dialogs.AskAsync(this, "Replace a connection?", $"A browser named “{strName}” is already connected. Replace it with this one?",
			"Replace", "Cancel") == "Replace", false);

	Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> IBrowserHost.AskAccessAsync(string strHost, IReadOnlyList<PwEntry> l) =>
		AskForBrowserAsync(() => BrowserDialogs.AskAccessAsync(this, strHost, l), ((IReadOnlyList<PwEntry>)Array.Empty<PwEntry>(), false));

	Task<bool> IBrowserHost.ConfirmUpdateAsync(PwEntry pe, string strHost) => AskForBrowserAsync(async () =>
		await Dialogs.AskAsync(this, "Update this login?",
			$"{strHost} wants to save a new username and password in “{pe.Strings.ReadSafe(PwDefs.TitleField)}”. The old ones stay in its history.",
			"Update", "Cancel") == "Update", false);

	Task<bool> IBrowserHost.ConfirmCreateGroupAsync(string strPath) => AskForBrowserAsync(async () =>
		await Dialogs.AskAsync(this, "Create a group?", $"The browser wants to save logins in a new group, “{strPath}”.",
			"Create", "Cancel") == "Create", false);

	Task<bool> IBrowserHost.ConfirmDeleteAsync(PwEntry pe) => AskForBrowserAsync(async () =>
		await Dialogs.AskAsync(this, "Delete this entry?",
			$"The browser wants to delete “{pe.Strings.ReadSafe(PwDefs.TitleField)}”. It goes to the recycle bin.",
			"Delete", "Cancel") == "Delete", false);

	Task<(bool Ok, PwEntry? Update)> IBrowserHost.ConfirmPasskeyAsync(string strRpId, string strUserName, IReadOnlyList<Passkey> existing) =>
		AskForBrowserAsync(async () =>
		{
			string strWho = strUserName.Length > 0 ? $"“{strUserName}”" : "you";
			Passkey? same = existing.FirstOrDefault(k => k.UserName == strUserName);
			if(same == null)
			{
				string? s = await Dialogs.AskAsync(this, "Save a passkey?",
					$"{strRpId} wants to create a passkey for {strWho}. Lockwren keeps it in this database, so it signs you in wherever the database is.",
					"Save passkey", "Cancel");
				return (s == "Save passkey", (PwEntry?)null);
			}
			string? strChoice = await Dialogs.AskAsync(this, "Replace the passkey?",
				$"There's already a passkey for {strWho} on {strRpId}, in “{same.Entry.Strings.ReadSafe(PwDefs.TitleField)}”. " +
				"Replace it with the new one, or keep both? A replaced passkey stops working on the site.",
				"Replace", "Keep both", "Cancel");
			return strChoice switch
			{
				"Replace" => (true, same.Entry),
				"Keep both" => (true, null),
				_ => (false, null)
			};
		}, (false, null));

	Task<Passkey?> IBrowserHost.ChoosePasskeyAsync(string strRpId, IReadOnlyList<Passkey> l) =>
		AskForBrowserAsync(() => BrowserDialogs.PickPasskeyAsync(this, strRpId, l), null);

	void IBrowserHost.Changed()
	{
		if(m_vm == null) return;
		m_vm.IsModified = true;
		if(!m_vm.IsEditing) m_vm.Reload();
	}

	void IBrowserHost.Lock() => _ = LockUnattendedAsync();

	void IBrowserHost.AutoType(string strSearch)
	{
		if(!OperatingSystem.IsWindows() || m_vm == null || m_view == null || m_cover != null || WinAutoType.IsTyping) return;
		IntPtr hTarget = WinAutoType.Target;
		if(hTarget == IntPtr.Zero) return;
		var l = BrowserUrl.Find(m_vm.Database, strSearch, string.Empty, false)
			.Where(AutoTypeSequence.IsEnabled)
			.Select(pe => new AutoTypeCandidate(pe, AutoTypeSequence.For(pe))).ToList();
		_ = AutoTypeMatchingAsync(m_vm, m_view, hTarget, l);
	}
}
