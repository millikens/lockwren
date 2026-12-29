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
	private const string Dots = "••••••••••";

	private void ShowEntry(PwEntry pe)
	{
		if(Session.VaultOf(pe) is not OpenVault v) return;
		Fresh();
		m_entry = m_last = pe; m_fChanged = null;
		if(IsWide && m_entries != null) { m_entries.Current = pe; m_entries.NotifyDataSetChanged(); }
		bool bBin = v.IsRecycled(pe);
		string strTitle = OpenVault.Title(pe), strUser = OpenVault.User(pe), strUrl = OpenVault.Url(pe), strNotes = OpenVault.Read(pe, PwDefs.NotesField);

		// The screen takes the entry's own color
		EntryIcon? icon = EntryIcon.For(v.Database, pe);
		EntryColors colors = U.ColorsFor(icon, strTitle);
		static Color C(int n) => Color.Rgb((n >> 16) & 0xFF, (n >> 8) & 0xFF, n & 0xFF);
		Color head = C(colors.Head), accent = C(colors.Accent), tint = C(colors.Tint);

		LinearLayout card = U.Pad(U.Column(0), 20, 6, 8, 14), rest = U.Pad(U.Column(0), 24, 14, 16, 20);
		card.Background = U.Round(U.Card, 28);
		card.Elevation = U.Dark ? 0 : U.Dp(6);
		static void Add(LinearLayout to, View w) => to.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		void Line(LinearLayout to) { if(to.ChildCount > 0) to.AddView(U.Rule(), new LinearLayout.LayoutParams(MatchParent, Math.Max(1, U.Dp(1))) { MarginEnd = U.Dp(8) }); }

		(TextView Name, TextView Value) Field(LinearLayout to, string strName, string strValue, View? below = null, params View[] vButtons)
		{
			bool bNone = strValue.Length == 0;
			TextView n = U.Label(strName, 13, U.Subtle), t = U.Label(bNone ? T("None") : strValue, 16, bNone ? U.Subtle : null);
			LinearLayout row = U.Row(0, [Ui.Wide<View>(U.Column(2, n, t)), .. bNone ? [] : vButtons]);
			row.SetMinimumHeight(U.Dp(48));
			Line(to);
			Add(to, U.Pad(below == null ? row : U.Column(4, row, below), 0, 11, 0, 11));
			return (n, t);
		}
		View CopyButton(string strWhat, Func<string> f, bool bSecret = false) => U.IconButton("copy", T("Copy {0}", strWhat), () => Copy(f(), strWhat, bSecret), accent);

		// What's empty is named together at the end, each to tap and fill in
		var lEmpty = new List<(string Name, Part Part)>();

		// ---- Signing in
		Field(card, T("Username"), strUser, null, CopyButton(T("Username"), () => strUser));

		bool bPassword = !pe.Strings.GetSafe(PwDefs.PasswordField).IsEmpty;
		if(!bPassword) Field(card, T("Password"), "");
		else
		{
			string strRaw = Secrets.ReadPassword(pe);
			bool bRef = FieldRefs.Has(strRaw); // Another entry's, as KeePass can have it
			uint uBits = bRef ? PasswordStrength.EstimateBits(OpenVault.Password(pe)) : Secrets.EstimateBits(pe);
			StrengthLevel level = PasswordStrength.Level(uBits);
			Color c = level >= StrengthLevel.Strong ? U.Good : level >= StrengthLevel.Fair ? U.Subtle : U.Warn;
			int nSteps = level switch { StrengthLevel.VeryStrong => 5, StrengthLevel.Strong => 4, StrengthLevel.Fair => 3, StrengthLevel.Weak => 2, _ => 1 };
			(View eye, Action<TextView> set) = Reveal(T("Password"), () => OpenVault.Password(pe), accent);
			LinearLayout strength = U.Pad(U.Column(6, U.Steps(nSteps, c),
				U.Label((level < StrengthLevel.Fair ? PasswordStrength.Describe(uBits) : PasswordStrength.ShortLabel(uBits)) + " · " + N((long)uBits, "{0} bit", "{0} bits"), 13, c)), 0, 0, 12, 0);
			if(bRef) strength.AddView(U.Label(FieldRefs.Source(pe, strRaw) is PwEntry peFrom ? T("Taken from “{0}”", LockwrenAutofill.Title(peFrom)) : FieldRefs.Has(OpenVault.Password(pe)) ? T("Refers to an entry that can’t be found") : T("Taken from another entry"), 13, U.Subtle));
			set(Field(card, T("Password"), Dots, strength, eye, U.IconButton("copy", T("Copy password"), () => CopyPassword(pe), accent)).Value);
		}

		if(Totp.FromEntry(pe) is TotpSettings totp)
		{
			TextView value = U.Label("", 32, accent, true);
			value.FontFeatureSettings = "tnum"; // Digits of one width, so nothing moves
			value.SetSingleLine(true);
			var ring = new Ring(this, U.Dp(4), U.Dp(15), U.Card, accent, U.Text) { LayoutParameters = new LinearLayout.LayoutParams(U.Dp(48), U.Dp(48)) };
			LinearLayout code = U.Pad(U.Row(12, Ui.Wide(U.Column(0, U.Label(T("One-time code"), 13), value)), ring), 16, 12, 16, 12);
			U.Tap(code, tint, 20, () => Copy(Totp.Generate(totp), T("One-time code"), true));
			code.TooltipText = T("Copy one-time code");
			card.AddView(code, new LinearLayout.LayoutParams(MatchParent, WrapContent) { TopMargin = U.Dp(4), MarginEnd = U.Dp(12) });
			void Tick()
			{
				if(m_entry != pe || Editing) return;
				int n = Totp.SecondsLeft(totp);
				value.Text = Totp.Format(Totp.Generate(totp));
				ring.Set(n, totp.Period);
				ring.ContentDescription = N(n, "{0} second left", "{0} seconds left");
				m_timer.PostDelayed(Tick, 1000 - DateTime.UtcNow.Millisecond);
			}
			m_root.Post(Tick); // After the screen is up, which stops the timer
		}
		else if(Totp.HasTotp(pe)) Field(card, T("One-time code"), T("Can't read this code's setup"));
		else lEmpty.Add((T("One-time code"), Part.Code));

		// ---- Everything else
		if(strUrl.Length == 0) lEmpty.Add((T("Website"), Part.Website));
		else
		{
			string strWeb = strUrl.Contains("://") ? strUrl : "https://" + strUrl;
			View open = U.IconButton("ext", T("Open website"), () => Run(() => { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(strWeb))); return Task.CompletedTask; }), U.Subtle);
			Field(rest, T("Website"), strUrl, null, BrowserUrl.Host(strUrl) != null ? [open, CopyButton(T("Website"), () => strUrl)] : [CopyButton(T("Website"), () => strUrl)]);
		}

		if(Passkey.FromEntry(pe) is Passkey k)
		{
			var i = new ImageView(this) { LayoutParameters = new LinearLayout.LayoutParams(U.Dp(48), U.Dp(48)) };
			i.SetImageDrawable(U.Icon("finger", 24, accent));
			i.SetScaleType(ImageView.ScaleType.Center);
			Field(rest, T("Passkey"), k.UserName.Length > 0 ? T("{0} on {1}", k.UserName, k.RelyingParty) : k.RelyingParty, null, i);
		}

		foreach((string strKey, ProtectedString ps) in EntryDraft.CustomFields(pe))
		{
			string Read() => OpenVault.Read(pe, strKey);
			if(ps.IsEmpty) { lEmpty.Add((strKey, Part.Fields)); continue; }
			if(!ps.IsProtected) { Field(rest, strKey, Read(), null, CopyButton(strKey, Read)).Value.SetTextIsSelectable(true); continue; }
			(View eye, Action<TextView> set) = Reveal(strKey, Read, accent);
			set(Field(rest, strKey, Dots, null, eye, CopyButton(strKey, Read, true)).Value);
		}

		if(strNotes.Length > 0) Field(rest, T("Notes"), strNotes, null, CopyButton(T("Notes"), () => strNotes)).Value.SetTextIsSelectable(true);
		else lEmpty.Add((T("Notes"), Part.Notes));
		if(pe.Tags.Count > 0) Field(rest, T("Tags"), string.Join(", ", pe.Tags));
		else lEmpty.Add((T("Tags"), Part.Tags));
		if(pe.Expires)
		{
			TextView t = Field(rest, T("Expires"), ShortDate(pe.ExpiryTime.ToLocalTime())).Value;
			if(pe.ExpiryTime <= DateTime.UtcNow || OpenVault.IsExpiring(pe)) t.SetTextColor(U.Warn);
		}
		else lEmpty.Add((T("Expiry date"), Part.Expires));

		foreach((string strName, ProtectedBinary pb) in pe.Binaries.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase))
			Field(rest, T("Attachment · {0}", FormatSize(pb.Length)), strName, null, U.IconButton("eye", T("Look at {0}", strName), () => ShowFile(strName, pb), U.Subtle), U.IconButton("download", T("Save a copy of {0}", strName), () => SaveFile(v, strName, pb), accent));
		if(pe.Binaries.UCount == 0) lEmpty.Add((T("Attachments"), Part.Files));

		var lType = new List<string>();
		if(AutoTypeSequence.IsEnabled(pe))
		{
			string strSeq = AutoTypeSequence.For(pe);
			if(!AutoTypeSequence.IsDefault(strSeq)) lType.Add(string.IsNullOrWhiteSpace(pe.AutoType.DefaultSequence) ? T("Types {0} (set on its group)", strSeq) : T("Types {0}", strSeq));
			foreach(AutoTypeAssociation a in pe.AutoType.Associations) lType.Add(string.IsNullOrWhiteSpace(a.Sequence) ? T("In “{0}”", a.WindowName) : T("In “{0}”: types {1}", a.WindowName, a.Sequence));
			if(lType.Count == 0) lType.Add(T("The usual: username, Tab, password, Enter"));
		}
		else lType.Add(T("Off"));
		Field(rest, T("Auto-type (on a computer)"), string.Join("\n", lType));

		int nBefore = (int)pe.History.UCount;
		LinearLayout history = U.Row(12, Ui.Wide(U.Column(2, U.Label(T("History"), 13, U.Subtle), U.Label(nBefore == 0 ? T("No earlier versions yet") : N(nBefore, "{0} earlier version", "{0} earlier versions"), 16),
			U.Label(T("Created {0}, modified {1}", When(pe.CreationTime), When(pe.LastModificationTime)), 14, U.Subtle))));
		if(nBefore > 0)
		{
			var i = new ImageView(this); i.SetImageDrawable(U.Icon("right", 22, U.Subtle));
			history.AddView(i);
			U.Tap(history, Color.Transparent, 12, () => ShowHistory(v, pe));
		}
		Line(rest);
		Add(rest, U.Pad(history, 0, 11, 12, 11));

		if(lEmpty.Count > 0)
		{
			LinearLayout l = U.Pad(U.Column(10, U.Label(T("Not filled in"), 13, U.Subtle)), 0, 14, 8, 0);
			if(bBin) Add(l, U.Label(List(lEmpty.Select(e => e.Name).ToList()), 16, U.Subtle)); // Restored first, then changed
			else
			{
				var flow = new Flow(this, U.Dp(8));
				foreach((string strName, Part part) in lEmpty)
				{
					var i = new ImageView(this); i.SetImageDrawable(U.Icon("plus", 18, accent));
					LinearLayout chip = U.Pad(U.Row(6, i, U.Label(strName, 15)), 14, 6, 18, 6);
					chip.SetMinimumHeight(U.Dp(48));
					chip.ContentDescription = T("Add {0}", strName);
					flow.AddView(U.Tap(chip, tint, 24, () => ShowEdit(pe, at: part)));
				}
				Add(l, flow);
			}
			Add(rest, l);
		}

		// ---- The top, and the card partly over it
		string strWhere = pe.ParentGroup?.GetFullPath(" · ", false) ?? "";
		if(strWhere.Length == 0) strWhere = TitleOf(v.Database.RootGroup);
		else if(Session.Vaults.Count > 1) strWhere = v.Name + " · " + strWhere;
		TextView name = U.Heading(strTitle.Length > 0 ? strTitle : T("(no name)"), 27);
		name.SetTextColor(Color.White);
		const int Over = 84;
		LinearLayout hero = U.Pad(U.Row(18, U.Badge(icon, strTitle, 72, head), Ui.Wide(U.Column(2, name, U.Label(strWhere, 15, Color.White)))), 24, 10, 24, Over + 24);
		hero.Background = Ui.Hero(head, U.Dp(36));
		LinearLayout body = U.Column(0, hero);
		body.AddView(card, new LinearLayout.LayoutParams(MatchParent, WrapContent) { TopMargin = -U.Dp(Over), LeftMargin = U.Dp(16), RightMargin = U.Dp(16) });
		Add(body, rest);

		LinearLayout top = U.Pad(U.Row(0, U.IconButton(IsWide ? "x" : "back", IsWide ? T("Close") : T("Back to the list"), ShowMain, Color.White), Ui.Wide(new Space(this))), 8, 4, 8, 0);
		if(!bBin) top.AddView(U.IconButton("pencil", T("Edit"), () => ShowEdit(pe), Color.White));
		top.AddView(U.IconButton("dots", T("More"), () => EntryMenu(v, pe), Color.White));
		top.SetBackgroundColor(head);

		View? bottom = bBin ? U.Row(12, Ui.Wide(U.Button(T("Delete for good"), Ui.Kind.Plain, () => DeleteEntry(v, pe), "trash")), Ui.Wide(U.Button(T("Restore"), Ui.Kind.Primary, () => RestoreEntry(v, pe), "undo")))
			: bPassword ? U.Column(0, U.Button(T("Copy password"), Ui.Kind.Primary, () => CopyPassword(pe), "key", 58, (accent, C(colors.OnAccent)), 29)) : null;
		LinearLayout all = U.Column(0, top, Ui.Tall(Scroll(body)));
		if(bottom != null) Add(all, U.Pad(bottom, 16, 10, 16, 14));
		SetDetail(all, ShowMain, top);
	}

	private static string When(DateTime dtUtc) { DateTime dt = dtUtc.ToLocalTime(); return ShortDate(dt) + " " + dt.ToString("t"); }

	/// <summary>A button that shows and hides a secret. Call the action with the text it's for.</summary>
	private (View Button, Action<TextView> Set) Reveal(string strWhat, Func<string> f, Color? on = null)
	{
		TextView? value = null;
		bool bShown = false;
		ImageView eye = null!;
		void Show()
		{
			if(bShown) value!.TextFormatted = Colored(f()); else value!.Text = Dots;
			value.LetterSpacing = bShown ? 0 : .1f;
			value.Typeface = bShown ? Typeface.Monospace : Typeface.Default;
			value.ContentDescription = bShown ? null : T("Hidden");
			value.SetTextIsSelectable(bShown);
			eye.ContentDescription = bShown ? T("Hide {0}", strWhat) : T("Show {0}", strWhat);
			eye.SetImageDrawable(U.Icon("eye", 24, bShown ? on ?? U.Link : U.Subtle));
		}
		eye = U.IconButton("eye", T("Show {0}", strWhat), () => { bShown = !bShown; Show(); }, U.Subtle);
		return (eye, t => { value = t; Show(); });
	}

	/// <summary>Numbers and symbols in colors, so that 0 and O or l and 1 look different.</summary>
	private SpannableString Colored(string str)
	{
		var sp = new SpannableString(str);
		for(int i = 0; i < str.Length; ++i)
			if(char.IsAscii(str[i]) && !char.IsAsciiLetter(str[i]) && str[i] > ' ')
				sp.SetSpan(new Android.Text.Style.ForegroundColorSpan(char.IsAsciiDigit(str[i]) ? U.Link : U.Warn), i, i + 1, SpanTypes.ExclusiveExclusive);
		return sp;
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
			Add("folder", T("Move to another group"), () => PickGroup([v], pe.ParentGroup, pg =>
			{
				if(pg == pe.ParentGroup) return;
				v.Move(pe, pg);
				SaveThen(v, () => { RefreshList(); ShowEntry(pe); });
				SayUndo(v, T("Moved “{0}” to {1}.", LockwrenAutofill.Title(pe), TitleOf(pg)));
			}));
			List<OpenVault> others = Session.Vaults.Where(x => x != v).ToList();
			if(others.Count > 0) Add("database", T("Copy to another database"), () => PickGroup(others, null, pg =>
			{
				if(Session.VaultOf(pg) is not OpenVault to || !Session.IsOpen(v)) return;
				PwEntry peNew = v.CopyTo(pe, to, pg);
				SaveThen(to, () => { RefreshList(); ShowEntry(peNew); });
				SayUndo(to, T("Copied “{0}” to {1}.", LockwrenAutofill.Title(pe), pg == to.Database.RootGroup ? to.Name : T("{0} in {1}", TitleOf(pg), to.Name)));
			}, null, T("Copy to another database")));
		}
		Add("history", T("History"), () => ShowHistory(v, pe));
		Add("trash", v.IsDeletePermanent(pe) ? T("Delete for good") : T("Delete"), () => DeleteEntry(v, pe));
		ShowSheet(U.Pad(l, 12, 0, 12, 0));
	}

	private void DeleteEntry(OpenVault v, PwEntry pe) => Run(async () =>
	{
		bool bGone = v.IsDeletePermanent(pe);
		string strText = !bGone ? T("It goes to the recycle bin.") : v.IsRecycled(pe) ? T("That can’t be undone.") : T("This file has no recycle bin, so it can’t be brought back.");
		if(await AskAsync(T("Delete {0}?", LockwrenAutofill.Title(pe)), strText, bGone ? T("Delete for good") : T("Delete"), T("Cancel")) != 0 || !Session.IsOpen(v)) return;
		v.Delete(pe);
		SaveThen(v, ShowMain);
		SayUndo(v, bGone ? T("Deleted “{0}”.", LockwrenAutofill.Title(pe)) : T("Moved “{0}” to the recycle bin.", LockwrenAutofill.Title(pe)));
	});

	private void RestoreEntry(OpenVault v, PwEntry pe)
	{
		PwGroup pg = v.Restore(pe);
		SaveThen(v, () => { RefreshList(); ShowEntry(pe); });
		SayUndo(v, T("Restored to {0}", TitleOf(pg)));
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
		if(await PickAsync(Intent.ActionCreateDocument, SafeFileName(strName)) is not Android.Net.Uri uri || !Session.IsOpen(v)) return;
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
