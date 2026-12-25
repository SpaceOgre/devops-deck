using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The description of an open pull request: whose it is does not decide who may change it, and one that is empty can be begun. It has no version, so it
/// is read by the pull request's own id right before the change, whole: a list gives only its beginning (<see cref="PullRequestTexts"/>).
/// </summary>
/// <param name="connection">The connection.</param>
/// <param name="send">Sends the change.</param>
/// <param name="pullRequest">The pull request.</param>
/// <param name="time">The clock.</param>
internal sealed class PullRequestDescription(ActiveConnection connection, SendStep send, PullRequestPage pullRequest, TimeProvider time) : IEditedText
{
    /// <summary>What stands for it where a work item's text has its field.</summary>
    internal const string Field = "description";

    public EditWords Words { get; } = new(
        "The description", "Edit description", $"the description of !{pullRequest.Id}", $"Your change of the description of !{pullRequest.Id}", "The description is the whole team's.")
    {
        Item = "the pull request",
    };

    public string? ChangedBy => null;

    public bool IsNewerThanSent => false;

    public int? MaxLength => EditRules.MaxDescription;

    public Task<TextRead> ReadAsync() => IEditedText.Read(() => ReadAsync(connection, pullRequest));

    /// <summary>The same read says that the pull request is still open.</summary>
    public Task<TextRead> ReadToSendAsync() => ReadAsync();

    // Its address names the repository, which the pull request says.
    public Task<CommentChange> SendAsync(string text) => send.ChangeDescriptionAsync(pullRequest.Shown!.RepositoryId, pullRequest.Id, text);

    public int AddressLengthOf(string image) =>
        pullRequest.Shown is { } pr ? ImageAddress.LengthOnPullRequest(connection, pr.RepositoryId, pr.Id, ImageAddress.NewFileName(image)) : 0;

    public Trouble TroubleOf(TextNotRead unread) => unread.Cause is { } cause ? Trouble.Of(cause, ReadSubject.PullRequest, time) : new Trouble(TroubleKind.Other, unread.Reason);

    /// <summary>The description as it is now, or why there is none to change: the pull request is not open any more.</summary>
    internal static Task<TextRead> ReadAsync(ActiveConnection connection, PullRequestPage pullRequest) =>
        pullRequest.Shown is { } pr ? PullRequestTexts.DescriptionAsync(connection, pr, CancellationToken.None) : NotKnown(pullRequest);

    /// <summary>Nothing is known of the pull request.</summary>
    internal static Task<TextRead> NotKnown(PullRequestPage pullRequest) =>
        Task.FromResult<TextRead>(new TextNotRead(pullRequest.Details.Trouble?.Text ?? "The pull request could not be read."));
}
