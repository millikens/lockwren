using System.Globalization;

namespace Lockwren.Droid;

/// <summary>Reads SVG path data, such as the icons', into straight lines and
/// cubic curves. Android's own reader is only for its resource files.</summary>
internal static class SvgPath
{
	internal interface ISink
	{
		void Move(double x, double y);
		void Line(double x, double y);
		void Curve(double x1, double y1, double x2, double y2, double x, double y);
		void Close();
	}

	public static void Read(string str, ISink sink)
	{
		int i = 0;
		double x = 0, y = 0, xStart = 0, yStart = 0, xCtl = 0, yCtl = 0;
		char chCmd = '\0', chPrev = '\0';

		void Skip() { while(i < str.Length && (char.IsWhiteSpace(str[i]) || str[i] == ',')) ++i; }
		double Num()
		{
			Skip();
			int iFrom = i;
			if(i < str.Length && str[i] is '+' or '-') ++i;
			bool bDot = false;
			for(; i < str.Length; ++i)
			{
				char ch = str[i];
				if(char.IsAsciiDigit(ch)) continue;
				if(ch == '.' && !bDot) { bDot = true; continue; }
				if(ch is 'e' or 'E') { if(i + 1 < str.Length && str[i + 1] is '-' or '+') ++i; continue; }
				break;
			}
			return double.Parse(str.AsSpan(iFrom, i - iFrom), NumberStyles.Float, CultureInfo.InvariantCulture);
		}
		// Flags can be written with nothing after them: "0 01.5.5"
		bool Flag()
		{
			Skip();
			if(i >= str.Length || str[i] is not ('0' or '1')) throw new FormatException("Arc flag expected.");
			return str[i++] == '1';
		}

		while(true)
		{
			Skip();
			if(i >= str.Length) return;
			if(char.IsAsciiLetter(str[i])) chCmd = str[i++];
			else if(chCmd == '\0' || chCmd is 'Z' or 'z') throw new FormatException("Path command expected.");

			bool bRel = char.IsAsciiLetterLower(chCmd);
			double dx = bRel ? x : 0, dy = bRel ? y : 0;
			char ch = char.ToUpperInvariant(chCmd);
			switch(ch)
			{
				case 'M':
					x = xStart = dx + Num(); y = yStart = dy + Num();
					sink.Move(x, y);
					chCmd = bRel ? 'l' : 'L'; // Any more numbers are lines
					break;
				case 'L': x = dx + Num(); y = dy + Num(); sink.Line(x, y); break;
				case 'H': x = dx + Num(); sink.Line(x, y); break;
				case 'V': y = dy + Num(); sink.Line(x, y); break;
				case 'C':
				case 'S':
				{
					double x1 = x, y1 = y;
					if(ch == 'C') { x1 = dx + Num(); y1 = dy + Num(); }
					else if(chPrev is 'C' or 'S') { x1 = 2 * x - xCtl; y1 = 2 * y - yCtl; }
					xCtl = dx + Num(); yCtl = dy + Num();
					x = dx + Num(); y = dy + Num();
					sink.Curve(x1, y1, xCtl, yCtl, x, y);
					break;
				}
				case 'Q':
				case 'T':
				{
					if(ch == 'Q') { xCtl = dx + Num(); yCtl = dy + Num(); }
					else if(chPrev is 'Q' or 'T') { xCtl = 2 * x - xCtl; yCtl = 2 * y - yCtl; }
					else { xCtl = x; yCtl = y; }
					double x0 = x, y0 = y;
					x = dx + Num(); y = dy + Num();
					sink.Curve(x0 + (xCtl - x0) * 2 / 3, y0 + (yCtl - y0) * 2 / 3, x + (xCtl - x) * 2 / 3, y + (yCtl - y) * 2 / 3, x, y);
					break;
				}
				case 'A':
				{
					double rx = Num(), ry = Num(), dAngle = Num();
					bool bLarge = Flag(), bSweep = Flag();
					double x0 = x, y0 = y;
					x = dx + Num(); y = dy + Num();
					Arc(sink, x0, y0, rx, ry, dAngle, bLarge, bSweep, x, y);
					break;
				}
				case 'Z': sink.Close(); x = xStart; y = yStart; break;
				default: throw new FormatException("Unknown path command " + chCmd + ".");
			}
			chPrev = ch;
		}
	}

	/// <summary>An arc as cubic curves of at most a quarter turn each, as in
	/// the SVG specification's implementation notes (F.6).</summary>
	private static void Arc(ISink sink, double x0, double y0, double rx, double ry, double dAngle, bool bLarge, bool bSweep, double x, double y)
	{
		rx = Math.Abs(rx); ry = Math.Abs(ry);
		if(x0 == x && y0 == y) return;
		if(rx == 0 || ry == 0) { sink.Line(x, y); return; }

		double cos = Math.Cos(dAngle * Math.PI / 180), sin = Math.Sin(dAngle * Math.PI / 180);
		double hx = (x0 - x) / 2, hy = (y0 - y) / 2;
		double px = cos * hx + sin * hy, py = -sin * hx + cos * hy;
		double dScale = px * px / (rx * rx) + py * py / (ry * ry);
		if(dScale > 1) { rx *= Math.Sqrt(dScale); ry *= Math.Sqrt(dScale); }

		double n = rx * rx * ry * ry - rx * rx * py * py - ry * ry * px * px;
		double c = Math.Sqrt(Math.Max(0, n / (rx * rx * py * py + ry * ry * px * px)));
		if(bLarge == bSweep) c = -c;
		double qx = c * rx * py / ry, qy = -c * ry * px / rx;
		double cx = cos * qx - sin * qy + (x0 + x) / 2, cy = sin * qx + cos * qy + (y0 + y) / 2;

		double a0 = Math.Atan2((py - qy) / ry, (px - qx) / rx), a1 = Math.Atan2((-py - qy) / ry, (-px - qx) / rx);
		double da = a1 - a0;
		if(bSweep && da < 0) da += 2 * Math.PI;
		else if(!bSweep && da > 0) da -= 2 * Math.PI;

		int nParts = Math.Max(1, (int)Math.Ceiling(Math.Abs(da) / (Math.PI / 2) - 1e-9));
		double d = da / nParts, t = 4.0 / 3 * Math.Tan(d / 4);
		for(int k = 0; k < nParts; ++k)
		{
			double a = a0 + k * d, b = a + d;
			(double, double) At(double u, double v) => (cx + cos * rx * u - sin * ry * v, cy + sin * rx * u + cos * ry * v);
			(double x1, double y1) = At(Math.Cos(a) - t * Math.Sin(a), Math.Sin(a) + t * Math.Cos(a));
			(double x2, double y2) = At(Math.Cos(b) + t * Math.Sin(b), Math.Sin(b) - t * Math.Cos(b));
			(double x3, double y3) = k == nParts - 1 ? (x, y) : At(Math.Cos(b), Math.Sin(b));
			sink.Curve(x1, y1, x2, y2, x3, y3);
		}
	}
}
