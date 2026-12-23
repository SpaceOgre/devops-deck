using System.Net;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

using static DevOpsDeck.App.Tests.Features.PullRequests.AbandonedPullRequestsTests;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>
/// Reactivating an abandoned pull request: when it is offered, the confirm and the request, the read just before sending,
/// refusals, and the row and pane afterwards (on the page and beside).
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ReactivatePullRequestTests
{
    [Test]
    public async Task It_is_offered_on_an_abandoned_pull_request_only_and_always_asks_first()
    {
        var abandoned = Snapshot.Sample() with { State = PullRequestState.Abandoned };

        await Assert.That(ReactivatePullRequest.Check(abandoned).CanRun).IsTrue();
        await Assert.That(ReactivatePullRequest.Check(abandoned with { IsDraft = true }).CanRun).IsTrue();
        await Assert.That(ReactivatePullRequest.Check(Snapshot.Sample()).Reason).IsEqualTo("It is not abandoned.");
        await Assert.That(ReactivatePullRequest.Check(Snapshot.Sample() with { IsDraft = true }).Reason).IsEqualTo("It is not abandoned.");
        await Assert.That(ReactivatePullRequest.Check(Snapshot.Sample() with { State = PullRequestState.Completed }).Reason)
            .IsEqualTo($"!{abandoned.Id} is completed; nothing more can be sent to it.");
        await Assert.That(DirectActions.Names).DoesNotContain(PullRequestActions.Reactivate.Name);
        await Assert.That(PullRequestActions.Reactivate.Kind).IsEqualTo(ActionKind.Confirmed);
    }

    [Test]
    public async Task The_consequence_warns_of_a_set_auto_complete()
    {
        var pr = Snapshot.Sample() with { State = PullRequestState.Abandoned };

        await Assert.That(ReactivatePullRequest.Consequence(pr)).DoesNotContain("Auto-complete");
        await Assert.That(ReactivatePullRequest.Consequence(pr with { AutoCompleteSetBy = "Noor Sample" }))
            .Contains("Auto-complete is set (by Noor Sample)");
    }

    [Test]
    public async Task The_palette_lists_it_on_an_abandoned_pull_request_only()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);
        var context = new FeatureContext(test.Services, new RecordingNavigator());
        var detail = page.Panel.Detail;

        var commands = PullRequestsFeature.SubjectCommands(context, detail).ToList();
        var abandoned = commands.Select(c => c.Title).ToList();
        var reactivate = commands.Single(c => c.Title == PullRequestActions.Reactivate.Title);
        detail.Selection.SelectRow(page.Panel.VisibleRows().First(r => !r.IsAbandoned));
        var active = PullRequestsFeature.SubjectCommands(context, detail).Select(c => c.Title).ToList();

        await Assert.That(reactivate.IconKey).IsEqualTo("Icon.Refresh");
        await Assert.That(reactivate.QuickRank).IsEqualTo(1);
        foreach (var refused in PullRequestActions.All.Except(PullRequestActions.OnAbandoned))
        {
            await Assert.That(abandoned).DoesNotContain(refused.Title);
        }

        await Assert.That(abandoned).DoesNotContain(t => t.Contains("thread (!", StringComparison.Ordinal)
            || t.Contains("like ", StringComparison.Ordinal) || t.Contains("re-queue", StringComparison.Ordinal));
        await Assert.That(commands.Where(c => c.QuickRank is not null).Select(c => c.Title)).IsEquivalentTo([PullRequestActions.Reactivate.Title]);
        await Assert.That(detail.IsAbandoned).IsFalse();
        await Assert.That(active).DoesNotContain(PullRequestActions.Reactivate.Title);
    }

    [Test]
    public async Task The_palette_just_opened_on_an_abandoned_one_offers_Reactivate_in_the_selected_group()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start(PullRequestsFeature.PageKey);
        await shell.WhenIdleAsync();
        shell.StartAction("filter:abandoned=yes");
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("select-pull-request:4779")).IsTrue();
        await shell.WhenIdleAsync();

        shell.OpenPalette();
        var rows = shell.Palette.Rows.ToList();
        var at = rows.FindIndex(r => r is PaletteHeading h && h.Text.StartsWith("Selected: !4779", StringComparison.Ordinal));
        var selected = rows.Skip(at + 1).TakeWhile(r => r is PaletteEntry).Cast<PaletteEntry>().Select(e => e.Label).ToList();

        await Assert.That(at).IsGreaterThanOrEqualTo(0);
        await Assert.That(selected).IsEquivalentTo(["Reactivate", "All actions on !4779…"]);
    }

    [Test]
    public async Task Another_row_selected_while_the_lists_are_read_keeps_the_selection()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);
        var server = new Server(fixtures);
        var release = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => server.Reactivated && uri.Contains("searchCriteria.status=active", StringComparison.Ordinal)
            ? release.Task
            : Task.CompletedTask;

        await ReactivateAsync(page, test);
        var other = page.Panel.VisibleRows().First(r => !r.IsAbandoned && r.Id != 4779);
        page.Panel.Detail.Selection.SelectRow(other);
        release.SetResult();

        await Wait.UntilAsync(() => page.Panel.VisibleRows().Any(r => r.Id == 4779 && !r.IsAbandoned));
        await Assert.That(page.Panel.Detail.Selection.Selected!.Id).IsEqualTo(other.Id);
    }

    [Test]
    public async Task A_failed_list_read_releases_the_selection()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);
        var server = new Server(fixtures);
        fixtures.Capture.Status = (_, uri) => server.Reactivated && uri.Contains("searchCriteria.status=active", StringComparison.Ordinal)
            ? HttpStatusCode.InternalServerError
            : null;

        await ReactivateAsync(page, test);

        await Wait.UntilAsync(() => page.Panel.Detail.Selection.Selected?.Id is { } id && id != 4779);
    }

    [Test]
    public async Task The_dialog_shows_the_pull_request_its_branches_and_the_request_and_nothing_is_sent_before_confirm()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);
        var actions = test.Services.Actions;

        await Assert.That(page.Panel.Detail.IsAbandoned).IsTrue();
        await Assert.That(page.Panel.Detail.IsApprovePrimary).IsFalse();
        await Assert.That(page.StartAction("reactivate")).IsTrue();
        var dialog = await actions.WhenConfirmingAsync();

        await Assert.That(dialog.Title).IsEqualTo("Reactivate !4779?");
        await Assert.That(dialog.RequiresConfirmation).IsTrue();
        await Assert.That(dialog.IsDestructive).IsFalse();
        await Assert.That(dialog.Consequence).Contains("becomes active again");
        await Assert.That(dialog.Consequence).Contains("may notify its reviewers");
        await Assert.That(dialog.Details).StartsWith("PATCH https://dev.azure.com/fabrikam-sample/");
        await Assert.That(dialog.Details).Contains("/pullRequests/4779?api-version=7.1");
        await Assert.That(dialog.Details).Contains("""{"status":"active"}""");
        await Assert.That(dialog.Subject).Contains("feature/export-retry into main");
        await Assert.That(dialog.Subject).Contains("Retry order export on a timeout");
        await Assert.That(fixtures.Bodies).IsEmpty();

        actions.Cancel();
        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.Cancelled);
        await Assert.That(fixtures.Bodies).IsEmpty();
        await Assert.That(page.Panel.Detail.IsAbandoned).IsTrue();
    }

    [Test]
    public async Task Confirmed_it_sends_exactly_the_status_and_the_row_moves_to_its_group_still_selected()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);
        var detail = page.Panel.Detail;
        var server = new Server(fixtures);

        // The active lists answer after the abandoned ones: the selection stays on it meanwhile.
        var active = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => server.Reactivated && uri.Contains("searchCriteria.status=active", StringComparison.Ordinal)
            ? active.Task : Task.CompletedTask;
        var dropped = NextValue(page.Panel.AbandonedLists!.Source, () => { });
        await ReactivateAsync(page, test);

        var write = fixtures.Bodies.Single();
        await Assert.That(write.Method).IsEqualTo("PATCH");
        await Assert.That(write.Uri).Contains("/pullRequests/4779?api-version=7.1");
        await Assert.That(write.Body).IsEqualTo("""{"status":"active"}""");
        await Assert.That(test.Services.Actions.LastResult!.Message).IsEqualTo("Reactivated !4779.");

        // At once, before any list has it: active, and writes work.
        await Assert.That(detail.Selected!.Id).IsEqualTo(4779);
        await Assert.That(detail.IsReadOnly).IsFalse();
        await Assert.That(detail.MarkAsDraftAction.CanRun).IsTrue();
        await Assert.That(detail.ReactivateAction.CanRun).IsFalse();

        await dropped;
        await Assert.That(detail.Selected!.Id).IsEqualTo(4779);

        active.SetResult();
        await Wait.UntilAsync(() => detail.Selected?.Group == PullRequestGroup.CreatedByMe);
        await page.WhenLoadedAsync();
        await Assert.That(detail.Selected!.Id).IsEqualTo(4779);
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).DoesNotContain(4779);
        await Assert.That(page.Panel.CreatedByMe.Select(r => r.Id)).Contains(4779);
        await Assert.That(detail.IsReadOnly).IsFalse();
        await Assert.That(detail.NewCommentAction.CanRun).IsTrue();
    }

    [Test]
    public async Task One_that_lands_in_folded_Other_opens_the_group_and_stays_selected()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);
        _ = new Server(fixtures, list: "reviewing.json", votedByMe: true);
        await Assert.That(page.Panel.IsOtherExpanded).IsFalse();

        await ReactivateAsync(page, test);
        await Wait.UntilAsync(() => page.Panel.Detail.Selected?.Group == PullRequestGroup.Other);

        await Assert.That(page.Panel.IsOtherExpanded).IsTrue();
        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4779);
    }

    [Test]
    public async Task In_All_active_it_moves_to_the_projects_list()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await OpenAsync(test);
        page.StartAction("view:All active");
        await page.WhenLoadedAsync();
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        page.StartAction("select-pull-request:4779");
        await page.WhenLoadedAsync();
        _ = new Server(fixtures, list: "all-active.json");

        await ReactivateAsync(page, test);
        await Wait.UntilAsync(() => page.Panel.Detail.Selected?.Group == PullRequestGroup.AllActive);

        await Assert.That(page.Panel.Detail.Selected!.Id).IsEqualTo(4779);
        await Assert.That(page.Panel.Abandoned.Select(r => r.Id)).DoesNotContain(4779);
    }

    [Test]
    [Arguments("active", "!4779 is active now, so nothing was sent.")]
    [Arguments("completed", "!4779 is completed now, so nothing was sent.")]
    public async Task Changed_in_between_nothing_is_sent_and_the_notice_says_what_it_is(string status, string notice)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);
        var actions = test.Services.Actions;
        page.StartAction("reactivate");
        await actions.WhenConfirmingAsync();
        fixtures.Capture.MapBody = (uri, body) => uri.Contains("/_apis/git/pullrequests/4779?", StringComparison.Ordinal)
            ? body.Replace("\"status\": \"abandoned\"", $"\"status\": \"{status}\"", StringComparison.Ordinal) : body;

        actions.Confirm();

        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.NotSent);
        await Assert.That(actions.LastResult!.Message).IsEqualTo(notice);
        await Assert.That(fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task Another_active_pull_request_for_the_branches_is_refused_in_Azure_DevOps_words()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4783);

        await RefusedAsync(page, test, "An active pull request for the source and target branch already exists.");
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.BadRequest)]
    public async Task A_refusal_says_why_and_the_pane_stays_abandoned(HttpStatusCode status)
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var page = await SelectAbandonedAsync(test, 4779);

        // No permission, and a deleted source branch (what that answers is not documented).
        fixtures.Capture.Status = (method, _) => method == "PATCH" ? status : null;

        await RefusedAsync(page, test, "Azure DevOps says: Refused by the test.");
    }

    [Test]
    public async Task Beside_it_is_reactivated_the_same_way_and_read_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        using var tab = new PullRequestItemTab(4779, fixtures.Connection, test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();
        _ = new Server(fixtures);
        var actions = test.Services.Actions;
        var reads = fixtures.Requests.Count;

        await Assert.That(PullRequestsFeature.SubjectCommands(null!, tab.Detail).Select(c => c.Title).First()).IsEqualTo("Pull request: reactivate");
        await Assert.That(tab.Detail.StartAction("reactivate")).IsTrue();
        await actions.WhenConfirmingAsync();
        actions.Confirm();
        await actions.LastRun;
        await tab.WhenIdleAsync();

        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("""{"status":"active"}""");
        await Assert.That(tab.Detail.Selected!.Snapshot!.State).IsEqualTo(PullRequestState.Active);
        await Assert.That(tab.Detail.IsReadOnly).IsFalse();
        await Assert.That(tab.Detail.ApproveAction.CanRun).IsTrue();
        await Assert.That(fixtures.Requests.Skip(reads).Count(r => r.Contains("/_apis/git/pullrequests/4779", StringComparison.Ordinal))).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task With_the_Pull_requests_page_off_it_is_reactivated_beside_and_Recent_opens_it_again()
    {
        using var fixtures = new DefaultFixtures(withApprovals: false);
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Off: [PullRequestsFeature.PageKey]) });
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start();
        await shell.WhenIdleAsync();
        await Assert.That(shell.StartAction("open-beside:pullrequest:4779")).IsTrue();
        await shell.WhenIdleAsync();
        var tab = shell.SidePane.ActiveTab!;
        var detail = (PullRequestDetailViewModel)tab.Content!;
        _ = new Server(fixtures);
        var actions = test.Services.Actions;

        await Assert.That(shell.StartAction("reactivate")).IsTrue();
        await actions.WhenConfirmingAsync();
        actions.Confirm();
        await actions.LastRun;
        await shell.WhenIdleAsync();

        await Assert.That(fixtures.Bodies.Single().Body).IsEqualTo("""{"status":"active"}""");
        await Assert.That(detail.Selected!.Snapshot!.State).IsEqualTo(PullRequestState.Active);

        shell.SidePane.CloseAll();
        var recent = shell.BuildCommands().Single(c => c.Group?.Kind == PaletteGroupKind.Recent);
        await Assert.That(recent.Title).StartsWith("!4779 ");
        recent.Run();
        await shell.WhenIdleAsync();
        await Assert.That(shell.SidePane.ActiveTab!.Ref).IsEqualTo(tab.Ref);
    }

    private static async Task RefusedAsync(PullRequestsViewModel page, TestServices test, string words)
    {
        var actions = test.Services.Actions;
        await ReactivateAsync(page, test);

        await Assert.That(await actions.LastRun).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(actions.LastResult!.Message).Contains(words);
        await Assert.That(page.Panel.Detail.IsAbandoned).IsTrue();
        await Assert.That(page.Panel.Detail.ReactivateAction.CanRun).IsTrue();
    }

    private static async Task ReactivateAsync(PullRequestsViewModel page, TestServices test)
    {
        var actions = test.Services.Actions;
        await Assert.That(page.StartAction("reactivate")).IsTrue();
        await actions.WhenConfirmingAsync();
        actions.Confirm();
        await actions.LastRun;
    }

    internal static async Task<PullRequestsViewModel> SelectAbandonedAsync(TestServices test, int id)
    {
        var page = await OpenAsync(test);
        page.StartAction("filter:abandoned=yes");
        await page.WhenLoadedAsync();
        page.StartAction($"select-pull-request:{id}");
        await page.WhenLoadedAsync();
        return page;
    }

    // What the fixtures answer once !4779 is reactivated (they never change by themselves): it is active by id, gone from
    // the abandoned lists and in one active list.
    private sealed class Server
    {
        public Server(DefaultFixtures fixtures, string list = "created-by-me.json", bool votedByMe = false)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "fixtures", "default", "pullrequests");
            var pr = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "pr-4779-reactivated.json")))!;
            if (votedByMe)
            {
                pr["createdBy"] = pr["reviewers"]![0]!.DeepClone();
                pr["reviewers"] = new JsonArray(new JsonObject { ["id"] = DefaultFixtures.Me.ToString(), ["displayName"] = "Alex Example", ["vote"] = 10 });
            }

            var marker = list switch
            {
                "created-by-me.json" => "creatorId",
                "reviewing.json" => "reviewerId",
                _ => null,
            };
            var before = fixtures.Capture.MapBody;
            fixtures.Capture.MapBody = (uri, body) =>
            {
                body = before?.Invoke(uri, body) ?? body;
                if (!Reactivated)
                {
                    return body;
                }

                if (IsAbandonedRead(uri))
                {
                    return Without(body, 4779);
                }

                if (uri.Contains("/_apis/git/pullrequests/4779?", StringComparison.Ordinal))
                {
                    return pr.ToJsonString();
                }

                if (!uri.Contains("searchCriteria.status=active", StringComparison.Ordinal)
                    || (marker is null ? uri.Contains("Id=", StringComparison.Ordinal) : !uri.Contains(marker, StringComparison.Ordinal)))
                {
                    return body;
                }

                var answer = JsonNode.Parse(body)!;
                answer["value"]!.AsArray().Insert(0, pr.DeepClone());
                answer["count"] = answer["value"]!.AsArray().Count;
                return answer.ToJsonString();
            };
            _fixtures = fixtures;
        }

        private readonly DefaultFixtures _fixtures;

        public bool Reactivated => _fixtures.Bodies.Any(b => b.Method == "PATCH");
    }
}
