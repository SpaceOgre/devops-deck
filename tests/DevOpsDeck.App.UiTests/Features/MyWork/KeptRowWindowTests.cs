using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.MyWork;

/// <summary>
/// A kept row in the real My work page: drawn selected in its place with its reason, and gone without a trace once another
/// row is clicked or the arrow keys go on, although a <c>ListBox</c> writes null back when its selected row goes.
/// </summary>
public class KeptRowWindowTests
{
    [Test]
    public async Task A_kept_row_is_drawn_with_its_reason_and_goes_when_another_row_is_chosen()
    {
        var gone = 0;
        string[] ways = ["click", "down", "list"];
        var tried = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                var home = (MyWorkViewModel)shell.CurrentPage!;
                var panel = home.PullRequests!;
                foreach (var how in ways)
                {
                    tried++;
                    var (row, next) = (panel.NeedsMyReview[1], panel.NeedsMyReview[2]);
                    await Click(window, ItemOf(window, row)!);
                    await shell.WhenIdleAsync();
                    var tab = panel.Detail.Tab;
                    gone = row.Id;
                    await RefreshAsync(window, home);

                    var item = ItemOf(window, row);
                    if (item is not { IsSelected: true } || home.Selected != row || panel.NeedsMyReview.IndexOf(row) != 1 || panel.Detail.Tab != tab)
                    {
                        found.Add($"{how}: the row that left is not drawn as the selected one in its place.");
                        return;
                    }

                    if (!item.GetVisualDescendants().OfType<Badge>().Any(b => b.IsEffectivelyVisible && b.Text == row.KeptReason && b.Bounds.Width > 0))
                    {
                        found.Add($"{how}: the reason '{row.KeptReason}' is not on the row.");
                    }

                    if (how == "click")
                    {
                        await Click(window, ItemOf(window, next)!);
                    }
                    else if (how == "list")
                    {
                        // The list's own selection (Home, End, a screen reader) moves first.
                        item.FindAncestorOfType<ListBox>()!.SelectedItem = next;
                    }
                    else
                    {
                        Keys.Press(window, Key.Down, RawInputModifiers.None);
                    }

                    await Layouts.SettleAsync(window);
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    if (home.Selected != next || !home.ShowsPullRequest || ItemOf(window, next) is not { IsSelected: true })
                    {
                        found.Add($"{how}: the next row is not the selected one: {(home.Selected as PullRequestRowViewModel)?.IdText ?? "nothing"}.");
                    }

                    if (ItemOf(window, row) is not null || window.GetVisualDescendants().OfType<ListBoxItem>().Count(i => i.IsSelected && i.DataContext is PullRequestRowViewModel) != 1)
                    {
                        found.Add($"{how}: the row that left is still there, or two rows are drawn as selected.");
                    }

                    // Back in its list for the next way.
                    gone = 0;
                    await RefreshAsync(window, home);
                }
            },
            fixtures => fixtures.Capture.MapBody = (uri, body) => gone != 0 && uri.Contains("reviewerId", StringComparison.Ordinal) ? Without(body, gone) : body);

        await Assert.That(problems).IsEmpty();
        await Assert.That(tried).IsEqualTo(ways.Length);
    }

    private static async Task RefreshAsync(Window window, MyWorkViewModel home)
    {
        await home.PullRequests!.RefreshAndWaitAsync();
        await home.WhenLoadedAsync();
        await Layouts.SettleAsync(window);
    }

    private static ListBoxItem? ItemOf(Window window, object row) =>
        window.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault(i => ReferenceEquals(i.DataContext, row));

    private static string Without(string body, int id)
    {
        var list = JsonNode.Parse(body)!.AsObject();
        var items = list["value"]!.AsArray();
        foreach (var item in items.Where(p => (int)p!["pullRequestId"]! == id).ToList())
        {
            _ = items.Remove(item);
        }

        list["count"] = items.Count;
        return list.ToJsonString();
    }

    private static async Task Click(Window window, Control target)
    {
        target.BringIntoView();
        await Layouts.SettleAsync(window);
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);

        // Off the row: its tooltip, drawn inside the window here, would open over the row below and take the next click.
        window.MouseMove(new Point(1, 1), RawInputModifiers.None);
        await Layouts.SettleAsync(window);
    }
}
