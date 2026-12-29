using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Checkouts;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// What the app remembers between starts, stored as <c>settings.json</c> in the data folder. Holds no
/// secret: the personal access token lives only in the OS credential store.
/// </summary>
/// <param name="Theme">The theme chosen in Settings.</param>
/// <param name="Connection">The organisation, project and team, or null before the first connect.</param>
/// <param name="ListPaneWidth">The width the user dragged the list panes to (home, pull requests); null: the default.</param>
/// <param name="AutoComplete">The auto-complete options chosen in Settings; null (an older file): the defaults.</param>
/// <param name="PullRequestViews">The Pull requests page's saved views and last view; null (an older file): none, Mine.</param>
/// <param name="PipelineRuns">The Pipelines page's scope; null (an older file): Everyone.</param>
/// <param name="Sprints">The Sprints page's scope; null (an older file): Everyone.</param>
/// <param name="SidePaneWidth">The width the user dragged the side pane to; null (an older file, or never dragged): the default.</param>
/// <param name="Diff">The diff viewer's mode; null (an older file): unified.</param>
/// <param name="Notifications">The Notifications page's choices; null (an older file): off.</param>
/// <param name="Window">What the close button does; null (an older file): exit.</param>
/// <param name="MergeQueue">The Merge queue page's switch; null (an older file): shown when the profile has a merge queue.</param>
/// <param name="Comments">The pull request pane's comment order; null (an older file): newest first.</param>
/// <param name="LocalCheckouts">The repositories linked to folders on this computer and the editor; null: none.</param>
/// <param name="Pages">The pages and home blocks chosen in Settings › Pages; null (an older file): all on, in the app's order.</param>
/// <param name="Claude">"Send to Claude"'s route and changed prompt texts; null: the defaults.</param>
/// <param name="Access">What the signed-in person may not see here, which is left out; null: nothing (read it with <see cref="AccessSettings.Of"/>).</param>
/// <param name="Wiki">The wiki the Wiki page shows in each project; null (an older file): the project's first.</param>
/// <param name="Updates">Whether the app looks for new versions, and what it knows of them; null (an older file): it looks, once a day.</param>
/// <param name="MoreAccess">What <paramref name="Access"/> says, for each project beside the first; null: nothing.</param>
/// <param name="ShownProject">The project beside the first that the pages of one project show (read it with <see cref="Connection.ShownProject"/>); null: the first.</param>
/// <param name="PagesOfAll">The pages that show all projects together, by their keys; null: none.</param>
/// <param name="Releases">The Releases page's choices; null (an older file): none.</param>
/// <param name="ShowTechnicalDetails">
/// Whether confirm dialogs show the exact request (Settings › General › Advanced); off by default, also in an older file.
/// </param>
public sealed record AppSettings(
    ThemePreference Theme = ThemePreference.System,
    SavedConnection? Connection = null,
    double? ListPaneWidth = null,
    AutoCompleteDefaults? AutoComplete = null,
    PullRequestViewSettings? PullRequestViews = null,
    PipelineRunSettings? PipelineRuns = null,
    SprintsPageSettings? Sprints = null,
    double? SidePaneWidth = null,
    DiffSettings? Diff = null,
    NotificationSettings? Notifications = null,
    WindowSettings? Window = null,
    MergeQueuePageSettings? MergeQueue = null,
    CommentSettings? Comments = null,
    PageLayoutSettings? Pages = null,
    bool ShowTechnicalDetails = false,
    LocalCheckoutSettings? LocalCheckouts = null,
    ClaudeSettings? Claude = null,
    AccessSettings? Access = null,
    WikiPageSettings? Wiki = null,
    UpdateSettings? Updates = null,
    IReadOnlyList<AccessSettings>? MoreAccess = null,
    Guid? ShownProject = null,
    IReadOnlyList<string>? PagesOfAll = null,
    ReleasesPageSettings? Releases = null)
{
    public static AppSettings Default { get; } = new();

    /// <summary>"Send to Claude": the saved settings, else <see cref="ClaudeSettings.Default"/> (the desktop app).</summary>
    [JsonIgnore]
    public ClaudeSettings ClaudeOptions => Claude ?? ClaudeSettings.Default;

    /// <summary>The auto-complete options to use: the saved ones, else <see cref="AutoCompleteDefaults.Default"/>.</summary>
    [JsonIgnore]
    public LocalCheckoutSettings LocalCheckoutOptions => LocalCheckouts ?? LocalCheckoutSettings.Default;

    [JsonIgnore]
    public AutoCompleteDefaults AutoCompleteOptions => AutoComplete ?? AutoCompleteDefaults.Default;

    /// <summary>The Pull requests page's views: the saved ones, else <see cref="PullRequestViewSettings.Default"/>.</summary>
    [JsonIgnore]
    public PullRequestViewSettings PullRequestViewOptions => PullRequestViews ?? PullRequestViewSettings.Default;

    /// <summary>The Pipelines page's settings: the saved ones, else <see cref="PipelineRunSettings.Default"/>.</summary>
    [JsonIgnore]
    public PipelineRunSettings PipelineRunOptions => PipelineRuns ?? PipelineRunSettings.Default;

    /// <summary>The Sprints page's settings: the saved ones, else <see cref="SprintsPageSettings.Default"/>.</summary>
    [JsonIgnore]
    public SprintsPageSettings SprintsOptions => Sprints ?? SprintsPageSettings.Default;

    /// <summary>The diff viewer's settings: the saved ones, else <see cref="DiffSettings.Default"/>.</summary>
    [JsonIgnore]
    public DiffSettings DiffOptions => Diff ?? DiffSettings.Default;

    /// <summary>The notification settings: the saved ones, else <see cref="NotificationSettings.Default"/> (off).</summary>
    [JsonIgnore]
    public NotificationSettings NotificationOptions => Notifications ?? NotificationSettings.Default;

    /// <summary>The window's settings: the saved ones, else <see cref="WindowSettings.Default"/> (the close button exits).</summary>
    [JsonIgnore]
    public WindowSettings WindowOptions => Window ?? WindowSettings.Default;

    /// <summary>The Merge queue page's settings: the saved ones, else <see cref="MergeQueuePageSettings.Default"/> (shown).</summary>
    [JsonIgnore]
    public MergeQueuePageSettings MergeQueueOptions => MergeQueue ?? MergeQueuePageSettings.Default;

    /// <summary>The Wiki page's settings: the saved ones, else <see cref="WikiPageSettings.Default"/> (the project's first wiki).</summary>
    [JsonIgnore]
    public WikiPageSettings WikiOptions => Wiki ?? WikiPageSettings.Default;

    /// <summary>The comment settings: the saved ones, else <see cref="CommentSettings.Default"/> (newest first).</summary>
    [JsonIgnore]
    public CommentSettings CommentOptions => Comments ?? CommentSettings.Default;

    /// <summary>The pages and home blocks: the saved choice, else <see cref="PageLayoutSettings.Default"/> (all on).</summary>
    [JsonIgnore]
    public PageLayoutSettings PageOptions => Pages ?? PageLayoutSettings.Default;
}

/// <summary>The connection saved by Connect. The token is not here (see <c>ISecretStore</c>).</summary>
/// <param name="OrganizationUrl">The organisation URL, as <c>AdoOrganization</c> normalised it.</param>
/// <param name="Project">The project name.</param>
/// <param name="ProjectId">The project id.</param>
/// <param name="Team">The team name.</param>
/// <param name="TeamId">The team id.</param>
/// <param name="SignedInAs">The display name the last check returned, shown until the next check answers.</param>
/// <param name="UserId">The signed-in user's identity id from the last check (votes, "needs my review").</param>
/// <param name="MergeQueue">The merge queue section of the profile imported on Connect, if any.</param>
/// <param name="PullRequests">The pull request section of the profile imported on Connect, if any.</param>
/// <param name="Release">The release section of the profile imported on Connect, if any.</param>
/// <param name="UserDescriptor">
/// The signed-in user's subject descriptor from the last check (their picture on home); absent in files written before.
/// </param>
/// <param name="Environments">The environments of the profile imported on Connect, if any; absent in files written before.</param>
/// <param name="Deployments">The deployments section of the profile imported on Connect, if any; absent in files written before.</param>
/// <param name="Versioning">The versioning section of the profile imported on Connect, if any; absent in files written before.</param>
/// <param name="ProfileDocument">
/// The profile's whole text as imported or last applied in Settings › Team profile (its comments, its order and what the
/// connection does not use, such as its name and repositories), so the profile editor and Export start from it; absent
/// in files written before, and without a profile. The sections above stay what the app reads.
/// </param>
/// <param name="MoreProjects">
/// The organisation's other projects the app works with (<see cref="SavedProject"/>); null with one project, and in files
/// written before. A version from before it reads the file as if it were not there, and leaves it out when it writes.
/// </param>
/// <param name="SignIn">
/// How the app signs in when it is not with an access token; null: with one, as in files written before. A version from
/// before it finds no token, asks to connect again, and leaves it out when it writes.
/// </param>
/// <remarks>
/// The profile's sections stay flat in <c>settings.json</c> (<c>mergeQueue</c>, <c>pullRequests</c>, <c>release</c>,
/// <c>environments</c>, <c>deployments</c>, <c>versioning</c> next to the project), as before they were one record in code; <see cref="Profile"/> reads them as one.
/// </remarks>
public sealed record SavedConnection(
    string OrganizationUrl,
    string Project,
    Guid ProjectId,
    string Team,
    Guid TeamId,
    string? SignedInAs,
    Guid? UserId = null,
    MergeQueueSettings? MergeQueue = null,
    PullRequestSettings? PullRequests = null,
    ReleaseRhythm? Release = null,
    string? UserDescriptor = null,
    IReadOnlyList<EnvironmentSettings>? Environments = null,
    DeploymentSettings? Deployments = null,
    VersioningSettings? Versioning = null,
    string? ProfileDocument = null,
    [property: JsonConverter(typeof(MoreProjectsConverter))] IReadOnlyList<SavedProject>? MoreProjects = null,
    [property: JsonConverter(typeof(SavedSignInConverter))] SavedSignIn? SignIn = null)
{
    /// <summary>The imported profile's sections as one record.</summary>
    [JsonIgnore]
    public ConnectionProfile Profile => new(MergeQueue, PullRequests, Release, Environments, Deployments, Versioning);

    /// <summary>A saved connection with <paramref name="profile"/>'s sections.</summary>
    public static SavedConnection Create(
        string organizationUrl,
        string project,
        Guid projectId,
        string team,
        Guid teamId,
        string? signedInAs,
        Guid? userId,
        ConnectionProfile? profile,
        string? userDescriptor = null,
        string? profileDocument = null) =>
        new(
            organizationUrl,
            project,
            projectId,
            team,
            teamId,
            signedInAs,
            userId,
            profile?.MergeQueue,
            profile?.PullRequests,
            profile?.Release,
            userDescriptor,
            profile?.Environments,
            profile?.Deployments,
            profile?.Versioning,
            profileDocument);
}

/// <summary>
/// Another project of the saved connection's organisation, with what the connection keeps of the first one. It names no
/// organisation, person or token: those are the connection's. The profile's sections are flat, as in <see cref="SavedConnection"/>.
/// </summary>
/// <param name="Project">The project name.</param>
/// <param name="ProjectId">The project id.</param>
/// <param name="Team">The team name.</param>
/// <param name="TeamId">The team id.</param>
/// <param name="Follow">How much of it the app shows.</param>
/// <param name="MergeQueue">The merge queue section of its profile, if any.</param>
/// <param name="PullRequests">The pull request section of its profile, if any.</param>
/// <param name="Release">The release section of its profile, if any.</param>
/// <param name="Environments">The environments of its profile, if any.</param>
/// <param name="Deployments">The deployments section of its profile, if any.</param>
/// <param name="Versioning">The versioning section of its profile, if any.</param>
/// <param name="ProfileDocument">Its profile's whole text, if any.</param>
public sealed record SavedProject(
    string Project,
    Guid ProjectId,
    string Team,
    Guid TeamId,
    [property: JsonConverter(typeof(ProjectFollowConverter))] ProjectFollow Follow = ProjectFollow.Everything,
    MergeQueueSettings? MergeQueue = null,
    PullRequestSettings? PullRequests = null,
    ReleaseRhythm? Release = null,
    IReadOnlyList<EnvironmentSettings>? Environments = null,
    DeploymentSettings? Deployments = null,
    VersioningSettings? Versioning = null,
    string? ProfileDocument = null)
{
    /// <summary>Its profile's sections as one record.</summary>
    [JsonIgnore]
    public ConnectionProfile Profile => new(MergeQueue, PullRequests, Release, Environments, Deployments, Versioning);

    /// <summary>A saved project with <paramref name="profile"/>'s sections.</summary>
    public static SavedProject Create(
        string project, Guid projectId, string team, Guid teamId, ProjectFollow follow, ConnectionProfile? profile, string? profileDocument = null) =>
        new(
            project, projectId, team, teamId, follow,
            profile?.MergeQueue, profile?.PullRequests, profile?.Release, profile?.Environments, profile?.Deployments, profile?.Versioning,
            profileDocument);
}
