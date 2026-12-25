using System.Globalization;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>Where a work item's field and the live answer for its environment disagree.</summary>
/// <param name="Field">The field's reference name.</param>
/// <param name="Text">What disagrees, in plain words.</param>
public sealed record EnvironmentDisagreement(string Field, string Text)
{
    /// <summary>The line under the table, which names the field too.</summary>
    public string Note => $"{Text} ({Field})";
}

/// <summary>What a work item's change link is, after its pull request was read.</summary>
public enum ChangeStatus
{
    /// <summary>A pull request completed: its merge commit is checked (when its target branch counts).</summary>
    Merged,

    /// <summary>A commit linked to the work item: listed under "also linked", never counted.</summary>
    Committed,

    /// <summary>A pull request still open (or a draft): nothing of it is deployed yet, and it keeps its branch from counting.</summary>
    Open,

    /// <summary>A pull request abandoned: it has no merge commit and is left out.</summary>
    Abandoned,

    /// <summary>A completed pull request whose answer carried no merge commit: it cannot be checked.</summary>
    NoMergeCommit,

    /// <summary>A pull request or commit of another project: not read.</summary>
    OtherProject,

    /// <summary>A pull request or commit of a repository other than the versioned one: what is deployed is not built from it.</summary>
    OtherRepository,

    /// <summary>The pull request could not be read.</summary>
    ReadFailed,

    /// <summary>The pull request was not read (its read was not made): it cannot be checked.</summary>
    NotRead,
}

/// <summary>One change a work item links to: a pull request (read) or a commit.</summary>
/// <param name="Artifact">The link as read from the work item's relation.</param>
/// <param name="Status">What it is.</param>
/// <param name="Commit">A merged pull request's merge commit, or the linked commit; else null.</param>
/// <param name="Title">A pull request's title, when read.</param>
/// <param name="TargetBranch">A pull request's target branch without <c>refs/heads/</c>, when read.</param>
/// <param name="ClosedAt">When a pull request completed (its merge), when read.</param>
/// <param name="Repository">The repository's name, when the read named it.</param>
/// <param name="Error">Why the pull request could not be read (a safe message), or null.</param>
public sealed record WorkItemChange(
    GitArtifact Artifact,
    ChangeStatus Status,
    string? Commit = null,
    string? Title = null,
    string? TargetBranch = null,
    DateTimeOffset? ClosedAt = null,
    string? Repository = null,
    string? Error = null)
{
    public bool IsPullRequest => Artifact.Kind == GitArtifactKind.PullRequest;

    /// <summary>A merged pull request with its merge commit: what may be checked (when its branch counts, <see cref="WorkItemEnvironmentsRule.Counts"/>).</summary>
    public bool IsMerged => IsPullRequest && Status == ChangeStatus.Merged && Commit is not null;

    /// <summary>The change as people write it: <c>!4790</c> or the commit's first 8 characters.</summary>
    public string Label => IsPullRequest
        ? $"!{Artifact.PullRequestId!.Value.ToString(CultureInfo.InvariantCulture)}"
        : Artifact.CommitId![..8];
}

/// <summary>Which kind of branch a pull request went into, under the profile's <c>versioning</c>.</summary>
public enum ChangeBranchKind
{
    /// <summary>The main branch (<c>versioning.mainBranch</c>): counts.</summary>
    Main,

    /// <summary>A release branch (<c>versioning.releaseBranch</c>, compared without case): counts.</summary>
    Release,

    /// <summary>Any other branch (a feature branch): never counts.</summary>
    Other,

    /// <summary>No branch: a commit link, or a pull request whose target was not read.</summary>
    None,
}

/// <summary>The branch a pull request went into.</summary>
/// <param name="Kind">Main, a release branch, another branch or none.</param>
/// <param name="Name">The branch as the pull request named it, without <c>refs/heads/</c> (empty for none).</param>
/// <param name="Line">A release branch's version line, else null.</param>
public sealed record ChangeBranch(ChangeBranchKind Kind, string Name, VersionLine? Line)
{
    public static ChangeBranch None { get; } = new(ChangeBranchKind.None, string.Empty, null);

    /// <summary>Whether pull requests into it count: the main branch or a release branch.</summary>
    public bool Counts => Kind is ChangeBranchKind.Main or ChangeBranchKind.Release;

    /// <summary>The key the roll-up groups by: the main branch, or the release branch's line (so case does not split it).</summary>
    public string Key => Kind switch
    {
        ChangeBranchKind.Release => $"release:{Line}",
        ChangeBranchKind.Main => "main",
        ChangeBranchKind.Other or ChangeBranchKind.None => Name,
    };
}

/// <summary>A deployment and the commit it built (a redeploy: its source run's), null when not known.</summary>
/// <param name="Deployment">The deployment.</param>
/// <param name="Commit">The commit it built, or null when not known.</param>
/// <param name="BuiltFrom">
/// When the run that took that commit was queued, when it is another run (a redeploy's source run) and was read; null: the
/// deployment's own queue time (<see cref="WorkItemEnvironmentsRule.CannotContain"/>).
/// </param>
public sealed record DeploymentAt(Deployment Deployment, string? Commit, DateTimeOffset? BuiltFrom = null);

/// <summary>What one environment runs now, and what is on its way there and ran there before, as the live check reads it.</summary>
/// <param name="Environment">The environment, as the profile names it.</param>
/// <param name="Current">The newest successful deployment on it (of the counted targets), or null when none succeeded yet.</param>
/// <param name="Commit">The commit that deployment built (a redeploy: the run it deployed again), or null when not known.</param>
/// <param name="Incoming">In-flight deployments to it (waiting for approval, deploying, queued), newest queued first.</param>
/// <param name="Earlier">The successful deployments before <paramref name="Current"/>, newest first: where "since when" looks.</param>
/// <param name="CurrentBuiltFrom">For a redeploy: when its source run was queued, when read (<see cref="DeploymentAt.BuiltFrom"/>).</param>
public sealed record EnvironmentRun(
    string Environment,
    Deployment? Current,
    string? Commit,
    IReadOnlyList<DeploymentAt>? Incoming = null,
    IReadOnlyList<DeploymentAt>? Earlier = null,
    DateTimeOffset? CurrentBuiltFrom = null)
{
    /// <summary>What runs there with its commit, or null when it is not known.</summary>
    public DeploymentAt? CurrentAt => Current is { } current ? new DeploymentAt(current, Commit, CurrentBuiltFrom) : null;

    /// <summary>What runs there, for a tooltip: <c>v2.7.1 (run 20261209.2)</c>.</summary>
    public string Label => Current is { } d ? WorkItemEnvironmentsRule.DeploymentText(d) : "not known";

    public IReadOnlyList<DeploymentAt> InFlight => Incoming ?? [];

    public IReadOnlyList<DeploymentAt> Before => Earlier ?? [];
}

/// <summary>Whether one environment has one change.</summary>
public enum EnvironmentCellState
{
    /// <summary>What runs there contains the change.</summary>
    In,

    /// <summary>What runs there does not contain it.</summary>
    NotIn,

    /// <summary>What runs there is not known: no successful deployment among the runs read.</summary>
    NothingDeployed,

    /// <summary>Not there yet, but a deployment on its way there (waiting, deploying, queued) contains it.</summary>
    Coming,

    /// <summary>Not known: the check failed, the cap was reached, or the deployment's commit is not known.</summary>
    Unknown,
}

/// <summary>One change on one environment, with the in-flight deployment that brings it when <see cref="State"/> is coming.</summary>
public sealed record ChangeCell(EnvironmentCellState State, Deployment? Incoming = null)
{
    /// <summary>Whether what is on its way there is looked at for the change: it is not known to be there.</summary>
    public bool IsNotThere => State is EnvironmentCellState.NotIn or EnvironmentCellState.NothingDeployed or EnvironmentCellState.Coming;
}

/// <summary>One ancestry question the check asks: does <paramref name="Holder"/> contain <paramref name="Commit"/>.</summary>
public readonly record struct AncestryPair(string Holder, string Commit);

/// <summary>When a change not tagged yet is expected out, from the Releases slice's rules.</summary>
/// <param name="Version">The tag it is expected in (<c>v2.9.0</c>, <c>v2.7.2</c>).</param>
/// <param name="Freeze">For a change on main, the code freeze of the sprint that releases that version, when known.</param>
/// <param name="IsPatch">Whether it goes out with the next patch of a release branch.</param>
public sealed record ExpectedRelease(string Version, DateOnly? Freeze, bool IsPatch)
{
    /// <summary><c>v2.9.0, expected at the code freeze Mon 28 Dec</c> or <c>expected with the next patch v2.7.2</c>.</summary>
    public string Text => IsPatch
        ? $"expected with the next patch {Version}"
        : Freeze is { } freeze
            ? $"{Version}, expected at the code freeze {freeze.ToString(ReleaseGroups.DayFormat, CultureInfo.InvariantCulture)}"
            : $"expected in {Version}";
}

/// <summary>One target branch's counted pull requests on one environment: the input of the per-branch roll-up.</summary>
/// <param name="Branch">The branch.</param>
/// <param name="Cells">One per merged pull request into it, on that environment.</param>
/// <param name="Open">The labels of the open pull requests into it (<c>!4842</c>): any keeps it from counting.</param>
/// <param name="Unchecked">
/// Why some of its pull requests cannot be checked (<see cref="WorkItemEnvironmentsRule.UncheckedReason"/>): a completed one
/// without a merge commit, or one that could not be read (it may be open, or merged into it). Any keeps it from being on.
/// </param>
public sealed record BranchCells(ChangeBranch Branch, IReadOnlyList<EnvironmentCellState> Cells, IReadOnlyList<string> Open, IReadOnlyList<string>? Unchecked = null);

/// <summary>
/// The live answer to "which environment has this work item" (and the
/// team's own rule for it), worked out for the selected item only. Pure functions; <see cref="LoadWorkItemEnvironments"/>
/// reads.
/// <list type="bullet">
/// <item><b>A change</b> is a pull request in the versioned repository. Abandoned ones are left out; commit links are
/// never changes (stray "fixed in commit" links, and the merge commit a completed pull request may leave): they are listed
/// as "also linked".</item>
/// <item><b>Which pull requests count</b>: merged into the main branch or a release branch (<see cref="BranchOf"/>). One
/// merged into any other branch is "not in main yet" and never counts.</item>
/// <item><b>Per target branch</b>: the item is on an environment when, for at least one target branch with no open pull
/// request, every merged pull request into it is in what runs there (<see cref="Summary"/>). So a hotfix is on Prod once
/// its release branch fix is, while its port to main waits for the next minor version.</item>
/// <item><b>A cell</b> is one "does A contain B" (<see cref="CommitAncestry"/>), skipped (not in) when the change was
/// merged after the deployment's run was queued (<see cref="CannotContain"/>); a cell not there looks at the
/// in-flight deployments (<see cref="EnvironmentCellState.Coming"/>).</item>
/// <item><b>The first version</b> of a change: among version tags of the right kind only, dated from a minute before its
/// merge, the oldest by date that contains it, of at most <see cref="MaxVersionCandidates"/>
/// (<see cref="VersionCandidates"/>); none of the right kind yet: <see cref="Expected"/>.</item>
/// </list>
/// </summary>
public static class WorkItemEnvironmentsRule
{
    /// <summary>The most tags checked to find the version that first carried one change.</summary>
    public const int MaxVersionCandidates = 4;

    /// <summary>The most earlier deployments one environment's "since when" walks back through.</summary>
    public const int MaxEarlierDeployments = 4;

    /// <summary>How long before its merge a tag or a run may be and still hold a change (clocks and the merge's own time).</summary>
    public static readonly TimeSpan MergeSlack = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Whether the section exists for <paramref name="profile"/>: deploy targets to check against, and a versioned
    /// repository, the one repository whose ancestry can be asked (<see cref="CommitAncestry"/>).
    /// </summary>
    public static bool Applies(ConnectionProfile? profile) => profile is { HasDeployments: true, HasVersioning: true };

    /// <summary>
    /// The targets whose deployments count: those whose app is the versioned repository (ignoring case), else every target.
    /// Their runs build that repository, so their commits are in its history.
    /// </summary>
    public static IReadOnlyList<DeployTarget> Counted(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var repository = profile.Versioning?.Repository;
        var own = profile.Targets.Where(t => string.Equals(t.App, repository, StringComparison.OrdinalIgnoreCase)).ToList();
        return own.Count > 0 ? own : profile.Targets;
    }

    /// <summary>
    /// What each environment runs: the profile's environments in promotion order that a counted target names (else the
    /// targets' own order), each with the newest current deployment of its counted targets and that run's commit, their
    /// in-flight deployments (those that only may go there last, so what is sure is asked and shown first) and their earlier successful ones (each run once).
    /// </summary>
    public static IReadOnlyList<EnvironmentRun> Runs(ConnectionProfile profile, IReadOnlyList<TargetDeployments> targets, DeploymentList? list)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(targets);
        var counted = Counted(profile);
        var named = counted.Select(t => t.Environment).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var ordered = profile.EnvironmentList.Select(e => e.Name).Where(n => named.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        var environments = ordered.Count > 0 ? ordered : named;
        var keys = counted.Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. environments.Select(environment =>
        {
            var here = targets
                .Where(t => keys.Contains(t.Key) && string.Equals(t.Target.Environment, environment, StringComparison.OrdinalIgnoreCase))
                .ToList();
            // Runs missed on one target may have put something newer there than the others' runs.
            var current = here.Any(t => t.LastKnown is not null) ? null : here.Select(t => t.Current).OfType<Deployment>().MaxBy(d => d.Time);
            var incoming = here.SelectMany(t => t.Incoming)
                .OrderBy(d => d.MayGoTo is not null)
                .ThenByDescending(d => d.QueuedAt)
                .DistinctBy(d => d.RunId)
                .Select(d => new DeploymentAt(d, CommitOf(d, list), BuiltFromOf(d, list)))
                .ToList();
            var earlier = current is null ? [] : here.SelectMany(t => t.History)
                .Where(d => d.RunId != current.RunId && d.Time < current.Time)
                .DistinctBy(d => d.RunId)
                .OrderByDescending(d => d.Time)
                .Select(d => new DeploymentAt(d, CommitOf(d, list), BuiltFromOf(d, list)))
                .ToList();
            return new EnvironmentRun(
                environment,
                current,
                current is null ? null : CommitOf(current, list),
                incoming,
                earlier,
                current is null ? null : BuiltFromOf(current, list));
        })];
    }

    /// <summary>The commit a deployment built: its run's, or for a redeploy the run it deployed again; null when not known.</summary>
    public static string? CommitOf(Deployment deployment, DeploymentList? list)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        var id = deployment.RedeployOf ?? deployment.RunId;
        var commit = list?.Runs.FirstOrDefault(r => r.Id == id)?.Commit ?? list?.Sources?.FirstOrDefault(s => s.Id == id)?.Commit;
        return GitClient.IsObjectId(commit) ? commit!.ToLowerInvariant() : null;
    }

    /// <summary>For a redeploy: when its source run was queued, when that run is among the runs read; else null.</summary>
    public static DateTimeOffset? BuiltFromOf(Deployment deployment, DeploymentList? list)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return deployment.RedeployOf is { } source ? list?.Runs.FirstOrDefault(r => r.Id == source)?.QueuedAt : null;
    }

    /// <summary>A deployment as the section names it: <c>v2.7.1 (run 20261209.1)</c>.</summary>
    public static string DeploymentText(Deployment deployment)
    {
        ArgumentNullException.ThrowIfNull(deployment);
        return $"{deployment.Label} (run {deployment.RunName})";
    }

    /// <summary>
    /// The branch <paramref name="targetBranch"/> is under <paramref name="versioning"/>: the main branch (ignoring case),
    /// a release branch (its pattern, compared without case), another branch, or none.
    /// </summary>
    public static ChangeBranch BranchOf(string? targetBranch, VersioningSettings? versioning)
    {
        if (string.IsNullOrEmpty(targetBranch))
        {
            return ChangeBranch.None;
        }

        var main = versioning?.MainBranchName ?? VersioningSettings.DefaultMainBranch;
        if (string.Equals(targetBranch, main, StringComparison.OrdinalIgnoreCase))
        {
            return new ChangeBranch(ChangeBranchKind.Main, targetBranch, null);
        }

        // Placeholders and digits are the same in lower case, so lowering both compares the literal text without case.
        if (versioning?.ReleaseBranch is { Length: > 0 } pattern
            && VersionNames.TryParseReleaseBranch(pattern.ToLowerInvariant(), targetBranch.ToLowerInvariant()) is { } line)
        {
            return new ChangeBranch(ChangeBranchKind.Release, targetBranch, line);
        }

        return new ChangeBranch(ChangeBranchKind.Other, targetBranch, null);
    }

    /// <summary>The branch a change went into (none for a commit link).</summary>
    public static ChangeBranch BranchOf(WorkItemChange change, VersioningSettings? versioning)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.IsPullRequest ? BranchOf(change.TargetBranch, versioning) : ChangeBranch.None;
    }

    /// <summary>Whether a change counts: a merged pull request (with its merge commit) into the main branch or a release branch.</summary>
    public static bool Counts(WorkItemChange change, VersioningSettings? versioning) =>
        change is { IsMerged: true } && BranchOf(change, versioning).Counts;

    /// <summary>
    /// Whether a pull request is part of "every merged pull request" of a branch but cannot be checked: completed into a
    /// branch that counts without a merge commit, or not read at all (it may be merged into, or open into, any branch).
    /// </summary>
    public static bool IsUnchecked(WorkItemChange change, VersioningSettings? versioning) =>
        change is { IsPullRequest: true, Status: ChangeStatus.ReadFailed or ChangeStatus.NotRead }
        || (change is { IsPullRequest: true, Status: ChangeStatus.NoMergeCommit } && BranchOf(change, versioning).Counts);

    /// <summary>Why a pull request cannot be checked, as the section says it: <c>!4802 could not be read</c>.</summary>
    public static string UncheckedReason(WorkItemChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.Status switch
        {
            ChangeStatus.ReadFailed => $"{change.Label} could not be read",
            ChangeStatus.NotRead => $"{change.Label} was not read",
            // Only a pull request that IsUnchecked is asked about, so of these it is the one without a merge commit.
            ChangeStatus.NoMergeCommit or ChangeStatus.Merged or ChangeStatus.Committed or ChangeStatus.Open or ChangeStatus.Abandoned
                or ChangeStatus.OtherProject or ChangeStatus.OtherRepository => $"{change.Label} is completed, but Azure DevOps sent no merge commit to check",
        };
    }

    /// <summary>
    /// Whether a change is listed under "also linked" rather than in the table: a commit link (never a change) or an
    /// abandoned pull request (left out).
    /// </summary>
    public static bool IsAlsoLinked(WorkItemChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return !change.IsPullRequest || change.Status == ChangeStatus.Abandoned;
    }

    /// <summary>
    /// Whether a listed change has a row in the section's table: a pull request of the versioned repository (merged, open,
    /// completed without a merge commit, or not read); one of another repository or project is not (its row, with its
    /// state, is in the Pull requests section), nor is anything <see cref="IsAlsoLinked"/>.
    /// </summary>
    public static bool IsInTable(WorkItemChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return !IsAlsoLinked(change) && change.Status is not (ChangeStatus.OtherRepository or ChangeStatus.OtherProject);
    }

    /// <summary>
    /// The line under the overall line that says which pull requests the table looks at, when it is not every one the item
    /// links: "Looks at 3 of 5 pull requests: the merged and open ones in orders-api. All 5 are under Pull requests.";
    /// empty when it looks at all of them.
    /// </summary>
    /// <param name="listed">The section's changes.</param>
    /// <param name="links">The item's git links.</param>
    /// <param name="repository">The profile's versioned repository.</param>
    /// <param name="repositoryKnown">
    /// Whether the versioned repository was found (its id, from the version tags' read): while not, the table looks at
    /// every repository's pull requests, and the line says so.
    /// </param>
    public static string LooksAt(IReadOnlyList<WorkItemChange> listed, WorkItemGitLinks? links, string? repository, bool repositoryKnown = true)
    {
        ArgumentNullException.ThrowIfNull(listed);
        var all = links?.Artifacts.Count(a => a.Kind == GitArtifactKind.PullRequest) ?? 0;
        var looked = listed.Count(c => c.IsPullRequest && IsInTable(c));
        if (all == 0 || looked == all)
        {
            return string.Empty;
        }

        var where = !repositoryKnown ? " in every repository, since the versioned repository is not known yet"
            : repository is { Length: > 0 } name ? $" in {name}" : string.Empty;
        var count = all.ToString(CultureInfo.InvariantCulture);
        return $"Looks at {looked.ToString(CultureInfo.InvariantCulture)} of {count} pull requests: the merged and open ones{where}. All {count} are under Pull requests.";
    }

    /// <summary>The listed pull request whose merge commit <paramref name="commit"/> is, or null.</summary>
    public static WorkItemChange? MergeCommitOf(WorkItemChange commit, IReadOnlyList<WorkItemChange> changes)
    {
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(changes);
        return commit.IsPullRequest || commit.Artifact.CommitId is not { } id
            ? null
            : changes.FirstOrDefault(c => c.IsMerged && string.Equals(c.Commit, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether <paramref name="change"/> is a port: a pull request into the main branch (merged or open) on an item that
    /// also has a pull request into a release branch, the fix it ports. It is labelled so, not shown as an undeployed half.
    /// </summary>
    public static bool IsPort(WorkItemChange change, IReadOnlyList<WorkItemChange> changes, VersioningSettings? versioning)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(changes);
        return change is { IsPullRequest: true, Status: ChangeStatus.Merged or ChangeStatus.Open }
            && BranchOf(change, versioning).Kind == ChangeBranchKind.Main
            && changes.Any(c => c is { IsPullRequest: true, Status: ChangeStatus.Merged or ChangeStatus.Open }
                && BranchOf(c, versioning).Kind == ChangeBranchKind.Release);
    }

    /// <summary>
    /// Whether <paramref name="deployment"/> cannot hold <paramref name="change"/>: the change was merged more than
    /// <see cref="MergeSlack"/> after the run that took the commit was queued (a redeploy's source run when it was read,
    /// <see cref="DeploymentAt.BuiltFrom"/>, else the deployment's own), so its merge commit did not exist when the run
    /// took its commit. No request is made for such a pair.
    /// </summary>
    public static bool CannotContain(WorkItemChange change, DeploymentAt deployment)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(deployment);
        return change.ClosedAt is { } merged && merged - MergeSlack > (deployment.BuiltFrom ?? deployment.Deployment.QueuedAt);
    }

    /// <summary>
    /// The version tags of the kind that may first carry <paramref name="change"/>: minor releases (<c>x.y.0</c>) for a
    /// change merged into main, that line's tags for a change merged into its release branch.
    /// </summary>
    public static IEnumerable<VersionTag> TagsOfKind(WorkItemChange change, IReadOnlyList<VersionTag> tags, VersioningSettings? versioning)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(tags);
        var branch = BranchOf(change, versioning);
        return branch.Kind switch
        {
            ChangeBranchKind.Main => tags.Where(t => t.Version.IsLineStart),
            ChangeBranchKind.Release => tags.Where(t => t.Version.Line == branch.Line),
            ChangeBranchKind.Other or ChangeBranchKind.None => [],
        };
    }

    /// <summary>
    /// The version tags that may have first carried <paramref name="change"/>: of the right kind (<see cref="TagsOfKind"/>),
    /// dated from <see cref="MergeSlack"/> before its merge on, oldest by date first, at most
    /// <see cref="MaxVersionCandidates"/>. None for a change that does not count or has no merge date.
    /// </summary>
    public static IReadOnlyList<VersionTag> VersionCandidates(WorkItemChange change, IReadOnlyList<VersionTag> tags, VersioningSettings? versioning)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(tags);
        if (!Counts(change, versioning) || change.ClosedAt is not { } merged)
        {
            return [];
        }

        var from = merged - MergeSlack;
        return [.. TagsOfKind(change, tags, versioning)
            .Where(t => t.Date is { } date && date >= from && GitClient.IsObjectId(t.CommitId))
            .OrderBy(t => t.Date)
            .ThenBy(t => t.Version)
            .Take(MaxVersionCandidates)];
    }

    /// <summary>
    /// When a counted change that no tag of its kind carries yet is expected out; null when it may already be tagged (a
    /// tag of its kind is dated after its merge, or one of them has no date that could say), or nothing can say (no tag
    /// read at all).
    /// Tags in <paramref name="notHolding"/> were asked and do not hold it: they say nothing (a change on main merged after
    /// the release branch was cut, whose line's <c>x.y.0</c> is tagged later, goes out with the next one).
    /// A change on main: the first sprint whose freeze is after its merge day and whose version is still expected
    /// (<see cref="SprintVersions.NextFreezeAfter"/>), else one minor above the highest (<see cref="VersionRules.NextMinor"/>).
    /// The merge day is its calendar day in the user's time zone (<paramref name="zone"/>; as "today" is for the sprints),
    /// and the freeze day itself is frozen: the freeze is the day the next sprint starts and the sprint is in test
    /// (<see cref="Sprints.SprintPhaseRules"/>), so a merge on it goes out with the sprint after.
    /// A change on a release branch: that line's next patch (<see cref="VersionRules.NextPatch"/>, its <c>x.y.0</c> while
    /// the line has no tag).
    /// </summary>
    public static ExpectedRelease? Expected(
        WorkItemChange change,
        IReadOnlyList<VersionTag> tags,
        IReadOnlyList<SprintVersion> sprintVersions,
        VersioningSettings? versioning,
        IReadOnlySet<string>? notHolding = null,
        TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(sprintVersions);
        // No tag read at all (the list failed or is empty): nothing can say it is not tagged.
        if (versioning is null || tags.Count == 0 || !Counts(change, versioning) || change.ClosedAt is not { } merged)
        {
            return null;
        }

        var allOfKind = TagsOfKind(change, tags, versioning).ToList();
        var ofKind = allOfKind.Where(t => notHolding?.Contains(t.Name) != true).ToList();
        var from = merged - MergeSlack;
        var dated = allOfKind.Where(t => t.Date is not null).ToList();
        if (ofKind.Any(t => t.Date >= from)
            || ofKind.Any(t => t.Date is null && !dated.Any(d => d.Version > t.Version)))
        {
            return null;
        }

        var branch = BranchOf(change, versioning);
        if (branch.Kind == ChangeBranchKind.Release)
        {
            // The line's first release when it has no tag yet ("expected in v2.9.0"), else its next patch.
            var patch = VersionRules.NextPatch(tags, branch.Line!.Value);
            return new ExpectedRelease(VersionNames.TagName(versioning.Tag, patch), null, IsPatch: patch.Patch > 0);
        }

        var day = MergeDay(merged, zone);
        if (SprintVersions.NextFreezeAfter(sprintVersions, day) is { Line: { } line } sprint)
        {
            return new ExpectedRelease(VersionNames.TagName(versioning.Tag, line.Start), sprint.Dates.KnownFreeze, IsPatch: false);
        }

        return VersionRules.NextMinor(tags) is { } next
            ? new ExpectedRelease(VersionNames.TagName(versioning.Tag, next.Start), null, IsPatch: false)
            : null;
    }

    /// <summary>The calendar day of a merge in the user's time zone (null: the machine's), as "today" is read for the sprints.</summary>
    public static DateOnly MergeDay(DateTimeOffset merged, TimeZoneInfo? zone = null) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(merged, zone ?? TimeZoneInfo.Local).DateTime);

    /// <summary>The cell of one change on one environment, from the ancestry answer (null: not asked or failed).</summary>
    public static EnvironmentCellState Cell(EnvironmentRun run, bool? contains)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Current is null)
        {
            return EnvironmentCellState.NothingDeployed;
        }

        return contains switch
        {
            true => EnvironmentCellState.In,
            false => EnvironmentCellState.NotIn,
            null => EnvironmentCellState.Unknown,
        };
    }

    /// <summary>
    /// The item on one environment, per target branch: <b>on</b> when, for at least one branch with no
    /// open pull request, every merged pull request into it is there; else <b>pending</b> when a branch has every merged
    /// pull request there but an open one keeps it from counting; else <b>not known</b> when a branch's answer has unknown
    /// cells and none not there (it may be on); else <b>partly</b> when some merged pull requests are there, counted within
    /// the closest branch (<see cref="Closest"/>); else <b>off</b>. Null without a merged pull request into a branch that
    /// counts. Coming counts as not there yet. A branch with a pull request that cannot be checked
    /// (<see cref="BranchCells.Unchecked"/>) is never on or pending: not known, with the reason.
    /// </summary>
    public static EnvironmentSummary? Summary(IReadOnlyList<BranchCells> branches)
    {
        ArgumentNullException.ThrowIfNull(branches);
        var states = branches
            .Where(b => b.Cells.Count > 0 || b.Unchecked is { Count: > 0 })
            .Select(b => (Branch: b, State: StateOf(b), In: b.Cells.Count(c => c == EnvironmentCellState.In)))
            .ToList();
        if (states.Count == 0)
        {
            return null;
        }

        EnvironmentSummary Of((BranchCells Branch, EnvironmentPresence State, int In) s) =>
            new(s.State, s.In, s.Branch.Cells.Count, s.Branch.Branch.Name, s.Branch.Open, Unchecked: s.State == EnvironmentPresence.Unknown ? s.Branch.Unchecked : null);

        foreach (var wanted in new[] { EnvironmentPresence.On, EnvironmentPresence.Pending, EnvironmentPresence.Unknown })
        {
            if (states.FirstOrDefault(s => s.State == wanted) is { Branch: not null } found)
            {
                return Of(found);
            }
        }

        var partly = states.Where(s => s.State == EnvironmentPresence.Partly).Select(s => s.Branch).ToList();
        if (partly.Count > 0)
        {
            return Of(states.First(s => ReferenceEquals(s.Branch, Closest(partly))));
        }

        return Of(states[0]);
    }

    /// <summary>
    /// The branch closest to being there, among branches partly there: the highest share of its merged pull requests there,
    /// then the most there, then one without an open pull request, then the first in the section's order (release
    /// branches before main).
    /// </summary>
    public static BranchCells Closest(IReadOnlyList<BranchCells> branches)
    {
        ArgumentNullException.ThrowIfNull(branches);
        return branches
            .Select((b, index) => (Branch: b, Index: index, In: b.Cells.Count(c => c == EnvironmentCellState.In)))
            .OrderByDescending(b => (double)b.In / Math.Max(1, b.Branch.Cells.Count))
            .ThenByDescending(b => b.In)
            .ThenBy(b => b.Branch.Open.Count > 0)
            .ThenBy(b => b.Index)
            .First().Branch;
    }

    private static EnvironmentPresence StateOf(BranchCells branch)
    {
        var inCount = branch.Cells.Count(c => c == EnvironmentCellState.In);
        var notThere = branch.Cells.Count(c => c is EnvironmentCellState.NotIn or EnvironmentCellState.Coming);
        var cannotCheck = branch.Unchecked is { Count: > 0 };
        return inCount == branch.Cells.Count ? (cannotCheck ? EnvironmentPresence.Unknown : branch.Open.Count > 0 ? EnvironmentPresence.Pending : EnvironmentPresence.On)
            : notThere == 0 ? EnvironmentPresence.Unknown
            : inCount > 0 ? EnvironmentPresence.Partly
            : EnvironmentPresence.Off;
    }

    /// <summary>
    /// The item's overall line: <c>On Test and Prod (since v2.7.1, run 20261209.1). Not on Demo.</c>, with pending (an open
    /// pull request), partly (<c>1 of 2 pull requests into main</c>), not known and what is on its way named; without a
    /// counted change: <c>No pull request of it is merged into main or a release branch yet, so it is on no environment.</c>
    /// </summary>
    public static string Overall(IReadOnlyList<EnvironmentAnswer> environments, string mainBranch, IReadOnlyList<string>? notTagged = null)
    {
        ArgumentNullException.ThrowIfNull(environments);
        var line = OverallOf(environments, mainBranch);
        return notTagged is { Count: > 0 } ? $"{line} {string.Join(" ", notTagged)}" : line;
    }

    /// <summary>
    /// What the overall line says of a counted change no tag carries yet: <c>!4776 is not tagged yet: v2.9.0, expected at
    /// the code freeze Mon 28 Dec.</c>, a port <c>!4772 ports it to main and is not tagged yet: …</c>; null when it is
    /// tagged or nothing can say.
    /// </summary>
    public static string? NotTaggedText(WorkItemChange change, ChangeBranch branch, bool isPort, ExpectedRelease? expected)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(branch);
        return expected is null ? null
            : isPort ? $"{change.Label} ports it to {branch.Name} and is not tagged yet: {expected.Text}."
            : $"{change.Label} is not tagged yet: {expected.Text}.";
    }

    private static string OverallOf(IReadOnlyList<EnvironmentAnswer> environments, string mainBranch)
    {
        if (environments.All(e => e.Summary is null))
        {
            return $"No pull request of it is merged into {mainBranch} or a release branch yet, so it is on no environment.";
        }

        var parts = new List<string>();
        void Add(string prefix, IEnumerable<string> names)
        {
            var list = names.ToList();
            if (list.Count > 0)
            {
                parts.Add($"{prefix} {WordText.Join(list)}.");
            }
        }

        var on = environments.Where(e => e.Summary?.State == EnvironmentPresence.On).ToList();
        if (on.Count > 0)
        {
            var sinces = on.Select(e => SinceText(e.Summary!)).Distinct().ToList();
            parts.Add(sinces is [var one]
                ? $"On {WordText.Join([.. on.Select(e => e.Environment)])}{(one.Length > 0 ? $" ({one})" : string.Empty)}."
                : $"On {WordText.Join([.. on.Select(e => SinceText(e.Summary!) is { Length: > 0 } since ? $"{e.Environment} ({since})" : e.Environment)])}.");
        }

        // Pending: one sentence per branch and its open pull requests, naming only the environments it is pending on.
        foreach (var pending in environments
            .Where(e => e.Summary?.State == EnvironmentPresence.Pending)
            .GroupBy(e => $"{e.Summary!.Branch}\n{string.Join(",", e.Summary.Open ?? [])}"))
        {
            var summary = pending.First().Summary!;
            var open = summary.Open ?? [];
            parts.Add($"What is merged into {summary.Branch} is on {WordText.Join([.. pending.Select(e => e.Environment)])}, but {WordText.Join([.. open])} into it {(open.Count == 1 ? "is" : "are")} still open, so it is not all there yet.");
        }

        Add("Partly on", environments.Where(e => e.Summary?.State == EnvironmentPresence.Partly)
            .Select(e => $"{e.Environment} ({Count(e.Summary!.In)} of {Count(e.Summary.Of)} pull requests into {e.Summary.Branch})"));
        Add("Not on", environments.Where(e => e.Summary?.State == EnvironmentPresence.Off).Select(e => e.Environment));
        // Not known: per reason, so a pull request that cannot be checked is named with the environments it leaves open.
        foreach (var unknown in environments
            .Where(e => e.Summary?.State == EnvironmentPresence.Unknown)
            .GroupBy(e => string.Join(", ", e.Summary!.Unchecked ?? [])))
        {
            var names = WordText.Join([.. unknown.Select(e => e.Environment)]);
            parts.Add(unknown.Key.Length > 0 ? $"Not known for {names}: {unknown.Key}." : $"Not known for {names}.");
        }

        foreach (var coming in environments.Where(e => e.Coming is not null && e.Summary?.State != EnvironmentPresence.On))
        {
            parts.Add(coming.Coming!.MayGoTo is null
                ? $"On its way to {coming.Environment}: {coming.Coming.Label}, {DeploymentPresenter.InFlightText(coming.Coming)}, contains {WordText.Join([.. coming.ComingChanges])}."
                : $"{coming.Coming.Label} {DeploymentPresenter.InFlightText(coming.Coming)} and contains {WordText.Join([.. coming.ComingChanges])}.");
        }

        return string.Join(" ", parts);
    }

    /// <summary><c>since v2.7.1 (run 20261209.1)</c>, with <c>or earlier</c>; empty when not known.</summary>
    public static string SinceText(EnvironmentSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return summary.Since is { } since
            ? $"since {since.Label}, run {since.RunName}{(summary.SinceOrEarlier ? " or earlier" : string.Empty)}"
            : string.Empty;
    }

    /// <summary>
    /// Where the live answer and the work item's field disagree: the field says it is there and the live
    /// check says it is not (or only partly), or the field is empty and the live check says it is. An unknown answer, a
    /// pending one (what is merged is there, a follow-up is still open: the field was written when it first arrived), or
    /// an environment without a field, never disagrees.
    /// </summary>
    public static IReadOnlyList<EnvironmentDisagreement> Disagreements(
        WorkItemSnapshot item,
        IReadOnlyList<EnvironmentField> fields,
        IReadOnlyList<EnvironmentAnswer> environments)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(environments);
        var notes = new List<EnvironmentDisagreement>();
        foreach (var answer in environments)
        {
            var (environment, summary) = (answer.Environment, answer.Summary);
            var field = fields.FirstOrDefault(f => string.Equals(f.Environment, environment, StringComparison.OrdinalIgnoreCase));
            if (field is null || summary is null || summary.State is EnvironmentPresence.Unknown or EnvironmentPresence.Pending)
            {
                continue;
            }

            var written = WorkItemEnvironmentFields.ValueOf(item, environment);
            if (written is not null && summary.State != EnvironmentPresence.On)
            {
                notes.Add(new(field.Field, $"The work item says it is on {environment} since {written.Value}, but the live check finds {(summary.State == EnvironmentPresence.Partly ? "only part of it" : "it is not")} there."));
            }
            else if (written is null && summary.State == EnvironmentPresence.On)
            {
                notes.Add(new(field.Field, $"The work item does not say it is on {environment}, but the live check finds it there."));
            }
        }

        return notes;
    }

    /// <summary>
    /// The quiet "also linked" line: commit links (never counted; a listed pull request's merge commit says so); empty
    /// without any. Abandoned pull requests are left out of the table and of this line: the Pull requests section shows
    /// them, greyed, with their state.
    /// </summary>
    public static string AlsoLinked(IReadOnlyList<WorkItemChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var parts = changes.Where(c => !c.IsPullRequest).Select(change =>
        {
            var text = $"commit {change.Label}";
            return MergeCommitOf(change, changes) is { } pullRequest ? $"{text} ({pullRequest.Label}'s merge commit)"
                : change.Status == ChangeStatus.OtherRepository ? $"{text} (another repository)"
                : change.Status == ChangeStatus.OtherProject ? $"{text} (another project)"
                : text;
        }).ToList();
        return parts.Count == 0 ? string.Empty : $"Also linked, not counted: {string.Join(", ", parts)}.";
    }

    /// <summary>
    /// A change's page in the browser: <c>{organisation}/{project}/_git/{repository}/pullrequest/{id}</c> or
    /// <c>…/commit/{sha}</c> (the web's own address forms). The repository is named as the pull request's read named it,
    /// else by its id, and a project other than the connection's by its id (assumed to work in the web's addresses).
    /// </summary>
    public static Uri WebUrl(Shared.Connection.ActiveConnection connection, WorkItemChange change)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(change);
        var artifact = change.Artifact;
        var project = artifact.ProjectId == connection.ProjectId ? AdoPath.Segment(connection.Project) : artifact.ProjectId.ToString("D");
        var repository = change.Repository is { Length: > 0 } name ? AdoPath.Segment(name) : artifact.RepositoryId.ToString("D");
        var tail = change.IsPullRequest
            ? $"pullrequest/{artifact.PullRequestId!.Value.ToString(CultureInfo.InvariantCulture)}"
            : $"commit/{artifact.CommitId}";
        return new Uri($"{connection.Organization.BaseUri.AbsoluteUri}{project}/_git/{repository}/{tail}");
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The item on one environment.</summary>
public enum EnvironmentPresence
{
    /// <summary>A target branch has every merged pull request there and none open.</summary>
    On,

    /// <summary>A target branch has every merged pull request there, but an open one into it keeps it from counting.</summary>
    Pending,

    /// <summary>No branch is all there, but some merged pull requests are.</summary>
    Partly,

    /// <summary>None of its merged pull requests is there.</summary>
    Off,

    /// <summary>Not known: a check could not be made, and nothing says it is not there.</summary>
    Unknown,
}

/// <summary>The item on one environment, counted within the branch that decides it.</summary>
/// <param name="State">On, pending, partly, off or not known.</param>
/// <param name="In">How many merged pull requests into <paramref name="Branch"/> are there.</param>
/// <param name="Of">How many merged pull requests went into <paramref name="Branch"/>.</param>
/// <param name="Branch">The target branch that decides it (the one that is on, or the closest), as the pull requests name it.</param>
/// <param name="Open">The open pull requests into that branch (<c>!4842</c>).</param>
/// <param name="Since">When on: the deployment that first brought it, among the runs read, else null.</param>
/// <param name="SinceOrEarlier">Whether an earlier deployment may have brought it (the oldest read, or the walk stopped).</param>
/// <param name="Unchecked">When not known because of them: why some pull requests cannot be checked (<c>!4802 could not be read</c>).</param>
public sealed record EnvironmentSummary(
    EnvironmentPresence State,
    int In,
    int Of,
    string? Branch = null,
    IReadOnlyList<string>? Open = null,
    Deployment? Since = null,
    bool SinceOrEarlier = false,
    IReadOnlyList<string>? Unchecked = null);

/// <summary>One environment's answer, as the overall line and the disagreements read it.</summary>
/// <param name="Environment">The environment's name.</param>
/// <param name="Summary">The item there (null without a counted change).</param>
/// <param name="Coming">An in-flight deployment there that holds some of its counted changes, or null.</param>
/// <param name="ComingChangesList">The labels of the changes it holds (<c>!4861</c>).</param>
public sealed record EnvironmentAnswer(string Environment, EnvironmentSummary? Summary, Deployment? Coming = null, IReadOnlyList<string>? ComingChangesList = null)
{
    public IReadOnlyList<string> ComingChanges => ComingChangesList ?? [];
}
