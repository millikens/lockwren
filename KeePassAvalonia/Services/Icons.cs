using Avalonia.Media;

namespace KeePassAvalonia.Services;

/// <summary>Simple line icons drawn on a 20x20 grid (stroked, not filled).</summary>
public static class Icons
{
	public static readonly Geometry All = Geometry.Parse("M4,5 H16 M4,10 H16 M4,15 H16");
	public static readonly Geometry Folder = Geometry.Parse("M2.5,5.5 H7.5 L9.5,7.5 H17.5 V15.5 H2.5 Z");
	public static readonly Geometry Clock = Geometry.Parse("M10,2.5 A7.5,7.5 0 1 1 9.99,2.5 Z M10,6 V10 L13,12");
	public static readonly Geometry Warning = Geometry.Parse("M10,2.5 L18,17 H2 Z M10,8 V12 M10,14.5 V14.6");
	public static readonly Geometry Reused = Geometry.Parse("M3,9 A7,7 0 0 1 16,7 M16,3 V7 H12 M17,11 A7,7 0 0 1 4,13 M4,17 V13 H8");
	public static readonly Geometry Trash = Geometry.Parse("M3,5 H17 M8,5 V3 H12 V5 M5,5 L6,17.5 H14 L15,5");
	public static readonly Geometry Search = Geometry.Parse("M8.5,3 A5.5,5.5 0 1 1 8.49,3 Z M12.5,12.5 L17,17");
}
