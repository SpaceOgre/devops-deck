using System.Globalization;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>Pull requests, their reviewers, threads, statuses and policy evaluations (the <c>git</c> and <c>policy</c> areas).</summary>
public sealed partial class GitClient(AdoHttp http, Guid ownProjectId = default)
{
    /// <summary>
    /// <c>policy/evaluations</c> exists only as a preview resource: the docs give <c>7.1-preview.1</c> as its only
    /// version.
    /// </summary>
    public const string PolicyEvaluationsApiVersion = "7.1-preview.1";

    /// <summary>The page size for the pull request search, which pages with <c>$top</c>/<c>$skip</c>.</summary>
    internal const int PullRequestPageSize = 100;

    private const int TextCommentType = (int)CommentType.Text;

    private readonly AdoHttp _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>
    /// Lists the active pull requests of <paramref name="project"/> across all its repositories
    /// (<c>{project}/_apis/git/pullrequests</c>), created by <paramref name="creatorId"/> and/or with
    /// <paramref name="reviewerId"/> as a reviewer. Pages with <c>$top</c>/<c>$skip</c>.
    /// </summary>
    public IAsyncEnumerable<GitPullRequest> ListActivePullRequestsAsync(
        string project,
        Guid? creatorId = null,
        Guid? reviewerId = null,
        CancellationToken cancellationToken = default) =>
        _http.GetPagedBySkipAsync(
            $"{AdoPath.Segment(project)}/_apis/git/pullrequests",
            AdoJsonContext.Default.AdoListGitPullRequest,
            PullRequestPageSize,
            new AdoQuery
            {
                { "searchCriteria.status", "active" },
                { "searchCriteria.creatorId", creatorId?.ToString("D") },
                { "searchCriteria.reviewerId", reviewerId?.ToString("D") },
            },
            cancellationToken: cancellationToken);

    /// <summary>
    /// Lists the abandoned pull requests of <paramref name="project"/> across all its repositories closed after
    /// <paramref name="closedAfter"/> (Pull Requests - Get Pull Requests By Project, 7.1: <c>searchCriteria.status=abandoned</c>,
    /// <c>searchCriteria.minTime</c> with <c>searchCriteria.queryTimeRangeType=closed</c>, all documented), created by
    /// <paramref name="creatorId"/> and/or with <paramref name="reviewerId"/> as a reviewer. Pages with <c>$top</c>/<c>$skip</c>
    /// as the active list does; a caller that takes at most one page makes one request.
    /// </summary>
    public IAsyncEnumerable<GitPullRequest> ListAbandonedPullRequestsAsync(
        string project,
        DateTimeOffset closedAfter,
        Guid? creatorId = null,
        Guid? reviewerId = null,
        CancellationToken cancellationToken = default) =>
        _http.GetPagedBySkipAsync(
            $"{AdoPath.Segment(project)}/_apis/git/pullrequests",
            AdoJsonContext.Default.AdoListGitPullRequest,
            PullRequestPageSize,
            new AdoQuery
            {
                { "searchCriteria.status", "abandoned" },
                { "searchCriteria.minTime", AdoQuery.Utc(closedAfter) },
                { "searchCriteria.queryTimeRangeType", "closed" },
                { "searchCriteria.creatorId", creatorId?.ToString("D") },
                { "searchCriteria.reviewerId", reviewerId?.ToString("D") },
            },
            cancellationToken: cancellationToken);

    /// <summary>
    /// Returns one pull request by id (<c>{project}/_apis/git/pullrequests/{id}</c>), with its full description. An answer
    /// of another project's pull request is refused (<see cref="AdoErrorKind.OtherProject"/>): whether the project in the
    /// address alone limits it is not documented, and everything done with it afterwards is this project's.
    /// </summary>
    public async Task<GitPullRequest> GetPullRequestAsync(string project, int pullRequestId, CancellationToken cancellationToken = default)
    {
        var pullRequest = await _http.GetAsync(
            $"{AdoPath.Segment(project)}/_apis/git/pullrequests/{Id(pullRequestId)}",
            AdoJsonContext.Default.GitPullRequest,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        AnsweredProject.Check(project, ownProjectId, pullRequest.Repository?.Project, $"Pull request {Id(pullRequestId)}");
        return pullRequest;
    }

    /// <summary>
    /// Lists the repositories of <paramref name="project"/> (<c>GET {project}/_apis/git/repositories</c>, Repositories -
    /// List, 7.1), with each one's default branch. One request, no paging.
    /// </summary>
    public Task<IReadOnlyList<GitRepositoryRef>> ListRepositoriesAsync(string project, CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{AdoPath.Segment(project)}/_apis/git/repositories",
            AdoJsonContext.Default.AdoListGitRepositoryRef,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Lists a pull request's labels (tags): <c>GET {project}/_apis/git/repositories/{repositoryId}/pullRequests/{id}/labels</c>
    /// (Pull Request Labels - List, 7.1).
    /// </summary>
    public Task<IReadOnlyList<WebApiTagDefinition>> ListLabelsAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            LabelsPath(project, repositoryId, pullRequestId),
            AdoJsonContext.Default.AdoListWebApiTagDefinition,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Adds a label (tag) to a pull request: <c>POST …/pullRequests/{id}/labels</c> with <c>{ "name": … }</c> (Pull Request
    /// Labels - Create, 7.1). Azure DevOps creates the tag definition when the project has none by that name.
    /// </summary>
    public Task<WebApiTagDefinition> AddLabelAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        string name,
        CancellationToken cancellationToken = default) =>
        _http.PostAsync(
            LabelsPath(project, repositoryId, pullRequestId),
            LabelBody(name),
            AdoJsonContext.Default.PullRequestLabelCreate,
            AdoJsonContext.Default.WebApiTagDefinition,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Removes a label (tag) from a pull request: <c>DELETE …/pullRequests/{id}/labels/{labelIdOrName}</c> (Pull Request
    /// Labels - Delete, 7.1, which takes the label's id or name; the id is safer: a name with "/" becomes %2F in the path).
    /// The tag definition stays in the project.
    /// </summary>
    public Task RemoveLabelAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        string labelIdOrName,
        CancellationToken cancellationToken = default) =>
        _http.DeleteAsync(LabelPath(project, repositoryId, pullRequestId, labelIdOrName), cancellationToken: cancellationToken);

    /// <summary>The path labels are listed at and added to.</summary>
    public static string LabelsPath(string project, Guid repositoryId, int pullRequestId) =>
        $"{PullRequestPath(project, repositoryId, pullRequestId)}/labels";

    /// <summary>The path one label is removed at, its id or name escaped as one segment.</summary>
    public static string LabelPath(string project, Guid repositoryId, int pullRequestId, string labelIdOrName) =>
        $"{LabelsPath(project, repositoryId, pullRequestId)}/{AdoPath.Segment(labelIdOrName)}";

    /// <summary>The body that adds a label: <c>{ "name": … }</c>.</summary>
    public static PullRequestLabelCreate LabelBody(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new(name.Trim());
    }

    /// <summary>Lists the reviewers of a pull request and their votes.</summary>
    public Task<IReadOnlyList<IdentityRefWithVote>> ListReviewersAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/reviewers",
            AdoJsonContext.Default.AdoListIdentityRefWithVote,
            cancellationToken: cancellationToken);

    /// <summary>Lists the comment threads of a pull request, system threads included.</summary>
    public Task<IReadOnlyList<GitPullRequestCommentThread>> ListThreadsAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        ListThreadsAsync(project, repositoryId, pullRequestId, 0, cancellationToken);

    /// <summary>
    /// Lists a pull request's threads with their positions tracked to <paramref name="iteration"/> as the right side of the
    /// diff (<c>$iteration</c>, Pull Request Threads - List 7.1: "If specified, thread positions will be tracked using this
    /// iteration as the right side of the diff"); 0 sends no <c>$iteration</c>, as <see cref="ListThreadsAsync(string, Guid,
    /// int, CancellationToken)"/>. <c>$baseIteration</c> is never sent: the diffs the app shows have the common commit as
    /// their left side, and no iteration number names it.
    /// </summary>
    public Task<IReadOnlyList<GitPullRequestCommentThread>> ListThreadsAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int iteration,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(iteration);
        return _http.GetListAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/threads",
            AdoJsonContext.Default.AdoListGitPullRequestCommentThread,
            iteration > 0 ? new AdoQuery { { "$iteration", Id(iteration) } } : null,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Lists the commits of a pull request (<c>…/pullRequests/{id}/commits</c>), at most <paramref name="top"/>. The
    /// order is not documented; the app sorts them itself. One page: no continuation token is followed.
    /// </summary>
    public Task<IReadOnlyList<GitCommitRef>> ListCommitsAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int top,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/commits",
            AdoJsonContext.Default.AdoListGitCommitRef,
            new AdoQuery { { "$top", Id(top) } },
            cancellationToken: cancellationToken);

    /// <summary>Lists the work items linked to a pull request (<c>…/pullRequests/{id}/workitems</c>): ids only.</summary>
    public Task<IReadOnlyList<ResourceRef>> ListWorkItemRefsAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/workitems",
            AdoJsonContext.Default.AdoListResourceRef,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Lists the iterations of a pull request (<c>…/pullRequests/{id}/iterations</c>), one per push, without their
    /// commits. The last one (highest id) is the pull request as it is now.
    /// </summary>
    public Task<IReadOnlyList<GitPullRequestIteration>> ListIterationsAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/iterations",
            AdoJsonContext.Default.AdoListGitPullRequestIteration,
            new AdoQuery { { "includeCommits", "false" } },
            cancellationToken: cancellationToken);

    /// <summary>
    /// One page of the files an iteration changes against the target branch (<c>…/iterations/{iterationId}/changes</c>,
    /// compared with the common commit): at most <paramref name="top"/> (Azure DevOps allows 2000) from
    /// <paramref name="skip"/>. <see cref="GitPullRequestIterationChanges.NextSkip"/> is 0 when there are no more.
    /// </summary>
    public Task<GitPullRequestIterationChanges> GetIterationChangesAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int iterationId,
        int top,
        int skip = 0,
        CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/iterations/{Id(iterationId)}/changes",
            AdoJsonContext.Default.GitPullRequestIterationChanges,
            new AdoQuery { { "$top", Id(top) }, { "$skip", skip > 0 ? Id(skip) : null } },
            cancellationToken: cancellationToken);

    /// <summary>
    /// One page of the files iteration <paramref name="iterationId"/> changes since iteration
    /// <paramref name="compareTo"/> (<c>$compareTo</c>, "ID of the pull request iteration to compare against"): as
    /// <see cref="GetIterationChangesAsync"/>, which compares with the common commit.
    /// </summary>
    public Task<GitPullRequestIterationChanges> GetIterationChangesSinceAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int iterationId,
        int compareTo,
        int top,
        CancellationToken cancellationToken = default) =>
        _http.GetAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/iterations/{Id(iterationId)}/changes",
            AdoJsonContext.Default.GitPullRequestIterationChanges,
            new AdoQuery { { "$top", Id(top) }, { "$compareTo", Id(compareTo) } },
            cancellationToken: cancellationToken);

    /// <summary>
    /// The content of a blob by its SHA-1 (Blobs - Get Blob, <c>…/repositories/{repositoryId}/blobs/{objectId}</c>,
    /// <c>$format=octetstream</c>): the file's bytes, at most <paramref name="maxBytes"/>; null when it is larger. A blob
    /// never changes, whatever the branch does.
    /// </summary>
    public Task<byte[]?> GetBlobAsync(
        string project,
        Guid repositoryId,
        string objectId,
        long maxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
        if (!IsObjectId(objectId))
        {
            throw new ArgumentException("A blob is read by its 40 hex digit SHA-1.", nameof(objectId));
        }

        return _http.GetBytesAsync(
            $"{RepositoryPath(project, repositoryId)}/blobs/{objectId.ToLowerInvariant()}",
            new AdoQuery { { "$format", "octetstream" } },
            maxBytes,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The content of the file at <paramref name="path"/> as it was in commit <paramref name="commitId"/> (Items - Get,
    /// <c>…/items?path=…&amp;versionDescriptor.version={commit}&amp;versionDescriptor.versionType=commit</c>, asked for as
    /// <c>application/octet-stream</c>): its bytes, at most <paramref name="maxBytes"/>; null when it is larger.
    /// </summary>
    public Task<byte[]?> GetItemContentAsync(
        string project,
        Guid repositoryId,
        string path,
        string commitId,
        long maxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitId);
        if (!IsObjectId(commitId))
        {
            throw new ArgumentException("A commit is named by its 40 hex digit SHA-1.", nameof(commitId));
        }

        return _http.GetBytesAsync(
            $"{RepositoryPath(project, repositoryId)}/items",
            new AdoQuery
            {
                { "path", path },
                { "versionDescriptor.version", commitId.ToLowerInvariant() },
                { "versionDescriptor.versionType", "commit" },
                { "download", "false" },
            },
            maxBytes,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// What is directly in the folder <paramref name="path"/> on <paramref name="branch"/> (Items - List,
    /// <c>…/items?scopePath=…&amp;recursionLevel=oneLevel&amp;versionDescriptor.version={branch}&amp;versionDescriptor.versionType=branch</c>):
    /// one level, never the whole repository. The folder itself is among them, and a file's path gives that file alone.
    /// </summary>
    public Task<IReadOnlyList<GitItem>> ListItemsAsync(
        string project,
        Guid repositoryId,
        string path,
        string branch,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        return _http.GetListAsync(
            $"{RepositoryPath(project, repositoryId)}/items",
            AdoJsonContext.Default.AdoListGitItem,
            new AdoQuery
            {
                { "scopePath", path },
                { "recursionLevel", "oneLevel" },
                { "versionDescriptor.version", branch },
                { "versionDescriptor.versionType", "branch" },
            },
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The content of the file at <paramref name="path"/> as it is on <paramref name="branch"/> now, as
    /// <see cref="GetItemContentAsync"/> reads it at a commit; null when it is larger than <paramref name="maxBytes"/>.
    /// </summary>
    public Task<byte[]?> GetBranchItemContentAsync(
        string project,
        Guid repositoryId,
        string path,
        string branch,
        long maxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        return _http.GetBytesAsync(
            $"{RepositoryPath(project, repositoryId)}/items",
            new AdoQuery
            {
                { "path", path },
                { "versionDescriptor.version", branch },
                { "versionDescriptor.versionType", "branch" },
                { "download", "false" },
            },
            maxBytes,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// One commit with its parents and at most <paramref name="changeCount"/> of its changes (Commits - Get,
    /// <c>…/repositories/{repositoryId}/commits/{commitId}?changeCount=n</c>): what the commit's diff lists. A commit is
    /// named by its 40 hex digit SHA-1; anything else is refused before a request.
    /// </summary>
    public Task<GitCommit> GetCommitAsync(
        string project,
        Guid repositoryId,
        string commitId,
        int changeCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commitId);
        if (!IsObjectId(commitId))
        {
            throw new ArgumentException("A commit is named by its 40 hex digit SHA-1.", nameof(commitId));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(changeCount);
        return _http.GetAsync(
            CommitPath(project, repositoryId, commitId),
            AdoJsonContext.Default.GitCommit,
            new AdoQuery { { "changeCount", Id(changeCount) } },
            cancellationToken: cancellationToken);
    }

    /// <summary>The path of a commit of a repository: <c>{project}/_apis/git/repositories/{id}/commits/{sha}</c>.</summary>
    public static string CommitPath(string project, Guid repositoryId, string commitId) =>
        $"{RepositoryPath(project, repositoryId)}/commits/{commitId.ToLowerInvariant()}";

    /// <summary>Whether <paramref name="value"/> is a git object id as Azure DevOps writes it: 40 hex digits.</summary>
    public static bool IsObjectId(string? value) =>
        value is { Length: 40 } && value.All(char.IsAsciiHexDigit);

    /// <summary>
    /// Replies in a thread (<c>POST …/threads/{threadId}/comments</c>) to its first comment, as text.
    /// </summary>
    public Task<GitPullRequestComment> AddCommentAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int threadId,
        string content,
        CancellationToken cancellationToken = default) =>
        _http.PostAsync(
            CommentsPath(project, repositoryId, pullRequestId, threadId),
            ReplyBody(content),
            AdoJsonContext.Default.CommentCreate,
            AdoJsonContext.Default.GitPullRequestComment,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Opens a thread (<c>POST …/threads</c>) with one comment: on the pull request itself, or with
    /// <paramref name="body"/> from <see cref="LineThreadBody"/> on lines of a file.
    /// </summary>
    public Task<GitPullRequestCommentThread> CreateThreadAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        string content,
        CancellationToken cancellationToken = default) =>
        CreateThreadAsync(project, repositoryId, pullRequestId, NewThreadBody(content), cancellationToken);

    /// <summary>Opens a thread with the body given (<see cref="NewThreadBody"/> or <see cref="LineThreadBody"/>).</summary>
    public Task<GitPullRequestCommentThread> CreateThreadAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        ThreadCreate body,
        CancellationToken cancellationToken = default) =>
        _http.PostAsync(
            ThreadsPath(project, repositoryId, pullRequestId),
            body ?? throw new ArgumentNullException(nameof(body)),
            AdoJsonContext.Default.ThreadCreate,
            AdoJsonContext.Default.GitPullRequestCommentThread,
            cancellationToken: cancellationToken);

    /// <summary>Sets a thread's status (<c>PATCH …/threads/{threadId}</c> with <c>{ "status": n }</c>).</summary>
    public Task<GitPullRequestCommentThread> SetThreadStatusAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int threadId,
        CommentThreadStatus status,
        CancellationToken cancellationToken = default) =>
        _http.PatchAsync(
            ThreadPath(project, repositoryId, pullRequestId, threadId),
            ThreadStatusBody(status),
            AdoJsonContext.Default.ThreadStatusUpdate,
            AdoJsonContext.Default.GitPullRequestCommentThread,
            cancellationToken: cancellationToken);

    /// <summary>The path of a pull request's threads, where a new thread is posted.</summary>
    public static string ThreadsPath(string project, Guid repositoryId, int pullRequestId) =>
        $"{PullRequestPath(project, repositoryId, pullRequestId)}/threads";

    /// <summary>The path of one thread, where its status is sent.</summary>
    public static string ThreadPath(string project, Guid repositoryId, int pullRequestId, int threadId) =>
        $"{ThreadsPath(project, repositoryId, pullRequestId)}/{Id(threadId)}";

    /// <summary>
    /// Likes a comment as the signed-in user: <c>POST …/threads/{threadId}/comments/{commentId}/likes</c>, no body (Pull
    /// Request Comment Likes - Create, 7.1; scope <c>vso.code_write</c> or <c>vso.threads_full</c>).
    /// </summary>
    public Task LikeCommentAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int threadId,
        int commentId,
        CancellationToken cancellationToken = default) =>
        _http.PostWithoutBodyAsync(LikesPath(project, repositoryId, pullRequestId, threadId, commentId), cancellationToken: cancellationToken);

    /// <summary>
    /// Removes the signed-in user's like from a comment: <c>DELETE …/threads/{threadId}/comments/{commentId}/likes</c>
    /// (Pull Request Comment Likes - Delete, 7.1; the same scopes).
    /// </summary>
    public Task UnlikeCommentAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        int threadId,
        int commentId,
        CancellationToken cancellationToken = default) =>
        _http.DeleteAsync(LikesPath(project, repositoryId, pullRequestId, threadId, commentId), cancellationToken: cancellationToken);

    /// <summary>The path of a comment's likes, where a like is added and removed.</summary>
    public static string LikesPath(string project, Guid repositoryId, int pullRequestId, int threadId, int commentId) =>
        $"{CommentsPath(project, repositoryId, pullRequestId, threadId)}/{Id(commentId)}/likes";

    /// <summary>The path of a thread's comments, where a reply is posted.</summary>
    public static string CommentsPath(string project, Guid repositoryId, int pullRequestId, int threadId) =>
        $"{ThreadPath(project, repositoryId, pullRequestId, threadId)}/comments";

    /// <summary>The body of a reply: a text comment answering the thread's first comment (id 1).</summary>
    public static CommentCreate ReplyBody(string content) => new(1, content ?? string.Empty, TextCommentType);

    /// <summary>The body of a new thread on the pull request: one text comment, status active.</summary>
    public static ThreadCreate NewThreadBody(string content) =>
        new([new CommentCreate(0, content ?? string.Empty, TextCommentType)], (int)CommentThreadStatus.Active);

    /// <summary>
    /// The body of a new thread on lines of a file, as Microsoft Learn's "Comment on a specific file in the pull request"
    /// sample sends it: one text comment, status active, a <c>threadContext</c> with the file and the first and last
    /// character on one side (right: the changed file, left: the original; the other side left out), and a
    /// <c>pullRequestThreadContext</c> with the file's <c>changeTrackingId</c> and the iterations compared
    /// (<c>iterationContext</c>). Lines and characters count from 1.
    /// </summary>
    /// <param name="content">The comment, Markdown.</param>
    /// <param name="filePath">The file's path with its leading <c>/</c>.</param>
    /// <param name="right">True for the changed file (right side), false for the original (left side).</param>
    /// <param name="start">The first line and character.</param>
    /// <param name="end">The last line, and the character after the last one.</param>
    /// <param name="changeTrackingId">The file's id across iterations (from the iteration's changes).</param>
    /// <param name="firstIteration">The left side's iteration (1: the pull request's base, "All changes").</param>
    /// <param name="secondIteration">The right side's iteration (the latest).</param>
    public static ThreadCreate LineThreadBody(
        string content,
        string filePath,
        bool right,
        (int Line, int Offset) start,
        (int Line, int Offset) end,
        int changeTrackingId,
        int firstIteration,
        int secondIteration)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        if (start.Line < 1 || end.Line < start.Line || start.Offset < 1 || end.Offset < 1)
        {
            throw new ArgumentException("Lines and characters count from 1, and the end is not before the start.", nameof(end));
        }

        var first = new CommentPosition(start.Line, start.Offset);
        var last = new CommentPosition(end.Line, end.Offset);
        return NewThreadBody(content) with
        {
            ThreadContext = right
                ? new CommentThreadContext(filePath, first, null, last, null)
                : new CommentThreadContext(filePath, null, first, null, last),
            PullRequestThreadContext = new GitPullRequestCommentThreadContext(
                changeTrackingId, new CommentIterationContext(firstIteration, secondIteration)),
        };
    }

    /// <summary>The body that sets a thread's status.</summary>
    public static ThreadStatusUpdate ThreadStatusBody(CommentThreadStatus status) => new((int)status);

    /// <summary>Lists the statuses services posted on a pull request, every post of every context.</summary>
    public Task<IReadOnlyList<GitPullRequestStatus>> ListStatusesAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{PullRequestPath(project, repositoryId, pullRequestId)}/statuses",
            AdoJsonContext.Default.AdoListGitPullRequestStatus,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Lists how the branch policies stand on a pull request (<c>{project}/_apis/policy/evaluations</c> with
    /// <c>artifactId=vstfs:///CodeReview/CodeReviewId/{projectId}/{pullRequestId}</c>), a preview API.
    /// </summary>
    public Task<IReadOnlyList<PolicyEvaluationRecord>> ListPolicyEvaluationsAsync(
        string project,
        Guid projectId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        _http.GetListAsync(
            $"{AdoPath.Segment(project)}/_apis/policy/evaluations",
            AdoJsonContext.Default.AdoListPolicyEvaluationRecord,
            new AdoQuery { { "artifactId", PullRequestArtifactId(projectId, pullRequestId) } },
            PolicyEvaluationsApiVersion,
            cancellationToken);

    /// <summary>
    /// The Requeue call for one policy evaluation (<c>PATCH {project}/_apis/policy/evaluations/{evaluationId}</c>, preview
    /// <see cref="PolicyEvaluationsApiVersion"/>, no request body, as "Evaluations - Requeue Policy Evaluation" documents
    /// it): one object that the confirm shows (<see cref="AdoHttp.BuildUri"/>) and <see cref="RequeuePolicyEvaluationAsync"/>
    /// sends, so what is shown is what is sent. Unverified against Azure DevOps (quirks.md).
    /// </summary>
    public static PolicyEvaluationRequeue RequeuePolicyEvaluation(string project, Guid evaluationId) =>
        new(PolicyEvaluationPath(project, evaluationId), PolicyEvaluationsApiVersion);

    /// <summary>
    /// Sends <paramref name="call"/>: for a build policy Azure DevOps queues a new build, cancelling one still running. The
    /// answer is not read (its shape is not verified): a success status is a success, whatever the body.
    /// </summary>
    public Task RequeuePolicyEvaluationAsync(PolicyEvaluationRequeue call, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(call);
        return _http.PatchOnceWithoutBodyAsync(call.Path, call.ApiVersion, cancellationToken);
    }

    /// <summary>One policy evaluation's path: <c>{project}/_apis/policy/evaluations/{evaluationId}</c>.</summary>
    public static string PolicyEvaluationPath(string project, Guid evaluationId) =>
        $"{AdoPath.Segment(project)}/_apis/policy/evaluations/{evaluationId:D}";

    /// <summary>
    /// Sets <paramref name="reviewerId"/>'s vote on a pull request
    /// (<c>PUT …/pullRequests/{id}/reviewers/{reviewerId}</c> with <c>{ "vote": n }</c>); adds them as a reviewer
    /// if they are not one yet.
    /// </summary>
    public Task<IdentityRefWithVote> SetVoteAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        Guid reviewerId,
        int vote,
        CancellationToken cancellationToken = default) =>
        _http.PutAsync(
            VotePath(project, repositoryId, pullRequestId, reviewerId),
            VoteBody(vote),
            AdoJsonContext.Default.ReviewerVoteUpdate,
            AdoJsonContext.Default.IdentityRefWithVote,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Flags or unflags <paramref name="reviewerId"/> on a pull request they review (<c>PATCH …/pullRequests/{id}/reviewers/
    /// {reviewerId}</c> with <c>{ "isFlagged": … }</c>): only the flag changes, never the vote, required or declined.
    /// </summary>
    public Task<IdentityRefWithVote> SetReviewerFlagAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        Guid reviewerId,
        bool isFlagged,
        CancellationToken cancellationToken = default) =>
        _http.PatchAsync(
            VotePath(project, repositoryId, pullRequestId, reviewerId),
            FlagBody(isFlagged),
            AdoJsonContext.Default.ReviewerFlagUpdate,
            AdoJsonContext.Default.IdentityRefWithVote,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Adds <paramref name="reviewerId"/>, not a reviewer yet, as an optional reviewer with the flag set (<c>PUT
    /// …/pullRequests/{id}/reviewers/{reviewerId}</c> with <see cref="FlaggedAddBody"/>). Only for someone who is not a
    /// reviewer: on a reviewer the PUT's vote of 0 would reset their vote.
    /// </summary>
    public Task<IdentityRefWithVote> AddFlaggedReviewerAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        Guid reviewerId,
        CancellationToken cancellationToken = default) =>
        _http.PutAsync(
            VotePath(project, repositoryId, pullRequestId, reviewerId),
            FlaggedAddBody,
            AdoJsonContext.Default.ReviewerFlaggedAdd,
            AdoJsonContext.Default.IdentityRefWithVote,
            cancellationToken: cancellationToken);

    /// <summary>The body that flags (true) or unflags (false) a reviewer.</summary>
    public static ReviewerFlagUpdate FlagBody(bool isFlagged) => new(isFlagged);

    /// <summary>The body that adds a reviewer with the flag set: no vote, optional.</summary>
    public static ReviewerFlaggedAdd FlaggedAddBody { get; } = new(0, true);

    /// <summary>
    /// Sets auto-complete on a pull request as <paramref name="setBy"/> (<c>PATCH …/pullRequests/{id}</c> with
    /// <c>autoCompleteSetBy</c> and <c>completionOptions</c>): it completes once every policy passes.
    /// </summary>
    public Task<GitPullRequest> SetAutoCompleteAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        Guid setBy,
        GitPullRequestCompletionOptions options,
        CancellationToken cancellationToken = default) =>
        UpdateAutoCompleteAsync(project, repositoryId, pullRequestId, AutoCompleteBody(setBy, options), cancellationToken);

    /// <summary>Updates the pull request's completion preferences through the 7.1 PR update endpoint.</summary>
    public Task<GitPullRequest> UpdateCompletionOptionsAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        PullRequestCompletionUpdate body,
        CancellationToken cancellationToken = default) =>
        _http.PatchAsync(
            PullRequestPath(project, repositoryId, pullRequestId),
            body,
            AdoJsonContext.Default.PullRequestCompletionUpdate,
            AdoJsonContext.Default.GitPullRequest,
            cancellationToken: cancellationToken);

    /// <summary>Cancels auto-complete (<c>PATCH …/pullRequests/{id}</c> with the empty id in <c>autoCompleteSetBy</c>).</summary>
    public Task<GitPullRequest> CancelAutoCompleteAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        UpdateAutoCompleteAsync(project, repositoryId, pullRequestId, CancelAutoCompleteBody, cancellationToken);

    /// <summary>
    /// Publishes a draft (<paramref name="isDraft"/> false) or marks a pull request as a draft (true):
    /// <c>PATCH …/pullRequests/{id}</c> with <c>{ "isDraft": … }</c>.
    /// </summary>
    public Task<GitPullRequest> SetDraftAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        bool isDraft,
        CancellationToken cancellationToken = default) =>
        _http.PatchAsync(
            PullRequestPath(project, repositoryId, pullRequestId),
            DraftBody(isDraft),
            AdoJsonContext.Default.PullRequestDraftUpdate,
            AdoJsonContext.Default.GitPullRequest,
            cancellationToken: cancellationToken);

    /// <summary>The body that publishes a draft (false) or marks a pull request as a draft (true).</summary>
    public static PullRequestDraftUpdate DraftBody(bool isDraft) => new(isDraft);

    /// <summary>Reactivates an abandoned pull request: <c>PATCH …/pullRequests/{id}</c> with <c>{ "status": "active" }</c>.</summary>
    public Task<GitPullRequest> ReactivateAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        CancellationToken cancellationToken = default) =>
        _http.PatchAsync(
            PullRequestPath(project, repositoryId, pullRequestId),
            ReactivateBody,
            AdoJsonContext.Default.PullRequestStatusUpdate,
            AdoJsonContext.Default.GitPullRequest,
            cancellationToken: cancellationToken);

    /// <summary>The body that reactivates an abandoned pull request.</summary>
    public static PullRequestStatusUpdate ReactivateBody { get; } = new("active");

    /// <summary>The policy artifact id of a pull request.</summary>
    public static string PullRequestArtifactId(Guid projectId, int pullRequestId) =>
        $"vstfs:///CodeReview/CodeReviewId/{projectId:D}/{Id(pullRequestId)}";

    /// <summary>The path a vote is sent to, for the confirm dialog to show.</summary>
    public static string VotePath(string project, Guid repositoryId, int pullRequestId, Guid reviewerId) =>
        $"{PullRequestPath(project, repositoryId, pullRequestId)}/reviewers/{reviewerId:D}";

    /// <summary>The path of a repository of the project.</summary>
    public static string RepositoryPath(string project, Guid repositoryId) =>
        $"{AdoPath.Segment(project)}/_apis/git/repositories/{repositoryId:D}";

    /// <summary>The path of a pull request in its repository, which updates are sent to.</summary>
    public static string PullRequestPath(string project, Guid repositoryId, int pullRequestId) =>
        $"{AdoPath.Segment(project)}/_apis/git/repositories/{repositoryId:D}/pullRequests/{Id(pullRequestId)}";

    /// <summary>The body of a vote: <c>{ "vote": n }</c> (10, 5, 0, -5, -10).</summary>
    public static ReviewerVoteUpdate VoteBody(int vote) => new(vote);

    /// <summary>The body that sets auto-complete.</summary>
    public static PullRequestAutoCompleteUpdate AutoCompleteBody(Guid setBy, GitPullRequestCompletionOptions options) =>
        new(new IdentityId(setBy), options ?? throw new ArgumentNullException(nameof(options)));

    /// <summary>The body that cancels auto-complete.</summary>
    public static PullRequestAutoCompleteUpdate CancelAutoCompleteBody { get; } = new(new IdentityId(Guid.Empty), null);

    private Task<GitPullRequest> UpdateAutoCompleteAsync(
        string project,
        Guid repositoryId,
        int pullRequestId,
        PullRequestAutoCompleteUpdate body,
        CancellationToken cancellationToken) =>
        _http.PatchAsync(
            PullRequestPath(project, repositoryId, pullRequestId),
            body,
            AdoJsonContext.Default.PullRequestAutoCompleteUpdate,
            AdoJsonContext.Default.GitPullRequest,
            cancellationToken: cancellationToken);

    private static string Id(int value) => value.ToString(CultureInfo.InvariantCulture);
}
