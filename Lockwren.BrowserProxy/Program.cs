using System.IO.Pipes;
using Lockwren.BrowserProxy;

// The browser starts this with its extension's origin as the argument and
// talks over stdin/stdout. Each message goes on to Lockwren as it is; if
// Lockwren isn't running, the message is dropped and the extension reports
// that it can't connect. Lockwren starting or restarting later is found on
// the next message.

Stream stdin = Console.OpenStandardInput();
Stream stdout = Console.OpenStandardOutput();
var outLock = new SemaphoreSlim(1, 1);
NamedPipeClientStream? pipe = null;
var cts = new CancellationTokenSource();

async Task<NamedPipeClientStream?> ConnectAsync()
{
	var p = BrowserPipe.Client();
	try { await p.ConnectAsync(500, cts.Token); }
	catch(Exception ex) when(ex is TimeoutException or IOException or UnauthorizedAccessException) { p.Dispose(); return null; }
	_ = PumpFromLockwrenAsync(p);
	return p;
}

async Task PumpFromLockwrenAsync(NamedPipeClientStream p)
{
	try
	{
		while(await BrowserPipe.ReadAsync(p, cts.Token) is byte[] pb)
		{
			await outLock.WaitAsync(cts.Token);
			try { await BrowserPipe.WriteAsync(stdout, pb, cts.Token); }
			finally { outLock.Release(); }
		}
	}
	catch(Exception ex) when(ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
	Interlocked.CompareExchange(ref pipe, null, p); // The main loop may have replaced it already
	p.Dispose();
}

try
{
	while(await BrowserPipe.ReadAsync(stdin, cts.Token) is byte[] pb)
	{
		// The pump clears pipe when Lockwren goes away, so work on a copy
		NamedPipeClientStream? p = Volatile.Read(ref pipe);
		if(p == null) { p = await ConnectAsync(); Volatile.Write(ref pipe, p); }
		if(p == null) continue;
		try { await BrowserPipe.WriteAsync(p, pb, cts.Token); }
		catch(Exception ex) when(ex is IOException or ObjectDisposedException)
		{
			// Lockwren went away; try once more with a new connection
			p.Dispose();
			p = await ConnectAsync();
			Volatile.Write(ref pipe, p);
			if(p != null) try { await BrowserPipe.WriteAsync(p, pb, cts.Token); } catch(Exception ex2) when(ex2 is IOException or ObjectDisposedException) { }
		}
	}
}
catch(InvalidDataException) { }
cts.Cancel();
Volatile.Read(ref pipe)?.Dispose();
