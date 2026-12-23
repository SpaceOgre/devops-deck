using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A pull request mentioned (<c>!4817</c>) in the selected pull request's description or comments.</summary>
/// <param name="Snapshot">The pull request (Open in browser takes it).</param>
/// <param name="Status">Active, completed or abandoned.</param>
public sealed record MentionedPullRequest(PullRequestSnapshot Snapshot, PullRequestStatus Status)
{
    /// <summary>Its status as the chip says it: Draft, Active, Completed or Abandoned.</summary>
    public string StatusText => Status is PullRequestStatus.Active or PullRequestStatus.Completed or PullRequestStatus.Abandoned
        ? PullRequestRules.StateText(PullRequestRules.StateOf(Status), Snapshot.IsDraft)
        : "Unknown";

    /// <summary>The status's colour: active running (blue, as Azure DevOps), completed succeeded, the rest neutral.</summary>
    public StatusKind StatusKind => Status switch
    {
        PullRequestStatus.Active when Snapshot.IsDraft => StatusKind.Neutral,
        PullRequestStatus.Active => StatusKind.Running,
        PullRequestStatus.Completed => StatusKind.Succeeded,
        _ => StatusKind.Neutral,
    };
}

/// <summary>
/// What the selected pull request's mentions name, for its description and comments (<see cref="IMarkdownMentions"/>):
/// the work items read with its linked ones, the pull requests read by id, the people it already carries
/// (<see cref="People"/>: no request) and the people nothing else names, read by id (<see cref="ReadPeopleAsync"/>). A
/// work item or pull request it does not know (not loaded yet, or an id that could not be read) stays as written; a
/// person it does not know shows as <c>@unknown user</c>. One per detail pane, filled for the selected row.
/// </summary>
public sealed class PullRequestMentions : IMarkdownMentions
{
    /// <summary>The most pull requests read by id for one selection; further mentions stay text.</summary>
    public const int MaxPullRequestReads = 10;

    private Dictionary<int, LinkedWorkItem> _workItems = [];
    private Dictionary<int, MentionedPullRequest> _pullRequests = [];
    private Dictionary<Guid, MarkdownPerson> _people = [];

    public PullRequestMentions() => PeopleOnly = new PeopleView(this);

    public event EventHandler? Changed;

    /// <summary>
    /// The same people, and no work items or pull requests: what the reply and comment preview shows (a person mention
    /// as the person; <c>#123</c> and <c>!123</c> as typed, since a chip there would open something from a dialog).
    /// Nothing is read while typing: only who is already known.
    /// </summary>
    public IMarkdownMentions PeopleOnly { get; }

    public MarkdownPerson? FindPerson(Guid id) => _people.GetValueOrDefault(id);

    public MarkdownMention? Find(MentionKind kind, int id) => kind switch
    {
        MentionKind.WorkItem when _workItems.TryGetValue(id, out var item) => ToMention(item),
        MentionKind.PullRequest when _pullRequests.TryGetValue(id, out var pr) => ToMention(pr),
        _ => null,
    };

    /// <summary>The work item behind a work item mention, or null.</summary>
    public LinkedWorkItem? WorkItem(int id) => _workItems.GetValueOrDefault(id);

    /// <summary>The pull request behind a pull request mention, or null.</summary>
    public MentionedPullRequest? PullRequest(int id) => _pullRequests.GetValueOrDefault(id);

    /// <summary>Shows what is known now; raises <see cref="Changed"/> when it differs from before.</summary>
    public void Show(IEnumerable<LinkedWorkItem>? workItems, IEnumerable<MentionedPullRequest>? pullRequests, IEnumerable<MarkdownPerson>? people = null)
    {
        var items = (workItems ?? []).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var prs = (pullRequests ?? []).GroupBy(p => p.Snapshot.Id).ToDictionary(g => g.Key, g => g.First());
        var known = (people ?? []).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        if (Same(items, _workItems) && Same(prs, _pullRequests) && Same(known, _people))
        {
            return;
        }

        _workItems = items;
        _pullRequests = prs;
        _people = known;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The people a person mention (<c>@&lt;GUID&gt;</c>) in the pull request's texts can name, at no cost: everyone it
    /// already carries. In order, the first name and descriptor sent for an id winning: the author, the reviewers, the
    /// comments' authors, each thread's <c>identities</c>, then the signed-in user (by the connection's id, name and
    /// descriptor, when the pull request names them nowhere), then the people the connection read by id
    /// (<paramref name="read"/>, see <see cref="ReadPeopleAsync"/>). Ids are matched as GUIDs, so their case does not
    /// matter. An id none of these names shows as <c>@unknown user</c>.
    /// </summary>
    public static IReadOnlyList<MarkdownPerson> People(
        PullRequestSnapshot? pr,
        IReadOnlyList<PullRequestThread>? threads,
        Guid? me,
        string? myName = null,
        string? myDescriptor = null,
        PersonDescriptors? learned = null,
        IdentityNames? read = null)
    {
        var people = new Dictionary<Guid, PersonKey>();
        if (pr is not null)
        {
            Add(people, pr.AuthorId, pr.Author, false, pr.AuthorDescriptor);
            foreach (var reviewer in pr.Reviewers)
            {
                Add(people, reviewer.Id, reviewer.Name, reviewer.IsGroup, reviewer.Descriptor);
            }
        }

        foreach (var thread in threads ?? [])
        {
            foreach (var comment in thread.Comments)
            {
                Add(people, comment.AuthorId, comment.Author, false, comment.AuthorDescriptor);
            }
        }

        foreach (var thread in threads ?? [])
        {
            foreach (var identity in thread.Identities)
            {
                Add(people, identity.Id, identity.Name, identity.IsGroup, identity.Descriptor);
            }
        }

        if (me is { } myId && myId != Guid.Empty)
        {
            Add(people, myId.ToString("D"), myName ?? string.Empty, false, myDescriptor);
        }

        foreach (var person in read?.Named() ?? [])
        {
            Add(people, person.Id, person.Name, person.IsGroup, person.Descriptor);
        }

        // Someone every payload here sent without a descriptor takes the one the connection learned for their id.
        return [.. people.Select(p => new MarkdownPerson(p.Key, learned?.Fill(p.Value) ?? p.Value, me is { } id && p.Key == id))];
    }

    // The first name for an id wins; a descriptor sent later fills in one the first left out.
    private static void Add(Dictionary<Guid, PersonKey> people, string? id, string? name, bool isGroup, string? descriptor)
    {
        if (!Guid.TryParse(id, out var key) || key == Guid.Empty)
        {
            return;
        }

        var hasDescriptor = !string.IsNullOrWhiteSpace(descriptor);
        if (people.TryGetValue(key, out var known))
        {
            if (string.IsNullOrWhiteSpace(known.Descriptor) && hasDescriptor)
            {
                people[key] = known with { Descriptor = descriptor };
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            people[key] = new PersonKey(key.ToString("D"), name.Trim(), isGroup, hasDescriptor ? descriptor : null);
        }
    }

    /// <summary>A work item's chip: its type's icon in the type's colour, id, title and state.</summary>
    public static MarkdownMention ToMention(LinkedWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new MarkdownMention(MentionKind.WorkItem, item.Id, item.Title, item.IconKey, item.TypeColour, item.State, item.StateColour, item.StateStatus);
    }

    /// <summary>A pull request's chip: <c>Icon.PullRequest</c>, id, title and status.</summary>
    public static MarkdownMention ToMention(MentionedPullRequest pr)
    {
        ArgumentNullException.ThrowIfNull(pr);
        return new MarkdownMention(MentionKind.PullRequest, pr.Snapshot.Id, pr.Snapshot.Title, KindIcons.PullRequest, null, pr.StatusText, null, pr.StatusKind);
    }

    /// <summary>
    /// The ids mentioned in a description and comments, each kind in order of appearance, each once. Mentions in code,
    /// link text and addresses do not count (the same rules the view renders by).
    /// </summary>
    public static (IReadOnlyList<int> WorkItems, IReadOnlyList<int> PullRequests) Ids(string? description, IEnumerable<PullRequestThread>? threads)
    {
        var all = MarkdownMentions.Find(description)
            .Concat((threads ?? []).SelectMany(t => t.Comments).SelectMany(c => MarkdownMentions.Find(c.Content)))
            .Distinct()
            .ToList();
        return ([.. all.Where(m => m.Kind == MentionKind.WorkItem).Select(m => m.Id)], [.. all.Where(m => m.Kind == MentionKind.PullRequest).Select(m => m.Id)]);
    }

    /// <summary>The people mentioned (<c>@&lt;GUID&gt;</c>) in a description and comments, in order, each once.</summary>
    public static IReadOnlyList<Guid> PeopleIds(string? description, IEnumerable<PullRequestThread>? threads) =>
        [.. MarkdownMentions.FindPeople(description)
            .Concat((threads ?? []).SelectMany(t => t.Comments).SelectMany(c => MarkdownMentions.FindPeople(c.Content)))
            .Distinct()];

    /// <summary>
    /// Reads the people among <paramref name="mentioned"/> that nothing else names (not in <paramref name="known"/>, and
    /// never asked for on this connection) in one Identities - Read Identities call on the identity service, at most
    /// <see cref="AdoOrganization.MaxIdentityIds"/> of them (further ones stay unknown), and keeps the answer in the
    /// connection's <see cref="IdentityNames"/>. True when a read was made. A failure is quiet: the ids stay
    /// <c>@unknown user</c> for the run and the failure is logged once per kind (never an id).
    /// </summary>
    public static Task<bool> ReadPeopleAsync(
        ActiveConnection connection,
        IReadOnlyList<Guid> mentioned,
        IEnumerable<Guid> known,
        IAppLog log,
        CancellationToken cancellationToken) =>
        MentionedPeople.ReadAsync(connection, mentioned, known, log, cancellationToken);

    /// <summary>
    /// The pull requests <paramref name="ids"/> names: those the lists already hold cost nothing (<paramref name="known"/>);
    /// the first <see cref="MaxPullRequestReads"/> others are read one call each (<c>GET {project}/_apis/git/pullrequests/{id}</c>),
    /// one at a time. An id that cannot be read (missing, no access, any failure) is left out, so its mention stays text.
    /// </summary>
    public static async Task<IReadOnlyList<MentionedPullRequest>> LoadPullRequestsAsync(
        ActiveConnection connection,
        IReadOnlyList<int> ids,
        Func<int, PullRequestSnapshot?> known,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(known);
        var found = new List<MentionedPullRequest>();
        var toRead = new List<int>();
        foreach (var id in ids.Distinct())
        {
            if (known(id) is { } listed)
            {
                found.Add(new MentionedPullRequest(listed, PullRequestStatus.Active));
            }
            else if (toRead.Count < MaxPullRequestReads)
            {
                toRead.Add(id);
            }
        }

        if (toRead.Count == 0)
        {
            return found;
        }

        var me = await connection.GetUserIdAsync(cancellationToken);
        foreach (var id in toRead)
        {
            try
            {
                var pr = await connection.Git.GetPullRequestAsync(connection.Project, id, cancellationToken);
                found.Add(new MentionedPullRequest(LoadPullRequests.Map(pr, PullRequestGroup.Other, me), pr.Status));
            }
            catch (AdoApiException)
            {
                // Not there, or not readable with this token: the mention stays as written.
            }
        }

        return found;
    }

    private static bool Same<TKey, T>(Dictionary<TKey, T> a, Dictionary<TKey, T> b)
        where TKey : notnull =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var other) && Equals(pair.Value, other));

    // The preview's view of the same people: no work item or pull request chips.
    private sealed class PeopleView(PullRequestMentions owner) : IMarkdownMentions
    {
        public event EventHandler? Changed
        {
            add => owner.Changed += value;
            remove => owner.Changed -= value;
        }

        public MarkdownMention? Find(MentionKind kind, int id) => null;

        public MarkdownPerson? FindPerson(Guid id) => owner.FindPerson(id);
    }
}
