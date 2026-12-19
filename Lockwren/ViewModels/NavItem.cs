using Avalonia;
using Avalonia.Media;
using KeePassLib;

namespace Lockwren.ViewModels;

public enum NavKind { Header, All, Group, Expiring, Weak, Reused, RecycleBin }

public sealed class NavItem : ObservableObject
{
	private int m_nCount;

	public NavKind Kind { get; }
	public string Label { get; }
	public PwGroup? Group { get; }

	/// <summary>What screen readers say for the item, and what typing in the
	/// list finds.</summary>
	public override string ToString() => Label;
	public Geometry? Icon { get; }
	public Thickness Indent { get; }

	public bool IsHeader => Kind == NavKind.Header;
	public bool IsSelectable => Kind != NavKind.Header;
	public bool ShowCount => !IsHeader && m_nCount > 0;
	public bool IsAttention => Kind is NavKind.Expiring or NavKind.Weak or NavKind.Reused;
	/// <summary>Entries can be dragged onto groups and the recycle bin.</summary>
	public bool AcceptsDrop => Kind is NavKind.Group or NavKind.RecycleBin;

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
