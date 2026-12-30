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
/// <param name="IsSure">Whether it does so for sure; a stage after the one that is rolled back only may.</param>
public sealed record DeployPut(string What, EnvironmentName Environment, string Before, string App, bool IsSure = true);

/// <summary>What the phone starts: a run, or a stage of an earlier run once more.</summary>
internal union Startable(QueuedRunPlan, RollBackPlan);

/// <summary>Which stage of which run is started again, in numbers: the phone stores no name.</summary>
/// <param name="Run">The run.</param>
/// <param name="At">Which of the run's stages, by its place among them: that never changes.</param>
/// <param name="Before">Its latest attempt before.</param>
internal sealed record StageAgain(int Run, int At, int Before);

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
/// One deployment as the person is asked about it, after Azure DevOps has checked it, or a roll back, which it cannot check. It holds the very plan that was shown: that one is
/// looked at again and sent, and none is ever built again in its place.
/// </summary>
public sealed class DeployQuestion
{
    /// <param name="plan">What was chosen, with the targets as they were shown.</param>
    /// <param name="targets">Every target, as they were shown.</param>
    /// <param name="what">What is deployed, by its version or its branch.</param>
    /// <param name="parts">The parts, on or off.</param>
    /// <param name="now">When it is asked: a branch's commit is told by its age.</param>
    /// <param name="mayTurnUp">What to know of a run before it whose answer did not come; null for none.</param>
    internal DeployQuestion(
        QueuedRunPlan plan, IReadOnlyList<TargetDeployments> targets, string what, IReadOnlyList<DeployPartChoice> parts, DateTimeOffset now, string? mayTurnUp = null)
    {
        (Plan, Sends, Pipeline, What) = (plan, plan, plan.Pipeline, what);
        Body = SendStep.TextOf(plan);
        Others = plan.OtherTargets(targets);
        Names = [.. plan.NamesAlways(Others).Select(n => new DeployName(n))];
        var profile = plan.Connection.Profile;
        Puts =
        [
            .. plan.Environments.Select(e => new DeployPut(what, EnvironmentName.Of(profile, e.Environment), DeployWords.Runs(e.Target), App)),
            .. Others.Select(o => new DeployPut(what, EnvironmentName.Of(profile, o.Target.Environment), DeployWords.Runs(o), o.Target.App)),
        ];
        IsOfApps = Others.Count > 0;
        Facts = FactsOf(plan, isAlone: Puts.Count == 1, now);
        PartsText = DeployWords.Parts(parts);
        Warnings = [.. mayTurnUp is null ? Array.Empty<string>() : [mayTurnUp], .. DeployWords.Warnings(plan, Others)];
        Production = ProductionText(plan, [.. Names.Select(n => n.Name)], "rolling back");
    }

    /// <param name="plan">What was chosen, a run included, with the targets as they were shown.</param>
    /// <param name="mayTurnUp">What to know of one before it whose answer did not come; null for none.</param>
    internal DeployQuestion(RollBackPlan plan, string? mayTurnUp)
    {
        var run = plan.Run!;
        (Plan, Sends, Pipeline, What) = (plan, plan, run.PipelineId, run.Label);
        Again = new StageAgain(run.RunId, plan.StageAt!.Value, plan.AttemptBefore);

        // The plan compares what it reaches by itself.
        Others = [];
        Names = [.. plan.NamesAlways.Select(n => new DeployName(n))];
        var profile = plan.Connection.Profile;
        IReadOnlyList<(TargetDeployments Target, bool IsSure)> reached = [(plan.Target, true), .. plan.AlsoReached];
        Puts = [.. reached.Select(r => new DeployPut(What, EnvironmentName.Of(profile, r.Target.Target.Environment), DeployWords.Runs(r.Target), r.Target.Target.App, r.IsSure))];
        IsOfApps = reached.Any(r => r.Target.Target.App != App);
        Facts = DeployWords.RollBackFacts(plan);
        Warnings = [.. mayTurnUp is null ? Array.Empty<string>() : [mayTurnUp], .. plan.Warnings];
        Production = ProductionText(plan, [.. Names.Select(n => n.Name)], "deploying again");
    }

    // Of every target it reaches: the ones the profile marks, else the ones it says nothing of.
    private static string? ProductionText(DeploymentPlan plan, IReadOnlyList<string> names, string undoneBy)
    {
        var profile = plan.Connection.Profile;
        IReadOnlyList<string> marked = [.. names.Where(profile.IsProduction)];
        var said = marked.Count > 0 ? $"{WordText.Join(marked)} {(marked.Count == 1 ? "is" : "are")} production."
            : names.Count > 0 && !names.Any(plan.MayBeProduction) ? "It is not known what the stages after it deploy, so the app treats this as production."
            : names.Count > 0 ? $"The team profile does not say whether {WordText.Join(names)} {(names.Count == 1 ? "is" : "are")} production, so the app treats {(names.Count == 1 ? "it" : "them")} as that."
            : null;
        return said is null ? null : $"{said} Once it runs, it can only be undone by {undoneBy}.";
    }

    /// <summary><c>Deploy v2.8.0 to Prod?</c></summary>
    public string Title => $"{PromptTitle}?";

    /// <summary>The app it is of.</summary>
    public string App => Plan.Target.Target.App;

    /// <summary>What is deployed: <c>v2.8.0</c>, <c>main</c>, <c>branch v2.8.0</c> for one with the name of a version.</summary>
    public string What { get; }

    /// <summary>What it puts where, in place of what: each environment of the app, then every other app's target it reaches.</summary>
    public IReadOnlyList<DeployPut> Puts { get; }

    /// <summary>It deploys more than one app, so each line of <see cref="Puts"/> names its own.</summary>
    public bool IsOfApps { get; }

    /// <summary>Whether Azure DevOps has said that it can start; it offers no such check for a roll back.</summary>
    public bool IsChecked => Again is null;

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
    public string PromptTitle => Sends switch
    {
        QueuedRunPlan => $"{Verb} {What} to {Where}",
        RollBackPlan back => $"{Verb} {TakenBack(back)} to {What}",
    };

    public string PromptText => App;

    /// <summary>What goes where, for a line about it: <c>orders-api v2.8.0 to Prod</c>, <c>the roll back of orders-api on Prod to v2.7.0</c>.</summary>
    internal string Subject => Again is null ? $"{App} {What} to {Where}" : $"the roll back of {App} on {Where} to {What}";

    /// <summary>The same at the start of a sentence; an app's name stays as it is.</summary>
    internal string Named => Again is null ? Subject : WordText.Capital(Subject);

    /// <summary>The plan that is looked at again.</summary>
    internal DeploymentPlan Plan { get; }

    /// <summary>The same plan, by what it sends.</summary>
    internal Startable Sends { get; }

    /// <summary>The pipeline it goes through; a roll back's is that of its run.</summary>
    internal int Pipeline { get; }

    /// <summary>The stage that runs again; null for a run of its own.</summary>
    internal StageAgain? Again { get; }

    /// <summary>The body that was checked and is sent; null for a roll back, whose body is always the same.</summary>
    internal string? Body { get; }

    /// <summary>What else the profile says the run deploys: compared again before the send too.</summary>
    internal IReadOnlyList<TargetDeployments> Others { get; }

    private static List<DeployFact> FactsOf(QueuedRunPlan plan, bool isAlone, DateTimeOffset now)
    {
        List<DeployFact> facts = [];
        if (plan is DeployPlan { Branch: { } branch })
        {
            facts.Add(DeployWords.CommitOf(branch, now));
            if (isAlone)
            {
                facts.Add(new("Also deploys", "nothing else"));
            }

            facts.Add(new("Pipeline file", DeployWords.OwnFile));
        }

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

    // Every environment that is taken back, then those that may be: "Prod", "Test and Prod, and maybe Demo,".
    private static string TakenBack(RollBackPlan plan)
    {
        var also = plan.AlsoReached;
        IReadOnlyList<string> sure = [.. also.Where(a => a.IsSure).Select(a => a.Target.Target.Environment).Prepend(plan.Target.Target.Environment).Distinct(StringComparer.OrdinalIgnoreCase)];
        IReadOnlyList<string> maybe =
        [
            .. also.Where(a => !a.IsSure).Select(a => a.Target.Target.Environment).Except(sure, StringComparer.OrdinalIgnoreCase),
            .. plan.IsAllKnown ? Array.Empty<string>() : ["more"],
        ];
        return maybe.Count == 0 ? WordText.Join(sure) : $"{WordText.Join(sure)}, and maybe {WordText.Join(maybe)},";
    }

    private string Where => Sends switch
    {
        QueuedRunPlan run => WordText.Join([.. run.Environments.Select(e => e.Environment)]),
        RollBackPlan back => back.Target.Target.Environment,
    };
}
