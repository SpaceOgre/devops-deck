using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A way to merge the dialog offers.</summary>
/// <param name="Strategy">The strategy it sends.</param>
/// <param name="Name">Its name in Azure DevOps.</param>
/// <param name="Meaning">What it does to the target branch, in plain words.</param>
public sealed record MergeWay(PullRequestMergeStrategy Strategy, string Name, string Meaning)
{
    public override string ToString() => Name;
}

/// <summary>
/// Set auto-complete when nothing decides how to merge: the dialog asks. Nothing is chosen beforehand, so there is no request
/// and Confirm is off until a strategy is. The choice is for this pull request only and is not kept.
/// </summary>
public sealed partial class AutoCompleteForm : ActionForm
{
    private const string FillPrefix = "merge-strategy:";

    private readonly ActiveConnection _connection;
    private readonly PullRequestSnapshot _pr;
    private readonly Guid _me;
    private readonly AutoCompleteDefaults _defaults;

    internal AutoCompleteForm(ActiveConnection connection, PullRequestSnapshot pr, Guid me, AutoCompleteDefaults defaults)
    {
        _connection = connection;
        _pr = pr;
        _me = me;
        _defaults = defaults;
        Ways = [.. MergeStrategyRules.Allowed(pr.MergePolicy).Select(s => new MergeWay(s, MergeStrategyRules.Describe(s), MergeStrategyRules.Meaning(s, pr.TargetBranch)))];
        Why = MergeStrategyRules.WhyAsked(MergeStrategyRules.Own(pr.Completion, pr.MergePolicy), pr.MergePolicy, connection.Profile.PullRequests?.DefaultMergeStrategy, pr.TargetBranch);
    }

    /// <summary>What the target branch allows.</summary>
    public IReadOnlyList<MergeWay> Ways { get; }

    /// <summary>Why the dialog asks.</summary>
    public string Why { get; }

    /// <summary>The one chosen; null until then.</summary>
    [ObservableProperty]
    public partial MergeWay? Way { get; set; }

    public override IReadOnlyList<WriteRequest> Requests =>
        Way is { } way ? [SetAutoComplete.Request(_connection, _pr, _me, SetAutoComplete.Options(_pr, way.Strategy, _defaults))] : [];

    public override string Subject => SetAutoComplete.SubjectOf(_pr);

    public override string? Problem => Way is null ? "Choose a merge strategy first." : null;

    /// <summary><c>merge-strategy:squash</c>, by the profile's names; only one the dialog offers.</summary>
    public override bool Fill(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!name.StartsWith(FillPrefix, StringComparison.Ordinal)
            || Ways.FirstOrDefault(w => string.Equals(ProfileDocument.Strategy(w.Strategy), name[FillPrefix.Length..], StringComparison.OrdinalIgnoreCase)) is not { } way)
        {
            return false;
        }

        Way = way;
        return true;
    }

    protected override async Task SendCoreAsync(CancellationToken cancellationToken)
    {
        // IsReady was checked just before (SendAsync), so there is one.
        var strategy = Way!.Strategy;
        await SetAutoComplete.SendAsync(_connection, _pr, _me, SetAutoComplete.Options(_pr, strategy, _defaults), cancellationToken);
        SuccessMessage = SetAutoComplete.Done(_pr, strategy);
    }

    partial void OnWayChanged(MergeWay? value) => ChoicesChanged();
}
