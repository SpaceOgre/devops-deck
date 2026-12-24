using System.Net;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Pipelines;

/// <summary>Runs, a run, a log and what My work has of them: what is read, when, and what is said about it.</summary>
public sealed class PipelinesTests
{
    private const string Build = "/_apis/build/";
    private const string Approvals = "/_apis/pipelines/";
    private const string Tests = "/_apis/test/";

    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task The_place_groups_the_runs_and_chooses_without_a_request()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.Pipelines;
        await page.OpenAsync();
        await Assert.That(phone.Unanswered).IsEmpty();
        Console.WriteLine($"Pipelines: {phone.Requests.Count} requests, {page.Runs.Value!.Count} runs\n{string.Join('\n', phone.Requests)}\n{string.Join('\n', page.Runs.Value)}");
        var requests = phone.Requests.Count;

        await Assert.That(page.Scope).IsEqualTo(PipelineRunScope.Mine);
        await Assert.That(page.Running.Concat(page.Finished).All(r => r.IsMine)).IsTrue();
        await Assert.That(page.Running.All(r => r.IsActive)).IsTrue();
        await Assert.That(page.Finished.Any(r => r.IsActive)).IsFalse();
        var failed = page.Finished.Single(r => r.Id == 9117);
        await Assert.That((failed.Pipeline, failed.Branch, failed.Note, failed.NoteStatus)).IsEqualTo(("search-indexer CI", "feature/synonyms", "Integration tests failed", StatusKind.Failed));

        var mine = page.Finished.Count;
        page.Show(PipelineRunScope.Everyone);
        await Assert.That(page.Finished.Count).IsGreaterThan(mine);
        await Assert.That(page.Running.Any(r => r.Note?.StartsWith("Waits for approval on ", StringComparison.Ordinal) == true && r.NoteStatus == StatusKind.Waiting)).IsTrue();
        var one = page.Pipelines.Single(p => p.Name == "search-indexer CI");
        page.Show(one);
        await Assert.That(page.Running.Concat(page.Finished).Select(r => r.PipelineId).Distinct()).IsEquivalentTo([one.Id]);
        await Assert.That(page.Running.Count + page.Finished.Count).IsEqualTo(one.Runs);
        page.Show((PipelineChoice?)null);

        await page.OpenAsync();
        await Assert.That(phone.Requests.Count).IsEqualTo(requests);
    }

    [Test]
    public async Task Every_run_of_the_place_opens()
    {
        using var phone = new InventedPhone();
        await phone.Session.Pipelines.OpenAsync();
        var wrong = new List<string>();
        foreach (var row in phone.Session.Pipelines.Runs.Value!)
        {
            var run = phone.Session.Run(row.Id);
            await run.OpenAsync();
            if (run.Run.Trouble is not null || run.Stages.Trouble is not null || run.Run.Value?.Id != row.Id)
            {
                wrong.Add($"{row.Id}: {run.Run.Trouble?.Text ?? run.Stages.Trouble?.Text}");
            }
        }

        await Assert.That(wrong).IsEmpty();
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    [Test]
    public async Task My_work_has_what_waits_for_me_and_what_failed()
    {
        using var phone = new InventedPhone();
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(phone.Unanswered).IsEmpty();
        var mine = phone.Session.MyRuns;
        var ours = phone.Requests.Where(IsPipelines).ToList();
        Console.WriteLine($"My work: {phone.Requests.Count} requests, {ours.Count} for pipelines\n{string.Join('\n', phone.Requests)}\n{string.Join('\n', mine.ShownApprovals)}\n{string.Join('\n', mine.ShownFailed)}");

        await Assert.That(mine.ShownApprovals.Select(a => a.RunId)).IsEquivalentTo(new int?[] { 9130, 9131 });
        await Assert.That(mine.ShownApprovals.Select(a => a.Title)).Contains("orders-api Deploy to Test, v2.8.0");
        await Assert.That(mine.ShownFailed.Select(r => r.Id)).Contains(9117);
        await Assert.That(mine.ShownFailed.Single(r => r.Id == 9125).Note).IsEqualTo("Deploy to Prod rejected");
        await Assert.That(mine.ShownFailed.Select(r => r.Id)).DoesNotContain(9114);
        await Assert.That(mine.ShownFailed.Count).IsLessThanOrEqualTo(MyRuns.MaxFailed);
        await Assert.That(mine.Missing).IsNull();

        // Fresh, nothing is asked; pulled down, only the two lists: what an approval and a finished run are does not change.
        var before = phone.Requests.Count;
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(phone.Requests.Count).IsEqualTo(before);
        await phone.Session.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(phone.Requests.Skip(before).Count(IsPipelines)).IsEqualTo(2);
        await phone.Session.RefreshAsync(Place.PullRequests, pulled: true);
        await Assert.That(phone.Requests.Skip(before).Count(IsPipelines)).IsEqualTo(2);
    }

    /// <summary>A token from before the app had pipelines, refused as Azure DevOps may do it: with a 401 or a 403.</summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task An_old_token_loses_only_the_pipelines(HttpStatusCode refusal)
    {
        using var phone = _watched.Open(p => IsPipelines(p) ? new HttpResponseMessage(refusal) : null);
        var (session, lists) = (phone.Session, phone.Session.Lists);
        await session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(lists.TroubleOf(Place.MyWork)).IsNull();
        await Assert.That(lists.ToReview.Value!).IsNotEmpty();
        await Assert.That(lists.WorkItems.Value!).IsNotEmpty();
        await Assert.That(session.MyRuns.ShownApprovals).IsEmpty();
        await Assert.That(session.MyRuns.ShownFailed).IsEmpty();
        await Assert.That(session.MyRuns.Missing!).Contains("this token does not read them");

        await session.Pipelines.OpenAsync();
        await Assert.That(session.Pipelines.Runs.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(session.Pipelines.Runs.Trouble.Text).Contains("Build: Read");

        // Everything else reads as before, and a run's link has the browser.
        await session.PullRequest(4821).OpenAsync();
        await session.Sprints.OpenAsync();
        await session.Code.OpenAsync();
        await Assert.That(session.PullRequest(4821).Details.Trouble).IsNull();
        await Assert.That(session.PullRequest(4821).Files.Trouble).IsNull();
        await Assert.That(session.Sprints.Trouble).IsNull();
        await Assert.That(session.Code.Trouble).IsNull();
        await Assert.That(session.ScreenFor(session.RunAddress(9117))).IsNull();
        await Assert.That(session.ScreenFor(new Uri("https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4102"))).IsNotNull();
    }

    /// <summary>Refused twice, My work asks no more: a token without the scope costs it nothing. The place asks, and brings it back.</summary>
    [Test]
    public async Task What_is_refused_twice_is_left_out_until_the_place_reads_it()
    {
        var refuses = true;
        using var phone = _watched.Open(p => refuses && IsPipelines(p) ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null);
        for (var i = 0; i < 2; i++)
        {
            _watched.Clear();
            await phone.Session.RefreshAsync(Place.MyWork, pulled: true);
            await Assert.That(_watched.Asked.Count(IsPipelines)).IsEqualTo(2);
        }

        _watched.Clear();
        await phone.Session.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(_watched.Asked.Where(IsPipelines)).IsEmpty();

        refuses = false;
        _watched.Time.Advance(TimeSpan.FromMinutes(3));
        await phone.Session.Pipelines.OpenAsync();
        await Assert.That(phone.Session.Pipelines.Runs.Trouble).IsNull();
        await Assert.That(phone.Session.ScreenFor(phone.Session.RunAddress(9117))).IsEqualTo(phone.Session.MyRuns.Failed.Trouble is null ? new RunScreen(9117) : null);
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        await Assert.That(phone.Session.MyRuns.ShownFailed).IsNotEmpty();
        await Assert.That(phone.Session.MyRuns.Missing).IsNull();
    }

    /// <summary>A server that has no answer is no refusal: nothing is left out, and what was read stays.</summary>
    [Test]
    public async Task Another_failure_leaves_nothing_out()
    {
        var fails = false;
        using var phone = _watched.Open(p => fails && IsPipelines(p) ? new HttpResponseMessage(HttpStatusCode.BadRequest) : null);
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        fails = true;
        for (var i = 0; i < 3; i++)
        {
            _watched.Clear();
            await phone.Session.RefreshAsync(Place.MyWork, pulled: true);
            await Assert.That(_watched.Asked.Where(IsPipelines)).IsNotEmpty();
        }

        await Assert.That(phone.Session.MyRuns.ShownFailed).IsNotEmpty();
        await Assert.That(phone.Session.MyRuns.Missing!).Contains("could not be read");
        await Assert.That(phone.Session.Lists.TroubleOf(Place.MyWork)).IsNull();
    }

    [Test]
    public async Task A_failed_run_says_what_failed_first_and_why()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.Run(9117);
        await page.OpenAsync();
        await Assert.That(phone.Unanswered).IsEmpty();
        Console.WriteLine($"Run 9117: {phone.Requests.Count} requests\n{string.Join('\n', phone.Requests)}\n{page.Problem?.Title}\n{string.Join('\n', page.Problem?.Lines ?? [])}");
        await Assert.That(page.Problem!.Title).IsEqualTo("Integration tests failed");
        await Assert.That(page.Problem.Status).IsEqualTo(StatusKind.Failed);
        await Assert.That(page.Problem.Lines[0]).Contains("tests failed");
        await Assert.That(page.WantsTests).IsTrue();
        await Assert.That(page.Tests.Value!.Failed).IsNotEmpty();
        await Assert.That(page.Address.AbsoluteUri).EndsWith("buildId=9117");

        // It is finished: again it is only asked whether it still is the same.
        var before = phone.Requests.Count;
        await page.OpenAsync();
        await Assert.That(phone.Requests.Count).IsEqualTo(before);
    }

    [Test]
    public async Task A_finished_run_is_not_read_whole_again()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Run(9117);
        await page.OpenAsync();
        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);
        _watched.Clear();
        await page.RefreshAsync();
        await Assert.That(_watched.Asked.Count).IsGreaterThan(2);
    }

    /// <summary>A rejection and an approval that ran out are said as on the desktop, and are not called a failure.</summary>
    [Test]
    [Arguments(9125, "reject")]
    [Arguments(9124, "time")]
    public async Task A_stage_that_was_stopped_says_by_what(int id, string word)
    {
        using var phone = new InventedPhone();
        var page = phone.Session.Run(id);
        await page.OpenAsync();
        await Assert.That(page.Run.Value!.Id).IsEqualTo(id);
        await Assert.That(page.Shown!.IsActive).IsFalse();
        await Assert.That(page.Problem).IsNotNull();
        var said = $"{page.Problem!.Title}. {string.Join(' ', page.Problem.Lines)}";
        Console.WriteLine($"{id}: {said}");
        await Assert.That(said.ToLowerInvariant()).Contains(word);
        await Assert.That(phone.Unanswered).IsEmpty();
    }

    /// <summary>What waits for me is only shown. The run knows the approval when My work read it.</summary>
    [Test]
    public async Task A_run_that_waits_for_me_says_so()
    {
        using var phone = new InventedPhone();
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        var page = phone.Session.Run(9131);
        await page.OpenAsync();
        await Assert.That(page.Waiting!.Name).IsEqualTo("Deploy to Test");
        await Assert.That(page.MyApproval!.Title).IsEqualTo("orders-api Deploy to Test, v2.8.0");
        await Assert.That(page.WantsTests).IsFalse();
        await Assert.That(phone.Unanswered).IsEmpty();
        await Assert.That(phone.Requests.Where(r => r.StartsWith("PATCH ", StringComparison.Ordinal))).IsEmpty();
    }

    /// <summary>Only the tests need another scope: the run, its stages and its logs are there without it.</summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task Without_the_scope_for_tests_only_the_tests_are_missing(HttpStatusCode refusal)
    {
        using var phone = _watched.Open(p => p.Contains(Tests, StringComparison.Ordinal) ? new HttpResponseMessage(refusal) : null);
        var page = phone.Session.Run(9117);
        await page.OpenAsync();
        await Assert.That(page.Run.Trouble).IsNull();
        await Assert.That(page.Problem!.Title).IsEqualTo("Integration tests failed");
        await Assert.That(page.Tests.Trouble!.Kind).IsEqualTo(TroubleKind.MissingScope);
        await Assert.That(page.Tests.Trouble.Text).Contains("Test Management: Read");
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();
    }

    [Test]
    public async Task A_run_that_is_gone_is_said_to_be()
    {
        using var phone = _watched.Open(p => p.Contains(Build, StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"count\":0,\"value\":[]}", System.Text.Encoding.UTF8, "application/json") } : null);
        var page = phone.Session.Run(4);
        await page.OpenAsync();
        await Assert.That(page.Run.Trouble!.Kind).IsEqualTo(TroubleKind.CannotBeRead);
        await Assert.That(page.Shown).IsNull();
    }

    [Test]
    public async Task A_failed_steps_log_begins_at_its_first_error_and_is_stored_nowhere()
    {
        using var phone = _watched.Open();
        await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
        var run = phone.Session.Run(9117);
        await run.OpenAsync();
        var step = run.Shown!.Stages!.SelectMany(s => s.Jobs ?? []).SelectMany(j => j.Steps).First(s => s.Result == App.Features.Pipelines.StageResult.Failed);
        _watched.Clear();
        var page = phone.Session.Log(new LogScreen(9117, step.LogId!.Value));
        await page.OpenAsync();
        await Assert.That(_watched.Asked.Count).IsEqualTo(1);
        await Assert.That(page.Place!.Name).IsEqualTo(step.Name);
        await Assert.That(page.Log.Value!.FirstError).IsNotNull();
        await Assert.That(page.Find.Target!.Value.Number).IsEqualTo($"{page.Log.Value.FirstError}");
        var error = page.Rows.OfType<CodeRow>().First(r => r.Log == App.Shared.Design.LogText.LogLineKind.Error);

        _watched.Time.Advance(TimeSpan.FromMinutes(5));
        _watched.Clear();
        await page.OpenAsync();
        await Assert.That(_watched.Asked).IsEmpty();

        await phone.Store.InUse;
        var stored = WatchedPhone.TextIn(phone.Folder);
        await Assert.That(stored).Contains("search-indexer CI");
        await Assert.That(stored).DoesNotContain(error.Text);
        await Assert.That(stored).DoesNotContain(run.Tests.Value!.Failed[0].Name);
    }

    /// <summary>After a restart nothing but the numbers is known: the log reads its run for its name.</summary>
    [Test]
    public async Task A_log_alone_finds_its_step()
    {
        using var phone = new InventedPhone();
        var page = phone.Session.Log(new LogScreen(9120, 5));
        await page.OpenAsync();
        await Assert.That(page.Run).IsNotNull();
        phone.Session.Keep([new PlaceScreen(Place.Pipelines)]);
        await Assert.That(phone.Session.Log(new LogScreen(9120, 5))).IsNotSameReferenceAs(page);
    }

    /// <summary>A long log is cut on the phone well before it is on the desktop, and says so.</summary>
    [Test]
    public async Task A_long_log_shows_its_end()
    {
        await Assert.That(LogPage.Limits.MaxDownloadBytes).IsLessThanOrEqualTo(2 * 1024 * 1024);
        await Assert.That(LogPage.Limits.MaxLines).IsLessThan(App.Features.Pipelines.LoadJobLog.Limits.MaxLines);
        var text = string.Join('\n', Enumerable.Range(1, 12_000).Select(i => $"2026-12-14T08:40:00.0000000Z line {i}"));
        using var phone = _watched.Open(p => p.EndsWith("/logs/12", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, System.Text.Encoding.UTF8, "text/plain") } : null);
        var page = phone.Session.Log(new LogScreen(9117, 12));
        await page.OpenAsync();
        await Assert.That(page.Log.Trouble).IsNull();
        await Assert.That(page.Rows.OfType<CodeRow>().Count()).IsEqualTo(LogPage.Limits.MaxLines);
        await Assert.That(page.Rows.OfType<CodeRow>().Last().Number).IsEqualTo("12000");
        await Assert.That(((NoteRow)page.Rows[0]).Text).Contains("5,000");
    }

    /// <summary>The rows of before are there at once after a restart, and nothing of what the token may no longer read.</summary>
    [Test]
    public async Task What_was_read_is_there_at_the_next_start()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        await phone.App.Session!.RefreshAsync(Place.MyWork, pulled: false);
        await phone.App.Session.Pipelines.OpenAsync();
        phone.Invented.Pretends = Pretend.NoNetwork;
        var again = phone.Again();
        await again.StartAsync();
        await Assert.That(again.Session!.MyRuns.ShownApprovals.Count).IsEqualTo(2);
        await Assert.That(again.Session.Pipelines.Finished).IsNotEmpty();

        phone.Invented.Pretends = Pretend.NoPipelineScope;
        await again.Session.RefreshAsync(Place.MyWork, pulled: true);
        await Assert.That(again.Session.MyRuns.ShownApprovals).IsEmpty();
        await Assert.That(again.Links.Receive("https://dev.azure.com/fabrikam-sample/Sample%20Project/_build/results?buildId=9117", isShared: false).Browser).IsNotNull();
    }

    private static bool IsPipelines(string request) =>
        request.Contains(Build, StringComparison.Ordinal) || request.Contains(Approvals, StringComparison.Ordinal) || request.Contains(Tests, StringComparison.Ordinal);
}
