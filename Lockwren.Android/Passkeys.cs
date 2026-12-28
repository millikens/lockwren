using Android.App;
using Android.App.Slices;
using Android.Content;
using Android.Content.PM;
using Android.Credentials;
using Android.OS;
using Android.Service.Credentials;
using Android.Views;
using Android.Widget;
using KeePassLib;
using Lockwren.Services;
using static Lockwren.Services.Lang;
using GetCredentialRequest = Android.Service.Credentials.GetCredentialRequest;
using CreateCredentialRequest = Android.Service.Credentials.CreateCredentialRequest;
using ClearCredentialStateRequest = Android.Service.Credentials.ClearCredentialStateRequest;
using CredentialAction = Android.Service.Credentials.Action;

namespace Lockwren.Droid;

/// <summary>The names Android's own library (androidx.credentials) gives
/// things. Android passes them on without looking at them.</summary>
internal static class Names
{
	public const string Type = "androidx.credentials.TYPE_PUBLIC_KEY_CREDENTIAL";
	public const string RequestJson = "androidx.credentials.BUNDLE_KEY_REQUEST_JSON", ClientDataHash = "androidx.credentials.BUNDLE_KEY_CLIENT_DATA_HASH", Conditional = "androidx.credentials.BUNDLE_KEY_IS_CONDITIONAL_REQUEST";
	public const string SignInJson = "androidx.credentials.BUNDLE_KEY_AUTHENTICATION_RESPONSE_JSON", CreatedJson = "androidx.credentials.BUNDLE_KEY_REGISTRATION_RESPONSE_JSON";
	public const string AlreadyHere = "androidx.credentials.TYPE_CREATE_PUBLIC_KEY_CREDENTIAL_DOM_EXCEPTION/androidx.credentials.TYPE_INVALID_STATE_ERROR";
	private const string P = "androidx.credentials.provider.";
	public const string Entry = P + "credentialEntry.SLICE_HINT_", Create = P + "createEntry.SLICE_HINT_", Unlock = P + "authenticationAction.SLICE_HINT_";
}

/// <summary>
/// Offers the passkeys in the open database when a site or app asks for one,
/// and to keep a new one. Android shows the suggestions; what's needed to
/// sign in leaves Lockwren only once one is tapped (PasskeyActivity).
/// </summary>
[Service(Name = "org.lockwren.app.PasskeyService", Label = "Lockwren", Icon = "@mipmap/ic_launcher", Exported = true, Permission = "android.permission.BIND_CREDENTIAL_PROVIDER_SERVICE")]
[IntentFilter(["android.service.credentials.CredentialProviderService"])]
[MetaData("android.credentials.provider", Resource = "@xml/credential_provider")]
public sealed class PasskeyService : CredentialProviderService
{
	private static int g_nCode;

	public override void OnBeginGetCredential(BeginGetCredentialRequest request, CancellationSignal cancellationSignal, IOutcomeReceiver callback)
	{
		BeginGetCredentialResponse r;
		try { r = Offer(this, request); }
		catch(Exception) { r = new BeginGetCredentialResponse.Builder().Build(); } // Nothing from here, rather than an error in someone's app
		callback.OnResult(r);
	}

	public override void OnBeginCreateCredential(BeginCreateCredentialRequest request, CancellationSignal cancellationSignal, IOutcomeReceiver callback)
	{
		var b = new BeginCreateCredentialResponse.Builder();
		try
		{
			if(request.Type == Names.Type && Session.Files.Current is VaultInfo f && !request.Data.GetBoolean(Names.Conditional) && Read(request.Data, request.CallingAppInfo, true) is { CanCreate: true })
			{
				var s = new Slice.Builder(Android.Net.Uri.Empty!, new SliceSpec("CreateEntry", 1));
				s.AddText(f.Name, null, [Names.Create + "USER_PROVIDER_ACCOUNT_NAME"]);
				s.AddText(T("Lockwren keeps the passkey in this file."), null, [Names.Create + "NOTE"]);
				Tap(this, s, PasskeyActivity.Create, Names.Create + "PENDING_INTENT", null);
				s.AddText("false", null, [Names.Create + "AUTO_SELECT_ALLOWED"]);
				b.AddCreateEntry(new CreateEntry(s.Build()!));
			}
		}
		catch(Exception) { }
		callback.OnResult(b.Build());
	}

	public override void OnClearCredentialState(ClearCredentialStateRequest request, CancellationSignal cancellationSignal, IOutcomeReceiver callback) => callback.OnResult(null); // Nothing is remembered

	private static void Tap(Context ctx, Slice.Builder s, string strWhat, string strHint, Passkey? k)
	{
		var i = new Intent(ctx, typeof(PasskeyActivity)).PutExtra(PasskeyActivity.What, strWhat);
		if(k != null) i.PutExtra(PasskeyActivity.EntryId, k.Entry.Uuid.ToHexString()).PutExtra(PasskeyActivity.PasskeyId, k.CredentialId);
		// Android adds the request to this intent, so it can't be a fixed one
		PendingIntent pi = PendingIntent.GetActivity(ctx, ++g_nCode, i, PendingIntentFlags.CancelCurrent | PendingIntentFlags.Mutable)!;
		s.AddAction(pi, new Slice.Builder(s).AddHints([strHint])!.Build()!, null);
	}

	/// <summary>The passkeys that fit, or a way to unlock.</summary>
	internal static BeginGetCredentialResponse Offer(Context ctx, BeginGetCredentialRequest request)
	{
		var b = new BeginGetCredentialResponse.Builder();
		if(Session.Files.Current == null) return b.Build();
		foreach(BeginGetCredentialOption o in request.BeginGetCredentialOptions.Where(o => o.Type == Names.Type))
		{
			if(Read(o.CandidateQueryData, request.CallingAppInfo, false) is not PasskeyRequest q) continue;
			if(Session.Vault == null)
			{
				var s = new Slice.Builder(Android.Net.Uri.Empty!, new SliceSpec("AuthenticationAction", 0));
				Tap(ctx, s, PasskeyActivity.Unlock, Names.Unlock + "PENDING_INTENT", null);
				s.AddText(T("Unlock Lockwren"), null, [Names.Unlock + "TITLE"]);
				b.AddAuthenticationAction(new CredentialAction(s.Build()!));
				return b.Build();
			}
			foreach(Passkey k in Session.Vaults.SelectMany(q.Find)) b.AddCredentialEntry(new CredentialEntry(o, Suggestion(ctx, o, k)));
		}
		return b.Build();
	}

	private static Slice Suggestion(Context ctx, BeginGetCredentialOption o, Passkey k)
	{
		string strTitle = LockwrenAutofill.Title(k.Entry), strUser = k.UserName.Length > 0 ? k.UserName : strTitle;
		var s = new Slice.Builder(Android.Net.Uri.Empty!, new SliceSpec(Names.Type, 1));
		void Text(string str, string strHint) => s.AddText(str, null, [Names.Entry + strHint]);
		Text(o.Id, "OPTION_ID");
		Text(strUser, "DEDUPLICATION_ID");
		Text("false", "IS_DEFAULT_ICON_PREFERRED");
		Text(T("Passkey"), "TYPE_DISPLAY_NAME");
		Text(strUser, "USER_NAME");
		Text(strTitle, "CREDENTIAL_TYPE_DISPLAY_NAME"); // The line below the name, whatever it's called
		Text("false", "AUTO_ALLOWED");
		s.AddIcon(Android.Graphics.Drawables.Icon.CreateWithResource(ctx, Resource.Mipmap.ic_launcher)!, null, [Names.Entry + "PROFILE_ICON"]);
		Tap(ctx, s, PasskeyActivity.SignIn, Names.Entry + "PENDING_INTENT", k);
		return s.Build()!;
	}

	/// <summary>Who's asking and for what, or null if it can't be trusted. A
	/// website's address counts only from a browser known by its signature.</summary>
	internal static PasskeyRequest? Read(Bundle? data, CallingAppInfo? app, bool bCreate)
	{
		if(data == null || app == null) return null;
		if(app.Origin != null && !Browsers.IsTrusted(app.PackageName)) return null;
		if(app.SigningInfo?.GetApkContentsSigners() is not { Length: > 0 } v) return null;
		return PasskeyRequest.Read(data.GetString(Names.RequestJson), bCreate, app.Origin, PasskeyRequest.AppOrigin(v[0].ToByteArray()!), app.PackageName, data.GetByteArray(Names.ClientDataHash));
	}
}

/// <summary>Opens over another app once a passkey suggestion is tapped, and
/// gives the answer to Android.</summary>
[Activity(Theme = "@style/Clear", Exported = false, ExcludeFromRecents = true, WindowSoftInputMode = SoftInput.AdjustResize,
	ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public sealed class PasskeyActivity : OverlayActivity
{
	internal const string What = "what", EntryId = "entry", PasskeyId = "passkey", Unlock = "unlock", SignIn = "sign-in", Create = "create";

	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		SetResult(Result.Canceled);
		if(Session.Files.Current == null || Build.VERSION.SdkInt < BuildVersionCodes.UpsideDownCake) Finish();
	}

	protected override void Start() => _ = StartAsync();

	private T? Extra<T>(string strName) where T : Java.Lang.Object => Intent?.GetParcelableExtra(strName) as T;

	private async Task StartAsync()
	{
		try
		{
			string? strWhat = Intent?.GetStringExtra(What);
			PasskeyRequest? q = null;
			string strPackage = "";
			if(strWhat == SignIn && Extra<GetCredentialRequest>(CredentialProviderService.ExtraGetCredentialRequest) is GetCredentialRequest g)
			{
				strPackage = g.CallingAppInfo.PackageName;
				q = g.CredentialOptions.Where(o => o.Type == Names.Type).Select(o => PasskeyService.Read(o.CredentialRetrievalData, g.CallingAppInfo, false)).FirstOrDefault(x => x != null);
			}
			else if(strWhat == Create && Extra<CreateCredentialRequest>(CredentialProviderService.ExtraCreateCredentialRequest) is CreateCredentialRequest c)
			{
				strPackage = c.CallingAppInfo.PackageName;
				if(c.Type == Names.Type) q = PasskeyService.Read(c.Data, c.CallingAppInfo, true);
			}
			if(strWhat != Unlock && q == null) { Say(T("Lockwren can’t use this passkey request.")); Finish(); return; }

			if(!await ReadyAsync(q?.RpId) || Session.Vault is not OpenVault v) { Finish(); return; }
			if(strWhat == Unlock)
			{
				if(Extra<BeginGetCredentialRequest>(CredentialProviderService.ExtraBeginGetCredentialRequest) is BeginGetCredentialRequest b) Give(CredentialProviderService.ExtraBeginGetCredentialResponse, PasskeyService.Offer(this, b));
				Finish();
			}
			else if(strWhat == SignIn) GiveSignIn(q!);
			else Ask(v, q!, strPackage);
		}
		catch(Exception ex) { Say(ex.Message); Finish(); }
	}

	private void Give(string strName, IParcelable p) => SetResult(Result.Ok, new Intent().PutExtra(strName, p));

	private void GiveSignIn(PasskeyRequest q)
	{
		string? strEntry = Intent?.GetStringExtra(EntryId), strPasskey = Intent?.GetStringExtra(PasskeyId);
		// Still there, and still this site's
		if(Session.Vaults.SelectMany(q.Find).FirstOrDefault(k => k.Entry.Uuid.ToHexString() == strEntry && k.CredentialId == strPasskey) is Passkey k)
		{
			var data = new Bundle();
			data.PutString(Names.SignInJson, q.Sign(k));
			Give(CredentialProviderService.ExtraGetCredentialResponse, new GetCredentialResponse(new Credential(Names.Type, data)));
		}
		else Say(T("This passkey isn’t in your file any more."));
		Finish();
	}

	private void Ask(OpenVault v, PasskeyRequest q, string strPackage)
	{
		if(Session.Vaults.Any(q.IsExcluded))
		{
			Run(async () =>
			{
				await AskAsync(T("You have a passkey for this already"), T("It’s in your file: {0}", q.RpId), T("OK"));
				SetResult(Result.Ok, new Intent().PutExtra(CredentialProviderService.ExtraCreateCredentialException, (Java.IO.ISerializable)new CreateCredentialException(Names.AlreadyHere, "")));
				Finish();
			});
			return;
		}
		string strFor = q.UserName.Length > 0 ? T("{0} on {1}", q.UserName, q.RpId) : q.RpId;
		if(q.App != null) strFor += "\n" + T("Asked for by {0}", LabelOf(strPackage));
		LinearLayout l = U.Column(4, U.Pad(SheetHead(T("Keep a passkey for this?"), strFor), 12, 0, 12, 10));
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
		foreach((OpenVault vHome, PwEntry pe) in Session.Vaults.SelectMany(x => q.Homes(x).Select(pe => (x, pe))).Take(5))
			Add(U.Item("key", T("Add it to {0}", LockwrenAutofill.Title(pe)), () => Run(() => KeepAsync(vHome, q, pe)), strNote: Passkey.HasPasskey(pe) ? T("Replaces the passkey that’s there") : OpenVault.User(pe)));
		Add(U.Item("plus", T("Make a new entry"), () => Run(() => KeepAsync(v, q, null))));
		Add(U.Pad(U.Column(0, U.Button(T("Cancel"), Ui.Kind.Plain, () => { CloseSheet(); Finish(); })), 12, 8, 12, 0));
		ShowSheet(U.Pad(l, 12, 10, 12, 0), Finish);
	}

	private string LabelOf(string strPackage)
	{
		try { return PackageManager!.GetApplicationLabel(PackageManager.GetApplicationInfo(strPackage, 0)); }
		catch(PackageManager.NameNotFoundException) { return strPackage; }
	}

	private bool m_bKeeping;

	private async Task KeepAsync(OpenVault v, PasskeyRequest q, PwEntry? pe)
	{
		if(m_bKeeping) return;
		m_bKeeping = true;
		CloseSheet();
		if(!Session.IsOpen(v)) { Finish(); return; }
		string strJson = q.Create(v, pe);
		await v.SaveAsync(); // If it can't be kept, the site isn't told there is one
		var data = new Bundle();
		data.PutString(Names.CreatedJson, strJson);
		Give(CredentialProviderService.ExtraCreateCredentialResponse, new CreateCredentialResponse(data));
		Say(v.SaveError == null ? T("Passkey saved") : T("Saved on this phone, but not in your file yet: {0}", v.SaveError));
		Finish();
	}
}
