using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.Phone.Writing;

/// <summary>The version to tag, by the team profile and the Releases tab: nothing of it is chosen on the phone.</summary>
/// <param name="Name">The tag's name.</param>
/// <param name="Branch">The branch the version is on.</param>
/// <param name="RepositoryId">The id of the profile's repository, which its runs are asked for by; null when it is not known.</param>
public sealed record TagWanted(string Name, string Branch, Guid? RepositoryId);

/// <summary>What was found to create, or why nothing can be.</summary>
internal closed record TagLook(IReadOnlyList<RepositoryTag> Tags)
{
    /// <summary>The tag can be created as it says.</summary>
    internal sealed record Found(TagPlan Plan, IReadOnlyList<RepositoryTag> Tags) : TagLook(Tags);

    /// <summary>It cannot: <paramref name="Why"/> is a sentence. With <paramref name="IsOver"/> reading it again cannot help: Releases has what comes next.</summary>
    internal sealed record Not(string Why, IReadOnlyList<RepositoryTag> Tags, bool IsOver = false) : TagLook(Tags);
}

/// <summary>
/// The tag of a new version as it was read at one moment: the commit, its build, and what it starts, by the desktop's rules. The same
/// read is made again right before it is sent, and <see cref="ChangeTo"/> says what is not as it was shown.
/// </summary>
internal sealed record TagPlan
{
    private const string Browser = "Tag it in the desktop app or the browser.";

    internal required ActiveConnection Connection { get; init; }

    internal required TagWanted Wanted { get; init; }

    /// <summary>The profile's repository, by its name.</summary>
    internal required string Repository { get; init; }

    /// <summary>The branch's newest commit.</summary>
    internal required TagCommit Commit { get; init; }

    internal required CommitBuild Build { get; init; }

    internal required TagEffects Effects { get; init; }

    /// <summary>Where it may be deployed and what runs there, production marked.</summary>
    internal IReadOnlyList<string> Deploys => Effects.LinesWith(e => DeployWords.MarkOf(Connection.Profile, e));

    /// <summary>What to look at first, a sentence each.</summary>
    internal required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>The environments whose names are typed first: every one that is production, or may be, and that the tag may deploy to.</summary>
    internal required IReadOnlyList<string> Names { get; init; }

    /// <summary>Reads it: the tags, the branches, the commit with its build, what earlier tags started, and what runs where that may deploy it.</summary>
    /// <param name="connection">The connection with the team profile.</param>
    /// <param name="wanted">The version.</param>
    /// <param name="targets">Reads what runs where, right then.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">Stops it.</param>
    internal static async Task<TagLook> ReadAsync(
        ActiveConnection connection, TagWanted wanted, Func<CancellationToken, Task<TargetsAgain>> targets, TimeProvider time, CancellationToken cancellationToken)
    {
        if (connection.Profile.Versioning is not { } versioning)
        {
            return new TagLook.Not("The team profile does not say how versions are tagged any more.", [], IsOver: true);
        }

        if (GitTagNames.Problem(wanted.Name) is { } problem)
        {
            return new TagLook.Not(problem, [], IsOver: true);
        }

        var reads = new TagReads(connection, versioning.Repository, wanted.RepositoryId);
        var (tags, areAll) = await reads.AllTagsAsync(null, cancellationToken);
        var versions = VersionsOf(tags, versioning);
        if (WhyNotNext(wanted, tags, areAll, versions, versioning) is { } notNext)
        {
            return new TagLook.Not(notNext, tags, IsOver: true);
        }

        var (branches, areAllBranches) = await reads.BranchesAsync(cancellationToken);
        var tip = branches.GetValueOrDefault(wanted.Branch) ?? (areAllBranches ? null : await reads.TipAsync(wanted.Branch, cancellationToken));
        if (tip is null)
        {
            return new TagLook.Not(NoBranch(wanted.Branch), tags);
        }

        if (NothingNew(wanted.Branch, tip, versions) is { } nothing)
        {
            return new TagLook.Not(nothing, tags, IsOver: true);
        }

        var commits = await reads.CommitsAsync(wanted.Branch, tip, cancellationToken);
        if (commits.Commits.FirstOrDefault(c => c.Id == tip) is not { } commit)
        {
            return new TagLook.Not($"Azure DevOps did not say what the newest commit of {wanted.Branch} is.", tags);
        }

        var build = CommitBuild.Of(commit.Id, commit.At, commits.Runs);
        var choice = EarlierTagChoice.Of(wanted.Name, tags.Select(t => t.Name), versioning.Tag);
        var (starts, notShown) = await reads.StartsAsync(choice, tags, areAll, time, cancellationToken);
        var deployed = DeployGuards.TagTargets([.. starts.Runs.Select(LoadDeployments.Map)], starts.IsAll, connection.Profile, guessesAlways: true);
        IReadOnlyList<TargetDeployments> now = [];
        if (deployed.Count > 0)
        {
            switch (await targets(cancellationToken))
            {
                case TargetsRead read:
                    now = read.Targets;
                    break;
                case TargetsNotRead not:
                    return new TagLook.Not($"What {wanted.Name} would take the place of is not known. {not.Problem}", tags);
            }
        }

        var effects = new TagEffects(choice, starts, notShown, DeployGuards.TagDeploys(deployed, wanted.Name, commit.Id, now, connection.Profile));
        return new TagLook.Found(
            new TagPlan
            {
                Connection = connection,
                Wanted = wanted,
                Repository = versioning.Repository,
                Commit = commit,
                Build = build,
                Effects = effects,
                Names = NamesOf(effects, connection.Profile),
                Warnings =
                [
                    .. BuildWarning(commit, build, wanted.Branch, commits.RunsProblem, time) is { } doubt ? [doubt] : Array.Empty<string>(),
                    .. tags.Where(t => t.CommitId == commit.Id).Select(t => t.Name).ToList() is { Count: > 0 } has ? [$"{commit.ShortId} has the tag {WordText.Join(has)} already."] : Array.Empty<string>(),
                    .. VersionTagChoices.CutBranch(wanted.Branch, wanted.Name, branches.Keys, versioning) is { } cut ? [$"{cut} is there already: {wanted.Name} is usually tagged on it."] : Array.Empty<string>(),
                    .. VersionTagChoices.Notes(wanted.Branch, wanted.Name, versions, versioning),
                    .. effects.Deploys.Select(d => TagEffects.AgeText(wanted.Name, d)).OfType<string>(),
                    .. effects.StartsNothing && effects.Deploys.Count > 0 ? [effects.NoNameText] : Array.Empty<string>(),
                ],
            },
            tags);
    }

    /// <summary>What is not as it was shown, as a sentence; null when all of it is.</summary>
    internal string? ChangeTo(TagPlan now, TimeProvider time) =>
        now.Commit.Id != Commit.Id ? Moved(now.Commit.Id)
        : now.Repository != Repository || now.Commit != Commit ? $"The commit {Commit.ShortId} is not as it was shown."
        : now.Build != Build ? $"The build of {Commit.ShortId} is not as it was shown. {now.Build.Text(time)}."
        : !Shown(this).SequenceEqual(Shown(now)) ? $"What {Wanted.Name} starts, or what runs there, is not as it was shown."
        : null;

    /// <summary>
    /// The branch's newest commit and the tags once more, two requests: the very last before the send, as the reads of
    /// <see cref="ReadAsync"/> after them take a while. Why it must not go, as a sentence; null when both are as they were.
    /// </summary>
    internal async Task<string?> LastChangeAsync(CancellationToken cancellationToken)
    {
        var versioning = Connection.Profile.Versioning!;
        var reads = new TagReads(Connection, Repository, Wanted.RepositoryId);
        var (branch, read) = (reads.TipAsync(Wanted.Branch, cancellationToken), reads.AllTagsAsync(null, cancellationToken));
        await Task.WhenAll(branch, read);
        var (tags, areAll) = await read;
        var versions = VersionsOf(tags, versioning);
        return await branch is not { } tip ? NoBranch(Wanted.Branch)
            : tip != Commit.Id ? Moved(tip)
            : WhyNotNext(Wanted, tags, areAll, versions, versioning) ?? NothingNew(Wanted.Branch, tip, versions);
    }

    /// <summary>The highest version that is tagged on a commit; null when none is. Such a commit is nothing to tag.</summary>
    internal static VersionTag? VersionOn(string commit, IEnumerable<VersionTag> versions) =>
        versions.Where(v => v.CommitId == commit).MaxBy(v => v.Version);

    private static string? NothingNew(string branch, string tip, IEnumerable<VersionTag> versions) => VersionOn(tip, versions) is { } last
        ? $"There are no new commits on {branch} since {last.Name}, so there is nothing to tag. To run what {last.Name} starts again, use Redeploy or its pipeline." : null;

    private static List<VersionTag> VersionsOf(IReadOnlyList<RepositoryTag> tags, VersioningSettings versioning) =>
    [
        .. tags.Select(t => VersionNames.TryParseTag(versioning.Tag, t.Name) is { } version ? new VersionTag(t.Name, version, t.ObjectId, t.CommitId, t.IsAnnotated, null) : null)
            .OfType<VersionTag>(),
    ];

    private static string? WhyNotNext(TagWanted wanted, IReadOnlyList<RepositoryTag> tags, bool areAll, List<VersionTag> versions, VersioningSettings versioning) =>
        // The next version is worked out from them, so one that was not read could be higher, or this one.
        !areAll ? $"The repository has more tags than the app reads, so it is not known that {wanted.Name} is next. {Browser}"
        : tags.FirstOrDefault(t => string.Equals(t.Name, wanted.Name, StringComparison.OrdinalIgnoreCase)) is { } there ? $"{there.Name} exists already, on {TagCommit.Shorten(there.CommitId)}."
        : VersionTagChoices.For(wanted.Branch, versions, versioning) is not [{ IsNext: true, Name: var next }, ..] || next != wanted.Name
            ? $"{wanted.Name} is not the version that comes next on {wanted.Branch} any more."
        : null;

    private static string NoBranch(string branch) => $"There is no branch {branch}. {Browser}";

    private string Moved(string tip) => $"{Wanted.Branch} has moved: its newest commit is {TagCommit.Shorten(tip)} now, not {Commit.ShortId}.";

    // One that is not known to have passed is said too: the tag may reach production.
    private static string? BuildWarning(TagCommit commit, CommitBuild build, string branch, string? problem, TimeProvider time) =>
        build.State == CommitBuildState.None ? $"No build of {commit.ShortId} on {branch} was found: the tag is created all the same."
        : build.State == CommitBuildState.NotRead ? $"It is not known whether {commit.ShortId} was built: {(problem is null ? "the runs that were read do not say it." : $"the runs could not be read. {problem}")}"
        : build.IsDoubtful ? $"{build.Text(time)}: the tag is created all the same."
        : null;

    // Everything the person reads of what it starts.
    private static IEnumerable<string> Shown(TagPlan plan) =>
        [plan.Effects.Text, .. plan.Deploys, string.Empty, .. plan.Warnings, string.Empty, .. plan.Names, plan.Effects.NotShown ?? string.Empty];

    // For every deployment of production, not only for one of an older version as on the desktop. With what it deploys not known, the
    // profile's production, or what may be it, is typed also when no target of tags is there.
    private static IReadOnlyList<string> NamesOf(TagEffects effects, ConnectionProfile profile) => effects.StartsNothing ? [] :
    [
        .. effects.Deploys.Select(d => d.Environment).Where(e => DeployGuards.MayBeProduction(e, profile))
            .Concat(effects.Starts.IsAll ? [] : profile.EnvironmentList.Select(e => e.Name).Where(e => DeployGuards.MayBeProduction(e, profile)))
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];
}
