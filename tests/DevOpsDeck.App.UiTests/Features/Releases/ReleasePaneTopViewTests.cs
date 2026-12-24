using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>
/// The top of a version's pane from a side pane's narrowest to a wide one, with usual and large text: More alone in its
/// row, the box above it, a fact per environment, nothing past the edge; and what a click on a fact's line opens.
/// </summary>
public class ReleasePaneTopViewTests
{
    private static readonly bool[] _textSizes = [false, true];

    private static readonly int[] _widths = [400, 480, 560, 640, 760, 900, 1100];

    [Test]
    public async Task The_pane_keeps_More_the_box_and_the_facts_at_every_width()
    {
        var (wrong, looked, opened, inBrowser) = await HeadlessApp.RunAsync(async () =>
        {
            // Demo has two targets: the second one's stage failed on the same run.
            using var fixtures = new DefaultFixtures(withApprovals: false, profile: p => p with
            {
                Deployments = p.Deployments! with
                {
                    Targets = [.. p.Targets.Where(t => t.App == "orders-api").Select(t => t with { App = "api" }), new DeployTarget("site", "Demo", [51, 53], "deploy_site", RunTag: "Demo", Runs: 10)],
                },
            });
            using var test = fixtures.Services();
            var opener = new RecordingNavigator();
            var clicked = new List<string>();
            var browser = 0;

            // Another run of v2.7.1 failed on Prod after the one that succeeded: a second line in that fact.
            fixtures.Capture.MapBody = (uri, body) => uri.Contains("/9115/timeline", StringComparison.Ordinal) ? Failed(body, "deploy_prod", "2026-12-12T10:00:00Z")
                : uri.Contains("/9119/timeline", StringComparison.Ordinal) ? Failed(body, "deploy_site", "2026-12-11T16:10:00Z")
                : body;
            using var page = new ReleasesViewModel(fixtures.Connection, test.Services, new PaneFocus { Opener = opener });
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

                        var lines = view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsEffectivelyVisible
                            && t.Text is "Later attempt: failed, Sat 12 Dec 10:00 UTC" or "api: failed, Fri 11 Dec 16:20 UTC" or "site: failed, Fri 11 Dec 16:10 UTC");
                        if (lines != (version == "v2.7.1" ? 3 : 0))
                        {
                            found.Add($"{where}: {lines} lines of several");
                        }

                        // A target with nothing of the version has its line, and no button.
                        var bare = view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsEffectivelyVisible
                            && t.Text?.StartsWith("site: not ", StringComparison.Ordinal) == true && t.FindAncestorOfType<LinkButton>() is null);
                        if (bare != (version == "v2.7.0" ? 1 : 0))
                        {
                            found.Add($"{where}: {bare} lines of a target without it");
                        }

                        var shown = view.GetVisualDescendants().OfType<Fact>().Count(f => f.IsEffectivelyVisible && f.Bounds is { Width: > 0, Height: > 0 });
                        if (shown != facts)
                        {
                            found.Add($"{where}: {shown} facts for {facts}");
                        }
                    }
                }

                // Each line of the facts opens its own run: with a click beside, with Ctrl+click in the browser.
                if (version is "v2.7.1" or "v2.8.0")
                {
                    foreach (var line in view.GetVisualDescendants().OfType<LinkButton>().Where(b => b.DataContext is EnvironmentRunText && b.IsEffectivelyVisible).ToList())
                    {
                        var text = ((EnvironmentRunText)line.DataContext!).Text;
                        opener.OpenedBeside.Clear();
                        Click(window, line, RawInputModifiers.None);
                        clicked.Add($"{version} {text}: {string.Join(", ", opener.OpenedBeside)}");
                        var before = test.Launcher.Opened.Count;
                        Click(window, line, RawInputModifiers.Control);
                        browser += test.Launcher.Opened.Count - before;
                    }
                }
            }

            window.Close();
            return (found, count, clicked, browser);
        });

        await Assert.That(wrong).IsEmpty();
        await Assert.That(looked).IsEqualTo(70);
        await Assert.That(opened).IsEquivalentTo(
            [
                "v2.7.1 deployed: pipelinerun:9119", "v2.7.1 deployed, Fri 11 Dec 16:02 UTC: pipelinerun:9119",
                "v2.7.1 Later attempt: failed, Sat 12 Dec 10:00 UTC: pipelinerun:9115",
                "v2.7.1 api: failed, Fri 11 Dec 16:20 UTC: pipelinerun:9119", "v2.7.1 site: failed, Fri 11 Dec 16:10 UTC: pipelinerun:9119",
                "v2.8.0 waiting for approval: pipelinerun:9131", "v2.8.0 queued: pipelinerun:9131",
            ],
            CollectionOrdering.Matching);
        await Assert.That(inBrowser).IsEqualTo(7);
    }

    private static void Click(Window window, Control target, RawInputModifiers modifiers)
    {
        var centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, modifiers);
        window.MouseUp(centre, MouseButton.Left, modifiers);
    }

    // The timeline with that stage failed then, added when it has none.
    private static string Failed(string timeline, string name, string at)
    {
        var root = JsonNode.Parse(timeline)!;
        var records = root["records"]!.AsArray();
        if (records.FirstOrDefault(r => (string?)r!["identifier"] == name) is not { } stage)
        {
            stage = records.First(r => (string?)r!["type"] == "Stage")!.DeepClone();
            (stage["id"], stage["name"], stage["identifier"], stage["order"]) = (Guid.NewGuid().ToString(), name, name, 9);
            records.Add(stage);
        }

        (stage["state"], stage["result"], stage["startTime"], stage["finishTime"]) = ("completed", "failed", at, at);
        return root.ToJsonString();
    }
}
