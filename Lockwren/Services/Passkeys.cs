using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KeePassLib;
using KeePassLib.Security;

namespace Lockwren.Services;

/// <summary>A passkey kept in an entry, in KeePassXC's fields, so the same
/// database works in both apps.</summary>
internal sealed record Passkey(PwEntry Entry, string RelyingParty, string UserName, string CredentialId, string UserHandle)
{
	public const string Prefix = "KPEX_PASSKEY";
	public const string UserNameField = "KPEX_PASSKEY_USERNAME";
	public const string CredentialIdField = "KPEX_PASSKEY_CREDENTIAL_ID";
	public const string PrivateKeyField = "KPEX_PASSKEY_PRIVATE_KEY_PEM";
	public const string RelyingPartyField = "KPEX_PASSKEY_RELYING_PARTY";
	public const string UserHandleField = "KPEX_PASSKEY_USER_HANDLE";
	public const string FlagBackupEligible = "KPEX_PASSKEY_FLAG_BE";
	public const string FlagBackedUp = "KPEX_PASSKEY_FLAG_BS";
	// Older KeePassXC builds wrote these; read only
	private const string OldUserNameField = "KPXC_PASSKEY_USERNAME";
	private const string GeneratedUserIdField = "KPEX_PASSKEY_GENERATED_USER_ID";

	public static bool IsPasskeyField(string strKey) =>
		strKey.StartsWith(Prefix, StringComparison.Ordinal) || strKey == OldUserNameField;

	public static Passkey? FromEntry(PwEntry pe)
	{
		string strRp = pe.Strings.ReadSafe(RelyingPartyField);
		string strId = pe.Strings.Exists(GeneratedUserIdField) ? pe.Strings.ReadSafe(GeneratedUserIdField) : pe.Strings.ReadSafe(CredentialIdField);
		if(strRp.Length == 0 || strId.Length == 0 || !pe.Strings.Exists(PrivateKeyField)) return null;
		string strUser = pe.Strings.Exists(OldUserNameField) ? pe.Strings.ReadSafe(OldUserNameField) : pe.Strings.ReadSafe(UserNameField);
		return new Passkey(pe, strRp, strUser, strId, pe.Strings.ReadSafe(UserHandleField));
	}

	public static bool HasPasskey(PwEntry? pe) => pe != null && FromEntry(pe) != null;

	private bool Flag(string strField)
	{
		string s = Entry.Strings.ReadSafe(strField);
		return s.Length == 0 || s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
	}
	public bool BackupEligible => Flag(FlagBackupEligible);
	public bool BackedUp => Flag(FlagBackedUp);

	/// <summary>Writes a new passkey into the entry, replacing any there.</summary>
	public static void Store(PwEntry pe, string strRp, string strUser, string strCredentialId, string strUserHandle, ReadOnlySpan<char> privatePem)
	{
		foreach(string k in pe.Strings.GetKeys().Where(IsPasskeyField).ToList()) pe.Strings.Remove(k);
		pe.Strings.Set(UserNameField, new ProtectedString(false, strUser));
		pe.Strings.Set(CredentialIdField, new ProtectedString(true, strCredentialId));
		byte[] pbPem = new byte[Encoding.UTF8.GetByteCount(privatePem)];
		Encoding.UTF8.GetBytes(privatePem, pbPem);
		try { pe.Strings.Set(PrivateKeyField, new ProtectedString(true, pbPem)); }
		finally { CryptographicOperations.ZeroMemory(pbPem); }
		pe.Strings.Set(RelyingPartyField, new ProtectedString(false, strRp));
		pe.Strings.Set(UserHandleField, new ProtectedString(true, strUserHandle));
		pe.Strings.Set(FlagBackupEligible, new ProtectedString(false, "1"));
		pe.Strings.Set(FlagBackedUp, new ProtectedString(false, "1"));
		if(!pe.Tags.Contains("Passkey")) pe.AddTag("Passkey");
	}
}

/// <summary>
/// A WebAuthn authenticator in the way KeePassXC is one: passkeys are
/// discoverable, attestation is "none", and the signature counter stays 0
/// (the database may be copied, so a count couldn't be relied on). The
/// user's yes in Lockwren is the user presence and verification.
/// </summary>
internal static class WebAuthn
{
	public const int AlgEs256 = -7, AlgRs256 = -257;
	// KeePassXC's AAGUID, so sites that list authenticators recognise it
	private static readonly byte[] g_pbAaguid = Convert.FromHexString("fdb141b25d84443e8a354698c205a502");

	public const int ErrCancelled = 22, ErrExcluded = 21, ErrEmptyKey = 24, ErrOrigin = 26, ErrDomain = 27,
		ErrRpIdMismatch = 28, ErrNoAlgorithm = 29, ErrAttachment = 30, ErrUnknown = 31, ErrChallenge = 32, ErrUserId = 33, ErrNoLogins = 15;

	public static string B64Url(ReadOnlySpan<byte> pb) => Convert.ToBase64String(pb).TrimEnd('=').Replace('+', '-').Replace('/', '_');

	public static byte[]? FromB64Url(string? s)
	{
		if(string.IsNullOrEmpty(s)) return null;
		s = s.Replace('-', '+').Replace('_', '/');
		s += (s.Length % 4) switch { 2 => "==", 3 => "=", _ => string.Empty };
		try { return Convert.FromBase64String(s); }
		catch(FormatException) { return null; }
	}

	/// <summary>The relying party if the page may act for rpId: an https page
	/// on that host or below it. Null if not. The relying party can't be a
	/// public suffix ("com", "co.uk", "github.io": everyone's), and an empty
	/// rpId means the page's own host. strCanonical is the origin as a
	/// browser writes it (https://host[:port]), which is what goes into the
	/// signed client data; an origin with anything more is refused.</summary>
	public static string? CheckOrigin(string strOrigin, string? strRpId, out int nError, out string strCanonical)
	{
		nError = 0;
		strCanonical = string.Empty;
		if(!Uri.TryCreate(strOrigin, UriKind.Absolute, out Uri? u) || u.Scheme != Uri.UriSchemeHttps || u.UserInfo.Length > 0
			|| u.Query.Length > 0 || u.Fragment.Length > 0 || u.AbsolutePath != "/") { nError = ErrOrigin; return null; }
		string strHost = u.IdnHost.ToLowerInvariant();
		if(strHost.Length == 0 || strHost.EndsWith('.') || u.HostNameType != UriHostNameType.Dns || PublicSuffix.IsPublicSuffix(strHost))
		{
			nError = ErrDomain;
			return null;
		}
		strCanonical = "https://" + strHost + (u.IsDefaultPort ? string.Empty : ":" + u.Port.ToString(CultureInfo.InvariantCulture));
		if(!string.Equals(strOrigin.TrimEnd('/'), strCanonical, StringComparison.OrdinalIgnoreCase)) { nError = ErrOrigin; return null; }

		string strRp = strHost;
		if(!string.IsNullOrEmpty(strRpId))
		{
			try { strRp = new IdnMapping().GetAscii(strRpId).ToLowerInvariant(); }
			catch(ArgumentException) { nError = ErrDomain; return null; }
		}
		if(PublicSuffix.IsPublicSuffix(strRp) || (strRp != strHost && !strHost.EndsWith("." + strRp, StringComparison.Ordinal)))
		{
			nError = ErrRpIdMismatch;
			return null;
		}
		return strRp;
	}

	public static string ClientDataJson(string strType, string strChallenge, string strOrigin) =>
		new JsonObject { ["type"] = strType, ["challenge"] = strChallenge, ["origin"] = strOrigin, ["crossOrigin"] = false }.ToJsonString();

	/// <summary>The first algorithm the site lists that's supported (ES256
	/// when it lists none); 0 if none is.</summary>
	public static int ChooseAlgorithm(JsonArray? aParams)
	{
		if(aParams == null || aParams.Count == 0) return AlgEs256;
		foreach(JsonObject p in aParams.OfType<JsonObject>())
		{
			if(p["type"] is not JsonValue t || !t.TryGetValue(out string? strType) || strType != "public-key") continue;
			if(p["alg"] is not JsonValue a) continue;
			int nAlg = a.TryGetValue(out int n) ? n : a.TryGetValue(out double d) && d == Math.Floor(d) && Math.Abs(d) < 100000 ? (int)d : 0;
			if(nAlg is AlgEs256 or AlgRs256) return nAlg;
		}
		return 0;
	}

	/// <summary>A new key pair: the PKCS#8 PEM (as characters, for the caller
	/// to store and wipe), the COSE public key and the SubjectPublicKeyInfo.</summary>
	public static (char[] Pem, byte[] Cose, byte[] Spki) NewKey(int nAlg)
	{
		if(nAlg == AlgEs256)
		{
			using ECDsa ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
			ECParameters p = ec.ExportParameters(false);
			var cose = new Cbor().Map(5).Int(1).Int(2).Int(3).Int(AlgEs256).Int(-1).Int(1)
				.Int(-2).Bytes(Pad32(p.Q.X!)).Int(-3).Bytes(Pad32(p.Q.Y!)).ToArray();
			return (ExportPem(ec), cose, ec.ExportSubjectPublicKeyInfo());
		}
		if(nAlg != AlgRs256) throw new ArgumentOutOfRangeException(nameof(nAlg));
		using RSA rsa = RSA.Create(2048);
		RSAParameters r = rsa.ExportParameters(false);
		var coseR = new Cbor().Map(4).Int(1).Int(3).Int(3).Int(AlgRs256).Int(-1).Bytes(r.Modulus!).Int(-2).Bytes(r.Exponent!).ToArray();
		return (ExportPem(rsa), coseR, rsa.ExportSubjectPublicKeyInfo());
	}

	/// <summary>The private key as PEM characters, never as a string.</summary>
	private static char[] ExportPem(AsymmetricAlgorithm key)
	{
		var buf = new char[8192];
		try
		{
			if(!key.TryExportPkcs8PrivateKeyPem(buf, out int n)) throw new CryptographicException("Key too large.");
			return buf.AsSpan(0, n).ToArray();
		}
		finally { Array.Clear(buf); }
	}

	private static byte[] Pad32(byte[] pb) => pb.Length >= 32 ? pb : new byte[32 - pb.Length].Concat(pb).ToArray();

	/// <summary>rpIdHash, flags, a zero counter, and for a new credential the
	/// AAGUID, its id and public key.</summary>
	public static byte[] AuthenticatorData(string strRpId, byte bFlags, byte[]? pbCredentialId = null, byte[]? pbCose = null)
	{
		var ms = new MemoryStream();
		ms.Write(SHA256.HashData(Encoding.UTF8.GetBytes(strRpId)));
		ms.WriteByte(bFlags);
		ms.Write(new byte[4]);
		if(pbCredentialId != null && pbCose != null)
		{
			ms.Write(g_pbAaguid);
			Span<byte> len = stackalloc byte[2];
			BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)pbCredentialId.Length);
			ms.Write(len);
			ms.Write(pbCredentialId);
			ms.Write(pbCose);
		}
		return ms.ToArray();
	}

	public const byte FlagUp = 0x01, FlagUv = 0x04, FlagBe = 0x08, FlagBs = 0x10, FlagAt = 0x40;

	public static byte[] AttestationObject(byte[] pbAuthData) =>
		new Cbor().Map(3).Text("fmt").Text("none").Text("attStmt").Map(0).Text("authData").Bytes(pbAuthData).ToArray();

	/// <summary>Signs authenticatorData || SHA-256(clientDataJSON) with the
	/// stored key: ECDSA as DER, RSA as PKCS#1 v1.5.</summary>
	public static byte[] Sign(ReadOnlySpan<char> pem, byte[] pbAuthData, byte[] pbClientData) =>
		SignHash(pem, pbAuthData, SHA256.HashData(pbClientData));

	/// <summary>The same, when only the client data's SHA-256 is known.</summary>
	public static byte[] SignHash(ReadOnlySpan<char> pem, byte[] pbAuthData, byte[] pbClientDataHash)
	{
		byte[] pbSigned = pbAuthData.Concat(pbClientDataHash).ToArray();
		if(IsEcPem(pem))
		{
			using ECDsa ec = ECDsa.Create();
			ec.ImportFromPem(pem);
			return ec.SignData(pbSigned, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
		}
		using RSA rsa = RSA.Create();
		rsa.ImportFromPem(pem);
		return rsa.SignData(pbSigned, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
	}

	private static bool IsEcPem(ReadOnlySpan<char> pem)
	{
		try
		{
			using ECDsa ec = ECDsa.Create();
			ec.ImportFromPem(pem);
			return true;
		}
		catch(Exception ex) when(ex is CryptographicException or ArgumentException) { return false; }
	}

	/// <summary>Whether Lockwren can sign with the passkey's key: ECDSA and
	/// RSA, not Ed25519 (which KeePassXC can make, and .NET can't use).</summary>
	public static bool CanSign(PwEntry pe)
	{
		char[] pem = pe.Strings.GetSafe(Passkey.PrivateKeyField).ReadChars();
		try
		{
			if(IsEcPem(pem)) return true;
			using RSA rsa = RSA.Create();
			rsa.ImportFromPem(pem);
			return true;
		}
		catch(Exception ex) when(ex is CryptographicException or ArgumentException) { return false; }
		finally { Array.Clear(pem); }
	}
}

/// <summary>Just enough CBOR for WebAuthn: maps, integers, byte and text strings.</summary>
internal sealed class Cbor
{
	private readonly MemoryStream m_ms = new();

	private Cbor Head(int nMajor, ulong u)
	{
		byte b = (byte)(nMajor << 5);
		if(u < 24) m_ms.WriteByte((byte)(b | u));
		else if(u <= byte.MaxValue) { m_ms.WriteByte((byte)(b | 24)); m_ms.WriteByte((byte)u); }
		else if(u <= ushort.MaxValue) { m_ms.WriteByte((byte)(b | 25)); Span<byte> s = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)u); m_ms.Write(s); }
		else if(u <= uint.MaxValue) { m_ms.WriteByte((byte)(b | 26)); Span<byte> s = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(s, (uint)u); m_ms.Write(s); }
		else { m_ms.WriteByte((byte)(b | 27)); Span<byte> s = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(s, u); m_ms.Write(s); }
		return this;
	}

	public Cbor Int(long n) => n >= 0 ? Head(0, (ulong)n) : Head(1, (ulong)(-1 - n));
	public Cbor Bytes(ReadOnlySpan<byte> pb) { Head(2, (ulong)pb.Length); m_ms.Write(pb); return this; }
	public Cbor Text(string s) { byte[] pb = Encoding.UTF8.GetBytes(s); Head(3, (ulong)pb.Length); m_ms.Write(pb); return this; }
	public Cbor Map(int nPairs) => Head(5, (ulong)nPairs);
	public byte[] ToArray() => m_ms.ToArray();
}
