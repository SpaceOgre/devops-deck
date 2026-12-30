using System.Text.Json.Serialization;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// An environment as the connection keeps it: the names, order (promotion order) and colours both deployment pages share.
/// </summary>
/// <param name="Name">The environment's name (<c>Test</c>); targets and deploy modes name it.</param>
/// <param name="Colour">The badge colour as <c>#RRGGBB</c>; a neutral badge when null.</param>
/// <param name="WorkItemField">The work item field a deploy step writes (<c>Custom.OnTest</c>), or null.</param>
/// <param name="Production">Whether it is a production environment.</param>
public sealed record EnvironmentSettings(string Name, string? Colour = null, string? WorkItemField = null, bool Production = false);

/// <summary>
/// The profile's <c>deployments</c> section: what deploys where, and what the Deploy and Redeploy dialogs send. The
/// Deployments page exists only when a connection has it.
/// </summary>
/// <param name="Targets">The deploy targets, one environment of one app each, in the order the page groups them.</param>
/// <param name="ParameterDefaults">
/// The deploy pipelines' parameter defaults, for a <see cref="DeployTarget.When"/> condition on a parameter a run left out:
/// the shared ones, for every pipeline (a pipeline's own in <paramref name="PipelineParameterDefaults"/> come first).
/// </param>
/// <param name="Deploy">The pipeline Deploy queues, its modes and parts; null: no Deploy action (but see <paramref name="AppDeploys"/>).</param>
/// <param name="Redeploy">The pipeline Redeploy queues and its parameters; null: no Redeploy action (but see <paramref name="AppDeploys"/>).</param>
/// <param name="PipelineParameterDefaults">
/// One pipeline's own parameter defaults each: the same parameter can default differently in two pipelines (on in the
/// deploy pipeline, off in the redeploy one). A parameter a pipeline's entry does not name takes the shared
/// <paramref name="ParameterDefaults"/> value.
/// </param>
/// <param name="AppDeploys">
/// Apps Deploy queues their own pipeline for, as it is (no ref, no parameters: the pipeline decides), instead of
/// <paramref name="Deploy"/>; each may name its own redeploy.
/// </param>
public sealed record DeploymentSettings(
    IReadOnlyList<DeployTarget>? Targets,
    IReadOnlyDictionary<string, string>? ParameterDefaults = null,
    DeploySettings? Deploy = null,
    RedeploySettings? Redeploy = null,
    IReadOnlyList<PipelineParameterDefaults>? PipelineParameterDefaults = null,
    IReadOnlyList<AppDeploySettings>? AppDeploys = null)
{
    /// <summary>
    /// The parameter defaults of a run of <paramref name="pipeline"/>: the pipeline's own entry, then the shared
    /// <see cref="ParameterDefaults"/> for any parameter it does not name; null when there are none.
    /// </summary>
    public IReadOnlyDictionary<string, string>? DefaultsFor(int pipeline)
    {
        var own = PipelineParameterDefaults?.FirstOrDefault(d => d.Pipeline == pipeline)?.Parameters;
        if (own is null or { Count: 0 })
        {
            return ParameterDefaults;
        }

        var merged = new Dictionary<string, string>(own, StringComparer.Ordinal);
        foreach (var (name, value) in ParameterDefaults ?? new Dictionary<string, string>())
        {
            if (!merged.Keys.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)))
            {
                merged[name] = value;
            }
        }

        return merged;
    }

    /// <summary>
    /// The app deploy entry <paramref name="target"/> is deployed by: the first <see cref="AppDeploys"/> entry for its app
    /// (ignoring case) that lists its environment, or lists none; null when Deploy uses <see cref="Deploy"/> for it.
    /// </summary>
    public AppDeploySettings? AppDeployOf(DeployTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return AppDeploys?.FirstOrDefault(a => string.Equals(a.App, target.App, StringComparison.OrdinalIgnoreCase)
            && (a.Environments is null || a.Environments.Any(e => string.Equals(e, target.Environment, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>The redeploy settings whose pipeline is <paramref name="pipeline"/>: the root's, else an app deploy entry's; null when none.</summary>
    public RedeploySettings? RedeployFor(int pipeline) =>
        Redeploy is { } root && root.Pipeline == pipeline ? root
            : AppDeploys?.Select(a => a.Redeploy).FirstOrDefault(r => r is not null && r.Pipeline == pipeline);
}

/// <summary>One pipeline's own parameter defaults (<c>{ "pipeline": 53, "parameters": { "deployWeb": "false" } }</c>).</summary>
/// <param name="Pipeline">The pipeline's id.</param>
/// <param name="Parameters">Its parameters' defaults, as text.</param>
public sealed record PipelineParameterDefaults(int Pipeline, IReadOnlyDictionary<string, string>? Parameters = null);

/// <summary>
/// An app Deploy queues its own pipeline for, as it is: no ref (Azure DevOps takes the pipeline's default branch) and no
/// template parameters, so the pipeline decides what it deploys (a small app with its own pipeline).
/// </summary>
/// <param name="App">The app's name, as its targets name it.</param>
/// <param name="Pipeline">The pipeline Deploy queues for it.</param>
/// <param name="Environments">
/// The environments a run of it deploys, by name: Deploy is offered on the app's targets there (and the dialog is
/// production when one is); null: every environment the app has a target on.
/// </param>
/// <param name="Redeploy">What Redeploy queues for the app; null: Redeploy is off for its targets.</param>
public sealed record AppDeploySettings(
    string App,
    int Pipeline,
    IReadOnlyList<string>? Environments = null,
    RedeploySettings? Redeploy = null);

/// <summary>Where a target's runs deploy from, which decides how a deployment is labelled and compared.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeploySource>))]
public enum DeploySource
{
    /// <summary>Version tags: a deployment is labelled and compared by its version.</summary>
    Tag,

    /// <summary>A branch (an integration environment that runs main): labelled by branch and commit.</summary>
    Branch,
}

/// <summary>
/// One environment of one app: which pipelines' stage deploys it, and how its runs are found.
/// </summary>
/// <param name="App">The app's name (<c>orders-api</c>), the page's group.</param>
/// <param name="Environment">The environment's name; one of the profile's <c>environments</c>.</param>
/// <param name="Pipelines">The pipeline (definition) ids whose runs deploy it: the deploy pipeline and, optionally, the redeploy one.</param>
/// <param name="Stage">The stage's identifier in them (the YAML <c>stage:</c> name, <c>deploy_test</c>), not its display name.</param>
/// <param name="RunTag">The tag a deploy stage puts on its run (<c>Test</c>); null: the pipelines' latest runs are read.</param>
/// <param name="Source">Whether it deploys version tags or a branch; tags when left out.</param>
/// <param name="When">
/// The parameters a run must have had for it to count, as groups of which any one must be met, each in full: one map
/// (<c>{ "deployApi": "true" }</c>, every parameter must match) or a list of maps (<c>[{ "deployApi": "true" },
/// { "deployWeb": "true" }]</c>, "or"). A parameter left out takes its default for the run's pipeline
/// (<see cref="DeploymentSettings.DefaultsFor"/>); null: every run counts.
/// </param>
/// <param name="Runs">How many recent runs to read for it; null: the page's default.</param>
/// <param name="Rollback">
/// Whether Roll back is offered: <c>false</c> never, <c>true</c> even when another target shares its stage; null (left
/// out): offered unless another target shares its stage.
/// </param>
public sealed record DeployTarget(
    string App,
    string Environment,
    IReadOnlyList<int> Pipelines,
    string Stage,
    string? RunTag = null,
    DeploySource Source = DeploySource.Tag,
    [property: JsonConverter(typeof(WhenGroupsConverter))] IReadOnlyList<IReadOnlyDictionary<string, string>>? When = null,
    int? Runs = null,
    bool? Rollback = null)
{
    /// <summary>The target's key, <c>{app}/{environment}</c> (<c>orders-api/Test</c>): unique in a profile, ignoring case.</summary>
    [JsonIgnore]
    public string Key => KeyOf(App, Environment);

    /// <summary>The key of the target of <paramref name="app"/> on <paramref name="environment"/>.</summary>
    public static string KeyOf(string app, string environment) => $"{app}/{environment}";
}

/// <summary>What Deploy queues: one pipeline, its modes and the parts that can be switched.</summary>
/// <param name="Pipeline">The deploy pipeline's id.</param>
/// <param name="Modes">The ways to deploy (<c>Release</c>, <c>Hotfix</c>), each a ref and parameters.</param>
/// <param name="Parts">The parts a run can leave out, each a boolean parameter; a mode with its own <see cref="DeployMode.Parts"/> uses those.</param>
public sealed record DeploySettings(int Pipeline, IReadOnlyList<DeployMode>? Modes = null, IReadOnlyList<DeployPart>? Parts = null)
{
    /// <summary>The parts <paramref name="mode"/> offers: its own list when it has one (also an empty one), else <see cref="Parts"/>.</summary>
    public IReadOnlyList<DeployPart> PartsOf(DeployMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return mode.Parts ?? Parts ?? [];
    }
}

/// <summary>One way to deploy.</summary>
/// <param name="Name">The mode's name in the dialog (<c>Release</c>).</param>
/// <param name="Ref">
/// What the run is queued from: <c>tag</c> (the version chosen in the dialog), <c>branch</c> (a branch chosen in the dialog,
/// one <paramref name="Branches"/> allows), <c>any</c> (either), or a full ref (<c>refs/heads/main</c>: always that one).
/// </param>
/// <param name="Parameters">The template parameters the mode sends (<c>{ "environment": "Release" }</c>).</param>
/// <param name="Environments">The environments a run of this mode deploys to, by name.</param>
/// <param name="Parts">
/// The parts this mode offers, when they differ from the deploy's (the docs part only in the normal mode); null (left
/// out): the deploy's <see cref="DeploySettings.Parts"/>; empty: none.
/// </param>
/// <param name="Branches">
/// The branches a mode with <c>branch</c> or <c>any</c> allows, by short name, <c>*</c> for any text
/// (<c>["main", "feature/*"]</c>, <see cref="BranchPatterns"/>); needed there, and without meaning for any other mode.
/// </param>
/// <param name="DefaultBranch">The branch the dialog starts at, one <paramref name="Branches"/> allows; null: none is chosen at first.</param>
public sealed record DeployMode(
    string Name,
    string Ref,
    IReadOnlyDictionary<string, string>? Parameters = null,
    IReadOnlyList<string>? Environments = null,
    IReadOnlyList<DeployPart>? Parts = null,
    IReadOnlyList<string>? Branches = null,
    string? DefaultBranch = null)
{
    /// <summary>The <see cref="Ref"/> value that means "the version tag chosen in the dialog".</summary>
    public const string TagRef = "tag";

    /// <summary>The <see cref="Ref"/> value that means "a branch chosen in the dialog, of those allowed".</summary>
    public const string BranchRef = "branch";

    /// <summary>The <see cref="Ref"/> value that means "a version tag or an allowed branch, chosen in the dialog".</summary>
    public const string AnyRef = "any";

    /// <summary>Whether the dialog offers version tags.</summary>
    [JsonIgnore]
    public bool OffersVersions => Is(TagRef) || Is(AnyRef);

    /// <summary>Whether the dialog offers branches (those <see cref="Branches"/> allows).</summary>
    [JsonIgnore]
    public bool OffersBranches => Is(BranchRef) || Is(AnyRef);

    /// <summary>Whether the dialog offers the branch <paramref name="name"/> (its short name): never for a mode without branches.</summary>
    public bool AllowsBranch(string? name) => OffersBranches && BranchPatterns.Allows(Branches, name);

    /// <summary>
    /// The short name of the one branch this mode always deploys, when its <see cref="Ref"/> is a branch's full name; null for a mode in
    /// which something is chosen, for a tag, and for a name that no branch can have.
    /// </summary>
    [JsonIgnore]
    public string? OwnBranch => GitRefs.IsBranch(Ref) && GitRefs.Branch(Ref) is var name && BranchPatterns.IsBranchName(name) ? name : null;

    private bool Is(string word) => string.Equals(Ref, word, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A part of a deploy that can be switched on or off: a boolean parameter.</summary>
/// <param name="Parameter">The parameter's name (<c>deployApi</c>).</param>
/// <param name="Label">The part in words (<c>API</c>); the parameter's name when left out.</param>
/// <param name="Default">Whether it starts ticked in the dialog; true when left out.</param>
public sealed record DeployPart(string Parameter, string? Label = null, bool? Default = null);

/// <summary>What Redeploy queues: another run's artifacts deployed again to one environment.</summary>
/// <param name="Pipeline">The redeploy pipeline's id.</param>
/// <param name="EnvironmentParameter">The parameter that names the environment (<c>environment</c>).</param>
/// <param name="SourceRunParameter">The parameter that names the run whose artifacts are deployed (<c>redeployOf</c>).</param>
/// <param name="Parts">The parts a redeploy can leave out.</param>
public sealed record RedeploySettings(
    int Pipeline,
    string EnvironmentParameter,
    string SourceRunParameter,
    IReadOnlyList<DeployPart>? Parts = null);

/// <summary>
/// The profile's <c>versioning</c> section: how versions are tagged and how a sprint maps to one. The Releases page exists
/// only when a connection has it.
/// </summary>
/// <param name="Repository">The repository whose tags are the versions (<c>orders-api</c>).</param>
/// <param name="Tag">The tag pattern, with <c>{major}</c>, <c>{minor}</c> and <c>{patch}</c> once each (<c>v{major}.{minor}.{patch}</c>).</param>
/// <param name="MainBranch">The branch <c>x.y.0</c> is cut from; <c>main</c> when left out.</param>
/// <param name="ReleaseBranch">
/// A version line's release branch, with <c>{major}</c> and <c>{minor}</c> (<c>release/{major}.{minor}</c>), where patches
/// are cut; null: patches are not told apart by branch.
/// </param>
/// <param name="PerSprint">Whether each sprint gets one minor version; false when left out (no sprint→version mapping).</param>
/// <param name="FreezeWindowDays">
/// The days around a sprint's freeze in which its <c>x.y.0</c> tag is looked for, as <c>[before, after]</c>
/// (<c>[-3, 7]</c>, the default).
/// </param>
public sealed record VersioningSettings(
    string Repository,
    string Tag,
    string? MainBranch = null,
    string? ReleaseBranch = null,
    bool? PerSprint = null,
    IReadOnlyList<int>? FreezeWindowDays = null)
{
    /// <summary>The main branch used when <see cref="MainBranch"/> is left out.</summary>
    public const string DefaultMainBranch = "main";

    /// <summary>The freeze window used when <see cref="FreezeWindowDays"/> is left out.</summary>
    public static (int Before, int After) DefaultFreezeWindow => (-3, 7);

    /// <summary>The main branch, or <see cref="DefaultMainBranch"/>.</summary>
    [JsonIgnore]
    public string MainBranchName => string.IsNullOrWhiteSpace(MainBranch) ? DefaultMainBranch : MainBranch;

    /// <summary>The freeze window, or <see cref="DefaultFreezeWindow"/>.</summary>
    [JsonIgnore]
    public (int Before, int After) FreezeWindow =>
        FreezeWindowDays is [var before, var after] ? (before, after) : DefaultFreezeWindow;
}
