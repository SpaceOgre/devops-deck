using Avalonia;
using Avalonia.Controls;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>
/// The widths a layout sweep checks: every <see cref="Step"/> px from wide to narrow, and every width a layout rule
/// names (<see cref="Named"/>) with the widths 1 px either side of it, so a rule's threshold is checked exactly while
/// the widths between thresholds are sampled. The named widths come from the tokens and constants the app uses (read
/// on the headless UI thread, from the app's <c>App.axaml</c>), never retyped.
/// </summary>
internal static class LayoutWidths
{
    /// <summary>The distance between two swept widths that no rule names.</summary>
    public const int Step = 10;

    /// <summary>
    /// The widths the layout rules name: the list pane's minimum and default, the side pane's minimum and default, the
    /// detail pane's minimum, side by side diffs, the pull request pane that holds the file tree beside a diff (unified, and
    /// side by side), the run pane that holds a job's steps beside its log, the wiki page's pane that holds "On this page" beside the text, the wiki page that is written beside how it will look,
    /// the window's minimum, the screenshot width, a detail pane's readable maximum (the content's, and the pane's with its
    /// insets), and the page area (and the
    /// window, with the rail) where three columns fit, with and without the list, where the Settings page folds its menu, and the detail panes that hold
    /// three and four columns of facts and two sections beside each other, and the list panes that hold the Deployments page's cards. Call on the headless UI thread.
    /// </summary>
    public static IReadOnlyList<double> Named()
    {
        var limits = Limits();
        var rail = Token("Size.Rail");
        return
        [
            limits.ListMin,
            Token("Size.ListPane"),
            limits.SideMin,
            Token("Size.SidePane"),
            limits.DetailMin,
            FileDiffViewModel.SideBySideMinWidth,
            TreeLimits().PaneMin,
            LogStepsLimits().PaneMin,
            Token("Size.PageOutline.PaneMin"),
            Token("Size.WikiEditor.BothFrom"),
            Token("Size.WikiEditor.BothFrom") + rail,
            FileDiffViewModel.SideBySideMinWidth + Token("Size.Splitter") + Token("Size.FileTree.Min"),
            Token("Size.Window.MinWidth"),
            Screenshot.Width,
            limits.WideWithoutListFrom,
            limits.WideWithoutListFrom + rail,
            limits.WideFrom,
            limits.WideFrom + rail,
            Token("Size.PaneContent.Max"),
            PaneContentFull(),
            PlanBothSidesFrom(),
            PlanBothSidesFrom() + rail,
            SettingsMenu().MenuFrom(isWidePage: false),
            SettingsMenu().MenuFrom(isWidePage: true),
            SettingsMenu().MenuFrom(isWidePage: true) + rail,
            FactColumnsFrom(3) + PaneBodyInsets(),
            FactColumnsFrom(FactsGrid.MaxColumns) + PaneBodyInsets(),
            PairFrom() + PaneBodyInsets(),
            CardsFrom(3),
            CardsFrom(5),
        ];
    }

    /// <summary>
    /// The narrowest detail pane whose content is at its readable maximum (<c>Size.PaneContent.Max</c> and the pane's
    /// insets): in a wider one the content keeps its width and place.
    /// </summary>
    public static double PaneContentFull() => Token("Size.PaneContent.Max") + PaneBodyInsets();

    /// <summary>The narrowest page area that shows both sides of the Sprints page's Plan view.</summary>
    public static double PlanBothSidesFrom() => (2 * Token("Size.PlanSide.Min")) + Token("Space.3") + (2 * Token("Space.3"));

    /// <summary>The narrowest content that shows a detail pane's facts in <paramref name="columns"/> columns.</summary>
    public static double FactColumnsFrom(int columns) => (columns * Token("Size.Fact.Min")) + ((columns - 1) * Token("Space.6"));

    /// <summary>The narrowest content that shows a detail pane's two sections beside each other.</summary>
    public static double PairFrom() => SectionPair.BesideFrom(Token("Size.Section.Min"), Token("Space.6"));

    /// <summary>The narrowest list pane that shows <paramref name="columns"/> environments of the Deployments page as cards (the fixture sets have three and five).</summary>
    public static double CardsFrom(int columns) => DeploymentsView.CardsFrom(columns, key => Application.Current!.FindResource(key));

    /// <summary>A detail pane's insets at both sides of its content together (Inset.PaneBody; the header and the other panes use the same 24 px).</summary>
    public static double PaneBodyInsets() =>
        Application.Current!.FindResource("Inset.PaneBody") is Thickness inset
            ? inset.Left + inset.Right
            : throw new InvalidOperationException("The token Inset.PaneBody is not a thickness in App.axaml.");

    /// <summary>When the Settings page folds its menu, from the tokens as the page reads them.</summary>
    public static SettingsLayout SettingsMenu() => SettingsView.LayoutFrom(key => Application.Current!.FindResource(key));

    /// <summary>The narrowest window that holds all three panes (the page area's <see cref="PaneLimits.WideFrom"/> and the rail).</summary>
    public static int WindowWideFrom() => (int)Math.Round(Limits().WideFrom + Token("Size.Rail"));

    /// <summary>
    /// The named widths from <paramref name="from"/> down to <paramref name="to"/> (both ends included), without the
    /// widths between them: for a sweep whose every step lays out a whole window. Call on the headless UI thread.
    /// </summary>
    public static IReadOnlyList<int> NamedOnly(int from, int to) =>
        [.. Named().Select(w => (int)Math.Round(w)).Where(w => w <= from && w >= to).Append(from).Append(to).Distinct().OrderDescending()];

    /// <summary>The file tree's widths beside a diff from the tokens, as the pull request pane reads them.</summary>
    public static FileTreeLimits TreeLimits() => new(
        Token("Size.FileTree"), Token("Size.FileTree.Min"), Token("Size.Diff.WithTree.Min"), Token("Size.Splitter"), FileDiffViewModel.SideBySideMinWidth);

    /// <summary>A job log's steps column beside the log from the tokens, as the run pane reads them.</summary>
    public static LogStepsLimits LogStepsLimits() => new(
        Token("Size.LogSteps.Column"), Token("Size.LogSteps.Column.Min"), Token("Size.Log.WithSteps.Min"), Token("Size.Splitter"));

    /// <summary>The pane minimums from the tokens, as the window reads them.</summary>
    public static PaneLimits Limits() => new(Token("Size.ListPane.Min"), Token("Size.DetailPane.Min"), Token("Size.SidePane.Min"), Token("Size.Splitter"));

    /// <summary>
    /// From <paramref name="from"/> down to <paramref name="to"/> (both included): every <see cref="Step"/> px, and each
    /// named width in that range with its two neighbours, widest first, each once. Call on the headless UI thread.
    /// </summary>
    /// <param name="from">The widest.</param>
    /// <param name="to">The narrowest.</param>
    /// <param name="lastChange">
    /// The width from which nothing checked can change any more (<see cref="PaneContentFull"/>), named from the tokens:
    /// more than two steps above it (a list's scroll bar takes some of the width) only <paramref name="from"/> and the
    /// named widths with their neighbours are checked. Left out: every step. Only for content in a <c>ReadableWidth</c>:
    /// a pane that keeps growing changes above every threshold (a diff's or a log's header stops wrapping at 1060 px).
    /// </param>
    public static IReadOnlyList<int> Sweep(int from, int to, double lastChange = double.PositiveInfinity)
    {
        var widths = new SortedSet<int>(Comparer<int>.Create((a, b) => b.CompareTo(a))) { from };
        for (var width = from; width >= to; width -= Step)
        {
            if (width <= lastChange + (2 * Step))
            {
                widths.Add(width);
            }
        }

        widths.Add(to);
        foreach (var named in Named())
        {
            var width = (int)Math.Round(named);
            foreach (var near in new[] { width - 1, width, width + 1 })
            {
                if (near <= from && near >= to)
                {
                    widths.Add(near);
                }
            }
        }

        return [.. widths];
    }

    internal static double Token(string key) =>
        Application.Current!.FindResource(key) is double number
            ? number
            : throw new InvalidOperationException($"The token {key} is not a number in App.axaml.");
}
