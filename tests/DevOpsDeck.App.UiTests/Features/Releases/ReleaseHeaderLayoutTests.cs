using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>
/// The column headings over the version rows of the Releases page, laid out from 1600 px down to 360
/// (<see cref="LayoutWidths.Sweep"/>'s widths) with environment names longer than a column: each heading stays in its
/// column, never touches its neighbour, and names the environment whole in its tooltip.
/// </summary>
public class ReleaseHeaderLayoutTests
{
    private const int Narrowest = 360;

    [Test]
    public async Task A_long_environment_name_stays_in_its_column()
    {
        var (problems, names, columns) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false, profile: WithLongNames);
            using var test = fixtures.Services();
            // The fixtures' own connection: the saved one has the profile as the manifest writes it.
            using var page = new ReleasesViewModel(fixtures.Connection, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            Dispatcher.UIThread.RunJobs();
            var view = new ReleasesView { DataContext = page };
            var found = Sweep(view);
            page.OnHidden();
            return found;
        });

        await Assert.That(problems).IsEmpty();
        await Assert.That(names).Contains("Acceptance for partners");
        await Assert.That(columns).IsGreaterThanOrEqualTo(3);
    }

    private static ConnectionProfile WithLongNames(ConnectionProfile profile)
    {
        static string Long(string name) => name switch
        {
            "Test" => "Integration testing",
            "Prod" => "Acceptance for partners",
            "Demo" => "Shared sandbox",
            _ => name,
        };

        var deployments = profile.Deployments!;
        return profile with
        {
            Environments = [.. profile.Environments!.Select(e => e with { Name = Long(e.Name!) })],
            Deployments = deployments with { Targets = [.. deployments.Targets!.Select(t => t with { Environment = Long(t.Environment) })] },
        };
    }

    private static (List<string> Problems, List<string> Names, int Columns) Sweep(ReleasesView view)
    {
        var window = new Window { Width = 1600, Height = 900, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var problems = new List<string>();
        var names = new HashSet<string>();
        var columns = 0;
        foreach (var width in LayoutWidths.Sweep(1600, Narrowest))
        {
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var headings = view.GetVisualDescendants().OfType<Badge>()
                .Where(b => b.DataContext is EnvironmentHeader && b.IsEffectivelyVisible)
                .Select(b => (Badge: b, Column: b.GetVisualAncestors().OfType<Panel>().First(p => p is not DockPanel and not StackPanel)))
                .Select(h => (h.Badge, h.Column, Rect: Boxes.Visible(h.Badge, view), Slot: Boxes.Visible(h.Column, view)))
                .ToList();
            columns = Math.Max(columns, headings.GroupBy(h => h.Badge.GetVisualAncestors().OfType<ItemsControl>().First()).Select(g => g.Count()).DefaultIfEmpty().Max());
            foreach (var heading in headings)
            {
                var name = heading.Badge.Text!;
                names.Add(name);
                if (heading.Rect.X < heading.Slot.X - 0.5 || heading.Rect.Right > heading.Slot.Right + 0.5)
                {
                    problems.Add($"{width}: {name} leaves its column ({heading.Rect} of {heading.Slot})");
                }

                if (ToolTip.GetTip(heading.Column) as string != name)
                {
                    problems.Add($"{width}: {name} is not named whole in a tooltip");
                }

                foreach (var other in headings.Where(o => !ReferenceEquals(o.Badge, heading.Badge) && o.Rect.Inflate(1).Intersects(heading.Rect)))
                {
                    problems.Add($"{width}: {name} touches {other.Badge.Text} ({heading.Rect}, {other.Rect})");
                }
            }
        }

        window.Close();
        return (problems, [.. names], columns);
    }
}
