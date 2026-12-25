using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>
/// What the window shows another invented team (fixtures/other-team) on every page, pane and dialog: no error, no empty box
/// and none of the first team's words.
/// </summary>
public partial class OtherTeamWindowTests
{
    /// <summary>
    /// The app's own fixed words that this team does not use, each with where it comes from. They are known and wait for their
    /// own change; a new one fails the test, and so does one that is gone and still listed here.
    /// </summary>
    private static readonly (string Name, Regex Words)[] _known =
    [
        // "7 stories", "move the story again": the Plan view (Plan*.cs) and MoveWorkItemToSprint.
        ("story", StoryWords()),
        // "Hide its tasks and bugs", "1 closed task or bug": the Plan view and MoveWorkItemToSprint.
        ("tasks and bugs", TaskWords()),
    ];

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task No_page_shows_an_error_an_empty_box_or_the_first_teams_words(bool fiveEnvironments)
    {
        var stops = fiveEnvironments ? OtherTeamTour.EnvironmentStops : OtherTeamTour.Stops;
        var visited = 0;
        var seen = new HashSet<string>();
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures(otherTeam: true, fiveEnvironments: fiveEnvironments);
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, 1680, avatars: true);
            shell.Start(MainWindowViewModel.HomePage);
            window.Show();
            var check = new RefreshCheck(fixtures, test, shell, () => Layouts.SettleAsync(window));
            await check.WaitAsync("the start");
            try
            {
                foreach (var stop in stops)
                {
                    shell.NavigateTo(stop.Page);
                    await check.WaitAsync(stop.Name);
                    foreach (var action in stop.Actions)
                    {
                        shell.StartAction(action);
                        await check.WaitAsync($"{stop.Name}, {action}");
                    }

                    if (stop.OverThePage)
                    {
                        // Some read what they say first.
                        await Layouts.UntilAsync(window, () => OtherTeamTour.HasDialog(shell), $"{stop.Name} is open");
                    }

                    found.AddRange(Wrong(window, seen).Distinct().Select(w => $"{stop.Name}: {w}"));
                    OtherTeamTour.CloseDialogs(shell);
                    await check.WaitAsync($"{stop.Name}, closed");
                    visited++;
                }
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(found).IsEmpty();
        await Assert.That(visited).IsEqualTo(stops.Count);
        if (fiveEnvironments)
        {
            return;
        }

        await Assert.That(_known.Select(k => k.Name).Where(k => !seen.Contains(k))).IsEmpty()
            .Because("a word that is no longer shown is taken off the known list");
    }

    private static IEnumerable<string> Wrong(MainWindow window, HashSet<string> seen)
    {
        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds is { Width: > 0, Height: > 0 }))
        {
            if (control is ErrorBanner banner)
            {
                yield return $"the error '{banner.Text}'";
            }

            if (control is Badge or SectionHeader or Button and not (ToggleButton or RepeatButton) && !HoldsSomething(control))
            {
                yield return $"an empty {control.GetType().Name} '{control.Name}' in {control.FindAncestorOfType<UserControl>()?.GetType().Name}";
            }

            // A help topic is the app's own text, with an example of a profile file: no team's facts.
            if (control.FindAncestorOfType<HelpTopicView>() is not null)
            {
                continue;
            }

            foreach (var text in Texts(control))
            {
                if (ErrorWords().IsMatch(text))
                {
                    yield return $"the error '{text}'";
                }

                if (FirstTeamsWords().Match(text) is { Success: true } word)
                {
                    yield return $"'{word.Value}' in '{text}'";
                }

                // Without a release rhythm no sprint has a phase; the notification switch's tip explains the word.
                if (PhaseWords().Match(text) is { Success: true } phase && !text.Contains("by the release rhythm in the team profile", StringComparison.Ordinal))
                {
                    yield return $"the phase '{phase.Value}' in '{text}'";
                }

                foreach (var (name, _) in _known.Where(k => k.Words.IsMatch(text)))
                {
                    seen.Add(name);
                }
            }
        }
    }

    // What a person reads or hears of the control itself: its text, its hint, its tip and its name.
    private static IEnumerable<string> Texts(Control control)
    {
        string?[] texts =
        [
            control is TextBlock block ? (block.Inlines is { Count: > 0 } inlines ? inlines.Text : block.Text) : null,
            control is TextBox box ? box.Text : null,
            (control as TextBox)?.PlaceholderText,
            ToolTip.GetTip(control) as string,
            AutomationProperties.GetName(control),
        ];
        return texts.OfType<string>().Where(t => t.Length > 0);
    }

    private static bool HoldsSomething(Control control) =>
        control.GetVisualDescendants().OfType<Control>().Any(c => c.IsEffectivelyVisible && c.Bounds is { Width: > 0, Height: > 0 }
            && (c is TextBlock { Text.Length: > 0 } or TextBlock { Inlines.Count: > 0 } or Avalonia.Controls.Shapes.Shape or PathIcon or GlyphIcon or Image));

    [GeneratedRegex(@"\bHTTP \d|Fixture mode|\b(could not|couldn't|cannot) (be )?(read|load)", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorWords();

    // The first team's names and what only its process, profile or queue has.
    [GeneratedRegex(@"Sample Project|User Stor|\bFeatures?\b|\bEpics?\b|Story Points|Acceptance criteria|In review|Ready to verify|\bResolved\b|\bProd\b|\bDemo\b|\bTest \(environment\)|web Deploy|search-indexer|billing-web|release-train")]
    private static partial Regex FirstTeamsWords();

    [GeneratedRegex(@"\bstor(y|ies)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StoryWords();

    [GeneratedRegex(@"\btasks? (and|or) bugs?\b", RegexOptions.IgnoreCase)]
    private static partial Regex TaskWords();

    [GeneratedRegex(@"· (development|test|releasing)\b|\breleasing\b", RegexOptions.IgnoreCase)]
    private static partial Regex PhaseWords();
}
