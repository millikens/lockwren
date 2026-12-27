using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;

// Opens every window and dialog the screenshots show, in every language, and
// checks each for text that's cut off, controls off the window, a dialog too
// big for a small laptop screen, controls Tab can't reach and controls a
// screen reader has no name for:
//   Lockwren.Tests --check-layout          every language
//   Lockwren.Tests --check-layout=de,fi    just these
// Nothing is saved; everything shown is the made-up sample database.
internal static partial class Program
{
	// While set, Render checks the window instead of saving a picture
	private static List<string>? g_lLayout;

	// A 1366 × 768 laptop screen at 125%, less the taskbar, in window units:
	// no dialog may be bigger
	private const double ScreenWidth = 1093, ScreenHeight = 576;
	// The main window at its smallest (MinWidth and MinHeight in
	// MainWindow.axaml), which also fits test machines' 1024 × 768 screens:
	// a window asked to be bigger than the screen is made smaller by the
	// system, but laid out at the size asked for
	private const double SmallWidth = 960, SmallHeight = 600;

	private static async Task CheckLayouts(string strLangs)
	{
		string[] vLangs = strLangs.Length == 0 ? Lang.Languages.Select(l => l.Code).ToArray() :
			strLangs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
		MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((m, _) => g_lastMenu = m);
		foreach(string strLang in vLangs)
		{
			if(!Lang.Languages.Any(l => l.Code == strLang)) { Console.WriteLine($"FAIL  {strLang}: no such language"); g_nFailed++; continue; }
			Lang.Load(strLang);
			g_lLayout = new List<string>();
			foreach((string strName, Func<Task> f) in LayoutShots())
			{
				try { await f(); }
				catch(Exception ex) { g_lLayout.Add($"{strName}: didn't open: {ex.GetType().Name}: {ex.Message}"); }
				CloseAll();
				await Task.Delay(100);
			}
			if(g_lLayout.Count == 0) { Console.WriteLine($"ok    {strLang}"); g_nPassed++; }
			else
			{
				Console.WriteLine($"FAIL  {strLang}: {g_lLayout.Count} problem(s)");
				foreach(string s in g_lLayout) Console.WriteLine("        " + s);
				g_nFailed++;
			}
		}
		g_lLayout = null;
		Lang.Load("en");
	}

	/// <summary>The screenshots' windows, less the dark copy, plus the main
	/// window on a small screen.</summary>
	private static IEnumerable<(string, Func<Task>)> LayoutShots()
	{
		foreach((string strName, Func<Task> f) in Shots())
			if(strName != "main window, dark") yield return (strName, f);
		yield return ("icon menu", async () =>
		{
			using Disposer brands = MadeUpBrands();
			BrandLogos.Keep(new Dictionary<string, BrandLogos.Logo> { ["circle"] = Logo(CirclePath), ["square"] = Logo(SquarePath) });
			(MainWindow w, DatabaseViewModel vm) = await OpenSample();
			Select(vm, "First Example Bank");
			BeginEdit(w);
			var b = Find<Button>(Find<Lockwren.Views.EntryPanel>((Control)Host(w)!, "DetailsPanel"), "IconButton");
			b.Flyout!.ShowAt(b);
			await Settle();
			await Render(w, "icon-menu", null, new[] { PopupOf(b.Flyout) });
			b.Flyout.Hide();
			_ = Lockwren.Views.IconPickDialog.ShowAsync(w);
			Window d = await Dialog(w);
			d.GetVisualDescendants().OfType<TextBox>().Single().Text = "c";
			await Render(d, "icon-pick");
		});
		yield return ("main window, small screen", async () =>
		{
			(MainWindow w, DatabaseViewModel vm) = await OpenSample(SmallHeight);
			w.Width = SmallWidth;
			Select(vm, "First Example Bank");
			await Render(w, "main-window-small");
		});
	}

	/// <summary>Everything one window or menu is checked for.</summary>
	private static void CheckLayout(TopLevel tl, string strShot)
	{
		void Add(string s) => g_lLayout!.Add($"{strShot}: {s}");
		foreach(string s in Clipped(tl)) Add(s);

		if(tl is Window d && d is not MainWindow && (d.Bounds.Width > ScreenWidth + 0.5 || d.Bounds.Height > ScreenHeight + 0.5))
			Add($"too big for a small screen: {d.Bounds.Width:0} × {d.Bounds.Height:0}, room for {ScreenWidth:0} × {ScreenHeight:0}");

		List<Control> lControls = Interactive(tl).ToList();
		// Menus are used with the arrow keys, not Tab; a list's items with the arrows once Tab is in the list
		List<IInputElement> lReached = tl is Window ? TabOrder(tl) : new List<IInputElement>();
		foreach(Control c in lControls)
		{
			AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(c);
			// Faded out until it's needed, such as Save while not editing
			if(Faded(c, tl))
			{
				if(peer.IsControlElement()) Add($"a screen reader finds the hidden {Describe(c)}");
				continue;
			}
			if(tl is Window && c is not ListBoxItem && !lReached.Any(r => r == c || (r is Visual v && c.IsVisualAncestorOf(v))))
				Add($"Tab doesn't reach {Describe(c)}");
			string strName = peer.GetName();
			if(string.IsNullOrWhiteSpace(strName))
				Add($"no name for screen readers: {Describe(c)}");
			// An item with no text of its own is read out by its type's name
			else if(strName.StartsWith("Lockwren.", StringComparison.Ordinal) || strName.StartsWith("Avalonia.", StringComparison.Ordinal) ||
				strName.StartsWith("System.", StringComparison.Ordinal))
				Add($"screen readers hear \"{strName}\" for {Describe(c)}");
		}
	}

	private static bool Faded(Control c, TopLevel tl)
	{
		for(Visual? v = c; v != null && v != tl; v = v.GetVisualParent())
			if(v.Opacity == 0) return true;
		return false;
	}

	/// <summary>The controls someone uses: not a control's own parts (such as
	/// a scroll bar's arrows), and not hidden or switched off.</summary>
	private static IEnumerable<Control> Interactive(TopLevel tl) =>
		tl.GetVisualDescendants().OfType<Control>().Where(c =>
			c is Button or TextBox or ComboBox or ListBox or ListBoxItem or Slider or NumericUpDown or TreeView or MenuItem &&
			c.TemplatedParent == null && c.IsEffectivelyVisible && c.IsEffectivelyEnabled &&
			c.Bounds.Width > 0 && c.Bounds.Height > 0);

	/// <summary>Where Tab goes, from the window's start until it comes round
	/// again.</summary>
	private static List<IInputElement> TabOrder(TopLevel tl)
	{
		var l = new List<IInputElement>();
		IFocusManager fm = tl.FocusManager ?? throw new TestException("no focus manager");
		IInputElement? e = FocusManager.FindFirstFocusableElement(tl);
		while(e != null && !l.Contains(e) && l.Count < 400)
		{
			l.Add(e);
			e = fm.FindNextElement(NavigationDirection.Next, new FindNextElementOptions { FocusedElement = e });
		}
		return l;
	}

	private static string Describe(Control c)
	{
		string strWhat = c.GetType().Name;
		if(!string.IsNullOrEmpty(c.Name)) strWhat += " " + c.Name;
		string? strText = (c as ContentControl)?.Content as string ?? (c as HeaderedSelectingItemsControl)?.Header as string ??
			(c as MenuItem)?.Header as string ?? (c as TextBox)?.PlaceholderText ?? (ToolTip.GetTip(c) as string);
		return strText is null ? strWhat : $"{strWhat} \"{strText}\"";
	}
}
