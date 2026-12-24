using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Input;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using Microsoft.Extensions.Time.Testing;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// Failed runs on My work: what leaves by itself (a closed pull request, a newer run), hiding with Undo, Show and Bring
/// back, how long a failure stays, and what is remembered.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PipelineRunMyWorkTests
{
    private static async Task<(DefaultFixtures Fixtures, TestServices Test, PipelineRunPanel Panel)> OpenAsync()
    {
        var fixtures = new DefaultFixtures();
        var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var panel = new PipelineRunPanel(test.Services.Connection.Primary!, test.Services);
        await panel.WhenLoadedAsync();
        return (fixtures, test, panel);
    }

    private static IEnumerable<int> Ids(PipelineRunPanel panel) => panel.Failed.Select(r => r.Id);

    [Test]
    public async Task A_completed_pull_requests_failure_and_one_with_a_newer_run_going_are_not_listed()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;

        // 9098 is a run of !4760 (completed); 9099 has 9120 running on the same pipeline and branch.
        await Assert.That(Ids(panel)).DoesNotContain(9098).And.DoesNotContain(9099);
        await Assert.That(Ids(panel)).Contains(9113).And.Contains(9117);
        await Assert.That(panel.HasHidden).IsFalse();
    }

    [Test]
    public async Task Hiding_takes_the_run_out_selects_the_next_one_and_sends_nothing()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        await Assert.That(panel.StartAction(PipelineRunPanel.SelectFailedAction)).IsTrue();
        await panel.WhenLoadedAsync();
        var first = panel.Detail.Selected!;
        var next = panel.Failed[1];
        var count = panel.FailedCount;
        var sent = fixtures.Capture.Bodies.Count;

        await Assert.That(panel.StartAction(PipelineRunPanel.HideAction)).IsTrue();

        await Assert.That(Ids(panel)).DoesNotContain(first.Id);
        await Assert.That(panel.Detail.Selected).IsSameReferenceAs(next);
        await Assert.That(panel.FailedCount).IsEqualTo(count - 1);
        await Assert.That(panel.HiddenText).IsEqualTo("1 hidden");
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo($"{first.Name} is hidden from My work.");
        await Assert.That(test.Services.Actions.PendingUndo).IsNotNull();
        await Assert.That(fixtures.Capture.Bodies.Count).IsEqualTo(sent);

        // Undo brings it back and selects it.
        test.Services.Actions.RunFollowUp();

        await Assert.That(Ids(panel)).Contains(first.Id);
        await Assert.That(panel.Detail.Selected).IsSameReferenceAs(first);
        await Assert.That(panel.HasHidden).IsFalse();
    }

    [Test]
    public async Task Show_lists_the_hidden_runs_greyed_in_place_and_bring_back_keeps_them()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        var order = Ids(panel).ToList();
        var row = panel.Failed[0];
        panel.HideRowCommand.Execute(row);

        panel.ToggleShowHidden();

        await Assert.That(Ids(panel)).IsEquivalentTo(order, CollectionOrdering.Matching);
        await Assert.That(row.IsHidden).IsTrue();
        await Assert.That(panel.FailedCount).IsEqualTo(order.Count - 1);
        await Assert.That(panel.ShowHiddenText).IsEqualTo("Hide them again");

        panel.BringBackRowCommand.Execute(row);

        await Assert.That(row.IsHidden).IsFalse();
        await Assert.That(panel.HasHidden).IsFalse();
        await Assert.That(panel.FailedCount).IsEqualTo(order.Count);
    }

    [Test]
    public async Task Delete_is_the_key_on_my_work_only()
    {
        await Assert.That(PipelineKeyboard.HomeKind.ActionFor(Key.Delete, KeyModifiers.None)).IsEqualTo(PipelineRunPanel.HideAction);
        await Assert.That(PipelineKeyboard.Kind.ActionFor(Key.Delete, KeyModifiers.None)).IsNull();
    }

    [Test]
    public async Task Delete_on_a_running_run_does_nothing_and_says_nothing()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        await Assert.That(panel.StartAction(PipelineRunPanel.SelectRunningAction)).IsTrue();

        await Assert.That(panel.StartAction(PipelineRunPanel.HideAction)).IsFalse();

        await Assert.That(test.Services.Settings.Current.PipelineRuns?.HiddenRuns).IsNull();
        await Assert.That(test.Services.Actions.LastResult).IsNull();
    }

    [Test]
    public async Task What_is_hidden_survives_a_restart_and_holds_ids_only()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        var row = panel.Failed[0];
        panel.Hide(row);

        var saved = new SettingsStore(test.Services.Paths.SettingsFile).Current.PipelineRunOptions;

        await Assert.That(saved.HiddenRuns!.Single()).IsEqualTo(
            new HiddenRun(test.Services.Connection.Primary!.CacheKey, row.Id, row.Snapshot!.FinishedAt!.Value, test.Services.Connection.Primary!.ProjectId));
        var file = await File.ReadAllTextAsync(test.Services.Paths.SettingsFile);
        await Assert.That(file).DoesNotContain(row.Name);
    }

    [Test]
    public async Task A_run_retried_and_failed_again_comes_back()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        var run = panel.Failed[0].Snapshot!;
        panel.Hide(panel.Failed[0]);

        await Assert.That(panel.Lists.IsHidden(run)).IsTrue();
        await Assert.That(panel.Lists.IsHidden(run with { FinishedAt = run.FinishedAt!.Value.AddMinutes(20) })).IsFalse();
    }

    [Test]
    public async Task Show_failed_runs_for_one_day_drops_the_older_ones_and_says_so()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        var all = Ids(panel).Count();

        test.Time.Advance(TimeSpan.FromHours(20));
        _ = test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { FailedRunDays = 1 } });

        var since = test.Time.GetUtcNow() - TimeSpan.FromDays(1);
        await Assert.That(panel.Failed.All(r => r.Snapshot!.FinishedAt >= since)).IsTrue();
        await Assert.That(Ids(panel).Count()).IsLessThan(all);
        await Assert.That(panel.EmptyText).IsEqualTo("Nothing of yours is running, and nothing failed in the last day.");
    }

    [Test]
    public async Task Leaving_home_hides_the_hidden_runs_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var home = new MyWorkViewModel(test.Services);
        home.OnShown();
        await home.WhenLoadedAsync();
        home.PipelineRuns!.Hide(home.PipelineRuns.Failed[0]);
        await Assert.That(home.StartAction(PipelineRunPanel.ShowHiddenAction)).IsTrue();

        home.OnHidden();

        await Assert.That(home.PipelineRuns.ShowHidden).IsFalse();
    }

    [Test]
    public async Task The_pipelines_page_offers_no_hiding()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        panel.Hide(panel.Failed[0]);
        var shell = new ShellBuilder();
        PipelinesFeature.Register(shell);
        var context = new FeatureContext(test.Services, new RecordingNavigator());
        panel.StartAction(PipelineRunPanel.SelectFailedAction);

        var titles = shell.Registry.SubjectCommandSources.SelectMany(source => source(context, panel.Detail)).Select(c => c.Title);

        await Assert.That(titles.Any(t => t.Contains("My work", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Settings_pages_saves_the_choice_and_reset_restores_it_keeping_what_is_hidden()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        panel.Hide(panel.Failed[0]);
        var shell = new ShellBuilder();
        PipelinesFeature.Register(shell);
        var settings = new PagesViewModel(test.Services, shell.Registry);
        var runs = settings.Blocks.Single(r => r.Key == HomeBlocks.Runs);
        await Assert.That(runs.RunDayChoices.Select(c => c.Title)).IsEquivalentTo(
            ["1 day", "3 days", "7 days", "Until I hide them (at most 30 days)"], CollectionOrdering.Matching);
        await Assert.That(runs.SelectedRunDays!.Days).IsEqualTo(3);
        await Assert.That(settings.Blocks.Where(r => r.Key != HomeBlocks.Runs).Any(r => r.HasRunDays)).IsFalse();

        runs.SelectedRunDays = runs.RunDayChoices[3];

        await Assert.That(new SettingsStore(test.Services.Paths.SettingsFile).Current.PipelineRunOptions.FailedDays).IsEqualTo(30);

        settings.Reset();

        var saved = test.Services.Settings.Current.PipelineRunOptions;
        await Assert.That(saved.FailedDays).IsEqualTo(3);
        await Assert.That(saved.HiddenRuns).IsNotNull();
    }

    [Test]
    public async Task Clear_cached_data_and_disconnect_forget_what_was_hidden()
    {
        var (fixtures, test, panel) = await OpenAsync();
        using var f = fixtures;
        using var t = test;
        using var p = panel;
        var other = new HiddenRun("https://dev.azure.com/unrelated-org/", 1, test.Time.GetUtcNow());
        void HideOther() => _ = test.Services.Settings.Update(s => s with { PipelineRuns = s.PipelineRunOptions with { HiddenRuns = [other] } });
        HideOther();
        panel.Hide(panel.Failed[0]);

        await test.Services.Connection.ClearCachedDataAsync();

        await Assert.That(test.Services.Settings.Current.PipelineRuns!.HiddenRuns).IsEquivalentTo([other]);

        var run = panel.Failed[0].Snapshot!;
        _ = test.Services.Settings.Update(s => s with
        {
            PipelineRuns = s.PipelineRunOptions.WithRunHidden(test.Services.Connection.Primary!, run.Id, run.FinishedAt!.Value, test.Time.GetUtcNow()),
        });

        await test.Services.Connection.DisconnectAsync();

        await Assert.That(test.Services.Settings.Current.PipelineRuns!.HiddenRuns).IsEquivalentTo([other]);
    }

    [Test]
    public async Task Hidden_runs_are_dropped_after_thirty_days_and_capped()
    {
        using var fixtures = new DefaultFixtures();
        var project = fixtures.Connection;
        var now = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
        var settings = PipelineRunSettings.Default
            .WithRunHidden(project, 1, now.AddDays(-20), now)
            .WithRunHidden(project, 2, now.AddDays(-1), now);

        var later = settings.WithRunHidden(project, 3, now, now.AddDays(11));

        await Assert.That(later.HiddenRuns!.Select(h => h.RunId)).IsEquivalentTo([3, 2], CollectionOrdering.Matching);

        var many = PipelineRunSettings.Default;
        for (var i = 1; i <= PipelineRunSettings.MaxHiddenRuns + 5; i++)
        {
            many = many.WithRunHidden(project, i, now.AddMinutes(-i), now);
        }

        await Assert.That(many.HiddenRuns!.Count).IsEqualTo(PipelineRunSettings.MaxHiddenRuns);
        await Assert.That(many.HiddenRuns[0].RunId).IsEqualTo(1);
        await Assert.That(many.WithoutHiddenRuns(project.CacheKey.ToUpperInvariant()).HiddenRuns).IsNull();
    }

    [Test]
    public async Task An_abandoned_pull_request_is_kept_as_closed_and_read_again_after_a_day()
    {
        var status = "abandoned";
        var routes = PullRequestRoutes(() => status);
        using var http = new HttpClient(routes);
        var connection = Connect(http);
        var time = Clock();

        var first = await LoadPipelineRuns.RunAsync(connection, null, time, CancellationToken.None);
        time.Advance(TimeSpan.FromHours(23));
        var second = await LoadPipelineRuns.RunAsync(connection, first, time, CancellationToken.None);

        await Assert.That(first.Runs).IsEmpty();
        await Assert.That(second.Runs).IsEmpty();
        await Assert.That(PullRequestReads(routes)).IsEqualTo(1);

        // Reactivated: read again after a day, and the failure is back.
        status = "active";
        time.Advance(TimeSpan.FromHours(2));
        var third = await LoadPipelineRuns.RunAsync(connection, second, time, CancellationToken.None);

        await Assert.That(third.Runs.Single().Id).IsEqualTo(88);
        await Assert.That(PullRequestReads(routes)).IsEqualTo(2);
    }

    [Test]
    public async Task The_state_of_a_pull_request_a_list_holds_is_taken_from_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var lease = PullRequestLists.Acquire(fixtures.Connection, test.Services.Sync);
        await lease.Value.WhenLoadedAsync();

        using var runs = PipelineRunLists.Acquire(fixtures.Connection, test.Services.Sync, test.Services.Settings);
        await runs.Value.WhenLoadedAsync();

        // !4821 is in the lists; !4760 is completed, so no list holds it.
        await Assert.That(fixtures.Requests).DoesNotContain("GET Sample Project/_apis/git/pullrequests/4821?api-version=7.1");
        await Assert.That(fixtures.Requests).Contains("GET Sample Project/_apis/git/pullrequests/4760?api-version=7.1");
    }

    [Test]
    public async Task A_pull_request_that_cannot_be_read_keeps_its_run()
    {
        var routes = PullRequestRoutes(() => "active").Status("Sample%20Project/_apis/git/pullrequests/12", HttpStatusCode.InternalServerError);
        using var http = new HttpClient(routes);

        var list = await LoadPipelineRuns.RunAsync(Connect(http), null, Clock(), CancellationToken.None);

        await Assert.That(list.Runs.Single().Id).IsEqualTo(88);
        await Assert.That(list.PullRequests!.Single().State).IsEqualTo(PullRequestLookState.Open);
    }

    [Test]
    public async Task A_rejected_newer_run_does_not_take_the_failure_away()
    {
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds", Runs(("20261214.2", 2, "08", "main", null), ("20261214.1", 1, "06", "main", null)))
            .Json("Sample%20Project/_apis/build/builds/1/timeline", """{ "records": [] }""")
            .Json("Sample%20Project/_apis/build/builds/2/timeline",
                """
                { "records": [
                  { "id": "00000000-0000-4000-8000-000000000001", "type": "Stage", "name": "Production", "order": 1, "state": "completed", "result": "failed" },
                  { "id": "00000000-0000-4000-8000-000000000002", "parentId": "00000000-0000-4000-8000-000000000001", "type": "Checkpoint", "name": "Checkpoint", "state": "completed", "result": "failed" },
                  { "id": "5a3c1e00-0000-4000-8000-00000000a999", "parentId": "00000000-0000-4000-8000-000000000002", "type": "Checkpoint.Approval", "name": "Checkpoint.Approval", "state": "completed", "result": "failed" } ] }
                """)
            .Json("Sample%20Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a999",
                """{ "id": "5a3c1e00-0000-4000-8000-00000000a999", "status": "rejected", "steps": [] }""");
        using var http = new HttpClient(routes);

        var list = await LoadPipelineRuns.RunAsync(Connect(http), null, Clock(), CancellationToken.None);

        await Assert.That(list.Runs.Select(r => (r.Id, r.IsRejected))).IsEquivalentTo([(2, true), (1, false)]);
        await Assert.That(routes.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/builds/2/timeline", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    [Arguments("Test", new[] { 1 })]
    [Arguments("Production", new int[0])]
    public async Task A_deploy_pipelines_parameters_are_compared_as_the_list_gives_them(string environment, int[] failed)
    {
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds", Succeeded(2, Runs(("20261214.2", 2, "08", "main", environment), ("20261214.1", 1, "06", "main", "Production"))))
            .Json("Sample%20Project/_apis/build/builds/1/timeline", """{ "records": [] }""");
        using var http = new HttpClient(routes);
        var profile = new ConnectionProfile(Deployments: new DeploymentSettings(null, Deploy: new DeploySettings(5, [])));

        var list = await LoadPipelineRuns.RunAsync(Connect(http, profile), null, Clock(), CancellationToken.None);

        await Assert.That(list.Runs.Select(r => r.Id)).IsEquivalentTo(failed);
    }

    [Test]
    public async Task At_most_ten_pull_requests_are_read_in_one_refresh_and_an_open_one_again_after_five_minutes()
    {
        var runs = Runs([.. Enumerable.Range(1, 12).Select(i => ($"20261214.{i}", i, "08", $"refs/pull/{100 + i}/merge", (string?)null))]);
        var routes = new RouteHandler().Json("Sample%20Project/_apis/build/builds", runs);
        var file = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "pullrequests", "pr-4821.json"));
        var pull = JsonNode.Parse(file, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip })!.ToJsonString();
        for (var i = 1; i <= 12; i++)
        {
            _ = routes.Json($"Sample%20Project/_apis/git/pullrequests/{100 + i}", pull)
                .Json($"Sample%20Project/_apis/build/builds/{i}/timeline", """{ "records": [] }""");
        }

        using var http = new HttpClient(routes);
        var connection = Connect(http);
        var time = Clock();
        int Reads() => routes.Requests.Count(r => r.RequestUri!.AbsolutePath.Contains("/pullrequests/", StringComparison.Ordinal));

        var first = await LoadPipelineRuns.RunAsync(connection, null, time, CancellationToken.None);
        await Assert.That(Reads()).IsEqualTo(10);
        await Assert.That(first.Runs.Count).IsEqualTo(12);

        time.Advance(TimeSpan.FromSeconds(30));
        var second = await LoadPipelineRuns.RunAsync(connection, first, time, CancellationToken.None);
        await Assert.That(Reads()).IsEqualTo(12);

        time.Advance(TimeSpan.FromSeconds(30));
        var third = await LoadPipelineRuns.RunAsync(connection, second, time, CancellationToken.None);
        await Assert.That(Reads()).IsEqualTo(12);

        time.Advance(LoadPipelineRuns.OpenFor);
        _ = await LoadPipelineRuns.RunAsync(connection, third, time, CancellationToken.None);
        await Assert.That(Reads()).IsEqualTo(22);
    }

    [Test]
    public async Task A_pull_request_list_shown_from_disk_is_not_asked_about_a_state()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using (var earlier = PullRequestLists.Acquire(fixtures.Connection, test.Services.Sync))
        {
            await earlier.Value.WhenLoadedAsync();
            await Assert.That(PullRequestLists.Held(fixtures.Connection, 4821)).IsNotNull();
        }

        // Nothing answers now: the next lists show what was stored and no refresh succeeds.
        fixtures.Capture.NoAnswer = (_, _) => true;
        using var lease = PullRequestLists.Acquire(fixtures.Connection, test.Services.Sync);
        await lease.Value.WhenLoadedAsync();

        await Assert.That(PullRequestLists.Held(fixtures.Connection, 4821)).IsNull();
    }

    [Test]
    public async Task Older_failures_that_were_not_read_are_said_to_be_missing()
    {
        var full = Runs([.. Enumerable.Range(1, 100).Select(i => ($"20261214.{i}", i, "08", "refs/heads/main", (string?)null))]);
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds", full)
            .Json("Sample%20Project/_apis/build/builds/100/timeline", """{ "records": [] }""");
        using var http = new HttpClient(routes);

        var list = await LoadPipelineRuns.RunAsync(Connect(http), null, Clock(), CancellationToken.None);

        await Assert.That(list.OlderNotRead).IsTrue();
    }

    // The same answer with one run succeeded instead.
    private static string Succeeded(int id, string runs)
    {
        var json = JsonNode.Parse(runs)!;
        json["value"]!.AsArray().Single(r => (int)r!["id"]! == id)!["result"] = "succeeded";
        return json.ToJsonString();
    }

    // Failed runs of pipeline 5, as a runs list answers them (queued at the given hour of the day).
    private static string Runs(params (string Number, int Id, string Hour, string Branch, string? Environment)[] runs)
    {
        var values = runs.Select(r =>
        {
            var branch = r.Branch.StartsWith("refs/", StringComparison.Ordinal) ? r.Branch : "refs/heads/" + r.Branch;
            var parameters = r.Environment is null ? string.Empty : $$""", "templateParameters": { "environment": "{{r.Environment}}" }""";
            return $$"""
                { "id": {{r.Id}}, "buildNumber": "{{r.Number}}", "status": "completed", "result": "failed",
                  "queueTime": "2026-12-14T{{r.Hour}}:00:00Z", "startTime": "2026-12-14T{{r.Hour}}:01:00Z", "finishTime": "2026-12-14T{{r.Hour}}:30:00Z",
                  "sourceBranch": "{{branch}}", "reason": "manual",
                  "requestedFor": { "id": "5a3c1e00-0000-4000-8000-000000000001", "displayName": "Alex Example" },
                  "definition": { "id": 5, "name": "orders-api CD" }{{parameters}} }
                """;
        });
        return $$"""{ "count": {{runs.Length}}, "value": [ {{string.Join(",", values)}} ] }""";
    }

    private const string PullRequestRun =
        """
        { "count": 1, "value": [
          { "id": 88, "buildNumber": "20261214.3", "status": "completed", "result": "failed",
            "queueTime": "2026-12-14T07:00:00Z", "startTime": "2026-12-14T07:01:00Z", "finishTime": "2026-12-14T08:00:00Z",
            "sourceBranch": "refs/pull/12/merge", "reason": "pullRequest",
            "requestedFor": { "id": "5a3c1e00-0000-4000-8000-000000000001", "displayName": "Alex Example" },
            "definition": { "id": 5, "name": "orders-api PR" } } ] }
        """;

    private static FakeTimeProvider Clock() => new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    // One failed run of pull request 12, whose state is what the test says.
    private static RouteHandler PullRequestRoutes(Func<string> status)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "pullrequests", "pr-4821.json");
        return new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds", PullRequestRun)
            .Json("Sample%20Project/_apis/build/builds/88/timeline", """{ "records": [] }""")
            .Respond("Sample%20Project/_apis/git/pullrequests/12", () =>
            {
                var json = JsonNode.Parse(File.ReadAllText(file), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip })!;
                json["status"] = status();
                // The pull request is of the connection's project, which a read by id checks by its id.
                json["repository"]!["project"]!["id"] = SampleConnection.ProjectId.ToString("D");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json") };
            });
    }

    private static int PullRequestReads(RouteHandler routes) =>
        routes.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/pullrequests/12", StringComparison.Ordinal));

    private static ActiveConnection Connect(HttpClient http, ConnectionProfile? profile = null) => new(
        new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
        "Sample Project",
        SampleConnection.ProjectId,
        "Sample Project Team",
        SampleConnection.TeamId,
        DefaultFixtures.Me,
        profile);
}
