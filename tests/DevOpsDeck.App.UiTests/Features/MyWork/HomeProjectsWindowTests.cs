using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.MyWork;

/// <summary>My work and the list of projects in Settings with two projects, in the real window.</summary>
public class HomeProjectsWindowTests
{
    [Test]
    public async Task The_keys_choose_a_project_and_nothing_is_cut_from_wide_to_narrow()
    {
        var found = await HeadlessApp.RunAsync(async () =>
        {
            var found = new List<string>();
            using var two = new TwoProjects();
            using var test = two.Services();
            var (shell, window) = ShellWindow.Create(test);
            shell.Start(MainWindowViewModel.HomePage);
            window.Show();
            try
            {
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var home = (MyWorkViewModel)shell.CurrentPage!;
                var view = window.GetVisualDescendants().OfType<MyWorkView>().Single();
                if (view.GetVisualDescendants().OfType<ProjectChip>().Count(c => c.IsEffectivelyVisible) < 2)
                {
                    found.Add("no chips with all projects");
                }

                void Choose(Key key, RawInputModifiers modifiers, int selected)
                {
                    Keys.Press(window, key, modifiers);
                    var now = home.Choices.ToList().FindIndex(c => c.IsSelected) + 1;
                    if (now != selected)
                    {
                        found.Add($"{modifiers}+{key}: choice {now}, not {selected}; the keyboard is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                    }
                }

                Choose(Key.D3, RawInputModifiers.Alt, 3);
                Choose(Key.D1, RawInputModifiers.Control | RawInputModifiers.Alt, 3);
                Choose(Key.NumPad1, RawInputModifiers.Alt, 3);
                Choose(Key.D4, RawInputModifiers.Alt, 3);
                Choose(Key.D2, RawInputModifiers.Alt, 2);
                Choose(Key.D1, RawInputModifiers.Alt, 1);

                // Also from the detail pane, and the list has the keyboard then.
                Keys.Press(window, Key.L, RawInputModifiers.None);
                Choose(Key.D3, RawInputModifiers.Alt, 3);
                if (!home.Panes.IsListFocused || window.FocusManager?.GetFocusedElement() is not ListBoxItem)
                {
                    found.Add($"after a choice the keyboard is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                }

                Choose(Key.D1, RawInputModifiers.Alt, 1);

                // A pane shows each row where it was left, also after one of another project.
                window.Height = 500;
                foreach (var (scroller, here, there) in new[]
                {
                    ("OverviewScroll", "select-pull-request:4821", "select-pull-request:6101"),
                    ("StagesScroll", "only-project:1,select-failed-run", "only-project:2,select-failed-run"),
                })
                {
                    async Task<ScrollViewer> Select(string action)
                    {
                        action.Split(',').ToList().ForEach(a => home.StartAction(a));
                        await shell.WhenIdleAsync();
                        await Layouts.SettleAsync(window);
                        return view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == scroller && s.IsEffectivelyVisible);
                    }

                    var scroll = await Select(here);
                    scroll.Offset = new(0, 60);
                    await Layouts.SettleAsync(window);
                    var other = (await Select(there)).Offset.Y;
                    var back = (await Select(here)).Offset.Y;
                    if ((other, back) != (0, 60))
                    {
                        found.Add($"{here}: left at 60, {there} shows {other:0}, back at {back:0}");
                    }
                }

                window.Height = 900;

                // One project refuses something: its pill and All have the sign, inside the pill at every width.
                var second = test.Services.Connection.Projects[1];
                test.Services.Settings.Update(s => AccessSettings.Keep(s, AccessSettings.Of(s, second.Key).WithRefused([AccessArea.Approvals], test.Time.GetUtcNow())));
                await Layouts.SettleAsync(window);
                var signs = view.GetVisualDescendants().OfType<CountPill>()
                    .Select(p => (Pill: p, Sign: p.GetVisualDescendants().OfType<GlyphIcon>().Single(g => g.Name == "PART_Incomplete"))).ToList();
                if (string.Join(", ", signs.Select(s => s.Sign.IsEffectivelyVisible && s.Sign.Bounds.Width > 0)) != "True, False, True")
                {
                    found.Add($"the signs: {string.Join(", ", signs.Select(s => s.Sign.IsEffectivelyVisible))}");
                }

                foreach (var width in LayoutWidths.NamedOnly(900, 1440))
                {
                    window.Width = width;
                    await Layouts.SettleAsync(window);
                    var list = Boxes.Of(view.FindControl<PaneFrame>("ListFrame")!, window);
                    found.AddRange(signs.Where(s => s.Sign.IsEffectivelyVisible && Boxes.Of(s.Sign, window).Right > Boxes.Of(s.Pill, window).Right)
                        .Select(s => $"My work at {width}: the sign is cut in {s.Pill.Text}"));
                    found.AddRange(Outside(view.GetVisualDescendants().OfType<Control>().Where(c => c is CountPill or ProjectChip), window, list.Right)
                        .Select(o => $"My work at {width}: {o}"));
                }

                window.Width = 900;
                test.Services.Connection.SetFollow(second.Key, ProjectFollow.WhatNeedsMe);
                shell.NavigateTo("settings");
                shell.StartAction("tab:connection");
                await shell.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var settings = window.GetVisualDescendants().OfType<ConnectionSettingsView>().Single();
                var tabs = settings.GetVisualDescendants().OfType<TabBarItem>().Where(t => t.IsEffectivelyVisible).ToList();
                if (string.Join(", ", tabs.Select(t => t.IsEffectivelyEnabled)) != "True, False, True, True")
                {
                    found.Add($"the choices of the projects: {string.Join(", ", tabs.Select(t => t.IsEffectivelyEnabled))}");
                }

                found.AddRange(Outside(settings.GetVisualDescendants().OfType<Button>().Concat<Control>(tabs), window, 900).Select(o => $"Settings: {o}"));
            }
            finally
            {
                window.Close();
            }

            return found;
        });

        await Assert.That(found).IsEmpty();
    }

    private static IEnumerable<string> Outside(IEnumerable<Control> controls, Window window, double right) =>
        controls.Where(c => c.IsEffectivelyVisible && Boxes.Of(c, window).Right > right + 0.5).Select(c => $"{Keys.Describe(c)} ends at {Boxes.Of(c, window).Right:0} of {right:0}");
}
