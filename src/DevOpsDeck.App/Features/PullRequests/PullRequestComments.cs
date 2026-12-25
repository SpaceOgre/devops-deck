using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The comment threads of the pull request a pane shows (<see cref="PullRequestDetailViewModel.Comments"/>): their rows
/// and order on the Comments tab, the selected thread and its actions, likes, and reading them, tracked to the files'
/// latest iteration once that is known.
/// </summary>
public sealed partial class PullRequestComments : ObservableObject
{
    private readonly PullRequestDetailViewModel _pane;
    private readonly IPullRequestDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly SettingsStore _settings;
    private readonly PullRequestMentions _mentions;
    private readonly BoundActions<ThreadSubject> _bound;
    private readonly Dictionary<int, ThreadRow> _threadRows = [];

    /// <summary>The project the pull request was read in.</summary>
    public ActiveConnection Connection => _lists.Connection;

    internal PullRequestComments(PullRequestDetailViewModel pane, IPullRequestDetailHost lists, ActionPipeline actions, SettingsStore settings, PullRequestMentions mentions)
    {
        _pane = pane;
        _lists = lists;
        _actions = actions;
        _settings = settings;
        _mentions = mentions;
        _settings.Changed += OnSettingsChanged;
        Drafts = new PullRequestDrafts(pane, lists, actions, mentions);
        Editing = new PullRequestEditing(pane, lists, actions, mentions);

        // The second subject: the selected thread of the selected pull request. After a write the list refreshes, and
        // the refresh loads the threads again (ReloadOutdated), so the thread and the row's comment count agree.
        _bound = new BoundActions<ThreadSubject>(actions, () =>
            _pane.Selected?.Snapshot is { } pr && SelectedThread is { } thread ? new ThreadSubject(pr, thread.Thread) : null, pane.Selection.Claim, () => _lists.Connection);
        ReplyAction = _bound.Add(PullRequestActions.Reply, ReplyToThread.Check, t => ReplyToThread.Create(_lists.Connection, t, _pane.RefreshOf(_pane.Selected!), _mentions.PeopleOnly, _pane.MentionLookup()).WithDraft(Drafts.ForReply(t)));
        ResolveThreadAction = _bound.Add(PullRequestActions.ResolveThread, ResolveThread.Check, t => ResolveThread.Create(_lists.Connection, t, _pane.RefreshOf(_pane.Selected!), ThreadStatusOf(_pane.Selected!)) with { UndoBlocked = _pane.UndoBlockedOf(_pane.Selected!) });
        ReactivateThreadAction = _bound.Add(PullRequestActions.ReactivateThread, ReactivateThread.Check, t => ReactivateThread.Create(_lists.Connection, t, _pane.RefreshOf(_pane.Selected!), ThreadStatusOf(_pane.Selected!)) with { UndoBlocked = _pane.UndoBlockedOf(_pane.Selected!) });
    }

    /// <summary>What it reads for the selected pull request; the pane stops, awaits and disposes them with its own.</summary>
    internal SelectionLoad[] Loads => [Threads, TrackedThreads, Drafts.Check];

    /// <summary>The pane is gone: the order set elsewhere is not followed any more.</summary>
    internal void Detach()
    {
        _settings.Changed -= OnSettingsChanged;
        Editing.Detach();
        Drafts.Detach();
    }

    /// <summary>The comments written and not published: on this computer only, never counted as threads.</summary>
    public PullRequestDrafts Drafts { get; }

    /// <summary>Edit of the person's own comments and of the description.</summary>
    public PullRequestEditing Editing { get; }

    internal ThreadRow? RowOf(int? threadId) => threadId is { } id ? _threadRows.GetValueOrDefault(id) : null;

    /// <summary>Puts the draft replies in their threads; returns those that are in one.</summary>
    internal HashSet<Guid> ShowDrafts(IReadOnlyList<DraftRow> drafts)
    {
        var shown = new HashSet<Guid>();
        foreach (var thread in _threadRows.Values)
        {
            var replies = drafts.Where(d => d.Draft.ThreadId == thread.Id).ToList();
            KeyedListDiffer.Apply(thread.Drafts, replies, d => d.Id, d => d.Id, d => d, (_, _) => { });
            shown.UnionWith(replies.Select(d => d.Id));
        }

        OnPropertyChanged(nameof(ResolvedToggleText));
        return shown;
    }

    /// <summary>The selected pull request's comment threads.</summary>
    public SelectionLoad Threads { get; } = new();

    /// <summary>
    /// The threads read again tracked to the latest iteration once the files are known (its own load, so the first read,
    /// which the mentions wait for, is never stopped by it). A failure leaves the untracked threads shown, quietly.
    /// </summary>
    public SelectionLoad TrackedThreads { get; } = new();

    /// <summary>
    /// The unresolved threads (active or pending), in <see cref="ThreadOrder"/>; updated in place by thread id, so a reload
    /// keeps the rows (and their Markdown) of what did not change.
    /// </summary>
    public ObservableCollection<ThreadRow> UnresolvedThreads { get; } = [];

    /// <summary>The resolved threads (fixed, won't fix, closed, by design, or no status), collapsed by default, in <see cref="ThreadOrder"/>.</summary>
    public ObservableCollection<ThreadRow> ResolvedThreads { get; } = [];

    /// <summary>The Comments tab's order drop-down's tooltip: what newest means.</summary>
    public const string ThreadOrderToolTip =
        "The order of the threads: by each thread's latest comment, so a thread that just got a reply counts as new. Within a thread the comments read oldest first.";

    /// <summary>The order of the Comments tab's threads, one choice for every pull request (<c>settings.json</c>'s <c>comments</c>).</summary>
    public ThreadOrder ThreadOrder => _settings.Current.CommentOptions.Order;

    /// <summary>The order drop-down's two choices.</summary>
    public IReadOnlyList<ThreadOrderChoice> ThreadOrderChoices { get; } = ThreadOrderChoice.All;

    /// <summary>The drop-down's choice; a choice set (or null, as a drop-down may write back) sets the order or is ignored.</summary>
    public ThreadOrderChoice SelectedThreadOrder
    {
        get => ThreadOrderChoice.Of(ThreadOrder);
        set
        {
            if (value is not null)
            {
                SetThreadOrder(value.Order);
            }
        }
    }

    /// <summary>
    /// Raised before the Comments tab's threads are updated in place for the same pull request (a refresh, a reply, another
    /// order), and after: the view keeps the thread under the cursor (else the first one in view) where it is on screen,
    /// so new activity that moves threads does not move the list under the reader.
    /// </summary>
    public event EventHandler? ThreadsReordering;

    /// <inheritdoc cref="ThreadsReordering"/>
    public event EventHandler? ThreadsReordered;

    /// <summary>
    /// A click on a comment's thumb: likes it, or removes the signed-in user's like when they like it. Sent at once (a
    /// direct action, Undo in the toast); the thumb changes as soon as Azure DevOps accepts, then the thread is read again.
    /// </summary>
    [RelayCommand]
    private void ToggleLike(ThreadCommentRow? row)
    {
        if (row?.Comment is { } comment)
        {
            StartLike(row.ThreadId, comment.Id, !PullRequestRules.IsLikedBy(comment.Likes, _lists.Connection.UserId));
        }
    }

    /// <summary>Whether the signed-in user (of this pane's connection) likes <paramref name="comment"/>.</summary>
    public bool LikesIt(ThreadComment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return PullRequestRules.IsLikedBy(comment.Likes, _lists.Connection.UserId);
    }

    /// <summary>The comment <paramref name="thread"/>/<paramref name="comment"/> of the selected pull request, or null.</summary>
    public CommentSubject? CommentOf(int thread, int comment) =>
        _pane.Selected is { Snapshot: { } pr, Threads: { } threads }
        && threads.FirstOrDefault(t => t.Id == thread) is { } found
        && found.Comments.FirstOrDefault(c => c.Id == comment) is { } shown
            ? new CommentSubject(pr, found, shown)
            : null;

    /// <summary>What a like started while another action is open or being sent says; nothing is sent.</summary>
    public const string FinishTheOpenActionFirst = "Finish the open action first: the like was not sent.";

    /// <summary>
    /// Likes (or, with <paramref name="like"/> false, removes the like from) a comment of the selected pull request, through
    /// the pipeline as a direct action. False when the comment is not shown or the action does not apply (already liked).
    /// </summary>
    public bool StartLike(int thread, int comment, bool like)
    {
        if (CommentOf(thread, comment) is not { } subject || _pane.Selected is not { } row)
        {
            return false;
        }

        // Not sent, and said, when another action is open or being sent (the pipeline runs one at a time) or the action does
        // not apply (the signed-in user is not known, or the like is already as asked).
        if (_actions.IsBusy)
        {
            _actions.ReportFailure(FinishTheOpenActionFirst);
            return false;
        }

        var me = _lists.Connection.UserId;
        var check = like ? LikeComment.Check(subject, me) : RemoveCommentLike.Check(subject, me);
        if (!check.CanRun)
        {
            _actions.ReportFailure(check.Reason ?? LikeComment.UnknownUser);
            return false;
        }

        _pane.Selection.Claim();
        void Applied(bool liked) => ApplyLike(row, thread, comment, liked);
        var request = (like
            ? LikeComment.Create(_lists.Connection, subject, Applied, _pane.RefreshOf(row))
            : RemoveCommentLike.Create(_lists.Connection, subject, Applied, _pane.RefreshOf(row))) with
        { UndoBlocked = _pane.UndoBlockedOf(row), Connection = _lists.Connection };
        _ = _actions.RunAsync(request);
        return true;
    }

    // After Azure DevOps accepted a like or its removal: the comment shows it at once (the signed-in user added or taken
    // out), until the threads read again say what Azure DevOps holds.
    private void ApplyLike(PullRequestRowViewModel row, int thread, int comment, bool liked)
    {
        if (row.Threads is not { } threads || _lists.Connection.UserId is not { } me)
        {
            return;
        }

        var connection = _lists.Connection;
        row.Threads = [.. threads.Select(t => t.Id != thread ? t : t with
        {
            Comments = [.. t.Comments.Select(c => c.Id != comment ? c : c with
            {
                Likes = liked
                    ? PullRequestRules.IsLikedBy(c.Likes, me) ? c.Likes : [.. c.Likes, new(me.ToString(), connection.UserName ?? "you", Descriptor: connection.UserDescriptor)]
                    : [.. c.Likes.Where(p => !PersonKey.IsSame(p.Id, me))],
            })],
        })];
        if (ReferenceEquals(row, _pane.Selected))
        {
            ShowThreads(row, newSelection: false);
        }
    }

    // like-comment:<thread>:<comment> and remove-like:<thread>:<comment>.
    private static (int Thread, int Comment, bool Like)? LikeTarget(string name)
    {
        foreach (var (prefix, like) in new[] { (PullRequestActions.Like.Name + ":", true), (PullRequestActions.RemoveLike.Name + ":", false) })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && name[prefix.Length..].Split(':') is [var t, var c]
                && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var thread)
                && int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var comment))
            {
                return (thread, comment, like);
            }
        }

        return null;
    }

    /// <summary>Sets and remembers the threads' order and shows them in it; the selected thread stays selected.</summary>
    public void SetThreadOrder(ThreadOrder order)
    {
        if (order == ThreadOrder)
        {
            return;
        }

        // Every pull request pane (this one, home's, one beside) shows it at once: see OnSettingsChanged.
        _settings.Update(s => s with { Comments = s.CommentOptions with { Order = order } });
    }

    // The order shown, so a change of the setting (here or in another pane) shows the threads again only when it differs.
    private ThreadOrder _shownOrder = ThreadOrder.NewestFirst;

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (settings.CommentOptions.Order != _shownOrder)
        {
            ShowThreads(_pane.Selected, newSelection: false);
        }
    }

    /// <summary>
    /// The file whose threads alone the Comments tab shows (a click on a file's comment count), or null for every thread.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThreadFilterOn), nameof(ThreadFilterText))]
    public partial string? ThreadFilePath { get; private set; }

    public bool IsThreadFilterOn => ThreadFilePath is not null;

    /// <summary>The line above the filtered threads: <c>Threads on src/Retry.cs</c>.</summary>
    public string? ThreadFilterText => ThreadFilePath is { } path ? $"Threads on {path.TrimStart('/')}" : null;

    /// <summary>Whether the resolved threads are shown.</summary>
    [ObservableProperty]
    public partial bool IsResolvedExpanded { get; set; }

    /// <summary>
    /// The selected thread, which Reply, Resolve and Reactivate act on: the first unresolved one when the threads load,
    /// then the one clicked or moved to with Shift+J / Shift+K. Null when no thread is shown.
    /// </summary>
    [ObservableProperty]
    public partial ThreadRow? SelectedThread { get; private set; }

    /// <summary>Raised when Shift+J / Shift+K (or the palette) moved the thread selection: the view brings it into view.</summary>
    public event EventHandler<ThreadRow>? ThreadMoved;

    /// <summary>The resolved group's toggle: <c>Resolved · 2</c>.</summary>
    public string ResolvedToggleText => $"Resolved · {ResolvedThreads.Count.ToString(CultureInfo.InvariantCulture)}"
        + (ResolvedThreads.Sum(t => t.Drafts.Count) is > 0 and var drafts ? $" · {DraftRules.Count(drafts)}" : string.Empty);

    public bool HasResolvedThreads => ResolvedThreads.Count > 0;

    /// <summary>
    /// The Comments tab's "Loading the comments…" line: only while no thread is shown yet. Threads read again (a refresh, a
    /// reply just sent) are updated in place without it, so a line coming and going above them does not move the list.
    /// </summary>
    public bool ShowThreadsLoading => Threads.IsLoading && UnresolvedThreads.Count == 0 && ResolvedThreads.Count == 0;

    /// <summary>The comments section's line when it has no threads (and none is loading or failed), or null.</summary>
    public string? NoThreadsText => _pane.Selected?.Threads is { Count: 0 } && !Threads.IsLoading && Threads.Error is null
        ? "No comments yet."
        : _pane.Selected?.Threads is { } threads && threads.Count > 0 && UnresolvedThreads.Count == 0 && !Threads.IsLoading
            ? IsThreadFilterOn ? "Every thread on this file is resolved." : "Every thread is resolved."
            : null;

    /// <summary>Replies in the selected thread (R).</summary>
    public BoundAction ReplyAction { get; }

    /// <summary>Resolves the selected thread (E).</summary>
    public BoundAction ResolveThreadAction { get; }

    /// <summary>Reactivates the selected thread (Shift+E).</summary>
    public BoundAction ReactivateThreadAction { get; }

    /// <summary>What applies to the selected thread changed (its pull request was read again).</summary>
    internal void RefreshActions()
    {
        _bound.Refresh();
        Editing.Refresh();
    }

    /// <summary>Starts an action on the selected thread by name.</summary>
    internal bool StartOnThread(string name) => _bound.Start(name);

    /// <summary>A like by <c>--action</c> or the palette, or the threads' order; null for every other name.</summary>
    internal bool? StartAction(string name)
    {
        if (Drafts.StartAction(name) is { } drafted)
        {
            return drafted;
        }

        if (Editing.StartAction(name) is { } edited)
        {
            return edited;
        }

        if (LikeTarget(name) is { } like)
        {
            return StartLike(like.Thread, like.Comment, like.Like);
        }

        if (name.Equals(PullRequestActions.CommentsNewestFirst, StringComparison.OrdinalIgnoreCase)
            || name.Equals(PullRequestActions.CommentsOldestFirst, StringComparison.OrdinalIgnoreCase))
        {
            SetThreadOrder(name.Equals(PullRequestActions.CommentsNewestFirst, StringComparison.OrdinalIgnoreCase) ? ThreadOrder.NewestFirst : ThreadOrder.OldestFirst);
            return true;
        }

        return null;
    }

    /// <summary>A read of the pull request started, ended or failed: the texts that say so.</summary>
    internal void LoadsChanged()
    {
        OnPropertyChanged(nameof(ResolvedToggleText));
        OnPropertyChanged(nameof(HasResolvedThreads));
        OnPropertyChanged(nameof(NoThreadsText));
        OnPropertyChanged(nameof(ShowThreadsLoading));
    }

    // A thread's status as row's threads were last read (they are read again after every write), for Undo's check.
    private static Func<int, ThreadStatus?> ThreadStatusOf(PullRequestRowViewModel row) =>
        id => row.Threads?.FirstOrDefault(t => t.Id == id)?.Status;

    /// <summary>Whether <paramref name="name"/> is a thread action sent at once (Resolve, Reactivate).</summary>
    internal static bool IsSentAtOnceOnThread(string name) =>
        PullRequestActions.ResolveThread.Is(name)
            || PullRequestActions.ReactivateThread.Is(name);

    /// <summary>
    /// The palette's Resolve or Reactivate, whose title names the thread: acts on thread <paramref name="threadId"/> (selected
    /// first) on any tab, since the title said which thread; false when that thread is gone or the action does not apply.
    /// </summary>
    public bool StartNamedThreadAction(string name, int threadId)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!IsSentAtOnceOnThread(name)
            || UnresolvedThreads.Concat(ResolvedThreads).FirstOrDefault(t => t.Id == threadId) is not { } thread)
        {
            return false;
        }

        SelectThread(thread);
        return _bound.Start(name);
    }

    /// <summary>A file's comment count clicked: the Comments tab shows that file's threads only, until Show all.</summary>
    public void ShowFileThreads(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        ThreadFilePath = path;
        IsResolvedExpanded = false;
        ShowThreads(_pane.Selected, newSelection: false);
        _pane.ShowTab(PullRequestTab.Comments);
    }

    /// <summary>Back to every thread after <see cref="ShowFileThreads"/>.</summary>
    [RelayCommand]
    public void ShowAllThreads()
    {
        ThreadFilePath = null;
        ShowThreads(_pane.Selected, newSelection: false);
    }

    /// <summary>Expands or collapses the selected thread when it is long (V); false when there is none to.</summary>
    public bool ToggleSelectedThread()
    {
        if (SelectedThread is not { IsLong: true } thread)
        {
            return false;
        }

        thread.ToggleExpanded();
        return true;
    }

    /// <summary>
    /// Moves the thread selection by <paramref name="delta"/> across the threads shown (unresolved, then resolved, which
    /// opens on reaching them); from none, to the first. Returns the new thread, or null when there is none to move to.
    /// </summary>
    public ThreadRow? MoveThread(int delta)
    {
        IReadOnlyList<ThreadRow> shown = [.. UnresolvedThreads, .. ResolvedThreads];
        if (shown.Count == 0)
        {
            return null;
        }

        var index = SelectedThread is { } current ? IndexOf(shown, current) : -1;
        var next = index < 0 ? 0 : Math.Clamp(index + delta, 0, shown.Count - 1);
        SelectThread(shown[next]);
        ThreadMoved?.Invoke(this, shown[next]);
        return shown[next];
    }

    /// <summary>Makes <paramref name="thread"/> the selected thread (a click on it).</summary>
    public void SelectThread(ThreadRow? thread)
    {
        if (SelectedThread is { } old)
        {
            old.IsSelected = false;
        }

        SelectedThread = thread;
        if (thread is not null)
        {
            thread.IsSelected = true;
            if (!thread.IsUnresolved)
            {
                IsResolvedExpanded = true;
            }
        }

        _pane.FileDiff.SetSelectedThread(thread);
        _bound.Refresh();
    }

    [RelayCommand]
    public void ToggleResolved() => IsResolvedExpanded = !IsResolvedExpanded;

    [RelayCommand]
    public void ExpandAllThreads() => SetAllThreads(expanded: true);

    [RelayCommand]
    public void CollapseAllThreads() => SetAllThreads(expanded: false);

    private void SetAllThreads(bool expanded)
    {
        foreach (var thread in UnresolvedThreads.Concat(ResolvedThreads).Where(thread => thread.IsLong))
        {
            thread.IsExpanded = expanded;
        }

        IsResolvedExpanded = expanded && HasResolvedThreads;
        if (!expanded && SelectedThread is { IsUnresolved: false })
        {
            SelectThread(UnresolvedThreads.FirstOrDefault());
        }
    }

    /// <summary>The first unresolved thread on <paramref name="file"/>, by line; null when it has none.</summary>
    internal ThreadRow? FirstUnresolvedOn(ChangedFile file) => _threadRows.Values
        .Where(t => t.IsUnresolved && DiffThreads.IsOn(t.Thread, file))
        .OrderBy(t => t.Thread.Anchor?.EndLine ?? 0)
        .ThenBy(t => t.Id)
        .FirstOrDefault();

    // Every thread of the selected pull request, as rows (the Comments tab's filter does not apply to the diff).
    internal List<ThreadRow> DiffThreadRows() => [.. _threadRows.Values.OrderBy(t => t.Id)];

    /// <summary>Reads the threads, tracked to the files' iteration when it is known; else a fresh list's own are used.</summary>
    internal void ReadThreads(PullRequestRowViewModel row, PullRequestSnapshot pr, Lazy<IReadOnlyList<PullRequestThread>>? listedThreads)
    {
        var connection = _lists.Connection;
        // Once the files are read their latest iteration is known, and the threads are read tracked to it.
        var iteration = TrackingIteration(row);
        _threadsReadIteration = iteration;
        var reuseListThreads = iteration == 0 && listedThreads is not null;
        DateTimeOffset? started = reuseListThreads ? null : _lists.Now;
        Threads.Start(
            ct => reuseListThreads
                ? Task.FromResult(listedThreads!.Value)
                : LoadPullRequestConversation.ThreadsAsync(connection, pr, ct, iteration),
            threads => ApplyThreads(row, threads, iteration, reuseListThreads ? null : _lists.Now, read: !reuseListThreads, startedAt: started),
            "Could not load the comments");
    }

    /// <summary>A tab's poll read them: shown when they changed (tracked ones are read again, one request).</summary>
    internal void ApplyPolled(PullRequestRowViewModel row, IReadOnlyList<PullRequestThread> threads)
    {
        Drafts.ThreadsRead(row, threads, startedAt: null);
        if (ThreadsSignature(threads) == ThreadsSignature(row.Threads ?? []))
        {
            return;
        }

        if (row.ThreadsIteration == 0)
        {
            ApplyThreads(row, threads, 0, _lists.Now);
        }
        else
        {
            TrackThreads(row, force: true);
        }
    }

    // What a reader would see of them, to tell whether a poll brought anything new. Kept in memory only.
    private static string ThreadsSignature(IReadOnlyList<PullRequestThread> threads) => string.Join(
        '\n',
        threads.OrderBy(t => t.Id).Select(t =>
            $"{t.Id}|{t.Status}|{t.LastUpdated:O}|{string.Join(';', t.Comments.Select(c => $"{c.Id}:{c.Content}:{c.Likes.Count}"))}"));

    // The iteration the threads read in progress (Threads) are tracked to.
    private int _threadsReadIteration;

    // The latest iteration once the files are read (the diff shows it), else 0: the threads are then read untracked.
    private static int TrackingIteration(PullRequestRowViewModel row) => row.Files?.Versions?.IterationId ?? 0;

    // Keeps the threads the pane shows: an untracked answer (on selection, with an Other row's details, from a refresh)
    // never replaces a tracked one, whose positions are the latest iteration's (the diff's).
    internal void ApplyThreads(PullRequestRowViewModel row, IReadOnlyList<PullRequestThread> threads, int iteration, DateTimeOffset? fetchedAt = null, bool read = true, DateTimeOffset? startedAt = null)
    {
        Drafts.ThreadsRead(row, threads, startedAt);
        if (read)
        {
            _pane.TakeReview(row, threads);
        }

        if (iteration == 0 && row.ThreadsIteration > 0)
        {
            return;
        }

        row.Threads = threads;
        row.ThreadsIteration = iteration;
        Editing.Read(row);
        ShowThreads(row, newSelection: false);
        _pane.ShowMentions(row);
    }

    // Once the files are read (the Files tab, or a diff opened by --action), the threads are read again tracked to their
    // latest iteration, once per iteration: 1 request, so the Comments tab, the Files tab's counts and the diff all show the
    // tracked answer. force: read again even when tracked to that iteration (the threads changed).
    internal void TrackThreads(PullRequestRowViewModel row, bool force)
    {
        var iteration = TrackingIteration(row);
        if (iteration == 0 || row.Snapshot is not { } pr || !ReferenceEquals(row, _pane.Selected) || (!force && row.ThreadsIteration == iteration)
            || (Threads.IsLoading && _threadsReadIteration == iteration))
        {
            return;
        }

        var connection = _lists.Connection;
        var started = _lists.Now;
        TrackedThreads.Start(ct => LoadPullRequestConversation.ThreadsAsync(connection, pr, ct, iteration), threads => ApplyThreads(row, threads, iteration, _lists.Now, startedAt: started), "Could not load the comments");
    }

    // Shows the row's threads (or none), updating the thread rows in place by id: a thread or comment that did not change
    // keeps its row, the selected thread stays selected while it is shown (else the first unresolved one is), and the
    // resolved group stays open or closed. newSelection: another pull request, so its rows start afresh.
    internal void ShowThreads(PullRequestRowViewModel? row, bool newSelection)
    {
        if (!ReferenceEquals(row, _pane.Selected))
        {
            return;
        }

        if (newSelection)
        {
            ThreadFilePath = null;
            _threadRows.Clear();
            UnresolvedThreads.Clear();
            ResolvedThreads.Clear();
            IsResolvedExpanded = false;
        }

        var now = _lists.Now;
        var keep = newSelection ? null : SelectedThread?.Id;
        var all = row?.Threads ?? [];
        foreach (var gone in _threadRows.Keys.Where(id => !all.Any(t => t.Id == id)).ToList())
        {
            _threadRows.Remove(gone);
        }

        var rendering = new CommentRendering(
            _pane.DescriptionImages, _pane.OpenLinkCommand, _mentions, _pane.OpenMentionCommand, _pane.OpenMentionInBrowserCommand, ToggleLikeCommand, () => _lists.Connection.UserId, Editing.EditCommentCommand, Editing.CanEdit);

        // A row for every thread (the diff shows a file's threads whatever the Comments tab's filter); the tab shows the
        // filter's.
        var rows = all
            .Select(t =>
            {
                if (_threadRows.TryGetValue(t.Id, out var existing))
                {
                    existing.Update(t, now);
                    return existing;
                }

                var created = new ThreadRow(t, now, rendering, ReplyAction, ResolveThreadAction, ReactivateThreadAction)
                {
                    ShowInDiff = _pane.ShowThreadInDiffCommand,
                    OpenInEditor = _pane.HasEditor ? _pane.OpenThreadInEditorCommand : null,
                    SendToClaude = _pane.HasClaude ? _pane.SendThreadToClaudeCommand : null,
                };
                _threadRows[t.Id] = created;
                return created;
            })
            .ToList();
        _shownOrder = ThreadOrder;
        var shown = PullRequestRules.InOrder(
            rows.Where(t => ThreadFilePath is null || string.Equals(t.Thread.FilePath, ThreadFilePath, StringComparison.Ordinal)),
            ThreadOrder,
            t => t.Thread);
        if (!newSelection)
        {
            ThreadsReordering?.Invoke(this, EventArgs.Empty);
        }

        KeyedListDiffer.Apply(UnresolvedThreads, [.. shown.Where(t => t.IsUnresolved)], t => t.Id, t => t.Id, t => t, (_, _) => { });
        KeyedListDiffer.Apply(ResolvedThreads, [.. shown.Where(t => !t.IsUnresolved)], t => t.Id, t => t.Id, t => t, (_, _) => { });
        if (!newSelection)
        {
            ThreadsReordered?.Invoke(this, EventArgs.Empty);
        }

        Drafts.Show(row);
        OnPropertyChanged(nameof(ThreadOrder));
        OnPropertyChanged(nameof(SelectedThreadOrder));
        OnPropertyChanged(nameof(ShowThreadsLoading));

        // The selected thread stays while it shows in the tab, or in the open diff.
        var kept = shown.FirstOrDefault(t => t.Id == keep && (t.IsUnresolved || IsResolvedExpanded))
            ?? (_pane.IsDiffOpen && keep is { } id && _threadRows.TryGetValue(id, out var inDiff) && _pane.FileDiff.File is { } file && DiffThreads.IsOn(inDiff.Thread, file) ? inDiff : null);
        _pane.FileDiff.SetThreads(DiffThreadRows(), _pane.LatestIteration, kept ?? SelectedThread, _pane.ThreadsAhead);
        if (!ReferenceEquals(kept, SelectedThread) || kept is null)
        {
            SelectThread(kept ?? (UnresolvedThreads.Count > 0 ? UnresolvedThreads[0] : null));
        }
        else
        {
            _bound.Refresh();
        }

        _pane.ThreadsShown(row);
    }

    private static int IndexOf(IReadOnlyList<ThreadRow> threads, ThreadRow thread)
    {
        for (var i = 0; i < threads.Count; i++)
        {
            if (threads[i].Id == thread.Id)
            {
                return i;
            }
        }

        return -1;
    }
}
