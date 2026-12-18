using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Lockwren.Services;

/// <summary>
/// NaCl's crypto_box (X25519, XSalsa20, Poly1305), as the KeePassXC-Browser
/// extension uses through TweetNaCl. Output is the 16-byte tag followed by
/// the ciphertext (crypto_box_easy). X25519 is .NET's own; the rest is here
/// because .NET has no XSalsa20 or bare Poly1305.
/// </summary>
internal static class NaClBox
{
	public const int KeyBytes = 32, NonceBytes = 24, TagBytes = 16;

	/// <summary>The key both sides derive (crypto_box_beforenm).</summary>
	public static byte[] SharedKey(X25519DiffieHellman mine, ReadOnlySpan<byte> theirPublic)
	{
		using X25519DiffieHellman theirs = X25519DiffieHellman.ImportPublicKey(theirPublic);
		byte[] s = mine.DeriveRawSecretAgreement(theirs);
		try
		{
			// All zeros means their key was one of the few weak points
			if(CryptographicOperations.FixedTimeEquals(s, new byte[s.Length])) throw new CryptographicException("Unusable public key.");
			var k = new byte[KeyBytes];
			HSalsa20(s, stackalloc byte[16], k);
			return k;
		}
		finally { CryptographicOperations.ZeroMemory(s); }
	}

	public static byte[] Seal(ReadOnlySpan<byte> msg, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> key)
	{
		if(nonce.Length != NonceBytes || key.Length != KeyBytes) throw new ArgumentException("Bad nonce or key length.");
		var out_ = new byte[TagBytes + msg.Length];
		Span<byte> sub = stackalloc byte[KeyBytes];
		Span<byte> polyKey = stackalloc byte[32];
		try
		{
			HSalsa20(key, nonce[..16], sub);
			XorStream(sub, nonce[16..], msg, out_.AsSpan(TagBytes), polyKey);
			Poly1305(polyKey, out_.AsSpan(TagBytes), out_.AsSpan(0, TagBytes));
			return out_;
		}
		finally { CryptographicOperations.ZeroMemory(sub); CryptographicOperations.ZeroMemory(polyKey); }
	}

	/// <summary>Null if the box was tampered with or the key is wrong.</summary>
	public static byte[]? Open(ReadOnlySpan<byte> box, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> key)
	{
		if(nonce.Length != NonceBytes || key.Length != KeyBytes || box.Length < TagBytes) return null;
		Span<byte> sub = stackalloc byte[KeyBytes];
		Span<byte> polyKey = stackalloc byte[32];
		Span<byte> tag = stackalloc byte[TagBytes];
		try
		{
			HSalsa20(key, nonce[..16], sub);
			// The first keystream block gives the Poly1305 key; check before decrypting
			Span<byte> block = stackalloc byte[64];
			SalsaBlock(sub, nonce[16..], 0, block);
			block[..32].CopyTo(polyKey);
			CryptographicOperations.ZeroMemory(block);
			Poly1305(polyKey, box[TagBytes..], tag);
			if(!CryptographicOperations.FixedTimeEquals(tag, box[..TagBytes])) return null;
			var msg = new byte[box.Length - TagBytes];
			XorStream(sub, nonce[16..], box[TagBytes..], msg, polyKey);
			return msg;
		}
		finally { CryptographicOperations.ZeroMemory(sub); CryptographicOperations.ZeroMemory(polyKey); }
	}

	/// <summary>Adds one to the nonce, least significant byte first
	/// (libsodium's sodium_increment).</summary>
	public static byte[] Increment(ReadOnlySpan<byte> nonce)
	{
		byte[] v = nonce.ToArray();
		uint c = 1;
		for(int i = 0; i < v.Length; ++i) { c += v[i]; v[i] = (byte)c; c >>= 8; }
		return v;
	}

	// ---- Salsa20 ---------------------------------------------------------

	private static void Core(Span<uint> x)
	{
		for(int i = 0; i < 10; ++i)
		{
			QR(x, 0, 4, 8, 12); QR(x, 5, 9, 13, 1); QR(x, 10, 14, 2, 6); QR(x, 15, 3, 7, 11);
			QR(x, 0, 1, 2, 3); QR(x, 5, 6, 7, 4); QR(x, 10, 11, 8, 9); QR(x, 15, 12, 13, 14);
		}
	}

	private static void QR(Span<uint> x, int a, int b, int c, int d)
	{
		x[b] ^= uint.RotateLeft(x[a] + x[d], 7);
		x[c] ^= uint.RotateLeft(x[b] + x[a], 9);
		x[d] ^= uint.RotateLeft(x[c] + x[b], 13);
		x[a] ^= uint.RotateLeft(x[d] + x[c], 18);
	}

	private static void Setup(Span<uint> x, ReadOnlySpan<byte> key, ReadOnlySpan<byte> in16)
	{
		x[0] = 0x61707865; x[5] = 0x3320646e; x[10] = 0x79622d32; x[15] = 0x6b206574;
		for(int i = 0; i < 4; ++i)
		{
			x[1 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(4 * i)..]);
			x[11 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(16 + 4 * i)..]);
			x[6 + i] = BinaryPrimitives.ReadUInt32LittleEndian(in16[(4 * i)..]);
		}
	}

	internal static void HSalsa20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> in16, Span<byte> out32)
	{
		Span<uint> x = stackalloc uint[16];
		Setup(x, key, in16);
		Core(x);
		ReadOnlySpan<int> idx = [0, 5, 10, 15, 6, 7, 8, 9];
		for(int i = 0; i < 8; ++i) BinaryPrimitives.WriteUInt32LittleEndian(out32[(4 * i)..], x[idx[i]]);
		x.Clear();
	}

	private static void SalsaBlock(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce8, ulong uCounter, Span<byte> out64)
	{
		Span<byte> in16 = stackalloc byte[16];
		nonce8.CopyTo(in16);
		BinaryPrimitives.WriteUInt64LittleEndian(in16[8..], uCounter);
		Span<uint> x = stackalloc uint[16], s = stackalloc uint[16];
		Setup(s, key, in16);
		s.CopyTo(x);
		Core(x);
		for(int i = 0; i < 16; ++i) BinaryPrimitives.WriteUInt32LittleEndian(out64[(4 * i)..], x[i] + s[i]);
		x.Clear(); s.Clear();
	}

	/// <summary>XSalsa20 with the first 32 bytes of keystream kept for
	/// Poly1305, as secretbox does; the message starts at byte 32.</summary>
	private static void XorStream(ReadOnlySpan<byte> sub, ReadOnlySpan<byte> nonce8, ReadOnlySpan<byte> src, Span<byte> dst, Span<byte> polyKey)
	{
		Span<byte> block = stackalloc byte[64];
		int iPos = 0;
		for(ulong uBlock = 0; ; ++uBlock)
		{
			SalsaBlock(sub, nonce8, uBlock, block);
			int iStart = 0;
			if(uBlock == 0) { block[..32].CopyTo(polyKey); iStart = 32; }
			for(int i = iStart; i < 64 && iPos < src.Length; ++i, ++iPos) dst[iPos] = (byte)(src[iPos] ^ block[i]);
			if(iPos >= src.Length) break;
		}
		CryptographicOperations.ZeroMemory(block);
	}

	// ---- Poly1305 (26-bit limbs, after poly1305-donna) --------------------

	internal static void Poly1305(ReadOnlySpan<byte> key, ReadOnlySpan<byte> msg, Span<byte> tag)
	{
		static uint U(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
		const uint M = 0x3ffffff;
		uint r0 = U(key, 0) & M, r1 = (U(key, 3) >> 2) & 0x3ffff03, r2 = (U(key, 6) >> 4) & 0x3ffc0ff,
			r3 = (U(key, 9) >> 6) & 0x3f03fff, r4 = (U(key, 12) >> 8) & 0x00fffff;
		uint s1 = r1 * 5, s2 = r2 * 5, s3 = r3 * 5, s4 = r4 * 5;
		uint h0 = 0, h1 = 0, h2 = 0, h3 = 0, h4 = 0;
		Span<byte> b = stackalloc byte[17];

		for(int iPos = 0; iPos < msg.Length; iPos += 16)
		{
			int n = Math.Min(16, msg.Length - iPos);
			b.Clear();
			msg.Slice(iPos, n).CopyTo(b);
			uint hibit = n == 16 ? 1u << 24 : 0;
			if(n < 16) b[n] = 1;

			h0 += U(b, 0) & M; h1 += (U(b, 3) >> 2) & M; h2 += (U(b, 6) >> 4) & M;
			h3 += (U(b, 9) >> 6) & M; h4 += (U(b, 12) >> 8) | hibit;

			ulong d0 = (ulong)h0 * r0 + (ulong)h1 * s4 + (ulong)h2 * s3 + (ulong)h3 * s2 + (ulong)h4 * s1;
			ulong d1 = (ulong)h0 * r1 + (ulong)h1 * r0 + (ulong)h2 * s4 + (ulong)h3 * s3 + (ulong)h4 * s2;
			ulong d2 = (ulong)h0 * r2 + (ulong)h1 * r1 + (ulong)h2 * r0 + (ulong)h3 * s4 + (ulong)h4 * s3;
			ulong d3 = (ulong)h0 * r3 + (ulong)h1 * r2 + (ulong)h2 * r1 + (ulong)h3 * r0 + (ulong)h4 * s4;
			ulong d4 = (ulong)h0 * r4 + (ulong)h1 * r3 + (ulong)h2 * r2 + (ulong)h3 * r1 + (ulong)h4 * r0;

			ulong c = d0 >> 26; h0 = (uint)d0 & M;
			d1 += c; c = d1 >> 26; h1 = (uint)d1 & M;
			d2 += c; c = d2 >> 26; h2 = (uint)d2 & M;
			d3 += c; c = d3 >> 26; h3 = (uint)d3 & M;
			d4 += c; c = d4 >> 26; h4 = (uint)d4 & M;
			h0 += (uint)c * 5; c = h0 >> 26; h0 &= M;
			h1 += (uint)c;
		}
		CryptographicOperations.ZeroMemory(b);

		uint cc = h1 >> 26; h1 &= M;
		h2 += cc; cc = h2 >> 26; h2 &= M;
		h3 += cc; cc = h3 >> 26; h3 &= M;
		h4 += cc; cc = h4 >> 26; h4 &= M;
		h0 += cc * 5; cc = h0 >> 26; h0 &= M;
		h1 += cc;

		// h - p, chosen if it doesn't go below zero
		uint g0 = h0 + 5; cc = g0 >> 26; g0 &= M;
		uint g1 = h1 + cc; cc = g1 >> 26; g1 &= M;
		uint g2 = h2 + cc; cc = g2 >> 26; g2 &= M;
		uint g3 = h3 + cc; cc = g3 >> 26; g3 &= M;
		uint g4 = h4 + cc - (1u << 26);
		uint mask = (g4 >> 31) - 1;
		g0 &= mask; g1 &= mask; g2 &= mask; g3 &= mask; g4 &= mask;
		mask = ~mask;
		h0 = (h0 & mask) | g0; h1 = (h1 & mask) | g1; h2 = (h2 & mask) | g2; h3 = (h3 & mask) | g3; h4 = (h4 & mask) | g4;

		h0 = h0 | (h1 << 26);
		h1 = (h1 >> 6) | (h2 << 20);
		h2 = (h2 >> 12) | (h3 << 14);
		h3 = (h3 >> 18) | (h4 << 8);

		ulong f = (ulong)h0 + U(key, 16); BinaryPrimitives.WriteUInt32LittleEndian(tag, (uint)f);
		f = (ulong)h1 + U(key, 20) + (f >> 32); BinaryPrimitives.WriteUInt32LittleEndian(tag[4..], (uint)f);
		f = (ulong)h2 + U(key, 24) + (f >> 32); BinaryPrimitives.WriteUInt32LittleEndian(tag[8..], (uint)f);
		f = (ulong)h3 + U(key, 28) + (f >> 32); BinaryPrimitives.WriteUInt32LittleEndian(tag[12..], (uint)f);
	}
}
