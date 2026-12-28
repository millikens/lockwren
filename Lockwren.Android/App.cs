using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using KeePassLib.Keys;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

[Application(Label = "Lockwren", Icon = "@mipmap/ic_launcher", Theme = "@style/App", AllowBackup = false, FullBackupContent = false,
	DataExtractionRules = "@xml/backup_rules", SupportsRtl = true, LargeHeap = true, EnableOnBackInvokedCallback = false)]
public sealed class App(IntPtr h, JniHandleOwnership o) : Application(h, o)
{
	public override void OnCreate()
	{
		base.OnCreate();
		string strDir = FilesDir!.AbsolutePath;
		CrashFile = Path.Combine(strDir, "crash.txt");
		AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => NoteCrash(e.Exception);
		AppDomain.CurrentDomain.UnhandledException += (_, e) => NoteCrash(e.ExceptionObject as Exception);
		AppSettings.FilePath = Path.Combine(strDir, "settings.json");
		QuickUnlock.FilePath = Path.Combine(strDir, "quick-unlock.json");
		QuickUnlock.Platform = Fingerprint.Instance;
		BrandLogos.FilePath = Path.Combine(strDir, "logos.json");
		Browsers.Signers = Signers;
		Session.Start(this, strDir);
		UseSettings();
	}

	/// <summary>Puts the language and which pictures to show into effect.</summary>
	internal static void UseSettings()
	{
		AppSettings s = Session.Settings;
		Lang.Load(Lang.Resolve(s.Language, System.Globalization.CultureInfo.CurrentUICulture));
		BrandLogos.Show = s.ShowLogos;
		GenericIcons.Show = s.ShowGenericIcons;
	}

	/// <summary>Who signed an app: the certificates it was ever signed with,
	/// which Android has checked. Empty if several signed it at once.</summary>
	private static IReadOnlyList<string> Signers(string strApp)
	{
		try
		{
			SigningInfo? si = Context.PackageManager!.GetPackageInfo(strApp, PackageInfoFlags.SigningCertificates)!.SigningInfo;
			return si == null || si.HasMultipleSigners ? [] : (si.GetSigningCertificateHistory() ?? []).Select(c => OpenVault.Hash(c.ToByteArray()!)).ToList();
		}
		catch(PackageManager.NameNotFoundException) { return []; }
	}

	/// <summary>Why it stopped, to show at the next start. It stays on the phone.</summary>
	internal static string CrashFile { get; private set; } = "";

	private static void NoteCrash(Exception? ex)
	{
		try { File.WriteAllText(CrashFile, $"{DateTime.Now:u} Android {Build.VERSION.Release}, {Build.Manufacturer} {Build.Model}\n{ex}"); }
		catch(Exception) { }
	}
}

/// <summary>The database that's open, for the app and for filling in other
/// apps alike, and when it locks.</summary>
internal static class Session
{
	private static readonly Handler g_handler = new(Looper.MainLooper!);
	private static Context g_ctx = null!;
	private static long g_msUsed;

	public static VaultList Files { get; private set; } = null!;
	public static AppSettings Settings { get; private set; } = null!;
	private static OpenVault? g_vault;
	/// <summary>It was locked, or opened: screens show something else.</summary>
	public static event Action? Changed;

	public static void Start(Context ctx, string strDir)
	{
		g_ctx = ctx;
		Files = VaultList.Load(Path.Combine(strDir, "databases"));
		Settings = AppSettings.Load();
		// With the screen off, someone else may pick the phone up
		ctx.RegisterReceiver(new ScreenOff(), new IntentFilter(Intent.ActionScreenOff));
	}

	private sealed class ScreenOff : BroadcastReceiver
	{
		public override void OnReceive(Context? context, Intent? intent) { if(Settings.LockWithSystem) Lock(); }
	}

	/// <summary>The open database, or null if it's locked. Looks at the clock
	/// too: timers stand still while the phone sleeps.</summary>
	public static OpenVault? Vault
	{
		get
		{
			if(g_vault != null && Settings.AutoLockMinutes > 0 && SystemClock.ElapsedRealtime() - g_msUsed > Settings.AutoLockMinutes * 60_000L) Lock();
			return g_vault;
		}
	}

	private static readonly Java.Lang.Runnable g_check = new(() => { if(Vault != null) Used(false); });

	/// <summary>Starts the time until it locks again.</summary>
	public static void Used() => Used(true);

	private static void Used(bool bNow)
	{
		if(bNow) g_msUsed = SystemClock.ElapsedRealtime();
		g_handler.RemoveCallbacks(g_check);
		if(g_vault != null && Settings.AutoLockMinutes > 0) g_handler.PostDelayed(g_check, Math.Max(1000, g_msUsed + Settings.AutoLockMinutes * 60_000L + 500 - SystemClock.ElapsedRealtime()));
	}

	public static void Lock()
	{
		OpenVault? v = g_vault;
		if(v == null) return;
		g_vault = null;
		_ = v.CloseAsync();
		Changed?.Invoke();
	}

	private static void Set(OpenVault v)
	{
		OpenVault? vOld = g_vault;
		g_vault = v;
		if(vOld != null) _ = vOld.CloseAsync();
		Used();
		Changed?.Invoke();
	}

	/// <summary>The key made of the password and, if there is one, the key file.</summary>
	public static CompositeKey MakeKey(string strPassword, VaultInfo f)
	{
		var key = new CompositeKey();
		if(strPassword.Length > 0) key.AddUserKey(new KcpPassword(strPassword));
		if(f.KeyUri != null)
		{
			string strTemp = Path.Combine(g_ctx.CacheDir!.AbsolutePath, "key.tmp");
			try
			{
				byte[] pb;
				try { pb = new PhoneFile(g_ctx, f.KeyUri).Read(); }
				catch(Exception ex) { throw new IOException(T("The key file can't be read: {0}", ex.Message), ex); }
				File.WriteAllBytes(strTemp, pb);
				key.AddUserKey(new KcpKeyFile(strTemp, true));
			}
			finally { try { File.Delete(strTemp); } catch(IOException) { } }
		}
		return key;
	}

	public static async Task OpenAsync(VaultInfo f, Func<CompositeKey> fKey, Func<KdfCost.Cost, bool> fAllow) =>
		Set(await Task.Run(() => OpenVault.Open(Files, f, new PhoneFile(g_ctx, f.Uri), fKey(), fAllow)));

	public static async Task CreateAsync(VaultInfo f, string strPassword) =>
		Set(await Task.Run(() => OpenVault.Create(Files, f, new PhoneFile(g_ctx, f.Uri), MakeKey(strPassword, f))));

	public static bool CanUseFingerprint(VaultInfo f) => QuickUnlock.IsOn(Settings) && QuickUnlock.State(Files.CopyOf(f)) == QuickUnlock.KeptState.Ready;
}

/// <summary>A file the user picked, read and written through the app that
/// keeps it (Google Drive, OneDrive, the phone's own storage...).</summary>
internal sealed class PhoneFile(Context ctx, string strUri) : IRemoteFile
{
	private const int MaxBytes = 256 * 1024 * 1024;
	private readonly Android.Net.Uri m_uri = Android.Net.Uri.Parse(strUri)!;

	public byte[] Read() => Read(MaxBytes);

	public byte[] Read(int nMost)
	{
		try
		{
			using Stream s = ctx.ContentResolver!.OpenInputStream(m_uri) ?? throw new IOException(T("The file can't be read."));
			using var ms = new MemoryStream();
			byte[] pb = new byte[81920];
			for(int cb; (cb = s.Read(pb, 0, pb.Length)) > 0; )
			{
				if(ms.Length + cb > nMost) throw new IOException(T("The file is too large."));
				ms.Write(pb, 0, cb);
			}
			return ms.ToArray();
		}
		catch(Java.Lang.Exception ex) { throw new IOException(ex.Message ?? ex.GetType().Name, ex); }
	}

	public void Write(byte[] pb)
	{
		try
		{
			// "t": without it, some apps leave the end of a longer old file behind
			using Stream s = Open("wt") ?? Open("rwt") ?? throw new IOException(T("The app that keeps this file doesn't let Lockwren save it."));
			s.Write(pb, 0, pb.Length);
			s.Flush();
		}
		catch(Java.Lang.Exception ex) { throw new IOException(ex.Message ?? ex.GetType().Name, ex); }
	}

	private Stream? Open(string strMode)
	{
		try { return ctx.ContentResolver!.OpenOutputStream(m_uri, strMode); }
		catch(Exception ex) when(ex is Java.Lang.IllegalArgumentException or Java.Lang.UnsupportedOperationException or Java.IO.FileNotFoundException or FileNotFoundException) { return null; }
	}

	public static string NameOf(Context ctx, Android.Net.Uri uri)
	{
		string strName = uri.LastPathSegment ?? "";
		try
		{
			using Android.Database.ICursor? c = ctx.ContentResolver!.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
			if(c != null && c.MoveToFirst() && c.GetString(0) is { Length: > 0 } str) strName = str;
		}
		catch(Exception) { } // The name is only shown
		return strName;
	}

	/// <summary>Keeps the right to open the file after a restart, and notes its
	/// name and which app keeps it.</summary>
	public static (string Name, string Place) Keep(Context ctx, Android.Net.Uri uri)
	{
		const ActivityFlags both = ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission;
		try { ctx.ContentResolver!.TakePersistableUriPermission(uri, both); }
		catch(Java.Lang.SecurityException)
		{
			try { ctx.ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); }
			catch(Java.Lang.SecurityException) { } // Works until the phone restarts
		}

		string strName = NameOf(ctx, uri);
		string strPlace = uri.Authority switch
		{
			"com.android.externalstorage.documents" or "com.android.providers.downloads.documents" or "com.android.providers.media.documents" => T("On this phone"),
			_ => ""
		};
		if(strPlace.Length == 0 && uri.Authority != null)
			try { strPlace = ctx.PackageManager!.ResolveContentProvider(uri.Authority, 0)?.ApplicationInfo?.LoadLabel(ctx.PackageManager)?.ToString() ?? ""; }
			catch(Exception) { }
		return (strName, strPlace.Length > 0 ? strPlace : T("Another app"));
	}
}
