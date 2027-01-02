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
			// An object of a class made here, whose one method is OnNotification
			nint pClass = objc_allocateClassPair(objc_getClass("NSObject"), "LockwrenSessionObserver", 0);
			class_addMethod(pClass, Sel("lockwrenLeft:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnNotification, "v@:@");
			objc_registerClassPair(pClass);
			nint pObserver = Send(Send(pClass, Sel("alloc")), Sel("init")); // Kept for as long as Lockwren runs

			// Locking is told to every app as a distributed notification. macOS
			// holds those back from an app that isn't in front (as Lockwren
			// usually isn't when the screen is locked) unless asked not to
			nint pDistributed = Send(objc_getClass("NSDistributedNotificationCenter"), Sel("defaultCenter"));
			SendObserveDistributed(pDistributed, Sel("addObserver:selector:name:object:suspensionBehavior:"), pObserver,
				Sel("lockwrenLeft:"), NSString(ScreenLocked), 0, 4); // NSNotificationSuspensionBehaviorDeliverImmediately
			// Sleep and user switching: NSWorkspace's own centre
			nint pWorkspace = Send(Send(objc_getClass("NSWorkspace"), Sel("sharedWorkspace")), Sel("notificationCenter"));
			foreach(string str in new[] { WillSleep, ScreensDidSleep, SessionResigned })
				SendObserve(pWorkspace, Sel("addObserver:selector:name:object:"), pObserver, Sel("lockwrenLeft:"), NSString(str), 0);
		}
		finally { objc_autoreleasePoolPop(pPool); }
	}

	/// <summary>Posts one of the notifications, as macOS would (for the tests).</summary>
	internal static void PostSessionNotification(string strName)
	{
		nint pPool = objc_autoreleasePoolPush();
		try
		{
			if(strName == ScreenLocked)
				SendPost4(Send(objc_getClass("NSDistributedNotificationCenter"), Sel("defaultCenter")),
					Sel("postNotificationName:object:userInfo:deliverImmediately:"), NSString(strName), 0, 0, 1);
			else
				SendPost(Send(Send(objc_getClass("NSWorkspace"), Sel("sharedWorkspace")), Sel("notificationCenter")),
					Sel("postNotificationName:object:"), NSString(strName), 0);
		}
		finally { objc_autoreleasePoolPop(pPool); }
	}

	[UnmanagedCallersOnly]
	private static void OnNotification(nint pSelf, nint pCmd, nint pNotification)
	{
		try
		{
			nint pName = Send(pNotification, Sel("name"));
			string strName = Marshal.PtrToStringUTF8(Send(pName, Sel("UTF8String"))) ?? string.Empty;
			g_aLeaving?.Invoke(strName);
		}
		catch(Exception) { } // Nothing may escape into the system's thread
	}

	[DllImport(LibObjC)] private static extern nint objc_allocateClassPair(nint pSuper, string strName, nint nExtra);
	[DllImport(LibObjC)] private static extern void objc_registerClassPair(nint pClass);
	[DllImport(LibObjC)] private static extern byte class_addMethod(nint pClass, nint pSelector, nint pImp, string strTypes);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void SendObserve(nint pReceiver, nint pSelector, nint pObserver, nint pAction, nint pName, nint pObject);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void SendObserveDistributed(nint pReceiver, nint pSelector, nint pObserver, nint pAction, nint pName, nint pObject, nuint nSuspension);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void SendPost(nint pReceiver, nint pSelector, nint pName, nint pObject);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern void SendPost4(nint pReceiver, nint pSelector, nint pName, nint pObject, nint pUserInfo, byte bImmediately);
}
