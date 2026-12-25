using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The open pull requests the app holds, for what a comment suggests while <c>!</c> is typed: part of the slice's public
/// contract. No lease and no request.
/// </summary>
public static class SuggestedPullRequests
{
    /// <summary>Those of the running lists of <paramref name="connection"/>.</summary>
    public static IEnumerable<MentionItem> Held(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return RunningPullRequests.Of(connection)
            .Where(l => !l.IsAbandoned)
            .SelectMany(l => l.Rows)
            .Select(r => r.Snapshot)
            .OfType<PullRequestSnapshot>()
            .Where(p => p.State == PullRequestState.Active)
            .Select(p => Of(p, connection.UserId));
    }

    /// <summary>A pull request as the list shows it.</summary>
    public static MentionItem Of(PullRequestSnapshot pullRequest, Guid? me)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        return Of(pullRequest.Id, pullRequest.Title, pullRequest.Author, pullRequest.AuthorId, me);
    }

    /// <summary>A pull request as the list shows it, from what was read of it.</summary>
    public static MentionItem Of(int id, string title, string? author, string? authorId, Guid? me) => new(
        new MarkdownMention(MentionKind.PullRequest, id, title, "Icon.PullRequest", null, null, null, StatusKind.Neutral),
        author,
        me is { } user && PersonKey.IsSame(authorId, user));

    /// <summary>What a comment on <paramref name="row"/> suggests: its people, its work items and those its texts mention, then the rest.</summary>
    internal static MentionLookup For(PullRequestRowViewModel? row, ActiveConnection connection, LinkedWorkItems? links, IAppLog log) =>
        PullRequestMentionSources.For(connection, () => (row?.Snapshot, row?.Threads), log) with
        {
            Items = new SuggestedItems(
                connection,
                (MentionKind.PullRequest, row?.Id ?? 0),
                links,
                () => [.. row?.WorkItems ?? [], .. row?.MentionedWorkItems ?? []],
                () => (row?.MentionedPullRequests ?? []).Select(p => p.Snapshot).Where(p => p.State == PullRequestState.Active).Select(p => Of(p, connection.UserId))),
        };

    /// <summary>A pane shows <paramref name="pullRequest"/>: it is suggested from now on, for as long as it is open.</summary>
    internal static void Shown(ActiveConnection connection, PullRequestSnapshot? pullRequest)
    {
        if (pullRequest is null)
        {
            return;
        }

        var shown = ShownItems.For(connection);
        if (pullRequest.State == PullRequestState.Active)
        {
            shown.Show(Of(pullRequest, connection.UserId));
        }
        else
        {
            shown.Forget(MentionKind.PullRequest, pullRequest.Id);
        }
    }
}
