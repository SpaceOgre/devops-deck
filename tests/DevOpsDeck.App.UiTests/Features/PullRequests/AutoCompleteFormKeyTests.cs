using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The Set auto-complete dialog that asks how to merge, by the keyboard alone, for the team without a profile: the focus is
/// in the choice, Enter sends nothing before there is one, and Down chooses.
/// </summary>
public class AutoCompleteFormKeyTests
{
    [Test]
    public async Task The_choice_has_the_focus_and_nothing_is_sent_before_it_is_made()
    {
        var checks = 0;
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            void Check(bool ok, string what)
            {
                checks++;
                if (!ok)
                {
                    found.Add(what);
                }
            }

            using var fixtures = new DefaultFixtures(otherTeam: true);
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test);
            shell.Start("pullrequests");
            window.Show();
            try
            {
                await shell.WhenIdleAsync();
                shell.StartAction("select-pull-request:6101");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                shell.StartAction("autocomplete");
                var actions = test.Services.Actions;
                await Layouts.UntilAsync(window, () => actions.IsConfirming, "the dialog is open");
                await Layouts.SettleAsync(window);
                var form = (AutoCompleteForm)actions.PendingForm!;
                var confirm = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content is "Set auto-complete" && b.FindAncestorOfType<ActionOverlay>() is not null);
                object? Focused() => window.FocusManager?.GetFocusedElement();

                Check(Focused() is ComboBox, $"the focus is in {Keys.Describe(Focused())}");
                Check(form.Way is null, "something is chosen beforehand");
                Check(!confirm.IsEffectivelyEnabled, "Confirm is on without a choice");

                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                if (!actions.IsConfirming)
                {
                    found.Add("Esc on the open list closed the dialog");
                    return found;
                }

                Check(fixtures.Bodies.Count == 0, "Enter sent something without a choice");
                Keys.Press(window, Key.Down, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                Check(form.Way?.Strategy == PullRequestMergeStrategy.NoFastForward, $"Down chose {form.Way}");
                Check(confirm.IsEffectivelyEnabled, "Confirm is off after the choice");
                Check(fixtures.Bodies.Count == 0, "choosing sent something");

                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await actions.LastRun;
                Check(!actions.IsConfirming && fixtures.Bodies.Count == 0, "Esc did not cancel");
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(found).IsEmpty();
        await Assert.That(checks).IsEqualTo(8);
    }
}
