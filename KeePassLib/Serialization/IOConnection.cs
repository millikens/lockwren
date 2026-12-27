/*
  KeePass Password Safe - The Open-Source Password Manager
  Copyright (C) 2003-2026 Dominik Reichl <dominik.reichl@t-online.de>

  This program is free software; you can redistribute it and/or modify
  it under the terms of the GNU General Public License as published by
  the Free Software Foundation; either version 2 of the License, or
  (at your option) any later version.

  This program is distributed in the hope that it will be useful,
  but WITHOUT ANY WARRANTY; without even the implied warranty of
  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
  GNU General Public License for more details.

  You should have received a copy of the GNU General Public License
  along with this program; if not, write to the Free Software
  Foundation, Inc., 51 Franklin St, Fifth Floor, Boston, MA  02110-1301  USA
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

using KeePassLib.Utility;

namespace KeePassLib.Serialization
{
	/// <summary>
	/// Lockwren: reads and writes files only. KeePass's code for HTTP, WebDAV
	/// and FTP has been removed; a web address is refused.
	/// </summary>
	public static class IOConnection
	{
		public static event EventHandler<IOAccessEventArgs> IOAccessPre;

		/// <summary>
		/// Throws if the path isn't a file's, such as a web address.
		/// </summary>
		private static void RequireLocalFile(IOConnectionInfo ioc)
		{
			if(!ioc.IsLocalFile())
				throw new NotSupportedException("Only files can be opened or saved, not web addresses.");
		}

		public static Stream OpenRead(IOConnectionInfo ioc)
		{
			RaiseIOAccessPreEvent(ioc, IOAccessType.Read);

			if(StrUtil.IsDataUri(ioc.Path))
			{
				byte[] pbData = StrUtil.DataUriToData(ioc.Path);
				if(pbData != null) return new MemoryStream(pbData, false);
			}

			RequireLocalFile(ioc);
			return OpenReadLocal(ioc);
		}

		private static Stream OpenReadLocal(IOConnectionInfo ioc)
		{
			return new FileStream(ioc.Path, FileMode.Open, FileAccess.Read,
				FileShare.Read);
		}

		public static Stream OpenWrite(IOConnectionInfo ioc)
		{
			if(ioc == null) { Debug.Assert(false); return null; }

			RaiseIOAccessPreEvent(ioc, IOAccessType.Write);

			RequireLocalFile(ioc);
			return OpenWriteLocal(ioc);
		}

		private static Stream OpenWriteLocal(IOConnectionInfo ioc)
		{
			return new FileStream(ioc.Path, FileMode.Create, FileAccess.Write,
				FileShare.None);
		}

		public static bool FileExists(IOConnectionInfo ioc)
		{
			return FileExists(ioc, false);
		}

		public static bool FileExists(IOConnectionInfo ioc, bool bThrowErrors)
		{
			if(ioc == null) { Debug.Assert(false); return false; }

			RaiseIOAccessPreEvent(ioc, IOAccessType.Exists);

			if(ioc.IsLocalFile()) return File.Exists(ioc.Path);

			if(bThrowErrors) RequireLocalFile(ioc);
			return false;
		}

		public static void DeleteFile(IOConnectionInfo ioc)
		{
			RaiseIOAccessPreEvent(ioc, IOAccessType.Delete);

			RequireLocalFile(ioc);
			File.Delete(ioc.Path);
		}

		/// <summary>
		/// Rename/move a file. The destination can be in a different
		/// directory/path.
		/// </summary>
		/// <param name="iocFrom">Source file path.</param>
		/// <param name="iocTo">Target file path.</param>
		public static void RenameFile(IOConnectionInfo iocFrom, IOConnectionInfo iocTo)
		{
			RaiseIOAccessPreEvent(iocFrom, iocTo, IOAccessType.Move);

			RequireLocalFile(iocFrom);
			RequireLocalFile(iocTo);
			File.Move(iocFrom.Path, iocTo.Path);
		}

		/// <summary>
		/// Copy only the data/content from one file to another (no metadata
		/// like attributes or ACLs).
		/// </summary>
		internal static void CopyData(IOConnectionInfo iocFrom, IOConnectionInfo iocTo)
		{
			if(iocFrom == null) throw new ArgumentNullException("iocFrom");
			if(iocTo == null) throw new ArgumentNullException("iocTo");

			// File.Copy copies attributes
			// try
			// {
			//	if(iocFrom.IsLocalFile() && iocTo.IsLocalFile())
			//	{
			//		// Do not try to copy an encrypted file;
			//		// https://sourceforge.net/p/keepass/discussion/329220/thread/9c9eb989/
			//		// https://msdn.microsoft.com/en-us/library/windows/desktop/aa363851.aspx
			//		if((long)(File.GetAttributes(iocFrom.Path) &
			//			FileAttributes.Encrypted) == 0)
			//		{
			//			RaiseIOAccessPreEvent(iocFrom, IOAccessType.Read);
			//			RaiseIOAccessPreEvent(iocTo, IOAccessType.Write);
			//			File.Copy(iocFrom.Path, iocTo.Path, true);
			//			return;
			//		}
			//	}
			// }
			// catch(Exception) { Debug.Assert(false); }

			using(Stream sFrom = OpenRead(iocFrom))
			{
				using(Stream sTo = OpenWrite(iocTo))
				{
					MemUtil.CopyStream(sFrom, sTo);
				}
			}
		}

		public static byte[] ReadFile(IOConnectionInfo ioc)
		{
			try
			{
				using(Stream s = OpenRead(ioc))
				{
					return MemUtil.Read(s);
				}
			}
			catch(Exception) { Debug.Assert(false); }

			return null;
		}

		private static void RaiseIOAccessPreEvent(IOConnectionInfo ioc, IOAccessType t)
		{
			RaiseIOAccessPreEvent(ioc, null, t);
		}

		private static void RaiseIOAccessPreEvent(IOConnectionInfo ioc,
			IOConnectionInfo ioc2, IOAccessType t)
		{
			if(ioc == null) { Debug.Assert(false); return; }
			// ioc2 may be null

			if(IOConnection.IOAccessPre != null)
			{
				IOConnectionInfo ioc2Lcl = ((ioc2 != null) ? ioc2.CloneDeep() : null);
				IOAccessEventArgs e = new IOAccessEventArgs(ioc.CloneDeep(), ioc2Lcl, t);
				IOConnection.IOAccessPre(null, e);
			}
		}
	}
}
