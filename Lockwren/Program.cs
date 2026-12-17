using Avalonia;
using Lockwren.Services;

namespace Lockwren;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args)
	{
		if(OperatingSystem.IsWindows()) SystemLibraries.Protect();
		BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
	}

	// Also used by the visual designer and the headless UI tests
	public static AppBuilder BuildAvaloniaApp() =>
		AppBuilder.Configure<App>()
			.UsePlatformDetect()
			// The session manager's address can name another computer
			.With(new X11PlatformOptions { EnableSessionManagement = false })
			.LogToTrace();
}
