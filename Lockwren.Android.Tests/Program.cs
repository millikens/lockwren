using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;
using Lockwren.Droid;
using Lockwren.Services;

string strDir = Path.Combine(Path.GetTempPath(), "lockwren-android-tests-" + Guid.NewGuid().ToString("N"));
int nFailed = 0, nPassed = 0;
void Check(bool b, string strWhat) { if(b) ++nPassed; else { ++nFailed; Console.WriteLine("FAILED: " + strWhat); } }
async Task Test(string strName, Func<Task> f)
{
	try { await f(); Console.WriteLine("done: " + strName); }
	catch(Exception ex) { ++nFailed; Console.WriteLine($"FAILED: {strName}: {ex}"); }
}

CompositeKey Key(string str = "test key") { var k = new CompositeKey(); k.AddUserKey(new KcpPassword(str)); return k; }
int nVault = 0;
(OpenVault V, VaultList L, FakeFile R) New()
{
	var r = new FakeFile();
	VaultList l = VaultList.Load(Path.Combine(strDir, "v" + ++nVault));
	OpenVault v = OpenVault.Create(l, new VaultInfo { Name = "Test.kdbx", Uri = "x" }, r, Key());
	return (v, l, r);
}
PwEntry Add(OpenVault v, string strTitle, string strPassword = "", string strUrl = "")
{
	var pe = new PwEntry(true, true);
	v.Set(pe, PwDefs.TitleField, strTitle); v.Set(pe, PwDefs.PasswordField, strPassword); v.Set(pe, PwDefs.UrlField, strUrl);
	v.Database.RootGroup.AddEntry(pe, true);
	return pe;
}
// What someone else does with the user's file
byte[] ChangedElsewhere(byte[] pb, Action<PwDatabase> f)
{
	string str = Path.Combine(strDir, "other.kdbx");
	File.WriteAllBytes(str, pb);
	var pd = new PwDatabase();
	pd.Open(IOConnectionInfo.FromPath(str), Key(), null);
	f(pd); pd.Save(null); pd.Close();
	return File.ReadAllBytes(str);
}
string[] Titles(OpenVault v) => v.Entries().Select(OpenVault.Title).ToArray();

await Test("save and open", async () =>
{
	var (v, l, r) = New();
	Check(r.Data.Length > 100 && !v.Info.Unsaved && v.SaveError == null, "a new file is written");
	Add(v, "Mail", "secret");
	await v.SaveAsync();
	Check(!v.Info.Unsaved && v.SaveError == null, "saved: " + v.SaveError);
	await v.CloseAsync();
	VaultList l2 = VaultList.Load(Path.Combine(strDir, "v" + nVault));
	OpenVault v2 = OpenVault.Open(l2, l2.Current!, r, Key());
	Check(Titles(v2).SequenceEqual(["Mail"]) && !v2.FromCopy && !v2.Conflict, "opens again");
	Check(Secrets.ReadPassword(v2.Entries()[0]) == "secret", "keeps the password");
	try { OpenVault.Open(l2, l2.Current!, r, Key("wrong")); Check(false, "a wrong key opens it"); }
	catch(InvalidCompositeKeyException) { Check(true, ""); }
	OpenVault.Open(l2, l2.Current!, r, Key()); // The wrong key did no harm
});

await Test("the cloud app is offline", async () =>
{
	var (v, l, r) = New();
	r.Offline = true;
	Add(v, "Made offline");
	await v.SaveAsync();
	Check(v.Info.Unsaved && v.SaveError != null && !v.Conflict, "says it isn't in the user's file yet");
	await v.CloseAsync();
	OpenVault v2 = OpenVault.Open(l, l.Current!, r, Key());
	Check(v2.FromCopy && Titles(v2).SequenceEqual(["Made offline"]), "opens the copy, with the change");
	r.Offline = false;
	await v2.SendAsync();
	Check(!v2.Info.Unsaved && v2.SaveError == null, "sends it once online: " + v2.SaveError);
	Check(ChangedElsewhere(r.Data, pd => Check(pd.RootGroup.Entries.UCount == 1, "the change is in the user's file")).Length > 0, "");
	await v2.CloseAsync();
	v2 = OpenVault.Open(l, l.Current!, r, Key());
	Check(!v2.FromCopy && !v2.Conflict && Titles(v2).Length == 1, "opens the user's file after that");
});

await Test("changed on two devices: merge", async () =>
{
	var (v, l, r) = New();
	Add(v, "Shared"); await v.SaveAsync();
	r.Data = ChangedElsewhere(r.Data, pd => { var pe = new PwEntry(true, true); pe.Strings.Set("Title", new ProtectedString(false, "From the desktop")); pd.RootGroup.AddEntry(pe, true); });
	byte[] pbTheirs = r.Data;
	Add(v, "From the phone"); await v.SaveAsync();
	Check(v.Conflict && r.Data == pbTheirs, "doesn't write over the other change");
	Add(v, "Another"); await v.SaveAsync();
	Check(v.Conflict && r.Data == pbTheirs, "still doesn't, on the next save");
	// Closed and opened before choosing: still a conflict, and nothing lost
	await v.CloseAsync();
	v = OpenVault.Open(l, l.Current!, r, Key());
	Check(v.Conflict && Titles(v).Length == 3, "remembers after locking");
	await v.MergeAsync();
	Check(!v.Conflict && !v.Info.Unsaved && Titles(v).SequenceEqual(["Another", "From the desktop", "From the phone", "Shared"]), "has them all: " + string.Join(",", Titles(v)) + v.SaveError);
	Check(Directory.GetFiles(Path.Combine(strDir, "v" + nVault), "*.theirs").Length == 0, "leaves no temporary file");
});

await Test("changed on two devices: overwrite", async () =>
{
	var (v, l, r) = New();
	r.Data = ChangedElsewhere(r.Data, pd => pd.RootGroup.AddEntry(new PwEntry(true, true), true));
	Add(v, "Mine"); await v.SaveAsync();
	Check(v.Conflict, "a conflict");
	await v.OverwriteAsync();
	Check(!v.Conflict && !v.Info.Unsaved && v.SaveError == null, "written: " + v.SaveError);
	await v.CloseAsync();
	Check(Titles(OpenVault.Open(l, l.Current!, r, Key())).SequenceEqual(["Mine"]), "only this phone's");
});

await Test("bad reads and writes", async () =>
{
	var (v, l, r) = New();
	Add(v, "Kept"); await v.SaveAsync();
	r.CutWrites = true;
	Add(v, "Later"); await v.SaveAsync();
	Check(v.SaveError != null && v.Info.Unsaved, "half a write is noticed");
	r.CutWrites = false;
	await v.CloseAsync();
	v = OpenVault.Open(l, l.Current!, r, Key());
	Check(Titles(v).Length == 2 && v.Conflict, "the copy here is whole, and it asks before writing over");
	await v.OverwriteAsync();
	Check(v.SaveError == null && !v.Info.Unsaved, "and can be written again");
	await v.CloseAsync();
	byte[] pbWhole = r.Data;
	r.Data = pbWhole[..(pbWhole.Length / 2)]; // Still being fetched
	v = OpenVault.Open(l, l.Current!, r, Key());
	Check(v.FromCopy && Titles(v).Length == 2, "half a file: opens the copy from last time");
	Add(v, "More"); await v.SaveAsync();
	Check(v.Conflict && r.Data.Length == pbWhole.Length / 2, "and doesn't write without asking");
	r.Data = pbWhole;
	await v.MergeAsync();
	Check(!v.Conflict && Titles(v).Length == 3, "merges once the file is whole");
});

await Test("recycle bin, reuse, search", async () =>
{
	var (v, _, _) = New();
	PwEntry a = Add(v, "A one", "same-pass"), b = Add(v, "B two", "same-pass"), c = Add(v, "C", "Zu8#kP2!vQ9@rT5$wX");
	Check(OpenVault.Reused(v.Entries()).SetEquals([a, b]), "finds reused ones");
	Check(OpenVault.IsWeak(a) && !OpenVault.IsWeak(c), "finds weak ones");
	Check(OpenVault.Matches(a, "ONE") && !OpenVault.Matches(b, "one"), "searches");
	v.Delete(a);
	Check(Titles(v).SequenceEqual(["B two", "C"]) && v.Groups().Count == 5, "in the bin, and not listed");
	v.Change(b, pe => v.Set(pe, PwDefs.PasswordField, "new"));
	Check(b.History.UCount == 1 && Secrets.ReadPassword(b.History.GetAt(0)) == "same-pass", "keeps the version before");
	await v.SaveAsync();
});

await Test("sign-in forms", () =>
{
	const string Chrome = "com.android.chrome";
	FormField F(string type, string name = "", string? dom = "shop.example.com", string? sch = "https", bool focus = false, string auto = "") => new() { Id = name, HtmlType = type, HtmlName = name, Domain = dom, Scheme = sch, IsFocused = focus, HtmlAutocomplete = auto };
	LoginForm? f = LoginForm.Find([F("search", "q"), F("text", "who", focus: true), F("password", "pw")], Chrome);
	Check(f?.Username?.HtmlName == "who" && f.Password?.HtmlName == "pw" && f.Target.Url == "https://shop.example.com", "a plain form");
	Check(LoginForm.Find([F("search", "q", focus: true)], Chrome) == null, "not a search box");
	Check(LoginForm.Find([F("text", "code", focus: true, auto: "one-time-code")], Chrome) == null, "not a code");
	Check(LoginForm.Find([F("email", "email", focus: true)], Chrome) is { Password: null, Username: not null }, "the first of two steps");
	Check(LoginForm.Find([F("text", "u"), F("password", "p")], "com.evil.app") == null, "an ordinary app can't claim a website");
	Check(LoginForm.Find([F("text", "u", null, null), F("password", "p", null, null)], Chrome) == null, "not the browser's own fields");
	Check(LoginForm.Find([F("text", "u", null, null), F("password", "p", null, null)], "com.shop")?.Target.Address == "androidapp://com.shop", "an app");
	// A frame of another site on the page never gets this site's login
	f = LoginForm.Find([F("text", "u"), F("password", "p"), F("text", "eu", "ads.example.net", focus: true), F("password", "ep", "ads.example.net")], Chrome);
	Check(f?.Target.Url == "https://ads.example.net" && f.Password?.HtmlName == "ep" && f.Username?.HtmlName == "eu", "the focused frame's own site");
	f = LoginForm.Find([F("text", "u", "ads.example.net"), F("password", "p", focus: true)], Chrome);
	Check(f?.Username == null && f?.Password != null, "no username from another site's frame");

	var (v, _, _) = New();
	PwEntry shop = Add(v, "Shop", "x", "https://example.com"), app = Add(v, "App", "x", "androidapp://com.shop"), exp = Add(v, "Old", "x", "https://shop.example.com");
	exp.Expires = true; exp.ExpiryTime = DateTime.UtcNow.AddDays(-1);
	var web = new LoginTarget(Chrome, "https://shop.example.com");
	Check(LoginForm.Entries(v.Database, web).SequenceEqual([shop]), "finds the site's entry, not an expired one");
	Check(LoginForm.Entries(v.Database, new LoginTarget(Chrome, "https://example.com.evil.net")).Count == 0, "not a look-alike site");
	Check(LoginForm.Entries(v.Database, new LoginTarget(Chrome, "http://shop.example.com")).Count == 0, "not an unencrypted page");
	Check(LoginForm.Entries(v.Database, new LoginTarget("com.shop", null)).SequenceEqual([app]), "finds the app's entry");
	Check(LoginForm.Entries(v.Database, new LoginTarget("com.shop.evil", null)).Count == 0, "not another app");
	LoginForm.Remember(shop, new LoginTarget("com.shop", null)); LoginForm.Remember(shop, new LoginTarget("com.shop", null));
	Check(LoginForm.Entries(v.Database, new LoginTarget("com.shop", null)).Count == 2 && LoginForm.Addresses(shop).Count() == 2, "remembers an app, once");
	return Task.CompletedTask;
});

await Test("passwords", () =>
{
	var l = Enumerable.Range(0, 500).Select(_ => EasyPassword.Words()).ToList();
	Check(l.Distinct().Count() == 500 && l.All(s => s.Length == 30 && PasswordStrength.EstimateBits(s) >= 80), "easy ones differ and are strong: " + l[0] + " " + l.Min(s => PasswordStrength.EstimateBits(s)));
	Check(EasyPassword.Random().Length == 20, "random ones");
	return Task.CompletedTask;
});

await Test("icons", () =>
{
	foreach(var (strId, strPath) in GenericIcons.Paths)
	{
		var b = new Bounds();
		SvgPath.Read(strPath, b);
		Check(b.N > 0 && b.X0 >= -0.5 && b.Y0 >= -0.5 && b.X1 <= 24.5 && b.Y1 <= 24.5, $"{strId} stays in its box: {b.X0:N2} {b.Y0:N2} {b.X1:N2} {b.Y1:N2}");
	}
	var c = new Bounds();
	SvgPath.Read("M3 10a7 7 0 1014 0a7 7 0 10-14 0", c); // Flags without spaces: a circle around 10,10
	Check(Math.Abs(c.X0 - 3) < .01 && Math.Abs(c.X1 - 17) < .01 && Math.Abs(c.Y0 - 3) < .01 && Math.Abs(c.Y1 - 17) < .01, $"a circle: {c.X0} {c.Y0} {c.X1} {c.Y1}");
	return Task.CompletedTask;
});

await Test("quick unlock", async () =>
{
	QuickUnlock.FilePath = Path.Combine(strDir, "quick.json");
	QuickUnlock.Platform = new FakeProtector();
	var (v, l, r) = New();
	string strCopy = l.CopyOf(v.Info);
	QuickUnlock.Remember(strCopy, Key());
	Check(QuickUnlock.DaysLeft(strCopy) == 14, "14 days: " + QuickUnlock.DaysLeft(strCopy));
	Check(OpenVault.Open(l, v.Info, r, await QuickUnlock.UnlockAsync(strCopy, 0)).Database.IsOpen, "opens it");
	QuickUnlock.UtcNow = () => DateTime.UtcNow.AddDays(15);
	Check(QuickUnlock.DaysLeft(strCopy) == null && QuickUnlock.State(strCopy) == QuickUnlock.KeptState.Expired, "asks for the master password after two weeks");
});

try { Directory.Delete(strDir, true); } catch(IOException) { }
Console.WriteLine($"{nPassed} checks passed, {nFailed} failed");
return nFailed == 0 ? 0 : 1;

sealed class FakeFile : IRemoteFile
{
	public byte[] Data = [];
	public bool Offline, CutWrites;
	public byte[] Read() => Offline ? throw new IOException("Offline") : Data;
	public void Write(byte[] pb) { if(Offline) throw new IOException("Offline"); Data = CutWrites ? pb[..(pb.Length / 2)] : pb; }
}

sealed class FakeProtector : IQuickUnlockProtector
{
	public string Name => "Fingerprint";
	public bool IsAvailable => true;
	public void SetUp(nint hWnd) { }
	public byte[] Protect(byte[] pb) => pb.Select(b => (byte)(b ^ 0x5A)).ToArray();
	public byte[] Unprotect(byte[] pb, string strReason, nint hWnd) => Protect(pb);
	public void Forget(byte[] pb) { }
	public void ForgetAll() { }
}

sealed class Bounds : SvgPath.ISink
{
	public double X0 = 1e9, Y0 = 1e9, X1 = -1e9, Y1 = -1e9; public int N;
	private double m_x, m_y;
	private void P(double x, double y) { X0 = Math.Min(X0, x); Y0 = Math.Min(Y0, y); X1 = Math.Max(X1, x); Y1 = Math.Max(Y1, y); }
	public void Move(double x, double y) { m_x = x; m_y = y; P(x, y); }
	public void Line(double x, double y) { ++N; Move(x, y); }
	public void Curve(double x1, double y1, double x2, double y2, double x, double y)
	{
		++N;
		for(double t = 0; t <= 1; t += .05) { double u = 1 - t; P(u * u * u * m_x + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x, u * u * u * m_y + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y); }
		Move(x, y);
	}
	public void Close() { }
}

namespace Lockwren.Services
{
	/// <summary>In place of the phone's drawing.</summary>
	public sealed class EntryIcon { internal static EntryIcon FromLines(string strPath) => new(); }
}
