using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Deployments;

/// <summary>
/// The Deployments page's target row, swept from 1600 px down to 300 (the list pane's minimum less its insets) with every
/// target of the default fixture (the crowded web Prod: incoming with one more, rejected and superseded; orders-api Test:
/// incoming and timed out; a plain one): nothing overlaps or leaves the row, the dot, environment and age always show
/// whole, the badges go compact before the label trims, and the label gives way last.
/// </summary>
public class DeploymentTargetRowLayoutTests
{
    private const int Narrowest = 300;

    [Test]
    public async Task The_row_gives_way_in_order_and_keeps_dot_environment_and_age()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadDeployments.RunAsync(fixtures.Connection, null, CancellationToken.None);
        var targets = DeploymentRules.StateOfAll(list, fixtures.Connection.Profile);
        var now = fixtures.Time.GetUtcNow();

        var (problems, labelTrimmed, badgeCompact) = await HeadlessApp.RunAsync(() => Task.FromResult(SweepAll(targets, now)));

        await Assert.That(problems).IsEmpty();
        await Assert.That(labelTrimmed).IsTrue();
        await Assert.That(badgeCompact).IsTrue();
    }

    private static (List<string> Problems, bool LabelTrimmed, bool BadgeCompact) SweepAll(IReadOnlyList<TargetDeployments> targets, DateTimeOffset now)
    {
        var problems = new List<string>();
        bool labelTrimmed = false, badgeCompact = false;
        foreach (var target in targets)
        {
            var row = new DeploymentTargetRowViewModel(target.Key);
            row.Update(target, now);
            var control = new DeploymentTargetRow { DataContext = row };
            var window = new Window { Width = 1600, Height = 200, Content = new Border { Child = control, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left } };
            window.Show();
            var line = control.GetVisualDescendants().OfType<PriorityRowPanel>().Single();
            var natural = new Dictionary<Control, double>();
            foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
            {
                window.Width = width;
                control.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var name = $"{row.Key} at {width}";
                var parts = line.Children.Where(c => c.IsVisible).ToList();
                foreach (var part in parts)
                {
                    natural[part] = Math.Max(natural.GetValueOrDefault(part), line.WidthOf(part));
                }

                var shown = parts.Select(p => (Name: Describe(p), Rect: Boxes.Visible(p, control))).Where(p => p.Rect.Width > 0 && p.Rect.Height > 0).ToList();
                for (var i = 0; i < shown.Count; i++)
                {
                    for (var j = i + 1; j < shown.Count; j++)
                    {
                        if (shown[i].Rect.Intersects(shown[j].Rect))
                        {
                            problems.Add($"{name}: {shown[i].Name} {shown[i].Rect} overlaps {shown[j].Name} {shown[j].Rect}");
                        }
                    }
                }

                problems.AddRange(shown.Where(p => p.Rect.Right > control.Bounds.Width + 0.5 || p.Rect.X < -0.5 || p.Rect.Bottom > control.Bounds.Height + 0.5)
                    .Select(p => $"{name}: {p.Name} {p.Rect} is drawn outside the row"));

                // The dot, the environment and the age never give way.
                problems.AddRange(parts
                    .Where(p => PriorityRowPanel.GetGiveWay(p) == 0 && (line.WidthOf(p) < natural[p] - 0.5 || Boxes.Visible(p, control).Width < natural[p] - 0.5))
                    .Select(p => $"{name}: {Describe(p)} gave way ({line.WidthOf(p)} of {natural[p]})"));

                var label = parts.Single(p => PriorityRowPanel.GetGiveWay(p) == 9);
                if (line.WidthOf(label) < natural[label] - 0.5)
                {
                    labelTrimmed = true;
                    problems.AddRange(parts
                        .Where(p => p != label && PriorityRowPanel.GetGiveWay(p) > 0 && !HasGivenWay(line, p))
                        .Select(p => $"{name}: the label is trimmed while {Describe(p)} still has {line.WidthOf(p)} of {natural[p]}"));
                }

                badgeCompact |= parts.OfType<FitSwitch>().Any(f => f.ShowsCompact);
            }

            window.Close();
        }

        return (problems, labelTrimmed, badgeCompact);
    }

    // A part that gave way: dropped, or in its compact form.
    private static bool HasGivenWay(PriorityRowPanel line, Control part) =>
        line.WidthOf(part) <= 0 || part is FitSwitch { ShowsCompact: true };

    private static string Describe(Control control) => control is TextBlock text ? $"'{text.Text}'" : control.GetType().Name;
}
