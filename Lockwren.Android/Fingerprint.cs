using System.Security.Cryptography;
using Android.App;
using Android.Content;
using Android.Hardware.Biometrics;
using Android.OS;
using Android.Security.Keystore;
using Java.Security;
using Java.Security.Spec;
using Javax.Crypto;
using CipherMode = Javax.Crypto.CipherMode;
using Javax.Crypto.Spec;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>
/// Keeps quick unlock's keys with the phone's own key storage. A private key
/// that never leaves the phone's security chip can be used only right after a
/// fingerprint (or face, if the phone counts it as strong), once each time.
/// Its public half encrypts without asking. Adding a fingerprint in the
/// phone's settings makes it useless, so a new finger can't open the database.
/// </summary>
internal sealed class Fingerprint : IQuickUnlockProtector
{
	public static readonly Fingerprint Instance = new();
	private const string Alias = "lockwren-quick-unlock", Store = "AndroidKeyStore";

	/// <summary>The screen the prompt belongs to, and what it says below the
	/// title. Set just before asking.</summary>
	public static Activity? Host;
	public static string? Purpose;

	public string Name => T("Fingerprint unlock");

	public bool IsAvailable => Application.Context.GetSystemService(Context.BiometricService) is BiometricManager m &&
		m.CanAuthenticate((int)BiometricManagerAuthenticators.BiometricStrong) == BiometricCode.Success;

	private static KeyStore Keys()
	{
		KeyStore ks = KeyStore.GetInstance(Store)!;
		ks.Load(null);
		return ks;
	}

	public void SetUp(nint hWnd)
	{
		try
		{
			if(Keys().ContainsAlias(Alias)) return;
			KeyPairGenerator g = KeyPairGenerator.GetInstance("RSA", Store)!;
			g.Initialize(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Decrypt)
				.SetKeySize(2048)!.SetDigests("SHA-256", "SHA-1")!.SetEncryptionPaddings("OAEPPadding")!
				.SetUserAuthenticationRequired(true)!.SetUserAuthenticationParameters(0, (int)KeyPropertiesAuthType.BiometricStrong)!
				.SetInvalidatedByBiometricEnrollment(true)!.Build());
			g.GenerateKeyPair();
		}
		catch(Java.Lang.Exception ex) { throw new QuickUnlockException(T("This phone couldn't set up fingerprint unlock: {0}", ex.Message)); }
	}

	private static Cipher MakeCipher() => Cipher.GetInstance("RSA/ECB/OAEPPadding")!;
	private static OAEPParameterSpec Padding => new("SHA-256", "MGF1", MGF1ParameterSpec.Sha1, PSource.PSpecified.Default);

	public byte[] Protect(byte[] pbKey32)
	{
		SetUp(0);
		try
		{
			IPublicKey pubStored = Keys().GetCertificate(Alias)!.PublicKey!;
			// As a key of its own, or the phone's storage would want a finger for this too
			IPublicKey pub = KeyFactory.GetInstance("RSA")!.GeneratePublic(new X509EncodedKeySpec(pubStored.GetEncoded()))!;
			Cipher c = MakeCipher();
			c.Init(CipherMode.EncryptMode, pub, Padding);
			return c.DoFinal(pbKey32)!;
		}
		catch(Java.Lang.Exception ex) { throw new QuickUnlockException(T("This phone couldn't set up fingerprint unlock: {0}", ex.Message)); }
	}

	public byte[] Unprotect(byte[] pbProtected, string strReason, nint hWnd)
	{
		Activity a = Host ?? throw new QuickUnlockCancelledException();
		string strGone = T("The fingerprints on this phone have changed. Enter the master password to set this up again.");
		Cipher c;
		try
		{
			if(Keys().GetKey(Alias, null) is not IKey key) throw new QuickUnlockGoneException(strGone);
			c = MakeCipher();
			c.Init(CipherMode.DecryptMode, key, Padding);
		}
		catch(KeyPermanentlyInvalidatedException) { ForgetAll(); throw new QuickUnlockGoneException(strGone); }
		catch(Java.Lang.Exception ex) { throw new QuickUnlockException(T("Fingerprint unlock didn't work: {0}", ex.Message)); }

		var tcs = new TaskCompletionSource<Cipher>(TaskCreationOptions.RunContinuationsAsynchronously);
		a.RunOnUiThread(() =>
		{
			try
			{
				var b = new BiometricPrompt.Builder(a).SetTitle(T("Unlock Lockwren"))
					.SetNegativeButton(T("Use master password"), a.MainExecutor!, new Clicked(() => tcs.TrySetException(new QuickUnlockCancelledException())))
					.SetConfirmationRequired(false).SetAllowedAuthenticators((int)BiometricManagerAuthenticators.BiometricStrong);
				if(!string.IsNullOrEmpty(Purpose)) b.SetSubtitle(Purpose);
				b.Build().Authenticate(new BiometricPrompt.CryptoObject(c), new CancellationSignal(), a.MainExecutor!, new Answer(tcs));
			}
			catch(Exception ex) { tcs.TrySetException(new QuickUnlockException(T("Fingerprint unlock didn't work: {0}", ex.Message))); }
		});

		Cipher cDone = tcs.Task.GetAwaiter().GetResult();
		try { return cDone.DoFinal(pbProtected)!; }
		catch(Java.Lang.Exception ex) when(ex is BadPaddingException or IllegalBlockSizeException) { throw new QuickUnlockGoneException(strGone); }
		catch(Java.Lang.Exception ex) { throw new QuickUnlockException(T("Fingerprint unlock didn't work: {0}", ex.Message)); }
	}

	private sealed class Clicked(Action f) : Java.Lang.Object, IDialogInterfaceOnClickListener
	{
		public void OnClick(IDialogInterface? dialog, int which) => f();
	}

	private sealed class Answer(TaskCompletionSource<Cipher> tcs) : BiometricPrompt.AuthenticationCallback
	{
		public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result)
		{
			if(result?.CryptoObject?.Cipher is Cipher c) tcs.TrySetResult(c);
			else tcs.TrySetException(new QuickUnlockException(T("Fingerprint unlock didn't work: {0}", "no key")));
		}

		public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString)
		{
			bool bCancelled = errorCode is BiometricErrorCode.UserCanceled or BiometricErrorCode.Canceled;
			tcs.TrySetException(bCancelled ? new QuickUnlockCancelledException() : new QuickUnlockException(errString?.ToString() ?? errorCode.ToString()));
		}
	}

	public void Forget(byte[] pbProtected) { } // Nothing is stored for each

	public void ForgetAll()
	{
		try { Keys().DeleteEntry(Alias); }
		catch(Java.Lang.Exception) { }
	}
}
