using Avalonia;
using Lockwren.Services;

namespace Lockwren;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args)
	{
		if(OperatingSystem.IsWindows()) SystemLibraries.Protect();
		// Run by the Windows uninstaller, with no window
		if(args is ["--unregister-browsers"]) { BrowserRegistration.Unregister(); return; }
#if LOCKWREN_STORE
		if(OperatingSystem.IsWindows()) Task.Run(StoreSpike.Run); // An experiment, not to ship (StoreSpike.cs)
#endif
		// Temporary files that saves cut short by a crash left behind
		Task.Run(KeePassLib.Serialization.FileTransactionEx.ClearOld);
		BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
	}

	// Also used by the visual designer and the headless UI tests
	public static AppBuilder BuildAvaloniaApp()
	{
		PasswordStrength.LoadCommonPasswords();
		AppBuilder b = AppBuilder.Configure<App>()
			.UsePlatformDetect()
			// The session manager's address can name another computer
			.With(new X11PlatformOptions { EnableSessionManagement = false });
#if DEBUG
		b = b.LogToTrace(); // Binding errors can quote what's on screen: not in releases
#endif
		return b;
	}
}
