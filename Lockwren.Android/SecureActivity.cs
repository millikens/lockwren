using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using KeePassLib;
using KeePassLib.Keys;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>What Lockwren's screens share: nothing of them in screenshots or
/// the list of recent apps, panels, and unlocking.</summary>
public abstract class SecureActivity : Activity
{
	private protected Ui U = null!;
	private protected Sheet? m_sheet;

	protected override void AttachBaseContext(Context? @base)
	{
		base.AttachBaseContext(@base);
		// From Android 12 on, the phone does this for the whole app
		if(OperatingSystem.IsAndroidVersionAtLeast(31) || Session.Settings.Theme is not ("Light" or "Dark")) return;
		ApplyOverrideConfiguration(new Android.Content.Res.Configuration { UiMode = Session.Settings.Theme == "Dark" ? Android.Content.Res.UiMode.NightYes : Android.Content.Res.UiMode.NightNo });
	}

	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		Protect();
		U = new Ui(this);
	}

	/// <summary>Keeps this window out of screenshots, unless the user allows them.</summary>
	protected void Protect() => Window!.SetFlags(Session.Settings.ProtectFromCapture ? WindowManagerFlags.Secure : 0, WindowManagerFlags.Secure);

	public override void OnUserInteraction() { base.OnUserInteraction(); Session.Used(); }

	protected override void OnDestroy() { m_sheet?.Dismiss(); base.OnDestroy(); }

	private protected Sheet ShowSheet(View content, Action? fCancelled = null)
	{
		m_sheet?.Dismiss();
		var s = new Sheet(this, U, content);
		if(fCancelled != null) s.CancelEvent += (_, _) => fCancelled();
		m_sheet = s;
		s.Show();
		return s;
	}

	protected void CloseSheet() { m_sheet?.Dismiss(); m_sheet = null; }

	protected void Say(string str) => Toast.MakeText(this, str, ToastLength.Long)!.Show();

	/// <summary>Shows a message, or asks something, and gives the button chosen (0 is the first; -1 none).</summary>
	protected Task<int> AskAsync(string strTitle, string strText, params string[] vButtons)
	{
		var tcs = new TaskCompletionSource<int>();
		LinearLayout l = U.Pad(U.Column(8, U.Heading(strTitle, 21), U.Label(strText, 16, U.Subtle)), 24, 10, 24, 0);
		l.AddView(new Space(this), new LinearLayout.LayoutParams(1, U.Dp(6)));
		for(int i = 0; i < vButtons.Length; ++i)
		{
			int n = i;
			l.AddView(U.Button(vButtons[i], i == 0 ? Ui.Kind.Primary : Ui.Kind.Plain, () => { CloseSheet(); tcs.TrySetResult(n); }), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
		}
		ShowSheet(l, () => tcs.TrySetResult(-1));
		return tcs.Task;
	}

	/// <summary>Runs something from a button; whatever goes wrong is shown, not fatal.</summary>
	protected async void Run(Func<Task> f)
	{
		try { await f(); }
		catch(System.OperationCanceledException) { }
		catch(Exception ex) { if(!IsDestroyed) await AskAsync(T("That didn't work"), ex.Message, T("OK")); AfterError(); }
	}

	protected virtual void AfterError() { }

	private protected View SheetHead(string strTitle, string strText)
	{
		var bird = new ImageView(this) { Background = U.Round(Android.Graphics.Color.ParseColor("#0F6CBD"), 12), LayoutParameters = new LinearLayout.LayoutParams(U.Dp(44), U.Dp(44)) };
		bird.SetImageResource(Resource.Drawable.ic_bird);
		U.Pad(bird, 8, 8, 8, 8);
		LinearLayout l = U.Row(14, bird, Ui.Wide(U.Column(4, U.Heading(strTitle, 21), U.Label(strText, 15, U.Subtle))));
		l.SetGravity(GravityFlags.Top);
		return l;
	}

	// ---- Unlocking ---------------------------------------------------------

	/// <summary>Unlocks the current database, by fingerprint if that's set up
	/// and otherwise by the master password. False if the user gave up.</summary>
	/// <param name="strFor">What for, such as a website, or null.</param>
	/// <param name="bBeside">Beside those that are open, rather than in their place.</param>
	private protected async Task<bool> UnlockAsync(VaultInfo f, bool bFingerprint = true, string? strFor = null, bool bBeside = false)
	{
		Task Open(Func<CompositeKey> fKey) => bBeside ? Session.OpenBesideAsync(f, fKey, Allow) : Session.OpenAsync(f, fKey, Allow);
		if(bFingerprint && Session.CanUseFingerprint(f))
		{
			try
			{
				Fingerprint.Host = this;
				Fingerprint.Purpose = strFor != null ? T("To fill in {0}", strFor) : f.Name;
				CompositeKey key = await QuickUnlock.UnlockAsync(Session.Files.CopyOf(f), 0);
				await WaitingAsync(() => Open(() => key));
				return true;
			}
			catch(QuickUnlockCancelledException) { } // On to the master password
			catch(QuickUnlockException ex) { Say(ex.Message); }
			catch(InvalidCompositeKeyException) { QuickUnlock.Forget(Session.Files.CopyOf(f)); Say(T("The master password was changed somewhere else. Enter the new one.")); }
			finally { Fingerprint.Host = null; }
		}
		return await AskPasswordAsync(f, strFor, bBeside, Open);
	}

	private Task<bool> AskPasswordAsync(VaultInfo f, string? strFor, bool bBeside, Func<Func<CompositeKey>, Task> fOpen)
	{
		var tcs = new TaskCompletionSource<bool>();
		Ui.Input box = U.PasswordBox(T("Master password"));
		TextView error = U.Label("", 15, U.Warn);
		error.Visibility = ViewStates.Gone;
		error.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
		TextView button = null!;
		bool bBusy = false;
		// Beside another one: whether that one is to open it from now on, or
		// already does and may have an old password
		OpenVault? home = bBeside ? Session.Vault : null;
		OpensWith.Target? target = home != null ? Session.Targets().FirstOrDefault(t => t.File == f) : null;
		CheckBox? with = home != null && target == null && OpensWith.CanAdd(home, f, Session.Files.Files) ? U.Check(T("Open it with {0} from now on", home.Name), false) : null;
		async void Try()
		{
			if(bBusy) return;
			bBusy = true;
			error.Visibility = ViewStates.Gone;
			button.Text = T("Unlocking…");
			string strPassword = box.Text;
			try
			{
				CompositeKey? key = null;
				await fOpen(() => key = Session.MakeKey(strPassword, f));
				CloseSheet();
				if(key != null) Remember(f, key);
				tcs.TrySetResult(true);
				if(home == null || !Session.IsOpen(home) || strPassword.Length == 0) return;
				try { await KeepAsync(home, f, target, strPassword, with?.Checked == true); }
				catch(Exception ex) { Say(ex.Message); }
				return;
			}
			catch(System.OperationCanceledException) { tcs.TrySetResult(false); }
			catch(Exception ex)
			{
				error.Text = ex is InvalidCompositeKeyException ? f.KeyUri == null ? T("That's not the master password. If you use a key file as well, choose it below.") : T("The master password or the key file is wrong.") : ex.Message;
				error.Visibility = ViewStates.Visible;
				button.Text = T("Unlock");
				box.Box.SelectAll();
			}
			bBusy = false;
		}
		button = U.Button(T("Unlock"), Ui.Kind.Primary, Try);
		box.Box.ImeOptions = (Android.Views.InputMethods.ImeAction)((int)Android.Views.InputMethods.ImeAction.Done | (int)Android.Views.InputMethods.ImeFlags.NoPersonalizedLearning);
		box.Box.EditorAction += (_, a) => { a.Handled = true; Try(); };
		View head = home == null ? SheetHead(T("Unlock Lockwren"), strFor != null ? T("To fill in {0}", strFor) : f.Name) :
			SheetHead(T("Unlock {0}", f.Name), Session.Problems.GetValueOrDefault(f) ?? T("It's locked. Enter its master password to open it beside {0}.", home.Name));
		LinearLayout l = U.Column(14, head, box.View, error, button);
		if(with != null) l.AddView(U.Column(0, with, U.Label(T("Its master password is then kept in {0}, for this phone. Whoever opens {0} here gets into both.", home!.Name), 14, U.Subtle)), 3);
		if(this is MainActivity main)
		{
			TextView key = null!;
			key = U.Button(f.KeyName != null ? T("Key file: {0}", f.KeyName) : T("I also use a key file"), Ui.Kind.Text, () => Run(async () =>
			{
				if(await main.PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
				f.KeyName = PhoneFile.Keep(this, uri).Name;
				f.KeyUri = uri.ToString();
				key.Text = T("Key file: {0}", f.KeyName);
			}), "key", 48);
			l.AddView(key, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
		}
		ShowSheet(U.Pad(l, 24, 10, 24, 0), () => tcs.TrySetResult(false));
		U.ShowKeyboard(box.Box);
		return tcs.Task;
	}

	/// <summary>Writes into the first database how to open another one with it.</summary>
	private protected static async Task KeepAsync(OpenVault home, VaultInfo f, OpensWith.Target? target, string strPassword, bool bAdd)
	{
		if(target != null)
		{
			if(OpenVault.Password(target.Entry) == strPassword) return;
			home.Change(target.Entry, pe => home.Set(pe, PwDefs.PasswordField, strPassword));
		}
		else if(bAdd) OpensWith.Add(home, f, Session.VaultFor(f)?.Name ?? f.Name, strPassword, Session.Device);
		else return;
		await home.SaveAsync();
	}

	/// <summary>Keeps the key for next time, if fingerprint unlock is on.</summary>
	private protected static void Remember(VaultInfo f, CompositeKey key)
	{
		try { if(QuickUnlock.IsOn(Session.Settings)) QuickUnlock.Remember(Session.Files.CopyOf(f), key); }
		catch(Exception) { } // The master password works all the same
	}

	private protected async Task WaitingAsync(Func<Task> f, string? strText = null)
	{
		var bar = new ProgressBar(this) { Indeterminate = true };
		LinearLayout l = U.Pad(U.Row(16, bar, U.Label(strText ?? T("Unlocking…"), 17)), 24, 14, 24, 10);
		Sheet s = ShowSheet(l);
		s.SetCancelable(false);
		try { await f(); }
		finally { s.Dismiss(); if(m_sheet == s) m_sheet = null; }
	}

	/// <summary>A file can ask for more memory or time than a phone has, and
	/// unlocking can't be stopped once it's begun. Called off the UI's thread.</summary>
	private protected bool Allow(KdfCost.Cost c)
	{
		if(Session.IsUsual(c)) return true;
		var tcs = new TaskCompletionSource<bool>();
		RunOnUiThread(() => new AlertDialog.Builder(this).SetTitle(T("This could take a long time"))!
			.SetMessage(c.Memory > 0 ? T("This file asks for {0:N0} MB of memory to check the key, which may be more than this phone can give. Lockwren may close by itself.", c.Memory / (1024 * 1024))
				: T("This file asks for a lot of work to check the key. It could take minutes on a phone."))!
			.SetPositiveButton(T("Try anyway"), (_, _) => tcs.TrySetResult(true))!.SetNegativeButton(T("Cancel"), (_, _) => tcs.TrySetResult(false))!
			.SetCancelable(false)!.Show());
		return tcs.Task.GetAwaiter().GetResult();
	}

	// ---- Lists --------------------------------------------------------------

	/// <summary>A list to choose an entry from, with a search box below it.</summary>
	/// <param name="first">Shown before anything is typed, if there are any.</param>
	private protected (ListView List, View Search) EntryList(List<PwEntry> first, Action<PwEntry> f)
	{
		List<PwEntry> all = Session.Entries();
		var list = new ListView(this) { Divider = null };
		var adapter = new Entries(this, U, f, null) { Shown = first.Count > 0 ? first : all };
		list.Adapter = adapter;
		list.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, U.Dp(Math.Min(5, Math.Max(1, adapter.Shown.Count)) * 72));
		KeepScrolling(list);
		Ui.Input search = U.TextBox(T("Search all entries"));
		search.Box.TextChanged += (_, _) =>
		{
			string str = search.Text.Trim();
			adapter.Shown = str.Length > 0 ? all.Where(pe => OpenVault.Matches(pe, str)).ToList() : first.Count > 0 ? first : all;
			adapter.NotifyDataSetChanged();
		};
		return (list, search.View);
	}

	/// <summary>A panel scrolls too, and would take a list's own scrolling away.</summary>
	private protected static void KeepScrolling(AbsListView l)
	{
		l.NestedScrollingEnabled = true;
		l.Touch += (_, a) => { l.Parent?.RequestDisallowInterceptTouchEvent(true); a.Handled = false; };
	}

	private protected sealed class Entries(Activity a, Ui u, Action<PwEntry> fOpen, Action<PwEntry>? fCopy) : BaseAdapter<PwEntry>
	{
		private const double Picture = 48;
		public List<PwEntry> Shown = new();
		/// <summary>The one that's open beside the list.</summary>
		public PwEntry? Current;
		/// <summary>Those chosen to do something with together, or null if a tap opens one.</summary>
		public HashSet<PwEntry>? Picked;
		/// <summary>Called when one is held down.</summary>
		public Action<PwEntry>? Held;
		public override PwEntry this[int position] => Shown[position];
		public override int Count => Shown.Count;
		public override long GetItemId(int position) => position;

		private sealed class Row : Java.Lang.Object
		{
			public required FrameLayout Avatar; public required TextView Title, User; public required View Main; public ImageView? Key; public PwEntry? Entry; public bool On;
		}

		public override View GetView(int position, View? convertView, ViewGroup? parent)
		{
			PwEntry pe = Shown[position];
			if(convertView?.Tag is not Row r)
			{
				TextView t = u.Label("", 17, null, true), s = u.Label("", 14, u.Subtle);
				foreach(TextView v in new[] { t, s }) { v.SetMaxLines(1); v.Ellipsize = Android.Text.TextUtils.TruncateAt.End; }
				var f = new FrameLayout(a) { ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants, LayoutParameters = new LinearLayout.LayoutParams(u.Dp(Picture), u.Dp(Picture)) };
				LinearLayout main = u.Pad(u.Row(14, f, Ui.Wide(u.Column(1, t, s))), 10, 9, 6, 9);
				main.SetMinimumHeight(u.Dp(68));
				r = new Row { Avatar = f, Title = t, User = s, Main = main };
				Row rr = r;
				u.Tap(main, Android.Graphics.Color.Transparent, 20, () => fOpen(rr.Entry!));
				if(Held != null) main.LongClick += (_, e) => { Held(rr.Entry!); e.Handled = true; };
				LinearLayout l = u.Pad(u.Row(0, Ui.Wide(main)), 8, 2, 8, 2);
				if(fCopy != null) l.AddView(r.Key = u.IconButton("key", "", () => fCopy(rr.Entry!), u.Subtle));
				l.Tag = r;
				convertView = l;
			}
			r.Entry = pe;
			bool bPicked = Picked?.Contains(pe) == true;
			r.Main.Selected = bPicked;
			if(r.On != (bPicked || (Picked == null && pe == Current))) { r.On = !r.On; u.Recolor(r.Main, r.On ? u.Info : Android.Graphics.Color.Transparent, 20); }
			OpenVault? vault = Session.VaultOf(pe);
			string strTitle = OpenVault.Title(pe), strUser = OpenVault.User(pe);
			r.Title.Text = strTitle.Length > 0 ? strTitle : T("(no name)");
			string? strWarn = !pe.Expires ? null : pe.ExpiryTime <= DateTime.UtcNow ? T("Expired") : OpenVault.IsExpiring(pe) ? N(Math.Max(1, (int)Math.Ceiling((pe.ExpiryTime - DateTime.UtcNow).TotalDays)), "Expires in {0} day", "Expires in {0} days") : null;
			var sb = new Android.Text.SpannableStringBuilder(strUser.Length > 0 ? strUser : strWarn == null ? T("No username") : "");
			void Append(string str, Android.Graphics.Color c)
			{
				if(sb.Length() > 0) sb.Append(" · ");
				int i = sb.Length();
				sb.Append(str);
				sb.SetSpan(new Android.Text.Style.ForegroundColorSpan(c), i, sb.Length(), Android.Text.SpanTypes.ExclusiveExclusive);
			}
			if(strWarn != null) Append(strWarn, u.Warn);
			if(vault != null && Session.HasSeveral) Append(vault.Name, u.Link);
			r.User.TextFormatted = sb;
			if(bPicked) u.FillCheck(r.Avatar, Picture);
			else u.FillAvatar(r.Avatar, vault != null ? EntryIcon.For(vault.Database, pe) : null, strTitle, Picture);
			if(r.Key != null) r.Key.Visibility = Picked != null ? ViewStates.Invisible : ViewStates.Visible;
			if(r.Key != null) r.Key.ContentDescription = T("Copy password for {0}", r.Title.Text);
			return convertView!;
		}
	}
}
