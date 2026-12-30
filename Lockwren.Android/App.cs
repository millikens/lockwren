using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using Android.Runtime;
using KeePassLib;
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
		LoadPopularPasswords();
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
		if(OperatingSystem.IsAndroidVersionAtLeast(31) && Context.GetSystemService(UiModeService) is UiModeManager ui)
			ui.SetApplicationNightMode((int)(s.Theme switch { "Light" => UiNightMode.No, "Dark" => UiNightMode.Yes, _ => UiNightMode.Auto })); // Auto: as the phone is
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

	/// <summary>Loads the common-password list KeePassLib's strength estimator
	/// checks against (the desktop app loads its own copy the same way). Without
	/// it the estimator has no dictionary and overrates common passwords; its
	/// MaxLength getter also asserts in debug builds, which crashed the entry view.</summary>
	private static void LoadPopularPasswords()
	{
		try
		{
			using Stream? s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("MostPopularPasswords.txt.gz");
			if(s == null) return;
			using var ms = new MemoryStream();
			s.CopyTo(ms);
			KeePassLib.Cryptography.PopularPasswords.Add(ms.ToArray(), true);
		}
		catch(Exception) { } // The estimator still works without it
	}

	/// <summary>Why it stopped, to show at the next start. It stays on the phone.</summary>
	internal static string CrashFile { get; private set; } = "";

	private static void NoteCrash(Exception? ex)
	{
		try { File.WriteAllText(CrashFile, $"{DateTime.Now:u} Android {Build.VERSION.Release}, {Build.Manufacturer} {Build.Model}\n{ex}"); }
		catch(Exception) { }
	}
}

/// <summary>The databases that are open, for the app and for filling in other
/// apps alike, and when they lock. The first is the one the user unlocked;
/// the others were opened beside it, and all lock together.</summary>
internal static class Session
{
	private static readonly Handler g_handler = new(Looper.MainLooper!);
	private static Context g_ctx = null!;
	private static long g_msUsed;

	public static VaultList Files { get; private set; } = null!;
	public static AppSettings Settings { get; private set; } = null!;
	private static readonly List<OpenVault> g_vaults = new();
	/// <summary>All were locked, or the first was opened: screens show something else.</summary>
	public static event Action? Changed;
	/// <summary>Another was opened beside the first, or closed.</summary>
	public static event Action? Listed;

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

	/// <summary>The first open database, or null if they're locked. Looks at
	/// the clock too: timers stand still while the phone sleeps.</summary>
	public static OpenVault? Vault
	{
		get
		{
			if(g_vaults.Count > 0 && Settings.AutoLockMinutes > 0 && SystemClock.ElapsedRealtime() - g_msUsed > Settings.AutoLockMinutes * 60_000L) Lock();
			return g_vaults.FirstOrDefault();
		}
	}

	public static bool HasSeveral => g_vaults.Count > 1;
	/// <summary>All that are open, the first one first.</summary>
	public static List<OpenVault> Vaults => Vault == null ? new() : g_vaults.ToList();
	public static bool IsOpen(OpenVault v) => Vaults.Contains(v);

	/// <summary>The open database something is in. The list asks this as it
	/// draws, so it doesn't look at the clock and lock.</summary>
	public static OpenVault? VaultOf(PwGroup? pg)
	{
		while(pg?.ParentGroup != null) pg = pg.ParentGroup;
		return pg == null ? null : g_vaults.FirstOrDefault(v => v.Database.RootGroup == pg);
	}
	public static OpenVault? VaultOf(PwEntry pe) => VaultOf(pe.ParentGroup);

	/// <summary>Every entry but those in a recycle bin, by title.</summary>
	public static List<PwEntry> Entries() => ByTitle(v => v.Entries());
	public static List<PwEntry> Recycled() => ByTitle(v => v.Recycled());

	private static List<PwEntry> ByTitle(Func<OpenVault, List<PwEntry>> f)
	{
		List<OpenVault> l = Vaults;
		return l.Count == 1 ? f(l[0]) : l.SelectMany(f).OrderBy(OpenVault.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	private static readonly Java.Lang.Runnable g_check = new(() => { if(Vault != null) Used(false); });

	/// <summary>Starts the time until it locks again.</summary>
	public static void Used() => Used(true);

	private static void Used(bool bNow)
	{
		if(bNow) g_msUsed = SystemClock.ElapsedRealtime();
		g_handler.RemoveCallbacks(g_check);
		if(g_vaults.Count > 0 && Settings.AutoLockMinutes > 0) g_handler.PostDelayed(g_check, Math.Max(1000, g_msUsed + Settings.AutoLockMinutes * 60_000L + 500 - SystemClock.ElapsedRealtime()));
	}

	public static void Lock()
	{
		if(g_vaults.Count == 0) return;
		CloseAll();
		Changed?.Invoke();
	}

	/// <summary>How long until it locks by itself, if it isn't used.</summary>
	public static long MsLeft => Settings.AutoLockMinutes > 0 ? g_msUsed + Settings.AutoLockMinutes * 60_000L - SystemClock.ElapsedRealtime() : long.MaxValue;

	private static void CloseAll()
	{
		CopyNotice.Hide(g_ctx);
		foreach(OpenVault v in g_vaults) _ = v.CloseAsync();
		g_vaults.Clear();
		Problems.Clear();
		Following = Task.CompletedTask;
	}

	private static void Set(OpenVault v)
	{
		CloseAll();
		g_vaults.Add(v);
		Used();
		Following = FollowAsync(v);
		Changed?.Invoke();
	}

	/// <summary>The key made of the password and, if there is one, the key file.</summary>
	public static CompositeKey MakeKey(string strPassword, VaultInfo f)
	{
		var key = new CompositeKey();
		if(strPassword.Length > 0) key.AddUserKey(new KcpPassword(strPassword));
		if(f.KeyUri != null)
		{
			string strTemp = Path.Combine(g_ctx.CacheDir!.AbsolutePath, "key-" + Guid.NewGuid().ToString("N"));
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

	/// <summary>Makes a new database: beside those that are open, if any are.</summary>
	public static async Task CreateAsync(VaultInfo f, string strPassword)
	{
		OpenVault? home = Vault;
		OpenVault v = await Task.Run(() => OpenVault.Create(Files, f, new PhoneFile(g_ctx, f.Uri), MakeKey(strPassword, f), home != null));
		if(home == null) Set(v);
		else if(Vault == home) AddBeside(home, v);
		else await v.CloseAsync();
	}

	// ---- Others beside the first ---------------------------------------------

	private static readonly HashSet<VaultInfo> g_opening = new();

	/// <summary>Those meant to open with the first one that didn't, and why.</summary>
	public static readonly Dictionary<VaultInfo, string> Problems = new();

	/// <summary>Done once those that open with the first one have been tried.</summary>
	public static Task Following { get; private set; } = Task.CompletedTask;

	private static string? g_strDevice;
	public static string Device => g_strDevice ??= OpensWith.DeviceName(Build.Model ?? "");

	public static OpenVault? VaultFor(VaultInfo f) => Vaults.FirstOrDefault(v => v.Info == f);
	public static bool IsOpening(VaultInfo f) => g_opening.Contains(f);

	/// <summary>Those the first one's entries open, on this phone.</summary>
	public static List<OpensWith.Target> Targets() => Vault is OpenVault v ? OpensWith.Find(v, Files.Files, Device) : new();

	/// <summary>Files known here that aren't open, but were beside the first one or open with it.</summary>
	public static List<VaultInfo> Waiting()
	{
		if(Vault is not OpenVault home) return new();
		HashSet<VaultInfo> with = Targets().Select(t => t.File).ToHashSet();
		return Files.Files.Where(f => (home.Info.Beside.Contains(f.Id) || with.Contains(f)) && VaultFor(f) == null).ToList();
	}

	/// <summary>Opens a database beside the first one. If that was locked in
	/// the meantime, this one is closed again.</summary>
	public static async Task OpenBesideAsync(VaultInfo f, Func<CompositeKey> fKey, Func<KdfCost.Cost, bool> fAllow)
	{
		OpenVault home = Vault ?? throw new System.OperationCanceledException();
		if(VaultFor(f) != null) return;
		if(!g_opening.Add(f)) throw new InvalidOperationException(T("It’s being opened already."));
		OpenVault v;
		try { v = await Task.Run(() => OpenVault.Open(Files, f, new PhoneFile(g_ctx, f.Uri), fKey(), fAllow, true)); }
		finally { g_opening.Remove(f); }
		if(Vault != home) { await v.CloseAsync(); throw new System.OperationCanceledException(); }
		AddBeside(home, v);
	}

	private static void AddBeside(OpenVault home, OpenVault v)
	{
		VaultInfo f = v.Info;
		g_vaults.Add(v);
		Problems.Remove(f);
		if(!home.Info.Beside.Contains(f.Id)) { home.Info.Beside = [.. home.Info.Beside, f.Id]; Files.Save(); }
		Listed?.Invoke();
	}

	/// <summary>Closes one opened beside the first.</summary>
	/// <param name="bForget">Not shown among the locked ones next time either.</param>
	public static void Close(VaultInfo f, bool bForget)
	{
		if(Vault is not OpenVault home || f == home.Info) return;
		if(bForget && home.Info.Beside.Contains(f.Id)) { home.Info.Beside = home.Info.Beside.Where(s => s != f.Id).ToList(); Files.Save(); }
		Problems.Remove(f);
		if(VaultFor(f) is OpenVault v) { g_vaults.Remove(v); _ = v.CloseAsync(); }
		Listed?.Invoke();
	}

	/// <summary>Opens what the first one's AutoOpen group lists. Only that one's: no chains, no loops.</summary>
	private static async Task FollowAsync(OpenVault home)
	{
		List<OpensWith.Target> l;
		try { l = OpensWith.Find(home, Files.Files, Device); } catch(Exception) { return; }
		foreach(OpensWith.Target t in l.Where(t => !t.WaitForClick))
		{
			if(Vault != home) return;
			try { await OpenTargetAsync(t); }
			catch(System.OperationCanceledException) when(Vault != home) { return; }
			catch(Exception ex)
			{
				if(Vault != home) return;
				Problems[t.File] = ProblemText(ex, home);
				Listed?.Invoke();
			}
		}
	}

	/// <summary>Opens one with the password kept in the first one.</summary>
	public static Task OpenTargetAsync(OpensWith.Target t)
	{
		string strPassword = OpenVault.Password(t.Entry);
		return OpenBesideAsync(t.File, () => MakeKey(strPassword, t.File), IsUsual);
	}

	public static string ProblemText(Exception ex, OpenVault home) => ex switch
	{
		InvalidCompositeKeyException => T("The master password saved in {0} doesn't open it any more: it may have been changed. Enter the new one to open it and save it in {0}.", home.Name),
		System.OperationCanceledException => T("It would take very long to open. Click it to open it anyway."),
		_ => ex.Message
	};

	/// <summary>Whether a file asks for no more work than a phone does in moments.</summary>
	public static bool IsUsual(KdfCost.Cost c)
	{
		var mi = new ActivityManager.MemoryInfo();
		((ActivityManager)g_ctx.GetSystemService(Context.ActivityService)!).GetMemoryInfo(mi);
		return c.Memory < (ulong)mi.TotalMem / 4 && c.Work < 100;
	}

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
