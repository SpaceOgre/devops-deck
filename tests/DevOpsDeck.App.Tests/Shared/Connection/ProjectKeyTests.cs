using System.Reflection;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// <see cref="ProjectKey"/>: every key stored for a project says which project, and reads as it did in the versions before,
/// so an update finds what they stored.
/// </summary>
public sealed partial class ProjectKeyTests
{
    private const string Id = "5a3c1e00000040008000000000000101";
    private const string TeamId = "5a3c1e00000040008000000000000201";

    // Lines that use a key made of the organisation alone, by file. Everything else that is stored is a project's. The list
    // only shrinks: something new is stored under ProjectKey, or with a source key of it beside the organisation.
    private static readonly Dictionary<string, int> _organisationOnly = new()
    {
        ["src/DevOpsDeck.App/Features/MergeQueue/MergeQueueDetailViewModel.cs"] = 1, // comment drafts
        ["src/DevOpsDeck.App/Features/MergeQueue/MergeQueuePanel.cs"] = 1, // comment drafts
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestDetailViewModel.cs"] = 2, // viewed marks, by repository
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestItemTab.cs"] = 1, // comment drafts
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestPanel.cs"] = 2, // comment drafts
        ["src/DevOpsDeck.App/Features/Settings/ConnectionSettingsViewModel.cs"] = 1, // comment drafts
        ["src/DevOpsDeck.App/Features/Wiki/WikiBoard.cs"] = 1, // wiki texts, which name their project
        ["src/DevOpsDeck.App/Features/Wiki/WikiEditing.cs"] = 1, // the same
        ["src/DevOpsDeck.App/Features/Wiki/WikiEditor.cs"] = 1, // the same
        ["src/DevOpsDeck.App/Features/Wiki/WikiPageItemTab.cs"] = 1, // the same
        ["src/DevOpsDeck.App/Features/Wiki/WikiPageViewModel.cs"] = 1, // the same
        ["src/DevOpsDeck.App/Shared/Access/AccessKeeper.cs"] = 1, // what is refused
        ["src/DevOpsDeck.App/Shared/Checkouts/CheckoutService.cs"] = 2, // local folders, by repository
        ["src/DevOpsDeck.App/Shared/Connection/ConnectionService.cs"] = 2, // Clear stored lists, ending a project's reads
        ["src/DevOpsDeck.App/Shared/Connection/TokenAccess.cs"] = 8, // the token is the organisation's
        ["src/DevOpsDeck.App/Shared/People/AvatarSource.cs"] = 2, // people are the organisation's
        ["src/DevOpsDeck.App/Shell/NotificationService.cs"] = 6, // toasts
        ["src/DevOpsDeck.Core/Shared/Settings/PipelineRunSettings.cs"] = 2, // hidden runs, which name their project beside it
    };

    // Keys that no function makes from a connection where they are used: a constant is the same for every project, and a
    // variable hides where it came from. The list only shrinks.
    private static readonly string[] _otherKeys =
    [
        "src/DevOpsDeck.App/Shared/Connection/TokenAccess.cs: CheckKey", // the token is the organisation's
        "src/DevOpsDeck.App/Shared/Connection/TokenAccess.cs: SourceKey", // the same; each write names its project
        "src/DevOpsDeck.Core/Features/WorkItems/WorkItemStatesCache.cs: key", // its own SourceKey(connection, type)
        "src/DevOpsDeck.Core/Shared/Sync/DailyList.cs: sourceKey", // given by the lists, from their SourceKey(connection)
        "src/DevOpsDeck.Core/Shared/Sync/SyncSource.cs: _options.Key", // the options' key, checked where they are made
    ];

    // Files that write a project's or team's id for something that is not a key.
    private static readonly string[] _idsElsewhere =
    [
        "src/DevOpsDeck.App/Features/WorkItems/WorkItemDetailViewModel.cs", // a link to another project's pull request
        "src/DevOpsDeck.App/Features/WorkItems/WorkItemEnvironmentsRule.cs", // an address
        "src/DevOpsDeck.App/Shared/Connection/TokenAccess.cs", // addresses, and the project inside the organisation's value
        "src/DevOpsDeck.App/Shared/Drafts/WikiDraft.cs", // the name of a wiki text's file, in its organisation's folder
        "src/DevOpsDeck.App/Shell/Fixtures/FixtureProjects.cs", // addresses
        "src/DevOpsDeck.Core/Shared/Connection/ActiveConnection.cs", // an address
    ];

    [Test]
    public async Task The_stored_keys_read_as_they_always_did()
    {
        using var fixtures = new DefaultFixtures();
        var c = fixtures.Connection;
        string[] keys =
        [
            c.Key.ToString(),
            c.Key.Team(c.TeamId),
            LoadPullRequests.CreatedByMeKey(c),
            LoadPullRequests.ReviewingKey(c),
            LoadPullRequests.AllActiveKey(c),
            LoadPullRequests.AbandonedKey(c, wholeProject: false),
            LoadPullRequests.AbandonedKey(c, wholeProject: true),
            LoadPullRequests.MergeQueueKey(c),
            RepositoryDefaultBranches.SourceKey(c),
            LoadPipelineRuns.SourceKey(c),
            LoadProjectPipelineRuns.SourceKey(c),
            PipelineDefinitions.SourceKey(c),
            LoadPipelineSummaries.SourceKey(c),
            LoadApprovals.SourceKey(c),
            LoadDeployments.SourceKey(c),
            LoadVersionTags.SourceKey(c),
            LoadWorkItems.SourceKey(c),
            LoadWorkItems.TeamSourceKey(c),
            LoadBacklog.SourceKey(c),
            LoadBacklog.SourceKey(c, "Custom.Level"),
            WorkItemStatesCache.SourceKey(c, "User Story"),
        ];

        await Assert.That(string.Join('\n', keys)).IsEqualTo(string.Join('\n',
            $"https://dev.azure.com/fabrikam-sample/|{Id}",
            $"https://dev.azure.com/fabrikam-sample/|{Id}|{TeamId}",
            $"git/pullrequests/v2/created-by-me/{Id}",
            $"git/pullrequests/v2/reviewing/{Id}",
            $"git/pullrequests/active/{Id}",
            $"git/pullrequests/abandoned/mine/{Id}",
            $"git/pullrequests/abandoned/project/{Id}",
            $"git/pullrequests/v2/merge-queue/{Id}",
            $"git/repositories/{Id}",
            $"build/runs/mine/{Id}",
            $"build/runs/project/{Id}",
            $"build/definitions/{Id}",
            $"build/definitions/latest/{Id}",
            $"pipelines/approvals/pending/{Id}",
            $"deployments/{Id}",
            $"git/version-tags/{Id}/{c.Profile.Versioning!.Repository.ToLowerInvariant()}",
            $"wit/my-work-items/{Id}/{TeamId}",
            $"wit/team-work-items/{Id}/{TeamId}",
            $"work/backlog/{Id}/{TeamId}",
            $"work/backlog/{Id}/{TeamId}/Custom.Level",
            $"wit/states/{Id}/USER STORY"));
    }

    [Test]
    public async Task A_list_without_its_repository_keeps_the_key_it_had()
    {
        using var fixtures = new DefaultFixtures(profile: p => p with { Versioning = null });

        await Assert.That(LoadVersionTags.SourceKey(fixtures.Connection)).IsEqualTo($"git/version-tags/{Id}/");
    }

    /// <summary>Found in the compiled code, so a list added later is checked without being named here.</summary>
    [Test]
    public async Task Every_function_that_makes_a_connections_key_gives_two_projects_two_keys()
    {
        using var first = new DefaultFixtures();
        var c = first.Connection;
        var other = new ActiveConnection(c.Session, c.Project, Guid.Parse("5a3c1e00-0000-4000-8000-000000000112"), c.Team, c.TeamId, c.Profile);
        var makers = AppSources.Assemblies.SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(m => m.ReturnType == typeof(string) && m.Name.EndsWith("Key", StringComparison.Ordinal)
                && m.GetParameters() is [{ } p, ..] && p.ParameterType == typeof(ActiveConnection))
            .ToList();

        List<string> wrong = [];
        foreach (var maker in makers)
        {
            string Make(ActiveConnection connection) => (string)maker.Invoke(null, [connection, .. maker.GetParameters().Skip(1).Select(Sample)])!;
            // TokenAccess writes the id with its dashes, inside a value of the organisation's.
            if (!Make(c).Replace("-", string.Empty, StringComparison.Ordinal).Contains(Id, StringComparison.Ordinal) || Make(c) == Make(other))
            {
                wrong.Add($"{maker.DeclaringType!.Name}.{maker.Name}: {Make(c)}");
            }
        }

        // As many as the test above names, the backlog's level and the project's and team's own keys apart.
        await Assert.That(makers.Count).IsGreaterThanOrEqualTo(17);
        foreach (var maker in makers.Where(m => m.DeclaringType != typeof(TokenAccess) && m.DeclaringType != typeof(ProjectKey)))
        {
            // What one project's removal deletes: its own, whatever comes after its id, and nothing of the other's.
            var key = (string)maker.Invoke(null, [c, .. maker.GetParameters().Skip(1).Select(Sample)])!;
            if (key.Contains('|', StringComparison.Ordinal))
            {
                continue;
            }

            await Assert.That(c.Key.Owns(key)).IsTrue().Because(key);
            await Assert.That(other.Key.Owns(key)).IsFalse().Because(key);
        }

        await Assert.That(string.Join('\n', wrong)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_projects_own_id_decides_whose_a_key_is_and_not_one_that_comes_after_it()
    {
        var project = new ProjectKey("https://dev.azure.com/fabrikam-sample/", Guid.Parse(Id));
        var team = new ProjectKey(project.Organisation, Guid.Parse(TeamId));

        await Assert.That(project.Owns(project.TeamSource("work/backlog", Guid.Parse(TeamId), "Custom.Level"))).IsTrue();
        await Assert.That(team.Owns(project.TeamSource("work/backlog", Guid.Parse(TeamId)))).IsFalse();
        await Assert.That(team.Owns(project.Source("git/version-tags", TeamId))).IsFalse();
        await Assert.That(project.Owns(TokenAccess.SourceKey)).IsFalse();
        await Assert.That(project.Owns(TokenAccess.CheckKey)).IsFalse();
    }

    [Test]
    public async Task Only_ProjectKey_writes_a_projects_id_into_a_key()
    {
        var found = Sources().Where(f => !f.Path.EndsWith("/ProjectKey.cs", StringComparison.Ordinal))
            .Where(f => f.Text.Split('\n').Any(l => !IsComment(l) && IdInText().IsMatch(l)))
            .Select(f => f.Path)
            .Order(StringComparer.Ordinal);

        await Assert.That(string.Join('\n', found)).IsEqualTo(string.Join('\n', _idsElsewhere)).Because("a stored key is built by ActiveConnection.Key");
    }

    /// <summary>A sync source or a stored value whose key is written on the spot would be missed by the tests above.</summary>
    [Test]
    public async Task Every_list_and_stored_value_takes_its_key_from_a_function_of_the_connection()
    {
        var found = Sources()
            .SelectMany(f => KeyUse().Matches(f.Text).Select(m => (f.Path, Key: m.Groups["key"].Value)))
            .Where(u => !KeyOfConnection().IsMatch(u.Key))
            .Select(u => $"{u.Path}: {u.Key}")
            .Distinct()
            .Order(StringComparer.Ordinal);

        await Assert.That(string.Join('\n', found)).IsEqualTo(string.Join('\n', _otherKeys));
    }

    [Test]
    public async Task What_is_kept_for_the_organisation_alone_is_known()
    {
        var found = Sources()
            .Where(f => !f.Path.Contains("/Shared/Connection/ActiveConnection.cs", StringComparison.Ordinal) && !f.Path.EndsWith("/OrganisationSession.cs", StringComparison.Ordinal))
            .Select(f => (f.Path, Lines: f.Text.Split('\n').Count(l => l.Contains(".CacheKey", StringComparison.Ordinal) && !IsComment(l) && !BesideSourceKey(l, f.Text))))
            .Where(f => f.Lines > 0)
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .Select(f => $"{f.Path}: {f.Lines}");

        await Assert.That(string.Join('\n', found))
            .IsEqualTo(string.Join('\n', _organisationOnly.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}: {f.Value}")));
    }

    private static bool IsComment(string line) => line.TrimStart().StartsWith("//", StringComparison.Ordinal);

    // The store's calls that name a source key beside the organisation, and a source made with one.
    private static bool BesideSourceKey(string line, string text) =>
        StoreCall().IsMatch(line) || (line.Trim() == "connection.CacheKey," && text.Contains("SyncSourceOptions", StringComparison.Ordinal));

    private static IEnumerable<(string Path, string Text)> Sources() =>
        AppSources.Files("src/DevOpsDeck.App", ".cs").Concat(AppSources.Files("src/DevOpsDeck.Core", ".cs"));

    private static object? Sample(ParameterInfo parameter) =>
        parameter.HasDefaultValue ? parameter.DefaultValue
        : parameter.ParameterType == typeof(string) ? "Sample"
        : parameter.ParameterType == typeof(bool) ? false
        : throw new InvalidOperationException($"{parameter.Member.DeclaringType!.Name}.{parameter.Member.Name}: give the test a sample of {parameter.ParameterType.Name}.");

    [GeneratedRegex(@"([pP]rojectId|[tT]eamId)((:\w)?\}|\.ToString\()")]
    private static partial Regex IdInText();

    // Not an item tab's schedule, which borrows the options for its interval and stores nothing.
    [GeneratedRegex(@"(?<!new SyncSchedule\()new SyncSourceOptions\(\s*(?<key>[^,()]+(\([^()]*\))?)|tore\.[GS]etAsync\(\s*[^,()]+,\s*(?<key>[^,()]+(\([^()]*\))?)")]
    private static partial Regex KeyUse();

    [GeneratedRegex(@"^(\w+\.)?\w*Key\(_?connection\b.*\)$")]
    private static partial Regex KeyOfConnection();

    [GeneratedRegex(@"tore\.[GS]etAsync\([\w.]*CacheKey, \w")]
    private static partial Regex StoreCall();
}
