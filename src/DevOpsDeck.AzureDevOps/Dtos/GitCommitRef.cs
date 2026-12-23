namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>A commit as a pull request lists it (<c>pullRequests/{id}/commits</c>).</summary>
/// <param name="CommitId">The SHA-1, 40 hex digits.</param>
/// <param name="Author">Who wrote it, and when.</param>
/// <param name="Committer">Who committed it, and when.</param>
/// <param name="Comment">The message (may be cut: <paramref name="CommentTruncated"/>).</param>
/// <param name="CommentTruncated">Whether the message was cut.</param>
public sealed record GitCommitRef(
    string? CommitId,
    GitUserDate? Author,
    GitUserDate? Committer,
    string? Comment,
    bool CommentTruncated);

/// <summary>A name and a date of a git operation.</summary>
/// <param name="Name">The name as git records it.</param>
/// <param name="Email">The e-mail address as git records it.</param>
/// <param name="Date">When.</param>
public sealed record GitUserDate(string? Name, string? Email, DateTimeOffset? Date);

/// <summary>A reference to another resource: a work item linked to a pull request (<c>pullRequests/{id}/workitems</c>).</summary>
/// <param name="Id">Its id, as text.</param>
/// <param name="Url">Its REST address.</param>
public sealed record ResourceRef(string? Id, string? Url);
