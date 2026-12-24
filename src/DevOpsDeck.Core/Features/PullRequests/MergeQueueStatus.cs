using System.Globalization;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// A merge queue's latest status on a pull request: the one with the highest id in the profile's
/// <c>mergeQueue.statusContext</c> (<c>genre/name</c>, such as <c>release-train/position</c>), read with the profile's
/// <c>mergeQueue.statuses</c> (<see cref="MergeQueueReader"/>). The text itself is always kept and shown as posted.
/// </summary>
public static class MergeQueueStatus
{
    /// <summary>
    /// The queue's latest status on the pull request, read; <see cref="MergeQueueStatusKind.NoStatus"/> when the queue has
    /// posted none; null only when no status context is configured.
    /// </summary>
    public static MergeQueuePlace? Find(IReadOnlyList<GitPullRequestStatus> statuses, MergeQueueSettings? settings) => Find(statuses, settings, out _);

    /// <summary>As above, with the entry of <c>mergeQueue.statuses</c> that fits (its place in the list), or null when none does.</summary>
    internal static MergeQueuePlace? Find(IReadOnlyList<GitPullRequestStatus> statuses, MergeQueueSettings? settings, out int? entry)
    {
        entry = null;
        ArgumentNullException.ThrowIfNull(statuses);
        if (settings is null || Split(settings.StatusContext) is not (var genre, var name))
        {
            return null;
        }

        var latest = statuses.Where(s => Matches(s.Context, genre, name)).MaxBy(s => s.Id);
        if (latest is null || latest.State is GitStatusState.NotSet or GitStatusState.NotApplicable or GitStatusState.Unknown)
        {
            return settings.IsJoinedByAutoComplete ? NoStatus : NoStatus with { IsJoiningUnsaid = true };
        }

        (var place, entry) = MergeQueueReader.For(settings).Read(latest.State, latest.Description);
        return place with
        {
            IsFailed = latest.State is GitStatusState.Failed or GitStatusState.Error,
            IsSucceeded = latest.State == GitStatusState.Succeeded,
            Since = latest.CreationDate,
            RunUrl = string.IsNullOrWhiteSpace(latest.TargetUrl) ? null : latest.TargetUrl,
            IterationId = latest.IterationId,
            IsJoiningUnsaid = !settings.IsJoinedByAutoComplete,
        };
    }

    /// <summary>The fact for a pull request the queue has posted nothing on.</summary>
    public static MergeQueuePlace NoStatus { get; } = new(null, string.Empty, false) { Kind = MergeQueueStatusKind.NoStatus };

    /// <summary>The fact for a pull request whose statuses could not be read.</summary>
    public static MergeQueuePlace NotRead { get; } = new(null, string.Empty, false) { Kind = MergeQueueStatusKind.NotRead, ReadFailed = true };

    /// <summary>Whether <paramref name="labels"/> holds the priority label (compared without case); false without one.</summary>
    public static bool HasLabel(IEnumerable<string>? labels, string? priorityLabel) =>
        labels is not null && !string.IsNullOrWhiteSpace(priorityLabel)
        && labels.Any(l => string.Equals(l.Trim(), priorityLabel.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The id of the priority label among <paramref name="labels"/> (active, compared without case); null without one.</summary>
    public static string? LabelId(IEnumerable<WebApiTagDefinition>? labels, string? priorityLabel) =>
        labels is null || string.IsNullOrWhiteSpace(priorityLabel)
            ? null
            : labels.FirstOrDefault(l => l.Active && !string.IsNullOrWhiteSpace(l.Id)
                && string.Equals(l.Name?.Trim(), priorityLabel.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;

    /// <summary>A status's state in words, for a queue status without a description.</summary>
    public static string DescribeState(GitStatusState state) => state switch
    {
        GitStatusState.Pending => "pending",
        GitStatusState.Succeeded => "succeeded",
        GitStatusState.PartiallySucceeded => "partially succeeded",
        GitStatusState.Failed => "failed",
        GitStatusState.Error => "error",
        _ => "unknown",
    };

    /// <summary>Whether <paramref name="context"/> is the queue's status context.</summary>
    public static bool IsQueueContext(GitStatusContext? context, string? statusContext) =>
        Split(statusContext) is (var genre, var name) && Matches(context, genre, name);

    /// <summary>The ordinal of a place: 1st, 2nd, 3rd, 4th, 11th, 21st.</summary>
    public static string Ordinal(int place)
    {
        var suffix = (place % 100) is 11 or 12 or 13 ? "th" : (place % 10) switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        };
        return place.ToString(CultureInfo.InvariantCulture) + suffix;
    }

    // "release-train/position" → ("release-train", "position"); a context without a slash has no genre.
    private static (string Genre, string Name)? Split(string? statusContext)
    {
        var context = statusContext?.Trim();
        if (string.IsNullOrEmpty(context))
        {
            return null;
        }

        var slash = context.LastIndexOf('/');
        return slash < 0 ? (string.Empty, context) : (context[..slash], context[(slash + 1)..]);
    }

    private static bool Matches(GitStatusContext? context, string genre, string name) =>
        context is not null
        && string.Equals(context.Genre ?? string.Empty, genre, StringComparison.OrdinalIgnoreCase)
        && string.Equals(context.Name ?? string.Empty, name, StringComparison.OrdinalIgnoreCase);
}
