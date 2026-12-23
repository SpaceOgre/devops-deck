using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// "All changes" or "Since my last review" on the Files tab. The choice and the review it counts from are the selected
/// pull request's: the review is taken once, from the first threads read for it, so my own new vote or comment moves it
/// only at the next selection. Whatever set is shown (tree, summary, counts, diff) is one object with its own versions,
/// so the two are never mixed.
/// </summary>
public sealed partial class PullRequestDetailViewModel
{
    /// <summary>The choice says this while I have no vote or comment on the pull request.</summary>
    public const string NotReviewedText = "You have not reviewed this pull request yet";

    private readonly ChangeSetChoice _allChanges = new(sinceReview: false, "All changes");
    private readonly ChangeSetChoice _sinceReview = new(sinceReview: true, "Since my last review") { IsEnabled = false };
    private IReadOnlyList<ChangeSetChoice>? _changeSets;

    /// <summary>The choice says this when Azure DevOps would not say who is signed in.</summary>
    public const string UnknownUserText = "Azure DevOps did not say who you are";

    private (IReadOnlyList<PullRequestThread> Threads, IReadOnlyList<ReviewVote> Votes)? _unknownUserThreads;
    private bool _userUnknown;

    private bool _sinceChosen;
    private bool _reviewTaken;
    private DateTimeOffset? _review;
    private PullRequestFiles? _sinceFiles;
    private (int Row, int Base, int Latest) _sinceKey;
    private (int Row, int Base, int Latest) _sinceAsked;

    /// <summary>The question who is signed in, when the connection did not know; done otherwise (for tests).</summary>
    public Task WhoAmI { get; private set; } = Task.CompletedTask;

    /// <summary>The comparison of the latest iteration with the reviewed one, read when the choice is made.</summary>
    public SelectionLoad SinceChanges { get; } = new();

    public IReadOnlyList<ChangeSetChoice> ChangeSets => _changeSets ??= [_allChanges, _sinceReview];

    /// <summary>Whether the drop-down is open.</summary>
    [ObservableProperty]
    public partial bool IsChangeChoiceOpen { get; set; }

    /// <summary>The drop-down is there once the changed files are read.</summary>
    public bool HasChangeSets => Selected?.Files is not null;

    /// <summary>The drop-down's selection. Choosing an entry that is off does nothing.</summary>
    public ChangeSetChoice SelectedChangeSet
    {
        get => _sinceChosen ? _sinceReview : _allChanges;
        set
        {
            if (value is not null)
            {
                ChooseChanges(value.SinceReview);
            }
        }
    }

    /// <summary>Whether what the Files tab shows now is the comparison (not only chosen and still loading).</summary>
    public bool IsShowingSinceReview => _filesShown?.Versions is { BaseIteration: > 0 };

    /// <summary>"Includes changes merged from main since then", or null.</summary>
    public string? MergedSinceText =>
        IsShowingSinceReview && _filesShown!.Shown is [{ Since.MergedFrom: { } branch }, ..] ? SinceReviewFile.MergedText(branch) : null;

    public bool IsLoadingSince => SinceChanges.IsLoading;

    public string? SinceError => SinceChanges.Error;

    /// <summary>Chooses a change set; false when the comparison is off (not reviewed, or the comments are not read).</summary>
    public bool ChooseChanges(bool sinceReview)
    {
        if (Selected is not { } row || (sinceReview && !_sinceReview.IsEnabled))
        {
            OnPropertyChanged(nameof(SelectedChangeSet));
            return false;
        }

        if (_sinceChosen != sinceReview)
        {
            _sinceChosen = sinceReview;
            SinceChanges.Stop();
            _sinceAsked = default;
            OnPropertyChanged(nameof(SelectedChangeSet));
            ShowFiles(row);
        }

        return true;
    }

    // Another pull request: All changes, and its review is taken again.
    private void ForgetReview()
    {
        _sinceChosen = false;
        _reviewTaken = false;
        _review = null;
        _unknownUserThreads = null;
        _userUnknown = false;
        _sinceFiles = null;
        _sinceKey = default;
        _sinceAsked = default;
        SinceChanges.Stop();
    }

    // Takes the review from the first threads read for this selection (never ones kept from before it): my own later
    // vote or comment moves it only at the next selection.
    internal void TakeReview(PullRequestRowViewModel row, IReadOnlyList<PullRequestThread> threads)
    {
        if (_reviewTaken || !ReferenceEquals(row, Selected))
        {
            return;
        }

        var votes = threads is PullRequestThreads read ? read.Votes : row.Votes;
        if (_lists.Connection.UserId is not { } me)
        {
            _unknownUserThreads = (threads, votes);
            if (WhoAmI.IsCompleted)
            {
                _userUnknown = false;
                WhoAmI = AskWhoAsync();
            }

            return;
        }

        _reviewTaken = true;
        _review = ReviewSince.LastReview(threads, votes, me);
    }

    // The connection does not know my id yet: ask once (the answer is kept for the connection).
    private async Task AskWhoAsync()
    {
        try
        {
            var me = (await _lists.Connection.GetSignedInUserAsync()).Id;
            if (!_reviewTaken && _unknownUserThreads is { } held)
            {
                _reviewTaken = true;
                _review = ReviewSince.LastReview(held.Threads, held.Votes, me);
            }
        }
        catch (AdoApiException)
        {
            _userUnknown = true;
        }

        ShowChangeSets();
    }

    // Says what the choice offers.
    private void ShowChangeSets()
    {
        var row = Selected;
        var age = _review is { } at ? TimeText.Age(at, _lists.Now) : null;
        var noBase = _review is { } review && row?.Files is { Iterations.Count: > 0 } files && ReviewSince.Base(files.Iterations, review) is null;
        _sinceReview.IsEnabled = _review is not null && !noBase;
        _sinceReview.Detail = !_reviewTaken
            ? _userUnknown ? UnknownUserText
                : Comments.Threads.Error is not null || Comments.TrackedThreads.Error is not null || Details.Error is not null ? "The comments could not be loaded"
                : "Reading the comments…"
            : _review is null ? NotReviewedText
            : noBase ? "Azure DevOps does not say what was there then"
            : age == "now" ? "just now" : age + " ago";
        OnPropertyChanged(nameof(HasChangeSets));
        OnPropertyChanged(nameof(SelectedChangeSet));
    }

    // The files the tab shows for the row: its own ("All changes"), or the comparison. Until the comparison is read (or
    // read again for a new iteration) what is shown stays, so files, versions and label always belong together.
    private PullRequestFiles? SetToShow(PullRequestRowViewModel? row)
    {
        if (!_sinceChosen || row is null)
        {
            return row?.Files;
        }

        // Files that no longer say which iteration was reviewed (an undated push): back to All changes rather than guess.
        if (row.Files is { Iterations.Count: > 0 } read && Comparison(row, read) is null)
        {
            _sinceChosen = false;
            _sinceFiles = null;
            _sinceKey = default;
            SinceChanges.Stop();
            OnPropertyChanged(nameof(SelectedChangeSet));
            return read;
        }

        if (row.Files is { } all && Comparison(row, all) is { } wanted)
        {
            if (_sinceFiles is not null && _sinceKey == wanted.Key)
            {
                return _sinceFiles;
            }

            // Nothing was pushed since: there is nothing to read.
            if (wanted.Since.Id >= wanted.Key.Latest)
            {
                _sinceKey = wanted.Key;
                _sinceAsked = wanted.Key;
                SinceChanges.Stop();
                return _sinceFiles = LoadPullRequestFiles.MapSince(new GitPullRequestIterationChanges([], 0, 0), all, wanted.Since, row.Snapshot?.TargetBranch ?? string.Empty);
            }
        }

        return row.Id == _sinceKey.Row && _sinceFiles is not null ? _sinceFiles : row.Files;
    }

    private (GitPullRequestIteration Since, (int Row, int Base, int Latest) Key)? Comparison(PullRequestRowViewModel row, PullRequestFiles all) =>
        _review is { } review && ReviewSince.Base(all.Iterations, review) is { } since
            ? (since, (row.Id, since.Id, all.Iterations.Max(i => i.Id)))
            : null;

    // Reads the comparison when it is chosen and not held: one request per pull request, base and latest iteration. Called
    // once ShowFiles is done, as an answer that is already there shows at once.
    private void StartSinceRead(PullRequestRowViewModel? row)
    {
        if (!_sinceChosen || row?.Files is not { } all || row.Snapshot is not { } pr || Comparison(row, all) is not { } wanted
            || _sinceKey == wanted.Key || _sinceAsked == wanted.Key)
        {
            return;
        }

        _sinceAsked = wanted.Key;
        var connection = _lists.Connection;
        SinceChanges.Start(
            ct => LoadPullRequestFiles.SinceAsync(connection, pr, all, wanted.Since, ct),
            files =>
            {
                _sinceFiles = files;
                _sinceKey = wanted.Key;
                ShowFiles(Selected);
            },
            "Could not load the changes since your review");
    }

    // A failed comparison: the choice goes back to what is shown, and the error line says why.
    private void OnSinceChanged()
    {
        if (SinceChanges.Error is not null && _sinceChosen)
        {
            _sinceAsked = default;
            if (_sinceFiles is null)
            {
                _sinceChosen = false;
                OnPropertyChanged(nameof(SelectedChangeSet));
            }
        }

        OnPropertyChanged(nameof(IsLoadingSince));
        OnPropertyChanged(nameof(SinceError));
    }
}
