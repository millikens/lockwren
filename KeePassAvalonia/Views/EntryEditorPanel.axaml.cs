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

/// <summary>Edits an entry in place of the details panel (or a new one).
/// Nothing is written to the entry until Save.</summary>
public partial class EntryEditorPanel : UserControl
{
	private readonly PwDatabase m_db;
	private readonly PwEntry? m_entry;
	private readonly List<PwGroup> m_lGroups = new List<PwGroup>();

	/// <summary>Raised after Save with the saved entry, or null if nothing changed.</summary>
	public event Action<PwEntry?>? Saved;
	public event Action? Cancelled;

	public bool IsNew => m_entry == null;
	public PwEntry? Entry => m_entry;

	public EntryEditorPanel() { InitializeComponent(); m_db = new PwDatabase(); }

	public EntryEditorPanel(PwDatabase db, PwEntry? pe, PwGroup pgDefault)
	{
		InitializeComponent();
		m_db = db;
		m_entry = pe;

		// Groups, indented by depth; the recycle bin is not offered
		PwGroup? pgBin = db.RecycleBinEnabled ? db.RootGroup.FindGroup(db.RecycleBinUuid, true) : null;
		var lChoices = new List<GroupChoice>();
		void AddGroup(PwGroup pg, int nDepth)
		{
			if(pg == pgBin) return;
			m_lGroups.Add(pg);
			lChoices.Add(new GroupChoice(pg.Name, new Thickness(nDepth * 18, 0, 0, 0)));
			foreach(PwGroup pgSub in pg.Groups) AddGroup(pgSub, nDepth + 1);
		}
		AddGroup(db.RootGroup, 0);
		GroupBox.ItemsSource = lChoices;
		int iGroup = m_lGroups.IndexOf(pe?.ParentGroup ?? pgDefault);
		GroupBox.SelectedIndex = iGroup >= 0 ? iGroup : 0;

		bool bNew = pe == null;
		ModeText.Text = bNew ? "NEW ENTRY" : "EDITING";
		RevealIcon.Data = Icons.Eye;
		GenerateIcon.Data = Icons.Dice;

		if(pe != null)
		{
			TitleBox.Text = pe.Strings.ReadSafe(PwDefs.TitleField);
			UserNameBox.Text = pe.Strings.ReadSafe(PwDefs.UserNameField);
			PasswordBox.Text = pe.Strings.ReadSafe(PwDefs.PasswordField);
			UrlBox.Text = pe.Strings.ReadSafe(PwDefs.UrlField);
			NotesBox.Text = pe.Strings.ReadSafe(PwDefs.NotesField);
			TagsBox.Text = string.Join(", ", pe.Tags);
			if(pe.Expires)
			{
				ExpiresCheck.IsChecked = true;
				ExpiryPicker.SelectedDate = pe.ExpiryTime.ToLocalTime().Date;
			}

			uint uHist = pe.History.UCount;
			HistoryText.Text = "Modified " + EntryItem.FriendlyDate(pe.LastModificationTime.ToLocalTime()) +
				" · created " + EntryItem.FriendlyDate(pe.CreationTime.ToLocalTime()) +
				(uHist == 0 ? string.Empty : uHist == 1 ? " · 1 earlier version" : $" · {uHist} earlier versions");

			var lOther = new List<string>();
			int nCustom = pe.Strings.Count(kv => !PwDefs.IsStandardField(kv.Key));
			if(nCustom > 0) lOther.Add(nCustom == 1 ? "1 custom field" : $"{nCustom} custom fields");
			if(pe.Binaries.UCount > 0) lOther.Add(pe.Binaries.UCount == 1 ? "1 attachment" : $"{pe.Binaries.UCount} attachments");
			OtherDataText.Text = lOther.Count > 0 ? $"This entry also has {string.Join(" and ", lOther)}, which are kept as they are." : string.Empty;
			OtherDataText.IsVisible = lOther.Count > 0;
		}
		else
		{
			HistoryText.Text = "A strong password is filled in for you";
			PasswordBox.Text = Generate(); // Like classic KeePass: new entries start with a strong password
		}

		TitleBox.TextChanged += (_, _) => UpdateAvatar();
		PasswordBox.TextChanged += (_, _) => UpdateStrength();
		RevealToggle.IsCheckedChanged += (_, _) =>
		{
			bool bShow = RevealToggle.IsChecked == true;
			PasswordBox.PasswordChar = bShow ? '\0' : '•';
			RevealIcon.Data = bShow ? Icons.EyeOff : Icons.Eye;
			ToolTip.SetTip(RevealToggle, bShow ? "Hide password" : "Show password");
		};
		GenerateButton.Flyout!.Opened += (_, _) => Regenerate();
		ExpiresCheck.IsCheckedChanged += (_, _) =>
		{
			ExpiryPicker.IsEnabled = ExpiresCheck.IsChecked == true;
			if(ExpiryPicker.IsEnabled && ExpiryPicker.SelectedDate == null)
				ExpiryPicker.SelectedDate = DateTime.Today.AddYears(1);
		};
		LengthSlider.PropertyChanged += (_, e) => { if(e.Property == Slider.ValueProperty) Regenerate(); };
		foreach(CheckBox cb in new[] { UpperCheck, LowerCheck, DigitCheck, SymbolCheck, LookAlikeCheck })
			cb.IsCheckedChanged += (_, _) => Regenerate();

		KeyDown += OnKeyDown;
		AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
		{
			TitleBox.Focus();
			TitleBox.CaretIndex = TitleBox.Text?.Length ?? 0; // No big selection on open
		});

		ExpiryPicker.IsEnabled = ExpiresCheck.IsChecked == true;
		UpdateAvatar();
		UpdateStrength();
	}

	private void UpdateAvatar()
	{
		string strTitle = TitleBox.Text ?? string.Empty;
		char ch = strTitle.FirstOrDefault(char.IsLetterOrDigit);
		AvatarText.Text = ch == default ? "?" : char.ToUpperInvariant(ch).ToString();
		Avatar.Background = EntryItem.AvatarBrushFor(strTitle);
	}

	private void UpdateStrength()
	{
		uint u = PasswordStrength.EstimateBits(PasswordBox.Text);
		StrengthBar.Value = PasswordStrength.Fraction(u);
		StrengthText.Text = u > 0 ? $"{PasswordStrength.ShortLabel(u)} · {u} bits" : string.Empty;
		ToolTip.SetTip(StrengthText, PasswordStrength.Describe(u));
		StrengthLevel l = PasswordStrength.Level(u);
		string strKey = l >= StrengthLevel.Strong ? "KpGood" : (l >= StrengthLevel.Fair ? "KpSubtle" : "KpWarn");
		if(this.TryFindResource(strKey, ActualThemeVariant, out object? o) && o is IBrush br)
		{
			StrengthText.Foreground = br;
			StrengthBar.Foreground = br;
		}
	}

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

	/// <summary>Opens the generator panel (also used by the UI previews).</summary>
	public void ShowGenerator() => GenerateButton.Flyout!.ShowAt(GenerateButton);

	private void OnRegenerate(object? sender, RoutedEventArgs e) => Regenerate();

	private void OnUseGenerated(object? sender, RoutedEventArgs e)
	{
		PasswordBox.Text = GeneratedText.Text ?? string.Empty;
		GenerateButton.Flyout!.Hide();
	}

	private void OnKeyDown(object? sender, KeyEventArgs e)
	{
		if(e.Key == Key.Escape) { Cancel(); e.Handled = true; }
		else if(e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is TextBox tb && tb != NotesBox)
		{
			Save(); // Enter in a single-line field saves, as the dialog's default button did
			e.Handled = true;
		}
	}

	private void OnCancel(object? sender, RoutedEventArgs e) => Cancel();
	private void OnSave(object? sender, RoutedEventArgs e) => Save();

	public void Cancel() => Cancelled?.Invoke();

	/// <summary>Checks the fields and writes them to the entry (a new one is
	/// added to the chosen group). Raises Saved unless something is wrong.</summary>
	public void Save()
	{
		string strTitle = TitleBox.Text ?? string.Empty;
		string strUser = UserNameBox.Text ?? string.Empty;
		string strPassword = PasswordBox.Text ?? string.Empty;
		string strUrl = UrlBox.Text ?? string.Empty;
		string strNotes = NotesBox.Text ?? string.Empty;
		List<string> lTags = (TagsBox.Text ?? string.Empty)
			.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

		DateTime? odtExpiry = null;
		if(ExpiresCheck.IsChecked == true)
		{
			if(ExpiryPicker.SelectedDate == null) { ShowError("Choose an expiry date, or untick Expires."); return; }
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
		pe.Strings.Set(PwDefs.TitleField, new ProtectedString(mp.ProtectTitle, strTitle));
		pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(mp.ProtectUserName, strUser));
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(mp.ProtectPassword, strPassword));
		pe.Strings.Set(PwDefs.UrlField, new ProtectedString(mp.ProtectUrl, strUrl));
		pe.Strings.Set(PwDefs.NotesField, new ProtectedString(mp.ProtectNotes, strNotes));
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

		Saved?.Invoke(pe);
	}

	private static bool IsChanged(PwEntry pe, string strTitle, string strUser, string strPassword,
		string strUrl, string strNotes, List<string> lTags, DateTime? odtExpiry, PwGroup pgTarget)
	{
		if(pe.Strings.ReadSafe(PwDefs.TitleField) != strTitle) return true;
		if(pe.Strings.ReadSafe(PwDefs.UserNameField) != strUser) return true;
		if(pe.Strings.ReadSafe(PwDefs.PasswordField) != strPassword) return true;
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
