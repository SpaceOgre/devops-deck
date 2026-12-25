using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What the threads read after an unclear answer say of a draft.</summary>
public enum DraftCheck
{
    NotRead,
    Reading,
    Failed,
    Arrived,

    /// <summary>A comment that may be it, or another with the same text: only the user can tell.</summary>
    Alike,
    NotThere,
}

/// <summary>What is around a draft: what it may do depends on it.</summary>
/// <param name="Place">Where its lines are; null for one on no line.</param>
/// <param name="ThreadGone">A reply whose thread is not among those read.</param>
/// <param name="ThreadResolved">A reply to a thread that is resolved.</param>
/// <param name="Closed">Why the pull request takes no comments (completed, abandoned), or null.</param>
/// <param name="Finding">What the threads said, for one not known to have arrived.</param>
/// <param name="IsPublishing">Drafts on the pull request are being published.</param>
/// <param name="CanShowFile">Its file is among those shown, or the files are not read yet.</param>
public sealed record DraftSituation(DraftPlace? Place, bool ThreadGone, bool ThreadResolved, string? Closed, DraftFinding Finding, bool IsPublishing, bool CanShowFile);

/// <summary>
/// A draft as a card: under its line in the diff, in its thread, or on the Comments tab. The same object in all of them,
/// updated in place.
/// </summary>
public sealed partial class DraftRow : ObservableObject
{
    private readonly PullRequestDrafts _owner;
    private DraftSituation _around;

    internal DraftRow(PullRequestDrafts owner, CommentDraft draft, DraftSituation around)
    {
        _owner = owner;
        _around = around;
        Draft = draft;
    }

    public CommentDraft Draft { get; private set; }

    public Guid Id => Draft.Id;

    public string Text => Draft.Text;

    internal DraftPlace? Place => _around.Place;

    /// <summary>In its thread or under its line the place says itself what it is on.</summary>
    public string HeadingInPlace => Draft.Kind == CommentDraftKind.Reply ? "Draft reply, only you see it" : "Draft, only you see it";

    /// <summary>On the Comments tab: <c>Draft on RetryBudget.cs, line 42</c>.</summary>
    public string Heading => Draft.Kind switch
    {
        CommentDraftKind.Reply => $"Draft reply to {Draft.ThreadName ?? "a thread"}",
        CommentDraftKind.Line => $"Draft on {Path.GetFileName(Draft.Lines!.FilePath)}, {Place!.Lines}",
        // A draft's kind and state come from the drafts file, which may hold a number that names none: the arm for the rest stays.
        _ => "Draft on the pull request",
    };

    /// <summary>The file's whole path and lines, for the heading's tooltip.</summary>
    public string? Where => Draft.Lines is { } lines ? $"{lines.FilePath.TrimStart('/')}, {Place!.Lines}" : null;

    /// <summary><c>saved 10:12</c>, with the date when it was another day.</summary>
    public string SavedText => $"saved {Clock(Draft.SavedAt)}";

    /// <summary>It answers a thread that is resolved: said before it is published, as in the reply's own dialog.</summary>
    internal bool IsThreadResolved => _around.ThreadResolved;

    /// <summary>What the last read of the threads said, while it is not known whether it arrived.</summary>
    internal DraftFinding Finding => _around.Finding;

    private string Clock(DateTimeOffset time)
    {
        var at = time.ToLocalTime();
        return at.ToString(at.Date == _owner.Now.ToLocalTime().Date ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture);
    }

    public bool IsKept => Draft.State == CommentDraftState.Kept;

    public bool IsUnknown => Draft.State == CommentDraftState.Unknown;

    public bool IsLineChanged => IsKept && Place?.State == DraftLineState.Changed;

    /// <summary>It stands under its line in the diff.</summary>
    public bool IsLineKnown => Place?.State == DraftLineState.Known;

    /// <summary>What the user should know before doing something with it, or null.</summary>
    public string? Note
    {
        get
        {
            if (Draft.State == CommentDraftState.Sending)
            {
                return "Being sent…";
            }

            if (IsUnknown)
            {
                return Finding.Check switch
                {
                    DraftCheck.Arrived => "It was sent, and it arrived: the same text from you is among the comments.",
                    DraftCheck.Alike => $"It was sent without a clear answer{(Finding.IsEarlierText ? ", before you changed the text" : string.Empty)}. {(Finding.Comments.Count == 1 ? "A comment" : $"{Finding.Comments.Count.ToString(CultureInfo.InvariantCulture)} comments")} with {(Finding.IsEarlierText ? "that" : "the same")} text from you {(Finding.Comments.Count == 1 ? "is" : "are")} there{(Finding.WrittenAt is { } written ? $"{(Finding.Comments.Count == 1 ? ", written" : ", the latest written")} {Clock(written)}" : string.Empty)}. The app cannot tell whether that is this one: look before you decide.",
                    DraftCheck.NotThere => $"It was sent without a clear answer. It was not among the comments read at {Clock(Finding.At!.Value)}. The app does not send it again by itself.",
                    DraftCheck.Failed => "It is not known whether it arrived: it was sent without a clear answer, and the comments could not be read.",
                    DraftCheck.NotRead or DraftCheck.Reading => "It is not known whether it arrived: it was sent without a clear answer. Reading the comments to see…",
                };
            }

            return _around.Closed is { } closed ? $"{closed} You can copy it or discard it."
                : _around.ThreadGone ? "The thread it replies to is gone."
                : IsLineChanged ? "This line changed in a newer push."
                : Draft.AuthorId is null ? $"{Said}It was written before the app knew who is signed in. Edit and save it to publish it."
                : DraftRules.Said(Draft) ?? (IsThreadResolved ? "The thread is resolved. A reply leaves it resolved." : null);
        }
    }

    private string Said => DraftRules.Said(Draft) is { } said ? said + " " : string.Empty;

    public bool HasNote => Note is not null;

    /// <summary>The note is a failure rather than something to know.</summary>
    public bool IsNoteFailure => IsKept && _around.Closed is null && !_around.ThreadGone && !IsLineChanged && DraftRules.Said(Draft) is not null;

    public bool CanEdit => IsKept && _around.Closed is null;

    /// <summary>Why it cannot be published as it is, or null when it can.</summary>
    public string? Blocked => Draft.State switch
    {
        CommentDraftState.Sending => "It is being sent.",
        CommentDraftState.Unknown => "It is not known whether it arrived.",
        // Kept, and a number from the drafts file that names no state: the arm for the rest stays.
        _ => _around.Closed ?? (_around.ThreadGone ? "Its thread is gone." : IsLineChanged ? "Its line changed in a newer push." : Draft.AuthorId is null ? "It is not known who wrote it." : null),
    };

    public bool CanPublish => Blocked is null;

    public bool CanPublishOnFile => IsLineChanged && Draft.AuthorId is not null && _around.Closed is null;

    public bool CanShowLine => Draft.Kind == CommentDraftKind.Line && _around.CanShowFile;

    public string ShowLineText => IsLineChanged ? "Show the line now" : "Show in diff";

    public bool CanMakeNew => IsKept && _around.ThreadGone && _around.Closed is null;

    public bool CanCopy => _around.Closed is not null || IsUnknown;

    public bool ShowsDiscard => Draft.State != CommentDraftState.Sending;

    /// <summary>Not while drafts are published: the result would take the place of Undo, the only way back to the text.</summary>
    public bool CanDiscard => ShowsDiscard && !_around.IsPublishing;

    /// <summary>Why it cannot be discarded now, for the button's tooltip.</summary>
    public string? DiscardBlocked => _around.IsPublishing ? PullRequestDrafts.PublishingNow : null;

    public string DiscardText => IsUnknown && Finding.Check == DraftCheck.Arrived ? "Remove the draft" : "Discard";

    public bool CanCheckAgain => IsUnknown && Finding.Check is DraftCheck.Failed or DraftCheck.NotThere or DraftCheck.Alike;

    /// <summary>Only the user makes it a draft that can be sent again, and not when it is known to have arrived.</summary>
    public bool CanKeepAsDraft => IsUnknown && Finding.Check is DraftCheck.NotThere or DraftCheck.Alike && _around.Closed is null;

    [RelayCommand]
    private Task EditAsync() => _owner.EditAsync(this);

    [RelayCommand]
    private Task PublishAsync() => _owner.PublishAsync([this], onFile: false);

    [RelayCommand]
    private Task PublishOnFileAsync() => _owner.PublishAsync([this], onFile: true);

    [RelayCommand]
    private void Discard() => _owner.Discard(this);

    [RelayCommand]
    private void ShowLine() => _owner.ShowLine(this);

    [RelayCommand]
    private Task CopyAsync() => _owner.CopyAsync(this);

    [RelayCommand]
    private void MakeNew() => _owner.MakeNew(this);

    [RelayCommand]
    private void CheckAgain() => _owner.CheckAgain();

    [RelayCommand]
    private Task KeepAsDraftAsync() => _owner.KeepAsDraftAsync(this);

    internal void Update(CommentDraft draft, DraftSituation around)
    {
        if (draft == Draft && around == _around)
        {
            return;
        }

        Draft = draft;
        _around = around;
        OnPropertyChanged(string.Empty);
    }
}
