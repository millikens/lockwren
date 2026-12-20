using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Lockwren.Services;

namespace Lockwren;

public partial class App : Application
{
	public override void Initialize() => AvaloniaXamlLoader.Load(this);

	public override void OnFrameworkInitializationCompleted()
	{
		if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			SecureClipboard.RouteTextBoxes();
			SecureInput.Start();
			HighContrast.Start(this);
			Announcer.Start();

			// Command line: [database.kdbx] [--theme=system|light|dark] [--lang=de]
			AppSettings s = AppSettings.Load();
			TextSize.Start(this, s.TextSize);
			string? strTheme = s.Theme;
			string? strLang = s.Language;
			string? strPath = null;
			foreach(string strArg in desktop.Args ?? Array.Empty<string>())
			{
				if(strArg.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase)) strTheme = strArg[8..];
				else if(strArg.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase)) strLang = strArg[7..];
				else if(!strArg.StartsWith("-")) strPath = strArg;
			}
			// Before any window: text is looked up as it's made
			Lang.Load(Lang.Resolve(strLang, CultureInfo.CurrentUICulture));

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
