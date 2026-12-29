using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// One new version tag as the person is asked about it. It holds the very plan that was shown: that one is compared with what is there
/// right before the send, and none is ever put in its place.
/// </summary>
public sealed class TagQuestion
{
    /// <param name="plan">What was read.</param>
    /// <param name="moment">The <see cref="VersionTags.Moment"/> when that read began.</param>
    /// <param name="mayTurnUp">What to know of a tag before it whose answer did not come; null for none.</param>
    /// <param name="time">The clock.</param>
    internal TagQuestion(TagPlan plan, int moment, string? mayTurnUp, TimeProvider time)
    {
        (Plan, Moment) = (plan, moment);
        BuildText = plan.Build.Text(time);
        At = plan.Commit.At is { } at ? Trouble.Clock(at, time) : null;
        Names = [.. plan.Names.Select(n => new DeployName(n))];
        Warnings = [.. mayTurnUp is null ? Array.Empty<string>() : [mayTurnUp], .. plan.Warnings];
        List<string> unmarked = [.. plan.Names.Where(n => !plan.Connection.Profile.IsProduction(n))];
        Production = Names.Count == 0 ? null
            : $"This may deploy to {WordText.Join(plan.Names)}. {plan.Effects.NameWhy}" + (unmarked.Count == 0 ? string.Empty : $" The team profile does not say whether {WordText.Join(unmarked)} {(unmarked.Count == 1 ? "is" : "are")} production.");
    }

    internal TagPlan Plan { get; }

    internal int Moment { get; }

    /// <summary>The tag's name.</summary>
    public string Name => Plan.Wanted.Name;

    public string Title => $"Create the tag {Name}?";

    public string Repository => Plan.Repository;

    public string Branch => Plan.Wanted.Branch;

    /// <summary>The commit it is put on: the branch's newest.</summary>
    public TagCommit Commit => Plan.Commit;

    /// <summary>When the commit was made; null when that is not known.</summary>
    public string? At { get; }

    public string BuildText { get; }

    /// <summary>What it starts, as far as that is known.</summary>
    public string Starts => Plan.Effects.Text;

    /// <summary>Where that may deploy it, and what runs there now.</summary>
    public IReadOnlyList<string> Deploys => Plan.Effects.Lines;

    public IReadOnlyList<string> Warnings { get; }

    /// <summary>That there is no way back, whatever it starts.</summary>
    public const string NoWayBack = "The app cannot take a tag back. It is removed in the browser, and what it started goes on.";

    /// <summary>Why names are typed; null when none are.</summary>
    public string? Production { get; }

    public IReadOnlyList<DeployName> Names { get; }

    /// <summary>Every name is there, exactly.</summary>
    public bool IsReady => Names.All(n => n.IsRight);

    /// <summary>Why it did not go, while the question stays.</summary>
    public string? Problem { get; internal set; }

    /// <summary>What Android's own question says.</summary>
    public string PromptTitle => $"Create the tag {Name}";

    /// <summary>The line under it: with no names typed, where it may go too.</summary>
    public string PromptText => $"{Repository}, {Commit.ShortId} of {Branch}" + (Names.Count == 0 ? string.Empty : $", may deploy to {WordText.Join(Plan.Names)}");
}
