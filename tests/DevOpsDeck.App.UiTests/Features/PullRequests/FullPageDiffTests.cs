using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

public class FullPageDiffTests
{
    [Test]
    [Arguments(1600, false)]
    [Arguments(1600, true)]
    [Arguments(900, true)]
    public async Task Escape_restores_the_originating_pane_without_reopening_the_file(int width, bool fromSide)
    {
        var result = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, width);
            window.Show();
            try
            {
                shell.Start(PullRequestsFeature.PageKey);
                await shell.WhenIdleAsync();
                shell.StartAction(fromSide ? "select-pull-request:4783" : "select-pull-request:4821");
                if (fromSide)
                {
                    shell.OpenBeside(new ItemRef(PullRequestsFeature.ItemKind, "4821"));
                }

                await shell.WhenIdleAsync();
                var detail = fromSide
                    ? (PullRequestDetailViewModel)shell.SidePane.Content!
                    : ((PullRequestsViewModel)shell.CurrentPage!).Panel.Detail;
                detail.StartAction("open-file:/src/Export/RetryBudget.cs");
                await detail.AllLoaded;
                Layouts.Settle(window);

                var pane = window.GetVisualDescendants().OfType<PullRequestDetailView>().Single(v => ReferenceEquals(v.DataContext, detail));
                var before = pane.Bounds.Width;
                var layout = window.SideLayout;
                var activeTab = shell.SidePane.ActiveTab;
                var diff = detail.FileDiff.Loaded;
                var embeddedTabs = detail.IsTabsShown;
                detail.FileTree.FilterText = "budget";

                detail.EnterFullPageDiffCommand.Execute(null);
                Layouts.Settle(window);
                var tookContentArea = pane.Bounds.Width > before && !detail.IsTabsShown;
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Layouts.Settle(window);

                return (embeddedTabs, tookContentArea,
                    restored: !detail.IsFullPageDiff && detail.IsTabsShown && Math.Abs(pane.Bounds.Width - before) < 1
                        && layout == window.SideLayout && ReferenceEquals(activeTab, shell.SidePane.ActiveTab),
                    sameDiff: detail.IsDiffOpen && ReferenceEquals(diff, detail.FileDiff.Loaded) && detail.FileTree.FilterText == "budget",
                    focused: window.FocusManager?.GetFocusedElement() is Visual visual && visual.GetVisualAncestors().Contains(pane));
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(result.embeddedTabs).IsTrue();
        await Assert.That(result.tookContentArea).IsTrue();
        await Assert.That(result.restored).IsTrue();
        await Assert.That(result.sameDiff).IsTrue();
        await Assert.That(result.focused).IsTrue();
    }
}
