using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Lockwren.Services;
using Lockwren.ViewModels;
using KeePassLib;
using KeePassLib.Cryptography.PasswordGenerator;
using KeePassLib.Security;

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
	public event Action? EditRequested;
	public event Action? DeleteRequested;
	public event Action? CopyUserNameRequested;
	public event Action? CopyPasswordRequested;
	public event Action? CopyUrlRequested;
	public event Action? OpenUrlRequested;
	/// <summary>Copy a custom field: its value and a name for the status message.</summary>
	public event Action<string, string>? CopyFieldRequested;

	private readonly List<FieldRow> m_lFields = new List<FieldRow>();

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
			ClearFields();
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

		uint uBin = pe.Binaries.UCount;
		OtherDataText.Text = uBin == 0 ? string.Empty :
			(uBin == 1 ? "This entry also has 1 attachment, which is kept as it is." : $"This entry also has {uBin} attachments, which are kept as they are.");
		OtherDataText.IsVisible = uBin > 0;

		LoadCustomFields(pe);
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
		foreach(var kv in pe.Strings.Where(kv => !PwDefs.IsStandardField(kv.Key))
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
		AutomationProperties.SetName(r.ValueBox, r.Name.Length > 0 ? r.Name : "Field value");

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
				r.ValueBox.IsUndoEnabled = !r.IsHidden;
				r.Reveal.IsVisible = r.IsHidden;
				r.Reveal.IsChecked = false;
				ApplyFieldReveal(r);
			};
			buttons.Children.Add(r.HideToggle);

			var remove = new Button { Content = new Path { Classes = { "icon" }, Data = Icons.Trash } };
			remove.Classes.Add("iconButton");
			ToolTip.SetTip(remove, "Remove field");
			AutomationProperties.SetName(remove, "Remove field");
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
			ToolTip.SetTip(copy, "Copy " + r.Name);
			AutomationProperties.SetName(copy, "Copy " + r.Name);
			copy.Click += (_, _) => CopyFieldRequested?.Invoke(r.Stored != null ? Secrets.Read(r.Stored) : string.Empty, r.Name);
			buttons.Children.Add(copy);
		}
		r.ValueBox.InnerRightContent = buttons;

		var sp = new StackPanel();
		if(m_bEditing)
		{
			r.NameBox = new TextBox { Text = r.Name, PlaceholderText = "Field name", Margin = new Thickness(0, 0, 0, 6) };
			r.NameBox.Classes.Add("field");
			AutomationProperties.SetName(r.NameBox, "Field name");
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
			ToolTip.SetTip(r.Reveal, bShow ? "Hide value" : "Show value");
			AutomationProperties.SetName(r.Reveal, bShow ? "Hide value" : "Show value");
		}
		if(r.HideToggle != null)
		{
			// The icon shows the field's state: locked while hidden, unlocked while plain
			((Path)r.HideToggle.Content!).Data = r.IsHidden ? Icons.Lock : Icons.Unlock;
			string strTip = r.IsHidden ? "Hidden and encrypted in memory. Click to make it a plain field"
				: "Hide this value, like a password";
			ToolTip.SetTip(r.HideToggle, strTip);
			AutomationProperties.SetName(r.HideToggle, "Hide value");
		}

		if(!m_bEditing)
		{
			bool bEmpty = r.Stored == null || r.Stored.IsEmpty;
			r.ValueBox.PlaceholderText = "None";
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
			if(f.Name.Length == 0) return "Give each custom field a name, or remove it.";
			if(PwDefs.IsStandardField(f.Name)) return $"“{f.Name}” is a built-in field. Choose another name.";
			if(!hs.Add(f.Name)) return $"There are two fields called “{f.Name}”. Give each a different name.";
		}
		return null;
	}

	private static bool CustomFieldsChanged(PwEntry pe, List<(string Name, string Value, bool Hidden)> l)
	{
		var lOld = pe.Strings.Where(kv => !PwDefs.IsStandardField(kv.Key)).ToList();
		if(lOld.Count != l.Count) return true;
		foreach(var f in l)
		{
			ProtectedString? ps = pe.Strings.Get(f.Name);
			if(ps == null || PwDefs.IsStandardField(f.Name)) return true;
			if(ps.IsProtected != f.Hidden || Secrets.Read(ps) != f.Value) return true;
		}
		return false;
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
		LoadCustomFields(m_entry);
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
		ClearFields();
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
		AddFieldButton.IsVisible = bEdit;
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
					(PasswordBox.Text ?? string.Empty) != m_strNewPassword || lFields.Count > 0;

			DateTime? odt = ExpiresSwitch.IsChecked == true ? ExpiryPicker.SelectedDate?.Date : null;
			if(ExpiresSwitch.IsChecked == true && odt == null) return true;
			return IsChanged(m_entry, TitleBox.Text ?? string.Empty, UserNameBox.Text ?? string.Empty,
				PasswordBox.Text ?? string.Empty, UrlBox.Text ?? string.Empty, NotesBox.Text ?? string.Empty,
				ReadTags(), odt, m_lGroups[Math.Max(0, GroupBox.SelectedIndex)]) || CustomFieldsChanged(m_entry, lFields);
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

		var lFields = ReadCustomFields();
		if(CheckCustomFields(lFields) is string strFieldError) { ShowError(strFieldError); return; }

		PwGroup pgTarget = m_lGroups[Math.Max(0, GroupBox.SelectedIndex)];
		PwEntry? pe = m_entry;

		if(pe != null && !IsChanged(pe, strTitle, strUser, strPassword, strUrl, strNotes, lTags, odtExpiry, pgTarget) &&
			!CustomFieldsChanged(pe, lFields))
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
		foreach(string strOld in pe.Strings.GetKeys().Where(k => !PwDefs.IsStandardField(k)).ToList())
			if(!lFields.Any(f => f.Name == strOld)) pe.Strings.Remove(strOld); // Removed or renamed
		foreach(var f in lFields)
		{
			ProtectedString? psOld = pe.Strings.Get(f.Name);
			if(psOld != null && psOld.IsProtected == f.Hidden && Secrets.Read(psOld) == f.Value) continue; // Unchanged
			pe.Strings.Set(f.Name, Secrets.Protect(f.Hidden, f.Value));
		}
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
