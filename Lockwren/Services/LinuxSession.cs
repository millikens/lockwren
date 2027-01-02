using System.Runtime.Versioning;
using Tmds.DBus.Protocol;

namespace Lockwren.Services;

/// <summary>Reports when the user leaves a Linux desktop: the screen locked,
/// the computer going to sleep, or another user switched to. It listens on
/// D-Bus to logind (the system's sessions) and to the desktop's screensaver
/// (GNOME's, and the freedesktop one KDE and others have). A signal from
/// anything else on the bus can at worst lock Lockwren, so whoever sends
/// one isn't checked.</summary>
[SupportedOSPlatform("linux")]
internal static class LinuxSession
{
	private const string Login1 = "org.freedesktop.login1", Login1Path = "/org/freedesktop/login1",
		Manager = "org.freedesktop.login1.Manager", Session = "org.freedesktop.login1.Session",
		Properties = "org.freedesktop.DBus.Properties";

	/// <summary>Calls aLeaving, with what happened, whenever the user leaves.
	/// The buses are the system's and the user's unless the tests give others.</summary>
	public static async Task WatchAsync(Action<string> aLeaving, DBusConnection? system = null, DBusConnection? session = null)
	{
		await WatchSystemAsync(aLeaving, system);
		await WatchScreensaverAsync(aLeaving, session);
	}

	private static async Task WatchSystemAsync(Action<string> aLeaving, DBusConnection? c)
	{
		try
		{
			c ??= DBusConnection.System;
			await c.ConnectAsync();
			await c.WatchSignalAsync(null, Login1Path, Manager, "PrepareForSleep", (Message m, object? _) => m.GetBodyReader().ReadBool(),
				(Exception? ex, bool bSleeping) => { if(ex == null && bSleeping) aLeaving("sleep"); }, null, false, ObserverFlags.None);

			// This session: locked (loginctl lock-session, or the desktop's
			// lock screen, which sets LockedHint), or another user switched to
			string strPath = await c.CallMethodAsync(SessionByPid(c), (Message m, object? _) => m.GetBodyReader().ReadObjectPath().ToString());
			await c.WatchSignalAsync(null, strPath, Session, "Lock", (Exception? ex) => { if(ex == null) aLeaving("lock"); }, null, false, ObserverFlags.None);
			await c.WatchSignalAsync(null, strPath, Properties, "PropertiesChanged", ReadChanged,
				(Exception? ex, (string Iface, Dictionary<string, VariantValue> Changed) t) =>
				{
					if(ex != null || t.Iface != Session) return;
					if(t.Changed.TryGetValue("LockedHint", out VariantValue v) && Bool(v) == true) aLeaving("locked");
					else if(t.Changed.TryGetValue("Active", out v) && Bool(v) == false) aLeaving("switched");
				}, null, false, ObserverFlags.None);
		}
		catch(Exception) { } // No logind (some containers): what works, works
	}

	private static async Task WatchScreensaverAsync(Action<string> aLeaving, DBusConnection? c)
	{
		try
		{
			c ??= DBusConnection.Session;
			await c.ConnectAsync();
			foreach(string strIface in new[] { "org.gnome.ScreenSaver", "org.freedesktop.ScreenSaver" })
				await c.WatchSignalAsync(null, null, strIface, "ActiveChanged", (Message m, object? _) => m.GetBodyReader().ReadBool(),
					(Exception? ex, bool bActive) => { if(ex == null && bActive) aLeaving("screensaver"); }, null, false, ObserverFlags.None);
		}
		catch(Exception) { }
	}

	private static MessageBuffer SessionByPid(DBusConnection c)
	{
		MessageWriter w = c.GetMessageWriter();
		w.WriteMethodCallHeader(destination: Login1, path: Login1Path, @interface: Manager, signature: "u", member: "GetSessionByPID");
		w.WriteUInt32((uint)Environment.ProcessId);
		return w.CreateMessage();
	}

	private static (string, Dictionary<string, VariantValue>) ReadChanged(Message m, object? _)
	{
		Reader r = m.GetBodyReader();
		return (r.ReadString(), r.ReadDictionaryOfStringToVariantValue());
	}

	private static bool? Bool(VariantValue v)
	{
		try
		{
			while(v.Type == VariantValueType.Variant) v = v.GetVariantValue();
			return v.GetBool();
		}
		catch(Exception) { return null; }
	}
}
