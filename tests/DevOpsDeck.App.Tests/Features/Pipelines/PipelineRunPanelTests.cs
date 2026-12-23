using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// The runs panel: rows from the shared list, and a run whose timeline the list could not read loads it when selected,
/// with a loading line and an error line.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PipelineRunPanelTests
{
    private const string Runs =
        """
        { "count": 1, "value": [
          { "id": 77, "buildNumber": "20261214.9", "status": "completed", "result": "failed",
            "queueTime": "2026-12-14T07:00:00Z", "startTime": "2026-12-14T07:01:00Z", "finishTime": "2026-12-14T08:00:00Z",
            "sourceBranch": "refs/heads/main", "reason": "manual",
            "requestedFor": { "id": "5a3c1e00-0000-4000-8000-000000000001", "displayName": "Alex Example" },
            "definition": { "id": 5, "name": "orders-api CI" } } ] }
        """;

    private const string Timeline =
        """
        { "records": [
          { "id": "5a3c1e00-0000-4000-8000-00000000f001", "type": "Stage", "name": "Test", "identifier": "test", "order": 1, "state": "completed", "result": "failed" },
          { "id": "5a3c1e00-0000-4000-8000-00000000f002", "parentId": "5a3c1e00-0000-4000-8000-00000000f001", "type": "Job", "name": "Unit tests", "state": "completed", "result": "failed",
            "issues": [ { "type": "error", "message": "1 test failed." } ] } ] }
        """;

    private const string TimelinePath = "Sample%20Project/_apis/build/builds/77/timeline";

    private static (ActiveConnection Connection, HttpClient Http) Connect(RouteHandler routes)
    {
        var http = new HttpClient(routes);
        return (new ActiveConnection(
            new AdoHttp(http, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(SampleJson.Token), new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask }),
            "Sample Project",
            SampleConnection.ProjectId,
            "Sample Project Team",
            SampleConnection.TeamId,
            DefaultFixtures.Me), http);
    }

    [Test]
    public async Task A_run_whose_timeline_failed_with_the_list_loads_it_when_selected()
    {
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds", Runs)
            .Status(TimelinePath, HttpStatusCode.InternalServerError);
        using var test = new TestServices(routes);
        var (connection, http) = Connect(routes);
        using var _ = http;
        using var panel = new PipelineRunPanel(connection, test.Services) { AutoSelect = false };
        await panel.WhenLoadedAsync();
        var row = panel.Failed.Single();
        await Assert.That(panel.Detail.Selected).IsNull();

        await Assert.That(row.NeedsTimeline).IsTrue();
        await Assert.That(row.HasBadge).IsFalse();
        await Assert.That(row.Status).IsEqualTo(StatusKind.Failed);
        await Assert.That(RerunFailedJobs.Check(row.Snapshot!).Reason).IsEqualTo("The run's stages are not loaded yet.");

        // Still failing: the loading line shows while it is read, then the error line; the row stays as it was.
        var answer = new TaskCompletionSource();
        routes.Delay(TimelinePath, answer.Task);
        panel.Detail.Selected = row;
        await Assert.That(panel.Detail.IsLoadingTimeline).IsTrue();
        answer.SetResult();
        await panel.Detail.TimelineLoaded;
        await Assert.That(panel.Detail.IsLoadingTimeline).IsFalse();
        await Assert.That(panel.Detail.TimelineError).StartsWith("Could not load the run's stages: ");
        await Assert.That(panel.Detail.NoStagesText).IsNull();
        await Assert.That(panel.Detail.RerunFailedJobsAction.Command.CanExecute(null)).IsFalse();

        // Answered now: selecting it again loads the stages, and Rerun becomes available.
        routes.Json(TimelinePath, Timeline);
        panel.Detail.Selected = null;
        panel.Detail.Selected = row;
        await panel.Detail.TimelineLoaded;

        await Assert.That(panel.Detail.TimelineError).IsNull();
        await Assert.That(row.HasTimeline).IsTrue();
        await Assert.That(row.StageBadge).IsEqualTo("Test");
        await Assert.That(row.Stages.Single().FailedJobs.Single()).IsEqualTo(new FailedJobRow("Unit tests", "1 test failed."));
        await Assert.That(panel.Detail.RerunFailedJobsAction.UnavailableReason).IsNull();
        await Assert.That(panel.Detail.RerunFailedJobsAction.Command.CanExecute(null)).IsTrue();

        // Selecting it once more reads nothing: the loaded stages are kept.
        var timelineCalls = routes.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/timeline", StringComparison.Ordinal));
        panel.Detail.Selected = null;
        panel.Detail.Selected = row;
        await Assert.That(panel.Detail.IsLoadingTimeline).IsFalse();
        await Assert.That(routes.Requests.Count(r => r.RequestUri!.AbsolutePath.EndsWith("/timeline", StringComparison.Ordinal))).IsEqualTo(timelineCalls);
    }

    [Test]
    public async Task An_empty_list_says_so_and_has_no_rows()
    {
        var routes = new RouteHandler().Json("Sample%20Project/_apis/build/builds", """{ "count": 0, "value": [] }""");
        using var test = new TestServices(routes);
        var (connection, http) = Connect(routes);
        using var _ = http;
        using var panel = new PipelineRunPanel(connection, test.Services);
        await panel.WhenLoadedAsync();

        await Assert.That(panel.IsEmpty).IsTrue();
        await Assert.That(panel.HasRunning).IsFalse();
        await Assert.That(panel.HasFailed).IsFalse();
        await Assert.That(panel.StartAction(PipelineRunPanel.SelectFailedAction)).IsFalse();
    }
}
