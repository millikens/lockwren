using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.VisualTree;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;

// Unlocking with Windows Hello or Touch ID. The system's part is played by
// FakeHello: a real prompt needs a face or a finger. Each system's own part
// is checked as far as it goes without asking for one.
internal static partial class Program
{
	/// <summary>Stands in for Windows Hello or Touch ID, keeping keys in memory.</summary>
	private sealed class FakeHello : IQuickUnlockProtector
	{
		public readonly Dictionary<string, byte[]> Kept = new();
		public int Prompts, SetUps;
		public string? LastReason;
		/// <summary>Thrown by the next set-up or prompt: a cancel, a reset...</summary>
		public Exception? Next;

		public string Name { get; set; } = "Fake ID";
		public bool IsAvailable => true;

		public void SetUp(nint hWnd)
		{
			++SetUps;
			if(Next is Exception ex) { Next = null; throw ex; }
		}

		public byte[] Protect(byte[] pbKey32)
		{
			string strId = Guid.NewGuid().ToString("N");
			Kept[strId] = pbKey32.ToArray();
			return Encoding.UTF8.GetBytes(strId);
		}

		public byte[] Unprotect(byte[] pbProtected, string strReason, nint hWnd)
		{
			++Prompts;
			LastReason = strReason;
			if(Next is Exception ex) { Next = null; throw ex; }
			return Kept.TryGetValue(Encoding.UTF8.GetString(pbProtected), out byte[]? pb) ? pb.ToArray()
				: throw new QuickUnlockGoneException("Not kept any more.");
		}

		public void Forget(byte[] pbProtected) => Kept.Remove(Encoding.UTF8.GetString(pbProtected));
		public void ForgetAll() => Kept.Clear();
	}

	private static FakeHello UseFakeHello()
	{
		var f = new FakeHello();
		QuickUnlock.Platform = f;
		QuickUnlock.UtcNow = () => DateTime.UtcNow;
		File.Delete(QuickUnlock.FilePath);
		return f;
	}

	private static void EndFakeHello()
	{
		QuickUnlock.Platform = null; // The system's again
		QuickUnlock.UtcNow = () => DateTime.UtcNow;
		File.Delete(QuickUnlock.FilePath);
	}

	private static async Task Until(Func<bool> f, int nMs = 3000)
	{
		for(int i = 0; i < nMs / 20 && !f(); ++i) await Task.Delay(20);
	}

	private static async Task QuickUnlockClick(UnlockView v)
	{
		Call(v, "OnQuickUnlock", null, new Avalonia.Interactivity.RoutedEventArgs());
		await Until(() => !(bool)Field(v, "m_bBusy")!);
		await Task.Delay(50);
	}

	private static async Task QuickUnlockStore()
	{
		FakeHello f = UseFakeHello();
		try
		{
			// A database with a master password and a key file
			string strPath = Path.Combine(g_strDir, "quick.kdbx");
			string strKeyFile = Path.Combine(g_strDir, "quick.keyx");
			MasterKeyChange.CreateKeyFile(strKeyFile);
			CompositeKey key = Key(Master);
			key.AddUserKey(new KcpKeyFile(strKeyFile));
			var pd = new PwDatabase();
			pd.New(IOConnectionInfo.FromPath(strPath), key);
			pd.KdfParameters = new AesKdf().GetDefaultParameters();
			pd.KdfParameters.SetUInt64(AesKdf.ParamRounds, 10);
			pd.Save(null);
			pd.Close();

			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.None, "kept before anything was");
			QuickUnlock.Remember(strPath, key);
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.Ready, "not kept");

			// Nothing in the file gives the key away: not the password, not
			// the hash KeePass makes of it, not the key file's key
			string strFile = File.ReadAllText(QuickUnlock.FilePath);
			byte[] pbPasswordHash = SHA256.HashData(Encoding.UTF8.GetBytes(Master));
			byte[] pbFileKey = key.UserKeys.OfType<KcpKeyFile>().Single().KeyData.ReadData();
			Check(!strFile.Contains(Master), "the password is in the file");
			foreach(JsonNode? n in JsonNode.Parse(strFile)!["Databases"]!.AsArray())
				foreach(string strField in new[] { "Protected", "Nonce", "Data" })
				{
					byte[] pb = Convert.FromBase64String((string)n![strField]!);
					Check(pb.AsSpan().IndexOf(pbPasswordHash) < 0 && pb.AsSpan().IndexOf(pbFileKey) < 0, "the key is in the file as it is");
				}

			// Given back after a prompt that names the database, it opens it
			CompositeKey kBack = await QuickUnlock.UnlockAsync(strPath, 0);
			Check(f.Prompts == 1 && f.LastReason!.Contains("quick.kdbx"), "no prompt, or it doesn't name the database: " + f.LastReason);
			Check(kBack.EqualsValue(key), "a different key came back");
			var pdBack = new PwDatabase();
			pdBack.Open(IOConnectionInfo.FromPath(strPath), kBack, null);
			pdBack.Close();

			// Its parts are checked like typed ones: exporting and changing the
			// master key still want the master password
			Check(MasterKeyChange.HasPassword(kBack) && MasterKeyChange.HasKeyFile(kBack) &&
				MasterKeyChange.KeyFilePath(kBack) == Path.GetFullPath(strKeyFile), "its parts aren't recognised");
			Check(MasterKeyChange.IsCurrentPassword(kBack, Master) && !MasterKeyChange.IsCurrentPassword(kBack, "wrong"), "password check");
			Check(MasterKeyChange.IsCurrentKeyFile(kBack, strKeyFile) && !MasterKeyChange.IsCurrentKeyFile(kBack, null), "key file check");
			Check(MasterKeyChange.Build(kBack, "wrong", "New-1", "New-1", null, out _) != null, "a master key change went ahead with a wrong current password");

			// Kept again from a key given back (switching on while it's open): the same, once
			QuickUnlock.Remember(strPath, kBack);
			Check((await QuickUnlock.UnlockAsync(strPath, 0)).EqualsValue(key) && f.Kept.Count == 1, "kept differently, or the old one left behind");

			// Cancelled: nothing changes
			f.Next = new QuickUnlockCancelledException();
			await Throws<QuickUnlockCancelledException>(() => QuickUnlock.UnlockAsync(strPath, 0));
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.Ready, "forgotten after a cancel");

			// Bound to its database: put under another's name, it doesn't decrypt, and is forgotten
			string strOther = Create("quick-other");
			JsonNode j = JsonNode.Parse(File.ReadAllText(QuickUnlock.FilePath))!;
			j["Databases"]![0]!["Path"] = Path.GetFullPath(strOther);
			File.WriteAllText(QuickUnlock.FilePath, j.ToJsonString());
			await Throws<QuickUnlockGoneException>(() => QuickUnlock.UnlockAsync(strOther, 0));
			Check(QuickUnlock.State(strOther) == QuickUnlock.KeptState.None && f.Kept.Count == 0, "kept after it failed");

			// Damaged: forgotten
			QuickUnlock.Remember(strPath, key);
			j = JsonNode.Parse(File.ReadAllText(QuickUnlock.FilePath))!;
			byte[] pbData = Convert.FromBase64String((string)j["Databases"]![0]!["Data"]!);
			pbData[3] ^= 1;
			j["Databases"]![0]!["Data"] = Convert.ToBase64String(pbData);
			File.WriteAllText(QuickUnlock.FilePath, j.ToJsonString());
			await Throws<QuickUnlockGoneException>(() => QuickUnlock.UnlockAsync(strPath, 0));
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.None, "a damaged entry kept");

			// The system lost its key (Windows Hello reset, new fingerprints): forgotten
			QuickUnlock.Remember(strPath, key);
			f.Next = new QuickUnlockGoneException("Reset.");
			await Throws<QuickUnlockGoneException>(() => QuickUnlock.UnlockAsync(strPath, 0));
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.None, "kept after the system lost its key");

			// Two weeks after the master password was last typed: it's wanted
			// again, and nobody is asked for a face or finger first
			QuickUnlock.Remember(strPath, key);
			int nPrompts = f.Prompts;
			QuickUnlock.UtcNow = () => DateTime.UtcNow.AddDays(QuickUnlock.KeepDays + 1);
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.Expired, "not expired after two weeks");
			try { await QuickUnlock.UnlockAsync(strPath, 0); Check(false, "unlocked after two weeks"); }
			catch(QuickUnlockException ex) when(ex is not QuickUnlockGoneException and not QuickUnlockCancelledException) { }
			Check(f.Prompts == nPrompts, "asked for a face or finger for a key that can't be used");
			// Typing it starts the two weeks over
			QuickUnlock.Remember(strPath, key);
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.Ready, "not kept again");
			// Setting the clock back doesn't make it last longer
			QuickUnlock.UtcNow = () => DateTime.UtcNow.AddDays(-30);
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.Expired, "a clock set back made it last longer");
			// Long expired: dropped, from the system too
			QuickUnlock.UtcNow = () => DateTime.UtcNow.AddDays(QuickUnlock.KeepDays + 200);
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.None && f.Kept.Count == 0, "kept long after it expired");

			// Switched off: everything goes
			QuickUnlock.UtcNow = () => DateTime.UtcNow;
			QuickUnlock.Remember(strPath, key);
			QuickUnlock.Remember(strOther, Key(Master));
			Check(f.Kept.Count == 2, "two databases");
			QuickUnlock.ForgetAll();
			Check(!File.Exists(QuickUnlock.FilePath) && f.Kept.Count == 0, "kept after switching off");
		}
		finally { EndFakeHello(); }
	}

	private static async Task QuickUnlockScreen()
	{
		FakeHello f = UseFakeHello();
		try
		{
			string strPath = Create("quickui");
			var s = new AppSettings { WarnWeakKeySettings = false, QuickUnlock = true };
			var w = new MainWindow(s, strPath)
			{
				ShowActivated = false, ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.Manual, Position = new Avalonia.PixelPoint(-4000, -4000)
			};
			w.Show();
			await Task.Delay(250);
			Button Quick(UnlockView u) => Find<Button>(u, "QuickUnlockButton");
			string? Error(UnlockView u) => Find<TextBlock>(u, "ErrorText").Text;

			var v = (UnlockView)Host(w)!;
			Check(!Quick(v).IsVisible, "offered before the master password was used");
			Unlock(v, Master);
			await Until(() => Host(w) is DatabaseView);
			Check(Host(w) is DatabaseView, "the master password didn't open it");
			Check(QuickUnlock.State(strPath) == QuickUnlock.KeptState.Ready, "its key wasn't kept");

			// Locked: offered, and a cancel changes nothing and says nothing
			Check(await w.LockAsync(), "didn't lock");
			v = (UnlockView)Host(w)!;
			Check(Quick(v).IsVisible && Find<TextBlock>(v, "QuickUnlockText").Text == "Unlock with Fake ID", "not offered on the lock screen");
			f.Next = new QuickUnlockCancelledException();
			await QuickUnlockClick(v);
			Check(Host(w) == v && string.IsNullOrEmpty(Error(v)) && Quick(v).IsVisible, "a cancel did something");
			await QuickUnlockClick(v);
			await Until(() => Host(w) is DatabaseView);
			Check(Host(w) is DatabaseView && f.Prompts == 2, "the kept key didn't open it");

			// Over unsaved changes: resumes the same way
			EntryPanel p = w.GetVisualDescendants().OfType<EntryPanel>().First();
			BeginEdit(w);
			Find<TextBox>(p, "NotesBox").Text = "kept";
			await LockUnattended(w);
			v = (UnlockView)Host(w)!;
			Check(Quick(v).IsVisible, "not offered over unsaved changes");
			await QuickUnlockClick(v);
			Check(Host(w) is DatabaseView && Find<TextBox>(p, "NotesBox").Text == "kept", "didn't resume");
			p.Cancel();

			// Switched off in the settings: not offered
			Check(await w.LockAsync(), "didn't lock");
			s.QuickUnlock = false;
			v = (UnlockView)Host(w)!;
			Call(v, "UpdateUi");
			Check(!Quick(v).IsVisible, "offered while switched off");
			s.QuickUnlock = true;
			Call(v, "UpdateUi");

			// Expired: not offered, and the screen says why
			QuickUnlock.UtcNow = () => DateTime.UtcNow.AddDays(QuickUnlock.KeepDays + 1);
			Call(v, "UpdateUi");
			Check(!Quick(v).IsVisible && Find<TextBlock>(v, "Subheading").Text == QuickUnlock.ExpiredMessage, "expired, but offered or not explained");
			QuickUnlock.UtcNow = () => DateTime.UtcNow;
			Call(v, "UpdateUi");

			// The master key was changed elsewhere: the kept key fails, is
			// forgotten, and the password is asked for. It's not a wrong guess.
			const string strNew = "Changed-Elsewhere-1";
			PwDatabase pdOther = Open(strPath);
			pdOther.MasterKey = Key(strNew);
			pdOther.Save(null);
			pdOther.Close();
			await QuickUnlockClick(v);
			Check(Host(w) == v && (Error(v) ?? "").Contains("master key has changed") && !Quick(v).IsVisible &&
				QuickUnlock.State(strPath) == QuickUnlock.KeptState.None, "an old kept key wasn't dealt with: " + Error(v));
			Check((int)Field(v, "m_nWrong")! == 0, "counted as a wrong password");
			Unlock(v, strNew);
			await Until(() => Host(w) is DatabaseView);
			Check(Host(w) is DatabaseView && QuickUnlock.State(strPath) == QuickUnlock.KeptState.Ready, "the new master key wasn't kept");
			await CloseWindow(w);
		}
		finally { EndFakeHello(); }
	}

	/// <summary>The list of entries can't take focus itself, only its rows:
	/// after an unlock a row must have it, or Ctrl+L and the other keys went
	/// nowhere. With nothing focused at all, they still reach the database.</summary>
	private static async Task ShortcutsAfterUnlock()
	{
		FakeHello f = UseFakeHello();
		try
		{
			string strPath = Create("shortcuts");
			var s = new AppSettings { WarnWeakKeySettings = false, QuickUnlock = true };
			var w = new MainWindow(s, strPath)
			{
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.Manual, Position = new Avalonia.PixelPoint(-4000, -4000)
			};
			w.Show();
			w.Activate();
			await Task.Delay(250);
			Avalonia.Input.IFocusManager fm = w.FocusManager!;
			bool InDatabase() => fm.GetFocusedElement() is Avalonia.Visual f && Host(w) is DatabaseView d && d.IsVisualAncestorOf(f);
			async Task CtrlL()
			{
				// Where the keyboard sends it: what has focus, or else the window
				var target = fm.GetFocusedElement() as Avalonia.Interactivity.Interactive ?? w;
				target.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
					Key = Avalonia.Input.Key.L, KeyModifiers = Avalonia.Input.KeyModifiers.Control });
				await Until(() => Host(w) is UnlockView);
			}

			var v = (UnlockView)Host(w)!;
			Unlock(v, Master);
			await Until(() => Host(w) is DatabaseView && InDatabase());
			Check(InDatabase(), "nothing has focus after the master password");
			await CtrlL();
			Check(Host(w) is UnlockView, "Ctrl+L didn't lock after the master password");

			v = (UnlockView)Host(w)!;
			Find<Button>(v, "QuickUnlockButton").Focus();
			await QuickUnlockClick(v);
			await Until(() => Host(w) is DatabaseView && InDatabase());
			Check(InDatabase(), "nothing has focus after Fake ID");
			await CtrlL();
			Check(Host(w) is UnlockView, "Ctrl+L didn't lock after Fake ID");

			await QuickUnlockClick((UnlockView)Host(w)!);
			await Until(() => Host(w) is DatabaseView && InDatabase());
			fm.Focus(null);
			Check(fm.GetFocusedElement() == null, "focus wasn't cleared");
			await CtrlL();
			Check(Host(w) is UnlockView, "Ctrl+L didn't lock with nothing focused");
			await CloseWindow(w);
		}
		finally { EndFakeHello(); }
	}

	private static async Task QuickUnlockSettings()
	{
		FakeHello f = UseFakeHello();
		try
		{
			(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("quickset"));
			var s = (AppSettings)Field(w, "m_settings")!;
			CheckBox Box(Window d) => d.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "QuickUnlockBox");
			void Ok(Window d) => d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "OK")
				.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

			var tShow = (Task)Call(w, "ShowSettingsAsync")!;
			Window d = await Dialog(w);
			Check(Box(d).Content as string == "Unlock with Fake ID" && Box(d).IsChecked == false, "not offered, or on from the start");

			// Cancelled while setting up: stays off, and says so
			f.Next = new QuickUnlockCancelledException();
			Box(d).IsChecked = true;
			Ok(d);
			await Until(() => Box(d).IsChecked == false);
			Check(d.IsVisible && Box(d).IsChecked == false && !s.QuickUnlock &&
				d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && (t.Text ?? "").Contains("wasn't set up")),
				"a cancelled set-up switched it on, or said nothing");

			// On: set up, and the open database's key kept at once
			Box(d).IsChecked = true;
			Ok(d);
			await tShow;
			Check(f.SetUps == 2 && s.QuickUnlock && AppSettings.Load().QuickUnlock, "not switched on");
			Check(QuickUnlock.State(vm.FilePath) == QuickUnlock.KeptState.Ready && (vm.StatusMessage ?? "").Contains("can unlock this database"),
				"the open database's key wasn't kept: " + vm.StatusMessage);

			// A new master key replaces the kept one
			string? strError = await (Task<string?>)Call(w, "ApplyMasterKeyAsync", vm, Key("New-Made-Up-Pass-2"))!;
			Check(strError == null && (await QuickUnlock.UnlockAsync(vm.FilePath, 0)).EqualsValue(Key("New-Made-Up-Pass-2")),
				"the old master key is still kept: " + strError);

			// Off: everything kept goes
			tShow = (Task)Call(w, "ShowSettingsAsync")!;
			d = await Dialog(w);
			Check(Box(d).IsChecked == true, "not shown as on");
			Box(d).IsChecked = false;
			Ok(d);
			await tShow;
			Check(!s.QuickUnlock && !File.Exists(QuickUnlock.FilePath) && f.Kept.Count == 0, "keys kept after switching off");
			await CloseWindow(w);
		}
		finally { EndFakeHello(); }
	}

	/// <summary>Each system's own part, without asking for a face or finger.</summary>
	private static Task QuickUnlockSystem()
	{
		if(OperatingSystem.IsWindows())
		{
			var h = new WinHello();
			// Only opens the Windows Hello key provider: asks nothing, changes nothing
			Console.WriteLine($"      Windows Hello: {(h.IsAvailable ? "available" : "not available")}");
			Check(QuickUnlock.Name == "Windows Hello", "not Windows Hello on Windows");
			// Looks for Lockwren's key without a prompt: the provider takes its
			// name, and a missing key is "none", not an error
			if(h.IsAvailable)
			{
				bool bKey = WinHello.HasKey();
				Console.WriteLine($"      Lockwren's Windows Hello key: {(bKey ? "set up" : "not set up")}");
			}
		}
		else if(OperatingSystem.IsMacOS())
		{
			var t = new MacTouchId();
			// The calls into LocalAuthentication work, whether or not this Mac has Touch ID
			long nReason = MacTouchId.Probe();
			Console.WriteLine($"      Touch ID: {(t.IsAvailable ? "available" : "not available")} (LocalAuthentication says {nReason})");
			Check(QuickUnlock.Name == "Touch ID", "not Touch ID on a Mac");

			// The keychain part, with a time limit (a locked keychain would ask for its password)
			Task<string?> tKeychain = Task.Run(KeychainRoundTrip);
			if(!tKeychain.Wait(TimeSpan.FromSeconds(30))) throw new SkipException("the keychain didn't answer (locked?)");
			if(tKeychain.Result?.StartsWith("add ") == true) throw new SkipException("no keychain to write to: " + tKeychain.Result);
			Check(tKeychain.Result == null, "keychain: " + tKeychain.Result);
		}
		else Check(!QuickUnlock.IsAvailable && QuickUnlock.Platform == null, "offered where nothing can do it");
		return Task.CompletedTask;
	}

	/// <summary>A keychain item added, read back and deleted, as Touch ID
	/// unlock keeps keys. Null if all went well.</summary>
	[System.Runtime.Versioning.SupportedOSPlatform("macos")]
	private static string? KeychainRoundTrip()
	{
		string strAccount = "test-" + Guid.NewGuid().ToString("N");
		byte[] pb = RandomNumberGenerator.GetBytes(64);
		int nAdd = MacTouchId.AddItem(strAccount, pb);
		if(nAdd != 0) return "add " + nAdd;
		int nCopy = MacTouchId.CopyItem(strAccount, out byte[]? pbBack);
		int nDelete = MacTouchId.DeleteItem(strAccount);
		int nAfter = MacTouchId.CopyItem(strAccount, out _);
		return nCopy == 0 && pbBack != null && pbBack.AsSpan().SequenceEqual(pb) && nDelete == 0 && nAfter == -25300 ? null
			: $"read {nCopy}, deleted {nDelete}, read after {nAfter}";
	}
}
