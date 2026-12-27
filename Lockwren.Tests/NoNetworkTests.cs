using System.Net;
using System.Net.Sockets;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Serialization;
using Lockwren.Services;

// Lockwren makes no network requests: a database or key file is a file
internal static partial class Program
{
	/// <summary>KeePass could open and save databases over HTTP and FTP.
	/// Lockwren refuses, and doesn't even connect: a server on this computer
	/// waits for a connection that must not come.</summary>
	private static Task WebAddressesRefused()
	{
		var server = new TcpListener(IPAddress.Loopback, 0);
		server.Start();
		try
		{
			int nPort = ((IPEndPoint)server.LocalEndpoint).Port;
			string strLocal = Create("noweb");
			foreach(string strScheme in new[] { "http", "https", "ftp", "HTTP", "file", "other" })
			{
				string strUrl = $"{strScheme}://127.0.0.1:{nPort}/team.kdbx";
				IOConnectionInfo ioc = IOConnectionInfo.FromPath(strUrl), iocLocal = IOConnectionInfo.FromPath(strLocal);

				Check(Refused(() => new PwDatabase().Open(ioc, Key(Master), null)), "opened " + strUrl);
				Check(Refused(() => _ = new KcpKeyFile(strUrl)), "key file " + strUrl);
				Check(Refused(() => IOConnection.OpenRead(ioc)) && Refused(() => IOConnection.OpenWrite(ioc)), "read or written " + strUrl);
				Check(Refused(() => IOConnection.DeleteFile(ioc)), "deleted " + strUrl);
				Check(Refused(() => IOConnection.RenameFile(ioc, iocLocal)) && Refused(() => IOConnection.RenameFile(iocLocal, ioc)), "renamed " + strUrl);
				Check(!IOConnection.FileExists(ioc) && Refused(() => IOConnection.FileExists(ioc, true)) && !ioc.CanProbablyAccess(), "found " + strUrl);

				PwDatabase pd = Open(strLocal);
				Check(Throws(() => pd.SaveAs(ioc, false, null)), "saved to " + strUrl);
				pd.Close();
			}
			Check(!server.Pending(), "something connected to the server");
			Check(File.Exists(strLocal), "the file is still there");
			Open(strLocal).Close();
		}
		finally { server.Stop(); }
		return Task.CompletedTask;

		// The library's own errors wrap or pass on the refusal
		static bool Refused(Action f)
		{
			try { f(); return false; }
			catch(Exception ex)
			{
				for(Exception? e = ex; e != null; e = e.InnerException) { if(e is NotSupportedException) return true; }
				throw;
			}
		}
	}

	/// <summary>The programs as built: nothing from System.Net but what's
	/// listed here, so new network code can't slip in unnoticed.</summary>
	private static Task NoNetworkCode()
	{
		string[] vAllowed =
		{
			"System.Net.Sockets.SocketException" // Named pipes on a Mac and Linux fail with it
		};
		foreach(string strFile in new[] { typeof(PwDatabase).Assembly.Location, typeof(AppSettings).Assembly.Location,
			Path.Combine(AppContext.BaseDirectory, "lockwren-proxy.dll") })
		{
			using FileStream fs = File.OpenRead(strFile);
			using var pe = new PEReader(fs);
			MetadataReader r = pe.GetMetadataReader();
			var l = r.TypeReferences.Select(h => r.GetTypeReference(h))
				.Select(t => r.GetString(t.Namespace) + "." + r.GetString(t.Name))
				.Where(s => s.StartsWith("System.Net.", StringComparison.Ordinal) && !vAllowed.Contains(s)).ToList();
			Check(l.Count == 0, Path.GetFileName(strFile) + " uses " + string.Join(", ", l));
		}
		return Task.CompletedTask;
	}
}
