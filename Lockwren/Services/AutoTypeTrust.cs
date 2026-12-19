using System.Security.Cryptography;
using System.Text;
using KeePassLib;

namespace Lockwren.Services;

/// <summary>
/// Auto-type sequences accepted on this computer, so they're typed without
/// the question that other unusual sequences get: ones saved in Lockwren's
/// editor, and ones the question was told not to ask about again.
/// Kept in the settings file, not the database: a sequence planted in a
/// shared or synced file mustn't bring its own approval with it. Each is a
/// hash of the entry and the exact sequence, so a sequence changed anywhere
/// else is asked about again, and the file doesn't hold the sequences
/// themselves (they may contain typed text).
/// </summary>
public sealed class AutoTypeTrust
{
	/// <summary>Oldest are dropped beyond this; they're asked about again.</summary>
	public const int MaxRemembered = 1000;

	private readonly AppSettings m_s;

	public AutoTypeTrust(AppSettings s) { m_s = s; }

	internal static string Key(PwEntry pe, string strSequence) => Convert.ToHexString(
		SHA256.HashData(Encoding.UTF8.GetBytes(pe.Uuid.ToHexString() + "\n" + strSequence.Trim())));

	/// <summary>True for the usual login, and for sequences accepted here for this entry.</summary>
	public bool IsTrusted(PwEntry pe, string strSequence) =>
		AutoTypeSequence.IsDefault(strSequence) || m_s.TrustedAutoTypeSequences.Contains(Key(pe, strSequence));

	public void Trust(PwEntry pe, string strSequence)
	{
		if(AutoTypeSequence.IsDefault(strSequence) || string.IsNullOrWhiteSpace(strSequence)) return;
		string strKey = Key(pe, strSequence);
		List<string> l = m_s.TrustedAutoTypeSequences;
		l.Remove(strKey);
		l.Add(strKey); // Newest last
		if(l.Count > MaxRemembered) l.RemoveRange(0, l.Count - MaxRemembered);
		m_s.Save();
	}
}
