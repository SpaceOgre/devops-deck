using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// What a pull request's pane shows above its tabs (<see cref="PullRequestDetailViewModel.Top"/>): when it was read, what
/// needs attention first, and which buttons the one row has, in which order, with what is in their menus and in More. The
/// actions themselves, their checks, words and requests are the pane's.
/// </summary>
public sealed class PullRequestPaneTop : ObservableObject
{
    private readonly PullRequestDetailViewModel _pane;
    private readonly IPullRequestDetailHost _lists;
    private PullRequestQueueWords? _queue;
    private IReadOnlyList<MenuEntry> _queueEntries = [];

    internal PullRequestPaneTop(PullRequestDetailViewModel pane, IPullRequestDetailHost lists)
    {
        _pane = pane;
        _lists = lists;
    }

    private PullRequestSnapshot? Pr => _pane.Selected?.Snapshot;

    /// <summary>What "New tag…" opens its dialog with; null: a pane built alone, which opens none.</summary>
    public TagContext? Tagging { get; set; }

    /// <summary>New tag…: a completed one, on its merge commit.</summary>
    public BoundAction? NewTag { get; private set; }

    /// <summary>Adds "New tag…" to the pane's actions.</summary>
    internal void AddNewTag(BoundActions<PullRequestSnapshot> actions, Func<ActiveConnection> connection) =>
        NewTag = actions.Add(PullRequestActions.NewTag, TagMergeCommit.Check, async pr =>
            Tagging is { } tagging ? await NewGitTag.CreateAsync(tagging, connection(), TagMergeCommit.StartOf(pr)) : null);

    private bool IsOpen => Pr is { State: PullRequestState.Active };

    private bool IsOwn => Pr is { CreatedByMe: true, IsDraft: false };

    private int MyVote => Pr?.MyVote ?? PullRequestRules.NoVote;

    /// <summary>
    /// The pane shows something older than what holds the pull request knows (its own read is late), or the latest read
    /// failed. Not while it is being read again, and never a closed one, which is not read again.
    /// </summary>
    public bool IsReadOld
    {
        get
        {
            if (_pane.Selected is not { FetchedAt: { } read } row || !IsOpen)
            {
                return false;
            }

            var (at, failed) = _lists.LastRead(row);
            return failed || _pane.Details.Failed || (PaneAttention.IsMuchOlder(read, at) && !_pane.IsLoadingDetails);
        }
    }

    /// <summary>Completed, Abandoned or Draft, beside the id.</summary>
    public PullRequestBadge? Badge => Pr is { } pr ? PullRequestPresenter.StateBadge(pr) : null;

    /// <summary>What needs attention first, or null.</summary>
    public PullRequestAttention? Attention => Pr is { } pr ? PullRequestAttention.Of(pr, _pane.Selected!.Checks, _lists.Now, _queue) : null;

    /// <summary>The queue has priority on it; said on the Merge queue page only.</summary>
    public PullRequestBadge? Priority => _queue is { IsPriority: true } ? new("Priority", Shared.Design.BadgeTone.Waiting) : null;

    public bool OffersReactivate => _pane.IsAbandoned;

    public bool OffersPublish => IsOpen && _pane.IsDraft;

    /// <summary>On my own, completing it is what is left for me to do, so auto-complete comes first.</summary>
    public bool OffersOwnAutoComplete => IsOpen && IsOwn && !_pane.IsAutoCompleteSet;

    public bool OffersOwnAutoCompleteOn => IsOpen && IsOwn && _pane.IsAutoCompleteSet;

    public bool OffersAutoComplete => IsOpen && !IsOwn && !_pane.IsAutoCompleteSet;

    public bool OffersAutoCompleteOn => IsOpen && !IsOwn && _pane.IsAutoCompleteSet;

    /// <summary>No vote of mine (or Azure DevOps reset it): Approve, with the other votes in its menu.</summary>
    public bool OffersVote => IsOpen && MyVote == PullRequestRules.NoVote;

    /// <summary>I voted: the button says so and only opens its menu.</summary>
    public bool OffersGivenVote => IsOpen && MyVote != PullRequestRules.NoVote;

    /// <summary>Votes are off on a draft.</summary>
    public bool CanVoteNow => IsOpen && !_pane.IsDraft;

    /// <summary>Approve is the coloured button on someone else's; Publish or auto-complete is elsewhere.</summary>
    public bool IsApprovePrimary => CanVoteNow && !IsOwn;

    public bool OffersComment => IsOpen;

    /// <summary>My vote in words, on the button that shows it.</summary>
    public string GivenVoteText => MyVote switch
    {
        >= PullRequestRules.Approved => "Approved",
        >= PullRequestRules.ApprovedWithSuggestions => "Approved with suggestions",
        <= PullRequestRules.Rejected => "You rejected",
        _ => "You wait for the author",
    };

    public string GivenVoteShortText => MyVote switch
    {
        > PullRequestRules.NoVote => "Approved",
        <= PullRequestRules.Rejected => "Rejected",
        _ => "Waiting",
    };

    public Shared.Design.StatusKind GivenVoteStatus => PullRequestPresenter.VoteStatus(MyVote);

    /// <summary>The votes, the one given ticked, and Reset below a line once there is one to reset.</summary>
    public IReadOnlyList<MenuEntry> Votes =>
    [
        Vote(_pane.ApproveAction, PullRequestVote.Approve),
        Vote(_pane.ApproveWithSuggestionsAction, PullRequestVote.ApproveWithSuggestions),
        Vote(_pane.WaitForAuthorAction, PullRequestVote.WaitForAuthor) with { Text = "Wait for the author" },
        Vote(_pane.RejectAction, PullRequestVote.Reject),
        .. MyVote == PullRequestRules.NoVote ? Array.Empty<MenuEntry>()
            : [MenuEntry.For(_pane.ResetVoteAction) with { Text = "Reset my vote", StartsGroup = true }],
    ];

    /// <summary>Who set auto-complete and with which merge strategy, and Cancel.</summary>
    public IReadOnlyList<MenuEntry> AutoCompleteOn => Pr is { AutoCompleteSetBy: { } setBy } pr
        ? [new(PullRequestPresenter.AutoCompleteLine(setBy, pr.Completion?.MergeStrategy)), MenuEntry.For(_pane.CancelAutoCompleteAction) with { StartsGroup = true }]
        : [];

    /// <summary>
    /// The pane's own lines of More: the Merge queue page's first, then what is done seldom. A closed pull request takes no
    /// write, so none is listed; a completed one's commit can be tagged.
    /// </summary>
    public IReadOnlyList<MenuEntry> More => Pr is null ? [] :
    [
        .. _queueEntries,
        .. IsOpen && _pane.Comments.Drafts is { CanPublishAny: true } drafts
            ? [new MenuEntry($"Publish my drafts ({drafts.All.Count(d => d.CanPublish)})…", drafts.PublishAllCommand) { Name = PublishDrafts.Name }] : Array.Empty<MenuEntry>(),
        .. IsOpen && _pane.ShowMarkAsDraft ? [MenuEntry.For(_pane.MarkAsDraftAction)] : Array.Empty<MenuEntry>(),
        .. IsOpen ? [MenuEntry.For(_pane.IsFlaggedByMe ? _pane.RemoveFlagAction : _pane.FlagAction)] : Array.Empty<MenuEntry>(),
        .. _pane.HasClaude ? [new MenuEntry("Send to Claude…", _pane.SendToClaudeCommand) { Name = PullRequestActions.SendToClaude }] : Array.Empty<MenuEntry>(),
        .. Pr.State == PullRequestState.Completed ? [MenuEntry.For(NewTag!)] : Array.Empty<MenuEntry>(),
        MenuEntry.For(_pane.CopyIdAction),
        MenuEntry.For(_pane.CopyLinkAction),
        MenuEntry.For(_pane.OpenAction),
    ];

    /// <summary>On my own: its place in the merge queue, or that my own vote does not count.</summary>
    public string? Note => Pr is { } pr ? PullRequestPresenter.OwnNote(pr) : null;

    /// <summary>The Overview's long description is shown whole; remembered per pull request, as its scroll place is.</summary>
    public bool IsDescriptionOpen
    {
        get => _pane.Selected is { } row && _pane.PaneMemory.IsDescriptionOpen(row.Id);
        set
        {
            if (_pane.Selected is { } row && value != IsDescriptionOpen)
            {
                _pane.PaneMemory.SetDescriptionOpen(row.Id, value);
                OnPropertyChanged();
            }
        }
    }

    /// <summary>The Merge queue page's words for the selected pull request, and its own lines of More; null and none elsewhere.</summary>
    public void SetQueue(PullRequestQueueWords? words, IReadOnlyList<MenuEntry> entries)
    {
        _queue = words;
        _queueEntries = entries;
        Refresh();
    }

    /// <summary>Another pull request, or what is known of it changed.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);

    /// <summary>What holds the pull request was read, or could not be.</summary>
    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    private MenuEntry Vote(BoundAction action, PullRequestVote vote)
    {
        var entry = MenuEntry.For(action) with { Status = PullRequestPresenter.VoteStatus((int)vote) };

        // The tick says that it is given: no reason under it.
        return MyVote == (int)vote ? entry with { IsCurrent = true, Reason = string.Empty } : entry;
    }
}
