using KeePassLib;
using Lockwren.ViewModels;
using Lockwren.Services;
using Lockwren.Views;
using static Lockwren.Services.Lang;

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
		if(!BrowserRegistration.IsSupported)
		{
			// The Store build registers nothing and copies no proxy: it only
			// answers. A browser reaches it once something outside its package
			// has told the browser which proxy to start.
			m_strBrowserProblem = StartBrowserServer();
#if LOCKWREN_STORE
			if(OperatingSystem.IsWindows()) StoreSpike.Log("browser-server", m_strBrowserProblem ?? "listening");
#endif
		}
		else
		{
			// Again at each start, so a Lockwren that was moved is still found
			m_strBrowserProblem = BrowserRegistration.Enable(m_settings) ?? StartBrowserServer();
			m_settings.Save();
		}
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
		BrowserDialogs.ShowSettingsAsync(this, m_settings, m_cover == null ? m_vm?.CurrentDatabase.Database : null, SetBrowserIntegration,
			() => { if(m_vm?.CurrentDatabase.Database is PwDatabase pd) ((IBrowserHost)this).Changed(pd); }, m_strBrowserProblem, () => m_browserProtocol?.ForgetUnknown());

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

	PwDatabase? IBrowserHost.Database => m_cover == null && m_nBusy == 0 ? m_vm?.CurrentDatabase.Database : null;

	IReadOnlyList<PwDatabase> IBrowserHost.Databases =>
		m_cover == null && m_nBusy == 0 ? OpenVms.Select(v => v.Database).ToList() : Array.Empty<PwDatabase>();

	string IBrowserHost.NameOf(PwDatabase pd) => VmOf(pd)?.DatabaseName ?? string.Empty;

	private DatabaseViewModel? VmOf(PwDatabase pd) => OpenVms.FirstOrDefault(v => v.Database == pd);

	/// <summary>The name of the database an entry is in, while several are open.</summary>
	private string? DatabaseLabel(PwEntry pe) => m_vm is { IsMulti: true } ? m_vm.OwnerOf(pe).DatabaseName : null;

	/// <summary>Where a login or passkey the browser saves goes, with several
	/// databases open: asked each time, the last choice for the site (else the
	/// last one anywhere) first.</summary>
	Task<PwDatabase?> IBrowserHost.ChooseDatabaseAsync(string strHost) => AskForBrowserAsync(async () =>
	{
		List<DatabaseViewModel> l = OpenVms.ToList();
		string? strLast = m_settings.BrowserSaveTo.TryGetValue(strHost, out string? s) ? s :
			m_settings.BrowserSaveTo.TryGetValue("*", out s) ? s : null;
		DatabaseViewModel? vmFirst = l.FirstOrDefault(v => strLast != null && DatabaseSlot.SamePath(v.FilePath, strLast));
		if(vmFirst != null) { l.Remove(vmFirst); l.Insert(0, vmFirst); }
		// Names as buttons; two the same get their file's name too
		string Label(DatabaseViewModel v) => l.Count(x => x.DatabaseName == v.DatabaseName) > 1 ? $"{v.DatabaseName} ({v.FileName})" : v.DatabaseName;
		string strCancel = T("Don't save");
		string? strChoice = await Dialogs.AskAsync(this, T("Save in which database?"),
			T("The browser wants to save a login for {0}. Choose the database it goes in.", Quote(strHost)),
			l.Select(Label).Append(strCancel).ToArray());
		DatabaseViewModel? vm = l.FirstOrDefault(v => Label(v) == strChoice);
		if(vm == null || !IsOpen(vm)) return null;
		m_settings.BrowserSaveTo[strHost] = vm.FilePath;
		m_settings.BrowserSaveTo["*"] = vm.FilePath;
		m_settings.Save();
		return vm.Database;
	}, (PwDatabase?)null);

	void IBrowserHost.RequestUnlock()
	{
		// Not more than now and then, so nothing can keep pulling Lockwren forward
		if(DateTime.UtcNow - m_dtLastUnlockRequest < TimeSpan.FromSeconds(5)) return;
		m_dtLastUnlockRequest = DateTime.UtcNow;
		BringForBrowser();
	}

	Task<string?> IBrowserHost.AskConnectionNameAsync() => AskForBrowserAsync(() => Dialogs.PromptAsync(this, T("Connect a browser?"),
		T("A program on this computer, presenting itself as the KeePassXC-Browser extension, wants to connect to {0}. If you just chose Connect in the extension, give it a name you'll recognise, such as the browser and computer. Otherwise, cancel.",
			m_vm?.CurrentDatabase.FileName),
		string.Empty, T("Connect")), null);

	Task<bool> IBrowserHost.ConfirmReplaceConnectionAsync(string strName) => AskForBrowserAsync(async () =>
	{
		string strReplace = T("Replace");
		return await Dialogs.AskCarefullyAsync(this, T("Replace a connection?"),
			T("A browser named “{0}” is already connected. Replacing it disconnects that browser. Replace it with this one?", strName),
			strReplace, T("Cancel")) == strReplace;
	}, false);

	Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> IBrowserHost.AskAccessAsync(string strHost, string? strFormHost, IReadOnlyList<PwEntry> l) =>
		AskForBrowserAsync(() => BrowserDialogs.AskAccessAsync(this, strHost, strFormHost, l, DatabaseLabel), ((IReadOnlyList<PwEntry>)Array.Empty<PwEntry>(), false));

	/// <summary>Text from a website or a database, fit to quote: one line, not too long.</summary>
	internal static string Quote(string s, int nMax = 80)
	{
		s = new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
		return s.Length > nMax ? s[..nMax] + "…" : s;
	}

	Task<bool> IBrowserHost.ConfirmUpdateAsync(PwEntry pe, string strHost) => AskForBrowserAsync(async () =>
	{
		string strUpdate = T("Update");
		return await Dialogs.AskCarefullyAsync(this, T("Update this login?"),
			T("{0} wants to save a new username and password in “{1}”. The old ones stay in its history.", strHost, Quote(pe.Strings.ReadSafe(PwDefs.TitleField))),
			strUpdate, T("Cancel")) == strUpdate;
	}, false);

	Task<bool> IBrowserHost.ConfirmCreateGroupAsync(string strPath) => AskForBrowserAsync(async () =>
	{
		string strCreate = T("Create");
		return await Dialogs.AskCarefullyAsync(this, T("Create a group?"), T("The browser wants to save logins in a new group, “{0}”.", Quote(strPath)),
			strCreate, T("Cancel")) == strCreate;
	}, false);

	Task<bool> IBrowserHost.ConfirmDeleteAsync(PwEntry pe, bool bPermanent) => AskForBrowserAsync(async () =>
	{
		string strDelete = T("Delete");
		string strTitle = Quote(pe.Strings.ReadSafe(PwDefs.TitleField));
		return await Dialogs.AskCarefullyAsync(this, T("Delete this entry?"),
			bPermanent ? T("The browser wants to delete “{0}”. This database has no recycle bin, so it's deleted for good.", strTitle)
				: T("The browser wants to delete “{0}”. It goes to the recycle bin.", strTitle),
			strDelete, T("Cancel")) == strDelete;
	}, false);

	/// <summary>"for example.com", or "for example.com (asked by login.example.com)"
	/// when a page asks for the domain above it.</summary>
	private static string Site(string strRpId, string strHost) =>
		strHost == strRpId ? strRpId : T("{0} (asked by {1})", strRpId, strHost);

	Task<(bool Ok, PwEntry? Update)> IBrowserHost.ConfirmPasskeyAsync(string strRpId, string strHost, string strUserName, IReadOnlyList<Passkey> sameAccount) =>
		AskForBrowserAsync(async () =>
		{
			string strSite = Site(strRpId, strHost);
			Passkey? same = sameAccount.FirstOrDefault();
			if(same == null)
			{
				string strSave = T("Save passkey");
				string? s = await Dialogs.AskCarefullyAsync(this, T("Save a passkey?"),
					strUserName.Length > 0
						? T("{0} wants to create a passkey for “{1}”. Lockwren keeps it in this database, so it signs you in wherever the database is.", strSite, Quote(strUserName))
						: T("{0} wants to create a passkey for you. Lockwren keeps it in this database, so it signs you in wherever the database is.", strSite),
					T("Cancel"), strSave);
				return (s == strSave, (PwEntry?)null);
			}
			string strTitle = Quote(same.Entry.Strings.ReadSafe(PwDefs.TitleField));
			string strReplace = T("Replace"), strKeepBoth = T("Keep both");
			string? strChoice = await Dialogs.AskCarefullyAsync(this, T("You already have a passkey here"),
				(strUserName.Length > 0
					? T("{0} wants a new passkey for “{1}”, and this database already has one for that account, in “{2}”.", strSite, Quote(strUserName), strTitle)
					: T("{0} wants a new passkey for you, and this database already has one for that account, in “{1}”.", strSite, strTitle)) +
				"\n\n" + T("Keep both, or replace the old one? Replacing deletes the old passkey from this database (its entry's history keeps a copy). The site may still list it, but you won't be able to sign in with it."),
				T("Cancel"), strReplace, strKeepBoth);
			if(strChoice == strReplace) return (true, same.Entry);
			return (strChoice == strKeepBoth, (PwEntry?)null);
		}, (false, null));

	Task<Passkey?> IBrowserHost.ChoosePasskeyAsync(string strRpId, string strHost, IReadOnlyList<Passkey> l) =>
		AskForBrowserAsync(() => BrowserDialogs.PickPasskeyAsync(this, Site(strRpId, strHost), l, DatabaseLabel), null);

	Task IBrowserHost.ShowPasskeyExistsAsync(string strRpId, string strHost) =>
		AskForBrowserAsync(async () =>
		{
			await Dialogs.AskCarefullyAsync(this, T("You already have a passkey here"),
				T("{0} wanted to create a passkey, but you already have one for it in this database. Use that one to sign in.", Site(strRpId, strHost)),
				T("OK"));
			return true;
		}, false);

	void IBrowserHost.Changed(PwDatabase pd)
	{
		if(m_vm == null || VmOf(pd) is not DatabaseViewModel vm) return;
		m_vm.Changed(vm);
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
		var l = OpenVms.SelectMany(v => BrowserUrl.Find(v.Database, strSearch, false))
			.Where(AutoTypeSequence.IsEnabled)
			.Select(pe => new AutoTypeCandidate(pe, AutoTypeSequence.For(pe))).ToList();
		_ = AutoTypeMatchingAsync(m_vm, m_view, hTarget, l);
	}
}
