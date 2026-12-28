using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using KeePassLib;
using KeePassLib.Collections;
using KeePassLib.Security;
using Lockwren.Services;
using static Android.Views.ViewGroup.LayoutParams;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

// An entry with everything it holds, its earlier versions, and what can be done with it
public sealed partial class MainActivity
{
	private const string Dots = "••••••••";

	private void ShowEntry(PwEntry pe)
	{
		if(Session.Vault is not OpenVault v) return;
		Fresh();
		m_entry = pe; m_fChanged = null;
		if(IsWide && m_entries != null) { m_entries.Current = pe; m_entries.NotifyDataSetChanged(); }
		bool bBin = v.IsRecycled(pe);
		string strTitle = OpenVault.Title(pe), strUser = OpenVault.User(pe), strUrl = OpenVault.Url(pe), strNotes = Secrets.Read(pe.Strings.GetSafe(PwDefs.NotesField));
		LinearLayout l = U.Column(0);
		void Add(View w) => l.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));

		// An empty field is shown too, so it's clear that it's there and empty
		(TextView Name, TextView Value) Field(string strName, string strValue, View? below = null, string? strNone = null, params View[] vButtons)
		{
			bool bNone = strValue.Length == 0;
			TextView n = U.Label(strName, 13, U.Subtle), t = U.Label(bNone ? strNone ?? T("None") : strValue, 17, bNone ? U.Subtle : null);
			LinearLayout row = U.Row(0, [Ui.Wide<View>(U.Column(2, n, t)), .. bNone ? [] : vButtons]);
			row.SetMinimumHeight(U.Dp(48));
			Add(U.Pad(below == null ? row : U.Column(8, row, below), 20, 10, 8, 10));
			Add(U.Rule());
			return (n, t);
		}
		View CopyButton(string strWhat, Func<string> f, bool bSecret = false) => U.IconButton("copy", T("Copy {0}", strWhat), () => Copy(f(), strWhat, bSecret), U.Link);

		string strWhere = pe.ParentGroup?.GetFullPath(" · ", false) ?? "";
		if(strWhere.Length == 0) strWhere = TitleOf(v.Database.RootGroup);
		Add(U.Pad(U.Row(16, U.Avatar(EntryIcon.For(v.Database, pe), strTitle, 56), Ui.Wide(U.Column(0, U.Heading(strTitle.Length > 0 ? strTitle : T("(no name)"), 26), U.Label(strWhere, 14, U.Subtle)))), 20, 8, 20, 14));

		Field(T("Username"), strUser, null, null, CopyButton(T("Username"), () => strUser));

		uint uBits = Secrets.EstimateBits(pe);
		if(pe.Strings.GetSafe(PwDefs.PasswordField).IsEmpty) Field(T("Password"), "");
		else
		{
			StrengthLevel level = PasswordStrength.Level(uBits);
			Color c = level >= StrengthLevel.Strong ? U.Good : level >= StrengthLevel.Fair ? U.Subtle : U.Warn;
			(View eye, Action<TextView> set) = Reveal(T("Password"), () => Secrets.ReadPassword(pe));
			(TextView name, TextView value) = Field("", Dots, U.Column(6, U.Bar(PasswordStrength.Fraction(uBits), c), U.Label(PasswordStrength.Describe(uBits) + " · " + N((long)uBits, "{0} bit", "{0} bits"), 13, c)), null,
				eye, U.IconButton("copy", T("Copy password"), () => CopyPassword(pe), U.Link));
			set(value);
			name.Text = T("Password");
		}

		if(Totp.FromEntry(pe) is TotpSettings totp)
		{
			ProgressBar bar = U.Bar(1, U.Link);
			(TextView name, TextView value) = Field("", " ", bar, null, U.IconButton("copy", T("Copy one-time code"), () => Copy(Totp.Generate(totp), T("One-time code"), true), U.Link));
			value.SetTextSize(Android.Util.ComplexUnitType.Sp, 26);
			void Tick()
			{
				if(m_entry != pe || Editing) return;
				int n = Totp.SecondsLeft(totp);
				value.Text = Totp.Format(Totp.Generate(totp));
				name.Text = N(n, "One-time code · {0} s left", "One-time code · {0} s left");
				U.SetBar(bar, (double)n / totp.Period, U.Link);
				m_timer.PostDelayed(Tick, 1000 - DateTime.UtcNow.Millisecond);
			}
			m_root.Post(Tick); // After the screen is up, which stops the timer
		}
		else Field(T("One-time code"), Totp.HasTotp(pe) ? T("Can't read this code's setup") : "");

		string strWeb = strUrl.Contains("://") ? strUrl : "https://" + strUrl;
		bool bWeb = BrowserUrl.Host(strUrl) != null;
		View open = U.IconButton("ext", T("Open website"), () => Run(() => { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(strWeb))); return Task.CompletedTask; }), U.Subtle);
		Field(T("Website"), strUrl, null, null, bWeb ? [open, CopyButton(T("Website"), () => strUrl)] : [CopyButton(T("Website"), () => strUrl)]);

		if(Passkey.FromEntry(pe) is Passkey k) Field(T("Passkey"), k.UserName.Length > 0 ? T("{0} on {1}", k.UserName, k.RelyingParty) : k.RelyingParty);

		Field(T("Notes"), strNotes, null, null, CopyButton(T("Notes"), () => strNotes)).Value.SetTextIsSelectable(true);
		Field(T("Tags"), string.Join(", ", pe.Tags));
		Field(T("Expires"), pe.Expires ? ShortDate(pe.ExpiryTime.ToLocalTime()) : "", null, T("Never"));

		foreach((string strKey, ProtectedString ps) in EntryDraft.CustomFields(pe))
		{
			string Read() => Secrets.Read(pe.Strings.GetSafe(strKey));
			if(!ps.IsProtected || ps.IsEmpty) { Field(strKey, Read(), null, null, CopyButton(strKey, Read)).Value.SetTextIsSelectable(true); continue; }
			(View eye, Action<TextView> set) = Reveal(strKey, Read);
			set(Field(strKey, Dots, null, null, eye, CopyButton(strKey, Read, true)).Value);
		}

		if(pe.Binaries.UCount == 0) Field(T("Attachments"), "");
		else
		{
			LinearLayout files = U.Column(0, U.Label(T("Attachments"), 13, U.Subtle));
			foreach((string strName, ProtectedBinary pb) in pe.Binaries.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase))
			{
				LinearLayout row = U.Row(0, Ui.Wide(U.Column(0, U.Label(strName, 17), U.Label(FormatSize(pb.Length), 14, U.Subtle))),
					U.IconButton("eye", T("Look at {0}", strName), () => ShowFile(strName, pb), U.Subtle), U.IconButton("download", T("Save a copy of {0}", strName), () => SaveFile(v, strName, pb), U.Link));
				row.SetMinimumHeight(U.Dp(52));
				files.AddView(row, new LinearLayout.LayoutParams(MatchParent, WrapContent));
			}
			Add(U.Pad(files, 20, 10, 8, 10));
			Add(U.Rule());
		}

		var lType = new List<string>();
		if(AutoTypeSequence.IsEnabled(pe))
		{
			string strSeq = AutoTypeSequence.For(pe);
			if(!AutoTypeSequence.IsDefault(strSeq)) lType.Add(string.IsNullOrWhiteSpace(pe.AutoType.DefaultSequence) ? T("Types {0} (set on its group)", strSeq) : T("Types {0}", strSeq));
			foreach(AutoTypeAssociation a in pe.AutoType.Associations) lType.Add(string.IsNullOrWhiteSpace(a.Sequence) ? T("In “{0}”", a.WindowName) : T("In “{0}”: types {1}", a.WindowName, a.Sequence));
		}
		else lType.Add(T("Off"));
		Field(T("Auto-type (on a computer)"), string.Join("\n", lType), null, T("The usual: username, Tab, password, Enter"));

		int nBefore = (int)pe.History.UCount;
		LinearLayout history = U.Row(12, Ui.Wide(U.Column(2, U.Label(T("History"), 13, U.Subtle), U.Label(nBefore == 0 ? T("No earlier versions yet") : N(nBefore, "{0} earlier version", "{0} earlier versions"), 17),
			U.Label(T("Created {0}, modified {1}", When(pe.CreationTime), When(pe.LastModificationTime)), 14, U.Subtle))));
		if(nBefore > 0)
		{
			var i = new ImageView(this); i.SetImageDrawable(U.Icon("right", 22, U.Subtle));
			history.AddView(i);
			history.Clickable = history.Focusable = true;
			Ui.AsButton(history);
			history.Click += (_, _) => ShowHistory(v, pe);
		}
		Add(U.Pad(history, 20, 12, 20, 20));

		LinearLayout top = U.Pad(U.Row(0, U.IconButton(IsWide ? "x" : "back", IsWide ? T("Close") : T("Back to the list"), ShowMain), Ui.Wide(new Space(this)), U.IconButton("dots", T("More"), () => EntryMenu(v, pe))), 8, 4, 8, 0);
		View bottom = bBin ? U.Row(12, Ui.Wide(U.Button(T("Delete for good"), Ui.Kind.Plain, () => DeleteEntry(v, pe), "trash")), Ui.Wide(U.Button(T("Restore"), Ui.Kind.Primary, () => RestoreEntry(v, pe), "undo")))
			: U.Row(12, Ui.Wide(U.Button(T("Edit"), Ui.Kind.Plain, () => ShowEdit(pe), "pencil")), Ui.Wide(U.Button(T("Copy password"), Ui.Kind.Primary, () => CopyPassword(pe), "key"), 1.6f));
		SetDetail(U.Column(0, top, Ui.Tall(Scroll(l)), U.Rule(), U.Pad(bottom, 16, 12, 16, 12)), ShowMain);
	}

	private static string When(DateTime dtUtc) { DateTime dt = dtUtc.ToLocalTime(); return ShortDate(dt) + " " + dt.ToString("t"); }

	/// <summary>A button that shows and hides a secret. Call the action with the text it's for.</summary>
	private (View Button, Action<TextView> Set) Reveal(string strWhat, Func<string> f)
	{
		TextView? value = null;
		bool bShown = false;
		ImageView eye = null!;
		void Show()
		{
			value!.Text = bShown ? f() : Dots;
			value.Typeface = bShown ? Typeface.Monospace : Typeface.Default;
			value.ContentDescription = bShown ? null : T("Hidden");
			value.SetTextIsSelectable(bShown);
			eye.ContentDescription = bShown ? T("Hide {0}", strWhat) : T("Show {0}", strWhat);
			eye.SetImageDrawable(U.Icon("eye", 24, bShown ? U.Link : U.Subtle));
		}
		eye = U.IconButton("eye", T("Show {0}", strWhat), () => { bShown = !bShown; Show(); }, U.Subtle);
		return (eye, t => { value = t; Show(); });
	}

	private void EntryMenu(OpenVault v, PwEntry pe)
	{
		LinearLayout l = U.Column(2);
		void Add(string strIcon, string str, Action f) => l.AddView(U.Item(strIcon, str, () => { CloseSheet(); f(); }), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		if(v.IsRecycled(pe)) Add("undo", T("Restore"), () => RestoreEntry(v, pe));
		else
		{
			Add("copy", T("Duplicate"), () =>
			{
				PwEntry peNew = v.Duplicate(pe);
				SaveThen(v, () => { RefreshList(); ShowEntry(peNew); });
				Say(Passkey.HasPasskey(pe) ? T("This is the copy. The passkey stays with the first one.") : T("This is the copy."));
			});
			Add("folder", T("Move to another group"), () => PickGroup(v, pe.ParentGroup, pg => { v.Move(pe, pg); SaveThen(v, () => { RefreshList(); ShowEntry(pe); }); }));
		}
		Add("history", T("History"), () => ShowHistory(v, pe));
		Add("trash", v.IsDeletePermanent(pe) ? T("Delete for good") : T("Delete"), () => DeleteEntry(v, pe));
		ShowSheet(U.Pad(l, 12, 0, 12, 0));
	}

	private void DeleteEntry(OpenVault v, PwEntry pe) => Run(async () =>
	{
		bool bGone = v.IsDeletePermanent(pe);
		string strText = !bGone ? T("It goes to the recycle bin.") : v.IsRecycled(pe) ? T("That can’t be undone.") : T("This file has no recycle bin, so it can’t be brought back.");
		if(await AskAsync(T("Delete {0}?", LockwrenAutofill.Title(pe)), strText, bGone ? T("Delete for good") : T("Delete"), T("Cancel")) != 0 || v != Session.Vault) return;
		v.Delete(pe);
		SaveThen(v, ShowMain);
	});

	private void RestoreEntry(OpenVault v, PwEntry pe)
	{
		PwGroup pg = v.Restore(pe);
		SaveThen(v, () => { RefreshList(); ShowEntry(pe); });
		Say(T("Restored to {0}", TitleOf(pg)));
	}

	// ---- Attachments -------------------------------------------------------------

	private static string FormatSize(long cb) => cb < 1024 ? N(cb, "{0} byte", "{0} bytes") : cb < 1024 * 1024 ? T("{0} KB", (cb / 1024.0).ToString("0.#")) : T("{0} MB", (cb / (1024.0 * 1024.0)).ToString("0.#"));

	/// <summary>Shows a picture or text here, so it needn't be given to another app.</summary>
	private void ShowFile(string strName, ProtectedBinary pb) => Run(async () =>
	{
		const int MaxText = 200_000, MaxSide = 2048;
		byte[] pbData = pb.ReadData();
		View? view = null;
		var o = new BitmapFactory.Options { InJustDecodeBounds = true };
		BitmapFactory.DecodeByteArray(pbData, 0, pbData.Length, o);
		if(o.OutWidth > 0 && o.OutHeight > 0)
		{
			o.InSampleSize = 1;
			while(Math.Max(o.OutWidth, o.OutHeight) / o.InSampleSize > MaxSide) o.InSampleSize *= 2;
			o.InJustDecodeBounds = false;
			if(await Task.Run(() => BitmapFactory.DecodeByteArray(pbData, 0, pbData.Length, o)) is Bitmap bmp)
			{
				var i = new ImageView(this) { ContentDescription = strName };
				i.SetAdjustViewBounds(true);
				i.SetImageBitmap(bmp);
				view = i;
			}
		}
		else if(pbData.Length <= MaxText)
		{
			try
			{
				string str = new UTF8Encoding(false, true).GetString(pbData);
				if(!str.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
				{
					TextView t = U.Label(str, 14);
					t.Typeface = Typeface.Monospace;
					t.SetTextIsSelectable(true);
					view = t;
				}
			}
			catch(DecoderFallbackException) { }
		}
		Array.Clear(pbData);
		if(view == null) { Say(T("Lockwren can show pictures and text. Save a copy to open this in another app.")); return; }
		ShowSheet(U.Pad(U.Column(12, U.Heading(strName, 19), view, U.Button(T("Close"), Ui.Kind.Plain, CloseSheet)), 20, 10, 20, 0));
	});

	private void SaveFile(OpenVault v, string strName, ProtectedBinary pb) => Run(async () =>
	{
		if(await AskAsync(T("Save a copy"), T("The copy isn’t encrypted: other apps and people with this phone can read it."), T("Choose where to keep it"), T("Cancel")) != 0) return;
		if(await PickAsync(Intent.ActionCreateDocument, SafeFileName(strName)) is not Android.Net.Uri uri || v != Session.Vault) return;
		byte[] pbData = pb.ReadData();
		try { await Task.Run(() => new PhoneFile(this, uri.ToString()!).Write(pbData)); }
		finally { Array.Clear(pbData); }
		Say(T("Saved"));
	});

	private static string SafeFileName(string str)
	{
		str = str.Replace('\\', '/');
		str = string.Concat(str[(str.LastIndexOf('/') + 1)..].Select(c => char.IsControl(c) || ":*?\"<>|".Contains(c) ? '_' : c)).Trim();
		return str.Length == 0 ? "file" : str.Length > 200 ? str[..200] : str;
	}

	// ---- History ---------------------------------------------------------------------

	private void ShowHistory(OpenVault v, PwEntry pe)
	{
		List<PwEntry> l = EntryHistory.Versions(pe);
		LinearLayout list = U.Column(0, U.Pad(U.Heading(T("History"), 21), 12, 0, 12, 8));
		if(l.Count == 1) list.AddView(U.Pad(U.Label(T("No earlier versions yet. Each time you save a change to this entry, the version before it is kept here."), 16, U.Subtle), 12, 0, 12, 12));
		else
			for(int i = 0; i < l.Count; ++i)
			{
				PwEntry pv = l[i];
				List<string> lChanged = i + 1 < l.Count ? EntryHistory.Changes(pv, l[i + 1]) : new();
				string strWhen = When(pv.LastModificationTime), strNote = lChanged.Count > 0 ? T("Changed: {0}", List(lChanged)) : "";
				if(i == 0) strNote = strNote.Length > 0 ? strWhen + " · " + strNote : strWhen;
				list.AddView(U.Item(i == 0 ? "check" : "history", i == 0 ? T("Current version") : strWhen, i == 0 ? CloseSheet : () => ShowVersion(v, pe, pv), bOn: i == 0, strNote: strNote.Length > 0 ? strNote : null), new LinearLayout.LayoutParams(MatchParent, WrapContent));
			}
		ShowSheet(U.Pad(list, 12, 10, 12, 0));
	}

	private void ShowVersion(OpenVault v, PwEntry pe, PwEntry pv)
	{
		LinearLayout l = U.Column(10, U.Heading(When(pv.LastModificationTime), 21));
		void Row(string strName, string strValue, params View[] vButtons)
		{
			if(strValue.Length == 0) return;
			l.AddView(U.Row(0, [Ui.Wide<View>(U.Column(0, U.Label(strName, 13, U.Subtle), U.Label(strValue, 16))), .. vButtons]), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		}
		void Secret(string strName, Func<string> f)
		{
			(View eye, Action<TextView> set) = Reveal(strName, f);
			TextView t = U.Label("", 16);
			set(t);
			l.AddView(U.Row(0, Ui.Wide(U.Column(0, U.Label(strName, 13, U.Subtle), t)), eye, U.IconButton("copy", T("Copy {0}", strName), () => Copy(f(), strName, true), U.Link)), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		}
		Row(T("Title"), OpenVault.Title(pv)); Row(T("Username"), OpenVault.User(pv));
		if(!pv.Strings.GetSafe(PwDefs.PasswordField).IsEmpty) Secret(T("Password"), () => Secrets.ReadPassword(pv));
		Row(T("Website"), OpenVault.Url(pv)); Row(T("Notes"), Secrets.Read(pv.Strings.GetSafe(PwDefs.NotesField))); Row(T("Tags"), string.Join(", ", pv.Tags));
		Row(T("Expires"), pv.Expires ? ShortDate(pv.ExpiryTime.ToLocalTime()) : T("Never"));
		foreach((string strKey, ProtectedString ps) in EntryDraft.CustomFields(pv)) if(ps.IsProtected) Secret(strKey, () => Secrets.Read(ps)); else Row(strKey, Secrets.Read(ps));
		if(Totp.HasTotp(pv)) Row(T("One-time code"), "✓");
		if(Passkey.FromEntry(pv) is Passkey k) Row(T("Passkey"), k.UserName.Length > 0 ? T("{0} on {1}", k.UserName, k.RelyingParty) : k.RelyingParty);
		Row(T("Attachments"), string.Join("\n", pv.Binaries.Select(kv => kv.Key).Order(StringComparer.CurrentCultureIgnoreCase)));
		l.AddView(U.Label(T("The version you have now is kept in its history, so you can switch back."), 14, U.Subtle));
		l.AddView(U.Row(12, Ui.Wide(U.Button(T("Back"), Ui.Kind.Plain, () => ShowHistory(v, pe))), Ui.Wide(U.Button(T("Restore this version"), Ui.Kind.Primary, () =>
		{
			CloseSheet();
			EntryHistory.Restore(pe, pv, v.Database);
			SaveThen(v, () => { RefreshList(); ShowEntry(pe); });
			Say(T("Restored"));
		}), 1.6f)), new LinearLayout.LayoutParams(MatchParent, WrapContent));
		ShowSheet(U.Pad(l, 24, 10, 24, 0));
	}
}
