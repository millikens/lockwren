using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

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

	/// <summary>The tests set LOCKWREN_BROWSER_PIPE, to stay clear of a running
	/// Lockwren; only a test name is taken from it. Otherwise the name holds
	/// the user's SID, which unlike the user name can't be shared or reused.</summary>
	public static string Name => Environment.GetEnvironmentVariable("LOCKWREN_BROWSER_PIPE") is { Length: > 0 and <= 64 } s
		&& s.StartsWith("lockwren-test-", StringComparison.Ordinal) && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
		? s : "lockwren-browser-" + UserId();

	private static string UserId()
	{
		if(OperatingSystem.IsWindows())
		{
			using WindowsIdentity id = WindowsIdentity.GetCurrent();
			if(id.User != null) return id.User.Value;
		}
		return ShortUserName(Environment.UserName);
	}

	/// <summary>Elsewhere the pipe is a socket in the temp folder, and its
	/// path can be 104 bytes at most. On macOS that folder's path is long
	/// already (about 60 bytes), so a long user name goes in as a hash.</summary>
	internal static string ShortUserName(string strUser) =>
		Encoding.UTF8.GetByteCount(strUser) <= 20 ? strUser :
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(strUser)))[..20];

	/// <summary>Null at the end of the stream. Waits as long as it takes for
	/// a message to start; once it has, the rest has to come within
	/// tsBody, if given.</summary>
	public static async Task<byte[]?> ReadAsync(Stream s, CancellationToken ct = default, TimeSpan? tsBody = null)
	{
		var pbLen = new byte[4];
		if(!await ReadAllAsync(s, pbLen, 0, 1, ct)) return null;
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		if(tsBody != null) cts.CancelAfter(tsBody.Value);
		try
		{
			if(!await ReadAllAsync(s, pbLen, 1, 4, cts.Token)) return null;
			int n = BinaryPrimitives.ReadInt32LittleEndian(pbLen);
			if(n < 0 || n > MaxMessage) throw new InvalidDataException("Message too long.");
			var pb = new byte[n];
			return await ReadAllAsync(s, pb, 0, n, cts.Token) ? pb : null;
		}
		catch(OperationCanceledException) when(!ct.IsCancellationRequested)
		{
			throw new InvalidDataException("Message too slow.");
		}
	}

	public static async Task WriteAsync(Stream s, byte[] pb, CancellationToken ct = default)
	{
		var v = new byte[4 + pb.Length];
		BinaryPrimitives.WriteInt32LittleEndian(v, pb.Length);
		pb.CopyTo(v, 4);
		await s.WriteAsync(v, ct);
		await s.FlushAsync(ct);
	}

	/// <summary>Fills pb from i up to nEnd; false if the stream ended first.</summary>
	private static async Task<bool> ReadAllAsync(Stream s, byte[] pb, int i, int nEnd, CancellationToken ct)
	{
		while(i < nEnd)
		{
			int n = await s.ReadAsync(pb.AsMemory(i, nEnd - i), ct);
			if(n == 0) return false;
			i += n;
		}
		return true;
	}

	/// <summary>Connects to Lockwren's pipe, which must belong to this user.
	/// Identification only: Lockwren may see who connects, but can't act as
	/// the proxy's user.</summary>
	public static async Task<NamedPipeClientStream> ConnectAsync(int msTimeout, CancellationToken ct)
	{
		// On Windows, .NET's CurrentUserOnly compares the pipe's owner with the
		// token's default owner, which for a full administrator (UAC off, or
		// the built-in Administrator) is the Administrators group. Lockwren
		// owns its pipe as the user, so the owner is checked here instead.
		var p = new NamedPipeClientStream(".", Name, PipeDirection.InOut,
			PipeOptions.Asynchronous | (OperatingSystem.IsWindows() ? PipeOptions.None : PipeOptions.CurrentUserOnly),
			TokenImpersonationLevel.Identification);
		try
		{
			await p.ConnectAsync(msTimeout, ct);
			if(OperatingSystem.IsWindows()) CheckOwner(p);
			return p;
		}
		catch
		{
			p.Dispose();
			throw;
		}
	}

	[SupportedOSPlatform("windows")]
	private static void CheckOwner(NamedPipeClientStream p)
	{
		using WindowsIdentity id = WindowsIdentity.GetCurrent();
		if(id.User == null || p.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier sid || !sid.Equals(id.User))
			throw new UnauthorizedAccessException("Lockwren's browser pipe belongs to another user.");
	}
}
