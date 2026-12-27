using System.Security.Cryptography;
using Avalonia.Media;
using Lockwren.Services;
using KeePassLib;
using KeePassLib.Security;
using static Lockwren.Services.Lang;

namespace Lockwren.ViewModels;

/// <summary>Read-only snapshot of a <see cref="PwEntry" /> for lists.</summary>
public sealed class EntryItem
{
	private static readonly IBrush[] g_vAvatarBrushes =
	{
		Brush.Parse("#0F6CBD"), Brush.Parse("#0E7C66"), Brush.Parse("#6D28D9"),
		Brush.Parse("#C2410C"), Brush.Parse("#B91C1C"), Brush.Parse("#0369A1"),
		Brush.Parse("#4D7C0F"), Brush.Parse("#A21CAF")
	};

	public PwEntry Entry { get; }
	public bool IsRecycled { get; }

	public string Title { get; }
	public string UserName { get; }
	public string Url { get; }
	public string Host { get; }
	public string Notes { get; }
	public string Tags { get; }
	public string GroupPath { get; }
	public string Initial { get; }
	public IBrush AvatarBrush { get; }

	/// <summary>The entry's own icon, its website's logo or a plain icon that
	/// fits it, shown in place of the letter if there's one. Never stored in the database. Read when the row is first shown, not for every entry at once.</summary>
	public EntryIcon? Icon
	{
		get
		{
			if(!m_bIconRead && Owner != null) { m_icon = EntryIcon.For(Owner.Database, Entry, Title, Url); m_bIconRead = true; }
			return m_icon;
		}
	}
	private EntryIcon? m_icon;
	private bool m_bIconRead;
	public IImage? IconImage => Icon?.Image;
	public bool ShowInitial => Icon == null;
	public IBrush AvatarBackground => Icon?.Background ?? AvatarBrush;
	public DateTime Modified { get; }
	public string ModifiedText { get; }
	public bool HasPassword { get; }
	public uint StrengthBits { get; }
	public bool IsExpired { get; }
	public bool IsExpiringSoon { get; }
	public string? ExpiryText { get; }
	public bool IsReused { get; set; }

	/// <summary>The database the entry is in.</summary>
	public DatabaseViewModel? Owner { get; internal set; }

	/// <summary>The database's name, shown in the list when more than one is open.</summary>
	public string? DatabaseLabel { get; internal set; }
	public bool ShowDatabaseLabel => DatabaseLabel != null;

	/// <summary>Equal for equal passwords. Only set while the list is being
	/// built, to find reused passwords.</summary>
	internal string? PasswordTag { get; set; }

	public bool IsWeak => HasPassword && StrengthBits < PasswordStrength.WeakBelowBits;
	public bool NeedsAttention => IsExpiringSoon || IsExpired;
	public string ListDetail => ExpiryText != null && (IsExpired || IsExpiringSoon) ? ExpiryText : ModifiedText;
	public string StrengthText => PasswordStrength.ShortLabel(StrengthBits);
	public string DisplayHost => Host.Length > 0 ? Host : "—";
	public string DisplayUserName => UserName.Length > 0 ? UserName : " ";

	/// <summary>What screen readers say for the item, and what typing in the
	/// list finds: its name, or without one its username or website.</summary>
	// What a screen reader says for the row: with its database while several are open
	public override string ToString() => ShowDatabaseLabel ? Name + ", " + DatabaseLabel : Name;
	private string Name => Title.Length > 0 ? Title : UserName.Length > 0 ? UserName : Url;

	public EntryItem(PwEntry pe, bool bRecycled, DateTime dtNowUtc)
	{
		Entry = pe;
		IsRecycled = bRecycled;

		Title = pe.Strings.ReadSafe(PwDefs.TitleField);
		if(Title.Length == 0) Title = T("(no title)");
		UserName = pe.Strings.ReadSafe(PwDefs.UserNameField);
		Url = pe.Strings.ReadSafe(PwDefs.UrlField);
		Notes = pe.Strings.ReadSafe(PwDefs.NotesField);
		Tags = string.Join(", ", pe.Tags);
		Host = GetHost(Url);
		GroupPath = pe.ParentGroup?.GetFullPath(" · ", false) ?? string.Empty;

		char ch = Title.FirstOrDefault(char.IsLetterOrDigit);
		Initial = ch == default ? "?" : char.ToUpperInvariant(ch).ToString();
		AvatarBrush = g_vAvatarBrushes[(uint)StableHash(Title) % (uint)g_vAvatarBrushes.Length];

		Modified = pe.LastModificationTime;
		ModifiedText = FriendlyDate(Modified.ToLocalTime());

		ProtectedString ps = pe.Strings.GetSafe(PwDefs.PasswordField);
		HasPassword = !ps.IsEmpty;
		if(HasPassword)
		{
			byte[] pb = ps.ReadUtf8();
			try
			{
				StrengthBits = KeePassLib.Cryptography.QualityEstimation.EstimatePasswordBits(pb);
				PasswordTag = Secrets.CompareTag(pb);
			}
			finally { CryptographicOperations.ZeroMemory(pb); }
		}

		if(pe.Expires)
		{
			DateTime dtExp = pe.ExpiryTime;
			double dDays = (dtExp - dtNowUtc).TotalDays;
			IsExpired = dDays <= 0;
			IsExpiringSoon = !IsExpired && dDays <= 14;
			if(IsExpired)
			{
				// Whole sentences, not "Expired " + FriendlyDate
				DateTime dtLocal = dtExp.ToLocalTime(), dToday = DateTime.Today;
				if(dtLocal.Date == dToday) ExpiryText = T("Expired today");
				else if(dtLocal.Date == dToday.AddDays(-1)) ExpiryText = T("Expired yesterday");
				else ExpiryText = T("Expired {0}", FriendlyDate(dtLocal));
			}
			else if(IsExpiringSoon)
			{
				int n = Math.Max(1, (int)Math.Ceiling(dDays));
				ExpiryText = n == 1 ? T("Expires tomorrow") : N(n, "Expires in {0} day", "Expires in {0} days");
			}
			else ExpiryText = T("Expires {0}", ShortDate(dtExp.ToLocalTime()));
		}
	}

	public static IBrush AvatarBrushFor(string strTitle) =>
		g_vAvatarBrushes[(uint)StableHash(strTitle.Length > 0 ? strTitle : T("(no title)")) % (uint)g_vAvatarBrushes.Length];

	public static string GetHost(string strUrl)
	{
		if(string.IsNullOrWhiteSpace(strUrl)) return string.Empty;
		string s = strUrl.Trim();
		if(!s.Contains("://")) s = "https://" + s;
		if(!Uri.TryCreate(s, UriKind.Absolute, out Uri? u) || string.IsNullOrEmpty(u.Host))
			return strUrl.Trim();
		return u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
	}

	public static string FriendlyDate(DateTime dtLocal)
	{
		DateTime dToday = DateTime.Today;
		if(dtLocal.Date == dToday) return T("Today");
		if(dtLocal.Date == dToday.AddDays(-1)) return T("Yesterday");
		return ShortDate(dtLocal, dtLocal.Year != dToday.Year);
	}

	public bool Matches(string strTerm)
	{
		StringComparison c = StringComparison.CurrentCultureIgnoreCase;
		return Title.Contains(strTerm, c) || UserName.Contains(strTerm, c) ||
			Url.Contains(strTerm, c) || Notes.Contains(strTerm, c) ||
			Tags.Contains(strTerm, c) || GroupPath.Contains(strTerm, c);
	}

	private static int StableHash(string s)
	{
		unchecked
		{
			int h = 17;
			foreach(char c in s) h = h * 31 + char.ToUpperInvariant(c);
			return h & 0x7FFFFFFF;
		}
	}
}
