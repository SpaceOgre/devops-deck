using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>
/// The top of a version's pane from a side pane's narrowest to a wide one, with usual and large text: More alone in its
/// row, the box above it, a fact per environment, nothing past the edge.
/// </summary>
public class ReleasePaneTopViewTests
{
    private static readonly bool[] _textSizes = [false, true];

    private static readonly int[] _widths = [400, 480, 560, 640, 760, 900, 1100];

    [Test]
    public async Task The_pane_keeps_More_the_box_and_the_facts_at_every_width()
    {
        var (wrong, looked) = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures(withApprovals: false);
            using var test = fixtures.Services();

            // Another run of v2.7.1 failed on Prod after the one that succeeded: a second line in that fact.
            fixtures.Capture.MapBody = (uri, body) => uri.Contains("/9115/timeline", StringComparison.Ordinal) ? FailedOnProd(body) : body;
            test.Services.Connection.LoadSaved();
            using var page = new ReleasesViewModel(test.Services.Connection.Current!, test.Services);
            page.OnShown();
            await page.WhenLoadedAsync();
            var view = new ReleaseDetailView { DataContext = page.Board.Detail };
            var window = new Window { Width = 900, Height = 900, Content = view };
            window.Show();
            var found = new List<string>();
            var count = 0;
            (string Version, bool HasBox, bool HasRun, int Facts)[] stops =
                [("v2.7.1", true, true, 3), ("v2.8.0", true, false, 3), ("v2.6.3", true, false, 3), ("v2.7.0", false, false, 3), ("v2.8.1", true, false, 0)];
            foreach (var (version, hasBox, hasRun, facts) in stops)
            {
                if (!page.StartAction("select-version:" + version))
                {
                    found.Add($"{version} is not there");
                }

                await page.WhenLoadedAsync();
                foreach (var large in _textSizes)
                {
                    view.Classes.Set("large-text", large);
                    foreach (var width in _widths)
                    {
                        Layouts.ToWidth(window, width);
                        var where = string.Create(CultureInfo.InvariantCulture, $"{version} {width}{(large ? " large" : string.Empty)}");
                        var row = view.GetVisualDescendants().OfType<ActionRow>().Single();
                        var box = view.GetVisualDescendants().OfType<AttentionBox>().Single();
                        count++;
                        found.AddRange(ActionRows.WrongIn(row).Select(w => $"{where}: {w}"));
                        found.AddRange(ActionRows.PastTheEdge(view, width).Select(w => $"{where}: {w}"));
                        if (box.IsEffectivelyVisible != hasBox)
                        {
                            found.Add($"{where}: the box is {(hasBox ? "missing" : "there")}");
                        }
                        else if (hasBox && Boxes.Of(box, view).Bottom > Boxes.Of(row, view).Y)
                        {
                            found.Add($"{where}: the box is not above the buttons");
                        }

                        if (box.GetVisualDescendants().OfType<LinkButton>().Any(b => b.IsEffectivelyVisible) != hasRun)
                        {
                            found.Add($"{where}: the box's run is {(hasRun ? "missing" : "there")}");
                        }

                        var later = view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsEffectivelyVisible && t.Text == "Later attempt: failed, Sat 12 Dec 10:00 UTC");
                        if (later != (version == "v2.7.1" ? 1 : 0))
                        {
                            found.Add($"{where}: {later} later attempts");
                        }

                        var shown = view.GetVisualDescendants().OfType<Fact>().Count(f => f.IsEffectivelyVisible && f.Bounds is { Width: > 0, Height: > 0 });
                        if (shown != facts)
                        {
                            found.Add($"{where}: {shown} facts for {facts}");
                        }
                    }
                }
            }

            window.Close();
            return (found, count);
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(looked).IsEqualTo(70);
    }

    private static string FailedOnProd(string timeline)
    {
        var root = JsonNode.Parse(timeline)!;
        var stage = root["records"]!.AsArray().Single(r => (string?)r!["identifier"] == "deploy_prod")!;
        (stage["state"], stage["result"], stage["startTime"], stage["finishTime"]) = ("completed", "failed", "2026-12-12T09:50:00Z", "2026-12-12T10:00:00Z");
        return root.ToJsonString();
    }
}
