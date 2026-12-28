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
	private protected async Task<bool> UnlockAsync(VaultInfo f, bool bFingerprint = true, string? strFor = null)
	{
		if(bFingerprint && Session.CanUseFingerprint(f))
		{
			try
			{
				Fingerprint.Host = this;
				Fingerprint.Purpose = strFor != null ? T("To fill in {0}", strFor) : f.Name;
				CompositeKey key = await QuickUnlock.UnlockAsync(Session.Files.CopyOf(f), 0);
				await WaitingAsync(() => Session.OpenAsync(f, () => key, Allow));
				return true;
			}
			catch(QuickUnlockCancelledException) { } // On to the master password
			catch(QuickUnlockException ex) { Say(ex.Message); }
			catch(InvalidCompositeKeyException) { QuickUnlock.Forget(Session.Files.CopyOf(f)); Say(T("The master password was changed somewhere else. Enter the new one.")); }
			finally { Fingerprint.Host = null; }
		}
		return await AskPasswordAsync(f, strFor);
	}

	private Task<bool> AskPasswordAsync(VaultInfo f, string? strFor)
	{
		var tcs = new TaskCompletionSource<bool>();
		Ui.Input box = U.PasswordBox(T("Master password"));
		TextView error = U.Label("", 15, U.Warn);
		error.Visibility = ViewStates.Gone;
		error.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
		TextView button = null!;
		bool bBusy = false;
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
				await Session.OpenAsync(f, () => key = Session.MakeKey(strPassword, f), Allow);
				CloseSheet();
				Remember(f, key!);
				tcs.TrySetResult(true);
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
		LinearLayout l = U.Column(14, SheetHead(T("Unlock Lockwren"), strFor != null ? T("To fill in {0}", strFor) : f.Name), box.View, error, button);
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

	/// <summary>Keeps the key for next time, if fingerprint unlock is on.</summary>
	private static void Remember(VaultInfo f, CompositeKey key)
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
	private bool Allow(KdfCost.Cost c)
	{
		var mi = new ActivityManager.MemoryInfo();
		((ActivityManager)GetSystemService(ActivityService)!).GetMemoryInfo(mi);
		if(c.Memory < (ulong)mi.TotalMem / 4 && c.Work < 100) return true;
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
	private protected (ListView List, View Search) EntryList(OpenVault v, List<PwEntry> first, Action<PwEntry> f)
	{
		List<PwEntry> all = v.Entries();
		var list = new ListView(this) { Divider = null };
		var adapter = new Entries(this, U, f, null) { Database = v.Database, Shown = first.Count > 0 ? first : all };
		list.Adapter = adapter;
		list.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, U.Dp(Math.Min(5, Math.Max(1, adapter.Shown.Count)) * 66));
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
		public PwDatabase? Database;
		public List<PwEntry> Shown = new();
		/// <summary>The one that's open beside the list.</summary>
		public PwEntry? Current;
		public override PwEntry this[int position] => Shown[position];
		public override int Count => Shown.Count;
		public override long GetItemId(int position) => position;

		private sealed class Row : Java.Lang.Object
		{
			public required FrameLayout Avatar; public required TextView Title, User; public ImageView? Key; public PwEntry? Entry;
		}

		public override View GetView(int position, View? convertView, ViewGroup? parent)
		{
			PwEntry pe = Shown[position];
			if(convertView?.Tag is not Row r)
			{
				TextView t = u.Label("", 16, null, true), s = u.Label("", 14, u.Subtle);
				foreach(TextView v in new[] { t, s }) { v.SetMaxLines(1); v.Ellipsize = Android.Text.TextUtils.TruncateAt.End; }
				var f = new FrameLayout(a) { ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants, LayoutParameters = new LinearLayout.LayoutParams(u.Dp(40), u.Dp(40)) };
				r = new Row { Avatar = f, Title = t, User = s };
				LinearLayout main = u.Pad(u.Row(14, f, Ui.Wide(u.Column(0, t, s))), 20, 10, 8, 10);
				main.SetMinimumHeight(u.Dp(64));
				main.Clickable = main.Focusable = true;
				var tv = new Android.Util.TypedValue();
				a.Theme!.ResolveAttribute(Android.Resource.Attribute.SelectableItemBackground, tv, true);
				main.SetBackgroundResource(tv.ResourceId);
				Row rr = r;
				main.Click += (_, _) => fOpen(rr.Entry!);
				LinearLayout l = u.Pad(u.Row(0, Ui.Wide(main)), 0, 0, 8, 0);
				if(fCopy != null) l.AddView(r.Key = u.IconButton("key", "", () => fCopy(rr.Entry!), u.Subtle));
				l.Tag = r;
				convertView = l;
			}
			r.Entry = pe;
			convertView!.Background = pe == Current ? new Android.Graphics.Drawables.ColorDrawable(u.Info) : null;
			string strTitle = OpenVault.Title(pe), strUser = OpenVault.User(pe);
			if(strTitle.Length == 0) strTitle = T("(no name)");
			r.Title.Text = strTitle;
			string? strWarn = !pe.Expires ? null : pe.ExpiryTime <= DateTime.UtcNow ? T("Expired") : OpenVault.IsExpiring(pe) ? N(Math.Max(1, (int)Math.Ceiling((pe.ExpiryTime - DateTime.UtcNow).TotalDays)), "Expires in {0} day", "Expires in {0} days") : null;
			var sb = new Android.Text.SpannableStringBuilder(strUser.Length > 0 ? strUser : strWarn == null ? T("No username") : "");
			if(strWarn != null)
			{
				if(sb.Length() > 0) sb.Append(" · ");
				int i = sb.Length();
				sb.Append(strWarn);
				sb.SetSpan(new Android.Text.Style.ForegroundColorSpan(u.Warn), i, sb.Length(), Android.Text.SpanTypes.ExclusiveExclusive);
			}
			r.User.TextFormatted = sb;
			u.FillAvatar(r.Avatar, Database != null ? EntryIcon.For(Database, pe) : null, strTitle, 40);
			if(r.Key != null) r.Key.ContentDescription = T("Copy password for {0}", strTitle);
			return convertView!;
		}
	}
}
