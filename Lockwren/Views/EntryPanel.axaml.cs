using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Lockwren.Services;
using Lockwren.ViewModels;
using KeePassLib;
using KeePassLib.Cryptography.PasswordGenerator;
using KeePassLib.Security;
using static Lockwren.Services.Lang;

using Path = Avalonia.Controls.Shapes.Path;

namespace Lockwren.Views;

/// <summary>Shows the selected entry and edits it in place (or a new one).
/// Viewing and editing use the same fields in the same places; editing only
/// makes them writable and fades their borders in. Nothing is written to the
/// entry until Save.</summary>
public partial class EntryPanel : UserControl
{
	private const string PasswordMask = "••••••••••••";

	private PwDatabase m_db = new PwDatabase();
	private PwEntry? m_entry; // Shown or edited; null for a new entry
	private bool m_bEditing;
	private bool m_bNewEntry;
	private readonly List<PwGroup> m_lGroups = new List<PwGroup>();
	private bool m_bHasPassword;
	private string m_strNewPassword = string.Empty; // Filled in for a new entry

	/// <summary>The password is read from the entry only when it is needed.</summary>
	private string ReadPassword() => Secrets.ReadPassword(m_entry);

	/// <summary>Raised after Save with the saved entry, or null if nothing changed.</summary>
	public event Action<PwEntry?>? Saved;
	public event Action? Cancelled;

	/// <summary>Asked before saving an entry that was changed (false) or
	/// deleted (true) somewhere else while it was being edited, as merged in
	/// meanwhile; true to save anyway. Unset, it is saved without asking.</summary>
	public Func<PwEntry, bool, Task<bool>>? ConfirmChangedElsewhere { get; set; }
	private DateTime m_dtEditedFrom; // The entry's time when editing began
	private bool m_bAsking, m_bConfirmed;
	public event Action? EditRequested;
	public event Action? DeleteRequested;
	public event Action? CopyUserNameRequested;
	public event Action? CopyPasswordRequested;
	public event Action? CopyUrlRequested;
	public event Action? OpenUrlRequested;
	/// <summary>Copy a custom field: its value and a name for the status message.</summary>
	public event Action<string, string>? CopyFieldRequested;
	/// <summary>A message for the status area, such as a saved attachment.</summary>
	public event Action<string>? StatusRequested;

	private readonly List<FieldRow> m_lFields = new List<FieldRow>();

	public bool IsEditing => m_bEditing;
	public bool IsNew => m_bEditing && m_bNewEntry;

	/// <summary>Told about sequences saved here, so they aren't asked about.</summary>
	public AutoTypeTrust? AutoTypeTrust { get; set; }

	public EntryPanel()
	{
		InitializeComponent();
		RevealIcon.Data = Icons.Eye;
		// The sequence is auto-type's own placeholders, the same in every language
		ToolTip.SetTip(AutoTypeBox, T("What auto-type types, such as {0}. Leave it empty for the usual.",
			"{USERNAME}{TAB}{TAB}{PASSWORD}{ENTER}"));

		TitleBox.TextChanged += (_, _) => UpdateAvatar();
		UrlBox.TextChanged += (_, _) => UpdateAvatar(); // Its logo, as soon as the website is typed
		PasswordBox.TextChanged += (_, _) => { if(m_bEditing) UpdateStrength(PasswordStrength.EstimateBits(PasswordBox.Text)); };
		RevealToggle.IsCheckedChanged += (_, _) => ApplyReveal();
		GenerateButton.Flyout!.Opened += (_, _) => Regenerate();
		IconButton.Flyout!.Opened += (_, _) =>
		{
			IconAutomaticItem.IsEnabled = m_iconChange == IconChange.Set || (m_iconChange == IconChange.None && HasOwnIcon);
		};
		ExpiresSwitch.IsCheckedChanged += (_, _) =>
		{
			ExpiryPicker.IsEnabled = ExpiresSwitch.IsChecked == true;
			ExpiresStateText.Text = ExpiryPicker.IsEnabled ? T("On") : T("Off");
			if(ExpiryPicker.IsEnabled && ExpiryPicker.SelectedDate == null)
				ExpiryPicker.SelectedDate = DateTime.Today.AddYears(1);
		};
		LengthSlider.PropertyChanged += (_, e) => { if(e.Property == Slider.ValueProperty) Regenerate(); };
		foreach(CheckBox cb in new[] { UpperCheck, LowerCheck, DigitCheck, SymbolCheck, LookAlikeCheck })
			cb.IsCheckedChanged += (_, _) => Regenerate();
		KeyDown += OnKeyDown;

		SetEditable(false);
		IsVisible = false;
		// Colours come from the theme, which is only known once on screen
		AttachedToVisualTree += (_, _) =>
		{
			if(!m_bEditing && m_entry != null) UpdateStrength(Secrets.EstimateBits(m_entry));
			UpdateOtp(); // The timer stopped while off screen; a code left showing would be stale
		};
		GenerateButton.Flyout!.Closed += (_, _) => GeneratedText.Text = string.Empty;
		DetachedFromVisualTree += (_, _) => m_otpTimer?.Stop();
	}

	/// <param name="strDatabase">Its database's name, shown with the group
	/// while several databases are open.</param>
	public void Init(PwDatabase db, string? strDatabase = null) { m_db = db; m_strDatabase = strDatabase; }
	private string? m_strDatabase;

	// ---- Viewing -------------------------------------------------------

	/// <summary>Shows an entry read-only (null hides the panel). Ignored while editing.</summary>
	public void ShowEntry(PwEntry? pe)
	{
		if(m_bEditing) return;
		if(pe != m_entry) m_bOtpShown = false;
		m_entry = pe;
		IsVisible = pe != null;
		if(pe == null)
		{
			foreach(TextBox tb in new[] { TitleBox, UserNameBox, PasswordBox, UrlBox, TagsBox, NotesBox }) tb.Text = string.Empty;
			ClearFields();
			LoadAttachments(null);
			UpdateOtp();
			return;
		}

		ErrorText.IsVisible = false;
		RevealToggle.IsChecked = false;
		m_bHasPassword = !pe.Strings.GetSafe(PwDefs.PasswordField).IsEmpty;
		LoadFields(pe);

		// Same short-date format as the date picker, so the two cross-fade cleanly
		ExpiresText.Text = pe.Expires ? pe.ExpiryTime.ToLocalTime().Date.ToShortDateString() : string.Empty;
		bool bExpired = pe.Expires && pe.ExpiryTime <= DateTime.UtcNow;
		ExpiresText.Classes.Set("warn", bExpired);
		ToolTip.SetTip(ExpiresText, bExpired ? T("This entry has expired") : null);
		string strGroup = pe.ParentGroup?.Name ?? string.Empty;
		GroupText.Text = m_strDatabase == null ? strGroup : T("{0} › {1}", m_strDatabase, strGroup);
		UpdateStrength(Secrets.EstimateBits(pe));
		ApplyReveal();
		UpdatePlaceholders();
	}

	private void LoadFields(PwEntry pe)
	{
		TitleBox.Text = pe.Strings.ReadSafe(PwDefs.TitleField);
		UserNameBox.Text = pe.Strings.ReadSafe(PwDefs.UserNameField);
		UrlBox.Text = pe.Strings.ReadSafe(PwDefs.UrlField);
		NotesBox.Text = pe.Strings.ReadSafe(PwDefs.NotesField);
		TagsBox.Text = string.Join(", ", pe.Tags);
		SubtitleText.Text = pe.ParentGroup?.GetFullPath(" · ", false) ?? string.Empty;
		UpdateAvatar(); // Two entries can have the same title and different icons

		uint uHist = pe.History.UCount;
		string strVersions = uHist == 0 ? string.Empty : " · " + N(uHist, "{0} earlier version", "{0} earlier versions");
		// Whole sentences for today and yesterday: "Modified " + "Today" reads wrong in many languages
		DateTime dtModified = pe.LastModificationTime.ToLocalTime();
		string strModified = (dtModified.Date == DateTime.Today) ? T("Modified today") :
			(dtModified.Date == DateTime.Today.AddDays(-1)) ? T("Modified yesterday") :
			T("Modified {0}", EntryItem.FriendlyDate(dtModified));
		HistoryText.Text = strModified + strVersions;
		ToolTip.SetTip(HistoryText, T("Created {0}, modified {1}", ShortDate(pe.CreationTime.ToLocalTime()),
			ShortDate(dtModified) + " " + dtModified.ToString("HH:mm")) + strVersions);

		LoadCustomFields(pe);
		LoadAttachments(pe);
		UpdateOtp();
		ShowAutoTypeSettings(pe);
		Passkey? k = Passkey.FromEntry(pe);
		PasskeySection.IsVisible = k != null;
		PasskeyText.Text = k == null ? string.Empty : k.UserName.Length > 0 ? T("{0} on {1}", k.UserName, k.RelyingParty) : k.RelyingParty;
	}

	/// <summary>The entry's own window rules and the sequence it types, when
	/// that isn't the usual login, so nothing auto-type does is hidden.
	/// While editing, the entry's own sequence is in a box, empty for the
	/// one it would otherwise use, which the box shows faintly.</summary>
	private void ShowAutoTypeSettings(PwEntry? pe, PwGroup? pgNew = null)
	{
		var l = new List<string>();
		if(!m_bEditing && pe != null)
		{
			string strSeq = AutoTypeSequence.For(pe);
			if(AutoTypeSequence.IsEnabled(pe) && !AutoTypeSequence.IsDefault(strSeq))
				l.Add(string.IsNullOrWhiteSpace(pe.AutoType.DefaultSequence) ? T("Types {0} (set on its group)", strSeq) : T("Types {0}", strSeq));
		}
		if(pe != null)
			foreach(KeePassLib.Collections.AutoTypeAssociation a in pe.AutoType.Associations)
				l.Add(string.IsNullOrWhiteSpace(a.Sequence) ? T("In “{0}”", a.WindowName) : T("In “{0}”: types {1}", a.WindowName, a.Sequence));

		AutoTypeBox.IsVisible = m_bEditing;
		if(m_bEditing)
		{
			AutoTypeBox.Text = pe?.AutoType.DefaultSequence ?? string.Empty;
			string strInherited = (pe?.ParentGroup ?? pgNew)?.GetAutoTypeSequenceInherited() ?? string.Empty;
			AutoTypeBox.PlaceholderText = string.IsNullOrWhiteSpace(strInherited) ? AutoTypeSequence.Default : strInherited;
		}
		AutoTypeText.IsVisible = l.Count > 0;
		AutoTypeText.Text = string.Join(Environment.NewLine, l);
		AutoTypeSection.IsVisible = m_bEditing || l.Count > 0;
	}

	private string ReadAutoType() => (AutoTypeBox.Text ?? string.Empty).Trim();

	// ---- One-time code -------------------------------------------------

	private enum OtpChange { None, Set, Removed }

	private DispatcherTimer? m_otpTimer;
	private OtpChange m_otpChange; // While editing: what Save will do
	private TotpSettings? m_otpNew; // With OtpChange.Set

	/// <summary>What the code row shows: the pending setup while editing,
	/// otherwise the entry's. Caller clears it.</summary>
	private TotpSettings? CurrentOtp() => m_bEditing && m_otpChange == OtpChange.Removed ? null :
		m_bEditing && m_otpChange == OtpChange.Set && m_otpNew != null
			? new TotpSettings { Secret = (byte[])m_otpNew.Secret.Clone(), Digits = m_otpNew.Digits, Period = m_otpNew.Period,
				Algorithm = m_otpNew.Algorithm, Steam = m_otpNew.Steam }
			: Totp.FromEntry(m_entry);

	/// <summary>Shows or hides the code row and refreshes the code. The
	/// timer runs only while a code is on screen; the secret is read again
	/// each second rather than kept.</summary>
	private bool m_bOtpShown;

	private void OnOtpReveal(object? sender, RoutedEventArgs e)
	{
		m_bOtpShown = OtpRevealToggle.IsChecked == true;
		UpdateOtp();
	}

	private void UpdateOtp()
	{
		TotpSettings? s = IsVisible ? CurrentOtp() : null;
		bool bHasStored = m_bEditing ? m_otpChange == OtpChange.Set || (m_otpChange == OtpChange.None && Totp.HasTotp(m_entry))
			: Totp.HasTotp(m_entry);
		OtpSection.IsVisible = bHasStored;
		SetUpOtpButton.IsVisible = m_bEditing && !bHasStored;
		OtpChangeButton.IsVisible = m_bEditing;
		OtpRemoveButton.IsVisible = m_bEditing;
		OtpCopyButton.IsVisible = s != null;
		OtpRevealToggle.IsVisible = s != null;
		if(s == null) m_bOtpShown = false;
		OtpRevealToggle.IsChecked = m_bOtpShown;
		OtpRevealIcon.Data = m_bOtpShown ? Icons.EyeOff : Icons.Eye;
		ToolTip.SetTip(OtpRevealToggle, m_bOtpShown ? T("Hide code") : T("Show code"));
		AutomationProperties.SetName(OtpRevealToggle, m_bOtpShown ? T("Hide one-time code") : T("Show one-time code"));

		if(s == null)
		{
			m_otpTimer?.Stop();
			OtpCodeText.Text = bHasStored ? T("Can't read this code's setup") : string.Empty;
			OtpCodeText.FontSize = TextSize.Px(bHasStored ? 13 : 20);
			OtpSecondsText.Text = string.Empty;
			OtpBar.Value = 0;
			return;
		}

		try
		{
			int nLeft = Totp.SecondsLeft(s);
			OtpCodeText.FontSize = TextSize.Px(20);
			// Like a password, the code stays hidden until asked for: it's
			// enough, with the password, to sign in
			OtpCodeText.Text = m_bOtpShown ? Totp.Format(Totp.Generate(s)) : Totp.Format(new string('•', s.Digits));
			OtpSecondsText.Text = N(nLeft, "{0} s", "{0} s");
			OtpBar.Value = (double)nLeft / s.Period;
			string strKey = nLeft <= 5 ? "KpWarn" : "KpSubtle";
			if(this.TryFindResource(strKey, ActualThemeVariant, out object? o) && o is IBrush br)
			{
				OtpSecondsText.Foreground = br;
				OtpBar.Foreground = br;
			}
		}
		finally { s.Clear(); }

		if(m_otpTimer == null)
		{
			m_otpTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
			m_otpTimer.Tick += (_, _) => UpdateOtp();
		}
		if(!m_otpTimer.IsEnabled) m_otpTimer.Start();
	}

	/// <summary>The current code, for copying; empty if there's none.</summary>
	internal string CurrentOtpCode()
	{
		TotpSettings? s = CurrentOtp();
		if(s == null) return string.Empty;
		try { return Totp.Generate(s); }
		finally { s.Clear(); }
	}

	private void OnCopyOtp(object? sender, RoutedEventArgs e) => CopyFieldRequested?.Invoke(CurrentOtpCode(), T("One-time code"));

	private async void OnSetUpOtp(object? sender, RoutedEventArgs e)
	{
		if(!m_bEditing || TopLevel.GetTopLevel(this) is not Window w) return;
		TotpSettings? s = await OtpSetupDialog.ShowAsync(w, TitleBox.Text ?? string.Empty);
		if(s != null && m_bEditing) SetPendingOtp(s);
		else s?.Clear();
	}

	private void OnRemoveOtp(object? sender, RoutedEventArgs e)
	{
		if(m_bEditing) SetPendingOtp(null);
	}

	/// <summary>While editing: Save will write these settings, or remove the
	/// code if null. Takes ownership of the settings.</summary>
	internal void SetPendingOtp(TotpSettings? s)
	{
		m_otpNew?.Clear();
		m_otpNew = s;
		m_otpChange = s != null ? OtpChange.Set : (Totp.HasTotp(m_entry) ? OtpChange.Removed : OtpChange.None);
		UpdateOtp();
	}

	private void ResetPendingOtp()
	{
		m_otpNew?.Clear();
		m_otpNew = null;
		m_otpChange = OtpChange.None;
	}

	// ---- Icon ----------------------------------------------------------

	private enum IconChange { None, Set, Automatic }

	private IconChange m_iconChange; // While editing: what Save will do
	private byte[]? m_pbIconNew; // With IconChange.Set: a PNG file
	private EntryIcon? m_iconNew; // And how it looks

	private bool HasOwnIcon => m_entry != null && !m_entry.CustomIconUuid.IsZero;

	/// <summary>Asks for a picture: its name and contents, or null if none
	/// was chosen. Set by the tests.</summary>
	internal static Func<TopLevel, Task<(string Name, Stream Contents)?>> PickPicture { get; set; } = async tl =>
	{
		IReadOnlyList<IStorageFile> l = await tl.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = T("Choose a picture…").TrimEnd('…'),
			AllowMultiple = false,
			FileTypeFilter = new[] { new FilePickerFileType("PNG, JPEG, WebP, GIF, BMP")
				{ Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif", "*.bmp" } }, AllFiles }
		});
		return l.Count == 0 ? null : (l[0].Name, await l[0].OpenReadAsync());
	};

	private async void OnIconFile(object? sender, RoutedEventArgs e)
	{
		if(!m_bEditing || TopLevel.GetTopLevel(this) is not TopLevel tl) return;
		PwEntry? pe = m_entry;
		string strName = string.Empty;
		try
		{
			if(await PickPicture(tl) is not (string, Stream) file) return;
			strName = file.Name;
			byte[]? pb;
			await using(file.Contents) pb = await IconPicture.ReadAsync(file.Contents);
			// Saved, cancelled or locked meanwhile, and perhaps another entry since
			if(!m_bEditing || m_entry != pe || TopLevel.GetTopLevel(this) == null) return;
			ErrorText.IsVisible = false;
			if(pb == null || !SetPendingIcon(pb))
				ShowError(T("Lockwren can't use “{0}” as an icon. Choose a PNG, JPEG, WebP, GIF or BMP picture of up to {1} MB.",
					strName, IconPicture.MaxFileBytes / (1024 * 1024)));
		}
		catch(Exception ex) { ShowError(T("“{0}” couldn't be read: {1}", strName, ex.Message)); }
	}

	private async void OnIconPick(object? sender, RoutedEventArgs e)
	{
		if(!m_bEditing || TopLevel.GetTopLevel(this) is not Window w) return;
		PwEntry? pe = m_entry;
		EntryIcon? icon = await IconPickDialog.ShowAsync(w);
		if(icon == null || !m_bEditing || m_entry != pe) return;
		ErrorText.IsVisible = false;
		SetPendingIcon(icon.ToPng());
	}

	private void OnIconAutomatic(object? sender, RoutedEventArgs e)
	{
		if(!m_bEditing) return;
		ResetPendingIcon();
		if(HasOwnIcon) m_iconChange = IconChange.Automatic;
		UpdateAvatar();
	}

	/// <summary>While editing: Save will give the entry this picture. False
	/// if it can't be shown.</summary>
	private bool SetPendingIcon(byte[] pbPng)
	{
		if(EntryIcon.Load(pbPng) is not EntryIcon icon) return false;
		m_iconChange = IconChange.Set;
		m_pbIconNew = pbPng;
		m_iconNew = icon;
		UpdateAvatar();
		return true;
	}

	private void ResetPendingIcon()
	{
		m_iconChange = IconChange.None;
		m_pbIconNew = null;
		m_iconNew = null;
	}

	/// <summary>The picture's icon in this database, if it's there already:
	/// it's stored once, however many entries use it.</summary>
	private PwUuid? FindIcon(byte[] pbPng) => m_db.GetCustomIconIndex(pbPng) is int i and >= 0 ? m_db.CustomIcons[i].Uuid : null;

	private bool IconChanged(PwEntry? pe) => m_iconChange switch
	{
		IconChange.Set => pe == null || !pe.CustomIconUuid.Equals(FindIcon(m_pbIconNew!)),
		IconChange.Automatic => pe != null && !pe.CustomIconUuid.IsZero,
		_ => false
	};

	private void SaveIcon(PwEntry pe)
	{
		if(m_iconChange == IconChange.Automatic) pe.CustomIconUuid = PwUuid.Zero;
		if(m_iconChange != IconChange.Set) return;
		PwUuid? pu = FindIcon(m_pbIconNew!);
		if(pu == null)
		{
			// As KeePass adds one: with a name or date, the file would need its newest format
			pu = new PwUuid(true);
			m_db.CustomIcons.Add(new PwCustomIcon(pu, m_pbIconNew!));
			m_db.UINeedsIconUpdate = true;
		}
		pe.CustomIconUuid = pu;
	}

	// ---- Attachments ---------------------------------------------------

	/// <summary>Bigger files are refused: the whole database is held in memory
	/// and rewritten on every save.</summary>
	internal const long MaxAttachmentBytes = 64L * 1024 * 1024;

	/// <summary>One attachment on screen. While editing, the list is what Save
	/// will write; existing attachments keep their data object, so an
	/// unchanged list is recognised by reference.</summary>
	private sealed class AttachmentRow
	{
		public string Name = string.Empty;
		public ProtectedBinary Data = null!;
		public Control Root = null!;
	}

	private readonly List<AttachmentRow> m_lFiles = new List<AttachmentRow>();

	private void LoadAttachments(PwEntry? pe)
	{
		m_lFiles.Clear();
		AttachmentsPanel.Children.Clear();
		if(pe != null)
			foreach(var kv in pe.Binaries.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase))
				AddFileRow(kv.Key, kv.Value);
		UpdateAttachmentsSection();
	}

	private void UpdateAttachmentsSection()
	{
		AttachmentsSection.IsVisible = m_bEditing || m_lFiles.Count > 0;
		AddFileButton.IsVisible = m_bEditing;
	}

	private void AddFileRow(string strName, ProtectedBinary pb)
	{
		var r = new AttachmentRow { Name = strName, Data = pb };

		var name = new TextBlock { Text = strName, TextTrimming = TextTrimming.CharacterEllipsis };
		ToolTip.SetTip(name, strName);
		var size = new TextBlock { Text = FormatSize(pb.Length) };
		size.Classes.Add("caption");

		Button action;
		if(m_bEditing)
		{
			action = new Button { Content = new Path { Classes = { "icon" }, Data = Icons.Trash } };
			ToolTip.SetTip(action, T("Remove attachment"));
			AutomationProperties.SetName(action, T("Remove {0}", strName));
			action.Click += (_, _) =>
			{
				m_lFiles.Remove(r);
				AttachmentsPanel.Children.Remove(r.Root);
			};
		}
		else
		{
			action = new Button { Content = new Path { Classes = { "icon" }, Data = Icons.Download } };
			ToolTip.SetTip(action, T("Save a copy to disk. The copy isn't encrypted"));
			AutomationProperties.SetName(action, T("Save {0}", strName));
			action.Click += (_, _) => _ = SaveAttachmentAsync(r);
		}
		action.Classes.Add("iconButton");

		var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(11, 2, 0, 2) };
		var icon = new Path { Classes = { "icon" }, Data = Icons.Attachment, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
		var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, size } };
		Grid.SetColumn(text, 1);
		Grid.SetColumn(action, 2);
		g.Children.Add(icon);
		g.Children.Add(text);
		g.Children.Add(action);
		r.Root = g;

		m_lFiles.Add(r);
		AttachmentsPanel.Children.Add(g);
	}

	internal static string FormatSize(uint cb)
	{
		if(cb < 1024) return N(cb, "{0} byte", "{0} bytes");
		if(cb < 1024 * 1024) return T("{0} KB", (cb / 1024.0).ToString("0.#"));
		return T("{0} MB", (cb / (1024.0 * 1024.0)).ToString("0.#"));
	}

	private async void OnAddFiles(object? sender, RoutedEventArgs e)
	{
		if(!m_bEditing) return;
		IStorageProvider? sp = TopLevel.GetTopLevel(this)?.StorageProvider;
		if(sp == null) return;

		IReadOnlyList<IStorageFile> l = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
		{
			Title = T("Attach files"),
			AllowMultiple = true
		});
		ErrorText.IsVisible = false;
		foreach(IStorageFile f in l)
		{
			if(!m_bEditing || TopLevel.GetTopLevel(this) == null) return; // Saved, cancelled or locked meanwhile
			await AttachAsync(f);
		}
	}

	private async Task AttachAsync(IStorageFile f)
	{
		string strName = f.Name;
		try
		{
			ulong? ocb = (await f.GetBasicPropertiesAsync()).Size;
			if(ocb > MaxAttachmentBytes) { ShowError(TooBig(strName)); return; }

			using var ms = new MemoryStream();
			await using(Stream s = await f.OpenReadAsync())
				await s.CopyToAsync(ms);
			try
			{
				if(ms.Length > MaxAttachmentBytes) { ShowError(TooBig(strName)); return; }
				if(m_bEditing) AddAttachment(strName, ms.GetBuffer().AsSpan(0, (int)ms.Length).ToArray());
			}
			finally { CryptographicOperations.ZeroMemory(ms.GetBuffer()); }
		}
		catch(Exception ex) { ShowError(T("“{0}” couldn't be attached: {1}", strName, ex.Message)); }
	}

	private static string TooBig(string strName) =>
		T("“{0}” is larger than {1} MB, too big to keep in a password database.", strName, MaxAttachmentBytes / (1024 * 1024));

	/// <summary>Adds a file's contents (copied, then wiped from pbData) under a
	/// name not yet used in this entry.</summary>
	internal void AddAttachment(string strName, byte[] pbData)
	{
		try
		{
			AddFileRow(UniqueAttachmentName(strName), new ProtectedBinary(true, pbData));
			UpdateAttachmentsSection();
		}
		finally { CryptographicOperations.ZeroMemory(pbData); }
	}

	private string UniqueAttachmentName(string strName)
	{
		if(strName.Length == 0) strName = "Attachment";
		bool Used(string s) => m_lFiles.Any(r => r.Name == s);
		if(!Used(strName)) return strName;
		string strBase = System.IO.Path.GetFileNameWithoutExtension(strName), strExt = System.IO.Path.GetExtension(strName);
		for(int i = 2; ; ++i)
		{
			string s = $"{strBase} ({i}){strExt}";
			if(!Used(s)) return s;
		}
	}

	/// <summary>An attachment's name as a plain file name: the name comes from
	/// the database, which may come from anyone, so no folders (..\..\Startup),
	/// no characters Windows refuses and no device names (CON, NUL).</summary>
	internal static string SafeFileName(string strName)
	{
		string s = strName.Replace('\\', '/');
		s = s[(s.LastIndexOf('/') + 1)..];
		char[] vBad = System.IO.Path.GetInvalidFileNameChars().Concat(new[] { ':', '*', '?', '"', '<', '>', '|' }).ToArray();
		s = new string(s.Select(c => char.IsControl(c) || vBad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
		if(s.Length > 200) s = s[..200];
		string strStem = s.Split('.')[0].ToUpperInvariant();
		if(strStem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || (strStem.Length == 4 && (strStem.StartsWith("COM") || strStem.StartsWith("LPT")) && char.IsDigit(strStem[3])))
			s = "_" + s;
		return s.Length == 0 || s.Trim('.').Length == 0 ? "Attachment" : s;
	}

	private async Task SaveAttachmentAsync(AttachmentRow r)
	{
		IStorageProvider? sp = TopLevel.GetTopLevel(this)?.StorageProvider;
		if(sp == null) return;
		IStorageFile? f = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
		{
			Title = T("Save attachment"),
			SuggestedFileName = SafeFileName(r.Name),
			ShowOverwritePrompt = true
		});
		if(f == null || TopLevel.GetTopLevel(this) == null) return; // Locked meanwhile: the view was taken down

		byte[] pb = r.Data.ReadData();
		try
		{
			await using(Stream s = await f.OpenWriteAsync())
				await s.WriteAsync(pb);
			StatusRequested?.Invoke(T("Saved “{0}” to {1}.", r.Name, f.Name));
		}
		catch(Exception ex) { StatusRequested?.Invoke(T("“{0}” wasn't saved: {1}", r.Name, ex.Message)); }
		finally { CryptographicOperations.ZeroMemory(pb); }
	}

	private bool AttachmentsChanged(PwEntry? pe)
	{
		if(pe == null) return m_lFiles.Count > 0;
		if(pe.Binaries.UCount != (uint)m_lFiles.Count) return true;
		return m_lFiles.Any(r => !ReferenceEquals(pe.Binaries.Get(r.Name), r.Data));
	}

	// ---- Custom fields -------------------------------------------------

	/// <summary>One custom field on screen. Rows are rebuilt when the mode
	/// changes; while editing, the name is a text box too.</summary>
	private sealed class FieldRow
	{
		public string? OriginalName; // Null for a field added in this edit
		public string Name = string.Empty;
		public TextBox? NameBox; // Editing only
		public TextBox ValueBox = null!;
		public ToggleButton? Reveal;
		public ToggleButton? HideToggle; // Editing only
		public bool IsHidden;
		public string Value = string.Empty; // Viewing: only read when revealed or copied
		public ProtectedString? Stored;
		public Control Root = null!;

		public string CurrentName => (NameBox?.Text ?? Name).Trim();
	}

	/// <summary>Shown as a custom field: not built in, and not one the
	/// one-time code row stands for.</summary>
	// A passkey's fields (its private key among them) are shown as the passkey, not one by one
	private static bool IsCustomField(string strKey) => !PwDefs.IsStandardField(strKey) && !Totp.IsTotpField(strKey) && !Passkey.IsPasskeyField(strKey);

	private void ClearFields()
	{
		m_lFields.Clear();
		CustomFieldsPanel.Children.Clear();
	}

	/// <summary>Shows the entry's custom fields, sorted by name, in the current mode.</summary>
	private void LoadCustomFields(PwEntry? pe)
	{
		ClearFields();
		if(pe == null) return;
		foreach(var kv in pe.Strings.Where(kv => IsCustomField(kv.Key))
			.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase))
		{
			var r = new FieldRow { OriginalName = kv.Key, Name = kv.Key, IsHidden = kv.Value.IsProtected, Stored = kv.Value };
			if(m_bEditing) r.Value = Secrets.Read(kv.Value); // The editor needs the text, as for the password
			AddRow(r);
		}
	}

	private void AddRow(FieldRow r)
	{
		r.ValueBox = new TextBox
		{
			IsReadOnly = !m_bEditing,
			IsUndoEnabled = !r.IsHidden,
			PasswordChar = r.IsHidden ? '•' : '\0' // Masked before any text goes in
		};
		r.ValueBox.Classes.Add("field");
		r.ValueBox.Classes.Set("secret", r.IsHidden); // No input method even when shown
		AutomationProperties.SetName(r.ValueBox, r.Name.Length > 0 ? r.Name : T("Field value"));

		var buttons = new StackPanel { Orientation = Orientation.Horizontal };
		r.Reveal = new ToggleButton { IsVisible = r.IsHidden };
		r.Reveal.Classes.Add("iconButton");
		r.Reveal.Content = new Path { Classes = { "icon" }, Data = Icons.Eye };
		r.Reveal.IsCheckedChanged += (_, _) => ApplyFieldReveal(r);
		buttons.Children.Add(r.Reveal);

		if(m_bEditing)
		{
			r.HideToggle = new ToggleButton { IsChecked = r.IsHidden };
			r.HideToggle.Classes.Add("iconButton");
			r.HideToggle.Content = new Path { Classes = { "icon" }, Data = Icons.Lock };
			r.HideToggle.IsCheckedChanged += (_, _) =>
			{
				r.IsHidden = r.HideToggle.IsChecked == true;
				r.ValueBox.Classes.Set("secret", r.IsHidden);
				r.ValueBox.IsUndoEnabled = !r.IsHidden;
				r.Reveal.IsVisible = r.IsHidden;
				r.Reveal.IsChecked = false;
				ApplyFieldReveal(r);
			};
			buttons.Children.Add(r.HideToggle);

			var remove = new Button { Content = new Path { Classes = { "icon" }, Data = Icons.Trash } };
			remove.Classes.Add("iconButton");
			ToolTip.SetTip(remove, T("Remove field"));
			AutomationProperties.SetName(remove, T("Remove field"));
			remove.Click += (_, _) =>
			{
				m_lFields.Remove(r);
				CustomFieldsPanel.Children.Remove(r.Root);
			};
			buttons.Children.Add(remove);

			r.ValueBox.Text = r.Value;
			r.Value = string.Empty;
		}
		else
		{
			var copy = new Button { Content = new Path { Classes = { "icon" }, Data = Icons.Copy } };
			copy.Classes.Add("iconButton");
			ToolTip.SetTip(copy, T("Copy {0}", r.Name));
			AutomationProperties.SetName(copy, T("Copy {0}", r.Name));
			copy.Click += (_, _) => CopyFieldRequested?.Invoke(r.Stored != null ? Secrets.Read(r.Stored) : string.Empty, r.Name);
			buttons.Children.Add(copy);
		}
		r.ValueBox.InnerRightContent = buttons;

		var sp = new StackPanel();
		if(m_bEditing)
		{
			r.NameBox = new TextBox { Text = r.Name, PlaceholderText = T("Field name"), Margin = new Thickness(0, 0, 0, 6) };
			r.NameBox.Classes.Add("field");
			AutomationProperties.SetName(r.NameBox, T("Field name"));
			sp.Children.Add(r.NameBox);
		}
		else sp.Children.Add(new TextBlock { Text = r.Name, Classes = { "fieldLabel" } });
		sp.Children.Add(r.ValueBox);
		r.Root = sp;

		m_lFields.Add(r);
		CustomFieldsPanel.Children.Add(sp);
		ApplyFieldReveal(r);
	}

	/// <summary>As for the password: a hidden value is only put in the box
	/// while viewing once revealed, and the text changes before the masking.</summary>
	private void ApplyFieldReveal(FieldRow r)
	{
		bool bShow = r.Reveal?.IsChecked == true;
		if(r.Reveal != null)
		{
			((Path)r.Reveal.Content!).Data = bShow ? Icons.EyeOff : Icons.Eye;
			ToolTip.SetTip(r.Reveal, bShow ? T("Hide value") : T("Show value"));
			AutomationProperties.SetName(r.Reveal, bShow ? T("Hide value") : T("Show value"));
		}
		if(r.HideToggle != null)
		{
			// The icon shows the field's state: locked while hidden, unlocked while plain
			((Path)r.HideToggle.Content!).Data = r.IsHidden ? Icons.Lock : Icons.Unlock;
			string strTip = r.IsHidden ? T("Hidden and encrypted in memory. Click to make it a plain field")
				: T("Hide this value, like a password");
			ToolTip.SetTip(r.HideToggle, strTip);
			AutomationProperties.SetName(r.HideToggle, T("Hide value"));
		}

		if(!m_bEditing)
		{
			bool bEmpty = r.Stored == null || r.Stored.IsEmpty;
			r.ValueBox.PlaceholderText = T("None");
			if(!r.IsHidden) r.ValueBox.Text = bEmpty ? string.Empty : Secrets.Read(r.Stored!);
			else r.ValueBox.Text = bEmpty ? string.Empty : (bShow ? Secrets.Read(r.Stored!) : PasswordMask);
			if(r.Reveal != null) r.Reveal.IsVisible = r.IsHidden && !bEmpty;
		}
		bool bMask = r.IsHidden && !bShow && (m_bEditing || !string.IsNullOrEmpty(r.ValueBox.Text));
		r.ValueBox.PasswordChar = bMask ? '•' : '\0'; // The toolkit then keeps it from input methods and accessibility tools
	}

	private void OnAddField(object? sender, RoutedEventArgs e)
	{
		if(!m_bEditing) return;
		var r = new FieldRow();
		AddRow(r);
		Dispatcher.UIThread.Post(() => r.NameBox?.Focus());
	}

	/// <summary>The custom fields as typed, leaving out rows with neither a
	/// name nor a value.</summary>
	private List<(string Name, string Value, bool Hidden)> ReadCustomFields() => m_lFields
		.Select(r => (Name: r.CurrentName, Value: r.ValueBox.Text ?? string.Empty, Hidden: r.IsHidden))
		.Where(f => f.Name.Length > 0 || f.Value.Length > 0)
		.ToList();

	/// <summary>Null if the fields can be saved, otherwise what's wrong.</summary>
	private static string? CheckCustomFields(List<(string Name, string Value, bool Hidden)> l)
	{
		var hs = new HashSet<string>(StringComparer.Ordinal);
		foreach(var f in l)
		{
			if(f.Name.Length == 0) return T("Give each custom field a name, or remove it.");
			if(PwDefs.IsStandardField(f.Name)) return T("“{0}” is a built-in field. Choose another name.", f.Name);
			if(Totp.IsTotpField(f.Name)) return T("“{0}” is used for one-time codes. Choose another name.", f.Name);
			if(Passkey.IsPasskeyField(f.Name)) return T("“{0}” is used for passkeys. Choose another name.", f.Name);
			if(!hs.Add(f.Name)) return T("There are two fields called “{0}”. Give each a different name.", f.Name);
		}
		return null;
	}

	private static bool CustomFieldsChanged(PwEntry pe, List<(string Name, string Value, bool Hidden)> l)
	{
		var lOld = pe.Strings.Where(kv => IsCustomField(kv.Key)).ToList();
		if(lOld.Count != l.Count) return true;
		foreach(var f in l)
		{
			ProtectedString? ps = pe.Strings.Get(f.Name);
			if(ps == null || !IsCustomField(f.Name)) return true;
			if(ps.IsProtected != f.Hidden || Secrets.Read(ps) != f.Value) return true;
		}
		return false;
	}

	/// <summary>Empty fields say so while viewing, and hint at what goes
	/// there while editing.</summary>
	private void UpdatePlaceholders()
	{
		bool e = m_bEditing;
		TitleBox.PlaceholderText = e ? T("Title") : T("Untitled");
		UserNameBox.PlaceholderText = e ? string.Empty : T("None");
		PasswordBox.PlaceholderText = e ? string.Empty : T("None");
		UrlBox.PlaceholderText = e ? "https://" : T("None");
		TagsBox.PlaceholderText = e ? T("Separate tags with commas") : T("None");
		NotesBox.PlaceholderText = e ? T("Recovery codes, security questions, anything else") : T("None");
		ExpiresText.PlaceholderText = T("Never");
	}

	private void ApplyReveal()
	{
		bool bShow = RevealToggle.IsChecked == true;
		RevealIcon.Data = bShow ? Icons.EyeOff : Icons.Eye;
		ToolTip.SetTip(RevealToggle, bShow ? T("Hide password") : T("Show password"));

		// Viewing: the real password is only put in the box when revealed. The
		// text changes before the masking does, as accessibility tools are told
		// the box's text the moment it is unmasked
		if(!m_bEditing) PasswordBox.Text = !m_bHasPassword ? string.Empty : (bShow ? ReadPassword() : PasswordMask);
		PasswordBox.PasswordChar = bShow || (!m_bEditing && !m_bHasPassword) ? '\0' : '•';
		RevealToggle.IsVisible = m_bEditing || m_bHasPassword;
	}

	// ---- Editing -------------------------------------------------------

	/// <summary>Makes the shown entry editable, in place.</summary>
	public void BeginEdit(PwGroup pgDefault)
	{
		if(m_entry == null) return;
		m_bNewEntry = false;
		m_dtEditedFrom = m_entry.LastModificationTime;
		StartEditing(pgDefault);
		PasswordBox.Text = ReadPassword();
		ExpiresSwitch.IsChecked = m_entry.Expires;
		ExpiresStateText.Text = m_entry.Expires ? T("On") : T("Off");
		ExpiryPicker.SelectedDate = m_entry.Expires ? m_entry.ExpiryTime.ToLocalTime().Date : null;
		ExpiryPicker.IsEnabled = m_entry.Expires;
		LoadCustomFields(m_entry);
		LoadAttachments(m_entry);
		UpdateOtp();
		FocusTitle();
	}

	/// <summary>Clears the panel for a new entry, with a generated password.</summary>
	public void BeginNew(PwGroup pgDefault)
	{
		m_entry = null;
		m_bNewEntry = true;
		IsVisible = true;
		StartEditing(pgDefault);
		foreach(TextBox tb in new[] { TitleBox, UserNameBox, UrlBox, TagsBox, NotesBox }) tb.Text = string.Empty;
		SubtitleText.Text = pgDefault.GetFullPath(" · ", false);
		HistoryText.Text = T("New entry");
		ToolTip.SetTip(HistoryText, T("A strong password has been filled in for you"));
		ClearFields();
		LoadAttachments(null);
		UpdateOtp();
		ExpiresSwitch.IsChecked = false;
		ExpiresStateText.Text = T("Off");
		ExpiryPicker.SelectedDate = null;
		ExpiryPicker.IsEnabled = false;
		PasswordBox.Text = m_strNewPassword = Generate(); // Like classic KeePass: new entries start with a strong password
		FocusTitle();
	}

	private void StartEditing(PwGroup pgDefault)
	{
		m_bEditing = true;
		ResetPendingOtp();
		ResetPendingIcon();
		ErrorText.IsVisible = false;
		LoadGroups(m_entry?.ParentGroup ?? pgDefault);
		SetEditable(true);
		RevealToggle.IsChecked = false;
		ApplyReveal();
		UpdatePlaceholders();
		UpdateAvatar();
		ShowAutoTypeSettings(m_entry, pgDefault);
	}

	/// <summary>Back to viewing (after Save or Cancel); call ShowEntry next.</summary>
	public void EndEdit()
	{
		m_bEditing = false;
		ResetPendingOtp();
		ResetPendingIcon();
		m_strNewPassword = string.Empty;
		m_lGroups.Clear(); // Only needed while editing; would keep the tree alive
		GroupBox.ItemsSource = null;
		SetEditable(false);
		UpdatePlaceholders();
	}

	private void SetEditable(bool bEdit)
	{
		Root.Classes.Set("view", !bEdit);
		AddFieldButton.IsVisible = bEdit;
		UpdateAttachmentsSection();
		foreach(TextBox tb in new[] { TitleBox, UserNameBox, PasswordBox, UrlBox, TagsBox, NotesBox })
			tb.IsReadOnly = !bEdit;
	}

	private void FocusTitle() => Dispatcher.UIThread.Post(() =>
	{
		TitleBox.Focus();
		TitleBox.CaretIndex = TitleBox.Text?.Length ?? 0; // No big selection
	});

	private void LoadGroups(PwGroup pgSelected)
	{
		PwGroup? pgBin = m_db.RecycleBinEnabled ? m_db.RootGroup.FindGroup(m_db.RecycleBinUuid, true) : null;
		m_lGroups.Clear();
		var lChoices = new List<GroupChoice>();
		void Add(PwGroup pg, int nDepth)
		{
			if(pg == pgBin) return; // Not offered
			m_lGroups.Add(pg);
			lChoices.Add(new GroupChoice(pg.Name, new Thickness(nDepth * 18, 0, 0, 0)));
			foreach(PwGroup pgSub in pg.Groups) Add(pgSub, nDepth + 1);
		}
		Add(m_db.RootGroup, 0);
		GroupBox.ItemsSource = lChoices;
		int i = m_lGroups.IndexOf(pgSelected);
		GroupBox.SelectedIndex = i >= 0 ? i : 0;
	}

	private void UpdateAvatar()
	{
		string strTitle = TitleBox.Text ?? string.Empty;
		char ch = strTitle.FirstOrDefault(char.IsLetterOrDigit);
		AvatarText.Text = ch == default ? "?" : char.ToUpperInvariant(ch).ToString();
		EntryIcon? icon = m_iconChange == IconChange.Set ? m_iconNew :
			EntryIcon.For(m_db, m_iconChange == IconChange.Automatic ? null : m_entry, strTitle, UrlBox.Text ?? string.Empty);
		AvatarText.IsVisible = icon == null;
		AvatarIcon.Source = icon?.Image;
		Avatar.Background = icon?.Background ?? EntryItem.AvatarBrushFor(strTitle);
	}

	private void UpdateStrength(uint u)
	{
		StrengthBar.Value = PasswordStrength.Fraction(u);
		StrengthText.Text = u > 0 ? PasswordStrength.ShortLabel(u) + " · " + N(u, "{0} bit", "{0} bits") : string.Empty;
		ToolTip.SetTip(StrengthText, u > 0 ? PasswordStrength.Describe(u) : null);
		StrengthLevel l = PasswordStrength.Level(u);
		string strKey = l >= StrengthLevel.Strong ? "KpGood" : (l >= StrengthLevel.Fair ? "KpSubtle" : "KpWarn");
		if(this.TryFindResource(strKey, ActualThemeVariant, out object? o) && o is IBrush br)
		{
			StrengthText.Foreground = br;
			StrengthBar.Foreground = br;
		}
	}

	// ---- Generator -----------------------------------------------------

	private string Generate()
	{
		var cs = new PwCharSet();
		if(UpperCheck.IsChecked == true) cs.Add(PwCharSet.UpperCase);
		if(LowerCheck.IsChecked == true) cs.Add(PwCharSet.LowerCase);
		if(DigitCheck.IsChecked == true) cs.Add(PwCharSet.Digits);
		if(SymbolCheck.IsChecked == true) cs.Add(PwCharSet.Special);
		if(cs.Size == 0) cs.Add(PwCharSet.LowerCase);

		var prof = new PwProfile
		{
			GeneratorType = PasswordGeneratorType.CharSet,
			Length = (uint)LengthSlider.Value,
			CharSet = cs,
			ExcludeLookAlike = LookAlikeCheck.IsChecked == true
		};

		if(PwGenerator.Generate(out ProtectedString ps, prof, null, null) != PwgError.Success) return string.Empty;
		return ps.ReadString();
	}

	private void Regenerate()
	{
		LengthText.Text = ((int)LengthSlider.Value).ToString();
		string str = Generate();
		GeneratedText.Text = str;
		GeneratedStrengthText.Text = PasswordStrength.Describe(PasswordStrength.EstimateBits(str));
	}

	private void OnRegenerate(object? sender, RoutedEventArgs e) => Regenerate();

	private void OnUseGenerated(object? sender, RoutedEventArgs e)
	{
		PasswordBox.Text = GeneratedText.Text ?? string.Empty;
		GenerateButton.Flyout!.Hide();
	}

	// ---- Commands ------------------------------------------------------

	private void OnEditClick(object? sender, RoutedEventArgs e) => EditRequested?.Invoke();
	/// <summary>The History button: the view shows the entry's versions.</summary>
	public event Action<PwEntry>? HistoryRequested;

	private void OnHistoryClick(object? sender, RoutedEventArgs e)
	{
		if(m_entry != null && !m_bEditing) HistoryRequested?.Invoke(m_entry);
	}

	private void OnDeleteClick(object? sender, RoutedEventArgs e) => DeleteRequested?.Invoke();
	private void OnCopyUserName(object? sender, RoutedEventArgs e) => CopyUserNameRequested?.Invoke();
	private void OnCopyPassword(object? sender, RoutedEventArgs e) => CopyPasswordRequested?.Invoke();
	private void OnCopyUrl(object? sender, RoutedEventArgs e) => CopyUrlRequested?.Invoke();
	private void OnOpenUrl(object? sender, RoutedEventArgs e) => OpenUrlRequested?.Invoke();

	private void OnKeyDown(object? sender, KeyEventArgs e)
	{
		if(!m_bEditing) return;
		if(e.Key == Key.Escape) { Cancel(); e.Handled = true; }
		else if(e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is TextBox tb && tb != NotesBox)
		{
			Save(); // Enter in a single-line field saves, as the dialog's default button did
			e.Handled = true;
		}
	}

	private void OnCancel(object? sender, RoutedEventArgs e) => Cancel();
	private void OnSave(object? sender, RoutedEventArgs e) => Save();

	public void Cancel()
	{
		if(m_bEditing) Cancelled?.Invoke();
	}

	/// <summary>Hides a revealed password and the generator, before the panel
	/// goes out of sight behind the lock screen.</summary>
	public void HideSecrets()
	{
		m_bOtpShown = false;
		UpdateOtp();
		GenerateButton.Flyout!.Hide();
		IconButton.Flyout!.Hide();
		RevealToggle.IsChecked = false;
		foreach(FieldRow r in m_lFields) if(r.Reveal != null) r.Reveal.IsChecked = false;
	}

	/// <summary>True if leaving the editor now would lose something. The
	/// password filled in for a new entry doesn't count on its own.</summary>
	public bool HasUnsavedEdit
	{
		get
		{
			if(!m_bEditing) return false;
			var lFields = ReadCustomFields();
			if(m_entry == null)
				return new[] { TitleBox, UserNameBox, UrlBox, TagsBox, NotesBox }.Any(tb => !string.IsNullOrEmpty(tb.Text)) ||
					(PasswordBox.Text ?? string.Empty) != m_strNewPassword || lFields.Count > 0 || m_lFiles.Count > 0 ||
					m_otpChange != OtpChange.None || ReadAutoType().Length > 0 || IconChanged(null);

			DateTime? odt = ExpiresSwitch.IsChecked == true ? ExpiryPicker.SelectedDate?.Date : null;
			if(ExpiresSwitch.IsChecked == true && odt == null) return true;
			return IsChanged(m_entry, TitleBox.Text ?? string.Empty, UserNameBox.Text ?? string.Empty,
				PasswordBox.Text ?? string.Empty, UrlBox.Text ?? string.Empty, NotesBox.Text ?? string.Empty,
				ReadTags(), odt, m_lGroups[Math.Max(0, GroupBox.SelectedIndex)]) || CustomFieldsChanged(m_entry, lFields) ||
				AttachmentsChanged(m_entry) || m_otpChange != OtpChange.None || IconChanged(m_entry) || m_entry.AutoType.DefaultSequence.Trim() != ReadAutoType();
		}
	}

	private List<string> ReadTags() => (TagsBox.Text ?? string.Empty)
		.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
		.Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

	/// <summary>Checks the fields and writes them to the entry (a new one is
	/// added to the chosen group). Raises Saved unless something is wrong.</summary>
	public void Save()
	{
		if(!m_bEditing) return;
		string strTitle = TitleBox.Text ?? string.Empty;
		string strUser = UserNameBox.Text ?? string.Empty;
		string strPassword = PasswordBox.Text ?? string.Empty;
		string strUrl = UrlBox.Text ?? string.Empty;
		string strNotes = NotesBox.Text ?? string.Empty;
		List<string> lTags = ReadTags();

		DateTime? odtExpiry = null;
		if(ExpiresSwitch.IsChecked == true)
		{
			if(ExpiryPicker.SelectedDate == null) { ShowError(T("Choose an expiry date, or switch Expires off.")); return; }
			DateTime d = ExpiryPicker.SelectedDate.Value.Date;
			odtExpiry = new DateTime(d.Year, d.Month, d.Day, 23, 59, 59, DateTimeKind.Local).ToUniversalTime();
		}

		var lFields = ReadCustomFields();
		if(CheckCustomFields(lFields) is string strFieldError) { ShowError(strFieldError); return; }

		// Checked as auto-type will read it, so a mistake shows now rather
		// than when something is about to be typed
		string strAutoType = ReadAutoType();
		if(strAutoType.Length > 0 && AutoTypeSequence.Parse(strAutoType, out string? strSeqError) == null)
		{
			ShowError(T("Auto-type: {0}", strSeqError));
			AutoTypeBox.Focus();
			return;
		}

		PwGroup pgTarget = m_lGroups[Math.Max(0, GroupBox.SelectedIndex)];
		PwEntry? pe = m_entry;

		if(pe != null && !IsChanged(pe, strTitle, strUser, strPassword, strUrl, strNotes, lTags, odtExpiry, pgTarget) &&
			!CustomFieldsChanged(pe, lFields) && !AttachmentsChanged(pe) && m_otpChange == OtpChange.None && !IconChanged(pe) &&
			pe.AutoType.DefaultSequence.Trim() == strAutoType)
		{
			Saved?.Invoke(null);
			return;
		}

		// Someone else changed or deleted it meanwhile (merged in while this
		// was open): ask first, as saving puts this version over theirs
		bool bGone = pe != null && m_db.RootGroup.FindEntry(pe.Uuid, true) != pe;
		if(pe != null && !m_bConfirmed && (bGone || pe.LastModificationTime != m_dtEditedFrom) && ConfirmChangedElsewhere != null)
		{
			_ = SaveIfConfirmedAsync(pe, bGone);
			return;
		}

		bool bNew = pe == null;
		pe ??= new PwEntry(true, true);
		if(!bNew) pe.CreateBackup(m_db); // Keep the old version in History

		MemoryProtectionConfig mp = m_db.MemoryProtection;
		pe.Strings.Set(PwDefs.TitleField, Secrets.Protect(mp.ProtectTitle, strTitle));
		pe.Strings.Set(PwDefs.UserNameField, Secrets.Protect(mp.ProtectUserName, strUser));
		pe.Strings.Set(PwDefs.PasswordField, Secrets.Protect(mp.ProtectPassword, strPassword));
		pe.Strings.Set(PwDefs.UrlField, Secrets.Protect(mp.ProtectUrl, strUrl));
		pe.Strings.Set(PwDefs.NotesField, Secrets.Protect(mp.ProtectNotes, strNotes));
		foreach(string strOld in pe.Strings.GetKeys().Where(IsCustomField).ToList())
			if(!lFields.Any(f => f.Name == strOld)) pe.Strings.Remove(strOld); // Removed or renamed
		foreach(var f in lFields)
		{
			ProtectedString? psOld = pe.Strings.Get(f.Name);
			if(psOld != null && psOld.IsProtected == f.Hidden && Secrets.Read(psOld) == f.Value) continue; // Unchanged
			pe.Strings.Set(f.Name, Secrets.Protect(f.Hidden, f.Value));
		}
		if(m_otpChange == OtpChange.Set && m_otpNew != null) Totp.WriteToEntry(pe, m_otpNew, strTitle, strUser);
		else if(m_otpChange == OtpChange.Removed) Totp.RemoveFromEntry(pe);
		if(AttachmentsChanged(bNew ? null : pe))
		{
			pe.Binaries.Clear();
			foreach(AttachmentRow r in m_lFiles) pe.Binaries.Set(r.Name, r.Data);
		}
		SaveIcon(pe);
		pe.Tags = lTags;
		// Typed here, so it needn't be asked about when used. Only when it
		// changed: saving other fields doesn't accept one that came with the file
		if(strAutoType.Length > 0 && pe.AutoType.DefaultSequence.Trim() != strAutoType) AutoTypeTrust?.Trust(pe, strAutoType);
		pe.AutoType.DefaultSequence = strAutoType;
		pe.Expires = odtExpiry.HasValue;
		if(odtExpiry.HasValue) pe.ExpiryTime = odtExpiry.Value;

		// One deleted elsewhere goes back, as new, where it's being saved to
		// (or at the top, if that group went too)
		if(bNew || bGone)
		{
			if(pgTarget != m_db.RootGroup && m_db.RootGroup.FindGroup(pgTarget.Uuid, true) != pgTarget) pgTarget = m_db.RootGroup;
			pgTarget.AddEntry(pe, true);
		}
		else if(pe.ParentGroup != pgTarget)
		{
			pe.ParentGroup?.Entries.Remove(pe);
			pgTarget.AddEntry(pe, true, true);
		}
		pe.Touch(true, false);

		m_entry = pe;
		Saved?.Invoke(pe);
	}

	private async Task SaveIfConfirmedAsync(PwEntry pe, bool bGone)
	{
		if(m_bAsking || ConfirmChangedElsewhere is not Func<PwEntry, bool, Task<bool>> f) return;
		m_bAsking = true;
		bool bSave;
		try { bSave = await f(pe, bGone); }
		finally { m_bAsking = false; }
		if(!bSave || !m_bEditing || m_entry != pe) return;
		m_dtEditedFrom = pe.LastModificationTime; // Seen, and their version goes into the history
		m_bConfirmed = true;
		try { Save(); }
		finally { m_bConfirmed = false; }
	}

	private static bool IsChanged(PwEntry pe, string strTitle, string strUser, string strPassword,
		string strUrl, string strNotes, List<string> lTags, DateTime? odtExpiry, PwGroup pgTarget)
	{
		if(pe.Strings.ReadSafe(PwDefs.TitleField) != strTitle) return true;
		if(pe.Strings.ReadSafe(PwDefs.UserNameField) != strUser) return true;
		if(Secrets.ReadPassword(pe) != strPassword) return true;
		if(pe.Strings.ReadSafe(PwDefs.UrlField) != strUrl) return true;
		if(pe.Strings.ReadSafe(PwDefs.NotesField) != strNotes) return true;
		if(!pe.Tags.SequenceEqual(lTags)) return true;
		if(pe.Expires != odtExpiry.HasValue) return true;
		if(odtExpiry.HasValue && pe.ExpiryTime.ToLocalTime().Date != odtExpiry.Value.ToLocalTime().Date) return true;
		return pe.ParentGroup != pgTarget;
	}

	private void ShowError(string str)
	{
		ErrorText.Text = str;
		ErrorText.IsVisible = true;
	}
}

/// <summary>A row in the editor's group picker.</summary>
public sealed class GroupChoice
{
	public string Name { get; }
	public Thickness Indent { get; }
	public Geometry Icon => Icons.Folder;

	public GroupChoice(string strName, Thickness indent)
	{
		Name = strName;
		Indent = indent;
	}
}
