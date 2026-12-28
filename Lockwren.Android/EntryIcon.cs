using System.Runtime.CompilerServices;
using Android.Graphics;
using KeePassLib;
using APath = Android.Graphics.Path;

namespace Lockwren.Services;

/// <summary>A picture to show for an entry in place of the colored letter: its
/// own from the database, or else a logo the user imported that fits its
/// website, or else a plain icon. The rules are the desktop app's.</summary>
public sealed class EntryIcon
{
	private const int MaxPixels = 1024, MaxBytes = 1024 * 1024, KeptPixels = 128;
	internal const int MaxFileBytes = 10 * 1024 * 1024;
	private const int MaxSide = 16384;
	private const long MaxFilePixels = 50_000_000;
	private static readonly Color g_line = Color.ParseColor("#52708F"), g_dark = Color.ParseColor("#1F2937");
	private static readonly ConditionalWeakTable<PwCustomIcon, StrongBox<EntryIcon?>> g_cache = new();

	internal APath? Lines { get; private init; }
	internal APath? Fill { get; private init; }
	internal Color FillColor { get; private init; }
	internal Bitmap? Picture { get; private init; }
	/// <summary>What the picture stands out on.</summary>
	internal Color Ground { get; private init; } = Color.White;

	private int? m_nMain;
	private bool m_bMain;
	/// <summary>The color of the logo or picture, or null for a plain icon or a gray picture.</summary>
	internal int? MainColor
	{
		get
		{
			if(Lines != null) return null;
			if(Picture == null) return FillColor.ToArgb() & 0xFFFFFF;
			if(!m_bMain) { m_nMain = Droid.EntryColors.Main(Pixels(Picture)); m_bMain = true; }
			return m_nMain;
		}
	}

	internal static EntryIcon FromLines(string strPath) => new() { Lines = Droid.Ui.ParsePath(strPath) };

	internal static EntryIcon FromPath(string strPath, string strColor)
	{
		Color c = Color.ParseColor(strColor);
		return new EntryIcon { Fill = Droid.Ui.ParsePath(strPath), FillColor = c, Ground = StandsOutOnWhite(c) ? Color.White : g_dark };
	}

	internal static EntryIcon? For(PwDatabase db, PwEntry pe) => Own(db, pe) ?? For(Droid.OpenVault.Title(pe), Droid.OpenVault.Url(pe));
	internal static EntryIcon? For(string strTitle, string strUrl) => BrandLogos.For(strUrl) ?? GenericIcons.For(strTitle, strUrl);

	private static EntryIcon? Own(PwDatabase db, PwEntry pe)
	{
		if(pe.CustomIconUuid.IsZero) return null;
		int i = db.GetCustomIconIndex(pe.CustomIconUuid);
		return i < 0 ? null : g_cache.GetValue(db.CustomIcons[i], ci => new StrongBox<EntryIcon?>(Load(ci.ImageDataPng))).Value;
	}

	internal static EntryIcon? Load(byte[]? pb)
	{
		if(pb == null || pb.Length is 0 or > MaxBytes) return null;
		// Its size first: a small file can claim to be a huge picture
		var o = new BitmapFactory.Options { InJustDecodeBounds = true };
		BitmapFactory.DecodeByteArray(pb, 0, pb.Length, o);
		if(o.OutWidth is <= 0 or > MaxPixels || o.OutHeight is <= 0 or > MaxPixels || o.OutMimeType != "image/png") return null;
		if(BitmapFactory.DecodeByteArray(pb, 0, pb.Length) is not Bitmap bmp) return null;
		return ChooseGround(bmp) is Color c ? new EntryIcon { Picture = bmp, Ground = c } : null;
	}

	/// <summary>White, or dark for a picture that's mostly too light to see on
	/// white. Null if the picture is empty.</summary>
	private static Color? ChooseGround(Bitmap bmp)
	{
		long lSeen = 0, lLight = 0;
		foreach(int n in Pixels(bmp))
		{
			int a = (n >> 24) & 0xFF;
			lSeen += a;
			if(!StandsOutOnWhite(Color.Rgb((n >> 16) & 0xFF, (n >> 8) & 0xFF, n & 0xFF))) lLight += a;
		}
		return lSeen == 0 ? null : lLight * 2 > lSeen ? g_dark : Color.White;
	}

	/// <summary>The picture's pixels, made small.</summary>
	private static int[] Pixels(Bitmap bmp)
	{
		Bitmap small = Bitmap.CreateScaledBitmap(bmp, 32, 32, true)!;
		int[] v = new int[32 * 32];
		small.GetPixels(v, 0, 32, 0, 0, 32, 32);
		if(!ReferenceEquals(small, bmp) && small.Handle != bmp.Handle) { small.Recycle(); small.Dispose(); }
		return v;
	}

	/// <summary>Whether the contrast with white is at least 3:1.</summary>
	private static bool StandsOutOnWhite(Color c)
	{
		static double Linear(byte b) { double d = b / 255.0; return d <= 0.04045 ? d / 12.92 : Math.Pow((d + 0.055) / 1.055, 2.4); }
		return 1.05 / (0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B) + 0.05) >= 3;
	}

	// ---- Icons to keep in a database -----------------------------------------

	/// <summary>The picture as a PNG file, so other KeePass apps can show it too.</summary>
	internal byte[] ToPng() => Draw(c =>
	{
		using var p = new Paint { AntiAlias = true, FilterBitmap = true };
		if(Picture != null) { c.DrawBitmap(Picture, null, new Rect(0, 0, KeptPixels, KeptPixels), p); return; }
		c.Scale(KeptPixels / 24f, KeptPixels / 24f);
		if(Lines != null) { p.SetStyle(Paint.Style.Stroke); p.StrokeWidth = 2; p.StrokeCap = Paint.Cap.Round; p.StrokeJoin = Paint.Join.Round; }
		p.Color = Lines != null ? g_line : FillColor;
		c.DrawPath((Lines ?? Fill)!, p);
	}, KeptPixels);

	private static byte[] Draw(Action<Canvas> f, int nSide)
	{
		using Bitmap bmp = Bitmap.CreateBitmap(nSide, nSide, Bitmap.Config.Argb8888!)!;
		using(var c = new Canvas(bmp)) f(c);
		using var ms = new MemoryStream();
		bmp.Compress(Bitmap.CompressFormat.Png!, 100, ms);
		bmp.Recycle();
		return ms.ToArray();
	}

	/// <summary>Makes an icon from a picture file: small, square, and with
	/// nothing in it but the picture (a photo can hold where it was taken).
	/// Null if it isn't a picture that can be used. Slow.</summary>
	internal static byte[]? FromFile(byte[] pbFile)
	{
		if(pbFile.Length is 0 or > MaxFileBytes) return null;
		try
		{
			// Turns photos the right way up, and refuses one that's cut short
			var size = new Smaller();
			using Bitmap bmp = ImageDecoder.DecodeBitmap(ImageDecoder.CreateSource(Java.Nio.ByteBuffer.Wrap(pbFile)!), size)!;
			int cx = bmp.Width, cy = bmp.Height, nSide = Math.Min(Math.Max(cx, cy), KeptPixels);
			float f = nSide / (float)Math.Max(cx, cy);
			byte[] pb = Draw(c =>
			{
				using var p = new Paint { AntiAlias = true, FilterBitmap = true };
				float x = (nSide - cx * f) / 2, y = (nSide - cy * f) / 2;
				c.DrawBitmap(bmp, null, new RectF(x, y, x + cx * f, y + cy * f), p);
			}, nSide);
			bmp.Recycle();
			return pb;
		}
		catch(Exception) { return null; }
	}

	private sealed class Smaller : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
	{
		public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
		{
			int w = info.Size.Width, h = info.Size.Height;
			if(w > MaxSide || h > MaxSide || (long)w * h > MaxFilePixels) throw new Java.Lang.IllegalArgumentException("Too large");
			decoder.Allocator = ImageDecoderAllocator.Software; // One that can be drawn from
			int n = Math.Max(w, h);
			if(n > KeptPixels) decoder.SetTargetSize(Math.Max(1, (int)((long)w * KeptPixels / n)), Math.Max(1, (int)((long)h * KeptPixels / n)));
		}
	}
}
