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
	if(pipe == p) pipe = null;
	p.Dispose();
}

try
{
	while(await BrowserPipe.ReadAsync(stdin, cts.Token) is byte[] pb)
	{
		pipe ??= await ConnectAsync();
		if(pipe == null) continue;
		try { await BrowserPipe.WriteAsync(pipe, pb, cts.Token); }
		catch(IOException)
		{
			// Lockwren went away; try once more with a new connection
			pipe.Dispose();
			pipe = await ConnectAsync();
			if(pipe != null) try { await BrowserPipe.WriteAsync(pipe, pb, cts.Token); } catch(IOException) { }
		}
	}
}
catch(InvalidDataException) { }
cts.Cancel();
pipe?.Dispose();
