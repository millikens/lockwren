using Android.Content;
using Android.Graphics;
using Android.Views;

namespace Lockwren.Droid;

/// <summary>Puts things beside each other, and on a new line when one is full.</summary>
internal sealed class Flow(Context ctx, int nGap) : ViewGroup(ctx)
{
	protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
	{
		int cx = MeasureSpec.GetMode(widthMeasureSpec) == MeasureSpecMode.Unspecified ? int.MaxValue / 2 : MeasureSpec.GetSize(widthMeasureSpec);
		(int nWidest, int cy) = Place(cx, true);
		SetMeasuredDimension(MeasureSpec.GetMode(widthMeasureSpec) == MeasureSpecMode.Exactly ? cx : nWidest, ResolveSize(cy, heightMeasureSpec));
	}

	protected override void OnLayout(bool changed, int l, int t, int r, int b) => Place(r - l, false);

	private (int Width, int Height) Place(int cx, bool bMeasure)
	{
		int x = 0, y = 0, cyLine = 0, nWidest = 0;
		bool bMirrored = LayoutDirection == Android.Views.LayoutDirection.Rtl;
		for(int i = 0; i < ChildCount; ++i)
		{
			View v = GetChildAt(i)!;
			if(bMeasure) v.Measure(MeasureSpec.MakeMeasureSpec(cx, MeasureSpecMode.AtMost), MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
			int w = v.MeasuredWidth, h = v.MeasuredHeight;
			if(x > 0 && x + w > cx) { x = 0; y += cyLine + nGap; cyLine = 0; }
			if(!bMeasure) { int n = bMirrored ? cx - x - w : x; v.Layout(n, y, n + w, y + h); }
			nWidest = Math.Max(nWidest, x + w);
			x += w + nGap;
			cyLine = Math.Max(cyLine, h);
		}
		return (nWidest, y + cyLine);
	}
}

/// <summary>A ring that empties as a one-time code runs out, with the seconds in it.</summary>
internal sealed class Ring : View
{
	private readonly Paint m_line = new(PaintFlags.AntiAlias), m_text = new(PaintFlags.AntiAlias);
	private readonly Color m_back, m_fore;
	private readonly RectF m_rc = new();
	private float m_fPart = 1;
	private string m_str = "";

	public Ring(Context ctx, int nLine, int nText, Color back, Color fore, Color text) : base(ctx)
	{
		m_back = back; m_fore = fore;
		m_line.SetStyle(Paint.Style.Stroke); m_line.StrokeWidth = nLine; m_line.StrokeCap = Paint.Cap.Round;
		m_text.TextSize = nText; m_text.TextAlign = Paint.Align.Center; m_text.Color = text;
		m_text.SetTypeface(Typeface.Create(Typeface.Default, 600, false));
	}

	public void Set(int nLeft, int nPeriod)
	{
		m_fPart = Math.Clamp(nLeft / (float)Math.Max(1, nPeriod), 0, 1);
		m_str = nLeft.ToString();
		Invalidate();
	}

	protected override void OnDraw(Canvas canvas)
	{
		float d = m_line.StrokeWidth / 2 + 1;
		m_rc.Set(d, d, Width - d, Height - d);
		m_line.Color = m_back;
		canvas.DrawOval(m_rc, m_line);
		m_line.Color = m_fore;
		canvas.DrawArc(m_rc, -90, 360 * m_fPart, false, m_line);
		canvas.DrawText(m_str, Width / 2f, Height / 2f - (m_text.Ascent() + m_text.Descent()) / 2, m_text);
	}
}
