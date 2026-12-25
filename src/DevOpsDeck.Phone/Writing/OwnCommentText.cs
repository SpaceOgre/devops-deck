using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// One own comment in Azure DevOps: its reads, and the one request that changes it. The reads say who wrote it and in what form it
/// is, by id and as Azure DevOps has it now (<see cref="WorkItemCommentText"/>, <see cref="PullRequestTexts"/>).
/// </summary>
/// <param name="connection">The connection, which knows who is signed in.</param>
/// <param name="send">Sends the change.</param>
/// <param name="screen">The comment.</param>
/// <param name="pullRequest">The pull request it is on; null for a work item.</param>
/// <param name="time">The clock.</param>
internal sealed class OwnCommentText(ActiveConnection connection, SendStep send, CommentScreen screen, PullRequestPage? pullRequest, TimeProvider time) : IEditedText
{
    private readonly OwnComment _comment = screen.Edit ?? throw new ArgumentException("It changes no comment.", nameof(screen));

    // That the item is in the connected project: nothing goes to one without it.
    private CheckedWorkItem? _checked;

    public EditWords Words { get; } = WordsOf(pullRequest is null ? $"{screen.Id}" : $"!{screen.Id}");

    /// <summary>Only its author can change a comment.</summary>
    public string? ChangedBy => null;

    public bool IsNewerThanSent => false;

    /// <summary>The comment itself last, after what says that it can be changed at all: the item's project, or that the pull request is still open.</summary>
    public async Task<TextRead> ReadToSendAsync() => await ReadItemAsync() is var item and not TextFound ? item : await ReadAsync();

    private Task<TextRead> ReadItemAsync() => IEditedText.Read(() => pullRequest is null
        ? WorkItemCommentText.CheckProjectAsync(connection, screen.Id, item => _checked = item, CancellationToken.None)
        : pullRequest.Shown is { } pr ? PullRequestTexts.DescriptionAsync(connection, pr, CancellationToken.None) : NoPullRequest());

    /// <summary>The comment itself, whole, as it is now.</summary>
    public Task<TextRead> ReadAsync() => IEditedText.Read(() => EditRules.ReadAsync("The comment", async () =>
    {
        // Whose the comment is can only be told once it is known who is signed in: a screen that a start brings back can be first.
        _ = await connection.GetUserIdAsync();
        return pullRequest is null ? await WorkItemCommentText.ReadAsync(connection, screen.Id, _comment.Id, CancellationToken.None)
            : pullRequest.Shown is { } pr ? await PullRequestTexts.CommentAsync(connection, pr, _comment.Thread, _comment.Id, CancellationToken.None)
            : await NoPullRequest();
    }));

    /// <summary>Changes it, once, after <see cref="ReadToSendAsync"/>.</summary>
    public Task<CommentChange> SendAsync(string text) => pullRequest is null
        ? send.ChangeOnWorkItemAsync(_checked!, _comment.Id, text)
        : send.ChangeOnPullRequestAsync(pullRequest.Shown!.RepositoryId, screen.Id, _comment, text);

    public Trouble TroubleOf(TextNotRead unread) => unread.Cause is { } cause
        ? Trouble.Of(cause, pullRequest is null ? ReadSubject.WorkItemComment : ReadSubject.PullRequestComment, time)
        : new Trouble(TroubleKind.Other, unread.Reason);

    // Its address names the repository, which the pull request says.
    private Task<TextRead> NoPullRequest() =>
        Task.FromResult<TextRead>(new TextNotRead(pullRequest!.Details.Trouble?.Text ?? "The pull request could not be read."));

    private static EditWords WordsOf(string item) => new(
        "The comment", "Edit your comment", $"your comment on {item}", $"Your change of a comment on {item}", EditRules.CommentNote);
}
