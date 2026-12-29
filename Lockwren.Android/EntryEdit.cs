using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;
using static Android.Views.ViewGroup.LayoutParams;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

// Making and changing an entry: every field is on the screen, none behind a button
public sealed partial class MainActivity
{
	private const int MaxAttachment = 64 * 1024 * 1024; // As on the desktop
	private static readonly EasyPassword.Options g_random = new();
	private static int g_nWords = 6;

	/// <summary>Part of the edit screen, to start at.</summary>
	private enum Part { None, Website, Code, Notes, Tags, Expires, Fields, Files }

	/// <param name="code">A one-time code to put in, scanned with the camera app.</param>
	private void ShowEdit(PwEntry? pe, TotpSettings? code = null, string strTitle = "", string strUser = "", Part at = Part.None)
	{
		// A new one goes to the group that's shown, or else into the first database
		if((pe != null ? Session.VaultOf(pe) : m_show == Show.Group ? Session.VaultOf(m_group) ?? Session.Vault : Session.Vault) is not OpenVault v) return;
		Fresh();
		string strFirst = pe == null ? EasyPassword.Words() : "";
		var d = new EntryDraft(pe, (m_show == Show.Group ? m_group : null) ?? v.Database.RootGroup);
		if(pe == null) { d.Password = strFirst; d.Title = strTitle; d.User = strUser; }
		if(code != null) d.SetCode(code);
		const InputTypes Sentence = InputTypes.ClassText | InputTypes.TextFlagCapSentences;

		Ui.Input Bind(Ui.Input i, Action<string> f) { i.Box.TextChanged += (_, _) => f(i.Text); return i; }
		static void Put2(LinearLayout to, View w) => to.AddView(w, new LinearLayout.LayoutParams(MatchParent, WrapContent));
		LinearLayout rest = U.Pad(U.Column(12), 16, 16, 16, 32);
		void Add(View w) => Put2(rest, w);
		LinearLayout Section(params View[] w) { LinearLayout l = U.Pad(U.Column(16, w), 18, 16, 18, 18); l.Background = U.Round(U.Panel, 24); Add(l); return l; }
		TextView H(string str) => U.Pad(U.Heading(str, 17), 6, 10, 6, 0);

		// ---- The top: the picture and the name, in the entry's own color
		Color head = U.Head;
		var avatar = new FrameLayout(this) { LayoutParameters = new LinearLayout.LayoutParams(U.Dp(72), U.Dp(72)), Clickable = true, Focusable = true, ContentDescription = T("Change the icon") };
		Ui.AsButton(avatar);
		TextView shown = U.Label("", 27, Color.White, true);
		shown.SetMaxLines(2); shown.Ellipsize = TextUtils.TruncateAt.End;
		LinearLayout hero = null!, top = null!;
		TextView save = null!;
		EntryIcon? Picture() => d.Icon == EntryDraft.Change.Set ? EntryIcon.Load(d.NewIcon) :
			d.Icon == EntryDraft.Change.None && pe != null && !pe.CustomIconUuid.IsZero ? EntryIcon.For(v.Database, pe) : EntryIcon.For(d.Title, d.Url);
		void DrawIcon()
		{
			avatar.RemoveAllViews();
			avatar.AddView(U.Badge(Picture(), d.Title, 72, head), new FrameLayout.LayoutParams(MatchParent, MatchParent));
			shown.Text = d.Title.Trim().Length > 0 ? d.Title : T("(no name)");
		}
		// Not at each letter that's typed: the colors would flicker
		void Tint()
		{
			EntryIcon? icon = Picture();
			if(icon != null || d.Title.Trim().Length > 0) { int n = U.ColorsFor(icon, d.Title).Head; head = Color.Rgb((n >> 16) & 0xFF, (n >> 8) & 0xFF, n & 0xFF); }
			else head = U.Head;
			hero.Background = Ui.Hero(head, U.Dp(36));
			top.SetBackgroundColor(head);
			save.SetTextColor(head);
			DrawIcon();
		}
		avatar.Click += (_, _) => IconMenu(d, Tint);
		Ui.Input name = Bind(U.TextBox(T("Name"), d.Title, Sentence), s => { d.Title = s; DrawIcon(); });

		// ---- Password
		bool bSaid = pe == null;
		int nKind = pe == null ? 0 : -1; // None is chosen yet for a password there is
		Ui.Input pass = null!;
		void Make() { pass.Text = nKind switch { 1 => EasyPassword.RealWords(g_nWords), 2 => EasyPassword.Random(g_random), _ => EasyPassword.Words() }; if(!bSaid) { bSaid = true; Say(T("The new password isn’t used until you save.")); } }
		ImageView again = U.IconButton("refresh", T("Make another password"), Make, U.Link);
		pass = pe == null ? U.TextBox(T("Password"), d.Password, bPassword: true, vAfter: again) : U.PasswordBox(T("Password"), d.Password, again);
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
		Bind(pass, s => { d.Password = s; Rate(); });
		Rate();
		LinearLayout random = RandomOptions(Make), words = WordOptions(Make);
		var kinds = new Flow(this, U.Dp(8));
		void DrawKinds()
		{
			for(int i = 0; i < kinds.ChildCount; ++i)
			{
				bool bOn = i == nKind;
				var t = (TextView)kinds.GetChildAt(i)!;
				U.Recolor(t, bOn ? U.Brand : U.Back, 24);
				t.SetTextColor(bOn ? U.OnBrand : U.Text);
				t.Selected = bOn;
			}
			words.Visibility = nKind == 1 ? ViewStates.Visible : ViewStates.Gone;
			random.Visibility = nKind == 2 ? ViewStates.Visible : ViewStates.Gone;
		}
		foreach((string strKind, int n) in new[] { (T("Easy to type"), 0), (T("Real words"), 1), (T("Random"), 2) })
		{
			TextView t = U.Pad(U.Label(strKind, 15), 16, 0, 16, 0);
			t.Gravity = GravityFlags.Center;
			t.SetMinHeight(U.Dp(48));
			kinds.AddView(U.Tap(t, U.Back, 24, () => { nKind = n; DrawKinds(); Make(); }));
		}
		DrawKinds();
		LinearLayout gen = U.Pad(U.Column(10, U.Row(8, Ui.Wide(U.Label(T("Make a password for me"), 14)), strength), bar, kinds, words, random), 16, 14, 16, 14);
		gen.Background = U.Round(U.Dark ? U.Back : U.Panel, 20);

		if(FieldRefs.Has(d.Password)) pass.View.AddView(U.Label(T("This password is taken from another entry. A new one here takes the place of that link."), 14, U.Subtle));
		LinearLayout card = U.Pad(U.Column(16, name.View, Bind(U.TextBox(T("Username"), d.User, InputTypes.ClassText | InputTypes.TextVariationEmailAddress), s => d.User = s).View, pass.View, gen), 18, 18, 18, 18);
		card.Background = U.Round(U.Card, 28);
		card.Elevation = U.Dark ? 0 : U.Dp(6);

		Ui.Input web = Bind(U.TextBox(T("Website"), d.Url, InputTypes.ClassText | InputTypes.TextVariationUri), s => { d.Url = s; DrawIcon(); });

		// ---- One-time code
		Ui.Input otp = U.TextBox(T("One-time code: setup key or otpauth:// address"));
		TextView otpNote = U.Label("", 14, U.Subtle), otpRemove = null!;
		void DrawCode()
		{
			otpNote.Text = d.HasCode ? d.Code == EntryDraft.Change.Set ? T("A new code is set up when you save.") : T("Set up already. Type a new key to replace it.") :
				T("Or scan the QR code with the phone’s camera app and open it with Lockwren.");
			otpRemove.Visibility = d.HasCode ? ViewStates.Visible : ViewStates.Gone;
		}
		otpRemove = U.Button(T("Remove"), Ui.Kind.Text, () => { otp.Text = ""; d.SetCode(null); DrawCode(); }, "trash", 44);
		DrawCode();
		Section(web.View, U.Column(4, otp.View, U.Row(8, Ui.Wide(otpNote), otpRemove)));

		Ui.Input notes = Bind(U.TextBox(T("Notes"), d.Notes, bLines: true), s => d.Notes = s), tags = Bind(U.TextBox(T("Tags, with commas between them"), d.Tags), s => d.Tags = s);
		Section(notes.View, tags.View);

		// ---- Expiry and group
		View Choice(string strName, string strIcon, Func<string> f, Action<Action> fClick)
		{
			TextView t = U.Label(f(), 17);
			var i = new ImageView(this); i.SetImageDrawable(U.Icon(strIcon, 22, U.Subtle));
			var ch = new ImageView(this); ch.SetImageDrawable(U.Icon("chev", 20, U.Subtle));
			LinearLayout l = U.Pad(U.Row(12, i, Ui.Wide(t), ch), 16, 12, 12, 12);
			l.SetMinimumHeight(U.Dp(52));
			l.Background = U.Round(U.Back, 14, U.Subtle);
			l.Clickable = l.Focusable = true;
			Ui.AsButton(l);
			l.Click += (_, _) => fClick(() => t.Text = f());
			return U.Column(6, U.Label(strName, 14, U.Subtle), l);
		}
		View expires, hFields, hFiles;
		expires = Choice(T("Expires"), "clock", () => d.Expires is DateTime dt ? ShortDate(dt) : T("Never"), fSet =>
		{
			DateTime dt = d.Expires ?? DateTime.Today.AddYears(1);
			var pick = new DatePickerDialog(this, (_, a) => { d.Expires = a.Date.Date; fSet(); }, dt.Year, dt.Month - 1, dt.Day);
			pick.SetButton((int)DialogButtonType.Neutral, T("Never"), (_, _) => { d.Expires = null; fSet(); });
			pick.Show();
		});
		// A new one can go into any open database
		string GroupText() => pe == null && Session.Vaults.Count > 1 && d.Group.ParentGroup != null && Session.VaultOf(d.Group) is OpenVault x ? T("{0} in {1}", TitleOf(d.Group), x.Name) : TitleOf(d.Group);
		Section(expires, Choice(T("Group"), "folder", GroupText, fSet => PickGroup(pe == null ? Session.Vaults : [v], d.Group, pg => { d.Group = pg; fSet(); })));

		// ---- Fields of the user's own
		Add(hFields = H(T("Custom fields")));
		LinearLayout fields = U.Column(14);
		void AddField(DraftField f, bool bNew)
		{
			LinearLayout row = null!;
			Ui.Input key = Bind(U.TextBox(T("Name of the field"), f.Name, Sentence, vAfter: U.IconButton("trash", T("Remove this field"), () => { d.Fields.Remove(f); fields.RemoveView(row); }, U.Subtle)), s => f.Name = s);
			var host = new FrameLayout(this);
			void Value(bool bShow = false)
			{
				Put(host, null);
				if(f.Hidden && !bShow && f.Value.Contains('\n'))
				{
					// A hidden box has one line only
					host.AddView(U.Button(T("Show the value to change it"), Ui.Kind.Text, () => Value(true), "eye", 48), new FrameLayout.LayoutParams(MatchParent, WrapContent));
					return;
				}
				Ui.Input val = Bind(f.Hidden && !bShow ? U.PasswordBox(T("Value"), f.Value) : U.TextBox(T("Value"), f.Value, bLines: true), s => f.Value = s);
				host.AddView(val.View, new FrameLayout.LayoutParams(MatchParent, WrapContent));
			}
			Value();
			row = U.Pad(U.Column(8, key.View, host, U.Check(T("Hide the value"), f.Hidden, b => { f.Hidden = b; Value(); })), 18, 14, 18, 8);
			row.Background = U.Round(U.Panel, 24);
			fields.AddView(row, new LinearLayout.LayoutParams(MatchParent, WrapContent));
			if(bNew) U.ShowKeyboard(key.Box);
		}
		foreach(DraftField f in d.Fields) AddField(f, false);
		Add(fields);
		Add(U.Button(T("Add a field"), Ui.Kind.Plain, () => { var f = new DraftField(); d.Fields.Add(f); AddField(f, true); }, "plus", 48));

		// ---- Attachments
		Add(hFiles = H(T("Attachments")));
		LinearLayout files = U.Column(4);
		void DrawFiles()
		{
			files.RemoveAllViews();
			foreach((string strName, ProtectedBinary pb) in d.Files.ToList())
				files.AddView(U.Row(0, Ui.Wide(U.Column(0, U.Label(strName, 16), U.Label(FormatSize(pb.Length), 14, U.Subtle))), U.IconButton("trash", T("Remove {0}", strName), () => { d.Files.RemoveAll(x => x.Name == strName); DrawFiles(); }, U.Subtle)), new LinearLayout.LayoutParams(MatchParent, WrapContent));
			files.Visibility = d.Files.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
		}
		DrawFiles();
		Add(files);
		Add(U.Button(T("Attach a file"), Ui.Kind.Plain, () => Run(async () =>
		{
			if(await PickAsync(Intent.ActionOpenDocument) is not Android.Net.Uri uri) return;
			string strName = PhoneFile.NameOf(this, uri);
			byte[] pb = await Task.Run(() => new PhoneFile(this, uri.ToString()!).Read(MaxAttachment));
			d.AddFile(SafeFileName(strName), pb);
			Array.Clear(pb);
			DrawFiles();
		}), "clip", 48));

		Add(H(T("Auto-type (on a computer)")));
		Section(U.Column(4, Bind(U.TextBox(T("What Lockwren types; empty for the usual"), d.AutoType), s => d.AutoType = s).View, U.Label(AutoTypeSequence.Default, 13, U.Subtle)));

		// ---- Leaving and saving
		m_fChanged = () => otp.Text.Trim().Length > 0 || d.IsChanged(strFirst);
		void Back() => Leave(() => { m_fChanged = null; if(pe != null && Session.IsOpen(v)) ShowEntry(pe); else ShowMain(); });
		void Save()
		{
			if(otp.Text.Trim().Length > 0)
			{
				if(Totp.Parse(otp.Text.Trim(), out string? strWrong) is not TotpSettings t) { otp.Box.Error = strWrong; otp.Box.RequestFocus(); return; }
				d.SetCode(t);
			}
			if(d.Check() is string strError)
			{
				if(pe == null && d.Title.Trim().Length == 0) { name.Box.Error = strError; name.Box.RequestFocus(); }
				else Run(() => AskAsync(T("One thing first"), strError, T("OK")));
				return;
			}
			if(pe != null && !d.IsChanged()) { m_fChanged = null; ShowEntry(pe); return; } // Nothing for the history
			OpenVault to = Session.VaultOf(d.Group) ?? v;
			PwEntry peNew = d.Save(to);
			m_fChanged = null;
			SaveThen(to, () => { Say(T("Saved")); RefreshList(); ShowEntry(peNew); });
		}
		m_entry = pe;
		TextView title = U.Heading(pe == null ? T("New entry") : T("Edit"), 20);
		title.SetTextColor(Color.White);
		save = U.Button(T("Save"), Ui.Kind.Primary, Save, null, 48, (Color.White, head), 24);
		U.Pad(save, 24, 8, 24, 8);
		top = U.Pad(U.Row(0, U.IconButton("x", T("Cancel"), Back, Color.White), Ui.Wide(title), save), 8, 8, 16, 12); // The page scrolls under it
		const int Over = 48;
		hero = U.Pad(U.Row(18, avatar, Ui.Wide(U.Column(2, shown, U.Label(T("Tap the picture to change it"), 14, Color.White)))), 24, 4, 24, Over + 20);
		LinearLayout body = U.Column(0, hero);
		body.AddView(card, new LinearLayout.LayoutParams(MatchParent, WrapContent) { TopMargin = -U.Dp(Over), LeftMargin = U.Dp(16), RightMargin = U.Dp(16) });
		Put2(body, rest);
		Tint();
		name.Box.FocusChange += (_, a) => { if(!a.HasFocus) Tint(); };
		web.Box.FocusChange += (_, a) => { if(!a.HasFocus) Tint(); };
		ScrollView scroll = Scroll(body);
		SetDetail(U.Column(0, top, Ui.Tall(scroll)), Back, top);
		if(pe == null && d.Title.Length == 0) U.ShowKeyboard(name.Box);
		if(at switch { Part.Website => web, Part.Code => otp, Part.Notes => notes, Part.Tags => tags, _ => null } is Ui.Input i) U.ShowKeyboard(i.Box);
		else if(at switch { Part.Expires => expires, Part.Fields => hFields, Part.Files => hFiles, _ => null } is View w)
			scroll.Post(() =>
			{
				var rc = new Android.Graphics.Rect();
				w.GetDrawingRect(rc);
				scroll.OffsetDescendantRectToMyCoords(w, rc);
				scroll.SmoothScrollTo(0, Math.Max(0, rc.Top - U.Dp(16)));
			});
	}

	private LinearLayout WordOptions(Action fMake)
	{
		TextView count = U.Label("", 14);
		var bar = new SeekBar(this) { Min = EasyPassword.FewestWords, Max = EasyPassword.MostWords, Progress = g_nWords, ContentDescription = T("Number of words") };
		bar.SetPadding(U.Dp(12), U.Dp(12), U.Dp(12), U.Dp(12));
		void Draw() => count.Text = N(g_nWords, "{0} word and a number", "{0} words and a number");
		Draw();
		bar.ProgressChanged += (_, a) => { if(!a.FromUser) return; g_nWords = a.Progress; Draw(); };
		bar.StopTrackingTouch += (_, _) => fMake();
		return U.Column(2, count, bar, U.Label(T("English words, to read out or remember"), 14, U.Subtle));
	}

	private LinearLayout RandomOptions(Action fMake)
	{
		TextView length = U.Label("", 14);
		var bar = new SeekBar(this) { Min = 6, Max = 64, Progress = g_random.Length, ContentDescription = T("Length") };
		bar.SetPadding(U.Dp(12), U.Dp(12), U.Dp(12), U.Dp(12));
		void Draw() => length.Text = N(g_random.Length, "{0} character", "{0} characters");
		Draw();
		bar.ProgressChanged += (_, a) => { if(!a.FromUser) return; g_random.Length = a.Progress; Draw(); };
		bar.StopTrackingTouch += (_, _) => fMake();
		CheckBox C(string str, bool b, Action<bool> f) => Ui.Wide(U.Check(str, b, x => { f(x); fMake(); }));
		return U.Column(2, length, bar,
			U.Row(0, C("A–Z", g_random.Upper, b => g_random.Upper = b), C("a–z", g_random.Lower, b => g_random.Lower = b)),
			U.Row(0, C("0–9", g_random.Digits, b => g_random.Digits = b), C("!@#$", g_random.Symbols, b => g_random.Symbols = b)),
			U.Row(0, C(T("Leave out look-alikes, such as l and 1"), g_random.NoLookAlikes, b => g_random.NoLookAlikes = b)));
	}

	// ---- Icons ---------------------------------------------------------------------------

	private void IconMenu(EntryDraft d, Action fDraw) => ShowSheet(U.Pad(U.Column(2, U.Pad(U.Heading(T("Icon"), 21), 12, 0, 12, 8),
		U.Item("picture", T("Choose a picture"), () => Run(async () =>
		{
			CloseSheet();
			if(await PickAsync(Intent.ActionOpenDocument, strType: "image/*") is not Android.Net.Uri uri) return;
			byte[]? pb = await Task.Run(() => EntryIcon.FromFile(new PhoneFile(this, uri.ToString()!).Read(EntryIcon.MaxFileBytes)));
			if(pb == null) { Say(T("Lockwren can’t use this picture. It may be damaged or too large.")); return; }
			d.Icon = EntryDraft.Change.Set; d.NewIcon = pb;
			fDraw();
		})),
		U.Item("search", T("Choose an icon"), () => ChooseIcon(i => { d.Icon = EntryDraft.Change.Set; d.NewIcon = i.ToPng(); fDraw(); })),
		U.Item("refresh", T("Automatic"), () =>
		{
			CloseSheet();
			d.NewIcon = null;
			d.Icon = d.Entry is PwEntry pe && !pe.CustomIconUuid.IsZero ? EntryDraft.Change.Removed : EntryDraft.Change.None;
			fDraw();
		}, strNote: T("From its website or name"))), 12, 10, 12, 0));

	private void ChooseIcon(Action<EntryIcon> f)
	{
		var all = new List<(string Name, string Words, Func<EntryIcon?> Icon)>();
		foreach(GenericIcons.Generic g in GenericIcons.All) all.Add((g.Name, string.Join(' ', g.Own.Concat(g.English)), () => GenericIcons.Icon(g)));
		foreach(BrandLogos.Brand b in BrandLogos.Imported) all.Add((b.Name, b.Name + " " + string.Join(' ', b.Domains), () => BrandLogos.Icon(b)));
		var grid = new GridView(this) { NumColumns = -1, StretchMode = StretchMode.StretchColumnWidth, LayoutParameters = new LinearLayout.LayoutParams(MatchParent, U.Dp(340)) };
		grid.SetColumnWidth(U.Dp(84));
		var adapter = new Icons(this, U, i => { if(i() is EntryIcon icon) { CloseSheet(); f(icon); } }) { Shown = all };
		grid.Adapter = adapter;
		KeepScrolling(grid);
		TextView none = U.Label(T("No icons found."), 15, U.Subtle);
		none.Visibility = ViewStates.Gone;
		Ui.Input search = U.TextBox(T("Search icons"));
		search.Box.TextChanged += (_, _) =>
		{
			string[] v = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			adapter.Shown = all.Where(x => v.All(s => x.Words.Contains(s, StringComparison.CurrentCultureIgnoreCase))).ToList();
			adapter.NotifyDataSetChanged();
			none.Visibility = adapter.Shown.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
		};
		LinearLayout l = U.Column(10, U.Heading(T("Choose an icon"), 21), search.View, none, grid);
		if(BrandLogos.All.Count == 0) l.AddView(U.Label(T("For brand logos, import Simple Icons in Settings."), 14, U.Subtle));
		ShowSheet(U.Pad(l, 20, 10, 20, 0));
	}

	private sealed class Icons(Activity a, Ui u, Action<Func<EntryIcon?>> f) : BaseAdapter
	{
		public List<(string Name, string Words, Func<EntryIcon?> Icon)> Shown = new();
		public override int Count => Shown.Count;
		public override Java.Lang.Object? GetItem(int position) => null;
		public override long GetItemId(int position) => position;

		private sealed class Cell : Java.Lang.Object { public required FrameLayout Picture; public required TextView Name; public Func<EntryIcon?>? Icon; }

		public override View GetView(int position, View? convertView, ViewGroup? parent)
		{
			if(convertView?.Tag is not Cell c)
			{
				var pic = new FrameLayout(a) { LayoutParameters = new LinearLayout.LayoutParams(u.Dp(48), u.Dp(48)) { Gravity = GravityFlags.CenterHorizontal } };
				TextView t = u.Label("", 12);
				t.Gravity = GravityFlags.CenterHorizontal; t.SetMaxLines(1); t.Ellipsize = TextUtils.TruncateAt.End;
				LinearLayout l = u.Pad(u.Column(4, pic, t), 4, 8, 4, 8);
				c = new Cell { Picture = pic, Name = t };
				Cell cc = c;
				l.Clickable = l.Focusable = true;
				Ui.AsButton(l);
				l.Click += (_, _) => f(cc.Icon!);
				l.Tag = c;
				convertView = l;
			}
			(string strName, _, c.Icon) = Shown[position];
			c.Name.Text = strName;
			u.FillAvatar(c.Picture, c.Icon(), strName, 48);
			return convertView!;
		}
	}

	// ---- A code scanned with the camera app ---------------------------------------------------

	protected override void OnNewIntent(Intent? intent)
	{
		base.OnNewIntent(intent);
		if(TakeCode(intent) && Session.Vault != null) Leave(() => { ShowMain(); AddCode(); });
	}

	/// <summary>Any app or website can open such an address, so it's only
	/// kept until the user has chosen where it goes.</summary>
	private bool TakeCode(Intent? i)
	{
		if(i?.Action != Intent.ActionView || i.DataString is not { Length: > 0 and < 4000 } str || !str.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase)) return false;
		m_strOtp = str;
		return true;
	}

	private void AddCode()
	{
		if(Session.Vault == null || m_strOtp is not string str) return;
		m_strOtp = null;
		if(Totp.Parse(str, out string? strError) is not TotpSettings t) { Run(() => AskAsync(T("This code can’t be used"), strError ?? "", T("OK"))); return; }
		(string strIssuer, string strUser) = OtpAddress.Names(str);
		List<PwEntry> first = strIssuer.Length == 0 ? new() : Session.Entries().Where(pe => OpenVault.Title(pe).Contains(strIssuer, StringComparison.CurrentCultureIgnoreCase) || OpenVault.Url(pe).Contains(strIssuer, StringComparison.OrdinalIgnoreCase)).ToList();
		(ListView list, View search) = EntryList(first, pe => { CloseSheet(); ShowEdit(pe, t); });
		string strFor = string.Join(" · ", new[] { strIssuer, strUser }.Where(s => s.Length > 0));
		ShowSheet(U.Column(12, U.Pad(SheetHead(T("Which entry is this code for?"), strFor.Length > 0 ? strFor : T("One-time code")), 24, 10, 24, 0), list,
			U.Pad(U.Column(10, search, U.Button(T("Make a new entry"), Ui.Kind.Plain, () => { CloseSheet(); ShowEdit(null, t, strIssuer, strUser); }, "plus")), 24, 0, 24, 0)));
	}
}
