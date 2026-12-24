using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Pipelines;

/// <summary>
/// Run new on the default fixtures: the dialog reads the pipeline once (Definitions - Get), offers its branch and the
/// variables settable at queue time, sends nothing before Confirm and only after a dry run of the same body, sends what it
/// shows, refuses the profile's deploy pipelines, opens the new run beside, and puts a refusal in words.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class RunPipelineTests
{
    private const string Runs41 = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/pipelines/41/runs?api-version=7.1";

    [Test]
    public async Task Run_new_from_a_run_sends_nothing_before_confirm_and_sends_exactly_what_it_shows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var page = await OpenAsync(test, opener);
        var pipeline = test.Services.Actions;

        // 9120: orders-api CI (41) at feature/retry-policy.
        var form = await StartFromRunAsync(test, page, 9120);
        await Assert.That(form.PipelineName).IsEqualTo("orders-api CI");
        await Assert.That(form.Branch.Text).IsEqualTo("feature/retry-policy");
        await Assert.That(form.Branch.Known).IsEquivalentTo(["main", "feature/retry-policy", "feature/synonyms", "develop", "refs/tags/v2.8.0", "feature/invoice-pdf"], CollectionOrdering.Matching);

        // The variables settable at queue time, by name; not the one that is not, never the secret one.
        await Assert.That(form.Variables.Select(v => (v.Name, v.Value))).IsEquivalentTo([("buildConfiguration", "Release"), ("runIntegrationTests", "false")], CollectionOrdering.Matching);
        await Assert.That(form.VariablesNote).IsEqualTo("Only the variables you change are sent. 2 other variables are not shown: secret ones, and those not settable at queue time.");
        await Assert.That(pipeline.PendingDetails!).DoesNotContain("signingKey");

        // The confirm dialog draws it (a form without a registered view shows its type name).
        var builder = new DevOpsDeck.App.Shell.ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        await Assert.That(builder.Views.Match(form)).IsTrue();

        // A changed variable is sent, an unchanged one is not.
        await Assert.That(form.Fill("variable:runIntegrationTests=true")).IsTrue();
        const string body = "{\"resources\":{\"repositories\":{\"self\":{\"refName\":\"refs/heads/feature/retry-policy\"}}},\"variables\":{\"runIntegrationTests\":{\"value\":\"true\"}}}";
        await Assert.That(pipeline.PendingDetails!).StartsWith($"POST {Runs41}\n{body}");
        await Assert.That(pipeline.PendingSubject).IsEqualTo("orders-api CI · feature/retry-policy");
        await Assert.That(form.Facts.Any(f => f.StartsWith("runIntegrationTests = \"true\" (the pipeline's value: ", StringComparison.Ordinal))).IsTrue();

        // No dry run yet: Confirm is off, nothing can be sent round it, and nothing was sent.
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(Sent(fixtures)).IsEmpty();

        await CheckAsync(form);
        await Assert.That(form.State).IsEqualTo(DryRunState.Passed);
        await Assert.That(pipeline.CanConfirm).IsTrue();
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);

        // The dry run is the same body with previewRun; the run is the body shown.
        await Assert.That(Sent(fixtures)).IsEquivalentTo(
            [("POST", Runs41, "{\"previewRun\":true," + body[1..]), ("POST", Runs41, body)], CollectionOrdering.Matching);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Started orders-api CI run 20261214.9 (run 9170) at feature/retry-policy.");

        // The new run opens beside at once.
        await Assert.That(opener.Opened).IsEquivalentTo([PipelineRunItemTab.RefOf(9170, fixtures.Connection.ProjectId)]);
    }

    [Test]
    public async Task A_choice_changed_after_the_dry_run_needs_another()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartFromRunAsync(test, page, 9120);
        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsTrue();

        form.Variables[0].Value = "Debug";
        await Assert.That(form.State).IsEqualTo(DryRunState.Changed);
        await Assert.That(pipeline.CanConfirm).IsFalse();

        // Back to the pipeline's value: the variable is no longer sent, but the dry run still needs to run again (the
        // form does not compare with what it checked before the change).
        form.Variables[0].Value = "Release";
        await Assert.That(form.Variables[0].IsChanged).IsFalse();
        await Assert.That(pipeline.PendingDetails!).DoesNotContain("variables");
        await Assert.That(form.State).IsEqualTo(DryRunState.Changed);
        await Assert.That(pipeline.CanConfirm).IsFalse();
    }

    [Test]
    public async Task A_choice_changed_while_the_dry_run_is_out_is_not_confirmed_by_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartFromRunAsync(test, page, 9120);
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.StartsWith(Runs41[..^"?api-version=7.1".Length], StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
        form.CheckCommand.Execute(null);
        form.Variables[0].Value = "Debug";
        release.SetResult();
        await form.WhenCheckedAsync();

        // The dry run passed for the body before the edit, not for the one shown now.
        await Assert.That(pipeline.PendingDetails!).Contains("\"buildConfiguration\":{\"value\":\"Debug\"}");
        await Assert.That(form.State).IsNotEqualTo(DryRunState.Passed);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(Sent(fixtures).Count).IsEqualTo(1);
    }

    [Test]
    public async Task Confirm_pressed_twice_sends_one_run()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartFromRunAsync(test, page, 9120);
        await CheckAsync(form);
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.StartsWith(Runs41[..^"?api-version=7.1".Length], StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        // Enter held: Confirm again while the run is being sent, and after.
        pipeline.Confirm();
        pipeline.Confirm();
        await Task.Yield();
        pipeline.Confirm();
        release.SetResult();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        pipeline.Confirm();

        await Assert.That(Sent(fixtures).Count(b => !b.Body.Contains("previewRun", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task No_answer_or_a_server_error_on_the_run_says_it_may_have_started_and_needs_a_new_dry_run()
    {
        foreach (var (name, fail) in new (string, Action<CapturingHandler>)[]
        {
            ("no answer", c => c.NoAnswer = (method, uri) => method == "POST" && IsRun(uri)),
            ("HTTP 502", c => c.Status = (method, uri) => method == "POST" && IsRun(uri) ? HttpStatusCode.BadGateway : null),
            ("HTTP 500", c => c.Status = (method, uri) => method == "POST" && IsRun(uri) ? HttpStatusCode.InternalServerError : null),
        })
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var opener = new RecordingOpener();
            using var page = await OpenAsync(test, opener);
            var pipeline = test.Services.Actions;

            var form = await StartFromRunAsync(test, page, 9120);
            await CheckAsync(form);
            fail(fixtures.Capture);
            pipeline.Confirm();

            await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed).Because(name);
            await Assert.That(pipeline.LastResult!.Message).StartsWith("It is not known whether orders-api CI started a run").Because(name);
            await Assert.That(pipeline.LastResult.Message).Contains("Check the pipeline's runs before running it again").Because(name);
            await Assert.That(pipeline.LastResult.Message).DoesNotContain("Nothing was queued").Because(name);
            await Assert.That(form.State).IsEqualTo(DryRunState.NotChecked).Because(name);
            await Assert.That(form.IsReady).IsFalse().Because(name);
            await Assert.That(opener.Opened).IsEmpty().Because(name);
        }

        static bool IsRun(string uri) => uri.StartsWith(Runs41[..^"?api-version=7.1".Length], StringComparison.Ordinal) && !uri.Contains("preview", StringComparison.Ordinal);
    }

    [Test]
    public async Task A_sign_in_page_on_the_run_says_nothing_was_queued()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var form = await StartFromRunAsync(test, page, 9120);
        await CheckAsync(form);
        fixtures.Capture.Status = (method, _) => method == "POST" ? HttpStatusCode.NonAuthoritativeInformation : null;
        test.Services.Actions.Confirm();

        await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(test.Services.Actions.LastResult!.Message).StartsWith("Nothing was queued. ");
        await Assert.That(test.Services.Actions.LastResult.Message).DoesNotContain("not known");
    }

    [Test]
    public async Task An_answer_without_a_run_id_opens_nothing_and_says_it_may_have_started()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var page = await OpenAsync(test, opener);
        var pipeline = test.Services.Actions;

        var form = await StartFromRunAsync(test, page, 9120);
        await CheckAsync(form);
        fixtures.Capture.MapBody = (uri, text) => uri.StartsWith(Runs41[..^"?api-version=7.1".Length], StringComparison.Ordinal) && text.Contains("\"id\": 9170", StringComparison.Ordinal)
            ? text.Replace("\"id\": 9170", "\"id\": 0", StringComparison.Ordinal)
            : text;
        pipeline.Confirm();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).StartsWith("It is not known whether orders-api CI started a run: Azure DevOps accepted it but named no run.");
        await Assert.That(form.StartedRun).IsNull();
        await Assert.That(opener.Opened).IsEmpty();
    }

    [Test]
    public async Task A_profile_applied_while_the_dialog_is_open_that_makes_it_a_deploy_pipeline_stops_the_send()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartFromRunAsync(test, page, 9120);
        await CheckAsync(form);
        await Assert.That(pipeline.CanConfirm).IsTrue();

        var profile = test.Services.Connection.Primary!.Profile;
        await Assert.That(test.Services.Connection.ApplyProfile(profile with { Deployments = profile.Deployments! with { Deploy = new DevOpsDeck.App.Shared.Profiles.DeploySettings(41) } }, null)).IsTrue();

        await Assert.That(form.Problem).IsEqualTo(RunPipelineRules.DeployPipelineReason);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
        await Assert.That(Sent(fixtures).Count(b => !b.Body.Contains("previewRun", StringComparison.Ordinal))).IsEqualTo(0);
    }

    [Test]
    public async Task A_tag_is_sent_as_a_tag_and_a_tag_name_typed_alone_is_said_to_be_a_branch()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var form = await StartFromRunAsync(test, page, 9120);
        await Assert.That(form.Branch.Note).EndsWith("A name is a branch; for a tag type refs/tags/<name>.");

        // v2.8.0 is a tag the runs name: typed alone it is the branch refs/heads/v2.8.0, and the field says how to give the tag.
        await Assert.That(form.Fill("branch:v2.8.0")).IsTrue();
        await Assert.That(form.Branch.Warning).IsEqualTo("v2.8.0 is a tag: type refs/tags/v2.8.0 to run at it. As typed it is the branch refs/heads/v2.8.0.");
        await Assert.That(pipeline.PendingDetails!).Contains("\"refName\":\"refs/heads/v2.8.0\"");

        await Assert.That(form.Fill("branch:refs/tags/v2.8.0")).IsTrue();
        await Assert.That(form.Branch.Warning).IsNull();
        await Assert.That(form.Subject).IsEqualTo("orders-api CI · refs/tags/v2.8.0");
        await Assert.That(pipeline.PendingDetails!).IsEqualTo($"POST {Runs41}\n{{\"resources\":{{\"repositories\":{{\"self\":{{\"refName\":\"refs/tags/v2.8.0\"}}}}}}}}");
    }

    [Test]
    public async Task A_pipeline_id_below_one_is_refused_in_words_and_nothing_is_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var before = fixtures.Requests.Count;

        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "0")).IsTrue();
        await page.WhenLoadedAsync();

        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("There is no pipeline 0: a pipeline's id is a whole number from 1.");
        await Assert.That(fixtures.Requests.Skip(before)).IsEmpty();
    }

    [Test]
    public async Task A_variable_the_answer_does_not_mark_as_not_secret_is_not_offered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        fixtures.Capture.MapBody = (uri, text) => uri.Contains("/build/definitions/41", StringComparison.Ordinal)
            ? System.Text.RegularExpressions.Regex.Replace(text, "(\"runIntegrationTests\":\\s*\\{\\s*\"allowOverride\":\\s*true,)\\s*\"isSecret\":\\s*false,", "$1")
            : text;

        var form = await StartFromRunAsync(test, page, 9120);
        // The answer's edit took (on LF and CRLF checkouts alike): one variable fewer offered, one more counted as hidden.
        await Assert.That(form.Variables.Select(v => v.Name)).IsEquivalentTo(["buildConfiguration"]);
        await Assert.That(form.HiddenCount).IsEqualTo(3);
    }

    [Test]
    public async Task Starting_run_new_while_another_dialog_is_open_says_finish_it_first()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        var first = await StartFromRunAsync(test, page, 9120);
        var before = fixtures.Requests.Count;
        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "43")).IsTrue();
        await page.WhenLoadedAsync();

        await Assert.That(pipeline.Pending!.Form).IsSameReferenceAs(first);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(RunPipeline.BusyText);
        await Assert.That(fixtures.Requests.Skip(before)).IsEmpty();
    }

    [Test]
    public async Task Another_dialog_opened_while_the_pipeline_is_read_keeps_it_and_says_finish_it_first()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/build/definitions/43", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "43")).IsTrue();
        var other = ActionRequest.ForWrite("Do it?", "It happens.", new WriteRequest("PUT", new Uri("https://dev.azure.com/fabrikam-sample/x"), "{}"), "subject", "Do", _ => Task.CompletedTask);
        _ = pipeline.RunAsync(other);
        release.SetResult();
        await page.WhenLoadedAsync();

        await Assert.That(pipeline.Pending).IsSameReferenceAs(other);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo(RunPipeline.BusyText);
        pipeline.Cancel();
    }

    [Test]
    public async Task A_second_start_stops_the_first_read_and_the_pane_says_it_is_reading()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/build/definitions/", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;

        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "41")).IsTrue();
        await Assert.That(page.Panel.Detail.RunNewPreparing).IsEqualTo("Reading orders-api CI for Run new…");
        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "43")).IsTrue();
        await Assert.That(page.Panel.Detail.RunNewPreparing).IsEqualTo("Reading search-indexer CI for Run new…");
        release.SetResult();
        await page.WhenLoadedAsync();

        // One dialog, the second's; the first read's answer opens nothing.
        var form = (RunPipelineForm)(await pipeline.WhenConfirmingAsync()).Form!;
        await Assert.That(form.PipelineId).IsEqualTo(43);
        await Assert.That(page.Panel.Detail.RunNewPreparing).IsNull();
        pipeline.Cancel();
        await pipeline.LastRun;
        await Assert.That(pipeline.Pending).IsNull();

        // Leaving the page stops a read under way: no dialog opens from it.
        var held = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/build/definitions/", StringComparison.Ordinal) ? held.Task : Task.CompletedTask;
        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "42")).IsTrue();
        page.OnHidden();
        held.SetResult();
        await page.Panel.Detail.WhenPreparedAsync();
        await Assert.That(pipeline.Pending).IsNull();
        await Assert.That(page.Panel.Detail.RunNewPreparing).IsNull();
    }

    [Test]
    public async Task A_deploy_pipeline_is_refused_with_the_deployments_page_and_nothing_is_read()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var profile = fixtures.Connection.Profile;

        // The profile's deploy (51), redeploy (53), app deploy (54) and target (50) pipelines.
        await Assert.That(DeployPipelines.Of(profile.Deployments)).IsEquivalentTo([50, 51, 53, 54], CollectionOrdering.Any);

        // 9131: orders-api Deploy (51).
        await Assert.That(page.StartAction("select-run:9131")).IsTrue();
        var detail = page.Panel.Detail;
        await Assert.That(detail.RunNewAction.UnavailableReason).IsEqualTo(RunPipelineRules.DeployPipelineReason);
        await Assert.That(detail.RunNewAction.UnavailableReason!).StartsWith("Use Deploy on the Deployments page");
        var before = fixtures.Requests.Count;
        detail.StartAction(PipelineActions.RunNew.Name);
        await page.WhenLoadedAsync();
        await Assert.That(test.Services.Actions.Pending).IsNull();

        // Nor from the palette's action, which says why in the toast, and the palette lists no deploy pipeline.
        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "51")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo(RunPipelineRules.DeployPipelineReason);
        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "web Deploy")).IsTrue();
        await page.WhenLoadedAsync();
        await Assert.That(test.Services.Actions.Pending).IsNull();
        await Assert.That(fixtures.Requests.Skip(before).Any(r => r.Contains("/build/definitions/", StringComparison.Ordinal))).IsFalse();
        await Assert.That(page.Panel.RunnablePipelines().Select(p => p.Id)).IsEquivalentTo([41, 42, 43, 44, 45, 52], CollectionOrdering.Any);
    }

    [Test]
    public async Task The_palette_runs_a_pipeline_at_its_default_branch()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new DevOpsDeck.App.Shell.ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new DevOpsDeck.App.Shell.MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(PipelinesFeature.PageKey);
        await shell.WhenIdleAsync();

        var titles = shell.BuildCommands().Select(c => c.Title).ToList();
        await Assert.That(titles).Contains("Run pipeline: search-indexer CI…");
        await Assert.That(titles.Where(t => t.StartsWith("Run pipeline: ", StringComparison.Ordinal) && t.Contains("Deploy", StringComparison.Ordinal))).IsEmpty();

        shell.BuildCommands().Single(c => c.Title == "Run pipeline: search-indexer CI…").Run();
        await ((PipelinesViewModel)shell.CurrentPage!).WhenLoadedAsync();
        var form = (RunPipelineForm)(await test.Services.Actions.WhenConfirmingAsync()).Form!;
        await Assert.That(form.Branch.Text).IsEqualTo("develop");
        await Assert.That(form.Variables.Select(v => v.Name)).IsEquivalentTo(["indexName"]);
    }

    [Test]
    public async Task A_disabled_pipeline_cannot_be_sent_and_a_paused_one_says_its_run_waits()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        var pipeline = test.Services.Actions;

        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "45")).IsTrue();
        await page.WhenLoadedAsync();
        var disabled = (RunPipelineForm)(await pipeline.WhenConfirmingAsync()).Form!;
        await Assert.That(disabled.Problem).IsEqualTo("docs-site CI is disabled, so Azure DevOps queues no run of it; enable it in its settings first.");
        await CheckAsync(disabled);
        await Assert.That(disabled.State).IsEqualTo(DryRunState.NotChecked);
        await Assert.That(pipeline.CanConfirm).IsFalse();
        pipeline.Cancel();
        await pipeline.LastRun;

        await Assert.That(page.StartAction(ProjectPipelineRunPanel.RunPipelineAction + "web Nightly")).IsTrue();
        await page.WhenLoadedAsync();
        var paused = (RunPipelineForm)(await pipeline.WhenConfirmingAsync()).Form!;
        await Assert.That(paused.Warning).IsEqualTo("web Nightly is paused: the run is queued but does not start until the pipeline is resumed.");
        await Assert.That(paused.Problem).IsNull();
        await Assert.That(Sent(fixtures)).IsEmpty();
    }

    [Test]
    public async Task A_branch_that_does_not_exist_is_refused_by_the_dry_run_in_words()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);

        var form = await StartFromRunAsync(test, page, 9120);
        await Assert.That(form.Fill("branch:does-not-exist")).IsTrue();
        await Assert.That(form.Branch.Warning).IsEqualTo("Not a branch or tag seen in the runs the app holds; the dry run checks that it exists.");
        await CheckAsync(form);

        await Assert.That(form.State).IsEqualTo(DryRunState.Refused);
        await Assert.That(form.CheckMessage!).StartsWith("Azure DevOps refused the dry run; nothing else was sent. Azure DevOps refused the run of orders-api CI at does-not-exist. Azure DevOps answered with HTTP 400.");
        await Assert.That(form.CheckMessage!).Contains("Unable to resolve the reference 'refs/heads/does-not-exist'");
        await Assert.That(test.Services.Actions.CanConfirm).IsFalse();
        await Assert.That(Sent(fixtures).Count).IsEqualTo(1);
    }

    [Test]
    public async Task No_permission_to_queue_is_said_in_words_and_nothing_opens()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var opener = new RecordingOpener();
        using var page = await OpenAsync(test, opener);
        var pipeline = test.Services.Actions;

        var form = await StartFromRunAsync(test, page, 9120);
        await CheckAsync(form);
        fixtures.Capture.Status = (method, uri) => method == "POST" && uri.StartsWith(Runs41[..^"?api-version=7.1".Length], StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        pipeline.Confirm();

        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).StartsWith("Nothing was queued. You have no permission to queue orders-api CI");
        await Assert.That(opener.Opened).IsEmpty();
    }

    [Test]
    public async Task A_pipeline_that_cannot_be_read_still_opens_at_the_runs_branch_without_variables()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        fixtures.Capture.Status = (method, uri) => method == "GET" && uri.Contains("/build/definitions/41", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;

        var form = await StartFromRunAsync(test, page, 9120);
        await Assert.That(form.Branch.Text).IsEqualTo("feature/retry-policy");
        await Assert.That(form.Variables).IsEmpty();
        await Assert.That(form.ReadFailure).IsNotNull();
        await Assert.That(form.VariablesNote).StartsWith("Could not read the pipeline's variables, so none can be set; the run uses their values.");
        await Assert.That(form.Problem).IsNull();
    }

    [Test]
    public async Task Rules_name_the_ref_the_start_branch_and_failures()
    {
        await Assert.That(RunPipelineRules.RefName("main")).IsEqualTo("refs/heads/main");
        await Assert.That(RunPipelineRules.RefName(" release/2.8 ")).IsEqualTo("refs/heads/release/2.8");
        await Assert.That(RunPipelineRules.RefName("refs/tags/v2.8.0")).IsEqualTo("refs/tags/v2.8.0");
        await Assert.That(RunPipelineRules.RefName("")).IsNull();
        await Assert.That(RunPipelineRules.RefName("my branch")).IsNull();
        await Assert.That(RunPipelineRules.RefName("a..b")).IsNull();
        await Assert.That(RunPipelineRules.RefName("feature/")).IsNull();
        await Assert.That(RunPipelineRules.RefName("refs/")).IsNull();

        // A pull request's merge ref is the pull request's to queue: the pipeline's default branch instead.
        await Assert.That(RunPipelineRules.StartBranch("refs/pull/4840/merge", "refs/heads/main")).IsEqualTo("main");
        await Assert.That(RunPipelineRules.StartBranch("refs/heads/feature/x", "refs/heads/main")).IsEqualTo("feature/x");
        await Assert.That(RunPipelineRules.StartBranch(null, null)).IsEqualTo(string.Empty);

        // A cause is named from the status or from the pipeline the app read, never from the message's words: a refusal
        // that mentions "disabled" or "reference" about something else reads neutrally.
        var serviceConnection = new AdoApiException(AdoErrorKind.Unexpected, "The service connection is disabled.", HttpStatusCode.BadRequest);
        await Assert.That(RunPipelineRules.RefusalText(serviceConnection, "orders-api CI", "refs/heads/main", DefinitionQueueStatus.Enabled))
            .IsEqualTo("Azure DevOps refused the run of orders-api CI at main. The service connection is disabled.");
        var template = new AdoApiException(AdoErrorKind.Unexpected, "Could not resolve the template reference.", HttpStatusCode.BadRequest);
        await Assert.That(RunPipelineRules.RefusalText(template, "orders-api CI", "refs/heads/main", null)).DoesNotContain("could not find");
        await Assert.That(RunPipelineRules.RefusalText(serviceConnection, "docs-site CI", "refs/heads/main", DefinitionQueueStatus.Disabled))
            .StartsWith("docs-site CI is disabled, so Azure DevOps queues no run of it");
        var forbidden = new AdoApiException(AdoErrorKind.Forbidden, "No access.", HttpStatusCode.Forbidden);
        await Assert.That(RunPipelineRules.RefusalText(forbidden, "orders-api CI", null, null)).StartsWith("You have no permission to queue orders-api CI");

        // Only a 4xx is a stated refusal; no answer, a 5xx or an unreadable 2xx leaves the outcome unknown.
        await Assert.That(RunPipelineRules.IsStatedRefusal(serviceConnection)).IsTrue();
        await Assert.That(RunPipelineRules.IsStatedRefusal(new AdoApiException(AdoErrorKind.RateLimited, "Slow down.", HttpStatusCode.TooManyRequests))).IsTrue();
        await Assert.That(RunPipelineRules.IsStatedRefusal(new AdoApiException(AdoErrorKind.Server, "Error.", HttpStatusCode.GatewayTimeout))).IsFalse();
        await Assert.That(RunPipelineRules.IsStatedRefusal(new AdoApiException(AdoErrorKind.Network, "No answer."))).IsFalse();
        await Assert.That(RunPipelineRules.IsStatedRefusal(new AdoApiException(AdoErrorKind.Unexpected, "Unreadable.", HttpStatusCode.OK))).IsFalse();
    }

    internal static async Task<RunPipelineForm> StartFromRunAsync(TestServices test, PipelinesViewModel page, int run)
    {
        await Assert.That(page.StartAction($"select-run:{run}")).IsTrue();
        await Assert.That(page.StartAction(PipelineActions.RunNew.Name)).IsTrue();
        await page.WhenLoadedAsync();
        var request = await test.Services.Actions.WhenConfirmingAsync();
        return (RunPipelineForm)request.Form!;
    }

    internal static async Task<PipelinesViewModel> OpenAsync(TestServices test, IItemOpener? opener = null)
    {
        test.Services.Connection.LoadSaved();
        var page = new PipelinesViewModel(test.Services.Connection.Primary!, test.Services, new PaneFocus { Opener = opener });
        page.OnShown();
        await page.WhenLoadedAsync();
        return page;
    }

    private static async Task CheckAsync(ActionForm form)
    {
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
    }

    private static List<(string Method, string Uri, string Body)> Sent(DefaultFixtures fixtures) =>
        [.. fixtures.Bodies.Where(b => b.Uri.Contains("/_apis/pipelines/", StringComparison.Ordinal))];

    private sealed class RecordingOpener : IItemOpener
    {
        public List<ItemRef> Opened { get; } = [];

        public IItemTab? OpenBeside(ItemRef item)
        {
            Opened.Add(item);
            return null;
        }
    }
}
