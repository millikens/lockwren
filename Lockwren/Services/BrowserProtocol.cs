using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KeePassLib;
using KeePassLib.Cryptography.PasswordGenerator;
using KeePassLib.Security;

namespace Lockwren.Services;

/// <summary>What the browser protocol needs from the app: the open
/// database and the user's answers.</summary>
internal interface IBrowserHost
{
	/// <summary>The unlocked database, or null.</summary>
	PwDatabase? Database { get; }
	/// <summary>Brings Lockwren forward to be unlocked.</summary>
	void RequestUnlock();
	/// <summary>A name for a newly connecting browser, or null to refuse.</summary>
	Task<string?> AskConnectionNameAsync();
	Task<bool> ConfirmReplaceConnectionAsync(string strName);
	/// <summary>Which of the entries the site may use, and whether to remember
	/// that. Entries not returned are refused.</summary>
	Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> AskAccessAsync(string strHost, IReadOnlyList<PwEntry> entries);
	Task<bool> ConfirmUpdateAsync(PwEntry pe, string strHost);
	Task<bool> ConfirmCreateGroupAsync(string strPath);
	Task<bool> ConfirmDeleteAsync(PwEntry pe);
	/// <summary>The database was changed: mark it modified and refresh.</summary>
	void Changed();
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
	// The extension turns features on by version; passkeys come with 2.7.7
	public const string Version = "2.7.6";

	public const string KeyPrefix = "KPXC_BROWSER_";
	public const string CreatedPrefix = "_CREATED_";
	public const string EntrySettings = "KeePassXC-Browser Settings";
	public const string NewEntryGroup = "KeePassXC-Browser Passwords";

	private const int ErrNotOpen = 1, ErrNoHash = 2, ErrNoPublicKey = 3, ErrDecrypt = 4, ErrDenied = 6,
		ErrAssociation = 8, ErrIncorrectAction = 12, ErrEmpty = 13, ErrNoUrl = 14, ErrNoLogins = 15,
		ErrNoGroups = 16, ErrCreateGroup = 17, ErrNoUuid = 18, ErrAllDenied = 19, ErrReferences = 34;

	private sealed class Session : IDisposable
	{
		public required string ClientKey;
		public required byte[] Shared;
		public bool Associated;
		public void Dispose() => CryptographicOperations.ZeroMemory(Shared);
	}

	private readonly IBrowserHost m_host;
	private readonly Dictionary<string, Session> m_sessions = new();

	public BrowserProtocol(IBrowserHost host) { m_host = host; }

	/// <summary>Forgets every browser's session keys (on lock, they connect again).</summary>
	public void ResetSessions()
	{
		foreach(Session s in m_sessions.Values) s.Associated = false;
	}

	/// <summary>The reply to one request, or null for none.</summary>
	public async Task<JsonObject?> HandleAsync(JsonObject req)
	{
		string strAction = Str(req, "action");
		if(req.Count == 0) return Error(strAction, ErrEmpty);
		if(strAction.Length == 0) return Error(string.Empty, ErrIncorrectAction);
		string strClient = Str(req, "clientID");
		if(strClient.Length == 0) return null;

		if(strAction == "change-public-keys") return ChangePublicKeys(req, strClient);

		m_sessions.TryGetValue(strClient, out Session? s);
		if(strAction != "request-autotype" && m_host.Database == null)
		{
			if(s == null) return Error(strAction, ErrNoPublicKey);
			if(Str(req, "triggerUnlock") == "true") m_host.RequestUnlock();
			return Error(strAction, ErrNotOpen);
		}
		if(s == null) return Error(strAction, ErrNoPublicKey);

		byte[]? pbNonce = FromB64(Str(req, "nonce"));
		byte[]? pbBox = FromB64(Str(req, "message"));
		if(pbNonce == null || pbNonce.Length != NaClBox.NonceBytes || pbBox == null) return Error(strAction, ErrDecrypt);
		byte[]? pbPlain = NaClBox.Open(pbBox, pbNonce, s.Shared);
		if(pbPlain == null) return Error(strAction, ErrDecrypt);
		JsonObject? m;
		try { m = JsonNode.Parse(pbPlain) as JsonObject; }
		catch(JsonException) { m = null; }
		finally { CryptographicOperations.ZeroMemory(pbPlain); }
		if(m == null) return Error(strAction, ErrDecrypt);

		JsonObject? r = strAction switch
		{
			"get-databasehash" => Reply(("hash", DatabaseHash())),
			"associate" => await AssociateAsync(s, m),
			"test-associate" => TestAssociate(s, m),
			"get-logins" => s.Associated ? await GetLoginsAsync(m) : Err(ErrAssociation),
			"get-totp" => s.Associated ? GetTotp(m) : Err(ErrAssociation),
			"set-login" => s.Associated ? await SetLoginAsync(m) : Err(ErrAssociation),
			"generate-password" => Reply(("password", GeneratePassword())),
			"lock-database" => LockDatabase(),
			"get-database-groups" => s.Associated ? GetGroups() : Err(ErrAssociation),
			"create-new-group" => s.Associated ? await CreateGroupAsync(m) : Err(ErrAssociation),
			"get-database-entries" => Err(ErrAllDenied),
			"delete-entry" => s.Associated ? await DeleteEntryAsync(m) : Err(ErrAssociation),
			"request-autotype" => RequestAutoType(m),
			_ => Err(ErrIncorrectAction)
		};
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

	private JsonObject ChangePublicKeys(JsonObject req, string strClient)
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

		if(m_sessions.Remove(strClient, out Session? old)) old.Dispose();
		m_sessions[strClient] = new Session { ClientKey = strKey, Shared = pbShared };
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
		if(m_host.Database != pd) return Err(ErrNotOpen);

		pd.CustomData.Set(KeyPrefix + strName, strIdKey);
		pd.CustomData.Set(CreatedPrefix + strName, DateTime.Now.ToString("g"));
		m_host.Changed();
		s.Associated = true;
		return Reply(("hash", DatabaseHash()), ("id", strName));
	}

	private JsonObject TestAssociate(Session s, JsonObject m)
	{
		string strId = Str(m, "id"), strKey = Str(m, "key");
		if(strId.Length == 0 || strKey.Length == 0) return Err(ErrNotOpen);
		if(!IsKnown(strId, strKey)) return Err(ErrAssociation);
		s.Associated = true;
		return Reply(("hash", DatabaseHash()), ("id", strId));
	}

	private bool IsKnown(string strId, string strKey)
	{
		string? strStored = m_host.Database?.CustomData.Get(KeyPrefix + strId);
		return !string.IsNullOrEmpty(strStored) && CryptographicOperations.FixedTimeEquals(
			Encoding.UTF8.GetBytes(strStored), Encoding.UTF8.GetBytes(strKey));
	}

	private async Task<JsonObject?> GetLoginsAsync(JsonObject m)
	{
		string strUrl = Str(m, "url");
		if(strUrl.Length == 0) return Err(ErrNoUrl);
		// Only for a browser this database knows
		bool bKnown = m["keys"] is JsonArray a && a.OfType<JsonObject>().Any(k => IsKnown(Str(k, "id"), Str(k, "key")));
		if(!bKnown) return Err(ErrNoLogins);
		PwDatabase pd = m_host.Database!;

		string strSubmit = Str(m, "submitUrl");
		bool bHttpAuth = Str(m, "httpAuth") == "true";
		string? strHost = BrowserUrl.Host(strUrl);
		if(strHost == null) return Err(ErrNoUrl);
		string? strFormHost = strSubmit.Length > 0 ? BrowserUrl.Host(strSubmit) : null;

		var lMatches = BrowserUrl.Find(pd, strUrl, strSubmit, bHttpAuth);
		var lAllowed = new List<PwEntry>();
		var lAsk = new List<PwEntry>();
		foreach(PwEntry pe in lMatches)
		{
			BrowserEntryConfig c = BrowserEntryConfig.Load(pe);
			if(c.IsDenied(strHost) || (strFormHost != null && c.IsDenied(strFormHost))) continue;
			if(c.IsAllowed(strHost) && (strFormHost == null || c.IsAllowed(strFormHost))) lAllowed.Add(pe);
			else lAsk.Add(pe);
		}
		if(lAsk.Count > 0)
		{
			var (lYes, bRemember) = await m_host.AskAccessAsync(strHost, lAsk);
			if(m_host.Database != pd) return Err(ErrNotOpen);
			lAllowed.AddRange(lYes);
			if(bRemember)
			{
				foreach(PwEntry pe in lAsk)
				{
					BrowserEntryConfig c = BrowserEntryConfig.Load(pe);
					bool bYes = lYes.Contains(pe);
					foreach(string h in new[] { strHost, strFormHost }.OfType<string>().Distinct())
						if(bYes) c.Allow(h); else c.Deny(h);
					c.Save(pe);
				}
				m_host.Changed();
			}
		}
		if(lAllowed.Count == 0) return Err(ErrNoLogins);

		var arr = new JsonArray();
		foreach(PwEntry pe in lMatches.Where(lAllowed.Contains)) arr.Add(EntryJson(pe));
		return Reply(("hash", DatabaseHash()), ("id", Str(m, "id")), ("count", arr.Count), ("entries", arr));
	}

	private static JsonObject EntryJson(PwEntry pe)
	{
		var o = new JsonObject
		{
			["login"] = pe.Strings.ReadSafe(PwDefs.UserNameField),
			["name"] = pe.Strings.ReadSafe(PwDefs.TitleField),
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

	private JsonObject GetTotp(JsonObject m)
	{
		PwEntry? pe = FindEntry(Str(m, "uuid"), out bool bValid);
		if(!bValid) return Err(ErrNoUuid);
		string strCode = string.Empty;
		TotpSettings? s = Totp.FromEntry(pe);
		if(s != null) { try { strCode = Totp.Generate(s); } finally { s.Clear(); } }
		return Reply(("totp", strCode));
	}

	private async Task<JsonObject?> SetLoginAsync(JsonObject m)
	{
		PwDatabase pd = m_host.Database!;
		string strUrl = Str(m, "url"), strLogin = Str(m, "login"), strPassword = Str(m, "password");
		if(strLogin.Contains("{REF:", StringComparison.OrdinalIgnoreCase) || strPassword.Contains("{REF:", StringComparison.OrdinalIgnoreCase))
			return Err(ErrReferences);
		string? strHost = BrowserUrl.Host(strUrl);
		if(strHost == null) return Err(ErrNoUrl);

		string strUuid = Str(m, "uuid");
		if(strUuid.Length > 0)
		{
			PwEntry? pe = FindEntry(strUuid, out bool bValid);
			if(!bValid) return Err(ErrNoUuid);
			if(pe == null || !await m_host.ConfirmUpdateAsync(pe, strHost) || m_host.Database != pd)
				return Reply(("hash", DatabaseHash()), ("count", null), ("entries", null), ("error", "error"));
			pe.CreateBackup(pd);
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(pd.MemoryProtection.ProtectUserName, strLogin));
			pe.Strings.Set(PwDefs.PasswordField, Secrets.Protect(pd.MemoryProtection.ProtectPassword, strPassword));
			pe.Touch(true);
			pe.MaintainBackups(pd);
		}
		else
		{
			PwGroup pg = FindGroup(Str(m, "groupUuid")) ?? FindOrAddGroup(pd, NewEntryGroup);
			var pe = new PwEntry(true, true);
			pe.Strings.Set(PwDefs.TitleField, new ProtectedString(pd.MemoryProtection.ProtectTitle, strHost));
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(pd.MemoryProtection.ProtectUrl, strUrl));
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(pd.MemoryProtection.ProtectUserName, strLogin));
			pe.Strings.Set(PwDefs.PasswordField, Secrets.Protect(pd.MemoryProtection.ProtectPassword, strPassword));
			var c = new BrowserEntryConfig();
			c.Allow(strHost);
			string? strFormHost = BrowserUrl.Host(Str(m, "submitUrl"));
			if(strFormHost != null) c.Allow(strFormHost);
			c.Save(pe);
			pg.AddEntry(pe, true, true);
		}
		m_host.Changed();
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
		if(strPath.Length == 0) return Err(ErrCreateGroup);
		PwDatabase pd = m_host.Database!;
		PwGroup? pgExisting = FindPath(pd, strPath, false);
		if(pgExisting == null)
		{
			if(!await m_host.ConfirmCreateGroupAsync(strPath) || m_host.Database != pd) return Err(ErrCreateGroup);
			pgExisting = FindPath(pd, strPath, true)!;
			m_host.Changed();
		}
		return Reply(("name", pgExisting.Name), ("uuid", pgExisting.Uuid.ToHexString().ToLowerInvariant()));
	}

	private async Task<JsonObject?> DeleteEntryAsync(JsonObject m)
	{
		PwEntry? pe = FindEntry(Str(m, "uuid"), out bool bValid);
		if(!bValid) return Err(ErrNoUuid);
		PwDatabase pd = m_host.Database!;
		if(pe == null || !await m_host.ConfirmDeleteAsync(pe) || m_host.Database != pd) return Reply(("success", "false"));
		// To the recycle bin, as a delete in the app would
		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		if(pgBin == null)
		{
			pgBin = new PwGroup(true, true, "Recycle Bin", PwIcon.TrashBin) { EnableAutoType = false, EnableSearching = false };
			pd.RootGroup.AddGroup(pgBin, true, true);
			pd.RecycleBinUuid = pgBin.Uuid;
			pd.RecycleBinChanged = DateTime.UtcNow;
		}
		pe.ParentGroup?.Entries.Remove(pe);
		pgBin.AddEntry(pe, true, true);
		pe.Touch(false);
		m_host.Changed();
		return Reply();
	}

	private JsonObject RequestAutoType(JsonObject m)
	{
		string strSearch = Str(m, "search");
		if(strSearch.Length > 256) return Err(ErrNoUrl);
		m_host.AutoType(strSearch);
		return Reply();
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
		return m_host.Database?.RootGroup.FindEntry(new PwUuid(pb), true);
	}

	private PwGroup? FindGroup(string strUuid)
	{
		byte[]? pb = TryHex(strUuid);
		if(pb == null || pb.Length != PwUuid.UuidSize) return null;
		return m_host.Database?.RootGroup.FindGroup(new PwUuid(pb), true);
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
