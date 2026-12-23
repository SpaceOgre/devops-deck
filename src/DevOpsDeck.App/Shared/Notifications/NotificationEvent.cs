using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shared.Notifications;

/// <summary>What a notification says: its title line and its body line.</summary>
/// <param name="Title">The first line (<c>Review requested</c>).</param>
/// <param name="Body">The second line (<c>!4821 Key the retry budget by tenant · billing-web</c>).</param>
public sealed record NotificationText(string Title, string Body);

/// <summary>
/// Something worth telling the user, found by a slice's rule in a fresh value of one of its lists. It carries both forms
/// of its text, because which one shows is the user's setting (<see cref="Settings.NotificationTextMode"/>): toasts show
/// on the lock screen, and titles can name customers or unreleased work. Neither form ever holds comment text, branch
/// names, addresses or email addresses.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Key">
/// The event's own stable key (<c>review:4821</c>), what a native notification is tagged with, so a later one of the same
/// thing replaces it. What was already notified is remembered by the rule's present keys (<see cref="NotificationResult"/>).
/// </param>
/// <param name="Item">What a click opens beside the page; null for a summary.</param>
/// <param name="WithTitles">The text with titles.</param>
/// <param name="IdsOnly">The text with ids only.</param>
/// <param name="At">When it happened, as the item says (a comment's time, a run's finish), else when it was found.</param>
public sealed record NotificationEvent(
    NotificationKind Kind,
    string Key,
    ItemRef? Item,
    NotificationText WithTitles,
    NotificationText IdsOnly,
    DateTimeOffset At)
{
    /// <summary>The page a click opens when there is no item (a summary): a registered page key.</summary>
    public string? PageKey { get; init; }

    /// <summary>How many events it stands for: 1, or a summary's count.</summary>
    public int Count { get; init; } = 1;
}

/// <summary>What a rule gets besides the list: who is signed in, the time, and what was already notified.</summary>
/// <param name="Me">The signed-in user's id, or null when not known yet.</param>
/// <param name="Now">The time of the check.</param>
/// <param name="IsSeen">Whether a key was already recorded for this connection and kind.</param>
public sealed record NotificationContext(Guid? Me, DateTimeOffset Now, Func<string, bool> IsSeen)
{
    /// <summary>
    /// How old an event may be by its own time and still notify: older ones are recorded as seen without a word (after
    /// the app was off for a while, what happened yesterday is not news).
    /// </summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    /// <summary>Whether something that happened at <paramref name="at"/> is recent enough to notify; true when unknown.</summary>
    public bool IsRecent(DateTimeOffset? at) => at is not { } time || Now - time <= MaxAge;
}

/// <summary>What a rule found in one fresh value.</summary>
/// <param name="Present">
/// Every key the value holds now, notified or not: the memory records them all, so each is notified at most once and a
/// first check (the baseline) knows everything that already exists.
/// </param>
/// <param name="Events">The events to notify: keys not seen before, recent, and not the user's own doing.</param>
public sealed record NotificationResult(IReadOnlyList<string> Present, IReadOnlyList<NotificationEvent> Events)
{
    public static NotificationResult None { get; } = new([], []);
}
