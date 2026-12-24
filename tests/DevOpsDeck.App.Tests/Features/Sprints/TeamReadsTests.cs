using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>
/// The team's iterations, areas and backlog settings, the project's repositories and the types' states: one read for
/// every list that needs them, as old as each may be, and never what a write is checked against.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class TeamReadsTests
{
    private const string Iterations = "/teamsettings/iterations?";
    private const string Settings = "/_apis/work/teamsettings?";
    private const string Configuration = "/_apis/work/backlogconfiguration";
    private const string Areas = "/teamfieldvalues";

    [Test]
    public async Task Four_lists_read_the_iterations_once_in_ten_minutes_and_the_rest_once_in_an_hour()
    {
        using var fixtures = new DefaultFixtures();
        await Task.WhenAll(AllAsync(fixtures));
        await Assert.That(Counts(fixtures)).IsEqualTo((1, 1, 1, 1));

        fixtures.Time.Advance(TeamReads.SprintsMaxAge - TimeSpan.FromSeconds(1));
        await Task.WhenAll(AllAsync(fixtures));
        await Assert.That(Counts(fixtures)).IsEqualTo((1, 1, 1, 1));

        fixtures.Time.Advance(TimeSpan.FromSeconds(1));
        await Task.WhenAll(AllAsync(fixtures));
        await Assert.That(Counts(fixtures)).IsEqualTo((2, 1, 1, 1));

        fixtures.Time.Advance(TeamBacklog.MaxAge - TeamReads.SprintsMaxAge - TimeSpan.FromSeconds(1));
        await Task.WhenAll(AllAsync(fixtures));
        await Assert.That(Counts(fixtures)).IsEqualTo((3, 1, 1, 1));

        fixtures.Time.Advance(TimeSpan.FromSeconds(1));
        await Task.WhenAll(AllAsync(fixtures));
        await Assert.That(Counts(fixtures)).IsEqualTo((3, 2, 2, 2));

        TeamReads.For(fixtures.Connection, fixtures.Time).Outdate();
        await Task.WhenAll(AllAsync(fixtures));
        await Assert.That(Counts(fixtures)).IsEqualTo((4, 3, 3, 3));
    }

    [Test]
    public async Task A_failed_read_fails_every_list_that_needed_it_and_is_not_kept()
    {
        using var fixtures = new DefaultFixtures();
        fixtures.Capture.Status = (_, uri) => uri.Contains(Iterations, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        foreach (var list in AllAsync(fixtures))
        {
            await Assert.That(async () => await list).Throws<AdoApiException>();
        }

        fixtures.Capture.Status = null;
        await Task.WhenAll(AllAsync(fixtures));
    }

    [Test]
    public async Task At_midnight_the_kept_iterations_give_the_new_days_sprints()
    {
        // 15 December, 23:55: Sprint 22, finished on the 11th, is on the last of its 4 days of releasing.
        using var fixtures = new DefaultFixtures();
        fixtures.Time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(115));
        await MineAsync(fixtures);
        fixtures.Time.Advance(TimeSpan.FromMinutes(6));
        await MineAsync(fixtures);

        var asked = fixtures.Capture.Bodies.Where(b => b.Uri.Contains("/wiql", StringComparison.Ordinal)).Select(b => b.Body).ToList();
        await Assert.That(asked[0]).Contains("Sprint 22");
        await Assert.That(asked[1]).DoesNotContain("Sprint 22");
        await Assert.That(Counts(fixtures).Iterations).IsEqualTo(1);
    }

    [Test]
    public async Task Without_a_release_rhythm_only_the_finished_sprint_is_no_longer_read()
    {
        using var with = new DefaultFixtures();
        using var without = new DefaultFixtures(profile: p => p with { Release = null });
        var old = await MineAsync(with);
        await MineAsync(without);

        // As many requests, to the same addresses; the query names the two running sprints and not the one that is over.
        await Assert.That(without.Requests.Count).IsEqualTo(with.Requests.Count);
        static string Query(DefaultFixtures fixtures) => fixtures.Capture.Bodies.Single(b => b.Uri.Contains("/wiql", StringComparison.Ordinal)).Body;
        await Assert.That(Query(with)).Contains("Sprint 22");
        await Assert.That(Query(without)).DoesNotContain("Sprint 22");
        await Assert.That(Query(without)).Contains("Sprint 23");
        await Assert.That(Query(without)).Contains("Sprint 24");

        // A list kept from before, with the finished sprint's items in it, shows the running sprints alone.
        var shown = WorkItemRules.Group(old, SprintPhaseRules.Relevant(old.Sprints, SprintPhaseRules.Today(without.Time), SprintRhythm.Of(without.Connection.Profile)));
        await Assert.That(old.Items.Any(i => i.IterationPath!.EndsWith("Sprint 22", StringComparison.Ordinal))).IsTrue();
        await Assert.That(shown.Select(s => s.Sprint.Title)).IsEquivalentTo(["Sprint 23, 5 days left", "Sprint 24, 19 days left"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Another_connection_reads_its_own()
    {
        using var one = new DefaultFixtures();
        using var other = new DefaultFixtures();
        await Task.WhenAll(AllAsync(one));

        await Task.WhenAll(AllAsync(other));

        await Assert.That(Counts(other)).IsEqualTo((1, 1, 1, 1));
        await Assert.That(TeamReads.For(other.Connection, other.Time)).IsNotSameReferenceAs(TeamReads.For(one.Connection, one.Time));
    }

    [Test]
    public async Task Without_the_shared_reads_a_loader_asks_each_time_as_the_phone_does()
    {
        using var fixtures = new DefaultFixtures();
        var states = WorkItemStatesCache.For(fixtures.Connection, fixtures.Snapshots, fixtures.Time);

        await LoadBacklog.RunAsync(fixtures.Connection, states, fixtures.Time, CancellationToken.None);
        await LoadBacklog.RunAsync(fixtures.Connection, states, fixtures.Time, CancellationToken.None);
        await Assert.That(Counts(fixtures)).IsEqualTo((2, 2, 2, 2));

        // The settings it knows are enough for the order of the team's items, however old.
        fixtures.Time.Advance(TeamBacklog.MaxAge);
        await LoadWorkItems.RunTeamAsync(fixtures.Connection, states, fixtures.Time, CancellationToken.None);
        await Assert.That(Counts(fixtures)).IsEqualTo((3, 2, 2, 3));
    }

    [Test]
    public async Task A_move_to_a_sprint_that_is_gone_or_could_not_be_checked_sends_nothing()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await BacklogViewTests.OpenBacklogAsync(test);
        _ = page.StartAction("select-work-item:4165");
        var target = page.Backlog.Detail.MoveTargets.Single(t => t.Name == "Sprint 24");

        // The list still has the sprint: only the read for the move knows.
        fixtures.Capture.MapBody = (uri, text) => uri.Contains(Iterations, StringComparison.Ordinal)
            ? text.Replace("Sprint 24", "Sprint 24b", StringComparison.Ordinal)
            : text;
        await page.Backlog.Detail.MoveToAsync(target);
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Nothing was moved. Sprint 24 is no longer a place the team can move User Story 4165 to.");

        fixtures.Capture.MapBody = null;
        fixtures.Capture.Status = (_, uri) => uri.Contains(Iterations, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        await page.Backlog.Detail.MoveToAsync(target);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Could not read the team's sprints, so nothing was moved:");
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task New_user_story_uses_the_sprints_areas_and_settings_as_they_are_when_it_opens()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        var states = WorkItemStatesCache.For(fixtures.Connection, fixtures.Snapshots, fixtures.Time);
        var team = TeamReads.For(fixtures.Connection, fixtures.Time);
        var list = await LoadBacklog.RunAsync(fixtures.Connection, states, fixtures.Time, CancellationToken.None, team: team);
        fixtures.Capture.MapBody = (uri, text) => uri.Contains(Iterations, StringComparison.Ordinal) ? text.Replace("Sprint 25", "Sprint 25b", StringComparison.Ordinal)
            : uri.Contains(Areas, StringComparison.Ordinal) ? text.Replace("\"defaultValue\": \"Sample Project\\\\Web\"", "\"defaultValue\": \"Sample Project\\\\Billing\"", StringComparison.Ordinal)
            : uri.Contains(Settings, StringComparison.Ordinal) ? text.Replace("\"path\": \"\"", "\"path\": \"Web team\"", StringComparison.Ordinal)
            : text;
        await Assert.That(list.Backlog.BacklogIterationPath).IsEqualTo("Sample Project");

        var form = await NewStory.ReadAsync(fixtures.Connection, list, states, fixtures.Time, CancellationToken.None);

        var offered = string.Join(", ", form.Wheres.Select(w => w.Display));
        await Assert.That(offered).Contains("Sprint 25b");
        await Assert.That(form.AreaPath).IsEqualTo(@"Sample Project\Billing");
        await Assert.That(form.Backlog.BacklogIterationPath).IsEqualTo(@"Sample Project\Web team");
        await Assert.That(form.Wheres.Single(w => w.IsBacklog).Path).IsEqualTo(@"Sample Project\Web team");
        await Assert.That(Counts(fixtures)).IsEqualTo((2, 2, 2, 2));

        // The lists use what it read.
        await LoadBacklog.RunAsync(fixtures.Connection, states, fixtures.Time, CancellationToken.None, team: team);
        await Assert.That(Counts(fixtures)).IsEqualTo((2, 2, 2, 2));
    }

    [Test]
    public async Task The_states_of_a_type_are_read_once_at_a_time_and_again_after_a_day_in_memory()
    {
        using var fixtures = new DefaultFixtures();
        var states = WorkItemStatesCache.For(fixtures.Connection, fixtures.Snapshots, fixtures.Time);
        await Assert.That(WorkItemStatesCache.For(fixtures.Connection, fixtures.Snapshots, fixtures.Time)).IsSameReferenceAs(states);
        fixtures.Capture.Status = (_, _) => HttpStatusCode.Forbidden;
        await Assert.That(async () => await states.GetAsync("Task", CancellationToken.None)).Throws<AdoApiException>();
        fixtures.Capture.Status = null;

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => states.GetAsync("Task", CancellationToken.None)));
        await Assert.That(Reads()).IsEqualTo(1);
        fixtures.Time.Advance(WorkItemStatesCache.MaxAge - TimeSpan.FromMinutes(1));
        await states.GetAsync("Task", CancellationToken.None);
        await Assert.That(Reads()).IsEqualTo(1);

        fixtures.Time.Advance(TimeSpan.FromMinutes(1));
        await states.GetAsync("Task", CancellationToken.None);
        await Assert.That(Reads()).IsEqualTo(2);

        int Reads() => fixtures.Requests.Count(r => r.Contains("/Task/states", StringComparison.Ordinal));
    }

    [Test]
    public async Task The_repositories_are_one_read_for_the_default_branches_the_releases_and_the_forms()
    {
        using var fixtures = new DefaultFixtures();
        var lookups = new AdoProfileLookupSource(fixtures.Connection, fixtures.Sync);
        fixtures.Capture.Status = (_, uri) => uri.Contains("/git/repositories?", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        await Assert.That((await lookups.RepositoriesAsync(CancellationToken.None)).Failure).IsNotNull();
        fixtures.Capture.Status = null;

        await LoadPullRequests.AllActiveAsync(fixtures.Connection, RepositoryDefaultBranches.For(fixtures.Connection, fixtures.Sync), CancellationToken.None);
        await Task.WhenAll(AllAsync(fixtures));
        await Assert.That((await lookups.RepositoriesAsync(CancellationToken.None)).Options).IsNotEmpty();
        await Assert.That(Reads()).IsEqualTo(1);

        fixtures.Time.Advance(ProjectRepositories.MaxAge);
        await lookups.RepositoriesAsync(CancellationToken.None);
        await Assert.That(Reads()).IsEqualTo(2);

        int Reads() => fixtures.Requests.Count(r => r.Contains("/git/repositories?", StringComparison.Ordinal));
    }

    private static Task<WorkItemList> MineAsync(DefaultFixtures fixtures) => LoadWorkItems.RunAsync(
        fixtures.Connection,
        WorkItemStatesCache.For(fixtures.Connection, fixtures.Snapshots, fixtures.Time),
        fixtures.Time,
        CancellationToken.None,
        team: TeamReads.For(fixtures.Connection, fixtures.Time));

    // The four lists' reads, started together.
    private static List<Task> AllAsync(DefaultFixtures fixtures)
    {
        var (connection, time) = (fixtures.Connection, fixtures.Time);
        var team = TeamReads.For(connection, time);
        var states = WorkItemStatesCache.For(connection, fixtures.Snapshots, time);
        return
        [
            MineAsync(fixtures),
            LoadWorkItems.RunTeamAsync(connection, states, time, CancellationToken.None, team: team),
            LoadBacklog.RunAsync(connection, states, time, CancellationToken.None, team: team),
            LoadVersionTags.RunAsync(connection, null, CancellationToken.None, team, ProjectRepositories.For(connection, time)),
        ];
    }

    private static (int Iterations, int Settings, int Configuration, int Areas) Counts(DefaultFixtures fixtures)
    {
        return (Count(Iterations), Count(Settings), Count(Configuration), Count(Areas));

        int Count(string path) => fixtures.Requests.Count(r => r.Contains(path, StringComparison.Ordinal));
    }
}
