using System.Globalization;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>A section of the profile as Settings › Team profile lists it.</summary>
public enum ProfileSection
{
    /// <summary>The profile's name, and the connection's organisation, project and team.</summary>
    General,

    Environments,

    Release,

    MergeQueue,

    PullRequests,

    Deployments,

    Versioning,

    Repositories,

    Pipelines,

    /// <summary>Properties this version does not read, kept and exported as they are.</summary>
    Other,
}

/// <summary>One row of Settings › Team profile: a section, what is set in it, and its Edit… and "?".</summary>
/// <param name="Section">The section.</param>
/// <param name="Title">Its title.</param>
/// <param name="Text">What is set, as people say it, or "Not set" and what is missing without it.</param>
/// <param name="Error">The section's first problem, or null.</param>
/// <param name="Note">A few words after the title, or null.</param>
public sealed record ProfileSectionSummary(ProfileSection Section, string Title, string Text, string? Error, string? Note = null)
{
    /// <summary>What is allowed but unsafe about the section (<see cref="ConnectionProfile.NoProductionWarning"/>), or null.</summary>
    public string? Warning { get; init; }

    /// <summary>The "?"'s tooltip: <c>Help: Deploy targets and deploying</c>.</summary>
    public string HelpToolTip => ProfileSections.HelpToolTipOf(Section);
}

/// <summary>A card of the summary: its heading and its sections.</summary>
public sealed record ProfileSectionGroup(string Title, IReadOnlyList<ProfileSectionSummary> Sections);

/// <summary>The summary: the profile itself (its name, and whom it is for), and the cards under it.</summary>
public sealed record ProfileSummary(ProfileSectionSummary General, IReadOnlyList<ProfileSectionGroup> Groups);

/// <summary>The summary of a draft, worked out from its tree and the profile it reads as; no Avalonia types.</summary>
public static class ProfileSections
{
    /// <summary>The sections that have a form in this step.</summary>
    public static IReadOnlyList<ProfileSection> WithForms { get; } =
        [ProfileSection.Environments, ProfileSection.MergeQueue, ProfileSection.PullRequests, ProfileSection.Deployments, ProfileSection.Versioning];

    /// <summary>
    /// The help topic that explains a section (the Help slice's ids): environments and deployments (<c>deploy-targets</c>) and
    /// the merge queue (<c>merge-queue</c>) have their own, and the profile's (<c>team-profile</c>) says what each of the
    /// others is for.
    /// </summary>
    public static string HelpTopicOf(ProfileSection section) => section switch
    {
        ProfileSection.Environments or ProfileSection.Deployments => HelpTopics.DeployTargetsId,
        ProfileSection.MergeQueue => HelpTopics.MergeQueueId,
        ProfileSection.General or ProfileSection.Release or ProfileSection.PullRequests or ProfileSection.Versioning
            or ProfileSection.Repositories or ProfileSection.Pipelines or ProfileSection.Other => HelpTopics.TeamProfileId,
    };

    /// <summary>The "?"'s tooltip (<c>Help: Deploy targets and deploying</c>).</summary>
    public static string HelpToolTipOf(ProfileSection section) =>
        HelpFeature.CommandPrefix + HelpTopics.Find(HelpTopicOf(section))!.Title;

    /// <summary>The file's property of a section (<c>mergeQueue</c>), or empty for the general and other blocks.</summary>
    public static string Key(ProfileSection section) => section switch
    {
        ProfileSection.Environments => "environments",
        ProfileSection.Release => "release",
        ProfileSection.MergeQueue => "mergeQueue",
        ProfileSection.PullRequests => "pullRequests",
        ProfileSection.Deployments => "deployments",
        ProfileSection.Versioning => "versioning",
        ProfileSection.Repositories => "repositories",
        ProfileSection.Pipelines => "pipelines",
        ProfileSection.General or ProfileSection.Other => string.Empty,
    };

    /// <summary>The section's name in <c>--action profile:edit:&lt;name&gt;</c> (<c>merge-queue</c>).</summary>
    public static string Name(ProfileSection section) => section switch
    {
        ProfileSection.MergeQueue => "merge-queue",
        ProfileSection.PullRequests => "pull-requests",
        ProfileSection.General or ProfileSection.Environments or ProfileSection.Release or ProfileSection.Deployments
            or ProfileSection.Versioning or ProfileSection.Repositories or ProfileSection.Pipelines or ProfileSection.Other => section.ToString().ToLowerInvariant(),
    };

    /// <summary>The section named <paramref name="name"/> (as <see cref="Name"/> writes it, or its file property), or null.</summary>
    public static ProfileSection? Parse(string name) =>
        Enum.GetValues<ProfileSection>().Cast<ProfileSection?>().FirstOrDefault(s =>
            string.Equals(Name(s!.Value), name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Key(s.Value), name, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] _read =
    [
        "name", ProfileDocument.OrganizationUrlKey, ProfileDocument.ProjectKey, ProfileDocument.TeamKey, "repositories", "pipelines",
        "environments", "release", "mergeQueue", "pullRequests", "deployments", "versioning",
    ];

    private const string Unknown = "Cannot be shown until the problem in the profile is fixed";

    /// <summary>The summary of <paramref name="draft"/>; the card for what the app does not read only when there is such.</summary>
    public static ProfileSummary Describe(ProfileDraft draft, string organization, string project, string team)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var profile = draft.Profile;
        ProfileSectionSummary Row(ProfileSection section, string title, Func<Profile, string> text, string? note = null) => new(
            section, title, profile is null ? Unknown : text(profile),
            draft.FirstUnder(Key(section)) is { Path.Length: > 0 } problem ? problem.Message : null, note);

        var general = new ProfileSectionSummary(
            ProfileSection.General,
            string.IsNullOrWhiteSpace(profile?.Name) ? "No name" : profile.Name,
            $"For {organization} · {project} · {team}",
            draft.Problems.FirstOrDefault(p => p.Path is "" or ProfileDocument.OrganizationUrlKey or ProfileDocument.ProjectKey or ProfileDocument.TeamKey or "name")?.Message);
        const string notUsed = "not used yet";
        var groups = new List<ProfileSectionGroup>
        {
            new("Work",
            [
                Row(ProfileSection.Release, "Release rhythm", p => Release(p.Release)),
                Row(ProfileSection.MergeQueue, "Merge queue", p => MergeQueue(p.MergeQueue)),
                Row(ProfileSection.PullRequests, "Pull request defaults", p => PullRequests(p.PullRequests?.DefaultMergeStrategy)),
            ]),
            new("Deploying",
            [
                Row(ProfileSection.Environments, "Environments", p => Environments(p.ConnectionProfile)) with { Warning = profile?.ConnectionProfile.NoProductionWarning },
                Row(ProfileSection.Deployments, "Deployments", Deployments),
                Row(ProfileSection.Versioning, "Versioning", p => Versioning(p.Versioning)),
            ]),
            new("Lists",
            [
                Row(ProfileSection.Repositories, "Watched repositories", p => List(p.Repositories), notUsed),
                Row(ProfileSection.Pipelines, "Watched pipelines", p => List(p.Pipelines?.Select(PipelineName).ToList()), notUsed),
            ]),
        };
        var others = draft.Root?.Select(p => p.Key).Where(k => !_read.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList() ?? [];
        if (others.Count > 0)
        {
            groups.Add(new("Other", [new(ProfileSection.Other, "Not read by this version", $"{WordText.Join(others)}: kept, and exported as {(others.Count == 1 ? "it is" : "they are")}", null)]));
        }

        return new(general, groups);
    }

    private static string Environments(ConnectionProfile profile) => profile.EnvironmentList.Count == 0
        ? "Not set: environments have no order, work items no environment badges, and nothing counts as production"
        : WordText.Join([.. profile.EnvironmentList.Select(e => e.Production ? $"{e.Name} (production)" : e.Name)]);

    private static string Release(ReleaseRhythm? release)
    {
        if (release is null)
        {
            return "Not set: a sprint shows its days left but no phase, and the Releases page no freeze or production day";
        }

        var releasing = $"a sprint counts as releasing for {WordText.Count(release.ReleasingDays ?? ConnectionProfile.DefaultReleasingDays, "day")} after it ends";
        var days = new List<string>();
        if (release.FreezeFallback is { } freeze)
        {
            days.Add($"Freeze on {FreezeDay(freeze)}");
        }

        if (release.ProdDay is { } prod)
        {
            days.Add($"{(days.Count == 0 ? "In" : "in")} production the {WordText.Capital(prod.ToLowerInvariant())} after it");
        }

        return days.Count == 0 ? WordText.Capital(releasing) : $"{WordText.Capital(releasing)}. {WordText.Join(days)}";
    }

    // "monday-of-last-week" as a person says it; a value the reader refuses stays as it is, beside its problem.
    private static string FreezeDay(string freeze) =>
        freeze.EndsWith("-of-last-week", StringComparison.OrdinalIgnoreCase)
            ? $"the {WordText.Capital(freeze[..^"-of-last-week".Length].ToLowerInvariant())} of its last week"
            : freeze;

    private static string MergeQueue(MergeQueueSettings? queue) => queue is null
        ? "Not set: no Merge queue page, and pull requests do not say where they are in a queue"
        : (queue.DescribesStatuses
            ? $"The place in the queue is read from the status {queue.StatusContext}"
            : $"The status {queue.StatusContext} shows as posted, without a place: what its texts mean is not described")
            + (string.IsNullOrWhiteSpace(queue.PriorityLabel) ? string.Empty : $", and the tag {queue.PriorityLabel} gives priority");

    private static string PullRequests(PullRequestMergeStrategy? strategy) =>
        strategy is { } set and not PullRequestMergeStrategy.Unknown
            ? $"Set auto-complete uses {ConnectionProfileText.Describe(set)} when nothing else decides it"
            : "Not set: Set auto-complete asks how to merge when nothing else decides it";

    private static string Deployments(Profile profile)
    {
        if (profile.Deployments is not { } deployments)
        {
            return "Not set: no Deployments page, so no Deploy, Redeploy or Roll back";
        }

        var ways = new List<string>();
        if (deployments.Deploy is { } deploy)
        {
            ways.Add($"Deploy runs {PipelineName(profile, deploy.Pipeline)} in {WordText.Count(deploy.Modes?.Count ?? 0, "mode")}");
        }

        if (deployments.Redeploy is { } redeploy)
        {
            ways.Add($"Redeploy runs {PipelineName(profile, redeploy.Pipeline)}");
        }

        var targets = profile.ConnectionProfile.HasDeployments ? WordText.Capital(ConnectionProfileText.Deployments(profile.ConnectionProfile)) : "No targets";
        return ways.Count == 0 ? targets : $"{targets}. {WordText.Join(ways)}";
    }

    private static string Versioning(VersioningSettings? versioning)
    {
        if (versioning is null)
        {
            return "Not set: no Releases page";
        }

        var parts = new List<string> { $"Tags like {Example(versioning.Tag)} in {versioning.Repository}" };
        if (!string.IsNullOrWhiteSpace(versioning.ReleaseBranch))
        {
            parts.Add($"release branches like {Example(versioning.ReleaseBranch)}");
        }

        if (versioning.PerSprint == true)
        {
            parts.Add("a new minor version each sprint");
        }

        return string.Join(", ", parts);
    }

    // A pattern as one of the names it reads: "v{major}.{minor}.{patch}" is "v2.8.0".
    private static string Example(string? pattern) => (pattern ?? string.Empty)
        .Replace("{major}", "2", StringComparison.Ordinal)
        .Replace("{minor}", "8", StringComparison.Ordinal)
        .Replace("{patch}", "0", StringComparison.Ordinal);

    private static string List(IReadOnlyList<string>? names) => names is not { Count: > 0 } ? "Not set: nothing is missing without it" : WordText.Join(names);

    private static string PipelineName(ProfilePipeline pipeline) =>
        pipeline.Name is { Length: > 0 } name ? name : $"pipeline {pipeline.Id.ToString(CultureInfo.InvariantCulture)}";

    // The profile may name the pipeline in its list; else its id is all there is.
    private static string PipelineName(Profile profile, int id) =>
        PipelineName(profile.Pipelines?.FirstOrDefault(p => p.Id == id) ?? new ProfilePipeline(id, null));

    /// <summary>The line a section starts on in <paramref name="text"/>, for the JSON view's caret; null when it has none.</summary>
    public static int? LineOf(string text, ProfileSection section) =>
        Key(section) is { Length: > 0 } key ? ProfileLines.Read(text).LineOf(key) : null;
}
