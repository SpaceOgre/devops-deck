using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>A dialog that shows what changed in a page's text, line by line.</summary>
/// <param name="subject">The page, and where it is.</param>
/// <param name="heading">Whose changes they are.</param>
/// <param name="changes">The changes.</param>
/// <param name="line">What is said under them, or null.</param>
public partial class WikiChangesForm(string subject, string heading, TextChanges changes, string? line = null) : ActionForm
{
    /// <summary>The most lines shown: more would make the dialog slow, and nobody reads them there.</summary>
    public const int MaxLines = 300;

    public override IReadOnlyList<WriteRequest> Requests => [];

    public override string Subject => subject;

    public string Heading => heading;

    public string Summary => changes.Summary;

    public IReadOnlyList<ChangedLine> Lines { get; } = [.. changes.Lines.Take(MaxLines)];

    /// <summary>How many lines are not shown, or null.</summary>
    public string? MoreText => changes.Lines.Count > MaxLines ? $"and {WordText.Count(changes.Lines.Count - MaxLines, "line")} more" : null;

    public string? Line => line;

    /// <summary>Whether what changed can be said in words.</summary>
    public virtual bool TakesComment => false;

    /// <summary>What changed, in the person's words; may be empty.</summary>
    [ObservableProperty]
    public partial string Comment { get; set; } = string.Empty;

    /// <summary>The pictures that are uploaded first, by name, or null.</summary>
    public virtual string? PicturesText => null;

    partial void OnCommentChanged(string value) => ChoicesChanged();

    protected override Task SendCoreAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Saves a page (<see cref="WikiSave"/>): what goes out, and what became of it.</summary>
/// <param name="editor">The page.</param>
/// <param name="requests">The requests a comment gives.</param>
/// <param name="save">Saves with a comment.</param>
public sealed class WikiSaveForm(WikiEditor editor, Func<string, IReadOnlyList<WriteRequest>> requests, Func<string, CancellationToken, Task<WikiSaveOutcome>> save)
    : WikiChangesForm(editor.Page.Title, "What is saved", editor.Changes())
{
    /// <summary>The most characters of a comment: it is a commit's message.</summary>
    public const int MaxComment = 400;

    public override IReadOnlyList<WriteRequest> Requests => requests(Comment);

    public override string? ShownSubject => $"{editor.Title} in {editor.Place.Name}";

    public override bool TakesComment => true;

    public override string? PicturesText { get; } = editor.Images.ToUpload is { Count: > 0 } rows ? $"Uploaded first: {WordText.Join([.. rows.Select(r => r.Name)])}" : null;

    public override string? Problem => Comment.Length > MaxComment ? $"Say what changed in at most {MaxComment} characters." : null;

    /// <summary>What became of it; null while it was not sent.</summary>
    public WikiSaveOutcome? Outcome { get; private set; }

    public override bool Fill(string name)
    {
        Comment = name;
        return true;
    }

    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        var outcome = await save(Comment, cancellationToken);
        Outcome = outcome;
        SuccessMessage = outcome switch
        {
            WikiSaved { MayHaveReplaced: true } =>
                $"Saved {editor.Title}. Azure DevOps says the page was there already: if somebody made it in that moment, their text is in the page's history.",
            WikiSaved saved when !WikiContent.AreSame(saved.Content, editor.Text) => $"Saved {editor.Title}. What you typed since is not saved.",
            WikiSaved => $"Saved {editor.Title}.",
            WikiChangedMeanwhile { MayHoldMine: true } => throw new ActionFailedException(
                "Azure DevOps did not say whether a save of yours arrived, and the page has another text now. Your text is still here."),
            WikiChangedMeanwhile => throw new ActionNotSentException("Not saved: somebody else saved the page first. Your text is still here."),
            WikiGone => throw new ActionNotSentException("Not saved: the page is no longer in the wiki. Your text is still here."),
            WikiMadeOrNot => throw new ActionFailedException("Azure DevOps did not say whether the page was made, and it is not there now. Your text is still here."),
            WikiNotSaved refused => throw (refused.Error is { } error ? new ActionFailedException($"Not saved. {refused.Reason}", error) : new ActionFailedException($"Not saved. {refused.Reason}")),
            WikiSaveUnknown => throw new ActionFailedException(WikiEditing.UnknownText),
        };
    }
}
