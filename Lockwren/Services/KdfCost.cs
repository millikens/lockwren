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

	// Parameters are a few hundred bytes; anything near this is no usual file
	private const int MaxParameters = 1024 * 1024;
	private static readonly Cost g_cExtreme = new(0, ulong.MaxValue, ulong.MaxValue);

	/// <summary>The cost KeePassLib would run for the file; null if it can't be
	/// read (it then fails to open in the usual way). The header is followed
	/// exactly as KdbxFile.ReadHeaderField does, oddities included: any version
	/// may carry any field, the last one counts, and there's no limit on how
	/// many there are. Being stricter here would only hide a cost from the
	/// user that KeePassLib then runs (LW-A05).</summary>
	public static Cost? Read(string strPath)
	{
		try
		{
			using FileStream fs = File.OpenRead(strPath);
			using var br = new BinaryReader(fs);
			// The second is the pre-release format's, which KeePassLib opens too
			if(br.ReadUInt32() != 0x9AA2D903 || br.ReadUInt32() is not (0xB54BFB67 or 0xB54BFB66)) return null;
			bool bV4 = br.ReadUInt32() >= 0x00040000;
			KdfParameters? p = new PwDatabase().KdfParameters; // What KeePassLib starts from
			while(true)
			{
				byte bId = br.ReadByte();
				int cb = bV4 ? br.ReadInt32() : br.ReadUInt16();
				if(cb < 0 || cb > fs.Length - fs.Position) return null;
				if(bId is not (5 or 6 or 11)) fs.Seek(cb, SeekOrigin.Current);
				if(bId == 0) return p != null ? Of(p) : null;
				if(bId is not (5 or 6 or 11)) continue;
				if(cb > MaxParameters) return g_cExtreme;
				byte[] pb = br.ReadBytes(cb);
				if(bId == 11) { p = KdfParameters.DeserializeExt(pb); continue; } // KdfParameters
				// TransformSeed and TransformRounds: either switches to AES-KDF
				var kdf = new AesKdf();
				if(p == null) return null;
				if(!p.KdfUuid.Equals(kdf.Uuid)) p = kdf.GetDefaultParameters();
				if(bId == 6)
				{
					if(cb != 8) return null;
					p.SetUInt64(AesKdf.ParamRounds, BinaryPrimitives.ReadUInt64LittleEndian(pb));
				}
			}
		}
		catch(Exception) { } // Unreadable: opening it fails in the usual way
		return null;
	}

	/// <summary>The cost of the open database's own settings.</summary>
	public static Cost Of(PwDatabase pd) => Of(pd.KdfParameters);

	/// <summary>By the algorithm the parameters name, not by which ones are
	/// there: extra ones are ignored when the key is derived.</summary>
	private static Cost Of(KdfParameters p)
	{
		if(p.KdfUuid.Equals(new AesKdf().Uuid)) return new Cost(p.GetUInt64(AesKdf.ParamRounds, 0), 0, 0);
		// Argon2 sets aside at least 8 KiB for each lane, whatever memory is given
		ulong uLanes = p.GetUInt32(Argon2Kdf.ParamParallelism, 0) * 8UL * 1024;
		return new Cost(0, Math.Max(p.GetUInt64(Argon2Kdf.ParamMemory, 0), uLanes), p.GetUInt64(Argon2Kdf.ParamIterations, 0));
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
