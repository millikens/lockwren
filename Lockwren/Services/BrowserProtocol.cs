using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KeePassLib;
using KeePassLib.Cryptography.PasswordGenerator;
using KeePassLib.Security;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>What the browser protocol needs from the app: the open
/// database and the user's answers.</summary>
internal interface IBrowserHost
{
	/// <summary>The database the extension connects to: the one selected,
	/// or the first. Null while locked.</summary>
	PwDatabase? Database { get; }
	/// <summary>Every unlocked database, Database among them (issue #29).
	/// Logins are found in each one the browser is connected to.</summary>
	IReadOnlyList<PwDatabase> Databases { get; }
	/// <summary>The name an entry's database goes by, to tell matches apart.</summary>
	string NameOf(PwDatabase pd);
	/// <summary>With several databases open: which one a new login or passkey
	/// for the site goes in, or null to refuse.</summary>
	Task<PwDatabase?> ChooseDatabaseAsync(string strHost);
	/// <summary>Brings Lockwren forward to be unlocked.</summary>
	void RequestUnlock();
	/// <summary>A name for a newly connecting browser, or null to refuse.</summary>
	Task<string?> AskConnectionNameAsync();
	Task<bool> ConfirmReplaceConnectionAsync(string strName);
	/// <summary>Which of the entries the site may use, and whether to remember
	/// that. Entries not returned are refused. strFormHost: where the page's
	/// form sends the login, if not the page's own host.</summary>
	Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> AskAccessAsync(string strHost, string? strFormHost, IReadOnlyList<PwEntry> entries);
	Task<bool> ConfirmUpdateAsync(PwEntry pe, string strHost);
	Task<bool> ConfirmCreateGroupAsync(string strPath);
	/// <summary>bPermanent: there's no recycle bin, so it's gone for good.</summary>
	Task<bool> ConfirmDeleteAsync(PwEntry pe, bool bPermanent);
	/// <summary>Whether to save a new passkey for the site, and in which entry:
	/// Ok false to refuse; Update an existing passkey's entry, or null for a
	/// new entry. strHost is the page asking (strRpId may be a domain above
	/// it); sameAccount, passkeys this site already has for the same account.</summary>
	Task<(bool Ok, PwEntry? Update)> ConfirmPasskeyAsync(string strRpId, string strHost, string strUserName, IReadOnlyList<Passkey> sameAccount);
	/// <summary>Which passkey to sign in with, or null to refuse.</summary>
	Task<Passkey?> ChoosePasskeyAsync(string strRpId, string strHost, IReadOnlyList<Passkey> l);
	/// <summary>Tells the user the site asked for a passkey they already have
	/// (the site is told only after this is seen).</summary>
	Task ShowPasskeyExistsAsync(string strRpId, string strHost);
	/// <summary>That database was changed: mark it modified and refresh.</summary>
	void Changed(PwDatabase pd);
	void Lock();
	void AutoType(string strSearch);
}

/// <summary>
/// The KeePassXC-Browser protocol, so its browser extension can fill
/// logins from Lockwren. Requests and replies are JSON objects; everything
/// after the key exchange is encrypted with NaCl's box. Connected browsers
/// are stored in the database as KeePassXC stores them, so a database can
/// move between the two apps without reconnecting.
/// </summary>
internal sealed class BrowserProtocol
{
	// The extension turns features on by version: passkeys with 2.7.7, a
	// passkey group of the user's choosing with 2.7.10
	public const string Version = "2.7.10";
	public const string PasskeyGroup = "KeePassXC-Browser Passkeys";

	public const string KeyPrefix = "KPXC_BROWSER_";
	public const string CreatedPrefix = "_CREATED_";
	public const string EntrySettings = "KeePassXC-Browser Settings";
	public const string NewEntryGroup = "KeePassXC-Browser Passwords";

	private const int ErrNotOpen = 1, ErrNoHash = 2, ErrNoPublicKey = 3, ErrDecrypt = 4, ErrDenied = 6,
		ErrAssociation = 8, ErrIncorrectAction = 12, ErrEmpty = 13, ErrNoUrl = 14, ErrNoLogins = 15,
		ErrNoGroups = 16, ErrCreateGroup = 17, ErrNoUuid = 18, ErrAllDenied = 19, ErrReferences = 34;

	/// <summary>One browser's key exchange: the shared key, which connection
	/// it came over, which stored connection (id and key) it has proved it
	/// is, the nonces it has used and the entries it has been given.</summary>
	private sealed class Session
	{
		public required string ClientKey;
		public required byte[] Shared;
		public object? Connection;
		public long Order;
		public string? AssocId, AssocKey;
		public readonly HashSet<string> Nonces = new();
		public readonly Queue<string> NonceOrder = new();
		public readonly HashSet<PwUuid> Given = new();
		public bool PasskeyPending;

		/// <summary>False if the nonce was used before (a replayed message).</summary>
		public bool UseNonce(string strNonce)
		{
			if(!Nonces.Add(strNonce)) return false;
			NonceOrder.Enqueue(strNonce);
			if(NonceOrder.Count > MaxNonces) Nonces.Remove(NonceOrder.Dequeue());
			return true;
		}
	}

	private const int MaxClientId = 128, MaxSessionsPerConnection = 4, MaxNonces = 4096, MaxActionEcho = 64;
	private const int MaxFieldLength = 10000, MaxUrlLength = 4096, MaxGroupPath = 255, MaxGroupDepth = 8;

	private readonly IBrowserHost m_host;
	private readonly Dictionary<string, Session> m_sessions = new();
	private long m_lOrder;
	// Hosts with a question on screen: a second request waits for its answer
	private readonly Dictionary<string, Task> m_asking = new(StringComparer.OrdinalIgnoreCase);

	public BrowserProtocol(IBrowserHost host) { m_host = host; }

	/// <summary>On lock: every browser has to prove again which connection
	/// it is, and loses the entries it was given.</summary>
	public void ResetSessions()
	{
		foreach(Session s in m_sessions.Values) { s.AssocId = s.AssocKey = null; s.Given.Clear(); }
	}

	/// <summary>After a browser is disconnected in the settings: its sessions
	/// stop being trusted at once.</summary>
	public void ForgetUnknown()
	{
		foreach(Session s in m_sessions.Values)
			if(!IsAssociated(s)) { s.AssocId = s.AssocKey = null; s.Given.Clear(); }
	}

	/// <summary>The connection closed: its sessions and keys go too.</summary>
	public void Disconnected(object connection)
	{
		foreach(var kv in m_sessions.Where(kv => kv.Value.Connection == connection).ToList())
		{
			m_sessions.Remove(kv.Key);
			CryptographicOperations.ZeroMemory(kv.Value.Shared);
		}
	}

	/// <summary>Checked on every request, not remembered: a browser
	/// disconnected in the settings is refused from then on.</summary>
	private bool IsAssociated(Session s) => s.AssocId != null && s.AssocKey != null && IsKnown(s.AssocId, s.AssocKey);

	/// <summary>The reply to one request, or null for none. A request that
	/// can't be understood gets an error rather than silence.</summary>
	public async Task<JsonObject?> HandleAsync(JsonObject req, object? connection = null)
	{
		try { return await HandleCoreAsync(req, connection); }
		catch(Exception ex) when(ex is InvalidOperationException or ArgumentException or FormatException or JsonException or KeyNotFoundException)
		{
			return Error(Str(req, "action"), ErrIncorrectAction);
		}
	}

	private async Task<JsonObject?> HandleCoreAsync(JsonObject req, object? connection)
	{
		string strAction = Str(req, "action");
		if(req.Count == 0) return Error(strAction, ErrEmpty);
		if(strAction.Length == 0 || strAction.Length > MaxActionEcho) return Error(string.Empty, ErrIncorrectAction);
		string strClient = Str(req, "clientID");
		if(strClient.Length == 0 || strClient.Length > MaxClientId) return null;

		if(strAction == "change-public-keys") return ChangePublicKeys(req, strClient, connection);

		// A session belongs to the connection that made it
		if(m_sessions.TryGetValue(strClient, out Session? s) && s.Connection != connection) s = null;
		if(m_host.Database == null)
		{
			if(s == null) return Error(strAction, ErrNoPublicKey);
			if(Str(req, "triggerUnlock") == "true") m_host.RequestUnlock();
			return Error(strAction, ErrNotOpen);
		}
		if(s == null) return Error(strAction, ErrNoPublicKey);

		string strNonce = Str(req, "nonce");
		byte[]? pbNonce = FromB64(strNonce);
		byte[]? pbBox = FromB64(Str(req, "message"));
		if(pbNonce == null || pbNonce.Length != NaClBox.NonceBytes || pbBox == null) return Error(strAction, ErrDecrypt);
		byte[]? pbPlain = NaClBox.Open(pbBox, pbNonce, s.Shared);
		if(pbPlain == null) return Error(strAction, ErrDecrypt);
		JsonObject? m;
		try { m = JsonNode.Parse(pbPlain) as JsonObject; }
		catch(JsonException) { m = null; }
		finally { CryptographicOperations.ZeroMemory(pbPlain); }
		// The action that counts is the encrypted one, and a message is good
		// once: a copy can't be sent again, or under another action's name
		if(m == null || Str(m, "action") != strAction || !s.UseNonce(Convert.ToBase64String(pbNonce))) return Error(strAction, ErrDecrypt);

		bool bAssoc = IsAssociated(s);
		JsonObject? r = strAction switch
		{
			"get-databasehash" => Reply(("hash", DatabaseHash())),
			"associate" => await AssociateAsync(s, m),
			"test-associate" => TestAssociate(s, m),
			"get-logins" => bAssoc ? await GetLoginsAsync(s, m) : Err(ErrAssociation),
			"get-totp" => bAssoc ? GetTotp(s, m) : Err(ErrAssociation),
			"set-login" => bAssoc ? await SetLoginAsync(s, m) : Err(ErrAssociation),
			"generate-password" => bAssoc ? Reply(("password", GeneratePassword())) : Err(ErrAssociation),
			"lock-database" => bAssoc ? LockDatabase() : Err(ErrAssociation),
			"get-database-groups" => bAssoc ? GetGroups() : Err(ErrAssociation),
			"create-new-group" => bAssoc ? await CreateGroupAsync(m) : Err(ErrAssociation),
			"get-database-entries" => Err(ErrAllDenied),
			"delete-entry" => bAssoc ? await DeleteEntryAsync(m) : Err(ErrAssociation),
			"request-autotype" => bAssoc ? RequestAutoType(m) : Err(ErrAssociation),
			"passkeys-register" => bAssoc ? await PasskeyRegisterAsync(s, m) : Err(ErrAssociation),
			"passkeys-get" => bAssoc ? await PasskeyGetAsync(s, m) : Err(ErrAssociation),
			_ => Err(ErrIncorrectAction)
		};
		if(!m_sessions.ContainsValue(s)) return null; // Gone (disconnected) while asking
		if(r == null) return null;
		if(r.TryGetPropertyValue("errorCode", out JsonNode? nCode)) return Error(strAction, int.Parse(nCode!.GetValue<string>()));

		string strRequestId = Str(m, "requestID");
		byte[] pbNext = NaClBox.Increment(pbNonce);
		string strNext = Convert.ToBase64String(pbNext);
		var inner = new JsonObject { ["version"] = Version, ["success"] = "true", ["nonce"] = strNext };
		foreach(KeyValuePair<string, JsonNode?> kv in r.ToList()) { r.Remove(kv.Key); inner[kv.Key] = kv.Value; }
		if(strRequestId.Length > 0) inner["requestID"] = strRequestId;

		byte[] pbJson = Encoding.UTF8.GetBytes(inner.ToJsonString());
		try
		{
			var outer = new JsonObject
			{
				["action"] = strAction,
				["message"] = Convert.ToBase64String(NaClBox.Seal(pbJson, pbNext, s.Shared)),
				["nonce"] = strNext
			};
			if(strRequestId.Length > 0) outer["requestID"] = strRequestId;
			return outer;
		}
		finally { CryptographicOperations.ZeroMemory(pbJson); }
	}

	/// <summary>Sent to every browser when the database locks or unlocks.</summary>
	public static JsonObject Notice(bool bUnlocked) => new() { ["action"] = bUnlocked ? "database-unlocked" : "database-locked" };

	// ---- Actions ---------------------------------------------------------

	private JsonObject ChangePublicKeys(JsonObject req, string strClient, object? connection)
	{
		const string A = "change-public-keys";
		string strKey = Str(req, "publicKey");
		byte[]? pbKey = FromB64(strKey);
		byte[]? pbNonce = FromB64(Str(req, "nonce"));
		if(pbKey == null || pbKey.Length != NaClBox.KeyBytes || pbNonce == null || pbNonce.Length != NaClBox.NonceBytes)
			return Error(A, ErrNoPublicKey);

		using X25519DiffieHellman host = X25519DiffieHellman.GenerateKey();
		byte[] pbShared;
		try { pbShared = NaClBox.SharedKey(host, pbKey); }
		catch(CryptographicException) { return Error(A, ErrNoPublicKey); }

		// The old key isn't wiped here: a request still waiting for an answer
		// may hold it. Its reply is dropped, as its session is gone.
		if(m_sessions.TryGetValue(strClient, out Session? old) && old.Connection != connection) return Error(A, ErrNoPublicKey);
		m_sessions.Remove(strClient);
		// A few sessions per connection; the oldest go first
		var lMine = m_sessions.Where(kv => kv.Value.Connection == connection).OrderBy(kv => kv.Value.Order).ToList();
		for(int i = 0; i <= lMine.Count - MaxSessionsPerConnection; ++i)
		{
			m_sessions.Remove(lMine[i].Key);
			CryptographicOperations.ZeroMemory(lMine[i].Value.Shared);
		}
		m_sessions[strClient] = new Session { ClientKey = strKey, Shared = pbShared, Connection = connection, Order = ++m_lOrder };
		return new JsonObject
		{
			["action"] = A,
			["version"] = Version,
			["publicKey"] = Convert.ToBase64String(host.ExportPublicKey()),
			["nonce"] = Convert.ToBase64String(NaClBox.Increment(pbNonce)),
			["success"] = "true"
		};
	}

	private async Task<JsonObject?> AssociateAsync(Session s, JsonObject m)
	{
		string strKey = Str(m, "key");
		if(strKey.Length == 0 || strKey != s.ClientKey) return Err(ErrAssociation);
		string strIdKey = Str(m, "idKey");
		if(strIdKey.Length == 0) strIdKey = strKey;

		string? strName = await m_host.AskConnectionNameAsync();
		PwDatabase? pd = m_host.Database;
		if(string.IsNullOrWhiteSpace(strName) || pd == null) return Err(ErrDenied);
		strName = strName.Trim();
		if(pd.CustomData.Exists(KeyPrefix + strName) && !await m_host.ConfirmReplaceConnectionAsync(strName)) return Err(ErrDenied);
		if(pd == null || !IsOpen(pd)) return Err(ErrNotOpen);

		if(strName.Length > 64 || strName.Any(char.IsControl)) return Err(ErrDenied);
		pd.CustomData.Set(KeyPrefix + strName, strIdKey);
		pd.CustomData.Set(CreatedPrefix + strName, DateTime.Now.ToString("g"));
		m_host.Changed(pd);
		ForgetUnknown(); // A browser this one replaced is cut off now
		(s.AssocId, s.AssocKey) = (strName, strIdKey);
		return Reply(("hash", DatabaseHash()), ("id", strName));
	}

	private JsonObject TestAssociate(Session s, JsonObject m)
	{
		string strId = Str(m, "id"), strKey = Str(m, "key");
		if(strId.Length == 0 || strKey.Length == 0) return Err(ErrNotOpen);
		if(!IsKnown(strId, strKey)) return Err(ErrAssociation);
		if(s.AssocId != strId) s.Given.Clear();
		(s.AssocId, s.AssocKey) = (strId, strKey);
		return Reply(("hash", DatabaseHash()), ("id", strId));
	}

	/// <summary>Connected to any unlocked database under this name and key.</summary>
	private bool IsKnown(string strId, string strKey) => m_host.Databases.Any(pd => IsKnownIn(pd, strId, strKey));

	private static bool IsKnownIn(PwDatabase pd, string strId, string strKey)
	{
		string? strStored = pd.CustomData.Get(KeyPrefix + strId);
		return !string.IsNullOrEmpty(strStored) && CryptographicOperations.FixedTimeEquals(
			Encoding.UTF8.GetBytes(strStored), Encoding.UTF8.GetBytes(strKey));
	}

	private bool IsOpen(PwDatabase pd) => m_host.Databases.Contains(pd);

	/// <summary>The unlocked database holding the entry, or null.</summary>
	private PwDatabase? OwnerOf(PwEntry pe)
	{
		PwGroup? pg = pe.ParentGroup;
		while(pg?.ParentGroup != null) pg = pg.ParentGroup;
		return m_host.Databases.FirstOrDefault(pd => pd.RootGroup == pg);
	}

	private async Task<JsonObject?> GetLoginsAsync(Session s, JsonObject m)
	{
		string strUrl = Str(m, "url");
		if(strUrl.Length == 0 || strUrl.Length > MaxUrlLength) return Err(ErrNoUrl);
		// The extension names the connections it holds: every unlocked
		// database one of them is known in is searched, and only those
		var lKeys = (m["keys"] as JsonArray)?.OfType<JsonObject>().Select(k => (Id: Str(k, "id"), Key: Str(k, "key"))).ToList() ?? new();
		var lSearch = new List<(PwDatabase Pd, string Id)>();
		foreach(PwDatabase pdOpen in m_host.Databases)
			foreach((string strId, string strKey) in lKeys)
				if(IsKnownIn(pdOpen, strId, strKey)) { lSearch.Add((pdOpen, strId)); break; }
		if(lSearch.Count == 0) return Err(ErrNoLogins);

		string strSubmit = Str(m, "submitUrl");
		bool bHttpAuth = Str(m, "httpAuth") == "true";
		string? strHost = BrowserUrl.Host(strUrl);
		if(strHost == null) return Err(ErrNoUrl);
		string? strFormHost = strSubmit.Length > 0 && strSubmit.Length <= MaxUrlLength ? BrowserUrl.Host(strSubmit) : null;
		if(strFormHost == strHost) strFormHost = null;

		// One question per site at a time: a second request waits for the
		// first one's answer rather than asking again
		while(m_asking.TryGetValue(strHost, out Task? tAsking)) await tAsking;
		if(!IsAssociated(s)) return Err(ErrNotOpen);
		lSearch.RemoveAll(x => !IsOpen(x.Pd));

		// Matched on the page alone. A form that sends the login somewhere
		// other than the entry's own site needs its own yes for that host.
		var lMatches = lSearch.SelectMany(x => BrowserUrl.Find(x.Pd, strUrl, bHttpAuth, x.Id)).ToList();
		var lAllowed = new List<PwEntry>();
		var lAsk = new List<PwEntry>();
		foreach(PwEntry pe in lMatches)
		{
			BrowserEntryConfig c = BrowserEntryConfig.Load(pe);
			if(c.IsDenied(strHost)) continue;
			bool bFormOk = strFormHost == null || BrowserUrl.FormStaysOnSite(pe, strFormHost) || c.IsAllowed(strFormHost);
			if(c.IsAllowed(strHost) && bFormOk) lAllowed.Add(pe);
			else lAsk.Add(pe);
		}
		if(lAsk.Count > 0)
		{
			var tcs = new TaskCompletionSource();
			m_asking[strHost] = tcs.Task;
			(IReadOnlyList<PwEntry> lYes, bool bRemember) = (Array.Empty<PwEntry>(), false);
			try { (lYes, bRemember) = await m_host.AskAccessAsync(strHost, strFormHost, lAsk); }
			finally { m_asking.Remove(strHost); tcs.SetResult(); }
			if(!IsAssociated(s)) return Err(ErrNotOpen);
			lAllowed.AddRange(lYes);
			if(bRemember)
			{
				foreach(PwEntry pe in lAsk)
				{
					BrowserEntryConfig c = BrowserEntryConfig.Load(pe);
					// A refusal is kept for the page only: the form's host
					// may be a shared login service other sites use too
					if(!lYes.Contains(pe)) c.Deny(strHost);
					else
					{
						c.Allow(strHost);
						if(strFormHost != null && !BrowserUrl.FormStaysOnSite(pe, strFormHost)) c.Allow(strFormHost);
					}
					c.Save(pe);
				}
				foreach(PwDatabase pdChanged in lAsk.Select(OwnerOf).OfType<PwDatabase>().Distinct()) m_host.Changed(pdChanged);
			}
		}
		// Only from databases still open after the question
		lAllowed.RemoveAll(pe => OwnerOf(pe) == null);
		if(lAllowed.Count == 0) return Err(ErrNoLogins);

		// Marked with their database when they come from more than one
		bool bMark = lAllowed.Select(OwnerOf).Distinct().Count() > 1;
		var arr = new JsonArray();
		foreach(PwEntry pe in lMatches.Where(lAllowed.Contains))
		{
			arr.Add(EntryJson(pe, bMark ? m_host.NameOf(OwnerOf(pe)!) : null));
			s.Given.Add(pe.Uuid);
		}
		return Reply(("hash", DatabaseHash()), ("id", Str(m, "id")), ("count", arr.Count), ("entries", arr));
	}

	private static JsonObject EntryJson(PwEntry pe, string? strDatabase = null)
	{
		string strTitle = pe.Strings.ReadSafe(PwDefs.TitleField);
		var o = new JsonObject
		{
			["login"] = pe.Strings.ReadSafe(PwDefs.UserNameField),
			["name"] = strDatabase == null ? strTitle : $"{strTitle} ({strDatabase})",
			["password"] = Secrets.ReadPassword(pe),
			["uuid"] = pe.Uuid.ToHexString().ToLowerInvariant(),
			["group"] = pe.ParentGroup?.Name ?? string.Empty
		};
		TotpSettings? s = Totp.FromEntry(pe);
		if(s != null) { try { o["totp"] = Totp.Generate(s); } finally { s.Clear(); } }
		string strSkip = pe.CustomData.Get("BrowserSkipAutoSubmit");
		if(!string.IsNullOrEmpty(strSkip)) o["skipAutoSubmit"] = strSkip;
		var fields = new JsonArray();
		foreach(KeyValuePair<string, ProtectedString> kv in pe.Strings)
			if(kv.Key.StartsWith("KPH: ", StringComparison.Ordinal))
				fields.Add(new JsonObject { [kv.Key] = Secrets.Read(kv.Value) });
		if(fields.Count > 0) o["stringFields"] = fields;
		return o;
	}

	/// <summary>Only for an entry this browser was given for a page: the
	/// extension asks for a fresh code after filling in the login.</summary>
	private JsonObject GetTotp(Session session, JsonObject m)
	{
		PwEntry? pe = FindEntry(Str(m, "uuid"), out bool bValid);
		if(!bValid) return Err(ErrNoUuid);
		if(pe == null || !session.Given.Contains(pe.Uuid)) return Reply(("totp", string.Empty));
		string strCode = string.Empty;
		TotpSettings? s = Totp.FromEntry(pe);
		if(s != null) { try { strCode = Totp.Generate(s); } finally { s.Clear(); } }
		return Reply(("totp", strCode));
	}

	private async Task<JsonObject?> SetLoginAsync(Session session, JsonObject m)
	{
		PwDatabase? pd = m_host.Database!;
		string strUrl = Str(m, "url"), strLogin = Str(m, "login"), strPassword = Str(m, "password");
		if(strUrl.Length > MaxUrlLength || strLogin.Length > MaxFieldLength || strPassword.Length > MaxFieldLength) return Err(ErrNoUrl);
		if(strLogin.Contains("{REF:", StringComparison.OrdinalIgnoreCase) || strPassword.Contains("{REF:", StringComparison.OrdinalIgnoreCase))
			return Err(ErrReferences);
		string? strHost = BrowserUrl.Host(strUrl);
		if(strHost == null) return Err(ErrNoUrl);

		string strUuid = Str(m, "uuid");
		if(strUuid.Length > 0)
		{
			PwEntry? pe = FindEntry(strUuid, out bool bValid);
			if(!bValid) return Err(ErrNoUuid);
			pd = pe != null ? OwnerOf(pe) : null;
			if(pe == null || pd == null || !await m_host.ConfirmUpdateAsync(pe, strHost) || !IsOpen(pd) || OwnerOf(pe) != pd)
				return Reply(("hash", DatabaseHash()), ("count", null), ("entries", null), ("error", "error"));
			pe.CreateBackup(pd);
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(pd.MemoryProtection.ProtectUserName, strLogin));
			pe.Strings.Set(PwDefs.PasswordField, Secrets.Protect(pd.MemoryProtection.ProtectPassword, strPassword));
			pe.Touch(true);
			pe.MaintainBackups(pd);
		}
		else
		{
			// The group the extension chose decides the database; else the user does
			PwGroup? pg = FindGroup(Str(m, "groupUuid"), out PwDatabase? pdGroup);
			if(pdGroup != null) pd = pdGroup;
			else if(m_host.Databases.Count > 1)
			{
				pd = await m_host.ChooseDatabaseAsync(strHost);
				if(pd == null || !IsOpen(pd) || !IsAssociated(session))
					return Reply(("hash", DatabaseHash()), ("count", null), ("entries", null), ("error", "error"));
			}
			pg ??= FindOrAddGroup(pd, NewEntryGroup);
			var pe = new PwEntry(true, true);
			pe.Strings.Set(PwDefs.TitleField, new ProtectedString(pd.MemoryProtection.ProtectTitle, strHost));
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(pd.MemoryProtection.ProtectUrl, strUrl));
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(pd.MemoryProtection.ProtectUserName, strLogin));
			pe.Strings.Set(PwDefs.PasswordField, Secrets.Protect(pd.MemoryProtection.ProtectPassword, strPassword));
			var c = new BrowserEntryConfig();
			// The page only: another host its form sent to is asked about when used
			c.Allow(strHost);
			c.Save(pe);
			pg.AddEntry(pe, true, true);
		}
		m_host.Changed(pd);
		return Reply(("hash", DatabaseHash()), ("count", null), ("entries", null), ("error", "success"));
	}

	internal static string GeneratePassword()
	{
		var cs = new PwCharSet();
		cs.Add(PwCharSet.UpperCase); cs.Add(PwCharSet.LowerCase); cs.Add(PwCharSet.Digits); cs.Add(PwCharSet.Special);
		var prof = new PwProfile { GeneratorType = PasswordGeneratorType.CharSet, Length = 20, CharSet = cs, ExcludeLookAlike = true };
		if(PwGenerator.Generate(out ProtectedString ps, prof, null, null) != PwgError.Success) return string.Empty;
		return ps.ReadString();
	}

	private JsonObject LockDatabase()
	{
		m_host.Lock();
		return Reply();
	}

	private JsonObject GetGroups()
	{
		PwDatabase pd = m_host.Database!;
		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		JsonObject Node(PwGroup pg) => new()
		{
			["name"] = pg.Name,
			["uuid"] = pg.Uuid.ToHexString().ToLowerInvariant(),
			["children"] = new JsonArray(pg.Groups.Where(g => g != pgBin).Select(g => (JsonNode)Node(g)).ToArray())
		};
		return Reply(("groups", new JsonObject { ["groups"] = new JsonArray(Node(pd.RootGroup)) }));
	}

	private async Task<JsonObject?> CreateGroupAsync(JsonObject m)
	{
		string strPath = Str(m, "groupName").Trim('/', ' ');
		if(strPath.Length == 0 || strPath.Length > MaxGroupPath || strPath.Any(char.IsControl)
			|| strPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length > MaxGroupDepth) return Err(ErrCreateGroup);
		PwDatabase pd = m_host.Database!;
		PwGroup? pgExisting = FindPath(pd, strPath, false);
		if(pgExisting == null)
		{
			if(!await m_host.ConfirmCreateGroupAsync(strPath) || !IsOpen(pd)) return Err(ErrCreateGroup);
			pgExisting = FindPath(pd, strPath, true)!;
			m_host.Changed(pd);
		}
		return Reply(("name", pgExisting.Name), ("uuid", pgExisting.Uuid.ToHexString().ToLowerInvariant()));
	}

	private async Task<JsonObject?> DeleteEntryAsync(JsonObject m)
	{
		PwEntry? pe = FindEntry(Str(m, "uuid"), out bool bValid);
		if(!bValid) return Err(ErrNoUuid);
		PwDatabase? pd = pe != null ? OwnerOf(pe) : null;
		if(pe == null || pd == null) return Reply(("success", "false"));
		bool bPermanent = !pd.RecycleBinEnabled;
		if(!await m_host.ConfirmDeleteAsync(pe, bPermanent) || !IsOpen(pd) || OwnerOf(pe) != pd || pe.ParentGroup == null
			|| pd.RecycleBinEnabled == bPermanent) // Changed while asking
			return Reply(("success", "false"));
		if(bPermanent)
		{
			// No recycle bin: gone for good, as the question said
			pe.ParentGroup.Entries.Remove(pe);
			pd.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, DateTime.UtcNow));
			m_host.Changed(pd);
			return Reply();
		}
		// To the recycle bin, as a delete in the app would
		PwGroup? pgBin = pd.RootGroup.FindGroup(pd.RecycleBinUuid, true);
		if(pgBin == null)
		{
			pgBin = new PwGroup(true, true, T("Recycle Bin"), PwIcon.TrashBin) { EnableAutoType = false, EnableSearching = false };
			pd.RootGroup.AddGroup(pgBin, true, true);
			pd.RecycleBinUuid = pgBin.Uuid;
			pd.RecycleBinChanged = DateTime.UtcNow;
		}
		pe.ParentGroup.Entries.Remove(pe);
		pgBin.AddEntry(pe, true, true);
		pe.Touch(false);
		m_host.Changed(pd);
		return Reply();
	}

	private JsonObject RequestAutoType(JsonObject m)
	{
		string strSearch = Str(m, "search");
		if(strSearch.Length > 256) return Err(ErrNoUrl);
		m_host.AutoType(strSearch);
		return Reply();
	}

	// ---- Passkeys --------------------------------------------------------

	/// <summary>A WebAuthn error goes back inside "response", as a number.</summary>
	private static JsonObject PasskeyError(int nCode) => Reply(("response", new JsonObject { ["errorCode"] = nCode }));

	/// <summary>Passkeys for the relying party in every unlocked database
	/// (each use is asked about), outside the recycle bins.</summary>
	private List<Passkey> PasskeysFor(string strRpId) => m_host.Databases.SelectMany(pd =>
	{
		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		return pd.RootGroup.GetEntries(true)
			.Where(pe => pgBin == null || (pe.ParentGroup != pgBin && pe.ParentGroup?.IsContainedIn(pgBin) != true))
			.Select(Passkey.FromEntry).OfType<Passkey>()
			.Where(k => string.Equals(k.RelyingParty, strRpId, StringComparison.OrdinalIgnoreCase));
	}).ToList();

	private static string NormId(string s) => WebAuthn.FromB64Url(s) is byte[] pb ? WebAuthn.B64Url(pb) : s;

	/// <summary>A name a site gave, fit to store and show: one line, not too
	/// long, and no field references for auto-type to follow.</summary>
	internal static string CleanName(string s, int nMax = 64)
	{
		s = new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
		if(s.Contains('{')) s = s.Replace('{', '(').Replace('}', ')');
		return s.Length > nMax ? s[..nMax] : s;
	}

	/// <summary>How long the site waits (publicKey.timeout, in ms), within
	/// what WebAuthn suggests; after it, the site has given up.</summary>
	private static TimeSpan Timeout(JsonObject o)
	{
		double ms = o["timeout"] is JsonValue v && v.TryGetValue(out double d) && d > 0 ? d : 300000;
		return TimeSpan.FromMilliseconds(Math.Clamp(ms, 30000, 600000));
	}

	private async Task<JsonObject?> PasskeyRegisterAsync(Session session, JsonObject m)
	{
		if(m["publicKey"] is not JsonObject o || o.Count == 0) return PasskeyError(WebAuthn.ErrEmptyKey);
		DateTime dtAsked = DateTime.UtcNow;
		string strChallenge = Str(o, "challenge");
		if((WebAuthn.FromB64Url(strChallenge)?.Length ?? 0) < 16) return PasskeyError(WebAuthn.ErrChallenge);
		if(o["user"] is not JsonObject user) return PasskeyError(WebAuthn.ErrUserId);
		string strUserHandle = Str(user, "id");
		int nIdLen = WebAuthn.FromB64Url(strUserHandle)?.Length ?? 0;
		if(nIdLen is 0 or > 64) return PasskeyError(WebAuthn.ErrUserId);
		strUserHandle = NormId(strUserHandle);
		string strUser = CleanName(Str(user, "name"));
		JsonObject rp = o["rp"] as JsonObject ?? new JsonObject();
		string? strRpId = WebAuthn.CheckOrigin(Str(m, "origin"), Str(rp, "id"), out int nError, out string strOrigin);
		if(strRpId == null) return PasskeyError(nError);
		string strHost = BrowserUrl.Host(strOrigin) ?? strRpId;

		string strAttach = "platform";
		if(o["authenticatorSelection"] is JsonObject sel && Str(sel, "authenticatorAttachment") is { Length: > 0 } a)
		{
			if(a is not ("platform" or "cross-platform")) return PasskeyError(WebAuthn.ErrAttachment);
			strAttach = a;
		}
		int nAlg = WebAuthn.ChooseAlgorithm(o["pubKeyCredParams"] as JsonArray);
		if(nAlg == 0) return PasskeyError(WebAuthn.ErrNoAlgorithm);

		// One passkey question at a time per browser
		if(session.PasskeyPending) return PasskeyError(WebAuthn.ErrCancelled);
		session.PasskeyPending = true;
		try
		{
			if(o["excludeCredentials"] is JsonArray aEx)
			{
				var setEx = aEx.OfType<JsonObject>().Select(c => NormId(Str(c, "id"))).ToHashSet();
				if(PasskeysFor(strRpId).Any(k => setEx.Contains(NormId(k.CredentialId))))
				{
					// The site learns this only once the user has seen it
					await m_host.ShowPasskeyExistsAsync(strRpId, strHost);
					return m_host.Database != null ? PasskeyError(WebAuthn.ErrExcluded) : Err(ErrNotOpen);
				}
			}

			// The same account on this site: the same user handle
			List<Passkey> lSame = PasskeysFor(strRpId).Where(k => NormId(k.UserHandle) == strUserHandle).ToList();
			var (bOk, peUpdate) = await m_host.ConfirmPasskeyAsync(strRpId, strHost, strUser, lSame);
			if(!bOk) return PasskeyError(WebAuthn.ErrCancelled);
			if(!IsAssociated(session)) return Err(ErrNotOpen);
			// Replacing one: its database. A new one: the user picks, with several open
			PwDatabase? pd = peUpdate != null ? OwnerOf(peUpdate) : m_host.Databases.Count > 1 ? await m_host.ChooseDatabaseAsync(strHost) : m_host.Database;
			if(pd == null) return PasskeyError(WebAuthn.ErrCancelled);
			if(!IsOpen(pd) || !IsAssociated(session)) return Err(ErrNotOpen);
			// The site stopped waiting: a passkey now would be one it never gets
			if(DateTime.UtcNow - dtAsked > Timeout(o)) return PasskeyError(WebAuthn.ErrCancelled);
			// The entry to replace may have gone while asking
			if(peUpdate != null && (pd.RootGroup.FindEntry(peUpdate.Uuid, true) != peUpdate
				|| !PasskeysFor(strRpId).Any(k => k.Entry == peUpdate))) return PasskeyError(WebAuthn.ErrCancelled);

			// The key is made only now, after the yes
			var key = WebAuthn.NewKey(nAlg);
			try
			{
				byte[] pbCredId = RandomNumberGenerator.GetBytes(32);
				string strCredId = WebAuthn.B64Url(pbCredId);
				PwEntry pe;
				if(peUpdate != null)
				{
					pe = peUpdate;
					pe.CreateBackup(pd);
					pe.Touch(true);
				}
				else
				{
					string strRpName = CleanName(Str(rp, "name"));
					PwGroup pg = FindPath(pd, PasskeyGroupFor(Str(m, "groupName")), true)!;
					pe = new PwEntry(true, true);
					pe.Strings.Set(PwDefs.TitleField, new ProtectedString(pd.MemoryProtection.ProtectTitle, T("{0} (Passkey)", strRpName.Length > 0 ? strRpName : strRpId)));
					pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(pd.MemoryProtection.ProtectUserName, strUser));
					pe.Strings.Set(PwDefs.UrlField, new ProtectedString(pd.MemoryProtection.ProtectUrl, strOrigin));
					pg.AddEntry(pe, true, true);
				}
				Passkey.Store(pe, strRpId, strUser, strCredId, strUserHandle, key.Pem);
				if(peUpdate != null) pe.MaintainBackups(pd);
				m_host.Changed(pd);

				byte[] pbAuth = WebAuthn.AuthenticatorData(strRpId,
					WebAuthn.FlagUp | WebAuthn.FlagUv | WebAuthn.FlagBe | WebAuthn.FlagBs | WebAuthn.FlagAt, pbCredId, key.Cose);
				byte[] pbClient = Encoding.UTF8.GetBytes(WebAuthn.ClientDataJson("webauthn.create", strChallenge, strOrigin));
				var ext = new JsonObject();
				if(o["extensions"] is JsonObject oExt && oExt.ContainsKey("credProps")) ext["credProps"] = new JsonObject { ["rk"] = true };
				return Reply(("response", new JsonObject
				{
					["authenticatorAttachment"] = strAttach,
					["id"] = strCredId,
					["response"] = new JsonObject
					{
						["attestationObject"] = WebAuthn.B64Url(WebAuthn.AttestationObject(pbAuth)),
						["clientDataJSON"] = WebAuthn.B64Url(pbClient),
						["clientExtensionResults"] = ext,
						["authenticatorData"] = WebAuthn.B64Url(pbAuth),
						["publicKey"] = WebAuthn.B64Url(key.Spki),
						["publicKeyAlgorithm"] = nAlg
					},
					["type"] = "public-key"
				}));
			}
			finally { Array.Clear(key.Pem); }
		}
		finally { session.PasskeyPending = false; }
	}

	/// <summary>The group a new passkey goes in: the one the extension names,
	/// if it's a sensible path, else KeePassXC's.</summary>
	private static string PasskeyGroupFor(string strPath)
	{
		strPath = strPath.Trim('/', ' ');
		return strPath.Length == 0 || strPath.Length > MaxGroupPath || strPath.Any(char.IsControl)
			|| strPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length > MaxGroupDepth ? PasskeyGroup : strPath;
	}

	private async Task<JsonObject?> PasskeyGetAsync(Session session, JsonObject m)
	{
		if(m["publicKey"] is not JsonObject o || o.Count == 0) return PasskeyError(WebAuthn.ErrEmptyKey);
		DateTime dtAsked = DateTime.UtcNow;
		string? strRpId = WebAuthn.CheckOrigin(Str(m, "origin"), Str(o, "rpId"), out int nError, out string strOrigin);
		if(strRpId == null) return PasskeyError(nError);
		string strHost = BrowserUrl.Host(strOrigin) ?? strRpId;
		string strChallenge = Str(o, "challenge");
		if((WebAuthn.FromB64Url(strChallenge)?.Length ?? 0) < 16) return PasskeyError(WebAuthn.ErrChallenge);

		HashSet<string>? setAllow = o["allowCredentials"] is JsonArray aAllow && aAllow.Count > 0
			? aAllow.OfType<JsonObject>().Select(c => NormId(Str(c, "id"))).ToHashSet() : null;
		List<Passkey> Usable() => PasskeysFor(strRpId)
			.Where(k => setAllow != null ? setAllow.Contains(NormId(k.CredentialId)) : k.UserHandle.Length > 0) // Else discoverable ones only
			.Where(k => WebAuthn.CanSign(k.Entry)).ToList();
		List<Passkey> l = Usable();
		if(l.Count == 0) return PasskeyError(WebAuthn.ErrNoLogins);

		if(session.PasskeyPending) return PasskeyError(WebAuthn.ErrCancelled);
		session.PasskeyPending = true;
		try
		{
			Passkey? k = await m_host.ChoosePasskeyAsync(strRpId, strHost, l);
			if(k == null) return PasskeyError(WebAuthn.ErrCancelled);
			if(m_host.Database == null || !IsAssociated(session)) return Err(ErrNotOpen);
			if(DateTime.UtcNow - dtAsked > Timeout(o)) return PasskeyError(WebAuthn.ErrCancelled);
			// Still there, and still this site's, after the question
			k = Usable().FirstOrDefault(x => x.Entry == k.Entry && x.CredentialId == k.CredentialId);
			if(k == null) return PasskeyError(WebAuthn.ErrCancelled);

			byte bFlags = (byte)(WebAuthn.FlagUp | WebAuthn.FlagUv | (k.BackupEligible ? WebAuthn.FlagBe : 0) | (k.BackedUp ? WebAuthn.FlagBs : 0));
			byte[] pbAuth = WebAuthn.AuthenticatorData(strRpId, bFlags);
			byte[] pbClient = Encoding.UTF8.GetBytes(WebAuthn.ClientDataJson("webauthn.get", strChallenge, strOrigin));
			byte[] pbSig;
			char[] pem = k.Entry.Strings.GetSafe(Passkey.PrivateKeyField).ReadChars();
			try { pbSig = WebAuthn.Sign(pem, pbAuth, pbClient); }
			catch(Exception ex) when(ex is CryptographicException or ArgumentException) { return PasskeyError(WebAuthn.ErrUnknown); }
			finally { Array.Clear(pem); }
			return Reply(("response", new JsonObject
			{
				["authenticatorAttachment"] = "platform",
				["id"] = k.CredentialId,
				["response"] = new JsonObject
				{
					["authenticatorData"] = WebAuthn.B64Url(pbAuth),
					["clientDataJSON"] = WebAuthn.B64Url(pbClient),
					["clientExtensionResults"] = new JsonObject(),
					["signature"] = WebAuthn.B64Url(pbSig),
					["userHandle"] = k.UserHandle
				},
				["type"] = "public-key"
			}));
		}
		finally { session.PasskeyPending = false; }
	}

	// ---- Helpers ---------------------------------------------------------

	/// <summary>What the extension knows the database by: SHA-256 of the
	/// root group's UUID in hex, as KeePassXC computes it.</summary>
	public string DatabaseHash()
	{
		PwDatabase? pd = m_host.Database;
		if(pd == null) return string.Empty;
		byte[] h = SHA256.HashData(Encoding.UTF8.GetBytes(pd.RootGroup.Uuid.ToHexString().ToLowerInvariant()));
		return Convert.ToHexStringLower(h);
	}

	private PwEntry? FindEntry(string strUuid, out bool bValid)
	{
		bValid = false;
		byte[]? pb = TryHex(strUuid);
		if(pb == null || pb.Length != PwUuid.UuidSize) return null;
		bValid = true;
		var u = new PwUuid(pb);
		return m_host.Databases.Select(pd => pd.RootGroup.FindEntry(u, true)).FirstOrDefault(pe => pe != null);
	}

	private PwGroup? FindGroup(string strUuid, out PwDatabase? pdOwner)
	{
		pdOwner = null;
		byte[]? pb = TryHex(strUuid);
		if(pb == null || pb.Length != PwUuid.UuidSize) return null;
		var u = new PwUuid(pb);
		foreach(PwDatabase pd in m_host.Databases)
			if(pd.RootGroup.FindGroup(u, true) is PwGroup pg) { pdOwner = pd; return pg; }
		return null;
	}

	private static PwGroup FindOrAddGroup(PwDatabase pd, string strName) => FindPath(pd, strName, true)!;

	private static PwGroup? FindPath(PwDatabase pd, string strPath, bool bCreate)
	{
		PwGroup pg = pd.RootGroup;
		foreach(string strPart in strPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			PwGroup? pgNext = pg.Groups.FirstOrDefault(g => string.Equals(g.Name, strPart, StringComparison.OrdinalIgnoreCase));
			if(pgNext == null)
			{
				if(!bCreate) return null;
				pgNext = new PwGroup(true, true, strPart, PwIcon.Folder);
				pg.AddGroup(pgNext, true, true);
			}
			pg = pgNext;
		}
		return pg;
	}

	private static byte[]? TryHex(string s)
	{
		s = s.Replace("-", string.Empty);
		if(s.Length == 0 || s.Length % 2 != 0) return null;
		try { return Convert.FromHexString(s); }
		catch(FormatException) { return null; }
	}

	private static string Str(JsonObject o, string strKey) =>
		o.TryGetPropertyValue(strKey, out JsonNode? n) && n is JsonValue v && v.TryGetValue(out string? s) ? s : string.Empty;

	private static byte[]? FromB64(string s)
	{
		if(s.Length == 0) return null;
		try { return Convert.FromBase64String(s); }
		catch(FormatException) { return null; }
	}

	private static JsonObject Reply(params (string Key, JsonNode? Value)[] v)
	{
		var o = new JsonObject();
		foreach(var (k, n) in v) o[k] = n;
		return o;
	}

	private static JsonObject Err(int nCode) => new() { ["errorCode"] = nCode.ToString() };

	private static JsonObject Error(string strAction, int nCode) => new()
	{
		["action"] = strAction,
		["errorCode"] = nCode.ToString(),
		["error"] = nCode switch
		{
			ErrNotOpen => "Database not opened",
			ErrNoHash => "Database hash not available",
			ErrNoPublicKey => "Client public key not received",
			ErrDecrypt => "Cannot decrypt message",
			ErrDenied => "Action cancelled or denied",
			ErrAssociation => "Lockwren association failed, try again",
			ErrIncorrectAction => "Incorrect action",
			ErrEmpty => "Empty message received",
			ErrNoUrl => "No URL provided",
			ErrNoLogins => "No logins found",
			ErrNoGroups => "No groups found",
			ErrCreateGroup => "Cannot create new group",
			ErrNoUuid => "No valid UUID provided",
			ErrAllDenied => "Access to all entries is denied",
			ErrReferences => "Username or password cannot contain references",
			_ => "Error"
		}
	};
}
