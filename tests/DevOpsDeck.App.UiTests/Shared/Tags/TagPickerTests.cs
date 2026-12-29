using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Tags;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Tags;

/// <summary>The tag chips and the picker in the real window, by keyboard alone.</summary>
public class TagPickerTests
{
    private static readonly string[] _buttons = ["Remove the tag Backend", "Remove the tag Needs design", "Add a tag"];

    [Test]
    public async Task Shift_T_opens_the_picker_Enter_ticks_and_Esc_adds_the_tag_and_gives_the_keys_back()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            await OpenAsync(window, shell, "pullrequests", "select-pull-request:4821");
            var before = window.FocusManager!.GetFocusedElement();

            await PressAsync(window, shell, Key.T, RawInputModifiers.Shift, PhysicalKey.T);
            if (window.FocusManager.GetFocusedElement() is not TextBox search || AutomationProperties.GetName(search) != "Find or name a tag")
            {
                found.Add($"the search box does not have the focus: {Keys.Describe(window.FocusManager.GetFocusedElement())}");
                return;
            }

            window.KeyTextInput("Export");
            await PressAsync(window, shell, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);
            if (shell.Services.Actions.LastResult is not null)
            {
                found.Add("Enter sent before the list closed");
            }

            await PressAsync(window, shell, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            await Editor(window).WhenIdleAsync();
            await Layouts.SettleAsync(window);

            var message = shell.Services.Actions.LastResult?.Message;
            if (message != "Added the tag Export to !4821.")
            {
                found.Add($"the message is '{message}'");
            }

            if (!ReferenceEquals(before, window.FocusManager.GetFocusedElement()))
            {
                found.Add($"the keys did not go back: {Keys.Describe(window.FocusManager.GetFocusedElement())}");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_work_item_takes_Shift_T_too_and_its_tags_have_named_remove_buttons()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            await OpenAsync(window, shell, "sprints", "view:sprints", "select-work-item:4102");

            var names = View(window).GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible)
                .Select(AutomationProperties.GetName).ToList();
            foreach (var expected in _buttons)
            {
                if (!names.Contains(expected))
                {
                    found.Add($"no button named '{expected}': {string.Join(", ", names)}");
                }
            }

            foreach (var button in View(window).GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && !b.Focusable))
            {
                found.Add($"not reachable by keyboard: {AutomationProperties.GetName(button)}");
            }

            await PressAsync(window, shell, Key.T, RawInputModifiers.Shift, PhysicalKey.T);
            if (!Editor(window).IsPickerOpen)
            {
                found.Add("Shift+T did not open the picker");
            }

            await PressAsync(window, shell, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);
            if (Editor(window).IsPickerOpen || shell.Services.Actions.LastResult is not null)
            {
                found.Add("Esc with nothing ticked did not just close");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_click_outside_the_list_adds_the_ticked_tags_and_does_nothing_else()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            var editor = await TickExportAsync(window, shell);

            // On another pull request's row: the press only closes the list, so the selection stays.
            var row = window.GetVisualDescendants().OfType<TextBlock>()
                .First(t => t.IsEffectivelyVisible && t.Text == "Move invoice totals to decimal arithmetic");
            await ClickAsync(window, shell, row);
            await editor.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            var title = View(window).GetVisualAncestors().OfType<Control>().SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>())
                .Any(t => t.IsEffectivelyVisible && t.Text == "Add retry budget to the export worker");
            if (editor.IsPickerOpen || !title)
            {
                found.Add($"open: {editor.IsPickerOpen}, the pane still shows !4821: {title}");
            }

            if (shell.Services.Actions.LastResult?.Message != "Added the tag Export to !4821.")
            {
                found.Add($"nothing was added: '{shell.Services.Actions.LastResult?.Message}'");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_click_in_the_list_ticks_and_keeps_it_open()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            await OpenAsync(window, shell, "pullrequests", "select-pull-request:4821", "tags:exp");
            var editor = Editor(window);
            var box = window.GetVisualDescendants().OfType<CheckBox>()
                .Single(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == "Add the tag Export");

            await ClickAsync(window, shell, box);

            var typing = window.FocusManager!.GetFocusedElement() is TextBox;
            if (!editor.IsPickerOpen || editor.TickedText != "Adds on closing: Export" || shell.Services.Actions.LastResult is not null || !typing)
            {
                found.Add($"open: {editor.IsPickerOpen}, ticked: '{editor.TickedText}', in the box: {typing}");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    [Arguments("another page")]
    [Arguments("the palette")]
    [Arguments("the pane hidden")]
    [Arguments("the window losing the focus")]
    [Arguments("the window hidden")]
    [Arguments("a profile applied")]
    [Arguments("the window minimised")]
    [Arguments("the pane detached")]
    [Arguments("the window closed")]
    public async Task Any_other_way_of_closing_discards(string route)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            var editor = await TickExportAsync(window, shell);
            var view = View(window);
            switch (route)
            {
                case "another page":
                    shell.NavigateTo("sprints");
                    break;
                case "the palette":
                    shell.OpenPalette();
                    break;
                case "the pane hidden":
                    view.GetVisualAncestors().OfType<Control>().First().IsVisible = false;
                    break;
                case "the window losing the focus":
                    // A headless window cannot be deactivated: what the view does on the window's Deactivated.
                    view.WindowDeactivated();
                    break;
                case "the window minimised":
                    window.WindowState = WindowState.Minimized;
                    break;
                case "the pane detached":
                    ((Panel)view.Parent!).Children.Remove(view);
                    break;
                case "the window closed":
                    window.Close();
                    break;
                case "the window hidden":
                    window.Hide();
                    break;
                default:
                    var connection = shell.Services.Connection;
                    connection.ApplyProfile(connection.Primary!.Profile, null);
                    break;
            }

            await Layouts.SettleAsync(window);
            await shell.WhenIdleAsync();
            await editor.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            if (editor.IsPickerOpen)
            {
                found.Add($"{route}: the list stays open");
            }

            if (shell.Services.Actions.LastResult is { Message: var message } && message.Contains("tag", StringComparison.Ordinal))
            {
                found.Add($"{route}: something was sent: {message}");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Enter_and_Esc_belong_to_an_input_method_while_it_composes()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            await OpenAsync(window, shell, "pullrequests", "select-pull-request:4821", "tags:exp");
            var editor = Editor(window);
            var presenter = ((TextBox)window.FocusManager!.GetFocusedElement()!).GetVisualDescendants().OfType<TextPresenter>().Single();
            presenter.PreeditText = "か";

            await PressAsync(window, shell, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);
            await PressAsync(window, shell, Key.Escape, RawInputModifiers.None, PhysicalKey.Escape);

            if (!editor.IsPickerOpen || editor.TickedText is not null)
            {
                found.Add($"open: {editor.IsPickerOpen}, ticked: '{editor.TickedText}'");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_focused_remove_button_keeps_the_focus_through_a_refresh()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            await OpenAsync(window, shell, "pullrequests", "select-pull-request:4821");
            var remove = View(window).GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Remove the tag Backend");
            remove.Focus(NavigationMethod.Tab);

            await PressAsync(window, shell, Key.F5, RawInputModifiers.None, PhysicalKey.F5);

            if (!ReferenceEquals(remove, window.FocusManager!.GetFocusedElement()))
            {
                found.Add($"the focus moved: {Keys.Describe(window.FocusManager.GetFocusedElement())}");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_profile_applied_moves_the_priority_label_s_protection_at_once()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            await OpenAsync(window, shell, "pullrequests", "select-pull-request:4821");
            var connection = shell.Services.Connection;
            var profile = connection.Primary!.Profile;
            connection.ApplyProfile(profile with { MergeQueue = profile.MergeQueue! with { PriorityLabel = "Backend" } }, null);
            await Layouts.SettleAsync(window);
            await OpenAsync(window, shell, "pullrequests", "select-pull-request:4821");

            var chips = Editor(window).Chips;
            if (chips.Single(c => c.Name == "Backend").CanRemove || !chips.Single(c => c.Name == "Frontend").CanRemove)
            {
                found.Add(string.Join(", ", chips.Select(c => $"{c.Name} {c.CanRemove}")));
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    [Test]
    [Arguments("pullrequest")]
    [Arguments("workitem")]
    public async Task An_open_list_in_a_side_tab_survives_the_tab_reading_its_item_again(string kind)
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, found) =>
        {
            var tab = shell.OpenBeside(new ItemRef(kind, kind == "workitem" ? "4101" : "4821"))!;
            await shell.WhenIdleAsync();
            await tab.WhenIdleAsync();
            await Layouts.SettleAsync(window);
            var editor = tab.Content is WorkItemDetailViewModel work ? work.TagEditing : ((PullRequestDetailViewModel)tab.Content).TagEditing;
            editor.Open("Experiment");
            await editor.Loading;
            await Layouts.SettleAsync(window);
            await PressAsync(window, shell, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);

            tab.ReloadItem();
            await tab.WhenIdleAsync();
            await Layouts.SettleAsync(window);

            if (!editor.IsPickerOpen || editor.TickedText != "Adds on closing: Experiment")
            {
                found.Add($"open: {editor.IsPickerOpen}, ticked: '{editor.TickedText}'");
            }
        });

        await Assert.That(string.Join('\n', problems)).IsEqualTo(string.Empty);
    }

    private static async Task<TagEditor> TickExportAsync(Window window, MainWindowViewModel shell)
    {
        await OpenAsync(window, shell, "pullrequests", "select-pull-request:4821", "tags:exp");

        // The project's tags may still be on their way; the rows are filled anew when they land.
        var editor = Editor(window);
        await editor.WhenIdleAsync();
        await Layouts.SettleAsync(window);
        await PressAsync(window, shell, Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown);
        await PressAsync(window, shell, Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);
        await Assert.That(editor.TickedText).IsEqualTo("Adds on closing: Export");
        return editor;
    }

    private static async Task ClickAsync(Window window, MainWindowViewModel shell, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        await Layouts.SettleAsync(window);
        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
    }

    private static TagEditorView View(Window window) =>
        window.GetVisualDescendants().OfType<TagEditorView>().Single(v => v.IsEffectivelyVisible);

    private static TagEditor Editor(Window window) => (TagEditor)View(window).DataContext!;

    private static async Task OpenAsync(Window window, MainWindowViewModel shell, string page, params string[] actions)
    {
        shell.NavigateTo(page);
        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
        foreach (var action in actions)
        {
            shell.StartAction(action);
            await shell.WhenIdleAsync();
            await TagsReadAsync(window);
            await Layouts.SettleAsync(window);
        }
    }

    private static async Task PressAsync(Window window, MainWindowViewModel shell, Key key, RawInputModifiers modifiers, PhysicalKey physical)
    {
        window.KeyPress(key, modifiers, physical, null);
        window.KeyRelease(key, modifiers, physical, null);
        await Layouts.SettleAsync(window);
        await shell.WhenIdleAsync();
        await TagsReadAsync(window);
        await Layouts.SettleAsync(window);
    }

    // The picker reads the project's tags beside the shell's own work: a key pressed before they are in ticks nothing.
    private static async Task TagsReadAsync(Window window)
    {
        foreach (var editor in window.GetVisualDescendants().OfType<TagEditorView>().Select(v => v.DataContext).OfType<TagEditor>().ToList())
        {
            await editor.Loading;
        }
    }
}
