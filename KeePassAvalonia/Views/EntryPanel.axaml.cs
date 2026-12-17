using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using KeePassAvalonia.Services;
using KeePassAvalonia.ViewModels;
using KeePassLib;
using KeePassLib.Cryptography.PasswordGenerator;
using KeePassLib.Security;

namespace KeePassAvalonia.Views;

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
	public event Action? EditRequested;
	public event Action? DeleteRequested;
	public event Action? CopyUserNameRequested;
	public event Action? CopyPasswordRequested;
	public event Action? CopyUrlRequested;
	public event Action? OpenUrlRequested;

	public bool IsEditing => m_bEditing;
	public bool IsNew => m_bEditing && m_bNewEntry;

	public EntryPanel()
	{
		InitializeComponent();
		RevealIcon.Data = Icons.Eye;

		TitleBox.TextChanged += (_, _) => UpdateAvatar();
		PasswordBox.TextChanged += (_, _) => { if(m_bEditing) UpdateStrength(PasswordStrength.EstimateBits(PasswordBox.Text)); };
		RevealToggle.IsCheckedChanged += (_, _) => ApplyReveal();
		GenerateButton.Flyout!.Opened += (_, _) => Regenerate();
		ExpiresSwitch.IsCheckedChanged += (_, _) =>
		{
			ExpiryPicker.IsEnabled = ExpiresSwitch.IsChecked == true;
			ExpiresStateText.Text = ExpiryPicker.IsEnabled ? "On" : "Off";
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
		AttachedToVisualTree += (_, _) => { if(!m_bEditing && m_entry != null) UpdateStrength(Secrets.EstimateBits(m_entry)); };
		GenerateButton.Flyout!.Closed += (_, _) => GeneratedText.Text = string.Empty;
	}

	public void Init(PwDatabase db) => m_db = db;

	// ---- Viewing -------------------------------------------------------

	/// <summary>Shows an entry read-only (null hides the panel). Ignored while editing.</summary>
	public void ShowEntry(PwEntry? pe)
	{
		if(m_bEditing) return;
		m_entry = pe;
		IsVisible = pe != null;
		if(pe == null)
		{
			foreach(TextBox tb in new[] { TitleBox, UserNameBox, PasswordBox, UrlBox, TagsBox, NotesBox }) tb.Text = string.Empty;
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
		ToolTip.SetTip(ExpiresText, bExpired ? "This entry has expired" : null);
		GroupText.Text = pe.ParentGroup?.Name ?? string.Empty;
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

		uint uHist = pe.History.UCount;
		string strVersions = uHist == 0 ? string.Empty : uHist == 1 ? " · 1 earlier version" : $" · {uHist} earlier versions";
		HistoryText.Text = "Modified " + EntryItem.FriendlyDate(pe.LastModificationTime.ToLocalTime()) + strVersions;
		ToolTip.SetTip(HistoryText, "Created " + pe.CreationTime.ToLocalTime().ToString("d MMM yyyy") +
			", modified " + pe.LastModificationTime.ToLocalTime().ToString("d MMM yyyy HH:mm") + strVersions);

		var lOther = new List<string>();
		int nCustom = pe.Strings.Count(kv => !PwDefs.IsStandardField(kv.Key));
		if(nCustom > 0) lOther.Add(nCustom == 1 ? "1 custom field" : $"{nCustom} custom fields");
		if(pe.Binaries.UCount > 0) lOther.Add(pe.Binaries.UCount == 1 ? "1 attachment" : $"{pe.Binaries.UCount} attachments");
		OtherDataText.Text = lOther.Count > 0 ? $"This entry also has {string.Join(" and ", lOther)}, which are kept as they are." : string.Empty;
		OtherDataText.IsVisible = lOther.Count > 0;
	}

	/// <summary>Empty fields say so while viewing, and hint at what goes
	/// there while editing.</summary>
	private void UpdatePlaceholders()
	{
		bool e = m_bEditing;
		TitleBox.PlaceholderText = e ? "Title" : "Untitled";
		UserNameBox.PlaceholderText = e ? string.Empty : "None";
		PasswordBox.PlaceholderText = e ? string.Empty : "None";
		UrlBox.PlaceholderText = e ? "https://" : "None";
		TagsBox.PlaceholderText = e ? "Separate tags with commas" : "None";
		NotesBox.PlaceholderText = e ? "Recovery codes, security questions, anything else" : "None";
		ExpiresText.PlaceholderText = "Never";
	}

	private void ApplyReveal()
	{
		bool bShow = RevealToggle.IsChecked == true;
		RevealIcon.Data = bShow ? Icons.EyeOff : Icons.Eye;
		ToolTip.SetTip(RevealToggle, bShow ? "Hide password" : "Show password");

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
		StartEditing(pgDefault);
		PasswordBox.Text = ReadPassword();
		ExpiresSwitch.IsChecked = m_entry.Expires;
		ExpiresStateText.Text = m_entry.Expires ? "On" : "Off";
		ExpiryPicker.SelectedDate = m_entry.Expires ? m_entry.ExpiryTime.ToLocalTime().Date : null;
		ExpiryPicker.IsEnabled = m_entry.Expires;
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
		HistoryText.Text = "New entry";
		ToolTip.SetTip(HistoryText, "A strong password has been filled in for you");
		OtherDataText.IsVisible = false;
		ExpiresSwitch.IsChecked = false;
		ExpiresStateText.Text = "Off";
		ExpiryPicker.SelectedDate = null;
		ExpiryPicker.IsEnabled = false;
		PasswordBox.Text = m_strNewPassword = Generate(); // Like classic KeePass: new entries start with a strong password
		FocusTitle();
	}

	private void StartEditing(PwGroup pgDefault)
	{
		m_bEditing = true;
		ErrorText.IsVisible = false;
		LoadGroups(m_entry?.ParentGroup ?? pgDefault);
		SetEditable(true);
		RevealToggle.IsChecked = false;
		ApplyReveal();
		UpdatePlaceholders();
		UpdateAvatar();
	}

	/// <summary>Back to viewing (after Save or Cancel); call ShowEntry next.</summary>
	public void EndEdit()
	{
		m_bEditing = false;
		m_strNewPassword = string.Empty;
		SetEditable(false);
		UpdatePlaceholders();
	}

	private void SetEditable(bool bEdit)
	{
		Root.Classes.Set("view", !bEdit);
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
		Avatar.Background = EntryItem.AvatarBrushFor(strTitle);
	}

	private void UpdateStrength(uint u)
	{
		StrengthBar.Value = PasswordStrength.Fraction(u);
		StrengthText.Text = u > 0 ? $"{PasswordStrength.ShortLabel(u)} · {u} bits" : string.Empty;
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
		GenerateButton.Flyout!.Hide();
		RevealToggle.IsChecked = false;
	}

	/// <summary>True if leaving the editor now would lose something. The
	/// password filled in for a new entry doesn't count on its own.</summary>
	public bool HasUnsavedEdit
	{
		get
		{
			if(!m_bEditing) return false;
			if(m_entry == null)
				return new[] { TitleBox, UserNameBox, UrlBox, TagsBox, NotesBox }.Any(tb => !string.IsNullOrEmpty(tb.Text)) ||
					(PasswordBox.Text ?? string.Empty) != m_strNewPassword;

			DateTime? odt = ExpiresSwitch.IsChecked == true ? ExpiryPicker.SelectedDate?.Date : null;
			if(ExpiresSwitch.IsChecked == true && odt == null) return true;
			return IsChanged(m_entry, TitleBox.Text ?? string.Empty, UserNameBox.Text ?? string.Empty,
				PasswordBox.Text ?? string.Empty, UrlBox.Text ?? string.Empty, NotesBox.Text ?? string.Empty,
				ReadTags(), odt, m_lGroups[Math.Max(0, GroupBox.SelectedIndex)]);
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
			if(ExpiryPicker.SelectedDate == null) { ShowError("Choose an expiry date, or switch Expires off."); return; }
			DateTime d = ExpiryPicker.SelectedDate.Value.Date;
			odtExpiry = new DateTime(d.Year, d.Month, d.Day, 23, 59, 59, DateTimeKind.Local).ToUniversalTime();
		}

		PwGroup pgTarget = m_lGroups[Math.Max(0, GroupBox.SelectedIndex)];
		PwEntry? pe = m_entry;

		if(pe != null && !IsChanged(pe, strTitle, strUser, strPassword, strUrl, strNotes, lTags, odtExpiry, pgTarget))
		{
			Saved?.Invoke(null);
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
		pe.Tags = lTags;
		pe.Expires = odtExpiry.HasValue;
		if(odtExpiry.HasValue) pe.ExpiryTime = odtExpiry.Value;

		if(bNew) pgTarget.AddEntry(pe, true);
		else if(pe.ParentGroup != pgTarget)
		{
			pe.ParentGroup?.Entries.Remove(pe);
			pgTarget.AddEntry(pe, true, true);
		}
		pe.Touch(true, false);

		m_entry = pe;
		Saved?.Invoke(pe);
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
