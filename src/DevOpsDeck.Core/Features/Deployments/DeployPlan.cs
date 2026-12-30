using System.Globalization;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>What is chosen to deploy in a mode.</summary>
public closed record DeployChoice
{
    /// <summary>Nothing: the mode's own ref is deployed, or the version or branch it offers is still missing.</summary>
    public sealed record None : DeployChoice;

    /// <summary>A version tag.</summary>
    public sealed record OfVersion(DeployVersion Version) : DeployChoice;

    /// <summary>A branch at its latest commit as last read.</summary>
    /// <param name="Branch">The branch.</param>
    /// <param name="Age">How long ago that commit was made (<c>45m ago</c>); null when that is not known.</param>
    /// <param name="MovedFrom">The commit it had when it was first read, when it has moved since; else null.</param>
    public sealed record OfBranch(DeployBranch Branch, string? Age, string? MovedFrom) : DeployChoice;

    /// <summary>
    /// The one branch a mode always deploys (<see cref="DeployMode.OwnBranch"/>), at its latest commit as last read. The phone makes it, so
    /// that what is sent names the commit that was shown; the desktop deploys such a mode with <see cref="None"/>, at whatever commit it has then.
    /// </summary>
    public sealed record OfModesBranch(DeployBranch Branch) : DeployChoice;
}

/// <summary>Deploy through the profile's deploy pipeline: a mode, what is chosen in it, and the parts.</summary>
/// <param name="connection">The connection.</param>
/// <param name="target">The target it was started on.</param>
/// <param name="targets">Every target, with what runs there now.</param>
/// <param name="versions">Every version offered (<see cref="DeploymentActionRules.Versions"/>), to say that the one chosen is not its line's newest.</param>
/// <param name="mode">The mode, one of <see cref="DeploymentActionRules.Modes"/>; null while none is chosen.</param>
/// <param name="choice">The version or branch.</param>
/// <param name="parts">The mode's parts (<see cref="DeploymentActionRules.PartsOf"/>), on or off.</param>
public sealed class DeployPlan(
    ActiveConnection connection,
    TargetDeployments target,
    IReadOnlyList<TargetDeployments> targets,
    IReadOnlyList<DeployVersion> versions,
    DeployMode? mode,
    DeployChoice choice,
    IReadOnlyList<(DeployPart Part, bool IsOn)> parts) : QueuedRunPlan(connection, target)
{
    private readonly DeployVersion? _version = (choice as DeployChoice.OfVersion)?.Version;

    /// <summary>The mode's name; null while none is chosen.</summary>
    public string? ModeName => mode?.Name;

    /// <summary>The version chosen; null for none, or a branch.</summary>
    public DeployVersion? Version => _version;

    private readonly DeployBranch? _branch = choice switch
    {
        DeployChoice.OfBranch { Branch: var picked } => picked,
        DeployChoice.OfModesBranch { Branch: var own } => own,
        DeployChoice.OfVersion or DeployChoice.None => null,
    };

    /// <summary>The branch, with the commit that is deployed; null for a version, for none, and for a mode's own ref without its commit.</summary>
    public DeployBranch? Branch => _branch;

    /// <inheritdoc />
    public override int Pipeline { get; } =
        (connection.Profile.Deployments?.Deploy ?? throw new InvalidOperationException("The profile has no deployments.deploy section.")).Pipeline;

    /// <inheritdoc />
    public override string PipelineText => PipelineName(Pipeline, targets);

    /// <summary>The environments the mode deploys, with what each runs now.</summary>
    public override IReadOnlyList<DeployEnvironment> Environments { get; } =
        mode is null ? [] : DeploymentActionRules.EnvironmentsOf(mode, target.Target.App, targets, connection.Profile);

    private (string? RefName, IReadOnlyList<KeyValuePair<string, string>> Parameters, string? Problem) Run =>
        mode is null ? (null, [], "Pick the mode.")
        : choice is DeployChoice.OfModesBranch { Branch.Name: var own } && !string.Equals(own, mode.OwnBranch, StringComparison.Ordinal)
            ? (null, [], $"The mode {mode.Name} always deploys {mode.Ref}, so {own} cannot be deployed with it.")
        : DeploymentActionRules.DeployRun(mode, _version, parts, (choice as DeployChoice.OfBranch)?.Branch.Name) is var run && run.Problem is null && !DeploymentActionRules.AreTheParts(Connection.Profile.Deployments!.Deploy!.PartsOf(mode), parts)
            ? (null, run.Parameters, $"The parts are not those of the mode {mode.Name}, so what the run would deploy is not known.")
            : run;

    /// <summary>
    /// The body sent: <see cref="PipelinesClient.RunBody"/> of the chosen ref and parameters, with the commit shown for a chosen
    /// branch; null while a choice is missing or is not one the mode offers.
    /// </summary>
    public override RunPipelineParameters? Body => Run is { RefName: { } refName } run
        ? PipelinesClient.RunBody(refName, run.Parameters, version: _branch?.Commit)
        : null;

    /// <inheritdoc />
    public override string Subject => $"{Target.Target.App} · {What} · {string.Join(", ", Environments.Select(e => e.Environment))}";

    private string What => _version?.Name ?? _branch?.Label
        ?? (mode is { OffersBranches: false, OffersVersions: false } ? mode.Ref : "?");

    /// <inheritdoc />
    public override string? Problem => Run.Problem
        ?? (Environments.Count == 0 ? "The chosen mode deploys no environment the profile lists." : null)
        ?? (mode is not null && DeploymentActionRules.DeploysNoPart(mode, parts)
            ? "Choose at least one part to deploy: with none, the run would deploy nothing but still tag itself and may write work item fields."
            : null)
        ?? DeploymentActionRules.DeployCheck(Target, Connection.Profile).Reason;

    // What is chosen against what an environment runs now, by the rule every way to production has; null for a mode's own ref,
    // which the profile chose.
    private RunDeployAge? AgeOn(DeployEnvironment environment) => AgeOver(environment.Target);

    private RunDeployAge? AgeOver(TargetDeployments? target) =>
        _version is { } version ? DeployGuards.AgeOf(new RunSource(version.Name, version.Version, null), target)
        : _branch is { } branch ? DeployGuards.AgeOf(new RunSource(branch.Label, null, null, GitRefs.HeadsPrefix + branch.Name, branch.Commit), target)
        : null;

    /// <summary>Whether each of <paramref name="others"/> and of the mode's environments runs this very commit of this branch already. Of anything else a branch is not known to be older or newer.</summary>
    public bool RunsThereAlready(IReadOnlyList<TargetDeployments> others) =>
        _branch is not null && Environments.Count > 0 && Environments.All(e => AgeOn(e) == RunDeployAge.NotOlder) && others.All(o => AgeOver(o) == RunDeployAge.NotOlder);

    /// <summary>Those the chosen version is older than what they run now.</summary>
    private IReadOnlyList<DeployEnvironment> OlderOn(IReadOnlyList<DeployEnvironment> places) => [.. places.Where(e => AgeOn(e) == RunDeployAge.Older)];

    /// <summary>
    /// The production environments a chosen branch goes to: whatever runs there, also the same commit, the environment's name
    /// is typed.
    /// </summary>
    private IReadOnlyList<DeployEnvironment> BranchToProduction(IReadOnlyList<DeployEnvironment> places) =>
        _branch is null ? [] : [.. places.Where(e => e.IsProduction)];

    /// <summary>
    /// The production environments a chosen version cannot be compared on, and those where what runs is not known whatever is
    /// chosen, also a mode's own ref (<see cref="DeployGuards.AgeOf(RunSource, TargetDeployments, int?)"/>):
    /// whether that takes them back cannot be told, so the environment's name is typed there too.
    /// </summary>
    private IReadOnlyList<DeployEnvironment> NotComparedOn(IReadOnlyList<DeployEnvironment> places) =>
        _branch is not null ? []
        : _version is null ? [.. places.Where(e => e.IsProduction && e.Target?.Current is null)]
        : [.. places.Where(e => e.IsProduction && AgeOn(e) == RunDeployAge.Unknown)];

    /// <inheritdoc />
    public override bool IsDestructive => OlderOn(Environments).Count > 0 || BranchToProduction(Environments).Count > 0 || NotComparedOn(Environments).Count > 0;

    /// <summary>Every production environment it may take back, in the mode's order.</summary>
    public override TypedNames? Names => TypedNames.For(Environments
        .Where(e => e.IsProduction && (_branch is not null || e.Target?.Current is null || AgeOn(e) is RunDeployAge.Older or RunDeployAge.Unknown))
        .Select(e => e.Environment));

    /// <inheritdoc />
    public override string? Warning
    {
        get
        {
            List<string> lines = [.. LinesOn(Environments)];
            if (_version?.Version is { } chosen
                && versions.FirstOrDefault(v => v.Version is { } other && other.Line == chosen.Line && other > chosen) is { } newer)
            {
                lines.Add($"{What} is not the newest patch of {chosen.Line}: {newer.Name} is.");
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }

    /// <inheritdoc />
    protected override IEnumerable<string> LinesOn(IReadOnlyList<DeployEnvironment> places)
    {
        foreach (var env in OlderOn(places))
        {
            yield return $"{What} is older than what {env.Environment} runs now ({env.Target!.Current!.Label}): this takes {env.Environment} back.";
        }

        foreach (var env in BranchToProduction(places))
        {
            yield return AgeOn(env) == RunDeployAge.NotOlder
                ? $"{env.Environment} is production. It runs this same commit of {_branch!.Name} already: {DeploymentPresenter.NowText(env.Target)}."
                : NotCompared(env, $"the branch {_branch!.Name}", "a branch has no version");
        }

        foreach (var env in NotComparedOn(places))
        {
            yield return NotCompared(env, What == "?" ? "what you pick" : What, env.Target?.Current?.Version is null ? "what runs there has no version"
                : _version!.Version is null ? $"{What} has no version number the profile's versioning reads"
                : "the stages of another run there could not be read");
        }

        foreach (var line in QueuedAsWell(places))
        {
            yield return line;
        }
    }

    private static string NotCompared(DeployEnvironment environment, string what, string why) => environment.Target?.Current is null
        ? NotKnownLine(environment, what)
        : $"{environment.Environment} is production. It runs {DeploymentPresenter.NowText(environment.Target)}, which {what} replaces. Whether that is older or newer cannot be told: {why}.";

    /// <inheritdoc />
    public override IReadOnlyList<string> Facts
    {
        get
        {
            var facts = new List<string>();
            if (NotCountedNote is { } note)
            {
                facts.Add(note);
            }

            facts.AddRange(Environments.Select(e => ReplacesLine(e, What)));
            if (choice is DeployChoice.OfBranch branch)
            {
                facts.AddRange(BranchFacts(branch));
            }

            if (ParametersLine is { } parameters)
            {
                facts.Add(parameters);
            }

            var waiting = Environments.Where(e => e.Target?.Waiting.Count > 0).Select(e => e.Environment).ToList();
            facts.Add(waiting.Count > 0
                ? $"Approvals: {string.Join(" and ", waiting)} {(waiting.Count == 1 ? "asks" : "ask")} for one now on an earlier run; expect each stage's checks to ask again. Any approval shows on the Deployments page, under Waiting for you or Waiting for others."
                : "Approvals: each environment's checks decide whether its stage waits for one; the app cannot know in advance. Any approval shows on the Deployments page, under Waiting for you or Waiting for others.");
            facts.Add(RequesterLine);
            return facts;
        }
    }

    // The commit in plain words: the title and author are Azure DevOps's text, shown as they are.
    private IEnumerable<string> BranchFacts(DeployChoice.OfBranch chosen)
    {
        var branch = chosen.Branch;
        var by = branch.Author is { Length: > 0 } author ? $" by {author}" : string.Empty;
        var at = branch.At is { } time ? $", {PipelineRunRules.At(time)} ({chosen.Age})" : string.Empty;
        yield return $"Latest commit of {branch.Name}: {branch.Title ?? "(its title could not be read)"} ({branch.ShortCommit}){by}{at}. This commit is what is deployed.";
        // The environments shown are the profile's: the branch's own YAML can have other stages.
        yield return "The run uses this branch's own pipeline file: its stages decide where it deploys.";
        if (chosen.MovedFrom is { } before)
        {
            yield return $"{branch.Name} has moved since it was first read here, from {DeployBranch.ShortId(before)} to {branch.ShortCommit}.";
        }

        if (BranchToProduction(Environments).Count == 0 && Environments.Any(e => e.Target?.Current is not null && AgeOn(e) == RunDeployAge.Unknown))
        {
            yield return "Whether the branch is older or newer than what runs now cannot be told: a branch has no version.";
        }
    }

    /// <summary>
    /// The parameters sent besides the parts (which have their own boxes): each one whose value is not the pipeline's
    /// default as far as the profile knows it, compared exactly, and how many more are sent with the profile's default
    /// value; null when nothing but parts is sent.
    /// </summary>
    public string? ParametersLine => ParametersText is { } parameters ? $"Parameters sent: {parameters}" : null;

    /// <summary>The same, without what it is.</summary>
    public string? ParametersText
    {
        get
        {
            var defaults = Connection.Profile.Deployments?.DefaultsFor(Pipeline);
            var sent = Run.Parameters
                .Where(p => !parts.Any(part => string.Equals(part.Part.Parameter, p.Key, StringComparison.Ordinal)))
                .ToList();
            var named = sent
                .Where(p => defaults is null || !defaults.TryGetValue(p.Key, out var value) || !string.Equals(value, p.Value, StringComparison.Ordinal))
                .Select(p => $"{p.Key} = {(p.Value.Length == 0 ? "(empty)" : p.Value)}")
                .ToList();
            var same = sent.Count - named.Count;
            var count = same.ToString(CultureInfo.InvariantCulture);
            return (named.Count, same) switch
            {
                (0, 0) => null,
                (0, _) => $"{count} with the profile's default {(same == 1 ? "value" : "values")}",
                (_, 0) => $"{string.Join(", ", named)}",
                _ => $"{string.Join(", ", named)}, and {count} more with the profile's default {(same == 1 ? "value" : "values")}",
            };
        }
    }

    /// <summary>
    /// Said first when the run as chosen would not count for the target it was started on (it meets none of its
    /// <c>when</c> alternatives, the deploy pipeline's defaults filling what it leaves out): the page would not show it
    /// there. Null when it counts, or before a run can be built.
    /// </summary>
    public string? NotCountedNote
    {
        get
        {
            var on = Target.Target;
            if (on.When is null || Run is not { RefName: not null } run)
            {
                return null;
            }

            var sent = run.Parameters.GroupBy(p => p.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            return DeploymentRules.MeetsWhen(on.When, sent, Connection.Profile.Deployments?.DefaultsFor(Pipeline))
                ? null
                : $"This run would not count for {on.App} on {on.Environment}: it meets none of the target's conditions, so the Deployments page would not show it there.";
        }
    }

    /// <summary>
    /// Before a branch is deployed, once more and from the body itself: the mode allows the branch, and the branch still is at
    /// the commit checked. Else nothing is sent. The request names the commit too; this read is what tells the user the branch
    /// moved. A version whose commit was read has its tag read again: a tag can be moved, and the request names only the tag.
    /// </summary>
    internal override async Task<LastLook> LookAtSourceAsync(IDeploymentReads reads, CancellationToken cancellationToken)
    {
        if (choice is DeployChoice.OfVersion { Version: { Commit: { } tagged } version })
        {
            return await LookAtTagAsync(version.Name, tagged, reads, cancellationToken);
        }

        if (_branch is null)
        {
            return new NothingChanged();
        }

        var self = Body?.Resources?.Repositories?.GetValueOrDefault(PipelinesClient.SelfRepository);
        if (mode is null || self?.RefName?.StartsWith(GitRefs.HeadsPrefix, StringComparison.Ordinal) != true || self.Version is not { } commit)
        {
            return SomethingChanged.Because("the request names no branch and commit.");
        }

        var branch = GitRefs.Branch(self.RefName)!;
        if (!(choice is DeployChoice.OfModesBranch ? string.Equals(branch, mode.OwnBranch, StringComparison.Ordinal) : mode.AllowsBranch(branch)))
        {
            return SomethingChanged.Because(DeploymentActionRules.NotAllowed(mode, branch));
        }

        BranchAgain now;
        try
        {
            now = await reads.BranchAsync(branch, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return SomethingChanged.Because("it was cancelled first.");
        }

        return now switch
        {
            BranchNotRead(var problem) => SomethingChanged.Because($"{branch} could not be read again just before the send. {problem}"),
            BranchGone => SomethingChanged.Because($"there is no branch {branch} any more."),
            BranchAt(var latest) when !string.Equals(latest, commit, StringComparison.OrdinalIgnoreCase) =>
                SomethingChanged.Because($"{branch} has moved since the dry run, from {DeployBranch.ShortId(commit)} to {DeployBranch.ShortId(latest)}. Start Deploy again to see the new commit and check it.") with { MovedBranch = branch },
            BranchAt => new NothingChanged(),
        };
    }

    private static async Task<LastLook> LookAtTagAsync(string tag, string commit, IDeploymentReads reads, CancellationToken cancellationToken)
    {
        TagAgain now;
        try
        {
            now = await reads.TagAsync(tag, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return SomethingChanged.Because("it was cancelled first.");
        }

        return now switch
        {
            TagNotRead(var problem) => SomethingChanged.Because($"{tag} could not be read again just before the send. {problem}"),
            TagGone => SomethingChanged.Because($"there is no tag {tag} any more."),
            TagAt(var latest) when !string.Equals(latest, commit, StringComparison.OrdinalIgnoreCase) =>
                SomethingChanged.Because($"{tag} was moved since it was shown, from {DeployBranch.ShortId(commit)} to {DeployBranch.ShortId(latest)}."),
            TagAt => new NothingChanged(),
        };
    }

    /// <inheritdoc />
    protected override QueuedRun Queued
    {
        get
        {
            var (refName, parameters, _) = Run;
            return new QueuedRun(refName!, parameters, $"{What} to {string.Join(", ", Environments.Select(e => e.Environment))}", _branch?.Commit);
        }
    }
}
