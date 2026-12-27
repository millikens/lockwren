using System.Runtime.CompilerServices;
using Android.Graphics;
using KeePassLib;
using APath = Android.Graphics.Path;

namespace Lockwren.Services;

/// <summary>A picture to show for an entry in place of the colored letter: its
/// own from the database, or a plain icon that fits its website or title.</summary>
public sealed class EntryIcon
{
	private const int MaxPixels = 1024, MaxBytes = 1024 * 1024; // As on the desktop
	private static readonly ConditionalWeakTable<PwCustomIcon, StrongBox<EntryIcon?>> g_cache = new();

	internal APath? Lines { get; private init; }
	internal Bitmap? Picture { get; private init; }

	internal static EntryIcon FromLines(string strPath) => new() { Lines = Droid.Ui.ParsePath(strPath) };

	internal static EntryIcon? For(PwDatabase db, PwEntry pe) => Own(db, pe) ?? For(Droid.OpenVault.Title(pe), Droid.OpenVault.Url(pe));
	internal static EntryIcon? For(string strTitle, string strUrl) => GenericIcons.For(strTitle, strUrl);

	private static EntryIcon? Own(PwDatabase db, PwEntry pe)
	{
		if(pe.CustomIconUuid.IsZero) return null;
		int i = db.GetCustomIconIndex(pe.CustomIconUuid);
		return i < 0 ? null : g_cache.GetValue(db.CustomIcons[i], ci => new StrongBox<EntryIcon?>(Load(ci.ImageDataPng))).Value;
	}

	private static EntryIcon? Load(byte[]? pb)
	{
		if(pb == null || pb.Length is 0 or > MaxBytes) return null;
		// Its size first: a small file can claim to be a huge picture
		var o = new BitmapFactory.Options { InJustDecodeBounds = true };
		BitmapFactory.DecodeByteArray(pb, 0, pb.Length, o);
		if(o.OutWidth is <= 0 or > MaxPixels || o.OutHeight is <= 0 or > MaxPixels || o.OutMimeType != "image/png") return null;
		return BitmapFactory.DecodeByteArray(pb, 0, pb.Length) is Bitmap bmp ? new EntryIcon { Picture = bmp } : null;
	}
}
