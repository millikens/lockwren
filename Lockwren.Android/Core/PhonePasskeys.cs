using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>A site or app that asks for a passkey, or to make one, checked.
/// The answers are the ones the desktop app gives a browser; here they go to
/// Android, which passes them on.</summary>
internal sealed class PasskeyRequest
{
	public required JsonObject Json;
	public required string RpId;
	/// <summary>What goes into the signed data: https://…, or for an app who
	/// signed it. A site refuses a passkey used from an app that isn't its own.</summary>
	public required string Origin;
	public string? App;
	/// <summary>From a browser, which writes the client data itself.</summary>
	public byte[]? ClientDataHash;
	public string Challenge => Str(Json, "challenge");

	private static string Str(JsonObject? o, string strKey) => o?[strKey] is JsonValue v && v.TryGetValue(out string? s) ? s : "";
	private static string NormId(string s) => WebAuthn.FromB64Url(s) is byte[] pb ? WebAuthn.B64Url(pb) : s;

	/// <summary>How WebAuthn writes who signed an app.</summary>
	public static string AppOrigin(byte[] pbCertificate) => "android:apk-key-hash:" + WebAuthn.B64Url(SHA256.HashData(pbCertificate));

	/// <summary>The request, or null if it isn't one that can be answered.</summary>
	/// <param name="strOrigin">The website, only as a known browser says it; or null for an app itself.</param>
	public static PasskeyRequest? Read(string? strJson, bool bCreate, string? strOrigin, string strAppOrigin, string strApp, byte[]? pbHash)
	{
		JsonObject? o;
		try { o = JsonNode.Parse(strJson ?? "") as JsonObject; } catch(JsonException) { return null; }
		if(o == null) return null;
		string strId = bCreate ? Str(o["rp"] as JsonObject, "id") : Str(o, "rpId");
		// An app has to say for which site; and it can't be everyone's, like "com"
		if(strOrigin == null && strId.Length == 0) return null;
		string? strRp = WebAuthn.CheckOrigin(strOrigin ?? "https://" + strId, strId, out _, out string strCanonical);
		if(strRp == null) return null;
		var r = new PasskeyRequest { Json = o, RpId = strRp, Origin = strOrigin != null ? strCanonical : strAppOrigin, App = strOrigin != null ? null : strApp, ClientDataHash = strOrigin != null ? pbHash : null };
		return (WebAuthn.FromB64Url(r.Challenge)?.Length ?? 0) < 16 ? null : r;
	}

	private static List<Passkey> All(OpenVault v, string strRp) => v.Entries().Select(Passkey.FromEntry).OfType<Passkey>()
		.Where(k => string.Equals(k.RelyingParty, strRp, StringComparison.OrdinalIgnoreCase)).ToList();

	// ---- Signing in ----------------------------------------------------------

	/// <summary>The passkeys that would do.</summary>
	public List<Passkey> Find(OpenVault v)
	{
		HashSet<string>? allow = Json["allowCredentials"] is JsonArray { Count: > 0 } a ? a.OfType<JsonObject>().Select(c => NormId(Str(c, "id"))).ToHashSet() : null;
		DateTime dtNow = DateTime.UtcNow;
		return All(v, RpId).Where(k => allow != null ? allow.Contains(NormId(k.CredentialId)) : k.UserHandle.Length > 0)
			.Where(k => !(k.Entry.Expires && k.Entry.ExpiryTime <= dtNow) && WebAuthn.CanSign(k.Entry)).ToList();
	}

	private byte[] ClientData(string strType)
	{
		if(App == null) return Encoding.UTF8.GetBytes(WebAuthn.ClientDataJson(strType, Challenge, Origin));
		return Encoding.UTF8.GetBytes(new JsonObject { ["type"] = strType, ["challenge"] = Challenge, ["origin"] = Origin, ["androidPackageName"] = App }.ToJsonString());
	}

	/// <summary>Signs in with a passkey from Find.</summary>
	public string Sign(Passkey k)
	{
		byte[] pbAuth = WebAuthn.AuthenticatorData(RpId, (byte)(WebAuthn.FlagUp | WebAuthn.FlagUv | (k.BackupEligible ? WebAuthn.FlagBe : 0) | (k.BackedUp ? WebAuthn.FlagBs : 0)));
		byte[] pbClient = ClientData("webauthn.get"), pbSig;
		char[] pem = k.Entry.Strings.GetSafe(Passkey.PrivateKeyField).ReadChars();
		try { pbSig = WebAuthn.SignHash(pem, pbAuth, ClientDataHash ?? SHA256.HashData(pbClient)); }
		finally { Array.Clear(pem); }
		return new JsonObject
		{
			["id"] = NormId(k.CredentialId), ["rawId"] = NormId(k.CredentialId), ["type"] = "public-key", ["authenticatorAttachment"] = "platform",
			["response"] = new JsonObject { ["clientDataJSON"] = WebAuthn.B64Url(pbClient), ["authenticatorData"] = WebAuthn.B64Url(pbAuth), ["signature"] = WebAuthn.B64Url(pbSig), ["userHandle"] = NormId(k.UserHandle) },
			["clientExtensionResults"] = new JsonObject()
		}.ToJsonString();
	}

	// ---- A new one -------------------------------------------------------------

	private string UserHandle => NormId(Str(Json["user"] as JsonObject, "id"));
	public string UserName => Clean(Str(Json["user"] as JsonObject, "name"));
	private string RpName => Clean(Str(Json["rp"] as JsonObject, "name"));

	/// <summary>Nothing invisible, which could reverse or hide what's beside it.</summary>
	private static string Clean(string str)
	{
		str = string.Concat(str.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)).Trim();
		return str.Length > 200 ? str[..200] : str;
	}

	public bool CanCreate => (WebAuthn.FromB64Url(UserHandle)?.Length ?? 0) is > 0 and <= 64 && WebAuthn.ChooseAlgorithm(Json["pubKeyCredParams"] as JsonArray) != 0;

	/// <summary>The site says it knows one of these already.</summary>
	public bool IsExcluded(OpenVault v)
	{
		if(Json["excludeCredentials"] is not JsonArray a) return false;
		var hs = a.OfType<JsonObject>().Select(c => NormId(Str(c, "id"))).ToHashSet();
		return All(v, RpId).Any(k => hs.Contains(NormId(k.CredentialId)));
	}

	/// <summary>Entries it could go into: this account's passkey, or a login for the site that has none.</summary>
	public List<PwEntry> Homes(OpenVault v)
	{
		var l = All(v, RpId).Where(k => NormId(k.UserHandle) == UserHandle).Select(k => k.Entry).ToList();
		l.AddRange(BrowserUrl.Find(v.Database, "https://" + RpId, false).Where(pe => !l.Contains(pe) && !Passkey.HasPasskey(pe) &&
			(OpenVault.User(pe).Length == 0 || UserName.Length == 0 || string.Equals(OpenVault.User(pe), UserName, StringComparison.OrdinalIgnoreCase))));
		return l;
	}

	/// <summary>Makes the passkey and puts it into an entry, or a new one. Not saved yet.</summary>
	public string Create(OpenVault v, PwEntry? peInto)
	{
		int nAlg = WebAuthn.ChooseAlgorithm(Json["pubKeyCredParams"] as JsonArray);
		var key = WebAuthn.NewKey(nAlg);
		try
		{
			byte[] pbId = RandomNumberGenerator.GetBytes(32);
			string strId = WebAuthn.B64Url(pbId);
			void Store(PwEntry pe) => Passkey.Store(pe, RpId, UserName, strId, UserHandle, key.Pem);
			if(peInto != null) v.Change(peInto, Store);
			else
			{
				var pe = new PwEntry(true, true);
				v.Set(pe, PwDefs.TitleField, T("{0} (Passkey)", RpName.Length > 0 ? RpName : RpId));
				v.Set(pe, PwDefs.UserNameField, UserName);
				v.Set(pe, PwDefs.UrlField, "https://" + RpId);
				Store(pe);
				v.Database.RootGroup.AddEntry(pe, true);
			}
			byte[] pbAuth = WebAuthn.AuthenticatorData(RpId, WebAuthn.FlagUp | WebAuthn.FlagUv | WebAuthn.FlagBe | WebAuthn.FlagBs | WebAuthn.FlagAt, pbId, key.Cose);
			var ext = new JsonObject();
			if(Json["extensions"] is JsonObject oExt && oExt.ContainsKey("credProps")) ext["credProps"] = new JsonObject { ["rk"] = true };
			return new JsonObject
			{
				["id"] = strId, ["rawId"] = strId, ["type"] = "public-key", ["authenticatorAttachment"] = "platform",
				["response"] = new JsonObject
				{
					["clientDataJSON"] = WebAuthn.B64Url(ClientData("webauthn.create")), ["attestationObject"] = WebAuthn.B64Url(WebAuthn.AttestationObject(pbAuth)),
					["authenticatorData"] = WebAuthn.B64Url(pbAuth), ["publicKey"] = WebAuthn.B64Url(key.Spki), ["publicKeyAlgorithm"] = nAlg, ["transports"] = new JsonArray("internal")
				},
				["clientExtensionResults"] = ext
			}.ToJsonString();
		}
		finally { Array.Clear(key.Pem); }
	}
}
