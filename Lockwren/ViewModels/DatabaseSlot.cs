using KeePassLib;
using static Lockwren.Services.Lang;

namespace Lockwren.ViewModels;

/// <summary>How a database in the sidebar is: open, waiting to be
/// unlocked, or not opened by the saved password it was meant to open with.</summary>
public enum SlotState { Open, Locked, Failed }

/// <summary>One database in the window: the first one opened, or one
/// opened beside it. A locked one has a place in the sidebar but nothing
/// read from its file.</summary>
public sealed class DatabaseSlot
{
	public string FilePath { get; }
	public DatabaseViewModel? Vm { get; internal set; }

	/// <summary>The AutoOpen entry, in the first database, that opens this one.</summary>
	public PwEntry? AutoOpenEntry { get; internal set; }

	/// <summary>Why the saved password didn't open it, or null.</summary>
	public string? Problem { get; internal set; }

	/// <summary>Shown with its groups, or folded to one line.</summary>
	public bool IsExpanded { get; set; } = true;

	public SlotState State => Vm != null ? SlotState.Open : Problem != null ? SlotState.Failed : SlotState.Locked;
	public bool IsOpen => Vm != null;

	public DatabaseSlot(string strPath, DatabaseViewModel? vm = null)
	{
		FilePath = strPath;
		Vm = vm;
	}

	/// <summary>The database's own name, or its file's without the extension.</summary>
	public string Name
	{
		get
		{
			if(Vm != null) return Vm.DatabaseName;
			string? strEntry = AutoOpenEntry?.Strings.ReadSafe(PwDefs.TitleField);
			return !string.IsNullOrWhiteSpace(strEntry) ? strEntry : Path.GetFileNameWithoutExtension(FilePath);
		}
	}

	/// <summary>The line under its name in the sidebar.</summary>
	public string? Detail(string strHomeName) => State switch
	{
		SlotState.Failed => T("Didn't open"),
		SlotState.Locked => T("Locked"),
		_ => AutoOpenEntry != null ? T("Opens with {0}", strHomeName) : null
	};

	public bool IsPath(string strPath) => SamePath(FilePath, strPath);

	public static bool SamePath(string a, string b)
	{
		try { a = Path.GetFullPath(a); b = Path.GetFullPath(b); }
		catch(Exception) { }
		return string.Equals(a, b, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
	}
}
