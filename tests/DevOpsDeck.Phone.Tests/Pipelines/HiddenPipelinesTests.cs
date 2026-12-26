using System.Net;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Tests.Team;

namespace DevOpsDeck.Phone.Tests.Pipelines;

/// <summary>Pipelines hidden from the list of runs: what is asked, when, what is kept, and what it leaves alone.</summary>
public sealed class HiddenPipelinesTests
{
    private const string Definitions = "/_apis/build/definitions";

    private const string Everything = "Every pipeline is hidden. Show all pipelines to see their runs.";

    private readonly WatchedPhone _watched = new();

    [Test]
    public async Task With_nothing_hidden_the_list_is_asked_as_before()
    {
        using var phone = _watched.Open();
        await phone.Session.Pipelines.OpenAsync();
        await Assert.That(_watched.Asked.Count(a => a.Contains(Definitions, StringComparison.Ordinal))).IsEqualTo(0);
        await Assert.That(phone.Requests.Any(r => r.Contains("definitions=", StringComparison.Ordinal))).IsFalse();
        await Assert.That(phone.Session.Pipelines.HiddenText).IsNull();
        await Assert.That(phone.Session.Pipelines.HidingNote).IsNull();
    }

    [Test]
    public async Task Hidden_runs_go_at_once_and_several_taps_are_one_request()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Pipelines;
        page.Show(PipelineRunScope.Everyone);
        await page.OpenAsync();
        var all = page.Pipelines.ToList();
        var before = page.Running.Count + page.Finished.Count;
        var asked = phone.Requests.Count;

        foreach (var pipeline in all.Take(3))
        {
            page.Hide(pipeline);
        }

        var gone = all.Take(3).Sum(p => p.Runs);
        await Assert.That(page.Running.Count + page.Finished.Count).IsEqualTo(before - gone!.Value);
        await Assert.That(page.HiddenText).IsEqualTo("3 pipelines are hidden");
        await Assert.That(page.Pipelines.Select(p => p.Id)).IsEquivalentTo(all.Skip(3).Select(p => p.Id));
        await Assert.That(page.HiddenPipelines.Select(p => p.Name)).IsEquivalentTo(all.Take(3).Select(p => p.Name));
        await Assert.That(phone.Requests.Count).IsEqualTo(asked);

        _watched.Time.Advance(PipelinesPage.HideRest);
        await page.Rested;

        var lists = phone.Requests.Skip(asked).Where(r => r.Contains("definitions=", StringComparison.Ordinal)).ToList();
        await Assert.That(lists.Count).IsEqualTo(1);
        await Assert.That(phone.Requests.Skip(asked).Count(r => r.Contains(Definitions, StringComparison.Ordinal))).IsEqualTo(1);
        foreach (var hidden in all.Take(3))
        {
            await Assert.That(Uri.UnescapeDataString(lists[0]).Split("definitions=")[1].Split('&')[0].Split(',')).DoesNotContain(hidden.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // Read for this hide-list: nothing to say, and nothing more to read.
        await Assert.That(page.HidingNote).IsNull();
        asked = phone.Requests.Count;
        await page.OpenAsync();
        await Assert.That(phone.Requests.Count).IsEqualTo(asked);
    }

    [Test]
    public async Task One_shown_again_is_said_to_be_missing_until_it_is_read()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Pipelines;
        page.Show(PipelineRunScope.Everyone);
        await page.OpenAsync();
        var one = page.Pipelines.Single(p => p.Name == "search-indexer CI");
        page.Hide(one);
        _watched.Time.Advance(PipelinesPage.HideRest);
        await page.Rested;

        page.Unhide(page.HiddenPipelines.Single());
        await Assert.That(page.HidingNote).IsNotNull();
        await Assert.That(page.Pipelines.Single(p => p.Id == one.Id).Runs).IsNull();
        await Assert.That(page.HiddenText).IsNull();

        _watched.Time.Advance(PipelinesPage.HideRest);
        await page.Rested;
        await Assert.That(page.HidingNote).IsNull();
        await Assert.That(page.Pipelines.Single(p => p.Id == one.Id).Runs).IsEqualTo(one.Runs);
    }

    [Test]
    public async Task Hiding_the_chosen_one_shows_all_again()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Pipelines;
        page.Show(PipelineRunScope.Everyone);
        await page.OpenAsync();
        var one = page.Pipelines[0];
        page.Show(one);
        page.Hide(one);
        await Assert.That(page.Pipeline).IsNull();
    }

    [Test]
    public async Task With_every_pipeline_hidden_the_desktops_sentence_stands_and_no_runs_are_asked_for()
    {
        using var phone = _watched.Open();
        var page = phone.Session.Pipelines;
        page.Follow([41, 42, 43, 44, 45, 46, 50, 51, 52, 53, 54], _ => { });
        await page.OpenAsync();
        await Assert.That(page.HidingNote).IsEqualTo(Everything);
        await Assert.That(page.None).IsNull();
        await Assert.That(page.Running.Count + page.Finished.Count).IsEqualTo(0);
        await Assert.That(_watched.Asked.Any(a => a.EndsWith("/_apis/build/builds", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task Without_the_list_of_pipelines_the_hidden_ones_are_still_left_out_and_it_says_so()
    {
        using var phone = _watched.Open(path => path.EndsWith(Definitions, StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null);
        var page = phone.Session.Pipelines;
        page.Show(PipelineRunScope.Everyone);
        page.Follow([43], _ => { });
        await page.OpenAsync();
        await Assert.That(page.Running.Concat(page.Finished).Any(r => r.PipelineId == 43)).IsFalse();
        await Assert.That(page.HidingNote).IsEqualTo(ProjectPipelineRunRules.HidingText(PipelineHiding.InMemory));
        await Assert.That(page.HiddenPipelines.Single().Name).IsEqualTo("Pipeline 43");
    }

    [Test]
    public async Task A_read_under_way_for_another_hide_list_is_replaced()
    {
        var answer = new TaskCompletionSource();
        using var phone = _watched.OpenWaiting(answer.Task);
        var page = phone.Session.Pipelines;
        page.Show(PipelineRunScope.Everyone);
        var first = page.OpenAsync();
        page.Follow([43], _ => { });
        var second = page.OpenAsync();
        await Assert.That(second).IsNotSameReferenceAs(first);
        answer.SetResult();
        await Task.WhenAll(first, second);
        await Assert.That(page.Finished.Any(r => r.PipelineId == 43)).IsFalse();
        await Assert.That(page.HidingNote).IsNull();
    }

    [Test]
    public async Task The_choice_is_kept_for_the_project_and_a_stored_list_of_another_choice_is_read_again()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        var page = phone.App.Session!.Pipelines;
        page.Show(PipelineRunScope.Everyone);
        await page.OpenAsync();
        var one = page.Pipelines.Single(p => p.Name == "search-indexer CI");
        page.Hide(one);
        await page.Rested;

        var again = phone.Again();
        await again.StartAsync();
        var restarted = again.Session!.Pipelines;
        await Assert.That(restarted.Hidden).IsEquivalentTo([one.Id]);
        await Assert.That(again.Settings.HiddenPipelines!.Single().Project).IsEqualTo(restarted.Project);
        await restarted.NameHiddenAsync();
        await Assert.That(restarted.HiddenPipelines.Single().Name).IsEqualTo("search-indexer CI");

        // Shown again, and the app stopped before the read: the stored list lacks its runs, says so, and is read again however new it is.
        restarted.Unhide(restarted.HiddenPipelines.Single());
        var last = phone.Again();
        await last.StartAsync();
        var after = last.Session!.Pipelines;
        await Assert.That(after.Hidden).IsEmpty();
        await Assert.That(after.HidingNote).IsNotNull();
        await after.OpenAsync();
        await Assert.That(after.HidingNote).IsNull();
        await Assert.That(after.Pipelines.Any(p => p.Id == one.Id && p.Runs > 0)).IsTrue();
    }

    [Test]
    public async Task Another_projects_choice_hides_nothing_here()
    {
        using var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.Set(s => s with { HiddenPipelines = [new HiddenPipelines("https://dev.azure.com/other|00000000000000000000000000000001", [43])] });
        var again = phone.Again();
        await again.StartAsync();
        await Assert.That(again.Session!.Pipelines.Hidden).IsEmpty();
    }

    [Test]
    public async Task A_hidden_deploy_pipeline_takes_nothing_from_my_work_deployments_or_a_link()
    {
        using var plain = new InventedPhone();
        using var hidden = new InventedPhone();
        hidden.Session.Pipelines.Follow([50, 51], _ => { });
        foreach (var phone in new[] { plain, hidden })
        {
            phone.Session.Use(TeamPagesTests.ProfileOf("default"));
            await phone.Session.Pipelines.OpenAsync();
            await phone.Session.RefreshAsync(Place.MyWork, pulled: false);
            await phone.Session.Team!.Deployments!.OpenAsync();
        }

        var (a, b) = (plain.Session, hidden.Session);
        await Assert.That(b.Pipelines.Running.Concat(b.Pipelines.Finished).Any(r => r.PipelineId is 50 or 51)).IsFalse();
        await Assert.That(b.MyRuns.ShownApprovals.Select(x => x.Id)).IsEquivalentTo(a.MyRuns.ShownApprovals.Select(x => x.Id));
        await Assert.That(b.MyRuns.ShownFailed.Select(x => x.Id)).IsEquivalentTo(a.MyRuns.ShownFailed.Select(x => x.Id));
        await Assert.That(b.MyRuns.ShownFailed.Select(x => x.Id)).Contains(9125);
        await Assert.That(Rows(b)).IsEquivalentTo(Rows(a));

        // A link to a run of one of them opens it.
        var run = b.Run(9131);
        await run.OpenAsync();
        await Assert.That(run.Run.Value!.Id).IsEqualTo(9131);
        await Assert.That(b.ScreenFor(b.RunAddress(9131))).IsNotNull();

        static IReadOnlyList<string> Rows(PhoneSession session) =>
            [.. session.Team!.Deployments!.Apps.SelectMany(app => app.Rows.Select(r => $"{app.Name} {r.Spoken}"))];
    }
}
