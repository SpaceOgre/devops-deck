using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Who a pull request comment suggests while <c>@</c> is typed: the people the pull request already carries (no
/// request), then the connection's team. Groups are offered only as reviewers, and marked; service accounts likewise
/// only as reviewers. Only people with an identity id are offered.
/// </summary>
public static class PullRequestMentionSources
{
    public static MentionLookup For(
        ActiveConnection connection,
        Func<(PullRequestSnapshot? PullRequest, IReadOnlyList<PullRequestThread>? Threads)> selected,
        IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(selected);
        return MentionSources.For(connection, () =>
        {
            var (pr, threads) = selected();
            return Task.FromResult<MentionSourceResult>(new MentionPeopleRead(People(pr, threads, connection.Descriptors)));
        }, log);
    }

    /// <summary>The author, the reviewers, then the comments' authors and the threads' identities.</summary>
    public static IReadOnlyList<MentionPerson> People(
        PullRequestSnapshot? pr,
        IReadOnlyList<PullRequestThread>? threads,
        PersonDescriptors? learned = null)
    {
        var people = new List<MentionPerson>();
        if (pr is not null)
        {
            MentionSources.Add(people, learned, pr.AuthorId, pr.Author, false, pr.AuthorDescriptor, "Author");
            foreach (var reviewer in pr.Reviewers)
            {
                MentionSources.Add(people, learned, reviewer.Id, reviewer.Name, reviewer.IsGroup, reviewer.Descriptor, "Reviewer");
            }
        }

        const string inThreads = "In the threads";
        foreach (var comment in (threads ?? []).SelectMany(t => t.Comments))
        {
            if (!MentionSources.IsGroup(comment.AuthorDescriptor) && !MentionSources.IsService(comment.Author, comment.AuthorDescriptor))
            {
                MentionSources.Add(people, learned, comment.AuthorId, comment.Author, false, comment.AuthorDescriptor, inThreads);
            }
        }

        foreach (var identity in (threads ?? []).SelectMany(t => t.Identities))
        {
            if (!identity.IsGroup && !MentionSources.IsGroup(identity.Descriptor) && !MentionSources.IsService(identity.Name, identity.Descriptor))
            {
                MentionSources.Add(people, learned, identity.Id, identity.Name, false, identity.Descriptor, inThreads);
            }
        }

        return people;
    }
}
