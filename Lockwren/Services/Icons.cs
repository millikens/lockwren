using Avalonia.Media;

namespace Lockwren.Services;

/// <summary>Simple line icons (stroked, not filled). Paths are scaled to fit their
/// box, so each icon can use its own grid: the older ones use 20x20, the ones
/// taken from the design comp use 24x24.</summary>
public static class Icons
{
	// Sidebar (from the comp)
	public static readonly Geometry All = Geometry.Parse("M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z M3,9 H21");
	public static readonly Geometry Folder = Geometry.Parse("M3,7 A2,2 0 0 1 5,5 H9 L11,7 H19 A2,2 0 0 1 21,9 V17 A2,2 0 0 1 19,19 H5 A2,2 0 0 1 3,17 Z");
	public static readonly Geometry Clock = Geometry.Parse("M10,2.5 A7.5,7.5 0 1 1 9.99,2.5 Z M10,6 V10 L13,12");
	// A clock face with an arrow turning back
	public static readonly Geometry History = Geometry.Parse("M6.34,6.34 A8,8 0 1 1 4,12 M1.5,9.5 L4,12 L6.5,9.5 M12,8 V12 L14.5,14");
	public static readonly Geometry Warning = Geometry.Parse("M12,3 L4,6 V12 C4,17 7.5,20 12,21 C16.5,20 20,17 20,12 V6 Z M12,8 V12 M12,16 V16.01");
	public static readonly Geometry Copy = Geometry.Parse("M10,8 H18 A2,2 0 0 1 20,10 V18 A2,2 0 0 1 18,20 H10 A2,2 0 0 1 8,18 V10 A2,2 0 0 1 10,8 Z M16,8 V6 A2,2 0 0 0 14,4 H6 A2,2 0 0 0 4,6 V14 A2,2 0 0 0 6,16 H8");
	public static readonly Geometry Reused = Copy;
	public static readonly Geometry Trash = Geometry.Parse("M4,7 H20 M10,11 V17 M14,11 V17 M6,7 L7,20 H17 L18,7 M9,7 V4 H15 V7");

	// Commands (from the comp)
	public static readonly Geometry User = Geometry.Parse("M12,4 A4,4 0 1 1 11.99,4 Z M4,21 A8,8 0 0 1 20,21");
	public static readonly Geometry Password = Geometry.Parse("M8,11 A4,4 0 1 1 7.99,11 Z M11,12 L20,3 M17,6 L20,9 M14,9 L16,11");
	public static readonly Geometry External = Geometry.Parse("M14,4 H20 V10 M20,4 L11,13 M18,14 V19 A1,1 0 0 1 17,20 H5 A1,1 0 0 1 4,19 V7 A1,1 0 0 1 5,6 H10");
	public static readonly Geometry Save = Geometry.Parse("M5,4 H16 L20,8 V19 A1,1 0 0 1 19,20 H5 A1,1 0 0 1 4,19 V5 A1,1 0 0 1 5,4 Z M8,4 V9 H15 V4 M7,20 V14 H17 V20");
	public static readonly Geometry Edit = Geometry.Parse("M14.5,5.5 L18.5,9.5 M4,20 L4.8,16 L16,4.8 A1.4,1.4 0 0 1 18,4.8 L19.2,6 A1.4,1.4 0 0 1 19.2,8 L8,19.2 Z");

	public static readonly Geometry Search = Geometry.Parse("M8.5,3 A5.5,5.5 0 1 1 8.49,3 Z M12.5,12.5 L17,17");
	public static readonly Geometry Plus = Geometry.Parse("M10,4 V16 M4,10 H16");
	public static readonly Geometry Lock = Geometry.Parse("M6,9 V6.5 A4,4 0 0 1 14,6.5 V9 M4,9 H16 V17.5 H4 Z M10,12 V14.5");
	public static readonly Geometry Unlock = Geometry.Parse("M6,9 V5.5 A4,4 0 0 1 14,5.5 M4,9 H16 V17.5 H4 Z M10,12 V14.5");
	public static readonly Geometry Attachment = Geometry.Parse("M20,11.5 L12,19.5 A4.6,4.6 0 0 1 5.5,13 L13.5,5 A3,3 0 0 1 17.8,9.3 L10,17 A1.4,1.4 0 0 1 8,15 L15.3,7.7");
	public static readonly Geometry Download = Geometry.Parse("M12,4 V15 M7,10 L12,15 L17,10 M5,20 H19");
	public static readonly Geometry Keyboard = Geometry.Parse("M4,6 H20 A1,1 0 0 1 21,7 V17 A1,1 0 0 1 20,18 H4 A1,1 0 0 1 3,17 V7 A1,1 0 0 1 4,6 Z M7,10 V10.01 M10.5,10 V10.01 M14,10 V10.01 M17.5,10 V10.01 M8,14.5 H16");
	public static readonly Geometry Database = Geometry.Parse("M5,2.5 H12 L15.5,6 V17.5 H5 Z M12,2.5 V6 H15.5 M8,10.5 H12.5 M8,13.5 H12.5");
	public static readonly Geometry Eye = Geometry.Parse("M1.5,10 C4.5,4.5 15.5,4.5 18.5,10 C15.5,15.5 4.5,15.5 1.5,10 Z M10,7.5 A2.5,2.5 0 1 1 9.99,7.5 Z");
	public static readonly Geometry EyeOff = Geometry.Parse("M1.5,10 C4.5,4.5 15.5,4.5 18.5,10 C15.5,15.5 4.5,15.5 1.5,10 Z M10,7.5 A2.5,2.5 0 1 1 9.99,7.5 Z M3,3 L17,17");
	public static readonly Geometry Key = Geometry.Parse("M6.5,6.5 A3.5,3.5 0 1 1 6.49,6.5 Z M9.5,11.5 L17,11.5 M14.5,11.5 V14.5 M17,11.5 V14");
	public static readonly Geometry Check = Geometry.Parse("M3.5,10.5 L8,15 L16.5,5.5");
	public static readonly Geometry ChevronDown = Geometry.Parse("M5,8 L10,13 L15,8");
	public static readonly Geometry ChevronRight = Geometry.Parse("M8,5 L13,10 L8,15");
	public static readonly Geometry Globe = Geometry.Parse("M12,3 A9,9 0 1 1 11.99,3 Z M3,12 H21 M12,3 C9,6 9,18 12,21 M12,3 C15,6 15,18 12,21");
	// Windows Hello: a face in a scanning frame. Touch ID: a fingerprint.
	public static readonly Geometry FaceScan = Geometry.Parse("M4,8 V5 A1,1 0 0 1 5,4 H8 M16,4 H19 A1,1 0 0 1 20,5 V8 M20,16 V19 A1,1 0 0 1 19,20 H16 M8,20 H5 A1,1 0 0 1 4,19 V16 M9,9.5 V10.5 M15,9.5 V10.5 M9,14.5 A4,4 0 0 0 15,14.5");
	public static readonly Geometry Fingerprint = Geometry.Parse("M4,13 A8,8 0 0 1 20,13 V15 M7,18 V13 A5,5 0 0 1 17,13 V18 M10,21 V13 A2,2 0 0 1 14,13 V21");
	public static readonly Geometry Dice = Geometry.Parse("M3.5,3.5 H16.5 V16.5 H3.5 Z M7,7 V7.1 M13,7 V7.1 M10,10 V10.1 M7,13 V13.1 M13,13 V13.1");
}
