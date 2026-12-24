using Avalonia.Controls;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>A new version in the real window: the message, the dots, and that neither takes the focus or hides a result.</summary>
public class UpdateMessageTests
{
    [Test]
    public async Task The_message_shows_once_beside_the_focus_and_the_dot_stays()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            void Check(bool holds, string what)
            {
                if (!holds)
                {
                    found.Add(what);
                }
            }

            UpdateMessageView? Shown() => window.GetVisualDescendants().OfType<UpdateMessageView>().FirstOrDefault(v => v.IsEffectivelyVisible);

            await Layouts.SettleAsync(window);
            var focused = window.FocusManager?.GetFocusedElement();
            Check(Shown() is null, "a message before there is a version");
            Check(shell.RailBottom.All(i => i.Note is null), "a dot before there is a version");

            shell.Services.Updates.Show(UpdateExamples.Find("message")!, isFound: true);
            await Layouts.SettleAsync(window);
            Check(Shown() is not null, "no message");
            Check(ReferenceEquals(focused, window.FocusManager?.GetFocusedElement()), "the message took the focus");
            Check(shell.RailBottom.Single(i => i.Key == MainWindowViewModel.SettingsPage).Note is not null, "no dot on Settings");

            shell.Services.Actions.ReportSuccess("Done.");
            await Layouts.SettleAsync(window);
            Check(Shown() is null, "the message is over an action's result");
            shell.Services.Actions.DismissResultCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(Shown() is not null, "the message did not come back after the result");

            shell.News.ShowNewCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(shell.CurrentPage is SettingsViewModel { IsAboutTab: true }, "What is new does not open About");
            Check(Shown() is null, "the message is still there");
            Check(window.GetVisualDescendants().OfType<SideMenuItem>().Single(i => i.Title == "About").HasNews, "no dot on About");

            shell.Services.Updates.Show(UpdateExamples.Find("none")!, isFound: false);
            await Layouts.SettleAsync(window);
            Check(shell.RailBottom.All(i => i.Note is null), "the dot stays without a version");
        });

        await Assert.That(problems).IsEmpty();
    }
}
