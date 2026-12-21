using Avalonia;
using Avalonia.Media;
using KeePassLib;
using Lockwren.Services;
using static Lockwren.Services.Lang;

namespace Lockwren.ViewModels;

public enum NavKind { Header, All, Group, Expiring, Weak, Reused, RecycleBin, Database }

public sealed class NavItem : ObservableObject
{
	private int m_nCount;

	public NavKind Kind { get; }
	public string Label { get; }
	public PwGroup? Group { get; }

	/// <summary>What screen readers say for the item, and what typing in the
	/// list finds.</summary>
	public override string ToString() => Detail != null ? Label + ", " + Detail : Label;
	public Geometry? Icon { get; }
	public Thickness Indent { get; }

	public bool IsHeader => Kind == NavKind.Header;
	public bool IsDatabase => Kind == NavKind.Database;
	public bool IsPlainRow => !IsHeader && !IsDatabase;
	public bool IsSelectable => Kind != NavKind.Header;
	public bool ShowCount => !IsHeader && m_nCount > 0;
	public bool IsAttention => Kind is NavKind.Expiring or NavKind.Weak or NavKind.Reused;
	/// <summary>Entries can be dragged onto groups and the recycle bin.</summary>
	public bool AcceptsDrop => Kind is NavKind.Group or NavKind.RecycleBin || (Kind == NavKind.Database && Slot?.IsOpen == true);

	/// <summary>A database's section in the sidebar, when several are open.</summary>
	public DatabaseSlot? Slot { get; init; }
	/// <summary>The database a group or recycle bin row belongs to.</summary>
	public DatabaseViewModel? Owner { get; init; }
	/// <summary>A database row's second line, such as "Locked".</summary>
	public string? Detail { get; init; }
	public bool HasDetail => Detail != null;
	public bool IsExpanded => Slot?.IsExpanded != false;
	public bool CanExpand => IsDatabase && Slot?.IsOpen == true;
	public Geometry ExpandIcon => IsExpanded ? Icons.ChevronDown : Icons.ChevronRight;
	/// <summary>What the fold button says, for screen readers and as its tip.</summary>
	public string ExpandLabel => IsExpanded ? T("Hide groups in {0}", Label) : T("Show groups in {0}", Label);

	private bool m_bDropTarget;
	public bool IsDropTarget
	{
		get => m_bDropTarget;
		set => Set(ref m_bDropTarget, value);
	}

	public int Count
	{
		get => m_nCount;
		set { if(Set(ref m_nCount, value)) Raise(nameof(ShowCount)); }
	}

	public NavItem(NavKind k, string strLabel, Geometry? icon = null, PwGroup? pg = null, int nDepth = 0)
	{
		Kind = k;
		Label = strLabel;
		Icon = icon;
		Group = pg;
		Indent = new Thickness(nDepth * 16, 0, 0, 0);
	}
}
