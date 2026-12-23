using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The drafts on the pull request a pane shows (<see cref="PullRequestComments.Drafts"/>): their cards on the Comments tab,
/// in their threads and in the diff, and what is done with them. Saving, editing and discarding stay on this computer;
/// only <see cref="PublishDrafts"/> sends, and it always asks. A draft is never a thread: no count of unresolved comments,
/// notification or thread order knows it.
/// </summary>
public sealed partial class PullRequestDrafts : ObservableObject
{
    /// <summary>The pane's width from which the Comments tab says "3 drafts" and not only the number.</summary>
    internal const double WordsFrom = 560;

    private readonly PullRequestDetailViewModel _pane;
    private readonly IPullRequestDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly PullRequestMentions _mentions;
    private readonly Dictionary<Guid, DraftRow> _rows = [];

    // What the threads said of the drafts not known to have arrived, by draft and when it was sent.
    private readonly Dictionary<(Guid Id, DateTimeOffset? SentAt), (DraftCheck Check, DateTimeOffset At)> _checks = [];
    private ConnectionDrafts? _store;
    private DiffPosition? _pendingLine;
    private int _shownPullRequest;

    internal PullRequestDrafts(PullRequestDetailViewModel pane, IPullRequestDetailHost lists, ActionPipeline actions, PullRequestMentions mentions)
    {
        _pane = pane;
        _pane.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PullRequestDetailViewModel.PaneWidth))
            {
                IsNarrow = _pane.PaneWidth < WordsFrom;
            }
        };
        _lists = lists;
        _actions = actions;
        _mentions = mentions;
    }

    /// <summary>The connection's drafts; null: none are offered (a pane built alone, as some tests do).</summary>
    public ConnectionDrafts? Store
    {
        get => _store;
        set
        {
            _store?.Changed -= OnStoreChanged;
            _store = value;
            _store?.Changed += OnStoreChanged;
        }
    }

    /// <summary>The threads read to see whether a draft arrived: one request, only while there is such a draft.</summary>
    public SelectionLoad Check { get; } = new();

    /// <summary>The drafts the Comments tab shows above the threads: all but the replies, which are in their thread.</summary>
    public ObservableCollection<DraftRow> Cards { get; } = [];

    /// <summary>Every draft on the pull request, in the order written.</summary>
    public IReadOnlyList<DraftRow> All { get; private set; } = [];

    public bool HasDrafts => All.Count > 0;

    public bool ShowsBanner => HasDrafts || Problem is not null;

    /// <summary>After the Comments tab's count: <c>3 drafts</c>, or empty.</summary>
    public string TabText => !HasDrafts ? string.Empty : IsNarrow ? All.Count.ToString(CultureInfo.InvariantCulture) : DraftRules.Count(All.Count);

    /// <summary>In a narrow pane, where the tab has only the number: <c>3 drafts</c>.</summary>
    public string? TabDescription => HasDrafts && IsNarrow ? DraftRules.Count(All.Count) : null;

    /// <summary>The pane has no room for the words on its tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TabText), nameof(TabDescription))]
    public partial bool IsNarrow { get; set; }

    /// <summary><c>3 drafts that only you see</c>.</summary>
    public string Heading => $"{DraftRules.Count(All.Count)} that only you see";

    private int Publishable => All.Count(d => d.CanPublish);

    public bool CanPublishAny => Publishable > 0;

    /// <summary><c>Publish 3…</c>: those that can go now.</summary>
    public string PublishText => $"Publish {Publishable.ToString(CultureInfo.InvariantCulture)}…";

    /// <summary>The drafts file could not be read or used, in words, or null.</summary>
    public string? Problem => _store?.Problem;

    /// <summary>How the last publishing ended when not all were taken, until the drafts are gone or it is dismissed.</summary>
    [ObservableProperty]
    public partial PublishResult? Result { get; private set; }

    /// <summary>A draft to bring into view.</summary>
    public event EventHandler<DraftRow>? Revealed;

    internal DateTimeOffset Now => _lists.Now;

    internal void Detach() => Store = null;

    /// <summary>"Save as draft" in the dialog of a new comment on the pull request.</summary>
    internal MessageDraft? ForNewComment(PullRequestSnapshot pr) => Offer(pr, CommentDraftKind.New, d => d);

    /// <inheritdoc cref="ForNewComment"/>
    internal MessageDraft? ForReply(ThreadSubject subject) =>
        Offer(subject.PullRequest, CommentDraftKind.Reply, d => d with { ThreadId = subject.Thread.Id, ThreadName = subject.Thread.Name });

    /// <inheritdoc cref="ForNewComment"/>
    internal MessageDraft? ForLine(LineCommentSubject subject)
    {
        var lines = DraftRules.Lines(subject.Anchor, DraftRules.TextOf(_pane.FileDiff.Loaded?.Diff, subject.Anchor));
        return Offer(subject.PullRequest, CommentDraftKind.Line, d => d with { Lines = lines });
    }

    /// <summary>
    /// <paramref name="request"/> (a vote, auto-complete) with a box naming the drafts nobody sees yet, when there are any.
    /// It never publishes them.
    /// </summary>
    internal ActionRequest Naming(ActionRequest request, string doing)
    {
        if (!HasDrafts)
        {
            return request;
        }

        return request with
        {
            Offer = new ActionOffer(All.Count == 1 ? "Look at it" : "Look at them", () =>
            {
                _actions.Cancel();
                Show();
                return Task.CompletedTask;
            })
            {
                Heading = $"You have {DraftRules.Count(All.Count)} that nobody sees yet",
                Line = $"{doing} does not publish {(All.Count == 1 ? "it" : "them")}",
            },
        };
    }

    /// <summary><c>publish-drafts</c>, <c>show-drafts</c>; null for another name.</summary>
    internal bool? StartAction(string name)
    {
        if (PullRequestActions.ShowDrafts.Is(name))
        {
            return Show();
        }

        if (!PullRequestActions.PublishDrafts.Is(name))
        {
            return null;
        }

        if (!CanPublishAny)
        {
            return false;
        }

        _ = PublishAllAsync();
        return true;
    }

    /// <summary>The Comments tab, at the first draft.</summary>
    public bool Show()
    {
        if (!HasDrafts)
        {
            return false;
        }

        Reveal(All[0]);
        return true;
    }

    [RelayCommand]
    private void ShowResult()
    {
        if (Result is { } result && (_rows.GetValueOrDefault(result.DraftId) ?? (HasDrafts ? All[0] : null)) is { } row)
        {
            Reveal(row);
        }
    }

    [RelayCommand]
    private void DismissResult() => Result = null;

    private void Reveal(DraftRow row)
    {
        _pane.ShowTab(PullRequestTab.Comments);
        if (row.Draft.Kind == CommentDraftKind.Reply && _pane.Comments.RowOf(row.Draft.ThreadId) is { } thread)
        {
            _pane.Comments.ShowAllThreads();
            _pane.Comments.SelectThread(thread);
        }

        Revealed?.Invoke(this, row);
    }

    /// <summary>Every draft that can go, in the order shown; the others are named with why not.</summary>
    [RelayCommand]
    private Task PublishAllAsync() => PublishAsync([.. All.Where(d => d.CanPublish)], onFile: false);

    internal async Task PublishAsync(IReadOnlyList<DraftRow> drafts, bool onFile)
    {
        if (_store is not { } store || _pane.Selected is not { Snapshot: { } pr } row || drafts.Count == 0)
        {
            return;
        }

        _pane.Selection.Claim();
        IReadOnlyList<string> leftOut = drafts.Count == 1 && All.Count(d => d.CanPublish) > 1 ? []
            : [.. All.Where(d => !drafts.Contains(d) && !d.CanPublish).Select(d => $"{d.Heading}: {d.Blocked}")];
        var id = row.Id;
        await _actions.RunAsync(PublishDrafts.Create(_lists.Connection, pr, store, drafts, leftOut, onFile, result =>
        {
            // The user may look at another pull request by now; the notice said it then, and the cards say it when they return.
            if (_shownPullRequest == id)
            {
                Result = result;
            }
        }, _pane.RefreshOf(row)));
    }

    internal async Task EditAsync(DraftRow row)
    {
        if (_store is not { } store || !row.CanEdit)
        {
            return;
        }

        var draft = row.Draft;
        var request = new ActionRequest("Edit the draft", "Saves it on this computer; nothing is sent.", string.Empty, "Save draft", _ => Task.CompletedTask)
        {
            Name = "edit-draft",
            Subject = row.Where ?? row.Heading,
            Comment = new ActionComment("Draft (Ctrl+S saves)", "Write your draft. Markdown works; Enter starts a new line, Ctrl+S saves.", _ => string.Empty, (_, _) => Task.CompletedTask)
            {
                IsRequired = true,
                IsMultiline = true,
                Draft = new MessageDraft(typed =>
                {
                    store.Save(draft with { Text = typed.Text, Mentions = typed.Mentions, SavedAt = _lists.Now, Refusal = null });
                    return "Draft saved on this computer.";
                })
                {
                    IsEdit = true,
                    Initial = new DraftText(draft.Text, draft.Mentions),
                },
            },
        };
        await _actions.RunAsync(request.WithPreviewMentions(_mentions.PeopleOnly).WithMentions(_pane.MentionLookup()));
    }

    /// <summary>Deletes one draft at once, with Undo.</summary>
    internal void Discard(DraftRow row)
    {
        var draft = row.Draft;
        Try(store =>
        {
            store.Discard(draft.Id);
            _actions.ReportLocal("Draft discarded.", () => Try(s => s.Save(draft)));
        });
    }

    /// <summary>Asks, then deletes every draft on the pull request.</summary>
    [RelayCommand]
    private async Task DiscardAllAsync()
    {
        if (_store is not { } store || _pane.Selected?.Snapshot is not { } pr || !HasDrafts)
        {
            return;
        }

        var ids = All.Where(d => d.CanDiscard).Select(d => d.Id).ToList();
        await _actions.RunAsync(ActionRequest.ForLocalChoice(
            $"Discard {DraftRules.Count(ids.Count)} on !{pr.Id}?",
            "Deletes them from this computer, where they are the only copy. Nothing is sent to Azure DevOps.",
            pr.About,
            "Discard",
            _ =>
            {
                try
                {
                    store.Discard(ids);
                    return Task.CompletedTask;
                }
                catch (DraftsNotSavedException ex)
                {
                    throw new ActionFailedException(ex.Message, ex);
                }
            },
            "Discarding…",
            $"Discarded {DraftRules.Count(ids.Count)}.") with
        { Name = "discard-drafts", IsDestructive = true, StartsOnCancel = true });
    }

    internal void ShowLine(DraftRow row)
    {
        if (row.Place is not { } place || !row.CanShowLine)
        {
            return;
        }

        _pendingLine = new DiffPosition(place.Anchor.Side, place.Anchor.EndLine);
        if (!_pane.StartAction(PullRequestActions.OpenFilePrefix + place.Anchor.FilePath))
        {
            _pendingLine = null;
        }
    }

    /// <summary>A file's diff shows: at the line a draft's Show in diff asked for, when there is one.</summary>
    internal void DiffRead()
    {
        if (_pendingLine is { } line)
        {
            _pendingLine = null;
            _pane.FileDiff.GoToLine(line.Side, line.Line);
        }
    }

    internal Task CopyAsync(DraftRow row) => _actions.RunAsync(ActionRequest.Copy("the draft", row.Text, "Copied the draft", _pane.CopyTextAsync));

    /// <summary>A reply whose thread is gone becomes a draft of a new comment on the pull request.</summary>
    internal void MakeNew(DraftRow row) => Try(store =>
        store.Save(row.Draft with { Kind = CommentDraftKind.New, ThreadId = null, ThreadName = null, Refusal = null }));

    /// <summary>The user decided that it did not arrive: a draft again, which says that it was sent once.</summary>
    internal void KeepAsDraft(DraftRow row) => Try(store => store.Save(row.Draft with
    {
        State = CommentDraftState.Kept,
        Refusal = "It was sent once without a clear answer; look at the comments before you publish it again.",
        SentText = null,
        SentAt = null,
        SentLine = null,
        SentOnFile = false,
    }));

    internal void CheckAgain()
    {
        _checks.Clear();
        Show(_pane.Selected);
    }

    private void Try(Action<ConnectionDrafts> change)
    {
        if (_store is not { } store)
        {
            return;
        }

        try
        {
            change(store);
        }
        catch (DraftsNotSavedException ex)
        {
            _actions.ReportFailure(ex.Message);
        }
    }

    private MessageDraft? Offer(PullRequestSnapshot pr, CommentDraftKind kind, Func<CommentDraft, CommentDraft> on)
    {
        if (_store is not { } store)
        {
            return null;
        }

        CommentDraft Draft(DraftText typed) => on(new CommentDraft
        {
            Id = Guid.NewGuid(),
            Project = _lists.Connection.Project,
            RepositoryId = pr.RepositoryId,
            PullRequestId = pr.Id,
            Kind = kind,
            Text = typed.Text,
            Mentions = typed.Mentions,
            SavedAt = _lists.Now,
        });

        return new MessageDraft(typed =>
        {
            store.Save(Draft(typed));
            return "Saved as a draft. Only you see it, in this app on this computer.";
        })
        {
            Keep = (typed, sent, error) =>
            {
                // Refused: a draft again. Anything else may have arrived, and the threads are read to see.
                var refused = error is AdoApiException { WriteMayHaveArrived: false } or ActionNotSentException;
                var kept = store.Keep(refused
                    ? Draft(typed) with { Refusal = error is ActionNotSentException ? error.Message : $"Azure DevOps did not take it: {error.Message}" }
                    : Draft(typed) with { State = CommentDraftState.Unknown, SentText = sent, SentAt = _lists.Now });
                return kept
                    ? "Your text is kept as a draft."
                    : "Your text is kept as a draft until the app closes; it could not be saved on this computer.";
            },
        };
    }

    private void OnStoreChanged(object? sender, EventArgs e)
    {
        Show(_pane.Selected);
        _pane.FileDiff.DraftsChanged();
        _pane.Top.Refresh();
    }

    /// <summary>The threads, the files or a diff were read, or another pull request is shown.</summary>
    internal void Show(PullRequestRowViewModel? row)
    {
        if (_store is null)
        {
            return;
        }

        if (_shownPullRequest != (row?.Id ?? 0))
        {
            _shownPullRequest = row?.Id ?? 0;
            _rows.Clear();
            _checks.Clear();
            Result = null;
        }

        var pr = row?.Snapshot;
        var drafts = pr is null ? [] : _store.On(pr.RepositoryId, pr.Id);
        foreach (var gone in _rows.Keys.Where(id => drafts.All(d => d.Id != id)).ToList())
        {
            _rows.Remove(gone);
        }

        StartCheck(row, drafts);
        var closed = pr is null ? null : PullRequestRules.Closed(pr)?.Reason;
        All = [.. drafts.Select(draft =>
        {
            var around = SituationOf(draft, row!, closed);
            if (_rows.TryGetValue(draft.Id, out var existing))
            {
                existing.Update(draft, around);
                return existing;
            }

            return _rows[draft.Id] = new DraftRow(this, draft, around);
        })];
        if (All.Count == 0)
        {
            Result = null;
        }

        var filter = _pane.Comments.ThreadFilePath;
        var inThreads = _pane.Comments.ShowDrafts(All);
        KeyedListDiffer.Apply(
            Cards,
            [.. All.Where(d => !inThreads.Contains(d.Id) && (filter is null || d.Draft.Lines?.FilePath == filter))],
            d => d.Id, d => d.Id, d => d, (_, _) => { });
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The drafts on lines of <paramref name="file"/>, with the line each stands under (null: above the rows).</summary>
    internal IReadOnlyList<DiffDraft> On(ChangedFile file)
    {
        if (_pane.Selected is not { Snapshot: { } pr } row)
        {
            return [];
        }

        // The file's diff may have been read since the cards were shown: where their lines stand now is known from it.
        var drafts = All.Where(d => d.Draft.Lines?.FilePath == file.Path).ToList();
        var closed = PullRequestRules.Closed(pr)?.Reason;
        foreach (var draft in drafts)
        {
            draft.Update(draft.Draft, SituationOf(draft.Draft, row, closed));
        }

        return [.. drafts.Select(d => new DiffDraft(
            d,
            d.Place is { State: DraftLineState.Known, Anchor: var at } && !(file.Since is not null && at.Side == DiffSide.Left) ? new DiffPosition(at.Side, at.EndLine) : null))];
    }

    private DraftSituation SituationOf(CommentDraft draft, PullRequestRowViewModel row, string? closed)
    {
        var file = draft.Lines is { } on ? _pane.ShownFile(on.FilePath) : null;
        var place = draft.Lines is { } lines ? DraftRules.Place(lines, _pane.LatestIteration, file, file is null ? null : _pane.FileDiff.ReadOf(file)?.Diff) : null;
        var gone = draft.Kind == CommentDraftKind.Reply && row.Threads is { } threads && threads.All(t => t.Id != draft.ThreadId);
        var (check, at) = Check.IsLoading ? (DraftCheck.Reading, null)
            : _checks.TryGetValue((draft.Id, draft.SentAt), out var known) ? (known.Check, (DateTimeOffset?)known.At)
            : Check.Failed ? (DraftCheck.Failed, null)
            : (DraftCheck.NotRead, null);
        return draft.State == CommentDraftState.Unknown
            ? new DraftSituation(place, gone, closed, check, at, file is not null || _pane.LatestIteration == 0)
            : new DraftSituation(place, gone, closed, DraftCheck.NotRead, null, file is not null || _pane.LatestIteration == 0);
    }

    // The read starts after the sending ended, so a comment that arrived is in it.
    private void StartCheck(PullRequestRowViewModel? row, IReadOnlyList<CommentDraft> drafts)
    {
        var unknown = drafts.Where(d => d.State == CommentDraftState.Unknown && !_checks.ContainsKey((d.Id, d.SentAt))).ToList();
        if (unknown.Count == 0 || Check.IsLoading || row?.Snapshot is not { } pr || _lists.Connection.UserId is not { } me)
        {
            return;
        }

        var connection = _lists.Connection;
        Check.Start(
            ct => LoadPullRequestConversation.ThreadsAsync(connection, pr, ct),
            threads =>
            {
                foreach (var draft in unknown)
                {
                    _checks[(draft.Id, draft.SentAt)] = (DraftRules.Arrived(draft, threads, me) ? DraftCheck.Arrived : DraftCheck.NotThere, _lists.Now);
                }
            },
            "Could not read the comments",
            end =>
            {
                if (end == SelectionLoadEnd.Failed)
                {
                    foreach (var draft in unknown)
                    {
                        _checks[(draft.Id, draft.SentAt)] = (DraftCheck.Failed, _lists.Now);
                    }
                }

                if (end != SelectionLoadEnd.Stopped)
                {
                    Show(_pane.Selected);
                }
            });
    }
}

/// <summary>A draft in a file's diff: under a line, or above the rows when its line is not known there.</summary>
internal sealed record DiffDraft(DraftRow Row, DiffPosition? At);
