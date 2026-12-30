using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Connect;
using DevOpsDeck.App.Shared.AzureCli;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Shell.Fixtures;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.AzureCli;

/// <summary>
/// The Azure CLI's sign-in in the real (headless) window, with everything that can be wrong with it: the line at the top, the
/// dialog that changes the way to sign in, and Connect's second step. Nothing of them is cut off at any width a rule names.
/// </summary>
public class AzureCliScreensTests
{
    [Test]
    public async Task The_line_at_the_top_is_whole_in_every_state_and_goes_when_it_works_again()
    {
        var problems = await RunAsync(async (window, _, test, found) =>
        {
            foreach (var state in FixtureAzureCli.States.Keys)
            {
                await StateAsync(test, state);
                await Layouts.SettleAsync(window);
                var line = window.GetVisualDescendants().OfType<SignInLineView>().SingleOrDefault();

                // No answer says nothing against the sign-in.
                if (line is null != (state == "no-answer"))
                {
                    found.Add($"{state}: the line is {(line is null ? "not " : string.Empty)}there");
                }

                if (line is not null)
                {
                    await SweepAsync(window, line, state, found);
                }

                await StateAsync(test, "works");
                await Layouts.SettleAsync(window);
                if (window.GetVisualDescendants().OfType<SignInLineView>().Any())
                {
                    found.Add($"{state}: the line stays after it works again");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_dialog_is_whole_in_every_state_and_starts_on_its_button()
    {
        var problems = await RunAsync(async (window, _, test, found) =>
        {
            foreach (var state in FixtureAzureCli.States.Keys)
            {
                var asked = test.Services.ReplaceToken.AskAsync(DevOpsDeck.App.Shared.Connection.SignInChange.ToAzureCli);
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is not Button { Name: "PrimaryButton" })
                {
                    found.Add($"{state}: the keyboard is on {window.FocusManager?.GetFocusedElement()}");
                }

                await StateAsync(test, state);
                var dialog = test.Services.ReplaceToken.Current!;
                await dialog.CheckCommand.ExecuteAsync(null);
                await Layouts.SettleAsync(window);
                if (window.GetVisualDescendants().OfType<AzureCliWayView>().SingleOrDefault(v => v.IsEffectivelyVisible) is { } way)
                {
                    await SweepAsync(window, way, state, found);
                }
                else
                {
                    found.Add($"{state}: the dialog does not show it");
                }

                dialog.CancelCommand.Execute(null);
                await asked;
                await StateAsync(test, "works");
            }
        }, azureCli: false);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Connects_second_step_is_whole_in_every_state()
    {
        var problems = await RunAsync(async (window, shell, test, found) =>
        {
            var connect = (ConnectViewModel)shell.CurrentPage!;
            connect.StartAction("connect:address:" + ConnectViewModel.SampleAddress);
            connect.StartAction("connect");
            connect.StartAction("connect:way:azure-cli");
            var swept = 0;
            foreach (var state in FixtureAzureCli.States.Keys)
            {
                await StateAsync(test, state);
                connect.StartAction("connect");
                await connect.WhenLoadedAsync();
                if (!connect.IsTokenStep)
                {
                    // An organisation that is not there is told where its address is typed.
                    connect.StartAction("connect");
                    connect.StartAction("connect:way:azure-cli");
                    continue;
                }

                await Layouts.SettleAsync(window);
                var card = window.GetVisualDescendants().OfType<ConnectView>().Single().FindControl<Border>("Card")!;
                await SweepAsync(window, card, state, found);
                swept++;
            }

            if (swept < FixtureAzureCli.States.Count - 1)
            {
                found.Add($"only {swept} states were looked at");
            }
        }, startPage: MainWindowViewModel.ConnectPage, azureCli: false);

        await Assert.That(problems).IsEmpty();
    }

    private static async Task StateAsync(TestServices test, string state)
    {
        test.Services.InventedAzureCli!.Start("azure-cli:" + state, test.Services);
        await test.Services.InventedAzureCli.Started;
    }

    // Every text and button lies inside the part, at every width a rule names.
    private static async Task SweepAsync(MainWindow window, Control part, string state, List<string> found)
    {
        var seen = 0;
        foreach (var width in LayoutWidths.NamedOnly((int)LayoutWidths.Token("Size.Window.MinWidth"), 1440))
        {
            window.Width = width;
            await Layouts.SettleAsync(window);
            foreach (var control in part.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Button && c.IsEffectivelyVisible && c.Bounds.Width > 0))
            {
                seen++;
                var at = control.TranslatePoint(default, part)!.Value.X;
                if (at < 0 || at + control.Bounds.Width > part.Bounds.Width + 0.5)
                {
                    found.Add($"{state} at {width}: {control.GetType().Name} \"{(control as TextBlock)?.Text}\" from {at:0} is {control.Bounds.Width:0} wide in {part.Bounds.Width:0}");
                }
            }
        }

        if (seen == 0)
        {
            found.Add($"{state}: nothing was looked at");
        }

        window.Width = 1440;
        await Layouts.SettleAsync(window);
    }

    private static Task<List<string>> RunAsync(
        Func<MainWindow, MainWindowViewModel, TestServices, List<string>, Task> body, string startPage = MainWindowViewModel.HomePage, bool azureCli = true) =>
        ShellWindow.RunAsync(body, startPage: startPage, fixtures: () => new DefaultFixtures(azureCli: azureCli, inventedCli: true));
}
