using Avalonia.Headless;
using Avalonia.Input;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

public class FocusedRefreshTests
{
    [Test]
    [Arguments(Pane.List)]
    [Arguments(Pane.Detail)]
    [Arguments(Pane.Side)]
    public async Task Shift_F5_refreshes_the_focused_pane(Pane pane)
    {
        DefaultFixtures? fixtures = null;
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            shell.StartAction("select-pull-request:4821");
            var tab = shell.OpenBeside(PullRequestItemTab.RefOf(4833))!;
            await shell.WhenIdleAsync();
            shell.Panes.Focus(pane);
            await Layouts.SettleAsync(window);

            var command = shell.BuildCommands().SingleOrDefault(c => c.Shortcut == "Shift+F5");
            if (command is null)
            {
                found.Add("The palette has no focused refresh shortcut.");
            }

            var before = fixtures!.Requests.Count;
            var tabLoadedAt = tab.LoadedAt;
            test.Time.Advance(TimeSpan.FromSeconds(1));
            window.KeyPress(Key.F5, RawInputModifiers.Shift, PhysicalKey.F5, null);
            window.KeyRelease(Key.F5, RawInputModifiers.Shift, PhysicalKey.F5, null);
            await test.Sync.WhenSettledAsync();
            await tab.WhenIdleAsync();
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            var requests = fixtures.Requests.Skip(before).ToList();
            var lists = requests.Any(r => r.Contains("/_apis/git/pullrequests?", StringComparison.OrdinalIgnoreCase));
            var detail = requests.Any(r => r.Contains("/pullRequests/4821/threads?", StringComparison.Ordinal));
            var detailById = requests.Any(r => r.Contains("/_apis/git/pullrequests/4821?", StringComparison.OrdinalIgnoreCase));
            var side = requests.Any(r => r.Contains("/_apis/git/pullrequests/4833?", StringComparison.OrdinalIgnoreCase));
            var tabReloaded = tab.LoadedAt > tabLoadedAt;
            var reads = pane switch
            {
                Pane.List => lists && !detailById && !tabReloaded,
                Pane.Detail => !lists && detail && !tabReloaded,
                Pane.Side => !lists && !detail && side && tabReloaded,
                _ => false,
            };
            if (!reads)
            {
                found.Add($"Shift+F5 with {pane} focused sent {string.Join(", ", requests)}");
            }
        }, before: f => fixtures = f, startPage: PullRequestsFeature.PageKey);

        await Assert.That(problems).IsEmpty();
    }
}
