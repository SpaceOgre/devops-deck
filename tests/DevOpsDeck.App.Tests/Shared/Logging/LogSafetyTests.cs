using System.Net;
using System.Text;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Logging;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Features.Deployments;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Json;
using TUnit.Core.Executors;
using Pipelines = DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.App.Tests.Shared.Logging;

/// <summary>
/// What never reaches the log file: the token (as typed or as its Basic header value), a request or response body,
/// comment text and query strings, even when Azure DevOps echoes them back; while what it is for (method, path, status,
/// kind, the action's name) is there.
/// </summary>
public class LogSafetyTests
{
    // The resource header is free text of the service, so it could hold a name: it stays out, as does the query.
    [Test]
    public async Task A_held_back_and_a_refused_request_are_logged_without_the_resource_or_the_query()
    {
        using var test = new TestServices();
        var held = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") };
        held.Headers.Add("X-RateLimit-Resource", "Build/Sample Person");
        held.Headers.Add("X-RateLimit-Delay", "4.5");
        held.Headers.RetryAfter = new(TimeSpan.FromSeconds(30));
        test.Handler.Respond("_apis/projects", () => held);
        using var client = new HttpClient(test.Handler, disposeHandler: false);
        var http = new AdoHttp(
            client,
            AdoOrganization.Parse("https://dev.azure.com/sample-org"),
            new PatCredential(Token),
            new AdoHttpOptions { MaxRateLimitRetries = 0, OnRateLimit = test.Services.Slowdown.Record, Sent = test.Services.Slowdown.Sent });

        var query = new AdoQuery();
        query.Add("searchText", QueryValue);
        await Assert.That(() => http.GetAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference, query))
            .Throws<AdoApiException>();
        var text = test.ReadLog();

        await Assert.That(text).Contains("Azure DevOps refused a request for now (HTTP 429) and asks to wait 30 s; the app sent 1 requests in the last 5 minutes.");
        await Assert.That(text).Contains("Azure DevOps is holding requests back: this one 4.5 s; the app sent 1 requests in the last 5 minutes.");
        await Assert.That(text).DoesNotContain("Sample Person");
        await Assert.That(text).DoesNotContain(QueryValue);
        await Assert.That(text).DoesNotContain(Token);
    }

    private const string Token = "log-test-pat-0123456789abcdefghijklmnopqrstuv";
    private const string CommentText = "Secret plan for the tenant budget, do not log me";
    private const string QueryValue = "query-value-that-must-not-be-logged";
    private const string CommentsPath = "Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4821/threads/7/comments";

    private static readonly string _basic = Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + Token));

    [Test]
    public async Task A_failed_request_and_a_failed_action_log_their_facts_but_never_the_token_body_comment_or_query()
    {
        using var test = new TestServices();
        // Azure DevOps answers with an error that echoes the token, the header value, the comment and the query.
        test.Handler.Respond(CommentsPath, () => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                $$"""{"message":"Bad request from {{Token}} (Basic {{_basic}}) with '{{CommentText}}' and ?q={{QueryValue}}","typeKey":"InvalidArgumentValueException"}""",
                Encoding.UTF8,
                "application/json"),
        });
        var http = new AdoHttp(
            new HttpClient(test.Handler, disposeHandler: false),
            AdoOrganization.Parse("https://dev.azure.com/sample-org"),
            new PatCredential(Token),
            new AdoHttpOptions { OnFailure = ex => test.Log.Warning("ado", LogText.Failure(ex)) });
        var git = new GitClient(http);
        var pipeline = new ActionPipeline { Log = test.Log };
        var reply = ActionRequest.ForWriteWithMessage(
            "Reply in the thread on RetryBudget.cs?",
            "Adds your comment.",
            text => new WriteRequest("POST", new Uri("https://dev.azure.com/sample-org/" + CommentsPath + "?q=" + QueryValue), GitClient.ReplyBody(text).Content),
            "!4821",
            "Reply",
            "Comment",
            "Write a reply",
            (text, ct) => git.AddCommentAsync("Sample Project", Guid.Parse("5a3c1e00-0000-4000-8000-000000000501"), 4821, 7, text, ct)) with
        { Name = "reply" };

        var run = pipeline.RunAsync(reply);
        await pipeline.WhenConfirmingAsync();
        pipeline.Comment = CommentText;
        pipeline.Confirm();
        var outcome = await run;

        var log = test.ReadLog();
        await Assert.That(outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(log).Contains($"WARN  ado: POST {CommentsPath}: HTTP 400, Unexpected (InvalidArgumentValueException)");
        await Assert.That(log).Contains("WARN  action: reply: failed: POST ");
        await Assert.That(log).DoesNotContain(Token);
        await Assert.That(log).DoesNotContain(_basic);
        await Assert.That(log).DoesNotContain(CommentText);
        await Assert.That(log).DoesNotContain("Secret plan");
        await Assert.That(log).DoesNotContain(QueryValue);
        await Assert.That(log).DoesNotContain("api-version");
        await Assert.That(log).DoesNotContain("\"content\"");
    }

    [Test]
    public async Task A_server_message_that_echoes_the_token_is_redacted_where_it_is_shown_and_left_out_of_the_log()
    {
        using var test = new TestServices();
        test.Handler.Respond("_apis/projects", () => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent($$"""{"message":"Token {{Token}} / {{_basic}} is not valid."}""", Encoding.UTF8, "application/json"),
        });
        var http = new AdoHttp(
            new HttpClient(test.Handler, disposeHandler: false),
            AdoOrganization.Parse("https://dev.azure.com/sample-org"),
            new PatCredential(Token),
            new AdoHttpOptions { OnFailure = ex => test.Log.Warning("ado", LogText.Failure(ex)) });

        var exception = await Assert.That(async () => await new CoreClient(http).ListProjectsAsync().ToListAsync()).Throws<AdoApiException>();
        test.Log.Warning("test", exception!.Message);

        var log = test.ReadLog();
        await Assert.That(exception.Message).DoesNotContain(Token);
        await Assert.That(exception.Message).DoesNotContain(_basic);
        await Assert.That(log).Contains("WARN  ado: GET _apis/projects: HTTP 401, Unauthorized");
        await Assert.That(log).DoesNotContain(Token);
        await Assert.That(log).DoesNotContain(_basic);
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_deploy_a_refused_dry_run_and_a_refused_roll_back_log_no_parameter_body_or_server_message()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var pipeline = test.Services.Actions;

        // A dry run Azure DevOps refuses, then one it accepts and the run it starts.
        var deploy = await DeploymentActionsTests.StartAsync<DeployForm>(test, page, "orders-api/Prod", "deploy");
        await Assert.That(deploy.Fill("mode:Hotfix")).IsTrue();
        await Assert.That(deploy.Fill("part:includeDocs=on")).IsTrue();
        await DeploymentActionsTests.CheckAsync(deploy);
        await Assert.That(deploy.State).IsEqualTo(DryRunState.Refused);
        await Assert.That(deploy.Fill("part:includeDocs=off")).IsTrue();
        await DeploymentActionsTests.CheckAsync(deploy);
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);

        // A roll back Azure DevOps refuses.
        var rollBack = await DeploymentActionsTests.StartAsync<RollBackForm>(test, page, "web/Test", "roll-back");
        await Assert.That(rollBack.Fill("run:9105")).IsTrue();
        pipeline.TypedName = pipeline.PendingRequiredName!;
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);

        var log = test.ReadLog();
        await Assert.That(log).Contains("action: deploy: sent.");
        await Assert.That(log).Contains("action: roll-back: failed");
        foreach (var secret in new[] { "includeDocs", "Hotfix", "deployApi", "templateParameters", "previewRun", "refs/tags", "v2.8.0", "retention", "not a valid value", "forceRetryAllJobs" })
        {
            await Assert.That(log).DoesNotContain(secret);
        }
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Deploying_a_branch_logs_no_branch_commit_title_author_or_query_also_when_a_read_fails()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await DeploymentActionsTests.OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await DeploymentActionsTests.StartAsync<DeployForm>(test, page, "orders-api/Test", "deploy");
        await Assert.That(form.Fill("mode:Trial")).IsTrue();
        await form.WhenCheckedAsync();
        await Assert.That(form.Fill("branch:feature/export-retry")).IsTrue();
        await DeploymentActionsTests.CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);

        // The branch cannot be read just before the send: nothing is sent, and the log says no more than that.
        fixtures.Capture.Status = (_, uri) => uri.Contains("filter=heads", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.NotSent);

        var log = test.ReadLog();
        await Assert.That(log).Contains("HTTP 403");
        foreach (var secret in new[] { "export-retry", "export-csv", "feature/", "3f9c2ab", "Keep the budget", "Alex Example", "filter=", "heads/" })
        {
            await Assert.That(log).DoesNotContain(secret);
        }
    }

    [Test]
    public async Task A_search_logs_no_search_text_project_result_or_server_message()
    {
        const string Text = "words that must not be logged";
        using var test = new TestServices();
        const string CodePath = "sample-org/Sample%20Project/_apis/search/codesearchresults";
        test.Handler.Respond(CodePath, () => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent($$"""{"message":"You may not search '{{Text}}' with {{Token}}","typeKey":"AccessCheckException"}""", Encoding.UTF8, "application/json"),
        });
        var http = new AdoHttp(new HttpClient(test.Handler, disposeHandler: false), AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(Token),
            new AdoHttpOptions { OnFailure = ex => test.Log.Warning("ado", LogText.Failure(ex)) });

        var exception = await Assert.That(() => new SearchClient(http).SearchCodeAsync("Sample Project", Text, 10, CancellationToken.None)).Throws<AdoApiException>();

        var log = test.ReadLog();
        await Assert.That(exception!.Message).DoesNotContain(Token);
        await Assert.That(log).Contains("WARN  ado: POST almsearch.dev.azure.com/_apis/search/codesearchresults: HTTP 403, Forbidden (AccessCheckException)");
        await Assert.That(log).DoesNotContain("words that");
        await Assert.That(log).DoesNotContain("Sample");
        await Assert.That(log).DoesNotContain("sample-org");
        await Assert.That(log).DoesNotContain(Token);
        await Assert.That(log).DoesNotContain("searchText");
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_search_in_the_palette_logs_neither_its_text_nor_its_results()
    {
        // In fixture mode, "retry": work items and wiki pages answer, code search is refused.
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.OpenPalette();

        shell.Palette.EnterSearch("retry");
        await shell.Palette.ResultsLoaded;
        var titles = shell.Palette.Rows.OfType<PaletteEntry>().Select(e => e.Label).ToList();

        var log = test.ReadLog();
        await Assert.That(titles).IsNotEmpty();
        await Assert.That(log).DoesNotContain("retry");
        await Assert.That(log).DoesNotContain("Sample Project");
        await Assert.That(log).DoesNotContain("Sample%20Project");
        foreach (var title in titles)
        {
            await Assert.That(log).DoesNotContain(title);
        }
    }

    [Test]
    public async Task A_sent_action_is_logged_by_name()
    {
        using var test = new TestServices();
        var pipeline = new ActionPipeline { Log = test.Log };
        var action = ActionRequest.ForWrite(
            "Approve !4821?",
            "Records your vote.",
            new WriteRequest("PUT", new Uri("https://dev.azure.com/sample-org/x"), "{\"vote\":10}"),
            "!4821",
            "Approve",
            _ => Task.CompletedTask) with
        { Name = "approve" };

        var run = pipeline.RunAsync(action);
        await pipeline.WhenConfirmingAsync();
        pipeline.Confirm();
        await run;

        var log = test.ReadLog();
        await Assert.That(log).Contains("INFO  action: approve: sent.");
        await Assert.That(log).DoesNotContain("vote");
    }

    [Test]
    public async Task A_copy_from_a_person_card_logs_neither_the_name_nor_the_sign_in_name()
    {
        using var test = new TestServices();
        var pipeline = new ActionPipeline { Log = test.Log };

        new PersonCardCopy(pipeline, test.Clipboard).Copy("the sign-in name of Noor Sample", "noor@example.test");
        await pipeline.LastRun;

        var log = test.ReadLog();
        await Assert.That(test.Clipboard.Copied).IsEquivalentTo(["noor@example.test"]);
        await Assert.That(log).Contains($"action: {PersonCardCopy.ActionName}: sent.");
        await Assert.That(log).DoesNotContain("noor@example.test");
        await Assert.That(log).DoesNotContain("Noor");
    }

    [Test]
    public async Task A_notification_is_logged_by_kind_and_count_only()
    {
        using var test = new TestServices();
        var notifier = new LogNotifier(test.Log);

        notifier.Show(new NotificationToast(
            NotificationKind.MyPullRequestActivity,
            "comment:4821:7:2",
            "Noor Sample commented on your pull request",
            "!4821 Secret customer title · billing-web",
            new ItemRef("pullrequest", "4821"),
            null,
            "https://dev.azure.com/sample-org/",
            2,
            DateTimeOffset.MaxValue));

        var log = test.ReadLog();
        await Assert.That(log).Contains("INFO  notifications: Would notify (my-pull-request-activity), 2 events;");
        await Assert.That(log).DoesNotContain("4821");
        await Assert.That(log).DoesNotContain("Secret");
        await Assert.That(log).DoesNotContain("Noor");
        await Assert.That(log).DoesNotContain("billing-web");
        await Assert.That(log).DoesNotContain("sample-org");
    }

    [Test]
    public async Task A_shown_or_failed_toast_and_a_click_are_logged_by_kind_only()
    {
        using var test = new TestServices();
        var platform = new RecordingToastPlatform();
        var notifier = new WindowsToastNotifier(platform, test.Log);
        var toast = new NotificationToast(
            NotificationKind.MyPullRequestActivity,
            "comment:4821:7:2",
            "Noor Sample commented on your pull request",
            "!4821 Secret customer title · billing-web",
            new ItemRef("pullrequest", "4821"),
            null,
            "https://dev.azure.com/sample-org/",
            2,
            DateTimeOffset.MaxValue);

        notifier.Show(toast);
        platform.Failure = new ToastPlatformException("Show", unchecked((int)0x80004005));
        notifier.Show(toast);
        using var service = new NotificationService([], test.Services, new RecordingNavigator());
        var clicks = new NotificationClicks(service, test.Log);
        clicks.Receive("kind=my-pull-request-activity&item=pullrequest:4821");
        clicks.Receive("kind=my-pull-request-activity&item=pullrequest:4821&secret=Secret");

        var log = test.ReadLog();
        await Assert.That(log).Contains("INFO  notifications: Showed a notification (my-pull-request-activity), 2 events.");
        await Assert.That(log).Contains("WARN  notifications: Could not show a notification (my-pull-request-activity): Show, HRESULT 0x80004005.");
        await Assert.That(log).Contains("INFO  notifications: A notification was clicked (my-pull-request-activity).");
        await Assert.That(log).DoesNotContain("4821");
        await Assert.That(log).DoesNotContain("Secret");
        await Assert.That(log).DoesNotContain("Noor");
        await Assert.That(log).DoesNotContain("billing-web");
        await Assert.That(log).DoesNotContain("sample-org");
    }
    [Test]
    public async Task Settings_profile_logs_that_a_profile_was_applied_or_exported_and_none_of_its_content()
    {
        using var test = new TestServices(SampleJson.Organisation());
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        using var editor = new DevOpsDeck.App.Features.Settings.ProfileEditorViewModel(test.Services, new RecordingNavigator());
        editor.StartEmpty();
        editor.JsonText = """
            {
              "name": "Secret team name",
              "organizationUrl": "https://dev.azure.com/sample-org",
              "project": "Sample Project",
              "team": "Sample Project Team",
              "repositories": ["secret-repository"],
              "environments": [ { "name": "SecretEnvironment", "workItemField": "Custom.SecretField" } ],
              "mergeQueue": { "statusContext": "secret/status" },
              "versioning": { "repository": "secret-repository", "tag": "secret-v{major}.{minor}.{patch}" }
            }
            """;
        editor.Apply();
        test.Dialogs.NextSave = Path.Combine(test.DataDirectory, "missing-folder", "secret-export.profile.json");
        await editor.ExportAsync();
        test.Dialogs.NextSave = Path.Combine(test.DataDirectory, "secret-export.profile.json");
        await editor.ExportAsync();

        var log = test.ReadLog();
        await Assert.That(log).Contains("INFO  profile: Applied a profile in Settings: ");
        await Assert.That(log).Contains("WARN  profile: Export failed: DirectoryNotFoundException.");
        await Assert.That(log).Contains("INFO  profile: Exported the profile to a file.");
        await Assert.That(log).DoesNotContain("Secret");
        await Assert.That(log).DoesNotContain("secret");
        await Assert.That(log).DoesNotContain("missing-folder");
    }

    [Test]
    public async Task A_pick_list_that_cannot_be_read_logs_no_server_message_or_query_and_says_why_beside_the_field()
    {
        var secret = new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{\"message\":\"secret server message " + SampleJson.Token + "\"}", System.Text.Encoding.UTF8, "application/json"),
        };
        var routes = SampleJson.Organisation()
            .Respond("Sample%20Project/_apis/wit/fields", () => secret)
            .Status("Sample%20Project/_apis/git/repositories", System.Net.HttpStatusCode.Forbidden)
            .Status("Sample%20Project/_apis/build/definitions", System.Net.HttpStatusCode.InternalServerError);
        using var test = new TestServices(routes);
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        using var editor = new DevOpsDeck.App.Features.Settings.ProfileEditorViewModel(test.Services, new RecordingNavigator());
        editor.StartEmpty();
        foreach (var section in new[] { "environments", "versioning", "deployments" })
        {
            editor.StartAction($"profile:edit:{section}");
            await editor.WhenPickListsLoadedAsync();
        }

        var lists = editor.PickLists!;
        await Assert.That(lists.WorkItemFields.Note).IsNotNull();
        await Assert.That(lists.WorkItemFields.Note!).DoesNotContain(SampleJson.Token);
        await Assert.That(lists.Repositories.Note).IsNotNull();
        await Assert.That(lists.Pipelines.Note).IsNotNull();
        var log = test.ReadLog();
        await Assert.That(log).DoesNotContain("secret server message");
        await Assert.That(log).DoesNotContain(SampleJson.Token);
        await Assert.That(log).DoesNotContain("api-version");
        await Assert.That(log).DoesNotContain("queryOrder");
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_check_opened_in_the_browser_is_logged_by_a_fixed_name_never_its_own()
    {
        // A status's name is whatever the service that posted it chose; the log holds names, so it never gets this one.
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4821, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        var detail = (PullRequestDetailViewModel)tab.Content;
        var page = CheckLinks.Of(new CheckRow("acme-ci/secret project tenant-42", StatusKind.Failed, "failed") { TargetUrl = "https://quality.example.com/r/42" }, fixtures.Connection)!;
        var run = CheckLinks.Of(new CheckRow("Deploy for tenant-42 (private)", StatusKind.Failed, "failed") { RunId = 9113 }, fixtures.Connection)!;

        await detail.Checks.OpenInBrowserAsync(page);
        await detail.Checks.OpenInBrowserAsync(run);

        var log = test.ReadLog();
        await Assert.That(log).Contains($"action: {PullRequestChecks.OpenCheckPageName}: sent.");
        await Assert.That(log).Contains($"action: {PullRequestChecks.OpenCheckRunName}: sent.");
        await Assert.That(log).DoesNotContain("tenant-42");
        await Assert.That(log).DoesNotContain("quality.example.com");
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task A_re_queued_check_is_logged_by_a_fixed_name_and_a_refusal_by_its_facts_never_the_check_or_the_server_s_words()
    {
        // A sent one: in fixture mode, !4809's failed check.
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var check = new CheckRow("Deploy for tenant-42 (private)", StatusKind.Failed, "failed")
        {
            EvaluationId = Guid.Parse("5a3c1e00-0000-4000-8000-000048090001"),
            IsBuild = true,
        };
        var subject = new CheckSubject(Tests.Features.PullRequests.Snapshot.Sample(mine: true) with { Id = 4809 }, check);
        var pipeline = new ActionPipeline { Log = test.Log };
        var sent = pipeline.RunAsync(RequeueCheck.Create(fixtures.Connection, subject, null, null, null));
        pipeline.Confirm();
        await Assert.That(await sent).IsEqualTo(ActionOutcome.Sent);

        // A refused one: Azure DevOps's message echoes the token; the dialog says it in words, the log only its facts.
        const string EvaluationPath = "Sample%20Project/_apis/policy/evaluations/5a3c1e00-0000-4000-8000-000048090001";
        test.Handler.Respond(EvaluationPath, () => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent($$"""{"message":"secret server message for {{Token}}","typeKey":"UnauthorizedRequestException"}""", Encoding.UTF8, "application/json"),
        });
        var http = new AdoHttp(new HttpClient(test.Handler, disposeHandler: false), AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(Token),
            new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask });
        var refusing = new DevOpsDeck.App.Shared.Connection.ActiveConnection(http, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, DefaultFixtures.Me);
        var refused = pipeline.RunAsync(RequeueCheck.Create(refusing, subject, null, null, null));
        pipeline.Confirm();
        await Assert.That(await refused).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Deploy for tenant-42 (private) was not re-queued: it needs permission");
        await Assert.That(pipeline.LastResult!.Message).DoesNotContain(Token);

        var log = test.ReadLog();
        await Assert.That(log).Contains($"INFO  action: {RequeueCheck.RequestName}: sent.");
        await Assert.That(log).Contains($"WARN  action: {RequeueCheck.RequestName}: failed: PATCH {EvaluationPath}: HTTP 403, Forbidden (UnauthorizedRequestException)");
        await Assert.That(log).DoesNotContain("tenant-42");
        await Assert.That(log).DoesNotContain("secret server message");
        await Assert.That(log).DoesNotContain(Token);
        await Assert.That(log).DoesNotContain("api-version");
        await Assert.That(log).DoesNotContain("was not re-queued");
    }

    [Test]
    public async Task An_action_of_several_requests_logs_part_way_only_when_earlier_ones_were_sent()
    {
        // Rerun failed jobs sends one request per stage: the second failing is part-way, the first failing is not.
        using var test = new TestServices();
        var routes = new RouteHandler()
            .Json("Sample%20Project/_apis/build/builds/77/stages/build", "{}")
            .Status("Sample%20Project/_apis/build/builds/77/stages/test", HttpStatusCode.BadRequest)
            .Status("Sample%20Project/_apis/build/builds/78/stages/build", HttpStatusCode.BadRequest);
        var http = new AdoHttp(new HttpClient(routes), AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(Token),
            new AdoHttpOptions { Delay = (_, _) => Task.CompletedTask });
        var connection = new DevOpsDeck.App.Shared.Connection.ActiveConnection(http, "Sample Project", SampleConnection.ProjectId, "Sample Project Team", SampleConnection.TeamId, DefaultFixtures.Me);
        static Pipelines.StageSnapshot Failed(string name, int order) =>
            new(name, name.ToLowerInvariant(), order, Pipelines.StageState.Completed, Pipelines.StageResult.Failed, []);
        static Pipelines.PipelineRunSnapshot Run(int id) => new(
            id, 1, "orders-api CI", "20261214.9", Pipelines.RunState.Completed, Pipelines.RunResult.Failed, "refs/heads/main", null, null, null,
            "Alex Example", "Push", null, null, null, null, [Failed("Build", 1), Failed("Test", 2)]);
        var pipeline = new ActionPipeline { Log = test.Log };

        var partWay = pipeline.RunAsync(Pipelines.RerunFailedJobs.Create(connection, Run(77), null));
        pipeline.Confirm();
        await partWay;
        var first = pipeline.RunAsync(Pipelines.RerunFailedJobs.Create(connection, Run(78), null));
        pipeline.Confirm();
        await first;

        var log = test.ReadLog().Split('\n').Where(l => l.Contains("WARN  action:", StringComparison.Ordinal)).ToList();
        await Assert.That(log.Count).IsEqualTo(2);
        await Assert.That(log[0]).Contains(": failed part-way: PATCH Sample%20Project/_apis/build/builds/77/stages/test: HTTP 400");
        await Assert.That(log[1]).Contains(": failed: PATCH Sample%20Project/_apis/build/builds/78/stages/build: HTTP 400");
    }
}
