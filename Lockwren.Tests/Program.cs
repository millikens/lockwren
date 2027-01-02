using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Lockwren;
using Lockwren.Services;
using Lockwren.ViewModels;
using Lockwren.Views;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;

// All data here is made up.
internal static partial class Program
{
	private const string Master = "made-up master";
	private const string Secret = "Made-Up-Secret-42!";
	private static string g_strDir = string.Empty;
	private static int g_nPassed, g_nFailed, g_nSkipped;

	[STAThread]
	private static int Main(string[] args)
	{
		// Windows: in a desktop of their own. Elsewhere they run in this session,
		// and the tests that need Windows say they were skipped.
		if(OperatingSystem.IsWindows() && !args.Contains("--child") && RunPrivately(args) is int nExit) return nExit;

		if(OperatingSystem.IsWindows()) SystemLibraries.Protect();
		bool bPrivate = args.Contains("--child");
		g_strOnly = args.FirstOrDefault(a => a.StartsWith("--only=", StringComparison.Ordinal))?[7..];
		g_strDir = Directory.CreateTempSubdirectory("kptests_").FullName;
		AppSettings.FilePath = Path.Combine(g_strDir, "settings.json");
		QuickUnlock.FilePath = Path.Combine(g_strDir, "quick-unlock.json");
		BrandLogos.FilePath = Path.Combine(g_strDir, "logos.json");
		Lockwren.Program.BuildAvaloniaApp().SetupWithoutStarting();
		SecureClipboard.RouteTextBoxes();
		SecureInput.Start();
		Announcer.Start();

		var cts = new CancellationTokenSource();
		Dispatcher.UIThread.Post(async () =>
		{
			string? strShots = args.FirstOrDefault(a => a.StartsWith("--screenshots=", StringComparison.Ordinal))?[14..];
			string? strReadme = args.FirstOrDefault(a => a.StartsWith("--readme-screenshots=", StringComparison.Ordinal))?[21..];
			// Screenshots in another language: --lang=de (the tests themselves run in English)
			string? strLang = args.FirstOrDefault(a => a.StartsWith("--lang=", StringComparison.Ordinal))?[7..];
			if(strLang != null && (strShots != null || strReadme != null)) Lang.Load(strLang);
			// Screenshots and layout checks in a contrast theme: --contrast=dark or light
			string? strContrast = args.FirstOrDefault(a => a.StartsWith("--contrast=", StringComparison.Ordinal))?[11..];
			if(strContrast != null) HighContrast.Apply(strContrast == "light" ? ContrastLight : ContrastDark);
			// And at a larger text size, as Windows' Text size makes it: --text-size=225 (percent)
			string? strTextSize = args.FirstOrDefault(a => a.StartsWith("--text-size=", StringComparison.Ordinal))?[12..];
			TextSize.Apply(strTextSize != null ? double.Parse(strTextSize, System.Globalization.CultureInfo.InvariantCulture) / 100 : 1);
			string? strLayout = args.FirstOrDefault(a => a.StartsWith("--check-layout", StringComparison.Ordinal))?[14..].TrimStart('=');
			if(strLayout != null) await CheckLayouts(strLayout);
			else if(strShots != null) await TakeScreenshots(strShots, Shots());
			else if(strReadme != null) await TakeScreenshots(strReadme, ReadmeShots());
			else await RunAll(bPrivate);
			cts.Cancel();
		});
		Dispatcher.UIThread.MainLoop(cts.Token);

		try { Directory.Delete(g_strDir, true); } catch(Exception) { }
		Console.WriteLine($"{g_nPassed} passed, {g_nFailed} failed, {g_nSkipped} skipped ({RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture})");
		return g_nFailed == 0 ? 0 : 1;
	}

	private static async Task RunAll(bool bClipboard)
	{
		await Test("The cost check sees what KeePassLib would run, however the header is written", CostCheckBypasses);
		await Test("Common passwords are rated weak", CommonPasswords);
		await Test("A failed save leaves the old file as it was", FailedSave);
		await Test("Waiting for an automatic save waits for all of it", SaveFinishesFirst);
		await Test("Key files aren't replaced, a late change stops a save, costly files are caught", DataSafety);
		await Test("Imports, attachment names and settings are kept in bounds", ImportBounds);
		await Test("A save cut off half-way leaves the old file as it was", CutOffSave);
		await Test("A file changed elsewhere isn't overwritten; merging keeps both", ChangedElsewhere);
		await Test("Merging with a different master password changes nothing", MergeOtherKey);
		await Test("Overwriting on request works", OverwriteElsewhere);
		await Test("Saving through a link keeps the link", SaveThroughLink);
		await Test("A huge header field in a tiny file uses little memory", HugeHeader);
		await Test("Viewing, editing and saving keep passwords encrypted in memory", StaysProtected);
		await Test("Auto-lock closes an unchanged editor", LockCleanEditor);
		await Test("Auto-lock covers unsaved edits and gives them back", LockDirtyEditor);
		await Test("Auto-lock isn't held off by an open dialog", LockWithDialog);
		await Test("Auto-lock counts time asleep, and a clock change can't put it off", LockAfterSleep);
		await Test("Auto-lock covers a database that can't be saved, then closes it", LockFailedSave);
		await Test("Locking Windows locks the database", LockWithWindows);
		await Test("The screen turning off or sleep locks", LockOnPower);
		await Test("The lock screen waits after wrong passwords and clears a password left typed", LockScreenWaits);
		await Test("Settings are saved, checked, and screen-capture protection follows them", SettingsWindow);
		await Test("Settings are kept where each system keeps them", SettingsLocation);
		await Test("Shortcuts are shown with ⌘ on a Mac, and Auto-type only on Windows", PlatformKeys);
		await Test("Opening warns about costly files and points out a leftover safety copy", OpenThroughLockScreen);
		await Test("A change made while locking is saved too", ChangeWhileLocking);
		await Test("Locking twice at once is harmless", LockTwice);
		await Test("A change saved elsewhere is merged without asking; it asks only when it can't be", ConflictDialog);
		await Test("Weak key settings are offered an upgrade", WeakKey);
		await Test("Custom fields can be added, hidden, renamed and removed", CustomFields);
		await Test("An entry's auto-type sequence can be set, checked and cleared", AutoTypeField);
		await Test("Attachments can be added, saved out and removed", Attachments);
		await Test("History shows each version and restores one, keeping the version it replaces", EntryHistoryWindow);
		await Test("One-time codes match RFC 6238 and read every storage format", TotpFormats);
		await Test("One-time codes show, copy, and can be set up and removed", TotpPanel);
		await Test("A new master key is checked before it's used", MasterKeyChecks);
		await Test("Changing the master key saves with it, and locking asks for it", MasterKeyApply);
		await Test("A master key change that can't be saved is undone", MasterKeyFailedSave);
		await Test("Quick unlock keeps keys encrypted, bound to their database, for two weeks", QuickUnlockStore);
		await Test("The lock screen offers Windows Hello or Touch ID once the master password has been used", QuickUnlockScreen);
		await Test("Ctrl+L locks after every unlock, even with nothing focused", ShortcutsAfterUnlock);
		await Test("Typing in a password box is kept from other programs only while it has focus", SecureInputFollowsFocus);
		await Test("On a Mac, windows stay out of screen capture and copied passwords stay on this Mac", MacProtections);
		await Test("A contrast theme's colours are used, and Lockwren's own again without one", ContrastTheme);
		await Test("Text gets larger with the text size, and nothing else does", TextSizeFollows);
		await Test("On a Mac, locking, sleep and switching user lock Lockwren", MacLocksWithSystem);
		await Test("On Linux, locking, sleep and the screensaver lock Lockwren", LinuxLocksWithSystem);
		await Test("Quick unlock is switched on and off in Settings, and follows a new master key", QuickUnlockSettings);
		await Test("Windows Hello and Touch ID are found where the system has them", QuickUnlockSystem);
		await Test("CSV: quotes, line breaks, delimiters and byte order marks", CsvParsing);
		await Test("CSV exports from browsers and password managers import", CsvImportFormats);
		await Test("CSV export imports back the same, without the recycle bin", CsvRoundTrip);
		await Test("Another database is copied in; a copy of this one is merged", ImportDatabase);
		await Test("Auto-type sequences are read as KeePass reads them", AutoTypeSequences);
		await Test("The auto-type shortcut finds the entries that fit a window", AutoTypeMatching);
		await Test("Browser encryption matches NaCl's published test vectors", NaClVectors);
		await Test("Browsers connect, are asked about, and fill and save logins", BrowserProtocolFlow);
		await Test("Browser logins match the site, not look-alikes", BrowserUrlMatching);
		await Test("Browsers reach Lockwren through the proxy", BrowserThroughProxy);
		await Test("The proxy finds a Lockwren that starts later, and ends when it closes", BrowserProxyLifetime);
		await Test("Uninstalling takes Lockwren out of the browsers and puts KeePassXC back", BrowserUninstall);
		await Test("The Store build registers through reg.exe, and puts KeePassXC back", StoreBrowsers);
		await Test("On Linux, Snap Firefox and Flatpak browsers are registered too, and put back", BrowserSandboxed);
		await Test("Passkeys register and sign in as websites check them", BrowserPasskeys);
		await Test("A browser goes through the proxy to the real window and its questions", BrowserRealWindow);
		await Test("Browsers: logins come from every connected database, marked, and saves go where chosen", BrowserSeveralDatabases);
		await Test("Browsers: the window asks where a login goes, and auto-type covers every database", BrowserAndAutoTypeInWindow);
		await Test("Accessibility tools aren't told a hidden password", Accessibility);
		await Test("Screen readers are told errors and notices as they appear", Announcements);
		await Test("Typing in a list goes to the row that starts with it", TypingInLists);
		await Test("Entries' own icons are shown only if whole and within limits, on a background they stand out on", EntryIconChecks);
		await Test("Entries' own icons are shown in the list and details, and the letter without one", EntryIconsShown);
		await Test("Logos: only those on the list are taken from a Simple Icons file, whatever else it holds", LogoFileChecks);
		await Test("Logos: a file is chosen in Settings, and kept only on OK", LogoImportInSettings);
		await Test("Logos: a website gets its brand's logo, a lookalike doesn't", LogoMatching);
		await Test("Logos: shown in the list and details once imported, never stored in the database", LogosShown);
		await Test("Logos: switched off or removed in Settings, only on OK; the entries' own icons stay", LogosOffAndRemoved);
		await Test("Entry icons: a picture is made small, square and upright, and damaged or huge ones are refused", IconPictures);
		await Test("Entry icons: chosen, changed and taken away in the editor, stored once, with history", IconInEditor);
		await Test("Entry icons: a plain icon or an imported logo is found by name and becomes the entry's own", IconPicked);
		await Test("Plain icons: every one can be drawn, in every language, and no business is also a brand", PlainIconData);
		await Test("Plain icons: whole words of a title and real websites get one, nothing else does", PlainIconMatching);
		await Test("Plain icons: shown when there's nothing better, never stored, and can be turned off", PlainIconsShown);
		await Test("Input methods can't read a hidden password", InputMethods);
		await Test("No network: web addresses are refused without connecting", WebAddressesRefused);
		await Test("No network: the programs contain no network code", NoNetworkCode);
		await Test("Toolkit: sizes, bus addresses and network paths are checked", Toolkit);
		await Test("With one database open, the sidebar, saving and undo are as before", OneDatabaseAsBefore);
		await Test("Databases: a second opens beside the first, each with its own password and file, and Lock all locks both", OpenSecondDatabase);
		await Test("Databases: a new one is made and opened beside the first", NewSecondDatabase);
		await Test("Databases: all entries, search and Needs attention cover every open one, labelled by database", ViewsAcrossDatabases);
		await Test("Databases: a database's groups hide and show again, by its menu, its chevron and the arrow keys", HideAndShowGroups);
		await Test("AutoOpen: IfDevice and paths are read as KeePassXC reads them", AutoOpenRules);
		await Test("AutoOpen: \"Open it with Personal\" saves an entry, and one unlock then opens both", AutoOpenRemember);
		await Test("AutoOpen: entries written in KeePassXC open, with no loops or chains", AutoOpenAsKeePassXC);
		await Test("AutoOpen: a saved password that stopped working is updated after unlocking", AutoOpenStalePassword);
		await Test("AutoOpen: a network path isn't touched until the user agrees", AutoOpenNetwork);
		await Test("Databases: the command bar still fits with a second database open", CommandBarFitsSecondDatabase);
		await Test("Databases: entries move and copy between databases, with Undo", MoveBetweenDatabases);
		await Test("Databases: a teammate's change is merged into the team's by itself, and auto-lock keeps unsaved changes in either", SecondDatabaseConflictsAndLock);
		await SharedEditingTests();
		if(bClipboard)
		{
			await Test("Ctrl+C in a text box is kept out of history and cleared", ClipboardFromTextBox);
			await Test("A busy clipboard fails the copy rather than its protection", ClipboardBusyCopy);
			await Test("A busy clipboard is cleared as soon as it's free", ClipboardBusyClear);
			await Test("A copy put back by a clipboard tool is cleared; other text isn't", ClipboardReposted);
		}
		else { g_nSkipped += 4; Console.WriteLine("SKIP  clipboard tests: " + (OperatingSystem.IsWindows() ? "no private clipboard" : "Windows only")); }
	}

	/// <summary>Runs the tests in a child process with a window station of its
	/// own. Each has its own clipboard, so the user's isn't touched, and no
	/// window is ever seen. Null if that isn't possible.</summary>
	private static unsafe int? RunPrivately(string[] args)
	{
		const uint GENERIC_ALL = 0x10000000;
		nint hOld = GetProcessWindowStation();
		nint hSta = CreateWindowStationW(null, 0, GENERIC_ALL, 0);
		if(hSta == 0) { Console.WriteLine("No private window station: error " + Marshal.GetLastPInvokeError()); return null; }
		SetProcessWindowStation(hSta);
		nint hDesk = CreateDesktopW("Tests", 0, 0, 0, GENERIC_ALL, 0);
		int nError = Marshal.GetLastPInvokeError();
		SetProcessWindowStation(hOld);
		if(hDesk == 0) { Console.WriteLine("No private desktop: error " + nError); return null; }

		char* pName = stackalloc char[256];
		GetUserObjectInformationW(hSta, 2, pName, 512, out _);
		string strCommand = $"\"{Environment.ProcessPath}\" \"{typeof(Program).Assembly.Location}\" --child {string.Join(" ", args.Select(a => "\"" + a + "\""))}\0";
		fixed(char* pDesktop = new string(pName) + "\\Tests\0", pCommand = strCommand.ToCharArray())
		{
			var si = new STARTUPINFO { cb = sizeof(STARTUPINFO), lpDesktop = pDesktop };
			if(!CreateProcessW(null, pCommand, 0, 0, true, 0, 0, null, &si, out PROCESS_INFORMATION pi)) return null;
			WaitForSingleObject(pi.hProcess, uint.MaxValue);
			GetExitCodeProcess(pi.hProcess, out int nExit);
			CloseHandle(pi.hProcess); CloseHandle(pi.hThread);
			return nExit;
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private unsafe struct STARTUPINFO
	{
		public int cb; public char* lpReserved, lpDesktop, lpTitle;
		public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
		public short wShowWindow, cbReserved2; public nint lpReserved2, hStdInput, hStdOutput, hStdError;
	}
	[StructLayout(LayoutKind.Sequential)]
	private struct PROCESS_INFORMATION { public nint hProcess, hThread; public int dwProcessId, dwThreadId; }

	// ---- File ----------------------------------------------------------

	/// <summary>The automatic save starts from a timer, at a low priority, so
	/// the end of a save can wait behind other work. Closing once took the
	/// file being written for the whole save, found it still saving, and
	/// tried again until the stack ran out; and a save straight after another
	/// took the file the first one wrote for a change made elsewhere.</summary>
	private static async Task SaveFinishesFirst()
	{
		DatabaseViewModel vm = OpenVm(Create("save-order"));
		for(int i = 0; i < 10; ++i)
		{
			vm.Database.RootGroup.AddEntry(NewEntry("First " + i), true);
			vm.IsModified = true;
			Task tSave = await Dispatcher.UIThread.InvokeAsync<Task>(() => vm.SaveAsync(), DispatcherPriority.Background);
			await Dispatcher.UIThread.InvokeAsync(async () =>
			{
				Check(vm.IsSaving, "not saving");
				await vm.WhenSavedAsync();
				Check(!vm.IsSaving && !vm.IsModified, "still saving once the save was waited for");
			}, DispatcherPriority.Normal);
			await tSave;

			vm.Database.RootGroup.AddEntry(NewEntry("Second " + i), true);
			vm.IsModified = true;
			tSave = await Dispatcher.UIThread.InvokeAsync<Task>(() => vm.SaveAsync(), DispatcherPriority.Background);
			vm.Database.RootGroup.AddEntry(NewEntry("Third " + i), true);
			vm.IsModified = true;
			await Dispatcher.UIThread.InvokeAsync(() => vm.SaveAsync(), DispatcherPriority.Normal); // Saw a conflict
			await tSave;
		}
		Check(!vm.IsModified && Open(vm.FilePath).RootGroup.GetEntries(true).UCount == 31, "not all saved");
		vm.Close();
	}

	private static async Task FailedSave()
	{
		DatabaseViewModel vm = OpenVm(Create("failed"));
		byte[] pbBefore = File.ReadAllBytes(vm.FilePath);
		AddEntry(vm, "New");
		vm.Database.DataCipherUuid = new PwUuid(true); // No such cipher: fails while writing
		await Throws<Exception>(vm.SaveAsync);
		Check(pbBefore.AsSpan().SequenceEqual(File.ReadAllBytes(vm.FilePath)), "file changed");
		Check(Directory.GetFiles(g_strDir, "failed*").Length == 1, "left files behind");
		Check(vm.IsModified && vm.SaveError != null, "state");
	}

	private static async Task DataSafety()
	{
		// A key file is never written over another file
		string strKey = Path.Combine(g_strDir, "safety.keyx");
		MasterKeyChange.CreateKeyFile(strKey);
		byte[] pbKey = File.ReadAllBytes(strKey);
		Check(Throws(() => MasterKeyChange.CreateKeyFile(strKey)) && pbKey.AsSpan().SequenceEqual(File.ReadAllBytes(strKey)),
			"an existing key file is never replaced");
		_ = new KeePassLib.Keys.KcpKeyFile(strKey);
		Check(Directory.GetFiles(g_strDir, "*safety.keyx*.tmp").Length == 0 && Directory.GetFiles(g_strDir, ".safety*").Length == 0,
			"no temporary key files left");

		// A change found just before the new file goes in leaves the old one
		DatabaseViewModel vm = OpenVm(Create("precommit"));
		byte[] pbBefore = File.ReadAllBytes(vm.FilePath);
		AddEntry(vm, "New");
		PwGroup pgSnap = vm.Database.RootGroup.CloneDeep();
		Check(Throws(() => vm.Database.SaveSnapshot(pgSnap, null, () => throw new DatabaseChangedException())) &&
			pbBefore.AsSpan().SequenceEqual(File.ReadAllBytes(vm.FilePath)) && Directory.GetFiles(g_strDir, "precommit*").Length == 1,
			"refused at the last moment, the old file stays and nothing is left behind");
		await vm.SaveAsync();
		Check(!vm.IsModified, "and saving normally still works");

		// Saving doesn't touch the live key settings from the save thread
		byte[] pbSalt = vm.Database.KdfParameters.GetByteArray("S")!.ToArray();
		AddEntry(vm, "Another");
		await vm.SaveAsync();
		Check(vm.Database.KdfParameters.GetByteArray("S")!.SequenceEqual(pbSalt), "a save's fresh salt goes to the file only");
		vm.Close();

		// Bytes after the last block don't make every save look like a conflict
		string strTrailing = Create("trailing");
		using(var fs = new FileStream(strTrailing, FileMode.Append)) fs.Write(new byte[16]);
		var pdTrailing = new PwDatabase();
		DatabaseFile.OpenAndHash(pdTrailing, IOConnectionInfo.FromPath(strTrailing), Key(Master));
		var vmTrailing = new DatabaseViewModel(pdTrailing, strTrailing);
		AddEntry(vmTrailing, "After");
		await vmTrailing.SaveAsync();
		Check(!vmTrailing.IsModified && !vmTrailing.IsConflict, "a file with trailing bytes saves");
		vmTrailing.Close();

		// A block claiming 1 GiB is refused before anything that size is set aside
		string strHuge = Create("hugeblock");
		byte[] pbFile = File.ReadAllBytes(strHuge);
		int iPos = 12; // After the signatures and version
		while(true)
		{
			byte bId = pbFile[iPos];
			int cbField = BitConverter.ToInt32(pbFile, iPos + 1);
			iPos += 5 + cbField;
			if(bId == 0) break;
		}
		iPos += 32 + 32 + 32; // Header hash, header HMAC, first block's HMAC
		Check(BitConverter.ToInt32(pbFile, iPos) is > 0 and <= 1024 * 1024, "found the first block's size");
		BitConverter.GetBytes(0x40000000).CopyTo(pbFile, iPos);
		File.WriteAllBytes(strHuge, pbFile);
		long cbBefore = GC.GetTotalAllocatedBytes(true);
		var pdHuge = new PwDatabase();
		Check(Throws(() => pdHuge.Open(IOConnectionInfo.FromPath(strHuge), Key(Master), null)), "opened");
		Check(GC.GetTotalAllocatedBytes(true) - cbBefore < 256L * 1024 * 1024, "set aside the claimed size");

		// A file asking for hours of key derivation is caught from its header
		var kdfp = new KeePassLib.Cryptography.KeyDerivation.AesKdf().GetDefaultParameters();
		kdfp.SetUInt64(KeePassLib.Cryptography.KeyDerivation.AesKdf.ParamRounds, 5_000_000_000);
		byte[] pbParams = KeePassLib.Cryptography.KeyDerivation.KdfParameters.SerializeExt(kdfp);
		var ms = new MemoryStream();
		var bw = new BinaryWriter(ms);
		bw.Write(0x9AA2D903u); bw.Write(0xB54BFB67u); bw.Write(0x00040001u);
		bw.Write((byte)11); bw.Write(pbParams.Length); bw.Write(pbParams);
		bw.Write((byte)0); bw.Write(4); bw.Write(new byte[] { 13, 10, 13, 10 });
		string strCostly = Path.Combine(g_strDir, "costly.kdbx");
		File.WriteAllBytes(strCostly, ms.ToArray());
		Check(KdfCost.Read(strCostly)?.AesRounds == 5_000_000_000 && KdfCost.Warning(strCostly) != null, "a costly file is warned about");
		string strNormal = Create("normal-cost");
		Check(KdfCost.Warning(strNormal) == null, "a usual file isn't");
		var pdOpen = new PwDatabase();
		pdOpen.Open(IOConnectionInfo.FromPath(strNormal), Key(Master), null);
		try { Check(KdfCost.Warning(strNormal, pdOpen) == null, "nor one like the open database"); }
		finally { pdOpen.Close(); }
		Check(KdfCost.Read(Path.Combine(g_strDir, "nothing-here.kdbx")) == null, "no file, no cost");
	}

	/// <summary>Headers that KdfCost once read differently from KeePassLib, so
	/// that a file could ask for any cost without a warning (LW-A05).</summary>
	private static Task CostCheckBypasses()
	{
		string strFile = Path.Combine(g_strDir, "cost.kdbx");
		KdfCost.Cost? Cost(uint uVersion, uint uSig2, params (byte Id, byte[] Data)[] v)
		{
			using(var bw = new BinaryWriter(File.Create(strFile)))
			{
				bw.Write(0x9AA2D903u); bw.Write(uSig2); bw.Write(uVersion);
				foreach(var (bId, pb) in v.Append(((byte)0, new byte[] { 13, 10, 13, 10 })))
				{
					bw.Write(bId);
					if(uVersion >= 0x00040000) bw.Write(pb.Length); else bw.Write((ushort)pb.Length);
					bw.Write(pb);
				}
			}
			return KdfCost.Read(strFile);
		}
		byte[] Argon(ulong uMiB, ulong uPasses, uint uLanes = 2, ulong uAes = 0)
		{
			KdfParameters p = new Argon2Kdf().GetDefaultParameters();
			p.SetUInt64(Argon2Kdf.ParamMemory, uMiB << 20);
			p.SetUInt64(Argon2Kdf.ParamIterations, uPasses);
			p.SetUInt32(Argon2Kdf.ParamParallelism, uLanes);
			if(uAes > 0) p.SetUInt64(AesKdf.ParamRounds, uAes);
			return KdfParameters.SerializeExt(p);
		}
		const uint V3 = 0x00030001, V4 = 0x00040001, Sig = 0xB54BFB67, SigPre = 0xB54BFB66;
		byte[] pbHuge = Argon(65536, 1000), pbSmall = Argon(1, 2);
		bool Warned() => KdfCost.Warning(strFile) != null;

		Check(Cost(V4, Sig, (11, pbSmall))?.Memory == 1 << 20 && !Warned(), "a small cost isn't warned about");
		Check(Cost(V4, Sig, (11, Argon(1, 2, 1 << 20)))?.Memory == 8UL << 30 && Warned(), "lanes use memory of their own");
		Check(Cost(V4, Sig, (11, Argon(65536, 1000, 2, 1)))?.Memory == 64UL << 30 && Warned(), "AES rounds don't hide Argon2");
		Check(Cost(V4, Sig, (11, pbSmall), (11, pbHuge))?.Iterations == 1000 && Warned(), "the last parameters count");
		Check(Cost(V3, Sig, (11, pbHuge))?.Iterations == 1000 && Warned(), "a version 3 file with version 4's field");
		Check(Cost(V4, Sig, (11, pbSmall), (6, BitConverter.GetBytes(5_000_000_000UL)))?.AesRounds == 5_000_000_000 && Warned(), "and the other way round");
		Check(Cost(V4, Sig, Enumerable.Repeat(((byte)1, new byte[1]), 200).Append(((byte)11, pbHuge)).ToArray())?.Iterations == 1000 && Warned(), "after many other fields");
		Check(Cost(V4, Sig, (12, new byte[2 << 20]), (11, pbHuge))?.Iterations == 1000 && Warned(), "after a very large one");
		Check(Cost(V4, SigPre, (11, pbHuge))?.Iterations == 1000 && Warned(), "the pre-release signature");
		Check(Cost(V4, Sig, (11, new byte[2 << 20])) != null && Warned(), "parameters of an absurd size");
		return Task.CompletedTask;
	}

	private static Task CommonPasswords()
	{
		uint uCommon = PasswordStrength.EstimateBits("password1"), uOther = PasswordStrength.EstimateBits("pqzxwvrk1");
		Check(uCommon < 20 && uCommon * 2 < uOther, $"password1 is rated {uCommon} bits, pqzxwvrk1 {uOther}");
		return Task.CompletedTask;
	}

	private static Task ImportBounds()
	{
		// Text that isn't UTF-8 is read in the older encoding of the computer's
		// language: Western European in English, Cyrillic in Russian
		var ciWas = System.Globalization.CultureInfo.CurrentCulture;
		try
		{
			System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-US");
			Check(CsvTransfer.Decode(Encoding.UTF8.GetBytes("pässword€"), out bool b1) == "pässword€" && !b1, "UTF-8 read as is");
			Check(CsvTransfer.Decode(new byte[] { 0xEF, 0xBB, 0xBF, 0x61 }, out bool b2) == "a" && !b2, "byte order mark dropped");
			Check(CsvTransfer.Decode(new byte[] { 0x70, 0xE4, 0x80 }, out bool b3) == "pä€" && b3, "Windows-1252 recognised");
			System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");
			Check(CsvTransfer.Decode(new byte[] { 0xCF, 0xE0, 0xF0, 0xEE, 0xEB, 0xFC }, out bool b4) == "Пароль" && b4, "Windows-1251 not used in Russian");
		}
		finally { System.Globalization.CultureInfo.CurrentCulture = ciWas; }

		// A CSV group path can't nest without end
		var pd = new PwDatabase();
		pd.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "bounds.kdbx")), Key(Master));
		string strDeep = string.Join("/", Enumerable.Range(0, 5000).Select(i => "g" + i));
		var lRows = new List<string[]> { new[] { "Title", "Password", "Group" }, new[] { "Deep", "x", strDeep } };
		PwGroup pgImport = CsvTransfer.Import(pd, lRows, "Imported").Group;
		int nDepth = 0;
		for(PwGroup? pg = pgImport.FindEntry(pgImport.GetEntries(true).First().Uuid, true)!.ParentGroup; pg != pgImport; pg = pg!.ParentGroup) ++nDepth;
		Check(nDepth == 32, "CSV paths cut at 32 levels");

		// Nor can another database's groups
		var pgRoot = new PwGroup(true, true, "Root", PwIcon.Folder);
		PwGroup pgAt = pgRoot;
		for(int i = 0; i < 100; ++i) { var pgSub = new PwGroup(true, true, "g", PwIcon.Folder); pgAt.AddGroup(pgSub, true); pgAt = pgSub; }
		Check(Throws(() => DatabaseImport.CheckDepth(pgRoot)), "a database 100 levels deep is refused");
		Check(!Throws(() => DatabaseImport.CheckDepth(pd.RootGroup)), "a usual one isn't");

		// Attachment names can't point outside the folder chosen
		Check(EntryPanel.SafeFileName(@"..\..\Startup\run.exe") == "run.exe", "folders dropped");
		Check(EntryPanel.SafeFileName("CON.txt") == "_CON.txt" && EntryPanel.SafeFileName("com1") == "_com1", "device names");
		Check(EntryPanel.SafeFileName("a:b*c?.txt") == "a_b_c_.txt" && EntryPanel.SafeFileName("..") == "Attachment" &&
			EntryPanel.SafeFileName("report.pdf. ") == "report.pdf", "bad characters and endings");

		// A damaged settings file doesn't stop the app
		string strSaved = AppSettings.FilePath;
		try
		{
			AppSettings.FilePath = Path.Combine(g_strDir, "settings-test.json");
			File.WriteAllText(AppSettings.FilePath, "{\"RecentDatabases\": null, \"BrowserReplaced\": null, \"Theme\": null, \"AutoLockMinutes\": -5}");
			AppSettings s = AppSettings.Load();
			s.AddRecent("x.kdbx");
			Check(s.BrowserReplaced != null && s.Theme == "System" && s.AutoLockMinutes == 0, "nulls in the file become defaults");
			File.WriteAllText(AppSettings.FilePath, "{ not json");
			Check(AppSettings.Load().AutoLockMinutes == 5 && File.Exists(AppSettings.FilePath + ".bad"), "a corrupt file is kept aside");
			s.Save();
			Check(AppSettings.Load().RecentDatabases.SequenceEqual(new[] { "x.kdbx" }) && !File.Exists(AppSettings.FilePath + ".tmp"), "saved whole");
		}
		finally { AppSettings.FilePath = strSaved; }
		return Task.CompletedTask;
	}

	private static Task CutOffSave()
	{
		DatabaseViewModel vm = OpenVm(Create("cut"));
		byte[] pbBefore = File.ReadAllBytes(vm.FilePath);
		var ft = new FileTransactionEx(vm.Database.IOConnectionInfo, vm.Database.UseFileTransactions);
		using(Stream s = ft.OpenWrite()) s.Write(new byte[100]);
		Check(pbBefore.AsSpan().SequenceEqual(File.ReadAllBytes(vm.FilePath)), "file changed"); // Never committed
		ft.Dispose();
		return Task.CompletedTask;
	}

	private static async Task ChangedElsewhere()
	{
		string strPath = Create("elsewhere");
		DatabaseViewModel vm = OpenVm(strPath);
		AddElsewhere(strPath, "From the phone");
		byte[] pbPhone = File.ReadAllBytes(strPath);

		// Saving merges it in without asking, and says so
		AddEntry(vm, "From here");
		await vm.SaveAsync();
		Check(!pbPhone.AsSpan().SequenceEqual(File.ReadAllBytes(strPath)), "not saved");
		Check(Titles(strPath).SetEquals(new[] { "First", "From the phone", "From here" }), "entries missing");
		Check(vm.Database.RootGroup.GetEntries(true).Any(pe => pe.Strings.ReadSafe(PwDefs.TitleField) == "From the phone"), "not shown here");
		Check(!vm.IsModified && !vm.IsConflict, "state");
		Check(vm.StatusMessage == "Included 1 change made elsewhere.", "status: " + vm.StatusMessage);
		vm.Close();
	}

	private static async Task MergeOtherKey()
	{
		string strPath = Create("otherkey");
		DatabaseViewModel vm = OpenVm(strPath);
		PwDatabase pd = Open(strPath);
		pd.MasterKey = Key("something else");
		pd.Save(null);
		byte[] pb = File.ReadAllBytes(strPath);

		AddEntry(vm, "From here");
		await Throws<DatabaseChangedException>(vm.SaveAsync);
		Check(vm.Conflict?.Problem == MergeProblem.OtherKey, "problem: " + vm.Conflict?.Problem);
		await Throws<DatabaseChangedException>(vm.MergeFromDiskAsync);
		Check(vm.IsConflict && vm.IsModified, "state");
		Check(pb.AsSpan().SequenceEqual(File.ReadAllBytes(strPath)), "file changed");

		// A damaged file isn't merged or overwritten either, unless asked
		File.WriteAllBytes(strPath, new byte[4096]);
		await Throws<DatabaseChangedException>(vm.SaveAsync);
		Check(vm.Conflict?.Problem == MergeProblem.Damaged, "damaged: " + vm.Conflict?.Problem);
		Check(File.ReadAllBytes(strPath).All(b => b == 0), "damaged file changed");
		await vm.IgnoreDiskChangesAsync();
		await vm.SaveAsync();
		Check(Titles(strPath).Contains("From here") && !vm.IsConflict, "overwritten on request");
		vm.Close();
	}

	private static async Task OverwriteElsewhere()
	{
		string strPath = Create("overwrite");
		DatabaseViewModel vm = OpenVm(strPath);
		AddElsewhere(strPath, "From the phone");
		AddEntry(vm, "From here");
		await vm.IgnoreDiskChangesAsync();
		await vm.SaveAsync();
		Check(Titles(strPath).SetEquals(new[] { "First", "From here" }), "wrong entries");
	}

	private static async Task SaveThroughLink()
	{
		string strPath = Create("target"), strLink = Path.Combine(g_strDir, "link.kdbx");
		try { File.CreateSymbolicLink(strLink, strPath); }
		catch(IOException) { throw new SkipException("needs the right to create links"); }

		var pd = new PwDatabase();
		pd.Open(DatabaseFile.GetConnection(strLink), Key(Master), null);
		var vm = new DatabaseViewModel(pd, strLink);
		AddEntry(vm, "Via link");
		await vm.SaveAsync();
		Check(new FileInfo(strLink).LinkTarget != null, "link replaced");
		Check(Titles(strPath).Contains("Via link"), "target not updated");
	}

	private static Task HugeHeader()
	{
		string strPath = Path.Combine(g_strDir, "huge.kdbx");
		using(var bw = new BinaryWriter(File.Create(strPath)))
		{
			bw.Write(0x9AA2D903u); bw.Write(0xB54BFB67u); bw.Write(0x00040001u);
			bw.Write((byte)1); bw.Write(0x7FFFFFC0); bw.Write(new byte[16]);
		}
		long n = GC.GetTotalAllocatedBytes(true);
		try { Open(strPath); Check(false, "opened"); } catch(TestException) { throw; } catch(Exception) { }
		n = GC.GetTotalAllocatedBytes(true) - n;
		Check(n < 64 << 20, $"allocated {n >> 20} MB");
		return Task.CompletedTask;
	}

	private static async Task StaysProtected()
	{
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("protected"));
		PwEntry pe = vm.SelectedEntry!.Entry;
		Check(IsEncrypted(pe), "after viewing");
		Check(vm.Entries.All(e => e.PasswordTag == null), "comparison tags kept");

		Find<Avalonia.Controls.Primitives.ToggleButton>(p, "RevealToggle").IsChecked = true;
		Check(Find<TextBox>(p, "PasswordBox").Text == Secret, "not revealed");
		Check(IsEncrypted(pe), "after revealing");

		BeginEdit(w);
		Find<TextBox>(p, "PasswordBox").Text = "Another-Made-Up-1!";
		p.Save();
		Check(IsEncrypted(pe), "after editing");
		await vm.SaveAsync();
		Check(Open(vm.FilePath).RootGroup.Entries.GetAt(0).Strings.ReadSafe(PwDefs.PasswordField) == "Another-Made-Up-1!", "not saved");
		Check(IsEncrypted(pe), "after saving");
		await CloseWindow(w);
	}

	private static async Task CustomFields()
	{
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("fields"));
		PwEntry pe = vm.SelectedEntry!.Entry;
		var l = (System.Collections.IList)Field(p, "m_lFields")!;
		object Row(int i) => l[i]!;
		void Set(int i, string strName, string strValue)
		{
			((TextBox)Field(Row(i), "NameBox")!).Text = strName;
			((TextBox)Field(Row(i), "ValueBox")!).Text = strValue;
		}
		void Hide(int i) => ((Avalonia.Controls.Primitives.ToggleButton)Field(Row(i), "HideToggle")!).IsChecked = true;
		void Add() => Call(p, "OnAddField", null, new Avalonia.Interactivity.RoutedEventArgs());
		bool Error() => Find<TextBlock>(p, "ErrorText").IsVisible;

		// Add two, one hidden
		BeginEdit(w);
		Add(); Set(0, "PIN", "4321"); Hide(0);
		Add(); Set(1, "Account", "12-345");
		Check(p.HasUnsavedEdit, "not counted as an edit");
		p.Save();
		Check(!p.IsEditing, "not saved");
		ProtectedString? psPin = pe.Strings.Get("PIN");
		Check(psPin != null && psPin.IsProtected && Field(psPin, "m_strPlainText") == null, "hidden field not encrypted");
		Check(pe.Strings.ReadSafe("Account") == "12-345" && !pe.Strings.Get("Account")!.IsProtected, "plain field");
		Check(pe.History.UCount == 1, "no history");

		// Viewing masks the hidden one until revealed
		Check(l.Count == 2, "rows");
		object rPin = l.Cast<object>().First(r => (string)Field(r, "Name")! == "PIN");
		TextBox tbPin = (TextBox)Field(rPin, "ValueBox")!;
		Check(tbPin.Text != "4321" && tbPin.PasswordChar != default, "hidden value shown");
		((Avalonia.Controls.Primitives.ToggleButton)Field(rPin, "Reveal")!).IsChecked = true;
		Check(tbPin.Text == "4321", "not revealed");

		// Bad names are refused
		BeginEdit(w);
		Add(); Set(2, "Account", "x");
		p.Save();
		Check(p.IsEditing && Error(), "duplicate accepted");
		Set(2, "Title", "x");
		p.Save();
		Check(p.IsEditing && Error(), "built-in name accepted");
		Set(2, string.Empty, "x");
		p.Save();
		Check(p.IsEditing && Error(), "nameless field accepted");
		Set(2, string.Empty, string.Empty); // Blank rows are ignored
		p.Save();
		Check(!p.IsEditing && pe.History.UCount == 1, "blank row saved a version");

		// Rename one, remove the other
		BeginEdit(w);
		int iAcc = l.Cast<object>().ToList().FindIndex(r => (string)Field(r, "Name")! == "Account");
		((TextBox)Field(Row(iAcc), "NameBox")!).Text = "Account number";
		CustomFieldsRemove(p, l, "PIN");
		p.Save();
		Check(pe.Strings.Get("PIN") == null && pe.Strings.Get("Account") == null &&
			pe.Strings.ReadSafe("Account number") == "12-345", "rename or remove");

		await vm.SaveAsync();
		PwEntry peFile = Open(vm.FilePath).RootGroup.Entries.GetAt(0);
		Check(peFile.Strings.ReadSafe("Account number") == "12-345" && peFile.Strings.Get("PIN") == null, "not in file");
		Check(peFile.History.UCount == 2 && peFile.History.GetAt(1).Strings.Get("PIN")?.IsProtected == true, "history lost the hidden field");
		Check(IsEncrypted(pe), "password");
		await CloseWindow(w);
	}

	private static async Task AutoTypeField()
	{
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("autotype"));
		PwEntry pe = vm.SelectedEntry!.Entry;
		TextBox tb = Find<TextBox>(p, "AutoTypeBox");
		TextBlock tbShown = Find<TextBlock>(p, "AutoTypeText");
		bool Error() => Find<TextBlock>(p, "ErrorText").IsVisible;
		Check(!Find<StackPanel>(p, "AutoTypeSection").IsVisible, "usual sequence shown while viewing");

		// Editing shows the box, empty, with the sequence it would use
		BeginEdit(w);
		Check(Find<StackPanel>(p, "AutoTypeSection").IsVisible && tb.IsVisible && string.IsNullOrEmpty(tb.Text), "box");
		Check(tb.PlaceholderText == AutoTypeSequence.Default, "placeholder");
		p.Save();
		Check(!p.IsEditing && pe.History.UCount == 0, "unchanged edit saved a version");

		// A sequence auto-type couldn't type is refused when saving
		BeginEdit(w);
		tb.Text = "{USERNAME}{TAB}{WIN}";
		Check(p.HasUnsavedEdit, "not counted as an edit");
		p.Save();
		Check(p.IsEditing && Error() && pe.AutoType.DefaultSequence.Length == 0, "bad sequence accepted");

		// A good one is saved and then shown
		tb.Text = "  {USERNAME}{TAB}{TAB}{PASSWORD}  ";
		p.Save();
		Check(!p.IsEditing && pe.AutoType.DefaultSequence == "{USERNAME}{TAB}{TAB}{PASSWORD}" && pe.History.UCount == 1, "not saved");
		Check(Find<StackPanel>(p, "AutoTypeSection").IsVisible && !tb.IsVisible &&
			tbShown.Text == "Types {USERNAME}{TAB}{TAB}{PASSWORD}", "not shown");
		await vm.SaveAsync();
		Check(Open(vm.FilePath).RootGroup.Entries.GetAt(0).AutoType.DefaultSequence == "{USERNAME}{TAB}{TAB}{PASSWORD}", "not in file");

		// Editing again shows it; emptying the box goes back to the group's
		pe.ParentGroup!.DefaultAutoTypeSequence = "{PASSWORD}{ENTER}";
		BeginEdit(w);
		Check(tb.Text == "{USERNAME}{TAB}{TAB}{PASSWORD}" && tb.PlaceholderText == "{PASSWORD}{ENTER}", "editing again");
		tb.Text = string.Empty;
		p.Save();
		Check(pe.AutoType.DefaultSequence.Length == 0 && AutoTypeSequence.For(pe) == "{PASSWORD}{ENTER}", "not cleared");
		Check(tbShown.Text == "Types {PASSWORD}{ENTER} (set on its group)", "group's not shown");

		// A new entry can have one from the start
		Call(Host(w)!, "OnNewEntry", null, new Avalonia.Interactivity.RoutedEventArgs());
		Check(p.IsNew && tb.IsVisible && string.IsNullOrEmpty(tb.Text), "new entry box");
		Find<TextBox>(p, "TitleBox").Text = "With sequence";
		tb.Text = "{PASSWORD}";
		p.Save();
		Check(!p.IsEditing && vm.Database.RootGroup.GetEntries(true).Any(e => e.Strings.ReadSafe(PwDefs.TitleField) == "With sequence" &&
			e.AutoType.DefaultSequence == "{PASSWORD}"), "new entry's sequence");

		// Sequences saved in the editor are accepted on this computer only, for
		// that entry and that exact sequence, and the settings file doesn't hold them
		var trust = (AutoTypeTrust)Field(w, "m_autoTypeTrust")!;
		const string Mine = "{USERNAME}{TAB}{TAB}{PASSWORD}";
		PwEntry peNew = vm.Database.RootGroup.GetEntries(true).First(e => e.Strings.ReadSafe(PwDefs.TitleField) == "With sequence");
		Check(trust.IsTrusted(pe, Mine) && trust.IsTrusted(peNew, "{PASSWORD}"), "saved sequences not accepted");
		Check(!trust.IsTrusted(pe, "{PASSWORD}{ENTER}"), "group's sequence accepted");
		Check(!trust.IsTrusted(peNew, Mine), "accepted for another entry");
		Check(!trust.IsTrusted(pe, Mine + "{ENTER}"), "a changed sequence is still accepted");
		Check(AppSettings.Load().TrustedAutoTypeSequences.Count == 2 && !File.ReadAllText(AppSettings.FilePath).Contains("USERNAME"),
			"settings file");

		// One that came with the file isn't accepted by saving other changes
		pe.AutoType.DefaultSequence = "{TITLE}{ENTER}";
		vm.SelectedEntry = vm.Entries.First(e => e.Entry == pe);
		BeginEdit(w);
		Find<TextBox>(p, "NotesBox").Text = "changed";
		p.Save();
		Check(!p.IsEditing && !trust.IsTrusted(pe, "{TITLE}{ENTER}"), "accepted by saving other fields");

		// The question offers to stop asking, unticked; only a ticked box is remembered
		var c = new AutoTypeCandidate(pe, "{TITLE}{ENTER}", AutoTypeMatchKind.Rule, "Untitled - Notepad");
		Check(!c.TypeWithoutAsking(trust), "typed without asking");
		async Task<AutoTypeCandidate?> Ask(bool bTick)
		{
			Task<AutoTypeCandidate?> t = AutoTypePickDialog.ShowAsync(w, "Untitled - Notepad", "notepad.exe", new[] { c }, trust);
			Window d = await Dialog(w);
			CheckBox cb = d.GetVisualDescendants().OfType<CheckBox>().Single();
			Check(cb.IsVisible && cb.IsChecked == false && (cb.Content as string)!.StartsWith("Don't ask"), "remember box");
			Check(d.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").StartsWith("Asking because:") &&
				t.Text!.Contains("something other") && !t.Text.Contains("guessed")), "reason");
			cb.IsChecked = bTick;
			await Task.Delay(TimeSpan.FromMilliseconds(650)); // The question's input grace
			d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Type").RaiseEvent(
				new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
			return await t;
		}
		Check(await Ask(false) == c && !trust.IsTrusted(pe, "{TITLE}{ENTER}"), "remembered unticked");
		Check(await Ask(true) == c && trust.IsTrusted(pe, "{TITLE}{ENTER}") && c.TypeWithoutAsking(trust), "not remembered");
		Check(!new AutoTypeCandidate(pe, "{TITLE}{ENTER}", AutoTypeMatchKind.Title).TypeWithoutAsking(trust), "a title match typed without asking");

		// A guess with an approved sequence still asks, and says it's because of the guess
		Task<AutoTypeCandidate?> tGuess = AutoTypePickDialog.ShowAsync(w, "*foo - Notepad", "Notepad.exe",
			new[] { new AutoTypeCandidate(pe, "{TITLE}{ENTER}", AutoTypeMatchKind.Title) }, trust);
		Window dg = await Dialog(w);
		string[] vText = dg.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToArray();
		Check(vText.Any(s => s.Contains("the Notepad.exe window titled “*foo - Notepad”")), "window not named as a title");
		Check(vText.Any(s => s.StartsWith("Asking because:") && s.Contains("guessed this entry") && !s.Contains("something other")), "reason");
		Check(vText.Any(s => s.Contains("(approved on this computer)")), "approval not shown");
		Check(!dg.GetVisualDescendants().OfType<CheckBox>().Single().IsVisible, "remember box for an approved sequence");
		dg.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Cancel").RaiseEvent(
			new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
		Check(await tGuess == null, "cancel");

		// Settings › Forget asks again (auto-type is on Windows only)
		if(!OperatingSystem.IsWindows()) { await CloseWindow(w); return; }
		var s = (AppSettings)Field(w, "m_settings")!;
		Task<bool> tSettings = SettingsDialog.ShowAsync(w, s);
		Window ds = await Dialog(w);
		Button Btn(string str) => ds.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == str);
		Check(Btn("Forget").IsEnabled, "nothing to forget");
		Btn("Forget").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
		Check(trust.IsTrusted(pe, Mine), "forgotten before OK");
		Btn("OK").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
		await tSettings;
		Check(!trust.IsTrusted(pe, Mine) && !trust.IsTrusted(pe, "{TITLE}{ENTER}") && AppSettings.Load().TrustedAutoTypeSequences.Count == 0,
			"not forgotten");
		await CloseWindow(w);
	}

	private static async Task EntryHistoryWindow()
	{
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("history"));
		PwDatabase pd = vm.Database;
		PwEntry pe = vm.SelectedEntry!.Entry;
		var click = new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent);
		Button Btn(Window d, string str) => d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == str);
		List<string> Texts(Window d) => d.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
		async Task<Window> Show() { Find<Button>(p, "HistoryButton").RaiseEvent(click); return await Dialog(w); }
		async Task Closed(Window d) { for(int i = 0; i < 100 && d.IsVisible; ++i) await Task.Delay(20); Check(!d.IsVisible, "still open"); }

		// None yet
		Window d = await Show();
		Check(Texts(d).Any(t => t.StartsWith("No earlier versions yet")) && !Btn(d, "Restore this version").IsEnabled, "no empty state");
		Btn(d, "Close").RaiseEvent(click);
		await Closed(d);

		// Three versions: with an attachment and a hidden field, then a new
		// password without them, then a note
		pe.Binaries.Set("note.txt", new ProtectedBinary(false, Encoding.UTF8.GetBytes("made-up note")));
		pe.Strings.Set("PIN", new ProtectedString(true, "1234"));
		pe.CreateBackup(pd);
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, Encoding.UTF8.GetBytes("Second-Made-Up-2!")));
		pe.Strings.Remove("PIN");
		pe.Binaries.Remove("note.txt");
		pe.CreateBackup(pd);
		pe.Strings.Set(PwDefs.NotesField, new ProtectedString(false, "third"));
		pe.Touch(true, false);
		List<PwEntry> lVersions = EntryHistory.Versions(pe);
		Check(lVersions.Count == 3 && lVersions[0] == pe && lVersions[2] == pe.History.GetAt(0), "versions in the wrong order");
		Check(EntryHistory.Changes(lVersions[0], lVersions[1]).SequenceEqual(new[] { "Notes" }) &&
			EntryHistory.Changes(lVersions[1], lVersions[2]).SequenceEqual(new[] { "Password", "Custom fields", "Attachments" }), "changes");

		p.ShowEntry(pe);
		d = await Show();
		var list = d.GetVisualDescendants().OfType<ListBox>().Single();
		Check(list.ItemCount == 3 && Texts(d).Contains("Current version") && Texts(d).Contains("Changed: Password, Custom fields, Attachments") &&
			!Texts(d).Any(t => t.StartsWith("No earlier versions")), "list");
		Check(!Btn(d, "Restore this version").IsEnabled, "the current version can be restored");
		list.SelectedIndex = 2; // The oldest
		await Task.Delay(50);
		Check(Texts(d).Any(t => t.StartsWith("note.txt")) && Texts(d).Contains("PIN") && !Texts(d).Any(t => t.Contains("1234") || t.Contains(Secret)),
			"hidden values shown before asked");
		d.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single().IsChecked = true;
		await Task.Delay(50);
		Check(Texts(d).Contains("1234") && Texts(d).Contains(Secret), "hidden values not shown on request");
		Check(IsEncrypted(pe) && IsEncrypted(pe.History.GetAt(0)), "showing a version unprotected the entry");

		Btn(d, "Restore this version").RaiseEvent(click);
		for(int i = 0; i < 100 && d.OwnedWindows.Count == 0; ++i) await Task.Delay(20);
		Check(d.OwnedWindows.Count == 1, "no question before restoring");
		Btn(d.OwnedWindows[0], "Restore").RaiseEvent(click);
		await Closed(d);
		await Task.Delay(50);
		// Before anything reads them as text, which KeePassLib then keeps
		Check(IsEncrypted(pe) && pe.Strings.Get("PIN")!.IsProtected, "restored values unprotected");
		Check(pe.Strings.ReadSafe(PwDefs.PasswordField) == Secret && pe.Strings.ReadSafe("PIN") == "1234" && pe.Binaries.Get("note.txt") != null &&
			pe.Strings.ReadSafe(PwDefs.NotesField).Length == 0, "not restored");
		Check(pe.History.UCount == 3 && pe.History.GetAt(2).Strings.ReadSafe(PwDefs.NotesField) == "third", "the replaced version isn't kept");
		Check(vm.IsModified && (vm.StatusMessage ?? "").StartsWith("Restored an earlier version of"), "not marked as changed");

		// Saved as restored, history and all
		await vm.SaveAsync();
		PwEntry peFile = Open(vm.FilePath).RootGroup.FindEntry(pe.Uuid, true)!;
		Check(peFile.Strings.ReadSafe("PIN") == "1234" && peFile.Binaries.Get("note.txt")!.ReadData().SequenceEqual(Encoding.UTF8.GetBytes("made-up note")) &&
			peFile.History.UCount == 3 && peFile.History.GetAt(2).Strings.ReadSafe(PwDefs.PasswordField) == "Second-Made-Up-2!", "not saved as restored");

		// And back: the version restored over is just another version
		EntryHistory.Restore(pe, pe.History.GetAt(2), pd);
		Check(pe.Strings.ReadSafe(PwDefs.NotesField) == "third" && pe.Strings.Get("PIN") == null && pe.Binaries.UCount == 0 && pe.History.UCount == 4,
			"can't switch back");
		// The database's limit on history still holds, and keeps the newest
		pd.HistoryMaxItems = 2;
		EntryHistory.Restore(pe, pe.History.GetAt(0), pd);
		Check(pe.History.UCount == 2 && pe.History.GetAt(1).Strings.ReadSafe(PwDefs.NotesField) == "third", "history limit");
		Check(Throws(() => EntryHistory.Restore(pe, pe, pd)), "restored a version that isn't in the history");
		vm.IsModified = true;
		await vm.SaveAsync();
		await CloseWindow(w);
	}

	/// <summary>The guide names these folders: check them on each system.</summary>
	private static Task SettingsLocation()
	{
		string strPath = (string)typeof(AppSettings).GetField("g_strDefaultPath", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
		string strHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		string strFolder = OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("APPDATA")! :
			OperatingSystem.IsMacOS() ? Path.Combine(strHome, "Library", "Application Support") :
			Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } strXdg ? strXdg : Path.Combine(strHome, ".config");
		Check(strPath == Path.Combine(strFolder, "Lockwren", "settings.json"), "settings at " + strPath);
		Console.WriteLine("      settings: " + strPath.Replace(strHome, "~"));
		return Task.CompletedTask;
	}

	private static async Task PlatformKeys()
	{
		bool bMacBefore = Lang.MacKeys;
		try
		{
			Lang.MacKeys = true;
			Check(Lang.T("Search all entries (Ctrl+F)") == "Search all entries (⌘F)" && Lang.Keys("Ctrl+N") == "⌘N" && Lang.T("Ctrl") == "Ctrl",
				"English on a Mac");
			Check(Lang.T("Changed: {0}", "Ctrl+X") == "Changed: Ctrl+X", "a Mac changed text put into a message");
			Lang.Load("de");
			Check(Lang.T("Search all entries (Ctrl+F)").EndsWith("(⌘F)") && !Lang.T("Search all entries (Ctrl+F)").Contains("Strg"), "German on a Mac");
			Lang.MacKeys = false;
			Check(Lang.T("Search all entries (Ctrl+F)").EndsWith("(Strg+F)") && Lang.Keys("Ctrl+N") == "Strg+N", "German elsewhere");
		}
		finally { Lang.MacKeys = bMacBefore; Lang.Load("en"); }

		// The real window, as this system shows it
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("keys"));
		var view = (DatabaseView)Host(w)!;
		Check(Find<Button>(view, "AutoTypeButton").IsVisible == OperatingSystem.IsWindows(), "Auto-type button");
		Check(Find<TextBox>(view, "SearchBox").PlaceholderText!.EndsWith(OperatingSystem.IsMacOS() ? "(⌘F)" : "(Ctrl+F)"), "search box hint");
		// ⌘Delete moves the entry to the recycle bin on a Mac, and does nothing elsewhere
		PwEntry pe = vm.SelectedEntry!.Entry;
		var list = Find<Control>(view, "EntryList");
		list.RaiseEvent(new Avalonia.Input.KeyEventArgs
		{
			RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Back, KeyModifiers = Avalonia.Input.KeyModifiers.Meta
		});
		await Task.Delay(100);
		bool bInBin = pe.ParentGroup?.Uuid.Equals(vm.Database.RecycleBinUuid) == true;
		Check(bInBin == OperatingSystem.IsMacOS(), bInBin ? "⌘Delete deleted off a Mac" : "⌘Delete didn't delete on a Mac");
		await CloseWindow(w);
	}

	private static async Task Attachments()
	{
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("files"));
		PwEntry pe = vm.SelectedEntry!.Entry;
		var l = (System.Collections.IList)Field(p, "m_lFiles")!;
		string Name(int i) => (string)Field(l[i]!, "Name")!;
		Check(!Find<StackPanel>(p, "AttachmentsSection").IsVisible, "empty section shown");

		// Two with the same name; the second gets a new one. The caller's copy is wiped
		BeginEdit(w);
		Check(Find<StackPanel>(p, "AttachmentsSection").IsVisible, "section hidden while editing");
		byte[] pbA = Encoding.UTF8.GetBytes("made-up recovery codes");
		p.AddAttachment("codes.txt", pbA);
		Check(pbA.All(b => b == 0), "caller's copy kept");
		p.AddAttachment("codes.txt", Encoding.UTF8.GetBytes("second"));
		Check(l.Count == 2 && Name(1) == "codes (2).txt", "name clash");
		Check(p.HasUnsavedEdit, "not counted as an edit");
		p.Save();
		Check(!p.IsEditing && pe.Binaries.UCount == 2, "not saved");
		Check(pe.Binaries.Get("codes.txt")!.IsProtected, "not encrypted in memory");
		Check(pe.History.UCount == 1 && pe.History.GetAt(0).Binaries.UCount == 0, "history");

		// Saving out writes the plain contents
		string strOut = Path.Combine(g_strDir, "out.txt");
		File.WriteAllText(strOut, "longer old content that must be replaced");
		var f = await w.StorageProvider.TryGetFileFromPathAsync(new Uri(strOut));
		await using(Stream s = await f!.OpenWriteAsync())
			await s.WriteAsync(pe.Binaries.Get("codes.txt")!.ReadData());
		Check(File.ReadAllText(strOut) == "made-up recovery codes", "saved copy");

		// Editing without changes adds no version; removing one does
		BeginEdit(w);
		p.Save();
		Check(pe.History.UCount == 1, "unchanged edit saved a version");
		BeginEdit(w);
		object rSecond = l.Cast<object>().Single(r => (string)Field(r, "Name")! == "codes (2).txt");
		var tbRemove = ((Grid)Field(rSecond, "Root")!).Children.OfType<Button>().Single();
		tbRemove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
		p.Save();
		Check(pe.Binaries.UCount == 1 && pe.Binaries.Get("codes (2).txt") == null && pe.History.UCount == 2, "remove");

		await vm.SaveAsync();
		PwEntry peFile = Open(vm.FilePath).RootGroup.Entries.GetAt(0);
		Check(peFile.Binaries.UCount == 1 && Encoding.UTF8.GetString(peFile.Binaries.Get("codes.txt")!.ReadData()) ==
			"made-up recovery codes", "not in file");
		Check(EntryPanel.FormatSize(1) == "1 byte" && EntryPanel.FormatSize(2048) == "2 KB" &&
			EntryPanel.FormatSize(5 * 1024 * 1024) == "5 MB", "sizes");
		await CloseWindow(w);
	}

	private static Task TotpFormats()
	{
		// RFC 6238 appendix B
		DateTime T(long l) => DateTimeOffset.FromUnixTimeSeconds(l).UtcDateTime;
		TotpSettings Rfc(string strSecret, TotpAlgorithm a) =>
			new TotpSettings { Secret = Encoding.ASCII.GetBytes(strSecret), Digits = 8, Algorithm = a };
		var s1 = Rfc("12345678901234567890", TotpAlgorithm.Sha1);
		var s256 = Rfc("12345678901234567890123456789012", TotpAlgorithm.Sha256);
		var s512 = Rfc("1234567890123456789012345678901234567890123456789012345678901234", TotpAlgorithm.Sha512);
		Check(Totp.Generate(s1, T(59)) == "94287082" && Totp.Generate(s1, T(1111111109)) == "07081804" &&
			Totp.Generate(s1, T(20000000000)) == "65353130", "SHA-1");
		Check(Totp.Generate(s256, T(59)) == "46119246" && Totp.Generate(s256, T(1234567890)) == "91819424", "SHA-256");
		Check(Totp.Generate(s512, T(59)) == "90693936" && Totp.Generate(s512, T(2000000000)) == "38618901", "SHA-512");
		Check(Totp.SecondsLeft(s1, T(59)) == 1 && Totp.SecondsLeft(s1, T(60)) == 30, "seconds left");
		Check(Totp.Format("123456") == "123 456" && Totp.Format("12345678") == "1234 5678", "format");

		// Base32 both ways, with spaces and lower case
		byte[] pb = Encoding.ASCII.GetBytes("12345678901234567890");
		string str32 = Totp.EncodeBase32(pb);
		Check(str32 == "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", "encode");
		Check(Totp.DecodeBase32("gezd gnbv gy3t qojq gezd gnbv gy3t qojq")!.SequenceEqual(pb), "decode");
		Check(Totp.DecodeBase32("not base32!") == null, "bad base32 accepted");

		// Links and keys
		TotpSettings? s = Totp.Parse($"otpauth://totp/Example:alice%40example.com?secret={str32}&issuer=Example&digits=8&period=60&algorithm=SHA256", out _);
		Check(s != null && s.Digits == 8 && s.Period == 60 && s.Algorithm == TotpAlgorithm.Sha256 && s.Secret.SequenceEqual(pb), "link");
		Check(Totp.Parse("otpauth://hotp/x?secret=" + str32 + "&counter=1", out string? strErr) == null && strErr!.Contains("HOTP"), "HOTP");
		Check(Totp.Parse("otpauth://totp/x?secret=" + str32 + "&digits=12", out _) == null, "12 digits");
		Check(Totp.Parse("hello world", out _) == null, "nonsense key");
		Check(Totp.Parse(str32.ToLowerInvariant(), out _)?.Secret.SequenceEqual(pb) == true, "plain key");
		Check(Totp.DecodeBase32(str32 + "==")!.SequenceEqual(pb) && Totp.DecodeBase32("KEY=" + str32) == null, "padding at the end only");
		TotpSettings? sKee = Totp.Parse($"key={str32}&size=8&step=60&otpHashMode=Sha256&type=Totp", out _);
		Check(sKee != null && sKee.Secret.SequenceEqual(pb) && sKee.Digits == 8 && sKee.Period == 60 && sKee.Algorithm == TotpAlgorithm.Sha256,
			"KeeOtp's format, not read as a key with \"key\" in it");
		Check(Totp.Parse($"key={str32}&type=hotp", out _) == null, "KeeOtp counter codes refused");
		TotpSettings? sSteam = Totp.Parse($"otpauth://totp/Steam:x?secret={str32}&digits=5&encoder=steam", out _);
		Check(sSteam != null && sSteam.Steam && Totp.Generate(sSteam).Length == 5, "Steam codes as KeePassXC writes them (5 digits)");

		// Every way an entry can store it gives the same code
		string strExpected = Totp.Generate(new TotpSettings { Secret = pb });
		PwEntry E(params (string, string)[] v)
		{
			var pe = new PwEntry(true, true);
			foreach(var (k, val) in v) pe.Strings.Set(k, new ProtectedString(true, val));
			return pe;
		}
		string? Code(PwEntry pe) { TotpSettings? t = Totp.FromEntry(pe); return t == null ? null : Totp.Generate(t); }
		Check(Code(E(("otp", "otpauth://totp/x?secret=" + str32))) == strExpected, "KeePassXC");
		Check(Code(E(("TimeOtp-Secret-Base32", str32))) == strExpected, "KeePass Base32");
		Check(Code(E(("TimeOtp-Secret", "12345678901234567890"))) == strExpected, "KeePass UTF-8");
		Check(Code(E(("TimeOtp-Secret-Hex", Convert.ToHexString(pb)))) == strExpected, "KeePass hex");
		Check(Code(E(("TimeOtp-Secret-Base64", Convert.ToBase64String(pb)))) == strExpected, "KeePass Base64");
		Check(Code(E(("TOTP Seed", str32), ("TOTP Settings", "30;6"))) == strExpected, "KeePassXC legacy");
		Check(Code(E(("otp", "garbage"), ("TimeOtp-Secret-Base32", str32))) == strExpected, "fallback after a bad link");
		string? strSteam = Code(E(("TOTP Seed", str32), ("TOTP Settings", "30;S")));
		Check(strSteam != null && strSteam.Length == 5 && strSteam.All(c => "23456789BCDFGHJKMNPQRTVWXY".Contains(c)), "Steam");
		Check(Code(E(("Other", "x"))) == null && Code(E(("otp", "garbage"))) == null, "no code");

		// Writing gives fields both families read
		PwEntry peW = E(("TOTP Seed", "AAAA"));
		Totp.WriteToEntry(peW, new TotpSettings { Secret = pb, Digits = 8, Algorithm = TotpAlgorithm.Sha512 }, "Example", "alice");
		Check(peW.Strings.Get("TOTP Seed") == null, "old fields kept");
		Check(peW.Strings.Get("otp")!.IsProtected && peW.Strings.Get("TimeOtp-Secret-Base32")!.IsProtected, "not protected");
		Check(peW.Strings.ReadSafe("TimeOtp-Length") == "8" && peW.Strings.ReadSafe("TimeOtp-Algorithm") == "HMAC-SHA-512" &&
			peW.Strings.Get("TimeOtp-Period") == null, "KeePass fields");
		string strUri = peW.Strings.ReadSafe("otp");
		Check(strUri.StartsWith("otpauth://totp/Example%3Aalice?secret=" + str32) && strUri.Contains("algorithm=SHA512") &&
			strUri.Contains("issuer=Example"), "link written: " + strUri);
		peW.Strings.Remove("otp");
		string strFromKeePass = Code(peW)!;
		peW.Strings.Set("otp", new ProtectedString(true, strUri));
		foreach(string k in peW.Strings.GetKeys().Where(k => k.StartsWith("TimeOtp-")).ToList()) peW.Strings.Remove(k);
		Check(Code(peW) == strFromKeePass && strFromKeePass.Length == 8, "the two disagree");
		return Task.CompletedTask;
	}

	private static async Task TotpPanel()
	{
		string strPath = Create("totp");
		const string strKey = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
		{
			PwDatabase pd = Open(strPath);
			PwEntry pe0 = pd.RootGroup.Entries.GetAt(0);
			pe0.Strings.Set("TimeOtp-Secret-Base32", new ProtectedString(true, strKey));
			pe0.Strings.Set("Note", new ProtectedString(false, "kept"));
			pd.Save(null);
			pd.Close();
		}
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(strPath);
		PwEntry pe = vm.SelectedEntry!.Entry;
		var lFields = (System.Collections.IList)Field(p, "m_lFields")!;
		string strNow() => Totp.Generate(Totp.Parse(strKey, out _)!);

		Check(Find<StackPanel>(p, "OtpSection").IsVisible, "code not shown");
		Check(Find<TextBlock>(p, "OtpCodeText").Text == "••• •••", "code shown before it's asked for");
		var tOtpEye = Find<Avalonia.Controls.Primitives.ToggleButton>(p, "OtpRevealToggle");
		Check(tOtpEye.IsVisible, "no eye to show the code");
		tOtpEye.IsChecked = true;
		Call(p, "OnOtpReveal", null, null);
		// The code may have moved on to the next 30 seconds since it was shown
		string strShown = Find<TextBlock>(p, "OtpCodeText").Text!.Replace(" ", string.Empty);
		string strBefore = Totp.Generate(Totp.Parse(strKey, out _)!, DateTime.UtcNow.AddSeconds(-5));
		Check(strShown == strNow() || strShown == strBefore, "wrong code");
		Check(p.CurrentOtpCode() == strNow(), "copy");
		tOtpEye.IsChecked = false;
		Call(p, "OnOtpReveal", null, null);
		Check(Find<TextBlock>(p, "OtpCodeText").Text == "••• •••", "code still shown after hiding");
		tOtpEye.IsChecked = true;
		Call(p, "OnOtpReveal", null, null);
		Check(lFields.Count == 1, "storage fields listed as custom fields");

		// An unrelated edit keeps the code; "otp" can't be a custom field
		BeginEdit(w);
		Check(!Find<Button>(p, "SetUpOtpButton").IsVisible && Find<Button>(p, "OtpRemoveButton").IsVisible, "edit buttons");
		Call(p, "OnAddField", null, new Avalonia.Interactivity.RoutedEventArgs());
		((TextBox)Field(lFields[1]!, "NameBox")!).Text = "otp";
		((TextBox)Field(lFields[1]!, "ValueBox")!).Text = "x";
		p.Save();
		Check(p.IsEditing && Find<TextBlock>(p, "ErrorText").IsVisible, "\"otp\" accepted as a custom field");
		((TextBox)Field(lFields[1]!, "NameBox")!).Text = "PIN";
		p.Save();
		Check(!p.IsEditing && pe.Strings.ReadSafe("TimeOtp-Secret-Base32") == strKey && pe.Strings.ReadSafe("Note") == "kept", "code lost");

		// Remove, then cancel: nothing changes
		BeginEdit(w);
		p.SetPendingOtp(null);
		Check(!Find<StackPanel>(p, "OtpSection").IsVisible && Find<Button>(p, "SetUpOtpButton").IsVisible && p.HasUnsavedEdit, "pending remove");
		p.Cancel();
		Check(Totp.HasTotp(pe) && Find<StackPanel>(p, "OtpSection").IsVisible, "cancel removed it");

		// Remove and save
		BeginEdit(w);
		p.SetPendingOtp(null);
		p.Save();
		Check(!Totp.HasTotp(pe) && !Find<StackPanel>(p, "OtpSection").IsVisible && pe.Strings.ReadSafe("Note") == "kept", "remove");

		// Set up a new one
		BeginEdit(w);
		p.SetPendingOtp(Totp.Parse("otpauth://totp/x?secret=" + strKey + "&digits=8", out _));
		Check(Find<TextBlock>(p, "OtpCodeText").Text!.Replace(" ", string.Empty).Length == 8, "preview while editing");
		p.Save();
		Check(pe.Strings.Get("otp") != null && pe.Strings.ReadSafe("TimeOtp-Length") == "8", "set up");
		await vm.SaveAsync();
		Check(Totp.FromEntry(Open(vm.FilePath).RootGroup.Entries.GetAt(0))?.Digits == 8, "not in file");
		Check(IsEncrypted(pe), "password");
		await CloseWindow(w);
	}

	private static Task MasterKeyChecks()
	{
		CompositeKey kOld = Key(Master);
		string? Build(string strCur, string strNew, string strConfirm, string? strKeyFile, out CompositeKey? k) =>
			MasterKeyChange.Build(kOld, strCur, strNew, strConfirm, strKeyFile, out k);

		Check(Build("", "New-Made-Up-Pass-1", "New-Made-Up-Pass-1", null, out var k) != null && k == null, "no current password");
		Check(Build("wrong", "New-Made-Up-Pass-1", "New-Made-Up-Pass-1", null, out k)!.Contains("wrong"), "wrong current password");
		Check(Build(Master, "", "", null, out k) != null, "empty key");
		Check(Build(Master, "New-Made-Up-Pass-1", "typo", null, out k)!.Contains("match"), "mismatch");
		Check(Build(Master, Master, Master, null, out k)!.Contains("have now"), "same key");
		Check(Build(Master, "New-Made-Up-Pass-1", "New-Made-Up-Pass-1", null, out k) == null && k != null &&
			k.EqualsValue(Key("New-Made-Up-Pass-1")), "password");

		string strKeyFile = Path.Combine(g_strDir, "checks.keyx");
		MasterKeyChange.CreateKeyFile(strKeyFile);
		Check(Build(Master, "", "", strKeyFile, out k) == null && k!.UserKeys.Count() == 1 &&
			MasterKeyChange.KeyFilePath(k) == strKeyFile && !MasterKeyChange.HasPassword(k), "key file only");
		Check(Build(Master, Master, Master, strKeyFile, out k) == null && k!.UserKeys.Count() == 2, "password and key file");
		Check(Build(Master, "x", "x", Path.Combine(g_strDir, "missing.keyx"), out k)!.Contains("key file"), "missing key file");

		// A key with only a key file has no password to check
		CompositeKey kFileOnly = new CompositeKey();
		kFileOnly.AddUserKey(new KcpKeyFile(strKeyFile));
		Check(MasterKeyChange.Build(kFileOnly, "", "New-Made-Up-Pass-1", "New-Made-Up-Pass-1", null, out k) == null, "key-file-only current key");
		return Task.CompletedTask;
	}

	private static async Task MasterKeyApply()
	{
		const string strNew = "New-Made-Up-Pass-1";
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("rekey"));
		vm.SelectedEntry!.Entry.Strings.Set(PwDefs.NotesField, new ProtectedString(false, "pending change"));
		vm.IsModified = true; // A change not yet saved goes out with the new key

		DateTime dtBefore = vm.Database.MasterKeyChanged;
		string? strError = await (Task<string?>)Call(w, "ApplyMasterKeyAsync", vm, Key(strNew))!;
		Check(strError == null && !vm.IsModified, "not saved: " + strError);
		Check(vm.Database.MasterKeyChanged > dtBefore, "change time");
		await Throws<InvalidCompositeKeyException>(() => { Open(vm.FilePath); return Task.CompletedTask; });
		var pd = new PwDatabase();
		pd.Open(IOConnectionInfo.FromPath(vm.FilePath), Key(strNew), null);
		Check(pd.RootGroup.Entries.GetAt(0).Strings.ReadSafe(PwDefs.NotesField) == "pending change", "change lost");
		pd.Close();

		// Locking now wants the new password
		BeginEdit(w);
		Find<TextBox>(p, "NotesBox").Text = "half-typed";
		await LockUnattended(w);
		var v = (UnlockView)Host(w)!;
		Unlock(v, Master);
		Check(Host(w) == v, "old password accepted");
		Unlock(v, strNew);
		Check(Host(w) is DatabaseView, "new password refused");
		p.Cancel();
		await CloseWindow(w);
	}

	private static async Task MasterKeyFailedSave()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("rekey-fail"));
		// Something else saves the file meanwhile with another key, so it
		// can't be merged and the next save is refused
		PwDatabase pdOther = Open(vm.FilePath);
		pdOther.RootGroup.AddEntry(NewEntry("From elsewhere"), true);
		pdOther.MasterKey = Key("Someone-Else-Made-Up-1");
		pdOther.Save(null);
		pdOther.Close();
		byte[] pbElsewhere = File.ReadAllBytes(vm.FilePath);

		CompositeKey kOld = vm.Database.MasterKey;
		string? strError = await (Task<string?>)Call(w, "ApplyMasterKeyAsync", vm, Key("New-Made-Up-Pass-1"))!;
		Check(strError != null && strError.Contains("changed somewhere else"), "no error: " + strError);
		Check(ReferenceEquals(vm.Database.MasterKey, kOld), "old key not put back");
		Check(pbElsewhere.AsSpan().SequenceEqual(File.ReadAllBytes(vm.FilePath)), "file overwritten");
		await vm.IgnoreDiskChangesAsync(); // Lets the window close without asking
		vm.IsModified = false;
		await CloseWindow(w);
	}

	private static Task CsvParsing()
	{
		var l = CsvTransfer.Parse("﻿a,b,c\r\n\"x, y\",\"say \"\"hi\"\"\",\"two\r\nlines\"\r\n,,\r\n\r\nlast,,\"\"");
		Check(l.Count == 4, "rows: " + l.Count);
		Check(l[0].SequenceEqual(new[] { "a", "b", "c" }), "header (BOM)");
		Check(l[1][0] == "x, y" && l[1][1] == "say \"hi\"" && l[1][2] == "two\nlines", "quoted");
		Check(l[2].Length == 3 && l[2].All(s => s.Length == 0), "empty fields");
		Check(l[3].SequenceEqual(new[] { "last", "", "" }), "last row without line break");
		Check(CsvTransfer.Parse("a;b\n1;2")[1].SequenceEqual(new[] { "1", "2" }), "semicolons");
		Check(CsvTransfer.Parse("a\tb\n1\t2")[1].SequenceEqual(new[] { "1", "2" }), "tabs");
		Check(CsvTransfer.Check(CsvTransfer.Parse("name,url\nx,y")) != null, "no password column accepted");
		Check(CsvTransfer.Check(CsvTransfer.Parse("name,password\n")) != null, "no entries accepted");
		return Task.CompletedTask;
	}

	private static Task CsvImportFormats()
	{
		const string strKey = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
		var pd = new PwDatabase();
		pd.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "csv.kdbx")), Key(Master));

		PwEntry One(string strCsv, string strFormat, out PwGroup pg)
		{
			var rows = CsvTransfer.Parse(strCsv);
			Check(CsvTransfer.Check(rows) == null, strFormat + " refused");
			Check(CsvTransfer.DescribeFormat(rows[0]) == strFormat, $"{strFormat} seen as {CsvTransfer.DescribeFormat(rows[0])}");
			CsvImportResult r = CsvTransfer.Import(pd, rows, "Imported " + strFormat);
			Check(r.Entries == rows.Count - 1, strFormat + " count");
			pg = r.Group;
			return pg.GetEntries(true).First();
		}
		string S(PwEntry pe, string k) => pe.Strings.ReadSafe(k);

		PwEntry pe = One("name,url,username,password,note\nExample,https://example.com/login,alice,\" spaced pw \",hello", "Chrome or Edge", out _);
		Check(S(pe, PwDefs.TitleField) == "Example" && S(pe, PwDefs.UserNameField) == "alice" && S(pe, PwDefs.PasswordField) == " spaced pw " &&
			S(pe, PwDefs.UrlField) == "https://example.com/login" && S(pe, PwDefs.NotesField) == "hello", "Chrome fields");
		Check(pe.Strings.Get(PwDefs.PasswordField)!.IsProtected, "password not protected");

		pe = One("\"url\",\"username\",\"password\",\"httpRealm\",\"formActionOrigin\",\"guid\",\"timeCreated\",\"timeLastUsed\",\"timePasswordChanged\"\n" +
			"\"https://www.example.org\",\"bob\",\"pw2\",,\"https://www.example.org\",\"{abc}\",\"1700000000000\",\"1700000000000\",\"1700000000000\"", "Firefox", out _);
		Check(S(pe, PwDefs.TitleField) == "example.org" && S(pe, PwDefs.UserNameField) == "bob", "Firefox title from the address");
		Check(pe.Strings.Count(kv => !PwDefs.IsStandardField(kv.Key)) == 0, "Firefox bookkeeping kept");

		pe = One("folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp\n" +
			$"Work/Servers,1,login,Server,n,\"PIN: 1234\",0,https://srv.example,root,pw3,otpauth://totp/x?secret={strKey}", "Bitwarden", out PwGroup pgBw);
		Check(pe.ParentGroup!.Name == "Servers" && pe.ParentGroup.ParentGroup!.Name == "Work" && pe.ParentGroup.ParentGroup.ParentGroup == pgBw, "Bitwarden folders");
		Check(Totp.FromEntry(pe) != null && S(pe, "fields") == "PIN: 1234", "Bitwarden one-time code and fields");

		pe = One("\"Group\",\"Title\",\"Username\",\"Password\",\"URL\",\"Notes\",\"TOTP\",\"Icon\",\"Last Modified\",\"Created\"\n" +
			$"\"Root/Email\",\"Mail\",\"carol\",\"pw4\",\"\",\"\",\"{strKey}\",\"0\",\"2024-01-01T00:00:00Z\",\"2024-01-01T00:00:00Z\"", "KeePassXC", out PwGroup pgXc);
		Check(pe.ParentGroup!.Name == "Email" && pe.ParentGroup.ParentGroup == pgXc, "Root not dropped");
		Check(Totp.FromEntry(pe) != null, "plain key as one-time code");

		pe = One("url,username,password,totp,extra,name,grouping,fav\nhttps://x.example,dave,pw5,not-a-key!,secret note,X,Personal,0", "LastPass", out _);
		Check(S(pe, PwDefs.NotesField) == "secret note" && pe.ParentGroup!.Name == "Personal", "LastPass");
		Check(Totp.FromEntry(pe) == null && pe.Strings.Get("One-time code (imported)")!.IsProtected, "unreadable code kept, protected");

		pe = One("Title,Url,Username,Password,OTPAuth,Favorite,Archived,Tags,Notes\nBank,https://bank.example,erin,pw6,,false,false,\"money, important\",", "1Password", out _);
		Check(pe.Tags.OrderBy(s => s).SequenceEqual(new[] { "important", "money" }), "1Password tags: " + string.Join("|", pe.Tags));
		pd.Close();
		return Task.CompletedTask;
	}

	private static async Task CsvRoundTrip()
	{
		const string strKey = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
		PwDatabase pd = Open(Create("export"));
		pd.RecycleBinEnabled = true;
		PwGroup pgWork = new PwGroup(true, true, "Work", PwIcon.Folder);
		pd.RootGroup.AddGroup(pgWork, true);
		PwEntry pe = NewEntry("Tricky, \"quoted\"");
		pe.Strings.Set(PwDefs.NotesField, new ProtectedString(false, "line one\nline two, with comma"));
		pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(false, "frank"));
		pe.Tags = new List<string> { "a", "b" };
		Totp.WriteToEntry(pe, Totp.Parse(strKey, out _)!, "Tricky", "frank");
		pgWork.AddEntry(pe, true);
		var pgBin = new PwGroup(true, true, "Recycle Bin", PwIcon.TrashBin);
		pd.RootGroup.AddGroup(pgBin, true);
		pd.RecycleBinUuid = pgBin.Uuid;
		pgBin.AddEntry(NewEntry("Deleted"), true);

		var sw = new StringWriter();
		Check(CsvTransfer.Export(pd, sw) == 2, "count (recycle bin included?)");
		string strCsv = sw.ToString();
		Check(!strCsv.Contains("Deleted"), "recycle bin exported");

		var pdIn = new PwDatabase();
		pdIn.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "in.kdbx")), Key(Master));
		CsvImportResult r = CsvTransfer.Import(pdIn, CsvTransfer.Parse(strCsv), "In");
		PwEntry peIn = r.Group.GetEntries(true).Single(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Tricky, \"quoted\"");
		Check(peIn.ParentGroup!.Name == "Work" && peIn.Strings.ReadSafe(PwDefs.NotesField) == "line one\nline two, with comma" &&
			peIn.Strings.ReadSafe(PwDefs.PasswordField) == Secret && peIn.Strings.ReadSafe(PwDefs.UserNameField) == "frank" &&
			peIn.Tags.SequenceEqual(new[] { "a", "b" }), "fields changed on the way");
		Check(Totp.Generate(Totp.FromEntry(peIn)!) == Totp.Generate(Totp.FromEntry(pe)!), "one-time code");
		Check(r.Format == "KeePassXC", "own export not recognised: " + r.Format);
		pd.Close(); pdIn.Close();
		await Task.CompletedTask;
	}

	private static async Task ImportDatabase()
	{
		// A separate database: copied into a group with new IDs, its settings left behind
		PwDatabase pdOther = Open(Create("other"));
		pdOther.Name = "Other name";
		var pgBin = new PwGroup(true, true, "Recycle Bin", PwIcon.TrashBin);
		pdOther.RootGroup.AddGroup(pgBin, true);
		pdOther.RecycleBinUuid = pgBin.Uuid;
		pgBin.AddEntry(NewEntry("Binned"), true);
		var pgSub = new PwGroup(true, true, "Sub", PwIcon.Folder);
		pdOther.RootGroup.AddGroup(pgSub, true);
		pgSub.AddEntry(NewEntry("Nested"), true);

		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("target"));
		PwDatabase pd = vm.Database;
		string strName = pd.Name;
		Check(!DatabaseImport.IsSameDatabase(pd, pdOther), "seen as the same database");
		(PwGroup pg, int n) = DatabaseImport.AddCopyOf(pd, pdOther, "Imported");
		Check(n == 2 && pg.ParentGroup == pd.RootGroup && pg.Name == "Imported", "copied: " + n);
		Check(pg.FindGroup(pgBin.Uuid, true) == null && !pg.GetEntries(true).Any(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Binned"), "recycle bin copied");
		Check(pg.GetEntries(true).All(e => pdOther.RootGroup.FindEntry(e.Uuid, true) == null), "IDs reused");
		Check(pd.Name == strName && pd.RootGroup.FindGroup(pgSub.Uuid, true) == null, "settings or IDs taken over");
		Call(w, "AfterImport", vm, pg);
		Check(vm.IsModified && vm.SelectedNav?.Group == pg && vm.Entries.Count == 1, "not shown: " + vm.Entries.Count); // Its own entries; Sub has the other
		await vm.SaveAsync();
		Check(Titles(vm.FilePath).Contains("Nested"), "not saved");

		// A copy of this database: synchronised
		PwDatabase pdCopy = Open(vm.FilePath);
		Check(DatabaseImport.IsSameDatabase(pd, pdCopy), "copy not recognised");
		pdCopy.Close();
		pdOther.Close();
		await CloseWindow(w);
	}

	private static Task AutoTypeSequences()
	{
		List<AtAction> P(string s)
		{
			List<AtAction>? l = AutoTypeSequence.Parse(s, out string? strError);
			Check(l != null, $"{s} refused: {strError}");
			return l!;
		}
		void Refused(string s) => Check(AutoTypeSequence.Parse(s, out string? e) == null && e != null, s + " accepted");
		Refused("{S:KPEX_PASSKEY_PRIVATE_KEY_PEM}");
		Refused("{S: KPEX_PASSKEY_USER_HANDLE}");

		var l = P(AutoTypeSequence.Default);
		Check(l.Count == 4 && l[0] == new AtAction(AtKind.Field, PwDefs.UserNameField) && l[1] == new AtAction(AtKind.Key, Key: AtKey.Tab) &&
			l[2] == new AtAction(AtKind.Field, PwDefs.PasswordField) && l[3] == new AtAction(AtKind.Key, Key: AtKey.Enter), "default");

		l = P("ab{+}c{TAB 3}~{s:PIN}{totp}{DELAY 200}{DELAY=50}{}}{{}");
		Check(l[0] == new AtAction(AtKind.Text, "ab+c") && l.Skip(1).Take(3).All(a => a.Key == AtKey.Tab) && l[4].Key == AtKey.Enter &&
			l[5] == new AtAction(AtKind.Field, "PIN") && l[6] == new AtAction(AtKind.Field, "{TOTP}") &&
			l[7] == new AtAction(AtKind.Delay, Value: 200) && l[8] == new AtAction(AtKind.SetDelay, Value: 50) &&
			l[9] == new AtAction(AtKind.Text, "}{") && l.Count == 10, "keys, fields and literals");

		l = P("^a{DEL}+{TAB}%{F4}");
		Check(l[0] == new AtAction(AtKind.Char, "a", Mods: AtMods.Ctrl) && l[1].Key == AtKey.Delete &&
			l[2] == new AtAction(AtKind.Key, Key: AtKey.Tab, Mods: AtMods.Shift) && l[3] == new AtAction(AtKind.Key, Key: AtKey.F4, Mods: AtMods.Alt), "modifiers");
		Check(P("{CLEARFIELD}").Count == 3, "clear field");

		foreach(string s in new[] { "{USERNAME", "a}b", "{WIN}", "{APPACTIVATE x}", "{TAB 0}", "{TAB 500}", "{DELAY}", "^(ab)", "x^", "^{PASSWORD}", "{VKEY 13}" })
			Refused(s);

		// Where the sequence comes from, and switching it off
		var pg = new PwGroup(true, true, "G", PwIcon.Folder);
		PwEntry pe = NewEntry("Site");
		pg.AddEntry(pe, true);
		Check(AutoTypeSequence.For(pe) == AutoTypeSequence.Default && AutoTypeSequence.IsEnabled(pe), "default not used");
		pg.DefaultAutoTypeSequence = "{PASSWORD}{ENTER}";
		Check(AutoTypeSequence.For(pe) == "{PASSWORD}{ENTER}", "group's not used");
		pe.AutoType.DefaultSequence = "{USERNAME}";
		Check(AutoTypeSequence.For(pe) == "{USERNAME}", "entry's not used");
		pg.EnableAutoType = false;
		Check(!AutoTypeSequence.IsEnabled(pe), "group's switch ignored");
		pg.EnableAutoType = null;
		pe.AutoType.Enabled = false;
		Check(!AutoTypeSequence.IsEnabled(pe), "entry's switch ignored");

		Check(DatabaseView.ShortTitle("Untitled - Notepad") == "Notepad" && DatabaseView.ShortTitle("Inbox – Mail — Mozilla Firefox ") == "Mozilla Firefox" &&
			DatabaseView.ShortTitle("Claude") == "Claude" && DatabaseView.ShortTitle("a - ") == "a -", "short window titles");

		char[] v = AutoTypeSequence.ReadField(pe, PwDefs.PasswordField);
		Check(new string(v) == Secret, "password");
		Check(AutoTypeSequence.ReadField(pe, "Missing").Length == 0 && AutoTypeSequence.ReadField(pe, "{TOTP}").Length == 0, "missing fields");
		Totp.WriteToEntry(pe, Totp.Parse("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", out _)!, "Site", "x");
		Check(AutoTypeSequence.ReadField(pe, "{TOTP}").Length == 6, "one-time code");
		return Task.CompletedTask;
	}

	private static Task NaClVectors()
	{
		static byte[] H(string s) => Convert.FromHexString(s.Replace(" ", ""));

		// Poly1305: RFC 8439 section 2.5.2
		var tag = new byte[16];
		NaClBox.Poly1305(H("85d6be7857556d337f4452fe42d506a80103808afb0db2fd4abff6af4149f51b"),
			System.Text.Encoding.ASCII.GetBytes("Cryptographic Forum Research Group"), tag);
		Check(tag.SequenceEqual(H("a8061dc1305136c6c22b8baf0c0127a9")), "Poly1305 RFC 8439 vector");

		// X25519 (RFC 7748 section 6.1) and NaCl's box test ("Cryptography in NaCl")
		using var alice = System.Security.Cryptography.X25519DiffieHellman.ImportPrivateKey(H("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a"));
		using var bob = System.Security.Cryptography.X25519DiffieHellman.ImportPrivateKey(H("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb"));
		Check(alice.ExportPublicKey().SequenceEqual(H("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a")), "Alice's public key");
		byte[] k = NaClBox.SharedKey(alice, bob.ExportPublicKey());
		Check(k.SequenceEqual(H("1b27556473e985d462cd51197a9a46c76009549eac6474f206c4ee0844f68389")), "crypto_box_beforenm");
		Check(NaClBox.SharedKey(bob, alice.ExportPublicKey()).SequenceEqual(k), "both sides get the same key");

		byte[] nonce = H("69696ee955b62b73cd62bda875fc73d68219e0036b7a0b37");
		byte[] m = H("be075fc53c81f2d5cf141316ebeb0c7b5228c52a4c62cbd44b66849b64244ffc e5ecbaaf33bd751a1ac728d45e6c61296cdc3c01233561f41db66cce314adb31 0e3be8250c46f06dceea3a7fa1348057e2f6556ad6b1318a024a838f21af1fde 048977eb48f59ffd4924ca1c60902e52f0a089bc76897040e082f93776384864 5e0705");
		Check(m.Length == 131, "message length");
		byte[] c = NaClBox.Seal(m, nonce, k);
		Check(c.AsSpan(0, 16).SequenceEqual(H("f3ffc7703f9400e52a7dfb4b3d3305d9")), "box tag");
		Check(c.AsSpan(16, 16).SequenceEqual(H("8e993b9f48681273c29650ba32fc76ce")), "box ciphertext start");
		Check(c.AsSpan(c.Length - 16).SequenceEqual(H("3d14a6599b1f654cb45a74e355a5")) == false &&
			c.AsSpan(c.Length - 14).SequenceEqual(H("3d14a6599b1f654cb45a74e355a5")), "box ciphertext end");
		Check(NaClBox.Open(c, nonce, k)?.SequenceEqual(m) == true, "box opens");
		c[40] ^= 1;
		Check(NaClBox.Open(c, nonce, k) == null, "a changed box is refused");

		// Short and empty messages, and a block boundary
		foreach(int n in new[] { 0, 1, 31, 32, 33, 64, 200 })
		{
			byte[] p = System.Security.Cryptography.RandomNumberGenerator.GetBytes(n);
			Check(NaClBox.Open(NaClBox.Seal(p, nonce, k), nonce, k)?.SequenceEqual(p) == true, $"round trip of {n} bytes");
		}

		Check(NaClBox.Increment(H("ff01")).SequenceEqual(H("0002")), "nonce increments from the low byte");
		return Task.CompletedTask;
	}

	private static Task AutoTypeMatching()
	{
		var pd = new PwDatabase();
		pd.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "match.kdbx")), Key(Master));
		PwEntry Add(string strTitle, string strUrl = "")
		{
			PwEntry pe = NewEntry(strTitle);
			pe.Strings.Set(PwDefs.UrlField, new ProtectedString(false, strUrl));
			pd.RootGroup.AddEntry(pe, true);
			return pe;
		}
		string[] Found(string strWindow) => AutoTypeMatch.Find(pd, strWindow).Select(c => c.Entry.Strings.ReadSafe(PwDefs.TitleField)).OrderBy(s => s).ToArray();

		Add("GitHub");
		Add("Bank", "https://www.mybank.example/login");
		PwEntry peRule = Add("Notepad entry");
		peRule.AutoType.Add(new KeePassLib.Collections.AutoTypeAssociation("Untitled - Notepad", "{PASSWORD}{ENTER}"));
		PwEntry peWild = Add("Wild");
		peWild.AutoType.Add(new KeePassLib.Collections.AutoTypeAssociation("*Sign in*", ""));
		PwEntry peRegex = Add("Regex");
		peRegex.AutoType.Add(new KeePassLib.Collections.AutoTypeAssociation("//^Remote Desktop \\d+$//", ""));
		PwEntry peBad = Add("Bad regex");
		peBad.AutoType.Add(new KeePassLib.Collections.AutoTypeAssociation("//([//", ""));
		Add("Expired").Expires = true;
		pd.RootGroup.GetEntries(false).First(e => e.Strings.ReadSafe(PwDefs.TitleField) == "Expired").ExpiryTime = DateTime.UtcNow.AddDays(-1);
		PwEntry peOff = Add("GitHub (switched off)");
		peOff.AutoType.Enabled = false;

		Check(Found("Sign in to GitHub · GitHub - Mozilla Firefox").SequenceEqual(new[] { "GitHub", "Wild" }), "title and wildcard: " + string.Join(",", Found("Sign in to GitHub · GitHub - Mozilla Firefox")));
		Check(Found("mybank.example - Log in").SequenceEqual(new[] { "Bank" }), "website host");
		Check(Found("untitled - notepad").SequenceEqual(new[] { "Notepad entry" }), "window rule");
		Check(AutoTypeMatch.Find(pd, "Untitled - Notepad")[0].Sequence == "{PASSWORD}{ENTER}", "rule's own sequence");
		Check(AutoTypeMatch.Find(pd, "Remote Desktop 42 Sign in").All(c => c.Entry != peRegex) &&
			Found("Remote Desktop 42").SequenceEqual(new[] { "Regex" }), "regular expression");
		Check(AutoTypeMatch.Find(pd, "Expired session").Count == 0, "expired entry matched");
		Check(Found("Notepad").Length == 0 && Found("").Length == 0, "partial window rule matched");

		// Audit: guesses must be whole words, not the browser's own name
		Add("Google");
		Add("Pay", "https://paypal.com");
		Check(!Found("Inbox - Gmail - Google Chrome").Contains("Google"), "a browser's name made every page fit");
		Check(Found("Google - Google Chrome").Contains("Google"), "the site's own title still fits");
		Check(!Found("Bankrupt news - Mozilla Firefox").Contains("Bank"), "part of a word fitted");
		Check(!Found("paypal.com.check.example - Google Chrome").Contains("Pay") && !Found("my-paypal.com - Edge").Contains("Pay"),
			"a look-alike host fitted");
		Check(Found("Log in | paypal.com - Google Chrome").Contains("Pay") && Found("Go to paypal.com.").Contains("Pay"), "the real host");
		var swGlob = System.Diagnostics.Stopwatch.StartNew();
		Check(!AutoTypeMatch.WindowMatches("*a*a*a*a*a*a*a*a*a*a*a*a*b", string.Concat(Enumerable.Repeat("a ", 500))) &&
			!AutoTypeMatch.WindowMatches("*-*-*-*-*-*-*-*-*-*-*-*=", new string('-', 4000)), "slow rules matched");
		Check(swGlob.ElapsedMilliseconds < 200, $"window rules took {swGlob.ElapsedMilliseconds} ms");
		Check(AutoTypeMatch.WindowMatches("*sign*in*", "Please Sign in here") && AutoTypeMatch.WindowMatches("a*b*c", "aXbYc") &&
			!AutoTypeMatch.WindowMatches("a*b*c", "aXbYcd"), "wildcards");

		// Only a specific rule with the usual sequence is typed without asking
		bool Silent(string strWindow) => AutoTypeMatch.Find(pd, strWindow) is { Count: 1 } l && l[0].TypeWithoutAsking();
		PwEntry peQuiet = Add("Quiet");
		peQuiet.AutoType.Add(new KeePassLib.Collections.AutoTypeAssociation("Router admin*", ""));
		Check(Silent("Router admin page"), "a specific rule asked");
		Check(!Silent("Untitled - Notepad"), "a rule with its own sequence went unasked");
		Check(!Silent("GitHub - Mozilla Firefox"), "a title guess went unasked");
		Check(!AutoTypeMatch.IsSpecificRule("*") && !AutoTypeMatch.IsSpecificRule("*ab*") && !AutoTypeMatch.IsSpecificRule("//.//") &&
			AutoTypeMatch.IsSpecificRule("*bash*"), "specific rules");

		// Sequences can't wait long or type line breaks from fields
		Check(AutoTypeSequence.Parse("{DELAY 10000}{DELAY 6000}x", out _) == null, "delays over 15 s allowed");
		Check(AutoTypeSequence.Parse("{DELAY=5000}x", out _) == null, "a 5 s pause between keys allowed");
		Check(AutoTypeSequence.Parse("{DELAY 500}{DELAY=100}x", out _) != null, "short delays refused");
		Check(AutoTypeSequence.IsSingleLineField(PwDefs.PasswordField) && !AutoTypeSequence.IsSingleLineField(PwDefs.NotesField), "single-line fields");

		// Importing leaves rules and sequences out
		var pdOther = new PwDatabase();
		pdOther.New(IOConnectionInfo.FromPath(Path.Combine(g_strDir, "other.kdbx")), Key(Master));
		PwEntry peTrap = NewEntry("Trap");
		peTrap.AutoType.Add(new KeePassLib.Collections.AutoTypeAssociation("*", "rm -rf ~{ENTER}"));
		peTrap.AutoType.DefaultSequence = "{PASSWORD}";
		pdOther.RootGroup.AddEntry(peTrap, true);
		pdOther.RootGroup.DefaultAutoTypeSequence = "^l{URL}{ENTER}";
		Check(DatabaseImport.CountAutoTypeSettings(pdOther) == 3, "rules and sequences counted: " + DatabaseImport.CountAutoTypeSettings(pdOther));
		(PwGroup pgImp, _) = DatabaseImport.AddCopyOf(pd, pdOther, "Imported");
		DatabaseImport.RemoveAutoTypeSettings(pgImp);
		PwEntry peCopy = pgImp.GetEntries(true).Single();
		Check(peCopy.AutoType.AssociationsCount == 0 && peCopy.AutoType.DefaultSequence.Length == 0 && pgImp.DefaultAutoTypeSequence.Length == 0 &&
			AutoTypeSequence.For(peCopy) == AutoTypeSequence.Default, "an imported rule survived");
		pgImp.ParentGroup!.Groups.Remove(pgImp);
		pdOther.Close();

		var pgBin = new PwGroup(true, true, "Recycle Bin", PwIcon.TrashBin);
		pd.RootGroup.AddGroup(pgBin, true);
		pd.RecycleBinEnabled = true;
		pd.RecycleBinUuid = pgBin.Uuid;
		PwEntry peGh = pd.RootGroup.GetEntries(false).First(e => e.Strings.ReadSafe(PwDefs.TitleField) == "GitHub");
		pd.RootGroup.Entries.Remove(peGh);
		pgBin.AddEntry(peGh, true);
		Check(Found("GitHub").Length == 0, "recycle bin matched");
		pd.Close();

		if(OperatingSystem.IsWindows())
		{
			Check(WinHotkey.Parse("Ctrl+Alt+A") == (0x3u, (uint)'A') && WinHotkey.Parse("ctrl + shift + f9") == (0x6u, 0x78u), "shortcuts read");
			Check(WinHotkey.Parse("Strg+Umschalt+A") == (0x6u, (uint)'A'), "German key names not read");
			foreach(string s in new[] { "A", "Shift+A", "Ctrl+Alt", "Ctrl+A+B", "Ctrl+Space", "" })
				Check(WinHotkey.Parse(s) == null, s + " accepted");
		}
		return Task.CompletedTask;
	}

	private static void CustomFieldsRemove(EntryPanel p, System.Collections.IList l, string strName)
	{
		object r = l.Cast<object>().First(o => (string)Field(o, "Name")! == strName);
		var tb = (TextBox)Field(r, "ValueBox")!;
		var sp = (StackPanel)tb.InnerRightContent!;
		sp.Children.OfType<Button>().Last().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
	}

	private static bool IsEncrypted(PwEntry pe)
	{
		ProtectedString ps = pe.Strings.GetSafe(PwDefs.PasswordField);
		return ps.IsProtected && Field(ps, "m_strPlainText") == null && Field(ps, "m_pbUtf8") != null;
	}

	// ---- Locking -------------------------------------------------------

	/// <summary>The tick count stops while macOS and Linux sleep, and the
	/// clock can be set back: either alone could leave a database open.</summary>
	private static async Task LockAfterSleep()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("asleep"));
		Task Tick() => Invoke(w, "CheckAutoLockAsync");
		void Set(string strField, object o) => w.GetType().GetField(strField, All)!.SetValue(w, o);
		int nMinutes = ((AppSettings)Field(w, "m_settings")!).AutoLockMinutes;
		await Tick();
		Check(vm.Database.IsOpen, "locked straight away");

		// Asleep for longer than the auto-lock time: the tick count didn't move
		Set("m_dtLastInput", DateTime.UtcNow.AddMinutes(-nMinutes - 1));
		await Tick();
		Check(!vm.Database.IsOpen, "not locked after waking up");
		await CloseWindow(w);

		// The clock set back an hour: the tick count still counts
		(w, vm, _) = await OpenWindow(Create("clockback"));
		Set("m_dtLastInput", DateTime.UtcNow.AddHours(1));
		await Tick();
		Check(vm.Database.IsOpen, "locked too soon");
		Set("m_lLastInput", Environment.TickCount64 - (nMinutes + 1) * 60000L);
		await Tick();
		Check(!vm.Database.IsOpen, "the clock change put off auto-lock");
		await CloseWindow(w);
	}

	private static async Task LockCleanEditor()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("clean"));
		BeginEdit(w);
		await LockUnattended(w);
		Check(Field(w, "m_vm") == null && !vm.Database.IsOpen, "still open");
		Check(Host(w) is UnlockView && vm.Entries.Count == 0, "not cleared");
		await CloseWindow(w);
	}

	private static async Task LockDirtyEditor()
	{
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("dirty"));
		BeginEdit(w);
		Find<TextBox>(p, "NotesBox").Text = "half-typed";
		Find<Avalonia.Controls.Primitives.ToggleButton>(p, "RevealToggle").IsChecked = true;
		await LockUnattended(w);
		Check(Host(w) is UnlockView && vm.Database.IsOpen, "not covered");
		Check(Find<TextBox>(p, "PasswordBox").PasswordChar != default, "password left showing");

		var v = (UnlockView)Host(w)!;
		Unlock(v, "wrong");
		Check(Host(w) == v, "wrong password accepted");
		Unlock(v, Master);
		Check(w.Title == vm.WindowTitle, "title");
		Check(Host(w) is DatabaseView && vm.IsEditing && Find<TextBox>(p, "NotesBox").Text == "half-typed", "edit lost");
		p.Save();
		Check(vm.SelectedEntry!.Notes == "half-typed", "edit not usable");
		await vm.SaveAsync();
		await CloseWindow(w);
	}

	private static async Task LockWithDialog()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("dialog"));
		Task<string?> t = Dialogs.AskAsync(w, "A question", "Nobody answers", "Yes", "No");
		await Task.Delay(200);
		await LockUnattended(w);
		Check(await t == null && !vm.Database.IsOpen, "held off");
		await CloseWindow(w);
	}

	private static async Task LockFailedSave()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("offline"));
		using(new FileStream(vm.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
		{
			AddEntry(vm, "Unsaved");
			await LockUnattended(w);
			Check(Host(w) is UnlockView && vm.Database.IsOpen && vm.IsModified, "not covered");
		}
		await Invoke(w, "FinishCoverAsync");
		Check(!vm.Database.IsOpen && Titles(vm.FilePath).Contains("Unsaved"), "not saved and closed");
		Unlock((UnlockView)Host(w)!, Master); // Now an ordinary unlock screen
		for(int i = 0; i < 100 && Host(w) is not DatabaseView; ++i) await Task.Delay(50);
		Check(Host(w) is DatabaseView, "can't unlock again");
		await CloseWindow(w);
	}

	private static async Task LockOnPower()
	{
		WindowsOnly(); // Lockwren watches for these only on Windows so far
		// The screen turning off: the only sign Modern Standby gives
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("displayoff"));
		nint h = w.TryGetPlatformHandle()!.Handle;
		unsafe
		{
			byte* p = stackalloc byte[24];
			new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47").TryWriteBytes(new Span<byte>(p, 16));
			*(uint*)(p + 16) = 4;
			*(uint*)(p + 20) = 1; // On
			SendMessage(h, 0x0218, 0x8013, (nint)p);
		}
		await Task.Delay(300);
		Check(vm.Database.IsOpen, "locked when the screen turned on");
		unsafe
		{
			byte* p = stackalloc byte[24];
			new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47").TryWriteBytes(new Span<byte>(p, 16));
			*(uint*)(p + 16) = 4;
			*(uint*)(p + 20) = 0; // Off
			SendMessage(h, 0x0218, 0x8013, (nint)p);
		}
		for(int i = 0; i < 60 && vm.Database.IsOpen; ++i) await Task.Delay(50);
		Check(!vm.Database.IsOpen, "not locked when the screen turned off");
		await CloseWindow(w);

		// Going to sleep
		(w, vm, _) = await OpenWindow(Create("suspend"));
		SendMessage(w.TryGetPlatformHandle()!.Handle, 0x0218, 0x0004, 0);
		for(int i = 0; i < 60 && vm.Database.IsOpen; ++i) await Task.Delay(50);
		Check(!vm.Database.IsOpen, "not locked on sleep");
		await CloseWindow(w);
	}

	private static async Task LockScreenWaits()
	{
		(MainWindow w, DatabaseViewModel vm, EntryPanel p) = await OpenWindow(Create("waits"));
		BeginEdit(w);
		Find<TextBox>(p, "NotesBox").Text = "kept";
		await LockUnattended(w);
		var v = (UnlockView)Host(w)!;
		bool Busy() => (bool)Field(v, "m_bBusy")!;

		Unlock(v, "wrong1");
		Unlock(v, "wrong2");
		Check(!Busy(), "a wait after only two wrong passwords");
		var sw = System.Diagnostics.Stopwatch.StartNew();
		Unlock(v, "wrong3");
		Check(Busy(), "no wait after the third wrong password");
		Unlock(v, Master);
		Check(Host(w) == v, "the right password counted during the wait");
		while(Busy() && sw.ElapsedMilliseconds < 5000) await Task.Delay(20);
		Check(sw.ElapsedMilliseconds is >= 900 and < 2000, $"third wait {sw.ElapsedMilliseconds} ms, not 1 s");
		sw.Restart();
		Unlock(v, "wrong4");
		while(Busy() && sw.ElapsedMilliseconds < 6000) await Task.Delay(20);
		Check(sw.ElapsedMilliseconds is >= 1900 and < 3000, $"fourth wait {sw.ElapsedMilliseconds} ms, not 2 s");

		// A password typed and left is cleared
		var timer = (Avalonia.Threading.DispatcherTimer)Field(v, "m_idleClear")!;
		timer.Interval = TimeSpan.FromMilliseconds(200);
		Find<TextBox>(v, "PasswordBox").Text = "half-typed";
		for(int i = 0; i < 40 && Find<TextBox>(v, "PasswordBox").Text != string.Empty; ++i) await Task.Delay(50);
		Check(string.IsNullOrEmpty(Find<TextBox>(v, "PasswordBox").Text), "a password left in the box isn't cleared");

		Unlock(v, Master);
		Check(Host(w) is DatabaseView && Find<TextBox>(p, "NotesBox").Text == "kept", "the right password, after the waits");
		p.Save();
		await vm.SaveAsync();
		await CloseWindow(w);
	}

	private static async Task SettingsWindow()
	{
		bool bWindows = OperatingSystem.IsWindows();
		(MainWindow w, _, _) = await OpenWindow(Create("settingswin"));
		uint Affinity(TopLevel t)
		{
			if(!bWindows) return 0;
			GetWindowDisplayAffinity(t.TryGetPlatformHandle()!.Handle, out uint a);
			return a;
		}
		// The tests run on a desktop of their own, where Windows can't keep
		// windows out of capture; there only the settings are checked
		uint a0 = Affinity(w);
		bool bCapture = bWindows && (a0 == 0x11 || SetWindowDisplayAffinity(w.TryGetPlatformHandle()!.Handle, 0x11));
		uint Expect(uint a) => bCapture ? a : 0;
		Check(a0 == Expect(0x11), $"window not kept out of screenshots (affinity {a0:x})");

		var tShow = (Task)Call(w, "ShowSettingsAsync")!;
		Window d = await Dialog(w);
		Check(Affinity(d) == Expect(0x11), "the Settings window itself can be captured");
		ComboBox Combo(string strName) => d.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == strName);
		Combo("AutoLockBox").SelectedIndex = 3; // 10 minutes
		Combo("TextSizeBox").SelectedIndex = Array.IndexOf(TextSize.Choices, 150);
		// The language takes effect from the next start, and says so
		int iGerman = Array.FindIndex(Lang.Languages, l => l.Code == "de") + 1;
		Combo("LanguageBox").SelectedIndex = iGerman;
		await Task.Delay(50);
		Check(d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && (t.Text ?? "").Contains("next start")),
			"no note that the language changes at the next start");
		CheckBox? Box(string strStart) => d.GetVisualDescendants().OfType<CheckBox>().SingleOrDefault(c => (c.Content as string)!.StartsWith(strStart));
		Button Btn(string s) => d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == s);
		if(bWindows)
		{
			Box("Hide Lockwren")!.IsChecked = false;
			TextBox tbHotkey = d.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "None");
			tbHotkey.Text = "Shift+Q";
			Btn("OK").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
			await Task.Delay(100);
			Check(d.IsVisible && d.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && (t.Text ?? "").Contains("isn't a shortcut")),
				"a shortcut without Ctrl or Alt was accepted");
			tbHotkey.Text = "Ctrl+Alt+K";
		}
		else
		{
			// Not offered where they don't work (a Mac can hide from screen capture)
			Check((Box("Hide Lockwren") != null) == MainWindow.CanExcludeFromCapture && Box("Lock when the computer") != null &&
				!d.GetVisualDescendants().OfType<TextBox>().Any(t => t.PlaceholderText == "None"), "Windows-only settings shown");
		}
		Btn("OK").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
		await tShow;
		var s = AppSettings.Load();
		Check(s.TextSize == 150 && TextSize.Factor == 1.5, "the text size not saved and used");
		TextSize.Apply(1);
		Check(s.AutoLockMinutes == 10 && s.Language == "de" && (!bWindows || (!s.ProtectFromCapture && s.AutoTypeHotkey == "Ctrl+Alt+K")),
			"settings not saved");
		Check(Lang.Code == "en", "the language changed before the next start");
		Check(Affinity(w) == Expect(0), "still kept out of screenshots after switching it off");

		// And back on
		tShow = (Task)Call(w, "ShowSettingsAsync")!;
		d = await Dialog(w);
		Check(Affinity(d) == Expect(0), "a new window kept out of screenshots while switched off");
		if(bWindows) Box("Hide Lockwren")!.IsChecked = true;
		Check(Combo("LanguageBox").SelectedIndex == iGerman, "the chosen language isn't shown");
		Combo("LanguageBox").SelectedIndex = 0; // Same as the system
		Check(Combo("TextSizeBox").SelectedIndex == Array.IndexOf(TextSize.Choices, 150), "the chosen text size isn't shown");
		Combo("TextSizeBox").SelectedIndex = 0;
		Btn("OK").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
		await tShow;
		TextSize.Apply(1); // Not this computer's own size, for the tests after
		Check(Affinity(w) == Expect(0x11), "not kept out of screenshots after switching it back on");
		Check(AppSettings.Load().Language == "", "following the system language not saved");
		await CloseWindow(w);
	}

	private static async Task OpenThroughLockScreen()
	{
		async Task<MainWindow> Start(string strPath)
		{
			var w = new MainWindow(new AppSettings { WarnWeakKeySettings = false }, strPath)
			{
				ShowActivated = false, ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-4000, -4000)
			};
			w.Show();
			await Task.Delay(250);
			return w;
		}
		Button Btn(Window d, string s) => d.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == s);
		async Task Press(Window d, string s)
		{
			await Task.Delay(Dialogs.InputGrace + TimeSpan.FromMilliseconds(150));
			Btn(d, s).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
			for(int i = 0; i < 40 && d.IsVisible; ++i) await Task.Delay(50);
		}

		// A file that would take hours to open: warned first, and not opened by default
		string strCostly = Path.Combine(g_strDir, "costly.kdbx");
		Check(File.Exists(strCostly), "the costly file from the data safety test is gone");
		MainWindow w = await Start(strCostly);
		var v = (UnlockView)Host(w)!;
		Unlock(v, Master);
		Window d = await Dialog(w);
		Check(d.Title == "This file could take very long to open", "no warning before a costly open: " + d.Title);
		Check(!Btn(d, "Don't open").IsDefault && !Btn(d, "Open anyway").IsDefault, "Enter answers the cost warning");
		await Press(d, "Don't open");
		await Task.Delay(200);
		Check(Host(w) == v && !(bool)Field(v, "m_bBusy")!, "opening went ahead after Don't open");
		await CloseWindow(w);

		// A safety copy left by a save that didn't finish is pointed out
		string strPath = Create("leftover");
		File.Copy(strPath, strPath + ".saving.bak");
		w = await Start(strPath);
		Unlock((UnlockView)Host(w)!, Master);
		d = await Dialog(w);
		Check(d.Title == "A save didn't finish" && d.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("leftover.kdbx.saving.bak")),
			"the leftover copy isn't pointed out: " + d.Title);
		await Press(d, "OK");
		Check(File.Exists(strPath + ".saving.bak"), "the leftover copy was deleted");
		await CloseWindow(w);
	}

	private static async Task LockWithWindows()
	{
		WindowsOnly();
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("winlock"));
		SendMessage(w.TryGetPlatformHandle()!.Handle, 0x02B1, 0x7, 0); // Session locked
		for(int i = 0; i < 60 && vm.Database.IsOpen; ++i) await Task.Delay(50);
		Check(!vm.Database.IsOpen, "still open");
		await CloseWindow(w);
	}

	private static async Task ChangeWhileLocking()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("late"));
		AddEntry(vm, "Early");
		Task<bool> t = w.LockAsync();
		Check(vm.IsSaving, "not saving");
		AddEntry(vm, "Late");
		Check(await t, "didn't lock");
		Check(Titles(vm.FilePath).IsSupersetOf(new[] { "Early", "Late" }), "change lost");
		await CloseWindow(w);
	}

	private static async Task LockTwice()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("twice"));
		AddEntry(vm, "One");
		Task<bool> a = w.LockAsync(), b = w.LockAsync();
		await Task.WhenAll(a, b);
		Check(a.Result && !b.Result && !vm.Database.IsOpen, "state");
		await CloseWindow(w);
	}

	private static async Task ConflictDialog()
	{
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(Create("ask"));
		// A change elsewhere is merged by the automatic save, without a question
		AddElsewhere(vm.FilePath, "From the phone");
		AddEntry(vm, "From here");
		for(int i = 0; i < 100 && vm.IsModified; ++i) await Task.Delay(50);
		Check(w.OwnedWindows.Count == 0, "asked");
		Check(Titles(vm.FilePath).IsSupersetOf(new[] { "From the phone", "From here" }), "not merged");
		Check(vm.StatusMessage == "Included 1 change made elsewhere.", "status: " + vm.StatusMessage);

		// One saved with another master password can't be: then it asks
		PwDatabase pd = Open(vm.FilePath);
		pd.MasterKey = Key("Someone-Else-Made-Up-1");
		pd.Save(null);
		pd.Close();
		AddEntry(vm, "Only here");
		Window d = await Dialog(w);
		Check(d.Title == "Couldn't merge the changes made elsewhere", d.Title ?? string.Empty);
		Check(vm.IsConflict && vm.IsModified, "state");
		d.Close("Overwrite");
		for(int i = 0; i < 100 && vm.IsModified; ++i) await Task.Delay(50);
		Check(Titles(vm.FilePath).IsSupersetOf(new[] { "From the phone", "From here", "Only here" }), "not overwritten");
		await CloseWindow(w);
	}

	private static async Task WeakKey()
	{
		string strPath = Create("weak");
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPath, true);
		Window d = await Dialog(w);
		d.Close("Strengthen");
		for(int i = 0; i < 200 && (!vm.IsModified || vm.IsSaving); ++i) await Task.Delay(20);
		await vm.SaveAsync();
		PwDatabase pd = Open(strPath);
		Check(!KdfPool.Get(pd.KdfParameters.KdfUuid).AreParametersWeak(pd.KdfParameters), "still weak");
		await CloseWindow(w);
	}

	// ---- Hidden passwords ----------------------------------------------

	private static async Task Accessibility()
	{
		(MainWindow w, _, EntryPanel p) = await OpenWindow(Create("a11y"));
		TextBox tb = Find<TextBox>(p, "PasswordBox");
		var l = new List<string>();
		ControlAutomationPeer.CreatePeerForElement(tb).PropertyChanged += (_, e) => l.Add($"{e.OldValue}|{e.NewValue}");

		BeginEdit(w);
		Check(tb.Text == Secret, "not editing");
		p.Cancel();
		Check(l.Count > 0 && !l.Any(s => s.Contains(Secret)), "told the password");
		await CloseWindow(w);
	}

	private static async Task Announcements()
	{
		var l = new List<string>();
		Action<string, bool> a = (s, b) => l.Add((b ? "!" : "") + s);
		Announcer.Said += a;
		try
		{
			// The unlock screen's error line is there all along, empty: a
			// wrong password, then the same again after typing
			string strPath = Create("announce");
			MainWindow w = await ShowMain(new AppSettings(), strPath);
			var u = (UnlockView)Host(w)!;
			Call(u, "ShowError", "Wrong password");
			await Settle();
			Check(l.SequenceEqual(new[] { "!Wrong password" }), "a wrong password said: " + string.Join(" | ", l));
			Call(u, "HideError");
			Call(u, "ShowError", "Wrong password");
			await Settle();
			Check(l.Count == 2, "the same error said again: " + string.Join(" | ", l));
			await CloseWindow(w);

			// A notice; a copy, its countdown, and the same copy again
			(MainWindow w2, DatabaseViewModel vm, _) = await OpenWindow(Create("announce2"));
			await Settle();
			l.Clear(); // Such as a shortcut that's taken
			vm.StatusMessage = "Saved.";
			SecureClipboard c = SecureClipboard.Instance;
			SetField(c, "m_strWhat", "Password");
			SetField(c, "m_nSecondsLeft", 12);
			Call(c, "Report", true);
			SetField(c, "m_nSecondsLeft", 11);
			Call(c, "Report", false);
			SetField(c, "m_nSecondsLeft", 12);
			Call(c, "Report", true);
			Call(c, "Report", true);
			await Settle();
			string strCopied = Lang.T("{0} copied · clipboard clears in {1} s", "Password", 12);
			Check(l.SequenceEqual(new[] { "Saved.", strCopied, strCopied, strCopied }), "notices said: " + string.Join(" | ", l));
			Check(vm.StatusMessage == strCopied, "the copy notice not shown");
			vm.StatusMessage = null;
			await CloseWindow(w2);
		}
		finally { Announcer.Said -= a; }
	}

	private static async Task TypingInLists()
	{
		// A letter looks after the chosen row, a word looks from it, both
		// wrap round, and rows that can't be chosen (null) are passed over
		string?[] vRows = { "Bank", "Book club", null, "Bookshop", "car" };
		Check(TypeToFind.Find(vRows, 4, "b", true) == 0 && TypeToFind.Find(vRows, 0, "b", true) == 1 &&
			TypeToFind.Find(vRows, 1, "b", true) == 3 && TypeToFind.Find(vRows, 3, "B", true) == 0, "a letter again");
		Check(TypeToFind.Find(vRows, 1, "book", false) == 1 && TypeToFind.Find(vRows, 1, "books", false) == 3 &&
			TypeToFind.Find(vRows, -1, "C", true) == 4 && TypeToFind.Find(vRows, 0, "x", true) == -1 &&
			TypeToFind.Find(Array.Empty<string?>(), -1, "a", true) == -1, "a word");

		// The real lists, typed into as a keyboard would
		string strPath = Create("typing");
		foreach(string s in new[] { "Bank", "Book club", "Bookshop", "Car" }) AddElsewhere(strPath, s);
		(MainWindow w, DatabaseViewModel vm, _) = await OpenWindow(strPath);
		var view = (DatabaseView)Host(w)!;
		var list = Find<ListBox>(view, "EntryList");
		Avalonia.Input.IFocusManager fm = w.FocusManager!;
		void Type(ListBox lb, string s)
		{
			var target = fm.GetFocusedElement() is Avalonia.Interactivity.Interactive f && (f == lb || lb.IsVisualAncestorOf((Visual)f)) ? f : lb;
			target.RaiseEvent(new Avalonia.Input.TextInputEventArgs { RoutedEvent = Avalonia.Input.InputElement.TextInputEvent, Text = s });
		}
		string Chosen() => vm.SelectedEntry?.ToString() ?? "(none)";
		string Focused() => (fm.GetFocusedElement() as ListBoxItem)?.DataContext?.ToString() ?? "(not a row)";

		vm.SelectedEntry = vm.Entries.First(e => e.ToString() == "Car");
		await Settle();
		(list.ContainerFromIndex(list.SelectedIndex) as Control)?.Focus(Avalonia.Input.NavigationMethod.Directional);
		var lSeen = new List<string>();
		for(int i = 0; i < 4; ++i) { Type(list, "b"); lSeen.Add(Chosen()); }
		Check(lSeen.SequenceEqual(new[] { "Bank", "Book club", "Bookshop", "Bank" }), "b again and again: " + string.Join(" | ", lSeen));
		await Task.Delay(1100); // A pause starts a new word
		foreach(char c in "books") Type(list, c.ToString());
		Check(Chosen() == "Bookshop" && Focused() == "Bookshop", $"\"books\" typed: chose {Chosen()}, focus on {Focused()}");

		// The groups list passes over its headings, such as "Needs attention"
		var nav = Find<ListBox>(view, "NavList");
		vm.SelectedNav = vm.Nav.First(n => n.Kind == NavKind.All);
		await Settle();
		(nav.ContainerFromIndex(nav.SelectedIndex) as Control)?.Focus(Avalonia.Input.NavigationMethod.Directional);
		Type(nav, "n");
		Check(vm.SelectedNav?.Kind == NavKind.All, "a heading chosen: " + vm.SelectedNav?.Label);
		await Task.Delay(1100);
		Type(nav, "w");
		Check(vm.SelectedNav?.Kind == NavKind.Weak && Focused() == vm.SelectedNav.Label, $"\"w\" typed: chose {vm.SelectedNav?.Label}, focus on {Focused()}");
		await CloseWindow(w);
	}

	private static async Task InputMethods()
	{
		(MainWindow w, _, EntryPanel p) = await OpenWindow(Create("ime"));
		TextBox tb = Find<TextBox>(p, "PasswordBox");
		BeginEdit(w);
		var c = (Avalonia.Input.TextInput.TextInputMethodClient)Field(tb, "_imClient")!;
		Check(tb.Text == Secret && c.SurroundingText.Length == 0 && !c.SupportsSurroundingText, "readable");
		Check(Avalonia.Input.TextInput.TextInputOptions.GetContentType(tb) == Avalonia.Input.TextInput.TextInputContentType.Password, "not marked");
		// Shown, it still gets no input method on Windows. Elsewhere typing
		// needs one: it's told the box holds a password, and can't read it.
		Find<Avalonia.Controls.Primitives.ToggleButton>(p, "RevealToggle").IsChecked = true;
		Check(tb.PasswordChar == '\0', "not shown");
		var e = new Avalonia.Input.TextInput.TextInputMethodClientRequestedEventArgs { RoutedEvent = Avalonia.Input.InputElement.TextInputMethodClientRequestedEvent };
		tb.RaiseEvent(e);
		if(OperatingSystem.IsWindows()) Check(e.Client == null, "input method given the shown password");
		else Check(e.Client == c && c.SurroundingText.Length == 0 && !c.SupportsSurroundingText && c.Selection == default, "shown password readable");
		Check(Avalonia.Input.TextInput.TextInputOptions.GetContentType(tb) == Avalonia.Input.TextInput.TextInputContentType.Password &&
			Avalonia.Input.TextInput.TextInputOptions.GetIsSensitive(tb), "shown password not marked");
		p.Cancel();
		await CloseWindow(w);
	}

	private static async Task Toolkit()
	{
		var ii = new SkiaSharp.SKImageInfo(32768, 32768, SkiaSharp.SKColorType.Rgba8888);
		await Throws<OverflowException>(() => { _ = ii.BytesSize; return Task.CompletedTask; });
		Check(new SkiaSharp.SKImageInfo(100, 50, SkiaSharp.SKColorType.Rgba8888).BytesSize == 20000, "size");

		bool Bus(string s) => (bool)Static("Avalonia.FreeDesktop.AtSpi", "Avalonia.DBus.LibDBusWireWorker", "IsLocalSocketAddress", s);
		Check(Bus("unix:path=/run/user/1000/bus") && Bus("unix:path=/a;unix:abstract=b"), "local bus refused");
		Check(!Bus("tcp:host=example.com,port=1") && !Bus("unix:path=/a;tcp:host=b") && !Bus("unixexec:path=/bin/sh") &&
			!Bus("autolaunch:") && !Bus(""), "bus accepted");

		bool Net(string s) => (bool)Static("Avalonia.Win32", "Avalonia.Win32.OleDataObjectHelper", "IsNetworkOrDevicePath", s);
		Check(Net(@"\\server\share\x") && Net("//server/share") && Net(@"\\?\UNC\server\x") && !Net(@"C:\x.txt"), "network path");
	}

	// ---- Clipboard -----------------------------------------------------

	private static async Task ClipboardFromTextBox()
	{
		(MainWindow w, _, EntryPanel p) = await OpenWindow(Create("clip"));
		Find<Avalonia.Controls.Primitives.ToggleButton>(p, "RevealToggle").IsChecked = true;
		TextBox tb = Find<TextBox>(p, "PasswordBox");
		tb.SelectAll();
		tb.Copy();
		await Task.Delay(200);
		Check(await w.Clipboard!.TryGetTextAsync2() == Secret, "not copied");
		foreach(string s in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard", "Clipboard Viewer Ignore" })
			Check(IsClipboardFormatAvailable(RegisterClipboardFormatW(s)), s);
		await Task.Delay((SecureClipboard.ClearAfterSeconds + 2) * 1000);
		Check(string.IsNullOrEmpty(await w.Clipboard!.TryGetTextAsync2()), "not cleared");

		Find<Avalonia.Controls.Primitives.ToggleButton>(p, "RevealToggle").IsChecked = false;
		tb.SelectAll();
		tb.Copy();
		await Task.Delay(200);
		Check(string.IsNullOrEmpty(await w.Clipboard!.TryGetTextAsync2()), "copied while hidden");
		await CloseWindow(w);
	}

	private static async Task ClipboardBusyCopy()
	{
		(MainWindow w, _, _) = await OpenWindow(Create("busycopy"));
		using(HoldClipboard())
			Check(!await SecureClipboard.Instance.CopyAsync(w, Secret, "Password"), "reported as copied");
		await Task.Delay(1500);
		Check(await w.Clipboard!.TryGetTextAsync2() != Secret && !SecureClipboard.Instance.IsPending, "copied anyway");
		await CloseWindow(w);
	}

	private static async Task ClipboardBusyClear()
	{
		(MainWindow w, _, _) = await OpenWindow(Create("busyclear"));
		Check(await SecureClipboard.Instance.CopyAsync(w, Secret, "Password"), "not copied");
		using(HoldClipboard())
			await SecureClipboard.Instance.ClearNowAsync();
		Check(SecureClipboard.Instance.IsPending, "gave up");
		await Task.Delay(2500);
		Check(string.IsNullOrEmpty(await w.Clipboard!.TryGetTextAsync2()), "not cleared");
		await CloseWindow(w);
	}

	private static async Task ClipboardReposted()
	{
		(MainWindow w, _, _) = await OpenWindow(Create("reposted"));
		// A clipboard tool puts the same text back: still ours, still cleared
		Check(await SecureClipboard.Instance.CopyAsync(w, Secret, "Password"), "not copied");
		await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(w.Clipboard!, Secret);
		Check(await SecureClipboard.Instance.ClearAsync() && string.IsNullOrEmpty(await w.Clipboard!.TryGetTextAsync2()), "re-posted copy not cleared");
		// Something else copied since: left alone
		Check(await SecureClipboard.Instance.CopyAsync(w, Secret, "Password"), "not copied again");
		await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(w.Clipboard!, "the user's own text");
		Check(await SecureClipboard.Instance.ClearAsync() && await w.Clipboard!.TryGetTextAsync2() == "the user's own text", "someone else's text cleared");
		await CloseWindow(w);
	}

	private static Task<string?> TryGetTextAsync2(this Avalonia.Input.Platform.IClipboard c) =>
		Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c);

	/// <summary>Keeps the clipboard open from another thread until disposed.</summary>
	private static IDisposable HoldClipboard()
	{
		var evHeld = new ManualResetEventSlim();
		var evDone = new ManualResetEventSlim();
		nint hDesk = GetThreadDesktop(GetCurrentThreadId());
		var t = new Thread(() =>
		{
			SetThreadDesktop(hDesk);
			while(!OpenClipboard(0)) Thread.Sleep(5);
			evHeld.Set();
			evDone.Wait();
			CloseClipboard();
		});
		t.Start();
		evHeld.Wait();
		return new Disposer(() => { evDone.Set(); t.Join(); });
	}

	// ---- Helpers -------------------------------------------------------

	private static CompositeKey Key(string str)
	{
		var k = new CompositeKey();
		k.AddUserKey(new KcpPassword(str));
		return k;
	}

	private static string Create(string strName)
	{
		string strPath = Path.Combine(g_strDir, strName + ".kdbx");
		var pd = new PwDatabase();
		pd.New(IOConnectionInfo.FromPath(strPath), Key(Master));
		var kdf = new AesKdf();
		pd.KdfParameters = kdf.GetDefaultParameters();
		pd.KdfParameters.SetUInt64(AesKdf.ParamRounds, 10); // Fast, and weak on purpose
		pd.RootGroup.AddEntry(NewEntry("First"), true);
		pd.Save(null);
		return strPath;
	}

	private static PwEntry NewEntry(string strTitle)
	{
		var pe = new PwEntry(true, true);
		pe.Strings.Set(PwDefs.TitleField, new ProtectedString(false, strTitle));
		pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, Encoding.UTF8.GetBytes(Secret)));
		return pe;
	}

	private static PwDatabase Open(string strPath)
	{
		var pd = new PwDatabase();
		pd.Open(IOConnectionInfo.FromPath(strPath), Key(Master), null);
		return pd;
	}

	private static DatabaseViewModel OpenVm(string strPath) => new DatabaseViewModel(Open(strPath), strPath);

	private static void AddEntry(DatabaseViewModel vm, string strTitle)
	{
		vm.Database.RootGroup.AddEntry(NewEntry(strTitle), true);
		vm.IsModified = true;
	}

	private static void AddElsewhere(string strPath, string strTitle)
	{
		PwDatabase pd = Open(strPath);
		pd.RootGroup.AddEntry(NewEntry(strTitle), true);
		pd.Save(null);
	}

	private static HashSet<string> Titles(string strPath) =>
		Open(strPath).RootGroup.GetEntries(true).Select(pe => pe.Strings.ReadSafe(PwDefs.TitleField)).ToHashSet();

	private static async Task<(MainWindow, DatabaseViewModel, EntryPanel)> OpenWindow(string strPath, bool bWarnWeak = false)
	{
		var w = new MainWindow(new AppSettings { WarnWeakKeySettings = bWarnWeak }, strPath)
		{
			ShowActivated = false, ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-4000, -4000)
		};
		w.Show();
		w.OpenDatabase(Open(strPath), strPath);
		await Task.Delay(250);
		return (w, (DatabaseViewModel)Field(w, "m_vm")!, w.GetVisualDescendants().OfType<EntryPanel>().First());
	}

	private static async Task CloseWindow(MainWindow w)
	{
		bool bClosed = false;
		w.Closed += (_, _) => bClosed = true;
		w.Close();
		for(int i = 0; i < 60 && !bClosed; ++i) await Task.Delay(50);
		Check(bClosed, "window didn't close");
	}

	private static async Task<Window> Dialog(MainWindow w)
	{
		for(int i = 0; i < 100 && w.OwnedWindows.Count == 0; ++i) await Task.Delay(50);
		Check(w.OwnedWindows.Count == 1, "no dialog");
		return w.OwnedWindows[0];
	}

	private static object? Host(MainWindow w) => w.FindControl<ContentControl>("Host")!.Content;
	private static T Find<T>(Control c, string strName) where T : Control => c.FindControl<T>(strName) ?? throw new TestException("no " + strName);
	private static void BeginEdit(MainWindow w) => Call(Host(w)!, "OnEdit", null, new Avalonia.Interactivity.RoutedEventArgs());
	private static Task LockUnattended(MainWindow w) => Invoke(w, "LockUnattendedAsync");
	private static Task Invoke(object o, string strMethod) => (Task)Call(o, strMethod)!;

	private static void Unlock(UnlockView v, string strPassword)
	{
		Find<TextBox>(v, "PasswordBox").Text = strPassword;
		Call(v, "OnPrimary", null, new Avalonia.Interactivity.RoutedEventArgs());
	}

	private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
	private static object? Field(object o, string strName) =>
		(o.GetType().GetField(strName, All) ?? throw new TestException("no field " + strName)).GetValue(o);
	private static void SetField(object o, string strName, object? v) =>
		(o.GetType().GetField(strName, All) ?? throw new TestException("no field " + strName)).SetValue(o, v);
	private static object? Call(object o, string strName, params object?[] v) =>
		(o.GetType().GetMethod(strName, All) ?? throw new TestException("no method " + strName)).Invoke(o, v);
	private static object Static(string strAssembly, string strType, string strMethod, object o) =>
		Assembly.Load(strAssembly).GetType(strType, true)!.GetMethod(strMethod, All)!.Invoke(null, new[] { o })!;

	private static void Check(bool b, string strWhat) { if(!b) throw new TestException(strWhat); }

	private static bool Throws(Action a)
	{
		try { a(); return false; }
		catch(Exception) { return true; }
	}

	private static async Task Throws<T>(Func<Task> f) where T : Exception
	{
		try { await f(); }
		catch(T) { return; }
		throw new TestException("no " + typeof(T).Name);
	}

	// Made-up contrast themes, close to two of Windows' own
	internal static readonly ContrastColors ContrastDark = new(Avalonia.Media.Color.Parse("#202020"), Avalonia.Media.Colors.White,
		Avalonia.Media.Color.Parse("#75E9FC"), Avalonia.Media.Color.Parse("#A6A6A6"), Avalonia.Media.Color.Parse("#8EE3F0"),
		Avalonia.Media.Color.Parse("#263B50"), Avalonia.Media.Color.Parse("#202020"), Avalonia.Media.Colors.White);
	internal static readonly ContrastColors ContrastLight = new(Avalonia.Media.Color.Parse("#FFFAEF"), Avalonia.Media.Color.Parse("#3D3D3D"),
		Avalonia.Media.Color.Parse("#1C5E75"), Avalonia.Media.Color.Parse("#676767"), Avalonia.Media.Color.Parse("#903909"),
		Avalonia.Media.Color.Parse("#FFF5E3"), Avalonia.Media.Color.Parse("#FFFAEF"), Avalonia.Media.Color.Parse("#3D3D3D"));

	// --only=text runs just the tests whose names contain it
	private static string? g_strOnly;

	private static async Task Test(string strName, Func<Task> f)
	{
		if(g_strOnly != null && !strName.Contains(g_strOnly, StringComparison.OrdinalIgnoreCase)) return;
		try { await f(); ++g_nPassed; Console.WriteLine("ok    " + strName); }
		catch(SkipException ex) { ++g_nSkipped; Console.WriteLine($"SKIP  {strName}: {ex.Message}"); }
		catch(Exception ex) { ++g_nFailed; Console.WriteLine($"FAIL  {strName}: {(ex is TestException ? ex.Message : ex)}"); }
	}

	private sealed class TestException(string str) : Exception(str);
	private sealed class SkipException(string str) : Exception(str);

	/// <summary>For a test of something only Windows has.</summary>
	private static void WindowsOnly()
	{
		if(!OperatingSystem.IsWindows()) throw new SkipException("Windows only");
	}
	private sealed class Disposer(Action a) : IDisposable { public void Dispose() => a(); }

	[DllImport("user32.dll")] private static extern nint SendMessage(nint h, uint m, nint w, nint l);
	[DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint h, out uint a);
	[DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint h, uint a);
	[DllImport("user32.dll")] private static extern nint GetProcessWindowStation();
	[DllImport("user32.dll")] private static extern bool SetProcessWindowStation(nint h);
	[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern nint CreateWindowStationW(string? s, uint f, uint a, nint sa);
	[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern nint CreateDesktopW(string s, nint d, nint m, uint f, uint a, nint sa);
	[DllImport("user32.dll")] private static extern bool SetThreadDesktop(nint h);
	[DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint id);
	[DllImport("user32.dll")] private static extern unsafe bool GetUserObjectInformationW(nint h, int n, char* p, int cb, out int cbNeeded);
	[DllImport("kernel32.dll")] private static extern unsafe bool CreateProcessW(char* a, char* c, nint p, nint t, bool i, uint f, nint e, char* d, STARTUPINFO* si, out PROCESS_INFORMATION pi);
	[DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint h, uint ms);
	[DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint h, out int n);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
	[DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
	[DllImport("user32.dll")] private static extern bool OpenClipboard(nint h);
	[DllImport("user32.dll")] private static extern bool CloseClipboard();
	[DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint f);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string s);
}
