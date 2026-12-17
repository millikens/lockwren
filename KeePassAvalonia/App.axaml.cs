using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using KeePassAvalonia.Services;

namespace KeePassAvalonia;

public partial class App : Application
{
	public override void Initialize() => AvaloniaXamlLoader.Load(this);

	public override void OnFrameworkInitializationCompleted()
	{
		if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			SecureClipboard.RouteTextBoxes();

			// Command line: [database.kdbx] [--theme=system|light|dark]
			AppSettings s = AppSettings.Load();
			string? strTheme = s.Theme;
			string? strPath = null;
			foreach(string strArg in desktop.Args ?? Array.Empty<string>())
			{
				if(strArg.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase)) strTheme = strArg[8..];
				else if(!strArg.StartsWith("-")) strPath = strArg;
			}

			RequestedThemeVariant = strTheme?.ToLowerInvariant() switch
			{
				"light" => ThemeVariant.Light,
				"dark" => ThemeVariant.Dark,
				_ => ThemeVariant.Default // Follow the OS
			};

			desktop.MainWindow = new MainWindow(s, strPath);
		}

		base.OnFrameworkInitializationCompleted();
	}
}
