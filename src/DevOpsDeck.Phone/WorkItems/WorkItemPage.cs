using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Sprints;

namespace DevOpsDeck.Phone.WorkItems;

/// <summary>A work item with what only its own page shows.</summary>
/// <param name="Item">The work item.</param>
/// <param name="Type">Its type's states and colour; null for another project's item, whose types are not this project's.</param>
/// <param name="Details">Its texts, tags and links.</param>
public sealed record WorkItemRead(WorkItemSnapshot Item, WorkItemTypeStates? Type, WorkItemDetails Details);

/// <summary>The work items around one.</summary>
/// <param name="Parent">Its parent, or null when it has none or it cannot be read.</param>
/// <param name="Children">What is under it, in the order its links list them.</param>
/// <param name="Counted">What is under it in this project, with the states of its types.</param>
public sealed record WorkItemFamily(WorkItemRow? Parent, IReadOnlyList<WorkItemRow> Children, WorkItemList Counted)
{
    /// <summary><c>1 of 3 tasks and bugs done</c>, or null with none.</summary>
    public StoryProgress? Progress => Counted.Items is [{ ParentId: { } id }, ..] ? WorkItemRules.Progress(Counted, id) : null;
}

/// <summary>A pull request linked to a work item.</summary>
/// <param name="Id">The number.</param>
/// <param name="Title">Its title, or why there is none.</param>
/// <param name="State"><c>Active</c>, or null when it was not read.</param>
/// <param name="Status">The state's colour.</param>
/// <param name="Browser">Where the browser shows it, when the app cannot: it is in another project. Else null.</param>
public sealed record LinkedPullRequestRow(int Id, string Title, string? State, StatusKind Status, Uri? Browser);

/// <summary>
/// One work item: read when it is opened or come back to and what is shown is old (<see cref="Load{T}.IsDue"/>), and when
/// pulled down. Two requests for the item and its texts; then one for its parent and what is under it, one for its
/// discussion and one for each linked pull request, at most <see cref="LoadWorkItemPullRequests.MaxReads"/>; names of
/// mentioned people and work items only when its texts mention some nothing read so far names. Kept in memory only.
/// </summary>
public sealed class WorkItemPage
{
    private readonly ActiveConnection _connection;
    private readonly PhoneLists _lists;
    private readonly SprintsPage _sprints;
    private readonly TimeProvider _time;
    private readonly LinkedWorkItems _reader;

    // Not a part of the page: a mention that cannot be read stays as it is written. But a refusal of it counts.
    private readonly Load<IReadOnlyList<LinkedWorkItem>> _mentioned;
    private IReadOnlyList<LinkedWorkItem> _near = [];
    private Task? _reading;

    // What _reading is: the work item alone; or all of it, begun or waiting for what was asked before (and then whether it was pulled).
    private bool _isItemAlone;
    private bool? _waitsPulled;
    private int _waiting;
    private bool _isClosed;

    internal WorkItemPage(int id, ActiveConnection connection, PhoneLists lists, SprintsPage sprints, TimeProvider time)
    {
        Id = id;
        _connection = connection;
        _lists = lists;
        _sprints = sprints;
        _time = time;
        _reader = new LinkedWorkItems(connection, lists.States);
        _mentioned = new(ReadSubject.LinkedWorkItems, time);
        Read = new(ReadSubject.WorkItem, time);
        Family = new(ReadSubject.LinkedWorkItems, time);
        PullRequests = new(ReadSubject.LinkedPullRequests, time);
        Discussion = new(ReadSubject.Discussion, time);
        Read.Changed += () =>
        {
            Changed?.Invoke();
            if (Read is { IsReading: false, IsOutdated: false, Trouble: null, IsStored: false, Value.Item.State: { } state })
            {
                WasRead?.Invoke(state);
            }
        };
        Family.Changed += () => Changed?.Invoke();
        PullRequests.Changed += () => Changed?.Invoke();
        Discussion.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>The work item was read, after every change that is known: the state it is in.</summary>
    internal event Action<string>? WasRead;

    /// <summary>Azure DevOps does not show the work item: it is gone, or the person may not see it.</summary>
    internal event Action? WasRefused;

    public int Id { get; }

    public Load<WorkItemRead> Read { get; }

    public Load<WorkItemFamily> Family { get; }

    public Load<IReadOnlyList<LinkedPullRequestRow>> PullRequests { get; }

    /// <summary>The newest comments, the newest first.</summary>
    public Load<WorkItemDiscussion> Discussion { get; }

    /// <summary>The people and work items its texts mention.</summary>
    public WorkItemMentions Mentions { get; } = new();

    /// <summary>The work items of this project around it that were read: its parent, what is under it, and those its texts mention.</summary>
    internal IEnumerable<LinkedWorkItem> Near => _near.Concat(_mentioned.Value ?? []).Where(i => WorkItemRules.OtherProjectOf(i.Snapshot, _connection.Project) is null);

    /// <summary>What keeps the app from asking Azure DevOps anything more for this work item by itself, or null.</summary>
    public Trouble? Stops => new[] { Read.Trouble, Family.Trouble, PullRequests.Trouble, Discussion.Trouble, _mentioned.Trouble }
        .FirstOrDefault(t => t?.StopsReading(_time) == true);

    /// <summary>The work item as far as it is known: read here, else from a list.</summary>
    public WorkItemRow? Shown => Read.Value is { } read
        ? WorkItemRow.Of(LinkedWorkItem.Create(read.Item, read.Type))
        : _sprints.Find(Id) ?? _lists.WorkItems.Value?.FirstOrDefault(r => r.Id == Id);

    /// <summary>Its type's name, as Azure DevOps gives it; before that is known, what it is all the same.</summary>
    public string TypeName => Shown?.Type ?? "Work item";

    public PersonKey? Person => Read.Value is { Item: var item } ? SprintsPage.PersonOf(item) : null;

    /// <summary>The project it is in, when that is not the connected one, else null.</summary>
    public string? OtherProject => Read.Value is { Item: var item } ? WorkItemRules.OtherProjectOf(item, _connection.Project) : null;

    /// <summary>Its sprint as the desktop names it; null before it was read.</summary>
    public string? Sprint => Read.Value is { Item: var item }
        ? WorkItemRules.SprintLine(item.IterationPath, [], _sprints.Sprints, TeamBacklog.Known(_connection)?.BacklogIterationPath ?? _sprints.BacklogPath)
        : null;

    /// <summary><c>Tasks and bugs</c> under a story, else <c>Child items</c>: an epic has other things under it.</summary>
    public string ChildrenTitle => Shown is { } item && _sprints.IsStory(item.Type) ? "Tasks and bugs" : "Child items";

    /// <summary>
    /// Reads what is due, however often it is asked. Nothing at all while the token is refused or Azure DevOps asks to
    /// wait, whichever part was told so.
    /// </summary>
    public Task OpenAsync() => ReadAsync(pulled: false);

    /// <summary>Reads it again (pulled down).</summary>
    public Task RefreshAsync() => ReadAsync(pulled: true);

    /// <summary>Reads the discussion again, and nothing else that is not new in it: after a comment, and before one is sent again.</summary>
    public async Task ReadCommentsAsync()
    {
        _waiting++;
        Changed?.Invoke();
        while (_reading is { IsCompleted: false } running)
        {
            await running;
        }

        _waiting--;
        if (Read.Value is not { } read)
        {
            await OpenAsync();
        }
        else if (!_isClosed)
        {
            // Not the page's one read: whoever asks for all of it meanwhile gets that, and it takes the place of this.
            if (await Discussion.RunAsync(ct => ReadDiscussionAsync(read, ct)) && !_isClosed)
            {
                await ReadMentionsAsync(read);
            }
        }
    }

    /// <summary>
    /// Reads the work item itself again, and nothing around it: after its state or a text of it was changed, or may have been. It is the page's one
    /// read meanwhile. Nothing while the token is refused or Azure DevOps asks to wait.
    /// </summary>
    /// <param name="withNames">Whether to ask who and what its texts name that is not known yet: one of them was changed.</param>
    internal Task ReadItemAgainAsync(bool withNames = false)
    {
        _isItemAlone = true;
        return _reading = RunAsync(_reading);

        async Task RunAsync(Task? before)
        {
            if (before is { IsCompleted: false })
            {
                await before;
            }

            if (!_isClosed && Stops is null && await ReadItselfAsync() && !_isClosed)
            {
                ShowMentions();
                if (withNames && Read.Value is { } read)
                {
                    await ReadMentionsAsync(read);
                }
            }
        }
    }

    /// <summary>A text of it was changed, or may have been, by this app or by somebody else: what is shown is read again when it is shown next.</summary>
    internal void OutdateTexts() => Read.Outdate(null);

    /// <summary>The state of a work item was changed, of this one or one around it: to what, or null when that is not known.</summary>
    internal void Outdate(int id, ChangedState? now)
    {
        if (id == Id)
        {
            Read.Outdate(now is null ? null : r => r with { Item = now.In(r.Item) });
        }
        else
        {
            Family.Outdate(now is null ? null : now.In);
        }

        // One that is only mentioned is not known any more, and so it is read again.
        _near = now is null ? [.. _near.Where(i => i.Id != id)] : [.. _near.Select(now.In)];
        _mentioned.Outdate(items => now is null ? [.. items.Where(i => i.Id != id)] : [.. items.Select(now.In)]);
        ShowMentions();
    }

    /// <summary>The discussion is being read, or will be when what is read before it is there.</summary>
    public bool IsReadingComments => _waiting > 0 || Read.IsReading || Discussion.IsReading;

    /// <summary>It is on no screen any more: nothing more is read for it.</summary>
    internal void Close()
    {
        _isClosed = true;
        Read.Stop();
        Family.Stop();
        PullRequests.Stop();
        Discussion.Stop();
        _mentioned.Stop();
    }

    private Task ReadAsync(bool pulled)
    {
        if (_isClosed)
        {
            return Task.CompletedTask;
        }

        // One read at a time: whoever asks meanwhile waits for the same one, and for all of it after one of the item alone.
        if (_reading is { IsCompleted: false } running && !_isItemAlone)
        {
            _waitsPulled = _waitsPulled is { } waits ? waits || pulled : null;
            return running;
        }

        _isItemAlone = false;
        _waitsPulled = pulled;
        return _reading = RunAsync(_reading);

        async Task RunAsync(Task? before)
        {
            if (before is { IsCompleted: false })
            {
                await before;
            }

            pulled = _waitsPulled == true;
            _waitsPulled = null;
            if (_isClosed || !pulled && Stops is not null)
            {
                return;
            }

            var isNew = pulled || Read.IsDue;
            if (isNew)
            {
                if (!await ReadItselfAsync() || _isClosed)
                {
                    return;
                }

                ShowMentions();
            }

            if (Read is not { Trouble: null, Value: { } read })
            {
                return;
            }

            // Of the same moment as the work item: read again with it, else only what failed.
            Task[] parts =
            [
                .. isNew || Family.IsDue ? [RunFamilyAsync(read)] : Array.Empty<Task>(),
                .. isNew || PullRequests.IsDue ? [RunPullRequestsAsync(read)] : Array.Empty<Task>(),
                .. isNew || Discussion.IsDue ? [RunDiscussionAsync(read)] : Array.Empty<Task>(),
            ];
            await Task.WhenAll(parts);
            if (!_isClosed && Stops is null && (parts.Length > 0 || _mentioned.IsDue))
            {
                await ReadMentionsAsync(read);
            }
        }
    }

    private async Task<bool> ReadItselfAsync()
    {
        var isRead = await Read.RunAsync(ReadItemAsync);
        if (Read is { IsReading: false, Trouble.Kind: TroubleKind.CannotBeRead or TroubleKind.MissingScope } && !_isClosed)
        {
            WasRefused?.Invoke();
        }

        return isRead;
    }

    private async Task<WorkItemRead> ReadItemAsync(CancellationToken cancellationToken)
    {
        var item = _reader.LoadWithStatesAsync([Id], cancellationToken);
        var details = LoadWorkItemDetails.RunAsync(_connection, Id, cancellationToken);
        await Task.WhenAll(item, details);
        return await item is [var (snapshot, type), ..]
            ? new WorkItemRead(snapshot, type, await details)
            : throw new AdoApiException(AdoErrorKind.NotFound, "Azure DevOps returned no such work item.");
    }

    private async Task RunFamilyAsync(WorkItemRead read)
    {
        await Family.RunAsync(async ct =>
        {
            var ids = read.Details.ChildIds.Concat(read.Item.ParentId is { } parent ? [parent] : Array.Empty<int>()).Distinct().ToList();
            var found = await _reader.LoadWithStatesAsync(ids, ct);
            ct.ThrowIfCancellationRequested();
            _near = [.. found.Select(i => LinkedWorkItem.Create(i.Item, i.Type))];
            ShowMentions();
            var children = found.Where(i => read.Details.ChildIds.Contains(i.Item.Id)).ToList();

            // What is done in another project is not known: its states are its own.
            var list = new WorkItemList(
                [],
                [.. children.Where(c => WorkItemRules.OtherProjectOf(c.Item, _connection.Project) is null).Select(c => c.Item with { ParentId = Id })],
                [],
                [.. children.Select(c => c.Type).OfType<WorkItemTypeStates>().DistinctBy(t => t.Type)]);
            return new WorkItemFamily(
                _near.Where(i => i.Id == read.Item.ParentId).Select(WorkItemRow.Of).FirstOrDefault(),
                [.. children.Select(c => WorkItemRow.Of(LinkedWorkItem.Create(c.Item, c.Type)))],
                list);
        });
        Family.TokenWorks();
    }

    // Another scope than the work item itself, which this token has just read. The first refusal ends them all.
    private async Task RunPullRequestsAsync(WorkItemRead read)
    {
        await PullRequests.RunAsync(async ct =>
        {
            var links = read.Details.GitLinks is { } git ? LoadWorkItemPullRequests.LinksOf(git) : [];
            var linked = await LoadWorkItemPullRequests.ReadAsync(
                _connection, links, null, ct, ex => Trouble.Of(ex, ReadSubject.LinkedPullRequests, _time).Kind is not (TroubleKind.CannotBeRead or TroubleKind.Other));
            return [.. linked.Select(RowOf)];
        });
        PullRequests.TokenWorks();
    }

    private async Task RunDiscussionAsync(WorkItemRead read)
    {
        await Discussion.RunAsync(ct => ReadDiscussionAsync(read, ct));
        Discussion.TokenWorks();
    }

    private Task<WorkItemDiscussion> ReadDiscussionAsync(WorkItemRead read, CancellationToken cancellationToken) =>
        LoadWorkItemDiscussion.RunAsync(_connection, Id, cancellationToken, WorkItemRules.OtherProjectOf(read.Item, _connection.Project));

    private async Task ReadMentionsAsync(WorkItemRead read)
    {
        var (items, people) = WorkItemMentions.Ids(
            [read.Details.Description.Markdown, .. read.Details.Sections.Select(s => s.Text.Markdown), .. Comments.Select(c => c.Text.Markdown)]);
        var known = _near.Concat(_mentioned.Value ?? []).Select(i => i.Id).Append(Id).ToHashSet();
        var unknown = items.Where(i => !known.Contains(i)).ToList();
        await _mentioned.RunAsync(async ct =>
        {
            var found = await _reader.LoadWithStatesAsync(unknown, ct);
            await MentionedPeople.ReadAsync(_connection, people, People(read).Ids, NullAppLog.Instance, ct);
            return [.. _mentioned.Value ?? [], .. found.Select(i => LinkedWorkItem.Create(i.Item, i.Type))];
        });
        _mentioned.TokenWorks();
        if (!_isClosed)
        {
            ShowMentions();
        }
    }

    private IReadOnlyList<WorkItemCommentSnapshot> Comments => Discussion.Value?.Comments ?? [];

    private MentionedPeople People(WorkItemRead read)
    {
        var people = new MentionedPeople().Add(SprintsPage.PersonOf(read.Item));
        foreach (var comment in Comments)
        {
            people.Add(comment.Author);
        }

        return people;
    }

    private void ShowMentions()
    {
        if (Read.Value is { } read)
        {
            Mentions.Show([LinkedWorkItem.Create(read.Item, read.Type), .. _near, .. _mentioned.Value ?? []], People(read).ToList(_connection));
        }
    }

    private LinkedPullRequestRow RowOf(LinkedPullRequest pr)
    {
        var (state, status) = pr.State switch
        {
            LinkedPullRequestState.Active => ("Active", StatusKind.Running),
            LinkedPullRequestState.Draft => ("Draft", StatusKind.Neutral),
            LinkedPullRequestState.Completed => ("Completed", StatusKind.Succeeded),
            LinkedPullRequestState.Abandoned => ("Abandoned", StatusKind.Neutral),
            LinkedPullRequestState.Reading or LinkedPullRequestState.OtherProject or LinkedPullRequestState.NotRead or LinkedPullRequestState.ReadFailed => ((string?)null, StatusKind.Neutral),
        };
        var title = pr.PullRequest?.Title is { Length: > 0 } read ? read : pr.State switch
        {
            LinkedPullRequestState.OtherProject => "In another project: opens in the browser",
            LinkedPullRequestState.ReadFailed => "Could not be read",
            LinkedPullRequestState.Reading or LinkedPullRequestState.Active or LinkedPullRequestState.Draft or LinkedPullRequestState.Completed
                or LinkedPullRequestState.Abandoned or LinkedPullRequestState.NotRead => "Pull request",
        };
        var browser = pr.State == LinkedPullRequestState.OtherProject
            ? new Uri($"{_connection.Organization.BaseUri.AbsoluteUri}{pr.Artifact.ProjectId:D}/_git/{pr.Artifact.RepositoryId:D}/pullrequest/{pr.Id}")
            : null;
        return new LinkedPullRequestRow(pr.Id, title, state, status, browser);
    }
}
