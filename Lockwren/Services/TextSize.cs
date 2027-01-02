using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Tmds.DBus.Protocol;

namespace Lockwren.Services;

/// <summary>Makes text larger without making anything else larger, as
/// Windows' Settings › Accessibility › Text size and GNOME's Large Text do
/// for other apps. Avalonia doesn't follow either, so Lockwren does: every
/// size of text is a resource (KpSize14 and so on, and Fluent's own
/// ControlContentThemeFontSize) set here to its usual size times the
/// factor. The factor is the one chosen in Settings, or the system's.</summary>
internal static class TextSize
{
	/// <summary>The sizes Lockwren uses, each a resource KpSize{n} (12.5 is KpSize12_5).</summary>
	private static readonly double[] g_vSizes = { 11, 12, 12.5, 13, 14, 15, 18, 20, 22, 28, 32 };

	/// <summary>The choices offered in Settings, in percent; 0 follows the system.</summary>
	public static readonly int[] Choices = { 0, 100, 125, 150, 175, 200 };

	/// <summary>The largest factor: what the layout check also runs at.</summary>
	public const double Largest = 2.25; // Windows' Text size goes up to 225%

	private static Application? g_app;
	private static int g_nChosen; // Percent, or 0 for the system's
	private static double g_dSystem = 1;

	/// <summary>Raised when the size of text changes.</summary>
	public static event Action? Changed;

	/// <summary>The factor in use now.</summary>
	public static double Factor { get; private set; } = 1;

	/// <summary>The system's text size, as a factor (1 if it has none).</summary>
	public static double SystemFactor => g_dSystem;

	public static string Key(double dSize) => "KpSize" + dSize.ToString(CultureInfo.InvariantCulture).Replace('.', '_');

	/// <summary>A size of text, as it is now: for text that is set again
	/// whenever it changes, rather than taken from a resource.</summary>
	public static double Px(double dSize) => Math.Round(dSize * Factor, 1);

	/// <summary>Sets the usual sizes, then follows the system's text size,
	/// or the size chosen (percent; 0 for the system's).</summary>
	public static void Start(Application app, int nChosen)
	{
		g_app = app;
		g_nChosen = nChosen;
		g_dSystem = ReadSystem() ?? 1;
		Update();
		Window.IsActiveProperty.Changed.AddClassHandler<Window>((w, _) => { if(w.IsActive) Refresh(); });
		if(OperatingSystem.IsLinux()) _ = WatchGnomeAsync();
	}

	/// <summary>A new choice from Settings (percent; 0 for the system's).</summary>
	public static void Choose(int nChosen)
	{
		g_nChosen = nChosen;
		Update();
	}

	/// <summary>Reads the system's size again: Windows says nothing when it
	/// changes, so this is done as a Lockwren window comes to the front.</summary>
	public static void Refresh()
	{
		if(!OperatingSystem.IsWindows()) return;
		double? d = ReadSystem();
		if(d is double dNew && Math.Abs(dNew - g_dSystem) > 0.001)
		{
			g_dSystem = dNew;
			Update();
		}
	}

	private static void Update() => Apply(g_nChosen > 0 ? g_nChosen / 100.0 : g_dSystem);

	/// <summary>Uses this factor everywhere, now (the tests call it too).</summary>
	public static void Apply(double dFactor)
	{
		Application? app = g_app ?? Application.Current;
		if(app == null) return;
		Factor = Math.Clamp(dFactor, 1, Largest);
		foreach(double d in g_vSizes) app.Resources[Key(d)] = Px(d);
		// Fluent's: windows, menus and popups (14), tooltips (12)
		app.Resources["ControlContentThemeFontSize"] = Px(14);
		app.Resources["ToolTipContentThemeFontSize"] = Px(12);
		Changed?.Invoke();
	}

	private static double? ReadSystem()
	{
		if(OperatingSystem.IsWindows())
		{
			try
			{
				// 100 to 225, or missing at 100
				using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
				if(k?.GetValue("TextScaleFactor") is int n && n >= 100 && n <= 225) return n / 100.0;
				return 1;
			}
			catch(Exception) { return null; }
		}
		return null; // Linux: read over D-Bus once it's there (WatchGnomeAsync)
	}

	// ---- GNOME's Large Text, through the desktop portal ----------------------

	private const string Portal = "org.freedesktop.portal.Desktop", PortalPath = "/org/freedesktop/portal/desktop",
		Settings = "org.freedesktop.portal.Settings", Gnome = "org.gnome.desktop.interface", Key_ = "text-scaling-factor";

	private static async Task WatchGnomeAsync()
	{
		try
		{
			DBusConnection c = DBusConnection.Session;
			await c.ConnectAsync();
			await c.WatchSignalAsync(Portal, PortalPath, Settings, "SettingChanged",
				(Message m, object? _) =>
				{
					Reader r = m.GetBodyReader();
					return (r.ReadString(), r.ReadString(), r.ReadVariantValue());
				},
				(Exception? ex, (string Ns, string Key, VariantValue V) t) =>
				{
					if(ex == null && t.Ns == Gnome && t.Key == Key_) Avalonia.Threading.Dispatcher.UIThread.Post(() => SetSystem(t.V));
				}, null, false, ObserverFlags.None);

			VariantValue v = await c.CallMethodAsync(ReadOne(c), (Message m, object? _) => m.GetBodyReader().ReadVariantValue());
			Avalonia.Threading.Dispatcher.UIThread.Post(() => SetSystem(v));
		}
		catch(Exception) { } // No session bus or no portal: the usual size
	}

	private static MessageBuffer ReadOne(DBusConnection c)
	{
		MessageWriter w = c.GetMessageWriter();
		w.WriteMethodCallHeader(destination: Portal, path: PortalPath, @interface: Settings, signature: "ss", member: "ReadOne");
		w.WriteString(Gnome);
		w.WriteString(Key_);
		return w.CreateMessage();
	}

	private static void SetSystem(VariantValue v)
	{
		try
		{
			while(v.Type == VariantValueType.Variant) v = v.GetVariantValue();
			double d = v.GetDouble();
			if(d >= 1 && d <= 3) { g_dSystem = d; Update(); }
		}
		catch(Exception) { }
	}
}
