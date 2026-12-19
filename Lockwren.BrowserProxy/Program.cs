using System.IO.Pipes;
using Lockwren.BrowserProxy;

// The browser starts this with its extension's origin as the argument and
// talks over stdin/stdout. Each message goes on to Lockwren as it is.
//
// If Lockwren isn't running yet, the message is dropped (the extension
// reports that it can't connect) and Lockwren is looked for again on the
// next one. Once connected, this ends when Lockwren closes or restarts, as
// KeePassXC's proxy does: a new Lockwren doesn't know the browser's keys,
// and the extension only starts over (a new proxy, a new key exchange) when
// it sees its proxy stop.

Stream stdin = Console.OpenStandardInput();
Stream stdout = Console.OpenStandardOutput();
var outLock = new SemaphoreSlim(1, 1);
NamedPipeClientStream? pipe = null;

async Task PumpFromLockwrenAsync(NamedPipeClientStream p)
{
	try
	{
		while(await BrowserPipe.ReadAsync(p) is byte[] pb)
		{
			await outLock.WaitAsync();
			try { await BrowserPipe.WriteAsync(stdout, pb); }
			finally { outLock.Release(); }
		}
	}
	catch(Exception ex) when(ex is IOException or InvalidDataException or ObjectDisposedException) { }
	Environment.Exit(0); // Lockwren went away
}

try
{
	while(await BrowserPipe.ReadAsync(stdin) is byte[] pb)
	{
		if(pipe == null)
		{
			try { pipe = await BrowserPipe.ConnectAsync(500, CancellationToken.None); }
			catch(Exception ex) when(ex is TimeoutException or IOException or UnauthorizedAccessException) { continue; } // Not running: dropped
			_ = PumpFromLockwrenAsync(pipe);
		}
		try { await BrowserPipe.WriteAsync(pipe, pb); }
		catch(Exception ex) when(ex is IOException or ObjectDisposedException) { break; } // Lockwren went away
	}
}
catch(InvalidDataException) { }
pipe?.Dispose();
