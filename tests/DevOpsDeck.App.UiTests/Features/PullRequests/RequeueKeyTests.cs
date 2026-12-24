using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MergeQueue;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// Q (re-queue the check under the Overview's cursor) in a real (headless) window, keys sent as a keyboard sends them: it
/// asks only from the focused detail pane with the cursor on a check, never from the list (which says where to go), a
/// text box, the file tree, the diff or the diff's find row (its box, match case box and buttons); and Q sends nothing
/// before Confirm.
/// </summary>
public class RequeueKeyTests
{
    [Test]
    public async Task Q_asks_only_from_the_detail_pane_with_the_cursor_on_the_check()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            // !4809's files have no contents in the fixtures: its diff reads !4821's RetryBudget.cs, old and new, instead (each
            // file is given the old side's blob, and every blob read goes to one of those two).
            const string OldBlob = "0000000000000000000000000000000000000102";
            fixtures.Capture.MapBody = (uri, body) => uri.Contains("pullRequests/4809/iterations/1/changes", StringComparison.Ordinal)
                ? body.Replace("\"path\": \"", $"\"originalObjectId\": \"{OldBlob}\", \"path\": \"", StringComparison.Ordinal)
                : body;
            fixtures.Capture.MapUri = uri =>
            {
                const string From = "5a3c1e00-0000-4000-8000-000000000503/blobs/";
                var at = uri.IndexOf(From, StringComparison.Ordinal);
                if (at < 0)
                {
                    return uri;
                }

                var query = uri.Contains('?', StringComparison.Ordinal) ? uri[uri.IndexOf('?', StringComparison.Ordinal)..] : string.Empty;
                var blob = uri.Contains(OldBlob, StringComparison.Ordinal) ? OldBlob : "0000000000000000000000000000000000000002";
                return uri[..at] + "5a3c1e00-0000-4000-8000-000000000501/blobs/" + blob + query;
            };
            test.Services.Connection.LoadSaved();
            using var page = new PullRequestsViewModel(test.Services.Connection.Primary!, test.Services);
            var view = new PullRequestsView { DataContext = page };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show();
            page.OnShown();
            await page.WhenLoadedAsync();
            page.StartAction("select-pull-request:4809");
            var detail = page.Panel.Detail;
            await detail.AllLoaded;
            await detail.Checks.Failures.Loaded;
            Layouts.Settle(window);
            var map = PullRequestKeyboard.MapFor(page);

            // The cursor on orders-api CI, then the focus back on the list: Q there starts nothing and says where to go.
            page.Panes.Focus(Pane.Detail);
            Layouts.Settle(window);
            for (var i = 0; i < 100 && detail.OverviewCursor.Current?.Value is not CheckLink { Row.Name: "orders-api CI" }; i++)
            {
                PaneKeys.Apply(PaneKeys.Route(Pane.Detail, Key.J, KeyModifiers.None, map), page, out _);
            }

            if (detail.OverviewCursor.Current?.Value is not CheckLink { Row.Name: "orders-api CI" })
            {
                throw new InvalidOperationException("j never reached the check orders-api CI.");
            }

            page.Panes.Focus(Pane.List);
            Layouts.Settle(window);
            // A read may be a POST (workitemsbatch); the re-queue is the only PATCH.
            int Writes() => fixtures.Requests.Count(r => r.StartsWith("PATCH ", StringComparison.Ordinal));
            PressQ(window);
            var fromList = test.Services.Actions.IsConfirming;
            var footer = page.Panes.Notice;

            // In the page's filter box, q is a letter.
            var search = view.FindControl<TextBox>("SearchBox")!;
            search.Focus();
            Layouts.Settle(window);
            PressQ(window);
            var typed = search.Text;
            var fromBox = test.Services.Actions.IsConfirming;
            search.Text = string.Empty;
            Layouts.Settle(window);

            // The filter "q" left !4809 out of the list; it is selected again for the rest.
            page.StartAction("select-pull-request:4809");
            await detail.AllLoaded;
            await detail.Checks.Failures.Loaded;
            Layouts.Settle(window);
            var reselected = detail.Selected?.Id == 4809;

            // In the Files tab's tree and its diff: the Overview's cursor is not shown, so Q has no check.
            page.StartAction("tab:files");
            await page.WhenLoadedAsync();
            await detail.AllLoaded;
            Layouts.Settle(window);
            page.Panes.Focus(Pane.Detail);
            Layouts.Settle(window);
            view.GetVisualDescendants().OfType<FileTreeView>().First(t => t.IsEffectivelyVisible).Focus();
            Layouts.Settle(window);
            PressQ(window);
            var fromTree = test.Services.Actions.IsConfirming;
            await detail.OpenFile(detail.FileTree.FileRows[0]);
            var opened = detail.IsDiffOpen;
            Layouts.Settle(window);
            DiffView? Diff() => view.GetVisualDescendants().OfType<DiffView>().FirstOrDefault(d => d.IsEffectivelyVisible);
            await Layouts.UntilAsync(window, () => Diff() is not null, "the diff shown");
            var diff = Diff();

            diff?.Focus();
            Layouts.Settle(window);
            var inDiff = diff is not null && diff.IsKeyboardFocusWithin;
            PressQ(window);
            var fromDiff = test.Services.Actions.IsConfirming;

            // In the diff's find row (Ctrl+F): q is typed in its box, and on the match case box or a find button Q starts
            // nothing.
            window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
            Layouts.Settle(window);
            var find = view.GetVisualDescendants().OfType<FindBox>().FirstOrDefault(f => f.IsEffectivelyVisible);
            var findControls = new List<InputElement>();
            if (find is not null)
            {
                findControls.Add(find.Box!);
                findControls.AddRange(find.GetVisualDescendants().OfType<CheckBox>());
                findControls.AddRange(find.GetVisualDescendants().OfType<Button>());
            }

            var fromFind = new List<string>();
            foreach (var control in findControls)
            {
                control.Focus(NavigationMethod.Tab);
                Layouts.Settle(window);
                PressQ(window);
                if (test.Services.Actions.IsConfirming)
                {
                    fromFind.Add(control.GetType().Name + " " + control.Name);
                    test.Services.Actions.Cancel();
                    await test.Services.Actions.LastRun;
                }
            }

            var findTyped = detail.FileDiff.Find.FindText;
            findControls.FirstOrDefault()?.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var findClosed = !detail.FileDiff.Find.IsFindOpen;
            diff?.Focus();
            Layouts.Settle(window);
            var unmapped = string.Join(", ", fixtures.Handler.Unmapped);
            var nothingSent = Writes() == 0;

            // Back on the Overview in the focused detail pane, the cursor still on the check: Q asks, and sends nothing yet.
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Layouts.Settle(window);
            var diffClosed = !detail.IsDiffOpen && detail.Selected?.Id == 4809;
            page.StartAction("tab:overview");
            page.Panes.Focus(Pane.Detail);
            Layouts.Settle(window);
            for (var i = 0; i < 10 && detail.OverviewCursor.Current?.Value is not CheckLink { Row.Name: "orders-api CI" }; i++)
            {
                window.KeyPress(Key.J, RawInputModifiers.None, PhysicalKey.J, "j");
                Layouts.Settle(window);
            }

            var onCheck = detail.OverviewCursor.Current?.Value is CheckLink { Row.Name: "orders-api CI" };
            PressQ(window);
            var asked = test.Services.Actions.Pending?.Title;
            var sentBeforeConfirm = Writes();
            test.Services.Actions.Cancel();
            await test.Services.Actions.LastRun;
            var sentAfterCancel = Writes();
            window.Close();
            return (findControls: findControls.Count, fromFind, findTyped, findClosed, reselected, diffClosed, onCheck, fromList, footer, typed, fromBox, fromTree, diffShown: inDiff, opened, unmapped, fromDiff, nothingSent, asked, sentBeforeConfirm, sentAfterCancel);
        });

        await Assert.That(seen.fromList).IsFalse();
        await Assert.That(seen.footer).StartsWith("Q re-queues the check under the detail pane's cursor");
        await Assert.That(seen.typed).IsEqualTo("q");
        await Assert.That(seen.fromBox).IsFalse();
        await Assert.That(seen.reselected).IsTrue();
        await Assert.That(seen.fromTree).IsFalse();
        await Assert.That(seen.opened).IsTrue();
        await Assert.That(seen.unmapped).IsEmpty();
        await Assert.That(seen.diffShown).IsTrue();
        await Assert.That(seen.fromDiff).IsFalse();
        await Assert.That(seen.findControls).IsGreaterThanOrEqualTo(4);
        await Assert.That(seen.fromFind).IsEmpty();
        await Assert.That(seen.findTyped).IsEqualTo("q");
        await Assert.That(seen.findClosed).IsTrue();
        await Assert.That(seen.nothingSent).IsTrue();
        await Assert.That(seen.diffClosed).IsTrue();
        await Assert.That(seen.onCheck).IsTrue();
        await Assert.That(seen.asked).IsEqualTo("Re-queue orders-api CI on !4809?");
        await Assert.That(seen.sentBeforeConfirm).IsEqualTo(0);
        await Assert.That(seen.sentAfterCancel).IsEqualTo(0);
    }

    [Test]
    public async Task On_the_merge_queue_page_Q_in_the_list_says_where_to_go()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new MergeQueueViewModel(test.Services.Connection.Primary!, test.Services);
            var view = new MergeQueueView { DataContext = page };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show();
            page.OnShown();
            await page.WhenLoadedAsync();
            page.StartAction("select-pull-request:4821");
            await page.WhenLoadedAsync();
            page.Panes.Focus(Pane.List);
            Layouts.Settle(window);

            PressQ(window);
            var result = (test.Services.Actions.IsConfirming, page.Panes.Notice);
            window.Close();
            return result;
        });

        await Assert.That(seen.IsConfirming).IsFalse();
        await Assert.That(seen.Notice).StartsWith("Q re-queues the check under the detail pane's cursor");
    }

    private static void PressQ(Window window)
    {
        window.KeyPress(Key.Q, RawInputModifiers.None, PhysicalKey.Q, "q");
        window.KeyTextInput("q");
        window.KeyRelease(Key.Q, RawInputModifiers.None, PhysicalKey.Q, "q");
        Layouts.Settle(window);
    }

    private static bool IsFocused(Window window, Visual container) =>
        window.FocusManager?.GetFocusedElement() is Visual focused && (ReferenceEquals(focused, container) || focused.GetVisualAncestors().Contains(container));
}
