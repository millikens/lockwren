using System.Globalization;
using System.Text;
using KeePassLib;
using static Lockwren.Services.Lang;

namespace Lockwren.Services;

[Flags]
public enum AtMods { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

public enum AtKey
{
	Tab, Enter, Space, Backspace, Delete, Insert, Escape, Home, End, PageUp, PageDown, Up, Down, Left, Right,
	F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12, F13, F14, F15, F16
}

public enum AtKind { Text, Field, Key, Char, Delay, SetDelay }

/// <summary>One step of an auto-type sequence. Field steps name the field and
/// are read only when typed, so a password isn't held while waiting.</summary>
public sealed record AtAction(AtKind Kind, string Text = "", AtKey Key = AtKey.Tab, AtMods Mods = AtMods.None, int Value = 0);

/// <summary>
/// KeePass's auto-type sequences, such as {USERNAME}{TAB}{PASSWORD}{ENTER}.
/// Supported: field placeholders ({USERNAME}, {PASSWORD}, {TITLE}, {URL},
/// {NOTES}, {S:Name}, {TOTP}), keys with an optional count ({TAB 2}),
/// literal special characters ({+} {{} …), ~ for Enter, the modifiers + ^ %
/// for the next key or character, {CLEARFIELD} and {DELAY n} / {DELAY=n}.
/// Anything else is refused rather than typed as text.
/// </summary>
public static class AutoTypeSequence
{
	public const string Default = "{USERNAME}{TAB}{PASSWORD}{ENTER}";

	private static readonly Dictionary<string, AtKey> g_dKeys = new Dictionary<string, AtKey>(StringComparer.OrdinalIgnoreCase)
	{
		["TAB"] = AtKey.Tab, ["ENTER"] = AtKey.Enter, ["SPACE"] = AtKey.Space,
		["BS"] = AtKey.Backspace, ["BKSP"] = AtKey.Backspace, ["BACKSPACE"] = AtKey.Backspace,
		["DEL"] = AtKey.Delete, ["DELETE"] = AtKey.Delete, ["INS"] = AtKey.Insert, ["INSERT"] = AtKey.Insert,
		["ESC"] = AtKey.Escape, ["HOME"] = AtKey.Home, ["END"] = AtKey.End, ["PGUP"] = AtKey.PageUp, ["PGDN"] = AtKey.PageDown,
		["UP"] = AtKey.Up, ["DOWN"] = AtKey.Down, ["LEFT"] = AtKey.Left, ["RIGHT"] = AtKey.Right
	};

	private static readonly Dictionary<string, string> g_dFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["USERNAME"] = PwDefs.UserNameField, ["PASSWORD"] = PwDefs.PasswordField, ["TITLE"] = PwDefs.TitleField,
		["URL"] = PwDefs.UrlField, ["NOTES"] = PwDefs.NotesField
	};

	/// <summary>Longest a sequence may make Lockwren wait in all, and longest
	/// pause between keys: enough for slow pages, not a password typed
	/// minutes later into whatever is showing then.</summary>
	public const int MaxTotalDelayMs = 15000, MaxKeyDelayMs = 1000, MaxSteps = 2000;

	/// <summary>True for the standard username, Tab, password, Enter.</summary>
	public static bool IsDefault(string strSeq) =>
		string.Equals(strSeq.Trim(), Default, StringComparison.OrdinalIgnoreCase);

	/// <summary>Fields a sequence types that mustn't hold line breaks or other
	/// control characters: typed, those would press Enter or Tab, so a
	/// planted "password" could run a command.</summary>
	public static bool IsSingleLineField(string strField) =>
		strField is PwDefs.TitleField or PwDefs.UserNameField or PwDefs.PasswordField or PwDefs.UrlField;

	/// <summary>The sequence to use: the entry's, else its group's, else the default.</summary>
	public static string For(PwEntry pe)
	{
		string s = pe.AutoType.DefaultSequence;
		if(string.IsNullOrWhiteSpace(s)) s = pe.ParentGroup?.GetAutoTypeSequenceInherited() ?? string.Empty;
		return string.IsNullOrWhiteSpace(s) ? Default : s;
	}

	/// <summary>False if auto-type is switched off for the entry or its group.</summary>
	public static bool IsEnabled(PwEntry pe) =>
		pe.AutoType.Enabled && (pe.ParentGroup?.GetAutoTypeEnabledInherited() ?? true);

	/// <summary>The steps, or null with what's wrong.</summary>
	public static List<AtAction>? Parse(string strSeq, out string? strError)
	{
		strError = null;
		var l = new List<AtAction>();
		var sbText = new StringBuilder();
		AtMods mods = AtMods.None;
		int nTotalDelay = 0;

		void FlushText()
		{
			if(sbText.Length > 0) { l.Add(new AtAction(AtKind.Text, sbText.ToString())); sbText.Clear(); }
		}
		void AddChar(char c)
		{
			if(mods == AtMods.None) sbText.Append(c);
			else { FlushText(); l.Add(new AtAction(AtKind.Char, c.ToString(), Mods: mods)); mods = AtMods.None; }
		}

		for(int i = 0; i < strSeq.Length; ++i)
		{
			char c = strSeq[i];
			switch(c)
			{
				case '+': FlushText(); mods |= AtMods.Shift; continue;
				case '^': FlushText(); mods |= AtMods.Ctrl; continue;
				case '%': FlushText(); mods |= AtMods.Alt; continue;
				case '~': FlushText(); l.Add(new AtAction(AtKind.Key, Key: AtKey.Enter, Mods: mods)); mods = AtMods.None; continue;
				case '(' or ')' or '[' or ']':
					strError = T("The sequence uses “{0}”, which Lockwren can't type yet. Write {1} to type it as a character.", c, "{" + c + "}");
					return null;
				case '}': strError = T("The sequence has a “{0}” without a matching “{1}”. Write {2} to type it.", "}", "{", "{}}"); return null;
				case '{': break;
				default: AddChar(c); continue;
			}

			int iEnd = strSeq.IndexOf('}', i + 2); // {}} is a literal }
			if(iEnd < 0) { strError = T("The sequence has a “{0}” that isn't closed.", "{"); return null; }
			string strInner = strSeq.Substring(i + 1, iEnd - i - 1);
			i = iEnd;

			if(strInner.Length == 1 && "+^%~(){}[]".Contains(strInner[0])) { AddChar(strInner[0]); continue; }

			FlushText();
			if(strInner.StartsWith("S:", StringComparison.OrdinalIgnoreCase))
			{
				if(mods != AtMods.None) { strError = T("Modifiers can't be used with a field."); return null; }
				// A passkey's private key and ids are never typed anywhere
				if(Passkey.IsPasskeyField(strInner[2..].Trim())) { strError = T("A passkey can't be typed."); return null; }
				l.Add(new AtAction(AtKind.Field, strInner[2..]));
				continue;
			}
			if(g_dFields.TryGetValue(strInner, out string? strField) || strInner.Equals("TOTP", StringComparison.OrdinalIgnoreCase) ||
				strInner.Equals("TIMEOTP", StringComparison.OrdinalIgnoreCase))
			{
				if(mods != AtMods.None) { strError = T("Modifiers can't be used with a field."); return null; }
				l.Add(new AtAction(AtKind.Field, strField ?? "{TOTP}"));
				continue;
			}
			if(strInner.Equals("CLEARFIELD", StringComparison.OrdinalIgnoreCase))
			{
				l.Add(new AtAction(AtKind.Key, Key: AtKey.Home));
				l.Add(new AtAction(AtKind.Key, Key: AtKey.End, Mods: AtMods.Shift));
				l.Add(new AtAction(AtKind.Key, Key: AtKey.Delete));
				continue;
			}

			string[] v = strInner.Split(new[] { ' ', '=' }, 2, StringSplitOptions.TrimEntries);
			if(v[0].Equals("DELAY", StringComparison.OrdinalIgnoreCase))
			{
				if(v.Length < 2 || !int.TryParse(v[1], NumberStyles.None, CultureInfo.InvariantCulture, out int ms) || ms > 60000)
				{
					strError = T("“{0}” needs a delay in milliseconds, up to 60000.", "{" + strInner + "}");
					return null;
				}
				bool bSet = strInner.Contains('=');
				if(bSet && ms > MaxKeyDelayMs)
				{
					strError = N(MaxKeyDelayMs, "“{1}” sets a pause between keys longer than {0} millisecond.",
						"“{1}” sets a pause between keys longer than {0} milliseconds.", "{" + strInner + "}");
					return null;
				}
				if(!bSet && (nTotalDelay += ms) > MaxTotalDelayMs)
				{
					strError = N(MaxTotalDelayMs / 1000, "The sequence's delays add up to more than {0} second.",
						"The sequence's delays add up to more than {0} seconds.");
					return null;
				}
				l.Add(new AtAction(bSet ? AtKind.SetDelay : AtKind.Delay, Value: ms));
				continue;
			}

			int nRepeat = 1;
			if(v.Length == 2 && !strInner.Contains('='))
			{
				if(!int.TryParse(v[1], NumberStyles.None, CultureInfo.InvariantCulture, out nRepeat) || nRepeat < 1 || nRepeat > 100)
				{
					strError = T("“{0}” has a count that isn't between 1 and 100.", "{" + strInner + "}");
					return null;
				}
			}
			AtKey? key = g_dKeys.TryGetValue(v[0], out AtKey k) ? k :
				v[0].Length is 2 or 3 && (v[0][0] is 'F' or 'f') && int.TryParse(v[0][1..], out int nF) && nF is >= 1 and <= 16
					? AtKey.F1 + (nF - 1) : null;
			if(key == null)
			{
				strError = T("The sequence uses {0}, which Lockwren can't type yet.", "{" + strInner + "}");
				return null;
			}
			for(int r = 0; r < nRepeat; ++r) l.Add(new AtAction(AtKind.Key, Key: key.Value, Mods: mods));
			mods = AtMods.None;
		}
		FlushText();
		if(mods != AtMods.None) { strError = T("The sequence ends with a modifier (+, ^ or %) that has nothing to apply to."); return null; }
		if(l.Count > MaxSteps) { strError = T("The sequence is too long."); return null; }
		return l;
	}

	/// <summary>A field step's value, read now; the caller clears the array.
	/// Empty if the entry hasn't got the field.</summary>
	public static char[] ReadField(PwEntry pe, string strField)
	{
		if(strField == "{TOTP}")
		{
			TotpSettings? s = Totp.FromEntry(pe);
			if(s == null) return Array.Empty<char>();
			try { return Totp.Generate(s).ToCharArray(); }
			finally { s.Clear(); }
		}
		return pe.Strings.Get(strField) is KeePassLib.Security.ProtectedString ps ? ps.ReadChars() : Array.Empty<char>();
	}
}
