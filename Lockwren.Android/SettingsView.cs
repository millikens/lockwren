using Android.Content;
using Android.Credentials;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using KeePassLib.Keys;
using Lockwren.Services;
using static Android.Views.ViewGroup.LayoutParams;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

public sealed partial class MainActivity
{
	private static readonly int[] g_vAutoLock = [1, 2, 5, 10, 15, 30, 60, 0]; // As on the desktop

	private int m_nSettingsScroll;

	private void ShowSettings()
	{
		if(Session.Vault == null) return;
		Fresh();
		AppSettings s = Session.Settings;
		void Save(Action? f = null) { s.Save(); App.UseSettings(); f?.Invoke(); }
		LinearLayout l = U.Column(0), card = null!;
		ScrollView scroll = Scroll(l);
		void Again() { m_nSettingsScroll = scroll.ScrollY; ShowSettings(); }
		void Add(View w) => card.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		void Head(string str)
		{
			TextView t = U.Pad(U.Label(str, 15, U.Link, true), 28, 20, 28, 8);
			t.AccessibilityHeading = true;
			l.AddView(t, new LinearLayout.LayoutParams(MatchParent, WrapContent));
			card = U.Pad(U.Column(0), 0, 8, 0, 8);
			card.Background = U.Round(U.Panel, 24);
			l.AddView(card, new LinearLayout.LayoutParams(MatchParent, WrapContent) { LeftMargin = U.Dp(16), RightMargin = U.Dp(16) });
		}
		void Item(string strIcon, string str, Action f, string? strNote = null, string? strEnd = null) => Add(U.Pad(U.Column(0, U.Item(strIcon, str, f, strEnd, strNote: strNote)), 8, 0, 8, 0));
		void Pick<T>(string strTitle, IEnumerable<T> all, Func<T, string> fName, T now, Action<T> f)
		{
			LinearLayout p = U.Column(0, U.Pad(U.Heading(strTitle, 21), 12, 0, 12, 8));
			foreach(T x in all) p.AddView(U.Item(Equals(x, now) ? "check" : "right", fName(x), () => { CloseSheet(); f(x); }, bOn: Equals(x, now)), new LinearLayout.LayoutParams(MatchParent, WrapContent));
			ShowSheet(U.Pad(p, 12, 10, 12, 0));
		}

		Head(T("Locking"));
		string LockText(int n) => n == 0 ? T("Never") : N(n, "{0} minute", "{0} minutes");
		Item("clock", T("Lock after no use for"), () => Pick(T("Lock after no use for"), g_vAutoLock, LockText, s.AutoLockMinutes, n => { s.AutoLockMinutes = n; Save(Session.Used); Again(); }), strEnd: LockText(s.AutoLockMinutes));
		Add(U.Toggle(T("Lock when the screen turns off"), s.LockWithSystem, b => { s.LockWithSystem = b; Save(); }));
		if(QuickUnlock.IsAvailable) Add(U.Toggle(T("Fingerprint unlock"), QuickUnlock.IsOn(s), b => Run(() =>
		{
			try
			{
				if(b) TurnOnFingerprint();
				else { QuickUnlock.ForgetAll(); s.QuickUnlock = false; s.Save(); }
			}
			catch(Exception) { Again(); throw; }
			return Task.CompletedTask;
		}), T("Lockwren still asks for the master password every two weeks, so you don’t forget it.")));
		Add(U.Toggle(T("Hide Lockwren from screenshots and screen sharing"), s.ProtectFromCapture, b => { s.ProtectFromCapture = b; Save(Protect); }, T("Also from the list of recent apps")));

		Head(T("Other apps and websites"));
		bool bFill = CanFill;
		Item("app-window", T("Fill in passwords in other apps"), () => TurnOnAutofill(bFill), T("Lockwren suggests logins above the keyboard"), bFill ? T("On") : T("Off"));
		Add(U.Toggle(T("Copy buttons in a notification"), CopyNotice.IsOn(this), b =>
		{
			Session.Files.CopyNotice = b;
			Session.Files.Save();
			if(!b) CopyNotice.Hide(this);
			else if(!CopyNotice.IsAllowed(this)) AskForNotice();
			else ShowNoticeExample();
		}, T("For apps that can’t be filled in. Open an entry, go to another app, and pull down from the top to copy its username or password. The notification shows the entry’s name, but not on the lock screen.")));
		if(Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake)
		{
			bool bKeys = false;
			try { bKeys = GetSystemService(Java.Lang.Class.FromType(typeof(CredentialManager))) is CredentialManager m && m.IsEnabledCredentialProviderService(new ComponentName(this, "org.lockwren.app.PasskeyService")); }
			catch(Java.Lang.Exception) { } // Some phones don't have it
			Item("key", T("Passkeys"), () => TurnOnPasskeys(bKeys), T("Sign in without a password, and make new passkeys"), bKeys ? T("On") : T("Off"));
		}

		Head(T("Icons"));
		Add(U.Toggle(T("Show plain icons that fit an entry's title or website"), s.ShowGenericIcons, b => { s.ShowGenericIcons = b; Save(); }));
		int nLogos = BrandLogos.All.Count;
		if(nLogos > 0) Add(U.Toggle(T("Show logos beside entries"), s.ShowLogos, b => { s.ShowLogos = b; Save(); }));
		Item("picture", T("Brand logos"), () => LogosSheet(Again), nLogos == 0 ? T("No logos imported yet.") : N(nLogos, "{0} logo imported.", "{0} logos imported."));

		Head(T("Your files"));
		foreach(OpenVault v in Session.Vaults) Item("shield-lock", T("Change the master password"), () => ChangeKey(v), v.Info.Name);
		Add(U.Toggle(T("Offer to strengthen databases whose key settings are weak"), s.WarnWeakKeySettings, b => { s.WarnWeakKeySettings = b; Save(); }));
		Item("download", T("Import or export"), () => PickVault(T("Import or export"), TransferMenu));
		Item("file-text", T("Your files"), PickDatabase, T("Open another one, or close or remove one"));

		Head(T("Lockwren"));
		string ThemeName(string str) => str switch { "Light" => T("Light"), "Dark" => T("Dark"), _ => T("Same as the system") };
		Item("sun", T("Colors"), () => Pick(T("Colors"), new[] { "System", "Light", "Dark" }, ThemeName, s.Theme is "Light" or "Dark" ? s.Theme : "System", str =>
		{
			s.Theme = str;
			Save();
			if(OperatingSystem.IsAndroidVersionAtLeast(31)) Again(); else Recreate();
		}), strEnd: ThemeName(s.Theme));
		string LanguageName(string str) => Languages.Where(x => x.Code == str).Select(x => x.Name).FirstOrDefault() ?? T("Same as the system");
		Item("world", T("Language"), () => Pick(T("Language"), new[] { "" }.Concat(Languages.Select(x => x.Code)), LanguageName, Languages.Any(x => x.Code == s.Language) ? s.Language : "", str => { s.Language = str; Save(); Again(); }),
			T("Some texts of this test version are only in English so far."), LanguageName(s.Language));
		Item("shield-lock", T("About this test version"), () => Run(() => AskAsync("Lockwren " + PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName,
			T("This is an early test version. Try it with a copy of your file first, and keep a backup. Lockwren has no right to use the internet on this phone.") + "\n\n" +
			T("Lockwren is free software under the GNU General Public License, version 2 or later, and comes with no warranty. It’s based on KeePass by Dominik Reichl. The icons are from Tabler Icons (MIT)."), T("OK"))));
		l.SetPadding(0, 0, 0, U.Dp(24));

		TextView title = U.Heading(T("Settings"), 24);
		title.SetTextColor(Color.White);
		LinearLayout top = U.Pad(U.Row(4, U.IconButton("back", T("Back"), () => { m_nSettingsScroll = 0; ShowMain(); }, Color.White), title), 8, 6, 16, 14);
		top.Background = Ui.Hero(U.Head, U.Dp(32));
		SetWhole(U.Column(0, top, Ui.Tall(scroll)), () => { m_nSettingsScroll = 0; ShowMain(); }, ShowSettings, top: top);
		int nScroll = m_nSettingsScroll;
		if(nScroll > 0) scroll.Post(() => scroll.ScrollTo(0, nScroll));
	}

	private const int NoticeRequest = 2;
	private bool m_bNoticeAsked; // Away in the phone's settings to allow it

	private void AskForNotice()
	{
		if(OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Android.Content.PM.Permission.Granted)
			RequestPermissions([Android.Manifest.Permission.PostNotifications], NoticeRequest);
		else NoticeBlocked();
	}

	public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Android.Content.PM.Permission[] grantResults)
	{
		base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
		if(requestCode != NoticeRequest) return;
		if(CopyNotice.IsAllowed(this)) m_root.Post(ShowNoticeExample); // After OnResume, which takes it away
		else NoticeBlocked();
	}

	private void ShowNoticeExample() => Run(() =>
	{
		CopyNotice.ShowExample(this);
		Say(T("Pull down from the top of the screen to see an example."));
		return Task.CompletedTask;
	});

	/// <summary>Android asks only once or twice; after that it's up to its settings.</summary>
	private void NoticeBlocked() => Run(async () =>
	{
		if(Session.Vault == null) return;
		if(await AskAsync(T("Notifications are off for Lockwren"), T("The copy buttons need them. You can allow them in the phone’s settings."), T("Open the phone’s settings"), T("Cancel")) == 0)
		{
			StartActivity(new Intent(Android.Provider.Settings.ActionAppNotificationSettings).PutExtra(Android.Provider.Settings.ExtraAppPackage, PackageName));
			m_bNoticeAsked = true;
			return;
		}
		Session.Files.CopyNotice = false;
		Session.Files.Save();
		if(Session.Vault != null) ShowSettings();
	});

	private void TurnOnPasskeys(bool bOn) => Run(async () =>
	{
		if(await AskAsync(T("Passkeys"), bOn ? T("Lockwren can sign in with passkeys and make new ones. To turn it off, use the phone’s settings.") :
			T("Turn Lockwren on in the next screen. A site or app that offers a passkey can then use one from your file, or keep a new one there."), T("Open the phone’s settings"), T("Cancel")) != 0) return;
		try { StartActivity(new Intent(Android.Provider.Settings.ActionCredentialProvider, Android.Net.Uri.Parse("package:" + PackageName))); }
		catch(ActivityNotFoundException) { StartActivity(new Intent(Android.Provider.Settings.ActionSettings)); }
	});

	private void LogosSheet(Action fDone)
	{
		LinearLayout l = U.Column(10, U.Heading(T("Brand logos"), 21),
			U.Label(T("Lockwren can show brand logos from Simple Icons, a free collection. It doesn't include them or download them itself: get the file with your browser, then choose it here."), 15, U.Subtle),
			U.Label(T("Logos belong to their owners, who have no connection with Lockwren."), 14, U.Subtle),
			U.Button(T("Download in browser"), Ui.Kind.Plain, () => Run(() => { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(BrandLogos.DownloadUri.ToString()))); return Task.CompletedTask; }), "ext"),
			U.Button(T("Choose the ZIP file"), Ui.Kind.Primary, () => Run(async () =>
			{
				CloseSheet();
				if(await PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
				int n = 0;
				await WaitingAsync(async () =>
				{
					try
					{
						using Stream s = ContentResolver!.OpenInputStream(uri) ?? throw new IOException(T("The file can't be read."));
						var d = await Task.Run(() => BrandLogos.ReadAsync(s));
						if((n = d.Count) == 0) throw new InvalidDataException();
						BrandLogos.Keep(d);
					}
					catch(InvalidDataException) { throw new InvalidDataException(T("Lockwren found no logos it can use in this file. Choose the ZIP file that “{0}” gets.", T("Download in browser"))); }
				}, T("Reading the logos…"));
				Say(N(n, "{0} logo imported.", "{0} logos imported."));
				fDone();
			}), "download"));
		if(BrandLogos.All.Count > 0) l.AddView(U.Button(T("Remove logos"), Ui.Kind.Text, () => Run(() => { CloseSheet(); BrandLogos.Remove(); fDone(); return Task.CompletedTask; }), "trash", 48), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		ShowSheet(U.Pad(l, 24, 10, 24, 0));
	}

	private void ChangeKey(OpenVault v)
	{
		if(v.Conflict) { ShowConflict(v); return; } // The other version still has the old key
		CompositeKey keyNow = v.Database.MasterKey;
		string? strKeyUri = v.Info.KeyUri, strKeyName = v.Info.KeyName;
		bool bHas = MasterKeyChange.HasPassword(keyNow);
		Ui.Input old = U.PasswordBox(T("Master password now")), p1 = U.PasswordBox(T("New master password")), p2 = U.PasswordBox(T("Enter it again"));
		if(!bHas) old.View.Visibility = ViewStates.Gone;
		TextView strength = U.Label("", 14, U.Subtle), error = U.Label("", 15, U.Warn), key = null!, noKey = null!;
		error.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
		p1.Box.TextChanged += (_, _) => strength.Text = p1.Text.Length > 0 ? PasswordStrength.Describe(PasswordStrength.EstimateBits(p1.Text)) : "";
		void DrawKey() { key.Text = strKeyName != null ? T("Key file: {0}", strKeyName) : T("Use a key file as well"); noKey.Visibility = strKeyUri != null ? ViewStates.Visible : ViewStates.Gone; }
		key = U.Button("", Ui.Kind.Text, () => Run(async () =>
		{
			if(await PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
			strKeyName = PhoneFile.Keep(this, uri).Name; strKeyUri = uri.ToString();
			DrawKey();
		}), null, 48);
		noKey = U.Button(T("Without the key file"), Ui.Kind.Text, () => { strKeyUri = strKeyName = null; DrawKey(); }, null, 44);
		DrawKey();
		bool bBusy = false;
		async Task ChangeAsync()
		{
			error.Text = "";
			if(bHas && !await MasterKeyChange.CheckCurrentPasswordAsync(keyNow, old.Text)) { error.Text = old.Text.Length == 0 ? T("Enter your current master password.") : T("The current master password is wrong."); return; }
			if(p1.Text.Length == 0 && strKeyUri == null) { error.Text = T("Enter a new master password, or use a key file."); return; }
			if(p1.Text != p2.Text) { error.Text = T("The two new passwords don't match."); return; }
			var f = new VaultInfo { KeyUri = strKeyUri };
			string strNew = p1.Text;
			CompositeKey keyNew = await Task.Run(() => Session.MakeKey(strNew, f));
			if(keyNew.EqualsValue(keyNow)) { error.Text = T("That's the master key you have now. Choose a new password or key file."); return; }
			if(!Session.IsOpen(v)) return; // Locked meanwhile
			CloseSheet();
			await v.BackUpAsync();
			if(!Session.IsOpen(v)) return;
			await WaitingAsync(() => v.ChangeKeyAsync(keyNew), T("Saving…"));
			v.Info.KeyUri = strKeyUri; v.Info.KeyName = strKeyName;
			Session.Files.Save();
			QuickUnlock.Forget(Session.Files.CopyOf(v.Info));
			if(QuickUnlock.IsOn(Session.Settings)) QuickUnlock.Remember(Session.Files.CopyOf(v.Info), keyNew);
			// The first database may keep this one's password, to open it with
			if(strNew.Length > 0 && Session.Vault is OpenVault home && Session.Targets().FirstOrDefault(t => t.File == v.Info) is OpensWith.Target target) await KeepAsync(home, v.Info, target, strNew, false);
			if(v.SaveError == null) await AskAsync(T("The master password is changed"), T("Use the new one on your other devices too. Copies and backups made before still open with the old one, also those Lockwren keeps on this phone (Your files › Backups)."), T("OK"));
			else AfterSave(v);
		}
		TextView change = U.Button(T("Change"), Ui.Kind.Primary, async () =>
		{
			if(bBusy) return;
			bBusy = true;
			try { await ChangeAsync(); }
			catch(Exception ex) { if(m_sheet != null && error.IsAttachedToWindow) error.Text = ex.Message; else await AskAsync(T("That didn't work"), ex.Message, T("OK")); }
			bBusy = false;
		});
		ShowSheet(U.Pad(U.Column(14, U.Heading(T("Change the master password"), 21), U.Label(T("Nobody can get your passwords back without the master password, not even Lockwren. Choose one you’ll remember."), 15, U.Subtle),
			old.View, U.Column(6, p1.View, strength), p2.View, U.Column(0, key, noKey), error, change), 24, 10, 24, 0));
	}
}
