using Android;
using Android.App;
using Android.App.Assist;
using Android.App.Slices;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Service.Autofill;
using Android.Text;
using Android.Views;
using Android.Views.Autofill;
using Android.Widget;
using Android.Widget.Inline;
using KeePassLib;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>
/// Suggests logins for other apps' and websites' sign-in fields. The names of
/// matching entries go to the keyboard (or a list by the field); a password
/// leaves Lockwren only once a suggestion is tapped (FillActivity).
/// </summary>
[Service(Name = "org.lockwren.app.AutofillService", Label = "Lockwren", Exported = true, Permission = Manifest.Permission.BindAutofillService)]
[IntentFilter(["android.service.autofill.AutofillService"])]
[MetaData("android.autofill", Resource = "@xml/autofill_service")]
public sealed class LockwrenAutofill : AutofillService
{
	private const int MaxSuggestions = 6;
	private static int g_nCode;

	public override void OnFillRequest(FillRequest request, CancellationSignal cancellationSignal, FillCallback callback)
	{
		try { callback.OnSuccess(Respond(request)); }
		catch(Exception) { try { callback.OnSuccess(null); } catch(Exception) { } } // No suggestions, rather than an error in someone's app
	}

	private FillResponse? Respond(FillRequest request)
	{
		if(Session.Files.Current == null) return null;
		AssistStructure? st = request.FillContexts.LastOrDefault()?.Structure;
		if(st == null || Screen.Read(st) is not LoginForm form) return null;
		List<AutofillId> ids = Screen.Ids(form);
		if(ids.Count == 0) return null;

		var r = new FillResponse.Builder();
		var specs = request.InlineSuggestionsRequest?.InlinePresentationSpecs;
		int nMost = request.InlineSuggestionsRequest?.MaxSuggestionCount ?? int.MaxValue, n = 0;

		void Add(string strTitle, string strText, PwEntry? pe, bool bOwn)
		{
			var i = new Intent(this, typeof(FillActivity));
			if(pe != null) i.PutExtra(FillActivity.EntryExtra, pe.Uuid.ToHexString());
			// What this request is really for, and the fields to fill, pinned here
			// where Intent.fillIn can't replace them. FillActivity trusts these, not
			// the screen description handed back through the auth intent, which an
			// app could forge to name another target and its own fields and so be
			// given a login saved for someone else (security review, LW-A01).
			i.PutExtra(FillActivity.TargetAppExtra, form.Target.App);
			if(form.Target.Url != null) i.PutExtra(FillActivity.TargetUrlExtra, form.Target.Url);
			if(form.Username?.Id is AutofillId idUserPin) i.PutExtra(FillActivity.UserIdExtra, idUserPin);
			if(form.Password?.Id is AutofillId idPassPin) i.PutExtra(FillActivity.PassIdExtra, idPassPin);
			// Android fills the screen's own description into this intent, so it
			// stays mutable; its decisions no longer rest on anything mutable, though.
			PendingIntent pi = PendingIntent.GetActivity(this, ++g_nCode, i, PendingIntentFlags.CancelCurrent | PendingIntentFlags.Mutable)!;
			var views = new RemoteViews(PackageName, Resource.Layout.suggestion);
			views.SetTextViewText(Resource.Id.title, strTitle);
			views.SetTextViewText(Resource.Id.subtitle, strText);
			InlinePresentation? inline = specs is { Count: > 0 } && n < nMost ? Chip(specs[Math.Min(n, specs.Count - 1)], strTitle, strText, bOwn) : null;
			var d = new Dataset.Builder();
			foreach(AutofillId id in ids)
			{
				if(inline != null) d.SetValue(id, null, views, inline); else d.SetValue(id, null, views);
			}
			d.SetAuthentication(pi.IntentSender);
			r.AddDataset(d.Build());
			++n;
		}

		if(Session.Vault != null)
		{
			foreach(PwEntry pe in Matches(form.Target).Take(Math.Min(MaxSuggestions, Math.Max(1, nMost - 1))))
				Add(Title(pe), OpenVault.User(pe), pe, false);
			Add("Lockwren", T("Choose a login"), null, true);
		}
		else Add("Lockwren", T("Unlock to fill in"), null, true);

		if(form.Password?.Id is AutofillId idPass)
		{
			SaveDataType type = SaveDataType.Password;
			if(form.Username != null) type |= SaveDataType.Username;
			var s = new SaveInfo.Builder(type, [idPass]);
			if(form.Username?.Id is AutofillId idUser) s.SetOptionalIds([idUser]);
			if(form.Target.Url != null) s.SetFlags(SaveFlags.SaveOnAllViewsInvisible); // Pages often change without closing
			r.SetSaveInfo(s.Build()!);
		}
		return r.Build();
	}

	/// <summary>The entries saved for whoever is asking, from every open database.</summary>
	internal static List<PwEntry> Matches(LoginTarget t) => Session.Vaults.SelectMany(v => LoginForm.Entries(v.Database, t)).ToList();

	internal static string Title(PwEntry pe) => OpenVault.Title(pe) is { Length: > 0 } str ? str : T("(no name)");

	/// <summary>A suggestion for the keyboard to draw, written the way
	/// Android's own library (androidx.autofill, version 1) writes them.</summary>
	private InlinePresentation? Chip(InlinePresentationSpec spec, string strTitle, string strText, bool bOwn)
	{
		const string Version = "androidx.autofill.inline.ui.version:v1";
		try
		{
			PendingIntent about = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable)!;
			var b = new Slice.Builder(Android.Net.Uri.Parse("inline.slice")!, new SliceSpec(Version, 1));
			if(bOwn)
			{
				Icon icon = Icon.CreateWithResource(this, Resource.Mipmap.ic_launcher)!;
				icon.SetTintBlendMode(Android.Graphics.BlendMode.Dst!); // In its own colors
				b.AddIcon(icon, null, ["inline_start_icon"]);
			}
			b.AddText(strTitle, null, ["inline_title"]);
			if(strText.Length > 0) b.AddText(strText, null, ["inline_subtitle"]);
			b.AddAction(about, new Slice.Builder(b).AddHints(["inline_attribution"])!.Build()!, null);
			b.AddText(strText.Length > 0 ? strTitle + ", " + strText : strTitle, null, ["inline_content_description"]);
			return new InlinePresentation(b.Build()!, spec, false);
		}
		catch(Exception) { return null; } // The list by the field, then
	}

	public override void OnSaveRequest(SaveRequest request, SaveCallback callback)
	{
		try
		{
			AssistStructure? st = request.FillContexts.LastOrDefault()?.Structure;
			if(st == null || Screen.Read(st) is not LoginForm form || string.IsNullOrEmpty(form.Password?.Text)) { callback.OnSuccess(); return; }
			SaveActivity.Waiting = (form.Target, form.Username?.Text ?? "", form.Password.Text);
			var i = new Intent(this, typeof(SaveActivity));
			callback.OnSuccess(PendingIntent.GetActivity(this, ++g_nCode, i, PendingIntentFlags.CancelCurrent | PendingIntentFlags.Immutable)!.IntentSender);
		}
		catch(Exception ex) { callback.OnFailure(ex.Message); }
	}
}

/// <summary>Reads another app's screen, as Android describes it.</summary>
internal static class Screen
{
	public static LoginForm? Read(AssistStructure st)
	{
		string? strApp = st.ActivityComponent?.PackageName;
		if(strApp == null || strApp == Application.Context.PackageName) return null;
		var l = new List<FormField>();
		for(int i = 0; i < st.WindowNodeCount; ++i)
			if(st.GetWindowNodeAt(i)?.RootViewNode is AssistStructure.ViewNode n) Walk(n, null, null, l, 0);
		return LoginForm.Find(l, strApp);
	}

	public static List<AutofillId> Ids(LoginForm f) => new[] { f.Username?.Id, f.Password?.Id }.OfType<AutofillId>().ToList();

	private static void Walk(AssistStructure.ViewNode n, string? strDomain, string? strScheme, List<FormField> l, int nDepth)
	{
		if(nDepth > 200 || l.Count > 500) return;
		if(!string.IsNullOrEmpty(n.WebDomain)) { strDomain = n.WebDomain; strScheme = n.WebScheme; }

		string strType = "", strAuto = "", strName = n.IdEntry ?? "", strTag = n.HtmlInfo?.Tag ?? "";
		if(n.HtmlInfo?.Attributes is { } attrs)
			foreach(Android.Util.Pair p in attrs)
			{
				string strValue = p.Second?.ToString() ?? "";
				switch(p.First?.ToString()?.ToLowerInvariant())
				{
					case "type": strType = strValue.ToLowerInvariant(); break;
					case "autocomplete": strAuto = strValue; break;
					case "name": case "id": strName += " " + strValue; break;
				}
			}

		if(n.AutofillId != null && n.Visibility == ViewStates.Visible && n.IsEnabled &&
			(n.AutofillType == AutofillType.Text || strTag.Equals("input", StringComparison.OrdinalIgnoreCase)))
		{
			InputTypes t = n.InputType, v = t & InputTypes.MaskVariation;
			bool bText = (t & InputTypes.MaskClass) == InputTypes.ClassText;
			l.Add(new FormField
			{
				Id = n.AutofillId, Domain = strDomain, Scheme = strScheme, Hints = n.GetAutofillHints() ?? [],
				HtmlType = strType, HtmlAutocomplete = strAuto, HtmlName = strName, IsFocused = n.IsFocused,
				IsPasswordInput = bText && v is InputTypes.TextVariationPassword or InputTypes.TextVariationWebPassword or InputTypes.TextVariationVisiblePassword && bText,
				IsEmailInput = bText && v is InputTypes.TextVariationEmailAddress or InputTypes.TextVariationWebEmailAddress && bText,
				Text = n.AutofillValue is { IsText: true } value ? value.TextValue : null
			});
		}
		for(int i = 0; i < n.ChildCount; ++i)
			if(n.GetChildAt(i) is AssistStructure.ViewNode c) Walk(c, strDomain, strScheme, l, nDepth + 1);
	}

	/// <summary>An app's name as the phone shows it, or a website's.</summary>
	public static string Name(Context ctx, LoginTarget t)
	{
		if(t.Url != null) return t.Name;
		try { return ctx.PackageManager!.GetApplicationLabel(ctx.PackageManager.GetApplicationInfo(t.App, 0)); }
		catch(PackageManager.NameNotFoundException) { return t.App; }
	}
}

/// <summary>A panel over another app. There's nothing behind it, so it goes
/// when the panel does, and when Lockwren locks.</summary>
public abstract class OverlayActivity : SecureActivity
{
	private bool m_bStarted;

	protected abstract void Start();

	protected override void OnCreate(Bundle? savedInstanceState) { base.OnCreate(savedInstanceState); Session.Changed += OnSessionChanged; }
	protected override void OnDestroy() { Session.Changed -= OnSessionChanged; base.OnDestroy(); }
	private void OnSessionChanged() { if(Session.Vault == null) RunOnUiThread(Finish); }

	/// <summary>Only once it's in front: Android refuses the fingerprint prompt before.</summary>
	public override void OnWindowFocusChanged(bool hasFocus)
	{
		base.OnWindowFocusChanged(hasFocus);
		if(!hasFocus || m_bStarted || IsFinishing) return;
		m_bStarted = true;
		Start();
	}

	protected override void AfterError() => Finish();

	/// <summary>Unlocks if need be, and gives those that open with the first
	/// database a moment to be there too. False if the user gave up.</summary>
	private protected async Task<bool> ReadyAsync(string? strFor)
	{
		if(Session.Vault == null && !await UnlockAsync(Session.Files.Current!, true, strFor)) return false;
		if(!Session.Following.IsCompleted) await WaitingAsync(() => Task.WhenAny(Session.Following, Task.Delay(10_000)));
		if(Session.Vault == null) return false;
		Session.Used();
		return true;
	}
}

/// <summary>Opens over another app when a suggestion is tapped: unlocks if
/// need be, lets the user choose, and hands over that one login.</summary>
[Activity(Theme = "@style/Clear", Exported = false, ExcludeFromRecents = true, NoHistory = false, WindowSoftInputMode = SoftInput.AdjustResize,
	ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public sealed class FillActivity : OverlayActivity
{
	internal const string EntryExtra = "entry";
	// What the fill request was really for, pinned by LockwrenAutofill.Add when the
	// response was built. Read these, never the screen description the auth intent
	// carries back: an app can forge that to name another target and its own fields.
	internal const string TargetAppExtra = "target_app", TargetUrlExtra = "target_url", UserIdExtra = "user_id", PassIdExtra = "pass_id";
	private LoginForm? m_form;

	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		SetResult(Result.Canceled);
		m_form = Trusted();
		if(m_form == null || Session.Files.Current == null) { Finish(); return; }
	}

	/// <summary>The target and fields Lockwren itself settled on when it answered
	/// the request, taken only from extras an app can't overwrite. The screen
	/// description that comes back through the auth intent is ignored, so a forged
	/// one can't redirect the fill to a login saved for someone else (LW-A01).</summary>
	private LoginForm? Trusted()
	{
		if(Intent?.GetStringExtra(TargetAppExtra) is not string strApp) return null;
		AutofillId? Pinned(string strKey)
		{
#pragma warning disable CA1422
			return Intent.GetParcelableExtra(strKey) as AutofillId;
#pragma warning restore CA1422
		}
		FormField? user = Pinned(UserIdExtra) is AutofillId idUser ? new FormField { Id = idUser } : null;
		FormField? pass = Pinned(PassIdExtra) is AutofillId idPass ? new FormField { Id = idPass } : null;
		if(user == null && pass == null) return null;
		return new LoginForm { Username = user, Password = pass, Target = new LoginTarget(strApp, Intent.GetStringExtra(TargetUrlExtra)) };
	}

	protected override void Start() { if(m_form != null) _ = StartAsync(m_form); }

	private async Task StartAsync(LoginForm form)
	{
		try
		{
			string strFor = Screen.Name(this, form.Target);
			if(!await ReadyAsync(strFor)) { Finish(); return; }
			List<PwEntry> l = LockwrenAutofill.Matches(form.Target);
			// The one that was tapped, if it does belong here
			if(Intent?.GetStringExtra(EntryExtra) is string strId && l.FirstOrDefault(pe => pe.Uuid.ToHexString() == strId) is PwEntry peTapped) { Give(form, peTapped); return; }
			Choose(form, l, strFor);
		}
		catch(Exception ex) { Say(ex.Message); Finish(); }
	}

	private void Give(LoginForm form, PwEntry pe)
	{
		var d = new Dataset.Builder();
		var views = new RemoteViews(PackageName, Resource.Layout.suggestion);
		views.SetTextViewText(Resource.Id.title, LockwrenAutofill.Title(pe));
		void Put(FormField? f, string str) { if(f?.Id is AutofillId id) d.SetValue(id, AutofillValue.ForText(str), views); }
		Put(form.Username, OpenVault.User(pe));
		Put(form.Password, OpenVault.Password(pe));
		SetResult(Result.Ok, new Intent().PutExtra(AutofillManager.ExtraAuthenticationResult, d.Build()));
		CloseSheet();
		Finish();
	}

	private void Choose(LoginForm form, List<PwEntry> matches, string strFor)
	{
		CheckBox remember = U.Check(form.Target.Url != null ? T("Remember for this website") : T("Remember for this app"), false);
		(ListView list, View search) = EntryList(matches, pe => Run(async () =>
		{
			if(!matches.Contains(pe))
			{
				// The moment a fake site is hoping for: say what's about to happen
				string strOwn = OpenVault.Url(pe);
				if(strOwn.Length > 0 && await AskAsync(T("Fill this in here?"), T("“{0}” is saved for {1}, not for {2}. Only go on if you’re sure this is the right place.", LockwrenAutofill.Title(pe), strOwn, strFor), T("Fill in"), T("Cancel")) != 0) { Choose(form, matches, strFor); return; }
				if(remember.Checked && Session.VaultOf(pe) is OpenVault v) { v.Change(pe, p => LoginForm.Remember(p, form.Target)); await SaveAsync(v); }
			}
			Give(form, pe);
		}));
		LinearLayout l = U.Column(12, U.Pad(SheetHead(T("Fill in {0}", strFor), matches.Count > 0 ? T("Choose a login") : T("Nothing is saved for this yet. Choose a login to use here.")), 24, 10, 24, 0),
			list, U.Pad(U.Column(6, search, remember), 24, 0, 24, 0));
		ShowSheet(l, Finish);
	}

	private static async Task SaveAsync(OpenVault v)
	{
		try { await v.SaveAsync(); }
		catch(Exception) { } // Filling in goes on; the app says later what's unsaved
	}
}

/// <summary>Asks whether to keep a login that was just used somewhere else.</summary>
[Activity(Theme = "@style/Clear", Exported = false, ExcludeFromRecents = true, WindowSoftInputMode = SoftInput.AdjustResize,
	ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public sealed class SaveActivity : OverlayActivity
{
	/// <summary>The login to save. Kept here rather than in the intent, which
	/// Android could hold on to.</summary>
	internal static (LoginTarget Target, string User, string Password)? Waiting;

	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		m_login = Waiting;
		Waiting = null;
		if(m_login == null || Session.Files.Current == null) Finish();
	}

	private (LoginTarget Target, string User, string Password)? m_login;

	protected override void Start() { if(m_login is var (t, strUser, strPassword)) _ = StartAsync(t, strUser, strPassword); }

	private async Task StartAsync(LoginTarget t, string strUser, string strPassword)
	{
		try
		{
			string strFor = Screen.Name(this, t);
			if(!await ReadyAsync(null)) { Finish(); return; }
			Show(t, strFor, strUser, strPassword);
		}
		catch(Exception ex) { Say(ex.Message); Finish(); }
	}

	private void Show(LoginTarget t, string strFor, string strUser, string strPassword)
	{
		// The same username there already: a new password for it
		PwEntry? peOld = LockwrenAutofill.Matches(t).FirstOrDefault(pe => string.Equals(OpenVault.User(pe), strUser, StringComparison.OrdinalIgnoreCase));
		if(peOld != null && OpenVault.Password(peOld) == strPassword) { Finish(); return; }
		if((peOld != null ? Session.VaultOf(peOld) : Session.Vault) is not OpenVault v) { Finish(); return; }

		Ui.Input name = U.TextBox(T("Name"), peOld != null ? OpenVault.Title(peOld) : strFor), user = U.TextBox(T("Username"), strUser), pass = U.PasswordBox(T("Password"), strPassword);
		TextView save = U.Button(peOld != null ? T("Update") : T("Save"), Ui.Kind.Primary, () => { CloseSheet(); _ = KeepAsync(); });
		async Task KeepAsync()
		{
			try
			{
				void Fill(PwEntry p) { v.Set(p, PwDefs.TitleField, name.Text.Trim()); v.Set(p, PwDefs.UserNameField, user.Text.Trim()); v.Set(p, PwDefs.PasswordField, pass.Text); }
				if(peOld != null) v.Change(peOld, Fill);
				else
				{
					var pe = new PwEntry(true, true);
					Fill(pe);
					v.Set(pe, PwDefs.UrlField, t.Address);
					v.Database.RootGroup.AddEntry(pe, true);
				}
				await v.SaveAsync();
				Say(v.SaveError == null ? T("Saved") : T("Saved on this phone, but not in your file yet: {0}", v.SaveError));
			}
			catch(Exception ex) { Say(ex.Message); }
			Finish();
		}
		LinearLayout l = U.Column(16, SheetHead(peOld != null ? T("Update this login?") : T("Save this login?"), T("For {0}", strFor)), name.View, user.View, pass.View,
			U.Row(12, Ui.Wide(U.Button(T("Not now"), Ui.Kind.Plain, () => { CloseSheet(); Finish(); })), Ui.Wide(save, 1.6f)));
		ShowSheet(U.Pad(l, 24, 10, 24, 0), Finish);
	}
}
