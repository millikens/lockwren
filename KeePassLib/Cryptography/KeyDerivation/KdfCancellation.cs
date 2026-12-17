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
using System.Threading;

namespace KeePassLib.Cryptography.KeyDerivation
{
	/// <summary>
	/// Cooperative cancellation for key derivation on modern .NET, where
	/// <c>Thread.Abort</c> is not supported. A thread that runs a KDF
	/// sets <see cref="Current" /> before starting; the built-in KDF
	/// engines poll it and throw <see cref="OperationCanceledException" />.
	/// The token is per thread, so <c>KdfEngine.Transform</c> (which
	/// plugins implement) keeps its signature.
	/// </summary>
	internal static class KdfCancellation
	{
		[ThreadStatic]
		private static CancellationToken t_ct;

		public static CancellationToken Current
		{
			get { return t_ct; }
			set { t_ct = value; }
		}
	}
}
#endif
