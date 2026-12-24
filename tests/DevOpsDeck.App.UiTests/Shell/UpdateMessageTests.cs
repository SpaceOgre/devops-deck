using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Actions;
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
            Check(shell.RailBottom.Single(i => i.Key == MainWindowViewModel.SettingsPage).ToolTip.Contains("A new version is out", StringComparison.Ordinal), "the dot has no words");
            var peer = ControlAutomationPeer.CreatePeerForElement(Shown()!);
            Check(peer.GetName().Contains("9.2.0", StringComparison.Ordinal) && peer.GetLiveSetting() == AutomationLiveSetting.Polite, $"a screen reader gets '{peer.GetName()}'");

            shell.Services.Actions.ReportSuccess("Done.");
            await Layouts.SettleAsync(window);
            Check(Shown() is null, "the message is over an action's result");
            shell.Services.Actions.DismissResultCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(Shown() is not null, "the message did not come back after the result");

            // A dialog lies over it, and while something is sent it gives way.
            var sent = new TaskCompletionSource();
            var run = shell.Services.Actions.RunAsync(new ActionRequest("Another action?", "It has a dialog.", "Nothing is sent.", "Do it", _ => sent.Task));
            await Layouts.SettleAsync(window);
            Check(shell.Services.Actions.IsConfirming, "no dialog");
            // A hit test reads the last drawn frame: the dialog has to be drawn first.
            Layouts.SettleWithRenderTick();
            var at = Shown()!.TranslatePoint(new Point(40, 40), window)!.Value;
            Check(window.InputHitTest(at) is Visual hit && !Shown()!.IsVisualAncestorOf(hit), "the message is over the dialog's dimming");
            shell.Services.Actions.ConfirmCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(shell.Services.Actions.IsSending && Shown() is null, "the message is over what is being sent");
            sent.SetResult();
            await run;
            shell.Services.Actions.DismissResultCommand.Execute(null);
            await Layouts.SettleAsync(window);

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
