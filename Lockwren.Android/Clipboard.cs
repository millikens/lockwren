using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>Copies something secret, and clears the clipboard after a while.
/// Android freezes apps soon after they leave the screen, timers and all; a
/// short foreground service is what it offers to still do this on time.</summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeShortService)]
public sealed class ClipboardCleaner : Service
{
	public const int Seconds = 30;
	private const string Channel = "clipboard";
	private static readonly Handler g_handler = new(Looper.MainLooper!);
	private static readonly Java.Lang.Runnable g_clear = new(Clear);

	public static void Copy(Context ctx, string strText, bool bSecret)
	{
		var cm = (ClipboardManager)ctx.GetSystemService(ClipboardName)!;
		ClipData clip = ClipData.NewPlainText("Lockwren", strText)!;
		var extras = new PersistableBundle();
		extras.PutBoolean("android.content.extra.IS_SENSITIVE", bSecret); // Not shown in the preview, from Android 13
		clip.Description!.Extras = extras;
		cm.PrimaryClip = clip;
		g_handler.RemoveCallbacks(g_clear);
		g_bWaiting = bSecret;
		if(!bSecret) { g_running?.Stop(); return; } // What it was to clear is gone already
		g_handler.PostDelayed(g_clear, Seconds * 1000);
		try { ctx.StartForegroundService(new Intent(ctx, typeof(ClipboardCleaner))); }
		catch(Java.Lang.Exception) { } // The timer alone, then
	}

	private const string ClipboardName = "clipboard";
	private static ClipboardCleaner? g_running;
	private static bool g_bWaiting; // There's something to clear
	private int m_nStart;

	/// <summary>Not if it's been started again meanwhile: Android ends an app
	/// whose service stops before it has shown its notification.</summary>
	private void Stop() => StopSelf(m_nStart);

	private static void Clear()
	{
		try { ((ClipboardManager)Application.Context.GetSystemService(ClipboardName)!).ClearPrimaryClip(); }
		catch(Java.Lang.Exception) { }
		g_bWaiting = false;
		g_running?.Stop();
	}

	public override IBinder? OnBind(Intent? intent) => null;

	public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
	{
		g_running = this;
		m_nStart = startId;
		var nm = (NotificationManager)GetSystemService(NotificationService)!;
		nm.CreateNotificationChannel(new NotificationChannel(Channel, T("Clearing the clipboard"), NotificationImportance.Low));
		Notification n = new Notification.Builder(this, Channel).SetSmallIcon(Resource.Drawable.ic_bird)!
			.SetContentTitle(T("Copied"))!.SetContentText(N(Seconds, "The clipboard clears in {0} second.", "The clipboard clears in {0} seconds."))!.Build()!;
		if(OperatingSystem.IsAndroidVersionAtLeast(34)) StartForeground(1, n, ForegroundService.TypeShortService);
		else StartForeground(1, n);
		if(!g_bWaiting) Stop(); // Something else was copied before this began
		return StartCommandResult.NotSticky;
	}

	/// <summary>Android's own limit, minutes away: never reached, but it insists.</summary>
	public override void OnTimeout(int startId) => Clear();

	public override void OnDestroy() { g_running = null; base.OnDestroy(); }
}
