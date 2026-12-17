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
  Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA 02110-1301 USA.
*/

#if NET
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace KeePassLib.Security
{
	// .NET Framework's System.Security.Cryptography.ProtectedMemory does not
	// exist in modern .NET. On Windows it is a thin wrapper around
	// CryptProtectMemory / CryptUnprotectMemory, so this calls those APIs
	// directly with identical semantics (in-place, length must be a multiple
	// of CRYPTPROTECTMEMORY_BLOCK_SIZE = 16). On other platforms it throws,
	// and ProtectedBinary falls back to its own in-memory encryption.
	internal enum MemoryProtectionScope
	{
		SameProcess = 0x00, // CRYPTPROTECTMEMORY_SAME_PROCESS
		CrossProcess = 0x01, // CRYPTPROTECTMEMORY_CROSS_PROCESS
		SameLogon = 0x02 // CRYPTPROTECTMEMORY_SAME_LOGON
	}

	internal static class ProtectedMemory
	{
		private const int BlockSize = 16; // CRYPTPROTECTMEMORY_BLOCK_SIZE

		[DllImport("Crypt32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool CryptProtectMemory(byte[] pDataIn,
			uint cbDataIn, uint dwFlags);

		[DllImport("Crypt32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool CryptUnprotectMemory(byte[] pDataIn,
			uint cbDataIn, uint dwFlags);

		private static void Check(byte[] pb)
		{
			if(pb == null) throw new ArgumentNullException("pb");
			if((pb.Length == 0) || ((pb.Length % BlockSize) != 0))
				throw new ArgumentException("Length must be a positive multiple of 16.", "pb");
			if(!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
		}

		// Blittable byte arrays are pinned (not copied) when marshaled,
		// so the encryption happens in place, as with .NET Framework
		public static void Protect(byte[] pb, MemoryProtectionScope s)
		{
			Check(pb);
			if(!CryptProtectMemory(pb, (uint)pb.Length, (uint)s))
				throw new Win32Exception(Marshal.GetLastWin32Error());
		}

		public static void Unprotect(byte[] pb, MemoryProtectionScope s)
		{
			Check(pb);
			if(!CryptUnprotectMemory(pb, (uint)pb.Length, (uint)s))
				throw new Win32Exception(Marshal.GetLastWin32Error());
		}
	}
}
#endif
