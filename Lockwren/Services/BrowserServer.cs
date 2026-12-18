using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Lockwren.BrowserProxy;

namespace Lockwren.Services;

/// <summary>
/// Listens on the current user's pipe for browsers (through lockwren-proxy)
/// and answers with the protocol, on the UI thread. Each message is handled
/// as it comes, so a question on screen for one doesn't hold up the others.
/// </summary>
internal sealed class BrowserServer : IDisposable
{
	private readonly BrowserProtocol m_protocol;
	private readonly CancellationTokenSource m_cts = new();
	private readonly List<Connection> m_connections = new();

	private sealed class Connection
	{
		public required NamedPipeServerStream Pipe;
		public readonly SemaphoreSlim WriteLock = new(1, 1);
	}

	public BrowserServer(BrowserProtocol protocol) { m_protocol = protocol; }

	/// <summary>Null if started, or why not (another Lockwren is listening).</summary>
	public string? Start()
	{
		NamedPipeServerStream p;
		try { p = NewPipe(true); }
		catch(IOException) { return "Another Lockwren is already connected to your browsers."; }
		catch(UnauthorizedAccessException) { return "Another program is using Lockwren's browser connection."; }
		_ = ListenAsync(p);
		return null;
	}

	// The first instance claims the name, so a second Lockwren can't listen too
	private static NamedPipeServerStream NewPipe(bool bFirst = false) => new(BrowserPipe.Name, PipeDirection.InOut,
		NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
		PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly |
		(bFirst && OperatingSystem.IsWindows() ? PipeOptions.FirstPipeInstance : PipeOptions.None));

	private async Task ListenAsync(NamedPipeServerStream p)
	{
		while(!m_cts.IsCancellationRequested)
		{
			try { await p.WaitForConnectionAsync(m_cts.Token); }
			catch(Exception ex) when(ex is OperationCanceledException or IOException or ObjectDisposedException) { p.Dispose(); return; }
			var c = new Connection { Pipe = p };
			lock(m_connections) m_connections.Add(c);
			_ = ServeAsync(c);
			try { p = NewPipe(); }
			catch(IOException) { return; }
		}
	}

	private async Task ServeAsync(Connection c)
	{
		try
		{
			while(await BrowserPipe.ReadAsync(c.Pipe, m_cts.Token) is byte[] pb)
				_ = AnswerAsync(c, pb);
		}
		catch(Exception ex) when(ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
		lock(m_connections) m_connections.Remove(c);
		c.Pipe.Dispose();
	}

	private async Task AnswerAsync(Connection c, byte[] pb)
	{
		JsonObject? req;
		try { req = JsonNode.Parse(pb) as JsonObject; }
		catch(JsonException) { return; }
		if(req == null) return;
		JsonObject? reply = await Dispatcher.UIThread.InvokeAsync(() => m_protocol.HandleAsync(req));
		if(reply != null) await SendAsync(c, reply);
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
