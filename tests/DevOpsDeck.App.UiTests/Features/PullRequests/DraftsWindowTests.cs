using System.Globalization;
using System.Net;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>Draft comments in the window: Ctrl+S in the comment dialog, and every kind of card and banner from wide to narrow.</summary>
public class DraftsWindowTests
{
    private static readonly string[] _places = ["tab:comments", "open-file:src/Export/RetryBudget.cs"];

    private static readonly int[] _widths = [400, 480, 560, 760, 1100];

    [Test]
    public async Task Ctrl_S_keeps_the_message_and_sends_nothing()
    {
        var wrong = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            shell.StartAction("select-pull-request:4821");
            await shell.WhenIdleAsync();
            shell.StartAction("new-comment");
            await Layouts.SettleAsync(window);
            window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart).Focus();
            test.Services.Actions.Comment = "Kept with the keyboard";
            await Layouts.SettleAsync(window);
            Keys.Press(window, Key.S, RawInputModifiers.Control);
            await Layouts.UntilAsync(window, () => !test.Services.Actions.IsConfirming);
            await Layouts.SettleAsync(window);
            var drafts = test.Services.CommentDrafts.For(test.Services.Connection.Current!.CacheKey).All;
            if (drafts is not [{ Text: "Kept with the keyboard", State: CommentDraftState.Kept }])
            {
                found.Add($"{drafts.Count} drafts");
            }

            var marks = window.GetVisualDescendants().OfType<PullRequestRow>()
                .Where(r => r.DataContext is PullRequestRowViewModel { Id: 4821 })
                .SelectMany(r => r.GetVisualDescendants().OfType<TextBlock>()).Count(t => t.IsEffectivelyVisible && t.Text == "1");
            if (marks != 1)
            {
                found.Add($"the row shows the number {marks} times");
            }
        }, startPage: PullRequestsFeature.PageKey);

        await Assert.That(wrong).IsEmpty();
    }

    [Test]
    public async Task Cards_and_banners_stay_inside_the_pane_at_every_width()
    {
        var (wrong, cards, inDiff) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            await detail.AllLoaded;
            var store = test.Services.CommentDrafts.For(fixtures.Connection.CacheKey);
            var draft = new CommentDraft
            {
                Id = Guid.NewGuid(),
                AuthorId = fixtures.Connection.UserId,
                Project = fixtures.Connection.Project,
                RepositoryId = detail.Selected.Snapshot!.RepositoryId,
                PullRequestId = 4821,
                Kind = CommentDraftKind.New,
                Text = string.Join(' ', Enumerable.Repeat("An invented text long enough to wrap.", 6)),
                SavedAt = test.Time.GetUtcNow(),
            };
            var lines = new DraftLines("/src/Export/RetryBudget.cs", IsLeft: false, 28, 1, 28, 5, 2, 1, 3, "x");
            store.Save(draft);
            store.Save(draft with { Id = Guid.NewGuid(), Kind = CommentDraftKind.Reply, ThreadId = 2, ThreadName = "Noor Sample's thread" });
            store.Save(draft with { Id = Guid.NewGuid(), Kind = CommentDraftKind.Reply, ThreadId = 4711, ThreadName = "Noor Sample's thread" });
            store.Save(draft with { Id = Guid.NewGuid(), Kind = CommentDraftKind.Line, Lines = lines });
            store.Save(draft with { Id = Guid.NewGuid(), Kind = CommentDraftKind.Line, Lines = lines with { SecondIteration = 2, Text = "a line that is gone" } });
            store.Save(draft with { Id = Guid.NewGuid(), State = CommentDraftState.Unknown, Sends = [new DraftSend("x", test.Time.GetUtcNow(), CommentDraftKind.New, null, null, OnFile: false, [], KnowsOthers: true)] });

            // One like a comment that is there, and one to a resolved thread: the longest notes.
            store.Save(draft with
            {
                Id = Guid.NewGuid(),
                Kind = CommentDraftKind.Reply,
                ThreadId = 3,
                ThreadName = "Ivo Sample's thread",
                State = CommentDraftState.Unknown,
                Sends = [new DraftSend("Done in the second commit.", test.Time.GetUtcNow(), CommentDraftKind.Reply, 3, null, OnFile: false, [], KnowsOthers: false)],
            });
            store.Save(draft with { Id = Guid.NewGuid(), Kind = CommentDraftKind.Reply, ThreadId = 3, ThreadName = "Ivo Sample's thread" });
            await detail.Comments.Drafts.Check.Loaded;

            // One refused, so the failure's banner shows too.
            fixtures.Capture.Status = (method, uri) => method == "POST" && uri.Contains("/threads", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null;
            detail.StartAction("publish-drafts");
            test.Services.Actions.Confirm();
            await test.Services.Actions.LastRun;
            await detail.AllLoaded;

            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = 900, Height = 900, Content = view };
            window.Show();
            var found = new List<string>();
            var most = 0;
            var diffCards = 0;
            foreach (var place in _places)
            {
                detail.StartAction(place);
                await detail.AllLoaded;
                detail.Comments.IsResolvedExpanded = true;
                foreach (var width in _widths)
                {
                    Layouts.ToWidth(window, width);
                    found.AddRange(view.GetVisualDescendants().OfType<TabBar>().Where(b => b.Name == "PrTabs" && b.IsEffectivelyVisible).SelectMany(b => ActionRows.PastTheEdge(b, width - Boxes.Of(b, window).X))
                        .Select(w => string.Create(CultureInfo.InvariantCulture, $"tabs {width}: {w}")));
                    var shown = view.GetVisualDescendants().OfType<DraftCard>().Where(c => c.IsEffectivelyVisible).ToList();
                    if (place.StartsWith("tab", StringComparison.Ordinal))
                    {
                        most = Math.Max(most, shown.Count);
                    }
                    else
                    {
                        diffCards = Math.Max(diffCards, shown.Count);
                    }

                    foreach (var control in shown.Cast<Control>().Concat(view.GetVisualDescendants().OfType<DraftsBanner>().Where(b => b.IsEffectivelyVisible)))
                    {
                        var box = Boxes.Of(control, window);
                        foreach (var part in control.GetVisualDescendants().OfType<Control>().Where(c => c is Button or TextBlock && c.IsEffectivelyVisible))
                        {
                            var at = Boxes.Of(part, window);
                            if (at.Left < box.Left - 0.5 || at.Right > box.Right + 0.5 || at.Right > width)
                            {
                                found.Add(string.Create(CultureInfo.InvariantCulture, $"{place} {width}: {Keys.Describe(part)} at {at}, its card {box}"));
                            }
                        }
                    }
                }
            }

            window.Close();
            return (found, most, diffCards);
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(cards).IsEqualTo(8);
        await Assert.That(inDiff).IsGreaterThanOrEqualTo(1);
    }
}
