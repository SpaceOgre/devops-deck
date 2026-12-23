using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The Comments tab's order in a real (headless) visual tree: the drop-down beside New comment shows the order, and new
/// activity that moves threads (a refresh, another order) keeps the thread under the cursor where it is on screen.
/// </summary>
public class ThreadOrderViewTests
{

    private static double TopOf(PullRequestDetailView view, ScrollViewer scroll, ThreadRow thread)
    {
        var list = view.FindControl<ItemsControl>(thread.IsUnresolved ? "UnresolvedList" : "ResolvedList")!;
        var container = list.ContainerFromItem(thread)!;
        return container.TranslatePoint(default, scroll)!.Value.Y;
    }

    [Test]
    public async Task The_drop_down_shows_the_order_and_a_refresh_that_moves_threads_keeps_the_selected_one_in_place()
    {
        var result = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = 900, Height = 500, Content = view };
            window.Show();

            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            detail.ShowTab(PullRequestTab.Comments);
            await detail.AllLoaded;
            Layouts.Settle(view, rounds: 5);
            var picker = view.FindControl<ComboBox>("ThreadOrderPicker")!;
            var shown = ((ThreadOrderChoice)picker.SelectedItem!).Label;
            var tip = ToolTip.GetTip(picker) as string;

            // Thread 13 (far down) under the cursor and scrolled into the middle of the view.
            var comments = view.FindControl<ScrollViewer>("CommentsScroll")!;
            var thirteen = detail.Comments.UnresolvedThreads.Single(t => t.Id == 13);
            detail.Comments.SelectThread(thirteen);
            Layouts.Settle(view, rounds: 5);
            var anchorTop = Math.Min(150, comments.Viewport.Height / 2);
            comments.Offset = new Vector(0, Math.Max(0, comments.Offset.Y + TopOf(view, comments, thirteen) - anchorTop));
            Layouts.Settle(view, rounds: 5);
            var before = TopOf(view, comments, thirteen);

            // Thread 12, below it, gets a reply: it moves to the top, above 13.
            fixtures.Capture.MapBody = (uri, body) =>
            {
                if (!uri.Contains("/pullRequests/4821/threads", StringComparison.Ordinal))
                {
                    return body;
                }

                var json = JsonNode.Parse(body)!;
                var list = json["value"]!.AsArray().Single(t => t!["id"]!.GetValue<int>() == 12)!["comments"]!.AsArray();
                var reply = list[0]!.DeepClone();
                reply["id"] = 99;
                reply["parentCommentId"] = 1;
                reply["publishedDate"] = "2026-12-14T10:00:00Z";
                list.Add(reply);
                return json.ToJsonString();
            };
            await panel.RefreshAndWaitAsync();
            await detail.AllLoaded;
            Layouts.Settle(view, rounds: 5);
            var first = detail.Comments.UnresolvedThreads[0].Id;
            var afterRefresh = TopOf(view, comments, thirteen);

            // The hold lets go once the new order is laid out: the reader's own scrolling, and a later change of the
            // content's height, are not pulled back to it.
            var holding = view.IsHoldingPlace;
            var scrolled = comments.Offset.Y + 40;
            comments.Offset = new Vector(0, scrolled);
            window.Height -= 60;
            Layouts.Settle(view, rounds: 5);
            var keptScroll = comments.Offset.Y;
            window.Height += 60;
            Layouts.Settle(view, rounds: 5);
            comments.Offset = new Vector(0, Math.Max(0, comments.Offset.Y + TopOf(view, comments, thirteen) - anchorTop));
            Layouts.Settle(view, rounds: 5);

            // Another order from the drop-down: 13 is first now, so it cannot stay halfway down, but it stays in view (the
            // view is scrolled to it, not left at an offset that now shows other threads).
            picker.SelectedItem = detail.Comments.ThreadOrderChoices.Single(c => c.Order == ThreadOrder.OldestFirst);
            Layouts.Settle(view, rounds: 5);
            var afterOrder = TopOf(view, comments, thirteen);
            var saved = test.Services.Settings.Current.CommentOptions.Order;
            var viewport = comments.Viewport.Height;
            var thirteenFirst = detail.Comments.UnresolvedThreads[0].Id == 13;
            window.Close();
            return (shown, tip, anchorTop, before, first, afterRefresh, afterOrder, saved, selected: detail.Comments.SelectedThread!.Id, viewport, thirteenFirst, holding, scrolled, keptScroll);
        });

        await Assert.That(result.shown).IsEqualTo("Newest first");
        await Assert.That(result.tip).Contains("latest comment");
        await Assert.That(result.first).IsEqualTo(12);
        await Assert.That(result.before).IsEqualTo(result.anchorTop).Within(1);
        await Assert.That(result.afterRefresh).IsEqualTo(result.before).Within(1);
        await Assert.That(result.holding).IsFalse();
        await Assert.That(result.keptScroll).IsEqualTo(result.scrolled).Within(1);
        await Assert.That(result.thirteenFirst).IsTrue();
        await Assert.That(result.afterOrder).IsGreaterThanOrEqualTo(0);
        await Assert.That(result.afterOrder).IsLessThan(result.viewport);
        await Assert.That(result.saved).IsEqualTo(ThreadOrder.OldestFirst);
        await Assert.That(result.selected).IsEqualTo(13);
    }
}
