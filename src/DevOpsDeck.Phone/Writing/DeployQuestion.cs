using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What a deployment puts on one environment.</summary>
/// <param name="What">The version.</param>
/// <param name="Environment">Where.</param>
/// <param name="Before">What it takes the place of: <c>v2.7.1</c>, or that it is not known.</param>
/// <param name="App">The app it is of.</param>
public sealed record DeployPut(string What, EnvironmentName Environment, string Before, string App);

/// <summary>An environment's name that has to be typed.</summary>
/// <param name="Name">The name, as it is typed.</param>
public sealed class DeployName(string name)
{
    public string Name { get; } = name;

    /// <summary>What stands in the box.</summary>
    public string Typed
    {
        get;
        set
        {
            field = value;
            Problem = null;
        }
    } = string.Empty;

    public bool IsRight => TypedNames.Is(Typed, Name);

    /// <summary>That what stands in the box is not the name, once the box was left; else null.</summary>
    public string? Problem { get; private set; }

    /// <summary>The box was left, or Done was pressed.</summary>
    public void Leave() => Problem = Typed.Length == 0 || IsRight ? null : $"Write it exactly as {Name}, capitals too.";
}

/// <summary>
/// One deployment as the person is asked about it, after Azure DevOps has checked it. It holds the very plan that was shown: that one is
/// looked at again and sent, and none is ever built again in its place.
/// </summary>
public sealed class DeployQuestion
{
    /// <param name="plan">What was chosen, with the targets as they were shown.</param>
    /// <param name="targets">Every target, as they were shown.</param>
    /// <param name="what">What is deployed, by its version.</param>
    /// <param name="parts">The parts, on or off.</param>
    /// <param name="mayTurnUp">What to know of a run before it whose answer did not come; null for none.</param>
    internal DeployQuestion(QueuedRunPlan plan, IReadOnlyList<TargetDeployments> targets, string what, IReadOnlyList<DeployPartChoice> parts, string? mayTurnUp = null)
    {
        Plan = plan;
        What = what;
        Body = SendStep.TextOf(plan);
        Others = plan.OtherTargets(targets);
        Names = [.. plan.NamesAlways(Others).Select(n => new DeployName(n))];
        var profile = plan.Connection.Profile;
        Puts =
        [
            .. plan.Environments.Select(e => new DeployPut(what, EnvironmentName.Of(profile, e.Environment), DeployWords.Runs(e.Target), App)),
            .. Others.Select(o => new DeployPut(what, EnvironmentName.Of(profile, o.Target.Environment), DeployWords.Runs(o), o.Target.App)),
        ];
        Facts = FactsOf(plan);
        PartsText = DeployWords.Parts(parts);
        Warnings = [.. mayTurnUp is null ? Array.Empty<string>() : [mayTurnUp], .. DeployWords.Warnings(plan, Others)];
        Production = ProductionText([.. Names.Select(n => n.Name)], plan.Connection.Profile);
    }

    // Of every target it reaches: the ones the profile marks, else the ones it says nothing of.
    private static string? ProductionText(IReadOnlyList<string> names, ConnectionProfile profile)
    {
        IReadOnlyList<string> marked = [.. names.Where(profile.IsProduction)];
        var said = marked.Count > 0 ? $"{WordText.Join(marked)} {(marked.Count == 1 ? "is" : "are")} production."
            : names.Count > 0 ? $"The team profile does not say whether {WordText.Join(names)} {(names.Count == 1 ? "is" : "are")} production, so the app treats {(names.Count == 1 ? "it" : "them")} as that."
            : null;
        return said is null ? null : $"{said} Once it runs, it can only be undone by rolling back.";
    }

    /// <summary><c>Deploy v2.8.0 to Prod?</c></summary>
    public string Title => $"{Plan.ActionName} {What} to {Where}?";

    /// <summary>The app it is of.</summary>
    public string App => Plan.Target.Target.App;

    /// <summary>What is deployed: <c>v2.8.0</c>.</summary>
    public string What { get; }

    /// <summary>What it puts where, in place of what: each environment of the app, then every other app's target it reaches.</summary>
    public IReadOnlyList<DeployPut> Puts { get; }

    /// <summary>It deploys more than one app, so each line of <see cref="Puts"/> names its own.</summary>
    public bool IsOfApps => Others.Count > 0;

    /// <summary>How it is started: the mode and the parameters, or the run that is deployed again.</summary>
    public IReadOnlyList<DeployFact> Facts { get; }

    /// <summary>The parts it deploys and leaves out; null when there is none to choose.</summary>
    public string? PartsText { get; }

    /// <summary>That it is production, or counts as that; else null.</summary>
    public string? Production { get; }

    public IReadOnlyList<string> Warnings { get; }

    /// <summary>What has to be typed first, each by itself; none away from production.</summary>
    public IReadOnlyList<DeployName> Names { get; }

    /// <summary>Nothing is left to type.</summary>
    public bool IsReady => Names.All(n => n.IsRight);

    /// <summary>Why nothing came of the last try, while the question stays; else null.</summary>
    public string? Problem { get; internal set; }

    public string Verb => Plan.ActionName;

    /// <summary>What Android's own question names.</summary>
    public string PromptTitle => $"{Verb} {What} to {Where}";

    public string PromptText => App;

    /// <summary>What goes where, for a line about it: <c>v2.8.0 to Prod</c>.</summary>
    internal string Subject => $"{App} {What} to {Where}";

    internal QueuedRunPlan Plan { get; }

    /// <summary>The body that was checked and is sent.</summary>
    internal string Body { get; }

    /// <summary>What else the profile says the run deploys: compared again before the send too.</summary>
    internal IReadOnlyList<TargetDeployments> Others { get; }

    private static List<DeployFact> FactsOf(QueuedRunPlan plan)
    {
        List<DeployFact> facts = [];
        if (plan is DeployPlan { ModeName: { } mode })
        {
            facts.Add(new("Mode", mode));
        }

        if (plan is DeployPlan { ParametersText: { } parameters })
        {
            facts.Add(new("Parameters", parameters));
        }

        if (plan is RedeployPlan { Source: { } source })
        {
            facts.Add(new("Run it repeats", $"{DeploymentPlan.Number(source.RunId)}, deployed {PipelineRunRules.At(source.Deployment.Time)}"));
        }

        return facts;
    }

    private string Where => WordText.Join([.. Plan.Environments.Select(e => e.Environment)]);
}
