using System.Globalization;
using System.Text;
using KeePassLib;
using KeePassLib.Security;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>What an import found and did.</summary>
public sealed record CsvImportResult(PwGroup Group, int Entries, string Format);

/// <summary>
/// Reads the CSV files password managers and browsers export, and writes one
/// they can read. Columns are recognised by their header, so Chrome, Edge,
/// Firefox, Safari, Bitwarden, 1Password, LastPass, Proton Pass, KeePassXC and
/// similar files all work without asking which app made them.
/// </summary>
public static class CsvTransfer
{
	private enum Col { Ignore, Custom, Title, UserName, Password, Url, Notes, Group, Totp, Tags }
	private const int MaxGroupDepth = 32;

	// Header names (lower case, no spaces or underscores) and what they hold
	private static readonly Dictionary<string, Col> g_dCols = new Dictionary<string, Col>
	{
		["title"] = Col.Title, ["name"] = Col.Title, ["account"] = Col.Title, ["itemname"] = Col.Title,
		["username"] = Col.UserName, ["user"] = Col.UserName, ["login"] = Col.UserName, ["loginusername"] = Col.UserName,
		["email"] = Col.UserName, ["username/email"] = Col.UserName,
		["password"] = Col.Password, ["loginpassword"] = Col.Password, ["pass"] = Col.Password,
		["url"] = Col.Url, ["loginuri"] = Col.Url, ["website"] = Col.Url, ["web site"] = Col.Url, ["uri"] = Col.Url,
		["notes"] = Col.Notes, ["note"] = Col.Notes, ["extra"] = Col.Notes, ["comments"] = Col.Notes, ["comment"] = Col.Notes,
		["group"] = Col.Group, ["folder"] = Col.Group, ["grouping"] = Col.Group, ["category"] = Col.Group, ["vault"] = Col.Group,
		["totp"] = Col.Totp, ["logintotp"] = Col.Totp, ["otpauth"] = Col.Totp, ["otp"] = Col.Totp, ["onetimepassword"] = Col.Totp,
		["otpurl"] = Col.Totp,
		["tags"] = Col.Tags,
		// Bookkeeping columns that mean nothing in a KeePass entry
		["guid"] = Col.Ignore, ["httprealm"] = Col.Ignore, ["formactionorigin"] = Col.Ignore, ["timecreated"] = Col.Ignore,
		["timelastused"] = Col.Ignore, ["timepasswordchanged"] = Col.Ignore, ["favorite"] = Col.Ignore, ["fav"] = Col.Ignore,
		["reprompt"] = Col.Ignore, ["type"] = Col.Ignore, ["archived"] = Col.Ignore, ["icon"] = Col.Ignore,
		["lastmodified"] = Col.Ignore, ["created"] = Col.Ignore, ["createtime"] = Col.Ignore, ["modifytime"] = Col.Ignore,
		["fields"] = Col.Custom, ["vaultid"] = Col.Ignore, ["id"] = Col.Ignore
	};

	// ---- Reading ---------------------------------------------------------

	/// <summary>The file's text: UTF-8 (or UTF-16 with a byte order mark), as
	/// password managers export; anything else (an old spreadsheet save) is
	/// read in the older encoding that matches the computer's language, such
	/// as Cyrillic or Shift-JIS, which is what spreadsheets save in, rather than
	/// turned into "�". Western European if there's none.</summary>
	public static string Decode(byte[] pb, out bool bNotUtf8)
	{
		bNotUtf8 = false;
		if(pb.Length >= 2 && ((pb[0] == 0xFF && pb[1] == 0xFE) || (pb[0] == 0xFE && pb[1] == 0xFF)))
		{
			using var sr = new StreamReader(new MemoryStream(pb), Encoding.UTF8, true);
			return sr.ReadToEnd();
		}
		int iStart = pb.Length >= 3 && pb[0] == 0xEF && pb[1] == 0xBB && pb[2] == 0xBF ? 3 : 0;
		try { return new UTF8Encoding(false, true).GetString(pb, iStart, pb.Length - iStart); }
		catch(DecoderFallbackException) { }
		bNotUtf8 = true;
		Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
		int iCodePage = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
		Encoding enc;
		try { enc = iCodePage is 0 or 65001 ? Encoding.GetEncoding(1252) : Encoding.GetEncoding(iCodePage); }
		catch(Exception ex) when(ex is ArgumentException or NotSupportedException) { enc = Encoding.GetEncoding(1252); }
		return enc.GetString(pb);
	}

	/// <summary>Splits CSV text into rows (RFC 4180: quoted fields may hold
	/// commas, quotes and line breaks). The delimiter is a comma, or a
	/// semicolon or tab if the first line has more of those.</summary>
	public static List<string[]> Parse(string strText)
	{
		if(strText.Length > 0 && strText[0] == (char)0xFEFF) strText = strText[1..]; // Byte order mark
		int iEol = strText.IndexOf('\n');
		string strFirst = iEol >= 0 ? strText[..iEol] : strText;
		char chDelim = ',';
		int nComma = strFirst.Count(c => c == ','), nSemi = strFirst.Count(c => c == ';'), nTab = strFirst.Count(c => c == '\t');
		if(nSemi > nComma && nSemi >= nTab) chDelim = ';';
		else if(nTab > nComma && nTab > nSemi) chDelim = '\t';

		var lRows = new List<string[]>();
		var lRow = new List<string>();
		var sb = new StringBuilder();
		bool bQuoted = false, bFieldStarted = false;
		for(int i = 0; i < strText.Length; ++i)
		{
			char c = strText[i];
			if(bQuoted)
			{
				if(c == '"')
				{
					if(i + 1 < strText.Length && strText[i + 1] == '"') { sb.Append('"'); ++i; }
					else bQuoted = false;
				}
				else if(c != '\r' || i + 1 >= strText.Length || strText[i + 1] != '\n') sb.Append(c); // Line breaks become \n
				continue;
			}
			if(c == '"' && sb.Length == 0) { bQuoted = true; bFieldStarted = true; }
			else if(c == chDelim) { lRow.Add(sb.ToString()); sb.Clear(); bFieldStarted = false; }
			else if(c == '\r') { }
			else if(c == '\n')
			{
				lRow.Add(sb.ToString()); sb.Clear(); bFieldStarted = false;
				if(lRow.Count > 1 || lRow[0].Length > 0) lRows.Add(lRow.ToArray());
				lRow.Clear();
			}
			else { sb.Append(c); bFieldStarted = true; }
		}
		if(bFieldStarted || sb.Length > 0 || lRow.Count > 0)
		{
			lRow.Add(sb.ToString());
			if(lRow.Count > 1 || lRow[0].Length > 0) lRows.Add(lRow.ToArray());
		}
		return lRows;
	}

	private static string Normalize(string strHeader) =>
		strHeader.Trim().ToLowerInvariant().Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty);

	/// <summary>A guess at which app made the file, for the confirmation;
	/// "CSV" (as it is) if none.</summary>
	public static string DescribeFormat(string[] vHeader)
	{
		var hs = vHeader.Select(Normalize).ToHashSet();
		if(hs.Contains("loginuri") && hs.Contains("loginpassword")) return "Bitwarden";
		if(hs.Contains("httprealm") || hs.Contains("formactionorigin")) return "Firefox";
		if(hs.Contains("grouping") && hs.Contains("extra")) return "LastPass";
		if(hs.Contains("otpauth") && hs.Contains("archived")) return "1Password";
		if(hs.Contains("group") && hs.Contains("lastmodified")) return "KeePassXC";
		if(hs.Contains("vault") && hs.Contains("createtime")) return "Proton Pass";
		if(hs.SetEquals(new[] { "name", "url", "username", "password", "note" }) ||
			hs.SetEquals(new[] { "name", "url", "username", "password" })) return T("Chrome or Edge");
		if(hs.Contains("otpauth") && hs.Contains("title")) return T("Safari or Apple Passwords");
		return "CSV";
	}

	/// <summary>Null if the rows can be imported, otherwise why not.</summary>
	public static string? Check(List<string[]> lRows)
	{
		if(lRows.Count < 2) return T("The file has no entries to import.");
		var cols = lRows[0].Select(h => g_dCols.GetValueOrDefault(Normalize(h), Col.Custom)).ToList();
		if(!cols.Contains(Col.Password) && !cols.Contains(Col.UserName))
			return T("The file has no Password or Username column, so it doesn't look like a password export.");
		return null;
	}

	/// <summary>Adds the rows (the first is the header) as entries in a new
	/// group under the root. A Group/Folder column becomes subgroups.</summary>
	public static CsvImportResult Import(PwDatabase pd, List<string[]> lRows, string strGroupName)
	{
		string[] vHeader = lRows[0];
		var cols = vHeader.Select(h => g_dCols.GetValueOrDefault(Normalize(h), Col.Custom)).ToArray();
		// Only the first column of each kind is used; later ones become custom fields
		var hsSeen = new HashSet<Col>();
		for(int i = 0; i < cols.Length; ++i)
			if(cols[i] is not (Col.Ignore or Col.Custom) && !hsSeen.Add(cols[i])) cols[i] = Col.Custom;

		// KeePassXC starts every path with its root group ("Root/Email"); that level isn't wanted
		int iGroup = Array.IndexOf(cols, Col.Group);
		bool bStripRoot = iGroup >= 0 && lRows.Skip(1).All(v => iGroup >= v.Length || v[iGroup].Trim().Length == 0 ||
			v[iGroup].Trim() == "Root" || v[iGroup].Trim().StartsWith("Root/", StringComparison.Ordinal));

		// Built apart and added at the end, so a failure part-way adds nothing
		var pgImport = new PwGroup(true, true, strGroupName, PwIcon.Folder);
		MemoryProtectionConfig mp = pd.MemoryProtection;
		int n = 0;

		foreach(string[] v in lRows.Skip(1))
		{
			string Get(Col c) { int i = Array.IndexOf(cols, c); return i >= 0 && i < v.Length ? v[i].Trim() : string.Empty; }
			if(v.All(s => s.Trim().Length == 0)) continue;

			var pe = new PwEntry(true, true);
			string strUrl = Get(Col.Url);
			string strTitle = Get(Col.Title);
			if(strTitle.Length == 0) strTitle = ViewModels.EntryItem.GetHost(strUrl);
			pe.Strings.Set(PwDefs.TitleField, Secrets.Protect(mp.ProtectTitle, strTitle));
			pe.Strings.Set(PwDefs.UserNameField, Secrets.Protect(mp.ProtectUserName, Get(Col.UserName)));
			pe.Strings.Set(PwDefs.PasswordField, Secrets.Protect(mp.ProtectPassword, RawField(v, cols, Col.Password)));
			pe.Strings.Set(PwDefs.UrlField, Secrets.Protect(mp.ProtectUrl, strUrl));
			pe.Strings.Set(PwDefs.NotesField, Secrets.Protect(mp.ProtectNotes, Get(Col.Notes)));
			string strTags = Get(Col.Tags);
			if(strTags.Length > 0)
				pe.Tags = strTags.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
					.Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

			string strTotp = Get(Col.Totp);
			if(strTotp.Length > 0)
			{
				TotpSettings? s = Totp.Parse(strTotp, out _);
				if(s != null) { Totp.WriteToEntry(pe, s, strTitle, Get(Col.UserName)); s.Clear(); }
				else pe.Strings.Set(T("One-time code (imported)"), Secrets.Protect(true, strTotp));
			}

			for(int i = 0; i < cols.Length && i < v.Length; ++i)
			{
				if(cols[i] != Col.Custom || v[i].Trim().Length == 0) continue;
				string strName = vHeader[i].Trim();
				// A column can't pose as a field with a meaning of its own (a passkey's, a code's)
				if(strName.Length == 0 || PwDefs.IsStandardField(strName) || Totp.IsTotpField(strName) || Passkey.IsPasskeyField(strName)) strName = T("Column {0}", i + 1);
				pe.Strings.Set(strName, new ProtectedString(false, v[i].Trim()));
			}

			string strPath = Get(Col.Group);
			if(bStripRoot) strPath = strPath == "Root" ? string.Empty : strPath.StartsWith("Root/", StringComparison.Ordinal) ? strPath[5..] : strPath;
			GroupFor(pgImport, strPath).AddEntry(pe, true);
			++n;
		}
		pd.RootGroup.AddGroup(pgImport, true);
		return new CsvImportResult(pgImport, n, DescribeFormat(vHeader));
	}

	/// <summary>The password as written: spaces at either end can be part of it.</summary>
	private static string RawField(string[] v, Col[] cols, Col c)
	{
		int i = Array.IndexOf(cols, c);
		return i >= 0 && i < v.Length ? v[i] : string.Empty;
	}

	/// <summary>The subgroup for a path such as "Work/Servers", made as needed.</summary>
	private static PwGroup GroupFor(PwGroup pgImport, string strPath)
	{
		PwGroup pg = pgImport;
		// A path deeper than any real one is cut short: thousands of levels
		// would make every later walk through the tree overflow the stack
		foreach(string strName in strPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaxGroupDepth))
		{
			PwGroup? pgSub = pg.Groups.FirstOrDefault(g => g.Name == strName);
			if(pgSub == null)
			{
				pgSub = new PwGroup(true, true, strName, PwIcon.Folder);
				pg.AddGroup(pgSub, true);
			}
			pg = pgSub;
		}
		return pg;
	}

	// ---- Writing ---------------------------------------------------------

	/// <summary>Every entry outside the recycle bin, in the column layout
	/// KeePassXC uses, which Bitwarden, 1Password, Proton Pass and others
	/// import as well. Returns the number of entries.</summary>
	public static int Export(PwDatabase pd, TextWriter w)
	{
		PwGroup? pgBin = pd.RecycleBinEnabled ? pd.RootGroup.FindGroup(pd.RecycleBinUuid, true) : null;
		w.Write("\"Group\",\"Title\",\"Username\",\"Password\",\"URL\",\"Notes\",\"TOTP\",\"Tags\",\"Last Modified\",\"Created\"\r\n");
		int n = 0;
		foreach(PwEntry pe in pd.RootGroup.GetEntries(true))
		{
			if(pgBin != null && (pe.ParentGroup == pgBin || pe.ParentGroup?.IsContainedIn(pgBin) == true)) continue;
			string strTotp = string.Empty;
			if(Totp.HasTotp(pe))
			{
				strTotp = pe.Strings.Get(Totp.OtpField) is ProtectedString psOtp ? Secrets.Read(psOtp) : string.Empty;
				if(strTotp.Length == 0 && Totp.FromEntry(pe) is TotpSettings s)
				{
					var peTmp = new PwEntry(false, false);
					Totp.WriteToEntry(peTmp, s, pe.Strings.ReadSafe(PwDefs.TitleField), pe.Strings.ReadSafe(PwDefs.UserNameField));
					strTotp = Secrets.Read(peTmp.Strings.Get(Totp.OtpField)!);
					s.Clear();
				}
			}
			string[] v =
			{
				pe.ParentGroup?.GetFullPath("/", false) ?? string.Empty,
				pe.Strings.ReadSafe(PwDefs.TitleField),
				pe.Strings.ReadSafe(PwDefs.UserNameField),
				Secrets.Read(pe.Strings.GetSafe(PwDefs.PasswordField)),
				pe.Strings.ReadSafe(PwDefs.UrlField),
				pe.Strings.ReadSafe(PwDefs.NotesField),
				strTotp,
				string.Join(",", pe.Tags),
				pe.LastModificationTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
				pe.CreationTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
			};
			w.Write(string.Join(",", v.Select(Quote)));
			w.Write("\r\n");
			++n;
		}
		return n;
	}

	private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
