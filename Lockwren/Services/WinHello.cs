using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// Windows Hello, through the key storage provider behind it (ncrypt.dll's
/// "Microsoft Passport Key Storage Provider"; no WinRT). Lockwren has one
/// RSA key in the user's Windows Hello container, in the TPM where there is
/// one, that can't be exported. Encrypting with it asks nothing; decrypting
/// asks for the face, fingerprint or PIN every time: the key is made so that
/// Windows caches nothing ("NgcCacheType" mandatory).
///
/// The same approach as the KeePassWinHello plugin for KeePass.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WinHello : IQuickUnlockProtector
{
	private const string ProviderName = "Microsoft Passport Key Storage Provider";
	private const string NCRYPT_WINDOW_HANDLE_PROPERTY = "HWND Handle";
	private const string NCRYPT_USE_CONTEXT_PROPERTY = "Use Context";
	private const string NCRYPT_LENGTH_PROPERTY = "Length";
	private const string NCRYPT_KEY_USAGE_PROPERTY = "Key Usage";
	private const string NCRYPT_NGC_CACHE_TYPE_PROPERTY = "NgcCacheType";
	private const string NCRYPT_NGC_CACHE_TYPE_PROPERTY_DEPRECATED = "NgcCacheTypeProperty";
	private const string NCRYPT_PIN_CACHE_IS_GESTURE_REQUIRED_PROPERTY = "PinCacheIsGestureRequired";
	private const int NCRYPT_NGC_CACHE_TYPE_PROPERTY_AUTH_MANDATORY_FLAG = 0x1;
	private const int NCRYPT_ALLOW_DECRYPT_FLAG = 0x1;
	private const int NCRYPT_ALLOW_SIGNING_FLAG = 0x2;
	private const int NCRYPT_ALLOW_KEY_IMPORT_FLAG = 0x8;
	private const int NCRYPT_PAD_PKCS1_FLAG = 0x2;
	private const int NCRYPT_SILENT_FLAG = 0x40;
	private const int NCRYPT_OVERWRITE_KEY_FLAG = 0x80;

	private const int NTE_BAD_DATA = unchecked((int)0x80090005);
	private const int NTE_BAD_KEY = unchecked((int)0x80090003);
	private const int NTE_NO_KEY = unchecked((int)0x8009000D);
	private const int NTE_BAD_KEYSET = unchecked((int)0x80090016);
	private const int NTE_NOT_FOUND = unchecked((int)0x80090011);
	private const int NTE_USER_CANCELLED = unchecked((int)0x80090036);
	private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

	public string Name => "Windows Hello";

	private static readonly Lazy<bool> g_lAvailable = new(() =>
	{
		if(!OperatingSystem.IsWindowsVersionAtLeast(10)) return false;
		try
		{
			if(NCryptOpenStorageProvider(out SafeNCryptProviderHandle h, ProviderName, 0) != 0) return false;
			h.Dispose();
			return true;
		}
		catch(Exception) { return false; } // ncrypt.dll missing or not the expected one
	});

	public bool IsAvailable => g_lAvailable.Value;

	/// <summary>Lockwren's key in the user's Windows Hello container. The name
	/// has the form the provider expects: SID//domain/subdomain/name.</summary>
	private static string KeyName => WindowsIdentity.GetCurrent().User!.Value + "//Lockwren//Lockwren";

	public void SetUp(nint hWnd)
	{
		using SafeNCryptProviderHandle hProvider = OpenProvider();
		SafeNCryptKeyHandle? hKey = OpenKey(hProvider, true);
		if(hKey != null)
		{
			using(hKey) { if(IsTrustworthy(hKey)) return; }
			// Not made as Lockwren makes it: replaced below
		}

		int n = NCryptCreatePersistedKey(hProvider, out hKey, "RSA", KeyName, 0, NCRYPT_OVERWRITE_KEY_FLAG);
		if(n != 0) throw NotReady(n);
		using(hKey)
		{
			SetInt(hKey, NCRYPT_LENGTH_PROPERTY, 2048);
			SetInt(hKey, NCRYPT_KEY_USAGE_PROPERTY, NCRYPT_ALLOW_DECRYPT_FLAG | NCRYPT_ALLOW_SIGNING_FLAG);
			// Every use asks; nothing is cached
			if(!TrySetInt(hKey, NCRYPT_NGC_CACHE_TYPE_PROPERTY, NCRYPT_NGC_CACHE_TYPE_PROPERTY_AUTH_MANDATORY_FLAG))
				SetInt(hKey, NCRYPT_NGC_CACHE_TYPE_PROPERTY_DEPRECATED, NCRYPT_NGC_CACHE_TYPE_PROPERTY_AUTH_MANDATORY_FLAG);
			SetPromptContext(hKey, hWnd, T("Set up Windows Hello to unlock Lockwren"));

			n = NCryptFinalizeKey(hKey, 0);
			if(n is NTE_USER_CANCELLED or ERROR_CANCELLED) throw new QuickUnlockCancelledException();
			if(n != 0) throw NotReady(n);
		}
	}

	public byte[] Protect(byte[] pbKey32)
	{
		using SafeNCryptProviderHandle hProvider = OpenProvider();
		using SafeNCryptKeyHandle hKey = OpenKey(hProvider, true) ??
			throw new QuickUnlockException(T("Windows Hello isn't set up for Lockwren. Switch it off and on again in Settings."));
		if(!IsTrustworthy(hKey))
			throw new QuickUnlockException(T("Windows Hello isn't set up for Lockwren. Switch it off and on again in Settings."));

		int n = NCryptEncrypt(hKey, pbKey32, pbKey32.Length, 0, null, 0, out int cb, NCRYPT_PAD_PKCS1_FLAG);
		if(n != 0) throw Failed(n);
		byte[] pbOut = new byte[cb];
		n = NCryptEncrypt(hKey, pbKey32, pbKey32.Length, 0, pbOut, pbOut.Length, out cb, NCRYPT_PAD_PKCS1_FLAG);
		if(n != 0) throw Failed(n);
		return pbOut.AsSpan(0, cb).ToArray();
	}

	public byte[] Unprotect(byte[] pbProtected, string strReason, nint hWnd)
	{
		using SafeNCryptProviderHandle hProvider = OpenProvider();
		using SafeNCryptKeyHandle hKey = OpenKey(hProvider, false) ?? throw Reset();
		// Someone else's key under Lockwren's name would decrypt for them
		if(!IsTrustworthy(hKey)) throw Reset();

		SetPromptContext(hKey, hWnd, strReason);
		TrySetInt(hKey, NCRYPT_PIN_CACHE_IS_GESTURE_REQUIRED_PROPERTY, 1);

		byte[] pbOut = new byte[Math.Max(512, pbProtected.Length)];
		try
		{
			int n = NCryptDecrypt(hKey, pbProtected, pbProtected.Length, 0, pbOut, pbOut.Length, out int cb, NCRYPT_PAD_PKCS1_FLAG);
			if(n is NTE_USER_CANCELLED or ERROR_CANCELLED) throw new QuickUnlockCancelledException();
			// Encrypted with an earlier key of the same name
			if(n is NTE_BAD_DATA or NTE_BAD_KEY or NTE_NO_KEY or NTE_BAD_KEYSET or NTE_NOT_FOUND) throw Reset();
			if(n != 0) throw Failed(n);
			return pbOut.AsSpan(0, cb).ToArray();
		}
		finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(pbOut); }
	}

	public void Forget(byte[] pbProtected) { } // Nothing per database: only the one key

	/// <summary>Whether Lockwren's key is there, asking nothing (for the tests).</summary>
	internal static bool HasKey()
	{
		using SafeNCryptProviderHandle hProvider = OpenProvider();
		using SafeNCryptKeyHandle? hKey = OpenKey(hProvider, true);
		return hKey != null;
	}

	public void ForgetAll()
	{
		using SafeNCryptProviderHandle hProvider = OpenProvider();
		SafeNCryptKeyHandle? hKey = OpenKey(hProvider, true);
		if(hKey == null) return;
		// Deleting frees the handle, whatever it returns
		NCryptDeleteKey(hKey, 0);
		hKey.SetHandleAsInvalid();
		hKey.Dispose();
	}

	// ---- Helpers ------------------------------------------------------------

	private static SafeNCryptProviderHandle OpenProvider()
	{
		int n = NCryptOpenStorageProvider(out SafeNCryptProviderHandle h, ProviderName, 0);
		if(n != 0) { h.Dispose(); throw NotReady(n); }
		return h;
	}

	/// <summary>Lockwren's key, or null if there is none.</summary>
	private static SafeNCryptKeyHandle? OpenKey(SafeNCryptProviderHandle hProvider, bool bSilent)
	{
		int n = NCryptOpenKey(hProvider, out SafeNCryptKeyHandle h, KeyName, 0, bSilent ? NCRYPT_SILENT_FLAG : 0);
		if(n == 0) return h;
		h.Dispose();
		if(n is NTE_NO_KEY or NTE_BAD_KEYSET or NTE_NOT_FOUND) return null;
		throw Failed(n);
	}

	/// <summary>Made as Lockwren makes it: generated in the container (not
	/// imported, so nobody else has a copy) and asking every time.</summary>
	private static bool IsTrustworthy(SafeNCryptKeyHandle hKey)
	{
		if(!TryGetInt(hKey, NCRYPT_KEY_USAGE_PROPERTY, out int nUsage)) return false;
		if((nUsage & NCRYPT_ALLOW_KEY_IMPORT_FLAG) != 0) return false;
		if(!TryGetInt(hKey, NCRYPT_NGC_CACHE_TYPE_PROPERTY, out int nCache) &&
			!TryGetInt(hKey, NCRYPT_NGC_CACHE_TYPE_PROPERTY_DEPRECATED, out nCache)) return false;
		return nCache == NCRYPT_NGC_CACHE_TYPE_PROPERTY_AUTH_MANDATORY_FLAG;
	}

	/// <summary>The window the prompt belongs to, and what it says.</summary>
	private static void SetPromptContext(SafeNCryptKeyHandle hKey, nint hWnd, string strMessage)
	{
		if(hWnd != 0)
		{
			byte[] pbHandle = IntPtr.Size == 8 ? BitConverter.GetBytes((long)hWnd) : BitConverter.GetBytes((int)hWnd);
			NCryptSetProperty(hKey, NCRYPT_WINDOW_HANDLE_PROPERTY, pbHandle, pbHandle.Length, 0); // Unowned if not
		}
		byte[] pbMessage = Encoding.Unicode.GetBytes(strMessage + "\0");
		NCryptSetProperty(hKey, NCRYPT_USE_CONTEXT_PROPERTY, pbMessage, pbMessage.Length, 0);
	}

	private static void SetInt(SafeNCryptHandle h, string strProperty, int nValue)
	{
		byte[] pb = BitConverter.GetBytes(nValue);
		int n = NCryptSetProperty(h, strProperty, pb, pb.Length, 0);
		if(n != 0) throw NotReady(n);
	}

	private static bool TrySetInt(SafeNCryptHandle h, string strProperty, int nValue)
	{
		byte[] pb = BitConverter.GetBytes(nValue);
		return NCryptSetProperty(h, strProperty, pb, pb.Length, 0) == 0;
	}

	private static bool TryGetInt(SafeNCryptHandle h, string strProperty, out int nValue)
	{
		nValue = 0;
		return NCryptGetProperty(h, strProperty, out nValue, sizeof(int), out int cb, 0) == 0 && cb == sizeof(int);
	}

	private static string Code(int n) => "0x" + n.ToString("X8");

	private static QuickUnlockException NotReady(int n) => new(T("Windows Hello isn't ready on this computer (error {0}). Set up a PIN, face or fingerprint in Windows Settings › Accounts › Sign-in options, then try again.", Code(n)));

	private static QuickUnlockException Failed(int n) => new(T("Windows Hello didn't work (error {0}). Enter the master password.", Code(n)));

	private static QuickUnlockGoneException Reset() => new(T("Windows Hello was reset or set up again on this computer, so what it kept for Lockwren can't be used. Enter the master password to set it up again."));

	// ---- ncrypt.dll ---------------------------------------------------------

	[DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
	private static extern int NCryptOpenStorageProvider(out SafeNCryptProviderHandle phProvider, string pszProviderName, int dwFlags);

	[DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
	private static extern int NCryptOpenKey(SafeNCryptProviderHandle hProvider, out SafeNCryptKeyHandle phKey, string pszKeyName, int dwLegacyKeySpec, int dwFlags);

	[DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
	private static extern int NCryptCreatePersistedKey(SafeNCryptProviderHandle hProvider, out SafeNCryptKeyHandle phKey, string pszAlgId, string pszKeyName, int dwLegacyKeySpec, int dwFlags);

	[DllImport("ncrypt.dll")]
	private static extern int NCryptFinalizeKey(SafeNCryptKeyHandle hKey, int dwFlags);

	[DllImport("ncrypt.dll")]
	private static extern int NCryptDeleteKey(SafeNCryptKeyHandle hKey, int dwFlags);

	[DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
	private static extern int NCryptSetProperty(SafeNCryptHandle hObject, string pszProperty, byte[] pbInput, int cbInput, int dwFlags);

	[DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
	private static extern int NCryptGetProperty(SafeNCryptHandle hObject, string pszProperty, out int pbOutput, int cbOutput, out int pcbResult, int dwFlags);

	[DllImport("ncrypt.dll")]
	private static extern int NCryptEncrypt(SafeNCryptKeyHandle hKey, byte[] pbInput, int cbInput, nint pPaddingInfo, byte[]? pbOutput, int cbOutput, out int pcbResult, int dwFlags);

	[DllImport("ncrypt.dll")]
	private static extern int NCryptDecrypt(SafeNCryptKeyHandle hKey, byte[] pbInput, int cbInput, nint pPaddingInfo, byte[] pbOutput, int cbOutput, out int pcbResult, int dwFlags);
}
