using KeePassLib;
using KeePassLib.Security;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// An entry's earlier versions, kept as KeePass keeps them: copies in the
/// entry's history list, oldest first, written to the file with it. Restoring
/// is KeePass's own: the current version goes into the history first, so
/// nothing is lost, and the database's limits on history still apply.
/// </summary>
public static class EntryHistory
{
	/// <summary>The current version first, then the earlier ones, newest first.</summary>
	public static List<PwEntry> Versions(PwEntry pe)
	{
		var l = new List<PwEntry> { pe };
		for(int i = (int)pe.History.UCount - 1; i >= 0; --i) l.Add(pe.History.GetAt((uint)i));
		return l;
	}

	/// <summary>What a version changed from the one before it, as the names
	/// of the fields shown for an entry.</summary>
	public static List<string> Changes(PwEntry peVersion, PwEntry peBefore)
	{
		var l = new List<string>();
		void Add(bool bChanged, string strField) { if(bChanged && !l.Contains(strField)) l.Add(strField); }
		bool Differs(string strKey) => !Same(peVersion.Strings.Get(strKey), peBefore.Strings.Get(strKey));

		Add(Differs(PwDefs.TitleField), T("Title"));
		Add(Differs(PwDefs.UserNameField), T("Username"));
		Add(Differs(PwDefs.PasswordField), T("Password"));
		Add(Differs(PwDefs.UrlField), T("Website"));
		Add(Differs(PwDefs.NotesField), T("Notes"));
		Add(!peVersion.CustomIconUuid.Equals(peBefore.CustomIconUuid), T("Icon"));
		Add(!peVersion.Tags.SequenceEqual(peBefore.Tags), T("Tags"));
		Add(peVersion.Expires != peBefore.Expires || (peVersion.Expires && peVersion.ExpiryTime != peBefore.ExpiryTime), T("Expires"));
		foreach(string strKey in peVersion.Strings.GetKeys().Union(peBefore.Strings.GetKeys()))
		{
			if(PwDefs.IsStandardField(strKey) || !Differs(strKey)) continue;
			Add(true, Totp.IsTotpField(strKey) ? T("One-time code") : Passkey.IsPasskeyField(strKey) ? T("Passkey") : T("Custom fields"));
		}
		Add(!peVersion.Binaries.EqualsDictionary(peBefore.Binaries), T("Attachments"));
		Add(!peVersion.AutoType.Equals(peBefore.AutoType), T("Auto-type"));
		return l;
	}

	private static bool Same(ProtectedString? ps1, ProtectedString? ps2) =>
		(ps1 == null || ps1.IsEmpty) ? (ps2 == null || ps2.IsEmpty) : (ps2 != null && ps1.Equals(ps2, false));

	/// <summary>Makes an earlier version the current one. The version it
	/// replaces is kept in the history, as KeePass does it.</summary>
	public static void Restore(PwEntry pe, PwEntry peVersion, PwDatabase pd)
	{
		int i = pe.History.IndexOf(peVersion);
		if(i < 0) throw new ArgumentException("Not one of this entry's versions.", nameof(peVersion));
		pe.RestoreFromBackup((uint)i, pd);
		pe.Touch(true, false);
	}
}
