using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// One row of the merge queue, updated in place by id (<see cref="Update"/>) so a refresh keeps the selection. It holds the
/// pull request slice's own row (<see cref="PullRequest"/>), updated with it, which the detail pane shows: the page's pane
/// is the pull request slice's, not a copy.
/// </summary>
/// <param name="id">The pull request id.</param>
public sealed partial class MergeQueueRowViewModel(int id) : FetchedRow
{
    public int Id { get; } = id;

    public string IdText { get; } = "!" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The pull request slice's row for the same pull request: what the detail pane is given.</summary>
    public PullRequestRowViewModel PullRequest { get; } = new(id);

    [ObservableProperty]
    public partial MergeQueueEntry? Entry { get; private set; }

    /// <summary><c>1st</c>, or a dash while the queue gives no place.</summary>
    [ObservableProperty]
    public partial string Place { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The author's name, or <c>You</c> on my own.</summary>
    [ObservableProperty]
    public partial string Author { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial PersonKey? AuthorPerson { get; private set; }

    /// <summary>Mine: the author is me (the row says "You" in semibold and has the "Yours" badge).</summary>
    [ObservableProperty]
    public partial bool IsMine { get; private set; }

    /// <summary>Whether I flagged it (the pull request slice's <see cref="PullRequestSnapshot.FlaggedByMe"/>): the row shows a flag.</summary>
    [ObservableProperty]
    public partial bool FlaggedByMe { get; private set; }

    [ObservableProperty]
    public partial string Repository { get; private set; } = string.Empty;

    /// <summary><c>→ main</c>.</summary>
    [ObservableProperty]
    public partial string TargetNote { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetBranch { get; private set; } = string.Empty;

    /// <summary>What the queue is doing, in its words: <c>Inspection under way</c>.</summary>
    [ObservableProperty]
    public partial string Activity { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial BadgeTone ActivityTone { get; private set; }

    /// <summary>The activity in the queue's full sentence, the badge's tooltip.</summary>
    [ObservableProperty]
    public partial string ActivityToolTip { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    [ObservableProperty]
    public partial bool IsPriority { get; private set; }

    /// <summary>The priority badge's tooltip: where priority comes from.</summary>
    [ObservableProperty]
    public partial string PriorityToolTip { get; private set; } = string.Empty;

    /// <summary>How long it has been in the queue (<c>2h</c>); empty when unknown.</summary>
    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string AgeToolTip { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>Takes a refresh's data: its texts, and the pull request slice's row with it.</summary>
    public void Update(MergeQueueEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var pr = entry.PullRequest;
        PullRequest.Update(pr, now);
        Entry = entry;
        Place = MergeQueueRules.PlaceText(entry.Queue);
        Title = pr.Title;
        IsMine = pr.CreatedByMe;
        FlaggedByMe = pr.FlaggedByMe;
        Author = pr.CreatedByMe ? "You" : pr.Author;
        AuthorPerson = PullRequestPresenter.Author(pr);
        Repository = pr.Repository;
        TargetBranch = pr.TargetBranch;
        TargetNote = "→ " + pr.TargetBranch;
        Activity = MergeQueueRules.Activity(entry.Queue);
        ActivityTone = entry.Queue.Tone;
        Status = MergeQueueRules.Status(entry.Queue);
        IsPriority = entry.IsPriority;
        PriorityToolTip = entry.HasPriorityLabel ? "Priority: it carries the priority label" : "Priority: the queue says so";
        ShowAges(entry, now);
    }

    /// <summary>
    /// Only what tells an age (the age and the tooltips), as of <paramref name="now"/>: for a row shown again by a filter or a queue choice,
    /// which is not updated (its entry is the same, so its pane's data stays as loaded).
    /// </summary>
    public void ShowAges(MergeQueueEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Age = MergeQueueRules.Age(entry, now);
        AgeToolTip = MergeQueueRules.AgeToolTip(entry, now);
        ActivityToolTip = entry.Queue.Describe(now);
        ToolTip = MergeQueueRules.ToolTip(entry, now);
    }
}
