using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Settings;

/// <summary>Settings › Team profile's error lines show all of their text at every width: they wrap inside the window.</summary>
public class ProfileErrorLayoutTests
{
    [Test]
    public async Task Every_error_line_wraps_inside_the_window()
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            var (shell, window) = ShellWindow.Create(test, 1000);
            window.Show();
            var problems = new List<string>();
            try
            {
                shell.Start(MainWindowViewModel.SettingsPage);
                shell.StartAction("tab:profile");
                shell.StartAction("profile:set:deployments.deploy.modes[1].ref=main");
                shell.StartAction("profile:set:deployments.deploy.modes[1].name=Hotfix of the web and the API after a production incident");
                shell.StartAction("profile:set:deployments.deploy.modes[3].defaultBranch=fix/a-branch-this-mode-does-not-allow-with-a-rather-long-name");
                shell.StartAction("profile:remove:deployments.deploy.modes[3].environments");
                shell.StartAction("profile:set:versioning.tag=v{major}");
                await shell.WhenIdleAsync();
                Layouts.SettleWithRenderTick();
                var view = window.GetVisualDescendants().OfType<ProfileTabView>().Single();
                var editor = (ProfileEditorViewModel)view.DataContext!;

                foreach (var (state, action, expected) in new[]
                {
                    ("summary", (string?)null, "needs a \"ref\""),
                    ("deploy form", "profile:deployments:deploy", "Write a branch, such as main"),
                    ("branch mode", "profile:deployments:mode:Trial", "is not one of the allowed branches"),
                    ("branch mode to production", null, "before a branch goes there"),
                    ("every branch", null, "allows every branch"),
                    ("JSON", "profile:json", "needs a"),
                })
                {
                    if (action is not null)
                    {
                        shell.StartAction(action);
                        await shell.WhenIdleAsync();
                    }

                    if (state == "deploy form")
                    {
                        editor.Deployments!.Deploy.Modes[1].Select();
                    }

                    if (state == "every branch")
                    {
                        var trial = editor.Deployments!.Deploy.Modes[3];
                        trial.AddText = "*";
                        trial.AddBranch();
                    }

                    foreach (var width in LayoutWidths.Sweep(1440, (int)LayoutWidths.Token("Size.Window.MinWidth")))
                    {
                        window.Width = width;
                        Layouts.SettleWithRenderTick();
                        var texts = view.GetVisualDescendants().OfType<TextBlock>()
                            .Where(t => t.IsEffectivelyVisible && t.TextWrapping == TextWrapping.Wrap && !string.IsNullOrEmpty(t.Text))
                            .ToList();
                        if (!texts.Any(t => t.Text!.Contains(expected, StringComparison.Ordinal)))
                        {
                            problems.Add($"{state} at {width}: no line says {expected}");
                        }

                        problems.AddRange(texts
                            .Where(t => t.TranslatePoint(new Point(t.Bounds.Width, 0), window)!.Value.X > window.ClientSize.Width + 0.5)
                            .Select(t => $"{state} at {width}: cut: {t.Text}"));
                    }
                }
            }
            finally
            {
                window.Close();
            }

            return problems.Distinct().ToList();
        });

        await Assert.That(found).IsEmpty();
    }
}
