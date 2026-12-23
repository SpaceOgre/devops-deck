using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The thumb on a comment in a real (headless) visual tree, through the one comment template (<c>CommentBlock</c>): shown
/// with its count where a comment has likes, hidden (but there) where it has none, marked when the signed-in user liked
/// it, with who liked it in its tooltip; a click likes at once.
/// </summary>
public class CommentLikeViewTests
{
    [Test]
    public async Task The_thumb_shows_the_count_marks_yours_and_a_click_likes_at_once()
    {
        var result = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
            await panel.WhenLoadedAsync();
            var detail = panel.Detail;
            var view = new PullRequestDetailView { DataContext = detail };
            var window = new Window { Width = 900, Height = 700, Content = view };
            window.Show();
            detail.Selected = panel.CreatedByMe.Single(r => r.Id == 4821);
            detail.ShowTab(PullRequestTab.Comments);
            await detail.AllLoaded;
            Layouts.Settle(view, rounds: 5);

            Button Thumb(int thread, int comment)
            {
                var block = view.GetVisualDescendants().OfType<CommentBlock>()
                    .First(b => b.DataContext is ThreadCommentRow row && row.ThreadId == thread && row.Id == comment);
                return block.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Like");
            }

            string? Count(Button thumb) => thumb.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(t => t.Name == "PART_LikeCount" && t.IsVisible)?.Text;

            var several = Thumb(9, 1);
            var mine = Thumb(2, 1);
            var none = Thumb(14, 1);
            var shown = (several.IsVisible, several.Opacity, Count(several), ToolTip.GetTip(several) as string);
            var marked = (mine.Classes.Contains("ghost"), mine.Background?.ToString(), Count(mine));
            var hidden = (none.IsVisible, none.Opacity, Count(none), none.IsHitTestVisible);
            var shownTakesClicks = several.IsHitTestVisible;

            // The keyboard reaches the hidden thumb (Tab): focus in the comment shows it, and then it takes clicks.
            none.Focus(NavigationMethod.Tab);
            Layouts.Settle(view, rounds: 5);
            var focused = (none.Opacity, none.IsHitTestVisible);
            view.Focus();
            Layouts.Settle(view, rounds: 5);

            // Azure DevOps keeps the like: the threads read again after it say so too.
            fixtures.Capture.MapBody = (uri, body) =>
            {
                if (!uri.Contains("/pullRequests/4821/threads", StringComparison.Ordinal) || uri.Contains("/likes", StringComparison.Ordinal))
                {
                    return body;
                }

                var json = System.Text.Json.Nodes.JsonNode.Parse(body)!;
                var comment = json["value"]!.AsArray().Single(t => t!["id"]!.GetValue<int>() == 14)!["comments"]!.AsArray().Single(c => c!["id"]!.GetValue<int>() == 1)!;
                comment["usersLiked"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"id":"5a3c1e00-0000-4000-8000-000000000001","displayName":"Alex Example"}]""");
                return json.ToJsonString();
            };
            none.Command!.Execute(none.CommandParameter);
            await test.Services.Actions.LastRun;
            Layouts.Settle(view, rounds: 5);
            var after = (Count(Thumb(14, 1)), Thumb(14, 1).Opacity, test.Services.Actions.LastResult!.Message);
            window.Close();
            return (shown, marked, markedDifferent: mine.Background != several.Background, hidden, shownTakesClicks, focused, after);
        });

        await Assert.That(result.shown).IsEqualTo((true, 1d, "2", "Liked by Noor Sample and Ivo Sample. Click to like it."));
        await Assert.That(result.marked.Item3).IsEqualTo("2");
        await Assert.That(result.markedDifferent).IsTrue();
        await Assert.That(result.hidden).IsEqualTo((true, 0d, (string?)null, false));
        await Assert.That(result.shownTakesClicks).IsTrue();
        await Assert.That(result.focused).IsEqualTo((1d, true));
        await Assert.That(result.after).IsEqualTo(("1", 1d, "Liked Noor Sample's comment (!4821)."));
    }
}
