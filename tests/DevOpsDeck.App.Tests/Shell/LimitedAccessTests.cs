using System.Net;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>A person who may not see all of a project: what Azure DevOps refuses is left out of the app, and comes back with the access.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class LimitedAccessTests
{
    private const string Code = "/_apis/git/";
    private const string Runs = "/_apis/build/";
    private const string Approvals = "/_apis/pipelines/approvals";
    private static readonly string[] _refused = [Code, Runs, Approvals];

    [Test]
    public async Task What_is_refused_twice_leaves_the_rail_the_palette_and_home_and_is_not_asked_for_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, registry) = Shell(test);
        Refuse(fixtures, _refused);
        var before = test.Services.Settings.Current;
        shell.Start();
        await Settle(shell, test);

        // Once: today's errors.
        await Assert.That(Rail(shell)).Contains("pullrequests");
        await Assert.That(Home(shell).PullRequests).IsNotNull();

        shell.Refresh();
        await Settle(shell, test);

        // The releases page asks for the repositories only when it is shown.
        await Assert.That(Rail(shell)).IsEquivalentTo(["home", "sprints", "releases", "wiki"], CollectionOrdering.Matching);
        var home = Home(shell);
        await Assert.That(home.Blocks).IsEquivalentTo(["workitems"]);
        await Assert.That(home.PullRequests).IsNull();
        await Assert.That(home.HasNoBlocks).IsFalse();
        await Assert.That(home.LeftOut!.Text).IsEqualTo("Pull requests, pipeline runs and approvals are left out: no access.");
        var goTo = shell.BuildCommands().Select(c => c.Title).ToList();
        await Assert.That(goTo).DoesNotContain("Go to Pull requests");
        await Assert.That(goTo).Contains("Go to Sprints");
        await Assert.That(registry.ViewProblem("pipelines", test.Services.Connection.Primary)).Contains("pipelines is left out, Azure DevOps refused to show the runs");
        shell.NavigateTo("pipelines");
        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");

        // The user's own choices are as they were.
        await Assert.That(test.Services.Settings.Current.Pages).IsEqualTo(before.Pages);
        await Assert.That(test.Services.Settings.Current.MergeQueue).IsEqualTo(before.MergeQueue);

        // Not by F5, and not by the lists' own minute.
        var asked = Refusals(fixtures);
        shell.Refresh();
        await Settle(shell, test);
        test.Time.Advance(TimeSpan.FromMinutes(10));
        await Settle(shell, test);
        await Assert.That(Refusals(fixtures)).IsEqualTo(asked);
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.NotFound)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.InternalServerError)]
    [Arguments(null)]
    public async Task Any_other_failure_keeps_the_page_and_its_error(HttpStatusCode? status)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        bool IsCode(string uri) => uri.Contains(Code, StringComparison.OrdinalIgnoreCase);
        fixtures.Capture.Status = (_, uri) => IsCode(uri) ? status : null;
        fixtures.Capture.NoAnswer = (_, uri) => status is null && IsCode(uri);
        shell.Start();
        for (var i = 0; i < 3; i++)
        {
            await Settle(shell, test);
            shell.Refresh();

            // A list Azure DevOps asked to slow down reads again after its minute, and the pane's own reads wait for it.
            test.Time.Advance(TimeSpan.FromMinutes(1));
        }

        await Settle(shell, test);
        await Assert.That(Rail(shell)).Contains("pullrequests");
        await Assert.That(Home(shell).PullRequests).IsNotNull();
        await Assert.That(test.Services.Settings.Current.Access).IsNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_closed_pipeline_among_others_hides_nothing_and_all_of_them_refused_does(bool all)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);

        // The deploy targets read chosen pipelines; the runs without a choice are open.
        fixtures.Capture.Status = (_, uri) => uri.Contains(Runs, StringComparison.Ordinal) && (all || uri.Contains("definitions=", StringComparison.Ordinal)) ? HttpStatusCode.Forbidden : null;
        shell.Start("deployments");
        for (var i = 0; i < 3; i++)
        {
            await Settle(shell, test);
            shell.Refresh();
        }

        await Settle(shell, test);
        await Assert.That(shell.CurrentPageKey).IsEqualTo(all ? "home" : "deployments");
        await Assert.That(test.Services.Access.Current.Areas).IsEquivalentTo(all ? [AccessArea.Runs] : Array.Empty<AccessArea>());
    }

    [Test]
    [Arguments("pullrequests", "Pull requests is left out: Azure DevOps refused to show the code. Settings › Pages says more.")]
    [Arguments("mergequeue", "Merge queue is left out: Azure DevOps refused to show the code. Settings › Pages says more.")]
    [Arguments("releases", "Releases is left out: Azure DevOps refused to show the repositories. Settings › Pages says more.")]
    [Arguments("pipelines", "Pipelines is left out: Azure DevOps refused to show the runs. Settings › Pages says more.")]
    [Arguments("deployments", "Deployments is left out: Azure DevOps refused to show the runs. Settings › Pages says more.")]
    [Arguments("sprints", "Sprints is left out: Azure DevOps refused to show the work items. Settings › Pages says more.")]
    public async Task A_shown_page_that_is_refused_goes_to_the_start_page_and_says_so(string page, string notice)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        Refuse(fixtures, [.. _refused, "/_apis/wit/wiql"]);
        shell.Start(page);
        await Settle(shell, test);
        shell.Refresh();
        await Settle(shell, test);

        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");
        await Assert.That(shell.Panes.Notice).IsEqualTo(notice);
    }

    [Test]
    public async Task A_start_page_that_is_left_out_gives_way_to_the_next_and_stays_the_users_choice()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.Runs);
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Order: ["sprints", "home"], Start: "pipelines") });
        var (shell, registry) = Shell(test);
        shell.Start();

        await Assert.That(shell.CurrentPageKey).IsEqualTo("sprints");
        await Assert.That(test.Services.Settings.Current.PageOptions.Start).IsEqualTo("pipelines");

        // The access is back: the page is, and it is the start page again.
        await test.Services.Access.CheckAsync();
        await Assert.That(Rail(shell)).Contains("pipelines");
        await Assert.That(registry.StartPage(test.Services.Connection.Primary)).IsEqualTo("pipelines");
    }

    [Test]
    public async Task Access_that_is_back_shows_at_the_next_check_which_asks_once_for_each_area()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.PullRequests, AccessArea.Runs, AccessArea.Approvals);
        var (shell, _) = Shell(test);
        shell.Start();
        await Settle(shell, test);
        var home = Home(shell);
        await Assert.That(home.Blocks).IsEquivalentTo(["workitems"]);
        await Assert.That(fixtures.Requests.Count(r => r.Contains(Code, StringComparison.Ordinal) || r.Contains(Runs, StringComparison.Ordinal))).IsEqualTo(0);

        Refuse(fixtures, Approvals);
        var before = fixtures.Capture.Sent.Count;
        var check = test.Services.Access.CheckAsync();
        await Assert.That(test.Services.Access.IsChecking).IsTrue();
        await check;
        await Settle(shell, test);

        var probes = fixtures.Capture.Sent.Skip(before).Count(r => r.Uri.Contains(Approvals, StringComparison.Ordinal) && r.Uri.Contains("top=1&", StringComparison.Ordinal));
        await Assert.That(probes).IsEqualTo(1);
        await Assert.That(Home(shell)).IsSameReferenceAs(home);
        await Assert.That(home.Blocks).IsEquivalentTo(["pullrequests", "runs", "workitems"], CollectionOrdering.Matching);
        await Assert.That(home.PullRequests!.Lists.Error).IsNull();
        await Assert.That(home.LeftOut!.Text).IsEqualTo("Approvals are left out: no access.");
        await Assert.That(Rail(shell)).Contains("pipelines");
    }

    [Test]
    public async Task A_check_that_gets_no_answer_changes_nothing_and_says_why()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.Runs);
        test.Services.Connection.LoadSaved();
        fixtures.Capture.NoAnswer = (_, _) => true;

        await test.Services.Access.CheckAsync();

        await Assert.That(test.Services.Access.Current.IsRefused(AccessArea.Runs)).IsTrue();
        await Assert.That(test.Services.Access.Problem).IsNotNull();
    }

    [Test]
    public async Task With_full_access_nothing_is_asked_kept_or_said()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        shell.Start();
        await Settle(shell, test);
        var before = fixtures.Requests.Count;

        await test.Services.Access.CheckAsync();

        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
        await Assert.That(test.Services.Settings.Current.Access).IsNull();
        await Assert.That(Home(shell).LeftOut!.Text).IsNull();
        await Assert.That(Home(shell).Blocks).IsEquivalentTo(HomeBlocks.All.Select(b => b.Key));
    }

    [Test]
    public async Task The_line_is_closed_until_something_changes_and_does_not_name_what_the_user_turned_off()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.PullRequests, AccessArea.Approvals);
        var (shell, _) = Shell(test);
        shell.Start();
        await Settle(shell, test);
        var line = Home(shell).LeftOut!;
        await Assert.That(line.Text).IsEqualTo("Pull requests and approvals are left out: no access.");

        line.Close();
        await Assert.That(line.Text).IsNull();
        Know(test, AccessArea.Runs);
        await Assert.That(line.Text).IsEqualTo("Pull requests, pipeline runs and approvals are left out: no access.");

        test.Services.Settings.Update(s => s with { Pages = s.PageOptions.WithBlock("approvals", on: false) });
        await Assert.That(Home(shell).LeftOut!.Text).IsEqualTo("Pull requests and pipeline runs are left out: no access.");

        Home(shell).LeftOut!.Why();
        await Assert.That(shell.CurrentPageKey).IsEqualTo("settings");
        await Assert.That(shell.CurrentPage).IsTypeOf<SettingsViewModel>();
    }

    [Test]
    public async Task With_every_block_refused_and_the_line_closed_home_still_says_why_it_is_empty()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.PullRequests, AccessArea.Runs, AccessArea.Approvals, AccessArea.WorkItems);
        var (shell, _) = Shell(test);
        shell.Start("home");
        var home = Home(shell);
        await Assert.That(home.Blocks).IsEmpty();
        await Assert.That(home.AllLeftOut).IsFalse();
        List<string?> raised = [];
        home.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        home.LeftOut!.Close();
        await Assert.That(home.AllLeftOut).IsTrue();
        await Assert.That(raised).Contains(nameof(home.AllLeftOut));
        await Assert.That(home.HasNoBlocks).IsFalse();

        // Something shows again.
        test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithOpen([AccessArea.WorkItems]) });
        await Assert.That(home.AllLeftOut).IsFalse();
    }

    [Test]
    public async Task Settings_names_what_is_refused_also_when_no_row_does()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with { Pages = s.PageOptions.WithBlock("approvals", on: false) });
        var (_, registry) = Shell(test);
        var pages = new PagesViewModel(test.Services, registry);
        await Assert.That(pages.RefusedText).IsEmpty();

        Know(test, AccessArea.Approvals);
        pages.Read();
        await Assert.That(pages.RefusedText).IsEqualTo("Azure DevOps refused to show the approvals. It is asked again at each start, so new access shows by itself.");
        Know(test, AccessArea.Runs);
        pages.Read();
        await Assert.That(pages.RefusedText).StartsWith("Azure DevOps refused to show the runs and the approvals.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_refusal_waits_while_something_is_confirmed_or_unsent_and_comes_after(bool confirming)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        shell.Start("home");
        await Settle(shell, test);
        var draft = new Unsent();
        Task? asked = null;
        if (confirming)
        {
            var approval = Home(shell).Approvals!.Rows[0].Snapshot!;
            asked = test.Services.Actions.RunAsync(RejectDeployment.Create(test.Services.Connection.Primary!, approval, null));
            await Assert.That(test.Services.Actions.IsBusy).IsTrue();
        }
        else
        {
            test.Services.Drafts.Add(draft);
        }

        Refuse(fixtures, Code);
        for (var i = 0; i < 3; i++)
        {
            shell.Refresh();
            await Settle(shell, test);
        }

        await Assert.That(Rail(shell)).Contains("pullrequests");
        await Assert.That(test.Services.Access.Current.Areas).IsEmpty();

        if (asked is not null)
        {
            test.Services.Actions.CancelCommand.Execute(null);
            await asked;
        }

        test.Services.Drafts.Remove(draft);
        shell.Refresh();
        await Settle(shell, test);
        await Assert.That(Rail(shell)).DoesNotContain("pullrequests");
        await Assert.That(test.Services.Access.Current.Areas).IsEquivalentTo([AccessArea.PullRequests]);
    }

    [Test]
    public async Task A_question_without_an_answer_is_asked_again_after_two_new_refusals_and_not_at_every_poll()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        var answers = false;
        fixtures.Capture.Status = (_, uri) => uri.Contains(Runs, StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
        fixtures.Capture.NoAnswer = (_, uri) => !answers && IsProbe(uri);
        shell.Start("deployments");
        List<int> asked = [];
        for (var i = 0; i < 4; i++)
        {
            if (i > 0)
            {
                shell.Refresh();
            }

            await Settle(shell, test);
            asked.Add(fixtures.Capture.Sent.Count(r => IsProbe(r.Uri)));
        }

        await Assert.That(asked).IsEquivalentTo([0, 1, 1, 2], CollectionOrdering.Matching);
        await Assert.That(shell.CurrentPageKey).IsEqualTo("deployments");

        answers = true;
        shell.Refresh();
        await Settle(shell, test);
        shell.Refresh();
        await Settle(shell, test);
        await Assert.That(test.Services.Access.Current.Areas).IsEquivalentTo([AccessArea.Runs]);
        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");

        static bool IsProbe(string uri) => uri.Contains("/_apis/build/builds?", StringComparison.Ordinal) && uri.Contains("top=1&", StringComparison.Ordinal);
    }

    [Test]
    public async Task What_is_refused_again_after_a_check_opened_it_is_left_out_again()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        Refuse(fixtures, Code);
        shell.Start();
        await Settle(shell, test);
        shell.Refresh();
        await Settle(shell, test);
        await Assert.That(test.Services.Access.Current.Areas).IsEquivalentTo([AccessArea.PullRequests, AccessArea.Releases]);

        // The check alone is answered: the lists it brings back are refused from their first read.
        var answered = false;
        fixtures.Capture.Status = (_, uri) =>
        {
            if (!uri.Contains(Code, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var first = !answered;
            answered = true;
            return first ? null : HttpStatusCode.Forbidden;
        };
        await test.Services.Access.CheckAsync();
        await Assert.That(Rail(shell)).Contains("pullrequests");
        await Settle(shell, test);
        await Assert.That(Rail(shell)).Contains("pullrequests");

        shell.Refresh();
        await Settle(shell, test);
        await Assert.That(Rail(shell)).DoesNotContain("pullrequests");
    }

    [Test]
    public async Task A_refusal_that_cannot_be_saved_is_not_lost()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        Refuse(fixtures, Code);
        shell.Start();
        await Settle(shell, test);

        // A folder where the settings file is written first.
        var blocked = Directory.CreateDirectory(test.Services.Paths.SettingsFile + ".tmp");
        shell.Refresh();
        await Settle(shell, test);
        await Assert.That(test.Services.Access.Current.Areas).IsEmpty();

        blocked.Delete();
        shell.Refresh();
        await Settle(shell, test);
        await Assert.That(test.Services.Access.Current.Areas).IsEquivalentTo([AccessArea.PullRequests, AccessArea.Releases]);
        await Assert.That(test.ReadLog()).Contains("What is refused could not be saved: UnauthorizedAccessException");
    }

    [Test]
    public async Task Settings_says_why_and_show_anyway_shows_the_page_with_its_error_until_undone()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.PullRequests);
        Refuse(fixtures, Code);
        var (shell, registry) = Shell(test);
        shell.Start();
        var pages = new PagesViewModel(test.Services, registry);
        test.Services.Settings.Changed += (_, _) => pages.Read();
        var row = pages.Pages.First(p => p.Key == "pullrequests");
        await Assert.That(row.Note).IsEqualTo("Left out: Azure DevOps refused to show the code (09:00)");
        await Assert.That(row.IsLeftOut).IsTrue();
        await Assert.That(row.IsOn).IsTrue();
        await Assert.That(pages.HasRefusals).IsTrue();
        await Assert.That(pages.Pages.First(p => p.Key == "sprints").HasNote).IsFalse();

        await Assert.That(pages.StartAction("page:pullrequests:anyway")).IsTrue();
        await Assert.That(Rail(shell)).Contains("pullrequests");
        shell.NavigateTo("pullrequests");
        await Settle(shell, test);
        shell.Refresh();
        await Settle(shell, test);
        await Assert.That(shell.CurrentPageKey).IsEqualTo("pullrequests");
        await Assert.That(pages.Pages.First(p => p.Key == "pullrequests").Note).StartsWith("Shown anyway: Azure DevOps refused to show the code");

        await Assert.That(pages.StartAction("page:pullrequests:leave-out")).IsTrue();
        await Assert.That(Rail(shell)).DoesNotContain("pullrequests");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task A_refused_kind_of_notification_is_quiet_and_comes_back_with_the_access(bool whileRunning)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Settings.Update(s => s with { Notifications = new NotificationSettings(true) });
        test.Services.Connection.LoadSaved();

        // It remembers an earlier start, without what waits for me now.
        var name = NotificationKinds.Name(NotificationKind.ReviewRequested);
        var connection = test.Services.Connection.Primary!.CacheKey;
        await test.Snapshots.RecordNotificationsAsync(connection, name, ["review:1"], test.Time.GetUtcNow());
        if (!whileRunning)
        {
            Know(test, AccessArea.PullRequests);
        }

        using var service = new NotificationService(
            [.. PullRequestNotifications.Feeds(), .. PipelineNotifications.Feeds()], test.Services, new RecordingNavigator());
        service.Start();
        if (whileRunning)
        {
            Know(test, AccessArea.PullRequests);
        }

        await service.WhenIdleAsync();
        await Assert.That((await test.Snapshots.GetNotificationsAsync(connection, name)).HasBaseline).IsFalse();
        await Assert.That(service.Subscribed).IsEquivalentTo([NotificationKind.MyRunFailed, NotificationKind.ApprovalWaiting]);
        await Assert.That(PullRequestLists.Peek(test.Services.Connection.Primary!)).IsNull();

        await test.Services.Access.CheckAsync();

        await Assert.That(service.Subscribed).Contains(NotificationKind.ReviewRequested);
        await test.Sync.WhenSettledAsync();
        await service.WhenIdleAsync();
        await Assert.That((await test.Snapshots.GetNotificationsAsync(connection, name)).Seen).Contains("review:4833");
        await Assert.That(test.Notifier.Shown).IsEmpty();
    }

    [Test]
    public async Task An_item_that_may_not_be_seen_is_explained_with_its_page_in_the_browser()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        Refuse(fixtures, _refused);
        var run = shell.OpenBeside(new ItemRef("pipelinerun", "9132"))!;
        await run.Loaded;

        var refusal = shell.SidePane.ShownRefusal!;
        await Assert.That(refusal.Text).EndsWith("cannot be shown here: Azure DevOps says you have no access to it.");
        await Assert.That(shell.SidePane.ShownErrorText).IsNull();
        await Assert.That(shell.SidePane.Active!.DisplayTitle).IsEqualTo("No access");
        await refusal.OpenCommand.ExecuteAsync(null);
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).Contains("buildId=9132");

        // A link knows its own address.
        var opened = 0;
        var pullRequest = shell.OpenBeside(new ItemRef("pullrequest", "4821"), () =>
        {
            opened++;
            return Task.CompletedTask;
        })!;
        await pullRequest.Loaded;
        await shell.SidePane.ShownRefusal!.OpenCommand.ExecuteAsync(null);
        await Assert.That(opened).IsEqualTo(1);
    }

    [Test]
    public async Task In_the_main_area_an_item_that_may_not_be_seen_is_explained_and_its_page_left_out_is_not_offered()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        shell.Start("pullrequests");
        await Settle(shell, test);
        var row = (shell.CurrentPage as IPanePage)!.Subject!.Ref;
        shell.NavigateTo("sprints");
        await Settle(shell, test);
        var item = shell.OpenBeside(row)!;
        await item.Loaded;
        var side = shell.SidePane;
        side.Main.Move(side.Active!);
        await Assert.That(side.Main.ShowInText).IsEqualTo("Show in Pull requests");

        Know(test, AccessArea.PullRequests);
        await Assert.That(side.Main.ShowInText).IsNull();

        side.Main.Back();
        side.CloseAll();
        Refuse(fixtures, _refused);
        var refused = shell.OpenBeside(new ItemRef("pipelinerun", "9132"))!;
        side.Main.Move(side.Active!);
        await refused.Loaded;
        await Assert.That(side.Main.Refusal!.Text).EndsWith("Azure DevOps says you have no access to it.");
        await Assert.That(side.Main.ErrorText).IsNull();

        // The page under it is left out: the item goes back to its tab, on the start page.
        Know(test, AccessArea.PullRequests, AccessArea.WorkItems);
        await Assert.That(shell.CurrentPageKey).IsNotEqualTo("sprints");
        await Assert.That(side.Main.IsShown).IsFalse();
        await Assert.That(side.Tabs.Select(t => t.Tab)).Contains(refused);
    }

    [Test]
    public async Task Not_found_is_an_error_unless_its_area_is_refused_and_so_is_no_answer()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var (shell, _) = Shell(test);
        fixtures.Capture.Status = (_, uri) => uri.Contains(Runs, StringComparison.Ordinal) ? HttpStatusCode.NotFound : null;
        var run = shell.OpenBeside(new ItemRef("pipelinerun", "9132"))!;
        await run.Loaded;
        await Assert.That(shell.SidePane.ShownRefusal).IsNull();
        await Assert.That(shell.SidePane.ShownErrorText).IsNotNull();

        Know(test, AccessArea.Runs);
        await Assert.That(shell.SidePane.ShownRefusal!.Text).EndsWith("you have no access to pipeline runs in this project.");

        fixtures.Capture.NoAnswer = (_, _) => true;
        run.Refresh();
        await run.Loaded;
        await Assert.That(shell.SidePane.ShownRefusal).IsNull();
        await Assert.That(shell.SidePane.ShownErrorText).IsNotNull();
    }

    [Test]
    public async Task Disconnecting_forgets_it()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        Know(test, AccessArea.Runs);
        test.Services.Connection.LoadSaved();
        _ = test.Services.Access;

        await test.Services.Connection.DisconnectAsync();

        await Assert.That(test.Services.Settings.Current.Access).IsNull();
    }

    [Test]
    public async Task The_fixtures_of_a_person_with_work_items_only_start_without_the_rest_and_find_it_out_by_themselves()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "fixtures", "work-items-only");
        await Assert.That(DevOpsDeck.App.Shell.Fixtures.FixtureMode.TryLoad(folder, out var mode, out var error)).IsTrue().Because(error ?? string.Empty);
        using var fixtures = mode!;
        using var test = TestServices.Over(fixtures.Handler);
        fixtures.Seed(test.Services.Settings, test.Secrets, DevOpsDeck.App.Shared.Design.ThemePreference.Dark);
        var (shell, _) = Shell(test);
        shell.Start();
        await Settle(shell, test);
        await Assert.That(Rail(shell)).IsEquivalentTo(["home", "sprints"], CollectionOrdering.Matching);
        await Assert.That(Home(shell).WorkItems!.Error).IsNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        await test.Services.Access.CheckAsync();
        await Assert.That(Rail(shell)).IsEquivalentTo(["home", "sprints"], CollectionOrdering.Matching);
    }

    private sealed class Unsent : IUnsentDraft
    {
        string? IUnsentDraft.Unsent => "1 story moved, nothing sent yet";

        public string Noun => "plan";

        public string? PageKey => "sprints";

        public string? ShowAction => "view:plan";

        public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) => true;

        public string? PlannedFor(ActiveConnection project, int id) => null;

        public void Remove(ActiveConnection project, int id)
        {
        }

        public void Discard()
        {
        }
    }

    private static void Refuse(DefaultFixtures fixtures, params string[] parts) =>
        fixtures.Capture.Status = (_, uri) => parts.Any(p => uri.Contains(p, StringComparison.OrdinalIgnoreCase)) ? HttpStatusCode.Forbidden : null;

    private static void Know(TestServices test, params AccessArea[] areas) =>
        test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused(areas, test.Time.GetUtcNow()) });

    private static int Refusals(DefaultFixtures fixtures) =>
        fixtures.Capture.Sent.Count(r => _refused.Any(p => r.Uri.Contains(p, StringComparison.OrdinalIgnoreCase)));

    private static MyWorkViewModel Home(MainWindowViewModel shell)
    {
        shell.NavigateTo("home");
        return (MyWorkViewModel)shell.CurrentPage!;
    }

    private static List<string> Rail(MainWindowViewModel shell) => [.. shell.RailTop.Select(r => r.Key)];

    private static (MainWindowViewModel Shell, FeatureRegistry Registry) Shell(TestServices test)
    {
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        return (new MainWindowViewModel(builder.Registry, test.Services), builder.Registry);
    }

    private static async Task Settle(MainWindowViewModel shell, TestServices test)
    {
        await shell.WhenIdleAsync();
        await test.Sync.WhenSettledAsync();
        await shell.Notifications.WhenIdleAsync();
    }
}
