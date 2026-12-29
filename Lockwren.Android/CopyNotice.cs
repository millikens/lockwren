using Android.App;
using Android.Content;
using Android.OS;
using Android.Widget;
using KeePassLib;
using KeePassLib.Utility;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>
/// A notification with buttons that copy the username, password or one-time
/// code of the entry that was open as the user went to another app. For apps
/// that can't be filled in. Nothing is copied before a button is tapped, and
/// nothing secret is in the notification itself: only which entry it's for.
/// </summary>
[BroadcastReceiver(Exported = false)]
public sealed class CopyNotice : BroadcastReceiver
{
	private const string Channel = "copy-buttons", OldChannel = "copy"; // A channel can't be made more visible later
	private const int Id = 2; // 1 is the clipboard's
	private const long MostMs = 5 * 60_000;
	private const string VaultExtra = "vault", EntryExtra = "entry", WhatExtra = "what";
	private const string User = "user", Password = "password", Code = "code";

	private static NotificationManager Manager(Context ctx) => (NotificationManager)ctx.GetSystemService(Context.NotificationService)!;

	/// <summary>Android lets it be shown: the user allowed it, and didn't turn it off since.</summary>
	public static bool IsAllowed(Context ctx)
	{
		NotificationManager nm = Manager(ctx);
		return nm.AreNotificationsEnabled() && nm.GetNotificationChannel(Channel)?.Importance != NotificationImportance.None;
	}

	public static bool IsOn(Context ctx) => Session.Files.CopyNotice && IsAllowed(ctx);

	public static void Show(Context ctx, PwEntry pe)
	{
		if(!IsOn(ctx) || Session.Vault == null || Session.VaultOf(pe) is not OpenVault v || v.IsRecycled(pe)) return;
		long ms = Math.Min(MostMs, Session.MsLeft);
		if(ms <= 0) return;
		NotificationManager nm = Manager(ctx);
		Notification.Builder b = Make(ctx, LockwrenAutofill.Title(pe), T("Tap what you want to copy."), ms);

		int nActions = 0;
		void Add(string strText, string strWhat)
		{
			Intent i = new Intent(ctx, typeof(CopyNotice)).PutExtra(VaultExtra, v.Info.Id)!.PutExtra(EntryExtra, pe.Uuid.ToHexString())!.PutExtra(WhatExtra, strWhat)!;
			PendingIntent pi = PendingIntent.GetBroadcast(ctx, ++nActions, i, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
			var a = new Notification.Action.Builder(null, strText, pi);
			if(OperatingSystem.IsAndroidVersionAtLeast(31)) a.SetAuthenticationRequired(true);
			b.AddAction(a.Build());
		}
		if(OpenVault.User(pe).Length > 0) Add(T("Copy username"), User);
		if(!pe.Strings.GetSafe(PwDefs.PasswordField).IsEmpty) Add(T("Copy password"), Password);
		if(Totp.FromEntry(pe) != null) Add(T("Copy code"), Code);
		if(nActions > 0) nm.Notify(Id, b.Build());
	}

	/// <summary>Shows that it works, as it's turned on.</summary>
	public static void ShowExample(Context ctx)
	{
		if(IsOn(ctx)) Manager(ctx).Notify(Id, Make(ctx, T("The copy buttons are on"), T("They appear here when you leave Lockwren after opening an entry."), 60_000).Build());
	}

	private static Notification.Builder Make(Context ctx, string strTitle, string strText, long msShown)
	{
		// Among those that are noticed, not the silent ones that phones fold away; but without a sound
		var c = new NotificationChannel(Channel, T("Copy buttons"), NotificationImportance.Default) { LockscreenVisibility = NotificationVisibility.Secret };
		c.SetSound(null, null);
		c.EnableVibration(false);
		Manager(ctx).DeleteNotificationChannel(OldChannel);
		Manager(ctx).CreateNotificationChannel(c);
		Notification.Builder b = new Notification.Builder(ctx, Channel).SetSmallIcon(Resource.Drawable.ic_bird)!
			.SetContentTitle(strTitle)!.SetContentText(strText)!
			.SetVisibility(NotificationVisibility.Secret)! // Not on the lock screen
			.SetLocalOnly(true)! // Nor on a watch
			.SetShowWhen(false)!.SetOnlyAlertOnce(true)!
			.SetTimeoutAfter(msShown)!; // Android's own clock: this app's timers may stand still by then
		if(ctx.PackageManager!.GetLaunchIntentForPackage(ctx.PackageName!) is Intent open) b.SetContentIntent(PendingIntent.GetActivity(ctx, 0, open, PendingIntentFlags.Immutable));
		return b;
	}

	public static void Hide(Context ctx) => Manager(ctx).Cancel(Id);

	public override void OnReceive(Context? ctx, Intent? intent)
	{
		if(ctx == null || intent == null) return;
		void Say(string str) => Toast.MakeText(ctx, str, ToastLength.Short)!.Show();
		try
		{
			if(ctx.GetSystemService(Context.KeyguardService) is KeyguardManager { IsKeyguardLocked: true }) return;
			// Looks at the clock too; and Android may have ended the app since, with everything in it
			OpenVault? v = Session.Vaults.FirstOrDefault(x => x.Info.Id == intent.GetStringExtra(VaultExtra));
			PwEntry? pe = v?.Database.RootGroup.FindEntry(new PwUuid(MemUtil.HexStringToByteArray(intent.GetStringExtra(EntryExtra) ?? "")), true);
			if(v == null || pe == null || v.IsRecycled(pe))
			{
				Hide(ctx);
				Say(v == null ? T("Lockwren is locked. Open it to copy.") : T("This entry isn’t there any more."));
				return;
			}
			(string str, string strSaid, bool bSecret) = intent.GetStringExtra(WhatExtra) switch
			{
				User => (OpenVault.User(pe), T("{0} copied", T("Username")), false),
				Password => (OpenVault.Password(pe), T("{0} copied", T("Password")), true),
				Code => (Totp.FromEntry(pe) is TotpSettings t ? Totp.Generate(t) : "", T("{0} copied", T("One-time code")), true),
				_ => ("", "", false)
			};
			if(str.Length == 0) return;
			ClipboardCleaner.Copy(ctx, str, bSecret);
			Say(strSaid);
		}
		catch(Exception) { Say(T("That couldn’t be copied. Open Lockwren to copy it there.")); }
	}
}
