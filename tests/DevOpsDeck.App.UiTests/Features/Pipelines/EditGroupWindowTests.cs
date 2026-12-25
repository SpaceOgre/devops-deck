using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.Pipelines;

/// <summary>
/// The Edit dialog of a variable group in the app's window: its boxes change no value by themselves, a text with line breaks is
/// pasted whole, a new row gets the keyboard, and everything is whole in the narrowest window.
/// </summary>
public sealed class EditGroupWindowTests
{
    private static EditGroupForm Form(TestServices test) => (EditGroupForm)test.Services.Actions.PendingForm!;

    private static TextBox Box(Window window, EditGroupRow row, string name = "ValueBox") =>
        window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == name && ReferenceEquals(b.DataContext, row) && b.IsEffectivelyVisible);

    [Test]
    public async Task Values_are_typed_pasted_and_left_exactly()
    {
        const string Pasted = "-----BEGIN-----\r\nline two\r\n\r\n end \r\n";
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; focus on {Keys.Describe(window.FocusManager?.GetFocusedElement())}");
                    }
                }

                shell.StartAction("view:library");
                await shell.WhenIdleAsync();
                shell.StartAction("select-group:21");
                Keys.Press(window, Key.E, RawInputModifiers.Shift);
                await test.Services.DialogOpening;
                await Layouts.UntilAsync(window, () => test.Services.Actions.PendingForm is EditGroupForm);
                await Layouts.SettleAsync(window);
                var form = Form(test);
                Check(form.Edits.Count == 0, "the boxes change nothing when they are made");

                // Through every box by keyboard: nothing is changed by the focus alone.
                for (var i = 0; i < 40; i++)
                {
                    Keys.Press(window, Key.Tab, RawInputModifiers.None);
                }

                await Layouts.SettleAsync(window);
                Check(form.Edits.Count == 0, "walking through the boxes changes nothing");

                // Pasted into a box of one line.
                var level = form.Rows.Single(r => r.Name == "Log.Level");
                var box = Box(window, level);
                box.Focus(NavigationMethod.Tab);
                box.SelectAll();
                await window.Clipboard!.SetTextAsync(Pasted);
                Keys.Press(window, Key.V, RawInputModifiers.Control);
                await Layouts.UntilAsync(window, () => level.Value.Length > 11);
                await Layouts.SettleAsync(window);
                Check(level.Value == Pasted, $"a text with line breaks is pasted whole: {System.Text.Json.JsonSerializer.Serialize(level.Value, System.Text.Json.JsonSerializerOptions.Web)}");
                Check(Box(window, level).Text == Pasted && Box(window, level).AcceptsReturn, "and the box shows it");

                // Enter in a value with line breaks writes the value's own kind.
                var banner = form.Rows.Single(r => r.Name == "Startup.Banner");
                Box(window, banner).Focus(NavigationMethod.Tab);
                Box(window, banner).CaretIndex = "Orders API".Length;
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                Check(banner.Value == "Orders API\n\n  staging ", "Enter writes a line break as the value has them");

                // A new secret: its name has the keyboard, its value shows as dots and is not copied.
                form.AddSecretCommand.Execute(null);
                await Layouts.SettleAsync(window);
                var secret = form.Rows[^1];
                Check(window.FocusManager?.GetFocusedElement() is TextBox { Name: "NameBox" } name && ReferenceEquals(name.DataContext, secret), "a new row's name has the keyboard");
                window.KeyTextInput("Api.Key");
                Keys.Press(window, Key.Tab, RawInputModifiers.None);
                window.KeyTextInput("typed");
                await Layouts.SettleAsync(window);
                var hidden = Box(window, secret);
                hidden.SelectAll();
                Keys.Press(window, Key.C, RawInputModifiers.Control);
                await Layouts.SettleAsync(window);
                Check((secret.Name, secret.Value) == ("Api.Key", "typed") && hidden is { PasswordChar: not '\0', CanCopy: false }, "a secret is typed behind dots");
                Check(await window.Clipboard!.TryGetTextAsync() == Pasted, "and is not copied");

                // Enter in a box of one line goes to the review, which has the values and not the secret.
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                var shown = string.Join('\n', window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text));
                Check(form.IsReviewing && shown.Contains("-----BEGIN-----␍↵", StringComparison.Ordinal) && !shown.Contains("typed", StringComparison.Ordinal), "the review shows the line breaks and no secret");
            },
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(9);
    }

    [Test]
    public async Task Scrolling_through_a_long_group_changes_no_value()
    {
        const int Count = 600;
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                shell.StartAction("view:library");
                await shell.WhenIdleAsync();
                shell.StartAction("select-group:21");
                shell.StartAction("edit");
                await test.Services.DialogOpening;
                await Layouts.UntilAsync(window, () => test.Services.Actions.PendingForm is EditGroupForm);
                await Layouts.SettleAsync(window);
                var form = Form(test);
                var list = window.GetVisualDescendants().OfType<ItemsControl>().Single(l => l.Name == "RowList");
                var drawn = list.GetRealizedContainers().Count();
                form.Rows[3].MakeSecretCommand.Execute(null);
                foreach (var index in new[] { 0, 150, 300, 450, Count - 1, 200, 0 })
                {
                    list.ScrollIntoView(index);
                    await Layouts.SettleAsync(window);
                    drawn = Math.Max(drawn, list.GetRealizedContainers().Count());
                    checks++;
                }

                if (form.Rows.Count != Count || drawn >= 200)
                {
                    found.Add($"{form.Rows.Count} rows, {drawn} drawn");
                }

                if (form.Edits is not { Count: 1, Variables: [VariableEdit.Change { MakesSecret: true, NewValue: null, NewName: null }] })
                {
                    found.Add($"scrolling left {form.Edits.Count} edits");
                }

                if (form.Rows.Any(r => r.Value != (r.IsSecret ? string.Empty : r.Original!.Value) || r.Name != r.Original!.Name))
                {
                    found.Add("a box wrote its value into another row");
                }
            },
            before: Long(Count),
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(7);
    }

    // Group 21 with that many variables.
    private static Action<DefaultFixtures> Long(int count) => fixtures => fixtures.Capture.MapBody = (uri, text) =>
    {
        if (!uri.Contains("/variablegroups/21?", StringComparison.Ordinal))
        {
            return text;
        }

        var group = JsonNode.Parse(text)!;
        group["variables"] = new JsonObject(Enumerable.Range(0, count).Select(i => KeyValuePair.Create<string, JsonNode?>(
            $"Name.{i:0000}", new JsonObject { ["value"] = i % 3 == 0 ? $"one\r\ntwo {i}" : i % 3 == 1 ? $"a\nb {i} " : $"{i}" })));
        return group.ToJsonString();
    };

    [Test]
    public async Task Every_variable_is_reached_by_keyboard_and_the_keyboard_is_never_lost()
    {
        const int Count = 40;
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                Control? Focused() => window.FocusManager?.GetFocusedElement() as Control;
                bool IsOn(EditGroupRow row, string name) => Focused() is TextBox box && box.Name == name && ReferenceEquals(box.DataContext, row);
                void Check(bool holds, string what)
                {
                    checks++;
                    if (!holds)
                    {
                        found.Add($"{what}; focus on {Keys.Describe(Focused())}, row {(Focused()?.DataContext as EditGroupRow)?.Name}");
                    }
                }

                shell.StartAction("view:library");
                await shell.WhenIdleAsync();
                shell.StartAction("select-group:21");
                shell.StartAction("edit");
                await test.Services.DialogOpening;
                await Layouts.UntilAsync(window, () => test.Services.Actions.PendingForm is EditGroupForm);
                await Layouts.SettleAsync(window);
                var form = Form(test);
                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                var description = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "DescriptionBox");
                var list = window.GetVisualDescendants().OfType<ItemsControl>().Single(l => l.Name == "RowList");

                // There and back: every name box in order, each in view.
                foreach (var (modifiers, rows, end) in new[]
                {
                    (RawInputModifiers.None, form.Rows.ToList(), "AddVariableButton"),
                    (RawInputModifiers.Shift, form.Rows.Reverse().ToList(), "DescriptionBox"),
                })
                {
                    List<EditGroupRow> reached = [];
                    if (modifiers == RawInputModifiers.None)
                    {
                        description.Focus(NavigationMethod.Tab);
                    }

                    for (var i = 0; i < Count * 5; i++)
                    {
                        Keys.Press(window, Key.Tab, modifiers);
                        if (Focused() is not { } on || on.Name == end)
                        {
                            break;
                        }

                        if (on is TextBox { Name: "NameBox", DataContext: EditGroupRow row })
                        {
                            reached.Add(row);
                            await Layouts.SettleAsync(window);
                            if (Boxes.Visible(on, dialog).Height < on.Bounds.Height - 0.5)
                            {
                                found.Add($"{row.Name} is not in view with {modifiers}");
                            }
                        }
                    }

                    Check(reached.SequenceEqual(rows), $"{modifiers}: {reached.Count} of {Count} rows, last {reached.LastOrDefault()?.Name}");
                    Check(Focused()?.Name == end, $"{modifiers}: {end} comes after the rows");
                }

                // Scrolled away and typed on; Tab goes on from there.
                Box(window, form.Rows[2]).Focus(NavigationMethod.Tab);
                list.ScrollIntoView(Count - 1);
                await Layouts.SettleAsync(window);
                Check(IsOn(form.Rows[2], "ValueBox"), "a row that is scrolled away keeps the keyboard");
                Keys.Press(window, Key.End, RawInputModifiers.Control);
                window.KeyTextInput("7");
                Check(form.Rows[2].Value == "27", $"and what is typed is its value: {form.Rows[2].Value}");
                Keys.Press(window, Key.Tab, RawInputModifiers.Shift);
                await Layouts.SettleAsync(window);
                Check(IsOn(form.Rows[2], "NameBox") && Boxes.Visible(Focused()!, dialog).Height > 1, "Tab goes on from it, in view");

                // "Make secret" goes when it is pressed; the row's value is next.
                Box(window, form.Rows[5]).Focus(NavigationMethod.Tab);
                Keys.Press(window, Key.Tab, RawInputModifiers.None);
                Keys.Press(window, Key.Space, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                Check(form.Rows[5].IsSecret && IsOn(form.Rows[5], "ValueBox"), "a row made secret keeps the keyboard");
                window.KeyTextInput("n");
                window.KeyTextInput("ew");
                Check(form.Rows[5].Value == "new", "what is typed replaces the hidden value");

                form.Rows[8].Value = "typed first";
                form.Rows[8].MakeSecretCommand.Execute(null);
                await Layouts.SettleAsync(window);
                list.ScrollIntoView(8);
                await Layouts.SettleAsync(window);
                Box(window, form.Rows[8]).Focus(NavigationMethod.Pointer);
                Box(window, form.Rows[8]).ClearSelection();
                Box(window, form.Rows[8]).CaretIndex = 5;
                window.KeyTextInput("n");
                window.KeyTextInput("ew");
                Check(form.Rows[8].Value == "new", "also one that was typed before it was hidden");

                // Two new rows, removed one after the other.
                form.AddVariableCommand.Execute(null);
                form.AddVariableCommand.Execute(null);
                await Layouts.SettleAsync(window);
                var (first, second) = (form.Rows[^2], form.Rows[^1]);
                first.RemoveOrUndoCommand.Execute(null);
                await Layouts.SettleAsync(window);
                Check(IsOn(second, "NameBox"), "after a new row is removed the next one has the keyboard");
                second.RemoveOrUndoCommand.Execute(null);
                await Layouts.SettleAsync(window);
                Check(form.Rows.Count == Count && IsOn(form.Rows[^1], "NameBox"), "after the last one, the one before it");
            },
            before: Long(Count),
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(12);
    }

    [Test]
    public async Task Every_step_is_whole_in_the_narrowest_window()
    {
        var isUnlike = false;
        var checks = 0;
        var problems = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                async Task LookAsync(string step)
                {
                    await Layouts.SettleAsync(window);
                    var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                    foreach (var part in dialog.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Button or TextBox or Badge && c.IsEffectivelyVisible && c.FindAncestorOfType<TextBox>() is null))
                    {
                        checks++;
                        var bounds = Boxes.Of(part, dialog);
                        if (bounds.Left < -0.5 || bounds.Right > dialog.Bounds.Width + 0.5 || Boxes.Visible(part, dialog).Width < bounds.Width - 0.5)
                        {
                            found.Add($"{step}: {part.GetType().Name} {(part as TextBlock)?.Text} at {bounds} is cut");
                        }
                    }
                }

                shell.StartAction("view:library");
                await shell.WhenIdleAsync();
                shell.StartAction("select-group:4");
                shell.StartAction("edit");
                await test.Services.DialogOpening;
                await Layouts.UntilAsync(window, () => test.Services.Actions.PendingForm is EditGroupForm);
                var form = Form(test);
                foreach (var fill in new[] { "set:Region=south", $"set:Company.Name={new string('w', 200)} x", "make-secret:Notify.Channel", "add:Added=1", "remove:Artifacts.Retention" })
                {
                    form.Fill(fill);
                }

                await LookAsync("the fields");
                form.Fill("review");
                await LookAsync("the review");
                form.Fill("look");
                await form.WhenCheckedAsync();
                await LookAsync("somebody else's change");
                if (!form.IsShowingTheirs || form.Clashes.Count != 1)
                {
                    found.Add("the third step is not somebody else's change");
                }

                // Saved, but not as it was sent: the dialog stays with the list.
                test.Services.Actions.Cancel();
                await test.Services.Actions.LastRun;
                shell.StartAction("select-group:21");
                shell.StartAction("edit");
                await test.Services.DialogOpening;
                await Layouts.UntilAsync(window, () => test.Services.Actions.PendingForm is EditGroupForm);
                form = Form(test);
                form.Fill($"set:Log.Level={new string('w', 200)} x");
                form.Fill("review");
                isUnlike = true;
                test.Services.Actions.Confirm();
                await Layouts.UntilAsync(window, () => test.Services.Actions.PendingForm is EditGroupForm { IsShowingLeft: true });
                await LookAsync("what was sent");
                var words = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
                if (!words.Contains("What you sent") || !words.Contains("Information") || !words.Contains("Log.Level"))
                {
                    found.Add("the list of what was sent is not shown");
                }
            },
            before: fixtures => fixtures.Capture.MapBody = (uri, text) =>
                isUnlike && uri.Contains("/variablegroups/21?", StringComparison.Ordinal) && uri.Contains("/fabrikam-sample/_apis", StringComparison.Ordinal) ? """{"id":21}""" : text,
            startPage: PipelinesFeature.PageKey,
            width: 900);

        await Assert.That(problems.Take(10)).IsEmpty();
        await Assert.That(checks).IsGreaterThan(60);
    }
}
