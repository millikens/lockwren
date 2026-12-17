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


#if KeePassLibCore
using System;
using System.Diagnostics;
using System.Text;

namespace KeePassLib.Utility
{
	/// <summary>
	/// UI-free message service for the cross-platform library. The library
	/// only reports informational messages and non-fatal warnings; a UI
	/// shows them by handling <see cref="MessageShowing" />.
	/// </summary>
	public static class MessageService
	{
		public static string NewLine { get { return Environment.NewLine; } }

		public static string NewParagraph
		{
			get { return (Environment.NewLine + Environment.NewLine); }
		}

		public static event EventHandler<CoreMessageEventArgs> MessageShowing;

		public static void ShowInfo(params object[] vLines)
		{
			Raise(false, vLines);
		}

		public static void ShowWarning(params object[] vLines)
		{
			Raise(true, vLines);
		}

		private static void Raise(bool bWarning, object[] vLines)
		{
			StringBuilder sb = new StringBuilder();
			if(vLines != null)
			{
				foreach(object o in vLines)
				{
					if(o == null) continue;
					string str = ((o is Exception) ? ((Exception)o).Message : o.ToString());
					if(string.IsNullOrEmpty(str)) continue;
					if(sb.Length > 0) sb.Append(NewParagraph);
					sb.Append(str.Trim());
				}
			}

			string strText = sb.ToString();
			Debug.WriteLine((bWarning ? "Warning: " : "Info: ") + strText);

			EventHandler<CoreMessageEventArgs> h = MessageShowing;
			if(h != null) h(null, new CoreMessageEventArgs(strText, bWarning));
		}
	}

	public sealed class CoreMessageEventArgs : EventArgs
	{
		public string Text { get; private set; }
		public bool IsWarning { get; private set; }

		public CoreMessageEventArgs(string strText, bool bWarning)
		{
			this.Text = (strText ?? string.Empty);
			this.IsWarning = bWarning;
		}
	}

	/// <summary>
	/// The cross-platform library only runs on .NET, never on Mono, so no
	/// Mono workaround is ever required.
	/// </summary>
	public static class MonoWorkarounds
	{
		public static bool IsRequired() { return false; }

		public static bool IsRequired(uint uBugID) { return false; }

		public static void SetEnabled(uint uBugID, bool? obEnabled) { }
	}
}
#endif
