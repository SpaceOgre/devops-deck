using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The Deployments page's two-line approval rows swept from wide to narrow (every approval of the default fixture, mine and
/// others'), and the "Waiting for others" header opened and closed from the keyboard and by a click.
/// </summary>
public class OtherApprovalsViewTests
{
    private const int Narrowest = 300;

    [Test]
    public async Task The_two_line_row_keeps_its_badge_and_nothing_overlaps_from_wide_to_narrow()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadApprovals.RunAsync(fixtures.Connection, null, readOthers: true, CancellationToken.None);
        var all = list.Approvals.Concat(list.Others!).ToList();
        var now = fixtures.Time.GetUtcNow();

        var (problems, trimmed) = await HeadlessApp.RunAsync(() => Task.FromResult(SweepAll(all, now)));

        await Assert.That(all.Count).IsEqualTo(5);
        await Assert.That(problems).IsEmpty();
        await Assert.That(trimmed).IsTrue();
    }

    private static (List<string> Problems, bool Trimmed) SweepAll(IReadOnlyList<ApprovalSnapshot> approvals, DateTimeOffset now)
    {
        var problems = new List<string>();
        var trimmed = false;
        var gone = false;
        foreach (var approval in approvals)
        {
            var row = new ApprovalRowViewModel(approval.Id);
            row.Update(approval, now);
            var control = new ApprovalTwoLineRow { DataContext = row, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            var window = new Window { Width = 1600, Height = 200, Content = new Border { Child = control, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top } };
            window.Show();
            var badge = control.GetVisualDescendants().OfType<Badge>().Single(b => b.Text == row.PermissionText);
            var badgeWidth = 0.0;
            foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
            {
                window.Width = width;
                control.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var name = $"{row.TargetLine} at {width}";
                badgeWidth = Math.Max(badgeWidth, badge.Bounds.Width);

                var texts = control.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0)
                    .Select(t => (t.Text, Rect: new Rect(t.TranslatePoint(default, control)!.Value, t.Bounds.Size)))
                    .ToList();
                for (var i = 0; i < texts.Count; i++)
                {
                    for (var j = i + 1; j < texts.Count; j++)
                    {
                        if (texts[i].Rect.Intersects(texts[j].Rect))
                        {
                            problems.Add($"{name}: '{texts[i].Text}' overlaps '{texts[j].Text}'");
                        }
                    }
                }

                problems.AddRange(texts
                    .Where(t => t.Rect.Right > width + 0.5 || t.Rect.X < -0.5 || t.Rect.Bottom > control.Bounds.Height + 0.5)
                    .Select(t => $"{name}: '{t.Text}' {t.Rect} is drawn outside the row"));
                var newer = control.GetVisualDescendants().OfType<Badge>().Single(b => b.Text is "Newer run" or "Later run");
                if (newer.IsEffectivelyVisible && newer.Bounds.Width > 0)
                {
                    var theirs = new Rect(newer.TranslatePoint(default, control)!.Value, newer.Bounds.Size);
                    var mine = new Rect(badge.TranslatePoint(default, control)!.Value, badge.Bounds.Size);
                    if (Math.Abs(theirs.Center.Y - mine.Center.Y) > 0.5 || theirs.Right > mine.X + 0.5)
                    {
                        problems.Add($"{name}: the badges are not side by side on one line: {theirs} and {mine}");
                    }
                }

                gone |= approval.Newer is not null && newer.Bounds.Width <= 0;
                if (badge.Bounds.Width < badgeWidth - 0.5)
                {
                    problems.Add($"{name}: the permission badge gave way");
                }

                trimmed |= control.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text == row.WaitingForLine && t.TextLayout.TextLines.Any(l => l.HasCollapsed));
            }

            window.Close();
        }

        return (problems, trimmed && gone);
    }

    [Test]
    public async Task The_header_opens_and_closes_the_group_by_keys_and_by_click()
    {
        var (afterEnter, afterSpace, afterClick, rows) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var page = new DeploymentsViewModel(test.Services.Connection.Current!, test.Services);
            var window = new Window { Width = 1280, Height = 900, Content = new DeploymentsView { DataContext = page } };
            window.Show();
            page.OnShown();
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var header = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OthersHeader");

            header.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Dispatcher.UIThread.RunJobs();
            var entered = page.Approvals!.IsOthersOpen;
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var shown = window.GetVisualDescendants().OfType<ApprovalTwoLineRow>().Count(r => r.IsEffectivelyVisible);

            header.Focus();
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Dispatcher.UIThread.RunJobs();
            var spaced = page.Approvals!.IsOthersOpen;

            var at = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var clicked = page.Approvals!.IsOthersOpen;

            page.OnHidden();
            window.Close();
            return (entered, spaced, clicked, shown);
        });

        await Assert.That(afterEnter).IsTrue();
        await Assert.That(afterSpace).IsFalse();
        await Assert.That(afterClick).IsTrue();
        await Assert.That(rows).IsEqualTo(5);
    }
}
