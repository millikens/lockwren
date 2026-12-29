using Android.App;
using Android.Content;
using Android.Content.PM;
using UiMode = Android.Content.Res.UiMode;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.Autofill;
using Android.Widget;
using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;
using static Android.Views.ViewGroup.LayoutParams;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

[Activity(Name = "org.lockwren.app.MainActivity", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask, WindowSoftInputMode = SoftInput.AdjustResize,
	ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard | ConfigChanges.UiMode)]
// The phone's camera app opens one-time codes it scans with this
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "otpauth")]
public sealed partial class MainActivity : SecureActivity
{
	private enum Show { All, Group, Expiring, Weak, Reused, Bin }

	// Either one screen (m_whole), or the list and an entry's details: beside
	// each other where there's room, as on a tablet, or else one at a time
	private FrameLayout m_root = null!, m_left = null!, m_right = null!;
	private LinearLayout m_two = null!;
	private View m_line = null!;
	private View? m_whole, m_bottom;
	private int m_nBottom;
	private bool m_bDarkTop, m_bDetail;
	/// <summary>The colored part at the top of a screen, which reaches under
	/// the status bar, and its own padding there.</summary>
	private (View? View, int Pad) m_topWhole, m_topDetail, m_topList;
	private Action? m_fBack, m_fListBack;
	private Action? m_fAgain; // Makes the whole screen again, in other colors
	private Android.Graphics.Insets m_bars = Android.Graphics.Insets.None!;
	private int m_nIme;
	private UiMode m_night;

	private Show m_show;
	private PwGroup? m_group;
	private string m_strSearch = "";
	private PwEntry? m_entry; // Its details are on the screen
	private Func<bool>? m_fChanged; // While editing: whether leaving loses anything
	private bool Editing => m_fChanged != null;
	private string? m_strOtp; // A code to add, from another app
	private readonly Handler m_timer = new(Looper.MainLooper!);

	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		m_night = Resources!.Configuration!.UiMode & UiMode.NightMask;
		m_root = new FrameLayout(this); m_left = new FrameLayout(this); m_right = new FrameLayout(this); m_line = new View(this);
		m_two = new LinearLayout(this) { Orientation = Orientation.Horizontal };
		foreach(View v in new[] { m_left, m_line, m_right }) m_two.AddView(v);
		m_root.AddView(m_two, new FrameLayout.LayoutParams(MatchParent, MatchParent));
		m_root.SetOnApplyWindowInsetsListener(new Sheet.Insets((bars, ime) => { m_bars = bars; m_nIme = ime; Inset(); }));
		SetContentView(m_root);
		Window!.SetDecorFitsSystemWindows(false);
		Session.Changed += OnSessionChanged;
		Session.Listed += OnListed;
		if(savedInstanceState == null) TakeCode(Intent);
		ShowStart();
		if(File.Exists(App.CrashFile)) { m_root.Post(() => Run(ShowCrashAsync)); return; }
		if(Session.Vault == null && Session.Files.Current is VaultInfo f && Session.CanUseFingerprint(f)) m_root.Post(() => Run(async () => { if(await UnlockAsync(f)) await AfterFirstUnlockAsync(f); }));
	}

	private async Task ShowCrashAsync()
	{
		string str = File.ReadAllText(App.CrashFile);
		File.Delete(App.CrashFile);
		if(await AskAsync(T("Lockwren stopped last time"), str.Length > 1500 ? str[..1500] + "…" : str, T("Copy the details"), T("Close")) == 0) Copy(str, T("Details"));
	}

	protected override void OnDestroy() { Session.Changed -= OnSessionChanged; Session.Listed -= OnListed; m_snack.RemoveCallbacksAndMessages(null); m_timer.RemoveCallbacksAndMessages(null); base.OnDestroy(); }

	private PwEntry? m_last; // The last one opened or copied from since Lockwren came to the front
	private string? m_strNoticeError;

	/// <summary>Maybe off to another app, to sign in there. OnStop would be
	/// surer of that, but can come many seconds late.</summary>
	protected override void OnPause()
	{
		base.OnPause();
		if(IsChangingConfigurations || IsFinishing || (m_entry ?? m_last) is not PwEntry pe) return;
		try { Droid.CopyNotice.Show(this, pe); }
		catch(Exception ex) { m_strNoticeError = ex.Message; } // Said on coming back
	}

	protected override void OnResume()
	{
		base.OnResume();
		Droid.CopyNotice.Hide(this);
		m_last = m_entry;
		if(m_strNoticeError is string str) { m_strNoticeError = null; Say(T("The copy buttons couldn’t be shown: {0}", str)); }
		if(m_bNoticeAsked) { m_bNoticeAsked = false; if(Session.Vault != null) { ShowSettings(); if(Droid.CopyNotice.IsOn(this)) ShowNoticeExample(); } }
		foreach(OpenVault v in Session.Vaults) if(v.Info.Unsaved && !v.Conflict) Run(async () => { await v.SendAsync(); if(Session.IsOpen(v)) AfterSave(v); });
	}

	/// <summary>Another database is open beside the first, or was closed.</summary>
	private void OnListed() => RunOnUiThread(() =>
	{
		if(IsDestroyed || Session.Vault == null || m_whole != null) return;
		if(m_entry is PwEntry pe && Session.VaultOf(pe) == null) { ShowMain(); return; } // It was in that one
		if(m_strSearch.Length > 0 && m_fFill != null) m_fFill(true); else RefreshList(); // A search goes on
	});

	private void OnSessionChanged() => RunOnUiThread(() => { if(IsDestroyed) return; if(Session.Vault == null) { CloseSheet(); HideUndo(); } ShowStart(); });

	private void ShowStart()
	{
		m_group = null; m_show = Show.All; m_strSearch = ""; m_nPosition = 0; m_list = null; m_picked = null; m_fChanged = null; m_last = null;
		if(Session.Vault != null) { ShowMain(); if(m_strOtp != null) m_root.Post(AddCode); }
		else if(Session.Files.Current != null) ShowUnlock();
		else ShowFiles();
	}

	// ---- What's on the screen -------------------------------------------------

	private bool IsWide => Resources!.Configuration!.ScreenWidthDp >= 600;

	private static void Put(FrameLayout f, View? v)
	{
		f.RemoveAllViews();
		if(v != null) f.AddView(v, new FrameLayout.LayoutParams(MatchParent, MatchParent));
	}

	/// <summary>Puts one screen up instead of the list and details. Its bottom
	/// part, if named, reaches under the navigation bar.</summary>
	private void SetWhole(View v, Action? fBack, Action fAgain, View? bottom = null, bool bDarkTop = false, View? top = null)
	{
		HideUndo();
		CloseDetail();
		Put(m_left, null); m_list = null; m_topList = default;
		if(m_whole != null) m_root.RemoveView(m_whole);
		m_whole = v; m_bottom = bottom; m_nBottom = bottom?.PaddingBottom ?? 0; m_bDarkTop = bDarkTop; m_topWhole = (top, top?.PaddingTop ?? 0);
		m_fBack = fBack; m_fListBack = null; m_fAgain = fAgain;
		m_root.AddView(v, new FrameLayout.LayoutParams(MatchParent, MatchParent));
		LayOut();
	}

	/// <summary>Shows an entry. Its top part, if named, is dark and reaches under the status bar.</summary>
	private void SetDetail(View v, Action fBack, View? top = null)
	{
		m_timer.RemoveCallbacksAndMessages(null);
		RemoveWhole();
		m_bDetail = true; m_fBack = fBack; m_topDetail = (top, top?.PaddingTop ?? 0);
		Put(m_right, v);
		LayOut();
	}

	private void CloseDetail()
	{
		m_timer.RemoveCallbacksAndMessages(null);
		m_entry = null; m_fChanged = null; m_bDetail = false; m_fBack = null; m_topDetail = default;
		Put(m_right, null);
	}

	private void RemoveWhole()
	{
		if(m_whole != null) m_root.RemoveView(m_whole);
		m_whole = m_bottom = null; m_fAgain = null; m_bDarkTop = false; m_topWhole = default;
	}

	private void LayOut()
	{
		bool bWide = IsWide;
		m_root.SetBackgroundColor(U.Back);
		m_line.SetBackgroundColor(U.Line);
		m_two.Visibility = m_whole == null ? ViewStates.Visible : ViewStates.Gone;
		m_left.Visibility = bWide || !m_bDetail ? ViewStates.Visible : ViewStates.Gone;
		m_right.Visibility = bWide || m_bDetail ? ViewStates.Visible : ViewStates.Gone;
		m_line.Visibility = bWide ? ViewStates.Visible : ViewStates.Gone;
		int cx = Math.Min(U.Dp(400), U.Dp(Resources!.Configuration!.ScreenWidthDp * .42));
		m_left.LayoutParameters = bWide ? new LinearLayout.LayoutParams(cx, MatchParent) : new LinearLayout.LayoutParams(0, MatchParent, 1);
		m_line.LayoutParameters = new LinearLayout.LayoutParams(Math.Max(1, U.Dp(1)), MatchParent);
		m_right.LayoutParameters = new LinearLayout.LayoutParams(0, MatchParent, 1);
		if(bWide && !m_bDetail && m_whole == null)
		{
			TextView t = U.Pad(U.Label(T("Choose an entry to see it here."), 16, U.Subtle), 24, 24, 24, 24);
			t.Gravity = GravityFlags.Center;
			Put(m_right, t);
		}
		int nLight = (int)WindowInsetsControllerAppearance.LightStatusBars, nNav = (int)WindowInsetsControllerAppearance.LightNavigationBars;
		Window!.InsetsController?.SetSystemBarsAppearance((U.Dark || m_bDarkTop || IsTopColored ? 0 : nLight) | (U.Dark ? 0 : nNav), nLight | nNav);
		(GetSystemService(InputMethodService) as Android.Views.InputMethods.InputMethodManager)?.HideSoftInputFromWindow(m_root.WindowToken, 0);
		Inset();
		m_root.RequestApplyInsets();
	}

	// Where the list and an entry are beside each other the status bar is over
	// both, so nothing goes under it
	private bool IsTopColored => m_whole != null ? m_topWhole.View != null : !IsWide && (m_bDetail ? m_topDetail : m_topList).View != null;

	/// <summary>Keeps everything clear of the phone's bars and the keyboard.</summary>
	private void Inset()
	{
		int nBottom = m_nIme > 0 ? m_nIme : m_bars.Bottom;
		if(m_whole != null)
		{
			m_whole.SetPadding(m_bars.Left, m_topWhole.View != null ? 0 : m_bars.Top, m_bars.Right, m_nIme > 0 ? m_nIme : m_bottom == null ? m_bars.Bottom : 0);
			m_bottom?.SetPadding(m_bottom.PaddingLeft, m_bottom.PaddingTop, m_bottom.PaddingRight, m_nBottom + (m_nIme > 0 ? 0 : m_bars.Bottom));
		}
		int Under((View? View, int Pad) top, bool bUnder)
		{
			top.View?.SetPadding(top.View.PaddingLeft, top.Pad + (bUnder ? m_bars.Top : 0), top.View.PaddingRight, top.View.PaddingBottom);
			return top.View != null && bUnder ? 0 : m_bars.Top;
		}
		Under(m_topWhole, true);
		// The list is at the right in a language written from there
		bool bWide = IsWide, bMirrored = Resources!.Configuration!.LayoutDirection == Android.Views.LayoutDirection.Rtl;
		m_left.SetPadding(bWide && bMirrored ? 0 : m_bars.Left, Under(m_topList, !bWide), bWide && !bMirrored ? 0 : m_bars.Right, nBottom);
		m_right.SetPadding(bWide && !bMirrored ? 0 : m_bars.Left, Under(m_topDetail, !bWide), bWide && bMirrored ? 0 : m_bars.Right, nBottom);
	}

	public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
	{
		base.OnConfigurationChanged(newConfig);
		// The phone's own controls, such as switches, have the colors they were made with
		UiMode night = newConfig.UiMode & UiMode.NightMask;
		bool bNight = night != m_night;
		m_night = night;
		if(!Editing && (bNight || new Ui(this).Dark != U.Dark)) { Repaint(); return; } // What's being typed stays, in the old colors
		if(m_whole == null) RefreshList();
		LayOut();
	}

	/// <summary>Shows the same again after the colors, the language or the pictures changed.</summary>
	private void Repaint()
	{
		U = new Ui(this);
		if(m_whole != null) { m_fAgain?.Invoke(); return; }
		PwEntry? pe = m_entry;
		ShowMain();
		if(pe != null) ShowEntry(pe);
	}

	private void Fresh() { if(new Ui(this).Dark != U.Dark) { U = new Ui(this); if(m_whole == null) RefreshList(); } }

	/// <summary>Goes somewhere else, but asks first if that loses an edit.</summary>
	private void Leave(Action go)
	{
		if(m_fChanged?.Invoke() != true) { go(); return; }
		Run(async () => { if(await AskAsync(T("Leave without saving?"), T("What you changed here is lost."), T("Leave"), T("Keep editing")) == 0) { m_fChanged = null; go(); } });
	}

#pragma warning disable CS0672, CS0809
	public override void OnBackPressed() { if((m_fBack ?? (m_bDetail ? null : m_fListBack)) is Action f) f(); else MoveTaskToBack(true); }

	private ScrollView Scroll(View v)
	{
		var s = new ScrollView(this) { FillViewport = true };
		s.AddView(v, new FrameLayout.LayoutParams(MatchParent, WrapContent));
		return s;
	}

	// ---- Picking files -------------------------------------------------------

	private TaskCompletionSource<Android.Net.Uri?>? m_pick;

	internal Task<Android.Net.Uri?> PickAsync(string strAction, string? strName = null, string strType = "*/*")
	{
		m_pick?.TrySetResult(null);
		m_pick = new();
		var i = new Intent(strAction);
		i.AddCategory(Intent.CategoryOpenable);
		i.SetType(strName != null ? "application/octet-stream" : strType); // Few apps know what a .kdbx file is
		if(strName != null) i.PutExtra(Intent.ExtraTitle, strName);
		i.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
		StartActivityForResult(i, 1);
		return m_pick.Task;
	}

	protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
	{
		base.OnActivityResult(requestCode, resultCode, data);
		if(requestCode == 1) m_pick?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
	}

	private void ShowFiles()
	{
		Fresh();
		View Choice(string strIcon, string strTitle, string strText, Action f)
		{
			var i = new ImageView(this) { Background = U.Round(U.Disc, 24), LayoutParameters = new LinearLayout.LayoutParams(U.Dp(48), U.Dp(48)) };
			i.SetImageDrawable(U.Icon(strIcon, 26, U.IconColor));
			i.SetScaleType(ImageView.ScaleType.Center);
			var r = new ImageView(this);
			r.SetImageDrawable(U.Icon("right", 22, U.Subtle));
			LinearLayout l = U.Pad(U.Row(16, i, Ui.Wide(U.Column(2, U.Label(strTitle, 17, null, true), U.Label(strText, 14, U.Subtle))), r), 16, 18, 16, 18);
			l.Background = U.Round(U.Back, 16, U.Line);
			l.Clickable = l.Focusable = true;
			Ui.AsButton(l);
			l.Click += (_, _) => f();
			return l;
		}
		var shield = new ImageView(this);
		shield.SetImageDrawable(U.Icon("shield-lock", 26, U.InfoText));
		LinearLayout note = U.Pad(U.Row(14, shield, Ui.Wide(U.Column(4, U.Label(T("Lockwren never goes online"), 16, U.InfoText, true),
			U.Label(T("Your cloud app moves the file. Lockwren only opens and saves it, and it’s encrypted the whole time."), 15, U.InfoText)))), 18, 18, 18, 18);
		note.SetGravity(GravityFlags.Top);
		note.Background = U.Round(U.Info, 16);
		LinearLayout body = U.Pad(U.Column(12,
			U.Heading(T("Where are your passwords?"), 28),
			U.Label(T("Open the KeePass file you already use, or start a new one."), 16, U.Subtle),
			Choice("cloud", T("In a cloud folder"), T("Google Drive, OneDrive, Dropbox or another app on this phone"), OpenFile),
			Choice("device-mobile", T("On this phone"), T("Downloads, Documents or an SD card"), OpenFile),
			Choice("plus", T("Make a new one"), T("For your first KeePass file"), NewFile), note), 24, 8, 24, 24);
		bool bBack = Session.Files.Current != null;
		LinearLayout all = U.Column(0, U.Pad(U.Row(0, bBack ? U.IconButton("back", T("Back"), ShowStart) : new Space(this)), 8, 8, 8, 0), Ui.Tall(Scroll(body)));
		SetWhole(all, bBack ? ShowStart : null, ShowFiles);
	}

	private void OpenFile() => Run(async () =>
	{
		if(await PickAsync(Intent.ActionOpenDocument) is Android.Net.Uri uri) await OpenAsync(Info(uri));
	});

	/// <summary>Opens a database: beside those that are open, if any are.</summary>
	private async Task OpenAsync(VaultInfo f)
	{
		bool bBeside = Session.Vault != null;
		if(Session.VaultFor(f) != null) { Say(T("{0} is open already.", f.Name)); return; }
		if(!await UnlockAsync(f, bBeside: bBeside)) return;
		if(bBeside)
		{
			if(m_whole != null) ShowStart();
			Say(T("{0} is open. Search and Needs attention now cover every open database.", Session.VaultFor(f)?.Name ?? f.Name));
		}
		await AfterFirstUnlockAsync(f);
	}

	private VaultInfo Info(Android.Net.Uri uri)
	{
		(string strName, string strPlace) = PhoneFile.Keep(this, uri);
		VaultInfo f = Session.Files.Files.FirstOrDefault(x => x.Uri == uri.ToString()) ?? new VaultInfo { Uri = uri.ToString()! };
		f.Name = strName; f.Place = strPlace;
		return f;
	}

	private void NewFile()
	{
		Ui.Input name = U.TextBox(T("Name"), T("Passwords")), p1 = U.PasswordBox(T("Master password")), p2 = U.PasswordBox(T("Enter it again"));
		TextView error = U.Label("", 15, U.Warn);
		TextView strength = U.Label("", 14, U.Subtle);
		p1.Box.TextChanged += (_, _) => strength.Text = p1.Text.Length > 0 ? PasswordStrength.Describe(PasswordStrength.EstimateBits(p1.Text)) : "";
		ShowSheet(U.Pad(U.Column(14, U.Heading(T("Make a new one"), 21), U.Label(T("Nobody can get your passwords back without the master password, not even Lockwren. Choose one you’ll remember."), 15, U.Subtle),
			name.View, U.Column(6, p1.View, strength), p2.View, error, U.Button(T("Choose where to keep it"), Ui.Kind.Primary, () =>
			{
				string strPassword = p1.Text;
				if(strPassword.Length == 0) { error.Text = T("Enter a master password."); return; }
				if(strPassword != p2.Text) { error.Text = T("The two passwords aren’t the same."); return; }
				string strName = (name.Text.Trim() is { Length: > 0 } s ? s : T("Passwords")) + ".kdbx";
				Run(async () =>
				{
					if(await PickAsync(Intent.ActionCreateDocument, strName) is not Android.Net.Uri uri) return;
					VaultInfo f = Info(uri);
					await WaitingAsync(() => Session.CreateAsync(f, strPassword), T("Making your file…"));
					if(m_whole != null) ShowStart(); // Beside another one
					if(Session.VaultFor(f) is OpenVault vNew) AfterSave(vNew);
					await AfterFirstUnlockAsync(f);
				});
			})), 24, 10, 24, 0));
	}

	/// <summary>Offers the two things that make it pleasant on a phone.</summary>
	private async Task AfterFirstUnlockAsync(VaultInfo f)
	{
		if(m_strOtp != null || m_sheet != null) return; // Something else is being asked; next time will do
		if(QuickUnlock.IsAvailable && !Session.Settings.QuickUnlock && Session.Vault != null)
		{
			if(await AskAsync(T("Unlock with your fingerprint next time?"), T("Lockwren still asks for the master password every two weeks, so you don’t forget it."), T("Turn on"), T("Not now")) == 0) TurnOnFingerprint();
			return;
		}
		if(Session.VaultFor(f) is OpenVault vNew) await OfferStrengthenAsync(vNew);
	}

	/// <summary>Offers to raise key settings that make guessing the master
	/// password too cheap, as the desktop app does.</summary>
	private async Task OfferStrengthenAsync(OpenVault v)
	{
		if(!Session.Settings.WarnWeakKeySettings || !v.IsKeyWeak || v.Conflict) return;
		int n = await AskAsync(T("Strengthen this database?"),
			T("Its settings make it easier than it should be to guess the master password if someone gets hold of the file. Lockwren can switch it to the current recommended settings. Your master password stays the same; other apps that open this file need to support KDBX 4 (KeePass 2.35 or later)."),
			T("Strengthen"), T("Not now"), T("Don't ask again"));
		if(n == 2) { Session.Settings.WarnWeakKeySettings = false; Session.Settings.Save(); }
		if(n != 0 || !Session.IsOpen(v)) return;
		await v.BackUpAsync();
		if(!Session.IsOpen(v)) return;
		v.Strengthen();
		await WaitingAsync(v.SaveAsync, T("Saving…"));
		if(v.SaveError != null || v.Conflict) AfterSave(v); else Say(T("Key settings strengthened."));
	}

	private void TurnOnFingerprint()
	{
		Fingerprint.Instance.SetUp(0);
		foreach(OpenVault v in Session.Vaults) QuickUnlock.Remember(Session.Files.CopyOf(v.Info), v.Database.MasterKey);
		Session.Settings.QuickUnlock = true;
		Session.Settings.Save();
		Say(T("Fingerprint unlock is on"));
	}

	// ---- Unlock ----------------------------------------------------------------

	private void ShowUnlock()
	{
		Fresh();
		VaultInfo f = Session.Files.Current!;
		var bird = new ImageView(this) { ContentDescription = T("Lockwren logo"), LayoutParameters = new LinearLayout.LayoutParams(U.Dp(96), U.Dp(96)) };
		bird.SetImageResource(Resource.Drawable.ic_bird);
		var sp = new SpannableString("Lockwren");
		sp.SetSpan(new Android.Text.Style.ForegroundColorSpan(Color.ParseColor("#A9D1F7")), 4, 8, SpanTypes.ExclusiveExclusive);
		TextView name = U.Label("", 38, Color.White, true);
		name.TextFormatted = sp;
		LinearLayout top = U.Pad(U.Column(10, bird, name, U.Label(T("Your passwords, encrypted and kept only where you choose."), 17, Color.White)), 32, 24, 32, 24);
		top.SetGravity(GravityFlags.CenterVertical);

		var fi = new ImageView(this); fi.SetImageDrawable(U.Icon("file-text", 26, U.IconColor));
		var ch = new ImageView(this); ch.SetImageDrawable(U.Icon("chev", 22, U.Subtle));
		LinearLayout card = U.Pad(U.Row(14, fi, Ui.Wide(U.Column(0, U.Label(f.Name, 16, null, true), U.Label(f.Place, 14, U.Subtle))), ch), 16, 14, 16, 14);
		card.Background = U.Round(U.Panel, 14);
		card.Clickable = card.Focusable = true;
		Ui.AsButton(card);
		card.Click += (_, _) => PickDatabase();

		LinearLayout panel = U.Column(14, U.Heading(T("Welcome back"), 24), card);
		void Unlock(bool bFinger) => Run(async () => { if(await UnlockAsync(f, bFinger)) await AfterFirstUnlockAsync(f); });
		bool bCan = Session.CanUseFingerprint(f);
		LinearLayout.LayoutParams Lp() => new(MatchParent, WrapContent);
		if(bCan) panel.AddView(U.Button(T("Unlock with fingerprint"), Ui.Kind.Primary, () => Unlock(true), "finger", 60), Lp());
		panel.AddView(U.Button(T("Use master password"), bCan ? Ui.Kind.Plain : Ui.Kind.Primary, () => Unlock(false), "key"), Lp());
		if(bCan && QuickUnlock.DaysLeft(Session.Files.CopyOf(f)) is int n)
		{
			TextView t = U.Label(N(n, "Next master password check: in {0} day", "Next master password check: in {0} days"), 14, U.Subtle);
			t.Gravity = GravityFlags.Center;
			panel.AddView(t, Lp());
		}
		if(f.Unsaved) panel.AddView(U.Label(T("Some changes are only on this phone so far. They’re saved to your file after you unlock."), 14, U.Warn), Lp());
		U.Pad(panel, 24, 24, 24, 24);
		var d = new Android.Graphics.Drawables.GradientDrawable();
		float r = U.Dp(24);
		d.SetColor(U.Back); d.SetCornerRadii([r, r, r, r, 0, 0, 0, 0]);
		panel.Background = d;

		top.LayoutParameters = new LinearLayout.LayoutParams(MatchParent, WrapContent, 1);
		LinearLayout all = U.Column(0, Ui.Tall(Scroll(U.Column(0, top, panel))));
		all.Background = new Android.Graphics.Drawables.GradientDrawable(Android.Graphics.Drawables.GradientDrawable.Orientation.TlBr, [Color.ParseColor("#0F6CBD").ToArgb(), Color.ParseColor("#0A3D6E").ToArgb()]);
		SetWhole(all, null, ShowUnlock, panel, true);
	}

	/// <summary>The files known here: which are open, and what can be done with each.</summary>
	private void PickDatabase()
	{
		LinearLayout l = U.Column(4, U.Pad(U.Heading(T("Your files"), 21), 12, 0, 12, 8));
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		bool bLocked = Session.Vault == null;
		foreach(VaultInfo f in Session.Files.Files.ToList())
		{
			bool bOpen = Session.VaultFor(f) != null, bOn = bLocked ? f == Session.Files.Current : bOpen;
			Add(U.Row(0, Ui.Wide(U.Item("file-text", f.Name, () =>
			{
				CloseSheet();
				if(bLocked) { Session.Files.MakeCurrent(f); ShowStart(); }
				else if(!bOpen) Leave(() => { if(Editing) ShowMain(); Run(() => OpenAsync(f)); });
			}, bLocked ? null : bOpen ? T("Open now") : T("Locked"), bOn: bOn, strNote: f.Place)), U.IconButton("dots", T("More for {0}", f.Name), () => FileMenu(f), U.Subtle)));
		}
		Add(U.Item("plus", T("Open another file"), () => { CloseSheet(); Leave(ShowFiles); }));
		if(!bLocked) Add(U.Pad(U.Label(T("Another file opens beside this one. All of them lock together."), 14, U.Subtle), 12, 6, 12, 0));
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}

	/// <summary>What can be done with a file, open or not.</summary>
	private void FileMenu(VaultInfo f)
	{
		LinearLayout l = U.Column(2, U.Pad(U.Column(2, U.Heading(f.Name, 21), U.Label(f.Place, 14, U.Subtle)), 12, 0, 12, 8));
		void Add(string strIcon, string str, Action a, string? strNote = null) => l.AddView(U.Item(strIcon, str, () => { CloseSheet(); a(); }, strNote: strNote), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		OpenVault? home = Session.Vault, v = Session.VaultFor(f);
		if(v != null)
		{
			Add("plus", T("New group"), () => NameGroup(v, null, v.Database.RootGroup));
			if(v.CanSort(v.Database.RootGroup)) Add("sort", T("Sort groups A–Z"), () => SortGroups(v, v.Database.RootGroup));
			Add("download", T("Import or export"), () => TransferMenu(v));
		}
		if(home != null && Session.Targets().FirstOrDefault(t => t.File == f) is OpensWith.Target target)
			Add("x", T("Stop opening with {0}", home.Name), () => Leave(() =>
			{
				if(Editing) ShowMain();
				home.Delete(target.Entry);
				SaveThen(home, ShowMain);
				SayUndo(home, T("{0} won't open with {1} any more.", f.Name, home.Name));
			}), home.IsDeletePermanent(target.Entry) ? null : T("Its saved master password goes to the recycle bin."));
		if(home != null && f != home.Info && (v != null || home.Info.Beside.Contains(f.Id)))
			Add("lock", v != null ? T("Close {0}", v.Name) : T("Don’t show it beside {0}", home.Name), () => Leave(() => { if(Editing) ShowMain(); Session.Close(f, true); }));
		Add("history", T("Backups"), () => ShowBackups(f));
		Add("trash", T("Remove {0} from this list", f.Name), () => Run(async () =>
		{
			string strText = f.Unsaved ? T("It has changes that were never saved to your file. They would be lost.") : T("The file itself stays where it is.");
			if(Backups.Of(Session.Files, f).Count > 0) strText += " " + T("Its backups on this phone are deleted.");
			if(await AskAsync(T("Remove {0} from this list?", f.Name), strText, T("Remove"), T("Cancel")) != 0) return;
			Leave(() =>
			{
				if(Editing) ShowMain();
				if(Session.Vault?.Info == f) Session.Lock(); else Session.Close(f, true);
				QuickUnlock.Forget(Session.Files.CopyOf(f));
				Session.Files.Forget(f);
				if(Session.Vault == null) ShowStart();
			});
		}));
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}

	// ---- The list ----------------------------------------------------------------

	private IEnumerable<PwEntry> Selected(List<PwEntry> all) => m_show switch
	{
		Show.Group => all.Where(pe => OpenVault.IsIn(pe, m_group)),
		Show.Expiring => all.Where(OpenVault.IsExpiring),
		Show.Weak => all.Where(OpenVault.IsWeak),
		Show.Reused => OpenVault.Reused(all) is var s ? all.Where(s.Contains) : [],
		_ => all
	};

	private int m_nPosition;
	private ListView? m_list;
	private Entries? m_entries;
	private Action<bool>? m_fFill; // Fills the list again; true: from the databases, too
	private int m_xChips;
	private HashSet<PwEntry>? m_picked; // Chosen in the list, to do something with together
	private (Show Show, PwGroup? Group) m_chipsFor; // What was chosen when the row was last put in view

	/// <summary>Shows the list, and no entry beside it.</summary>
	private void ShowMain()
	{
		if(Session.Vault == null) { ShowStart(); return; }
		CloseDetail();
		Fresh();
		RemoveWhole();
		RefreshList();
		LayOut();
	}

	private void ShowAll(Show s, PwGroup? pg = null) { m_picked = null; m_show = s; m_group = pg; m_strSearch = ""; m_list = null; m_nPosition = 0; ShowMain(); }

	private static string TitleOf(PwGroup pg) => pg.ParentGroup == null && Session.Vaults.Count > 1 && Session.VaultOf(pg) is OpenVault v ? v.Name : pg.Name.Length > 0 ? pg.Name : T("(no name)");

	private void RefreshList()
	{
		List<OpenVault> vaults = Session.Vaults;
		if(vaults.Count == 0) return;
		if(m_list != null) m_nPosition = m_list.FirstVisiblePosition;
		// It may have been deleted, here or by a merge, or its database closed
		if(m_show == Show.Group && (m_group == null || Session.VaultOf(m_group) is not OpenVault vGroup || (m_group != vGroup.Database.RootGroup && vGroup.Groups().All(g => g.Group != m_group)))) { m_show = Show.All; m_group = null; }
		string strTitle = m_show switch { Show.Group => TitleOf(m_group!), Show.Bin => T("Recycle Bin"), Show.Expiring => T("Expiring soon"), Show.Weak => T("Weak passwords"), Show.Reused => T("Reused passwords"), _ => T("All entries") };

		// ---- The colored top: where this is, and the groups to go to
		TextView title = U.Heading(strTitle, 27);
		title.SetTextColor(Color.White);
		title.SetCompoundDrawablesRelative(null, null, U.Icon("chev", 24, Color.White), null);
		title.CompoundDrawablePadding = U.Dp(6);
		title.SetMaxLines(1); title.Ellipsize = TextUtils.TruncateAt.End;
		title.SetMinHeight(U.Dp(48)); title.Gravity = GravityFlags.CenterVertical;
		title.LayoutParameters = new LinearLayout.LayoutParams(WrapContent, WrapContent);
		U.Tap(title, Color.Transparent, 12, ShowGroups);
		title.ContentDescription = T("{0}. Choose a group.", strTitle);
		TextView sub = U.Label("", 15, Color.White);
		LinearLayout head = U.Pad(U.Column(0, U.Pad(U.Row(0, Ui.Wide(U.Column(0, title, sub)), U.IconButton("lock", vaults.Count > 1 ? T("Lock all") : T("Lock"), () => Leave(Session.Lock), Color.White), U.IconButton("dots", T("More"), ShowMore, Color.White)), 24, 6, 8, 0)), 0, 0, 0, 10);
		head.Background = Ui.Hero(U.Head, IsWide ? 0 : U.Dp(32));
		if(Chips(vaults) is View chips) head.AddView(chips, new LinearLayout.LayoutParams(MatchParent, WrapContent) { TopMargin = U.Dp(4) });

		var list = new ListView(this) { Divider = null, FastScrollEnabled = true };
		list.SetClipToPadding(false);
		list.SetPadding(0, U.Dp(8), 0, U.Dp(8));
		Action drawPicked = () => { };
		Entries adapter = null!;
		void Open(PwEntry pe)
		{
			if(m_picked == null) { Leave(() => { if(!IsWide) m_nPosition = list.FirstVisiblePosition; ShowEntry(pe); }); return; }
			if(!m_picked.Remove(pe)) m_picked.Add(pe);
			adapter.NotifyDataSetChanged();
			drawPicked();
		}
		adapter = new Entries(this, U, Open, CopyPassword) { Current = IsWide ? m_entry : null, Picked = m_picked, Held = pe => { if(m_picked != null) Open(pe); else Pick(pe); } };
		TextView none = U.Pad(U.Label("", 16, U.Subtle), 24, 40, 24, 24);
		none.Gravity = GravityFlags.CenterHorizontal;
		List<PwEntry> all = new(), selected = new();
		void Read()
		{
			all = m_show == Show.Bin ? Session.Recycled() : Session.Entries();
			if(Session.Files.SortByDate) all = all.OrderByDescending(pe => pe.LastModificationTime).ToList();
			selected = Selected(all).ToList();
			m_picked?.IntersectWith(all);
		}
		void Fill(bool bRead)
		{
			if(bRead) Read();
			string str = m_strSearch.Trim();
			adapter.Shown = str.Length > 0 ? all.Where(pe => OpenVault.Matches(pe, str)).ToList() : selected; // Searches everything, but for the bin
			adapter.NotifyDataSetChanged();
			sub.Text = (Session.Vaults is [OpenVault one] && one.Database.Name.Length > 0 ? one.Name + " · " : "") + N(adapter.Shown.Count, "{0} item", "{0} items");
			drawPicked(); // One that was chosen may be gone
			none.Visibility = adapter.Shown.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
			none.Text = str.Length > 0 ? T("Nothing found for “{0}”.", str) : m_show == Show.Bin ? T("The recycle bin is empty.") : T("Nothing here yet.");
		}
		list.Adapter = adapter;
		Fill(true);
		list.SetSelection(m_nPosition);
		m_list = list; m_entries = adapter; m_fFill = Fill;

		var search = new EditText(this) { Hint = T("Search"), Background = null, Text = m_strSearch, ContentDescription = T("Search all entries"), ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants };
		search.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
		search.ImeOptions = (Android.Views.InputMethods.ImeAction)((int)Android.Views.InputMethods.ImeAction.Search | (int)Android.Views.InputMethods.ImeFlags.NoPersonalizedLearning);
		search.SetTextSize(Android.Util.ComplexUnitType.Sp, 16); search.SetTextColor(U.Text); search.SetHintTextColor(U.Subtle);
		search.SetCompoundDrawablesRelative(U.Icon("search", 22, U.Subtle), null, null, null);
		search.CompoundDrawablePadding = U.Dp(12);
		U.Pad(search, 18, 0, 18, 0);
		search.Background = U.Round(U.Panel, 29);
		search.LayoutParameters = new LinearLayout.LayoutParams(0, U.Dp(58), 1);
		search.TextChanged += (_, _) => { Session.Used(); m_strSearch = search.Text ?? ""; m_fListBack = m_show != Show.All || m_strSearch.Length > 0 ? () => ShowAll(Show.All) : null; Fill(false); };
		ImageView add = U.IconButton("plus", T("New entry"), () => Leave(() => ShowEdit(null)), U.OnBrand);
		U.Recolor(add, U.Brand, 20);
		add.LayoutParameters = new LinearLayout.LayoutParams(U.Dp(58), U.Dp(58));
		LinearLayout bottom = U.Pad(U.Row(12, search, add), 16, 8, 16, 14);
		bottom.SetBackgroundColor(U.Back);

		if(m_picked != null)
		{
			(head, drawPicked) = PickHead(() => { m_picked.UnionWith(adapter.Shown); adapter.NotifyDataSetChanged(); drawPicked(); });
			drawPicked();
			bottom = PickActions();
		}
		LinearLayout all2 = U.Column(0, head);
		if(vaults.Select(Banner).FirstOrDefault(w => w != null) is View banner) all2.AddView(banner, new LinearLayout.LayoutParams(MatchParent, WrapContent) { LeftMargin = U.Dp(16), RightMargin = U.Dp(16), TopMargin = U.Dp(12) });
		List<OpenVault> full = m_show == Show.Bin && m_picked == null ? vaults.Where(v => OpenVault.Bin(v.Database) is PwGroup pg && (pg.Entries.UCount > 0 || pg.Groups.UCount > 0)).ToList() : new();
		if(full.Count > 0)
			all2.AddView(U.Pad(U.Row(0, U.Button(T("Empty the recycle bin"), Ui.Kind.Text, () => Run(async () =>
			{
				string strText = T("Everything in it is deleted for good. That can’t be undone.");
				if(full.Count > 1) strText += "\n\n" + T("This empties the recycle bins of {0}.", List(full.Select(v => v.Name).ToList()));
				if(await AskAsync(T("Empty the recycle bin?"), strText, T("Delete for good"), T("Cancel")) != 0) return;
				foreach(OpenVault v in full)
				{
					if(Session.IsOpen(v)) await v.BackUpAsync();
					if(Session.IsOpen(v)) { v.EmptyBin(); SaveThen(v, ShowMain); }
				}
			}), "trash", 44)), 8, 8, 8, 0));
		all2.AddView(none);
		all2.AddView(Ui.Tall(list));
		all2.AddView(bottom);
		m_fListBack = m_picked != null ? EndPick : m_show != Show.All || m_strSearch.Length > 0 ? () => ShowAll(Show.All) : null;
		Put(m_left, all2);
		m_topList = (head, head.PaddingTop);
		Inset();
	}

	// ---- Several entries at once ---------------------------------------------

	/// <summary>Starts choosing entries in the list, maybe with one already.</summary>
	private void Pick(PwEntry? pe) => Leave(() =>
	{
		m_picked = new HashSet<PwEntry>();
		if(pe != null) m_picked.Add(pe);
		HideUndo();
		ShowMain(); // Without an entry beside it, which could be one of them
	});

	private void EndPick() { m_picked = null; RefreshList(); LayOut(); }

	private (LinearLayout Head, Action Draw) PickHead(Action fAll)
	{
		TextView title = U.Heading("", 22);
		title.SetTextColor(Color.White);
		title.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
		TextView all = U.Pad(U.Label(T("Select all"), 16, Color.White, true), 16, 0, 16, 0);
		all.Gravity = GravityFlags.Center;
		all.SetMinHeight(U.Dp(48));
		U.Tap(all, Color.Transparent, 24, fAll);
		LinearLayout head = U.Pad(U.Row(4, U.IconButton("x", T("Stop selecting"), EndPick, Color.White), Ui.Wide(title), all), 8, 8, 8, 14);
		head.Background = Ui.Hero(U.Head, IsWide ? 0 : U.Dp(32));
		return (head, () => title.Text = N(m_picked?.Count ?? 0, "{0} selected", "{0} selected"));
	}

	private LinearLayout PickActions()
	{
		// Does it in each database, and offers to take it all back
		void Do(List<PwEntry> l, string strDone, Action<OpenVault, List<PwEntry>> f, bool bUndo = true)
		{
			l = l.Where(pe => Session.VaultOf(pe) != null).ToList(); // Those that were asked about, whatever is chosen now
			m_picked = null;
			var done = new List<OpenVault>();
			foreach(var g in l.GroupBy(pe => Session.VaultOf(pe)!).ToList()) { f(g.Key, g.ToList()); done.Add(g.Key); }
			foreach(OpenVault v in done) SaveThen(v, ShowMain);
			if(done.Count == 0) ShowMain(); else if(bUndo) SayUndo(done, strDone); else Say(strDone);
		}
		void With(Action<List<PwEntry>> f)
		{
			if(m_picked is not { Count: > 0 }) { Say(T("Tap the entries you want first.")); return; }
			f(m_picked.ToList());
		}
		void Delete() => With(l => Run(async () =>
		{
			int nGone = l.Count(pe => Session.VaultOf(pe)?.IsDeletePermanent(pe) == true);
			string strText = nGone == 0 ? T("They go to the recycle bin.") : nGone == l.Count ? T("That can’t be undone.") : N(nGone, "{0} of them has no recycle bin to go to, and can’t be brought back.", "{0} of them have no recycle bin to go to, and can’t be brought back.");
			if(await AskAsync(N(l.Count, "Delete {0} entry?", "Delete {0} entries?"), strText, nGone == l.Count ? T("Delete for good") : T("Delete"), T("Cancel")) != 0 || m_picked == null) return;
			if(nGone > 0) foreach(OpenVault v in l.Select(pe => Session.VaultOf(pe)).OfType<OpenVault>().Distinct().ToList()) if(Session.IsOpen(v)) await v.BackUpAsync();
			Do(l, nGone == 0 ? N(l.Count, "Moved {0} entry to the recycle bin.", "Moved {0} entries to the recycle bin.") : N(l.Count, "Deleted {0} entry.", "Deleted {0} entries."), (v, x) => v.Delete(x), nGone == 0);
		}));
		void Move() => With(l =>
		{
			List<OpenVault> vaults = l.Select(pe => Session.VaultOf(pe)).OfType<OpenVault>().Distinct().ToList();
			if(vaults.Count != 1) { Run(() => AskAsync(T("They’re in different databases"), T("Select entries from one database at a time to move them."), T("OK"))); return; }
			PickGroup(vaults, null, pg => Do(l, N(l.Count, "Moved {0} entry to {1}.", "Moved {0} entries to {1}.", TitleOf(pg)), (v, x) => v.Move(x, pg)), null, T("Move to another group"));
		});
		void Restore() => With(l => Do(l, N(l.Count, "Restored {0} entry.", "Restored {0} entries."), (v, x) => v.Restore(x)));
		LinearLayout bottom = U.Pad(U.Row(12, m_show == Show.Bin ? Ui.Wide(U.Button(T("Delete for good"), Ui.Kind.Plain, Delete, "trash")) : Ui.Wide(U.Button(T("Delete"), Ui.Kind.Plain, Delete, "trash")),
			m_show == Show.Bin ? Ui.Wide(U.Button(T("Restore"), Ui.Kind.Primary, Restore, "undo")) : Ui.Wide(U.Button(T("Move"), Ui.Kind.Primary, Move, "folder"))), 16, 10, 16, 14);
		bottom.SetBackgroundColor(U.Back);
		return bottom;
	}

	/// <summary>The top groups as a row to tap, or the databases if several
	/// are open. Null if there's nothing to choose from.</summary>
	private View? Chips(List<OpenVault> vaults)
	{
		var l = new List<(string Name, PwGroup? Group)> { (T("All"), null) };
		if(vaults.Count > 1) l.AddRange(vaults.Select(v => (v.Name, (PwGroup?)v.Database.RootGroup)));
		else l.AddRange(vaults[0].Groups().Where(g => g.Depth == 0).Select(g => (TitleOf(g.Group), (PwGroup?)g.Group)));
		List<PwEntry> entries = Session.Entries();
		bool IsOn(PwGroup pg) => m_show == Show.Group && m_group != null && (m_group == pg || m_group.IsContainedIn(pg));
		// Empty groups are only in the full list, but for the one that's shown
		if(vaults.Count == 1) l.RemoveAll(x => x.Group is PwGroup pg && !IsOn(pg) && !entries.Any(pe => OpenVault.IsIn(pe, pg)));
		if(l.Count == 1) return null;
		LinearLayout row = U.Pad(U.Row(8), 24, 0, 24, 0);
		View? chosen = null;
		foreach((string strName, PwGroup? pg) in l)
		{
			// Also on while a group further down is shown
			bool bOn = pg == null ? m_show == Show.All : IsOn(pg);
			int n = pg == null ? entries.Count : entries.Count(pe => OpenVault.IsIn(pe, pg));
			TextView name = U.Label(strName, 14, bOn ? U.Head : Color.White, bOn), count = U.Label(n.ToString(), 13, bOn ? U.Head : Color.White);
			name.SetSingleLine(true); name.SetMaxWidth(U.Dp(150)); name.Ellipsize = TextUtils.TruncateAt.End;
			LinearLayout chip = U.Row(7, name, count);
			chip.ContentDescription = strName + ", " + N(n, "{0} item", "{0} items");
			chip.Selected = bOn;
			U.Slim(chip, bOn ? Color.White : Color.Transparent, bOn ? Color.White : Color.Argb(115, 255, 255, 255), 34, () => Leave(() => ShowAll(pg == null ? Show.All : Show.Group, pg)));
			U.Pad(chip, 14, 0, 14, 0);
			row.AddView(chip, new LinearLayout.LayoutParams(WrapContent, U.Dp(48)));
			if(bOn) chosen = chip;
		}
		// Fades at an end that has more to scroll to
		var s = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false, HorizontalFadingEdgeEnabled = true, OverScrollMode = OverScrollMode.Never };
		s.SetFadingEdgeLength(U.Dp(32));
		s.AddView(row);
		// With more groups than fit, a button that stays put lists them all
		ImageView all = U.IconButton("list", T("Show all groups"), ShowGroups, Color.White);
		all.Visibility = l.Count > 4 ? ViewStates.Visible : ViewStates.Gone;
		LinearLayout both = U.Pad(U.Row(0, Ui.Wide(s), all), 0, 0, 8, 0);
		int x = m_xChips;
		bool bMoved = m_chipsFor != (m_show, m_group);
		both.Post(() =>
		{
			if(both.Width == 0) return; // Behind an entry; it's made again on the way back
			m_chipsFor = (m_show, m_group);
			all.Visibility = row.Width > both.Width ? ViewStates.Visible : ViewStates.Gone;
			both.Post(() =>
			{
				if(x > 0) s.ScrollTo(x, 0);
				// Only after another one was chosen: it isn't to jump while the user looks through them
				int nEdge = U.Dp(32);
				if(bMoved && chosen != null && (chosen.Left - nEdge < s.ScrollX || chosen.Right + nEdge > s.ScrollX + s.Width)) s.ScrollTo(chosen.Left - (s.Width - chosen.Width) / 2, 0);
				m_xChips = s.ScrollX;
				s.ScrollChange += (_, a) => m_xChips = a.ScrollX;
			});
		});
		return both;
	}

	/// <summary>What the user should know about their file, or null.</summary>
	private View? Banner(OpenVault v)
	{
		string? str = v.Conflict ? T("This file was changed somewhere else. Tap to choose what to do.") :
			v.SaveError != null ? T("Your changes are safe on this phone, but not in your file yet: {0} Tap to try again.", v.SaveError) :
			v.FromCopy ? T("Your file couldn’t be reached, so this is the copy from last time.") : null;
		if(str == null) return null;
		if(Session.Vaults.Count > 1) str = v.Name + ": " + str;
		TextView t = U.Pad(U.Label(str, 15, U.InfoText), 16, 12, 16, 12);
		t.Background = U.Round(U.Info, 12);
		t.Clickable = t.Focusable = true;
		Ui.AsButton(t);
		t.Click += (_, _) => { if(v.Conflict) Leave(() => { if(Editing) ShowMain(); ShowConflict(v); }); else if(v.SaveError != null) Run(async () => { await v.SendAsync(); if(Session.IsOpen(v)) AfterSave(v); }); };
		return t;
	}

	private void ShowGroups()
	{
		List<OpenVault> vaults = Session.Vaults;
		if(vaults.Count == 0) return;
		bool bSeveral = vaults.Count > 1;
		List<PwEntry> all = Session.Entries();
		LinearLayout l = U.Column(0);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		void Go(Show s, PwGroup? pg) { CloseSheet(); Leave(() => ShowAll(s, pg)); }
		TextView H(string str) { TextView t = U.Pad(U.Label(str, 14, U.Subtle, true), 12, 14, 12, 4); t.AccessibilityHeading = true; return t; }
		Add(U.Item("app-window", T("All entries"), () => Go(Show.All, null), all.Count.ToString(), bOn: m_show == Show.All));
		foreach(OpenVault v in vaults)
		{
			PwGroup pgRoot = v.Database.RootGroup;
			View name = bSeveral ? U.Item("database", v.Name, () => Go(Show.Group, pgRoot), all.Count(pe => OpenVault.IsIn(pe, pgRoot)).ToString(), bOn: m_show == Show.Group && m_group == pgRoot) : H(TitleOf(pgRoot));
			Add(U.Rule());
			Add(U.Row(0, Ui.Wide(name), U.IconButton("dots", T("More for {0}", v.Name), () => FileMenu(v.Info), U.Subtle)));
			foreach((PwGroup pg, int nDepth) in v.Groups())
				Add(U.Row(0, Ui.Wide(U.Item("folder", TitleOf(pg), () => Go(Show.Group, pg), all.Count(pe => OpenVault.IsIn(pe, pg)).ToString(), bOn: m_show == Show.Group && m_group == pg, dIndent: Math.Min(nDepth + (bSeveral ? 1 : 0), 6) * 18)),
					U.IconButton("dots", T("More for {0}", TitleOf(pg)), () => GroupMenu(v, pg), U.Subtle)));
		}
		List<VaultInfo> waiting = Session.Waiting();
		if(waiting.Count > 0)
		{
			Add(U.Rule());
			foreach(VaultInfo f in waiting)
			{
				bool bFailed = Session.Problems.ContainsKey(f), bNow = Session.IsOpening(f);
				Add(U.Row(0, Ui.Wide(U.Item("lock", f.Name, () => { CloseSheet(); if(!bNow) Leave(() => { if(Editing) ShowMain(); Run(() => OpenWaitingAsync(f)); }); },
					bNow ? T("Opening…") : bFailed ? T("Didn't open") : T("Locked"), bFailed ? U.Warn : null, strNote: f.Place)), U.IconButton("dots", T("More for {0}", f.Name), () => FileMenu(f), U.Subtle)));
			}
		}
		int nExp = all.Count(OpenVault.IsExpiring), nWeak = all.Count(OpenVault.IsWeak), nReused = OpenVault.Reused(all).Count;
		if(nExp + nWeak + nReused > 0) { Add(U.Rule()); Add(H(T("Needs attention"))); }
		if(nExp > 0) Add(U.Item("clock", T("Expiring soon"), () => Go(Show.Expiring, null), nExp.ToString(), U.Warn, m_show == Show.Expiring));
		if(nWeak > 0) Add(U.Item("shield-lock", T("Weak passwords"), () => Go(Show.Weak, null), nWeak.ToString(), U.Warn, m_show == Show.Weak));
		if(nReused > 0) Add(U.Item("copy", T("Reused passwords"), () => Go(Show.Reused, null), nReused.ToString(), U.Warn, m_show == Show.Reused));
		Add(U.Rule());
		PwGroup pgIn = m_show == Show.Group && m_group != null ? m_group : vaults[0].Database.RootGroup;
		Add(U.Item("plus", T("New group"), () => { if(Session.VaultOf(pgIn) is OpenVault v) NameGroup(v, null, pgIn); }));
		int nBin = Session.Recycled().Count;
		if(nBin > 0 || m_show == Show.Bin) Add(U.Item("trash", T("Recycle Bin"), () => Go(Show.Bin, null), nBin.ToString(), bOn: m_show == Show.Bin));
		ShowSheet(U.Pad(l, 12, 0, 12, 0));
	}

	/// <summary>Opens one that's locked beside the first: with the password
	/// kept there, if that works, or else by asking.</summary>
	private async Task OpenWaitingAsync(VaultInfo f)
	{
		if(Session.Vault is not OpenVault home) return;
		if(Session.Targets().FirstOrDefault(t => t.File == f) is OpensWith.Target target && !Session.Problems.ContainsKey(f))
		{
			try { await WaitingAsync(() => Session.OpenTargetAsync(target)); return; }
			catch(Exception ex) { if(Session.Vault != home) return; Session.Problems[f] = Session.ProblemText(ex, home); }
		}
		await OpenAsync(f);
	}

	/// <summary>Names a new group in pgParent, or gives pg another name.</summary>
	private void NameGroup(OpenVault v, PwGroup? pg, PwGroup pgParent)
	{
		Ui.Input name = U.TextBox(T("Name"), pg?.Name ?? "", InputTypes.ClassText | InputTypes.TextFlagCapSentences);
		string strWhere = pg == null && (pgParent != v.Database.RootGroup || Session.Vaults.Count > 1) ? T("Inside {0}", TitleOf(pgParent)) : "";
		LinearLayout l = U.Column(14, U.Heading(pg == null ? T("New group") : T("Rename group"), 21), name.View, U.Button(T("Save"), Ui.Kind.Primary, () =>
		{
			string str = name.Text.Trim();
			if(str.Length == 0) return;
			CloseSheet();
			if(pg != null) { v.Rename(pg, str); SaveThen(v, RefreshList); return; }
			PwGroup pgNew = v.AddGroup(pgParent, str);
			SaveThen(v, Editing ? RefreshList : () => ShowAll(Show.Group, pgNew));
		}));
		if(strWhere.Length > 0) l.AddView(U.Label(strWhere, 14, U.Subtle), 1);
		ShowSheet(U.Pad(l, 24, 10, 24, 0));
		U.ShowKeyboard(name.Box);
	}

	private void GroupMenu(OpenVault v, PwGroup pg)
	{
		int n = (int)pg.GetEntriesCount(true);
		void Order(int nBy) { if(v.MoveBy(pg, nBy)) { CloseSheet(); SaveThen(v, RefreshList); SayUndo(v, nBy < 0 ? T("Moved group “{0}” up.", TitleOf(pg)) : T("Moved group “{0}” down.", TitleOf(pg))); } }
		var order = new List<View>();
		if(v.CanMoveBy(pg, -1)) order.Add(U.Item("up", T("Move up"), () => Order(-1)));
		if(v.CanMoveBy(pg, 1)) order.Add(U.Item("down", T("Move down"), () => Order(1)));
		if(v.CanSort(pg)) order.Add(U.Item("sort", T("Sort subgroups A–Z"), () => { CloseSheet(); SortGroups(v, pg); }));
		ShowSheet(U.Pad(U.Column(2, [ U.Pad(U.Column(2, U.Heading(TitleOf(pg), 21), U.Label(N(n, "{0} item", "{0} items"), 14, U.Subtle)), 12, 0, 12, 8),
			U.Item("pencil", T("Rename"), () => NameGroup(v, pg, pg)),
			U.Item("plus", T("New group inside"), () => NameGroup(v, null, pg)),
			U.Item("folder", T("Move to another group"), () => PickGroup([v], pg.ParentGroup, pgTo =>
			{
				if(!v.Move(pg, pgTo)) { Say(T("It can’t go there: the groups would be too deep.")); return; }
				SaveThen(v, RefreshList);
				SayUndo(v, T("Moved group “{0}” into {1}.", TitleOf(pg), TitleOf(pgTo)));
			}, pgTo => v.CanMove(pg, pgTo))),
			.. order,
			U.Item("trash", T("Delete"), () => Run(async () =>
			{
				CloseSheet();
				if(Editing) { Say(T("Save or cancel what you’re editing first.")); return; } // It could be in this group
				bool bGone = v.IsDeletePermanent(pg);
				string strText = bGone ? T("This file has no recycle bin, so it can’t be brought back.") : T("It goes to the recycle bin with all that’s in it.");
				if(await AskAsync(T("Delete {0}?", TitleOf(pg)), strText, T("Delete"), T("Cancel")) != 0 || !Session.IsOpen(v)) return;
				v.Delete(pg);
				SaveThen(v, ShowMain);
				SayUndo(v, bGone ? T("Deleted “{0}”.", TitleOf(pg)) : T("Moved group “{0}” to the recycle bin.", TitleOf(pg)));
			}))]), 12, 0, 12, 0));
	}

	private void SortGroups(OpenVault v, PwGroup pg)
	{
		v.Sort(pg);
		SaveThen(v, RefreshList);
		SayUndo(v, T("Sorted the groups in {0}.", TitleOf(pg)));
	}

	private void ShowMore()
	{
		if(Session.Vault is not OpenVault v) return;
		LinearLayout l = U.Column(2);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		bool bDate = Session.Files.SortByDate;
		Add(U.Item("sort", T("Sort the list"), () => { CloseSheet(); Session.Files.SortByDate = !bDate; Session.Files.Save(); m_list = null; m_nPosition = 0; RefreshList(); }, bDate ? T("Last changed first") : T("By name")));
		if(m_picked == null) Add(U.Item("check", T("Select entries"), () => { CloseSheet(); Pick(null); }, strNote: T("Or hold one down in the list")));
		bool bFill = CanFill;
		Add(U.Item("app-window", T("Fill in passwords in other apps"), () => { CloseSheet(); TurnOnAutofill(bFill); }, bFill ? T("On") : T("Off"), strNote: T("Lockwren suggests logins above the keyboard")));
		Add(U.Item("file-text", T("Your files"), PickDatabase, strNote: Session.Vaults.Count > 1 ? List(Session.Vaults.Select(x => x.Name).ToList()) : v.Info.Name + " · " + v.Info.Place));
		Add(U.Item("download", T("Import or export"), () => PickVault(T("Import or export"), TransferMenu)));
		Add(U.Item("trash", T("Recycle Bin"), () => { CloseSheet(); Leave(() => ShowAll(Show.Bin)); }, Session.Recycled().Count.ToString()));
		Add(U.Item("sliders", T("Settings"), () => { CloseSheet(); Leave(ShowSettings); }));
		ShowSheet(U.Pad(l, 12, 0, 12, 0));
	}

	private bool CanFill => ((AutofillManager?)GetSystemService(Java.Lang.Class.FromType(typeof(AutofillManager))))?.HasEnabledAutofillServices == true;

	private void TurnOnAutofill(bool bOn) => Run(async () =>
	{
		if(await AskAsync(T("Fill in passwords in other apps"), bOn ? T("Lockwren is this phone’s autofill service. To turn it off, choose another one in the phone’s settings.") :
			T("Choose Lockwren in the next screen. In Chrome you also need Settings › Autofill services › Autofill using another service, and then restart Chrome."), T("Open the phone’s settings"), T("Cancel")) != 0) return;
		StartActivity(bOn ? new Intent(Android.Provider.Settings.ActionSettings) : new Intent(Android.Provider.Settings.ActionRequestSetAutofillService, Android.Net.Uri.Parse("package:" + PackageName)));
	});

	// ---- Saving ---------------------------------------------------------------------

	private void SaveThen(OpenVault v, Action f)
	{
		f();
		Run(async () => { try { await v.SaveAsync(); } finally { if(Session.IsOpen(v)) AfterSave(v); } });
	}

	// ---- Undo -------------------------------------------------------------------------

	private readonly Handler m_snack = new(Looper.MainLooper!);
	private View? m_undo;

	private void HideUndo()
	{
		m_snack.RemoveCallbacksAndMessages(null);
		if(m_undo != null) m_root.RemoveView(m_undo);
		m_undo = null;
	}

	/// <summary>Says what was done, with a button that takes it back.</summary>
	private void SayUndo(OpenVault v, string str) => SayUndo([v], str);

	private void SayUndo(IReadOnlyList<OpenVault> vaults, string str)
	{
		HideUndo();
		var takeBack = new List<(OpenVault Vault, Func<bool> Do)>();
		foreach(OpenVault v in vaults) if(v.TakeUndo() is Func<bool> u) takeBack.Add((v, u));
		if(takeBack.Count == 0) { Say(str); return; }
		// The other way round from the screen, so it's seen on either
		Color back = Color.ParseColor(U.Dark ? "#F0F0F0" : "#2B2B2B"), text = U.Dark ? Color.Black : Color.White, link = Color.ParseColor(U.Dark ? "#0C5A9E" : "#8CCBFF");
		TextView undo = U.Label(T("Undo"), 16, link, true);
		undo.Gravity = GravityFlags.Center;
		undo.SetMinHeight(U.Dp(48));
		U.Tap(U.Pad(undo, 16, 0, 16, 0), Color.Transparent, 12, () => Leave(() =>
		{
			HideUndo();
			PwEntry? pe = m_entry;
			List<OpenVault> done = takeBack.Where(x => Session.IsOpen(x.Vault) && x.Do()).Select(x => x.Vault).ToList();
			if(done.Count == 0) { if(Session.Vault != null) Say(T("That can’t be undone any more.")); return; }
			foreach(OpenVault v in done) SaveThen(v, () => { ShowMain(); if(pe != null && Session.VaultOf(pe) != null && pe.ParentGroup.Entries.IndexOf(pe) >= 0) ShowEntry(pe); });
			Say(T("Undone."));
		}));
		LinearLayout l = U.Pad(U.Row(4, Ui.Wide(U.Label(str, 15, text)), undo), 18, 6, 6, 6);
		l.Background = U.Round(back, 16);
		l.Elevation = U.Dp(6);
		l.Clickable = true; // Not through to what's behind it
		l.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
		m_root.AddView(l, new FrameLayout.LayoutParams(MatchParent, WrapContent, GravityFlags.Bottom)
			{ LeftMargin = m_bars.Left + U.Dp(12), RightMargin = m_bars.Right + U.Dp(12), BottomMargin = Math.Max(m_bars.Bottom, m_nIme) + U.Dp(92) });
		m_undo = l;
		int ms = 8000;
		if(GetSystemService(AccessibilityService) is Android.Views.Accessibility.AccessibilityManager am) ms = am.GetRecommendedTimeoutMillis(ms, Android.Views.Accessibility.ContentMode.Text | Android.Views.Accessibility.ContentMode.Controls);
		m_snack.PostDelayed(HideUndo, ms);
	}

	private void AfterSave(OpenVault v)
	{
		// The list says how it went, but is left alone while it's being searched
		if(m_whole == null && m_strSearch.Length == 0) RefreshList();
		// Not while an entry is being edited: a merge could change it underneath
		if(v.Conflict && !Editing) ShowConflict(v);
		else if(v.SaveError != null) Say(T("Saved on this phone, but not in your file yet: {0}", v.SaveError));
	}

	private void ShowConflict(OpenVault v)
	{
		var check = new ImageView(this);
		check.SetImageDrawable(U.Icon("check", 22, U.Good));
		async Task Do(Func<Task> f) { CloseSheet(); try { await WaitingAsync(f, T("Saving…")); } finally { if(Session.IsOpen(v) && !Editing && m_whole == null) ShowMain(); } if(v.SaveError != null) AfterSave(v); else Say(T("Saved")); }
		TextView what = U.Label(T("Looking at what changed…"), 15);
		Compare(v, what);
		ShowSheet(U.Pad(U.Column(10, U.Heading(T("This file was changed somewhere else"), 22), U.Label((Session.Vaults.Count > 1 ? v.Name + "\n" : "") + T("Merging keeps the changes from both."), 16, U.Subtle), what,
			U.Row(10, check, Ui.Wide(U.Label(T("Your changes are safe on this phone until you choose."), 15, U.Good))),
			U.Button(T("Merge"), Ui.Kind.Primary, () => Run(() => Do(v.MergeAsync))),
			U.Button(T("Overwrite the other changes"), Ui.Kind.Plain, () => Run(async () =>
			{
				CloseSheet();
				if(await AskAsync(T("Overwrite the other changes?"), T("This phone’s version takes their place. This phone keeps the other one as a backup, under Your files."), T("Overwrite"), T("Cancel")) == 0) await Do(v.OverwriteAsync);
			})),
			U.Button(T("Not now"), Ui.Kind.Text, CloseSheet, null, 48)), 24, 10, 24, 0));
	}

	private async void Compare(OpenVault v, TextView t)
	{
		try
		{
			var (here, there) = await v.CompareAsync();
			if(IsDestroyed) return;
			static string Some(List<string> l) => List(l.Take(6)) + (l.Count > 6 ? ", " + N(l.Count - 6, "and {0} more", "and {0} more") : "");
			var ls = new List<string>();
			if(here.Count > 0) ls.Add(T("On this phone: {0}", Some(here)));
			if(there.Count > 0) ls.Add(T("Somewhere else: {0}", Some(there)));
			t.Text = ls.Count > 0 ? string.Join("\n\n", ls) : T("The entries are the same; only settings or groups differ.");
		}
		catch(Exception ex) { if(!IsDestroyed) t.Text = T("What changed can’t be shown: {0}", ex.Message); }
	}

	private void CopyPassword(PwEntry pe)
	{
		m_last = pe;
		string str = OpenVault.Password(pe);
		if(str.Length == 0) { Say(T("This entry has no password.")); return; }
		ClipboardCleaner.Copy(this, str, true);
		Say(N(ClipboardCleaner.Seconds, "Password copied. It clears itself in {0} second.", "Password copied. It clears itself in {0} seconds."));
	}

	private void Copy(string str, string strWhat, bool bSecret = false) { ClipboardCleaner.Copy(this, str, bSecret); Say(T("{0} copied", strWhat)); }

	/// <param name="fCan">Which groups will do, or null for all.</param>
	private void PickGroup(IReadOnlyList<OpenVault> vaults, PwGroup? pgNow, Action<PwGroup> f, Func<PwGroup, bool>? fCan = null, string? strTitle = null)
	{
		LinearLayout l = U.Column(0, U.Pad(U.Heading(strTitle ?? T("Group"), 21), 12, 0, 12, 8));
		foreach(OpenVault v in vaults)
		{
			void Add(PwGroup pg, int n)
			{
				if(fCan?.Invoke(pg) == false) return;
				l.AddView(U.Item(n == 0 && vaults.Count > 1 ? "database" : "folder", TitleOf(pg), () => { CloseSheet(); f(pg); }, bOn: pg == pgNow, dIndent: Math.Min(n, 6) * 18), new LinearLayout.LayoutParams(MatchParent, WrapContent));
			}
			Add(v.Database.RootGroup, 0);
			foreach((PwGroup pg, int n) in v.Groups()) Add(pg, n + 1);
		}
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}

	/// <summary>Goes on with the open database, or asks which if there are several.</summary>
	private void PickVault(string strTitle, Action<OpenVault> f)
	{
		List<OpenVault> vaults = Session.Vaults;
		if(vaults.Count == 1) { CloseSheet(); f(vaults[0]); return; }
		LinearLayout l = U.Column(0, U.Pad(U.Heading(strTitle, 21), 12, 0, 12, 8));
		foreach(OpenVault v in vaults) l.AddView(U.Item("database", v.Name, () => { CloseSheet(); f(v); }, strNote: v.Info.Place), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}
}
