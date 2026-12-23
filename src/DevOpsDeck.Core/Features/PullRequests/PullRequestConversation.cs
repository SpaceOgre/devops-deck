using System.Globalization;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>One vote someone cast, from Azure DevOps's own note of it.</summary>
/// <param name="VoterId">Who voted (their identity id).</param>
/// <param name="At">When.</param>
public sealed record ReviewVote(string VoterId, DateTimeOffset At);

/// <summary>The threads of one read with the votes Azure DevOps noted among them (the notes themselves are not listed).</summary>
public sealed class PullRequestThreads(IList<PullRequestThread> threads, IReadOnlyList<ReviewVote> votes)
    : System.Collections.ObjectModel.ReadOnlyCollection<PullRequestThread>(threads)
{
    public IReadOnlyList<ReviewVote> Votes { get; } = votes;
}

/// <summary>A comment thread as the detail pane shows it: a person's thread, never Azure DevOps's own notes.</summary>
/// <param name="Id">The thread id.</param>
/// <param name="Status">Its status.</param>
/// <param name="FilePath">The file it is on (<c>/src/Retry.cs</c>), or null for a thread on the pull request itself.</param>
/// <param name="Line">The line in the changed file (else the original), or null.</param>
/// <param name="Comments">Its comments in order, without deleted and system ones.</param>
public sealed record PullRequestThread(
    int Id,
    ThreadStatus Status,
    string? FilePath,
    int? Line,
    IReadOnlyList<ThreadComment> Comments)
{
    /// <summary>
    /// The thread's <c>identities</c> (people related to it, as Azure DevOps sends them): who its person mentions may name
    /// beyond the pull request's own people. Empty when none were sent.
    /// </summary>
    public IReadOnlyList<PersonKey> Identities { get; init; } = [];

    /// <summary>
    /// Its lines in the file, as <c>threadContext</c> gives them (the tracked place when Azure DevOps tracked it), with the
    /// file's tracking id and the iterations it was written on (<c>iterationContext</c>); null on the pull request itself
    /// or on a file as a whole.
    /// </summary>
    public DiffThreadAnchor? Anchor { get; init; }

    /// <summary>How Azure DevOps tracked it from where it was written (<c>trackingCriteria</c>), or null when it was not.</summary>
    public ThreadTracking? Tracking { get; init; }

    /// <summary>When the thread last changed, as Azure DevOps says (<c>lastUpdatedDate</c>), or null.</summary>
    public DateTimeOffset? LastUpdated { get; init; }

    /// <summary>When the thread was started (<c>publishedDate</c>), or null.</summary>
    public DateTimeOffset? Published { get; init; }

    /// <summary>
    /// Its latest activity, what the Comments tab orders by: its newest comment (so a thread that just got a reply counts
    /// as new), else when it last changed, else when it was started; null when Azure DevOps sent none of them.
    /// </summary>
    public DateTimeOffset? LastActivity => Comments.Max(c => c.PublishedAt) ?? LastUpdated ?? Published;

    /// <summary>Active or pending: what the row's comment count counts.</summary>
    public bool IsUnresolved => Status is ThreadStatus.Active or ThreadStatus.Pending;

    /// <summary>Where it is, as text: <c>src/Retry.cs, line 42</c>, <c>src/Retry.cs</c>, or null.</summary>
    public string? Location => FilePath is null
        ? null
        : Line is { } line
            ? $"{FilePath.TrimStart('/')}, line {line.ToString(CultureInfo.InvariantCulture)}"
            : FilePath.TrimStart('/');

    /// <summary>
    /// How the app names it in dialogs and toasts: who started it and where, <c>Robin Sample's thread on src/Retry.cs, line
    /// 42</c>, or <c>Robin Sample's thread</c> on the pull request itself.
    /// </summary>
    public string Name
    {
        get
        {
            var whose = Comments is [{ } first, ..] ? $"{first.Author}'s thread" : $"thread {Id.ToString(CultureInfo.InvariantCulture)}";
            return Location is { } location ? $"{whose} on {location}" : whose;
        }
    }
}

/// <summary>A thread's <c>trackingCriteria</c>: the iterations it was tracked to, and where it was written.</summary>
/// <param name="FirstIteration">The left side's iteration it was tracked to.</param>
/// <param name="SecondIteration">The right side's iteration it was tracked to.</param>
/// <param name="OriginalLine">The line it was written on, or null.</param>
/// <param name="OriginalPath">The file it was written on, or null.</param>
public sealed record ThreadTracking(int FirstIteration, int SecondIteration, int? OriginalLine, string? OriginalPath);

/// <summary>What a thread action acts on: the selected thread of the selected pull request.</summary>
/// <param name="PullRequest">The pull request.</param>
/// <param name="Thread">The thread.</param>
public sealed record ThreadSubject(PullRequestSnapshot PullRequest, PullRequestThread Thread);

/// <summary>One comment of a thread.</summary>
/// <param name="Id">The comment id within the thread.</param>
/// <param name="Author">Who wrote it.</param>
/// <param name="AuthorId">Their identity id, for their picture; null when not sent.</param>
/// <param name="AuthorDescriptor">Their subject descriptor, what their picture is read by; null when not sent.</param>
/// <param name="Content">Its text, Markdown.</param>
/// <param name="PublishedAt">When it was written.</param>
public sealed record ThreadComment(int Id, string Author, string Content, DateTimeOffset? PublishedAt, string? AuthorId = null, string? AuthorDescriptor = null)
{
    /// <summary>
    /// Who liked it (<c>usersLiked</c>, read with the threads: no request of its own), in Azure DevOps's order; empty
    /// when none did or the list was missing or null. A person without a name is "someone"; an id is never shown.
    /// </summary>
    public IReadOnlyList<PersonKey> Likes { get; init; } = [];
}

/// <summary>A thread's status, as Azure DevOps names them.</summary>
public enum ThreadStatus
{
    /// <summary>None, or one the app does not know: shown with the resolved ones, named "No status".</summary>
    Unknown,
    Active,
    Pending,
    Fixed,
    WontFix,
    Closed,
    ByDesign,
}

/// <summary>A commit of a pull request.</summary>
/// <param name="Id">The full SHA-1.</param>
/// <param name="Message">The first line of its message.</param>
/// <param name="Author">Who wrote it.</param>
/// <param name="Date">When it was committed (else written).</param>
public sealed record PullRequestCommit(string Id, string Message, string Author, DateTimeOffset? Date)
{
    /// <summary>The first 8 characters, as Azure DevOps shows a commit.</summary>
    public string ShortId => Id.Length > 8 ? Id[..8] : Id;
}

/// <summary>The commits shown, newest first, and how many more there are.</summary>
/// <param name="Shown">At most <see cref="LoadPullRequestConversation.MaxCommits"/>.</param>
/// <param name="More">How many more were read.</param>
/// <param name="MayHaveMore">Whether the read stopped at its limit, so there may be more than <paramref name="More"/>.</param>
public sealed record CommitList(IReadOnlyList<PullRequestCommit> Shown, int More, bool MayHaveMore)
{
    /// <summary>The line under the list: <c>and 12 more</c>, <c>and 80 or more</c>, or null.</summary>
    public string? MoreText => More == 0 && !MayHaveMore
        ? null
        : MayHaveMore
            ? $"and {More.ToString(CultureInfo.InvariantCulture)} or more: open them in the browser"
            : $"and {More.ToString(CultureInfo.InvariantCulture)} more: open them in the browser";
}

/// <summary>
/// What the detail pane reads for the selected pull request beyond the list: its comment threads, commits and the ids of
/// its linked work items (each one request; the work items themselves through the Work items slice). Never read by a
/// list refresh.
/// </summary>
public static class LoadPullRequestConversation
{
    /// <summary>The most commits shown; the rest are counted.</summary>
    public const int MaxCommits = 20;

    /// <summary>The most commits read (<c>$top</c>): one request, no paging.</summary>
    public const int CommitsRead = 100;

    /// <summary>
    /// The threads people wrote, in the order Azure DevOps lists them (<c>…/threads</c>), with their positions tracked to
    /// <paramref name="iteration"/> when it is above 0 (<c>$iteration</c>: the latest iteration, which the diff shows).
    /// </summary>
    public static async Task<IReadOnlyList<PullRequestThread>> ThreadsAsync(ActiveConnection connection, PullRequestSnapshot pr, CancellationToken cancellationToken, int iteration = 0)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var threads = await connection.Git.ListThreadsAsync(connection.Project, pr.RepositoryId, pr.Id, iteration, cancellationToken);
        return PullRequestRules.Threads(threads);
    }

    /// <summary>The commits, newest first, the first <see cref="MaxCommits"/> of at most <see cref="CommitsRead"/>.</summary>
    public static async Task<CommitList> CommitsAsync(ActiveConnection connection, PullRequestSnapshot pr, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var commits = await connection.Git.ListCommitsAsync(connection.Project, pr.RepositoryId, pr.Id, CommitsRead, cancellationToken);
        return Commits(commits);
    }

    /// <summary>The ids of the work items linked to the pull request (<c>…/workitems</c>), in the order listed.</summary>
    public static async Task<IReadOnlyList<int>> WorkItemIdsAsync(ActiveConnection connection, PullRequestSnapshot pr, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(pr);
        var refs = await connection.Git.ListWorkItemRefsAsync(connection.Project, pr.RepositoryId, pr.Id, cancellationToken);
        return [.. refs
            .Select(r => int.TryParse(r.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct()];
    }

    /// <summary>
    /// Maps the commits read: newest first by commit time (else author time; the endpoint's order is not documented, so
    /// it is not relied on), the first line of each message, cut at <see cref="MaxCommits"/>.
    /// </summary>
    public static CommitList Commits(IReadOnlyList<GitCommitRef> commits)
    {
        ArgumentNullException.ThrowIfNull(commits);
        var mapped = commits
            .Where(c => !string.IsNullOrEmpty(c.CommitId))
            .Select(c => new PullRequestCommit(
                c.CommitId!,
                WordText.FirstLine(c.Comment),
                c.Author?.Name ?? c.Committer?.Name ?? "someone",
                c.Committer?.Date ?? c.Author?.Date))
            .OrderByDescending(c => c.Date ?? DateTimeOffset.MinValue)
            .ToList();
        return new CommitList([.. mapped.Take(MaxCommits)], Math.Max(0, mapped.Count - MaxCommits), commits.Count >= CommitsRead);
    }
}
