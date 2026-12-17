using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;

if(args.Length < 2) { Console.Error.WriteLine("Usage: Lockwren.SampleDb <file.kdbx> <master password>"); return 1; }
string strPath = Path.GetFullPath(args[0]);
if(File.Exists(strPath)) { Console.Error.WriteLine("Refusing to overwrite " + strPath); return 1; }

// Made-up data only
var pd = new PwDatabase();
var key = new CompositeKey();
key.AddUserKey(new KcpPassword(args[1]));
pd.New(IOConnectionInfo.FromPath(strPath), key);
pd.Name = "Personal";
pd.RootGroup.Name = "Personal";
pd.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();

PwGroup Group(string strName)
{
	var pg = new PwGroup(true, true, strName, PwIcon.Folder);
	pd.RootGroup.AddGroup(pg, true);
	return pg;
}

PwGroup pgBank = Group("Banking"), pgMail = Group("Email"), pgShop = Group("Shopping"),
	pgWork = Group("Work"), pgSocial = Group("Social");

void Add(PwGroup pg, string strTitle, string strUser, string strPw, string strUrl,
	int nDaysAgo, int? nExpiresInDays = null, string strNotes = "", params string[] vTags)
{
	var pe = new PwEntry(true, true);
	pe.Strings.Set(PwDefs.TitleField, new ProtectedString(false, strTitle));
	pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(false, strUser));
	pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, strPw));
	pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
	pe.Strings.Set(PwDefs.NotesField, new ProtectedString(false, strNotes));
	foreach(string t in vTags) pe.AddTag(t);
	pe.LastModificationTime = DateTime.UtcNow.AddDays(-nDaysAgo);
	if(nExpiresInDays.HasValue) { pe.Expires = true; pe.ExpiryTime = DateTime.UtcNow.AddDays(nExpiresInDays.Value); }
	pg.AddEntry(pe, true);
}

Add(pgWork, "GitHub", "sam@example.com", "v7#Qm2-pLx9!Rt4@Kw8z", "https://github.com/login", 0, null,
	"Recovery codes are in the safe.", "work", "2fa");
Add(pgBank, "Example Bank", "sam1984", "Sunny-Harbor-Lantern-42", "https://bank.example.com", 1);
Add(pgShop, "Online Store", "sam@example.com", "summer2024", "https://shop.example.com", 7);
Add(pgWork, "Work VPN", "sam", "T7!kq-29xP-mm4R", "vpn.example.com", 30, 6);
Add(pgSocial, "Social Network", "sam@example.com", "summer2024", "https://social.example.com", 18);
Add(pd.RootGroup, "Home Wi-Fi", "", "correct horse battery", "", 74);
Add(pgShop, "Streaming Service", "family@example.com", "Qp4#nB8!zX2v", "https://stream.example.com", 93);
Add(pgMail, "Mail", "sam@example.com", "x9$Lw2!Pq7#Mz4&Rk", "https://mail.example.com", 40);
Add(pgMail, "Old mail account", "sam.old@example.com", "letmein", "https://oldmail.example.com", 400, -3);
Add(pgBank, "Credit Card", "sam1984", "Bq9!xT4#mW2$", "https://card.example.com", 12, 120);

pd.Save(null);
Console.WriteLine("Wrote " + strPath);
return 0;
