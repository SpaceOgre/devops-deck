using System.Net;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Sprints;

/// <summary>A move still waiting when the app is closed or the connection goes, over the whole shell.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class BacklogExitTests
{
    [Test]
    public async Task A_close_says_it_is_sending_and_exits_once_however_often_it_is_asked()
    {
        using var app = await App.OpenAsync();
        var release = app.HoldWrites();
        var exits = 0;

        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsTrue();
        await Assert.That(app.Shell.ExitNotice).IsEqualTo("Sending the move of User Story 4165 before closing…");
        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsTrue();
        release.SetResult();
        await app.Shell.Exiting;

        await Assert.That(exits).IsEqualTo(1);
        await Assert.That(app.Sent).IsEqualTo(1);
        await Assert.That(app.Shell.ExitNotice).IsNull();
    }

    [Test]
    public async Task A_send_with_no_answer_is_waited_for_10_s_and_the_next_close_goes_through()
    {
        using var app = await App.OpenAsync();
        var release = app.HoldWrites();
        var exits = 0;
        app.Shell.SendBeforeExit(() => exits++);

        app.Test.Time.Advance(ExitGuard.ExitSendLimit);
        await app.Shell.Exiting;

        await Assert.That(app.Shell.ExitNotice).StartsWith("It is not known whether the move of User Story 4165 was sent.");
        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsFalse();
        await Assert.That(app.Shell.AskBeforeExit(() => exits++)).IsFalse();
        await Assert.That(exits).IsEqualTo(0);
        release.SetResult();
    }

    [Test]
    public async Task Restart_and_update_waits_again_for_a_send_that_a_close_gave_up()
    {
        using var app = await App.OpenAsync();
        var release = app.HoldWrites();
        var exits = 0;
        app.Shell.SendBeforeExit(() => exits++);
        app.Test.Time.Advance(ExitGuard.ExitSendLimit);
        await app.Shell.Exiting;

        app.Shell.Exits.WaitAgain();
        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsTrue();
        release.SetResult();
        await app.Shell.Exiting;

        await Assert.That((exits, app.Sent)).IsEqualTo((1, 1));
    }

    [Test]
    public async Task A_refused_send_keeps_the_app_open_with_the_failure()
    {
        using var app = await App.OpenAsync();
        app.Fixtures.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Forbidden : null;
        var exits = 0;

        app.Shell.SendBeforeExit(() => exits++);
        await app.Shell.Exiting;

        await Assert.That(exits).IsEqualTo(0);
        await Assert.That(app.Shell.ExitNotice).IsNull();
        await Assert.That(app.Test.Services.Actions.LastResult!.Succeeded).IsFalse();
        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsFalse();
    }

    [Test]
    public async Task With_a_dialog_open_the_close_says_to_finish_it_and_the_time_does_not_run()
    {
        using var app = await App.OpenAsync();
        var actions = app.Test.Services.Actions;
        var other = actions.RunAsync(new ActionRequest("Another action?", "It has a dialog.", "Nothing is sent.", "Do it", _ => Task.CompletedTask));
        var exits = 0;

        await Assert.That(app.Shell.SendBeforeExit(() => exits++)).IsTrue();
        await Assert.That(app.Shell.ExitNotice).StartsWith("Finish the open dialog first");
        app.Test.Time.Advance(ExitGuard.ExitSendLimit * 2);
        await Assert.That(app.Shell.Exiting.IsCompleted).IsFalse();

        actions.CancelCommand.Execute(null);
        await other;
        await app.Shell.Exiting;

        await Assert.That(exits).IsEqualTo(1);
        await Assert.That(app.Sent).IsEqualTo(1);
    }

    [Test]
    public async Task A_move_waiting_at_disconnect_is_sent_to_the_connection_it_was_made_in()
    {
        using var app = await App.OpenAsync();

        await app.Test.Services.Connection.DisconnectAsync();
        await Wait.UntilAsync(() => app.Sent > 0);

        await Assert.That(app.Sent).IsEqualTo(1);
        await Assert.That(app.Fixtures.Bodies.Single(b => b.Method == "PATCH").Uri).StartsWith("https://dev.azure.com/fabrikam-sample/");
    }

    // The whole shell on the Backlog view, with story 4165 moved up and not yet sent.
    private sealed class App : IDisposable
    {
        public required DefaultFixtures Fixtures { get; init; }

        public required TestServices Test { get; init; }

        public required MainWindowViewModel Shell { get; init; }

        public int Sent => Fixtures.Bodies.Count(b => b.Uri.Contains("/workitemsorder", StringComparison.Ordinal));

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
            shell.StartAction("view:backlog");
            await shell.WhenIdleAsync();
            shell.StartAction("select-work-item:4165");
            await shell.WhenIdleAsync();
            var page = (SprintsViewModel)shell.CurrentPage!;
            page.MoveRow(BacklogOrder.Up);
            await Assert.That(page.HasUnsent).IsTrue();
            return new App { Fixtures = fixtures, Test = test, Shell = shell };
        }

        public TaskCompletionSource HoldWrites()
        {
            var release = new TaskCompletionSource();
            Fixtures.Capture.Hold = uri => uri.Contains("/workitemsorder", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
            return release;
        }

        public void Dispose()
        {
            Fixtures.Capture.Hold = null;
            Test.Dispose();
            Fixtures.Dispose();
        }
    }
}
