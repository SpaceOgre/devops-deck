using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Actions;

/// <summary>
/// A confirmation longer than the window (Move to sprint with many items, Deploy with its choices and parameters) is never
/// taller than the window less <c>Inset.Dialog</c>: its title, the first line of what it does and its buttons stay inside
/// the window, and only its middle scrolls, starting at the top. Checked at the default window height and at the window's
/// minimum, with the real Backlog move and Deploy dialogs and a list of twelve requests, each with the technical details
/// off and on; a short dialog does not scroll.
/// </summary>
public class TallDialogTests
{
    private const double DefaultHeight = 900;
    private static readonly bool[] _offThenOn = [false, true];
    private static readonly double[] _heights = [DefaultHeight, 0];

    // The Backlog view's 4160, with four children (one closed), to Sprint 24: the dialog lists the items that move.
    private static readonly string[] _move = ["view:backlog", "select-work-item:4160", "move-to-sprint:Sprint 24"];

    // Deploy to production in Hotfix mode, its dry run answered: the wide dialog with its choices and the typed name.
    private static readonly string[] _deploy = ["select-target:orders-api/Prod", "deploy", "mode:Hotfix", "check"];

    [Test]
    public async Task A_move_with_its_children_keeps_its_title_first_line_and_buttons_in_the_window() =>
        await Assert.That(await CheckEachAsync("sprints", _move, "the move", scrollsAtMinimum: true)).IsEmpty();

    [Test]
    public async Task Deploy_keeps_its_title_first_line_and_buttons_in_the_window() =>
        await Assert.That(await CheckEachAsync("deployments", _deploy, "Deploy", scrollsAtMinimum: null)).IsEmpty();

    // The dialog the actions open, in one window: opened without the technical details, then with them turned on while it
    // is open, then opened with them already on (where it starts is about opening), each at both heights. Every opening is
    // at the default height, as the window is.
    private static async Task<List<string>> CheckEachAsync(string page, string[] actions, string what, bool? scrollsAtMinimum)
    {
        var tried = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, _, found) =>
            {
                var pipeline = shell.Services.Actions;
                foreach (var openedWithDetails in _offThenOn)
                {
                    pipeline.ShowTechnicalDetails = openedWithDetails;
                    window.Height = DefaultHeight;
                    foreach (var action in actions)
                    {
                        shell.StartAction(action);
                        await shell.WhenIdleAsync();
                        await Layouts.SettleAsync(window);
                    }

                    await Layouts.UntilAsync(window, () => pipeline.IsConfirming, $"{what}'s dialog");
                    foreach (var technical in _offThenOn.Where(on => on || !openedWithDetails))
                    {
                        pipeline.ShowTechnicalDetails = technical;
                        foreach (var height in _heights)
                        {
                            tried++;
                            var at = $"{what} (technical details {(technical ? "on" : "off")}, opened with them {(openedWithDetails ? "on" : "off")})";
                            Check(window, Height(height), at, found, scrolls: height > 0 ? null : scrollsAtMinimum);
                        }
                    }

                    pipeline.Cancel();
                    await Layouts.SettleAsync(window);
                    if (pipeline.IsConfirming)
                    {
                        found.Add($"{what}: the dialog did not close");
                    }
                }
            },
            startPage: page);
        await Assert.That(tried).IsEqualTo(6);
        return problems;
    }

    [Test]
    [Arguments(DefaultHeight, 12, false)]
    [Arguments(0d, 12, false)]
    [Arguments(DefaultHeight, 1, false)]
    [Arguments(DefaultHeight, 12, true)]
    [Arguments(0d, 12, true)]
    [Arguments(DefaultHeight, 1, true)]
    public async Task A_list_of_requests_keeps_the_title_first_line_and_buttons_in_the_window(double height, int requests, bool technical)
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            var pipeline = new ActionPipeline { ShowTechnicalDetails = technical };
            var writes = Enumerable.Range(1, requests)
                .Select(i => new WriteRequest("PATCH", new Uri($"https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/{4160 + i}?api-version=7.1"), """[{"op":"test","path":"/rev","value":1},{"op":"add","path":"/fields/System.IterationPath","value":"Sample Project\\Sprint 24"}]"""))
                .ToList();
            var consequence = "These move to Sprint 24, in this order:\n" + string.Join("\n", Enumerable.Range(1, requests).Select(i => $"- Task {4160 + i}: Invented task number {i} (New)"));
            var running = pipeline.RunAsync(ActionRequest.ForWrites("Move User Story 4160 and its children?", consequence, writes, "User Story 4160", "Move", _ => Task.CompletedTask));
            var window = new Window { Width = 1000, Height = Height(height), Content = new ActionOverlay { DataContext = pipeline } };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Check(window, window.Height, $"{requests} requests", found, scrolls: requests == 1 ? false : height > 0 || !technical ? null : true);
            pipeline.Cancel();
            await running;
            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    // 0 stands for the window's minimum height (Size.Window.MinHeight).
    private static double Height(double height) => height > 0 ? height : LayoutWidths.Token("Size.Window.MinHeight");

    // The window at that height; then the dialog, its title, its first line and its buttons inside it, the middle at its
    // top, scrolling when (scrolls) it should.
    private static void Check(Window window, double height, string what, List<string> found, bool? scrolls)
    {
        window.Height = height;
        for (var i = 0; i < 3; i++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().FirstOrDefault(d => d.IsEffectivelyVisible);
        if (dialog is null)
        {
            found.Add($"{what}: no dialog shown");
            return;
        }

        var margin = Application.Current!.FindResource("Inset.Dialog") is Thickness inset ? inset : default;
        var parts = dialog.GetVisualDescendants().OfType<Control>().ToList();
        var title = parts.Single(c => c.Name == ConfirmDialog.TitlePart);
        var body = parts.OfType<ScrollViewer>().Single(c => c.Name == ConfirmDialog.BodyPart);
        var first = parts.Single(c => c.Name == ConfirmDialog.DescriptionPart);
        var button = parts.OfType<Button>().Single(b => b.IsEffectivelyVisible && (b.Name == ConfirmDialog.PrimaryPart || b.Name == ConfirmDialog.DangerPart));
        var cancel = parts.OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content is "Cancel");

        void Inside(Control control, string name, double bottom)
        {
            var top = control.TranslatePoint(default, window)?.Y ?? double.NaN;
            if (!(top >= -0.5 && top + control.Bounds.Height <= bottom + 0.5))
            {
                found.Add($"{what} at {height}: {name} spans {top:0}–{top + control.Bounds.Height:0}, outside 0–{bottom:0}");
            }
        }

        Inside(dialog, "the dialog", height - margin.Bottom);
        Inside(title, "the title", height);
        Inside(parts.Single(c => c.Name == "PART_Subject"), "what it is about", height);
        Inside(button, "the confirm button", height);
        Inside(cancel, "Cancel", height);
        if (body.Offset.Y > 0.5)
        {
            found.Add($"{what} at {height}: the middle starts scrolled by {body.Offset.Y:0}");
        }

        // The first line of what it does shows under the title.
        var firstTop = first.TranslatePoint(default, window)?.Y ?? double.NaN;
        var bodyTop = body.TranslatePoint(default, window)?.Y ?? double.NaN;
        if (!first.IsEffectivelyVisible || !(firstTop >= bodyTop - 0.5 && firstTop + 16 <= bodyTop + body.Viewport.Height + 0.5))
        {
            found.Add($"{what} at {height}: the first line of what it does is not shown ({firstTop:0}, middle {bodyTop:0}+{body.Viewport.Height:0})");
        }

        var scrolling = body.Extent.Height > body.Viewport.Height + 0.5;
        if (scrolls is { } expected && scrolling != expected)
        {
            found.Add($"{what} at {height}: the middle {(scrolling ? "scrolls" : "does not scroll")} ({body.Extent.Height:0} in {body.Viewport.Height:0})");
        }
    }
}
