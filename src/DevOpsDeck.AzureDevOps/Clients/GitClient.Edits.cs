using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Changing a comment and a pull request's description. Neither takes a version: the caller reads right before it sends.</summary>
public sealed partial class GitClient
{
    /// <summary>One comment as it is now, its whole text (Pull Request Thread Comments - Get, 7.1).</summary>
    public Task<GitPullRequestComment> GetCommentAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int threadId,
        int commentId,
        CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            CommentPath(project, repositoryId, pullRequestId, threadId, commentId),
            AdoJsonContext.Default.GitPullRequestComment,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Changes a comment's text (Pull Request Thread Comments - Update, 7.1; scope <c>vso.threads_full</c> or
    /// <c>vso.code_write</c>). Never sent twice, not even after a 429. Gives the comment as Azure DevOps has it then.
    /// </summary>
    public Task<GitPullRequestComment> UpdateCommentAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int threadId,
        int commentId,
        string content,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        return _http.PatchOverReadAsync(
            CommentPath(project, repositoryId, pullRequestId, threadId, commentId),
            CommentUpdateBody(content),
            AdoJsonContext.Default.CommentUpdate,
            AdoJsonContext.Default.GitPullRequestComment,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Changes a pull request's description and nothing else of it (Pull Requests - Update, 7.1; scope <c>vso.code_write</c>).
    /// Never sent twice, not even after a 429. Gives the pull request as Azure DevOps has it then.
    /// </summary>
    public Task<GitPullRequest> UpdateDescriptionAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        string description,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        return _http.PatchOverReadAsync(
            PullRequestPath(project, repositoryId, pullRequestId),
            DescriptionBody(description),
            AdoJsonContext.Default.PullRequestDescriptionUpdate,
            AdoJsonContext.Default.GitPullRequest,
            cancellationToken: cancellationToken);
    }

    /// <summary>The path of one comment, where it is read and changed.</summary>
    public static string CommentPath(string project, Guid repositoryId, int pullRequestId, int threadId, int commentId) =>
        $"{CommentsPath(project, repositoryId, pullRequestId, threadId)}/{Id(commentId)}";

    /// <summary>The body that changes a comment: <c>{ "content": … }</c>.</summary>
    public static CommentUpdate CommentUpdateBody(string content) => new(content);

    /// <summary>The body that changes a description: <c>{ "description": … }</c>.</summary>
    public static PullRequestDescriptionUpdate DescriptionBody(string description) => new(description);
}
