using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Actions;

/// <summary>Esc in the real main window, whose own key binding sees the key before the message box does.</summary>
public class MentionWindowTests
{
    private static readonly Uri _uri = new("https://dev.azure.com/sample-org/Sample%20Project/_apis/git/repositories/r/pullRequests/1/threads/1/comments?api-version=7.1");

    private const string PullRequestsKey = "pullrequests";

    private sealed class People : IMentionSource
    {
        public Task<MentionSourceResult> LoadAsync() => Task.FromResult<MentionSourceResult>(new MentionPeopleRead(
            [new MentionPerson(Guid.Parse("5a3c1e00-0000-4000-8000-000000000002"), new PersonKey("2", "Robin Sample"), "Reviewer")]));
    }

    private static void Run(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Escape(Window window)
    {
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Run(window);
    }

    private static Task<T> InWindow<T>(Func<MainWindow, ActionPipeline, MainWindowViewModel, T> test) => HeadlessApp.RunAsync(async () =>
    {
        using var fixtures = new DefaultFixtures();
        using var services = fixtures.Services();
        var (shell, window) = ShellWindow.Create(services);
        window.Show();
        shell.Start(PullRequestsKey);
        await shell.WhenIdleAsync();
        await Assert.That(shell.CurrentPageKey).IsEqualTo(PullRequestsKey);
        Run(window);
        var result = test(window, services.Services.Actions, shell);
        services.Services.Actions.Cancel();
        Run(window);
        window.Close();
        return result;
    });

    private static TextBox Open(MainWindow window, ActionPipeline actions, bool mentions)
    {
        var request = ActionRequest.ForWriteWithMessage(
            "Reply?",
            "Adds your reply.",
            text => new WriteRequest("POST", _uri, text),
            "orders-api · Add retry budget",
            "Reply",
            "Reply (Ctrl+Enter sends)",
            "Write your reply",
            (_, _) => Task.CompletedTask);
        _ = actions.RunAsync(mentions ? request.WithMentions(new MentionLookup(null, [new People()])) : request);
        Run(window);
        var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == ConfirmDialog.CommentPart);
        box.Focus();
        Run(window);
        return box;
    }

    [Test]
    public async Task Esc_closes_the_list_first_and_then_the_dialog()
    {
        var seen = await InWindow((window, actions, _) =>
        {
            Open(window, actions, mentions: true);
            window.KeyTextInput("@");
            Run(window);
            var open = actions.Mentions!.Suggestions.IsOpen;
            Escape(window);
            var first = (actions.Mentions!.Suggestions.IsOpen, actions.IsConfirming);
            Escape(window);
            return (open, first, actions.IsConfirming);
        });

        await Assert.That(seen).IsEqualTo((true, (false, true), false));
    }

    [Test]
    public async Task Esc_cancels_a_dialog_without_mentions()
    {
        var confirming = await InWindow((window, actions, _) =>
        {
            Open(window, actions, mentions: false);
            Escape(window);
            return actions.IsConfirming;
        });

        await Assert.That(confirming).IsFalse();
    }

    [Test]
    public async Task Esc_still_closes_the_palette_with_no_dialog()
    {
        var seen = await InWindow((window, _, shell) =>
        {
            shell.OpenPaletteCommand.Execute(null);
            Run(window);
            var open = shell.Palette.IsOpen;
            Escape(window);
            return (open, shell.Palette.IsOpen);
        });

        await Assert.That(seen).IsEqualTo((true, false));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Esc_while_an_input_method_composes_does_not_cancel_the_dialog(bool mentions)
    {
        var seen = await InWindow((window, actions, _) =>
        {
            var box = Open(window, actions, mentions);
            var presenter = box.GetVisualDescendants().OfType<TextPresenter>().Single();
            presenter.PreeditText = "に";
            Run(window);
            Escape(window);
            var composing = actions.IsConfirming;
            presenter.PreeditText = null;
            Escape(window);
            return (composing, actions.IsConfirming);
        });

        await Assert.That(seen).IsEqualTo((true, false));
    }
}
