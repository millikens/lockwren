using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Lockwren.Services;

/// <summary>
/// Makes Windows' own libraries load from the system folder only. .NET looks
/// next to the program first, so a DLL with the right name placed there (say,
/// in a Downloads folder) would otherwise run inside KeePass.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe class SystemLibraries
{
	private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

	// Shipped with the app, loaded from its folder by full path only. (KeePassLib's
	// optional native helper, KeePassLibC, isn't shipped: it is switched off,
	// and a copy planted next to the program is never loaded.)
	private static readonly string[] g_vOwn = { "libSkiaSharp", "libHarfBuzzSharp", "av_libGLESv2" };

	private static delegate* unmanaged<char*, IntPtr, uint, IntPtr> g_pLoadLibraryEx;

	/// <summary>Call before anything else in the program.</summary>
	public static void Protect()
	{
		// By full path, as a normal import would already search the program's folder
		IntPtr hKernel = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "kernel32.dll"));
		g_pLoadLibraryEx = (delegate* unmanaged<char*, IntPtr, uint, IntPtr>)NativeLibrary.GetExport(hKernel, "LoadLibraryExW");

		// For libraries that the bundled native code loads itself
		var pSetDirs = (delegate* unmanaged<uint, int>)NativeLibrary.GetExport(hKernel, "SetDefaultDllDirectories");
		pSetDirs(LOAD_LIBRARY_SEARCH_SYSTEM32);
		KeePassLib.Native.NativeLib.AllowNative = false;

		foreach(string strAssembly in new[] { "Lockwren", "KeePassLib", "Avalonia.Base", "Avalonia.Controls",
			"Avalonia.OpenGL", "Avalonia.Win32", "Avalonia.Win32.Automation", "Avalonia.Vulkan", "SkiaSharp" })
		{
			Assembly a;
			try { a = Assembly.Load(strAssembly); }
			catch(FileNotFoundException) { continue; }
			NativeLibrary.SetDllImportResolver(a, Resolve);
		}
	}

	private static IntPtr Resolve(string strName, Assembly a, DllImportSearchPath? sp)
	{
		if(g_vOwn.FirstOrDefault(s => strName.StartsWith(s, StringComparison.OrdinalIgnoreCase)) is string strOwn)
		{
			string strFile = Path.Combine(AppContext.BaseDirectory, strOwn + ".dll");
			// Not NativeLibrary.Load: that looks for the library's own imports
			// (av_libGLESv2's dxgi.dll, say) in its folder first. With the
			// full path the library comes from there, its imports from the
			// system folder only.
			fixed(char* pFile = strFile)
			{
				IntPtr hOwn = g_pLoadLibraryEx(pFile, IntPtr.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
				return hOwn != IntPtr.Zero ? hOwn : throw new DllNotFoundException(strFile + " is missing or can't be loaded.");
			}
		}
		fixed(char* p = strName)
		{
			IntPtr h = g_pLoadLibraryEx(p, IntPtr.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
			return h != IntPtr.Zero ? h : throw new DllNotFoundException(strName + " is not in the Windows system folder.");
		}
	}
}
