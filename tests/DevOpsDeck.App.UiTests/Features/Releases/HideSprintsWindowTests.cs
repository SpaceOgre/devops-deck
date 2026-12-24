using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>The buttons at the ends of the Releases list with the keyboard: the one that goes gives the focus to the one beside it.</summary>
public class HideSprintsWindowTests
{
    private static readonly string[] _ends = ["Earlier", "Later"];

    [Test]
    public async Task The_keyboard_reaches_what_hides_the_opened_sprints_and_keeps_its_place()
    {
        var found = await ShellWindow.RunAsync(
            (window, _, _, wrong) =>
            {
                var view = window.GetVisualDescendants().OfType<ReleasesView>().Single();
                foreach (var end in _ends)
                {
                    var show = view.FindControl<Button>($"{end}Button")!;
                    var hide = view.FindControl<Button>($"Hide{end}Button")!;
                    Check(show.IsEffectivelyVisible && !hide.IsEffectivelyVisible, $"{end}: only the show button at first");
                    show.Focus(NavigationMethod.Tab);

                    // The fixtures have one more sprint at each end: opened, there is nothing more to show.
                    Keys.Press(window, Key.Space, RawInputModifiers.None);
                    Check(!show.IsEffectivelyVisible && hide.IsEffectivelyVisible, $"{end}: only the hide button once all are open");
                    Check(hide.IsFocused, $"{end}: the hide button has the focus, not {Keys.Describe(window.FocusManager?.GetFocusedElement())}");

                    Keys.Press(window, Key.Space, RawInputModifiers.None);
                    Check(show.IsEffectivelyVisible && !hide.IsEffectivelyVisible, $"{end}: only the show button again");
                    Check(show.IsFocused, $"{end}: the show button has the focus again, not {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                }

                return Task.CompletedTask;

                void Check(bool holds, string rule)
                {
                    if (!holds)
                    {
                        wrong.Add(rule);
                    }
                }
            },
            startPage: "releases");
        await Assert.That(found).IsEmpty();
    }
}
