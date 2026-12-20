using System.Runtime.InteropServices;

namespace Lockwren.Services;

internal static partial class MacNative
{
	/// <summary>What says the user has left: the screen locked, the Mac
	/// going to sleep, its displays going to sleep, or another user switched
	/// to (fast user switching).</summary>
	internal const string ScreenLocked = "com.apple.screenIsLocked", WillSleep = "NSWorkspaceWillSleepNotification",
		ScreensDidSleep = "NSWorkspaceScreensDidSleepNotification", SessionResigned = "NSWorkspaceSessionDidResignActiveNotification";

	private static Action<string>? g_aLeaving;
	private static bool g_bWatching;

	/// <summary>Calls aLeaving (on the system's thread; post it on) with the
	/// notification's name whenever the user leaves the Mac. Once only.</summary>
	public static unsafe void WatchSession(Action<string> aLeaving)
	{
		g_aLeaving = aLeaving;
		if(g_bWatching) return;
		g_bWatching = true;

		nint pPool = objc_autoreleasePoolPush();
		try
		{
			nint pBlock = MakeNotificationBlock();
			// Locking is told to every app as a distributed notification;
			// sleep and user switching by NSWorkspace's own centre
			nint pDistributed = Send(objc_getClass("NSDistributedNotificationCenter"), Sel("defaultCenter"));
			nint pWorkspace = Send(Send(objc_getClass("NSWorkspace"), Sel("sharedWorkspace")), Sel("notificationCenter"));
			Observe(pDistributed, ScreenLocked, pBlock);
			foreach(string str in new[] { WillSleep, ScreensDidSleep, SessionResigned }) Observe(pWorkspace, str, pBlock);
		}
		finally { objc_autoreleasePoolPop(pPool); }
	}

	/// <summary>Posts one of the notifications, as macOS would (for the tests).</summary>
	internal static void PostSessionNotification(string strName)
	{
		nint pPool = objc_autoreleasePoolPush();
		try
		{
			nint pCenter = strName == ScreenLocked
				? Send(objc_getClass("NSDistributedNotificationCenter"), Sel("defaultCenter"))
				: Send(Send(objc_getClass("NSWorkspace"), Sel("sharedWorkspace")), Sel("notificationCenter"));
			// The distributed one comes back through the run loop; deliver it at once
			if(strName == ScreenLocked) SendPost4(pCenter, Sel("postNotificationName:object:userInfo:deliverImmediately:"), NSString(strName), 0, 0, 1);
			else SendPost(pCenter, Sel("postNotificationName:object:"), NSString(strName), 0);
		}
		finally { objc_autoreleasePoolPop(pPool); }
	}

	private static void Observe(nint pCenter, string strName, nint pBlock)
	{
		// The observer token is kept by the centre for as long as Lockwren runs
		_ = SendObserve(pCenter, Sel("addObserverForName:object:queue:usingBlock:"), NSString(strName), 0, 0, pBlock);
	}

	// The handler, a block: void (^)(NSNotification *). A global block, like
	// MacTouchId's reply, so the centre's copy of it is the same block.
	[StructLayout(LayoutKind.Sequential)]
	private unsafe struct NotificationBlock
	{
		public nint Isa;
		public int Flags;
		public int Reserved;
		public nint Invoke;
		public BlockDescriptor* Descriptor;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BlockDescriptor
	{
		public nuint Reserved;
		public nuint Size;
	}

	private static unsafe nint MakeNotificationBlock()
	{
		if(!NativeLibrary.TryGetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock", out nint pClass))
			pClass = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/system/libsystem_blocks.dylib"), "_NSConcreteGlobalBlock");
		var pDescriptor = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
		pDescriptor->Size = (nuint)sizeof(NotificationBlock);
		var p = (NotificationBlock*)NativeMemory.AllocZeroed((nuint)sizeof(NotificationBlock));
		p->Isa = pClass;
		p->Flags = 1 << 28; // BLOCK_IS_GLOBAL
		p->Invoke = (nint)(delegate* unmanaged<NotificationBlock*, nint, void>)&OnNotification;
		p->Descriptor = pDescriptor;
		return (nint)p; // Never freed: it's in use for as long as Lockwren runs
	}

	[UnmanagedCallersOnly]
	private static unsafe void OnNotification(NotificationBlock* pBlock, nint pNotification)
	{
		try
		{
			nint pName = Send(pNotification, Sel("name"));
			string strName = Marshal.PtrToStringUTF8(Send(pName, Sel("UTF8String"))) ?? string.Empty;
			g_aLeaving?.Invoke(strName);
		}
		catch(Exception) { } // Nothing may escape into the system's thread
	}

	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern nint SendObserve(nint pReceiver, nint pSelector, nint pName, nint pObject, nint pQueue, nint pBlock);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void SendPost(nint pReceiver, nint pSelector, nint pName, nint pObject);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void SendPost4(nint pReceiver, nint pSelector, nint pName, nint pObject, nint pUserInfo, byte bImmediately);
}
