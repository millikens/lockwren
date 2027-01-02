using SkiaSharp;

namespace Lockwren.Services;

/// <summary>Makes an entry's icon from a picture file someone chose: no larger
/// than KeePass recommends, square so no app stretches it, and a new PNG file
/// with nothing in it but the picture (a photo can hold where it was taken).</summary>
internal static class IconPicture
{
	internal const int MaxFileBytes = 10 * 1024 * 1024;
	/// <summary>A small file can claim to be a huge picture.</summary>
	private const int MaxSide = 16384;
	private const long MaxPixels = 50_000_000;

	/// <summary>The icon as a PNG file, or null if the file isn't a picture
	/// that can be used: another kind of file, damaged, or too large.</summary>
	public static async Task<byte[]?> ReadAsync(Stream s)
	{
		// The size a stream says it has isn't relied on
		using var ms = new MemoryStream();
		byte[] pb = new byte[81920];
		for(int cb; (cb = await s.ReadAsync(pb)) > 0; )
		{
			if(ms.Length + cb > MaxFileBytes) return null;
			ms.Write(pb, 0, cb);
		}
		byte[] pbFile = ms.ToArray();
		return await Task.Run(() => Make(pbFile));
	}

	internal static byte[]? Make(byte[] pbFile)
	{
		using SKData data = SKData.CreateCopy(pbFile);
		using SKCodec? codec = SKCodec.Create(data);
		if(codec == null) return null;
		int w = codec.Info.Width, h = codec.Info.Height;
		if(w <= 0 || h <= 0 || w > MaxSide || h > MaxSide || (long)w * h > MaxPixels) return null;

		using var bmp = new SKBitmap();
		if(!bmp.TryAllocPixels(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()))) return null;
		// One that's cut short would be shown in part, so only a whole one will do
		if(codec.GetPixels(bmp.Info, bmp.GetPixels()) != SKCodecResult.Success) return null;
		bmp.SetImmutable();

		// Photos are often stored on their side, with a note of which way up they go
		SKMatrix m = codec.EncodedOrigin switch
		{
			SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
			SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
			SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
			SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
			SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
			SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
			SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
			_ => SKMatrix.Identity
		};
		bool bOnSide = codec.EncodedOrigin >= SKEncodedOrigin.LeftTop;
		int cx = bOnSide ? h : w, cy = bOnSide ? w : h;

		// Smaller if need be, never larger
		int nSide = Math.Min(Math.Max(cx, cy), EntryIcon.KeptPixels);
		float fScale = nSide / (float)Math.Max(cx, cy);
		using var icon = new SKBitmap(new SKImageInfo(nSide, nSide, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
		using(var canvas = new SKCanvas(icon))
		{
			canvas.Clear(SKColors.Transparent);
			canvas.Translate((nSide - cx * fScale) / 2, (nSide - cy * fScale) / 2);
			canvas.Scale(fScale);
			canvas.Concat(m);
			using SKImage img = SKImage.FromBitmap(bmp);
			canvas.DrawImage(img, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
		}
		using SKImage result = SKImage.FromBitmap(icon);
		using SKData? png = result.Encode(SKEncodedImageFormat.Png, 100);
		return png?.ToArray();
	}
}
