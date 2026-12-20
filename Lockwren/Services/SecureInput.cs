using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Lockwren.Services;

/// <summary>While a password is typed, asks the system to keep the typing
/// from other programs: on macOS, Secure Event Input. It's on only while a
/// secret box (class "secret") that can be typed in has focus in the window
/// in front, and off again the moment it doesn't.</summary>
internal static class SecureInput
{
	/// <summary>What switches it on and off; the tests put their own here.</summary>
	internal static Action<bool>? Switch = OperatingSystem.IsMacOS() ? MacSwitch : null;

	private static void MacSwitch(bool bOn)
	{
		if(OperatingSystem.IsMacOS()) MacNative.SetSecureInput(bOn);
	}

	private static TextBox? g_box;
	private static bool g_bOn, g_bStarted;

	/// <summary>Whether it's on now.</summary>
	public static bool IsOn => g_bOn;

	public static void Start()
	{
		if(g_bStarted) return;
		g_bStarted = true;
		InputElement.GotFocusEvent.AddClassHandler<TextBox>((tb, _) => { g_box = tb; Update(); });
		InputElement.LostFocusEvent.AddClassHandler<TextBox>((tb, _) => { if(g_box == tb) g_box = null; Update(); });
		WindowBase.IsActiveProperty.Changed.AddClassHandler<WindowBase>((_, _) => Update());
		TextBox.IsReadOnlyProperty.Changed.AddClassHandler<TextBox>((tb, _) => { if(tb == g_box) Update(); });
		Control.UnloadedEvent.AddClassHandler<TextBox>((tb, _) => { if(tb == g_box) { g_box = null; Update(); } });
		AppDomain.CurrentDomain.ProcessExit += (_, _) => Set(false);
	}

	private static void Update()
	{
		TextBox? tb = g_box;
		Set(tb != null && tb.Classes.Contains("secret") && !tb.IsReadOnly && tb.IsEffectivelyVisible &&
			TopLevel.GetTopLevel(tb) is WindowBase { IsActive: true });
	}

	private static void Set(bool bOn)
	{
		if(bOn == g_bOn) return;
		g_bOn = bOn;
		try { Switch?.Invoke(bOn); }
		catch(Exception) { } // Only extra protection: typing works without it
	}
}
