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
byte[] ChangedElsewhere(byte[] pb, Action<PwDatabase> f, CompositeKey? key = null)
{
	string str = Path.Combine(strDir, "other.kdbx");
	File.WriteAllBytes(str, pb);
	var pd = new PwDatabase();
	pd.Open(IOConnectionInfo.FromPath(str), key ?? Key(), null);
	f(pd); pd.Save(null); pd.Close();
	return File.ReadAllBytes(str);
}
string[] Titles(OpenVault v) => v.Entries().Select(OpenVault.Title).ToArray();

await Test("An entry's colors are readable, whatever its logo's color", () =>
{
	var colors = new List<int> { 0x000000, 0xFFFFFF, 0xFFFF00, 0xFF0000, 0x00FF00, 0x0000FF, 0x808080, 0x181717 };
	for(int r = 0; r < 256; r += 51) for(int g = 0; g < 256; g += 51) for(int b = 0; b < 256; b += 51) colors.Add(r << 16 | g << 8 | b);
	foreach((bool bDark, int nBack, int nCard, int nText) in new[] { (false, 0xFFFFFF, 0xFFFFFF, 0x1A1A1A), (true, 0x202020, 0x2E2E2E, 0xF5F5F5) })
		foreach(int n in colors)
		{
			EntryColors c = EntryColors.From(n, bDark, nBack, nCard);
			string strWhat = $"{n:X6} {(bDark ? "dark" : "light")}: {c}";
			Check(EntryColors.Contrast(c.Head, 0xFFFFFF) >= 4.5, "White on the top, " + strWhat);
			Check(EntryColors.Contrast(c.Accent, nBack) >= 4.5 && EntryColors.Contrast(c.Accent, nCard) >= 4.5 && EntryColors.Contrast(c.Accent, c.Tint) >= 4.5, "The accent, " + strWhat);
			Check(EntryColors.Contrast(c.OnAccent, c.Accent) >= 4.5, "Text on the accent, " + strWhat);
			Check(EntryColors.Contrast(nText, c.Tint) >= 4.5, "Text on the tint, " + strWhat);
			Check(!bDark || EntryColors.Contrast(c.Head, nBack) >= 1.05, "The top is seen, " + strWhat);
		}
	Check(EntryColors.From(0x6B2FD0, false, 0xFFFFFF, 0xFFFFFF).Head == 0x6B2FD0, "A color that's readable stays as it is");
	int[] Pixels(params (int Color, int Count)[] v) => v.SelectMany(p => Enumerable.Repeat(p.Color, p.Count)).ToArray();
	Check(EntryColors.Main(Pixels((unchecked((int)0xFFCC0000), 60), (unchecked((int)0xFF0000CC), 40), (unchecked((int)0xFFFFFFFF), 200))) == 0xCC0000, "The most common color");
	Check(EntryColors.Main(Pixels((unchecked((int)0xFF333333), 100))) == null, "A gray picture");
	Check(EntryColors.Main(Pixels((0x00CC0000, 100))) == null, "An empty picture");
	return Task.CompletedTask;
});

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
	Browsers.Signers = str => str == Chrome ? ["F0FD6C5B410F25CB25C3B53346C8972FAE30F8EE7411DF910480AD6B2D60DB83"] : ["00"];
	Check(Browsers.IsTrusted(Chrome) && !Browsers.IsTrusted("org.mozilla.firefox") && !Browsers.IsTrusted("com.example"), "a browser is known by its signature, not its name");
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

await Test("editing every detail", async () =>
{
	var (v, l, r) = New();
	PwGroup pgWork = v.Groups()[0].Group;
	var d = new EntryDraft(null, v.Database.RootGroup) { Password = "first" };
	Check(!d.IsChanged("first") && d.IsChanged("other"), "a password made for a new entry isn't a change by itself");
	Check(d.Check() != null, "a new entry needs a name");
	d.Title = " Bank "; d.User = "me"; d.Url = "https://bank.example"; d.Notes = "a\nb"; d.Tags = "one, two; ONE"; d.Expires = new DateTime(2030, 5, 6); d.AutoType = "{USERNAME}{ENTER}";
	d.Fields.Add(new DraftField { Name = "PIN", Value = "1234", Hidden = true }); d.Fields.Add(new DraftField { Name = "Branch", Value = "Main" }); d.Fields.Add(new DraftField());
	d.AddFile("a.txt", [1, 2, 3]); d.AddFile("a.txt", [4]);
	d.SetCode(Totp.Parse("JBSWY3DPEHPK3PXP", out _));
	d.Icon = EntryDraft.Change.Set; d.NewIcon = [1, 2, 3, 4];
	Check(d.Check() == null, "can be saved: " + d.Check());
	PwEntry pe = d.Save(v);
	await v.SaveAsync(); await v.CloseAsync();
	v = OpenVault.Open(l, l.Current!, r, Key());
	pe = v.Entries().Single();
	pgWork = v.Groups()[0].Group;
	Check(OpenVault.Title(pe) == "Bank" && OpenVault.User(pe) == "me" && pe.Tags.SequenceEqual(["one", "two"]) && pe.AutoType.DefaultSequence == "{USERNAME}{ENTER}", "text is kept");
	Check(pe.Expires && pe.ExpiryTime.ToLocalTime().Date == new DateTime(2030, 5, 6), "expiry is kept: " + pe.ExpiryTime.ToLocalTime());
	Check(EntryDraft.CustomFields(pe).Select(kv => (kv.Key, kv.Value.ReadString(), kv.Value.IsProtected)).SequenceEqual([("Branch", "Main", false), ("PIN", "1234", true)]), "own fields are kept");
	Check(pe.Binaries.UCount == 2 && pe.Binaries.Get("a.txt").ReadData().SequenceEqual(new byte[] { 1, 2, 3 }) && pe.Binaries.Get("a (2).txt").ReadData().SequenceEqual(new byte[] { 4 }), "attachments are kept");
	Check(Totp.HasTotp(pe) && v.Database.GetCustomIconIndex(pe.CustomIconUuid) == 0, "code and icon are kept");
	Check(v.KeepIcon([1, 2, 3, 4]).Equals(pe.CustomIconUuid) && v.Database.CustomIcons.Count == 1, "an icon is stored once");

	d = new EntryDraft(pe, pe.ParentGroup!);
	Check(!d.IsChanged(), "nothing changed yet");
	d.Password = "second"; Check(d.IsChanged(), "a new password is a change"); d.Password = "first"; Check(!d.IsChanged(), "and back");
	d.Fields[1].Name = "Code"; d.Files.RemoveAt(0); d.SetCode(null); d.Icon = EntryDraft.Change.Removed; d.Expires = null; d.Group = pgWork; d.Tags = "";
	Check(d.Check() == null && d.IsChanged(), "changed");
	d.Save(v);
	Check(pe.ParentGroup == pgWork && !pe.Expires && !Totp.HasTotp(pe) && pe.CustomIconUuid.IsZero && pe.Tags.Count == 0 && pe.Binaries.UCount == 1, "everything can be taken away");
	Check(pe.Strings.Get("PIN") == null && pe.Strings.GetSafe("Code").ReadString() == "1234", "a field can be renamed");
	Check(pe.History.UCount == 1 && EntryHistory.Changes(pe, EntryHistory.Versions(pe)[1]).Count >= 5, "the version before is in the history");
	EntryHistory.Restore(pe, EntryHistory.Versions(pe)[1], v.Database);
	Check(pe.Strings.Get("PIN") != null && pe.Binaries.UCount == 2 && Totp.HasTotp(pe), "and comes back");

	foreach(string str in new[] { "Password", "otp", "KPEX_PASSKEY_USERNAME", "", "Branch" })
	{
		d = new EntryDraft(pe, pgWork);
		d.Fields.Add(new DraftField { Name = str, Value = "x" });
		Check(d.Check() != null, "a field can't be called “" + str + "”");
	}
	d = new EntryDraft(pe, pgWork) { AutoType = "{NOPE" };
	Check(d.Check() != null, "a wrong auto-type sequence is refused");
});

await Test("groups and the recycle bin", async () =>
{
	var (v, l, r) = New();
	PwGroup a = v.AddGroup(v.Database.RootGroup, "A"), b = v.AddGroup(a, "B");
	Check(!v.CanMove(a, b) && !v.CanMove(a, a) && !v.CanMove(v.Database.RootGroup, a) && v.CanMove(b, v.Database.RootGroup), "a group can't go into itself");
	PwEntry pe = Add(v, "One"); v.Move(pe, b);
	v.Delete(pe);
	Check(v.IsRecycled(pe) && v.Entries().Count == 0 && v.Recycled().Count == 1, "to the bin");
	Check(v.Restore(pe) == b && !v.IsRecycled(pe), "and back to where it was");
	v.Delete(a);
	Check(v.IsRecycled(pe) && v.Groups().All(g => g.Group != a) && v.Restore(pe) == v.Database.RootGroup, "a group takes its entries along; one alone goes to the top");
	v.Delete(pe); v.EmptyBin();
	Check(v.Recycled().Count == 0 && v.Database.DeletedObjects.Any(o => o.Uuid.Equals(pe.Uuid)) && v.Database.DeletedObjects.Any(o => o.Uuid.Equals(b.Uuid)), "emptied, and noted for other copies");
	PwEntry pe2 = Add(v, "Two", "pw"); v.Rename(v.Groups()[0].Group, "New name");
	PwEntry peCopy = v.Duplicate(pe2);
	Check(!peCopy.Uuid.Equals(pe2.Uuid) && Secrets.ReadPassword(peCopy) == "pw" && v.Groups()[0].Group.Name == "New name", "copy and rename");
	await v.SaveAsync();
	Check(v.SaveError == null, "saved");
});

await Test("what changed on each side", async () =>
{
	var (v, l, r) = New();
	PwEntry both = Add(v, "Both"), gone = Add(v, "Gone"), mine = Add(v, "Mine");
	foreach(PwEntry pe in new[] { both, gone, mine }) pe.LastModificationTime = DateTime.UtcNow.AddDays(-1);
	await v.SaveAsync();
	r.Data = ChangedElsewhere(r.Data, pd =>
	{
		var pe = new PwEntry(true, true); pe.Strings.Set(PwDefs.TitleField, new ProtectedString(false, "New there")); pd.RootGroup.AddEntry(pe, true);
		PwEntry peGone = pd.RootGroup.Entries.First(e => OpenVault.Title(e) == "Gone"); pd.RootGroup.Entries.Remove(peGone); pd.DeletedObjects.Add(new PwDeletedObject(peGone.Uuid, DateTime.UtcNow));
		pd.RootGroup.Entries.First(e => OpenVault.Title(e) == "Both").Touch(true);
	});
	v.Change(mine, pe => v.Set(pe, PwDefs.UserNameField, "x")); Add(v, "New here");
	await v.SaveAsync();
	Check(v.Conflict, "both changed");
	var (here, there) = await v.CompareAsync();
	Check(here.Order().SequenceEqual(["Mine", "New here"]), "here: " + string.Join(",", here));
	Check(there.Count == 3 && there.Contains("Both") && there.Contains("New there") && there.Any(s => s.StartsWith("Gone (")), "there: " + string.Join(",", there));
	await v.MergeAsync();
	Check(!v.Conflict && Titles(v).Order().SequenceEqual(["Both", "Mine", "New here", "New there"]), "merged: " + string.Join(",", Titles(v)));
});

await Test("a new master password", async () =>
{
	var (v, l, r) = New();
	Add(v, "Mail");
	Check(MasterKeyChange.IsCurrentPassword(v.Database.MasterKey, "test key") && !MasterKeyChange.IsCurrentPassword(v.Database.MasterKey, "no"), "asks for the current one");
	await v.ChangeKeyAsync(Key("another"));
	Check(v.SaveError == null, "saved");
	await v.CloseAsync();
	try { OpenVault.Open(l, l.Current!, r, Key()); Check(false, "the old one still opens it"); } catch(InvalidCompositeKeyException) { Check(true, ""); }
	v = OpenVault.Open(l, l.Current!, r, Key("another"));
	Check(Titles(v).Length == 1, "the new one opens it");
	byte[] pbBefore = r.Data;
	r.Data = ChangedElsewhere(pbBefore, pd => pd.RootGroup.AddEntry(new PwEntry(true, true), true), Key("another"));
	await v.ChangeKeyAsync(Key("third"));
	Check(v.Conflict && (await v.CompareAsync()).There.Count == 1, "changed elsewhere meanwhile, with the old key");
	await v.MergeAsync();
	Check(!v.Conflict && v.SaveError == null && v.Entries().Count == 2, "still merges: " + v.SaveError);
});

await Test("passkeys", async () =>
{
	var (v, l, r) = New();
	string strChallenge = WebAuthn.B64Url(new byte[32]), strUser = WebAuthn.B64Url([1, 2, 3]);
	string Create(string strRp, string strMore = "") => $$"""{"challenge":"{{strChallenge}}","rp":{"id":"{{strRp}}","name":"Example"},"user":{"id":"{{strUser}}","name":"me@example.com"},"pubKeyCredParams":[{"type":"public-key","alg":-8},{"type":"public-key","alg":-7}]{{strMore}}}""";
	string Get(string strRp, string strMore = "") => $$"""{"challenge":"{{strChallenge}}","rpId":"{{strRp}}"{{strMore}}}""";
	const string AppOrigin = "android:apk-key-hash:abc";
	PasskeyRequest? Read(string? str, bool b, string? strOrigin = null, byte[]? pbHash = null) => PasskeyRequest.Read(str, b, strOrigin, AppOrigin, "com.example.app", pbHash);

	Check(Read(Create("example.com"), true, "https://evil.test") == null && Read(Get("com"), false) == null && Read(Get(""), false) == null && Read("{", false) == null && Read(null, true) == null, "refuses another site's, everyone's, and nonsense");
	Check(Read(Get("example.com"), false, "http://example.com") == null && Read(Get("example.com").Replace(strChallenge, "AAAA"), false) == null, "refuses an unencrypted page and a short challenge");
	Check(Read(Create("example.com").Replace("-7", "-8"), true)!.CanCreate == false, "refuses an algorithm it can't do");

	PwEntry peLogin = Add(v, "Example", "pw", "https://example.com"); v.Set(peLogin, PwDefs.UserNameField, "me@example.com");
	PasskeyRequest q = Read(Create("example.com", ""","extensions":{"credProps":true}"""), true, "https://login.example.com")!;
	Check(q.CanCreate && !q.IsExcluded(v) && q.Homes(v).SequenceEqual([peLogin]), "offers the login it belongs to");
	var o = System.Text.Json.Nodes.JsonNode.Parse(q.Create(v, peLogin))!;
	Check(Passkey.HasPasskey(peLogin) && Secrets.ReadPassword(peLogin) == "pw" && peLogin.History.UCount == 1, "goes into it");
	byte[] pbSpki = WebAuthn.FromB64Url((string?)o["response"]!["publicKey"])!;
	string strId = (string)o["id"]!;
	Check(Read(Create("example.com", $$""","excludeCredentials":[{"type":"public-key","id":"{{strId}}"}]"""), true)!.IsExcluded(v), "the site knows it already");

	bool Verify(string strAnswer, byte[]? pbHash)
	{
		var a = System.Text.Json.Nodes.JsonNode.Parse(strAnswer)!["response"]!;
		byte[] F(string str) => WebAuthn.FromB64Url((string?)a[str])!;
		using var ec = System.Security.Cryptography.ECDsa.Create(); ec.ImportSubjectPublicKeyInfo(pbSpki, out _);
		byte[] pbSigned = [.. F("authenticatorData"), .. pbHash ?? System.Security.Cryptography.SHA256.HashData(F("clientDataJSON"))];
		return ec.VerifyData(pbSigned, F("signature"), System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence);
	}
	q = Read(Get("example.com"), false)!;
	Passkey k = q.Find(v).Single();
	string strApp = q.Sign(k);
	Check(Verify(strApp, null) && System.Text.Encoding.UTF8.GetString(WebAuthn.FromB64Url((string?)System.Text.Json.Nodes.JsonNode.Parse(strApp)!["response"]!["clientDataJSON"])!).Contains(AppOrigin), "signs in to an app, which is named in what's signed");
	byte[] pbBrowser = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
	Check(Verify(Read(Get("example.com"), false, "https://example.com", pbBrowser)!.Sign(k), pbBrowser), "signs in to a website, for the browser's own data");
	Check(Verify(Read(Get("example.com"), false, null, pbBrowser)!.Sign(k), null), "an app can't have just anything signed");
	Check(Read(Get("example.org"), false)!.Find(v).Count == 0 && Read(Get("example.com", ""","allowCredentials":[{"type":"public-key","id":"AAAA"}]"""), false)!.Find(v).Count == 0 &&
		Read(Get("example.com", $$""","allowCredentials":[{"type":"public-key","id":"{{strId}}"}]"""), false)!.Find(v).Count == 1, "only the site's own, and those it asks for");
	Read(Create("other.example"), true)!.Create(v, null);
	Check(v.Entries().Count == 2 && Passkey.HasPasskey(v.Entries()[1]), "or into a new entry");
	await v.SaveAsync(); await v.CloseAsync();
	v = OpenVault.Open(l, l.Current!, r, Key());
	Check(Verify(Read(Get("example.com"), false)!.Sign(Read(Get("example.com"), false)!.Find(v).Single()), null), "still works after opening the file again");
	Check(v.Duplicate(v.Entries()[0]) is var peCopy && !Passkey.HasPasskey(peCopy), "a copy leaves the passkey out");
});

await Test("who a one-time code is for", async () =>
{
	await Task.CompletedTask;
	Check(OtpAddress.Names("otpauth://totp/GitHub:me%40example.com?secret=JBSWY3DPEHPK3PXP&issuer=GitHub") == ("GitHub", "me@example.com"), "both");
	Check(OtpAddress.Names("otpauth://totp/Big%20Bank%3Ame+shop@example.com?secret=A") == ("Big Bank", "me+shop@example.com"), "in the label only: " + OtpAddress.Names("otpauth://totp/Big%20Bank%3Ame+shop@example.com?secret=A"));
	Check(OtpAddress.Names("otpauth://totp/me?issuer=Big+Bank&secret=A") == ("Big Bank", "me"), "in the query");
	Check(OtpAddress.Names("otpauth://totp/?secret=A") == ("", "") && OtpAddress.Names("nonsense") == ("", ""), "nobody");
	Check(!OtpAddress.Names("otpauth://totp/a%E2%80%AEb?secret=A").User.Contains('\u202e'), "nothing that turns text around");
});

await Test("password options", async () =>
{
	await Task.CompletedTask;
	var o = new EasyPassword.Options { Length = 40, Upper = false, Symbols = false };
	string str = EasyPassword.Random(o);
	Check(str.Length == 40 && str.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)), "only what's asked for");
	Check(EasyPassword.Random(new EasyPassword.Options { Length = 8, Upper = false, Lower = false, Digits = false, Symbols = false }).Length == 8, "nothing chosen: letters");
	// The bytes of an attachment are wiped after it's added, shown or saved
	var d = new EntryDraft(null, new PwGroup(true, true));
	byte[] pb = [1, 2, 3];
	d.AddFile("x", pb); Array.Clear(pb);
	byte[] pbOut = d.Files[0].Data.ReadData(); Array.Clear(pbOut);
	Check(d.Files[0].Data.ReadData().SequenceEqual(new byte[] { 1, 2, 3 }), "an attachment keeps its own bytes");
	var pbPlain = new ProtectedBinary(false, new byte[] { 4, 5 });
	Array.Clear(pbPlain.ReadData());
	Check(pbPlain.ReadData().SequenceEqual(new byte[] { 4, 5 }), "one that isn't protected in memory, too");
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

await Test("undo", async () =>
{
	var (v, l, r) = New();
	PwGroup root = v.Database.RootGroup, a = root.Groups.GetAt(0), b = root.Groups.GetAt(1), c = root.Groups.GetAt(2);
	string Order() => string.Join(",", root.Groups.Where(g => g != OpenVault.Bin(v.Database)).Select(g => g.Name));
	PwEntry p1 = Add(v, "One"), p2 = Add(v, "Two"), p3 = Add(v, "Three");
	v.Delete(p2);
	Check(v.IsRecycled(p2) && v.TakeUndo() is Func<bool> f1 && f1() && root.Entries.IndexOf(p2) == 1, "a deleted entry is back in its place");
	v.TakeUndo();
	v.Move(p1, a);
	await v.SaveAsync();
	Check(v.TakeUndo() is Func<bool> f2 && f2() && p1.ParentGroup == root && root.Entries.IndexOf(p1) == 0, "a moved one too, also after a save");
	v.Move(p1, a);
	Func<bool> late = v.TakeUndo()!;
	v.Move(p1, a);
	Check(v.TakeUndo() == null, "nothing to undo where nothing moved");
	v.Delete(p1); v.Delete(p1);
	Check(!late() && v.TakeUndo() == null, "one deleted for good stays gone");

	string strOrder = Order();
	Check(!v.CanMoveBy(a, -1) && v.CanMoveBy(a, 1) && !v.CanMoveBy(root, 1), "the first can't go up");
	Check(v.MoveBy(a, 1) && root.Groups.IndexOf(a) == 1 && root.Groups.IndexOf(b) == 0, "down: " + Order());
	Check(v.MoveBy(c, -1) && root.Groups.IndexOf(c) == 1, "up: " + Order());
	Check(v.TakeUndo()!() && root.Groups.IndexOf(c) == 2, "and back");
	Check(v.MoveBy(a, -1) && Order() == strOrder, "as before: " + Order());
	PwGroup last = root.Groups.Last(g => g != OpenVault.Bin(v.Database));
	Check(!v.CanMoveBy(last, 1), "the bin isn't one to go below");
	v.Sort(root);
	Check(Order() == string.Join(",", root.Groups.Where(g => g != OpenVault.Bin(v.Database)).Select(g => g.Name).Order(StringComparer.CurrentCultureIgnoreCase)), "sorted: " + Order());
	PwGroup late2 = v.AddGroup(root, "Added since");
	Check(v.TakeUndo()!() && Order() == strOrder + ",Added since", "sorting undone, what was added since is kept: " + Order());
	v.Delete(b);
	Check(b.IsContainedIn(OpenVault.Bin(v.Database)) && v.TakeUndo()!() && b.ParentGroup == root && root.Groups.IndexOf(b) == 1, "a deleted group is back");
	v.Delete(p3);
	Func<bool> gone = v.TakeUndo()!;
	v.EmptyBin();
	Check(!gone(), "not once the bin is emptied");
	await v.SaveAsync();
	Check(v.SaveError == null, "saves: " + v.SaveError);
});

await Test("a copy in another database", () =>
{
	var (v, _, _) = New(); var (w, _, _) = New();
	PwEntry pe = Add(v, "Shop", "one");
	pe.CustomIconUuid = v.KeepIcon([1, 2, 3]);
	v.Change(pe, p => v.Set(p, PwDefs.PasswordField, "two"));
	PwEntry pc = v.CopyTo(pe, w, w.Database.RootGroup);
	Check(pc.ParentGroup == w.Database.RootGroup && !pc.Uuid.Equals(pe.Uuid) && Secrets.ReadPassword(pc) == "two" && pc.History.UCount == 1 && pe.ParentGroup == v.Database.RootGroup, "copied, with its history");
	Check(w.Database.GetCustomIconIndex(pc.CustomIconUuid) >= 0 && w.Database.CustomIcons.Count == 1 && pc.History.GetAt(0).CustomIconUuid.Equals(pc.CustomIconUuid), "and its icon, once");
	Check(w.TakeUndo()!() && w.Entries().Count == 0 && w.Database.DeletedObjects.Any(d => d.Uuid.Equals(pc.Uuid)), "undone, for other devices too");
	return Task.CompletedTask;
});

await Test("CSV in and out", () =>
{
	var (v, _, _) = New(); var (w, _, _) = New();
	PwEntry pe = Add(v, "Bank, \"mine\"", " p,w\"\n ", "https://bank.example");
	v.Move(pe, v.Database.RootGroup.Groups.GetAt(2));
	Add(v, "Gone"); v.Delete(v.Entries().First(e => OpenVault.Title(e) == "Gone"));
	(byte[] csv, int n) = v.WriteCsv();
	Check(n == 1, "without the recycle bin");
	List<string[]> rows = OpenVault.ReadCsv(csv.ToArray(), out bool bOld);
	CsvImportResult r = CsvTransfer.Import(w.Database, rows, OpenVault.ImportName("KeePassXC"));
	PwEntry pi = w.Entries().Single();
	Check(!bOld && r.Entries == 1 && OpenVault.Title(pi) == "Bank, \"mine\"" && Secrets.ReadPassword(pi) == " p,w\"\n " && OpenVault.IsIn(pi, r.Group) && pi.ParentGroup.Name == v.Database.RootGroup.Groups.GetAt(2).Name, "comes back the same");
	CsvTransfer.Import(w.Database, OpenVault.ReadCsv("url,username,password\nhttps://www.shop.example/a,me,x\n"u8.ToArray(), out _), "Second");
	Check(w.Entries().Any(e => OpenVault.Title(e) == "shop.example"), "named after its website");
	bool bThrew = false;
	try { OpenVault.ReadCsv("a,b\n1,2\n"u8.ToArray(), out _); } catch(InvalidDataException) { bThrew = true; }
	Check(bThrew, "refuses a file without passwords");
	return Task.CompletedTask;
});

await Test("another database brought in", () =>
{
	var (v, l, r) = New(); var (w, _, _) = New();
	Add(v, "Theirs");
	string str = Path.Combine(strDir, "import.kdbx");
	File.WriteAllBytes(str, ChangedElsewhere(r.Data, pd => { var e = new PwEntry(true, true); e.Strings.Set(PwDefs.TitleField, new ProtectedString(false, "Theirs")); pd.RootGroup.AddEntry(e, true); }));
	bool bThrew = false;
	try { OpenVault.OpenOther(str, Key("wrong")); } catch(InvalidCompositeKeyException) { bThrew = true; }
	Check(bThrew, "needs its key");
	PwDatabase other = OpenVault.OpenOther(str, Key());
	Check(!DatabaseImport.IsSameDatabase(w.Database, other) && DatabaseImport.IsSameDatabase(v.Database, other), "knows its own copy");
	(PwGroup pg, int n) = DatabaseImport.AddCopyOf(w.Database, other, "Imported");
	other.Close();
	Check(n == 1 && w.Entries().Select(OpenVault.Title).SequenceEqual(["Theirs"]) && pg.ParentGroup == w.Database.RootGroup, "copied into a group");
	return Task.CompletedTask;
});

await Test("weak key settings", async () =>
{
	var (v, l, r) = New();
	Check(!v.IsKeyWeak, "a new file's are fine");
	KeePassLib.Cryptography.KeyDerivation.KdfParameters p = new KeePassLib.Cryptography.KeyDerivation.AesKdf().GetDefaultParameters();
	p.SetUInt64(KeePassLib.Cryptography.KeyDerivation.AesKdf.ParamRounds, 6000);
	v.Database.KdfParameters = p;
	Check(v.IsKeyWeak, "6000 rounds aren't");
	v.Strengthen();
	await v.SaveAsync();
	Check(!v.IsKeyWeak && v.SaveError == null && !OpenVault.Open(l, v.Info, r, Key()).IsKeyWeak, "stronger, and it still opens");
});

await Test("databases opened together", async () =>
{
	VaultList l = VaultList.Load(Path.Combine(strDir, "together"));
	FakeFile r1 = new(), r2 = new();
	VaultInfo i1 = new() { Name = "Mine.kdbx", Uri = "1" }, i2 = new() { Name = "Team.kdbx", Uri = "2" }, i3 = new() { Name = "Other.kdbx", Uri = "3" };
	await OpenVault.Create(l, i2, r2, Key("team key")).CloseAsync();
	OpenVault home = OpenVault.Create(l, i1, r1, Key());
	l.AddBeside(i3);
	Check(l.Current == i1 && l.Files.Count == 3, "the first stays the current one");
	OpenVault team = OpenVault.Open(l, i2, r2, Key("team key"), null, true);
	Check(l.Current == i1 && team.Name == "Team", "also after opening another beside it");
	string strPhone = OpensWith.DeviceName("Phone, 9");
	Check(OpensWith.Find(home, l.Files, strPhone).Count == 0, "none to begin with");
	OpensWith.Add(home, i2, team.Name, "team key", strPhone);
	var found = OpensWith.Find(home, l.Files, strPhone);
	Check(found.Count == 1 && found[0].File == i2 && !found[0].WaitForClick && Secrets.ReadPassword(found[0].Entry) == "team key", "found by its name");
	Check(OpensWith.Find(home, l.Files, "Desktop").Count == 0 && AutoOpen.Find(home.Database, Path.Combine(strDir, "Mine.kdbx"), "Desktop").Count == 0, "only on this phone");
	PwEntry pe = found[0].Entry;
	pe.Strings.Remove("IfDevice");
	foreach(string str in new[] { "kdbx://{DB_DIR}/Team.kdbx", "kdbx://{DB_DIR}team.kdbx", @"C:\Users\me\Team.kdbx", "../shared/Team.kdbx", "file:///home/me/Team.kdbx" })
	{
		home.Set(pe, PwDefs.UrlField, str);
		Check(OpensWith.Find(home, l.Files, strPhone).Count == 1, "finds " + str);
	}
	home.Set(pe, PwDefs.UrlField, "Mine.kdbx");
	Check(OpensWith.Find(home, l.Files, strPhone).Count == 0, "never itself");
	home.Set(pe, PwDefs.UrlField, "Team.kdbx");
	pe.CustomData.Set(AutoOpen.ModeKey, AutoOpen.WaitForClickValue);
	Check(OpensWith.Find(home, l.Files, strPhone) is [{ WaitForClick: true }], "waits for a tap");
	var same = new VaultInfo { Name = "team.KDBX", Uri = "4" };
	Check(OpensWith.CanAdd(home, i2, l.Files) && !OpensWith.CanAdd(home, same, l.Files) && OpensWith.Find(home, l.Files.Append(same), strPhone).Count == 0, "not if two have the name");
	i1.Beside = [i2.Id, i3.Id];
	l.Save();
	Check(VaultList.Load(Path.Combine(strDir, "together")).Current!.Beside.Count == 2, "remembers what was open beside it");
	l.Forget(i3);
	Check(i1.Beside.SequenceEqual([i2.Id]), "but not one taken off the list");
	// Both saving at once, over and over, as after a merge
	await Task.WhenAll(Enumerable.Range(0, 6).Select(i => (i % 2 == 0 ? home : team).SaveAsync()));
	Check(home.SaveError == null && team.SaveError == null && !i1.Unsaved && !i2.Unsaved, "both save: " + home.SaveError + team.SaveError);
});

await Test("passwords of real words", () =>
{
	Check(WordList.All.Length >= 1500 && WordList.All.Distinct().Count() == WordList.All.Length && WordList.All.All(s => s.Length is >= 3 and <= 8 && s.All(char.IsAsciiLetterLower)), "the words are fit for it");
	for(int n = 1; n < 15; ++n)
	{
		string[] v = EasyPassword.RealWords(n).Split('-');
		Check(v.Length == Math.Clamp(n, EasyPassword.FewestWords, EasyPassword.MostWords) + 1 && v.Count(s => int.TryParse(s, out _)) == 1 && char.IsAsciiLetterUpper(v[0][0]), "made of words: " + v.Length);
	}
	Check(PasswordStrength.Level(PasswordStrength.EstimateBits(EasyPassword.RealWords(6))) >= StrengthLevel.Strong, "strong");
	return Task.CompletedTask;
});

await Test("backups", async () =>
{
	var (v, l, r) = New();
	VaultInfo f = v.Info;
	Check(Backups.Of(l, f).Count == 0, "none for a new file");
	Add(v, "First"); await v.SaveAsync(); await v.CloseAsync();
	v = OpenVault.Open(l, f, r, Key());
	Check(Backups.Of(l, f).Count == 1, "one as it's opened");
	await v.BackUpAsync();
	Check(Backups.Of(l, f).Count == 1, "not twice the same");
	Add(v, "Second"); await v.SaveAsync(); await v.BackUpAsync();
	Check(Backups.Of(l, f).Count == 2, "one more after a change");
	Backup first = Backups.Of(l, f)[^1];
	byte[] pb = File.ReadAllBytes(first.Path);
	PwDatabase pd = OpenVault.OpenOther(first.Path, Key());
	Check(pd.RootGroup.GetEntries(true).Select(OpenVault.Title).SequenceEqual(["First"]), "holds what was there then");
	pd.Close();

	Add(v, "Third"); await v.SaveAsync(); await v.CloseAsync();
	OpenVault.PutBack(l, f, r, pb);
	Check(f.Unsaved && Backups.Of(l, f).Count == 3, "going back keeps what was there");
	v = OpenVault.Open(l, f, r, Key());
	Check(!v.Conflict && Titles(v).SequenceEqual(["First"]), "and shows the old state");
	await v.SendAsync();
	Check(v.SaveError == null && !f.Unsaved && r.Data.AsSpan().SequenceEqual(pb), "which the user's file has too: " + v.SaveError);
	await v.CloseAsync();
	OpenVault.PutBack(l, f, r, File.ReadAllBytes(Backups.Of(l, f)[0].Path));
	v = OpenVault.Open(l, f, r, Key());
	Check(Titles(v).SequenceEqual(["First", "Second", "Third"]), "and forward again: " + string.Join(",", Titles(v)));
	await v.SendAsync();

	r.Data = ChangedElsewhere(r.Data, x => { var e = new PwEntry(true, true); e.Strings.Set(PwDefs.TitleField, new ProtectedString(false, "Theirs")); x.RootGroup.AddEntry(e, true); });
	byte[] theirs = r.Data.ToArray();
	Add(v, "Mine"); await v.SaveAsync();
	Check(v.Conflict, "changed on both sides");
	await v.OverwriteAsync();
	Check(Backups.Of(l, f).Any(b => File.ReadAllBytes(b.Path).AsSpan().SequenceEqual(theirs)), "what's overwritten is kept");
	bool bThrew = false;
	try { OpenVault.Open(l, f, r, Key("wrong")); } catch(InvalidCompositeKeyException) { bThrew = true; }
	Check(bThrew, "a wrong key still doesn't open it");

	// Offline when going back: sent once it can be
	await v.CloseAsync();
	r.Offline = true;
	OpenVault.PutBack(l, f, r, pb);
	v = OpenVault.Open(l, f, r, Key());
	Check(Titles(v).SequenceEqual(["First"]) && v.FromCopy, "offline too");
	r.Offline = false;
	await v.SendAsync();
	Check(v.SaveError == null && r.Data.AsSpan().SequenceEqual(pb), "sent later: " + v.SaveError);
	await v.CloseAsync();

	var f2 = new VaultInfo { Name = "Many.kdbx" };
	var start = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
	for(int i = 0; i < 60; ++i) Backups.Keep(l, f2, [1, (byte)i, 3], start.AddHours(6 * i));
	List<Backup> many = Backups.Of(l, f2);
	Check(many.Count == Backups.Most && many[0].WhenUtc == start.AddHours(6 * 59), "not without end: " + many.Count);
	Check(many.Skip(5).Select(b => b.WhenUtc.Date).Distinct().Count() == many.Count - 5, "one a day before the last few");
	Check((many[0].WhenUtc - many[^1].WhenUtc).TotalDays >= 7, "back over a week: " + many[^1].WhenUtc);
	l.Forget(f2);
	Check(!Directory.Exists(l.BackupsOf(f2)) && Backups.Of(l, f).Count > 0, "gone with the file, the others not");
	Backups.DeleteAll(l, f);
	Check(Backups.Of(l, f).Count == 0, "deleted");
});

await Test("references to other entries' fields", () =>
{
	var (v, _, _) = New(); var (w, _, _) = New();
	PwEntry main = Add(v, "Main login", "s3cret", "https://main.example"), pe = Add(v, "Other");
	v.Set(main, PwDefs.UserNameField, "jordan");
	main.Strings.Set("Code", new ProtectedString(true, "4711"));
	string strId = main.Uuid.ToHexString();
	string R(string str) { v.Set(pe, PwDefs.PasswordField, str); return OpenVault.Password(pe); }
	foreach((string strRef, string strIs) in new[]
	{
		($"{{REF:P@I:{strId}}}", "s3cret"), ($"{{ref:p@i:{strId.ToLowerInvariant()}}}", "s3cret"), ("{REF:U@T:Main login}", "jordan"), ("{REF:P@T:main LOGIN}", "s3cret"), ("{REF:A@U:jordan}", "https://main.example"),
		("{REF:T@O:4711}", "Main login"), ("{REF:I@T:Main login}", strId), ("a{REF:U@T:Main login}b{REF:P@T:Main login}c", "ajordanbs3cretc"), ("{REF:P@T:Main}", "s3cret"),
		("{REF:P@T:Nobody}", "{REF:P@T:Nobody}"), ("{REF:P@I:12}", "{REF:P@I:12}"), ("{REF:X@T:Main login}", "{REF:X@T:Main login}"), ("{REF:", "{REF:"), ("{REF:P@}", "{REF:P@}"), ("{REF:P@T:Nobody}{REF:U@T:Main login}", "{REF:P@T:Nobody}jordan"), ("plain", "plain")
	}) Check(R(strRef) == strIs, strRef + " gives " + OpenVault.Password(pe));
	v.Set(pe, PwDefs.UserNameField, "{REF:U@I:" + strId + "}");
	Check(OpenVault.User(pe) == "jordan" && OpenVault.Matches(pe, "jordan"), "usernames, also in a search");
	v.Set(main, PwDefs.PasswordField, "changed");
	Check(R($"{{REF:P@I:{strId}}}") == "changed" && FieldRefs.Source(pe, Secrets.ReadPassword(pe)) == main, "follows a change, and knows where it's from");
	PwEntry same = Add(v, "Same", "{ref:p@t:Zz}");
	R("{ref:p@t:Zz}");
	Check(OpenVault.Reused(v.Entries()).Count == 0 && !OpenVault.IsWeak(same), "one password in one place isn't reused, nor weak");
	R($"{{REF:P@I:{strId}}}");
	PwEntry pc = v.CopyTo(pe, w, w.Database.RootGroup);
	Check(Secrets.ReadPassword(pc) == "changed" && pc.Strings.GetSafe(PwDefs.PasswordField).IsProtected && Secrets.ReadPassword(pe).StartsWith("{REF:"), "a copy elsewhere has the password itself");
	Add(v, "Main two", "x");
	Check(R("{REF:P@T:Main}") == "{REF:P@T:Main}", "not a guess between two");
	// Round and round, and more at every step
	PwEntry a = Add(v, "A", "{REF:P@T:B}{REF:P@T:B}{REF:P@T:B}"), b = Add(v, "B", "{REF:P@T:A}{REF:P@T:A}{REF:P@T:A}");
	Check(OpenVault.Password(a).Length < 5000 && OpenVault.Password(b).Length > 0, "one that never ends does");

	// Security (LW-A02): a reference planted in an entry from somewhere untrusted
	// must not reach an unrelated entry's secret. It reaches only entries that
	// share the referrer's own website or app.
	PwEntry bank = Add(v, "Bank login", "bank-secret", "https://bank.example");
	string strBankId = bank.Uuid.ToHexString();
	PwEntry evil = Add(v, "Evil", "{REF:P@T:Bank login}", "https://evil.example");
	Check(OpenVault.Password(evil) == "{REF:P@T:Bank login}" && FieldRefs.Source(evil, Secrets.ReadPassword(evil)) == null, "a reference can't cross into another site's entry");
	v.Set(evil, PwDefs.UserNameField, "{REF:P@I:" + strBankId + "}");
	Check(OpenVault.User(evil) == "{REF:P@I:" + strBankId + "}", "nor by id, nor into the username");
	PwEntry sibling = Add(v, "Bank card", "{REF:P@I:" + strBankId + "}", "https://bank.example");
	Check(OpenVault.Password(sibling) == "bank-secret", "but shares within the same site");
	PwEntry evilApp = Add(v, "Evil app", "{REF:P@T:Bank login}");
	evilApp.Strings.Set("KP2A_URL", new ProtectedString(false, "androidapp://com.evil"));
	Check(OpenVault.Password(evilApp) == "{REF:P@T:Bank login}", "an app's entry can't reach a website's");
	bank.Strings.Set("KP2A_URL", new ProtectedString(false, "androidapp://com.evil"));
	Check(OpenVault.Password(evilApp) == "bank-secret", "only when they're saved for the same app");
	return Task.CompletedTask;
});

await Test("several entries at once", async () =>
{
	var (v, l, r) = New();
	PwGroup root = v.Database.RootGroup, g = root.Groups.GetAt(0);
	List<PwEntry> all = Enumerable.Range(0, 6).Select(i => Add(v, "E" + i)).ToList();
	string Order() => string.Join(",", root.Entries.Select(OpenVault.Title));
	string strOrder = Order();
	PwEntry[] some = [all[4], all[0], all[2]];
	v.Move(some, g);
	Check(g.Entries.UCount == 3 && root.Entries.UCount == 3 && v.TakeUndo()!() && Order() == strOrder, "moved and back in order: " + Order());
	v.Delete(some);
	Check(some.All(v.IsRecycled) && v.TakeUndo()!() && Order() == strOrder, "deleted and back in order: " + Order());
	v.Move(some.Take(1), g);
	v.Delete(some);
	v.Restore(some);
	Check(some[0].ParentGroup == g && some[1].ParentGroup == root && v.Recycled().Count == 0, "each restored to its own group");
	Check(v.TakeUndo()!() && v.Recycled().Count == 3, "and undone");
	v.Delete(some);
	Check(v.TakeUndo() == null && v.Entries().Count == 3, "deleted for good from the bin");
	v.Move(Array.Empty<PwEntry>(), g);
	Check(v.TakeUndo() == null, "nothing for nothing");
	await v.SaveAsync();
	Check(v.SaveError == null, "saves");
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
	public sealed class EntryIcon { internal static EntryIcon FromLines(string strPath) => new(); internal static EntryIcon FromPath(string strPath, string strColor) => new(); }
}
