namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// What the detail pane read for one work item at one revision: kept on its row (<see cref="WorkItemRowViewModel.PaneData"/>)
/// while the row's revision stays <see cref="Rev"/>.
/// </summary>
/// <param name="Rev">The row's revision when it was read.</param>
public sealed class WorkItemPaneData(int Rev)
{
    public int Rev { get; } = Rev;

    public WorkItemDetails? Details { get; set; }

    public IReadOnlyList<WorkItemChild>? Children { get; set; }

    /// <summary><see cref="Children"/> answer for the ids <see cref="Details"/> links; else they are an earlier read's.</summary>
    public bool AreChildrenRead { get; set; }

    public WorkItemDiscussion? Discussion { get; set; }

    /// <summary>Work items the texts mention that no list holds, read by id.</summary>
    public IReadOnlyList<LinkedWorkItem>? MentionedWorkItems { get; set; }

    /// <summary>Whether the people the texts mention were looked up (read by id when needed).</summary>
    public bool PeopleRead { get; set; }

    /// <summary>
    /// Its pull requests once read (<see cref="LoadWorkItemPullRequests"/>), for the Pull requests section and the
    /// Environments section, which reads none of its own.
    /// </summary>
    public IReadOnlyList<LinkedPullRequest>? PullRequests { get; private set; }

    private TaskCompletionSource<IReadOnlyList<LinkedPullRequest>> _pullRequestsRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When <see cref="PullRequests"/> were read (for <see cref="LoadWorkItemPullRequests.MaxAge"/>).</summary>
    public DateTimeOffset? PullRequestsReadAt { get; private set; }

    /// <summary>Keeps the pull requests read (the Pull requests section's load) and lets the Environments section go on.</summary>
    public void SetPullRequests(IReadOnlyList<LinkedPullRequest> pullRequests, DateTimeOffset readAt)
    {
        PullRequests = pullRequests;
        PullRequestsReadAt = readAt;
        _ = _pullRequestsRead.TrySetResult(pullRequests);
    }

    /// <summary>Whether the pull requests were read longer than <see cref="LoadWorkItemPullRequests.MaxAge"/> ago.</summary>
    public bool PullRequestsAreOld(DateTimeOffset now) =>
        PullRequests is not null && PullRequestsReadAt is { } at && now - at > LoadWorkItemPullRequests.MaxAge;

    /// <summary>
    /// Keeps what the Environments section read past the section's cap (<paramref name="after"/>), when the reads it
    /// started from (<paramref name="before"/>) are still the kept ones; a failed read is not kept (the next selection asks
    /// again), as the section's own failures are not.
    /// </summary>
    public void MergePullRequests(IReadOnlyList<LinkedPullRequest> before, IReadOnlyList<LinkedPullRequest> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (ReferenceEquals(PullRequests, before) && before.Count == after.Count)
        {
            PullRequests = [.. after.Select((p, i) => p.State == LinkedPullRequestState.ReadFailed && before[i].State == LinkedPullRequestState.NotRead ? before[i] : p)];
        }
    }

    /// <summary>Another revision of the item: what the previous one read shows until this one's read replaces it.</summary>
    public void CarryPullRequestsFrom(WorkItemPaneData? previous) => _forgotten = previous?.LastPullRequests;

    /// <summary>
    /// The same item after an edit was saved: its new texts and links, with what an edit does not change (the discussion, the
    /// children, the pull requests) as it was read. Whom and what the new texts mention is looked up again.
    /// </summary>
    public WorkItemPaneData After(int rev, WorkItemDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var after = new WorkItemPaneData(rev)
        {
            Details = details,
            Tags = details.Tags,
            Children = Children,
            AreChildrenRead = AreChildrenRead,
            Discussion = Discussion,
        };
        after.CarryPullRequestsFrom(this);
        if (PullRequests is { } read && PullRequestsReadAt is { } at)
        {
            after.SetPullRequests(read, at);
        }

        foreach (var (pair, isAncestor) in Ancestry)
        {
            after.Ancestry[pair] = isAncestor;
        }

        return after;
    }

    /// <summary>The tags a tag was added to or removed from, else read with the details; null before either.</summary>
    public IReadOnlyList<string>? Tags { get; set; }

    /// <summary>What was read last, also after F5 forgot it: shown until the new read replaces it.</summary>
    public IReadOnlyList<LinkedPullRequest>? LastPullRequests => PullRequests ?? _forgotten;

    private IReadOnlyList<LinkedPullRequest>? _forgotten;

    /// <summary>Forgets the pull requests read (F5 reads them again); a section still waiting waits for the new read.</summary>
    public void ForgetPullRequests()
    {
        _forgotten = PullRequests ?? _forgotten;
        PullRequests = null;
        if (_pullRequestsRead.Task.IsCompleted)
        {
            _pullRequestsRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>The pull requests, once the Pull requests section has read them.</summary>
    public Task<IReadOnlyList<LinkedPullRequest>> WhenPullRequestsReadAsync(CancellationToken cancellationToken) =>
        PullRequests is { } read ? Task.FromResult(read) : _pullRequestsRead.Task.WaitAsync(cancellationToken);

    /// <summary>
    /// The ancestry answers the Environments section got for it (they never change): kept with the item, so selecting it
    /// again asks nothing even after the version tags' list, which keeps the connection's answers, was let go.
    /// </summary>
    public Dictionary<AncestryPair, bool> Ancestry { get; } = [];
}

/// <summary>What the work item pane needs besides its host to read and show a work item's texts, children and discussion.</summary>
/// <param name="Images">Loads the images of its texts (<c>DescriptionImages</c>: the token only to the organisation's own host).</param>
/// <param name="Store">The snapshot store that keeps the work item types' states.</param>
/// <param name="Time">The clock (ages).</param>
/// <param name="Sync">
/// The sync engine, for the Environments section's leases on the deploy targets and the version tags; null: the section
/// is not shown (a pane built without it, as some tests do).
/// </param>
/// <param name="Claude">"Send to Claude"; null: the pane does not offer it.</param>
/// <param name="Edits">What was typed in Edit and not saved; null: the pane does not offer Edit.</param>
/// <param name="Settings">What may not be seen, for the Environments section; null: nothing is known of that.</param>
public sealed record WorkItemPaneServices(
    Shared.Design.Markdown.IMarkdownImages? Images,
    Shared.Sync.ISnapshotStore Store,
    TimeProvider Time,
    Shared.Sync.SyncEngine? Sync = null,
    IReadOnlyList<Shared.Actions.IUnsentDraft>? Drafts = null,
    Shared.Claude.ClaudeHandoff? Claude = null,
    Shared.Settings.SettingsStore? Settings = null,
    WorkItemEditStore? Edits = null,
    Shared.Connection.TokenAccess? Access = null)
{
    /// <summary>The services of the app, for <paramref name="connection"/>.</summary>
    public static WorkItemPaneServices For(Shared.Connection.ActiveConnection connection, Shell.AppServices services)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(services);
        return new WorkItemPaneServices(
            new Shared.Connection.DescriptionImages(connection.Http, services.AnonymousHttp, services.Time),
            services.Sync.Store,
            services.Time,
            services.Sync,
            services.Drafts,
            services.Claude,
            services.Settings,
            WorkItemEditStore.For(services),
            services.Connection.TokenAccess);
    }
}
