using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KeePassLib.Keys;
using KeePassLib.Security;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>What the system offers to keep a key for quick unlock: Windows
/// Hello or Touch ID. It protects one random 32-byte key per database; the
/// database's own key is encrypted with that (see QuickUnlock).</summary>
internal interface IQuickUnlockProtector
{
	/// <summary>"Windows Hello" or "Touch ID": a name, not translated.</summary>
	string Name { get; }

	/// <summary>Quick, asks nothing: whether this computer has it at all.</summary>
	bool IsAvailable { get; }

	/// <summary>Gets it ready, which may ask the user (Windows Hello to create
	/// its key, Touch ID to check a finger). Throws QuickUnlockException.</summary>
	void SetUp(nint hWnd);

	/// <summary>Protects the key, asking nothing; returns what to keep.</summary>
	byte[] Protect(byte[] pbKey32);

	/// <summary>Asks for the face, finger or PIN and gives the key back. Throws
	/// QuickUnlockCancelledException if the user cancelled, and
	/// QuickUnlockGoneException if what was kept can no longer be used.</summary>
	byte[] Unprotect(byte[] pbProtected, string strReason, nint hWnd);

	/// <summary>Removes what the system holds for one kept key, if anything.</summary>
	void Forget(byte[] pbProtected);

	/// <summary>Removes everything the system holds for Lockwren.</summary>
	void ForgetAll();
}

/// <summary>Quick unlock didn't work; the message says why, for the user.</summary>
internal class QuickUnlockException(string strMessage) : Exception(strMessage);

/// <summary>The user cancelled the prompt, or chose to type the master password.</summary>
internal sealed class QuickUnlockCancelledException() : QuickUnlockException(string.Empty);

/// <summary>What was kept can't be used any more (Windows Hello was reset,
/// the fingerprints changed, the data was damaged). It has been forgotten.</summary>
internal sealed class QuickUnlockGoneException(string strMessage) : QuickUnlockException(strMessage);

/// <summary>The password part of a key kept for quick unlock: its hash, as
/// KcpPassword keeps it, never the password.</summary>
internal sealed class KeptPassword(ProtectedBinary pbKeyData) : IUserKey
{
	public ProtectedBinary KeyData { get; } = pbKeyData;
}

/// <summary>The key file part of a key kept for quick unlock: its key, read
/// when the database was opened, and where the file was.</summary>
internal sealed class KeptKeyFile(ProtectedBinary pbKeyData, string strPath) : IUserKey
{
	public ProtectedBinary KeyData { get; } = pbKeyData;
	public string Path { get; } = strPath;
}

/// <summary>Any other part of a key (Lockwren itself makes none).</summary>
internal sealed class KeptOther(ProtectedBinary pbKeyData) : IUserKey
{
	public ProtectedBinary KeyData { get; } = pbKeyData;
}

/// <summary>
/// Unlocking with Windows Hello or Touch ID instead of the master password.
///
/// After the master password opens a database, its key is kept: the hashes
/// KeePass makes of the password and key file (never the password itself),
/// encrypted with AES-256-GCM under a random key for that database and bound
/// to its path. The system protects that random key (IQuickUnlockProtector).
/// The file holding all this is on this computer only (not roaming) and
/// holds nothing readable without the system's help.
///
/// The master password is needed again after KeepDays, so it isn't forgotten.
/// </summary>
internal static class QuickUnlock
{
	/// <summary>How long a key is kept from the last time the master password was typed.</summary>
	public const int KeepDays = 14;

	/// <summary>Expired entries are dropped from the file after this.</summary>
	private const int DropDays = 90;

	private const int Version = 1;
	private const int NonceSize = 12, TagSize = 16;
	private const byte KindPassword = 1, KindKeyFile = 2, KindOther = 3;

	private static readonly Lazy<IQuickUnlockProtector?> g_lPlatform = new(() =>
#if LOCKWREN_ANDROID
		null); // The phone app sets Platform when it starts
#else
		OperatingSystem.IsWindows() ? new WinHello() :
		OperatingSystem.IsMacOS() ? new MacTouchId() : null);
#endif

	private static IQuickUnlockProtector? g_pOverride;

	/// <summary>This system's protector, or null if it has none. Set by the tests.</summary>
	internal static IQuickUnlockProtector? Platform
	{
		get => g_pOverride ?? g_lPlatform.Value;
		set => g_pOverride = value;
	}

	private static readonly string g_strDefaultPath = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"Lockwren", "quick-unlock.json");

	/// <summary>Set by the tests, so they leave the user's file alone.</summary>
	internal static string FilePath { get; set; } = g_strDefaultPath;

	/// <summary>Set by the tests to try expiry.</summary>
	internal static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

	private static readonly object g_oLock = new();

	/// <summary>True if this computer can do it (the setting is shown).</summary>
	public static bool IsAvailable
	{
		get
		{
			try { return Platform?.IsAvailable == true; }
			catch(Exception) { return false; }
		}
	}

	/// <summary>"Windows Hello" or "Touch ID".</summary>
	public static string Name => Platform?.Name ?? string.Empty;

	/// <summary>Switched on in Settings, and possible here.</summary>
	public static bool IsOn(AppSettings s) => s.QuickUnlock && IsAvailable;

	public enum KeptState { None, Ready, Expired }

	/// <summary>Whether a key is kept for this database, and still in date.</summary>
	public static KeptState State(string strDatabase)
	{
		Record? r = Find(Load(), strDatabase);
		if(r == null) return KeptState.None;
		return IsExpired(r) ? KeptState.Expired : KeptState.Ready;
	}

	/// <summary>Days until the master password is needed again; null if no key is kept.</summary>
	public static int? DaysLeft(string strDatabase) => Find(Load(), strDatabase) is Record r && !IsExpired(r)
		? Math.Max(1, (int)Math.Ceiling(KeepDays - (UtcNow() - r.Kept).TotalDays)) : null;

	/// <summary>Gets the system ready to keep keys, which may ask the user.</summary>
	public static Task SetUpAsync(nint hWnd)
	{
		IQuickUnlockProtector p = Platform ?? throw new QuickUnlockException(T("This computer can't do that."));
		return Task.Run(() => p.SetUp(hWnd));
	}

	/// <summary>Keeps the key of a database just opened with it. Replaces
	/// whatever was kept for the database before. Asks nothing.</summary>
	public static void Remember(string strDatabase, CompositeKey key)
	{
		IQuickUnlockProtector p = Platform ?? throw new InvalidOperationException("No quick unlock on this system.");
		strDatabase = Path.GetFullPath(strDatabase);

		byte[] pbKey = RandomNumberGenerator.GetBytes(32);
		byte[] pbPlain = Serialize(key);
		try
		{
			byte[] pbNonce = RandomNumberGenerator.GetBytes(NonceSize);
			byte[] pbData = new byte[pbPlain.Length + TagSize];
			using(var aes = new AesGcm(pbKey, TagSize))
				aes.Encrypt(pbNonce, pbPlain, pbData.AsSpan(0, pbPlain.Length), pbData.AsSpan(pbPlain.Length), Aad(strDatabase));

			byte[] pbProtected = p.Protect(pbKey);
			var r = new Record
			{
				Path = strDatabase,
				Kept = UtcNow(),
				Protected = Convert.ToBase64String(pbProtected),
				Nonce = Convert.ToBase64String(pbNonce),
				Data = Convert.ToBase64String(pbData)
			};
			Record? rOld;
			lock(g_oLock)
			{
				try
				{
					Store st = Load();
					rOld = Find(st, strDatabase);
					if(rOld != null) st.Databases.Remove(rOld);
					st.Databases.Add(r);
					Save(st);
				}
				catch(Exception)
				{
					ForgetQuietly(p, r); // Not left in the keychain with nothing pointing to it
					throw;
				}
			}
			// Only once the new one is in the file
			if(rOld != null) ForgetQuietly(p, rOld);
		}
		finally
		{
			CryptographicOperations.ZeroMemory(pbKey);
			CryptographicOperations.ZeroMemory(pbPlain);
		}
	}

	/// <summary>Asks for Windows Hello or Touch ID and gives back the kept
	/// key. Runs the prompt on another thread; hWnd is the window it belongs to.
	/// Throws QuickUnlockException (Cancelled when the user cancelled; Gone,
	/// with what was kept forgotten, when it can't be used any more).</summary>
	public static async Task<CompositeKey> UnlockAsync(string strDatabase, nint hWnd)
	{
		IQuickUnlockProtector p = Platform ?? throw new QuickUnlockException(T("This computer can't do that."));
		strDatabase = Path.GetFullPath(strDatabase);
		Record r = Find(Load(), strDatabase) ?? throw new QuickUnlockException(
			T("Nothing is kept for this database. Enter the master password."));
		if(IsExpired(r)) throw new QuickUnlockException(ExpiredMessage);

		byte[] pbProtected, pbNonce, pbData;
		try
		{
			pbProtected = Convert.FromBase64String(r.Protected);
			pbNonce = Convert.FromBase64String(r.Nonce);
			pbData = Convert.FromBase64String(r.Data);
		}
		catch(FormatException) { Forget(strDatabase); throw new QuickUnlockGoneException(DamagedMessage); }
		if(pbNonce.Length != NonceSize || pbData.Length < TagSize) { Forget(strDatabase); throw new QuickUnlockGoneException(DamagedMessage); }

		string strReason = OperatingSystem.IsMacOS()
			? T("unlock {0}", Path.GetFileName(r.Path)) // macOS puts "Lockwren is trying to" before it
			: T("Unlock {0} in Lockwren", Path.GetFileName(r.Path));
		byte[] pbKey;
		try { pbKey = await Task.Run(() => p.Unprotect(pbProtected, strReason, hWnd)); }
		catch(QuickUnlockGoneException) { Forget(strDatabase); throw; }

		byte[] pbPlain = new byte[pbData.Length - TagSize];
		try
		{
			if(pbKey.Length != 32) throw new CryptographicException();
			using(var aes = new AesGcm(pbKey, TagSize))
				aes.Decrypt(pbNonce, pbData.AsSpan(0, pbPlain.Length), pbData.AsSpan(pbPlain.Length), pbPlain, Aad(r.Path));
			return Deserialize(pbPlain);
		}
		catch(Exception ex) when(ex is CryptographicException or FormatException or EndOfStreamException)
		{
			Forget(strDatabase);
			throw new QuickUnlockGoneException(DamagedMessage);
		}
		finally
		{
			CryptographicOperations.ZeroMemory(pbKey);
			CryptographicOperations.ZeroMemory(pbPlain);
		}
	}

	/// <summary>Forgets what's kept for one database (its master key changed,
	/// or what was kept no longer works).</summary>
	public static void Forget(string strDatabase)
	{
		strDatabase = Path.GetFullPath(strDatabase);
		lock(g_oLock)
		{
			Store st = Load();
			Record? r = Find(st, strDatabase);
			if(r == null) return;
			st.Databases.Remove(r);
			Save(st);
			if(Platform is IQuickUnlockProtector p) ForgetQuietly(p, r);
		}
	}

	/// <summary>Forgets every kept key, and the system's own key for Lockwren.</summary>
	public static void ForgetAll()
	{
		lock(g_oLock)
		{
			IQuickUnlockProtector? p = Platform;
			Store? st = null;
			try { st = Load(); } catch(Exception) { } // Deleted below all the same
			if(p != null && st != null) foreach(Record r in st.Databases) ForgetQuietly(p, r);
			try { File.Delete(FilePath); } catch(Exception) { }
			try { p?.ForgetAll(); } catch(Exception) { }
		}
	}

	public static string ExpiredMessage => T("Enter your master password: {0} asks for it every two weeks, so you don't forget it.", Name);

	private static string DamagedMessage => T("What {0} kept for this database can't be used any more. Enter the master password to set it up again.", Name);

	// ---- The key, as bytes ----------------------------------------------

	/// <summary>Version, then each part of the key in order: its kind, its
	/// 32-byte hash, and for a key file where it was.</summary>
	private static byte[] Serialize(CompositeKey key)
	{
		using var ms = new MemoryStream();
		using(var bw = new BinaryWriter(ms, Encoding.UTF8, true))
		{
			bw.Write((byte)Version);
			IUserKey[] v = key.UserKeys.ToArray();
			if(v.Length is 0 or > 8) throw new InvalidOperationException("Unexpected key.");
			bw.Write((byte)v.Length);
			foreach(IUserKey k in v)
			{
				(byte bKind, string? strPath) = k switch
				{
					KcpPassword or KeptPassword => (KindPassword, null),
					KcpKeyFile kf => (KindKeyFile, kf.Path),
					KeptKeyFile kf => (KindKeyFile, kf.Path),
					_ => (KindOther, (string?)null)
				};
				byte[] pb = k.KeyData.ReadData();
				try
				{
					bw.Write(bKind);
					bw.Write((ushort)pb.Length);
					bw.Write(pb);
					if(bKind == KindKeyFile) bw.Write(strPath ?? string.Empty);
				}
				finally { CryptographicOperations.ZeroMemory(pb); }
			}
		}
		// The stream's own buffer may hold a copy too: clear it
		byte[] pbResult = ms.ToArray();
		CryptographicOperations.ZeroMemory(ms.GetBuffer());
		return pbResult;
	}

	private static CompositeKey Deserialize(byte[] pb)
	{
		using var br = new BinaryReader(new MemoryStream(pb, false), Encoding.UTF8);
		if(br.ReadByte() != Version) throw new FormatException();
		int n = br.ReadByte();
		if(n is 0 or > 8) throw new FormatException();
		var key = new CompositeKey();
		for(int i = 0; i < n; ++i)
		{
			byte bKind = br.ReadByte();
			int cb = br.ReadUInt16();
			if(cb is 0 or > 1024) throw new FormatException();
			byte[] pbData = br.ReadBytes(cb);
			try
			{
				if(pbData.Length != cb) throw new EndOfStreamException();
				var pbKey = new ProtectedBinary(true, pbData);
				key.AddUserKey(bKind switch
				{
					KindPassword => new KeptPassword(pbKey),
					KindKeyFile => new KeptKeyFile(pbKey, br.ReadString()),
					KindOther => new KeptOther(pbKey),
					_ => throw new FormatException()
				});
			}
			finally { CryptographicOperations.ZeroMemory(pbData); }
		}
		if(br.BaseStream.Position != pb.Length) throw new FormatException();
		return key;
	}

	/// <summary>Binds the encrypted key to the database: moved to another
	/// database's entry, it doesn't decrypt.</summary>
	private static byte[] Aad(string strDatabase) => Encoding.UTF8.GetBytes("Lockwren quick unlock 1\n" + strDatabase);

	// ---- The file -------------------------------------------------------

	private sealed class Store
	{
		public int Version { get; set; } = QuickUnlock.Version;
		public List<Record> Databases { get; set; } = new();
	}

	private sealed class Record
	{
		public string Path { get; set; } = string.Empty;
		/// <summary>When the master password was last typed for it.</summary>
		public DateTime Kept { get; set; }
		public string Protected { get; set; } = string.Empty;
		public string Nonce { get; set; } = string.Empty;
		public string Data { get; set; } = string.Empty;
	}

	private static bool IsExpired(Record r)
	{
		TimeSpan ts = UtcNow() - r.Kept;
		// A clock set back doesn't extend it either
		return ts > TimeSpan.FromDays(KeepDays) || ts < TimeSpan.FromDays(-1);
	}

	private static Record? Find(Store st, string strDatabase)
	{
		strDatabase = Path.GetFullPath(strDatabase);
		return st.Databases.FirstOrDefault(r => string.Equals(r.Path, strDatabase,
			OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>Reads the file. Throws if it's there but can't be read just
	/// now, rather than giving an empty list that a save would then write.</summary>
	private static Store Load()
	{
		lock(g_oLock) return LoadLocked();
	}

	private static Store LoadLocked()
	{
		Store? st = null;
		string? strJson = null;
		try
		{
			using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using var sr = new StreamReader(fs, Encoding.UTF8);
			strJson = sr.ReadToEnd();
		}
		catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException) { }
		try { if(strJson != null) st = JsonSerializer.Deserialize<Store>(strJson); }
		catch(JsonException) { } // Damaged: as if empty (nothing in it is readable without the system anyway)
		if(st == null || st.Version != Version) return new Store();
		st.Databases ??= new();
		st.Databases.RemoveAll(r => r == null || string.IsNullOrEmpty(r.Path) ||
			string.IsNullOrEmpty(r.Protected) || string.IsNullOrEmpty(r.Nonce) || string.IsNullOrEmpty(r.Data));

		// Long expired: no longer worth keeping at all
		List<Record> lOld = st.Databases.Where(r => UtcNow() - r.Kept > TimeSpan.FromDays(DropDays)).ToList();
		if(lOld.Count > 0)
		{
			lock(g_oLock)
			{
				foreach(Record r in lOld)
				{
					st.Databases.Remove(r);
					if(Platform is IQuickUnlockProtector p) ForgetQuietly(p, r);
				}
				try { Save(st); } catch(Exception) { } // Tried again next time
			}
		}
		return st;
	}

	private static void Save(Store st)
	{
		string strTemp = FilePath + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
			string strJson = JsonSerializer.Serialize(st, new JsonSerializerOptions { WriteIndented = true });
			// macOS and Linux: the owner's alone
			var o = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
			if(!OperatingSystem.IsWindows()) o.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
			using(var fs = new FileStream(strTemp, o))
			using(var sw = new StreamWriter(fs, new UTF8Encoding(false)))
				sw.Write(strJson);
			File.Move(strTemp, FilePath, true);
		}
		catch(Exception)
		{
			try { File.Delete(strTemp); } catch(Exception) { }
			throw;
		}
	}

	private static void ForgetQuietly(IQuickUnlockProtector p, Record r)
	{
		try { p.Forget(Convert.FromBase64String(r.Protected)); }
		catch(Exception) { } // Nothing more can be done; the entry is gone either way
	}
}
