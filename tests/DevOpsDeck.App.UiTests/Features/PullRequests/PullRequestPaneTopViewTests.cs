using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// A pull request's pane in a window, in every state, from a side pane's narrowest to a wide one, with usual and large text:
/// the row of buttons keeps to one line with nothing lost, and nothing passes the edge. And a long description folded.
/// </summary>
public class PullRequestPaneTopViewTests
{
    private static readonly bool[] _textSizes = [false, true];

    private static readonly int[] _widths = [400, 480, 560, 640, 760, 900, 1100];

    [Test]
    public async Task The_row_keeps_every_action_in_every_state_at_every_width()
    {
        var (wrong, looked) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
            await panel.WhenLoadedAsync();
            var row = panel.NeedsMyReview.Single(r => r.Id == 4830);
            panel.Detail.Selected = row;
            await panel.Detail.AllLoaded;
            var pr = row.Snapshot! with
            {
                CreatedByMe = true,
                AutoCompleteSetBy = "Alex Example",
                HasConflicts = true,
                MergeQueue = SampleMergeQueue.Read("Car 2: inspection under way"),
                Description = string.Join(' ', Enumerable.Repeat("A text long enough to be folded.", 60)),
            };
            var theirs = pr with { CreatedByMe = false, AutoCompleteSetBy = null, MyVote = 0 };
            (string Name, PullRequestSnapshot Pr)[] states =
            [
                ("mine, on", pr),
                ("mine", pr with { AutoCompleteSetBy = null, VotePolicies = [new VotePolicy(VotePolicyKind.Minimum, 1, CreatorCounts: false, BlocksLastPusher: false, EveryPush: false, IsMet: false)] }),
                ("draft", pr with { IsDraft = true, AutoCompleteSetBy = null }),
                ("to review", theirs with { Author = "Alexandra Maximiliana Example-Sample of the Platform and Tooling Team" }),
                ("voted", theirs with { MyVote = 5, AutoCompleteSetBy = "Noor Sample" }),
                ("abandoned", pr with { State = PullRequestState.Abandoned }),
                ("completed", pr with { State = PullRequestState.Completed }),
            ];

            var view = new PullRequestDetailView { DataContext = panel.Detail };
            var window = new Window { Width = 900, Height = 900, Content = view };
            window.Show();
            var found = new List<string>();
            var count = 0;
            foreach (var large in _textSizes)
            {
                view.Classes.Set("large-text", large);
                foreach (var (name, state) in states)
                {
                    row.Update(state, state.CreatedAt!.Value.AddHours(2));
                    foreach (var width in _widths)
                    {
                        Layouts.ToWidth(window, width);
                        var where = string.Create(CultureInfo.InvariantCulture, $"{name} {width}{(large ? " large" : string.Empty)}");
                        var buttons = view.GetVisualDescendants().OfType<ActionRow>().Single();
                        count++;
                        found.AddRange(ActionRows.WrongIn(buttons).Select(w => $"{where}: {w}"));
                        found.AddRange(ActionRows.PastTheEdge(view, width).Select(w => $"{where}: {w}"));
                    }
                }
            }

            window.Close();
            return (found, count);
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(looked).IsEqualTo(98);
    }

    [Test]
    public async Task A_count_that_comes_while_the_header_wraps_never_lies_under_the_next_tab()
    {
        var (comments, files) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
            await panel.WhenLoadedAsync();
            var view = new PullRequestDetailView { DataContext = panel.Detail };
            var window = new Window { Width = 484, Height = 900, Content = view };
            window.Show();
            Layouts.Settle(window);
            panel.Detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await panel.Detail.AllLoaded;
            Layouts.Settle(window);
            var tabs = view.GetVisualDescendants().OfType<TabBarItem>().ToList();
            var seen = (tabs[1].Bounds.X + tabs[1].DesiredSize.Width, tabs[2].Bounds.X);
            window.Close();
            return seen;
        });

        await Assert.That(files).IsGreaterThanOrEqualTo(comments);
    }

    [Test]
    public async Task A_long_text_is_folded_and_opens_with_its_button_or_when_the_focus_goes_below_the_cut()
    {
        var seen = await HeadlessApp.RunAsync(() =>
        {
            var link = new Button { Content = "A link", Height = 20 };
            var text = new Border { Height = 125 };
            var folded = new FoldedContent { CutHeight = 100, Child = new StackPanel { Children = { text, link } }, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
            var window = new Window { Width = 400, Height = 600, Content = folded };
            window.Show();
            Layouts.Settle(window);
            var button = folded.GetVisualDescendants().OfType<Button>().Single(b => b != link);
            var clip = folded.GetVisualChildren().OfType<Decorator>().Single();
            var steps = new List<string> { Now() };

            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            steps.Add(Now());
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            steps.Add(Now());
            link.Focus();
            steps.Add(Now());

            // Only a little too long: whole, and no button.
            folded.IsOpen = false;
            text.Height = 100;
            steps.Add(Now());
            window.Close();
            return Task.FromResult(string.Join("; ", steps));

            string Now()
            {
                Layouts.Settle(window);
                return $"{clip.Bounds.Height} {(button.IsVisible ? button.Content : "-")}";
            }
        });

        await Assert.That(seen).IsEqualTo("100 Show all; 153 Show less; 100 Show all; 153 Show less; 128 -");
    }
}
