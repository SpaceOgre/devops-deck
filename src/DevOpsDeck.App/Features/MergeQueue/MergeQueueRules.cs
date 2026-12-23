using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>One pull request in the merge queue, as the page shows it.</summary>
/// <param name="PullRequest">The pull request, as the pull request slice read it (with its statuses, not its details).</param>
/// <param name="Queue">Where it stands in the queue (<see cref="MergeQueueState.Of"/>).</param>
/// <param name="HasPriorityLabel">It carries the profile's priority label (what Make and Remove priority change).</param>
public sealed record MergeQueueEntry(PullRequestSnapshot PullRequest, MergeQueueState Queue, bool HasPriorityLabel)
{
    /// <summary>Priority: the label is on it, or the queue's own text says so.</summary>
    public bool IsPriority => HasPriorityLabel || Queue.IsPriority;
}

/// <summary>One queue (a repository's target branch), in the order the page shows it.</summary>
/// <param name="Key">The group's identity: <c>orders-api → main</c>.</param>
/// <param name="Title">Its header.</param>
/// <param name="Entries">Its pull requests in queue order; empty for a queue known from earlier that holds nothing now.</param>
public sealed record MergeQueueGroup(string Key, string Title, IReadOnlyList<MergeQueueEntry> Entries)
{
    /// <summary>The queue's repository and branch.</summary>
    public required MergeQueueName Name { get; init; }
}

/// <summary>A queue's name: a repository and a target branch (without <c>refs/heads/</c>).</summary>
public sealed record MergeQueueName(string Repository, string Branch)
{
    /// <summary><c>orders-api → main</c>: the group's key and header (compared ignoring case).</summary>
    public string Key => $"{Repository} → {Branch}";

    /// <summary>The queue <paramref name="pr"/> is in.</summary>
    public static MergeQueueName Of(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return new(pr.Repository, pr.TargetBranch);
    }
}

/// <summary>
/// The merge queue page's rules, on the pull request slice's <see cref="MergeQueueState"/>: which pull requests are in
/// the queue (active, published, auto-complete set), the queues there are, their order, priority, and how a row says
/// what the queue is doing. A queue is one repository's target branch, with places of its own, so the page groups by
/// them. A pull request without auto-complete, such as one the queue removed, is not on the page (its row
/// on the Pull requests page shows the removal).
/// </summary>
public static partial class MergeQueueRules
{
    /// <summary>
    /// What the page covers, under its toolbar: <c>All repositories in Sample Project · 8 queued of 21 active pull requests
    /// in 4 repositories</c>. At the read's cap (<paramref name="capped"/>) the count is of the newest ones only (<c>8
    /// queued among the newest 300 active pull requests, in 12 repositories</c>). Without what the read looked at (a queue
    /// cached before), only the queued count. With <paramref name="staleSince"/> (the last refresh failed) the line says the
    /// counts are from the last good read.
    /// </summary>
    public static string ScopeText(string project, int queued, PullRequestsLookedAt? lookedAt, bool capped = false, string? staleSince = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var text = $"All repositories in {project} · {WordText.Count(queued, "queued", "queued")}";
        text = lookedAt is not { } read
            ? text
            : capped
                ? $"{text} among the newest {WordText.Count(read.PullRequests, "active pull request", "active pull requests")}, in {WordText.Count(read.Repositories, "repository", "repositories")}"
                : $"{text} of {WordText.Count(read.PullRequests, "active pull request", "active pull requests")} in {WordText.Count(read.Repositories, "repository", "repositories")}";
        return Stale(staleSince) + text;
    }

    /// <summary>
    /// The page's text when nothing is queued in any repository: what was looked at, that none of it is in a queue (a draft
    /// or a pull request without auto-complete is not), and what the page lists. How one joins is said only when the profile states it
    /// (<paramref name="isJoinedByAutoComplete"/>). <paramref name="capped"/> and <paramref name="staleSince"/> as in
    /// <see cref="ScopeText"/>.
    /// </summary>
    public static string EmptyText(string project, bool isJoinedByAutoComplete, PullRequestsLookedAt? lookedAt, bool capped = false, string? staleSince = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var looked = lookedAt is { } read
            ? capped
                ? $": none of its newest {WordText.Count(read.PullRequests, "active pull request", "active pull requests")} is in a queue (older ones are not looked at)"
                : $": none of its {WordText.Count(read.PullRequests, "active pull request", "active pull requests")} is in a queue"
            : string.Empty;
        return $"{Stale(staleSince)}Nothing is queued in any repository of {project}{looked}. "
            + (isJoinedByAutoComplete
                ? "A published pull request joins the queue of its repository and target branch when auto-complete is set on it."
                : "The page lists published pull requests with auto-complete set, by repository and target branch.");
    }

    // The prefix for counts from the last good read: "As read at 09:41 (the last refresh failed): ".
    private static string Stale(string? since) => since is null ? string.Empty : $"As read at {since} (the last refresh failed): ";

    /// <summary>A known queue's line when it holds nothing now, after it held something since the app connected.</summary>
    public const string QueueEmptyText = "Empty: nothing in this queue now.";

    /// <summary>
    /// The chosen queue's line when nothing has been seen in it since the app connected: it may be gone (a renamed
    /// repository, a deleted branch), which the queue's read cannot tell.
    /// </summary>
    public const string QueueNotSeenText = "Nothing seen in this queue since the app connected; it is shown because you chose it. If its repository or branch is gone, forget it.";

    /// <summary>The line when the profile does not say what the queue's texts mean (<c>mergeQueue.statuses</c>).</summary>
    public const string NotDescribedText =
        "The team profile does not say what the queue's texts mean, so they show as posted, without a place.";

    /// <summary>The line when filtering hides every pull request in the queues shown.</summary>
    public const string NoMatchText = "No pull request in the queue matches the filter.";

    /// <summary>
    /// The line when one queue is chosen and others hold pull requests: <c>5 more queued in 2 other queues: choose All
    /// queues to see them.</c>; null when none are out of sight.
    /// </summary>
    public static string? HiddenText(int pullRequests, int queues) => pullRequests <= 0
        ? null
        : $"{WordText.Count(pullRequests, "more pull request", "more pull requests")} queued in {WordText.Count(queues, "other queue", "other queues")}: choose All queues to see them.";

    /// <summary>
    /// Whether <paramref name="entry"/> matches the filter (empty matches everything). A queue's name as the header shows
    /// it (<c>orders-api → main</c>, or with <c>-></c>) matches the pull requests in that queue; a word starting with
    /// <c>!</c> or <c>#</c> matches the id only (a lone <c>!</c> is left out); every other word must be in the repository,
    /// target branch, title, id or author. Words are split on any white space and compared ignoring case and accents
    /// (<c>Bjork</c> finds <c>Björk</c>), which the Pull requests page's text filter does not do (it ignores case
    /// only).
    /// </summary>
    public static bool Matches(MergeQueueEntry entry, string? text)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var pr = entry.PullRequest;
        var id = pr.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var key = Fold(QueueKey(pr));
        var queueMissed = false;
        var rest = QueueNamePattern().Replace(text.Replace("->", "→", StringComparison.Ordinal), m =>
        {
            queueMissed |= !key.Contains(Fold($"{m.Groups["repo"].Value} → {m.Groups["branch"].Value}"), StringComparison.Ordinal);
            return " ";
        });
        if (queueMissed)
        {
            return false;
        }

        var haystack = Fold(string.Join('\n', pr.Repository, pr.TargetBranch, pr.Title, id, pr.Author));
        foreach (var word in rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (word[0] is '!' or '#')
            {
                var bare = word.TrimStart('!', '#');
                if (bare.Length > 0 && !id.Contains(bare, StringComparison.Ordinal))
                {
                    return false;
                }
            }
            else if (word != "→" && !haystack.Contains(Fold(word), StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // Lower case without accents: "Björk" → "bjork".
    private static string Fold(string text)
    {
        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var kept = new System.Text.StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                kept.Append(char.ToLowerInvariant(c));
            }
        }

        return kept.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    // A queue's name in the filter: "orders-api → main" (white space around the arrow optional).
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<repo>\S+)\s*→\s*(?<branch>\S+)")]
    private static partial System.Text.RegularExpressions.Regex QueueNamePattern();

    /// <summary>Every pull request in the queue, with its priority label from <paramref name="priorityLabel"/>.</summary>
    public static IReadOnlyList<MergeQueueEntry> Entries(IEnumerable<PullRequestSnapshot> pullRequests, string? priorityLabel)
    {
        ArgumentNullException.ThrowIfNull(pullRequests);
        return [.. pullRequests
            .DistinctBy(pr => pr.Id)
            .Select(pr => (Pr: pr, View: MergeQueueState.Of(pr)))
            .Where(p => p.View is { IsInQueue: true })
            .Select(p => new MergeQueueEntry(p.Pr, p.View!, p.View!.Status.HasPriorityLabel ?? HasLabel(p.Pr, priorityLabel)))];
    }

    /// <summary>
    /// The groups: one per repository and target branch (by repository, then branch, ignoring case), each in queue order,
    /// with an empty group for each of <paramref name="known"/> that holds nothing now (a queue seen earlier, or chosen).
    /// </summary>
    public static IReadOnlyList<MergeQueueGroup> Groups(IReadOnlyList<MergeQueueEntry> entries, IEnumerable<MergeQueueName>? known = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var queues = entries
            .GroupBy(e => QueueKey(e.PullRequest), StringComparer.OrdinalIgnoreCase)
            .Select(g => new MergeQueueGroup(g.Key, g.Key, Order(g)) { Name = MergeQueueName.Of(g.First().PullRequest) })
            .ToList();
        foreach (var name in known ?? [])
        {
            if (!queues.Any(q => string.Equals(q.Key, name.Key, StringComparison.OrdinalIgnoreCase)))
            {
                queues.Add(new MergeQueueGroup(name.Key, name.Key, []) { Name = name });
            }
        }

        return [.. queues
            .OrderBy(g => g.Name.Repository, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Name.Branch, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The placed ones by place (1st first); then the rest, priority first, then
    /// by when they joined the queue, then by id.
    /// </summary>
    public static IReadOnlyList<MergeQueueEntry> Order(IEnumerable<MergeQueueEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return [.. entries
            .OrderBy(e => e.Queue.Place is null)
            .ThenBy(e => e.Queue.Place ?? int.MaxValue)
            .ThenBy(e => e.IsPriority ? 0 : 1)
            .ThenBy(e => Joined(e) ?? DateTimeOffset.MaxValue)
            .ThenBy(e => e.PullRequest.Id)];
    }

    /// <summary>
    /// When it joined the queue, for the order and the age: the last time auto-complete was set (its thread), else its
    /// creation date (<see cref="AgeToolTip"/> says which).
    /// </summary>
    public static DateTimeOffset? Joined(MergeQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Queue.Status.Joined ?? entry.PullRequest.CreatedAt;
    }

    /// <summary>A queue's name: <c>orders-api → main</c>.</summary>
    public static string QueueKey(PullRequestSnapshot pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return $"{pr.Repository} → {pr.TargetBranch}";
    }

    /// <summary>Whether <paramref name="pr"/>'s tags hold <paramref name="label"/> (ignoring case); false without a label or tags.</summary>
    public static bool HasLabel(PullRequestSnapshot pr, string? label)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return MergeQueueStatus.HasLabel(pr.Tags, label);
    }

    /// <summary>The place column: <c>1st</c>, or a dash without one.</summary>
    public static string PlaceText(MergeQueueState queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        return queue.Place is { } place ? MergeQueueStatus.Ordinal(place) : "–";
    }

    /// <summary>What the queue is doing, as it wrote it with a capital: <c>Inspection under way</c>.</summary>
    public static string Activity(MergeQueueState queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        var text = queue.Activity.Trim();
        return text.Length == 0 ? "In the queue" : WordText.Capital(text);
    }

    /// <summary>The row's dot, from the badge's tone.</summary>
    public static StatusKind Status(MergeQueueState queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        return queue.Tone switch
        {
            BadgeTone.Succeeded => StatusKind.Succeeded,
            BadgeTone.Running => StatusKind.Running,
            BadgeTone.Failed => StatusKind.Failed,
            BadgeTone.Waiting => StatusKind.Waiting,
            _ => StatusKind.Neutral,
        };
    }

    /// <summary>How long it has been in the queue (<c>2h</c>), from when it joined; empty when unknown.</summary>
    public static string Age(MergeQueueEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Joined(entry) is { } joined ? TimeText.Age(joined, now) : string.Empty;
    }

    /// <summary>The age's tooltip: since when it is in the queue, and since when the queue's status says what it says.</summary>
    public static string AgeToolTip(MergeQueueEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var parts = new List<string>();
        if (Joined(entry) is { } joined)
        {
            parts.Add(entry.Queue.Status.Joined is null
                ? $"Opened {TimeText.Ago(joined, now)} (when auto-complete was set is not known)"
                : $"Auto-complete was last set {TimeText.Ago(joined, now)}");
        }

        if (entry.Queue.Status.Since is { } since)
        {
            parts.Add($"The queue's status has said this since {TimeText.Ago(since, now)}");
        }

        return string.Join(". ", parts) + ".";
    }

    /// <summary>The row's tooltip: the full title, then what the queue says.</summary>
    public static string ToolTip(MergeQueueEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var priority = entry.IsPriority && !entry.Queue.Status.IsPriority ? " Priority (label)." : string.Empty;
        return $"{entry.PullRequest.Title}\n{entry.Queue.Describe(now).TrimEnd('.')}.{priority}";
    }
}
