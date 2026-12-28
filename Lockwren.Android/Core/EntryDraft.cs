using KeePassLib;
using KeePassLib.Security;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

/// <summary>A field of the user's own, as typed.</summary>
internal sealed class DraftField
{
	public string Name = "", Value = "";
	public bool Hidden;
}

/// <summary>An entry as it's being edited: everything that can be changed,
/// apart from the entry itself until it's saved. The rules are the desktop
/// app's (EntryPanel.Save).</summary>
internal sealed class EntryDraft
{
	public enum Change { None, Set, Removed }

	public PwEntry? Entry { get; }
	public string Title = "", User = "", Password = "", Url = "", Notes = "", Tags = "", AutoType = "";
	/// <summary>The last day it's good for, or null.</summary>
	public DateTime? Expires;
	public PwGroup Group;
	public readonly List<DraftField> Fields = new();
	/// <summary>Those the entry had keep their data object, so what changed is known by reference.</summary>
	public readonly List<(string Name, ProtectedBinary Data)> Files = new();
	public Change Code, Icon;
	public TotpSettings? NewCode;
	/// <summary>A PNG file, with Change.Set.</summary>
	public byte[]? NewIcon;

	private readonly DateTime? m_odtExpiresOld;

	/// <summary>Shown as a field of the user's own: not built in, and not part of a one-time code or passkey.</summary>
	public static bool IsCustomField(string str) => !PwDefs.IsStandardField(str) && !Totp.IsTotpField(str) && !Passkey.IsPasskeyField(str);

	public static IEnumerable<KeyValuePair<string, ProtectedString>> CustomFields(PwEntry pe) =>
		pe.Strings.Where(kv => IsCustomField(kv.Key)).OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase);

	public EntryDraft(PwEntry? pe, PwGroup pg)
	{
		Entry = pe;
		Group = pe?.ParentGroup ?? pg;
		if(pe == null) return;
		string Read(string str) => Secrets.Read(pe.Strings.GetSafe(str));
		Title = Read(PwDefs.TitleField); User = Read(PwDefs.UserNameField); Password = Read(PwDefs.PasswordField); Url = Read(PwDefs.UrlField); Notes = Read(PwDefs.NotesField);
		Tags = string.Join(", ", pe.Tags);
		AutoType = pe.AutoType.DefaultSequence;
		if(pe.Expires) Expires = m_odtExpiresOld = pe.ExpiryTime.ToLocalTime().Date;
		foreach((string strName, ProtectedString ps) in CustomFields(pe)) Fields.Add(new DraftField { Name = strName, Value = Secrets.Read(ps), Hidden = ps.IsProtected });
		foreach((string strName, ProtectedBinary pb) in pe.Binaries.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)) Files.Add((strName, pb));
	}

	public bool HasCode => Code == Change.Set || (Code == Change.None && Totp.HasTotp(Entry));

	public void SetCode(TotpSettings? s)
	{
		NewCode = s;
		Code = s != null ? Change.Set : Totp.HasTotp(Entry) ? Change.Removed : Change.None;
	}

	/// <summary>Adds a file under a name the entry doesn't have yet.</summary>
	public void AddFile(string strName, byte[] pb)
	{
		if(strName.Length == 0) strName = "Attachment";
		string str = strName;
		for(int i = 2; Files.Any(f => f.Name == str); ++i) str = $"{Path.GetFileNameWithoutExtension(strName)} ({i}){Path.GetExtension(strName)}";
		Files.Add((str, new ProtectedBinary(true, pb)));
	}

	private List<DraftField> UsedFields => Fields.Where(f => f.Name.Trim().Length > 0 || f.Value.Length > 0).ToList();
	private List<string> TagList => Tags.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

	/// <summary>What's wrong with it, or null.</summary>
	public string? Check()
	{
		if(Entry == null && Title.Trim().Length == 0) return T("Give it a name");
		var hs = new HashSet<string>(StringComparer.Ordinal);
		foreach(DraftField f in UsedFields)
		{
			string str = f.Name.Trim();
			if(str.Length == 0) return T("Give each custom field a name, or remove it.");
			if(PwDefs.IsStandardField(str)) return T("“{0}” is a built-in field. Choose another name.", str);
			if(Totp.IsTotpField(str)) return T("“{0}” is used for one-time codes. Choose another name.", str);
			if(Passkey.IsPasskeyField(str)) return T("“{0}” is used for passkeys. Choose another name.", str);
			if(!hs.Add(str)) return T("There are two fields called “{0}”. Give each a different name.", str);
		}
		// Only one typed here: one that came with the file is left as it is
		string strSeq = AutoType.Trim();
		if(strSeq.Length > 0 && strSeq != Entry?.AutoType.DefaultSequence.Trim() && AutoTypeSequence.Parse(strSeq, out string? strError) == null) return T("Auto-type: {0}", strError);
		return null;
	}

	/// <summary>Whether leaving now would lose something.</summary>
	/// <param name="strFirstPassword">Made for a new entry; doesn't count by itself.</param>
	public bool IsChanged(string strFirstPassword = "")
	{
		if(Code != Change.None || Icon != Change.None) return true;
		if(Entry is not PwEntry pe)
			return new[] { Title, User, Url, Notes, Tags, AutoType }.Any(s => s.Trim().Length > 0) || Password != strFirstPassword || Expires != null || UsedFields.Count > 0 || Files.Count > 0;
		return Differs(pe, PwDefs.TitleField, Title.Trim()) || Differs(pe, PwDefs.UserNameField, User.Trim()) || Differs(pe, PwDefs.PasswordField, Password) ||
			Differs(pe, PwDefs.UrlField, Url.Trim()) || Differs(pe, PwDefs.NotesField, Notes) || !pe.Tags.SequenceEqual(TagList) || pe.AutoType.DefaultSequence.Trim() != AutoType.Trim() ||
			Expires?.Date != m_odtExpiresOld || Group != pe.ParentGroup || FieldsChanged(pe) || FilesChanged(pe);
	}

	private static bool Differs(PwEntry pe, string strField, string str)
	{
		string strOld = Secrets.Read(pe.Strings.GetSafe(strField));
		// Spaces around one are only taken off when something else in it changed
		return strOld != str && (strField is PwDefs.PasswordField or PwDefs.NotesField || strOld.Trim() != str);
	}

	private bool FieldsChanged(PwEntry pe)
	{
		var l = UsedFields;
		return CustomFields(pe).Count() != l.Count || l.Any(f => pe.Strings.Get(f.Name.Trim()) is not ProtectedString ps || ps.IsProtected != f.Hidden || Secrets.Read(ps) != f.Value);
	}

	private bool FilesChanged(PwEntry pe) => pe.Binaries.UCount != (uint)Files.Count || Files.Any(f => !ReferenceEquals(pe.Binaries.Get(f.Name), f.Data));

	/// <summary>Puts it into the database, not yet into the file. Call Check first.</summary>
	public PwEntry Save(OpenVault v)
	{
		PwEntry pe = Entry ?? new PwEntry(true, true);
		if(Entry != null) v.Change(pe, p => Write(v, p));
		else { Write(v, pe); Group.AddEntry(pe, true); return pe; }
		if(pe.ParentGroup != Group) v.Move(pe, Group);
		return pe;
	}

	private void Write(OpenVault v, PwEntry pe)
	{
		foreach((string strField, string str) in new[] { (PwDefs.TitleField, Title.Trim()), (PwDefs.UserNameField, User.Trim()), (PwDefs.PasswordField, Password), (PwDefs.UrlField, Url.Trim()), (PwDefs.NotesField, Notes) })
			if(Entry == null || Differs(pe, strField, str)) v.Set(pe, strField, str);

		List<DraftField> l = UsedFields;
		foreach(string str in CustomFields(pe).Select(kv => kv.Key).ToList())
			if(!l.Any(f => f.Name.Trim() == str)) pe.Strings.Remove(str); // Removed or renamed
		foreach(DraftField f in l)
			if(pe.Strings.Get(f.Name.Trim()) is not ProtectedString ps || ps.IsProtected != f.Hidden || Secrets.Read(ps) != f.Value) pe.Strings.Set(f.Name.Trim(), Secrets.Protect(f.Hidden, f.Value));

		if(Code == Change.Set && NewCode != null) Totp.WriteToEntry(pe, NewCode, Title.Trim(), User.Trim());
		else if(Code == Change.Removed) Totp.RemoveFromEntry(pe);
		if(FilesChanged(pe))
		{
			pe.Binaries.Clear();
			foreach((string strName, ProtectedBinary pb) in Files) pe.Binaries.Set(strName, pb);
		}
		if(Icon == Change.Removed) pe.CustomIconUuid = PwUuid.Zero;
		else if(Icon == Change.Set && NewIcon != null) pe.CustomIconUuid = v.KeepIcon(NewIcon);
		pe.Tags = TagList;
		pe.AutoType.DefaultSequence = AutoType.Trim();
		if(Expires?.Date != m_odtExpiresOld)
		{
			pe.Expires = Expires != null;
			if(Expires is DateTime d) pe.ExpiryTime = new DateTime(d.Year, d.Month, d.Day, 23, 59, 59, DateTimeKind.Local).ToUniversalTime();
		}
	}
}
