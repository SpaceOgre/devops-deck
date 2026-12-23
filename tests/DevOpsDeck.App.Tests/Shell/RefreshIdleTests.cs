using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The shell's idle after F5: a pane reads again only once the lists are in, so <see cref="MainWindowViewModel.WhenIdleAsync"/>
/// waits for the panes too. Before it did, a caller could be told the shell was idle with a pane's reads not yet started.
/// </summary>
public class RefreshIdleTests
{
    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Idle_after_F5_waits_for_the_reads_the_pane_starts_once_the_list_is_in()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var shell = new MainWindowViewModel(builder.Registry, test.Services);
        shell.Start("sprints");
        await shell.WhenIdleAsync();
        shell.StartAction("select-work-item:4131");
        await shell.WhenIdleAsync();

        var answer = new TaskCompletionSource();
        fixtures.Capture.Hold = uri => uri.Contains("/_apis/wit/wiql", StringComparison.Ordinal) ? answer.Task : Task.CompletedTask;
        var before = fixtures.Requests.Count;
        shell.Refresh();
        var idle = shell.WhenIdleAsync();
        var idleWithTheListStillOut = idle.IsCompleted;
        answer.SetResult();
        await idle;

        await Assert.That(idleWithTheListStillOut).IsFalse();
        await Assert.That(fixtures.Requests.Skip(before).Count(r => r.Contains("/workItems/4131/comments?", StringComparison.Ordinal))).IsEqualTo(1);
    }
}
