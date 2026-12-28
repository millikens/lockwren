using System.Security.Cryptography;
using System.Text;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.Droid;

// Bringing entries in and giving them out, and the work it takes to check the key
internal sealed partial class OpenVault
{
	/// <summary>The CSV file's rows. Throws if it isn't one with passwords.</summary>
	public static List<string[]> ReadCsv(byte[] pb, out bool bNotUtf8)
	{
		List<string[]> l;
		try { l = CsvTransfer.Parse(CsvTransfer.Decode(pb, out bNotUtf8)); }
		finally { CryptographicOperations.ZeroMemory(pb); }
		return CsvTransfer.Check(l) is string strProblem ? throw new InvalidDataException(strProblem) : l;
	}

	/// <summary>Everything as a CSV file, which isn't encrypted.</summary>
	public (byte[] Csv, int Entries) WriteCsv()
	{
		using var ms = new MemoryStream();
		int n;
		using(var w = new StreamWriter(ms, new UTF8Encoding(false), leaveOpen: true)) n = CsvTransfer.Export(Database, w);
		byte[] pb = ms.ToArray();
		CryptographicOperations.ZeroMemory(ms.GetBuffer());
		return (pb, n);
	}

	/// <summary>Opens another KeePass file to take entries from. Slow.</summary>
	public static PwDatabase OpenOther(string strPath, CompositeKey key)
	{
		var pd = new PwDatabase();
		pd.Open(IOConnectionInfo.FromPath(strPath), key, null);
		try { DatabaseImport.CheckDepth(pd.RootGroup); return pd; }
		catch(Exception) { pd.Close(); throw; }
	}

	/// <summary>A new group for what's brought in, named after where it's from.</summary>
	public static string ImportName(string strFrom) => T("Imported from {0} {1}", strFrom, ShortDate(DateTime.Now));

	/// <summary>Whether guessing the master password takes less work than it should.</summary>
	public bool IsKeyWeak => KdfPool.Get(Database.KdfParameters.KdfUuid)?.AreParametersWeak(Database.KdfParameters) == true;
	public void Strengthen() => Database.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();
}
