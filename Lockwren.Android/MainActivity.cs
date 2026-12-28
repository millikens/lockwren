using Android.App;
using Android.Content;
using Android.Content.PM;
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
	private View? m_whole, m_bottom, m_top;
	private int m_nBottom, m_nTop;
	private bool m_bDarkTop, m_bDetail;
	private Action? m_fBack, m_fListBack;
	private Action? m_fAgain; // Makes the whole screen again, in other colors
	private Android.Graphics.Insets m_bars = Android.Graphics.Insets.None!;
	private int m_nIme;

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
		m_root = new FrameLayout(this); m_left = new FrameLayout(this); m_right = new FrameLayout(this); m_line = new View(this);
		m_two = new LinearLayout(this) { Orientation = Orientation.Horizontal };
		foreach(View v in new[] { m_left, m_line, m_right }) m_two.AddView(v);
		m_root.AddView(m_two, new FrameLayout.LayoutParams(MatchParent, MatchParent));
		m_root.SetOnApplyWindowInsetsListener(new Sheet.Insets((bars, ime) => { m_bars = bars; m_nIme = ime; Inset(); }));
		SetContentView(m_root);
		Window!.SetDecorFitsSystemWindows(false);
		Session.Changed += OnSessionChanged;
		if(savedInstanceState == null) TakeCode(Intent);
		ShowStart();
		if(File.Exists(App.CrashFile)) { m_root.Post(() => Run(ShowCrashAsync)); return; }
		if(Session.Vault == null && Session.Files.Current is VaultInfo f && Session.CanUseFingerprint(f)) m_root.Post(() => Run(() => UnlockAsync(f)));
	}

	private async Task ShowCrashAsync()
	{
		string str = File.ReadAllText(App.CrashFile);
		File.Delete(App.CrashFile);
		if(await AskAsync(T("Lockwren stopped last time"), str.Length > 1500 ? str[..1500] + "…" : str, T("Copy the details"), T("Close")) == 0) Copy(str, T("Details"));
	}

	protected override void OnDestroy() { Session.Changed -= OnSessionChanged; m_timer.RemoveCallbacksAndMessages(null); base.OnDestroy(); }

	protected override void OnResume()
	{
		base.OnResume();
		if(Session.Vault is OpenVault v && v.Info.Unsaved && !v.Conflict) Run(async () => { await v.SendAsync(); if(v == Session.Vault) AfterSave(v); });
	}

	private void OnSessionChanged() => RunOnUiThread(() => { if(IsDestroyed) return; if(Session.Vault == null) CloseSheet(); ShowStart(); });

	private void ShowStart()
	{
		m_group = null; m_show = Show.All; m_strSearch = ""; m_nPosition = 0; m_list = null; m_fChanged = null;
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
	private void SetWhole(View v, Action? fBack, Action fAgain, View? bottom = null, bool bDarkTop = false)
	{
		CloseDetail();
		Put(m_left, null); m_list = null;
		if(m_whole != null) m_root.RemoveView(m_whole);
		m_whole = v; m_bottom = bottom; m_nBottom = bottom?.PaddingBottom ?? 0; m_bDarkTop = bDarkTop;
		m_fBack = fBack; m_fListBack = null; m_fAgain = fAgain;
		m_root.AddView(v, new FrameLayout.LayoutParams(MatchParent, MatchParent));
		LayOut();
	}

	/// <summary>Shows an entry. Its top part, if named, is dark and reaches under the status bar.</summary>
	private void SetDetail(View v, Action fBack, View? top = null)
	{
		m_timer.RemoveCallbacksAndMessages(null);
		RemoveWhole();
		m_bDetail = true; m_fBack = fBack; m_top = top; m_nTop = top?.PaddingTop ?? 0;
		Put(m_right, v);
		LayOut();
	}

	private void CloseDetail()
	{
		m_timer.RemoveCallbacksAndMessages(null);
		m_entry = null; m_fChanged = null; m_bDetail = false; m_fBack = null; m_top = null;
		Put(m_right, null);
	}

	private void RemoveWhole()
	{
		if(m_whole != null) m_root.RemoveView(m_whole);
		m_whole = m_bottom = null; m_fAgain = null; m_bDarkTop = false;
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
		Window!.InsetsController?.SetSystemBarsAppearance((U.Dark || m_bDarkTop || IsTopUnder ? 0 : nLight) | (U.Dark ? 0 : nNav), nLight | nNav);
		(GetSystemService(InputMethodService) as Android.Views.InputMethods.InputMethodManager)?.HideSoftInputFromWindow(m_root.WindowToken, 0);
		Inset();
		m_root.RequestApplyInsets();
	}

	// Beside the list, the status bar is over both, so nothing goes under it
	private bool IsTopUnder => m_top != null && !IsWide;

	/// <summary>Keeps everything clear of the phone's bars and the keyboard.</summary>
	private void Inset()
	{
		int nBottom = m_nIme > 0 ? m_nIme : m_bars.Bottom;
		if(m_whole != null)
		{
			m_whole.SetPadding(m_bars.Left, m_bars.Top, m_bars.Right, m_nIme > 0 ? m_nIme : m_bottom == null ? m_bars.Bottom : 0);
			m_bottom?.SetPadding(m_bottom.PaddingLeft, m_bottom.PaddingTop, m_bottom.PaddingRight, m_nBottom + (m_nIme > 0 ? 0 : m_bars.Bottom));
		}
		// The list is at the right in a language written from there
		bool bWide = IsWide, bMirrored = Resources!.Configuration!.LayoutDirection == Android.Views.LayoutDirection.Rtl;
		m_left.SetPadding(bWide && bMirrored ? 0 : m_bars.Left, m_bars.Top, bWide && !bMirrored ? 0 : m_bars.Right, nBottom);
		m_top?.SetPadding(m_top.PaddingLeft, m_nTop + (IsTopUnder ? m_bars.Top : 0), m_top.PaddingRight, m_top.PaddingBottom);
		m_right.SetPadding(bWide && !bMirrored ? 0 : m_bars.Left, IsTopUnder ? 0 : m_bars.Top, bWide && bMirrored ? 0 : m_bars.Right, nBottom);
	}

	public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
	{
		base.OnConfigurationChanged(newConfig);
		if(!Editing && new Ui(this).Dark != U.Dark) { Repaint(); return; } // What's being typed stays, in the old colors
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
		if(await PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
		VaultInfo f = Info(uri);
		if(await UnlockAsync(f)) await AfterFirstUnlockAsync(f);
	});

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
					AfterSave(Session.Vault!);
					await AfterFirstUnlockAsync(f);
				});
			})), 24, 10, 24, 0));
	}

	/// <summary>Offers the two things that make it pleasant on a phone.</summary>
	private async Task AfterFirstUnlockAsync(VaultInfo f)
	{
		if(m_strOtp != null || m_sheet != null) return; // Something else is being asked; next time will do
		if(QuickUnlock.IsAvailable && !Session.Settings.QuickUnlock && Session.Vault is OpenVault v)
		{
			if(await AskAsync(T("Unlock with your fingerprint next time?"), T("Lockwren still asks for the master password every two weeks, so you don’t forget it."), T("Turn on"), T("Not now")) == 0) TurnOnFingerprint(v);
		}
	}

	private void TurnOnFingerprint(OpenVault v)
	{
		Fingerprint.Instance.SetUp(0);
		QuickUnlock.Remember(Session.Files.CopyOf(v.Info), v.Database.MasterKey);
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

	private void PickDatabase()
	{
		LinearLayout l = U.Column(4, U.Pad(U.Heading(T("Your files"), 21), 12, 0, 12, 8));
		VaultInfo fNow = Session.Files.Current!;
		foreach(VaultInfo f in Session.Files.Files.ToList())
			l.AddView(U.Item("file-text", f.Name, () => { CloseSheet(); if(f == fNow) return; Session.Lock(); Session.Files.MakeCurrent(f); ShowStart(); }, bOn: f == fNow, strNote: f.Place), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		l.AddView(U.Item("plus", T("Open another file"), () => { CloseSheet(); ShowFiles(); }), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		l.AddView(U.Item("x", T("Remove {0} from this list", fNow.Name), () => Run(async () =>
		{
			CloseSheet();
			string strText = fNow.Unsaved ? T("It has changes that were never saved to your file. They would be lost.") : T("The file itself stays where it is.");
			if(await AskAsync(T("Remove {0} from this list?", fNow.Name), strText, T("Remove"), T("Cancel")) != 0) return;
			Session.Lock();
			QuickUnlock.Forget(Session.Files.CopyOf(fNow));
			Session.Files.Forget(fNow);
			ShowStart();
		})), new LinearLayout.LayoutParams(MatchParent, WrapContent));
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

	private void ShowAll(Show s, PwGroup? pg = null) { m_show = s; m_group = pg; m_strSearch = ""; m_list = null; m_nPosition = 0; ShowMain(); }

	private string TitleOf(PwGroup pg) => pg.Name.Length > 0 ? pg.Name : T("(no name)");

	private void RefreshList()
	{
		if(Session.Vault is not OpenVault v) return;
		if(m_list != null) m_nPosition = m_list.FirstVisiblePosition;
		// It may have been deleted, here or by a merge
		if(m_show == Show.Group && (m_group == null || v.Groups().All(g => g.Group != m_group))) { m_show = Show.All; m_group = null; }
		string strTitle = m_show switch { Show.Group => TitleOf(m_group!), Show.Bin => T("Recycle Bin"), Show.Expiring => T("Expiring soon"), Show.Weak => T("Weak passwords"), Show.Reused => T("Reused passwords"), _ => T("All entries") };
		TextView title = U.Heading(strTitle, 26);
		title.SetCompoundDrawablesRelative(null, null, U.Icon("chev", 24, U.Link), null);
		title.CompoundDrawablePadding = U.Dp(6);
		title.SetMaxLines(1); title.Ellipsize = TextUtils.TruncateAt.End;
		title.SetMinHeight(U.Dp(44)); title.Gravity = GravityFlags.CenterVertical;
		title.Clickable = title.Focusable = true;
		title.ContentDescription = T("{0}. Choose a group.", strTitle);
		title.Click += (_, _) => ShowGroups();
		title.LayoutParameters = new LinearLayout.LayoutParams(WrapContent, WrapContent);
		TextView sub = U.Label("", 14, U.Subtle);
		LinearLayout head = U.Pad(U.Row(0, Ui.Wide(U.Column(0, title, sub)), U.IconButton("lock", T("Lock"), () => Leave(Session.Lock)), U.IconButton("dots", T("More"), ShowMore)), 20, 10, 8, 6);

		var list = new ListView(this) { Divider = null, FastScrollEnabled = true };
		var adapter = new Entries(this, U, pe => Leave(() => { if(!IsWide) m_nPosition = list.FirstVisiblePosition; ShowEntry(pe); }), CopyPassword) { Database = v.Database, Current = IsWide ? m_entry : null };
		TextView none = U.Pad(U.Label("", 16, U.Subtle), 24, 40, 24, 24);
		none.Gravity = GravityFlags.CenterHorizontal;
		List<PwEntry> all = m_show == Show.Bin ? v.Recycled() : v.Entries();
		if(Session.Files.SortByDate) all = all.OrderByDescending(pe => pe.LastModificationTime).ToList();
		List<PwEntry> selected = Selected(all).ToList();
		void Fill()
		{
			string str = m_strSearch.Trim();
			adapter.Shown = str.Length > 0 ? all.Where(pe => OpenVault.Matches(pe, str)).ToList() : selected; // Searches everything, but for the bin
			adapter.NotifyDataSetChanged();
			sub.Text = v.Database.Name + (v.Database.Name.Length > 0 ? " · " : "") + N(adapter.Shown.Count, "{0} item", "{0} items");
			none.Visibility = adapter.Shown.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
			none.Text = str.Length > 0 ? T("Nothing found for “{0}”.", str) : m_show == Show.Bin ? T("The recycle bin is empty.") : T("Nothing here yet.");
		}
		list.Adapter = adapter;
		Fill();
		list.SetSelection(m_nPosition);
		m_list = list; m_entries = adapter;

		var search = new EditText(this) { Hint = T("Search"), Background = null, Text = m_strSearch, ContentDescription = T("Search all entries"), ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants };
		search.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
		search.ImeOptions = (Android.Views.InputMethods.ImeAction)((int)Android.Views.InputMethods.ImeAction.Search | (int)Android.Views.InputMethods.ImeFlags.NoPersonalizedLearning);
		search.SetTextSize(Android.Util.ComplexUnitType.Sp, 16); search.SetTextColor(U.Text); search.SetHintTextColor(U.Subtle);
		search.SetCompoundDrawablesRelative(U.Icon("search", 22, U.Subtle), null, null, null);
		search.CompoundDrawablePadding = U.Dp(12);
		U.Pad(search, 18, 0, 18, 0);
		search.Background = U.Round(U.Panel, 28);
		search.LayoutParameters = new LinearLayout.LayoutParams(0, U.Dp(56), 1);
		search.TextChanged += (_, _) => { Session.Used(); m_strSearch = search.Text ?? ""; m_fListBack = m_show != Show.All || m_strSearch.Length > 0 ? () => ShowAll(Show.All) : null; Fill(); };
		ImageView add = U.IconButton("plus", T("New entry"), () => Leave(() => ShowEdit(null)), U.OnBrand);
		add.Background = U.Round(U.Brand, 18);
		add.LayoutParameters = new LinearLayout.LayoutParams(U.Dp(56), U.Dp(56));
		LinearLayout bottom = U.Pad(U.Row(12, search, add), 16, 12, 16, 12);
		bottom.SetBackgroundColor(U.Back);

		LinearLayout all2 = U.Column(0, head);
		if(Banner(v) is View banner) all2.AddView(banner, new LinearLayout.LayoutParams(MatchParent, WrapContent) { LeftMargin = U.Dp(16), RightMargin = U.Dp(16), BottomMargin = U.Dp(8) });
		if(m_show == Show.Bin && selected.Count > 0)
			all2.AddView(U.Pad(U.Row(0, U.Button(T("Empty the recycle bin"), Ui.Kind.Text, () => Run(async () =>
			{
				if(await AskAsync(T("Empty the recycle bin?"), T("Everything in it is deleted for good. That can’t be undone."), T("Delete for good"), T("Cancel")) != 0 || v != Session.Vault) return;
				v.EmptyBin();
				SaveThen(v, ShowMain);
			}), "trash", 44)), 8, 0, 8, 0));
		all2.AddView(none);
		all2.AddView(Ui.Tall(list));
		all2.AddView(U.Rule());
		all2.AddView(bottom);
		m_fListBack = m_show != Show.All || m_strSearch.Length > 0 ? () => ShowAll(Show.All) : null;
		Put(m_left, all2);
	}

	/// <summary>What the user should know about their file, or null.</summary>
	private View? Banner(OpenVault v)
	{
		string? str = v.Conflict ? T("This file was changed somewhere else. Tap to choose what to do.") :
			v.SaveError != null ? T("Your changes are safe on this phone, but not in your file yet: {0} Tap to try again.", v.SaveError) :
			v.FromCopy ? T("Your file couldn’t be reached, so this is the copy from last time.") : null;
		if(str == null) return null;
		TextView t = U.Pad(U.Label(str, 15, U.InfoText), 16, 12, 16, 12);
		t.Background = U.Round(U.Info, 12);
		t.Clickable = t.Focusable = true;
		Ui.AsButton(t);
		t.Click += (_, _) => { if(v.Conflict) Leave(() => { if(Editing) ShowMain(); ShowConflict(v); }); else if(v.SaveError != null) Run(async () => { await v.SendAsync(); AfterSave(v); }); };
		return t;
	}

	private void ShowGroups()
	{
		if(Session.Vault is not OpenVault v) return;
		List<PwEntry> all = v.Entries();
		LinearLayout l = U.Column(0);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		void Go(Show s, PwGroup? pg) { CloseSheet(); Leave(() => ShowAll(s, pg)); }
		TextView H(string str) { TextView t = U.Pad(U.Label(str, 14, U.Subtle, true), 12, 14, 12, 4); t.AccessibilityHeading = true; return t; }
		Add(U.Item("app-window", T("All entries"), () => Go(Show.All, null), all.Count.ToString(), bOn: m_show == Show.All));
		Add(H(v.Database.RootGroup.Name));
		foreach((PwGroup pg, int nDepth) in v.Groups())
			Add(U.Row(0, Ui.Wide(U.Item("folder", TitleOf(pg), () => Go(Show.Group, pg), all.Count(pe => OpenVault.IsIn(pe, pg)).ToString(), bOn: m_show == Show.Group && m_group == pg, dIndent: Math.Min(nDepth, 6) * 18)),
				U.IconButton("dots", T("More for {0}", TitleOf(pg)), () => GroupMenu(v, pg), U.Subtle)));
		int nExp = all.Count(OpenVault.IsExpiring), nWeak = all.Count(OpenVault.IsWeak), nReused = OpenVault.Reused(all).Count;
		if(nExp + nWeak + nReused > 0) Add(H(T("Needs attention")));
		if(nExp > 0) Add(U.Item("clock", T("Expiring soon"), () => Go(Show.Expiring, null), nExp.ToString(), U.Warn, m_show == Show.Expiring));
		if(nWeak > 0) Add(U.Item("shield-lock", T("Weak passwords"), () => Go(Show.Weak, null), nWeak.ToString(), U.Warn, m_show == Show.Weak));
		if(nReused > 0) Add(U.Item("copy", T("Reused passwords"), () => Go(Show.Reused, null), nReused.ToString(), U.Warn, m_show == Show.Reused));
		Add(U.Rule());
		Add(U.Item("plus", T("New group"), () => NameGroup(v, null, m_show == Show.Group && m_group != null ? m_group : v.Database.RootGroup)));
		if(v.Recycled().Count > 0 || m_show == Show.Bin) Add(U.Item("trash", T("Recycle Bin"), () => Go(Show.Bin, null), v.Recycled().Count.ToString(), bOn: m_show == Show.Bin));
		ShowSheet(U.Pad(l, 12, 0, 12, 0));
	}

	/// <summary>Names a new group in pgParent, or gives pg another name.</summary>
	private void NameGroup(OpenVault v, PwGroup? pg, PwGroup pgParent)
	{
		Ui.Input name = U.TextBox(T("Name"), pg?.Name ?? "", InputTypes.ClassText | InputTypes.TextFlagCapSentences);
		string strWhere = pg == null && pgParent != v.Database.RootGroup ? T("Inside {0}", TitleOf(pgParent)) : "";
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
		ShowSheet(U.Pad(U.Column(2, U.Pad(U.Column(2, U.Heading(TitleOf(pg), 21), U.Label(N(n, "{0} item", "{0} items"), 14, U.Subtle)), 12, 0, 12, 8),
			U.Item("pencil", T("Rename"), () => NameGroup(v, pg, pg)),
			U.Item("plus", T("New group inside"), () => NameGroup(v, null, pg)),
			U.Item("folder", T("Move to another group"), () => PickGroup(v, pg.ParentGroup, pgTo =>
			{
				if(!v.Move(pg, pgTo)) Say(T("It can’t go there: the groups would be too deep.")); else SaveThen(v, RefreshList);
			}, pgTo => v.CanMove(pg, pgTo))),
			U.Item("trash", T("Delete"), () => Run(async () =>
			{
				CloseSheet();
				if(Editing) { Say(T("Save or cancel what you’re editing first.")); return; } // It could be in this group
				string strText = v.IsDeletePermanent(pg) ? T("This file has no recycle bin, so it can’t be brought back.") : T("It goes to the recycle bin with all that’s in it.");
				if(await AskAsync(T("Delete {0}?", TitleOf(pg)), strText, T("Delete"), T("Cancel")) != 0 || v != Session.Vault) return;
				v.Delete(pg);
				SaveThen(v, ShowMain);
			}))), 12, 0, 12, 0));
	}

	private void ShowMore()
	{
		if(Session.Vault is not OpenVault v) return;
		LinearLayout l = U.Column(2);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		bool bDate = Session.Files.SortByDate;
		Add(U.Item("sort", T("Sort the list"), () => { CloseSheet(); Session.Files.SortByDate = !bDate; Session.Files.Save(); m_list = null; m_nPosition = 0; RefreshList(); }, bDate ? T("Last changed first") : T("By name")));
		bool bFill = CanFill;
		Add(U.Item("app-window", T("Fill in passwords in other apps"), () => { CloseSheet(); TurnOnAutofill(bFill); }, bFill ? T("On") : T("Off"), strNote: T("Lockwren suggests logins above the keyboard")));
		Add(U.Item("file-text", T("Your files"), PickDatabase, strNote: v.Info.Name + " · " + v.Info.Place));
		Add(U.Item("trash", T("Recycle Bin"), () => { CloseSheet(); Leave(() => ShowAll(Show.Bin)); }, v.Recycled().Count.ToString()));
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
		Run(async () => { try { await v.SaveAsync(); } finally { if(v == Session.Vault) AfterSave(v); } });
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
		async Task Do(Func<Task> f) { CloseSheet(); try { await WaitingAsync(f, T("Saving…")); } finally { if(v == Session.Vault && !Editing && m_whole == null) ShowMain(); } if(v.SaveError != null) AfterSave(v); else Say(T("Saved")); }
		TextView what = U.Label(T("Looking at what changed…"), 15);
		Compare(v, what);
		ShowSheet(U.Pad(U.Column(10, U.Heading(T("This file was changed somewhere else"), 22), U.Label(T("Merging keeps the changes from both."), 16, U.Subtle), what,
			U.Row(10, check, Ui.Wide(U.Label(T("Your changes are safe on this phone until you choose."), 15, U.Good))),
			U.Button(T("Merge"), Ui.Kind.Primary, () => Run(() => Do(v.MergeAsync))),
			U.Button(T("Overwrite the other changes"), Ui.Kind.Plain, () => Run(async () =>
			{
				CloseSheet();
				if(await AskAsync(T("Overwrite the other changes?"), T("Whatever was changed on the other device is lost."), T("Overwrite"), T("Cancel")) == 0) await Do(v.OverwriteAsync);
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
		string str = Secrets.ReadPassword(pe);
		if(str.Length == 0) { Say(T("This entry has no password.")); return; }
		ClipboardCleaner.Copy(this, str, true);
		Say(N(ClipboardCleaner.Seconds, "Password copied. It clears itself in {0} second.", "Password copied. It clears itself in {0} seconds."));
	}

	private void Copy(string str, string strWhat, bool bSecret = false) { ClipboardCleaner.Copy(this, str, bSecret); Say(T("{0} copied", strWhat)); }

	/// <param name="fCan">Which groups will do, or null for all.</param>
	private void PickGroup(OpenVault v, PwGroup? pgNow, Action<PwGroup> f, Func<PwGroup, bool>? fCan = null)
	{
		LinearLayout l = U.Column(0, U.Pad(U.Heading(T("Group"), 21), 12, 0, 12, 8));
		void Add(PwGroup pg, int n)
		{
			if(fCan?.Invoke(pg) == false) return;
			l.AddView(U.Item("folder", TitleOf(pg), () => { CloseSheet(); f(pg); }, bOn: pg == pgNow, dIndent: Math.Min(n, 6) * 18), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		}
		Add(v.Database.RootGroup, 0);
		foreach((PwGroup pg, int n) in v.Groups()) Add(pg, n + 1);
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}
}
