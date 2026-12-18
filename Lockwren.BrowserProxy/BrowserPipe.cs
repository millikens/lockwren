using System.Buffers.Binary;
using System.IO.Pipes;

namespace Lockwren.BrowserProxy;

/// <summary>
/// Messages between the proxy and Lockwren: a 4-byte little-endian length,
/// then that many bytes of UTF-8 JSON, as browsers frame native messages.
/// The pipe is the current user's only (on Windows a named pipe, elsewhere a
/// socket in the user's temp folder).
/// </summary>
internal static class BrowserPipe
{
	public const int MaxMessage = 1024 * 1024; // As browsers allow towards the app

	/// <summary>The tests set LOCKWREN_BROWSER_PIPE, to stay clear of a running Lockwren.</summary>
	public static string Name => Environment.GetEnvironmentVariable("LOCKWREN_BROWSER_PIPE") is { Length: > 0 } s
		? s : "lockwren-browser-" + Environment.UserName;

	/// <summary>Null at the end of the stream.</summary>
	public static async Task<byte[]?> ReadAsync(Stream s, CancellationToken ct = default)
	{
		var pbLen = new byte[4];
		if(!await ReadAllAsync(s, pbLen, ct)) return null;
		int n = BinaryPrimitives.ReadInt32LittleEndian(pbLen);
		if(n < 0 || n > MaxMessage) throw new InvalidDataException("Message too long.");
		var pb = new byte[n];
		return await ReadAllAsync(s, pb, ct) ? pb : null;
	}

	public static async Task WriteAsync(Stream s, byte[] pb, CancellationToken ct = default)
	{
		var v = new byte[4 + pb.Length];
		BinaryPrimitives.WriteInt32LittleEndian(v, pb.Length);
		pb.CopyTo(v, 4);
		await s.WriteAsync(v, ct);
		await s.FlushAsync(ct);
	}

	private static async Task<bool> ReadAllAsync(Stream s, byte[] pb, CancellationToken ct)
	{
		int i = 0;
		while(i < pb.Length)
		{
			int n = await s.ReadAsync(pb.AsMemory(i), ct);
			if(n == 0) return false;
			i += n;
		}
		return true;
	}

	public static NamedPipeClientStream Client() =>
		new(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
