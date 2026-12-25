using System.Net;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.WorkItems;

/// <summary>
/// Edit in the real window: Shift+E and the title's focus, what Esc closes, that drawing a text changes nothing in it, and
/// the form, its review and someone else's change inside the window from wide to narrow and at the minimum height.
/// </summary>
public class EditWorkItemWindowTests
{
    // What a text box could change by itself: both line endings, a tab, a space that does not break, a trailing blank line.
    private const string Odd = "One\r\nTwo\twith a tab\r\n\r\nThree\u00A0and four  \r\n- five\r\n";

    private static readonly string[] _open = ["view:sprints", "scope:everyone", "select-work-item:4101", "focus:list"];

    [Test]
    public async Task Shift_E_opens_it_on_the_title_and_drawing_the_texts_changes_nothing()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, _open);
            Keys.Press(window, Key.E, RawInputModifiers.Shift);
            await SettleAsync(window, shell);
            if (shell.Services.Actions.PendingForm is not EditWorkItemForm form)
            {
                found.Add($"Shift+E opened nothing; focus on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                return;
            }

            if (window.FocusManager?.GetFocusedElement() is not TextBox { Name: "TitleBox" })
            {
                found.Add($"The title is not focused: {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
            }

            // Every text drawn, focused, previewed and back.
            foreach (var box in window.GetVisualDescendants().OfType<EditWorkItemFormView>().Single().GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible).ToList())
            {
                box.Focus(NavigationMethod.Tab);
                await SettleAsync(window, shell);
            }

            foreach (var text in form.Texts)
            {
                text.IsPreviewing = true;
                await SettleAsync(window, shell);
                text.IsPreviewing = false;
                await SettleAsync(window, shell);
            }

            if (form.Changes.Count != 0)
            {
                found.Add($"Drawing changed {string.Join(", ", form.Changes.Fields)}");
            }

            // Esc closes the tag picker first, then the form.
            form.Tags.Open();
            await SettleAsync(window, shell);
            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await SettleAsync(window, shell);
            if (form.Tags.IsPickerOpen || shell.Services.Actions.PendingForm != form)
            {
                found.Add("Esc did not close the tag picker alone");
            }

            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await SettleAsync(window, shell);
            if (shell.Services.Actions.Pending is not null)
            {
                found.Add("Esc did not close the form");
            }
        }, fixtures => fixtures.Capture.MapBody = (uri, body) => WithItem(uri, body, item => item["fields"]!["System.Description"] = Odd));

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    [Arguments(900d)]
    [Arguments(0d)]
    public async Task The_form_its_review_and_their_change_stay_in_the_window_from_wide_to_narrow(double height)
    {
        DefaultFixtures? over = null;
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, [.. _open, "edit", "title:A story with a long title that has to wrap or scroll in a narrow window"]);
            await SweepAsync(window, height, "the form", found);
            await StartAsync(window, shell, ["description:One\\nTwo\\nThree", "review", "show"]);
            await SweepAsync(window, height, "the review", found);

            over!.Capture.MapBody = (uri, body) => WithItem(uri, body, item =>
            {
                item["rev"] = 10;
                item["fields"]!["System.Title"] = "The title someone else gave it, which is a long one too";
                item["fields"]!["System.Description"] = "Their text";
            });
            over.Capture.Status = (method, _) => method == "PATCH" ? HttpStatusCode.Conflict : null;
            await StartAsync(window, shell, ["check", "show-theirs"]);
            if (shell.Services.Actions.PendingForm is not EditWorkItemForm { IsShowingTheirs: true, IsChoosing: true })
            {
                found.Add("their change is not shown");
            }

            await SweepAsync(window, height, "their change", found);
        }, fixtures => over = fixtures);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_refused_and_a_converted_text_stay_in_the_window_and_say_what_they_do()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            // 4110's description has much that Markdown cannot carry, its acceptance criteria nothing.
            await StartAsync(window, shell, ["view:sprints", "scope:everyone", "select-work-item:4110", "focus:list", "edit"]);
            await SweepAsync(window, 0, "two HTML texts", found);
            await StartAsync(window, shell, ["convert", "convert"]);
            var shown = window.GetVisualDescendants().OfType<EditWorkItemFormView>().Single().GetVisualDescendants().OfType<AttentionBox>()
                .Where(b => b.IsEffectivelyVisible).Select(b => b.Title ?? string.Empty).ToList();
            if (shown.Count(t => t.Contains("cannot become Markdown here", StringComparison.Ordinal)) != 1
                || shown.Count(t => t.Contains("Saving turns it into Markdown for good", StringComparison.Ordinal)) != 1)
            {
                found.Add($"expected one refusal and one warning, got {string.Join(" / ", shown)}");
            }

            await SweepAsync(window, 0, "a refused and a converted text", found);
            await StartAsync(window, shell, ["preview"]);
            await SweepAsync(window, 0, "the preview", found);
            await StartAsync(window, shell, ["review"]);
            await SweepAsync(window, 0, "the review", found);
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Esc_closes_an_open_list_alone_and_the_scroll_bar_covers_no_field()
    {
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, [.. _open, "edit"]);
            var form = shell.Services.Actions.PendingForm;
            var view = window.GetVisualDescendants().OfType<EditWorkItemFormView>().Single();
            var lists = view.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.TemplatedParent is null && c is ComboBox or SearchPicker).ToList();
            if (lists.OfType<ComboBox>().Count() != 2 || lists.OfType<SearchPicker>().Count() != 1)
            {
                found.Add($"expected Assigned to, State and Parent, got {string.Join(", ", lists.Select(Keys.Describe))}");
            }

            foreach (var list in lists)
            {
                static bool IsOpen(Control control) => control is ComboBox { IsDropDownOpen: true } or SearchPicker { IsDropDownOpen: true };
                (list is SearchPicker ? list.GetVisualDescendants().OfType<TextBox>().First() : list).Focus(NavigationMethod.Tab);
                list.SetCurrentValue(list is ComboBox ? ComboBox.IsDropDownOpenProperty : SearchPicker.IsDropDownOpenProperty, true);
                await SettleAsync(window, shell);
                if (!IsOpen(list))
                {
                    found.Add($"{Keys.Describe(list)} did not open");
                }

                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await SettleAsync(window, shell);
                if (IsOpen(list) || form is null || shell.Services.Actions.PendingForm != form)
                {
                    found.Add($"Esc on the open {Keys.Describe(list)} did not close it alone");
                    return;
                }
            }

            foreach (var width in new[] { LayoutWidths.Token("Size.Window.MinWidth"), 1000, 1440 })
            {
                window.Width = width;
                window.Height = LayoutWidths.Token("Size.Window.MinHeight");
                await Layouts.SettleAsync(window);
                var bar = view.GetVisualAncestors().OfType<ScrollViewer>().First().GetVisualDescendants()
                    .OfType<Avalonia.Controls.Primitives.ScrollBar>().First(b => b.Orientation == Avalonia.Layout.Orientation.Vertical && !b.GetVisualAncestors().Contains(view));
                var left = bar.TranslatePoint(default, window)?.X ?? 0;
                var right = view.TranslatePoint(new Point(view.Bounds.Width, 0), window)?.X ?? 0;
                if (!bar.IsEffectivelyVisible || right > left + 0.5)
                {
                    found.Add($"at {width}: the fields end at {right}, the scroll bar (shown: {bar.IsEffectivelyVisible}) starts at {left}");
                }
            }

            Keys.Press(window, Key.Escape, RawInputModifiers.None);
            await SettleAsync(window, shell);
            if (shell.Services.Actions.Pending is not null)
            {
                found.Add("Esc without an open list did not close the form");
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Each_long_text_suggests_while_it_is_typed_in_and_the_list_goes_with_the_focus()
    {
        const string Robin = "@<5A3C1E00-0000-4000-8000-000000000002>";
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, [.. _open, "edit", "description:First", "acceptance:Second"]);
            var form = (EditWorkItemForm)shell.Services.Actions.PendingForm!;
            var boxes = window.GetVisualDescendants().OfType<EditWorkItemFormView>().Single().GetVisualDescendants().OfType<TextBox>()
                .Where(b => b.Name == "EntryBox" && b.IsEffectivelyVisible).ToList();
            var list = window.GetVisualDescendants().OfType<MentionList>().Single();
            var (description, acceptance) = (boxes[0], boxes[1]);

            await TypeAsync(acceptance, " @rob");
            Is(list.IsVisible, "typing @rob opens the list");
            var corner = list.TranslatePoint(default, window) ?? default;
            Is(corner.X >= 0 && corner.Y >= 0 && corner.X + list.Bounds.Width <= window.Bounds.Width && corner.Y + list.Bounds.Height <= window.Bounds.Height, "the list is in the window");
            await PressAsync(Key.Enter);
            Is(!list.IsVisible && acceptance.Text == "Second @Robin Sample ", $"Enter chooses, without a new line: {acceptance.Text}");
            Is(form.Texts[1].Mine == $"Second {Robin} ", $"the id is sent: {form.Texts[1].Mine}");

            await TypeAsync(description, " @no");
            Is(list.IsVisible, "the other text has the list too");
            await PressAsync(Key.Escape);
            Is(!list.IsVisible && shell.Services.Actions.PendingForm == form, "Esc closes the list alone");
            await TypeAsync(description, " #4103");
            Is(list.IsVisible, "a number opens it");
            await PressAsync(Key.Tab);
            Is(description.Text == "First @no #4103 ", $"Tab chooses the item: {description.Text}");
            Is(form.Texts[0].Mine == "First @no #4103 " && form.Texts[1].Mine == $"Second {Robin} ", "each text has its own people");

            await TypeAsync(description, "@r");
            Is(list.IsVisible, "it opens again");
            window.MouseWheel(description.TranslatePoint(new Point(4, 4), window)!.Value, new Vector(0, -1));
            await SettleAsync(window, shell);
            Is(!list.IsVisible, "scrolling the form closes it");
            await StartAsync(window, shell, ["description:First @no #4103 @r", "mention-suggest"]);
            await SettleAsync(window, shell);
            Is(list.IsVisible && description.IsFocused, "an --action opens it in a form");
            window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "TitleBox" && b.IsEffectivelyVisible).Focus();
            await SettleAsync(window, shell);
            Is(!list.IsVisible, "the list goes when the focus does");
            window.KeyTextInput(" @r");
            await SettleAsync(window, shell);
            Is(!list.IsVisible, "a title suggests nobody");

            // What the app puts in the text itself, here the same name before the chosen one, moves the one chosen.
            form.Texts[1].Images.Box!.Replace(0, 0, "@Robin Sample ");
            await SettleAsync(window, shell);
            Is(form.Texts[1].Mine == $"@Robin Sample Second {Robin} ", $"an insertion keeps who was chosen: {form.Texts[1].Mine}");
            acceptance.CaretIndex = "@Robin Sample Second @Robin Sample".Length;
            await PressAsync(Key.Back);
            Is(acceptance.Text == "@Robin Sample Second  ", $"Backspace takes the name whole: {acceptance.Text}");

            void Is(bool holds, string what)
            {
                if (!holds)
                {
                    found.Add($"Not so: {what}");
                }
            }

            async Task TypeAsync(TextBox box, string text)
            {
                box.Focus();
                box.CaretIndex = box.Text?.Length ?? 0;
                foreach (var c in text)
                {
                    window.KeyTextInput(c.ToString());
                }

                await SettleAsync(window, shell);
            }

            async Task PressAsync(Key key)
            {
                Keys.Press(window, key, RawInputModifiers.None);
                await SettleAsync(window, shell);
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task A_mention_cut_or_copied_with_the_menu_is_pasted_as_one_in_the_other_text()
    {
        const string Rosa = "@<5A3C1E00-0000-4000-8000-000000000017>";
        var problems = await ShellWindow.RunAsync(async (window, shell, _, found) =>
        {
            await StartAsync(window, shell, [.. _open, "edit", "description:First ", "acceptance:Ask @rosa", "mention-suggest", "mention-pick"]);
            var form = (EditWorkItemForm)shell.Services.Actions.PendingForm!;
            var boxes = window.GetVisualDescendants().OfType<EditWorkItemFormView>().Single().GetVisualDescendants().OfType<TextBox>()
                .Where(b => b.Name == "EntryBox" && b.IsEffectivelyVisible).ToList();
            var (description, acceptance) = (boxes[0], boxes[1]);
            Is("chosen", "First ", $"Ask {Rosa} ");

            // Shift+F10 is a menu gesture that Windows adds to the menu key; the headless platform has the key alone.
            var gestures = Application.Current!.PlatformSettings!.HotkeyConfiguration.OpenContextMenu;
            if (!gestures.Any(g => g.Key == Key.F10))
            {
                gestures.Add(new KeyGesture(Key.F10, KeyModifiers.Shift));
            }

            await MenuAsync(acceptance, 4, 17, "Cut", Key.None);
            Is("cut", "First ", "Ask  ");
            await MenuAsync(description, 6, 6, "Paste", Key.Apps);
            Is("pasted in the other text", $"First {Rosa}", "Ask  ");
            await MenuAsync(description, 6, 19, "Copy", Key.F10);
            await MenuAsync(acceptance, 4, 4, "Paste", Key.None);
            Is("copied back", $"First {Rosa}", $"Ask {Rosa} ");

            // With the keys, and a name that was not cut or copied with its person is a name.
            acceptance.Focus();
            (acceptance.SelectionStart, acceptance.SelectionEnd) = (4, 17);
            Keys.Press(window, Key.X, RawInputModifiers.Control);
            await SettleAsync(window, shell);
            Keys.Press(window, Key.V, RawInputModifiers.Control);
            await SettleAsync(window, shell);
            Is("cut and pasted with the keys", $"First {Rosa}", $"Ask {Rosa} ");
            await window.Clipboard!.SetTextAsync("or @Rosa Example");
            await MenuAsync(acceptance, 18, 18, "Paste", Key.None);
            Is("other text pasted", $"First {Rosa}", $"Ask {Rosa} or @Rosa Example");

            void Is(string what, string first, string second)
            {
                if (form.Texts[0].Mine != first || form.Texts[1].Mine != second)
                {
                    found.Add($"Not so: {what}: {form.Texts[0].Mine} / {form.Texts[1].Mine}");
                }
            }

            // Opened with the right button, the menu key or Shift+F10, which each take the focus out of the box.
            async Task MenuAsync(TextBox box, int start, int end, string item, Key key)
            {
                box.Focus();
                (box.CaretIndex, box.SelectionStart, box.SelectionEnd) = (end, start, end);
                await SettleAsync(window, shell);
                if (key == Key.None)
                {
                    var at = box.TranslatePoint(new Point(box.Bounds.Width / 2, box.Bounds.Height / 2), window)!.Value;
                    window.MouseDown(at, MouseButton.Right);
                    window.MouseUp(at, MouseButton.Right);
                    if (start == end)
                    {
                        (box.CaretIndex, box.SelectionStart, box.SelectionEnd) = (end, start, end);
                    }
                }
                else
                {
                    Keys.Press(window, key, key == Key.F10 ? RawInputModifiers.Shift : RawInputModifiers.None);
                }

                await SettleAsync(window, shell);
                if (box.ContextFlyout is not MenuFlyout { IsOpen: true } menu
                    || menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.Header as string == item) is not { } entry)
                {
                    found.Add($"Not so: {key} opens a menu with {item}: {box.ContextFlyout}");
                    return;
                }

                entry.Focus();
                await SettleAsync(window, shell);
                if (box.IsFocused)
                {
                    found.Add("Not so: the menu has the focus");
                }

                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                if (menu.IsOpen)
                {
                    entry.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    menu.Hide();
                }

                await SettleAsync(window, shell);
            }
        });

        await Assert.That(problems).IsEmpty();
    }

    private static async Task SweepAsync(MainWindow window, double height, string what, List<string> found)
    {
        var at = height > 0 ? height : LayoutWidths.Token("Size.Window.MinHeight");
        foreach (var width in LayoutWidths.NamedOnly((int)LayoutWidths.Token("Size.Window.MinWidth"), 1440))
        {
            window.Width = width;
            window.Height = at;
            await Layouts.SettleAsync(window);
            Check(window, $"{what} at {width} x {at}", found);
        }
    }

    // The dialog and its buttons inside the window, and nothing of the form wider than its place.
    private static void Check(Window window, string what, List<string> found)
    {
        if (window.GetVisualDescendants().OfType<ConfirmDialog>().FirstOrDefault(d => d.IsEffectivelyVisible) is not { } dialog)
        {
            found.Add($"{what}: no dialog shown");
            return;
        }

        var parts = dialog.GetVisualDescendants().OfType<Control>().ToList();
        foreach (var control in parts.OfType<Button>().Where(b => b.IsEffectivelyVisible && (b.Name == ConfirmDialog.PrimaryPart || b.Content is "Cancel" or "Back")).Cast<Control>()
            .Append(parts.First(c => c.Name == ConfirmDialog.TitlePart)).Append(dialog))
        {
            var origin = control.TranslatePoint(default, window) ?? default;
            if (origin.X < -0.5 || origin.Y < -0.5 || origin.X + control.Bounds.Width > window.Width + 0.5 || origin.Y + control.Bounds.Height > window.Height + 0.5)
            {
                found.Add($"{what}: {control.GetType().Name} {control.Name} leaves the window");
            }
        }

        var view = parts.OfType<EditWorkItemFormView>().Single();
        foreach (var control in view.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBox or ComboBox or SearchPicker or Button or TextBlock))
        {
            // What scrolls inside its own box may be wider than it.
            if (control.GetVisualAncestors().TakeWhile(a => a != view).Any(a => a is ScrollViewer or TextBox))
            {
                continue;
            }

            var left = control.TranslatePoint(default, view)?.X ?? 0;
            if (left < -0.5 || left + control.Bounds.Width > view.Bounds.Width + 0.5)
            {
                found.Add($"{what}: {Keys.Describe(control)} is wider than the form");
            }
        }
    }

    private static async Task StartAsync(MainWindow window, MainWindowViewModel shell, IEnumerable<string> actions)
    {
        if (shell.CurrentPage?.GetType().Name != "SprintsViewModel")
        {
            shell.NavigateTo("sprints");
            await SettleAsync(window, shell);
        }

        foreach (var action in actions)
        {
            shell.StartAction(action);
            await SettleAsync(window, shell);
        }
    }

    private static async Task SettleAsync(MainWindow window, MainWindowViewModel shell)
    {
        await shell.WhenIdleAsync();
        await Layouts.SettleAsync(window);
    }

    private static string WithItem(string uri, string body, Action<JsonNode> change)
    {
        if (!uri.Contains("workitemsbatch", StringComparison.Ordinal))
        {
            return body;
        }

        var read = JsonNode.Parse(body)!;
        foreach (var item in read["value"]!.AsArray().Where(i => i!["id"]!.GetValue<int>() == 4101 && i["fields"]!["System.Title"] is not null))
        {
            change(item!);
        }

        return read.ToJsonString();
    }
}
