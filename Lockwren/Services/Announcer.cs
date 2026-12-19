using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Lockwren.Services;

/// <summary>
/// Has screen readers say errors and notices as they appear: any TextBlock
/// with <see cref="AutomationProperties.LiveSettingProperty"/> set (for text
/// that changes only when there's something new to say), and whatever
/// <see cref="Say"/> is given.
/// </summary>
/// <remarks>
/// On Windows, Avalonia's own live regions are said only if the screen reader
/// has already looked at that text, and an error line that was empty never
/// has been: Narrator said nothing. So there the text is sent as a UI
/// Automation notification instead (through a small addition to the bundled
/// Avalonia, see ThirdParty/README.md), and the live setting is taken off, or
/// the screen reader would hear it twice. Elsewhere the live setting is all
/// there is.
/// </remarks>
internal static class Announcer
{
	private static bool g_bStarted;
	private static readonly HashSet<TextBlock> g_hsPending = new();
	// Windows: the live setting each TextBlock was given, before it was taken off
	private static readonly ConditionalWeakTable<TextBlock, object> g_cwtLive = new();

	/// <summary>Each text said, and whether it was important (for the tests).</summary>
	internal static event Action<string, bool>? Said;

	public static void Start()
	{
		if(g_bStarted) return;
		g_bStarted = true;
		if(OperatingSystem.IsWindows())
			AutomationProperties.LiveSettingProperty.Changed.AddClassHandler<TextBlock>((tb, e) =>
			{
				if(e.NewValue is not AutomationLiveSetting ls || ls == AutomationLiveSetting.Off) return;
				g_cwtLive.AddOrUpdate(tb, ls);
				tb.SetValue(AutomationProperties.LiveSettingProperty, AutomationLiveSetting.Off);
			});
		// Text that changes, and text that was there already being shown
		// again (the same error a second time)
		TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((tb, _) => Queue(tb));
		Visual.IsVisibleProperty.Changed.AddClassHandler<TextBlock>((tb, _) => Queue(tb));
	}

	private static AutomationLiveSetting Live(TextBlock tb) =>
		g_cwtLive.TryGetValue(tb, out object? o) ? (AutomationLiveSetting)o : AutomationProperties.GetLiveSetting(tb);

	private static void Queue(TextBlock tb)
	{
		if(Live(tb) == AutomationLiveSetting.Off || !g_hsPending.Add(tb)) return;
		// Once the change is done: setting the text and showing it are often
		// two steps, and should be said once
		Dispatcher.UIThread.Post(() => { g_hsPending.Remove(tb); Say(tb); }, DispatcherPriority.Background);
	}

	private static void Say(TextBlock tb)
	{
		if(tb.IsEffectivelyVisible && tb.Text is string strText)
			Say(tb, strText, Live(tb) == AutomationLiveSetting.Assertive);
	}

	/// <summary>Has screen readers say this now. Important text (an error)
	/// interrupts whatever they're saying.</summary>
	/// <param name="c">What it's about, such as the notice's text.</param>
	public static void Say(Control c, string strText, bool bImportant)
	{
		strText = strText.Trim();
		if(strText.Length == 0) return;
		Said?.Invoke(strText, bImportant);
		if(OperatingSystem.IsWindows() && TopLevel.GetTopLevel(c) != null) Notify(c, strText, bImportant);
	}

	// Apart, so other systems never load the Windows-only assembly
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Notify(Control c, string strText, bool bImportant) =>
		Avalonia.Win32.Automation.Announcements.Notify(ControlAutomationPeer.CreatePeerForElement(c), strText, bImportant,
			bImportant ? "Lockwren.Error" : "Lockwren.Notice");
}
