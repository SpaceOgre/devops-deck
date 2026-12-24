using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// A team's setup, read from a <c>*.profile.json</c> file so teammates share it: where to connect, what to
/// watch, and optional sections that switch on tailored features. Only <see cref="OrganizationUrl"/> is required.
/// This is the file's shape; <see cref="ConnectionProfile"/> is what the connection keeps of it.
/// </summary>
/// <param name="Name">A name for the profile, shown when it is imported.</param>
/// <param name="OrganizationUrl">The organisation URL, either form.</param>
/// <param name="Project">The project name.</param>
/// <param name="Team">The team name.</param>
/// <param name="Repositories">Repository names to watch.</param>
/// <param name="Pipelines">Pipelines to watch.</param>
/// <param name="Environments">
/// Deployment environments, in promotion order: name, colour, work item field and <c>production</c>. The older form,
/// where each entry also names its deploy pipeline, stage and run tag, still reads (see <see cref="ConnectionProfile"/>).
/// </param>
/// <param name="Release">The release rhythm.</param>
/// <param name="MergeQueue">The merge queue's status and label.</param>
/// <param name="PullRequests">Pull request defaults, such as the merge strategy auto-complete uses.</param>
/// <param name="Deployments">What deploys where, and what Deploy and Redeploy send: the Deployments page needs it.</param>
/// <param name="Versioning">How versions are tagged and how a sprint maps to one: the Releases page needs it.</param>
/// <remarks>
/// The older sections <c>workItemFields</c> and <c>deployParameters</c> are no longer read (the fields moved onto each
/// environment, the parameters into <c>deployments.deploy</c> and <c>deployments.redeploy</c>); a file that has them still
/// reads, as unknown properties are ignored.
/// </remarks>
public sealed record Profile(
    string? Name,
    string? OrganizationUrl,
    string? Project,
    string? Team,
    IReadOnlyList<string>? Repositories,
    IReadOnlyList<ProfilePipeline>? Pipelines,
    IReadOnlyList<ProfileEnvironment>? Environments,
    ReleaseRhythm? Release,
    MergeQueueSettings? MergeQueue,
    PullRequestSettings? PullRequests = null,
    DeploymentSettings? Deployments = null,
    VersioningSettings? Versioning = null)
{
    /// <summary>
    /// The sections the connection keeps once the profile is imported. Environments keep only their name, colour, field
    /// and production flag; an environment in the older form becomes one deploy target (app: the profile's name) when the
    /// profile has no <c>deployments</c> section, and is otherwise only an environment. An environment is production when
    /// it says so, else when no environment says either way and <c>release.productionEnvironment</c> names it.
    /// </summary>
    public ConnectionProfile ConnectionProfile => new(
        MergeQueue,
        PullRequests,
        Release,
        KeptEnvironments(),
        Deployments ?? OlderTargets(),
        Versioning);

    private IReadOnlyList<EnvironmentSettings>? KeptEnvironments()
    {
        if (Environments is not { Count: > 0 } environments)
        {
            return null;
        }

        var anySays = environments.Any(e => e.Production is not null);
        var named = Release?.ProductionEnvironment;
        return
        [
            .. environments.Select(e => new EnvironmentSettings(
                e.Name ?? string.Empty,
                e.Colour,
                e.WorkItemField,
                e.Production ?? (!anySays && named is not null && string.Equals(named, e.Name, StringComparison.OrdinalIgnoreCase)))),
        ];
    }

    private DeploymentSettings? OlderTargets()
    {
        var older = (Environments ?? []).Where(e => e.IsOlderForm).ToList();
        if (older.Count == 0)
        {
            return null;
        }

        var app = !string.IsNullOrWhiteSpace(Name) ? Name : Project ?? "App";
        return new DeploymentSettings(
        [
            .. older.Select(e => new DeployTarget(app, e.Name ?? string.Empty, [e.PipelineId!.Value], e.StageIdentifier ?? string.Empty, e.RunTag)),
        ]);
    }
}

/// <summary>A pipeline to watch.</summary>
/// <param name="Id">The pipeline (definition) id.</param>
/// <param name="Name">A name to show; the pipeline's own name when left out.</param>
public sealed record ProfilePipeline(int Id, string? Name);

/// <summary>A deployment environment as the file writes it.</summary>
/// <param name="Name">The environment's name (<c>Test</c>, <c>Prod</c>); targets and modes name it.</param>
/// <param name="Colour">The badge colour as <c>#RRGGBB</c>; a neutral badge when left out.</param>
/// <param name="WorkItemField">
/// The work item field a deploy step writes when the environment gets an item (<c>Custom.OnTest</c>): the rows'
/// environment badges read it. Left out: no badge, the work item pane works it out on selection.
/// </param>
/// <param name="Production">Whether it is a production environment (the deploy dialogs' stricter confirmation).</param>
/// <param name="PipelineId">Older form: the deploy pipeline's id.</param>
/// <param name="StageIdentifier">Older form: the stage that deploys, such as <c>deploy_test</c>.</param>
/// <param name="RunTag">Older form: the tag on runs that deployed here.</param>
public sealed record ProfileEnvironment(
    string? Name,
    string? Colour = null,
    string? WorkItemField = null,
    bool? Production = null,
    int? PipelineId = null,
    string? StageIdentifier = null,
    string? RunTag = null)
{
    /// <summary>Whether the entry is in the older form, naming its pipeline and stage.</summary>
    public bool IsOlderForm => PipelineId is not null || StageIdentifier is not null;
}

/// <summary>How sprints turn into releases. Without this section no sprint has a phase.</summary>
/// <param name="SprintWeeks">Older: how many weeks a normal sprint lasts. Read, not used (the dates decide).</param>
/// <param name="TestWeeks">Older: how many of those weeks are for test. Read, not used.</param>
/// <param name="ReleasingDays">How many days after its end a sprint still shows as releasing; 3 when left out.</param>
/// <param name="ProductionEnvironment">
/// Older: the production environment's name; marks that environment production when none says either way.
/// </param>
/// <param name="FreezeFallback">
/// When a sprint's code freeze is if no next sprint starts inside it: <c>{weekday}-of-last-week</c>
/// (<c>monday-of-last-week</c>). The Releases page reads it.
/// </param>
/// <param name="ProdDay">
/// The weekday a sprint is expected in production: the first one after its last day (<c>monday</c>). The Releases page
/// reads it.
/// </param>
public sealed record ReleaseRhythm(
    int? SprintWeeks,
    int? TestWeeks,
    int? ReleasingDays,
    string? ProductionEnvironment,
    string? FreezeFallback = null,
    string? ProdDay = null);

/// <summary>Pull request defaults.</summary>
/// <param name="DefaultMergeStrategy">
/// The merge strategy "Set auto-complete" sends when neither the pull request nor its target branch's merge
/// strategy policy decides it: <c>squash</c>, <c>noFastForward</c>, <c>rebase</c> or <c>rebaseMerge</c>. It asks when left out.
/// </param>
public sealed record PullRequestSettings(PullRequestMergeStrategy? DefaultMergeStrategy);
