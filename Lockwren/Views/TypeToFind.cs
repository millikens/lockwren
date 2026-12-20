using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;

namespace Lockwren.Views;

/// <summary>Typing in a list moves to the row that starts with what's typed,
/// as in Windows' own lists. Letters typed within a second of each other make
/// one word, searched for from the row that's chosen; the same letter typed
/// again moves on to the next row starting with it, wrapping round at the
/// end. The row found is chosen and given the focus, so screen readers say it
/// and the arrow keys go on from it.</summary>
internal static class TypeToFind
{
	private sealed class Typed
	{
		public string Text = string.Empty, First = string.Empty;
		public bool OneLetter;
		public long LastMs;
	}

	private const long PauseMs = 1000;
	private static readonly ConditionalWeakTable<ListBox, Typed> g_typed = new();

	/// <param name="getText">A row's text, or null for a row that can't be
	/// chosen, such as a heading. Without it, the row's ToString().</param>
	public static void Attach(ListBox list, Func<object?, string?>? getText = null)
	{
		Func<object?, string?> f = getText ?? (o => o?.ToString());
		list.AddHandler(InputElement.TextInputEvent, (_, e) => OnTextInput(list, e, f));
	}

	/// <summary>For lists whose rows are panels: the first line's text.</summary>
	public static string? FirstLine(object? o) =>
		o is Panel p && p.Children.Count > 0 && p.Children[0] is TextBlock tb ? tb.Text : null;

	private static void OnTextInput(ListBox list, TextInputEventArgs e, Func<object?, string?> getText)
	{
		if(e.Handled || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;

		Typed t = g_typed.GetOrCreateValue(list);
		long lNow = Environment.TickCount64;
		if(lNow - t.LastMs > PauseMs) t.Text = string.Empty;
		if(t.Text.Length == 0)
		{
			if(string.IsNullOrWhiteSpace(e.Text)) return; // A space on its own is the list's
			t.First = e.Text;
			t.OneLetter = true;
		}
		else if(!string.Equals(e.Text, t.First, StringComparison.CurrentCultureIgnoreCase)) t.OneLetter = false;
		t.Text += e.Text;
		t.LastMs = lNow;
		e.Handled = true;

		var lRows = new List<string?>(list.ItemCount);
		foreach(object? o in list.Items) lRows.Add(getText(o));
		int i = t.OneLetter ? Find(lRows, list.SelectedIndex, t.First, true) : Find(lRows, list.SelectedIndex, t.Text, false);
		if(i < 0 || i == list.SelectedIndex) return;

		list.SelectedIndex = i;
		list.ScrollIntoView(i);
		(list.ContainerFromIndex(i) as Control)?.Focus(NavigationMethod.Directional);
	}

	/// <summary>The row starting with strTyped, looking from the current row
	/// (or the one after it) and wrapping round; -1 if there's none.</summary>
	internal static int Find(IReadOnlyList<string?> lRows, int iCurrent, string strTyped, bool bAfterCurrent)
	{
		int n = lRows.Count;
		if(n == 0 || strTyped.Length == 0) return -1;
		int iFrom = Math.Clamp(bAfterCurrent ? iCurrent + 1 : iCurrent, 0, n);
		CompareInfo ci = CultureInfo.CurrentCulture.CompareInfo;
		for(int k = 0; k < n; ++k)
		{
			int i = (iFrom + k) % n;
			if(lRows[i] is string s && ci.IsPrefix(s, strTyped, CompareOptions.IgnoreCase)) return i;
		}
		return -1;
	}
}
