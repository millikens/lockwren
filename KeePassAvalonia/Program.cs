using Avalonia;

namespace KeePassAvalonia;

internal static class Program
{
	[STAThread]
	public static void Main(string[] args) =>
		BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

	// Also used by the visual designer and the headless UI tests
	public static AppBuilder BuildAvaloniaApp() =>
		AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
