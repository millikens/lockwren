using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using KeePassLib;

namespace Lockwren.Services;

/// <summary>A picture to show for an entry in place of the colored letter: its
/// own, from the custom icons kept in its database, or else a logo the user
/// imported that fits its website (BrandLogos), or else a plain icon that
/// fits its website or title (GenericIcons).
/// A database can come from someone else, so a picture is checked before it's
/// decoded: only whole PNG files (the only kind KeePass stores), within limits.
/// Anything else counts as no icon, and the letter is shown.</summary>
public sealed class EntryIcon
{
	/// <summary>KeePass recommends at most 128 × 128 pixels, but doesn't insist.</summary>
	internal const int MaxPixels = 1024;
	internal const int MaxBytes = 1024 * 1024;

	/// <summary>Kept no larger than this: the details show it at 30, on a
	/// screen scaled up to 400%.</summary>
	internal const int KeptPixels = 128;

	private static readonly IBrush g_brLight = Brushes.White;
	private static readonly IBrush g_brDark = Brush.Parse("#1F2937");
	private static readonly byte[] g_vSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
	private static readonly uint[] g_vCrc = CrcTable();

	/// <summary>One result for each stored icon, shared by all the entries that
	/// use it. It goes when the database is closed and its icons with it.</summary>
	private static readonly ConditionalWeakTable<PwCustomIcon, StrongBox<EntryIcon?>> g_cache = new();

	public IImage Image { get; }

	/// <summary>What the picture stands out on, in every theme. The picture
	/// itself is never recolored.</summary>
	public IBrush Background { get; }

	private EntryIcon(IImage img, IBrush brBackground) { Image = img; Background = brBackground; }

	/// <summary>The picture for an entry, or null for the letter.</summary>
	/// <param name="strTitle">Its title and website may be just being typed.</param>
	public static EntryIcon? For(PwDatabase db, PwEntry? pe, string strTitle, string strUrl) =>
		Own(db, pe) ?? BrandLogos.For(strUrl) ?? GenericIcons.For(strTitle, strUrl);

	/// <summary>A smooth curve (S or T) that doesn't follow a curve of its kind.
	/// In SVG it starts straight out. Avalonia's parser bends it by the last
	/// curve before that, however long ago, unless there was an arc since: so
	/// one that goes nowhere is put before it.</summary>
	private static readonly Regex g_rxSmoothStart = new("(?<=[MLHVQTAZmlhvqtaz][^A-DF-Za-df-z]*)[Ss]|(?<=[MLHVCSAZmlhvcsaz][^A-DF-Za-df-z]*)[Tt]", RegexOptions.CultureInvariant);

	/// <summary>A logo from its path data: in the brand's color, in the 24 × 24
	/// box it was drawn in, so its shape and margins stay as they are.</summary>
	internal static EntryIcon FromPath(string strPath, Color color)
	{
		// SVG fills what a path winds around ("F1"); Avalonia alone would leave holes where parts overlap
		var drawing = new GeometryDrawing { Geometry = Geometry.Parse("F1 " + g_rxSmoothStart.Replace(strPath, "a0 0 0 0 0 0 0$0")), Brush = new SolidColorBrush(color).ToImmutable() };
		return new EntryIcon(new DrawingImage(drawing) { Viewbox = new Rect(0, 0, 24, 24) }, StandsOutOnWhite(color) ? g_brLight : g_brDark);
	}

	/// <summary>One of GenericIcons, drawn in lines. They're all in this color,
	/// so none looks like some brand's.</summary>
	internal static readonly Color LineColor = Color.Parse("#52708F");
	private static readonly IPen g_pen = new Pen(new SolidColorBrush(LineColor), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round).ToImmutable();

	internal static EntryIcon FromLines(string strPath) =>
		new(new DrawingImage(new GeometryDrawing { Geometry = Geometry.Parse(g_rxSmoothStart.Replace(strPath, "a0 0 0 0 0 0 0$0")), Pen = g_pen }) { Viewbox = new Rect(0, 0, 24, 24) }, g_brLight);

	private static readonly double[] g_vLinear = Enumerable.Range(0, 256)
		.Select(i => i / 255.0).Select(d => d <= 0.04045 ? d / 12.92 : Math.Pow((d + 0.055) / 1.055, 2.4)).ToArray();

	/// <summary>Whether the contrast with white is at least 3:1, as WCAG asks
	/// for pictures. Any color that falls short has over 4:1 with the dark one.</summary>
	private static bool StandsOutOnWhite(Color c) =>
		1.05 / (0.2126 * g_vLinear[c.R] + 0.7152 * g_vLinear[c.G] + 0.0722 * g_vLinear[c.B] + 0.05) >= 3;

	/// <summary>The picture as a PNG file to keep in a database, so other
	/// KeePass apps can show it too.</summary>
	internal byte[] ToPng()
	{
		using var bmp = new RenderTargetBitmap(new PixelSize(KeptPixels, KeptPixels), new Vector(96, 96));
		using(DrawingContext dc = bmp.CreateDrawingContext())
			dc.DrawImage(Image, new Rect(Image.Size), new Rect(0, 0, KeptPixels, KeptPixels));
		using var ms = new MemoryStream();
		bmp.Save(ms, PngBitmapEncoderOptions.Default);
		return ms.ToArray();
	}

	/// <summary>The entry's own icon, or null if it has none that can be shown.</summary>
	private static EntryIcon? Own(PwDatabase db, PwEntry? pe)
	{
		if(pe == null || pe.CustomIconUuid.IsZero) return null;
		int i = db.GetCustomIconIndex(pe.CustomIconUuid);
		if(i < 0) return null;
		return g_cache.GetValue(db.CustomIcons[i], ci => new StrongBox<EntryIcon?>(Load(ci.ImageDataPng))).Value;
	}

	internal static EntryIcon? Load(byte[] pb)
	{
		if(!IsWholePng(pb, out int w, out int h)) return null;
		try
		{
			using var ms = new MemoryStream(pb, false);
			Bitmap bmp = w >= h ? Bitmap.DecodeToWidth(ms, Math.Min(w, KeptPixels)) : Bitmap.DecodeToHeight(ms, Math.Min(h, KeptPixels));
			IBrush? br = ChooseBackground(bmp);
			if(br != null) return new EntryIcon(bmp, br);
			bmp.Dispose(); // Nothing to see in it
		}
		catch(Exception) { } // Whatever the decoder made of it, there's the letter
		return null;
	}

	/// <summary>Reads through the file's parts without decoding the picture.
	/// The decoder would show what there is of a file that's cut short, and
	/// would set aside memory for whatever size one claims to be.</summary>
	private static bool IsWholePng(ReadOnlySpan<byte> s, out int w, out int h)
	{
		w = h = 0;
		if(s.Length > MaxBytes || !s.StartsWith(g_vSignature)) return false;

		for(int iPos = 8; s.Length - iPos >= 12; )
		{
			uint cb = BinaryPrimitives.ReadUInt32BigEndian(s[iPos..]);
			if(cb > (uint)(s.Length - iPos - 12)) return false;
			ReadOnlySpan<byte> sType = s.Slice(iPos + 4, 4), sData = s.Slice(iPos + 8, (int)cb);
			if(Crc(s.Slice(iPos + 4, 4 + (int)cb)) != BinaryPrimitives.ReadUInt32BigEndian(s[(iPos + 8 + (int)cb)..])) return false;

			if(iPos == 8) // The size comes first
			{
				if(!sType.SequenceEqual("IHDR"u8) || cb != 13) return false;
				uint uw = BinaryPrimitives.ReadUInt32BigEndian(sData), uh = BinaryPrimitives.ReadUInt32BigEndian(sData[4..]);
				if(uw is 0 or > MaxPixels || uh is 0 or > MaxPixels) return false;
				w = (int)uw; h = (int)uh;
			}
			else if(sType.SequenceEqual("IEND"u8)) return true;
			iPos += 12 + (int)cb;
		}
		return false;
	}

	/// <summary>White, or dark for a picture that's mostly too light to see on
	/// white. Null if the picture is empty.</summary>
	private static IBrush? ChooseBackground(Bitmap bmp)
	{
		PixelSize sz = bmp.PixelSize;
		int cbRow = sz.Width * 4;
		byte[] pb = new byte[cbRow * sz.Height];
		GCHandle gch = GCHandle.Alloc(pb, GCHandleType.Pinned);
		try { bmp.CopyPixels(new PixelRect(sz), gch.AddrOfPinnedObject(), pb.Length, cbRow); }
		finally { gch.Free(); }

		int iRed = bmp.Format == PixelFormat.Rgba8888 ? 0 : 2;
		long lSeen = 0, lLight = 0;
		for(int i = 0; i < pb.Length; i += 4)
		{
			int a = pb[i + 3];
			if(a == 0) continue;
			lSeen += a;
			// Colors are already multiplied by the opacity
			byte Full(int n) => (byte)Math.Min(255, n * 255 / a);
			if(!StandsOutOnWhite(Color.FromRgb(Full(pb[i + iRed]), Full(pb[i + 1]), Full(pb[i + 2 - iRed])))) lLight += a;
		}
		return lSeen == 0 ? null : lLight * 2 > lSeen ? g_brDark : g_brLight;
	}

	private static uint Crc(ReadOnlySpan<byte> s)
	{
		uint u = uint.MaxValue;
		foreach(byte b in s) u = g_vCrc[(byte)u ^ b] ^ (u >> 8);
		return ~u;
	}

	private static uint[] CrcTable()
	{
		uint[] v = new uint[256];
		for(uint i = 0; i < 256; ++i)
		{
			uint u = i;
			for(int j = 0; j < 8; ++j) u = (u & 1) != 0 ? 0xEDB88320u ^ (u >> 1) : u >> 1;
			v[i] = u;
		}
		return v;
	}
}
