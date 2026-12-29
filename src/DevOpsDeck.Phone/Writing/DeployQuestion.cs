using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.Phone.Writing;

/// <summary>What a deployment puts on one environment.</summary>
/// <param name="What">The version.</param>
/// <param name="Environment">Where.</param>
/// <param name="Before">What it takes the place of: <c>v2.7.1</c>, or that it is not known.</param>
public sealed record DeployPut(string What, EnvironmentName Environment, string Before);

/// <summary>An environment's name that has to be typed.</summary>
/// <param name="Name">The name, as it is typed.</param>
public sealed class DeployName(string name)
{
    public string Name { get; } = name;

    /// <summary>What stands in the box.</summary>
    public string Typed { get; set; } = string.Empty;

    public bool IsRight => TypedNames.Is(Typed, Name);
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
    internal DeployQuestion(QueuedRunPlan plan, IReadOnlyList<TargetDeployments> targets, string what, IReadOnlyList<DeployPartChoice> parts)
    {
        Plan = plan;
        What = what;
        Body = SendStep.TextOf(plan);
        Others = plan.OtherTargets(targets);
        Names = [.. plan.NamesAlways.Select(n => new DeployName(n))];
        var profile = plan.Connection.Profile;
        Puts = [.. plan.Environments.Select(e => new DeployPut(what, EnvironmentName.Of(profile, e.Environment), DeployWords.Runs(e.Target)))];
        Also = DeployWords.Named(Others);
        PartsText = DeployWords.Parts(parts);
        Warnings = DeployWords.Warnings(plan);
        Production = !plan.IsOnProduction && Names.Count == 0 ? null
            : plan.IsOnProduction ? "This is production. Once it runs, it can only be undone by rolling back."
            : $"The team profile does not say whether {WordText.Join([.. Names.Select(n => n.Name)])} {(Names.Count == 1 ? "is" : "are")} production, so the app treats {(Names.Count == 1 ? "it" : "them")} as that. Once it runs, it can only be undone by rolling back.";
    }

    /// <summary><c>Deploy v2.8.0 to Prod?</c></summary>
    public string Title => $"{Plan.ActionName} {What} to {Where}?";

    /// <summary>The app it is of.</summary>
    public string App => Plan.Target.Target.App;

    /// <summary>What is deployed: <c>v2.8.0</c>.</summary>
    public string What { get; }

    /// <summary>What it puts where, in place of what.</summary>
    public IReadOnlyList<DeployPut> Puts { get; }

    /// <summary>The other apps it deploys, beyond <see cref="Puts"/>; null for none.</summary>
    public string? Also { get; }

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

    private string Where => WordText.Join([.. Plan.Environments.Select(e => e.Environment)]);
}
