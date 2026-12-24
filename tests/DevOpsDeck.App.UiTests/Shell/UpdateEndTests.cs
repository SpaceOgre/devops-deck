using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shell;

/// <summary>After an update, in the real window: where the restarted app opens, when the person counts as told, and the word that it works.</summary>
public class UpdateEndTests
{
    /// <summary>The very arguments that the installer starts the app with. Told is what was on the screen, and nothing else.</summary>
    [Test]
    public async Task The_restarted_app_ends_on_About_with_the_card()
    {
        var problems = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var updates = test.Services.Updates;
            var (shell, window) = ShellWindow.Create(test);
            var arguments = AppArguments.Parse([.. AppStart.AtAbout]);
            shell.Start(arguments.View);
            new StartActions(window, shell, arguments, fixtureMode: false).RunWhenOpened();
            updates.Show(UpdateExamples.Find("put-back")! with { IsUntold = true }, isFound: false);
            Check(updates.IsUntold, "told before there is a window");
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => shell.CurrentPage is SettingsViewModel { IsAboutTab: true }, "Settings › About");
                await Layouts.UntilAsync(window, () => !updates.IsUntold, "the person to be told");
                Check(Cards().Any(c => c.Title?.StartsWith("You are back on", StringComparison.Ordinal) == true), "no card");
                Check(shell.RailBottom.All(i => i.Note is null), "a dot for what was seen");
            }
            finally
            {
                window.Close();
            }

            return found;

            IEnumerable<SettingRow> Cards() => window.GetVisualDescendants().OfType<SettingRow>().Where(r => r.IsEffectivelyVisible);

            void Check(bool holds, string what)
            {
                if (!holds)
                {
                    found.Add(what);
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task On_another_page_it_is_said_by_the_dots_and_the_message_until_About_was_open()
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

            var updates = shell.Services.Updates;
            shell.NavigateTo(MainWindowViewModel.SettingsPage);
            await Layouts.SettleAsync(window);
            updates.Show(UpdateExamples.Find(UpdateExamples.Untold)!, isFound: true);
            await Layouts.SettleAsync(window);
            Check(updates.IsUntold, "told on Settings › General");
            Check(shell.RailBottom.Single(i => i.Key == MainWindowViewModel.SettingsPage).Note == "The new version was not installed", "no dot on the rail");
            Check(window.GetVisualDescendants().OfType<SideMenuItem>().Single(i => i.Title == "About").HasNews, "no dot on About");
            Check(window.GetVisualDescendants().OfType<Button>().Any(b => b is { IsEffectivelyVisible: true, Content: "See why" }), "no button");

            shell.News.DismissCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(updates.IsUntold, "told by dismissing the message");

            updates.Show(updates.State, isFound: true);
            shell.News.ShowNewCommand.Execute(null);
            await Layouts.SettleAsync(window);
            Check(shell.CurrentPage is SettingsViewModel { IsAboutTab: true }, "See why does not open About");
            Check(!updates.IsUntold && shell.News.Message is null, "not told by the card");
            Check(updates.State.Problem == UpdateProblem.NotInstalled, "the card is gone");
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_version_works_only_after_its_window_has_been_open_for_a_while()
    {
        var said = await HeadlessApp.RunAsync(async () =>
        {
            var said = new List<string>();
            var works = new TaskCompletionSource();
            var window = new Window();
            UpdateProof.Attach(window, () => said.Add("opened"), works.SetResult, TimeSpan.FromMilliseconds(1));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            said.Add("shown");
            window.Show();
            try
            {
                await Layouts.UntilAsync(window, () => works.Task.IsCompleted, "the word that it works");

                // From the tray: not a second time.
                window.Hide();
                window.Show();
                await Layouts.SettleAsync(window);
            }
            finally
            {
                window.Close();
            }

            return said;
        });

        await Assert.That(string.Join(' ', said)).IsEqualTo("shown opened");
    }
}
