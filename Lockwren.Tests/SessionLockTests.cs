using Lockwren;
using Lockwren.ViewModels;
using Lockwren.Services;
using Tmds.DBus.Protocol;

// Locking with the computer on a Mac and on Linux: the same notifications
// and D-Bus signals the system sends, sent here, lock an open database.
internal static partial class Program
{
	private static async Task MacLocksWithSystem()
	{
		if(!OperatingSystem.IsMacOS()) throw new SkipException("macOS only");
		// Each one, and all that didn't lock said together
		var lMissed = new List<string>();
		foreach(string strName in new[] { MacNative.WillSleep, MacNative.ScreensDidSleep, MacNative.SessionResigned, MacNative.ScreenLocked })
		{
			try { await LocksOn(strName, () => MacNative.PostSessionNotification(strName)); }
			catch(TestException) { lMissed.Add(strName); }
		}
		Check(lMissed.Count == 0, "not locked on " + string.Join(", ", lMissed));
		await StaysOpenWhenOff(() => MacNative.PostSessionNotification(MacNative.ScreensDidSleep));
	}

	private static async Task LinuxLocksWithSystem()
	{
		if(!OperatingSystem.IsLinux()) throw new SkipException("Linux only");
		if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")))
			throw new SkipException("no D-Bus session bus");

		// What Lockwren hears, on a bus of its own; the signals come from another
		var lHeard = new List<string>();
		using var listen = new DBusConnection(DBusAddress.Session!);
		using var send = new DBusConnection(DBusAddress.Session!);
		await send.ConnectAsync();
		// The session bus stands in for the system's too: logind isn't on it,
		// so only sleep is heard from there (as on a system without logind)
		await LinuxSession.WatchAsync(s => { lock(lHeard) lHeard.Add(s); }, listen, listen);

		async Task<string> Heard(string strPath, string strIface, string strMember, bool b)
		{
			lock(lHeard) lHeard.Clear();
			MessageWriter w = send.GetMessageWriter();
			w.WriteSignalHeader(path: strPath, @interface: strIface, member: strMember, signature: "b");
			w.WriteBool(b);
			Check(send.TrySendMessage(w.CreateMessage()), "couldn't send " + strMember);
			// Heard within 3 seconds; for what mustn't be heard, half a second
			for(int i = 0; i < (b ? 60 : 10); ++i)
			{
				await Task.Delay(50);
				lock(lHeard) if(lHeard.Count > 0) break;
			}
			lock(lHeard) return string.Join(",", lHeard);
		}

		Check(await Heard("/org/freedesktop/login1", "org.freedesktop.login1.Manager", "PrepareForSleep", true) == "sleep", "going to sleep not heard");
		Check(await Heard("/org/freedesktop/login1", "org.freedesktop.login1.Manager", "PrepareForSleep", false) == "", "waking up taken for leaving");
		Check(await Heard("/org/gnome/ScreenSaver", "org.gnome.ScreenSaver", "ActiveChanged", true) == "screensaver", "GNOME's screensaver not heard");
		Check(await Heard("/ScreenSaver", "org.freedesktop.ScreenSaver", "ActiveChanged", true) == "screensaver", "the freedesktop screensaver not heard");
		Check(await Heard("/org/gnome/ScreenSaver", "org.gnome.ScreenSaver", "ActiveChanged", false) == "", "the screensaver ending taken for leaving");

		// And an open database locks on what Lockwren hears
		using var listen2 = new DBusConnection(DBusAddress.Session!);
		await LocksOn("the screensaver", () => _ = Heard("/org/gnome/ScreenSaver", "org.gnome.ScreenSaver", "ActiveChanged", true),
			w => LinuxSession.WatchAsync(s => Avalonia.Threading.Dispatcher.UIThread.Post(() => Call(w, "LeftBySystem")), listen2, listen2));
	}

	/// <summary>An open database is covered by the lock screen after aLeave.</summary>
	private static async Task LocksOn(string strWhat, Action aLeave, Func<MainWindow, Task>? fWatch = null)
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("system-lock"));
		try
		{
			if(fWatch != null) await fWatch(w); // Listening before anything is sent
			Check(vm.Database.IsOpen && Field(w, "m_cover") == null, "locked already");
			aLeave();
			// Covered at once, and closed once everything is saved
			for(int i = 0; i < 60 && vm.Database.IsOpen && Field(w, "m_cover") == null; ++i) await Task.Delay(50);
			Check(!vm.Database.IsOpen || Field(w, "m_cover") != null, "not locked on " + strWhat);
		}
		finally { await CloseWindow(w); }
	}

	/// <summary>With the setting off, nothing locks.</summary>
	private static async Task StaysOpenWhenOff(Action aLeave)
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("system-lock-off"));
		try
		{
			((AppSettings)Field(w, "m_settings")!).LockWithSystem = false;
			aLeave();
			await Task.Delay(500);
			Check(vm.Database.IsOpen && Field(w, "m_cover") == null, "locked with the setting off");
		}
		finally { await CloseWindow(w); }
	}
}
