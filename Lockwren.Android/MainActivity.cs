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
	ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard)]
public sealed class MainActivity : SecureActivity
{
	private enum Show { All, Group, Expiring, Weak, Reused }

	private FrameLayout m_root = null!;
	private Action? m_fBack;
	private Show m_show;
	private PwGroup? m_group;
	private string m_strSearch = "";
	private PwEntry? m_entry; // Its details are on the screen
	private bool m_bEditing;
	private readonly Handler m_timer = new(Looper.MainLooper!);

	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		m_root = new FrameLayout(this);
		SetContentView(m_root);
		Window!.SetDecorFitsSystemWindows(false);
		Session.Changed += OnSessionChanged;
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

	private void OnSessionChanged() => RunOnUiThread(() => { if(IsDestroyed) return; m_timer.RemoveCallbacksAndMessages(null); if(Session.Vault == null) CloseSheet(); ShowStart(); });

	private void ShowStart()
	{
		m_entry = null; m_bEditing = false; m_group = null; m_show = Show.All; m_strSearch = "";
		if(Session.Vault != null) ShowMain();
		else if(Session.Files.Current != null) ShowUnlock();
		else ShowFiles();
	}

	/// <summary>Puts a screen up. Its bottom part, if named, reaches under the
	/// navigation bar; bTop says whether its top one does the same.</summary>
	private void SetScreen(View v, Action? fBack, View? bottom = null, bool bDarkTop = false)
	{
		m_timer.RemoveCallbacksAndMessages(null);
		m_fBack = fBack;
		m_root.RemoveAllViews();
		m_root.AddView(v, new FrameLayout.LayoutParams(MatchParent, MatchParent));
		int nBottom = bottom?.PaddingBottom ?? 0;
		m_root.SetOnApplyWindowInsetsListener(new Sheet.Insets((bars, ime) =>
		{
			v.SetPadding(bars.Left, bars.Top, bars.Right, ime > 0 ? ime : bottom == null ? bars.Bottom : 0);
			bottom?.SetPadding(bottom.PaddingLeft, bottom.PaddingTop, bottom.PaddingRight, nBottom + (ime > 0 ? 0 : bars.Bottom));
		}));
		m_root.RequestApplyInsets();
		int nLight = (int)WindowInsetsControllerAppearance.LightStatusBars;
		int nNav = (int)WindowInsetsControllerAppearance.LightNavigationBars;
		Window!.InsetsController?.SetSystemBarsAppearance((U.Dark || bDarkTop ? 0 : nLight) | (U.Dark ? 0 : nNav), nLight | nNav);
		(GetSystemService(InputMethodService) as Android.Views.InputMethods.InputMethodManager)?.HideSoftInputFromWindow(m_root.WindowToken, 0);
	}

#pragma warning disable CS0672, CS0809
	public override void OnBackPressed() { if(m_fBack != null) m_fBack(); else MoveTaskToBack(true); }

	private ScrollView Scroll(View v)
	{
		var s = new ScrollView(this) { FillViewport = true };
		s.AddView(v, new FrameLayout.LayoutParams(MatchParent, WrapContent));
		return s;
	}

	// ---- Picking files -------------------------------------------------------

	private TaskCompletionSource<Android.Net.Uri?>? m_pick;

	internal Task<Android.Net.Uri?> PickAsync(string strAction, string? strName = null)
	{
		m_pick?.TrySetResult(null);
		m_pick = new();
		var i = new Intent(strAction);
		i.AddCategory(Intent.CategoryOpenable);
		i.SetType(strName != null ? "application/octet-stream" : "*/*"); // Few apps know what a .kdbx file is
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
		SetScreen(all, bBack ? ShowStart : null);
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
					await WaitingAsync(() => Session.CreateAsync(f, strPassword));
					AfterSave(Session.Vault!);
					await AfterFirstUnlockAsync(f);
				});
			})), 24, 10, 24, 0));
	}

	/// <summary>Offers the two things that make it pleasant on a phone.</summary>
	private async Task AfterFirstUnlockAsync(VaultInfo f)
	{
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
		SetScreen(all, null, panel, true);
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

	private void ShowMain()
	{
		if(Session.Vault is not OpenVault v) { ShowStart(); return; }
		m_entry = null; m_bEditing = false;
		string strTitle = m_show switch { Show.Group => m_group!.Name, Show.Expiring => T("Expiring soon"), Show.Weak => T("Weak passwords"), Show.Reused => T("Reused passwords"), _ => T("All entries") };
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
		LinearLayout head = U.Pad(U.Row(0, Ui.Wide(U.Column(0, title, sub)), U.IconButton("lock", T("Lock"), Session.Lock), U.IconButton("dots", T("More"), ShowMore)), 20, 10, 8, 6);

		var list = new ListView(this) { Divider = null, FastScrollEnabled = true };
		var adapter = new Entries(this, U, pe => { m_nPosition = list.FirstVisiblePosition; ShowEntry(pe); }, CopyPassword) { Database = v.Database };
		TextView none = U.Pad(U.Label("", 16, U.Subtle), 24, 40, 24, 24);
		none.Gravity = GravityFlags.CenterHorizontal;
		List<PwEntry> all = v.Entries(), selected = Selected(all).ToList();
		void Fill()
		{
			string str = m_strSearch.Trim();
			adapter.Shown = str.Length > 0 ? all.Where(pe => OpenVault.Matches(pe, str)).ToList() : selected; // Searches everything
			adapter.NotifyDataSetChanged();
			sub.Text = v.Database.Name + (v.Database.Name.Length > 0 ? " · " : "") + N(adapter.Shown.Count, "{0} item", "{0} items");
			none.Visibility = adapter.Shown.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
			none.Text = str.Length > 0 ? T("Nothing found for “{0}”.", str) : T("Nothing here yet.");
		}
		list.Adapter = adapter;
		Fill();
		list.SetSelection(m_nPosition);

		var search = new EditText(this) { Hint = T("Search"), Background = null, Text = m_strSearch, ContentDescription = T("Search all entries"), ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants };
		search.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
		search.ImeOptions = (Android.Views.InputMethods.ImeAction)((int)Android.Views.InputMethods.ImeAction.Search | (int)Android.Views.InputMethods.ImeFlags.NoPersonalizedLearning);
		search.SetTextSize(Android.Util.ComplexUnitType.Sp, 16); search.SetTextColor(U.Text); search.SetHintTextColor(U.Subtle);
		search.SetCompoundDrawablesRelative(U.Icon("search", 22, U.Subtle), null, null, null);
		search.CompoundDrawablePadding = U.Dp(12);
		U.Pad(search, 18, 0, 18, 0);
		search.Background = U.Round(U.Panel, 28);
		search.LayoutParameters = new LinearLayout.LayoutParams(0, U.Dp(56), 1);
		search.TextChanged += (_, _) => { m_strSearch = search.Text ?? ""; Fill(); };
		ImageView add = U.IconButton("plus", T("New entry"), () => ShowEdit(null), U.OnBrand);
		add.Background = U.Round(U.Brand, 18);
		add.LayoutParameters = new LinearLayout.LayoutParams(U.Dp(56), U.Dp(56));
		LinearLayout bottom = U.Pad(U.Row(12, search, add), 16, 12, 16, 12);
		bottom.SetBackgroundColor(U.Back);

		LinearLayout all2 = U.Column(0, head);
		if(Banner(v) is View banner) all2.AddView(banner, new LinearLayout.LayoutParams(MatchParent, WrapContent) { LeftMargin = U.Dp(16), RightMargin = U.Dp(16), BottomMargin = U.Dp(8) });
		all2.AddView(none);
		all2.AddView(Ui.Tall(list));
		all2.AddView(U.Rule());
		all2.AddView(bottom);
		SetScreen(all2, m_show != Show.All || m_strSearch.Length > 0 ? () => { m_show = Show.All; m_group = null; m_strSearch = ""; m_nPosition = 0; ShowMain(); } : null, bottom);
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
		t.Click += (_, _) => { if(v.Conflict) ShowConflict(v); else if(v.SaveError != null) Run(async () => { await v.SendAsync(); AfterSave(v); }); };
		return t;
	}

	private void ShowGroups()
	{
		if(Session.Vault is not OpenVault v) return;
		List<PwEntry> all = v.Entries();
		LinearLayout l = U.Column(0);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		void Go(Show s, PwGroup? pg) { CloseSheet(); m_show = s; m_group = pg; m_strSearch = ""; m_nPosition = 0; ShowMain(); }
		TextView H(string str) { TextView t = U.Pad(U.Label(str, 14, U.Subtle, true), 12, 14, 12, 4); t.AccessibilityHeading = true; return t; }
		Add(U.Item("app-window", T("All entries"), () => Go(Show.All, null), all.Count.ToString(), bOn: m_show == Show.All));
		Add(H(v.Database.RootGroup.Name));
		foreach((PwGroup pg, int nDepth) in v.Groups())
			Add(U.Item("folder", pg.Name, () => Go(Show.Group, pg), all.Count(pe => OpenVault.IsIn(pe, pg)).ToString(), bOn: m_show == Show.Group && m_group == pg, dIndent: Math.Min(nDepth, 6) * 18));
		int nExp = all.Count(OpenVault.IsExpiring), nWeak = all.Count(OpenVault.IsWeak), nReused = OpenVault.Reused(all).Count;
		if(nExp + nWeak + nReused > 0) Add(H(T("Needs attention")));
		if(nExp > 0) Add(U.Item("clock", T("Expiring soon"), () => Go(Show.Expiring, null), nExp.ToString(), U.Warn, m_show == Show.Expiring));
		if(nWeak > 0) Add(U.Item("shield-lock", T("Weak passwords"), () => Go(Show.Weak, null), nWeak.ToString(), U.Warn, m_show == Show.Weak));
		if(nReused > 0) Add(U.Item("copy", T("Reused passwords"), () => Go(Show.Reused, null), nReused.ToString(), U.Warn, m_show == Show.Reused));
		Add(U.Rule());
		Add(U.Item("plus", T("New group"), () => NewGroup(v)));
		ShowSheet(U.Pad(l, 12, 0, 12, 0));
	}

	private void NewGroup(OpenVault v)
	{
		Ui.Input name = U.TextBox(T("Name"), type: InputTypes.ClassText | InputTypes.TextFlagCapSentences);
		ShowSheet(U.Pad(U.Column(14, U.Heading(T("New group"), 21), name.View, U.Button(T("Save"), Ui.Kind.Primary, () =>
		{
			if(name.Text.Trim().Length == 0) return;
			CloseSheet();
			var pg = new PwGroup(true, true, name.Text.Trim(), PwIcon.Folder);
			(m_show == Show.Group && m_group != null ? m_group : v.Database.RootGroup).AddGroup(pg, true);
			m_show = Show.Group; m_group = pg;
			SaveThen(v, ShowMain);
		})), 24, 10, 24, 0));
		U.ShowKeyboard(name.Box);
	}

	private void ShowMore()
	{
		if(Session.Vault is not OpenVault v) return;
		LinearLayout l = U.Column(2);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		var am = (AutofillManager?)GetSystemService(Java.Lang.Class.FromType(typeof(AutofillManager)));
		bool bFill = am?.HasEnabledAutofillServices == true;
		Add(U.Item("app-window", T("Fill in passwords in other apps"), () => { CloseSheet(); TurnOnAutofill(bFill); }, bFill ? T("On") : T("Off"), strNote: T("Lockwren suggests logins above the keyboard")));
		bool bFinger = QuickUnlock.IsOn(Session.Settings);
		if(QuickUnlock.IsAvailable) Add(U.Item("finger", T("Fingerprint unlock"), () => Run(() =>
		{
			CloseSheet();
			if(!bFinger) TurnOnFingerprint(v);
			else { QuickUnlock.ForgetAll(); Session.Settings.QuickUnlock = false; Session.Settings.Save(); Say(T("Fingerprint unlock is off")); }
			return Task.CompletedTask;
		}), bFinger ? T("On") : T("Off")));
		Add(U.Item("file-text", T("Your files"), PickDatabase, strNote: v.Info.Name + " · " + v.Info.Place));
		Add(U.Item("shield-lock", T("About this test version"), () => Run(() => AskAsync("Lockwren " + PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName,
			T("This is an early test version. Try it with a copy of your file first, and keep a backup. Lockwren has no right to use the internet on this phone.") + "\n\n" +
			T("Lockwren is free software under the GNU General Public License, version 2 or later, and comes with no warranty. It’s based on KeePass by Dominik Reichl. The icons are from Tabler Icons (MIT)."), T("OK")))));
		ShowSheet(U.Pad(l, 12, 0, 12, 0));
	}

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
		// The list says how it went; other screens are left alone while they're used
		if(m_entry == null && !m_bEditing && m_strSearch.Length == 0) ShowMain();
		if(v.Conflict) ShowConflict(v);
		else if(v.SaveError != null) Say(T("Saved on this phone, but not in your file yet: {0}", v.SaveError));
	}

	private void ShowConflict(OpenVault v)
	{
		var check = new ImageView(this);
		check.SetImageDrawable(U.Icon("check", 22, U.Good));
		async Task Do(Func<Task> f) { CloseSheet(); try { await f(); } finally { if(v == Session.Vault && !m_bEditing) { m_entry = null; ShowMain(); } } if(v.SaveError != null) AfterSave(v); else Say(T("Saved")); }
		ShowSheet(U.Pad(U.Column(10, U.Heading(T("This file was changed somewhere else"), 22), U.Label(T("Merging keeps the changes from both."), 16, U.Subtle),
			U.Row(10, check, Ui.Wide(U.Label(T("Your changes are safe on this phone until you choose."), 15, U.Good))),
			U.Button(T("Merge"), Ui.Kind.Primary, () => Run(() => Do(v.MergeAsync))),
			U.Button(T("Overwrite the other changes"), Ui.Kind.Plain, () => Run(async () =>
			{
				CloseSheet();
				if(await AskAsync(T("Overwrite the other changes?"), T("Whatever was changed on the other device is lost."), T("Overwrite"), T("Cancel")) == 0) await Do(v.OverwriteAsync);
			})),
			U.Button(T("Not now"), Ui.Kind.Text, CloseSheet, null, 48)), 24, 10, 24, 0));
	}

	// ---- One entry --------------------------------------------------------------------

	private void CopyPassword(PwEntry pe)
	{
		string str = Secrets.ReadPassword(pe);
		if(str.Length == 0) { Say(T("This entry has no password.")); return; }
		ClipboardCleaner.Copy(this, str, true);
		Say(N(ClipboardCleaner.Seconds, "Password copied. It clears itself in {0} second.", "Password copied. It clears itself in {0} seconds."));
	}

	private void Copy(string str, string strWhat, bool bSecret = false) { ClipboardCleaner.Copy(this, str, bSecret); Say(T("{0} copied", strWhat)); }

	private void ShowEntry(PwEntry pe)
	{
		if(Session.Vault is not OpenVault v) return;
		m_entry = pe; m_bEditing = false;
		string strTitle = OpenVault.Title(pe), strUser = OpenVault.User(pe), strUrl = OpenVault.Url(pe), strNotes = pe.Strings.ReadSafe(PwDefs.NotesField);
		LinearLayout l = U.Column(0);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		(TextView Name, TextView Value) Field(string strName, string strValue, View? below = null, bool bBig = false, params View[] vButtons)
		{
			TextView n = U.Label(strName, 13, U.Subtle), t = U.Label(strValue, bBig ? 26 : 17);
			LinearLayout row = U.Row(0, [Ui.Wide<View>(U.Column(2, n, t)), .. vButtons]);
			row.SetMinimumHeight(U.Dp(48));
			Add(U.Pad(below == null ? row : U.Column(8, row, below), 20, 10, 8, 10));
			Add(U.Rule());
			return (n, t);
		}

		Add(U.Pad(U.Row(16, U.Avatar(EntryIcon.For(v.Database, pe), strTitle, 56), Ui.Wide(U.Column(0, U.Heading(strTitle.Length > 0 ? strTitle : T("(no name)"), 26), U.Label(T("Changed {0}", ShortDate(pe.LastModificationTime.ToLocalTime())), 14, U.Subtle)))), 20, 8, 20, 14));
		if(strUser.Length > 0) Field(T("Username"), strUser, null, false, U.IconButton("copy", T("Copy username"), () => Copy(strUser, T("Username")), U.Link));
		uint uBits = Secrets.EstimateBits(pe);
		if(uBits > 0)
		{
			StrengthLevel level = PasswordStrength.Level(uBits);
			Color c = level >= StrengthLevel.Strong ? U.Good : level >= StrengthLevel.Fair ? U.Subtle : U.Warn;
			const string Dots = "••••••••••••";
			TextView value = null!;
			bool bShown = false;
			ImageView eye = null!;
			eye = U.IconButton("eye", T("Show password"), () =>
			{
				bShown = !bShown;
				value.Text = bShown ? Secrets.ReadPassword(pe) : Dots;
				value.Typeface = bShown ? Typeface.Monospace : Typeface.Default;
				value.ContentDescription = bShown ? null : T("Hidden");
				eye.ContentDescription = bShown ? T("Hide password") : T("Show password");
				eye.SetImageDrawable(U.Icon("eye", 24, bShown ? U.Link : U.Subtle));
			}, U.Subtle);
			(TextView name, value) = Field("", Dots, U.Bar(PasswordStrength.Fraction(uBits), c), false, eye, U.IconButton("copy", T("Copy password"), () => CopyPassword(pe), U.Link));
			value.ContentDescription = T("Hidden");
			var sp = new SpannableString(T("Password") + " · " + PasswordStrength.ShortLabel(uBits));
			sp.SetSpan(new Android.Text.Style.ForegroundColorSpan(c), T("Password").Length, sp.Length(), SpanTypes.ExclusiveExclusive);
			name.TextFormatted = sp;
		}
		if(Totp.FromEntry(pe) is TotpSettings totp)
		{
			ProgressBar bar = U.Bar(1, U.Link);
			(TextView name, TextView value) = Field("", "", bar, true, U.IconButton("copy", T("Copy one-time code"), () => Copy(Totp.Generate(totp), T("One-time code"), true), U.Link));
			void Tick()
			{
				if(m_entry != pe) return;
				int n = Totp.SecondsLeft(totp);
				value.Text = Totp.Format(Totp.Generate(totp));
				name.Text = N(n, "One-time code · {0} s left", "One-time code · {0} s left");
				U.SetBar(bar, (double)n / totp.Period, U.Link);
				m_timer.PostDelayed(Tick, 1000 - DateTime.UtcNow.Millisecond);
			}
			m_root.Post(Tick); // After the screen is up, which stops the timer
		}
		if(strUrl.Length > 0)
		{
			string strWeb = strUrl.Contains("://") ? strUrl : "https://" + strUrl;
			bool bWeb = BrowserUrl.Host(strUrl) != null;
			ImageView copy = U.IconButton("copy", T("Copy website"), () => Copy(strUrl, T("Website")), U.Link);
			ImageView open = U.IconButton("ext", T("Open website"), () => Run(() => { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(strWeb))); return Task.CompletedTask; }), U.Subtle);
			Field(T("Website"), strUrl, null, false, bWeb ? [open, copy] : [copy]);
		}
		// Fields of the user's own; codes and addresses kept for other apps aren't shown
		foreach(KeyValuePair<string, ProtectedString> kv in pe.Strings.Where(kv => !PwDefs.IsStandardField(kv.Key) && !Totp.IsTotpField(kv.Key) && !kv.Key.StartsWith("KPEX_", StringComparison.Ordinal)))
		{
			string strKey = kv.Key;
			bool bSecret = kv.Value.IsProtected;
			TextView value = null!;
			bool bShown = !bSecret;
			ImageView copy = U.IconButton("copy", T("Copy {0}", strKey), () => Copy(Secrets.Read(pe.Strings.GetSafe(strKey)), strKey, bSecret), U.Link);
			ImageView eye = U.IconButton("eye", T("Show or hide {0}", strKey), () => { bShown = !bShown; value.Text = bShown ? Secrets.Read(pe.Strings.GetSafe(strKey)) : "••••••••"; }, U.Subtle);
			(_, value) = Field(strKey, bShown ? Secrets.Read(kv.Value) : "••••••••", null, false, bSecret ? [eye, copy] : [copy]);
		}
		if(pe.ParentGroup != null) Field(T("Group"), pe.ParentGroup.Name);
		if(pe.Expires) Field(T("Expires"), ShortDate(pe.ExpiryTime.ToLocalTime()));
		if(strNotes.Length > 0) Field(T("Notes"), strNotes).Value.SetTextIsSelectable(true);

		LinearLayout top = U.Pad(U.Row(0, U.IconButton("back", T("Back to the list"), ShowMain), Ui.Wide(new Space(this)), U.IconButton("trash", T("Delete"), () => Run(async () =>
		{
			bool bBin = v.Database.RecycleBinEnabled;
			if(await AskAsync(T("Delete {0}?", strTitle), bBin ? T("It goes to the recycle bin.") : T("This file has no recycle bin, so it can’t be brought back."), T("Delete"), T("Cancel")) != 0) return;
			v.Delete(pe);
			SaveThen(v, ShowMain);
		}))), 8, 4, 8, 0);
		LinearLayout bottom = U.Pad(U.Row(12, Ui.Wide(U.Button(T("Edit"), Ui.Kind.Plain, () => ShowEdit(pe), "pencil")), Ui.Wide(U.Button(T("Copy password"), Ui.Kind.Primary, () => CopyPassword(pe), "key"), 1.6f)), 16, 12, 16, 12);
		SetScreen(U.Column(0, top, Ui.Tall(Scroll(l)), U.Rule(), bottom), ShowMain, bottom);
	}

	// ---- Editing -------------------------------------------------------------------------

	private void ShowEdit(PwEntry? peOld)
	{
		if(Session.Vault is not OpenVault v) return;
		m_bEditing = true;
		PwEntry? pe = peOld;
		string strFirst = pe == null ? EasyPassword.Words() : Secrets.ReadPassword(pe);
		PwGroup pgTo = pe?.ParentGroup ?? (m_show == Show.Group ? m_group : null) ?? v.Database.RootGroup;

		Ui.Input name = U.TextBox(T("Name"), pe != null ? OpenVault.Title(pe) : "", InputTypes.ClassText | InputTypes.TextFlagCapSentences);
		Ui.Input user = U.TextBox(T("Username"), pe != null ? OpenVault.User(pe) : "", InputTypes.ClassText | InputTypes.TextVariationEmailAddress);
		Ui.Input url = U.TextBox(T("Website (optional)"), pe != null ? OpenVault.Url(pe) : "", InputTypes.ClassText | InputTypes.TextVariationUri);
		bool bWords = true;
		Ui.Input pass = null!;
		void Make() { pass.Text = bWords ? EasyPassword.Words() : EasyPassword.Random(); }
		ImageView again = U.IconButton("refresh", T("Make another password"), Make, U.Link);
		pass = pe == null ? U.TextBox(T("Password"), strFirst, bPassword: true, vAfter: again) : U.PasswordBox(T("Password"), strFirst, again);

		ProgressBar bar = U.Bar(0, U.Good);
		TextView strength = U.Label("", 14, U.Good, true);
		void Rate()
		{
			uint u = PasswordStrength.EstimateBits(pass.Text);
			StrengthLevel level = PasswordStrength.Level(u);
			Color c = level >= StrengthLevel.Strong ? U.Good : level >= StrengthLevel.Fair ? U.Subtle : U.Warn;
			strength.Text = PasswordStrength.ShortLabel(u); strength.SetTextColor(c);
			U.SetBar(bar, PasswordStrength.Fraction(u), c);
		}
		pass.Box.TextChanged += (_, _) => Rate();
		Rate();
		TextView easy = U.Button(T("Easy to type"), Ui.Kind.Plain, () => { bWords = true; Make(); }, null, 48), random = U.Button(T("Random"), Ui.Kind.Plain, () => { bWords = false; Make(); }, null, 48);
		LinearLayout gen = U.Pad(U.Column(10, U.Row(8, Ui.Wide(U.Label(T("Make a password for me"), 14)), strength), bar, U.Row(8, Ui.Wide(easy), Ui.Wide(random))), 16, 14, 16, 14);
		gen.Background = U.Round(U.Panel, 12);

		// ---- And more
		Ui.Input code = U.TextBox(T("One-time code: setup key or otpauth:// address")), notes = U.TextBox(T("Notes"), pe?.Strings.ReadSafe(PwDefs.NotesField) ?? "", bLines: true);
		bool bHasCode = Totp.HasTotp(pe);
		if(bHasCode) code.Box.Hint = T("Set up already. Type a new key to replace it.");
		DateTime? odtExpires = pe is { Expires: true } ? pe.ExpiryTime.ToLocalTime() : null;
		TextView expires = null!;
		string ExpiryText() => odtExpires is DateTime dt ? T("Expires {0}", ShortDate(dt)) : T("Never expires");
		expires = U.Button(ExpiryText(), Ui.Kind.Text, () =>
		{
			DateTime dt = odtExpires ?? DateTime.Today.AddYears(1);
			var d = new DatePickerDialog(this, (_, a) => { odtExpires = a.Date.Date; expires.Text = ExpiryText(); }, dt.Year, dt.Month - 1, dt.Day);
			d.SetButton((int)DialogButtonType.Neutral, T("Never"), (_, _) => { odtExpires = null; expires.Text = ExpiryText(); });
			d.Show();
		}, "clock", 48);
		LinearLayout more = U.Column(18, code.View, notes.View, expires);
		more.Visibility = pe != null && (bHasCode || odtExpires != null || notes.Text.Length > 0) ? ViewStates.Visible : ViewStates.Gone;
		TextView showMore = null!;
		showMore = U.Button(T("One-time code, notes and expiry"), Ui.Kind.Text, () => { more.Visibility = ViewStates.Visible; showMore.Visibility = ViewStates.Gone; }, "plus", 48);
		if(more.Visibility == ViewStates.Visible) showMore.Visibility = ViewStates.Gone;

		TextView group = U.Button(T("Group: {0}", pgTo.Name), Ui.Kind.Text, () => { }, "folder", 48);
		group.Click += (_, _) => PickGroup(v, pgTo, pg => { pgTo = pg; group.Text = T("Group: {0}", pg.Name); });

		string strBefore = string.Join("\0", name.Text, user.Text, url.Text, pass.Text, notes.Text);
		void Leave()
		{
			bool bChanged = strBefore != string.Join("\0", name.Text, user.Text, url.Text, pass.Text, notes.Text) || code.Text.Length > 0;
			void Go() { m_bEditing = false; if(peOld != null) ShowEntry(peOld); else ShowMain(); }
			if(!bChanged) { Go(); return; }
			Run(async () => { if(await AskAsync(T("Leave without saving?"), T("What you changed here is lost."), T("Leave"), T("Keep editing")) == 0) Go(); });
		}
		void Save()
		{
			if(name.Text.Trim().Length == 0) { name.Box.Error = T("Give it a name"); name.Box.RequestFocus(); return; }
			TotpSettings? totp = null;
			if(code.Text.Trim().Length > 0 && (totp = Totp.Parse(code.Text.Trim(), out string? strError)) == null) { code.Box.Error = strError; code.Box.RequestFocus(); return; }
			void Fill(PwEntry p)
			{
				void Put(string strField, string str) { if(p.Strings.GetSafe(strField) is var ps && Secrets.Read(ps) != str) v.Set(p, strField, str); }
				Put(PwDefs.TitleField, name.Text.Trim()); Put(PwDefs.UserNameField, user.Text.Trim()); Put(PwDefs.PasswordField, pass.Text);
				Put(PwDefs.UrlField, url.Text.Trim()); Put(PwDefs.NotesField, notes.Text);
				if(totp != null) Totp.WriteToEntry(p, totp, name.Text.Trim(), user.Text.Trim());
				p.Expires = odtExpires != null;
				if(odtExpires is DateTime dt && dt != p.ExpiryTime.ToLocalTime()) p.ExpiryTime = DateTime.SpecifyKind(dt.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Local).ToUniversalTime();
			}
			if(pe == null) { pe = new PwEntry(true, true); Fill(pe); pgTo.AddEntry(pe, true); }
			else
			{
				v.Change(pe, Fill);
				if(pe.ParentGroup != pgTo) { pe.ParentGroup?.Entries.Remove(pe); pgTo.AddEntry(pe, true, true); }
			}
			PwEntry peNew = pe;
			SaveThen(v, () => { Say(T("Saved")); ShowEntry(peNew); });
		}

		LinearLayout body = U.Pad(U.Column(18, name.View, user.View, U.Column(10, pass.View, gen), url.View, group, showMore, more), 20, 14, 20, 32);
		TextView save = U.Button(T("Save"), Ui.Kind.Primary, Save, null, 44);
		LinearLayout top = U.Pad(U.Row(0, U.IconButton("x", T("Cancel"), Leave), Ui.Wide(U.Heading(pe == null ? T("New entry") : T("Edit"), 20)), save), 8, 8, 16, 4);
		SetScreen(U.Column(0, top, Ui.Tall(Scroll(body))), Leave);
		if(pe == null) U.ShowKeyboard(name.Box);
	}

	private void PickGroup(OpenVault v, PwGroup pgNow, Action<PwGroup> f)
	{
		LinearLayout l = U.Column(0, U.Pad(U.Heading(T("Group"), 21), 12, 0, 12, 8));
		void Add(PwGroup pg, int n) => l.AddView(U.Item("folder", pg.Name, () => { CloseSheet(); f(pg); }, bOn: pg == pgNow, dIndent: Math.Min(n, 6) * 18), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		Add(v.Database.RootGroup, 0);
		foreach((PwGroup pg, int n) in v.Groups()) Add(pg, n + 1);
		ShowSheet(U.Pad(l, 12, 10, 12, 0));
	}
}
