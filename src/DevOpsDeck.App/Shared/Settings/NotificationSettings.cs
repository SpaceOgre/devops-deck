using DevOpsDeck.App.Shared.Notifications;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Which text a notification shows: toasts show on the lock screen, and titles can name customers or unreleased work.</summary>
public enum NotificationTextMode
{
    /// <summary>Titles: "!4821 Key the retry budget by tenant · billing-web" (the default).</summary>
    Titles,

    /// <summary>Ids only: "!4821 · billing-web".</summary>
    IdsOnly,
}

/// <summary>Which kinds notify once notifications are on: the five personal kinds, all on by default.</summary>
public sealed record NotificationKindSettings(
    bool ReviewRequested = true,
    bool MyPullRequestActivity = true,
    bool MyRunFailed = true,
    bool ApprovalWaiting = true,
    bool WorkItemAssigned = true)
{
    public static NotificationKindSettings Default { get; } = new();

    public bool IsOn(NotificationKind kind) => kind switch
    {
        NotificationKind.ReviewRequested => ReviewRequested,
        NotificationKind.MyPullRequestActivity => MyPullRequestActivity,
        NotificationKind.MyRunFailed => MyRunFailed,
        NotificationKind.ApprovalWaiting => ApprovalWaiting,
        NotificationKind.WorkItemAssigned => WorkItemAssigned,
        _ => false,
    };

    public NotificationKindSettings With(NotificationKind kind, bool on) => kind switch
    {
        NotificationKind.ReviewRequested => this with { ReviewRequested = on },
        NotificationKind.MyPullRequestActivity => this with { MyPullRequestActivity = on },
        NotificationKind.MyRunFailed => this with { MyRunFailed = on },
        NotificationKind.ApprovalWaiting => this with { ApprovalWaiting = on },
        NotificationKind.WorkItemAssigned => this with { WorkItemAssigned = on },
        _ => this,
    };
}

/// <summary>
/// The Notifications page's choices, saved per user in <c>settings.json</c> as <c>notifications</c> (never in a profile).
/// Off until the user turns it on. What was already notified is not here: it is per connection in <c>snapshots.db</c>.
/// </summary>
/// <param name="Enabled">The master switch.</param>
/// <param name="Kinds">Each kind's switch; null (an older file, or never changed): all five on.</param>
/// <param name="Text">Titles or ids only.</param>
public sealed record NotificationSettings(bool Enabled = false, NotificationKindSettings? Kinds = null, NotificationTextMode Text = NotificationTextMode.Titles)
{
    public static NotificationSettings Default { get; } = new();

    /// <summary>The kinds' switches: the saved ones, else <see cref="NotificationKindSettings.Default"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public NotificationKindSettings KindOptions => Kinds ?? NotificationKindSettings.Default;

    /// <summary>Whether <paramref name="kind"/> notifies: the master switch and its own are both on.</summary>
    public bool IsOn(NotificationKind kind) => Enabled && KindOptions.IsOn(kind);
}
