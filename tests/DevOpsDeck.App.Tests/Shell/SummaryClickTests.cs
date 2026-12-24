using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>A click on a summary notification whose page or home block is turned off (Settings › Pages).</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SummaryClickTests
{
    [Test]
    [Arguments(NotificationKind.ReviewRequested, "", "", "pullrequests")]
    [Arguments(NotificationKind.ReviewRequested, "pullrequests", "", "home")]
    [Arguments(NotificationKind.MyPullRequestActivity, "pullrequests", "", "home")]
    [Arguments(NotificationKind.MyRunFailed, "", "", "home")]
    [Arguments(NotificationKind.MyRunFailed, "home", "", "pipelines")]
    [Arguments(NotificationKind.MyRunFailed, "", "runs", "pipelines")]
    [Arguments(NotificationKind.MyRunFailed, "pipelines", "runs", "deployments")]
    [Arguments(NotificationKind.ApprovalWaiting, "", "approvals", "pipelines")]
    [Arguments(NotificationKind.ApprovalWaiting, "home,pipelines", "", "deployments")]
    [Arguments(NotificationKind.WorkItemAssigned, "", "workitems", "sprints")]
    public async Task It_opens_the_best_page_that_is_on_and_shows_the_data(NotificationKind kind, string off, string blocksOff, string expected)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test, off, blocksOff);
        shell.NavigateTo("settings");

        await Assert.That(shell.Notifications.Open(new NotificationActivation(kind, null))).IsTrue();

        await Assert.That(shell.CurrentPageKey).IsEqualTo(expected);
        await Assert.That(shell.Panes.Notice).IsNull();
    }

    [Test]
    [Arguments(NotificationKind.ReviewRequested, "pullrequests", "pullrequests", "Pull requests")]
    [Arguments(NotificationKind.MyRunFailed, "pipelines,deployments", "runs", "The My pipeline runs block of My work")]
    [Arguments(NotificationKind.ApprovalWaiting, "home,pipelines,deployments", "", "My work")]
    public async Task With_no_such_page_it_stays_and_the_footer_says_what_is_off(NotificationKind kind, string off, string blocksOff, string what)
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test, off, blocksOff);
        shell.NavigateTo("settings");

        await Assert.That(shell.Notifications.Open(new NotificationActivation(kind, null))).IsTrue();

        await Assert.That(shell.CurrentPageKey).IsEqualTo("settings");
        await Assert.That(shell.Panes.Notice).IsEqualTo($"{what} is turned off. Settings › Pages turns it on.");
        await Assert.That(((DevOpsDeck.App.Features.Settings.SettingsViewModel)shell.CurrentPage!).ShowsFooter).IsTrue();
    }

    [Test]
    public async Task A_summary_toasts_click_goes_the_same_way()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test, "pullrequests", "");
        var toast = new NotificationToast(
            NotificationKind.ReviewRequested, "summary", "4 pull requests need your review", "Open DevOpsDeck to see them.",
            null, "pullrequests", test.Services.Connection.Primary!.CacheKey, 4, test.Services.Time.GetUtcNow().AddDays(1));

        await Assert.That(shell.Notifications.Open(toast)).IsTrue();

        await Assert.That(shell.CurrentPageKey).IsEqualTo("home");
    }

    [Test]
    public async Task My_work_names_only_the_blocks_that_are_on()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var shell = Shell(test, "", "approvals,workitems");

        var home = (MyWorkViewModel)shell.CurrentPage!;

        await Assert.That(home.SelectHint).IsEqualTo("Select a pull request or a pipeline run to see its details.");
        await Assert.That(MyWorkKeyboard.ShownKinds(home.Blocks).Select(k => k.Name)).IsEquivalentTo(["pull request", "pipeline run"]);

        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(BlocksOff: ["approvals", "pullrequests", "runs", "workitems"]) });
        shell.NavigateTo("home");
        await Assert.That(((MyWorkViewModel)shell.CurrentPage!).SelectHint).IsEqualTo(string.Empty);
    }

    private static MainWindowViewModel Shell(TestServices test, string off, string blocksOff)
    {
        test.Services.Connection.LoadSaved();
        static string[] Keys(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries);
        test.Services.Settings.Update(s => s with { Pages = new PageLayoutSettings(Off: Keys(off), BlocksOff: Keys(blocksOff)) });
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start();
        return shell;
    }
}
