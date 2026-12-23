using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The pull request row (<see cref="PullRequestRow"/>, two lines), laid out in a real (headless, Skia with Inter) visual
/// tree with every invented sample of the gallery, from wide down to the narrowest a list row gets. On each line nothing
/// overlaps, nothing is drawn outside the row, the parts that keep their width (status dot, id, age) always show, an
/// avatar is whole or gone, and the title gives way last: whenever it is trimmed, every other
/// part of its line that can give way already has (dropped, or at its minimum). The author's avatar belongs to the name
/// beside it: whole inside the author's part while the name trims, gone when the line drops the part, which happens only
/// below the list pane's minimum (the sweep goes on to <see cref="AuthorGoneBy"/> to see it). The widths are
/// <see cref="LayoutWidths.Sweep"/>'s.
/// </summary>
public class PullRequestRowLayoutTests
{
    // The list pane's minimum (Size.ListPane.Min, 360) less the row's insets and a scroll bar, rounded down.
    private const int Narrowest = 300;

    // Below any list pane: the author goes last on its line, so only here does the crowded row drop it.
    private const int AuthorGoneBy = 120;

    private static readonly int[] _chipWidths = [1000, 150, 40, 10];

    [Test]
    public async Task The_row_never_overlaps_and_trims_its_title_last()
    {
        var seen = await HeadlessApp.RunAsync(() => Task.FromResult(SweepAll()));

        await Assert.That(seen.Problems).IsEmpty();
        await Assert.That(seen.TitleTrimmed).IsTrue();
        await Assert.That(seen.TagsStepped).IsTrue();
        await Assert.That(seen.BadgesCompact).IsTrue();
        await Assert.That(seen.AuthorTrimmed).IsTrue();
        await Assert.That(seen.AuthorDropped).IsTrue();
        await Assert.That(seen.FlagDropped).IsTrue();
    }

    [Test]
    public async Task Tag_chips_show_what_fits_then_plus_n_then_nothing()
    {
        var shown = await HeadlessApp.RunAsync(() =>
        {
            var chips = new TagChips { Tags = ["Backend", "Infra", "Search", "Performance", "Needs-review"], MaxShown = 3, Spacing = 4 };
            var window = Show(chips);
            var counts = new List<(int Shown, string? More)>();
            foreach (var width in _chipWidths)
            {
                chips.Width = width;
                Layout(window, 1200);
                var more = chips.GetVisualChildren().OfType<Badge>().Where(b => b.Text!.StartsWith('+') && b.Bounds.Width > 0).Select(b => b.Text).SingleOrDefault();
                counts.Add((chips.ShownCount, more));
            }

            window.Close();
            return Task.FromResult(counts);
        });

        // Three of five and "+2"; fewer and a larger "+N"; "+5" alone; nothing.
        await Assert.That(shown[0]).IsEqualTo((3, "+2"));
        await Assert.That(shown[1].Shown).IsBetween(1, 2);
        await Assert.That(shown[1].More).IsEqualTo("+" + (5 - shown[1].Shown));
        await Assert.That(shown[2]).IsEqualTo((0, "+5"));
        await Assert.That(shown[3]).IsEqualTo((0, (string?)null));
    }

    private sealed record Seen(List<string> Problems, bool TitleTrimmed, bool TagsStepped, bool BadgesCompact, bool AuthorTrimmed, bool AuthorDropped, bool FlagDropped);

    private static Seen SweepAll()
    {
        var problems = new List<string>();
        bool titleTrimmed = false, tagsStepped = false, badgesCompact = false, authorTrimmed = false, authorDropped = false, flagDropped = false;
        var widths = LayoutWidths.Sweep(1600, AuthorGoneBy);
        foreach (var row in PullRequestRowSamples.Rows())
        {
            var control = new PullRequestRow { DataContext = row };
            var window = Show(control);
            var lines = control.GetVisualDescendants().OfType<PriorityRowPanel>().ToList();
            var natural = new Dictionary<Control, double>();
            var author = row.ShowsAuthor ? lines[1].Children.OfType<DockPanel>().Single() : null;
            var widestAuthor = 0.0;
            foreach (var width in widths)
            {
                Layout(window, width);
                var name = $"!{row.Id} at {width}";
                if (author is not null)
                {
                    var part = Boxes.Visible(author, control, ownClip: true);
                    var avatar = author.GetVisualDescendants().OfType<Avatar>().Single();
                    var shown = Boxes.Visible(avatar, control, ownClip: true);
                    if (part.Width <= 0)
                    {
                        authorDropped = true;
                        if (shown.Width > 0)
                        {
                            problems.Add($"{name}: the avatar is drawn at {shown} with the author dropped");
                        }
                    }
                    else
                    {
                        if (!part.Contains(shown) || shown.Width < avatar.Width - 0.5)
                        {
                            problems.Add($"{name}: the avatar is not whole in front of the name ({shown} in {part})");
                        }

                        widestAuthor = Math.Max(widestAuthor, part.Width);
                        authorTrimmed |= part.Width < widestAuthor - 0.5;
                    }
                }

                foreach (var line in lines)
                {
                    var parts = line.Children.Where(c => c.IsVisible).ToList();
                    foreach (var part in parts)
                    {
                        natural[part] = Math.Max(natural.GetValueOrDefault(part), line.WidthOf(part));
                    }

                    var title = parts.FirstOrDefault(p => PriorityRowPanel.GetGiveWay(p) == 9);

                    // The flag (flagged by me) gives way first: nothing else on its line gives way while it still shows.
                    if (parts.FirstOrDefault(p => PriorityRowPanel.GetGiveWay(p) == 1) is GlyphIcon flag)
                    {
                        if (line.WidthOf(flag) > 0)
                        {
                            problems.AddRange(parts
                                .Where(p => p != flag && PriorityRowPanel.GetGiveWay(p) > 1 && line.WidthOf(p) < natural[p] - 0.5)
                                .Select(p => $"{name}: {Describe(p)} gave way ({line.WidthOf(p)} of {natural[p]}) while the flag still shows"));
                        }
                        else
                        {
                            flagDropped = true;
                        }
                    }
                    var shown = parts
                        .Select(p => (Name: Describe(p), Rect: Boxes.Visible(p, control, ownClip: true)))
                        .Where(p => p.Rect.Width > 0 && p.Rect.Height > 0)
                        .ToList();
                    problems.AddRange(Overlaps(shown).Select(o => $"{name}: {o}"));
                    if (width < Narrowest)
                    {
                        // Below the list pane's minimum only the author's going (above) and overlaps are checked.
                        continue;
                    }

                    problems.AddRange(shown
                        .Where(p => p.Rect.Right > control.Bounds.Width + 0.5 || p.Rect.X < -0.5)
                        .Select(p => $"{name}: {p.Name} {p.Rect} is drawn outside the row ({control.Bounds.Width})"));

                    // The parts that keep their width (status dot, id, age) always show, whole.
                    problems.AddRange(parts
                        .Where(p => PriorityRowPanel.GetGiveWay(p) == 0 && (line.WidthOf(p) < natural[p] - 0.5 || Boxes.Visible(p, control, ownClip: true).Width < natural[p] - 0.5))
                        .Select(p => $"{name}: {Describe(p)} gave way ({line.WidthOf(p)} of {natural[p]})"));
                    problems.AddRange(shown
                        .Where(p => p.Rect.Bottom > control.Bounds.Height + 0.5 || p.Rect.Y < -0.5)
                        .Select(p => $"{name}: {p.Name} {p.Rect} is drawn outside the row's height ({control.Bounds.Height})"));

                    // The title gives way last on its line.
                    if (title is not null && line.WidthOf(title) < natural[title] - 0.5)
                    {
                        titleTrimmed = true;
                        problems.AddRange(parts
                            .Where(p => p != title && PriorityRowPanel.GetGiveWay(p) > 0 && !HasGivenWay(line, p, natural[p]))
                            .Select(p => $"{name}: the title is trimmed while {Describe(p)} still has {line.WidthOf(p)} of {natural[p]}"));
                    }

                    tagsStepped |= parts.OfType<TagChips>().Any(t => t.ShownCount > 0 && t.ShownCount < Math.Min(t.MaxShown, t.Tags!.Count));
                    badgesCompact |= parts.OfType<FitSwitch>().Any(f => f.ShowsCompact);
                }

                foreach (var avatar in control.GetVisualDescendants().OfType<Avatar>().Where(a => a.IsEffectivelyVisible))
                {
                    var rect = Boxes.Visible(avatar, control, ownClip: true);
                    if (rect.Width > 0 && (rect.Width < avatar.Width - 0.5 || rect.Height < avatar.Height - 0.5))
                    {
                        problems.Add($"{name}: the avatar shows {rect.Size}, not {avatar.Width}");
                    }

                }
            }

            window.Close();
        }

        return new Seen(problems, titleTrimmed, tagsStepped, badgesCompact, authorTrimmed, authorDropped, flagDropped);
    }

    // A part that can give way has: it is dropped, or it stays at its minimum (a part that never drops).
    private static bool HasGivenWay(PriorityRowPanel line, Control part, double natural)
    {
        var width = line.WidthOf(part);
        if (width <= 0)
        {
            return true;
        }

        var minimum = PriorityRowPanel.GetMinimum(part);
        minimum = !double.IsNaN(minimum) ? minimum : part is IAdaptiveWidth adaptive ? adaptive.MinimumWidth : natural;
        return !PriorityRowPanel.GetDrops(part) && width <= minimum + 0.5;
    }

    private static string Describe(Control control) => control switch
    {
        TextBlock text => $"'{text.Text}'",
        _ => control.GetType().Name,
    };

    private static Window Show(Control row)
    {
        var window = new Window { Width = 1600, Height = 400, Content = new Border { Child = row, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left } };
        window.Show();
        return window;
    }

    private static void Layout(Window window, double width)
    {
        window.Width = width;
        if (window.Content is Border { Child: { } child } && child is not TagChips)
        {
            child.Width = width;
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static IEnumerable<string> Overlaps(List<(string Name, Rect Rect)> parts)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = i + 1; j < parts.Count; j++)
            {
                if (parts[i].Rect.Intersects(parts[j].Rect))
                {
                    yield return $"{parts[i].Name} {parts[i].Rect} overlaps {parts[j].Name} {parts[j].Rect}";
                }
            }
        }
    }
}
