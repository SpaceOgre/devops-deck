using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// One pull request row: part of the slice's public contract, shown by the Pull requests page and the home page.
/// Updated in place by the list differ (<see cref="Update"/>), so selection survives a refresh.
/// </summary>
public sealed partial class PullRequestRowViewModel(int id, Guid? project = null) : FetchedRow, IPaneSubject
{
    public int Id { get; } = id;

    /// <summary>The id as Azure DevOps writes it: <c>!4821</c>.</summary>
    public string IdText { get; } = "!" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The data the row shows; actions read it.</summary>
    [ObservableProperty]
    public partial PullRequestSnapshot? Snapshot { get; private set; }

    /// <summary>The full description, once loaded for the detail pane (the list's is cut at 400 characters).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    public partial string? FullDescription { get; private set; }

    // The numbers (ReadMarks) of the read or save the whole one is from and of the last list read shown, and what the last list
    // read after the whole one said.
    private long _fullSince;
    private long _listedAt;
    private string? _listed;

    /// <summary>The whole description, read by id with the number <paramref name="read"/>; one from before what is shown changes nothing.</summary>
    internal void ShowWhole(string description, long read)
    {
        if (read >= _fullSince)
        {
            (FullDescription, _fullSince) = (description, read);
        }
    }

    /// <summary>
    /// The description was saved here, from whichever row: it is shown until a list read that began later brings another one. A row that
    /// was listed since the save may know better: it only lets go of an older whole one.
    /// </summary>
    internal void Hear(SavedDescription saved)
    {
        if (saved.At > _fullSince)
        {
            FullDescription = saved.At > _listedAt ? saved.Text : null;
            (_fullSince, _listed) = (saved.At, null);
        }
    }

    /// <summary>Forgets the whole description: it is read again when it is needed.</summary>
    internal void ForgetWhole() => FullDescription = null;

    /// <summary>
    /// A list brought <paramref name="pr"/> with its read <paramref name="read"/> (<see cref="ReadMarks.Applied"/>). A description somebody
    /// changed since takes the place of the whole one kept here; an older read, or the same words again, does not.
    /// </summary>
    internal void ShowListed(PullRequestSnapshot pr, long read)
    {
        _listedAt = Math.Max(_listedAt, read);
        if (read <= _fullSince || pr.Description == _listed)
        {
            return;
        }

        _listed = pr.Description;
        if (FullDescription is { } full
            && !(pr.MayBeTruncated ? LineBreaks.Normalize(full).StartsWith(LineBreaks.Normalize(pr.Description), StringComparison.Ordinal) : LineBreaks.AreSame(full, pr.Description)))
        {
            FullDescription = null;
        }
    }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The row's tooltip: the full title, and the optional checks that failed.</summary>
    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial PullRequestGroup Group { get; private set; }

    [ObservableProperty]
    public partial string Repository { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Author { get; private set; } = string.Empty;

    /// <summary>The author, for their avatar (the row's and the header's).</summary>
    [ObservableProperty]
    public partial PersonKey? AuthorPerson { get; private set; }

    /// <summary>Whether the row names the author: not on my own pull requests.</summary>
    [ObservableProperty]
    public partial bool ShowsAuthor { get; private set; }

    [ObservableProperty]
    public partial string SourceBranch { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetBranch { get; private set; } = string.Empty;

    /// <summary>
    /// The target branch when it is not the repository's default (<c>→ release/2026.12</c>), else empty: on the row's
    /// second line (see <see cref="PullRequestPresenter.TargetNote"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetNote))]
    public partial string TargetNote { get; private set; } = string.Empty;

    public bool HasTargetNote => TargetNote.Length > 0;

    /// <summary>How long ago it was opened: <c>2h</c>, <c>3d</c>.</summary>
    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    /// <summary>Whether it is abandoned: the row greys its title (muted) and shows only an "Abandoned" badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMuted))]
    public partial bool IsAbandoned { get; private set; }

    public override bool IsMuted => IsAbandoned || IsKept;

    /// <summary>Whether the signed-in user flagged it: the row shows a flag (it gives way first when the row is narrow).</summary>
    [ObservableProperty]
    public partial bool FlaggedByMe { get; private set; }

    /// <summary>My draft comments on it, kept on this computer: the row's pencil and its number.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDrafts), nameof(DraftsTip))]
    public partial int DraftCount { get; set; }

    public bool HasDrafts => DraftCount > 0;

    public string DraftsTip => $"{DraftRules.Count(DraftCount)} that only you see";

    /// <summary>My vote in words, or empty when I am not a reviewer by name.</summary>
    [ObservableProperty]
    public partial string MyVote { get; private set; } = string.Empty;

    /// <summary>What the merge queue says of it, as it posted it (<c>Car 2: inspection under way</c>), or null.</summary>
    [ObservableProperty]
    public partial string? MergeQueue { get; private set; }

    /// <summary>The labels after the title: conflict, queue place, review state, comments, auto-complete, draft.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PullRequestBadge> Badges { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChecksSummaryText))]
    public partial IReadOnlyList<CheckRow> Checks { get; private set; } = [];

    /// <summary>The line above the checks (<see cref="PullRequestPresenter.ChecksSummaryLine"/>), or null.</summary>
    public string? ChecksSummaryText => Snapshot is { } pr ? PullRequestPresenter.ChecksSummaryLine(Checks, pr.MergesCleanly, pr.DetailsLoaded) : null;

    /// <summary>
    /// Why each failed build check's run failed, by run id (null: read, no job failed), read on demand for the selected
    /// pull request (<see cref="Pipelines.RunFailure"/>) and kept with the row: a run's failure never changes, and a
    /// check queued again has another run. Only the detail view model writes it.
    /// </summary>
    public Dictionary<int, Pipelines.RunFailure?> CheckFailures { get; } = [];

    /// <summary>The runs whose failure was asked for (read or failed to read), so a failed read is not repeated at once.</summary>
    public HashSet<int> CheckFailuresAsked { get; } = [];

    /// <summary>The runs Azure DevOps no longer has (their timeline answered 404): not read again.</summary>
    public HashSet<int> CheckFailuresGone { get; } = [];

    /// <summary>
    /// Each finished build check's test results and coverage, by run id (<see cref="PullRequests.CheckTests"/>), read on
    /// demand for the selected pull request and kept with the row: a finished run's results do not change. A refused read
    /// is kept as <see cref="CheckTests.Refused"/>, so it is not asked again each refresh.
    /// </summary>
    public Dictionary<int, CheckTests> CheckTests { get; } = [];

    /// <summary>The runs whose tests were asked for (read or failed to read), so a failed read is not repeated at once.</summary>
    public HashSet<int> CheckTestsAsked { get; } = [];

    /// <summary>The runs newer than the build checks', by pipeline, as last read for this pull request.</summary>
    public IReadOnlyDictionary<int, NewerRun> NewerRuns { get; set; } = new Dictionary<int, NewerRun>();

    /// <summary>What <see cref="NewerRuns"/> was asked for, so one change asks once.</summary>
    public string? NewerRunsKey { get; set; }

    /// <summary>Counts the snapshots this row has been given.</summary>
    public int Updates { get; private set; }

    /// <summary>
    /// How long a check re-queued from here shows queued while refreshes still bring its old state: a refresh that was
    /// already on its way when Re-queue was sent answers with the failed check, and must not offer Re-queue again (a
    /// second one cancels the run just started). A refresh that started after the send has the new state well within it.
    /// </summary>
    public static TimeSpan QueuedAgainGuard { get; } = TimeSpan.FromMinutes(2);

    // The checks re-queued from here, by evaluation id: the run they had then and when it was sent.
    private readonly Dictionary<Guid, (int? RunId, DateTimeOffset SentAt)> _queuedAgain = [];

    /// <summary>
    /// Shows the check with <paramref name="evaluationId"/> queued, after Re-queue was sent (<see cref="PullRequestPresenter.Queued"/>),
    /// and keeps it so through refreshes that still bring its old state (the same run, failed or expired), until Azure
    /// DevOps shows it moved on (another run, or running, waiting or passed) or <see cref="QueuedAgainGuard"/> passed.
    /// </summary>
    public void MarkQueued(Guid evaluationId, DateTimeOffset now)
    {
        if (Checks.FirstOrDefault(c => c.EvaluationId == evaluationId) is { } check)
        {
            _queuedAgain[evaluationId] = (check.RunId, now);
        }

        Checks = WithQueuedAgain(Checks, now);
    }

    private IReadOnlyList<CheckRow> WithQueuedAgain(IReadOnlyList<CheckRow> checks, DateTimeOffset now)
    {
        if (_queuedAgain.Count == 0)
        {
            return checks;
        }

        var shown = new List<CheckRow>(checks.Count);
        foreach (var check in checks)
        {
            if (check.EvaluationId is not { } id || !_queuedAgain.TryGetValue(id, out var sent) || check.IsQueuedAgain)
            {
                shown.Add(check);
                continue;
            }

            var old = (check.IsExpired || check.Status == StatusKind.Failed) && check.RunId == sent.RunId && now - sent.SentAt < QueuedAgainGuard;
            if (!old)
            {
                _queuedAgain.Remove(id);
            }

            shown.Add(old ? PullRequestPresenter.Queued(check) : check);
        }

        return shown;
    }

    [ObservableProperty]
    public partial IReadOnlyList<ReviewerRow> Reviewers { get; private set; } = [];

    /// <summary>The reviewer policies that apply, under the reviewers (<see cref="PullRequestPresenter.ReviewerPolicies"/>).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CheckRow> ReviewerPolicies { get; private set; } = [];

    /// <summary>The reviewers' heading: how many approved (<see cref="PullRequestPresenter.ApprovedText"/>), or null.</summary>
    [ObservableProperty]
    public partial string? ApprovedText { get; private set; }

    public string Description => FullDescription ?? Snapshot?.Description ?? string.Empty;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public bool HasChecks => Checks.Count > 0;

    /// <summary>The checks section's count: empty while the checks are not loaded (never a misleading 0).</summary>
    public string ChecksCount => Snapshot?.DetailsLoaded == true ? Checks.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>What the checks section says when it has no rows.</summary>
    public string NoChecksText => Snapshot?.DetailsLoaded == false
        ? "Checks are not loaded yet; they load when the pull request is selected."
        : "No checks on this pull request.";

    /// <summary>
    /// Whether the detail pane should load this row's threads, statuses and policies itself: the list did not (Other,
    /// or past <see cref="LoadPullRequests.MaxDetailedRows"/>), it kept those of an earlier read, or a refresh made the ones loaded before outdated.
    /// </summary>
    public bool NeedsDetails => Snapshot is { DetailsLoaded: false } || DetailsOutdated;

    /// <summary>The details shown were loaded for this row before the list's last refresh; the detail pane loads them again.</summary>
    public bool DetailsOutdated { get; private set; }

    /// <summary>
    /// Set by the detail pane while this row is selected: a refresh without details keeps showing the details loaded
    /// for it (marked outdated, and loaded again) instead of falling back to "not loaded" until they arrive.
    /// </summary>
    public bool KeepDetailsOnRefresh { get; set; }

    private bool _detailsOnDemand;

    /// <summary>Its checks and threads were read for it alone (a selected Other row): F5 reads them that way again.</summary>
    public bool HasDetailsOnDemand => _detailsOnDemand;

    /// <summary>The comment threads people wrote, once the detail pane loaded them; null until then.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PullRequestThread>? Threads { get; set; }

    /// <summary>The votes noted in the last threads read; kept when <see cref="Threads"/> is only changed in place.</summary>
    public IReadOnlyList<ReviewVote> Votes { get; private set; } = [];

    partial void OnThreadsChanged(IReadOnlyList<PullRequestThread>? value)
    {
        if (value is PullRequestThreads read)
        {
            Votes = read.Votes;
        }
        else if (value is null)
        {
            Votes = [];
        }
    }

    /// <summary>
    /// The iteration <see cref="Threads"/> were tracked to (<c>$iteration</c>, the latest one once the files are read), or
    /// 0 when they were read untracked. A tracked answer is the one the counts and the diff use; an untracked one that
    /// arrives after it is not shown.
    /// </summary>
    public int ThreadsIteration { get; set; }

    /// <summary>The commits, once the detail pane loaded them; null until then.</summary>
    [ObservableProperty]
    public partial CommitList? Commits { get; set; }

    /// <summary>The linked work items, once the detail pane loaded them; null until then.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LinkedWorkItem>? WorkItems { get; set; }

    /// <summary>
    /// The work items mentioned (<c>#4102</c>) in the description and comments, read with the linked ones; null until
    /// the detail pane loaded them.
    /// </summary>
    public IReadOnlyList<LinkedWorkItem>? MentionedWorkItems { get; set; }

    /// <summary>The pull requests mentioned (<c>!4817</c>), once the detail pane read them; null until then.</summary>
    public IReadOnlyList<MentionedPullRequest>? MentionedPullRequests { get; set; }

    /// <summary>
    /// The tags read for this row alone (when the list's answer left them out); null until then. Kept until the list's
    /// next refresh.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tags), nameof(HasTags))]
    public partial IReadOnlyList<string>? LoadedTags { get; set; }

    /// <summary>The tags shown: from the list, else read for this row; none while neither is known.</summary>
    public IReadOnlyList<string> Tags => Snapshot?.Tags ?? LoadedTags ?? [];

    public bool HasTags => Tags.Count > 0;

    /// <summary>The list's answer carried no tags for it and none were read yet: the detail pane reads them.</summary>
    public bool NeedsTags => Snapshot is { Tags: null } && LoadedTags is null;

    /// <summary>The changed files, once the Files tab loaded them; null until then.</summary>
    [ObservableProperty]
    public partial PullRequestFiles? Files { get; set; }

    /// <summary>
    /// A list refresh came while this row was selected: the threads and work items shown were loaded before it, and the
    /// detail pane loads them again (once). On a row not selected a refresh drops them instead.
    /// </summary>
    public bool ConversationOutdated { get; set; }

    /// <summary>The commits shown were loaded before the list's last refresh: read again when the Commits tab shows.</summary>
    public bool CommitsOutdated { get; set; }

    /// <summary>The files shown were loaded before the list's last refresh: read again when the Files tab shows.</summary>
    public bool FilesOutdated { get; set; }

    /// <summary>
    /// Shows my flag as Azure DevOps just took it (Flag, Remove flag or their Undo): my reviewer entry's flag set or
    /// cleared, or, after Flag added me, an entry of mine with the flag. Kept until the list's next refresh, which
    /// confirms or corrects it; meanwhile the actions' checks see it, so a second Flag is "flagged already".
    /// </summary>
    public void MarkFlagged(bool flagged, Guid me, DateTimeOffset now)
    {
        if (Snapshot is not { } pr)
        {
            return;
        }

        IReadOnlyList<ReviewerSnapshot> reviewers = pr.MyReviewerEntry is { } mine
            ? [.. pr.Reviewers.Select(r => ReferenceEquals(r, mine) ? r with { IsFlagged = flagged } : r)]
            : flagged ? [.. pr.Reviewers, new ReviewerSnapshot("You", 0, IsRequired: false, IsGroup: false, IsMe: true, me.ToString(), IsFlagged: true)] : pr.Reviewers;
        Show(pr with { Reviewers = reviewers }, now);
    }

    /// <summary>
    /// Shows the tags as Azure DevOps has them after a tag was added or removed, until the list's next refresh.
    /// </summary>
    internal void MarkTags(IReadOnlyList<string> tags, DateTimeOffset now)
    {
        if (Snapshot is not { } pr)
        {
            return;
        }

        LoadedTags = tags;
        if (pr.Tags is not null)
        {
            Show(pr with { Tags = tags }, now);
        }
    }

    /// <summary>Shows it active as soon as Azure DevOps reactivated it, until a list read again says more.</summary>
    internal void MarkReactivated(DateTimeOffset now)
    {
        if (Snapshot is { State: PullRequestState.Abandoned } pr)
        {
            Show(pr with { State = PullRequestState.Active, ClosedAt = null }, now);
        }
    }

    /// <summary>Reflects a successful update before the next refresh returns.</summary>
    internal void MarkCheckOptional(int configurationId, DateTimeOffset now)
    {
        if (Snapshot is { Completion.AutoCompleteIgnoreConfigIds: { } ignored } pr && !ignored.Contains(configurationId))
        {
            Show(pr with { Completion = pr.Completion with { AutoCompleteIgnoreConfigIds = [.. ignored, configurationId] } }, now);
        }
    }

    internal void ApplyCompletionSettings(CompletionSettings? completion, DateTimeOffset now)
    {
        if (Snapshot is { } pr)
        {
            Show(pr with { Completion = completion, CompletionReadById = true }, now);
        }
    }

    /// <summary>
    /// Shows the details loaded for this row alone (when it was selected), by the read <paramref name="read"/>; kept until the list's
    /// next refresh.
    /// </summary>
    internal void ApplyDetails(PullRequestSnapshot detailed, DateTimeOffset now, long read)
    {
        ArgumentNullException.ThrowIfNull(detailed);
        _detailsOnDemand = detailed.DetailsLoaded;
        DetailsOutdated = false;
        Show(detailed, now);
        ShowWhole(detailed.Description, read);
    }

    Shared.Items.ItemRef IPaneSubject.Ref => PullRequestItemTab.RefOf(Id, project);

    string IPaneSubject.SubjectName => IdText;

    string IPaneSubject.ShortLabel => IdText;

    string? IPaneSubject.Title => Title;

    string IPaneSubject.IconKey => KindIcons.PullRequest;

    HexColour? IPaneSubject.IconColour => null;

    StatusKind IPaneSubject.Status => Status;

    public void Update(PullRequestSnapshot pr, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(pr);
        Updates++;
        if (KeepDetailsOnRefresh)
        {
            ConversationOutdated = Threads is not null || WorkItems is not null || pr.ListedThreads is not null;
            CommitsOutdated = Commits is not null;
            FilesOutdated = Files is not null;
        }
        else
        {
            Threads = null;
            ThreadsIteration = 0;
            Commits = null;
            WorkItems = null;
            MentionedWorkItems = null;
            MentionedPullRequests = null;
            LoadedTags = null;
            Files = null;
            ConversationOutdated = false;
            CommitsOutdated = false;
            FilesOutdated = false;
        }

        // Details the list kept from an earlier read are the row's, not a pane's: selected, it reads its own.
        var areKept = pr.DetailsReadAt is not null;
        if ((pr.DetailsLoaded && !areKept) || !_detailsOnDemand || Snapshot is not { DetailsLoaded: true } old)
        {
            _detailsOnDemand = false;
            DetailsOutdated = areKept;
            Show(pr, now);
            return;
        }

        if (!KeepDetailsOnRefresh)
        {
            // Not selected: the details loaded for it are dropped with the refresh, and load again when it is selected.
            _detailsOnDemand = false;
            DetailsOutdated = areKept;
            Show(pr, now);
            return;
        }

        DetailsOutdated = true;
        Show(pr with
        {
            ReviewState = old.ReviewState,
            ReviewerPolicies = old.ReviewerPolicies,
            ReviewWaitingFor = old.ReviewWaitingFor,
            Checks = old.Checks,
            AutoCompleteOnlyChecks = old.AutoCompleteOnlyChecks,
            ChecksSummary = old.ChecksSummary,
            UnresolvedComments = old.UnresolvedComments,
            MergeQueue = old.MergeQueue,
            DetailsLoaded = true,
            MergePolicy = old.MergePolicy,
            CreatorVoteCounts = old.CreatorVoteCounts,
            DetailsReadAt = old.DetailsReadAt,
        }, now);
    }

    private void Show(PullRequestSnapshot pr, DateTimeOffset now)
    {
        Snapshot = pr;
        Title = pr.Title;
        ToolTip = PullRequestPresenter.ToolTip(pr, pr.Tags ?? LoadedTags);
        Group = pr.Group;
        Repository = pr.Repository;
        Author = pr.Author;
        AuthorPerson = PullRequestPresenter.Author(pr);
        ShowsAuthor = !pr.CreatedByMe;
        SourceBranch = pr.SourceBranch;
        TargetBranch = pr.TargetBranch;
        TargetNote = PullRequestPresenter.TargetNote(pr);
        Age = TimeText.Age(pr.CreatedAt, now);
        Status = PullRequestRules.RowStatus(pr);
        MyVote = pr.MyVote is { } vote ? PullRequestRules.DescribeVote(vote) : string.Empty;
        FlaggedByMe = pr.FlaggedByMe;
        IsAbandoned = pr.State == PullRequestState.Abandoned;
        MergeQueue = PullRequestPresenter.DescribeQueue(pr, now);
        Badges = PullRequestPresenter.RowBadges(pr, now);
        Checks = WithQueuedAgain(PullRequestPresenter.Checks(pr, showAutoCompleteOnlyChecks: !DetailsOutdated), now);
        Reviewers = PullRequestPresenter.Reviewers(pr);
        ReviewerPolicies = PullRequestPresenter.ReviewerPolicies(pr);
        ApprovedText = PullRequestPresenter.ApprovedText(pr);
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(HasChecks));
        OnPropertyChanged(nameof(ChecksCount));
        OnPropertyChanged(nameof(NoChecksText));
        OnPropertyChanged(nameof(Tags));
        OnPropertyChanged(nameof(HasTags));
    }

    partial void OnLoadedTagsChanged(IReadOnlyList<string>? value)
    {
        if (Snapshot is { } pr)
        {
            ToolTip = PullRequestPresenter.ToolTip(pr, pr.Tags ?? value);
        }
    }
}
