using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Lists;

/// <summary>
/// The base of a list's rows: the latest successful fetch applied to it, and why it is still shown when its list no longer
/// has it (<see cref="RowSelection{TRow}.Kept"/>).
/// </summary>
public abstract partial class FetchedRow : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdatedText))]
    [NotifyPropertyChangedFor(nameof(UpdatedToolTip))]
    [NotifyPropertyChangedFor(nameof(ReadAt))]
    public partial DateTimeOffset? FetchedAt { get; private set; }

    /// <summary>
    /// Why a kept row left its list (<c>Approved by you</c>), shown on the row; null on every other row. The selection sets
    /// it, and the slice that knows more says so.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKept))]
    [NotifyPropertyChangedFor(nameof(IsMuted))]
    public partial string? KeptReason { get; internal set; }

    public bool IsKept => KeptReason is not null;

    /// <summary>Whether the row's title is greyed: a kept row, and what a slice greys besides.</summary>
    public virtual bool IsMuted => IsKept;

    /// <summary>When it was read, for a pane's header: <c>10:30</c>; null before the first read.</summary>
    public string? ReadAt => FetchedAt is { } at ? TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : null;

    public string UpdatedText => TimeText.Status(FetchedAt, isRefreshing: false, TimeProvider.System);

    public string? UpdatedToolTip => FetchedAt is { } at
        ? $"Most recent fetch for this item: {at.ToLocalTime():g}. Sections may update separately."
        : null;

    public void RecordFetch(DateTimeOffset? fetchedAt)
    {
        if (fetchedAt is { } at && (FetchedAt is null || at > FetchedAt))
        {
            FetchedAt = at;
        }
    }
}
