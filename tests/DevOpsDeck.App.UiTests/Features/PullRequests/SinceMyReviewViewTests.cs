using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>"Since my last review" in the window: the drop-down beside the summary and the diff header's line.</summary>
public class SinceMyReviewViewTests
{
    [Test]
    [Arguments(1600)]
    [Arguments(1000)]
    public async Task The_drop_down_fits_its_column_and_choosing_in_it_says_what_is_compared(int width)
    {
        var result = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Time.Advance(TimeSpan.FromHours(13));
            var (shell, window) = ShellWindow.Create(test, width);
            window.Show();
            try
            {
                shell.Start(PullRequestsFeature.PageKey);
                await shell.WhenIdleAsync();
                shell.StartAction("select-pull-request:4821");
                await shell.WhenIdleAsync();
                var detail = ((PullRequestsViewModel)shell.CurrentPage!).Panel.Detail;
                detail.StartAction("tab:files");
                await detail.AllLoaded;
                Layouts.Settle(window);

                var picker = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "ChangeSetPicker");
                var column = picker.GetVisualAncestors().OfType<Border>().First(b => b.Name == "TreeColumnHost");
                var closedHeight = picker.Bounds.Height;
                picker.SelectedIndex = 1;
                await detail.AllLoaded;
                Layouts.Settle(window);
                await detail.AllLoaded;
                Layouts.Settle(window);

                // Read here: a narrow window's diff takes the whole pane, tree column and all.
                var shown = picker.IsEffectivelyVisible;
                var fits = picker.Bounds.Width <= column.Bounds.Width;
                var chosen = detail.IsShowingSinceReview && detail.FileTree.FileRows.Count == 2;
                var oneLine = picker.Bounds.Height <= closedHeight + 0.5;

                detail.StartAction("open-file:/src/Export/RetryBudget.cs");
                await detail.AllLoaded;
                Layouts.Settle(window);
                await detail.AllLoaded;
                Layouts.Settle(window);

                var compared = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "Compared");
                return (shown, fits, chosen, oneLine,
                    compared: compared.IsEffectivelyVisible && compared.Text!.StartsWith("Since your last review", StringComparison.Ordinal));
            }
            finally
            {
                window.Close();
            }
        });

        await Assert.That(result.shown).IsTrue();
        await Assert.That(result.fits).IsTrue();
        await Assert.That(result.oneLine).IsTrue();
        await Assert.That(result.chosen).IsTrue();
        await Assert.That(result.compared).IsTrue();
    }
}
