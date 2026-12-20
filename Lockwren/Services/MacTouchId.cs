using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// Touch ID on a Mac, through LocalAuthentication and the keychain (plain
/// calls into the system frameworks; no bindings).
///
/// Each kept key is an item in the login keychain, which other apps can't
/// read without the user's Mac password. Lockwren reads it only after Touch
/// ID recognises a finger, but that check is Lockwren's own: anyone with the
/// Mac password can read the item with other tools, so the Mac password is
/// what really protects it (the guide says so). With it is a hash of the enrolled fingerprints
/// (LocalAuthentication's domain state): a finger added later can't use it,
/// as with the keychain's own "current set" rule. That rule itself needs an
/// app signed with an Apple developer identity, which Lockwren isn't yet.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed unsafe class MacTouchId : IQuickUnlockProtector
{
	private const string LibObjC = "/usr/lib/libobjc.A.dylib";
	private const string LibSystem = "/usr/lib/libSystem.B.dylib";
	private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
	private const string Security = "/System/Library/Frameworks/Security.framework/Security";
	private const string LocalAuthentication = "/System/Library/Frameworks/LocalAuthentication.framework/LocalAuthentication";

	// Touch ID only: not the Mac's password, which may be known to others
	private const long LAPolicyDeviceOwnerAuthenticationWithBiometrics = 1;

	private const long LAErrorAuthenticationFailed = -1;
	private const long LAErrorUserCancel = -2;
	private const long LAErrorUserFallback = -3;
	private const long LAErrorSystemCancel = -4;
	private const long LAErrorBiometryNotAvailable = -6;
	private const long LAErrorBiometryNotEnrolled = -7;
	private const long LAErrorBiometryLockout = -8;
	private const long LAErrorAppCancel = -9;

	private const int errSecSuccess = 0;
	private const int errSecUserCanceled = -128;
	private const int errSecItemNotFound = -25300;
	private const int errSecDuplicateItem = -25299;

	private const string Service = "Lockwren quick unlock";
	private const int KeySize = 32, StateSize = 32;

	public string Name => "Touch ID";

	private static readonly Lazy<bool> g_lAvailable = new(() =>
	{
		try
		{
			// No Touch ID at all: not offered. Not set up or locked out:
			// offered, and setting it up says what to do.
			(bool b, long nError) = WithContext(ctx => CanEvaluate(ctx));
			return b || nError is LAErrorBiometryNotEnrolled or LAErrorBiometryLockout;
		}
		catch(Exception) { return false; } // Frameworks missing or different
	});

	public bool IsAvailable => g_lAvailable.Value;

	/// <summary>Asks LocalAuthentication whether Touch ID can be used, letting
	/// any failure of the calls themselves through (for the tests). 0 if it
	/// can, else LocalAuthentication's reason (-6 no Touch ID, -7 none set up).</summary>
	internal static long Probe() => WithContext(ctx => CanEvaluate(ctx)).Item2;

	public void SetUp(nint hWnd) => WithContext(ctx =>
	{
		Evaluate(ctx, T("turn on Touch ID unlock")); // macOS puts "Lockwren is trying to" before it
		return 0;
	});

	public byte[] Protect(byte[] pbKey32)
	{
		// The fingerprints enrolled now, without asking for one
		byte[] pbState = WithContext(ctx =>
		{
			(bool b, long nError) = CanEvaluate(ctx);
			if(!b) throw NotReady(nError);
			return DomainState(ctx);
		});

		string strAccount = Guid.NewGuid().ToString("N");
		byte[] pbValue = new byte[KeySize + StateSize];
		try
		{
			pbKey32.CopyTo(pbValue, 0);
			pbState.CopyTo(pbValue, KeySize);
			int n = AddItem(strAccount, pbValue);
			if(n == errSecDuplicateItem) { DeleteItem(strAccount); n = AddItem(strAccount, pbValue); }
			if(n != errSecSuccess) throw new QuickUnlockException(T("The keychain didn't keep the key (error {0}).", n));
		}
		finally { CryptographicOperations.ZeroMemory(pbValue); }
		return Encoding.UTF8.GetBytes(strAccount);
	}

	public byte[] Unprotect(byte[] pbProtected, string strReason, nint hWnd)
	{
		string strAccount = Encoding.UTF8.GetString(pbProtected);
		byte[] pbState = WithContext(ctx =>
		{
			Evaluate(ctx, strReason);
			return DomainState(ctx);
		});

		int n = CopyItem(strAccount, out byte[]? pbValue);
		if(n == errSecUserCanceled) throw new QuickUnlockCancelledException(); // The keychain asked for the Mac's password
		if(n == errSecItemNotFound || pbValue == null || pbValue.Length != KeySize + StateSize)
			throw new QuickUnlockGoneException(T("The key Touch ID kept for this database isn't in the keychain any more. Enter the master password to set it up again."));
		if(n != errSecSuccess) throw new QuickUnlockException(T("The keychain didn't give the key back (error {0}). Enter the master password.", n));
		try
		{
			if(!CryptographicOperations.FixedTimeEquals(pbValue.AsSpan(KeySize), pbState))
			{
				DeleteItem(strAccount);
				throw new QuickUnlockGoneException(T("The fingerprints on this Mac have changed since Touch ID unlock was set up. Enter the master password to set it up again."));
			}
			return pbValue.AsSpan(0, KeySize).ToArray();
		}
		finally { CryptographicOperations.ZeroMemory(pbValue); }
	}

	public void Forget(byte[] pbProtected) => DeleteItem(Encoding.UTF8.GetString(pbProtected));

	public void ForgetAll()
	{
		for(int i = 0; i < 1000; ++i)
			if(DeleteItem(null) != errSecSuccess) break; // Until none is left
	}

	// ---- LocalAuthentication ----------------------------------------------

	private static readonly object g_oPrompt = new();

	/// <summary>Runs f with a new LAContext, in an autorelease pool.</summary>
	private static T WithContext<T>(Func<nint, T> f)
	{
		Init();
		nint pPool = objc_autoreleasePoolPush();
		nint ctx = Send(Send(objc_getClass("LAContext"), Sel("alloc")), Sel("init"));
		try
		{
			if(ctx == 0) throw new QuickUnlockException(NotAvailableText);
			return f(ctx);
		}
		finally
		{
			if(ctx != 0) Send(ctx, Sel("release"));
			objc_autoreleasePoolPop(pPool);
		}
	}

	private static (bool, long) CanEvaluate(nint ctx)
	{
		bool b = SendCanEvaluate(ctx, Sel("canEvaluatePolicy:error:"), LAPolicyDeviceOwnerAuthenticationWithBiometrics, out nint pError) != 0;
		return (b, b || pError == 0 ? 0 : SendLong(pError, Sel("code")));
	}

	/// <summary>Asks for a finger; returns once one is recognised, else throws.</summary>
	private static void Evaluate(nint ctx, string strReason)
	{
		(bool bCan, long nCant) = CanEvaluate(ctx);
		if(!bCan) throw NotReady(nCant);

		// The dialog's other button: back to the master password
		nint pFallback = CFString(T("Enter Master Password"));
		nint pReason = CFString(strReason);
		var tcs = new TaskCompletionSource<(bool, long)>(TaskCreationOptions.RunContinuationsAsynchronously);
		GCHandle gh = GCHandle.Alloc(tcs);
		try
		{
			SendSetObject(ctx, Sel("setLocalizedFallbackTitle:"), pFallback);
			lock(g_oPrompt) // One prompt at a time
			{
				SendEvaluate(ctx, Sel("evaluatePolicy:localizedReason:reply:"), LAPolicyDeviceOwnerAuthenticationWithBiometrics,
					pReason, MakeReplyBlock(GCHandle.ToIntPtr(gh)));
				if(!tcs.Task.Wait(TimeSpan.FromMinutes(5)))
				{
					SendVoid(ctx, Sel("invalidate")); // Closes the dialog; the reply comes at once
					tcs.Task.Wait(TimeSpan.FromSeconds(10));
				}
			}
		}
		finally
		{
			CFRelease(pFallback);
			CFRelease(pReason);
		}
		if(!tcs.Task.IsCompleted) throw new QuickUnlockCancelledException(); // gh stays for the reply that never came
		gh.Free();

		(bool bOk, long nError) = tcs.Task.Result;
		if(bOk) return;
		throw nError switch
		{
			LAErrorUserCancel or LAErrorUserFallback or LAErrorSystemCancel or LAErrorAppCancel => new QuickUnlockCancelledException(),
			LAErrorAuthenticationFailed => new QuickUnlockException(T("Touch ID didn't recognise that finger. Try again, or enter the master password.")),
			_ => NotReady(nError)
		};
	}

	/// <summary>A hash of the enrolled fingerprints: changes when one is added or removed.</summary>
	private static byte[] DomainState(nint ctx)
	{
		nint pData = Send(ctx, Sel("evaluatedPolicyDomainState"));
		if(pData == 0) return SHA256.HashData(ReadOnlySpan<byte>.Empty);
		return SHA256.HashData(new ReadOnlySpan<byte>(CFDataGetBytePtr(pData), (int)CFDataGetLength(pData)));
	}

	private static string NotAvailableText => T("Touch ID isn't available on this Mac.");

	private static QuickUnlockException NotReady(long nError) => nError switch
	{
		LAErrorBiometryNotEnrolled => new QuickUnlockException(T("Touch ID isn't set up on this Mac. Add a fingerprint in System Settings › Touch ID & Password, then try again.")),
		LAErrorBiometryLockout => new QuickUnlockException(T("Touch ID is locked after too many tries. Unlock your Mac with its password to use it again, or enter the master password.")),
		LAErrorBiometryNotAvailable => new QuickUnlockException(NotAvailableText),
		_ => new QuickUnlockException(T("Touch ID didn't work (error {0}). Enter the master password.", nError))
	};

	// The reply, a block: void (^)(BOOL success, NSError *error). Made by
	// hand as a global block (never copied or freed by the runtime), with the
	// waiting task after the standard fields.
	[StructLayout(LayoutKind.Sequential)]
	private struct ReplyBlock
	{
		public nint Isa;
		public int Flags;
		public int Reserved;
		public nint Invoke;
		public BlockDescriptor* Descriptor;
		public nint Task; // GCHandle of the TaskCompletionSource
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BlockDescriptor
	{
		public nuint Reserved;
		public nuint Size;
	}

	private const int BLOCK_IS_GLOBAL = 1 << 28;
	private static BlockDescriptor* g_pDescriptor;
	private static nint g_pGlobalBlockClass;

	/// <summary>A few bytes per prompt, never freed: the runtime may still
	/// look at a block after calling it.</summary>
	private static nint MakeReplyBlock(nint pTask)
	{
		var p = (ReplyBlock*)NativeMemory.AllocZeroed((nuint)sizeof(ReplyBlock));
		p->Isa = g_pGlobalBlockClass;
		p->Flags = BLOCK_IS_GLOBAL;
		p->Invoke = (nint)(delegate* unmanaged<ReplyBlock*, byte, nint, void>)&OnReply;
		p->Descriptor = g_pDescriptor;
		p->Task = pTask;
		return (nint)p;
	}

	[UnmanagedCallersOnly]
	private static void OnReply(ReplyBlock* pBlock, byte bSuccess, nint pError)
	{
		try
		{
			long nCode = bSuccess == 0 && pError != 0 ? SendLong(pError, Sel("code")) : 0;
			if(GCHandle.FromIntPtr(pBlock->Task).Target is TaskCompletionSource<(bool, long)> tcs)
				tcs.TrySetResult((bSuccess != 0, nCode));
		}
		catch(Exception) { } // Nothing may escape into the system's thread
	}

	private static readonly object g_oInit = new();
	private static bool g_bInit;

	private static void Init()
	{
		lock(g_oInit)
		{
			if(g_bInit) return;
			NativeLibrary.Load(LocalAuthentication); // Brings in the LAContext class
			// libSystem passes it on from the blocks runtime, which has it itself
			if(!NativeLibrary.TryGetExport(NativeLibrary.Load(LibSystem), "_NSConcreteGlobalBlock", out g_pGlobalBlockClass))
				g_pGlobalBlockClass = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/system/libsystem_blocks.dylib"), "_NSConcreteGlobalBlock");
			g_pDescriptor = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
			g_pDescriptor->Size = (nuint)sizeof(ReplyBlock);
			g_bInit = true;
		}
	}

	private static nint Sel(string strName) => sel_registerName(strName);

	// ---- Keychain ------------------------------------------------------------

	private sealed class SecConstants
	{
		public readonly nint Class, ClassGenericPassword, AttrService, AttrAccount, AttrLabel, ValueData,
			ReturnData, MatchLimit, MatchLimitOne, True, KeyCallBacks, ValueCallBacks;

		public SecConstants()
		{
			nint hSec = NativeLibrary.Load(Security), hCF = NativeLibrary.Load(CoreFoundation);
			nint Get(nint h, string s) => Marshal.ReadIntPtr(NativeLibrary.GetExport(h, s));
			Class = Get(hSec, "kSecClass");
			ClassGenericPassword = Get(hSec, "kSecClassGenericPassword");
			AttrService = Get(hSec, "kSecAttrService");
			AttrAccount = Get(hSec, "kSecAttrAccount");
			AttrLabel = Get(hSec, "kSecAttrLabel");
			ValueData = Get(hSec, "kSecValueData");
			ReturnData = Get(hSec, "kSecReturnData");
			MatchLimit = Get(hSec, "kSecMatchLimit");
			MatchLimitOne = Get(hSec, "kSecMatchLimitOne");
			True = Get(hCF, "kCFBooleanTrue");
			// Structures, passed by address
			KeyCallBacks = NativeLibrary.GetExport(hCF, "kCFTypeDictionaryKeyCallBacks");
			ValueCallBacks = NativeLibrary.GetExport(hCF, "kCFTypeDictionaryValueCallBacks");
		}
	}

	private static readonly Lazy<SecConstants> g_lSec = new(() => new SecConstants());

	/// <summary>A dictionary for SecItem calls; the values made here are released with it.</summary>
	private static nint Query(string? strAccount, params (nint Key, nint Value)[] vMore)
	{
		SecConstants c = g_lSec.Value;
		var lKeys = new List<nint> { c.Class, c.AttrService };
		var lValues = new List<nint> { c.ClassGenericPassword, CFString(Service) };
		var lOwned = new List<nint> { lValues[1] };
		if(strAccount != null)
		{
			lKeys.Add(c.AttrAccount);
			nint pAccount = CFString(strAccount);
			lValues.Add(pAccount);
			lOwned.Add(pAccount);
		}
		foreach((nint k, nint v) in vMore) { lKeys.Add(k); lValues.Add(v); }
		nint[] vKeys = lKeys.ToArray(), vValues = lValues.ToArray();
		nint pDict;
		fixed(nint* pKeys = vKeys)
		fixed(nint* pValues = vValues)
			pDict = CFDictionaryCreate(0, pKeys, pValues, vKeys.Length, c.KeyCallBacks, c.ValueCallBacks);
		foreach(nint p in lOwned) CFRelease(p); // The dictionary holds them now
		return pDict;
	}

	internal static int AddItem(string strAccount, byte[] pbValue)
	{
		SecConstants c = g_lSec.Value;
		nint pData, pLabel = CFString("Lockwren quick unlock");
		fixed(byte* p = pbValue) pData = CFDataCreate(0, p, pbValue.Length);
		nint pQuery = Query(strAccount, (c.ValueData, pData), (c.AttrLabel, pLabel));
		CFRelease(pData);
		CFRelease(pLabel);
		try { return SecItemAdd(pQuery, 0); }
		finally { CFRelease(pQuery); }
	}

	internal static int CopyItem(string strAccount, out byte[]? pbValue)
	{
		SecConstants c = g_lSec.Value;
		pbValue = null;
		nint pQuery = Query(strAccount, (c.ReturnData, c.True), (c.MatchLimit, c.MatchLimitOne));
		try
		{
			int n = SecItemCopyMatching(pQuery, out nint pData);
			if(n != errSecSuccess || pData == 0) return n;
			try { pbValue = new ReadOnlySpan<byte>(CFDataGetBytePtr(pData), (int)CFDataGetLength(pData)).ToArray(); }
			finally { CFRelease(pData); }
			return n;
		}
		finally { CFRelease(pQuery); }
	}

	/// <summary>Deletes one item, or with no account every item of Lockwren's.</summary>
	internal static int DeleteItem(string? strAccount)
	{
		nint pQuery = Query(strAccount);
		try { return SecItemDelete(pQuery); }
		finally { CFRelease(pQuery); }
	}

	private static nint CFString(string str)
	{
		fixed(char* p = str) return CFStringCreateWithCharacters(0, p, str.Length);
	}

	// ---- System libraries ------------------------------------------------------

	[DllImport(LibObjC)] private static extern nint objc_getClass(string strName);
	[DllImport(LibObjC)] private static extern nint sel_registerName(string strName);
	[DllImport(LibObjC)] private static extern nint objc_autoreleasePoolPush();
	[DllImport(LibObjC)] private static extern void objc_autoreleasePoolPop(nint pPool);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint pReceiver, nint pSelector);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern void SendVoid(nint pReceiver, nint pSelector);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern void SendSetObject(nint pReceiver, nint pSelector, nint pValue);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern long SendLong(nint pReceiver, nint pSelector);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern byte SendCanEvaluate(nint pReceiver, nint pSelector, long nPolicy, out nint pError);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern void SendEvaluate(nint pReceiver, nint pSelector, long nPolicy, nint pReason, nint pReply);

	[DllImport(CoreFoundation)] private static extern nint CFStringCreateWithCharacters(nint pAllocator, char* pChars, nint nChars);
	[DllImport(CoreFoundation)] private static extern nint CFDataCreate(nint pAllocator, byte* pBytes, nint nLength);
	[DllImport(CoreFoundation)] private static extern nint CFDataGetLength(nint pData);
	[DllImport(CoreFoundation)] private static extern byte* CFDataGetBytePtr(nint pData);
	[DllImport(CoreFoundation)] private static extern nint CFDictionaryCreate(nint pAllocator, nint* pKeys, nint* pValues, nint nValues, nint pKeyCallBacks, nint pValueCallBacks);
	[DllImport(CoreFoundation)] private static extern void CFRelease(nint p);

	[DllImport(Security)] private static extern int SecItemAdd(nint pAttributes, nint pResult);
	[DllImport(Security)] private static extern int SecItemCopyMatching(nint pQuery, out nint pResult);
	[DllImport(Security)] private static extern int SecItemDelete(nint pQuery);
}
