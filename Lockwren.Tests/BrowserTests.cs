using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KeePassLib;
using KeePassLib.Security;
using KeePassLib.Serialization;
using Lockwren.BrowserProxy;
using Lockwren.Services;

// Browser integration, with the extension's side played here: the same key
// exchange and encryption, and made-up answers for the questions.
internal static partial class Program
{
	private sealed class FakeBrowserHost : IBrowserHost
	{
		public PwDatabase? Database { get; set; }
		public string? Name = "Test browser";
		public Func<IReadOnlyList<PwEntry>, IReadOnlyList<PwEntry>> Allow = l => l;
		public bool Remember = true, Confirm = true;
		public int Asked, Unlocks, Changes, Locks;
		public List<string> AskedTitles = new();

		public void RequestUnlock() => ++Unlocks;
		public Task<string?> AskConnectionNameAsync() => Task.FromResult(Name);
		public Task<bool> ConfirmReplaceConnectionAsync(string strName) => Task.FromResult(Confirm);
		public Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> AskAccessAsync(string strHost, IReadOnlyList<PwEntry> l)
		{
			++Asked;
			AskedTitles = l.Select(pe => pe.Strings.ReadSafe(PwDefs.TitleField)).ToList();
			return Task.FromResult((Allow(l), Remember));
		}
		public Task<bool> ConfirmUpdateAsync(PwEntry pe, string strHost) => Task.FromResult(Confirm);
		public Task<bool> ConfirmCreateGroupAsync(string strPath) => Task.FromResult(Confirm);
		public Task<bool> ConfirmDeleteAsync(PwEntry pe) => Task.FromResult(Confirm);
		public Func<IReadOnlyList<Passkey>, (bool, PwEntry?)> PasskeyAnswer = _ => (true, null);
		public Func<IReadOnlyList<Passkey>, Passkey?> PasskeyChoice = l => l[0];
		public int PasskeyChoices;
		public Task<(bool Ok, PwEntry? Update)> ConfirmPasskeyAsync(string strRpId, string strUserName, IReadOnlyList<Passkey> existing) =>
			Task.FromResult(PasskeyAnswer(existing));
		public Task<Passkey?> ChoosePasskeyAsync(string strRpId, IReadOnlyList<Passkey> l) { PasskeyChoices = l.Count; return Task.FromResult(PasskeyChoice(l)); }
		public void Changed() => ++Changes;
		public void Lock() => ++Locks;
		public void AutoType(string strSearch) { }
	}

	/// <summary>What the KeePassXC-Browser extension does, minus the browser.</summary>
	private sealed class FakeExtension
	{
		private readonly BrowserProtocol m_p;
		private readonly X25519DiffieHellman m_key = X25519DiffieHellman.GenerateKey();
		public readonly string ClientId = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
		public readonly string PublicKey;
		public readonly string IdKey = Convert.ToBase64String(X25519DiffieHellman.GenerateKey().ExportPublicKey());
		private byte[] m_shared = Array.Empty<byte>();

		public FakeExtension(BrowserProtocol p) { m_p = p; PublicKey = Convert.ToBase64String(m_key.ExportPublicKey()); }

		public async Task<JsonObject> ChangeKeysAsync()
		{
			byte[] n = RandomNumberGenerator.GetBytes(24);
			JsonObject r = (await m_p.HandleAsync(new JsonObject
			{
				["action"] = "change-public-keys", ["publicKey"] = PublicKey,
				["nonce"] = Convert.ToBase64String(n), ["clientID"] = ClientId
			}))!;
			Check(r["nonce"]!.GetValue<string>() == Convert.ToBase64String(NaClBox.Increment(n)), "key exchange: nonce + 1");
			m_shared = NaClBox.SharedKey(m_key, Convert.FromBase64String(r["publicKey"]!.GetValue<string>()));
			return r;
		}

		/// <summary>The decrypted reply, or the error reply as it came.</summary>
		public async Task<JsonObject> SendAsync(string strAction, JsonObject msg, bool bTriggerUnlock = false, bool bTamper = false)
		{
			msg["action"] = strAction;
			byte[] n = RandomNumberGenerator.GetBytes(24);
			byte[] box = m_shared.Length > 0 ? NaClBox.Seal(Encoding.UTF8.GetBytes(msg.ToJsonString()), n, m_shared) : new byte[32];
			if(bTamper) box[20] ^= 1;
			var req = new JsonObject
			{
				["action"] = strAction, ["message"] = Convert.ToBase64String(box),
				["nonce"] = Convert.ToBase64String(n), ["clientID"] = ClientId
			};
			if(bTriggerUnlock) req["triggerUnlock"] = "true";
			JsonObject r = (await m_p.HandleAsync(req))!;
			if(r.ContainsKey("errorCode")) return r;
			Check(r["action"]!.GetValue<string>() == strAction && !r.ContainsKey("clientID"), "reply envelope");
			string strNext = Convert.ToBase64String(NaClBox.Increment(n));
			Check(r["nonce"]!.GetValue<string>() == strNext, "reply nonce is the request's + 1");
			byte[]? plain = NaClBox.Open(Convert.FromBase64String(r["message"]!.GetValue<string>()), NaClBox.Increment(n), m_shared);
			Check(plain != null, "reply decrypts");
			var inner = (JsonObject)JsonNode.Parse(plain!)!;
			Check(inner["success"]?.GetValue<string>() is "true" or "false" && inner["nonce"]!.GetValue<string>() == strNext, "reply body");
			return inner;
		}

		public JsonArray Keys(string strId) => new(new JsonObject { ["id"] = strId, ["key"] = IdKey });
	}

	private static string ErrorOf(JsonObject r) => r["errorCode"]?.GetValue<string>() ?? "none";

	private static async Task BrowserProtocolFlow()
	{
		var pd = new PwDatabase();
		pd.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "browser.kdbx")), Key(Master));
		PwEntry Add(string strTitle, string strUrl, string strUser = "alice", PwGroup? pg = null)
		{
			PwEntry pe = NewEntry(strTitle);
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(false, strUser));
			(pg ?? pd.RootGroup).AddEntry(pe, true);
			return pe;
		}
		PwEntry peSite = Add("GitHub", "https://github.com");
		PwEntry pePage = Add("GitHub login page", "github.com/login");
		Add("Example", "https://example.com");
		PwEntry peExpired = Add("Old GitHub", "https://github.com");
		peExpired.Expires = true; peExpired.ExpiryTime = DateTime.UtcNow.AddDays(-1);
		var pgBin = new PwGroup(true, true, "Recycle Bin", PwIcon.TrashBin);
		pd.RootGroup.AddGroup(pgBin, true);
		pd.RecycleBinUuid = pgBin.Uuid; pd.RecycleBinEnabled = true;
		Add("Deleted GitHub", "https://github.com", pg: pgBin);
		peSite.Strings.Set("otp", new ProtectedString(true, "otpauth://totp/x?secret=JBSWY3DPEHPK3PXP"));
		peSite.Strings.Set("KPH: pin", new ProtectedString(true, "1234"));

		var host = new FakeBrowserHost { Database = pd };
		var p = new BrowserProtocol(host);
		var ext = new FakeExtension(p);

		Check(ErrorOf(await ext.SendAsync("get-databasehash", new JsonObject())) == "3", "no key exchange yet: error 3");
		JsonObject rKeys = await ext.ChangeKeysAsync();
		Check(rKeys["success"]!.GetValue<string>() == "true" && rKeys["version"] != null, "key exchange");

		string strHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pd.RootGroup.Uuid.ToHexString().ToLowerInvariant())));
		Check((await ext.SendAsync("get-databasehash", new JsonObject()))["hash"]!.GetValue<string>() == strHash, "database hash as KeePassXC's");
		Check(ErrorOf(await ext.SendAsync("get-databasehash", new JsonObject(), bTamper: true)) == "4", "a changed message is refused");

		var getLogins = () => new JsonObject { ["url"] = "https://github.com/login?next=x", ["keys"] = ext.Keys("Test browser") };
		Check(ErrorOf(await ext.SendAsync("get-logins", getLogins())) == "8", "logins need a connection first");

		Check(ErrorOf(await ext.SendAsync("associate", new JsonObject { ["key"] = ext.IdKey, ["idKey"] = ext.IdKey })) == "8",
			"connecting with a key other than the session's fails");
		host.Name = null;
		Check(ErrorOf(await ext.SendAsync("associate", new JsonObject { ["key"] = ext.PublicKey, ["idKey"] = ext.IdKey })) == "6",
			"connecting can be refused");
		host.Name = "Test browser";
		JsonObject rAssoc = await ext.SendAsync("associate", new JsonObject { ["key"] = ext.PublicKey, ["idKey"] = ext.IdKey });
		Check(rAssoc["id"]!.GetValue<string>() == "Test browser" && rAssoc["hash"]!.GetValue<string>() == strHash, "connected");
		Check(pd.CustomData.Get("KPXC_BROWSER_Test browser") == ext.IdKey && pd.CustomData.Exists("_CREATED_Test browser"),
			"stored as KeePassXC stores it");

		Check((await ext.SendAsync("test-associate", new JsonObject { ["id"] = "Test browser", ["key"] = ext.IdKey }))["id"]!.GetValue<string>() == "Test browser",
			"connection recognised");
		Check(ErrorOf(await ext.SendAsync("test-associate", new JsonObject { ["id"] = "Test browser", ["key"] = ext.PublicKey })) == "8",
			"a wrong key isn't recognised");

		JsonObject rLogins = await ext.SendAsync("get-logins", getLogins());
		Check(host.Asked == 1 && host.AskedTitles.SequenceEqual(new[] { "GitHub login page", "GitHub" }),
			"asked about the matching entries, best first; not expired or deleted ones");
		var entries = rLogins["entries"]!.AsArray();
		Check(rLogins["count"]!.GetValue<int>() == 2 && entries[0]!["name"]!.GetValue<string>() == "GitHub login page", "both given, best first");
		JsonObject eSite = entries[1]!.AsObject();
		Check(eSite["login"]!.GetValue<string>() == "alice" && eSite["password"]!.GetValue<string>() == Secret &&
			eSite["uuid"]!.GetValue<string>() == peSite.Uuid.ToHexString().ToLowerInvariant() && eSite["totp"]!.GetValue<string>().Length == 6 &&
			eSite["stringFields"]![0]!["KPH: pin"]!.GetValue<string>() == "1234", "entry fields");
		Check(BrowserEntryConfig.Load(peSite).IsAllowed("github.com"), "the answer is remembered in the entry");
		Check(peSite.CustomData.Get("KeePassXC-Browser Settings") == "{\"Allow\":[\"github.com\"],\"Deny\":[],\"Realm\":\"\"}", "in KeePassXC's format");

		await ext.SendAsync("get-logins", getLogins());
		Check(host.Asked == 1, "not asked again");

		PwEntry peNew = Add("Second GitHub", "https://github.com", "bob");
		host.Allow = _ => Array.Empty<PwEntry>();
		JsonObject rDenied = await ext.SendAsync("get-logins", getLogins());
		Check(host.Asked == 2 && rDenied["count"]!.GetValue<int>() == 2, "a refused entry is left out");
		Check(BrowserEntryConfig.Load(peNew).IsDenied("github.com"), "and refused from then on");
		await ext.SendAsync("get-logins", getLogins());
		Check(host.Asked == 2, "without asking");
		host.Allow = l => l;

		Check(ErrorOf(await ext.SendAsync("get-logins", new JsonObject { ["url"] = "https://github.com", ["keys"] = ext.Keys("Someone else") })) == "15",
			"a browser this database doesn't know gets nothing");
		Check(ErrorOf(await ext.SendAsync("get-logins", new JsonObject { ["url"] = "https://nothing.invalid", ["keys"] = ext.Keys("Test browser") })) == "15",
			"no logins for a site without entries");

		Check((await ext.SendAsync("get-totp", new JsonObject { ["uuid"] = peSite.Uuid.ToHexString() }))["totp"]!.GetValue<string>().Length == 6, "one-time code");
		Check(ErrorOf(await ext.SendAsync("get-totp", new JsonObject { ["uuid"] = "nope" })) == "18", "bad uuid");

		// Saving a new login, and updating one
		JsonObject rSave = await ext.SendAsync("set-login", new JsonObject { ["url"] = "https://new.example.org/signup", ["login"] = "carol", ["password"] = "pw1" });
		Check(rSave["error"]!.GetValue<string>() == "success", "new login saved");
		PwEntry? peSaved = pd.RootGroup.GetEntries(true).FirstOrDefault(e => e.Strings.ReadSafe(PwDefs.UserNameField) == "carol");
		Check(peSaved != null && peSaved.ParentGroup.Name == BrowserProtocol.NewEntryGroup && peSaved.Strings.ReadSafe(PwDefs.TitleField) == "new.example.org" &&
			peSaved.Strings.Get(PwDefs.PasswordField).IsProtected && BrowserEntryConfig.Load(peSaved).IsAllowed("new.example.org"), "new entry");
		Check((await ext.SendAsync("set-login", new JsonObject { ["url"] = "https://github.com", ["login"] = "alice", ["password"] = "pw2", ["uuid"] = peSite.Uuid.ToHexString() }))["error"]!.GetValue<string>() == "success"
			&& Secrets.ReadPassword(peSite) == "pw2" && peSite.History.UCount == 1, "update keeps the old password in history");
		host.Confirm = false;
		Check((await ext.SendAsync("set-login", new JsonObject { ["url"] = "https://github.com", ["login"] = "alice", ["password"] = "pw3", ["uuid"] = peSite.Uuid.ToHexString() }))["error"]!.GetValue<string>() == "error"
			&& Secrets.ReadPassword(peSite) == "pw2", "an update can be refused");
		host.Confirm = true;
		Check(ErrorOf(await ext.SendAsync("set-login", new JsonObject { ["url"] = "https://x.org", ["login"] = "{REF:U@I:1}", ["password"] = "p" })) == "34", "no references");

		// Groups
		JsonObject rGroups = await ext.SendAsync("get-database-groups", new JsonObject());
		JsonObject root = rGroups["groups"]!["groups"]![0]!.AsObject();
		Check(root["name"]!.GetValue<string>() == pd.RootGroup.Name && root["children"]!.AsArray().All(g => g!["name"]!.GetValue<string>() != "Recycle Bin"),
			"groups, without the recycle bin");
		JsonObject rGroup = await ext.SendAsync("create-new-group", new JsonObject { ["groupName"] = "Web/Shopping" });
		Check(rGroup["name"]!.GetValue<string>() == "Shopping" && pd.RootGroup.FindGroup(new PwUuid(Convert.FromHexString(rGroup["uuid"]!.GetValue<string>())), true) != null,
			"new group path");

		Check((await ext.SendAsync("generate-password", new JsonObject { ["requestID"] = "abcd1234" }))["password"]!.GetValue<string>().Length == 20, "generated password");

		// Locked
		host.Database = null;
		Check(ErrorOf(await ext.SendAsync("get-logins", getLogins(), bTriggerUnlock: true)) == "1" && host.Unlocks == 1, "locked: asks to unlock");
		Check(ErrorOf(await ext.SendAsync("get-databasehash", new JsonObject())) == "1" && host.Unlocks == 1, "only when the extension asks to");
		host.Database = pd;
		await ext.SendAsync("lock-database", new JsonObject());
		Check(host.Locks == 1, "the extension can lock");
		Check(BrowserProtocol.Notice(false)["action"]!.GetValue<string>() == "database-locked", "lock notice");
	}

	private static Task BrowserUrlMatching()
	{
		Uri U(string s) => BrowserUrl.Parse(s)!;
		Check(BrowserUrl.Score("https://github.com", U("https://github.com/login"), null) == 80, "same site");
		Check(BrowserUrl.Score("github.com/login", U("https://github.com/login"), null) == 100, "same page");
		Check(BrowserUrl.Score("https://github.com/login", U("https://github.com/login?x=1"), null) == 90, "same page, other query");
		Check(BrowserUrl.Score("https://github.com/settings", U("https://github.com/settings/keys"), null) == 85, "a page below");
		Check(BrowserUrl.Score("https://github.com", U("https://gist.github.com"), null) == 60, "a subdomain");
		Check(BrowserUrl.Score("https://gist.github.com", U("https://github.com"), null) == 0, "not the parent domain");
		Check(BrowserUrl.Score("https://github.com", U("https://evilgithub.com"), null) == 0, "not a look-alike");
		Check(BrowserUrl.Score("https://github.com.evil.io", U("https://github.com"), null) == 0, "nor the other way");
		Check(BrowserUrl.Score("https://github.com:8443", U("https://github.com"), null) == 0, "a port has to match");
		Check(BrowserUrl.Score("https://github.com:8443", U("https://github.com:8443/x"), null) == 80, "the same port");
		Check(BrowserUrl.Score("https://login.example.com", U("https://example.com"), U("https://login.example.com/post")) == 70, "the form's site");
		Check(BrowserUrl.Score("intranet", U("https://intranet"), null) == 0, "no dot, no match");
		Check(BrowserUrl.Score("http://localhost:3000", U("http://localhost:3000/"), null) == 100, "localhost");
		Check(BrowserUrl.Host("Example.COM/x") == "example.com" && BrowserUrl.Host("cmd://notepad") == null, "hosts");

		var pe = new PwEntry(true, true);
		pe.CustomData.Set(BrowserProtocol.EntrySettings, "{\"Allow\":[\"a.com\"],\"Deny\":[\"b.com\"],\"Realm\":\"r\"}");
		BrowserEntryConfig c = BrowserEntryConfig.Load(pe);
		Check(c.IsAllowed("A.com") && c.IsDenied("b.com") && c.Realm == "r", "KeePassXC's settings read");
		c.Allow("b.com");
		Check(c.IsAllowed("b.com") && !c.IsDenied("b.com"), "allowing undoes a refusal");
		pe.CustomData.Set(BrowserProtocol.EntrySettings, "not json");
		Check(BrowserEntryConfig.Load(pe).Allowed.Count == 0, "bad settings are ignored");

		string strManifest = BrowserRegistration.Manifest(false);
		Check(strManifest.Contains("pdffhmdngciaglkoonimfcmckehcpafo") && strManifest.Contains("lockwren-proxy") &&
			BrowserRegistration.Manifest(true).Contains("keepassxc-browser@keepassxc.org"), "manifests");
		return Task.CompletedTask;
	}

	/// <summary>Passkeys checked the way a website checks them.</summary>
	private static async Task BrowserPasskeys()
	{
		var pd = new PwDatabase();
		pd.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "passkeys.kdbx")), Key(Master));
		var host = new FakeBrowserHost { Database = pd };
		var p = new BrowserProtocol(host);
		var ext = new FakeExtension(p);
		await ext.ChangeKeysAsync();
		await ext.SendAsync("associate", new JsonObject { ["key"] = ext.PublicKey, ["idKey"] = ext.IdKey });

		string strChallenge = WebAuthn.B64Url(RandomNumberGenerator.GetBytes(32));
		string strUserId = WebAuthn.B64Url(Encoding.UTF8.GetBytes("user-1234"));
		JsonObject Create(string strOrigin = "https://login.example.com", string? strRp = "example.com", string? strChal = null,
			JsonArray? algs = null, JsonArray? exclude = null) => new()
		{
			["origin"] = strOrigin,
			["keys"] = ext.Keys("Test browser"),
			["publicKey"] = new JsonObject
			{
				["challenge"] = strChal ?? strChallenge,
				["rp"] = strRp == null ? new JsonObject { ["name"] = "Example" } : new JsonObject { ["id"] = strRp, ["name"] = "Example" },
				["user"] = new JsonObject { ["id"] = strUserId, ["name"] = "alice@example.com", ["displayName"] = "Alice" },
				["pubKeyCredParams"] = algs ?? new JsonArray(new JsonObject { ["type"] = "public-key", ["alg"] = -7 }, new JsonObject { ["type"] = "public-key", ["alg"] = -257 }),
				["excludeCredentials"] = exclude ?? new JsonArray(),
				["authenticatorSelection"] = new JsonObject { ["residentKey"] = "required", ["userVerification"] = "preferred" },
				["extensions"] = new JsonObject { ["credProps"] = true }
			}
		};
		JsonObject Get(string strOrigin = "https://example.com", string strRp = "example.com", JsonArray? allow = null) => new()
		{
			["origin"] = strOrigin,
			["keys"] = ext.Keys("Test browser"),
			["publicKey"] = new JsonObject { ["challenge"] = strChallenge, ["rpId"] = strRp, ["allowCredentials"] = allow ?? new JsonArray(), ["userVerification"] = "preferred" }
		};
		async Task<JsonObject> Call(string strAction, JsonObject m) => (await ext.SendAsync(strAction, m))["response"]!.AsObject();
		int Code(JsonObject r) => r["errorCode"]?.GetValue<int>() ?? 0;

		// Registering, as the site checks it
		JsonObject reg = await Call("passkeys-register", Create());
		Check(Code(reg) == 0 && reg["type"]!.GetValue<string>() == "public-key", "passkey created");
		JsonObject rr = reg["response"]!.AsObject();
		byte[] pbAuth = WebAuthn.FromB64Url(rr["authenticatorData"]!.GetValue<string>())!;
		byte[] pbCredId = WebAuthn.FromB64Url(reg["id"]!.GetValue<string>())!;
		Check(pbAuth.AsSpan(0, 32).SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes("example.com"))), "rpIdHash");
		Check(pbAuth[32] == 0x5D && pbAuth.AsSpan(33, 4).SequenceEqual(new byte[4]), "flags UP UV BE BS AT, counter 0");
		Check(pbAuth.AsSpan(37, 16).SequenceEqual(Convert.FromHexString("fdb141b25d84443e8a354698c205a502")), "AAGUID");
		Check(pbAuth[53] == 0 && pbAuth[54] == 32 && pbAuth.AsSpan(55, 32).SequenceEqual(pbCredId), "credential id in the data");
		using var pub = ECDsa.Create();
		pub.ImportSubjectPublicKeyInfo(WebAuthn.FromB64Url(rr["publicKey"]!.GetValue<string>()), out _);
		ECParameters q = pub.ExportParameters(false);
		byte[] cose = pbAuth[87..];
		Check(cose.AsSpan(0, 10).SequenceEqual(new byte[] { 0xA5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, 0x21, 0x58, 0x20 }) &&
			cose.AsSpan(10, 32).SequenceEqual(q.Q.X) && cose[42] == 0x22 && cose[43] == 0x58 && cose[44] == 0x20 && cose.AsSpan(45, 32).SequenceEqual(q.Q.Y),
			"COSE ES256 key matches the public key");
		Check(rr["publicKeyAlgorithm"]!.GetValue<int>() == -7 && rr["clientExtensionResults"]!["credProps"]!["rk"]!.GetValue<bool>(), "algorithm and credProps");
		byte[] pbAtt = WebAuthn.FromB64Url(rr["attestationObject"]!.GetValue<string>())!;
		Check(pbAtt[0] == 0xA3 && Encoding.ASCII.GetString(pbAtt, 1, 12) == "cfmtdnonegat" && pbAtt.AsSpan(pbAtt.Length - pbAuth.Length).SequenceEqual(pbAuth),
			"attestation \"none\" around the same data");
		var client = JsonNode.Parse(WebAuthn.FromB64Url(rr["clientDataJSON"]!.GetValue<string>()))!;
		Check(client["type"]!.GetValue<string>() == "webauthn.create" && client["challenge"]!.GetValue<string>() == strChallenge &&
			client["origin"]!.GetValue<string>() == "https://login.example.com", "client data");

		PwEntry pe = pd.RootGroup.GetEntries(true).Single(e => Passkey.HasPasskey(e));
		Check(pe.ParentGroup.Name == BrowserProtocol.PasskeyGroup && pe.Strings.ReadSafe(PwDefs.TitleField) == "Example (Passkey)" &&
			pe.Strings.ReadSafe(PwDefs.UserNameField) == "alice@example.com" && pe.Tags.Contains("Passkey"), "stored in a new entry");
		Check(pe.Strings.Get(Passkey.PrivateKeyField).IsProtected && pe.Strings.Get(Passkey.CredentialIdField).IsProtected &&
			pe.Strings.Get(Passkey.UserHandleField).IsProtected && pe.Strings.ReadSafe(Passkey.PrivateKeyField).StartsWith("-----BEGIN PRIVATE KEY-----") &&
			pe.Strings.ReadSafe(Passkey.RelyingPartyField) == "example.com" && pe.Strings.ReadSafe(Passkey.UserHandleField) == strUserId,
			"in KeePassXC's fields, the secret ones protected");

		// Signing in, as the site verifies it
		JsonObject get = await Call("passkeys-get", Get());
		Check(Code(get) == 0 && get["id"]!.GetValue<string>() == reg["id"]!.GetValue<string>(), "passkey found for the site");
		JsonObject gr = get["response"]!.AsObject();
		byte[] pbAuth2 = WebAuthn.FromB64Url(gr["authenticatorData"]!.GetValue<string>())!;
		byte[] pbClient2 = WebAuthn.FromB64Url(gr["clientDataJSON"]!.GetValue<string>())!;
		Check(pbAuth2.Length == 37 && pbAuth2[32] == 0x1D, "sign-in flags UP UV BE BS");
		Check(pub.VerifyData(pbAuth2.Concat(SHA256.HashData(pbClient2)).ToArray(), WebAuthn.FromB64Url(gr["signature"]!.GetValue<string>())!,
			HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "the signature verifies with the registered key");
		Check(JsonNode.Parse(pbClient2)!["type"]!.GetValue<string>() == "webauthn.get" && gr["userHandle"]!.GetValue<string>() == strUserId, "get client data and user handle");
		Check(Code(await Call("passkeys-get", Get("https://www.example.com"))) == 0, "a subdomain may use the site's passkey");
		Check(Code(await Call("passkeys-get", Get(allow: new JsonArray(new JsonObject { ["id"] = reg["id"]!.GetValue<string>(), ["type"] = "public-key" })))) == 0,
			"found by its id");
		Check(Code(await Call("passkeys-get", Get(allow: new JsonArray(new JsonObject { ["id"] = WebAuthn.B64Url(new byte[32]), ["type"] = "public-key" })))) == 15,
			"not found by another id");

		// What a site mustn't get
		Check(Code(await Call("passkeys-get", Get("https://evil.com", "example.com"))) == 28, "another site can't ask for it");
		Check(Code(await Call("passkeys-get", Get("https://evilexample.com", "example.com"))) == 28, "nor a look-alike");
		Check(Code(await Call("passkeys-get", Get("https://example.com", "com"))) == 28, "nor a whole top-level domain");
		Check(Code(await Call("passkeys-get", Get("http://example.com"))) == 26, "https only");
		Check(Code(await Call("passkeys-get", Get("https://other.org", "other.org"))) == 15, "no passkey for another site");
		Check(Code(await Call("passkeys-register", Create(strChal: WebAuthn.B64Url(new byte[8])))) == 32, "a short challenge is refused");
		Check(Code(await Call("passkeys-register", Create(algs: new JsonArray(new JsonObject { ["type"] = "public-key", ["alg"] = -8 })))) == 29,
			"unsupported algorithms only");
		Check(Code(await Call("passkeys-register", Create(exclude: new JsonArray(new JsonObject { ["id"] = reg["id"]!.GetValue<string>(), ["type"] = "public-key" })))) == 21,
			"an excluded credential stops a second registration");
		host.PasskeyChoice = _ => null;
		Check(Code(await Call("passkeys-get", Get())) == 22, "signing in can be refused");
		host.PasskeyChoice = l => l[0];
		host.PasskeyAnswer = _ => (false, null);
		Check(Code(await Call("passkeys-register", Create(strRp: null, strOrigin: "https://other.org"))) == 22, "saving can be refused");

		// RSA, and replacing
		host.PasskeyAnswer = ex => (true, ex.Count > 0 ? ex[0].Entry : null);
		JsonObject regR = await Call("passkeys-register", Create(algs: new JsonArray(new JsonObject { ["type"] = "public-key", ["alg"] = -257 })));
		Check(regR["response"]!["publicKeyAlgorithm"]!.GetValue<int>() == -257, "RS256");
		Check(pd.RootGroup.GetEntries(true).Count(Passkey.HasPasskey) == 1 && pe.History.UCount == 1, "replaced in the same entry, old one in history");
		using var rsa = RSA.Create();
		rsa.ImportSubjectPublicKeyInfo(WebAuthn.FromB64Url(regR["response"]!["publicKey"]!.GetValue<string>()), out _);
		JsonObject getR = await Call("passkeys-get", Get());
		byte[] pbA = WebAuthn.FromB64Url(getR["response"]!["authenticatorData"]!.GetValue<string>())!;
		byte[] pbC = WebAuthn.FromB64Url(getR["response"]!["clientDataJSON"]!.GetValue<string>())!;
		Check(getR["id"]!.GetValue<string>() == regR["id"]!.GetValue<string>() &&
			rsa.VerifyData(pbA.Concat(SHA256.HashData(pbC)).ToArray(), WebAuthn.FromB64Url(getR["response"]!["signature"]!.GetValue<string>())!,
				HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1), "RS256 signature verifies");
		Check(!new[] { Passkey.PrivateKeyField, Passkey.CredentialIdField, "KPXC_PASSKEY_USERNAME" }.Any(f => !Passkey.IsPasskeyField(f)), "passkey fields recognised");

		var cbor = new Cbor().Map(2).Int(-1).Int(24).Int(-25).Bytes(new byte[300]).ToArray();
		Check(cbor.AsSpan(0, 5).SequenceEqual(new byte[] { 0xA2, 0x20, 0x18, 0x18, 0x38 }) && cbor[5] == 0x18 && cbor[6] == 0x59 && cbor[7] == 0x01 && cbor[8] == 0x2C,
			"CBOR lengths and negative numbers");
	}

	/// <summary>The real proxy between a pretend browser and Lockwren's pipe.</summary>
	private static async Task BrowserThroughProxy()
	{
		string strProxy = Path.Combine(AppContext.BaseDirectory, "lockwren-proxy.exe");
		Check(File.Exists(strProxy), "proxy built next to the app");
		Environment.SetEnvironmentVariable("LOCKWREN_BROWSER_PIPE", "lockwren-test-" + Guid.NewGuid().ToString("N"));
		var host = new FakeBrowserHost { Database = new PwDatabase() };
		host.Database.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "proxy.kdbx")), Key(Master));
		using var server = new BrowserServer(new BrowserProtocol(host));
		Check(server.Start() == null, "server starts");
		using(var second = new BrowserServer(new BrowserProtocol(host)))
			Check(second.Start() != null, "a second Lockwren can't listen too");

		var psi = new ProcessStartInfo(strProxy, "chrome-extension://pdffhmdngciaglkoonimfcmckehcpafo/")
		{
			RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
		};
		using Process proxy = Process.Start(psi)!;
		try
		{
			Stream toProxy = proxy.StandardInput.BaseStream, fromProxy = proxy.StandardOutput.BaseStream;
			byte[] n = RandomNumberGenerator.GetBytes(24);
			var req = new JsonObject
			{
				["action"] = "change-public-keys", ["publicKey"] = Convert.ToBase64String(X25519DiffieHellman.GenerateKey().ExportPublicKey()),
				["nonce"] = Convert.ToBase64String(n), ["clientID"] = "proxy-test"
			};
			await BrowserPipe.WriteAsync(toProxy, Encoding.UTF8.GetBytes(req.ToJsonString()));
			var read = BrowserPipe.ReadAsync(fromProxy);
			Check(await Task.WhenAny(read, Task.Delay(10000)) == read && read.Result != null, "reply through the proxy");
			var r = (JsonObject)JsonNode.Parse(read.Result!)!;
			Check(r["action"]!.GetValue<string>() == "change-public-keys" && r["publicKey"] != null, "the key exchange answered");

			server.Broadcast(BrowserProtocol.Notice(true));
			read = BrowserPipe.ReadAsync(fromProxy);
			Check(await Task.WhenAny(read, Task.Delay(10000)) == read && read.Result != null &&
				JsonNode.Parse(read.Result!)!["action"]!.GetValue<string>() == "database-unlocked", "notices reach the browser");

			proxy.StandardInput.Close();
			Check(proxy.WaitForExit(5000), "the proxy ends with the browser");
		}
		finally
		{
			if(!proxy.HasExited) proxy.Kill();
			Environment.SetEnvironmentVariable("LOCKWREN_BROWSER_PIPE", null);
		}
	}
}
