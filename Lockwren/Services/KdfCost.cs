using System.Buffers.Binary;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// How hard a database file's key derivation is, read from its header before
/// the key is tried. A file can ask for any amount of memory and time there,
/// and KeePassLib can't stop the derivation once it has begun: a file sent by
/// someone else could hold Lockwren for hours, or use up the memory. So a
/// cost far beyond the usual is shown to the user first.
/// </summary>
internal static class KdfCost
{
	/// <summary>What a file asks for: AES-KDF rounds, or Argon2 memory (bytes)
	/// and passes. Zero for what doesn't apply.</summary>
	internal readonly record struct Cost(ulong AesRounds, ulong Memory, ulong Iterations)
	{
		/// <summary>A rough measure of time, to compare one file with another:
		/// a million AES rounds, or a pass over 64 MiB, counts about 1.</summary>
		public double Work => AesRounds / 1e6 + Memory / (64.0 * 1024 * 1024) * Iterations;
	}

	// Beyond these a derivation takes minutes or more on a typical computer,
	// or more memory than many have; KeePass's own defaults are far below
	private const ulong MaxAesRounds = 500_000_000, MaxMemory = 2UL * 1024 * 1024 * 1024, MaxIterations = 200;
	private const double MaxWork = 600;

	/// <summary>The cost in the file's header; null if it can't be read (it
	/// then fails to open in the usual way).</summary>
	public static Cost? Read(string strPath)
	{
		try
		{
			using FileStream fs = File.OpenRead(strPath);
			using var br = new BinaryReader(fs);
			if(br.ReadUInt32() != 0x9AA2D903 || br.ReadUInt32() != 0xB54BFB67) return null;
			uint uVersion = br.ReadUInt32();
			bool bV4 = (uVersion & 0xFFFF0000) >= 0x00040000;
			long cbTotal = 0;
			for(int i = 0; i < 64; ++i)
			{
				byte bId = br.ReadByte();
				int cb = bV4 ? br.ReadInt32() : br.ReadUInt16();
				if(cb < 0 || (cbTotal += cb) > 1024 * 1024) return null;
				byte[] pb = br.ReadBytes(cb);
				if(pb.Length != cb) return null;
				switch(bId)
				{
					case 0: return null; // No cost given: KeePassLib's error later
					case 6 when !bV4 && cb == 8: // TransformRounds (KDBX 3)
						return new Cost(BinaryPrimitives.ReadUInt64LittleEndian(pb), 0, 0);
					case 11 when bV4: // KdfParameters (KDBX 4)
						KdfParameters p = KdfParameters.DeserializeExt(pb);
						ulong uRounds = p.GetUInt64(AesKdf.ParamRounds, 0);
						if(uRounds > 0) return new Cost(uRounds, 0, 0);
						return new Cost(0, p.GetUInt64(Argon2Kdf.ParamMemory, 0), p.GetUInt64(Argon2Kdf.ParamIterations, 0));
				}
			}
		}
		catch(Exception) { } // Unreadable: opening it fails in the usual way
		return null;
	}

	/// <summary>The cost of the open database's own settings.</summary>
	public static Cost Of(PwDatabase pd)
	{
		KdfParameters p = pd.KdfParameters;
		ulong uRounds = p.GetUInt64(AesKdf.ParamRounds, 0);
		return uRounds > 0 ? new Cost(uRounds, 0, 0) : new Cost(0, p.GetUInt64(Argon2Kdf.ParamMemory, 0), p.GetUInt64(Argon2Kdf.ParamIterations, 0));
	}

	/// <summary>Why opening the file could take very long or use too much
	/// memory, or null if it looks usual. With pdCompare (the open database,
	/// when merging or importing), anything far above its own cost counts too.</summary>
	public static string? Warning(string strPath, PwDatabase? pdCompare = null)
	{
		if(Read(strPath) is not Cost c) return null;
		bool bExtreme = c.AesRounds > MaxAesRounds || c.Memory > MaxMemory || c.Iterations > MaxIterations || c.Work > MaxWork;
		bool bFarAbove = false;
		if(pdCompare != null)
		{
			double dMine = Math.Max(Of(pdCompare).Work, 1);
			bFarAbove = c.Work > dMine * 20 && c.Work > 30;
		}
		if(!bExtreme && !bFarAbove) return null;

		string strFile = Path.GetFileName(strPath);
		return c.AesRounds > 0
			? N((long)Math.Min(c.AesRounds, (ulong)long.MaxValue),
				"{1} asks for {0:N0} round of key derivation to check the key. That could take a long time, or more memory than this computer has, and Lockwren can't stop it once it starts. A file made by someone else could do this on purpose.",
				"{1} asks for {0:N0} rounds of key derivation to check the key. That could take a long time, or more memory than this computer has, and Lockwren can't stop it once it starts. A file made by someone else could do this on purpose.",
				strFile)
			: N((long)Math.Min(c.Iterations, (ulong)long.MaxValue),
				"{1} asks for {2:N0} MB of memory, {0:N0} time over, to check the key. That could take a long time, or more memory than this computer has, and Lockwren can't stop it once it starts. A file made by someone else could do this on purpose.",
				"{1} asks for {2:N0} MB of memory, {0:N0} times over, to check the key. That could take a long time, or more memory than this computer has, and Lockwren can't stop it once it starts. A file made by someone else could do this on purpose.",
				strFile, c.Memory / (1024 * 1024));
	}
}
