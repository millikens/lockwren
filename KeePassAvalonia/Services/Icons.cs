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
	public static readonly Geometry Plus = Geometry.Parse("M10,4 V16 M4,10 H16");
	public static readonly Geometry Lock = Geometry.Parse("M6,9 V6.5 A4,4 0 0 1 14,6.5 V9 M4,9 H16 V17.5 H4 Z M10,12 V14.5");
	public static readonly Geometry Database = Geometry.Parse("M5,2.5 H12 L15.5,6 V17.5 H5 Z M12,2.5 V6 H15.5 M8,10.5 H12.5 M8,13.5 H12.5");
	public static readonly Geometry Eye = Geometry.Parse("M1.5,10 C4.5,4.5 15.5,4.5 18.5,10 C15.5,15.5 4.5,15.5 1.5,10 Z M10,7.5 A2.5,2.5 0 1 1 9.99,7.5 Z");
	public static readonly Geometry EyeOff = Geometry.Parse("M1.5,10 C4.5,4.5 15.5,4.5 18.5,10 C15.5,15.5 4.5,15.5 1.5,10 Z M10,7.5 A2.5,2.5 0 1 1 9.99,7.5 Z M3,3 L17,17");
	public static readonly Geometry Key = Geometry.Parse("M6.5,6.5 A3.5,3.5 0 1 1 6.49,6.5 Z M9.5,11.5 L17,11.5 M14.5,11.5 V14.5 M17,11.5 V14");
	public static readonly Geometry Check = Geometry.Parse("M3.5,10.5 L8,15 L16.5,5.5");
	public static readonly Geometry ChevronDown = Geometry.Parse("M5,8 L10,13 L15,8");
	public static readonly Geometry Dice = Geometry.Parse("M3.5,3.5 H16.5 V16.5 H3.5 Z M7,7 V7.1 M13,7 V7.1 M10,10 V10.1 M7,13 V13.1 M13,13 V13.1");
}
