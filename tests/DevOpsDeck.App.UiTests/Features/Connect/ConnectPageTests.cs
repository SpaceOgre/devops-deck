using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Connect;

/// <summary>Connect's three steps in the real (headless) window: by the keyboard alone, and inside their card at every width.</summary>
public class ConnectPageTests
{
    [Test]
    public async Task Enter_goes_from_step_to_step_and_the_steps_field_has_the_focus()
    {
        var problems = await InConnect(async (window, view, connect, found) =>
        {
            Expect(connect.IsOrganisationStep && HasFocus(window, view.FindControl<TextBox>("AddressBox")!), "the address has the focus first", found);
            window.KeyTextInput(ConnectViewModel.SampleAddress + "/Web%20Shop/_git/shop");
            await PressEnter(window, connect);
            var token = view.FindControl<TextBox>("TokenBox")!;
            Expect(connect.IsTokenStep && HasFocus(window, token), "Enter shows the token step, its field focused", found);
            Expect(token.PasswordChar != default, "the token is masked", found);

            window.KeyTextInput("test-token");
            await PressEnter(window, connect);
            Expect(connect.IsProjectStep, "Enter checks the token and shows the last step", found);
            Expect(HasFocus(window, view.FindControl<Control>("ProjectPicker")!), "the project picker has the focus", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Every_step_stays_inside_its_card_at_every_width_a_rule_names()
    {
        var problems = await InConnect(async (window, view, connect, found) =>
        {
            foreach (var step in Enum.GetValues<ConnectStep>())
            {
                connect.StartOver();
                connect.StartAction("connect:address:" + ConnectViewModel.SampleAddress);
                for (var i = 1; i < (int)step; i++)
                {
                    connect.Token = "test-token";
                    connect.StartAction("connect");
                    await connect.WhenLoadedAsync();
                }

                // The longest each step gets.
                if (!connect.Guide.ShowsOptional)
                {
                    connect.Guide.ToggleOptional();
                }

                if (step == ConnectStep.Project)
                {
                    connect.Access.ToggleWhy();
                    Expect(connect.SelectedTeam is not null && connect.Access is { ShowsWhy: true, Why: not null }, "a project is picked and Why? is open", found);
                }

                foreach (var width in LayoutWidths.NamedOnly((int)LayoutWidths.Token("Size.Window.MinWidth"), 1440))
                {
                    window.Width = width;
                    await Layouts.SettleAsync(window);
                    var card = view.FindControl<Border>("Card")!;
                    foreach (var part in card.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Button or TextBox && c.IsEffectivelyVisible && c.Bounds.Width > 0))
                    {
                        var at = part.TranslatePoint(default, card)!.Value.X;
                        if (at < 0 || at + part.Bounds.Width > card.Bounds.Width + 0.5)
                        {
                            found.Add($"{step} at {width}: {part.GetType().Name} \"{(part as TextBlock)?.Text}\" from {at:0} is {part.Bounds.Width:0} wide in a card of {card.Bounds.Width:0}");
                        }
                    }

                    var left = card.TranslatePoint(default, view)!.Value.X;
                    if (left < 0 || left + card.Bounds.Width > view.Bounds.Width + 0.5)
                    {
                        found.Add($"{step} at {width}: the card is past the page's edge");
                    }
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static async Task PressEnter(MainWindow window, ConnectViewModel connect)
    {
        Keys.Press(window, Key.Enter, RawInputModifiers.None);
        await connect.WhenLoadedAsync();
        await Layouts.SettleAsync(window);
    }

    private static bool HasFocus(MainWindow window, Control control) =>
        window.FocusManager?.GetFocusedElement() is Visual focused && (ReferenceEquals(focused, control) || control.IsVisualAncestorOf(focused));

    private static void Expect(bool holds, string what, List<string> found)
    {
        if (!holds)
        {
            found.Add($"Not so: {what}");
        }
    }

    private static Task<List<string>> InConnect(Func<MainWindow, ConnectView, ConnectViewModel, List<string>, Task> body) =>
        ShellWindow.RunAsync(
            (window, shell, _, found) => body(window, window.GetVisualDescendants().OfType<ConnectView>().Single(), (ConnectViewModel)shell.CurrentPage!, found),
            startPage: MainWindowViewModel.ConnectPage);
}
