using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Lockwren.BrowserProxy;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

/// <summary>
/// Listens on the current user's pipe for browsers (through lockwren-proxy)
/// and answers with the protocol, on the UI thread. Each message is handled
/// as it comes, so a question on screen for one doesn't hold up the others.
/// </summary>
internal sealed class BrowserServer : IDisposable
{
	// A browser profile uses one connection; a few browsers and profiles fit
	private const int MaxConnections = 16;
	// Requests one connection may have waiting for an answer at once
	private const int MaxInFlight = 8;
	// Once a message has begun, the rest has to come this soon
	private static readonly TimeSpan MessageTimeout = TimeSpan.FromSeconds(10);

	private readonly BrowserProtocol m_protocol;
	private readonly CancellationTokenSource m_cts = new();
	private readonly List<Connection> m_connections = new();

	private sealed class Connection
	{
		public required NamedPipeServerStream Pipe;
		public readonly SemaphoreSlim WriteLock = new(1, 1);
		public int InFlight;
	}

	public BrowserServer(BrowserProtocol protocol) { m_protocol = protocol; }

	/// <summary>Null if started, or why not (another Lockwren is listening).</summary>
	public string? Start()
	{
		// On macOS and Linux the pipe is a socket file, and a new listener
		// would quietly take it over from the Lockwren already there
		if(!OperatingSystem.IsWindows())
		{
			try
			{
				using var probe = new NamedPipeClientStream(".", BrowserPipe.Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
				probe.Connect(250);
				return T("Another Lockwren is already connected to your browsers.");
			}
			catch(UnauthorizedAccessException) { return T("Another program is using Lockwren's browser connection."); }
			catch(Exception ex) when(ex is TimeoutException or IOException or System.Net.Sockets.SocketException) { } // No one there, or a file left over
		}

		NamedPipeServerStream p;
		try { p = NewPipe(true); }
		catch(IOException) { return T("Another Lockwren is already connected to your browsers."); }
		catch(UnauthorizedAccessException) { return T("Another program is using Lockwren's browser connection."); }
		_ = ListenAsync(p);
		return null;
	}

	// The first instance claims the name, so a second Lockwren can't listen too
	private static NamedPipeServerStream NewPipe(bool bFirst = false)
	{
		if(OperatingSystem.IsWindows())
		{
			// Only this user, and only from this computer: the pipe is
			// refused to network logons, even the user's own
			SecurityIdentifier sidUser = WindowsIdentity.GetCurrent().User!;
			var sec = new PipeSecurity();
			sec.SetOwner(sidUser);
			sec.AddAccessRule(new PipeAccessRule(sidUser, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
			sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
			return NamedPipeServerStreamAcl.Create(BrowserPipe.Name, PipeDirection.InOut,
				NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
				PipeOptions.Asynchronous | (bFirst ? PipeOptions.FirstPipeInstance : PipeOptions.None), 0, 0, sec);
		}
		return new(BrowserPipe.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
			PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
	}

	private async Task ListenAsync(NamedPipeServerStream? p)
	{
		int nFailures = 0;
		while(p != null && !m_cts.IsCancellationRequested)
		{
			try { await p.WaitForConnectionAsync(m_cts.Token); }
			catch(OperationCanceledException) { break; }
			catch(Exception ex) when(ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
			{
				// A client that went away mid-connect, or the like: listen again
				p.Dispose();
				p = await NewPipeAfterAsync(++nFailures);
				continue;
			}
			nFailures = 0;

			Connection c = new() { Pipe = p };
			bool bFull;
			lock(m_connections)
			{
				bFull = m_connections.Count >= MaxConnections;
				if(!bFull) m_connections.Add(c);
			}
			if(bFull) p.Dispose();
			else _ = ServeAsync(c);

			p = await NewPipeAfterAsync(0);
		}
		p?.Dispose();
	}

	/// <summary>A new pipe instance, waiting longer after each failure; null
	/// once stopped.</summary>
	private async Task<NamedPipeServerStream?> NewPipeAfterAsync(int nFailures)
	{
		for(;;)
		{
			if(nFailures > 0)
			{
				try { await Task.Delay(Math.Min(30000, 100 << Math.Min(nFailures, 9)), m_cts.Token); }
				catch(OperationCanceledException) { return null; }
			}
			if(m_cts.IsCancellationRequested) return null;
			try { return NewPipe(); }
			catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { ++nFailures; }
		}
	}

	private async Task ServeAsync(Connection c)
	{
		try
		{
			while(await BrowserPipe.ReadAsync(c.Pipe, m_cts.Token, MessageTimeout) is byte[] pb)
			{
				if(Interlocked.Increment(ref c.InFlight) > MaxInFlight)
				{
					Interlocked.Decrement(ref c.InFlight);
					continue; // Too many at once: dropped
				}
				_ = AnswerAsync(c, pb);
			}
		}
		catch(Exception ex) when(ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
		lock(m_connections) m_connections.Remove(c);
		c.Pipe.Dispose();
		// Its sessions end with it
		try { await Dispatcher.UIThread.InvokeAsync(() => m_protocol.Disconnected(c)); }
		catch(TaskCanceledException) { }
	}

	private async Task AnswerAsync(Connection c, byte[] pb)
	{
		try
		{
			JsonObject? req;
			try { req = JsonNode.Parse(pb) as JsonObject; }
			catch(JsonException) { return; }
			if(req == null) return;
			JsonObject? reply = await Dispatcher.UIThread.InvokeAsync(() => m_protocol.HandleAsync(req, c));
			if(reply != null) await SendAsync(c, reply);
		}
		catch(TaskCanceledException) { }
		finally { Interlocked.Decrement(ref c.InFlight); }
	}

	private async Task SendAsync(Connection c, JsonObject o)
	{
		byte[] pb = Encoding.UTF8.GetBytes(o.ToJsonString());
		try
		{
			await c.WriteLock.WaitAsync(m_cts.Token);
			try { await BrowserPipe.WriteAsync(c.Pipe, pb, m_cts.Token); }
			finally { c.WriteLock.Release(); }
		}
		catch(Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException) { }
	}

	/// <summary>Tells every connected browser the database locked or unlocked.</summary>
	public void Broadcast(JsonObject o)
	{
		Connection[] v;
		lock(m_connections) v = m_connections.ToArray();
		foreach(Connection c in v) _ = SendAsync(c, (JsonObject)o.DeepClone());
	}

	public void Dispose()
	{
		m_cts.Cancel();
		lock(m_connections) { foreach(Connection c in m_connections) c.Pipe.Dispose(); m_connections.Clear(); }
	}
}
