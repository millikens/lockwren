using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Lockwren.Services;

/// <summary>The colours of a high contrast theme, as the system names them.</summary>
internal sealed record ContrastColors(Color Window, Color Text, Color Link, Color Disabled,
	Color Highlight, Color HighlightText, Color ButtonFace, Color ButtonText);

/// <summary>With a Windows contrast theme on, Lockwren takes its colours
/// from the theme rather than its own: text, backgrounds, links, selection
/// and disabled text, in every window, and again whenever the theme changes.
/// Avalonia draws everything itself, so without this Windows can't recolour
/// it.</summary>
internal static class HighContrast
{
	private static readonly List<string> g_lKeys = new();
	private static Styles? g_styles;
	private static Application? g_app;

	/// <summary>The colours in use now; null without a contrast theme.</summary>
	public static ContrastColors? Current { get; private set; }

	public static void Start(Application app)
	{
		g_app = app;
		Follow();
		if(app.PlatformSettings != null) app.PlatformSettings.ColorValuesChanged += (_, _) => Follow();
	}

	private static void Follow()
	{
		bool bHigh = g_app?.PlatformSettings?.GetColorValues().ContrastPreference == ColorContrastPreference.High;
		Apply(bHigh && OperatingSystem.IsWindows() ? FromWindows() : null);
	}

	/// <summary>Uses these colours everywhere, or (null) Lockwren's own again.</summary>
	public static void Apply(ContrastColors? c)
	{
		Application? app = g_app ?? Application.Current;
		if(app == null) return;
		Current = c;

		foreach(string strKey in g_lKeys) app.Resources.Remove(strKey);
		g_lKeys.Clear();
		if(g_styles != null) { app.Styles.Remove(g_styles); g_styles = null; }
		FluentTheme? fluent = app.Styles.OfType<FluentTheme>().FirstOrDefault();
		fluent?.Palettes.Clear();
		if(c == null) return;

		if(fluent != null)
		{
			// One each: a palette belongs to one variant
			ColorPaletteResources Palette() => new ColorPaletteResources
			{
				Accent = c.Highlight, ErrorText = c.Text, RegionColor = c.Window,
				AltHigh = c.Window, AltLow = c.Window, AltMedium = c.Window, AltMediumHigh = c.Window, AltMediumLow = c.Window,
				BaseHigh = c.Text, BaseMediumHigh = c.Text, BaseMedium = c.Text, BaseMediumLow = c.Disabled, BaseLow = c.Disabled,
				ChromeAltLow = c.Text, ChromeBlackHigh = c.Text, ChromeBlackMedium = c.Text, ChromeBlackMediumLow = c.Text,
				ChromeBlackLow = c.Disabled, ChromeDisabledHigh = c.Disabled, ChromeDisabledLow = c.Disabled,
				ChromeGray = c.Disabled, ChromeHigh = c.Disabled, ChromeLow = c.Window, ChromeMedium = c.Window,
				ChromeMediumLow = c.Window, ChromeWhite = c.Window,
				ListLow = c.Window, ListMedium = c.Window
			};
			fluent.Palettes[ThemeVariant.Light] = Palette();
			fluent.Palettes[ThemeVariant.Dark] = Palette();
		}

		void Set(Color col, params string[] vKeys)
		{
			foreach(string strKey in vKeys) { app.Resources[strKey] = new SolidColorBrush(col); g_lKeys.Add(strKey); }
		}

		// Lockwren's own colours
		Set(c.Window, "KpWindowBg", "KpPaneBg", "KpChipBg", "KpMonoBg", "KpInfoBg", "KpBadBg", "KpToastBg", "KpBrandBg");
		Set(c.Text, "KpBorder", "KpSubtle", "KpWarn", "KpGood", "KpBad", "KpInfoFg",
			"KpOnBrand", "KpOnBrandSubtle", "KpOnBrandFaint", "KpOnBrandStroke", "KpBrandAccent");
		Set(c.Link, "KpLink");
		Set(c.HighlightText, "KpOnAccent", "KpWarnSelected");

		// Fields and buttons, which Lockwren styles itself
		foreach(string strControl in new[] { "TextControl", "ComboBox", "CalendarDatePicker" })
		{
			Set(c.Window, strControl + "Background", strControl + "BackgroundPointerOver", strControl + "BackgroundPressed",
				strControl + "BackgroundFocused", strControl + "BackgroundDisabled");
			Set(c.Text, strControl + "BorderBrush", strControl + "BorderBrushPointerOver", strControl + "BorderBrushPressed");
			Set(c.Highlight, strControl + "BorderBrushFocused");
			Set(c.Disabled, strControl + "BorderBrushDisabled");
		}
		Set(c.Text, "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused",
			"TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused");
		Set(c.Disabled, "TextControlForegroundDisabled", "TextControlPlaceholderForegroundDisabled");
		Set(c.Highlight, "TextControlSelectionHighlightColor");
		Set(c.ButtonFace, "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed", "ButtonBackgroundDisabled");
		Set(c.ButtonText, "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed",
			"ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed");
		Set(c.Disabled, "ButtonForegroundDisabled", "ButtonBorderBrushDisabled");
		Set(c.Highlight, "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
			"AccentButtonBorderBrush", "AccentButtonBorderBrushPointerOver", "AccentButtonBorderBrushPressed");
		Set(c.HighlightText, "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed");
		Set(c.Window, "AccentButtonBackgroundDisabled");
		Set(c.Disabled, "AccentButtonForegroundDisabled", "AccentButtonBorderBrushDisabled");

		// The selected row: the theme's own highlight, and everything in it
		// (text Lockwren colours itself too) in the highlight's text colour
		Set(c.Highlight, "SystemControlHighlightListAccentLowBrush", "SystemControlHighlightListAccentMediumBrush",
			"SystemControlHighlightListAccentHighBrush");
		IBrush onHighlight = new SolidColorBrush(c.HighlightText);
		g_styles = new Styles
		{
			new Style(x => x.OfType<ListBoxItem>().Class(":selected").Descendant().OfType<TextBlock>())
				{ Setters = { new Setter(TextBlock.ForegroundProperty, onHighlight) } },
			new Style(x => x.OfType<ListBoxItem>().Class(":selected").Descendant().OfType<Avalonia.Controls.Shapes.Path>())
				{ Setters = { new Setter(Avalonia.Controls.Shapes.Shape.StrokeProperty, onHighlight) } },
			// Icons on a switched-on toggle, and on a highlight-coloured button that's off
			new Style(x => x.OfType<ToggleButton>().Class(":checked").Descendant().OfType<Avalonia.Controls.Shapes.Path>().Class("icon"))
				{ Setters = { new Setter(Avalonia.Controls.Shapes.Shape.StrokeProperty, onHighlight) } },
			new Style(x => x.OfType<Button>().Class("accent").Class(":disabled").Descendant().OfType<Avalonia.Controls.Shapes.Path>().Class("icon"))
				{ Setters = { new Setter(Avalonia.Controls.Shapes.Shape.StrokeProperty, new SolidColorBrush(c.Disabled)), new Setter(Visual.OpacityProperty, 1.0) } },
		};
		app.Styles.Add(g_styles);
	}

	// ---- Windows ---------------------------------------------------------

	private const int COLOR_WINDOW = 5, COLOR_WINDOWTEXT = 8, COLOR_HIGHLIGHT = 13, COLOR_HIGHLIGHTTEXT = 14,
		COLOR_BTNFACE = 15, COLOR_GRAYTEXT = 17, COLOR_BTNTEXT = 18, COLOR_HOTLIGHT = 26;

	[DllImport("user32.dll")] private static extern uint GetSysColor(int nIndex);

	private static ContrastColors FromWindows()
	{
		static Color C(int n)
		{
			uint u = GetSysColor(n); // 0x00BBGGRR
			return Color.FromRgb((byte)u, (byte)(u >> 8), (byte)(u >> 16));
		}
		return new ContrastColors(C(COLOR_WINDOW), C(COLOR_WINDOWTEXT), C(COLOR_HOTLIGHT), C(COLOR_GRAYTEXT),
			C(COLOR_HIGHLIGHT), C(COLOR_HIGHLIGHTTEXT), C(COLOR_BTNFACE), C(COLOR_BTNTEXT));
	}
}
