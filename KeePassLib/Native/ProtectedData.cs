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

// Replaces the System.Security.Cryptography.ProtectedData NuGet package for
// Lockwren.KeePassLib, so the cross-platform build needs no external packages.
// It has the same names and behaviour as that package, so KeePassLib's
// callers are unchanged: Windows DPAPI (crypt32.dll) on Windows, and
// PlatformNotSupportedException elsewhere (where CryptoUtil
// .IsProtectedDataSupported then reports false, exactly as before).
// The WinForms build (KeePassLib_N11) does not compile this file; it gets
// the same types from the Windows Desktop framework.

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace System.Security.Cryptography
{
	public enum DataProtectionScope
	{
		CurrentUser = 0,
		LocalMachine = 1
	}

	public static class ProtectedData
	{
		private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;
		private const uint CRYPTPROTECT_LOCAL_MACHINE = 0x4;

		public static byte[] Protect(byte[] userData, byte[] optionalEntropy,
			DataProtectionScope scope)
		{
			if(userData == null) throw new ArgumentNullException("userData");
			return Transform(userData, optionalEntropy, scope, true);
		}

		public static byte[] Unprotect(byte[] encryptedData, byte[] optionalEntropy,
			DataProtectionScope scope)
		{
			if(encryptedData == null) throw new ArgumentNullException("encryptedData");
			return Transform(encryptedData, optionalEntropy, scope, false);
		}

		private static byte[] Transform(byte[] pbIn, byte[] pbEntropy,
			DataProtectionScope scope, bool bProtect)
		{
			if(!OperatingSystem.IsWindows())
				throw new PlatformNotSupportedException();

			uint uFlags = CRYPTPROTECT_UI_FORBIDDEN;
			if(scope == DataProtectionScope.LocalMachine)
				uFlags |= CRYPTPROTECT_LOCAL_MACHINE;

			GCHandle hIn = GCHandle.Alloc(pbIn, GCHandleType.Pinned);
			GCHandle hEnt = default(GCHandle);
			DATA_BLOB bOut = default(DATA_BLOB);
			try
			{
				DATA_BLOB bIn = new DATA_BLOB((uint)pbIn.Length,
					hIn.AddrOfPinnedObject());

				DATA_BLOB bEnt = default(DATA_BLOB);
				if(pbEntropy != null)
				{
					hEnt = GCHandle.Alloc(pbEntropy, GCHandleType.Pinned);
					bEnt = new DATA_BLOB((uint)pbEntropy.Length,
						hEnt.AddrOfPinnedObject());
				}

				bool bOK = (bProtect ?
					CryptProtectData(ref bIn, null, ref bEnt, IntPtr.Zero,
						IntPtr.Zero, uFlags, out bOut, pbEntropy != null) :
					CryptUnprotectData(ref bIn, IntPtr.Zero, ref bEnt,
						IntPtr.Zero, IntPtr.Zero, uFlags, out bOut,
						pbEntropy != null));
				if(!bOK) throw new CryptographicException(
					new Win32Exception(Marshal.GetLastPInvokeError()).Message);

				byte[] pbOut = new byte[bOut.cbData];
				if(bOut.cbData != 0)
					Marshal.Copy(bOut.pbData, pbOut, 0, pbOut.Length);
				return pbOut;
			}
			finally
			{
				if(bOut.pbData != IntPtr.Zero)
				{
					// Clear the native copy (it is plaintext when unprotecting)
					for(uint i = 0; i < bOut.cbData; ++i)
						Marshal.WriteByte(bOut.pbData, (int)i, 0);
					LocalFree(bOut.pbData);
				}
				if(hEnt.IsAllocated) hEnt.Free();
				hIn.Free();
			}
		}

		// The entropy blob is passed as a pointer that is null when there is
		// no entropy, as DPAPI distinguishes "no entropy" from "empty".
		private static bool CryptProtectData(ref DATA_BLOB pDataIn,
			string szDataDescr, ref DATA_BLOB pOptionalEntropy,
			IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
			out DATA_BLOB pDataOut, bool bHasEntropy)
		{
			if(bHasEntropy)
				return NativeProtect(ref pDataIn, szDataDescr, ref pOptionalEntropy,
					pvReserved, pPromptStruct, dwFlags, out pDataOut);
			return NativeProtectNoEnt(ref pDataIn, szDataDescr, IntPtr.Zero,
				pvReserved, pPromptStruct, dwFlags, out pDataOut);
		}

		private static bool CryptUnprotectData(ref DATA_BLOB pDataIn,
			IntPtr ppszDataDescr, ref DATA_BLOB pOptionalEntropy,
			IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
			out DATA_BLOB pDataOut, bool bHasEntropy)
		{
			if(bHasEntropy)
				return NativeUnprotect(ref pDataIn, ppszDataDescr, ref pOptionalEntropy,
					pvReserved, pPromptStruct, dwFlags, out pDataOut);
			return NativeUnprotectNoEnt(ref pDataIn, ppszDataDescr, IntPtr.Zero,
				pvReserved, pPromptStruct, dwFlags, out pDataOut);
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct DATA_BLOB
		{
			public uint cbData;
			public IntPtr pbData;

			public DATA_BLOB(uint cb, IntPtr pb) { cbData = cb; pbData = pb; }
		}

		[DllImport("crypt32.dll", EntryPoint = "CryptProtectData",
			CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool NativeProtect(ref DATA_BLOB pDataIn,
			string szDataDescr, ref DATA_BLOB pOptionalEntropy,
			IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
			out DATA_BLOB pDataOut);

		[DllImport("crypt32.dll", EntryPoint = "CryptProtectData",
			CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool NativeProtectNoEnt(ref DATA_BLOB pDataIn,
			string szDataDescr, IntPtr pOptionalEntropy,
			IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
			out DATA_BLOB pDataOut);

		[DllImport("crypt32.dll", EntryPoint = "CryptUnprotectData",
			CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool NativeUnprotect(ref DATA_BLOB pDataIn,
			IntPtr ppszDataDescr, ref DATA_BLOB pOptionalEntropy,
			IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
			out DATA_BLOB pDataOut);

		[DllImport("crypt32.dll", EntryPoint = "CryptUnprotectData",
			CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool NativeUnprotectNoEnt(ref DATA_BLOB pDataIn,
			IntPtr ppszDataDescr, IntPtr pOptionalEntropy,
			IntPtr pvReserved, IntPtr pPromptStruct, uint dwFlags,
			out DATA_BLOB pDataOut);

		[DllImport("kernel32.dll")]
		private static extern IntPtr LocalFree(IntPtr hMem);
	}
}
