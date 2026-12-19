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

	// Why integration isn't working although switched on; shown in its dialog
	private string? m_strBrowserProblem;

	private void StartBrowserIntegration()
	{
		if(!m_settings.BrowserIntegration) return;
		// Again at each start, so a Lockwren that was moved is still found
		m_strBrowserProblem = BrowserRegistration.Enable(m_settings) ?? StartBrowserServer();
		m_settings.Save();
		if(m_strBrowserProblem != null && m_vm != null) m_vm.StatusMessage = m_strBrowserProblem;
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
		m_strBrowserProblem = null;
		if(bOn)
		{
			string? strError = BrowserRegistration.Enable(m_settings) ?? StartBrowserServer();
			if(strError != null) { BrowserRegistration.Disable(m_settings); m_settings.Save(); return strError; }
		}
		else
		{
			// Server first: the browsers' helpers end, so their copies can go too
			m_browserServer?.Dispose();
			m_browserServer = null;
			BrowserRegistration.Disable(m_settings);
		}
		m_settings.BrowserIntegration = bOn;
		m_settings.Save();
		return null;
	}

	private Task ShowBrowserSettingsAsync() =>
		BrowserDialogs.ShowSettingsAsync(this, m_settings, m_cover == null ? m_vm?.Database : null, SetBrowserIntegration,
			() => ((IBrowserHost)this).Changed(), m_strBrowserProblem, () => m_browserProtocol?.ForgetUnknown());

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

	// Questions waiting their turn; past a few more are refused, so a page
	// asking over and over can't stack up dialogs
	private int m_nBrowserAsking;
	private const int MaxBrowserQuestions = 4;
	private DateTime m_dtLastUnlockRequest;

	private async Task<T> AskForBrowserAsync<T>(Func<Task<T>> ask, T denied)
	{
		if(m_nBrowserAsking >= MaxBrowserQuestions) return denied;
		++m_nBrowserAsking;
		try
		{
			await m_browserAsk.WaitAsync();
			try
			{
				// Locked, or about to lock (busy closing or merging)
				if(m_vm == null || m_cover != null || m_nBusy > 0) return denied;
				BringForBrowser();
				return await ask();
			}
			finally { m_browserAsk.Release(); }
		}
		finally { --m_nBrowserAsking; }
	}

	// ---- IBrowserHost ----------------------------------------------------

	PwDatabase? IBrowserHost.Database => m_cover == null && m_nBusy == 0 ? m_vm?.Database : null;

	void IBrowserHost.RequestUnlock()
	{
		// Not more than now and then, so nothing can keep pulling Lockwren forward
		if(DateTime.UtcNow - m_dtLastUnlockRequest < TimeSpan.FromSeconds(5)) return;
		m_dtLastUnlockRequest = DateTime.UtcNow;
		BringForBrowser();
	}

	Task<string?> IBrowserHost.AskConnectionNameAsync() => AskForBrowserAsync(() => Dialogs.PromptAsync(this, "Connect a browser?",
		$"A program on this computer, presenting itself as the KeePassXC-Browser extension, wants to connect to {m_vm?.FileName}. " +
		"If you just chose Connect in the extension, give it a name you'll recognise, such as the browser and computer. Otherwise, cancel.",
		string.Empty, "Connect"), null);

	Task<bool> IBrowserHost.ConfirmReplaceConnectionAsync(string strName) => AskForBrowserAsync(async () =>
		await Dialogs.AskCarefullyAsync(this, "Replace a connection?",
			$"A browser named “{strName}” is already connected. Replacing it disconnects that browser. Replace it with this one?",
			"Replace", "Cancel") == "Replace", false);

	Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> IBrowserHost.AskAccessAsync(string strHost, string? strFormHost, IReadOnlyList<PwEntry> l) =>
		AskForBrowserAsync(() => BrowserDialogs.AskAccessAsync(this, strHost, strFormHost, l), ((IReadOnlyList<PwEntry>)Array.Empty<PwEntry>(), false));

	/// <summary>Text from a website or a database, fit to quote: one line, not too long.</summary>
	internal static string Quote(string s, int nMax = 80)
	{
		s = new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
		return s.Length > nMax ? s[..nMax] + "…" : s;
	}

	Task<bool> IBrowserHost.ConfirmUpdateAsync(PwEntry pe, string strHost) => AskForBrowserAsync(async () =>
		await Dialogs.AskCarefullyAsync(this, "Update this login?",
			$"{strHost} wants to save a new username and password in “{Quote(pe.Strings.ReadSafe(PwDefs.TitleField))}”. The old ones stay in its history.",
			"Update", "Cancel") == "Update", false);

	Task<bool> IBrowserHost.ConfirmCreateGroupAsync(string strPath) => AskForBrowserAsync(async () =>
		await Dialogs.AskCarefullyAsync(this, "Create a group?", $"The browser wants to save logins in a new group, “{Quote(strPath)}”.",
			"Create", "Cancel") == "Create", false);

	Task<bool> IBrowserHost.ConfirmDeleteAsync(PwEntry pe, bool bPermanent) => AskForBrowserAsync(async () =>
		await Dialogs.AskCarefullyAsync(this, "Delete this entry?",
			$"The browser wants to delete “{Quote(pe.Strings.ReadSafe(PwDefs.TitleField))}”. " +
			(bPermanent ? "This database has no recycle bin, so it's deleted for good." : "It goes to the recycle bin."),
			"Delete", "Cancel") == "Delete", false);

	/// <summary>"for example.com", or "for example.com (asked by login.example.com)"
	/// when a page asks for the domain above it.</summary>
	private static string Site(string strRpId, string strHost) =>
		strHost == strRpId ? strRpId : $"{strRpId} (asked by {strHost})";

	Task<(bool Ok, PwEntry? Update)> IBrowserHost.ConfirmPasskeyAsync(string strRpId, string strHost, string strUserName, IReadOnlyList<Passkey> sameAccount) =>
		AskForBrowserAsync(async () =>
		{
			string strWho = strUserName.Length > 0 ? $"“{Quote(strUserName)}”" : "you";
			Passkey? same = sameAccount.FirstOrDefault();
			if(same == null)
			{
				string? s = await Dialogs.AskCarefullyAsync(this, "Save a passkey?",
					$"{Site(strRpId, strHost)} wants to create a passkey for {strWho}. Lockwren keeps it in this database, so it signs you in wherever the database is.",
					"Cancel", "Save passkey");
				return (s == "Save passkey", (PwEntry?)null);
			}
			string? strChoice = await Dialogs.AskCarefullyAsync(this, "You already have a passkey here",
				$"{Site(strRpId, strHost)} wants a new passkey for {strWho}, and this database already has one for that account, " +
				$"in “{Quote(same.Entry.Strings.ReadSafe(PwDefs.TitleField))}”.\n\n" +
				"Keep both, or replace the old one? Replacing deletes the old passkey from this database (its entry's history keeps a copy). " +
				"The site may still list it, but you won't be able to sign in with it.",
				"Cancel", "Replace", "Keep both");
			return strChoice switch
			{
				"Replace" => (true, same.Entry),
				"Keep both" => (true, null),
				_ => (false, null)
			};
		}, (false, null));

	Task<Passkey?> IBrowserHost.ChoosePasskeyAsync(string strRpId, string strHost, IReadOnlyList<Passkey> l) =>
		AskForBrowserAsync(() => BrowserDialogs.PickPasskeyAsync(this, Site(strRpId, strHost), l), null);

	Task IBrowserHost.ShowPasskeyExistsAsync(string strRpId, string strHost) =>
		AskForBrowserAsync(async () =>
		{
			await Dialogs.AskCarefullyAsync(this, "You already have a passkey here",
				$"{Site(strRpId, strHost)} wanted to create a passkey, but you already have one for it in this database. Use that one to sign in.",
				"OK");
			return true;
		}, false);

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
		// Only into a browser: the request names a site, and the login for it
		// mustn't go to whatever other program happens to be in front
		IntPtr hTarget = WinAutoType.Target;
		if(hTarget == IntPtr.Zero || !WinAutoType.IsBrowser(hTarget)) return;
		var l = BrowserUrl.Find(m_vm.Database, strSearch, false)
			.Where(AutoTypeSequence.IsEnabled)
			.Select(pe => new AutoTypeCandidate(pe, AutoTypeSequence.For(pe))).ToList();
		_ = AutoTypeMatchingAsync(m_vm, m_view, hTarget, l);
	}
}
