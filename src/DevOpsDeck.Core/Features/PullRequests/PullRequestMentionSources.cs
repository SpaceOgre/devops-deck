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
    public const string TeamNote = "Your team could not be read.";

    public static MentionLookup For(
        ActiveConnection connection,
        Func<(PullRequestSnapshot? PullRequest, IReadOnlyList<PullRequestThread>? Threads)> selected,
        IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(log);
        return new MentionLookup(
            connection.UserId,
            [new Carried(connection, selected), new Team(connection, log)],
            id => connection.SignInNames.Find(id.ToString("D")));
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
            Add(people, learned, pr.AuthorId, pr.Author, false, pr.AuthorDescriptor, "Author");
            foreach (var reviewer in pr.Reviewers)
            {
                Add(people, learned, reviewer.Id, reviewer.Name, reviewer.IsGroup, reviewer.Descriptor, "Reviewer");
            }
        }

        const string inThreads = "In the threads";
        foreach (var comment in (threads ?? []).SelectMany(t => t.Comments))
        {
            if (!IsGroup(comment.AuthorDescriptor) && !IsService(comment.Author, comment.AuthorDescriptor))
            {
                Add(people, learned, comment.AuthorId, comment.Author, false, comment.AuthorDescriptor, inThreads);
            }
        }

        foreach (var identity in (threads ?? []).SelectMany(t => t.Identities))
        {
            if (!identity.IsGroup && !IsGroup(identity.Descriptor) && !IsService(identity.Name, identity.Descriptor))
            {
                Add(people, learned, identity.Id, identity.Name, false, identity.Descriptor, inThreads);
            }
        }

        return people;
    }

    /// <summary>A build service or another account no person reads.</summary>
    public static bool IsService(string? name, string? descriptor, string? uniqueName = null) =>
        descriptor?.StartsWith("svc.", StringComparison.Ordinal) == true
        || descriptor?.StartsWith("s2s.", StringComparison.Ordinal) == true
        || uniqueName?.StartsWith(@"Build\", StringComparison.OrdinalIgnoreCase) == true
        || name?.Contains("Build Service", StringComparison.OrdinalIgnoreCase) == true
        || name?.Contains("Test Service", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsGroup(string? descriptor) =>
        descriptor?.StartsWith("vssgp.", StringComparison.Ordinal) == true
        || descriptor?.StartsWith("aadgp.", StringComparison.Ordinal) == true;

    private static void Add(
        List<MentionPerson> people,
        PersonDescriptors? learned,
        string? id,
        string? name,
        bool isGroup,
        string? descriptor,
        string detail)
    {
        if (!Guid.TryParse(id, out var key) || key == Guid.Empty || string.IsNullOrWhiteSpace(name) || people.Any(p => p.Id == key))
        {
            return;
        }

        var person = new PersonKey(key.ToString("D"), name.Trim(), isGroup, string.IsNullOrWhiteSpace(descriptor) ? null : descriptor);
        people.Add(new MentionPerson(key, learned?.Fill(person) ?? person, detail));
    }

    private sealed class Carried(
        ActiveConnection connection,
        Func<(PullRequestSnapshot? PullRequest, IReadOnlyList<PullRequestThread>? Threads)> selected) : IMentionSource
    {
        public Task<MentionSourceResult> LoadAsync()
        {
            var (pr, threads) = selected();
            return Task.FromResult(new MentionSourceResult(People(pr, threads, connection.Descriptors)));
        }
    }

    private sealed class Team(ActiveConnection connection, IAppLog log) : IMentionSource
    {
        public async Task<MentionSourceResult> LoadAsync()
        {
            var read = await connection.TeamMembers.ReadAsync(log);
            var people = new List<MentionPerson>();
            foreach (var member in read.Members)
            {
                if (member.IsContainer != true && !IsGroup(member.Descriptor) && !IsService(member.DisplayName, member.Descriptor, member.UniqueName))
                {
                    Add(people, connection.Descriptors, member.Id, member.DisplayName, false, member.Descriptor, "In your team");
                }
            }

            return new MentionSourceResult(people, read.Failed ? TeamNote : null);
        }
    }
}
