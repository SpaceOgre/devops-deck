using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.WorkItems;

namespace DevOpsDeck.Phone.PullRequests;

/// <summary>
/// One pull request: read when it is opened or come back to and what is shown is old (<see cref="Load{T}.IsDue"/>), and when
/// pulled down. Four requests for the pull request with its checks and comments, then two for its files and at least one
/// for its work items; names of mentioned people and pull requests only when its texts mention some that nothing read so
/// far names. Kept in memory only, with the last files read.
/// </summary>
public sealed class PullRequestPage
{
    /// <summary>How many files stay in memory while the pull request is open; each is at most 1 MB a side.</summary>
    public const int MaxKeptFiles = 5;

    private readonly ActiveConnection _connection;
    private readonly PhoneLists _lists;
    private readonly LinkedWorkItems _linked;
    private readonly TimeProvider _time;
    private readonly List<KeptFile> _files = [];
    private readonly Dictionary<int, PullRequestThread> _cards = [];
    private (IReadOnlyList<LinkedWorkItem> Items, IReadOnlyList<MentionedPullRequest> PullRequests) _mentioned = ([], []);
    private Task? _reading;

    // The files that were read, and the commit they are of.
    private (PullRequestFiles Files, string? Commit)? _filesAt;
    private int _waiting;
    private bool _isClosed;

    internal PullRequestPage(int id, ActiveConnection connection, PhoneLists lists, TimeProvider time)
    {
        Id = id;
        _connection = connection;
        _lists = lists;
        _time = time;
        _linked = new LinkedWorkItems(connection, lists.States);
        Details = new(ReadSubject.PullRequest, time);
        Files = new(ReadSubject.Files, time);
        WorkItems = new(ReadSubject.WorkItems, time);
        Details.Changed += () =>
        {
            ReadMarksOnce();
            Changed?.Invoke();
        };
        Files.Changed += () => Changed?.Invoke();
        WorkItems.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    public int Id { get; }

    /// <summary>The files marked viewed; null where the page has no store for them.</summary>
    public PullRequestMarks? Marks
    {
        get;
        internal init
        {
            field = value;
            value?.Changed += () => Changed?.Invoke();
        }
    }

    private void ReadMarksOnce()
    {
        if (Shown is { } pr)
        {
            Marks?.Read(pr.RepositoryId, Id);
        }
    }

    /// <summary>Asked when a read of the pull request begins, and given back with what it read.</summary>
    internal Func<int> Moment { get; init; } = static () => 0;

    /// <summary>The pull request was read, by a read that was begun at that <see cref="Moment"/>.</summary>
    internal event Action<PullRequestSnapshot, int>? WasRead;

    /// <summary>
    /// The commit that is shown: that of the files where they are read, as the rest can be read again without them. Null when
    /// Azure DevOps does not say it.
    /// </summary>
    internal string? ShownCommit => Files.Value is not { } files ? Details.Value?.Snapshot.SourceCommit : _filesAt is { } at && ReferenceEquals(at.Files, files) ? at.Commit : files.Versions?.SourceCommit;

    /// <summary>The pull request with its checks, reviewers, description and threads.</summary>
    public Load<PullRequestDetails> Details { get; }

    public Load<PullRequestFiles> Files { get; }

    /// <summary>The work items linked to it.</summary>
    public Load<IReadOnlyList<WorkItemRow>> WorkItems { get; }

    /// <summary>The work items of this project that are linked to it or that its texts mention, and the open pull requests they do.</summary>
    internal (IEnumerable<LinkedWorkItem> Items, IEnumerable<PullRequestSnapshot> PullRequests) Near =>
        (_mentioned.Items.Where(i => WorkItemRules.OtherProjectOf(i.Snapshot, _connection.Project) is null),
         _mentioned.PullRequests.Select(p => p.Snapshot).Where(p => p.State == PullRequestState.Active));

    /// <summary>What keeps the app from asking Azure DevOps anything more for this pull request by itself, or null.</summary>
    public Trouble? Stops => new[] { Details.Trouble, Files.Trouble, WorkItems.Trouble }.FirstOrDefault(t => t?.StopsReading(_time) == true);

    /// <summary>The people, work items and pull requests its texts mention.</summary>
    public PullRequestMentions Mentions { get; } = new();

    /// <summary>The pull request as far as it is known: read here, else from a list.</summary>
    public PullRequestSnapshot? Shown => Details.Value?.Snapshot ?? _lists.Find(Id);

    /// <summary>Its title before anything was read, from a list kept on the phone.</summary>
    public string? Title => Shown?.Title ?? _lists.Row(Id)?.Title;

    public string? Repository => Shown?.Repository ?? _lists.Row(Id)?.Repository;

    /// <summary>Its page in the browser; null until the repository is known.</summary>
    public Uri? Address => Shown is { } pr ? PullRequestAddress.Url(_connection, pr) : null;

    public IReadOnlyList<PullRequestThread> Threads => Details.Value?.Threads ?? [];

    public int OpenThreads => Threads.Count(t => t.IsUnresolved);

    /// <summary>The threads the Comments tab shows, the latest said first. Not chosen yet: the open ones, or all when none is open.</summary>
    public IReadOnlyList<PullRequestThread> ThreadsShown(bool? all) =>
        PullRequestRules.InOrder(ShowsAll(all) ? Threads : Threads.Where(t => t.IsUnresolved), ThreadOrder.NewestFirst, t => t);

    public bool ShowsAll(bool? all) => all ?? OpenThreads == 0;

    /// <summary>
    /// The thread to draw a card from: the one given before while it says the same but for its likes, so that the card stays
    /// (an opened part of it, a selected text, the place of a screen reader). The thumbs take the likes from <see cref="Threads"/>.
    /// </summary>
    public PullRequestThread CardOf(PullRequestThread thread)
    {
        ArgumentNullException.ThrowIfNull(thread);
        return _cards.TryGetValue(thread.Id, out var card) && SaysTheSame(card, thread) ? card : _cards[thread.Id] = thread;
    }

    // All that a card and its place in a file come from. Not the likes, and not when it last changed, which a card does not say.
    private static bool SaysTheSame(PullRequestThread a, PullRequestThread b) =>
        Bare(a) == Bare(b) && a.Comments.Select(Bare).SequenceEqual(b.Comments.Select(Bare));

    private static PullRequestThread Bare(PullRequestThread thread) => thread with { Comments = [], Identities = [], LastUpdated = null };

    private static ThreadComment Bare(ThreadComment comment) => comment with { Likes = [] };

    /// <summary>The changed file at <paramref name="path"/>, or null.</summary>
    public ChangedFile? File(string? path) =>
        Files.Value?.Shown.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.Ordinal))
        ?? Files.Value?.Shown.FirstOrDefault(f => path is not null && string.Equals(f.OriginalPath, path, StringComparison.Ordinal))
        // A link can have another case; a thread cannot (FileOf).
        ?? Files.Value?.Shown.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>The changed file <paramref name="thread"/> is on, or null.</summary>
    public ChangedFile? FileOf(PullRequestThread thread) => Files.Value?.Shown.FirstOrDefault(f => DiffThreads.IsOn(thread, f));

    /// <summary>How many open threads are on <paramref name="file"/>.</summary>
    public int OpenThreadsOn(ChangedFile file) => Threads.Count(t => t.IsUnresolved && DiffThreads.IsOn(t, file));

    /// <summary>
    /// Reads what is due, however often it is asked: every tap on a tab asks. Nothing at all while the token is refused or
    /// Azure DevOps asks to wait, whichever part was told so.
    /// </summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads it again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>
    /// Reads the pull request with its comments again, and not its files and work items: after a comment, and before one is sent
    /// again.
    /// </summary>
    public async Task ReadCommentsAsync()
    {
        _waiting++;
        Changed?.Invoke();
        while (_reading is { IsCompleted: false } running)
        {
            await running;
        }

        _waiting--;

        // Not the page's one read: whoever asks for all of it meanwhile gets that, and it takes the place of this.
        if (!_isClosed && await ReadDetailsAsync() && !_isClosed)
        {
            ShowMentions(_mentioned.Items, _mentioned.PullRequests);
        }
    }

    /// <summary>
    /// Reads the comments alone, in one request, after a write to one of them. A failure leaves what is there: the pull request is
    /// read again when it is next due or pulled down.
    /// </summary>
    internal async Task ReadThreadsAsync()
    {
        if (_isClosed || Details.Value is not { Snapshot: var pr })
        {
            return;
        }

        var read = ReadMarks.Take();
        IReadOnlyList<PullRequestThread> threads;
        try
        {
            threads = PullRequestRules.Threads(await _connection.Git.ListThreadsAsync(_connection.Project, pr.RepositoryId, Id));
        }
#pragma warning disable CA1031 // Whatever it was, what is shown stays and the next read says why.
        catch (Exception)
#pragma warning restore CA1031
        {
            return;
        }

        if (_isClosed)
        {
            return;
        }

        // A read of all of it that was begun later has newer comments than these.
        Details.Change(d => d.Read > read ? d : d with { Threads = threads, Read = read });
        ShowMentions(_mentioned.Items, _mentioned.PullRequests);
    }

    /// <summary>The comments are being read, or will be when what is read before them is there.</summary>
    public bool IsReadingComments => _waiting > 0 || Details.IsReading;

    /// <summary>The state of a work item was changed: to what, or null when that is not known. Its mentions are read with the linked ones.</summary>
    internal void Outdate(ChangedState? now)
    {
        WorkItems.Outdate(now is null ? null : now.In);
        if (now is not null)
        {
            ShowMentions([.. _mentioned.Items.Select(now.In)], _mentioned.PullRequests);
        }
    }

    /// <summary>It is on no screen any more: nothing more is read for it.</summary>
    internal void Close()
    {
        _isClosed = true;
        Details.Stop();
        Files.Stop();
        WorkItems.Stop();
        _files.Clear();
    }

    /// <summary>What was read of <paramref name="file"/>, when it is still the same version.</summary>
    internal (LoadedFileDiff Diff, DateTimeOffset ReadAt)? Kept(ChangedFile file, FileVersions? versions) =>
        _files.Find(k => k.Of == VersionOf(file, versions)) is { } kept ? (kept.Diff, kept.ReadAt) : null;

    /// <summary>Keeps the last <see cref="MaxKeptFiles"/> files read, so going back to one needs no request.</summary>
    internal void Keep(ChangedFile file, FileVersions? versions, LoadedFileDiff diff, DateTimeOffset readAt)
    {
        if (_isClosed)
        {
            return;
        }

        _files.RemoveAll(k => k.Of.File.Path == file.Path);
        _files.Add(new(VersionOf(file, versions), diff, readAt));
        if (_files.Count > MaxKeptFiles)
        {
            _files.RemoveAt(0);
        }
    }

    // The ids of its two sides say which version it is; without one the commits do.
    private static (ChangedFile File, FileVersions? Versions) VersionOf(ChangedFile file, FileVersions? versions)
    {
        var isKnown = (file.ObjectId is not null || file.Kind == FileChangeKind.Deleted) && (file.OriginalObjectId is not null || file.Kind == FileChangeKind.Added);
        return (file, isKnown ? null : versions);
    }

    private async Task<bool> ReadDetailsAsync()
    {
        var moment = Moment();
        if (!await Details.RunAsync(ct => LoadPullRequests.ByIdAsync(_connection, Id, ct)))
        {
            return false;
        }

        WasRead?.Invoke(Details.Value!.Snapshot, moment);
        return true;
    }

    // The files are of the last push, which can be another than the pull request said a moment before. Known before they are shown.
    private Task<bool> ReadFilesAsync(PullRequestSnapshot of) => Files.RunAsync(async ct =>
    {
        var files = await LoadPullRequestFiles.LoadAsync(_connection, of, ct);
        _filesAt = (files, files.Versions?.SourceCommit ?? of.SourceCommit);
        return files;
    });

    private Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return Task.CompletedTask;
        }

        // One read at a time: whoever asks meanwhile waits for the same one.
        return _reading is { IsCompleted: false } running ? running : _reading = RunAsync();

        async Task RunAsync()
        {
            if (!pulled && Stops is not null)
            {
                return;
            }

            var isNew = pulled || Details.IsDue;
            if (isNew)
            {
                if (!await ReadDetailsAsync() || _isClosed)
                {
                    return;
                }

                ShowMentions([], []);
            }

            if (Details is not { Trouble: null, Value: { } details })
            {
                return;
            }

            // Of the same moment as the pull request: read again with it, else only what failed.
            await Task.WhenAll(
                isNew || Files.IsDue ? ReadFilesAsync(details.Snapshot) : Task.CompletedTask,
                isNew || WorkItems.IsDue ? RunWorkItemsAsync(details) : Task.CompletedTask);
        }
    }

    // Another scope than the pull request itself, which this token has just read.
    private async Task RunWorkItemsAsync(PullRequestDetails details)
    {
        await WorkItems.RunAsync(ct => ReadWorkItemsAsync(details, ct));
        WorkItems.TokenWorks();
    }

    // The linked work items and those the texts mention in one batch; then the other mentions.
    private async Task<IReadOnlyList<WorkItemRow>> ReadWorkItemsAsync(PullRequestDetails details, CancellationToken cancellationToken)
    {
        var (mentionedItems, mentionedPullRequests) = PullRequestMentions.Ids(details.Snapshot.Description, details.Threads);
        var linked = await LoadPullRequestConversation.WorkItemIdsAsync(_connection, details.Snapshot, cancellationToken);
        var items = await _linked.LoadAsync([.. linked.Union(mentionedItems)], cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ShowMentions(items, []);

        var known = PullRequestMentions.People(details.Snapshot, details.Threads, _connection.UserId, _connection.UserName).Select(p => p.Id);
        await PullRequestMentions.ReadPeopleAsync(
            _connection, PullRequestMentions.PeopleIds(details.Snapshot.Description, details.Threads), known, NullAppLog.Instance, cancellationToken);
        var pullRequests = await PullRequestMentions.LoadPullRequestsAsync(
            _connection, [.. mentionedPullRequests.Where(i => i != Id)], _lists.Find, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ShowMentions(items, pullRequests);
        return [.. items.Where(i => linked.Contains(i.Id)).Select(WorkItemRow.Of)];
    }

    private void ShowMentions(IReadOnlyList<LinkedWorkItem> items, IReadOnlyList<MentionedPullRequest> pullRequests)
    {
        _mentioned = (items, pullRequests);
        Mentions.Show(
            items,
            pullRequests,
            PullRequestMentions.People(Details.Value?.Snapshot, Details.Value?.Threads, _connection.UserId, _connection.UserName,
                _connection.UserDescriptor, _connection.Descriptors, _connection.IdentityNames));
    }

    private sealed record KeptFile((ChangedFile File, FileVersions? Versions) Of, LoadedFileDiff Diff, DateTimeOffset ReadAt);
}
