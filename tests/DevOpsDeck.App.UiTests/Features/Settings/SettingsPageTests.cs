using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Settings;

/// <summary>
/// The Settings page in the real (headless) window: its menu by the keyboard, when the menu folds, one width for every page,
/// nothing past the page's edge at the widths a rule names, and the rows and the "Replace the token" dialog as a keyboard
/// and a screen reader meet them.
/// </summary>
public class SettingsPageTests
{
    private static readonly bool[] _narrowThenWide = [false, true];

    private static readonly string[] _tabs = ["general", "pages", "notifications", "connection", "profile", "localfolders", "claude", "about"];

    [Test]
    public async Task Up_and_down_in_the_menu_show_the_page_and_tab_goes_into_it()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            var view = View(window);
            var menu = view.FindControl<SideMenu>("Menu")!;
            var settings = (SettingsViewModel)shell.CurrentPage!;
            menu.Selected!.Focus(NavigationMethod.Tab);
            var seen = new List<SettingsTab>();
            for (var i = 0; i < 8; i++)
            {
                Keys.Press(window, Key.Down, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                seen.Add(settings.Tab);
            }

            if (!seen.SequenceEqual([SettingsTab.Pages, SettingsTab.Notifications, SettingsTab.Connection, SettingsTab.Profile, SettingsTab.LocalFolders, SettingsTab.Claude, SettingsTab.About, SettingsTab.About]))
            {
                found.Add($"Down showed {string.Join(", ", seen)}");
            }

            Keys.Press(window, Key.Up, RawInputModifiers.None);
            Keys.Press(window, Key.Up, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (settings.Tab != SettingsTab.LocalFolders || !ReferenceEquals(window.FocusManager?.GetFocusedElement(), menu.Selected))
            {
                found.Add($"Up twice from the last item shows {settings.Tab}, the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            Keys.Press(window, Key.Tab, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (window.FocusManager?.GetFocusedElement() is not Control inPage || menu.IsVisualAncestorOf(inPage) || !view.IsVisualAncestorOf(inPage))
            {
                found.Add($"Tab from the menu went to {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_menu_folds_exactly_where_the_page_would_get_too_little_room()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            var view = View(window);
            var rail = LayoutWidths.Token("Size.Rail");
            foreach (var wide in _narrowThenWide)
            {
                shell.StartAction("tab:profile");
                shell.StartAction(wide ? "profile:json" : "profile:back");
                var from = LayoutWidths.SettingsMenu().MenuFrom(wide);
                foreach (var (width, folds) in new[] { (from, false), (from - 1, true), (from + 1, false) })
                {
                    window.Width = width + rail;
                    await Layouts.SettleAsync(window);
                    if (Math.Abs(view.Bounds.Width - width) < 0.5 && view.IsMenuFolded != folds)
                    {
                        found.Add($"wide page {wide}: {view.Bounds.Width} px has the menu {(view.IsMenuFolded ? "folded" : "shown")}");
                    }
                }
            }

            // At the window's least width the menu of an ordinary page shows.
            shell.StartAction("tab:general");
            window.Width = LayoutWidths.Token("Size.Window.MinWidth");
            await Layouts.SettleAsync(window);
            if (view.IsMenuFolded)
            {
                found.Add("the menu is folded at the window's least width");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_folded_menu_opens_picks_with_enter_and_closes()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            var view = View(window);
            var settings = (SettingsViewModel)shell.CurrentPage!;
            shell.StartAction("tab:profile");
            shell.StartAction("profile:json");
            window.Width = LayoutWidths.Token("Size.Window.MinWidth");
            await Layouts.SettleAsync(window);
            var button = view.FindControl<Button>("MenuButton")!;
            button.Focus(NavigationMethod.Tab);
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (!button.Flyout!.IsOpen)
            {
                found.Add("Enter did not open the menu");
                return;
            }

            Keys.Press(window, Key.Down, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (settings.Tab != SettingsTab.Profile)
            {
                found.Add($"Down in the open menu already showed {settings.Tab}");
            }

            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (settings.Tab != SettingsTab.LocalFolders || button.Flyout.IsOpen)
            {
                found.Add($"Enter shows {settings.Tab}, the menu is {(button.Flyout.IsOpen ? "open" : "closed")}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Every_page_has_the_same_width_and_nothing_is_past_its_edge()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            var view = View(window);
            var most = LayoutWidths.Token("Size.PaneContent.Max");
            foreach (var width in LayoutWidths.NamedOnly(1440, 900))
            {
                window.Width = width;
                var widths = new Dictionary<string, double>();
                foreach (var tab in _tabs)
                {
                    shell.StartAction($"tab:{tab}");
                    await shell.WhenIdleAsync();
                    await Layouts.SettleAsync(window);
                    var content = view.GetVisualDescendants().OfType<ReadableWidth>().First(c => c.IsEffectivelyVisible);
                    widths[tab] = Math.Min(content.Bounds.Width, content.SlotLimit);
                    var right = view.TranslatePoint(new Point(view.Bounds.Width, 0), window)!.Value.X;
                    found.AddRange(view.GetVisualDescendants().OfType<Control>()
                        .Where(c => c.IsEffectivelyVisible && c is TextBlock or Button or ComboBox or TextBox)
                        .Where(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), window)!.Value.X > right + 0.5)
                        .Select(c => $"{tab} at {width}: {Keys.Describe(c)} is past the edge"));
                }

                if (widths.Values.Distinct().Count() != 1 || widths.Values.First() > most + 48)
                {
                    found.Add($"at {width}: {string.Join(", ", widths.Select(w => $"{w.Key} {w.Value}"))}");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_switch_says_its_name_and_state_flips_with_space_and_on_a_click_on_its_text()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            shell.StartAction("tab:general");
            await Layouts.SettleAsync(window);
            var row = View(window).GetVisualDescendants().OfType<SettingRow>().First(r => r.IsEffectivelyVisible && r.Content is Switch);
            var toggle = (Switch)row.Content!;
            var peer = ControlAutomationPeer.CreatePeerForElement(toggle);
            if (peer.GetName() != row.Title || peer.GetProvider<IToggleProvider>() is not { } state)
            {
                found.Add($"a screen reader hears '{peer.GetName()}' for '{row.Title}'");
                return;
            }

            var before = state.ToggleState;
            toggle.Focus(NavigationMethod.Tab);
            Keys.Press(window, Key.Space, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (state.ToggleState == before)
            {
                found.Add("Space did not flip it");
            }

            var text = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == row.Title);
            var at = text.TranslatePoint(new Point(4, text.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (state.ToggleState != before)
            {
                found.Add("a click on its text did not flip it back");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task The_arrows_move_between_choices_and_space_chooses()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            var general = ((SettingsViewModel)shell.CurrentPage!).General;
            var choices = View(window).GetVisualDescendants().OfType<ChoiceButtons>().First(c => c.IsEffectivelyVisible);
            var theme = general.Theme;
            choices.GetVisualDescendants().OfType<ChoiceButton>().Single(b => b.IsSelected).Focus(NavigationMethod.Tab);
            Keys.Press(window, Key.Right, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (general.Theme != theme)
            {
                found.Add("moving already chose");
            }

            Keys.Press(window, Key.Space, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            var chosen = choices.GetVisualDescendants().OfType<ChoiceButton>().Where(b => b.IsSelected).ToList();
            if (general.Theme == theme || chosen.Count != 1 || !chosen[0].IsFocused)
            {
                found.Add($"Space left {general.Theme} with {chosen.Count} chosen");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Replace_the_token_takes_the_focus_masks_the_token_and_escape_changes_nothing()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            shell.StartAction("tab:connection");
            await Layouts.SettleAsync(window);
            shell.StartAction(ConnectionSettingsViewModel.ReplaceTokenActionName);
            await Layouts.SettleAsync(window);
            var dialog = shell.Services.ReplaceToken;
            if (!dialog.IsOpen || window.FocusManager?.GetFocusedElement() is not TextBox { PasswordChar: not '\0' })
            {
                found.Add($"the dialog is {(dialog.IsOpen ? "open" : "closed")}, the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                return;
            }

            var before = shell.Services.Connection.Primary;
            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (dialog.IsOpen || !ReferenceEquals(before, shell.Services.Connection.Primary))
            {
                found.Add("Esc did not close it, or something changed");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Change_the_project_takes_the_focus_keeps_it_and_escape_changes_nothing()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            shell.StartAction(ConnectionSettingsViewModel.ChangeProjectActionName);
            await shell.Services.ChangeProject.Current!.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var dialog = shell.Services.ChangeProject;
            var overlay = window.GetVisualDescendants().OfType<ChangeProjectOverlay>().Single();
            var pickers = overlay.GetVisualDescendants().OfType<SearchPicker>().ToList();
            if (!pickers[0].IsKeyboardFocusWithin)
            {
                found.Add($"the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            // What the view shows is what the view model holds: a picker that is filled again keeps its pick.
            if (dialog.Current!.SelectedProject is null || dialog.Current.SelectedTeam is null || pickers.Any(p => p.SelectedItem is null))
            {
                found.Add("a picker lost the project or the team in use");
            }

            for (var i = 0; i < 8; i++)
            {
                Keys.Press(window, Key.Tab, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (window.FocusManager?.GetFocusedElement() is not Visual focused || !overlay.IsVisualAncestorOf(focused))
                {
                    found.Add("Tab left the dialog");
                    break;
                }
            }

            var before = shell.Services.Connection.Primary;
            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (dialog.IsOpen || !ReferenceEquals(before, shell.Services.Connection.Primary))
            {
                found.Add("Esc did not close it, or something changed");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Disconnect_starts_on_cancel_so_a_quick_enter_removes_nothing()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            var before = shell.Services.Connection.Primary;
            shell.StartAction(Disconnect.ActionName);
            await Layouts.SettleAsync(window);
            if (!shell.Services.Actions.IsConfirming || window.FocusManager?.GetFocusedElement() is not Button { Name: ConfirmDialog.CancelPart })
            {
                found.Add($"the focus is on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (shell.Services.Actions.IsConfirming || !ReferenceEquals(before, shell.Services.Connection.Primary))
            {
                found.Add("Enter did not close it, or something changed");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Another_project_with_the_question_about_its_profile_fits_the_least_window_and_enter_does_not_change_it()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            window.Width = LayoutWidths.Token("Size.Window.MinWidth");
            window.Height = window.MinHeight;
            shell.StartAction(ConnectionSettingsViewModel.ChangeProjectActionName);
            var dialog = shell.Services.ChangeProject.Current!;
            await dialog.WhenIdleAsync();
            dialog.SelectedProject = dialog.Projects.All.First(p => p.Id != dialog.SelectedProject!.Id);
            await dialog.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            if (!dialog.AsksAboutProfile || !dialog.ApplyCommand.CanExecute(null))
            {
                found.Add("the dialog does not ask about the profile");
                return;
            }

            var overlay = window.GetVisualDescendants().OfType<ChangeProjectOverlay>().Single();
            var change = overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Change");
            var bottom = change.TranslatePoint(new Point(0, change.Bounds.Height), window)!.Value.Y;
            if (bottom > window.ClientSize.Height)
            {
                found.Add($"Change ends at {bottom} in a window of {window.ClientSize.Height}");
            }

            var before = shell.Services.Connection.Primary;
            Keys.Press(window, Key.Enter, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (!shell.Services.ChangeProject.IsOpen || !ReferenceEquals(before, shell.Services.Connection.Primary))
            {
                found.Add("Enter in the project box changed the project");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_long_value_of_the_profile_is_cut_to_two_lines_with_the_whole_in_its_tooltip_and_edit_stays_in_line()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            shell.StartAction("tab:profile");
            var names = string.Join(", ", Enumerable.Range(1, 40).Select(i => $"\"a-repository-with-a-long-name-{i}\""));
            ((SettingsViewModel)shell.CurrentPage!).Profile.JsonText = $$"""{ "organizationUrl": "https://dev.azure.com/fabrikam-sample", "repositories": [ {{names}} ] }""";
            shell.StartAction("profile:back");
            await Layouts.SettleAsync(window);
            var rows = View(window).GetVisualDescendants().OfType<SettingRow>().Where(r => r.IsEffectivelyVisible).ToList();
            var row = rows.Single(r => r.Title == "Watched repositories");
            var text = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Description");
            if (text.TextLayout.TextLines.Count != 2 || text.GetVisualAncestors().OfType<Control>().All(c => ToolTip.GetTip(c) as string != row.Description))
            {
                found.Add($"{text.TextLayout.TextLines.Count} lines, or no tooltip with the whole");
            }

            var edges = rows.Select(r => r.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible))
                .Select(b => Math.Round(b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X)).Distinct().ToList();
            if (edges.Count != 1)
            {
                found.Add($"the rows' last buttons end at {string.Join(", ", edges)}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task What_the_token_can_do_is_spoken_by_a_text_with_its_result()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            shell.StartAction("tab:connection");
            await Layouts.SettleAsync(window);
            var texts = View(window).GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();

            // A screen reader meets the title and then its result, each a text of its own.
            var names = texts.Select(ControlAutomationPeer.CreatePeerForElement).Where(p => p.IsControlElement()).Select(p => p.GetName()).ToList();
            foreach (var ability in ((SettingsViewModel)shell.CurrentPage!).Connection.Token.Abilities)
            {
                var at = names.IndexOf(ability.Title);
                if (at < 0 || names.ElementAtOrDefault(at + 1) != "not checked")
                {
                    found.Add($"{ability.Title} is read with '{names.ElementAtOrDefault(at + 1)}'");
                }
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task What_a_deploy_mode_deploys_is_a_list_that_follows_the_open_mode_and_writes_only_what_is_chosen()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            shell.StartAction("tab:profile");
            shell.StartAction("profile:deployments:mode:Trial");
            await Layouts.SettleAsync(window);
            var editor = ((SettingsViewModel)shell.CurrentPage!).Profile;
            var deploy = editor.Deployments!.Deploy;
            ComboBox List() => View(window).GetVisualDescendants().OfType<ComboBox>().Single(b => b.IsEffectivelyVisible && ReferenceEquals(b.ItemsSource, DeployModeEditor.Choices));
            foreach (var index in (int[])[0, deploy.Modes.Count - 1, 1, 0])
            {
                deploy.Modes[index].Select();
                await Layouts.SettleAsync(window);
                if (!Equals(List().SelectedItem, deploy.Modes[index].Choice))
                {
                    found.Add($"{deploy.Modes[index].Name} shows {List().SelectedItem}");
                }
            }

            if (editor.IsDirty)
            {
                found.Add("opening a mode changed the profile");
            }

            if (View(window).GetVisualDescendants().OfType<RadioButton>().Any())
            {
                found.Add("there is a radio circle");
            }

            List().SelectedItem = DeployModeEditor.Choices[1];
            await Layouts.SettleAsync(window);
            if (deploy.Modes[0].From != DeployFrom.Branch || !editor.IsDirty
                || !View(window).GetVisualDescendants().OfType<ComboField>().Any(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Branch to allow"))
            {
                found.Add("choosing a branch did not reach the mode or show its branches");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    /// <summary>The notices are 300 KB of text: the view beside draws what it shows, and Esc goes back to the page.</summary>
    [Test]
    public async Task The_licences_open_beside_and_only_what_is_shown_is_drawn()
    {
        var problems = await InSettings(async (window, shell, found) =>
        {
            shell.StartAction("tab:about");
            await Layouts.SettleAsync(window);
            var settings = (SettingsViewModel)shell.CurrentPage!;
            settings.About.ShowLicencesCommand.Execute(null);
            await Layouts.UntilAsync(window, () => window.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text == AboutWords.Name && t.FindAncestorOfType<LicencesView>() is not null), "the licences");

            var view = window.GetVisualDescendants().OfType<LicencesView>().Single();
            var all = ((LicencesViewModel)view.DataContext!).Rows.Count;
            var drawn = view.GetVisualDescendants().OfType<ContentPresenter>().Count(p => p.GetVisualParent() is VirtualizingStackPanel);
            if (drawn == 0 || drawn >= all / 2)
            {
                found.Add($"{drawn} of {all} rows are drawn");
            }

            view.GetVisualDescendants().OfType<SelectableTextBlock>().First().Focus(NavigationMethod.Tab);
            await Layouts.SettleAsync(window);
            var footer = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            if (!footer.Contains("copy all") || footer.Contains("open in browser"))
            {
                found.Add($"the footer is not the licences' own: copy all {footer.Contains("copy all")}, open in browser {footer.Contains("open in browser")}");
            }

            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await Layouts.SettleAsync(window);
            if (window.FocusManager?.GetFocusedElement() is not Visual focused || view.IsVisualAncestorOf(focused))
            {
                found.Add($"Esc left the focus on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static SettingsView View(MainWindow window) => window.GetVisualDescendants().OfType<SettingsView>().Single();

    private static Task<List<string>> InSettings(Func<MainWindow, MainWindowViewModel, List<string>, Task> body) =>
        ShellWindow.RunAsync((window, shell, _, found) => body(window, shell, found), startPage: MainWindowViewModel.SettingsPage);
}
