using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// A list row and detail panes with a person's avatar, laid out in a real (headless, Skia with Inter) visual tree from
/// wide to narrow (<see cref="LayoutWidths.Sweep"/>'s widths). In a <see cref="ListRow"/> the avatar overlaps nothing.
/// The shipped list rows' avatars (the pull request row's author, a work item row's assignee, a run's requester) are
/// swept with their rows: <c>PullRequestRowLayoutTests</c>, <c>TeamRowLayoutTests</c> (both work item row styles) and
/// <c>PipelineRunPageRowLayoutTests</c>. In a detail pane, down to its narrowest (<c>Size.SidePane.Min</c>, beside), every avatar keeps its whole
/// size and nothing is drawn over it, on one line or wrapped.
/// </summary>
public class AvatarLayoutTests
{
    private const int Narrowest = 300;

    // Size.SidePane.Min: a detail pane shown in the side pane (the detail pane's own minimum, Size.DetailPane.Min, is 480).
    private const int NarrowestPane = 400;

    [Test]
    public async Task A_list_rows_avatar_never_overlaps_its_other_parts()
    {
        var problems = await HeadlessApp.RunAsync(() =>
        {
            var row = new ListRow
            {
                Status = StatusKind.Succeeded,
                Person = new PersonKey("0a1b2c3d-0000-4000-8000-000000000011", "Noor Sample", Descriptor: "aad.SampleDescriptor"),
                Title = "Noor Sample, a reviewer with a long name that has to trim",
                Identifier = "Required",
                Metadata = "Approved",
            };
            var window = Show(row);
            var found = new List<string>();
            foreach (var width in LayoutWidths.Sweep(600, Narrowest))
            {
                Layouts.ToWidth(window, width);
                var leaves = row.GetVisualDescendants().OfType<Control>()
                    .Where(c => c is StatusDot or Avatar or TextBlock && c.FindAncestorOfType<Avatar>() is null)
                    .Select(c => (Name: c.GetType().Name + (c is TextBlock t ? $" '{t.Text}'" : string.Empty), Rect: Boxes.Visible(c, row)))
                    .Where(p => !IsEmpty(p.Rect))
                    .ToList();
                found.AddRange(Overlaps(leaves, width));
            }

            window.Close();
            return Task.FromResult(found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_pull_request_header_keeps_the_authors_avatar_whole_with_a_long_branch()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false) { AutoSelect = false };
            await panel.WhenLoadedAsync();

            // !4826 has the long branch (feature/payments/validate-iso-4217-…); its comments have avatars too.
            panel.Detail.Selected = panel.NeedsMyReview.Single(r => r.Id == 4826);
            await panel.Detail.AllLoaded;
            var view = new PullRequestDetailView { DataContext = panel.Detail };
            var found = SweepPane(view, () => panel.Detail.ShowTab(PullRequestTab.Overview), () => panel.Detail.ShowTab(PullRequestTab.Comments));

            // The header line's text stays inside the pane: the branch wraps instead of being drawn past its edge.
            var window = Show(view, NarrowestPane);
            panel.Detail.ShowTab(PullRequestTab.Overview);
            Layouts.ToWidth(window, NarrowestPane);
            var header = view.GetVisualDescendants().OfType<Avatar>().First().FindAncestorOfType<WrapPanel>()!;
            found.AddRange(header.GetVisualDescendants().OfType<TextBlock>()
                .Select(t => (Text: t, Right: t.TranslatePoint(default, header)!.Value.X + t.TextLayout.WidthIncludingTrailingWhitespace))
                .Where(t => t.Right > header.Bounds.Width + 0.5)
                .Select(t => $"{NarrowestPane}: {Describe(t.Text)} is drawn to {t.Right}, past the line's {header.Bounds.Width}"));
            window.Close();
            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_work_item_run_and_approval_panes_keep_their_avatars_whole()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var found = new List<string>();

            using (var items = new WorkItemPanel(fixtures.Connection, test.Services) { AutoSelect = false })
            {
                await items.WhenLoadedAsync();
                Dispatcher.UIThread.RunJobs();
                items.Detail.Selected = items.VisibleRows().First(r => r.ShowsAssignee);
                await items.Detail.WhenIdleAsync();
                Dispatcher.UIThread.RunJobs();

                // Both tabs: the header, a person mention and the children's assignees; then the comments' authors.
                found.AddRange(SweepPane(
                    new WorkItemDetailView { DataContext = items.Detail },
                    () => items.Detail.SelectedTab = WorkItemTab.Overview,
                    () => items.Detail.SelectedTab = WorkItemTab.Discussion));
            }

            using (var runs = new PipelineRunPanel(fixtures.Connection, test.Services) { AutoSelect = false })
            {
                await runs.WhenLoadedAsync();
                Dispatcher.UIThread.RunJobs();

                // 9125: requested for, and the approvers who rejected and never answered under its stopped stage.
                runs.Detail.Selected = runs.Rejected.First();
                await runs.Detail.TimelineLoaded;
                found.AddRange(SweepPane(new PipelineRunDetailView { DataContext = runs.Detail }));
            }

            using (var approvals = new ApprovalPanel(fixtures.Connection, test.Services) { AutoSelect = false })
            {
                await approvals.WhenLoadedAsync();
                Dispatcher.UIThread.RunJobs();
                approvals.Detail.Selected = approvals.VisibleRows()[0];
                found.AddRange(SweepPane(new ApprovalDetailView { DataContext = approvals.Detail }));
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Consecutive_approvers_avatars_are_as_far_apart_as_the_reviewers()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            const string Long = "Rejected: the release notes still name the old receipts endpoint, and the rollback plan does not say who "
                + "turns the feature flag off again if the second region fails its smoke tests after the deploy.";
            for (var count = 1; count <= 5; count++)
            {
                var rows = Enumerable.Range(1, count).Select(i => new ApproverRow(
                    i == 1 ? StatusKind.Neutral : StatusKind.Waiting,
                    i == 2 ? "Noor Sample approved 2 hours ago. " + Long : $"Sample Approver {i} has not answered.",
                    new PersonKey($"5a3c1e00-0000-4000-8000-{i:D12}", $"Sample Approver {i}"))).ToList();
                found.AddRange(SweepApprovers(new ApproverList { Items = rows }, $"{count} approvers"));
            }

            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            using (var runs = new PipelineRunPanel(fixtures.Connection, test.Services) { AutoSelect = false })
            {
                await runs.WhenLoadedAsync();
                Dispatcher.UIThread.RunJobs();

                // 9125: four approvers under its stopped stage, one with a comment.
                runs.Detail.Selected = runs.Rejected.First();
                await runs.Detail.TimelineLoaded;
                found.AddRange(SweepApprovers(new PipelineRunDetailView { DataContext = runs.Detail }, "run pane"));
            }

            using (var approvals = new ApprovalPanel(fixtures.Connection, test.Services) { AutoSelect = false })
            {
                await approvals.WhenLoadedAsync();
                Dispatcher.UIThread.RunJobs();
                approvals.Detail.Selected = approvals.VisibleRows()[0];
                found.AddRange(SweepApprovers(new ApprovalDetailView { DataContext = approvals.Detail }, "approval pane"));
            }

            return found;
        });

        await Assert.That(problems).IsEmpty();
    }

    // Lays the view out from 900 px down to the detail pane's narrowest and records consecutive approvers' avatars closer
    // than a reviewer row leaves them (Size.Row less the avatar: 12 px), and lists with fewer than one avatar.
    private static List<string> SweepApprovers(Control view, string what)
    {
        var gap = (double)Application.Current!.FindResource("Size.Row")! - (double)Application.Current!.FindResource("Size.Avatar.Comment")!;
        var window = Show(view, 900);
        var problems = new List<string>();
        foreach (var width in LayoutWidths.Sweep(900, NarrowestPane))
        {
            Layouts.ToWidth(window, width);
            if (!view.GetVisualDescendants().OfType<ApproverList>().Prepend(view as ApproverList).OfType<ApproverList>().Any(l => l.IsEffectivelyVisible))
            {
                problems.Add($"{what} {width}: no approver list shown");
            }

            foreach (var list in view.GetVisualDescendants().OfType<ApproverList>().Prepend(view as ApproverList).OfType<ApproverList>().Where(l => l.IsEffectivelyVisible))
            {
                var avatars = list.GetVisualDescendants().OfType<Avatar>().Where(a => a.IsEffectivelyVisible)
                    .Select(a => new Rect(a.TranslatePoint(default, view)!.Value, a.Bounds.Size))
                    .OrderBy(r => r.Y)
                    .ToList();
                if (avatars.Count == 0)
                {
                    problems.Add($"{what} {width}: no approver avatar shown");
                }

                for (var i = 1; i < avatars.Count; i++)
                {
                    var between = avatars[i].Top - avatars[i - 1].Bottom;
                    if (between < gap - 0.5)
                    {
                        problems.Add($"{what} {width}: approver avatars {i} and {i + 1} are {between} px apart, not {gap}");
                    }
                }
            }
        }

        window.Close();
        ((Border)window.Content!).Child = null;
        return problems;
    }

    // Lays a detail pane out from 900 px down to its narrowest, once per view state (a tab), and records every avatar
    // that is not whole or that something else is drawn over.
    private static List<string> SweepPane(Control view, params Action[] states)
    {
        var window = Show(view, 900);
        var problems = new List<string>();
        foreach (var state in states.Length == 0 ? [() => { }] : states)
        {
            state();
            foreach (var width in LayoutWidths.Sweep(900, NarrowestPane))
            {
                Layouts.ToWidth(window, width);
                var avatars = view.GetVisualDescendants().OfType<Avatar>().Where(a => a.IsEffectivelyVisible).ToList();
                if (avatars.Count == 0)
                {
                    problems.Add($"{view.GetType().Name} {width}: no avatar shown");
                    continue;
                }

                var others = view.GetVisualDescendants().OfType<Control>()
                    .Where(c => c is TextBlock or StatusDot or GlyphIcon or Badge && c.FindAncestorOfType<Avatar>() is null)
                    .Select(c => (Control: c, Name: Describe(c), Rect: Boxes.Visible(c, view)))
                    .Where(p => !IsEmpty(p.Rect))
                    .ToList();
                foreach (var avatar in avatars)
                {
                    var shown = Boxes.Visible(avatar, view);
                    if (IsEmpty(shown) && (IsScrolledAway(avatar, view) || IsGoneWithItsPart(avatar, view)))
                    {
                        // Scrolled out of view, or gone with the row part it sits in (a long title takes a child row's
                        // assignee, as in the lists): not shown, so not cut either.
                        continue;
                    }

                    if (shown.Width < avatar.Width - 0.5 || shown.Height < avatar.Height - 0.5)
                    {
                        problems.Add($"{view.GetType().Name} {width}: the avatar of {avatar.Person?.Name} shows {shown.Size}, not {avatar.Width}");
                    }

                    // A text block that hosts the avatar (a person mention chip inline in Markdown) is not drawn over it.
                    var hosts = avatar.GetVisualAncestors().ToHashSet();
                    problems.AddRange(others
                        .Where(o => o.Rect.Intersects(shown) && !hosts.Contains(o.Control))
                        .Select(o => $"{view.GetType().Name} {width}: {o.Name} {o.Rect} is drawn over the avatar of {avatar.Person?.Name} {shown}"));
                }
            }
        }

        window.Close();

        // Free the view for another window.
        ((Border)window.Content!).Child = null;
        return problems;
    }

    private static string Describe(Control control) =>
        control.GetType().Name + (control is TextBlock text ? $" '{text.Text}'" : string.Empty);

    private static Window Show(Control row, double width = 1600)
    {
        var window = new Window { Width = width, Height = 2400, Content = new Border { Child = row, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top } };
        window.Show();
        return window;
    }

    private static IEnumerable<string> Overlaps(List<(string Name, Rect Rect)> parts, int width)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = i + 1; j < parts.Count; j++)
            {
                if (parts[i].Rect.Intersects(parts[j].Rect))
                {
                    yield return $"{width}: {parts[i].Name} {parts[i].Rect} overlaps {parts[j].Name} {parts[j].Rect}";
                }
            }
        }
    }

    private static bool IsEmpty(Rect rect) => rect.Width <= 0 || rect.Height <= 0;

    // Whether a part the control sits in was given no room (a row panel dropped it).
    private static bool IsGoneWithItsPart(Control control, Visual root) =>
        control.GetVisualAncestors().TakeWhile(a => a != root).Any(a => a.Bounds.Width <= 0 || a.Bounds.Height <= 0);

    // Whether the control lies wholly outside the view of a scroll viewer it is in.
    private static bool IsScrolledAway(Control control, Visual root)
    {
        if (control.FindAncestorOfType<ScrollViewer>() is not { } scroller)
        {
            return false;
        }

        var rect = new Rect(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);
        var view = new Rect(scroller.TranslatePoint(default, root)!.Value, scroller.Bounds.Size);
        return !rect.Intersects(view);
    }
}
