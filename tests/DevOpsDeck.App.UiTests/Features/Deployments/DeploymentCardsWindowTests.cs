using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Deployments;

/// <summary>
/// The Deployments page's cards in the window: an environment has the same column in every app, the list's width chooses
/// between cards and rows, the arrows move the keyboard with the selection, and at every width a card says its state whole.
/// </summary>
public class DeploymentCardsWindowTests
{
    [Test]
    public async Task The_cards_share_columns_the_keys_move_among_them_and_a_narrow_list_shows_rows()
    {
        var found = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                var page = (DeploymentsViewModel)shell.CurrentPage!;
                var view = window.GetVisualDescendants().OfType<DeploymentsView>().Single();
                var cards = Items(view);
                if (!page.Targets.ShowsCards || cards.Count != 9)
                {
                    found.Add($"cards: {page.Targets.ShowsCards}, {cards.Count}");
                }

                found.AddRange(cards.GroupBy(c => Row(c).Environment)
                    .Where(g => g.Select(c => Boxes.Of(c, view).X).Distinct().Count() > 1)
                    .Select(g => $"{g.Key} is in more than one column"));
                found.AddRange(cards.Where(c => AutomationProperties.GetName(c)?.StartsWith(Row(c).Name, StringComparison.Ordinal) != true).Select(c => $"{Row(c).Key} has no name to read"));

                page.StartAction("select-target:orders-api/Test");
                await Layouts.SettleAsync(window);
                ListKeyboard.FocusRow(view, page.Selected!);
                foreach (var (key, target) in new[]
                {
                    (Key.Right, "orders-api/Prod"), (Key.Down, "orders-api docs/Test"), (Key.Down, "web/Prod"), (Key.Left, "web/Test"), (Key.Left, "web/Test"),
                    (Key.J, "web/Prod"), (Key.J, "web/Demo"), (Key.J, "search-indexer/Test"), (Key.K, "web/Demo"), (Key.Up, "orders-api docs/Test"), (Key.Up, "orders-api/Demo"),
                })
                {
                    Keys.Press(window, key, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    Check(window, target, key.ToString(), found);
                }

                // One pixel decides, and the keyboard stays on the target in either form.
                var from = LayoutWidths.CardsFrom(3);
                var column = view.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "Panes").ColumnDefinitions[0];
                foreach (var (width, isCards) in new[] { (from - 1, false), (from, true) })
                {
                    column.Width = new GridLength(width);
                    await Layouts.SettleAsync(window);
                    if (page.Targets.ShowsCards != isCards || view.GetVisualDescendants().OfType<DeploymentTargetRow>().Any(r => r.IsEffectivelyVisible) == isCards)
                    {
                        found.Add($"at {width} the targets show as cards: {page.Targets.ShowsCards}");
                    }

                    Check(window, "orders-api/Demo", $"at {width}", found);
                }

                Keys.Press(window, Key.Up, RawInputModifiers.None);
                if (!page.ShowsApproval)
                {
                    found.Add("Up from the first app does not reach the approvals");
                }
            },
            startPage: DeploymentsFeature.PageKey);

        await Assert.That(found).IsEmpty();
    }

    [Test]
    public async Task At_every_width_a_card_stays_inside_its_edge_and_says_its_states_whole()
    {
        var targets = new List<(TargetDeployments Target, DateTimeOffset Now)>();
        foreach (var five in new[] { false, true })
        {
            using var fixtures = new DefaultFixtures(fiveEnvironments: five);
            var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
            targets.AddRange(DeploymentRules.StateOfAll(list, fixtures.Connection.Profile).Select(t => (t, fixtures.Time.GetUtcNow())));
        }

        var problems = await HeadlessApp.RunAsync(() =>
        {
            var problems = new List<string>();
            var inside = ((Thickness)Application.Current!.FindResource("Inset.2")!).Left * 2 + 2;
            var narrowest = (int)(LayoutWidths.Token("Size.EnvironmentCard.Min") - inside);
            foreach (var (target, now) in targets)
            {
                var row = new DeploymentTargetRowViewModel(target.Key);
                row.Update(target, now);
                row.ShowCard(now, _ => ApprovalWaitsFor.NotKnown, isRead: true);
                var card = new DeploymentCardView { DataContext = row, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
                var window = new Window { Width = 400, Height = 400, Content = card };
                window.Show();
                for (var width = (int)LayoutWidths.Token("Size.EnvironmentCard.Max"); width >= narrowest; width -= width - LayoutWidths.Step < narrowest && width > narrowest ? width - narrowest : LayoutWidths.Step)
                {
                    card.Width = width;
                    Layouts.Settle(window, 1);
                    foreach (var text in card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
                    {
                        if (Boxes.Of(text, card) is var box && (box.Right > width + 0.5 || box.X < -0.5))
                        {
                            problems.Add($"{row.Key} at {width}: '{text.Text}' {box} is outside the card");
                        }

                        // Only what a deployment or an environment is called may trim, never what happens to it.
                        if (text.DataContext is DeploymentCardLine line && text.Text == line.Text && text.TextLayout.TextLines.Any(l => l.HasCollapsed || l.HasOverflowed))
                        {
                            problems.Add($"{row.Key} at {width}: '{text.Text}' is cut");
                        }
                    }
                }

                window.Close();
            }

            return Task.FromResult(problems);
        });

        await Assert.That(targets.Count).IsGreaterThan(15);
        await Assert.That(problems).IsEmpty();
    }

    private static void Check(Window window, string target, string after, List<string> found)
    {
        var focused = window.FocusManager?.GetFocusedElement();
        if ((focused as Control)?.DataContext is not DeploymentTargetRowViewModel row || row.Key != target || focused is not ListBoxItem { IsSelected: true, IsEffectivelyVisible: true })
        {
            found.Add($"{after}: the keyboard is on {Keys.Describe(focused)} ({((focused as Control)?.DataContext as DeploymentTargetRowViewModel)?.Key}), not on {target}");
        }
    }

    private static List<ListBoxItem> Items(Visual view) =>
        [.. view.GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsEffectivelyVisible && i.DataContext is DeploymentTargetRowViewModel)];

    private static DeploymentTargetRowViewModel Row(ListBoxItem item) => (DeploymentTargetRowViewModel)item.DataContext!;
}
