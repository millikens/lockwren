using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KeePassLib;
using KeePassLib.Security;
using KeePassLib.Serialization;
using Lockwren.BrowserProxy;
using Lockwren.Services;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.ViewModels;
using Lockwren.Views;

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
		public string? AskedFormHost;
		public Task<(IReadOnlyList<PwEntry> Allowed, bool Remember)> AskAccessAsync(string strHost, string? strFormHost, IReadOnlyList<PwEntry> l)
		{
			++Asked;
			AskedFormHost = strFormHost;
			AskedTitles = l.Select(pe => pe.Strings.ReadSafe(PwDefs.TitleField)).ToList();
			return Task.FromResult((Allow(l), Remember));
		}
		public Task<bool> ConfirmUpdateAsync(PwEntry pe, string strHost) => Task.FromResult(Confirm);
		public Task<bool> ConfirmCreateGroupAsync(string strPath) => Task.FromResult(Confirm);
		public bool? DeletePermanent;
		public Task<bool> ConfirmDeleteAsync(PwEntry pe, bool bPermanent) { DeletePermanent = bPermanent; return Task.FromResult(Confirm); }
		public Func<IReadOnlyList<Passkey>, (bool, PwEntry?)> PasskeyAnswer = _ => (true, null);
		public Func<IReadOnlyList<Passkey>, Passkey?> PasskeyChoice = l => l[0];
		public int PasskeyChoices;
		public string? PasskeyHost;
		public int PasskeyExists;
		public Task<(bool Ok, PwEntry? Update)> ConfirmPasskeyAsync(string strRpId, string strHost, string strUserName, IReadOnlyList<Passkey> sameAccount)
		{
			PasskeyHost = strHost;
			return Task.FromResult(PasskeyAnswer(sameAccount));
		}
		public Task ShowPasskeyExistsAsync(string strRpId, string strHost) { ++PasskeyExists; return Task.CompletedTask; }
		public Task<Passkey?> ChoosePasskeyAsync(string strRpId, string strHost, IReadOnlyList<Passkey> l) { PasskeyChoices = l.Count; return Task.FromResult(PasskeyChoice(l)); }
		public void Changed(PwDatabase pd) { ++Changes; ChangedIn.Add(pd); }
		public List<PwDatabase> ChangedIn = new();
		// Databases open beside Database (issue #29), and where a new login goes
		public List<PwDatabase> Others = new();
		public IReadOnlyList<PwDatabase> Databases => Database == null ? Array.Empty<PwDatabase>() : Others.Prepend(Database).ToList();
		public string NameOf(PwDatabase pd) => pd.Name;
		public Func<PwDatabase?> SaveTo = () => null;
		public List<string> ChooseAsked = new();
		public Task<PwDatabase?> ChooseDatabaseAsync(string strHost) { ChooseAsked.Add(strHost); return Task.FromResult(SaveTo()); }
		public void Lock() => ++Locks;
		public void AutoType(string strSearch) { }
	}

	/// <summary>What the KeePassXC-Browser extension does, minus the browser.</summary>
	private sealed class FakeExtension
	{
		private readonly Func<JsonObject, Task<JsonObject?>> m_p;
		private readonly X25519DiffieHellman m_key = X25519DiffieHellman.GenerateKey();
		public readonly string ClientId = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
		public readonly string PublicKey;
		public readonly string IdKey = Convert.ToBase64String(X25519DiffieHellman.GenerateKey().ExportPublicKey());
		private byte[] m_shared = Array.Empty<byte>();

		public FakeExtension(BrowserProtocol p) : this(r => p.HandleAsync(r)) { }
		/// <summary>Through any transport, such as the real proxy.</summary>
		public FakeExtension(Func<JsonObject, Task<JsonObject?>> send) { m_p = send; PublicKey = Convert.ToBase64String(m_key.ExportPublicKey()); }

		public async Task<JsonObject> ChangeKeysAsync()
		{
			byte[] n = RandomNumberGenerator.GetBytes(24);
			JsonObject r = (await m_p(new JsonObject
			{
				["action"] = "change-public-keys", ["publicKey"] = PublicKey,
				["nonce"] = Convert.ToBase64String(n), ["clientID"] = ClientId
			}))!;
			Check(r["nonce"]!.GetValue<string>() == Convert.ToBase64String(NaClBox.Increment(n)), "key exchange: nonce + 1");
			m_shared = NaClBox.SharedKey(m_key, Convert.FromBase64String(r["publicKey"]!.GetValue<string>()));
			return r;
		}

		/// <summary>The decrypted reply, or the error reply as it came.</summary>
		public JsonObject? Last;

		public async Task<JsonObject> SendAsync(string strAction, JsonObject msg, bool bTriggerUnlock = false, bool bTamper = false, string? strInner = null)
		{
			msg["action"] = strInner ?? strAction;
			byte[] n = RandomNumberGenerator.GetBytes(24);
			byte[] box = m_shared.Length > 0 ? NaClBox.Seal(Encoding.UTF8.GetBytes(msg.ToJsonString()), n, m_shared) : new byte[32];
			if(bTamper) box[20] ^= 1;
			var req = new JsonObject
			{
				["action"] = strAction, ["message"] = Convert.ToBase64String(box),
				["nonce"] = Convert.ToBase64String(n), ["clientID"] = ClientId
			};
			if(bTriggerUnlock) req["triggerUnlock"] = "true";
			Last = (JsonObject)req.DeepClone();
			JsonObject r = (await m_p(req))!;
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
		Check(ErrorOf(await ext.SendAsync("generate-password", new JsonObject())) == "8", "a password needs a connection too");
		Check(ErrorOf(await ext.SendAsync("lock-database", new JsonObject())) == "8" && host.Locks == 0, "so does locking");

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

		// A message counts once, under its own name, on its own connection
		await ext.SendAsync("get-databasehash", new JsonObject());
		Check(ErrorOf((await p.HandleAsync(ext.Last!, new object()))!) == "3", "another connection can't use the session");
		Check(ErrorOf((await p.HandleAsync(ext.Last!))!) == "4", "a message sent again is refused");
		Check(ErrorOf(await ext.SendAsync("get-logins", new JsonObject(), strInner: "get-databasehash")) == "4",
			"the outer action has to be the encrypted one");
		JsonObject rOdd = (await p.HandleAsync(new JsonObject { ["action"] = "get-logins", ["clientID"] = ext.ClientId, ["nonce"] = 5, ["message"] = new JsonArray() }))!;
		Check(ErrorOf(rOdd) != "none", "a malformed request still gets an answer");

		// Where the form sends the login
		int nAsked = host.Asked;
		JsonObject rForm = await ext.SendAsync("get-logins", new JsonObject
		{
			["url"] = "https://github.com/login", ["submitUrl"] = "https://collect.evil.io/post", ["keys"] = ext.Keys("Test browser")
		});
		Check(host.Asked == nAsked + 1 && host.AskedFormHost == "collect.evil.io", "a form sending elsewhere is asked about, naming where");
		Check(BrowserEntryConfig.Load(pePage).IsAllowed("collect.evil.io"), "a yes is remembered for that host");
		host.Allow = _ => Array.Empty<PwEntry>();
		await ext.SendAsync("get-logins", new JsonObject
		{
			["url"] = "https://github.com/login", ["submitUrl"] = "https://other.evil.io/post", ["keys"] = ext.Keys("Test browser")
		});
		Check(BrowserEntryConfig.Load(pePage).IsDenied("github.com") && !BrowserEntryConfig.Load(pePage).IsDenied("other.evil.io"),
			"a no is remembered for the page, never the form's host");
		foreach(PwEntry peUndo in new[] { pePage, peSite })
		{
			BrowserEntryConfig cUndo = BrowserEntryConfig.Load(peUndo);
			cUndo.Allow("github.com");
			cUndo.Save(peUndo);
		}
		host.Allow = l => l;
		nAsked = host.Asked;
		await ext.SendAsync("get-logins", new JsonObject
		{
			["url"] = "https://github.com/login", ["submitUrl"] = "https://api.github.com/session", ["keys"] = ext.Keys("Test browser")
		});
		Check(host.Asked == nAsked, "a form sending to the site's own subdomain needs no question");
		Check(ErrorOf(await ext.SendAsync("get-logins", new JsonObject
		{
			["url"] = "https://evil.io/", ["submitUrl"] = "https://github.com/session", ["keys"] = ext.Keys("Test browser")
		})) == "15", "a form pointing at a site isn't that site");

		// KeePassXC's group settings
		var pgHidden = new PwGroup(true, true, "Hidden", PwIcon.Folder);
		pd.RootGroup.AddGroup(pgHidden, true);
		pgHidden.CustomData.Set("BrowserHideEntries", "true");
		var pgSub = new PwGroup(true, true, "Below", PwIcon.Folder);
		pgHidden.AddGroup(pgSub, true);
		Add("Hidden GitHub", "https://github.com", pg: pgSub);
		var pgOther = new PwGroup(true, true, "Other browser's", PwIcon.Folder);
		pd.RootGroup.AddGroup(pgOther, true);
		pgOther.CustomData.Set("BrowserRestrictKey", "Other browser");
		Add("Restricted GitHub", "https://github.com", pg: pgOther);
		JsonObject rGroupsHidden = await ext.SendAsync("get-logins", getLogins());
		Check(rGroupsHidden["entries"]!.AsArray().All(e => e!["name"]!.GetValue<string>() is not ("Hidden GitHub" or "Restricted GitHub")),
			"entries hidden by their group, or kept for another browser, are left out");

		// A code only for an entry this browser was given
		PwEntry peCode = Add("Code only", "https://elsewhere.example.net");
		peCode.Strings.Set("otp", new ProtectedString(true, "otpauth://totp/x?secret=JBSWY3DPEHPK3PXP"));
		Check((await ext.SendAsync("get-totp", new JsonObject { ["uuid"] = peCode.Uuid.ToHexString() }))["totp"]!.GetValue<string>() == string.Empty,
			"no code for an entry the browser wasn't given");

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

		// Deleting without a recycle bin is for good, and says so
		PwEntry peGone = Add("To delete", "https://delete.example.net");
		pd.RecycleBinEnabled = false;
		JsonObject rDel = await ext.SendAsync("delete-entry", new JsonObject { ["uuid"] = peGone.Uuid.ToHexString() });
		Check(host.DeletePermanent == true && pd.RootGroup.FindEntry(peGone.Uuid, true) == null && pd.DeletedObjects.Any(o => o.Uuid.Equals(peGone.Uuid))
			&& !pd.RootGroup.Groups.Any(g => g.Name == "Recycle Bin" && g != pgBin), "deleted for good, and no bin made");
		pd.RecycleBinEnabled = true;

		// Disconnected in the settings: refused at once
		pd.CustomData.Remove("KPXC_BROWSER_Test browser");
		p.ForgetUnknown();
		Check(ErrorOf(await ext.SendAsync("get-logins", getLogins())) == "8", "a disconnected browser is refused straight away");
		p.Disconnected(new object());
		Check(ErrorOf(await ext.SendAsync("get-databasehash", new JsonObject())) == "none", "another connection closing leaves this one");
		p.Disconnected(null!);
		Check(ErrorOf(await ext.SendAsync("get-databasehash", new JsonObject())) == "3", "its own connection closing ends the session");
		Check(BrowserProtocol.Notice(false)["action"]!.GetValue<string>() == "database-locked", "lock notice");
	}

	private static Task BrowserUrlMatching()
	{
		Uri U(string s) => BrowserUrl.Parse(s)!;
		Check(BrowserUrl.Score("https://github.com", U("https://github.com/login")) == 80, "same site");
		Check(BrowserUrl.Score("github.com/login", U("https://github.com/login")) == 100, "same page");
		Check(BrowserUrl.Score("https://github.com/login", U("https://github.com/login?x=1")) == 90, "same page, other query");
		Check(BrowserUrl.Score("https://github.com/settings", U("https://github.com/settings/keys")) == 85, "a page below");
		Check(BrowserUrl.Score("https://github.com", U("https://gist.github.com")) == 60, "a subdomain");
		Check(BrowserUrl.Score("https://gist.github.com", U("https://github.com")) == 0, "not the parent domain");
		Check(BrowserUrl.Score("https://github.com", U("https://evilgithub.com")) == 0, "not a look-alike");
		Check(BrowserUrl.Score("https://github.com.evil.io", U("https://github.com")) == 0, "nor the other way");
		Check(BrowserUrl.Score("https://github.com:8443", U("https://github.com")) == 0, "a port has to match");
		Check(BrowserUrl.Score("https://github.com:8443", U("https://github.com:8443/x")) == 80, "the same port");
		Check(BrowserUrl.Score("https://login.example.com", U("https://example.com")) == 0, "a form's site alone is no match");
		Check(BrowserUrl.Score("https://github.com", U("http://github.com")) == 0, "an https login isn't for a plain http page");
		Check(BrowserUrl.Score("http://github.com", U("https://github.com")) == 80, "an http login fits the https page");
		Check(BrowserUrl.Score("https://github.com", U("https://github.com:8443")) == 0, "a page on its own port needs it in the entry");
		var peForm = new PwEntry(true, true);
		peForm.Strings.Set(PwDefs.UrlField, new ProtectedString(false, "https://example.com"));
		Check(BrowserUrl.FormStaysOnSite(peForm, "login.example.com") && BrowserUrl.FormStaysOnSite(peForm, "example.com") &&
			!BrowserUrl.FormStaysOnSite(peForm, "example.com.evil.io") && !BrowserUrl.FormStaysOnSite(peForm, "evil.io"), "where a form may send the login");
		Check(BrowserUrl.Score("intranet", U("https://intranet")) == 0, "no dot, no match");
		Check(BrowserUrl.Score("http://localhost:3000", U("http://localhost:3000/")) == 100, "localhost");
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

	/// <summary>What the Windows uninstaller does (Lockwren.exe
	/// --unregister-browsers), under a made-up registry key and folder, with a
	/// made-up KeePassXC registered first.</summary>
	private static Task BrowserUninstall()
	{
		WindowsOnly(); // The registry and the Windows uninstaller
		string strRoot = @"Software\Lockwren-Tests-" + Guid.NewGuid().ToString("N");
		string strDir = Path.Combine(g_strDir, "uninstall");
		string strFolder = Path.Combine(strDir, "Lockwren", "browser");
		string strChrome = strRoot + @"\Software\Google\Chrome\NativeMessagingHosts\" + BrowserRegistration.HostName;
		string strEdge = strRoot + @"\Software\Microsoft\Edge\NativeMessagingHosts\" + BrowserRegistration.HostName;
		string? Value(string strKey)
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(strKey);
			return k?.GetValue(null) as string;
		}

		string strSettings = AppSettings.FilePath;
		AppSettings.FilePath = Path.Combine(strDir, "settings.json");
		BrowserRegistration.KeyPrefix = strRoot + @"\";
		BrowserRegistration.FolderForTests = strFolder;
		try
		{
			Directory.CreateDirectory(strDir);
			string strKeePassXC = Path.Combine(strDir, "keepassxc.json");
			File.WriteAllText(strKeePassXC, "{\"name\": \"org.keepassxc.keepassxc_browser\", \"path\": \"C:\\\\KeePassXC\\\\keepassxc-proxy.exe\"}");
			using(Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(strChrome)) k.SetValue(null, strKeePassXC);

			AppSettings s = AppSettings.Load();
			Check(BrowserRegistration.Enable(s) == null, "Lockwren registers");
			s.Save();
			Check(Value(strChrome)?.StartsWith(strFolder) == true && Value(strEdge)?.StartsWith(strFolder) == true &&
				Directory.GetDirectories(strFolder, "proxy-*").Length == 1, "registered, with its copy of the proxy");

			BrowserRegistration.Unregister();
			Check(Value(strChrome) == strKeePassXC && File.Exists(strKeePassXC), "KeePassXC is put back as it was");
			using(Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(strEdge))
				Check(k == null, "Lockwren's own registrations are removed");
			Check(!Directory.Exists(Path.Combine(strDir, "Lockwren")), "its proxy and folders are deleted");

			BrowserRegistration.Unregister();
			Check(Value(strChrome) == strKeePassXC, "running it again leaves KeePassXC alone");
		}
		finally
		{
			AppSettings.FilePath = strSettings;
			BrowserRegistration.KeyPrefix = string.Empty;
			BrowserRegistration.FolderForTests = null;
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(strRoot, false);
		}
		return Task.CompletedTask;
	}

	/// <summary>The Microsoft Store's build, under a made-up registry key and
	/// in a made-up folder. It reads and writes the browsers' keys through
	/// reg.exe, as it has to from its package, keeps a made-up KeePassXC's
	/// registration and puts it back. The folder's name has a space and
	/// letters the system's code page doesn't have, which have to survive
	/// the way to reg.exe and back.</summary>
	private static Task StoreBrowsers()
	{
		WindowsOnly(); // The Store, and the registry
		string strRoot = @"Software\Lockwren-Tests-" + Guid.NewGuid().ToString("N");
		string strDir = Path.Combine(g_strDir, "store Jörg Ελένη 名前");
		string strFolder = Path.Combine(strDir, "Lockwren", "browser");
		string[] vKeys = new[] { @"Google\Chrome", @"Microsoft\Edge", "Chromium", "Mozilla" }
			.Select(str => strRoot + @"\Software\" + str + @"\NativeMessagingHosts\" + BrowserRegistration.HostName).ToArray();
		string? Value(string strKey)
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(strKey);
			return k?.GetValue(null) as string;
		}
		// What the manifest a key names tells the browser to start
		string? Starts(string strKey) => Value(strKey) is string strFile && File.Exists(strFile)
			? (JsonNode.Parse(File.ReadAllText(strFile)) as JsonObject)?["path"]?.GetValue<string>() : null;
		string[] Exported() => Directory.GetFileSystemEntries(Path.GetTempPath(), "lockwren-key-*");

		// A key as reg.exe writes it to a file
		const string strHead = "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\Software\\A]\r\n";
		const string strBelow = "\r\n[HKEY_CURRENT_USER\\Software\\A\\Below]\r\n@=\"below\"\r\n\r\n";
		string? strRead;
		Check(BrowserRegistration.ReadExported(strHead + "@=\"C:\\\\Users\\\\a \\\"b\\\"\\\\m.json\"\r\n\"Other\"=\"x\"\r\n" + strBelow, @"software\a", out strRead) &&
			strRead == "C:\\Users\\a \"b\"\\m.json", "a key's value isn't read from reg.exe's file as it was written");
		Check(BrowserRegistration.ReadExported(strHead + "\"Other\"=\"x\"\r\n" + strBelow, @"Software\A", out strRead) && strRead == null,
			"a key with no value took the value of the key below it");
		Check(BrowserRegistration.ReadExported(strHead + "@=hex(2):43,00,3a,00,00,00\r\n\r\n", @"Software\A", out strRead) && strRead == null,
			"a value that isn't plain text was read as one");
		// reg.exe can say all went well and leave an empty file, or another key's
		Check(!BrowserRegistration.ReadExported(string.Empty, @"Software\A", out _) && !BrowserRegistration.ReadExported(strHead + "@=\"x\"\r\n", @"Software\A", out _) &&
			!BrowserRegistration.ReadExported(strHead + "@=\"x\"\r\n\r\n", @"Software\B", out strRead) && strRead == null,
			"a file that is empty, cut short or another key's was taken for the key's");

		BrowserRegistration.KeyPrefix = strRoot + @"\";
		BrowserRegistration.FolderForTests = strFolder;
		BrowserRegistration.StoreBuild = true;
		try
		{
			// KeePassXC is registered with Chrome
			Directory.CreateDirectory(strDir);
			string strKeePassXC = Path.Combine(strDir, "keepassxc.json");
			File.WriteAllText(strKeePassXC, "{\"name\": \"org.keepassxc.keepassxc_browser\", \"path\": \"C:\\\\KeePassXC\\\\keepassxc-proxy.exe\"}");
			using(Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(vKeys[0])) k.SetValue(null, strKeePassXC);

			var s = new AppSettings();
			Check(BrowserRegistration.OtherAppRegistered(), "the Store build doesn't see KeePassXC's registration");
			Check(BrowserRegistration.Enable(s) == null, "the Store build doesn't register");
			string strProxy = BrowserRegistration.ProxyPath;
			Check(strProxy.StartsWith(strFolder) && File.Exists(strProxy), "the Store build has no copy of the proxy in its folder");
			foreach(string strKey in vKeys)
				Check(Value(strKey)?.StartsWith(strFolder) == true && Starts(strKey) == strProxy, "a browser's key doesn't name a manifest that starts the copy of the proxy");
			Check(s.BrowserReplaced.Count == 1 && s.BrowserReplaced["chrome"] == strKeePassXC, "KeePassXC's registration isn't kept for later");
			Check(!BrowserRegistration.OtherAppRegistered(), "Lockwren's own registration is taken for another app's");

			// Again, as at each start
			Check(BrowserRegistration.Enable(s) == null && vKeys.All(strKey => Starts(strKey) == strProxy) && s.BrowserReplaced.Count == 1,
				"registering again changes what's registered");

			// reg.exe puts a key in a file in TEMP first, under a name it takes
			// from the clock, so reg.exes that start together get each other's
			// file. Each of Lockwren's has a TEMP of its own: what it reads
			// stays right while others are at it
			string?[] vRight = vKeys.Select(Value).ToArray();
			string strOthers = Path.Combine(strDir, "others");
			Directory.CreateDirectory(strOthers);
			using(var cts = new CancellationTokenSource())
			{
				Task tOthers = Task.Run(() =>
				{
					while(!cts.IsCancellationRequested)
					{
						var l = new List<System.Diagnostics.Process>();
						for(int i = 0; i < 8; ++i)
						{
							var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"))
								{ UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
							foreach(string str in new[] { "export", @"HKCU\" + vKeys[i % 4], Path.Combine(strOthers, i + ".reg"), "/y" }) psi.ArgumentList.Add(str);
							l.Add(System.Diagnostics.Process.Start(psi)!);
						}
						foreach(System.Diagnostics.Process p in l) { p.WaitForExit(); p.Dispose(); }
					}
				});
				try
				{
					for(int n = 0; n < 30; ++n)
						Check(BrowserRegistration.KeyValues(vKeys).SequenceEqual(vRight), "with other reg.exes running, a key is read wrong");
				}
				finally { cts.Cancel(); tOthers.Wait(); }
			}

			BrowserRegistration.Disable(s);
			Check(Value(vKeys[0]) == strKeePassXC && File.Exists(strKeePassXC), "KeePassXC isn't put back as it was");
			foreach(string strKey in vKeys.Skip(1))
			{
				using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(strKey);
				Check(k == null, "Lockwren's own registrations aren't removed");
			}
			Check(!Directory.Exists(Path.Combine(strDir, "Lockwren")) && s.BrowserReplaced.Count == 0, "its proxy and folders aren't deleted");

			// The installer's build registered first: that's Lockwren too,
			// not another app to keep and put back
			string strInstaller = Path.Combine(strDir, "installer", "browser");
			BrowserRegistration.StoreBuild = false;
			BrowserRegistration.FolderForTests = strInstaller;
			Check(BrowserRegistration.Enable(s) == null && Value(vKeys[1])?.StartsWith(strInstaller) == true, "the installer build doesn't register");
			BrowserRegistration.StoreBuild = true;
			BrowserRegistration.FolderForTests = strFolder;
			Check(!BrowserRegistration.OtherAppRegistered() && BrowserRegistration.Enable(s) == null && vKeys.All(strKey => Value(strKey)?.StartsWith(strFolder) == true),
				"the Store build doesn't register over the installer build");
			Check(s.BrowserReplaced.Count == 1 && s.BrowserReplaced["chrome"] == strKeePassXC, "the installer build's registration is kept as another app's");
			BrowserRegistration.Disable(s);
			Check(Value(vKeys[0]) == strKeePassXC && vKeys.Skip(1).All(strKey => Value(strKey) == null), "switching off doesn't leave the browsers as they were before Lockwren");

			Check(Exported().Length == 0, "files that reg.exe wrote are left behind");
		}
		finally
		{
			BrowserRegistration.StoreBuild = false;
			BrowserRegistration.KeyPrefix = string.Empty;
			BrowserRegistration.FolderForTests = null;
			Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(strRoot, false);
		}
		return Task.CompletedTask;
	}

	/// <summary>A made-up home with Firefox as a Snap (only ~/snap/firefox,
	/// no ~/.mozilla) and Firefox and Brave as Flatpaks, KeePassXC already
	/// registered in Brave's.</summary>
	private static Task BrowserSandboxed()
	{
		if(!OperatingSystem.IsLinux()) throw new SkipException("Linux only");
		string strHome = Path.Combine(g_strDir, "sandboxed-home");
		string strFolder = Path.Combine(strHome, ".local", "share", "Lockwren", "browser");
		string strSettings = AppSettings.FilePath;
		AppSettings.FilePath = Path.Combine(strHome, "settings.json");
		BrowserRegistration.HomeForTests = strHome;
		BrowserRegistration.FolderForTests = strFolder;
		try
		{
			Directory.CreateDirectory(Path.Combine(strHome, "snap", "firefox", "common"));
			string strFirefoxApp = Path.Combine(strHome, ".var", "app", "org.mozilla.firefox");
			string strBraveApp = Path.Combine(strHome, ".var", "app", "com.brave.Browser");
			Directory.CreateDirectory(strFirefoxApp);
			string strBraveDir = Path.Combine(strBraveApp, "config", "BraveSoftware", "Brave-Browser", "NativeMessagingHosts");
			Directory.CreateDirectory(strBraveDir);
			string strBrave = Path.Combine(strBraveDir, BrowserRegistration.HostName + ".json");
			const string KeePassXC = "{\"name\": \"org.keepassxc.keepassxc_browser\", \"path\": \"/usr/bin/keepassxc-proxy\"}";
			File.WriteAllText(strBrave, KeePassXC);

			AppSettings s = AppSettings.Load();
			Check(BrowserRegistration.OtherAppRegistered(), "KeePassXC in a Flatpak browser not noticed");
			Check(BrowserRegistration.Enable(s) == null, "Lockwren registers");
			string? PathIn(string f) => File.Exists(f) ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))?["path"]?.GetValue<string>() : null;

			// The Snap's portal reads ~/.mozilla
			string strSnap = Path.Combine(strHome, ".mozilla", "native-messaging-hosts", BrowserRegistration.HostName + ".json");
			Check(PathIn(strSnap) == BrowserRegistration.ProxyPath, "not registered for Firefox as a Snap");
			Check(!Directory.Exists(Path.Combine(strHome, ".config", "chromium")), "registered for a browser that isn't there");

			// Each Flatpak: a manifest in its own folder, starting a script there
			// that starts the proxy outside the sandbox
			string strScript = Path.Combine(strFirefoxApp, "data", "lockwren", "lockwren-proxy.sh");
			Check(PathIn(Path.Combine(strFirefoxApp, ".mozilla", "native-messaging-hosts", BrowserRegistration.HostName + ".json")) == strScript,
				"Firefox as a Flatpak not registered");
			string strText = File.ReadAllText(strScript);
			Check(strText.StartsWith("#!/bin/sh") && strText.Contains("exec flatpak-spawn --host '" + BrowserRegistration.ProxyPath + "' \"$@\""),
				"the script: " + strText);
			Check((File.GetUnixFileMode(strScript) & UnixFileMode.UserExecute) != 0, "the script can't be run");
			Check(PathIn(strBrave)?.EndsWith("lockwren-proxy.sh") == true && File.ReadAllText(strBrave + ".before-lockwren") == KeePassXC,
				"Brave as a Flatpak not registered, or KeePassXC not kept");

			BrowserRegistration.Disable(s);
			Check(!File.Exists(strSnap) && !File.Exists(strScript), "Lockwren's files left behind");
			Check(File.ReadAllText(strBrave) == KeePassXC && !File.Exists(strBrave + ".before-lockwren"), "KeePassXC not put back");
		}
		finally
		{
			AppSettings.FilePath = strSettings;
			BrowserRegistration.HomeForTests = null;
			BrowserRegistration.FolderForTests = null;
		}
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
		Check(host.PasskeyExists == 1, "and the user is told before the site is");
		Check(host.PasskeyHost == "login.example.com", "the question names the page that asked");

		// Shared domains, and origins that aren't plain origins
		Check(PublicSuffix.Loaded && PublicSuffix.IsPublicSuffix("co.uk") && PublicSuffix.IsPublicSuffix("github.io") && PublicSuffix.IsPublicSuffix("com") &&
			!PublicSuffix.IsPublicSuffix("example.co.uk") && PublicSuffix.IsPublicSuffix("anything.ck") && !PublicSuffix.IsPublicSuffix("www.ck"),
			"the public suffix list, with its wildcards and exceptions");
		Check(Code(await Call("passkeys-register", Create("https://alice.github.io", "github.io"))) == 28, "no passkey for a shared domain");
		Check(Code(await Call("passkeys-get", Get("https://bob.github.io", "github.io"))) == 28, "nor signing in with one");
		Check(Code(await Call("passkeys-get", Get("https://co.uk", "co.uk"))) == 27, "a page on a shared domain itself is refused");
		Check(Code(await Call("passkeys-get", Get("https://example.com/login"))) == 26 && Code(await Call("passkeys-get", Get("https://u@example.com"))) == 26,
			"an origin is scheme, host and port only");
		Check(Code(await Call("passkeys-get", Get("https://EXAMPLE.com"))) == 0, "letter case in an origin is fine");
		Check(BrowserUrl.Score("https://github.io", BrowserUrl.Parse("https://alice.github.io")!) == 0, "a login saved for a shared domain fits no site");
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

		// Another account on the same site is a new passkey, and names are cleaned
		string strOtherUser = WebAuthn.B64Url(Encoding.UTF8.GetBytes("user-5678"));
		JsonObject cOther = Create();
		cOther["publicKey"]!["user"] = new JsonObject { ["id"] = strOtherUser, ["name"] = "bob{REF:P@I:x}\n" + new string('x', 100) };
		int nSame = -1;
		host.PasskeyAnswer = ex => { nSame = ex.Count; return (true, ex.Count > 0 ? ex[0].Entry : null); };
		Check(Code(await Call("passkeys-register", cOther)) == 0 && nSame == 0 && pd.RootGroup.GetEntries(true).Count(Passkey.HasPasskey) == 2,
			"another account's passkey isn't offered as a replacement");
		PwEntry peBob = pd.RootGroup.GetEntries(true).First(e => Passkey.FromEntry(e)?.UserHandle == strOtherUser);
		string strBob = peBob.Strings.ReadSafe(Passkey.UserNameField);
		Check(!strBob.Contains('{') && !strBob.Contains('\n') && strBob.Length == 64, "a site's names are stored without references or line breaks");

		// A KeePassXC passkey Lockwren can't sign with (Ed25519) isn't offered
		byte[] pbEd = Convert.FromHexString("302e020100300506032b657004220420").Concat(RandomNumberGenerator.GetBytes(32)).ToArray();
		var peEd = new PwEntry(true, true);
		string strEdId = WebAuthn.B64Url(RandomNumberGenerator.GetBytes(32));
		Passkey.Store(peEd, "example.com", "ed", strEdId, WebAuthn.B64Url(new byte[] { 9 }),
			$"-----BEGIN PRIVATE KEY-----\n{Convert.ToBase64String(pbEd)}\n-----END PRIVATE KEY-----");
		pd.RootGroup.AddEntry(peEd, true);
		Check(!WebAuthn.CanSign(peEd) && WebAuthn.CanSign(pe), "which keys can sign");
		Check(Code(await Call("passkeys-get", Get(allow: new JsonArray(new JsonObject { ["id"] = strEdId, ["type"] = "public-key" })))) == 15,
			"an Ed25519 passkey isn't offered");

		Check(!new[] { Passkey.PrivateKeyField, Passkey.CredentialIdField, "KPXC_PASSKEY_USERNAME" }.Any(f => !Passkey.IsPasskeyField(f)), "passkey fields recognised");

		var cbor = new Cbor().Map(2).Int(-1).Int(24).Int(-25).Bytes(new byte[300]).ToArray();
		Check(cbor.AsSpan(0, 5).SequenceEqual(new byte[] { 0xA2, 0x20, 0x18, 0x18, 0x38 }) && cbor[5] == 0x18 && cbor[6] == 0x59 && cbor[7] == 0x01 && cbor[8] == 0x2C,
			"CBOR lengths and negative numbers");
	}

	/// <summary>A pipe of the tests' own. Short: on macOS it's a socket in a
	/// long temp folder, and a socket's path can be 104 bytes at most.</summary>
	private static string TestPipe()
	{
		// And a user's own pipe stays short on a Mac with a long user name
		string strLong = Lockwren.BrowserProxy.BrowserPipe.ShortUserName("firstname.middlename.lastname.long");
		Check(strLong.Length == 20 && strLong != Lockwren.BrowserProxy.BrowserPipe.ShortUserName("firstname.middlename.lastname.lonG") &&
			Lockwren.BrowserProxy.BrowserPipe.ShortUserName("pat") == "pat", "pipe name for a long user name");
		return "lockwren-test-" + Guid.NewGuid().ToString("N")[..12];
	}

	/// <summary>The proxy that the build put next to the tests.</summary>
	private static string ProxyPath =>
		Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "lockwren-proxy.exe" : "lockwren-proxy");

	/// <summary>Why a proxy didn't answer, for the failure message.</summary>
	private static async Task<string> ProxyState(Process p, Task<string> errors)
	{
		if(!p.WaitForExit(2000)) return " (the proxy is still running)";
		string strErr = await Task.WhenAny(errors, Task.Delay(2000)) == errors ? errors.Result.Trim() : string.Empty;
		return $" (the proxy exited with code 0x{p.ExitCode:X8}{(strErr.Length > 0 ? ": " + strErr : string.Empty)})";
	}

	/// <summary>A proxy the browser starts before Lockwren finds it later, and
	/// ends when Lockwren closes, so the extension starts over with the next
	/// Lockwren rather than keep keys it no longer knows.</summary>
	private static async Task BrowserProxyLifetime()
	{
		string strProxy = ProxyPath;
		Environment.SetEnvironmentVariable("LOCKWREN_BROWSER_PIPE", TestPipe());
		var psi = new ProcessStartInfo(strProxy, "chrome-extension://pdffhmdngciaglkoonimfcmckehcpafo/")
		{
			RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
		};
		using Process proxy = Process.Start(psi)!;
		Task<string> proxyErrors = proxy.StandardError.ReadToEndAsync();
		BrowserServer? server = null;
		try
		{
			Stream toProxy = proxy.StandardInput.BaseStream, fromProxy = proxy.StandardOutput.BaseStream;
			async Task Hello() => await BrowserPipe.WriteAsync(toProxy, Encoding.UTF8.GetBytes(new JsonObject
			{
				["action"] = "change-public-keys", ["publicKey"] = Convert.ToBase64String(X25519DiffieHellman.GenerateKey().ExportPublicKey()),
				["nonce"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)), ["clientID"] = "lifetime-test"
			}.ToJsonString()));

			// Lockwren isn't running: the message is dropped, the proxy waits
			await Hello();
			var read = BrowserPipe.ReadAsync(fromProxy);
			Check(await Task.WhenAny(read, Task.Delay(1500)) != read, "no answer while Lockwren isn't running");
			Check(!proxy.HasExited, "the proxy waits for Lockwren");

			var host = new FakeBrowserHost { Database = new PwDatabase() };
			host.Database.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "lifetime.kdbx")), Key(Master));
			server = new BrowserServer(new BrowserProtocol(host));
			Check(server.Start() == null, "Lockwren starts later");
			await Hello();
			if(await Task.WhenAny(read, Task.Delay(10000)) != read || read.Result == null)
				throw new TestException("no reply once Lockwren started" + await ProxyState(proxy, proxyErrors));
			Check(JsonNode.Parse(read.Result)!["action"]!.GetValue<string>() == "change-public-keys", "the later Lockwren answered");

			// Lockwren closes: the proxy ends, so the browser knows to start over
			server.Dispose();
			server = null;
			Check(proxy.WaitForExit(5000), "the proxy ends when Lockwren closes");
		}
		finally
		{
			server?.Dispose();
			if(!proxy.HasExited) proxy.Kill();
			Environment.SetEnvironmentVariable("LOCKWREN_BROWSER_PIPE", null);
		}
	}

	/// <summary>The real proxy between a pretend browser and Lockwren's pipe.</summary>
	private static async Task BrowserThroughProxy()
	{
		string strProxy = ProxyPath;
		Check(File.Exists(strProxy), "proxy built next to the app");
		Environment.SetEnvironmentVariable("LOCKWREN_BROWSER_PIPE", TestPipe());
		var host = new FakeBrowserHost { Database = new PwDatabase() };
		host.Database.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "proxy.kdbx")), Key(Master));
		using var server = new BrowserServer(new BrowserProtocol(host));
		Check(server.Start() == null, "server starts");
		using(var second = new BrowserServer(new BrowserProtocol(host)))
			Check(second.Start() != null, "a second Lockwren can't listen too");

		var psi = new ProcessStartInfo(strProxy, "chrome-extension://pdffhmdngciaglkoonimfcmckehcpafo/")
		{
			RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
		};
		using Process proxy = Process.Start(psi)!;
		Task<string> proxyErrors = proxy.StandardError.ReadToEndAsync();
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
			if(!(await Task.WhenAny(read, Task.Delay(10000)) == read && read.Result != null))
				throw new TestException("no reply through the proxy" + await ProxyState(proxy, proxyErrors));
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

	/// <summary>The whole path a browser takes: the real proxy process, the
	/// real pipe and server, and the window's own questions, answered here by
	/// pressing their buttons.</summary>
	private static async Task BrowserRealWindow()
	{
		string strProxy = ProxyPath;
		string strPath = Path.Combine(g_strDir, "realbrowser.kdbx");
		var pdNew = new PwDatabase();
		pdNew.New(IOConnectionInfo.FromPath(strPath), Key(Master));
		foreach((string strTitle, string strUrl, string strUser) in new[] { ("GitHub", "https://github.com", "alice"), ("Evil", "https://evil.example", "mallory") })
		{
			PwEntry pe = NewEntry(strTitle);
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(false, strUser));
			pdNew.RootGroup.AddEntry(pe, true);
		}
		pdNew.Save(null);
		pdNew.Close();

		Environment.SetEnvironmentVariable("LOCKWREN_BROWSER_PIPE", TestPipe());
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPath);
		Process? proxy = null;
		try
		{
			Check(Call(w, "StartBrowserServer") == null, "the window's server starts");
			proxy = Process.Start(new ProcessStartInfo(strProxy, "chrome-extension://pdffhmdngciaglkoonimfcmckehcpafo/")
			{
				RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
			})!;
			Task<string> proxyErrors = proxy.StandardError.ReadToEndAsync();
			Stream toProxy = proxy.StandardInput.BaseStream, fromProxy = proxy.StandardOutput.BaseStream;
			var notices = new List<string>();
			var gate = new SemaphoreSlim(1, 1);
			async Task<JsonObject?> Send(JsonObject req)
			{
				await gate.WaitAsync();
				try
				{
					await BrowserPipe.WriteAsync(toProxy, Encoding.UTF8.GetBytes(req.ToJsonString()));
					while(true)
					{
						var read = BrowserPipe.ReadAsync(fromProxy);
						if(await Task.WhenAny(read, Task.Delay(30000)) != read || read.Result == null) throw new TestException("no reply through the proxy" + await ProxyState(proxy!, proxyErrors));
						var r = (JsonObject)JsonNode.Parse(read.Result)!;
						string strAction = r["action"]?.GetValue<string>() ?? string.Empty;
						if(strAction is "database-locked" or "database-unlocked" && !r.ContainsKey("nonce")) { notices.Add(strAction); continue; }
						return r;
					}
				}
				finally { gate.Release(); }
			}

			string TextOf(Window d) => string.Join(" | ", d.GetVisualDescendants().Select(v => v switch
			{
				TextBlock t => t.Text, ContentControl { Content: string s } => s, _ => null
			}).Where(s => !string.IsNullOrEmpty(s)));
			Button ButtonOf(Window d, string strText) => d.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == strText)
				?? throw new TestException($"no {strText} button in: {TextOf(d)}");
			async Task<Window?> Asked(Task t)
			{
				for(int i = 0; i < 200 && !t.IsCompleted; ++i)
				{
					if(w.OwnedWindows.Count > 0) return w.OwnedWindows[0];
					await Task.Delay(50);
				}
				return null;
			}
			async Task Press(Window d, string strText)
			{
				Button b = ButtonOf(d, strText);
				await Task.Delay(Dialogs.InputGrace + TimeSpan.FromMilliseconds(150));
				b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
				for(int i = 0; i < 40 && d.IsVisible; ++i) await Task.Delay(50);
				Check(!d.IsVisible, $"{strText} didn't close the question");
			}

			var ext = new FakeExtension(Send);
			await ext.ChangeKeysAsync();

			// Connecting: the real question, named by the user
			var tAssoc = ext.SendAsync("associate", new JsonObject { ["key"] = ext.PublicKey, ["idKey"] = ext.IdKey });
			Window? d = await Asked(tAssoc);
			Check(d != null && d.Title == "Connect a browser?", "asked before connecting");
			d!.GetVisualDescendants().OfType<TextBox>().First().Text = "E2E browser";
			await Press(d, "Connect");
			Check((await tAssoc)["id"]?.GetValue<string>() == "E2E browser", "connected through the proxy");

			JsonObject Logins(string strUrl, string? strSubmit = null)
			{
				var o = new JsonObject { ["url"] = strUrl, ["keys"] = ext.Keys("E2E browser") };
				if(strSubmit != null) o["submitUrl"] = strSubmit;
				return o;
			}
			int Count(JsonObject r) => r["count"]?.GetValue<int>() ?? 0;

			// The access question: only the site's own login, no default, nothing remembered unless asked
			var tLogins = ext.SendAsync("get-logins", Logins("https://github.com/login"));
			d = await Asked(tLogins);
			Check(d != null, "asked before giving a login");
			string strText = TextOf(d!);
			Check(strText.Contains("GitHub") && !strText.Contains("Evil"), "only GitHub's login offered: " + strText);
			Check(!ButtonOf(d!, "Allow").IsDefault && !ButtonOf(d!, "Deny").IsDefault, "Enter doesn't answer the access question");
			CheckBox cbRemember = d!.GetVisualDescendants().OfType<CheckBox>().First(c => (c.Content as string)?.StartsWith("Remember") == true);
			Check(cbRemember.IsChecked == false, "Remember starts unticked");
			await Press(d, "Allow");
			JsonObject rLogins = await tLogins;
			Check(Count(rLogins) == 1 && rLogins["entries"]![0]!["password"]!.GetValue<string>() == Secret, "the login reaches the browser");

			// Not remembered, so asked again; closing the question gives nothing and stores nothing
			tLogins = ext.SendAsync("get-logins", Logins("https://github.com/login"));
			d = await Asked(tLogins);
			Check(d != null, "asked again when not remembered");
			await Task.Delay(Dialogs.InputGrace);
			d!.Close();
			Check(Count(await tLogins) == 0, "closing the question gives nothing");
			tLogins = ext.SendAsync("get-logins", Logins("https://github.com/login"));
			d = await Asked(tLogins);
			Check(d != null, "closing wasn't stored as a refusal");
			d!.GetVisualDescendants().OfType<CheckBox>().First(c => (c.Content as string)?.StartsWith("Remember") == true).IsChecked = true;
			await Press(d, "Allow");
			Check(Count(await tLogins) == 1, "allowed and remembered");
			tLogins = ext.SendAsync("get-logins", Logins("https://github.com/login"));
			Check(await Asked(tLogins) == null && Count(await tLogins) == 1, "a remembered answer isn't asked again");

			// http isn't given an https login
			tLogins = ext.SendAsync("get-logins", Logins("http://github.com/login"));
			d = await Asked(tLogins);
			if(d != null) { Check(!TextOf(d).Contains("GitHub"), "http page offered the https login"); await Press(d, "Deny"); }
			Check(Count(await tLogins) == 0, "an http page doesn't get an https login");

			// A page naming another site as its form's target doesn't get that site's login
			tLogins = ext.SendAsync("get-logins", Logins("https://evil.example/", "https://github.com/login"));
			d = await Asked(tLogins);
			if(d != null) { Check(!TextOf(d).Contains("GitHub"), "the form's target was offered"); await Press(d, "Deny"); }
			JsonObject rEvil = await tLogins;
			Check(Count(rEvil) == 0 || !rEvil["entries"]!.AsArray().Any(e => e!["name"]!.GetValue<string>() == "GitHub"),
				"a form posting to GitHub doesn't get GitHub's login");

			// Saving a new login
			JsonObject rSave = await ext.SendAsync("set-login", new JsonObject
			{
				["url"] = "https://new.example.org/signup", ["login"] = "carol", ["password"] = "pw1", ["keys"] = ext.Keys("E2E browser")
			});
			Check(rSave["error"]?.GetValue<string>() == "success" &&
				vm.Database.RootGroup.GetEntries(true).Any(pe => pe.Strings.ReadSafe(PwDefs.UserNameField) == "carol"), "a new login is saved");

			// Passkeys: created and used through the real questions
			string strChallenge = WebAuthn.B64Url(RandomNumberGenerator.GetBytes(32));
			JsonObject Create(string strOrigin, string strRp) => new()
			{
				["origin"] = strOrigin, ["keys"] = ext.Keys("E2E browser"),
				["publicKey"] = new JsonObject
				{
					["challenge"] = strChallenge, ["rp"] = new JsonObject { ["id"] = strRp, ["name"] = "Example" },
					["user"] = new JsonObject { ["id"] = WebAuthn.B64Url(Encoding.UTF8.GetBytes("user-1")), ["name"] = "alice@example.com", ["displayName"] = "Alice" },
					["pubKeyCredParams"] = new JsonArray(new JsonObject { ["type"] = "public-key", ["alg"] = -7 }),
					["excludeCredentials"] = new JsonArray(),
					["authenticatorSelection"] = new JsonObject { ["residentKey"] = "required", ["userVerification"] = "preferred" }
				}
			};
			var tReg = ext.SendAsync("passkeys-register", Create("https://login.example.com", "example.com"));
			d = await Asked(tReg);
			Check(d != null && d.Title == "Save a passkey?" && TextOf(d).Contains("example.com (asked by login.example.com)"), "asked before saving a passkey");
			Check(!ButtonOf(d!, "Save passkey").IsDefault, "Enter doesn't save a passkey");
			await Press(d!, "Save passkey");
			JsonObject rReg = (await tReg)["response"]!.AsObject();
			Check(rReg["type"]?.GetValue<string>() == "public-key", "passkey created: " + rReg.ToJsonString());

			var tGet = ext.SendAsync("passkeys-get", new JsonObject
			{
				["origin"] = "https://example.com", ["keys"] = ext.Keys("E2E browser"),
				["publicKey"] = new JsonObject { ["challenge"] = strChallenge, ["rpId"] = "example.com", ["allowCredentials"] = new JsonArray(), ["userVerification"] = "preferred" }
			});
			d = await Asked(tGet);
			Check(d != null, "asked before signing in with a passkey");
			await Press(d!, "Sign in");
			JsonObject rGet = (await tGet)["response"]!.AsObject();
			Check(rGet["response"]?["signature"] != null, "signed in with the passkey: " + rGet.ToJsonString());

			var tSuffix = ext.SendAsync("passkeys-register", Create("https://someone.github.io", "github.io"));
			Check(await Asked(tSuffix) == null, "not asked about a public suffix");
			Check((await tSuffix)["response"]?["errorCode"] != null, "a passkey for a public suffix is refused");

			// Locking from the browser locks the window and tells the browser
			// Locked is the lock screen showing. With nothing to save, the database
			// is also closed behind it, possibly before the reply gets here.
			JsonObject rLock = await ext.SendAsync("lock-database", new JsonObject());
			for(int i = 0; i < 200 && Host(w) is not UnlockView; ++i) await Task.Delay(50);
			Check(Host(w) is UnlockView, $"the browser's lock request locked the window: {rLock.ToJsonString()}, busy {Field(w, "m_nBusy")}");
			for(int i = 0; i < 40 && !notices.Contains("database-locked"); ++i)
			{
				var tPing = ext.SendAsync("get-databasehash", new JsonObject());
				await tPing;
				await Task.Delay(50);
			}
			Check(notices.Contains("database-locked"), "the browser is told it locked");
			tLogins = ext.SendAsync("get-logins", Logins("https://github.com/login"));
			Check(await Asked(tLogins) == null && Count(await tLogins) == 0, "nothing given while locked");
		}
		finally
		{
			if(proxy != null && !proxy.HasExited) proxy.Kill();
			proxy?.Dispose();
			Environment.SetEnvironmentVariable("LOCKWREN_BROWSER_PIPE", null);
			foreach(Window o in w.OwnedWindows.ToList()) o.Close();
			(Field(w, "m_browserServer") as IDisposable)?.Dispose();
			await CloseWindow(w);
		}
	}
	/// <summary>Step 5: two databases open, each with its own connection to
	/// the extension, stored in it as KeePassXC stores it. Logins come from
	/// every database the browser is connected to, marked with their database;
	/// a new login goes where the user says; changes go to the right one.</summary>
	private static async Task BrowserSeveralDatabases()
	{
		PwDatabase NewDb(string strFile, string strName)
		{
			var pd = new PwDatabase();
			pd.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, strFile)), Key(Master));
			pd.Name = strName;
			var pgBin = new PwGroup(true, true, "Recycle Bin", PwIcon.TrashBin);
			pd.RootGroup.AddGroup(pgBin, true);
			pd.RecycleBinUuid = pgBin.Uuid; pd.RecycleBinEnabled = true;
			return pd;
		}
		PwEntry Add(PwDatabase pd, string strTitle, string strUrl)
		{
			PwEntry pe = NewEntry(strTitle);
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
			pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(false, "alice"));
			pd.RootGroup.AddEntry(pe, true);
			return pe;
		}
		PwDatabase pdMine = NewDb("browser-mine.kdbx", "Personal"), pdTeam = NewDb("browser-team.kdbx", "Team – Acme");
		PwEntry peMine = Add(pdMine, "GitHub", "https://github.com");
		PwEntry peTeam = Add(pdTeam, "GitHub (shared)", "https://github.com");
		var pgTeamWork = new PwGroup(true, true, "Work", PwIcon.Folder);
		pdTeam.RootGroup.AddGroup(pgTeamWork, true);

		// Personal selected and connected; the team's open beside it, not connected
		var host = new FakeBrowserHost { Database = pdMine, Others = { pdTeam } };
		var p = new BrowserProtocol(host);
		var ext = new FakeExtension(p);
		await ext.ChangeKeysAsync();
		await ext.SendAsync("associate", new JsonObject { ["key"] = ext.PublicKey, ["idKey"] = ext.IdKey });
		Check(pdMine.CustomData.Exists("KPXC_BROWSER_Test browser") && !pdTeam.CustomData.Exists("KPXC_BROWSER_Test browser") &&
			host.ChangedIn.SequenceEqual(new[] { pdMine }), "connected to the selected database only");
		JsonObject GetLogins() => new() { ["url"] = "https://github.com/", ["keys"] = ext.Keys("Test browser") };
		JsonObject r = await ext.SendAsync("get-logins", GetLogins());
		Check(r["count"]!.GetValue<int>() == 1 && r["entries"]![0]!["name"]!.GetValue<string>() == "GitHub", "a database not connected isn't searched");

		// The team's selected: the extension sees its hash, and connects it too
		string Hash(PwDatabase pd) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pd.RootGroup.Uuid.ToHexString().ToLowerInvariant())));
		host.Database = pdTeam;
		host.Others = new() { pdMine };
		Check((await ext.SendAsync("get-databasehash", new JsonObject()))["hash"]!.GetValue<string>() == Hash(pdTeam), "the selected database's hash");
		await ext.SendAsync("associate", new JsonObject { ["key"] = ext.PublicKey, ["idKey"] = ext.IdKey });
		Check(pdTeam.CustomData.Get("KPXC_BROWSER_Test browser") == ext.IdKey, "stored in the team's database");

		// Both searched; matches marked with their database
		host.Asked = 0;
		r = await ext.SendAsync("get-logins", GetLogins());
		var names = r["entries"]!.AsArray().Select(e => e!["name"]!.GetValue<string>()).ToHashSet();
		Check(r["count"]!.GetValue<int>() == 2 && names.SetEquals(new[] { "GitHub (shared) (Team – Acme)", "GitHub (Personal)" }) && host.Asked == 1,
			"both, marked: " + string.Join(", ", names));
		Check(host.ChangedIn.Contains(pdTeam) && BrowserEntryConfig.Load(peTeam).IsAllowed("github.com"), "the answer kept in each entry's own database");

		// One-time code and update for the team's entry
		Check((await ext.SendAsync("get-totp", new JsonObject { ["uuid"] = peTeam.Uuid.ToHexString() })).ContainsKey("totp"), "totp across");
		host.ChangedIn.Clear();
		await ext.SendAsync("set-login", new JsonObject { ["url"] = "https://github.com", ["login"] = "alice", ["password"] = "new-shared-pw",
			["uuid"] = peTeam.Uuid.ToHexString() });
		Check(peTeam.Strings.ReadSafe(PwDefs.PasswordField) == "new-shared-pw" && peTeam.History.UCount == 1 &&
			host.ChangedIn.SequenceEqual(new[] { pdTeam }) && host.ChooseAsked.Count == 0, "updated in its own database, not asked where");

		// A new login: asked where; refused saves nothing
		int nMine = (int)pdMine.RootGroup.GetEntriesCount(true), nTeam = (int)pdTeam.RootGroup.GetEntriesCount(true);
		JsonObject SetNew(string strUser, string? strGroup = null)
		{
			var o = new JsonObject { ["url"] = "https://new.example.com/signup", ["login"] = strUser, ["password"] = "pw-" + strUser };
			if(strGroup != null) o["groupUuid"] = strGroup;
			return o;
		}
		r = await ext.SendAsync("set-login", SetNew("refused"));
		Check(r["error"]!.GetValue<string>() == "error" && host.ChooseAsked.SequenceEqual(new[] { "new.example.com" }) &&
			pdMine.RootGroup.GetEntriesCount(true) == nMine && pdTeam.RootGroup.GetEntriesCount(true) == nTeam, "refused");
		host.SaveTo = () => pdMine;
		await ext.SendAsync("set-login", SetNew("bob"));
		Check(pdMine.RootGroup.GetEntries(true).Any(e => e.Strings.ReadSafe(PwDefs.UserNameField) == "bob") &&
			pdTeam.RootGroup.GetEntriesCount(true) == nTeam && host.ChangedIn.Last() == pdMine, "saved where chosen");
		// The extension's chosen group decides it, without asking
		host.ChooseAsked.Clear();
		await ext.SendAsync("set-login", SetNew("carol", pgTeamWork.Uuid.ToHexString()));
		Check(pgTeamWork.Entries.Any(e => e.Strings.ReadSafe(PwDefs.UserNameField) == "carol") && host.ChooseAsked.Count == 0, "the group's database");

		// Deleting the team's entry: to the team's own recycle bin
		await ext.SendAsync("delete-entry", new JsonObject { ["uuid"] = peTeam.Uuid.ToHexString() });
		Check(peTeam.ParentGroup?.Uuid == pdTeam.RecycleBinUuid && host.ChangedIn.Last() == pdTeam, "deleted in its own database");

		// Passkeys: a new one asks where; signing in finds them in either
		string strChallenge = WebAuthn.B64Url(RandomNumberGenerator.GetBytes(32));
		JsonObject Register(string strUser) => new()
		{
			["origin"] = "https://example.com", ["keys"] = ext.Keys("Test browser"),
			["publicKey"] = new JsonObject
			{
				["challenge"] = strChallenge, ["rp"] = new JsonObject { ["id"] = "example.com", ["name"] = "Example" },
				["user"] = new JsonObject { ["id"] = WebAuthn.B64Url(Encoding.UTF8.GetBytes(strUser)), ["name"] = strUser, ["displayName"] = strUser },
				["pubKeyCredParams"] = new JsonArray(new JsonObject { ["type"] = "public-key", ["alg"] = -7 })
			}
		};
		host.SaveTo = () => pdTeam;
		await ext.SendAsync("passkeys-register", Register("team-account"));
		host.SaveTo = () => pdMine;
		await ext.SendAsync("passkeys-register", Register("own-account"));
		Check(Passkeys(pdTeam).Single().UserName == "team-account" && Passkeys(pdMine).Single().UserName == "own-account", "each where chosen");
		r = await ext.SendAsync("passkeys-get", new JsonObject
		{
			["origin"] = "https://example.com", ["keys"] = ext.Keys("Test browser"),
			["publicKey"] = new JsonObject { ["challenge"] = strChallenge, ["rpId"] = "example.com", ["allowCredentials"] = new JsonArray() }
		});
		Check(host.PasskeyChoices == 2 && r["response"]!["type"] != null, "offered from both databases");

		// The team's locked: its logins are gone at once
		host.Others.Clear();
		host.Database = pdMine;
		host.Asked = 0;
		r = await ext.SendAsync("get-logins", GetLogins());
		Check(r["entries"]!.AsArray().All(e => !e!["name"]!.GetValue<string>().Contains("shared")), "a locked database's logins aren't given");
		pdMine.Close();
		pdTeam.Close();
	}

	private static List<Passkey> Passkeys(PwDatabase pd) =>
		pd.RootGroup.GetEntries(true).Select(Passkey.FromEntry).OfType<Passkey>().ToList();

	/// <summary>Step 5 in the real window: where a browser's new login goes is
	/// asked, the last answer first; auto-type finds entries in every open
	/// database and says which each is in.</summary>
	private static async Task BrowserAndAutoTypeInWindow()
	{
		string strPersonal = Create("personal-b"), strTeam = CreateTeam("team-b", "Acme build server");
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPersonal);
		vm.Database.RootGroup.AddEntry(NewEntry("Acme build server"), true);
		vm.Reload();
		DatabaseViewModel vmTeam = await OpenTeam(w, vm, strTeam);
		var host = (IBrowserHost)w;
		var s = (AppSettings)Field(w, "m_settings")!;

		Check(host.Databases.Count == 2 && host.Databases.Contains(vmTeam.Database), "both offered to the browser");
		Check(host.Database == vmTeam.Database, "the selected one is what the extension connects to");
		vm.SelectedNav = vm.Nav[0];
		Check(host.Database == vm.Database, "…and follows the selection");
		Check(Field(w, "m_pdBrowserLast") == vm.Database, "the extension is told the selected database changed");

		Task<PwDatabase?> t = host.ChooseDatabaseAsync("new.example.com");
		Window d = await Dialog(w);
		List<string> Buttons(Window dlg) => dlg.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string ?? "").Where(x => x.Length > 0).ToList();
		Check(d.Title == "Save in which database?" && Buttons(d).SequenceEqual(new[] { "personal-b", "Team – Acme", "Don't save" }), "asked: " +
			string.Join(", ", Buttons(d)));
		d.Close("Team – Acme");
		Check(await t == vmTeam.Database && s.BrowserSaveTo["new.example.com"] == vmTeam.FilePath, "the team's, remembered for the site");
		t = host.ChooseDatabaseAsync("other.example.com");
		d = await Dialog(w);
		Check(Buttons(d)[0] == "Team – Acme", "the last choice comes first anywhere");
		d.Close("Don't save");
		Check(await t == null, "refused");

		host.Changed(vmTeam.Database);
		Check(vmTeam.IsModified && !vm.IsModified, "a browser's change marks the right database");

		// Auto-type: a window whose title matches an entry in each database
		if(OperatingSystem.IsWindows())
		{
			var target = new Window { Title = "Acme build server - Sign in", Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.Manual, Position = new Avalonia.PixelPoint(-4000, -4000) };
			target.Show();
			try
			{
				nint h = target.TryGetPlatformHandle()!.Handle;
				var tType = (Task)Call(w, "AutoTypeMatchingAsync", vm, (DatabaseView)Host(w)!, h, null)!;
				d = await Dialog(w);
				var texts = d.GetVisualDescendants().OfType<TextBlock>().Select(x => x.Text ?? "").ToList();
				Check(texts.Count(x => x == "Acme build server") == 2 && texts.Any(x => x.Contains("Team – Acme")) && texts.Any(x => x.Contains("personal-b")),
					"both offered, with their databases: " + string.Join(" | ", texts));
				d.Close(null);
				await tType;
			}
			finally { target.Close(); }
		}
		await CloseWindow(w);
	}
}
