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
    NotThere,
}

/// <summary>What is around a draft: what it may do depends on it.</summary>
/// <param name="Place">Where its lines are; null for one on no line.</param>
/// <param name="ThreadGone">A reply whose thread is not among those read.</param>
/// <param name="Closed">Why the pull request takes no comments (completed, abandoned), or null.</param>
/// <param name="Check">What the threads said, for one not known to have arrived.</param>
/// <param name="CheckedAt">When they were read.</param>
/// <param name="CanShowFile">Its file is among those shown, or the files are not read yet.</param>
public sealed record DraftSituation(DraftPlace? Place, bool ThreadGone, string? Closed, DraftCheck Check, DateTimeOffset? CheckedAt, bool CanShowFile);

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
        _ => "Draft on the pull request",
    };

    /// <summary>The file's whole path and lines, for the heading's tooltip.</summary>
    public string? Where => Draft.Lines is { } lines ? $"{lines.FilePath.TrimStart('/')}, {Place!.Lines}" : null;

    /// <summary><c>saved 10:12</c>, with the date when it was another day.</summary>
    public string SavedText
    {
        get
        {
            var at = Draft.SavedAt.ToLocalTime();
            return $"saved {at.ToString(at.Date == _owner.Now.ToLocalTime().Date ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture)}";
        }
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
                return _around.Check switch
                {
                    DraftCheck.Arrived => "It was sent, and it arrived: the same text from you is among the comments.",
                    DraftCheck.NotThere => $"It was sent without a clear answer. It was not among the comments read at {_around.CheckedAt?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}. The app does not send it again by itself.",
                    DraftCheck.Failed => "It is not known whether it arrived: it was sent without a clear answer, and the comments could not be read.",
                    _ => "It is not known whether it arrived: it was sent without a clear answer. Reading the comments to see…",
                };
            }

            return _around.Closed is { } closed ? $"{closed} You can copy it or discard it."
                : _around.ThreadGone ? "The thread it replies to is gone."
                : IsLineChanged ? "This line changed in a newer push."
                : Draft.Refusal;
        }
    }

    public bool HasNote => Note is not null;

    /// <summary>The note is a failure rather than something to know.</summary>
    public bool IsNoteFailure => IsKept && _around.Closed is null && !_around.ThreadGone && !IsLineChanged && Draft.Refusal is not null;

    public bool CanEdit => IsKept && _around.Closed is null;

    /// <summary>Why it cannot be published as it is, or null when it can.</summary>
    public string? Blocked => Draft.State switch
    {
        CommentDraftState.Sending => "It is being sent.",
        CommentDraftState.Unknown => "It is not known whether it arrived.",
        _ => _around.Closed ?? (_around.ThreadGone ? "Its thread is gone." : IsLineChanged ? "Its line changed in a newer push." : null),
    };

    public bool CanPublish => Blocked is null;

    public bool CanPublishOnFile => IsLineChanged && _around.Closed is null;

    public bool CanShowLine => Draft.Kind == CommentDraftKind.Line && _around.CanShowFile;

    public string ShowLineText => IsLineChanged ? "Show the line now" : "Show in diff";

    public bool CanMakeNew => IsKept && _around.ThreadGone && _around.Closed is null;

    public bool CanCopy => _around.Closed is not null || IsUnknown;

    public bool CanDiscard => Draft.State != CommentDraftState.Sending;

    public string DiscardText => IsUnknown && _around.Check == DraftCheck.Arrived ? "Remove the draft" : "Discard";

    public bool CanCheckAgain => IsUnknown && _around.Check is DraftCheck.Failed or DraftCheck.NotThere;

    /// <summary>Only the user makes it a draft that can be sent again, once the comments were read without it.</summary>
    public bool CanKeepAsDraft => IsUnknown && _around.Check == DraftCheck.NotThere && _around.Closed is null;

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
    private void KeepAsDraft() => _owner.KeepAsDraft(this);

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
