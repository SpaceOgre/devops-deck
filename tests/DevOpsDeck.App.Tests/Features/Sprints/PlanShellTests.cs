using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>An unsent plan over the whole shell: closing the app, leaving the page and losing the connection.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PlanShellTests
{
    [Test]
    public async Task Closing_the_app_with_a_plan_asks_once_and_keeping_it_exits_nothing()
    {
        using var app = await App.OpenAsync();
        app.Shell.NavigateTo("home");
        await app.Shell.WhenIdleAsync();
        var exits = 0;

        await Assert.That(app.Shell.AskBeforeExit(() => exits++)).IsTrue();

        var actions = app.Test.Services.Actions;
        await Assert.That(actions.Pending!.Title).IsEqualTo("Exit without sending your plan?");
        await Assert.That(app.Shell.CurrentPage).IsTypeOf<SprintsViewModel>();
        await Assert.That(((SprintsViewModel)app.Shell.CurrentPage!).IsPlanView).IsTrue();
        actions.CancelCommand.Execute(null);
        await actions.LastRun;

        await Assert.That(exits).IsEqualTo(0);
        await Assert.That(app.Draft.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Exiting_anyway_discards_the_plan_and_sends_nothing()
    {
        using var app = await App.OpenAsync();
        var exits = 0;
        app.Shell.AskBeforeExit(() => exits++);

        app.Test.Services.Actions.ConfirmCommand.Execute(null);
        await app.Test.Services.Actions.LastRun;

        await Assert.That(exits).IsEqualTo(1);
        await Assert.That(app.Draft.IsEmpty).IsTrue();
        await Assert.That(app.Fixtures.Bodies).IsEmpty();
        await Assert.That(app.Shell.AskBeforeExit(() => exits++)).IsFalse();
    }

    [Test]
    public async Task A_close_while_a_dialog_is_open_waits_and_keeps_the_plan()
    {
        using var app = await App.OpenAsync();
        var actions = app.Test.Services.Actions;
        var page = (SprintsViewModel)app.Shell.CurrentPage!;
        var review = page.Plan.ReviewAsync();
        await page.Plan.WhenLoadedAsync();
        await Assert.That(actions.IsBusy).IsTrue();
        var exits = 0;

        await Assert.That(app.Shell.AskBeforeExit(() => exits++)).IsTrue();
        await Assert.That(app.Shell.ExitNotice).Contains("Finish the open dialog first");

        actions.CancelCommand.Execute(null);
        await review;
        await Assert.That(app.Shell.ExitNotice).IsNull();
        await Assert.That(exits).IsEqualTo(0);
        await Assert.That(app.Draft.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_close_waits_past_the_short_limit_for_a_plan_being_sent_and_says_how_far_it_is()
    {
        using var app = await App.OpenAsync();
        var actions = app.Test.Services.Actions;
        var page = (SprintsViewModel)app.Shell.CurrentPage!;
        var release = new TaskCompletionSource();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/_apis/wit/workitems/", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            reached.TrySetResult();
            return release.Task;
        };
        var review = page.Plan.ReviewAsync();
        await page.Plan.WhenLoadedAsync();
        actions.ConfirmCommand.Execute(null);
        await reached.Task.WaitAsync(Wait.Limit);
        var exits = 0;

        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsTrue();
        app.Test.Time.Advance(ExitGuard.ExitSendLimit * 3);

        await Assert.That(app.Shell.ExitNotice).IsEqualTo("Sending the plan before closing: 1 of 1…");
        await Assert.That(app.Shell.Exiting.IsCompleted).IsFalse();
        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsTrue();
        await Assert.That(exits).IsEqualTo(0);

        release.SetResult();
        await review;
        await app.Shell.Exiting.WaitAsync(Wait.Limit);
        await Assert.That(exits).IsEqualTo(1);
    }

    [Test]
    public async Task A_close_gives_up_on_a_plan_that_comes_no_further_and_names_what_is_not_known()
    {
        using var app = await App.OpenAsync();
        app.Shell.StartAction("plan-tick:4169");
        app.Shell.StartAction("plan-move");
        await app.Shell.WhenIdleAsync();
        var actions = app.Test.Services.Actions;
        var page = (SprintsViewModel)app.Shell.CurrentPage!;

        // Each request is held until the test lets it through: an answer that does not end.
        var releases = new[] { new TaskCompletionSource(), new TaskCompletionSource() };
        var reached = new[] { new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var requests = 0;
        app.Fixtures.Capture.Hold = uri =>
        {
            if (!uri.Contains("/_apis/wit/workitems/", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            var at = requests++;
            reached[at].TrySetResult();
            return releases[at].Task;
        };
        var review = page.Plan.ReviewAsync();
        await page.Plan.WhenLoadedAsync();
        actions.ConfirmCommand.Execute(null);
        await reached[0].Task.WaitAsync(Wait.Limit);
        var exits = 0;
        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsTrue();

        // Coming further starts the time again.
        app.Test.Time.Advance(ExitGuard.ExitStallLimit - TimeSpan.FromSeconds(1));
        releases[0].SetResult();
        await reached[1].Task.WaitAsync(Wait.Limit);
        await NoticeSaysAsync(app.Shell, "2 of 2");
        app.Test.Time.Advance(ExitGuard.ExitStallLimit - TimeSpan.FromSeconds(1));
        await Assert.That(app.Shell.Exiting.IsCompleted).IsFalse();

        app.Test.Time.Advance(TimeSpan.FromSeconds(1));
        await app.Shell.Exiting.WaitAsync(Wait.Limit);

        await Assert.That(app.Shell.ExitNotice).StartsWith("It is not known whether User Story 4169 was sent. Close again to quit anyway.");
        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsFalse();
        await Assert.That(app.Shell.AskBeforeExit(() => exits++)).IsFalse();
        await Assert.That(exits).IsEqualTo(0);
        releases[1].SetResult();
        await review;
    }

    [Test]
    public async Task A_close_never_sends_the_plan()
    {
        using var app = await App.OpenAsync();
        var page = (SprintsViewModel)app.Shell.CurrentPage!;

        await Assert.That(page.HasUnsent).IsFalse();
        await Assert.That(await page.SendNowAsync()).IsTrue();
        await Assert.That(app.Fixtures.Bodies).IsEmpty();
    }

    [Test]
    public async Task Disconnecting_names_the_plan_and_drops_it()
    {
        using var app = await App.OpenAsync();
        var actions = app.Test.Services.Actions;
        app.Shell.NavigateTo("settings");
        await app.Shell.WhenIdleAsync();
        var settings = (SettingsViewModel)app.Shell.CurrentPage!;

        var disconnect = settings.Connection.DisconnectCommand.ExecuteAsync(null);
        await Assert.That(actions.Pending!.Consequence).Contains("Your plan is dropped too");
        actions.ConfirmCommand.Execute(null);
        await disconnect;

        await Assert.That(app.Draft.IsEmpty).IsTrue();
    }

    // Waits for the window's notice to say this; the send's time runs on a fake clock, so nothing else would tell.
    private static async Task NoticeSaysAsync(MainWindowViewModel shell, string words)
    {
        var said = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (shell.ExitNotice?.Contains(words, StringComparison.Ordinal) == true)
            {
                said.TrySetResult();
            }
        }

        shell.PropertyChanged += Check;
        try
        {
            Check(shell, new(nameof(shell.ExitNotice)));
            await said.Task.WaitAsync(Wait.Limit);
        }
        finally
        {
            shell.PropertyChanged -= Check;
        }
    }

    private sealed class App : IDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Test { get; init; }

        public required MainWindowViewModel Shell { get; init; }

        public required PlanDraft Draft { get; init; }

        // The whole shell on the Plan view with story 4165 moved and not sent.
        public static async Task<App> OpenAsync()
        {
            var fixtures = new DefaultFixtures(withApprovals: false);
            var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            var builder = new ShellBuilder();
            DevOpsDeck.App.Shell.Features.RegisterAll(builder);
            var shell = new MainWindowViewModel(builder.Registry, test.Services);
            shell.Start("sprints");
            await shell.WhenIdleAsync();
            shell.StartAction("view:plan");
            await shell.WhenIdleAsync();
            shell.StartAction("plan-tick:4165");
            shell.StartAction("plan-move");
            await shell.WhenIdleAsync();
            var draft = ((SprintsViewModel)shell.CurrentPage!).Plan.Draft;
            await Assert.That(draft.Count).IsEqualTo(1);
            return new App { Fixtures = fixtures, Test = test, Shell = shell, Draft = draft };
        }

        public void Dispose()
        {
            Test.Dispose();
            Fixtures.Dispose();
        }
    }
}
