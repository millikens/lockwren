using Android.App;
using Android.Content;
using ColorStateList = Android.Content.Res.ColorStateList;
using UiMode = Android.Content.Res.UiMode;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Graphics.Drawables.Shapes;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using KeePassLib;
using Lockwren.Services;
using APath = Android.Graphics.Path;
using static Android.Views.ViewGroup.LayoutParams;

namespace Lockwren.Droid;

/// <summary>Makes Lockwren's controls in its colors, light or dark as the
/// phone is.</summary>
internal sealed class Ui
{
	private readonly Context m_ctx;
	public readonly bool Dark;
	public readonly Color Back, Panel, Card, Line, Text, Subtle, Warn, Good, Info, InfoText, Link, Brand, OnBrand, IconColor, Disc, Head;

	public Ui(Context ctx)
	{
		m_ctx = ctx;
		Dark = Session.Settings.Theme switch { "Light" => false, "Dark" => true, _ => (ctx.Resources!.Configuration!.UiMode & UiMode.NightMask) == UiMode.NightYes };
		Color C(string strLight, string strDark) => Color.ParseColor(Dark ? strDark : strLight);
		Back = C("#FFFFFF", "#202020"); Panel = C("#F3F3F3", "#2E2E2E"); Card = C("#FFFFFF", "#2E2E2E"); Line = C("#E5E5E5", "#3A3A3A");
		Text = C("#1A1A1A", "#F5F5F5"); Subtle = C("#5F5F5F", "#C5C5C5"); Warn = C("#B54708", "#FFB27A"); Good = C("#0B6B58", "#6CCB9F");
		Info = C("#EBF3FC", "#1A3A52"); InfoText = C("#0C5A9E", "#99DDFF"); Link = C("#0F6CBD", "#60CDFF"); Brand = Link; OnBrand = C("#FFFFFF", "#0B2233");
		IconColor = C("#4A6F96", "#A9D1F7"); Disc = C("#EEF3F8", "#33414E");
		Head = Color.ParseColor("#0F6CBD"); // The top of a screen, with white on it
	}

	public int Dp(double d) => (int)Math.Round(d * m_ctx.Resources!.DisplayMetrics!.Density);

	// ---- Pictures --------------------------------------------------------

	private static readonly Dictionary<string, string> g_icons = new()
	{
		["chev"] = "M6 9l6 6l6 -6", ["search"] = "M3 10a7 7 0 1 0 14 0a7 7 0 1 0 -14 0M21 21l-6 -6", ["plus"] = "M12 5v14M5 12h14", ["dots"] = "M12 5v.01M12 12v.01M12 19v.01",
		["copy"] = "M7 9.667a2.667 2.667 0 0 1 2.667 -2.667h8.666a2.667 2.667 0 0 1 2.667 2.667v8.666a2.667 2.667 0 0 1 -2.667 2.667h-8.666a2.667 2.667 0 0 1 -2.667 -2.667zM4.012 16.737a2 2 0 0 1 -1.012 -1.737v-10c0 -1.1 .9 -2 2 -2h10c.75 0 1.158 .385 1.5 1",
		["eye"] = "M10 12a2 2 0 1 0 4 0a2 2 0 0 0 -4 0M21 12c-2.4 4 -5.4 6 -9 6c-3.6 0 -6.6 -2 -9 -6c2.4 -4 5.4 -6 9 -6c3.6 0 6.6 2 9 6",
		["back"] = "M5 12h14M5 12l6 6M5 12l6 -6", ["pencil"] = "M4 20h4l10.5 -10.5a2.828 2.828 0 1 0 -4 -4l-10.5 10.5v4M13.5 6.5l4 4",
		["folder"] = "M5 4h4l3 3h7a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-11a2 2 0 0 1 2 -2",
		["ext"] = "M12 6h-6a2 2 0 0 0 -2 2v10a2 2 0 0 0 2 2h10a2 2 0 0 0 2 -2v-6M11 13l9 -9M15 4h5v5", ["check"] = "M5 12l5 5l10 -10", ["x"] = "M18 6l-12 12M6 6l12 12",
		["finger"] = "M18.9 7a8 8 0 0 1 1.1 5v1a6 6 0 0 0 .8 3M8 11a4 4 0 0 1 8 0v1a10 10 0 0 0 2 6M12 11v2a14 14 0 0 0 2.5 8M8 15a18 18 0 0 0 1.8 6M4.9 19a22 22 0 0 1 -.9 -7v-1a8 8 0 0 1 12 -6.95",
		["download"] = "M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2 -2v-2M7 11l5 5l5 -5M12 4v12", ["undo"] = "M9 14l-4 -4l4 -4M5 10h11a4 4 0 1 1 0 8h-1",
		["clip"] = "M15 7l-6.5 6.5a1.5 1.5 0 0 0 3 3l6.5 -6.5a3 3 0 0 0 -6 -6l-6.5 6.5a4.5 4.5 0 0 0 9 9l6.5 -6.5",
		["history"] = "M12 8v4l2 2M3.05 11a9 9 0 1 1 .5 4m-.5 5v-5h5", ["sort"] = "M3 9l4 -4l4 4m-4 -4v14M21 15l-4 4l-4 -4m4 4v-14",
		["sliders"] = "M12 6a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M4 6h8M16 6h4M6 12a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M4 12h2M10 12h10M15 18a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M4 18h11M19 18h1",
		["picture"] = "M15 8h.01M3 6a3 3 0 0 1 3 -3h12a3 3 0 0 1 3 3v12a3 3 0 0 1 -3 3h-12a3 3 0 0 1 -3 -3zM3 16l5 -5c.93 -.9 2.07 -.9 3 0l5 5M14 14l1 -1c.93 -.9 2.07 -.9 3 0l3 3",
		["refresh"] = "M20 11a8.1 8.1 0 0 0 -15.5 -2m-.5 -4v4h4M4 13a8.1 8.1 0 0 0 15.5 2m.5 4v-4h-4", ["right"] = "M9 6l6 6l-6 6",
		["list"] = "M9 6h11M9 12h11M9 18h11M5 6v.01M5 12v.01M5 18v.01", ["up"] = "M12 5v14M18 11l-6 -6M6 11l6 -6", ["down"] = "M12 5v14M18 13l-6 6M6 13l6 6",
		["trash"] = "M4 7h16M10 11v6M14 11v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2 -2l1 -12M9 7v-3a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v3"
	};
	private static readonly Dictionary<string, APath> g_paths = new();

	private sealed class Sink(APath p) : SvgPath.ISink
	{
		public void Move(double x, double y) => p.MoveTo((float)x, (float)y);
		public void Line(double x, double y) => p.LineTo((float)x, (float)y);
		public void Curve(double x1, double y1, double x2, double y2, double x, double y) => p.CubicTo((float)x1, (float)y1, (float)x2, (float)y2, (float)x, (float)y);
		public void Close() => p.Close();
	}

	public static APath ParsePath(string str)
	{
		var p = new APath();
		SvgPath.Read(str, new Sink(p));
		return p;
	}

	public Drawable Icon(string strId, double dSize = 24, Color? color = null)
	{
		if(!g_paths.TryGetValue(strId, out APath? p))
			g_paths[strId] = p = ParsePath(g_icons.TryGetValue(strId, out string? str) ? str : GenericIcons.Paths[strId]);
		return Lines(p, dSize, color ?? Text, strId == "dots" ? 3 : 1.75f);
	}

	private Drawable Lines(APath p, double dSize, Color color, float fWidth)
	{
		var d = new ShapeDrawable(new PathShape(p, 24, 24));
		Paint pt = d.Paint!;
		pt.SetStyle(Paint.Style.Stroke); pt.StrokeWidth = fWidth; pt.StrokeCap = Paint.Cap.Round; pt.StrokeJoin = Paint.Join.Round; pt.AntiAlias = true; pt.Color = color;
		d.SetIntrinsicWidth(Dp(dSize)); d.SetIntrinsicHeight(Dp(dSize));
		d.SetBounds(0, 0, Dp(dSize), Dp(dSize));
		return d;
	}

	private Drawable Filled(APath p, double dSize, Color color)
	{
		var d = new ShapeDrawable(new PathShape(p, 24, 24));
		d.Paint!.AntiAlias = true; d.Paint.Color = color;
		d.SetIntrinsicWidth(Dp(dSize)); d.SetIntrinsicHeight(Dp(dSize));
		return d;
	}

	public Drawable Round(Color fill, double dRadius, Color? line = null, double dLine = 1)
	{
		var d = new GradientDrawable();
		d.SetColor(fill); d.SetCornerRadius(Dp(dRadius));
		if(line is Color c) d.SetStroke(Dp(dLine), c);
		return d;
	}

	/// <summary>The top of a screen: a color, round at the bottom.</summary>
	public static Drawable Hero(Color c, float r)
	{
		var d = new GradientDrawable();
		d.SetColor(c); d.SetCornerRadii([0, 0, 0, 0, r, r, r, r]);
		return d;
	}

	private Drawable Press(Drawable? back, double dRadius) =>
		new RippleDrawable(ColorStateList.ValueOf(Color.Argb(38, Text.R, Text.G, Text.B)), back, Round(Color.White, dRadius));

	private static readonly string[] g_letters = ["#6B2FD0", "#0F6CBD", "#0B6B58", "#B54708", "#A4262C", "#5C5148", "#8A2A6B", "#2F5D8A"];

	/// <summary>The color behind a title's first letter.</summary>
	private static Color LetterColor(string str)
	{
		int n = 0;
		foreach(char ch in str) n = (n * 31 + ch) & 0xFFFF;
		return Color.ParseColor(g_letters[n % g_letters.Length]);
	}

	private static string Letter(string str) => str.Length == 0 ? "?" : System.Globalization.StringInfo.GetNextTextElement(str).ToUpperInvariant();

	/// <summary>The colors for an entry's own screen.</summary>
	public EntryColors ColorsFor(EntryIcon? icon, string strTitle) =>
		EntryColors.From(icon?.MainColor ?? LetterColor(strTitle.Trim()).ToArgb(), Dark, Back.ToArgb() & 0xFFFFFF, Card.ToArgb() & 0xFFFFFF);

	/// <summary>The entry's picture for the top of its screen: on a square with
	/// round corners, and in the entry's color if it has none of its own.</summary>
	public View Badge(EntryIcon? icon, string strTitle, double dSize, Color color)
	{
		var f = new FrameLayout(m_ctx) { ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants, LayoutParameters = new LinearLayout.LayoutParams(Dp(dSize), Dp(dSize)) };
		if(icon != null && icon.Lines == null) FillAvatar(f, icon, strTitle, dSize);
		else if(icon != null)
		{
			var i = new ImageView(m_ctx);
			i.SetImageDrawable(Lines(icon.Lines!, dSize * .55, color, 1.75f));
			f.AddView(i, new FrameLayout.LayoutParams(Dp(dSize * .55), Dp(dSize * .55), GravityFlags.Center));
		}
		else
		{
			TextView t = Label(Letter(strTitle.Trim()), 1, color, true);
			t.SetTextSize(Android.Util.ComplexUnitType.Dip, (float)(dSize * .5));
			t.Gravity = GravityFlags.Center;
			f.AddView(t, new FrameLayout.LayoutParams(MatchParent, MatchParent));
		}
		f.Background = Round(icon != null && icon.Lines == null ? icon.Ground : Color.White, dSize / 3);
		return f;
	}

	/// <summary>The entry's picture, or its first letter on a color.</summary>
	public View Avatar(EntryIcon? icon, string strTitle, double dSize = 40)
	{
		var f = new FrameLayout(m_ctx) { ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants };
		FillAvatar(f, icon, strTitle, dSize);
		f.LayoutParameters = new LinearLayout.LayoutParams(Dp(dSize), Dp(dSize));
		return f;
	}

	public void FillAvatar(FrameLayout f, EntryIcon? icon, string strTitle, double dSize)
	{
		f.RemoveAllViews();
		if(icon == null)
		{
			string str = strTitle.Trim();
			f.Background = Round(LetterColor(str), dSize / 3);
			TextView t = Label(Letter(str), 1, Color.White, true);
			t.SetTextSize(Android.Util.ComplexUnitType.Dip, (float)(dSize * .42));
			t.Gravity = GravityFlags.Center;
			f.AddView(t, new FrameLayout.LayoutParams(MatchParent, MatchParent));
			return;
		}
		// Plain icons on the title's color, the same as its own screen has
		f.Background = icon.Lines != null ? Round(LetterColor(strTitle.Trim()), dSize / 3) : Round(icon.Ground, dSize / 3, Dark ? null : Line);
		var i = new ImageView(m_ctx);
		double dPart = icon.Picture != null ? .7 : .55;
		if(icon.Lines != null) i.SetImageDrawable(Lines(icon.Lines, dSize * dPart, Color.White, 1.75f));
		else if(icon.Fill != null) i.SetImageDrawable(Filled(icon.Fill, dSize * dPart, icon.FillColor));
		else i.SetImageBitmap(icon.Picture);
		int cx = Dp(dSize * dPart);
		f.AddView(i, new FrameLayout.LayoutParams(cx, cx, GravityFlags.Center));
	}

	/// <summary>A check mark in the picture's place, for an entry that's chosen.</summary>
	public void FillCheck(FrameLayout f, double dSize)
	{
		f.RemoveAllViews();
		f.Background = Round(Brand, dSize / 3);
		var i = new ImageView(m_ctx);
		i.SetImageDrawable(Icon("check", dSize * .55, OnBrand));
		f.AddView(i, new FrameLayout.LayoutParams(Dp(dSize * .55), Dp(dSize * .55), GravityFlags.Center));
	}

	// ---- Controls ---------------------------------------------------------

	public TextView Label(string str, float fSize = 16, Color? color = null, bool bBold = false)
	{
		var t = new TextView(m_ctx) { Text = str };
		t.SetTextSize(Android.Util.ComplexUnitType.Sp, fSize);
		t.SetTextColor(color ?? Text);
		if(bBold) t.Typeface = Typeface.Create(Typeface.Default, 600, false);
		return t;
	}

	public TextView Heading(string str, float fSize)
	{
		TextView t = Label(str, fSize, null, true);
		t.AccessibilityHeading = true;
		return t;
	}

	public LinearLayout Column(double dGap = 0, params View[] v) => Box(Orientation.Vertical, dGap, v);
	public LinearLayout Row(double dGap = 0, params View[] v) { LinearLayout l = Box(Orientation.Horizontal, dGap, v); l.SetGravity(GravityFlags.CenterVertical); return l; }

	private LinearLayout Box(Orientation o, double dGap, View[] v)
	{
		var l = new LinearLayout(m_ctx) { Orientation = o };
		if(dGap > 0)
		{
			var d = new GradientDrawable();
			d.SetSize(Dp(dGap), Dp(dGap));
			d.SetColor(Color.Transparent);
			l.SetDividerDrawable(d);
			l.ShowDividers = ShowDividers.Middle;
		}
		foreach(View w in v)
			l.AddView(w, w.LayoutParameters as LinearLayout.LayoutParams ?? new LinearLayout.LayoutParams(o == Orientation.Vertical ? MatchParent : WrapContent, WrapContent));
		return l;
	}

	/// <summary>Takes the room that's left in a row or column.</summary>
	public static T Wide<T>(T v, float fShare = 1) where T : View { v.LayoutParameters = new LinearLayout.LayoutParams(0, WrapContent, fShare); return v; }
	public static T Tall<T>(T v) where T : View { v.LayoutParameters = new LinearLayout.LayoutParams(MatchParent, 0, 1); return v; }

	public T Pad<T>(T v, double l, double t, double r, double b) where T : View { v.SetPaddingRelative(Dp(l), Dp(t), Dp(r), Dp(b)); return v; }

	public ImageView IconButton(string strIcon, string strLabel, Action f, Color? color = null)
	{
		var b = new ImageView(m_ctx) { ContentDescription = strLabel, Clickable = true, Focusable = true, Background = Press(null, 24), TooltipText = strLabel };
		b.SetImageDrawable(Icon(strIcon, 24, color));
		b.SetScaleType(ImageView.ScaleType.Center);
		b.LayoutParameters = new LinearLayout.LayoutParams(Dp(48), Dp(48));
		AsButton(b);
		b.Click += (_, _) => f();
		return b;
	}

	private sealed class ButtonRole : View.AccessibilityDelegate
	{
		public override void OnInitializeAccessibilityNodeInfo(View host, Android.Views.Accessibility.AccessibilityNodeInfo info)
		{
			base.OnInitializeAccessibilityNodeInfo(host, info);
			info.ClassName = "android.widget.Button";
		}
	}
	private static readonly ButtonRole g_button = new();
	public static void AsButton(View v) => v.SetAccessibilityDelegate(g_button);

	public enum Kind { Primary, Plain, Text }

	public TextView Button(string str, Kind k, Action f, string? strIcon = null, double dHeight = 52, (Color Back, Color Text)? own = null, double dRadius = 12)
	{
		Color fore = own?.Text ?? (k == Kind.Primary ? OnBrand : k == Kind.Plain ? Text : Link);
		TextView t = Label(str, 16, fore, true);
		t.Gravity = GravityFlags.Center;
		t.SetMinHeight(Dp(dHeight));
		Pad(t, 16, 8, 16, 8);
		t.Background = Press(own is { } o ? Round(o.Back, dRadius) : k == Kind.Primary ? Round(Brand, dRadius) : k == Kind.Plain ? Round(Back, dRadius, Subtle) : null, dRadius);
		if(strIcon != null)
		{
			// Beside the text, and both in the middle
			var sp = new SpannableString("\uFFFC  " + str);
			sp.SetSpan(new Android.Text.Style.ImageSpan(Icon(strIcon, 22, fore), Android.Text.Style.SpanAlign.Center), 0, 1, SpanTypes.ExclusiveExclusive);
			t.TextFormatted = sp;
			t.ContentDescription = str;
		}
		t.Clickable = t.Focusable = true;
		AsButton(t);
		t.Click += (_, _) => f();
		return t;
	}

	/// <summary>A line to tap: an icon, the text, and maybe something at its end.</summary>
	public LinearLayout Item(string strIcon, string str, Action f, string? strEnd = null, Color? end = null, bool bOn = false, double dIndent = 0, string? strNote = null)
	{
		var i = new ImageView(m_ctx);
		Color fore = bOn ? InfoText : Text;
		i.SetImageDrawable(Icon(strIcon, 22, fore));
		TextView t = Label(str, 16, fore, bOn);
		LinearLayout l = Row(14, i, Wide<View>(strNote == null ? t : Column(0, t, Label(strNote, 14, Subtle))));
		if(strEnd != null) l.AddView(Label(strEnd, 14, end ?? (bOn ? InfoText : Subtle)));
		l.SetMinimumHeight(Dp(48));
		Pad(l, 12 + dIndent, 6, 16, 6);
		l.Background = Press(bOn ? Round(Info, 12) : null, 12);
		l.Clickable = l.Focusable = true;
		AsButton(l);
		l.Click += (_, _) => f();
		return l;
	}

	/// <summary>Makes something a button with round corners in a color.</summary>
	public T Tap<T>(T v, Color back, double dRadius, Action f) where T : View
	{
		v.Background = Press(Round(back, dRadius), dRadius);
		v.Clickable = v.Focusable = true;
		AsButton(v);
		v.Click += (_, _) => f();
		return v;
	}

	/// <summary>Makes something 48 high a button that looks slimmer than what
	/// can be tapped. Set its padding after this.</summary>
	public T Slim<T>(T v, Color back, Color line, double dHeight, Action f) where T : View
	{
		int cy = Dp((48 - dHeight) / 2);
		Drawable In(Drawable d) => new InsetDrawable(d, 0, cy, 0, cy);
		Tap(v, Color.Transparent, 0, f);
		v.Background = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(48, 128, 128, 128)), In(Round(back, dHeight / 2, line)), In(Round(Color.White, dHeight / 2)));
		v.SetMinimumHeight(Dp(48));
		return v;
	}

	/// <summary>Another color for something made with Tap.</summary>
	public void Recolor(View v, Color back, double dRadius) => v.Background = Press(Round(back, dRadius), dRadius);

	/// <summary>A line with a switch at its end.</summary>
	public LinearLayout Toggle(string str, bool bOn, Action<bool> f, string? strNote = null)
	{
		var s = new Switch(m_ctx) { Checked = bOn, Clickable = false, Focusable = false, ImportantForAccessibility = ImportantForAccessibility.No };
		TextView t = Label(str, 16);
		LinearLayout l = Pad(Row(14, Wide<View>(strNote == null ? t : Column(2, t, Label(strNote, 14, Subtle))), s), 20, 8, 20, 8);
		l.SetMinimumHeight(Dp(56));
		l.Background = Press(null, 16);
		l.Clickable = l.Focusable = true;
		l.SetAccessibilityDelegate(new SwitchRole(() => s.Checked));
		l.Click += (_, _) => { s.Checked = !s.Checked; f(s.Checked); };
		return l;
	}

	private sealed class SwitchRole(Func<bool> f) : View.AccessibilityDelegate
	{
		public override void OnInitializeAccessibilityNodeInfo(View host, Android.Views.Accessibility.AccessibilityNodeInfo info)
		{
			base.OnInitializeAccessibilityNodeInfo(host, info);
			info.ClassName = "android.widget.Switch"; info.Checkable = true; info.Checked = f();
		}
	}

	public CheckBox Check(string str, bool bOn, Action<bool>? f = null)
	{
		var c = new CheckBox(m_ctx) { Text = str, Checked = bOn };
		c.SetTextColor(Text); c.SetTextSize(Android.Util.ComplexUnitType.Sp, 15);
		c.SetMinHeight(Dp(48));
		if(f != null) c.CheckedChange += (_, a) => f(a.IsChecked);
		return c;
	}

	public View Rule() => new(m_ctx) { LayoutParameters = new LinearLayout.LayoutParams(MatchParent, Math.Max(1, Dp(1))), Background = new ColorDrawable(Line) };

	/// <summary>A bar that's partly full: a password's strength, or a code's time.</summary>
	public ProgressBar Bar(double d, Color c)
	{
		var p = new ProgressBar(m_ctx, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000, Indeterminate = false, ImportantForAccessibility = ImportantForAccessibility.No };
		p.LayoutParameters = new LinearLayout.LayoutParams(MatchParent, Dp(4));
		SetBar(p, d, c);
		return p;
	}

	public void SetBar(ProgressBar p, double d, Color c)
	{
		var layers = new LayerDrawable([Round(Line, 2), new ClipDrawable(Round(c, 2), GravityFlags.Start, ClipDrawableOrientation.Horizontal)]);
		layers.SetId(0, Android.Resource.Id.Background);
		layers.SetId(1, Android.Resource.Id.Progress);
		p.ProgressDrawable = layers;
		p.Progress = 0; // Else the new picture keeps the old length
		p.Progress = (int)(Math.Clamp(d, 0, 1) * 1000);
	}

	/// <summary>Five short lines, as many in color as the password is strong.</summary>
	public LinearLayout Steps(int n, Color c)
	{
		LinearLayout l = Row(4);
		for(int i = 0; i < 5; ++i) l.AddView(new View(m_ctx) { Background = Round(i < n ? c : Line, 2) }, new LinearLayout.LayoutParams(0, Dp(4), 1));
		return l;
	}

	// ---- Text boxes --------------------------------------------------------

	/// <summary>A box to type in with its name above it.</summary>
	public sealed class Input
	{
		public required LinearLayout View;
		public required EditText Box;
		public string Text { get => Box.Text ?? ""; set => Box.Text = value; }
		public required Action<bool> Reveal;
	}

	public Input TextBox(string strLabel, string strValue = "", InputTypes type = InputTypes.ClassText, bool bPassword = false, bool bHidden = false, bool bLines = false, params View[] vAfter)
	{
		var e = new EditText(m_ctx) { Id = View.GenerateViewId(), Background = null };
		InputTypes tShown = InputTypes.ClassText | InputTypes.TextVariationVisiblePassword | InputTypes.TextFlagNoSuggestions, tHidden = InputTypes.ClassText | InputTypes.TextVariationPassword;
		void Reveal(bool b) { int i = e.SelectionStart; e.InputType = b ? tShown : tHidden; if(i >= 0) e.SetSelection(Math.Min(i, e.Length())); }
		if(bPassword) Reveal(!bHidden);
		else { e.InputType = bLines ? InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences : type; e.SetSingleLine(!bLines); }
		// The keyboard isn't to learn any of this
		e.ImeOptions = (ImeAction)((int)(bLines ? ImeAction.None : ImeAction.Next) | (int)ImeFlags.NoPersonalizedLearning | (int)ImeFlags.NoExtractUi);
		e.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;
		e.SetTextSize(Android.Util.ComplexUnitType.Sp, 17);
		e.SetTextColor(Text);
		e.Text = strValue;
		e.TextChanged += (_, _) => Session.Used(); // Typing on the screen's keyboard doesn't count as a touch
		e.SetPadding(0, Dp(12), 0, Dp(12));
		LinearLayout box = Row(0, [Wide<View>(e), .. vAfter]);
		Pad(box, 16, 0, 2, 0);
		box.SetMinimumHeight(Dp(52));
		void Border(bool b) => box.Background = Round(Back, 14, b ? Brand : Subtle, b ? 2 : 1);
		Border(false);
		e.FocusChange += (_, a) => Border(a.HasFocus);
		TextView l = Label(strLabel, 14, Subtle);
		l.LabelFor = e.Id;
		return new Input { View = Column(6, l, box), Box = e, Reveal = Reveal };
	}

	/// <summary>A password box with a button that shows it.</summary>
	public Input PasswordBox(string strLabel, string strValue = "", params View[] vAfter)
	{
		Input? i = null;
		bool bShown = false;
		ImageView eye = null!;
		eye = IconButton("eye", Lang.T("Show password"), () =>
		{
			i!.Reveal(bShown = !bShown);
			eye.ContentDescription = bShown ? Lang.T("Hide password") : Lang.T("Show password");
			eye.SetImageDrawable(Icon("eye", 24, bShown ? Link : Subtle));
		}, Subtle);
		return i = TextBox(strLabel, strValue, bPassword: true, bHidden: true, vAfter: [eye, .. vAfter]);
	}

	public void ShowKeyboard(EditText e)
	{
		e.RequestFocus();
		e.PostDelayed(() => (m_ctx.GetSystemService(Context.InputMethodService) as InputMethodManager)?.ShowSoftInput(e, ShowFlags.Implicit), 150);
	}
}

/// <summary>A panel that comes up from the bottom, in reach of a thumb.</summary>
internal sealed class Sheet : Dialog
{
	public Sheet(Activity a, Ui u, View content) : base(a, Resource.Style.Sheet)
	{
		Window w = Window!;
		if(Session.Settings.ProtectFromCapture) w.AddFlags(WindowManagerFlags.Secure);
		var handle = new View(a) { Background = u.Round(u.Subtle, 2), LayoutParameters = new LinearLayout.LayoutParams(u.Dp(36), u.Dp(4)) { Gravity = GravityFlags.CenterHorizontal, TopMargin = u.Dp(10), BottomMargin = u.Dp(8) } };
		LinearLayout l = u.Column(0, handle, content);
		var scroll = new ScrollView(a);
		scroll.AddView(l);
		var d = new GradientDrawable();
		float r = u.Dp(24);
		d.SetColor(u.Back); d.SetCornerRadii([r, r, r, r, 0, 0, 0, 0]);
		scroll.Background = d;
		scroll.ClipToOutline = true;

		// The room around the panel: tapping there closes it
		var root = new FrameLayout(a);
		root.Click += (_, _) => Cancel();
		scroll.Clickable = true;
		root.AddView(scroll, new FrameLayout.LayoutParams(Math.Min(a.Resources!.DisplayMetrics!.WidthPixels, u.Dp(560)), WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal));
		SetContentView(root, new ViewGroup.LayoutParams(MatchParent, MatchParent));
		w.SetLayout(MatchParent, MatchParent);
		w.SetDecorFitsSystemWindows(false);
		w.SetSoftInputMode(SoftInput.AdjustResize);
		root.SetOnApplyWindowInsetsListener(new Insets((bars, ime) =>
		{
			root.SetPadding(bars.Left, bars.Top + u.Dp(24), bars.Right, ime); // Above the keyboard
			l.SetPadding(0, 0, 0, u.Dp(16) + (ime > 0 ? 0 : bars.Bottom));
		}));
	}

	public override bool DispatchTouchEvent(MotionEvent ev) { Session.Used(); return base.DispatchTouchEvent(ev); }

	/// <summary>Tells how much the bars and the keyboard cover.</summary>
	public sealed class Insets(Action<Android.Graphics.Insets, int> f) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
	{
		public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
		{
			f(insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout()), insets.GetInsets(WindowInsets.Type.Ime()).Bottom);
			return WindowInsets.Consumed!;
		}
	}
}
