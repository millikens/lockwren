using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Lockwren.Services;

/// <summary>What Lockwren asks of macOS itself: windows kept out of screen
/// capture, copied passwords kept on this Mac, and typing kept from other
/// programs while a password is entered; and when the Mac is locked or
/// goes to sleep (MacNative.Session.cs).</summary>
[SupportedOSPlatform("macos")]
internal static partial class MacNative
{
	private const string LibObjC = "/usr/lib/libobjc.A.dylib";
	private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";
	private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
	private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

	private const nuint NSWindowSharingNone = 0, NSWindowSharingReadOnly = 1;
	private const nuint NSPasteboardContentsCurrentHostOnly = 1;

	static MacNative() => NativeLibrary.TryLoad(AppKit, out _); // NSPasteboard's home, if nothing loaded it yet

	// ---- Screen capture --------------------------------------------------

	/// <summary>Leaves the window out of screenshots, screen recordings and
	/// screen sharing, or lets them see it again. Some newer capture tools
	/// on recent versions of macOS may still see it.</summary>
	public static void ExcludeFromCapture(TopLevel w, bool bExclude)
	{
		nint pWindow = NSWindow(w);
		if(pWindow != 0) SendNUInt(pWindow, Sel("setSharingType:"), bExclude ? NSWindowSharingNone : NSWindowSharingReadOnly);
	}

	/// <summary>Whether the window is kept out of screen capture; null if
	/// it has no window yet.</summary>
	public static bool? IsExcludedFromCapture(TopLevel w)
	{
		nint pWindow = NSWindow(w);
		return pWindow == 0 ? null : SendGetNUInt(pWindow, Sel("sharingType")) == NSWindowSharingNone;
	}

	private static nint NSWindow(TopLevel w)
	{
		IPlatformHandle? h = w.TryGetPlatformHandle();
		if(h is IMacOSTopLevelPlatformHandle m) return m.NSWindow;
		return h?.HandleDescriptor == "NSWindow" ? h.Handle : 0;
	}

	// ---- Clipboard -------------------------------------------------------

	/// <summary>Puts the text on the clipboard for this Mac only: Universal
	/// Clipboard doesn't send it to a nearby iPhone, iPad or Mac. It's also
	/// marked as a secret (the nspasteboard.org convention), so clipboard
	/// managers that honour that leave it out of their history.</summary>
	public static unsafe bool TrySetClipboardText(string strText)
	{
		nint pPool = objc_autoreleasePoolPush();
		nint pString = 0;
		try
		{
			nint pBoard = Send(objc_getClass("NSPasteboard"), Sel("generalPasteboard"));
			if(pBoard == 0) return false;
			// Empties it, and keeps what's written next on this Mac
			SendNUInt(pBoard, Sel("prepareForNewContentsWithOptions:"), NSPasteboardContentsCurrentHostOnly);
			fixed(char* p = strText) pString = CFStringCreateWithCharacters(0, p, strText.Length);
			if(pString == 0) return false;
			if(SendForType(pBoard, Sel("setString:forType:"), pString, NSString("public.utf8-plain-text")) == 0) return false;
			nint pEmpty = Send(objc_getClass("NSData"), Sel("data"));
			SendForType(pBoard, Sel("setData:forType:"), pEmpty, NSString("org.nspasteboard.ConcealedType"));
			return true;
		}
		catch(Exception) { return false; }
		finally
		{
			if(pString != 0) CFRelease(pString);
			objc_autoreleasePoolPop(pPool);
		}
	}

	/// <summary>Whether what's on the clipboard has this type, such as
	/// org.nspasteboard.ConcealedType.</summary>
	public static bool ClipboardHas(string strType)
	{
		nint pPool = objc_autoreleasePoolPush();
		try
		{
			nint pBoard = Send(objc_getClass("NSPasteboard"), Sel("generalPasteboard"));
			nint pTypes = Send(pBoard, Sel("types"));
			return pTypes != 0 && SendBool(pTypes, Sel("containsObject:"), NSString(strType)) != 0;
		}
		finally { objc_autoreleasePoolPop(pPool); }
	}

	/// <summary>An autoreleased NSString, for the pool around its use.</summary>
	private static nint NSString(string str) => SendUtf8(objc_getClass("NSString"), Sel("stringWithUTF8String:"), str);

	// ---- Secure Event Input ----------------------------------------------

	private static bool g_bSecureInput;

	/// <summary>While on, other programs can't read what's typed (keyloggers,
	/// and any app allowed to watch the keyboard). It's for this app only and
	/// macOS counts each call, so it's switched exactly once each way: left
	/// on, it stops other apps' hotkeys from working.</summary>
	public static void SetSecureInput(bool bOn)
	{
		if(bOn == g_bSecureInput) return;
		g_bSecureInput = bOn;
		if(bOn) EnableSecureEventInput();
		else DisableSecureEventInput();
	}

	/// <summary>Whether Lockwren has asked for Secure Event Input.</summary>
	public static bool IsSecureInputOnByLockwren => g_bSecureInput;

	/// <summary>Whether Secure Event Input is on, here or in another app.</summary>
	public static bool IsSecureInputOn => IsSecureEventInputEnabled() != 0;

	// ---- Interop -----------------------------------------------------------

	private static nint Sel(string strName) => sel_registerName(strName);

	[DllImport(LibObjC)] private static extern nint objc_getClass(string strName);
	[DllImport(LibObjC)] private static extern nint sel_registerName(string strName);
	[DllImport(LibObjC)] private static extern nint objc_autoreleasePoolPush();
	[DllImport(LibObjC)] private static extern void objc_autoreleasePoolPop(nint pPool);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint pReceiver, nint pSelector);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern nint SendNUInt(nint pReceiver, nint pSelector, nuint nValue);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern nuint SendGetNUInt(nint pReceiver, nint pSelector);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern byte SendBool(nint pReceiver, nint pSelector, nint pValue);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")] private static extern byte SendForType(nint pReceiver, nint pSelector, nint pValue, nint pType);
	[DllImport(LibObjC, EntryPoint = "objc_msgSend")]
	private static extern nint SendUtf8(nint pReceiver, nint pSelector, [MarshalAs(UnmanagedType.LPUTF8Str)] string str);

	[DllImport(CoreFoundation)] private static extern unsafe nint CFStringCreateWithCharacters(nint pAllocator, char* pChars, nint nChars);
	[DllImport(CoreFoundation)] private static extern void CFRelease(nint p);

	[DllImport(Carbon)] private static extern int EnableSecureEventInput();
	[DllImport(Carbon)] private static extern int DisableSecureEventInput();
	[DllImport(Carbon)] private static extern byte IsSecureEventInputEnabled();
}
