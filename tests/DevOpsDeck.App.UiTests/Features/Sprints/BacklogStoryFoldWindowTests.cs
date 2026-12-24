using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Sprints;

/// <summary>
/// Story chevrons in the real Sprints page, including keyboard navigation and rendering large groups in Backlog.
/// </summary>
public class BacklogStoryFoldWindowTests
{
    private static readonly string[] _setup = ["view:backlog", "select-work-item:4166", "focus:list"];

    [Test]
    public async Task Sprints_start_expanded_and_a_chevron_can_hide_then_reopen_the_children()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var board = ((SprintsViewModel)shell.CurrentPage!).Board;
            var story = board.VisibleRows().Single(r => r.Id == 4140);
            ListKeyboard.FocusRow(window, story);
            await Layouts.SettleAsync(window);
            var chevron = Chevron(window, story.Id);
            if (!story.IsOpen || chevron is null)
            {
                found.Add("The Sprints story did not start open with a chevron.");
                return;
            }

            await Click(window, chevron);
            if (story.IsOpen || board.VisibleRows().Any(r => r.Snapshot?.ParentId == story.Id) || board.Detail.Selected != story)
            {
                found.Add("The Sprints chevron did not hide the children and select the story.");
            }

            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            window.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            await Layouts.SettleAsync(window);
            if (!story.IsOpen || board.VisibleRows().Count(r => r.Snapshot?.ParentId == story.Id) != 3)
            {
                found.Add("Right did not reopen the Sprints story.");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_sprints_header_buttons_fold_the_list_and_keep_its_selection()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            await shell.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var board = ((SprintsViewModel)shell.CurrentPage!).Board;
            var story = board.VisibleRows().Single(row => row.Id == 4140);
            board.Detail.Selection.SelectRow(board.VisibleRows().First(row => row.Snapshot?.ParentId == story.Id));
            var list = window.GetVisualDescendants().OfType<VirtualizedListBox>().Single(box => box.Name == "SprintsList");

            await Click(window, Button("Collapse all"));
            if (story.IsOpen || board.Detail.Selected != story || list.SelectedItem != story)
            {
                found.Add("Collapse all did not select the visible parent.");
            }

            await Click(window, Button("Expand all"));
            if (!story.IsOpen || list.SelectedItem != story)
            {
                found.Add("Expand all did not keep the selected story.");
            }

            Button Button(string label) => window.GetVisualDescendants().OfType<Button>()
                .Single(button => button.IsEffectivelyVisible && Equals(button.Content, label));
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_large_group_creates_only_viewport_rows_and_can_focus_an_offscreen_work_item()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, test, found) =>
        {
            var connection = test.Services.Connection.Primary!;
            var states = new WorkItemStatesCache(connection, test.Snapshots, test.Time);
            var snapshot = await LoadBacklog.RunAsync(connection, states, test.Time, CancellationToken.None);
            var sprint = snapshot.Sprints.Single(s => s.Name == "Sprint 25");
            var example = snapshot.Stories.First(s => s.Id == 4160);
            const int first = 8000, count = 200;
            var groupStories = Enumerable.Range(first, count).Select(id => example with
            {
                Id = id,
                IterationPath = sprint.Path,
                Title = $"Story {id}",
            });
            var child = snapshot.Children[0];
            var groupChildren = Enumerable.Range(first, count).Select(id => child with { Id = id + count, ParentId = id, IterationPath = sprint.Path });
            var extraChildren = Enumerable.Range(first + count * 2, 19).Select(id => child with { Id = id, ParentId = first, IterationPath = sprint.Path });
            await test.Snapshots.SetAsync(connection.CacheKey, LoadBacklog.SourceKey(connection),
                snapshot with { Stories = [.. snapshot.Stories, .. groupStories], Children = [.. snapshot.Children, .. groupChildren, .. extraChildren] },
                test.Time.GetUtcNow(), BacklogJsonContext.Default.BacklogList);

            shell.NavigateTo("sprints");
            shell.StartAction("view:backlog");
            var page = (SprintsViewModel)shell.CurrentPage!;
            var backlog = page.Backlog;
            await page.WhenLoadedAsync();

            await Layouts.SettleAsync(window);
            var list = window.GetVisualDescendants().OfType<VirtualizedListBox>().Single(l => l.Name == "BacklogList");
            var group = backlog.Groups.Single(g => g.Title.StartsWith("Sprint 25", StringComparison.Ordinal));
            await ShowGroup();
            var header = Header();
            var selected = backlog.Detail.Selected;
            await Click(window, header);

            var last = group.Rows.Single(r => r.Id == first + count - 1);
            var realised = list.GetVisualDescendants().OfType<WorkItemRow>().Count();
            if (group.Rows.Count < count || realised is < 1 or > 40 || list.ContainerFromItem(last) is not null)
            {
                found.Add($"Opening the group showed {group.Rows.Count} models and created {realised} row controls.");
            }

            if (backlog.Detail.Selected != selected || list.SelectedItem != selected)
            {
                found.Add("Opening a group selected its header or changed the selected work item.");
            }

            var story = group.Rows.Single(r => r.Id == first);
            list.ScrollIntoView(story);
            await Layouts.SettleAsync(window);
            var changes = new List<(NotifyCollectionChangedAction Action, int Count)>();
            void RecordChange(object? sender, NotifyCollectionChangedEventArgs e) =>
                changes.Add((e.Action, e.NewItems?.Count ?? e.OldItems?.Count ?? 0));
            list.Items.CollectionChanged += RecordChange;
            try
            {
                await Click(window, Chevron(window, first)!);
                await Click(window, Chevron(window, first)!);
            }
            finally
            {
                list.Items.CollectionChanged -= RecordChange;
            }

            if (!changes.SequenceEqual([(NotifyCollectionChangedAction.Add, 20), (NotifyCollectionChangedAction.Remove, 20)])
                || list.SelectedItem != story)
            {
                found.Add($"Folding a story with 20 children changed the list [{string.Join(", ", changes)}] or lost the selected story.");
            }

            shell.StartAction("expand-all");
            await Layouts.SettleAsync(window);
            if (group.Rows.Count < count * 2 || list.GetVisualDescendants().OfType<WorkItemRow>().Count() > 40)
            {
                found.Add("Expand all did not show all children in the model while keeping the row controls virtualized.");
            }

            backlog.Detail.Selection.SelectRow(last);
            ListKeyboard.FocusRow(window, last);
            if (list.ContainerFromItem(last) is not ListBoxItem { IsFocused: true })
            {
                found.Add("Focusing an offscreen work item did not realize and focus its row before returning.");
            }

            await Layouts.SettleAsync(window);
            if (list.ContainerFromItem(last) is not ListBoxItem { IsFocused: true, IsSelected: true })
            {
                found.Add("Focusing an offscreen work item did not scroll it into view and focus the selected row.");
            }

            await ShowGroup();
            await Click(window, Header());
            if (group.IsExpanded || backlog.VisibleRows().Contains(last) || backlog.Detail.Selected == last)
            {
                found.Add("Closing the large group left its hidden work item selected or visible.");
            }

            await ShowGroup();
            await Click(window, Header());
            if (group.Rows.Count < count * 2 || list.GetVisualDescendants().OfType<WorkItemRow>().Count() > 40)
            {
                found.Add("Reopening the group did not preserve the expanded stories and virtualized rows.");
            }

            async Task ShowGroup()
            {
                list.ScrollIntoView(group);
                await Layouts.SettleAsync(window);
            }

            // The header's own button, not its "Plan" one.
            Button Header() => list.ContainerFromItem(group)!.GetVisualDescendants().OfType<Button>().Single(b => !Equals(b.Content, "Plan"));
        },
        // The second read fails, leaving the seeded snapshot in the list.
        before: fixtures => fixtures.Capture.Status = (_, uri) => uri.Contains("$top=401", StringComparison.Ordinal)
            && fixtures.Capture.Sent.Count(request => request.Uri.Contains("$top=401", StringComparison.Ordinal)) > 1
                ? System.Net.HttpStatusCode.Forbidden
                : null);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_chevron_and_right_and_left_open_and_close_a_story()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            shell.NavigateTo("sprints");
            foreach (var action in _setup)
            {
                shell.StartAction(action);
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
            }

            var page = (SprintsViewModel)shell.CurrentPage!;
            var backlog = page.Backlog;
            IEnumerable<int> Ids() => backlog.Groups[0].Rows.Select(r => r.Id);

            // A click on 4160's chevron opens it (and, as every click on a row, selects it).
            var chevron = Chevron(window, 4160);
            if (chevron is null)
            {
                found.Add("4160 shows no chevron");
                return;
            }

            await Click(window, chevron);
            if (!Ids().Take(5).SequenceEqual([4160, 4161, 4162, 4163, 4164]) || backlog.Detail.Selected?.Id != 4160)
            {
                found.Add($"after a click on the chevron: [{string.Join(", ", Ids())}], selected {backlog.Detail.Selected?.Id}");
            }

            await Click(window, Chevron(window, 4160)!);
            if (Ids().Contains(4161))
            {
                found.Add($"a second click did not close 4160: [{string.Join(", ", Ids())}]");
            }

            // Right on the selected 4166 opens it, Right again steps to its task, Left back to it, Left closes it.
            shell.StartAction("select-work-item:4166");
            shell.StartAction("focus:list");
            await Layouts.SettleAsync(window);
            async Task Press(Key key, PhysicalKey physical)
            {
                window.KeyPress(key, RawInputModifiers.None, physical, null);
                window.KeyRelease(key, RawInputModifiers.None, physical, null);
                await Layouts.SettleAsync(window);
            }

            await Press(Key.Right, PhysicalKey.ArrowRight);
            var opened = Ids().Contains(4167);
            await Press(Key.Right, PhysicalKey.ArrowRight);
            var stepped = backlog.Detail.Selected?.Id;
            await Press(Key.Left, PhysicalKey.ArrowLeft);
            var back = backlog.Detail.Selected?.Id;
            await Press(Key.Left, PhysicalKey.ArrowLeft);
            var closed = !Ids().Contains(4167);
            if (!opened || stepped != 4167 || back != 4166 || !closed)
            {
                found.Add($"Right / Left: opened {opened}, stepped to {stepped}, back to {back}, closed {closed}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static Button? Chevron(Window window, int id) => window.GetVisualDescendants()
        .OfType<WorkItemRow>()
        .FirstOrDefault(r => r.DataContext is WorkItemRowViewModel { Id: var rowId } && rowId == id && r.IsEffectivelyVisible)?
        .GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible);

    private static async Task Click(Window window, Control target)
    {
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(centre, MouseButton.Left, RawInputModifiers.None);
        await Layouts.SettleAsync(window);
    }
}
