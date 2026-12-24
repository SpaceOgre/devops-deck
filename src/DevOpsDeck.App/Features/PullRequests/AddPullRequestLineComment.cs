using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>What Comment on line acts on: the pull request, the lines (an anchor) and the first line's text, for the dialog.</summary>
/// <param name="PullRequest">The pull request.</param>
/// <param name="Anchor">The file, side, lines and characters, and the iterations compared.</param>
/// <param name="LineText">The first line's text as the diff shows it.</param>
public sealed record LineCommentSubject(PullRequestSnapshot PullRequest, DiffThreadAnchor Anchor, string LineText)
{
    /// <summary>Set when the diff is "Since my last review".</summary>
    public SinceReviewFile? Since { get; init; }

    /// <summary>Where, in words: <c>src/Retry.cs, line 42</c>, <c>lines 40–42</c>, with <c>(original)</c> on the left side.</summary>
    public string Where
    {
        get
        {
            var lines = Anchor.StartLine == Anchor.EndLine
                ? $"line {Anchor.StartLine.ToString(CultureInfo.InvariantCulture)}"
                : $"lines {Anchor.StartLine.ToString(CultureInfo.InvariantCulture)}–{Anchor.EndLine.ToString(CultureInfo.InvariantCulture)}";
            var side = Anchor.Side == DiffSide.Left ? " of the original" : string.Empty;
            return $"{Anchor.FilePath.TrimStart('/')}, {lines}{side}";
        }
    }
}

/// <summary>
/// Starts a new thread on lines of a changed file, from its diff: <c>POST …/pullRequests/{id}/threads</c> with one text
/// comment, status active, a <c>threadContext</c> (the file, and the first and last character on one side: right for an
/// added or unchanged line, left for a removed one) and a <c>pullRequestThreadContext</c> (the file's
/// <c>changeTrackingId</c> and the iterations compared, 1 and the latest: "All changes"), as Microsoft Learn's sample
/// sends it (<see cref="GitClient.LineThreadBody"/>). The comment is typed in the message dialog (Write/Preview,
/// Ctrl+Enter). Key: N while a diff is open; a click on a line's "+".
/// </summary>
public static class AddPullRequestLineComment
{
    /// <summary>Applies when the subject has lines; drafts take comments too.</summary>
    public static ActionAvailability Check(LineCommentSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (PullRequestRules.Closed(subject.PullRequest) is { } closed)
        {
            return closed;
        }

        if (subject.Since is { InAllChanges: false })
        {
            return ActionAvailability.Unavailable(subject.Since.AllChangesCut
                ? "All changes is cut at one page of files and this one is not among them, so a comment on it is off here."
                : "This file is not in All changes, so a comment on it is off here.");
        }

        if (subject.Since is not null && subject.Anchor.Side == DiffSide.Left)
        {
            return ActionAvailability.Unavailable("Comments on the left side are off in Since my last review: its lines are not those Azure DevOps would place them on.");
        }

        return subject.Anchor.ChangeTrackingId <= 0
            ? ActionAvailability.Unavailable("Azure DevOps sent no tracking id for this file, so a comment on its lines cannot be anchored; comment in the browser.")
            : ActionAvailability.Available;
    }

    /// <summary>The body sent for <paramref name="anchor"/> and <paramref name="text"/>.</summary>
    public static AzureDevOps.Dtos.ThreadCreate Body(DiffThreadAnchor anchor, string text)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return GitClient.LineThreadBody(
            text,
            anchor.FilePath,
            anchor.Side == DiffSide.Right,
            (anchor.StartLine, anchor.StartOffset),
            (anchor.EndLine, anchor.EndOffset),
            anchor.ChangeTrackingId,
            anchor.FirstIteration,
            anchor.SecondIteration);
    }

    /// <summary>The same thread on the file as a whole, without lines: for a draft whose line is gone.</summary>
    public static AzureDevOps.Dtos.ThreadCreate FileBody(DiffThreadAnchor anchor, string text) =>
        Body(anchor, text) with { ThreadContext = new AzureDevOps.Dtos.CommentThreadContext(anchor.FilePath, null, null) };

    // Which version of the file the lines are of: the iteration the diff was read with, which a push since may have passed.
    private static string Lines(DiffThreadAnchor anchor)
    {
        var iteration = anchor.SecondIteration.ToString(CultureInfo.InvariantCulture);
        return anchor.Side == DiffSide.Right
            ? $"these lines of the file as of iteration {iteration}, the latest when this diff was read"
            : $"these lines of the original file, the side before the change, compared with iteration {iteration}";
    }

    public static ActionRequest Create(ActiveConnection connection, LineCommentSubject subject, Action? refresh, IMarkdownMentions? people = null, MentionLookup? mentions = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(subject);
        var pr = subject.PullRequest;
        var anchor = subject.Anchor;
        var path = GitClient.ThreadsPath(connection.Project, pr.RepositoryId, pr.Id);
        var line = subject.LineText.Trim();
        if (line.Length > 120)
        {
            line = string.Concat(line.AsSpan(0, 119), "…");
        }

        return (ActionRequest.ForWriteWithMessage(
            $"Comment on {subject.Where}?",
            $"Starts a new active thread on {Lines(anchor)}: it counts as an unresolved comment until someone resolves it, and "
                + "the author and reviewers are notified.",
            text => WriteRequest.Json(connection.Http, "POST", path, Body(anchor, text), AdoJsonContext.Default.ThreadCreate),
            $"!{pr.Id} · {pr.Repository}",
            "Comment",
            "Comment (Ctrl+Enter sends)",
            "Write your comment on the line. Markdown works; Enter starts a new line, Ctrl+Enter sends.",
            (text, ct) => connection.Git.CreateThreadAsync(connection.Project, pr.RepositoryId, pr.Id, Body(anchor, text), ct)) with
        {
            SubjectCode = line.Length == 0 ? null : line,
            SuccessMessage = $"Commented on {subject.Where}.",
            Refresh = refresh,
        }).WithPreviewMentions(people).WithMentions(mentions)
            .WithImages(ImageTarget.ForPullRequest(connection, pr.RepositoryId, pr.Id));
    }
}
