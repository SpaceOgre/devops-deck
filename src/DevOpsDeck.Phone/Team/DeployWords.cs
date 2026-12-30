using System.Globalization;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.Phone.Team;

/// <summary>What can be done with a target from the phone.</summary>
public enum DeployKind
{
    Deploy,
    Redeploy,
    RollBack,
}

/// <summary>A part of the run that can be left out.</summary>
/// <param name="Parameter">The pipeline's parameter.</param>
/// <param name="Label">Its name.</param>
/// <param name="IsOn">Whether it is deployed.</param>
public sealed record DeployPartChoice(string Parameter, string Label, bool IsOn);

/// <summary>An environment the run goes to.</summary>
/// <param name="Environment">Where.</param>
/// <param name="Mark">That it is production, or counts as it; else null.</param>
public sealed record DeployGoes(EnvironmentName Environment, string? Mark);

/// <summary>One line of a target's menu.</summary>
/// <param name="Kind">What it does.</param>
/// <param name="Title">Its words.</param>
/// <param name="WhyNot">Why it cannot be done; null when it can.</param>
public sealed record DeployOption(DeployKind Kind, string Title, string? WhyNot);

/// <summary>What the phone offers of a deployment, and its words. What is so, is decided by the desktop's rules.</summary>
internal static class DeployWords
{
    internal const string OwnPipeline = "It has a pipeline of its own, which takes no version. Use the desktop app.";
    internal const string OtherRef = "The team profile deploys it from something that is no version and no branch. Use the desktop app.";
    internal const string NotCompared = "a branch cannot be compared with what runs there";
    internal const string SameCommit = "this same commit runs there already";
    internal const string OwnFile = "the branch's own: its stages decide where the run deploys";
    internal const string NoVersions = "The team profile does not say how versions are tagged, so there is none to choose. Use the desktop app.";

    /// <summary>The menu of a target.</summary>
    internal static IReadOnlyList<DeployOption> Of(TargetDeployments target, ConnectionProfile profile, Func<int, DeployRunSnapshot?> runs) =>
    [
        new(DeployKind.Deploy, "Deploy…", Check(DeployKind.Deploy, target, profile, runs).Reason),
        new(DeployKind.Redeploy, "Redeploy…", Check(DeployKind.Redeploy, target, profile, runs).Reason),
        new(DeployKind.RollBack, "Roll back…", Check(DeployKind.RollBack, target, profile, runs).Reason),
    ];

    /// <summary>Whether it can be done from the phone: never more than on the desktop.</summary>
    internal static ActionAvailability Check(DeployKind kind, TargetDeployments target, ConnectionProfile profile, Func<int, DeployRunSnapshot?> runs) => kind switch
    {
        DeployKind.Deploy => DeploymentActionRules.DeployCheck(target, profile) is { CanRun: false } no ? no
            : profile.Deployments?.AppDeployOf(target.Target) is not null ? ActionAvailability.Unavailable(OwnPipeline)
            : ModesOf(target, profile).Count > 0 ? ActionAvailability.Available
            : ActionAvailability.Unavailable(!profile.HasVersioning && ModesOf(target.Target.Environment, profile).Any(m => m.OffersVersions) ? NoVersions : OtherRef),
        DeployKind.Redeploy => DeploymentActionRules.RedeployCheck(target, profile),
        DeployKind.RollBack => DeploymentActionRules.RollbackCheck(target, runs),
    };

    /// <summary>The modes that deploy a version or a branch to the target's environment.</summary>
    internal static IReadOnlyList<DeployMode> ModesOf(TargetDeployments target, ConnectionProfile profile) =>
        [.. ModesOf(target.Target.Environment, profile).Where(m => TakesVersions(m, profile) || TakesBranches(m))];

    private static IReadOnlyList<DeployMode> ModesOf(string environment, ConnectionProfile profile) =>
        profile.Deployments?.Deploy is { } deploy ? DeploymentActionRules.Modes(deploy, environment) : [];

    /// <summary>A version can be chosen in it; without words on how versions are tagged there is none.</summary>
    internal static bool TakesVersions(DeployMode mode, ConnectionProfile profile) => mode.OffersVersions && profile.HasVersioning;

    /// <summary>It deploys a branch: one that is chosen, or always the same.</summary>
    internal static bool TakesBranches(DeployMode mode) => mode.OwnBranch is not null || mode is { OffersBranches: true, Branches.Count: > 0 };

    /// <summary>What a branch is called where a version could stand as well: <c>main</c>, but <c>branch v2.8.0</c> for one with the name of a version.</summary>
    internal static string Called(DeployBranch branch, IEnumerable<DeployVersion> versions, ConnectionProfile profile) =>
        versions.Any(v => string.Equals(v.Name, branch.Name, StringComparison.OrdinalIgnoreCase)) || profile.Versioning is { Tag: var tag } && VersionNames.TryParseTag(tag, branch.Name) is not null
            ? $"branch {branch.Name}" : branch.Name;

    /// <summary>A branch's latest commit: its title, then <c>5d1e7a2 · Noor Sample · 40m ago</c>.</summary>
    internal static DeployFact CommitOf(DeployBranch branch, DateTimeOffset now) => new("Commit", TitleOf(branch),
        string.Join(" · ", new[] { branch.ShortCommit, Seen(branch.Author), branch.At is { } at ? TimeText.Ago(at, now) : null }.Where(w => w is { Length: > 0 })));

    /// <summary>What is known of a branch in a list: the title of its latest commit, and below it when and whose.</summary>
    internal static string NoteOf(DeployBranch branch, DateTimeOffset now) => !branch.IsCommitRead ? branch.ShortCommit
        : string.Join('\n', new[] { TitleOf(branch), string.Join(" · ", new[] { branch.At is { } at ? TimeText.Ago(at, now) : null, Seen(branch.Author) }.OfType<string>()) }.Where(w => w.Length > 0));

    // Text of whoever made the commit: a character that is not seen, or turns the writing around, would change how the words beside it read.
    private static string TitleOf(DeployBranch branch) => Seen(branch.Title) ?? "(its title could not be read)";

    private static string? Seen(string? text) =>
        text is null ? null : string.Concat(text.Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format))).Trim() is { Length: > 0 } seen ? seen : null;

    /// <summary>What runs there now: <c>v2.7.1</c>, else that it is not known.</summary>
    internal static string Runs(TargetDeployments? target) => target?.Current is { } now
        ? now.PartsNote is { } parts ? $"{now.Label} ({parts})" : now.Label
        : $"what runs there, which is {DeploymentPresenter.NotKnownText(target)}";

    /// <summary>Every environment the run goes to, production marked.</summary>
    internal static IReadOnlyList<DeployGoes> Goes(QueuedRunPlan plan) =>
    [
        .. plan.Environments.Select(e => new DeployGoes(
            EnvironmentName.Of(plan.Connection.Profile, e.Environment), MarkOf(plan, e.Environment))),
    ];

    /// <summary>That an environment is production, or counts as it; else null.</summary>
    internal static string? MarkOf(DeploymentPlan plan, string environment) =>
        MarkOf(plan.Connection.Profile, environment);

    /// <summary>The same by the profile alone.</summary>
    internal static string? MarkOf(ConnectionProfile profile, string environment) =>
        profile.IsProduction(environment) ? "production" : DeployGuards.MayBeProduction(environment, profile) ? "counts as production" : null;

    /// <summary>What the run deploys beyond the environment it was started on; null for nothing.</summary>
    internal static string? Also(QueuedRunPlan plan, IReadOnlyList<TargetDeployments> others)
    {
        var target = plan.Target.Target;
        List<string> also =
        [
            .. plan.Environments.Where(e => !string.Equals(e.Environment, target.Environment, StringComparison.OrdinalIgnoreCase)).Select(e => $"{target.App} on {e.Environment} in place of {Runs(e.Target)}"),
            .. others.Select(o => $"{o.Target.App} on {o.Target.Environment} in place of {Runs(o)}"),
        ];
        return also.Count == 0 ? null : WordText.Join(also);
    }

    /// <summary>What a roll back takes back beyond its target, production marked, and that it is not known where it is not.</summary>
    internal static string Also(RollBackPlan plan)
    {
        const string NotKnown = "it is not known what every stage after it deploys";
        List<string> also =
        [
            .. plan.AlsoReached.Select(o =>
                $"{(o.IsSure ? string.Empty : "perhaps ")}{o.Target.Target.App} on {o.Target.Target.Environment}{(MarkOf(plan, o.Target.Target.Environment) is { } mark ? $" ({mark})" : null)} in place of {Runs(o.Target)}"),
        ];
        return (also.Count > 0, plan.IsAllKnown) switch
        {
            (false, true) => "nothing else",
            (false, false) => $"Not known: {NotKnown}",
            (true, true) => WordText.Join(also),
            (true, false) => $"{WordText.Join(also)}, and perhaps more: {NotKnown}",
        };
    }

    /// <summary>What to look at first, a line each: of every target the run reaches, whichever app it belongs to.</summary>
    internal static IReadOnlyList<string> Warnings(QueuedRunPlan plan, IReadOnlyList<TargetDeployments> others) =>
    [
        .. (plan as DeployPlan)?.NotCountedNote is { } note ? [note] : Array.Empty<string>(),
        .. plan.Warning?.Split('\n') ?? [],
        .. plan.WarningsFor(others),
    ];

    /// <summary>What runs again in a roll back, and with which parameters: those its run was started with.</summary>
    internal static IReadOnlyList<DeployFact> RollBackFacts(RollBackPlan plan) => plan.RunsAgainText is not { } again ? [] :
    [
        new("Runs again", again),
        new("Parameters", plan.RunRead switch
        {
            null => "not known",
            { Parameters.Count: 0 } => "none given",
            { Parameters: var parameters } => string.Join(", ", parameters.Select(p => $"{p.Key} = {p.Value}")),
        }),
    ];

    /// <summary><c>Deploys API. Leaves out Web and Docs site.</c>; null without parts.</summary>
    internal static string? Parts(IReadOnlyList<DeployPartChoice> parts)
    {
        if (parts.Count == 0)
        {
            return null;
        }

        List<string> on = [.. parts.Where(p => p.IsOn).Select(p => p.Label)], off = [.. parts.Where(p => !p.IsOn).Select(p => p.Label)];
        return off.Count == 0 ? $"Deploys {WordText.Join(on)}."
            : on.Count == 0 ? $"Leaves out {WordText.Join(off)}."
            : $"Deploys {WordText.Join(on)}. Leaves out {WordText.Join(off)}.";
    }
}
