namespace Lockwren.Droid;

/// <summary>The colors of an entry's screen, made from its own color: a logo's,
/// or the one behind its letter. Whatever that is, text on them stays readable.
/// All are 0xRRGGBB.</summary>
/// <param name="Head">The top of the screen, with white on it.</param>
/// <param name="Accent">Buttons and the one-time code.</param>
/// <param name="Tint">Behind the one-time code.</param>
/// <param name="OnAccent">Text on the accent color.</param>
public readonly record struct EntryColors(int Head, int Accent, int Tint, int OnAccent)
{
	private const int White = 0xFFFFFF, Black = 0x000000, Ink = 0x17191C;
	private const double Readable = 4.5; // What WCAG asks of text

	/// <param name="nBack">Behind everything.</param>
	/// <param name="nCard">Behind the username and password.</param>
	public static EntryColors From(int nColor, bool bDark, int nBack, int nCard)
	{
		nColor &= 0xFFFFFF;
		int nHead = Until(nColor, Black, c => Contrast(c, White) >= Readable);
		if(bDark) nHead = Until(nHead, White, c => Contrast(c, nBack) >= 1.3); // A black logo, on a dark screen
		int nTint = Mix(nCard, nHead, bDark ? .22 : .1);
		int nAccent = Until(nHead, bDark ? White : Black, c => Contrast(c, nTint) >= Readable && Contrast(c, nBack) >= Readable && Contrast(c, nCard) >= Readable);
		return new EntryColors(nHead, nAccent, nTint, Contrast(nAccent, White) >= Readable ? White : Ink);
	}

	/// <summary>The color a picture has the most of, or null if it's gray.</summary>
	/// <param name="vPixels">0xAARRGGBB</param>
	public static int? Main(ReadOnlySpan<int> vPixels)
	{
		const int Hues = 12;
		Span<double> w = stackalloc double[Hues], r = stackalloc double[Hues], g = stackalloc double[Hues], b = stackalloc double[Hues];
		double dSeen = 0;
		foreach(int n in vPixels)
		{
			double a = ((n >> 24) & 0xFF) / 255.0;
			int cr = (n >> 16) & 0xFF, cg = (n >> 8) & 0xFF, cb = n & 0xFF, nMax = Math.Max(cr, Math.Max(cg, cb)), nRange = nMax - Math.Min(cr, Math.Min(cg, cb));
			dSeen += a;
			if(a == 0 || nRange < 40) continue;
			double h = nMax == cr ? (cg - cb) / (double)nRange : nMax == cg ? 2 + (cb - cr) / (double)nRange : 4 + (cr - cg) / (double)nRange;
			int i = (int)Math.Round((h + 6) % 6 * Hues / 6) % Hues;
			double d = a * nRange / 255;
			w[i] += d; r[i] += d * cr; g[i] += d * cg; b[i] += d * cb;
		}
		int iMost = 0;
		for(int i = 1; i < Hues; ++i) if(w[i] > w[iMost]) iMost = i;
		if(dSeen == 0 || w[iMost] < dSeen * .03) return null;
		return (int)Math.Round(r[iMost] / w[iMost]) << 16 | (int)Math.Round(g[iMost] / w[iMost]) << 8 | (int)Math.Round(b[iMost] / w[iMost]);
	}

	private static int Until(int n, int nTo, Func<int, bool> f)
	{
		for(int i = 0; i < 50; ++i)
		{
			int c = Mix(n, nTo, i / 50.0);
			if(f(c)) return c;
		}
		return nTo;
	}

	private static int Mix(int n, int nWith, double d)
	{
		int C(int nShift) => (int)Math.Round(((n >> nShift) & 0xFF) * (1 - d) + ((nWith >> nShift) & 0xFF) * d) << nShift;
		return C(16) | C(8) | C(0);
	}

	public static double Contrast(int n1, int n2)
	{
		static double Light(int n)
		{
			static double L(int c) { double d = (c & 0xFF) / 255.0; return d <= 0.04045 ? d / 12.92 : Math.Pow((d + 0.055) / 1.055, 2.4); }
			return 0.2126 * L(n >> 16) + 0.7152 * L(n >> 8) + 0.0722 * L(n);
		}
		double a = Light(n1), b = Light(n2);
		return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
	}
}
