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

                if (form.Rows.Any(r => r.Value != (r.Original!.Value ?? string.Empty) || r.Name != r.Original.Name))
                {
                    found.Add("a box wrote its value into another row");
                }
            },
            before: fixtures => fixtures.Capture.MapBody = (uri, text) =>
            {
                if (!uri.Contains("/variablegroups/21?", StringComparison.Ordinal))
                {
                    return text;
                }

                var group = JsonNode.Parse(text)!;
                group["variables"] = new JsonObject(Enumerable.Range(0, Count).Select(i => KeyValuePair.Create<string, JsonNode?>(
                    $"Name.{i:0000}", new JsonObject { ["value"] = i % 3 == 0 ? $"one\r\ntwo {i}" : i % 3 == 1 ? $"a\nb {i} " : $"{i}" })));
                return group.ToJsonString();
            },
            startPage: PipelinesFeature.PageKey);

        await Assert.That(problems).IsEmpty();
        await Assert.That(checks).IsEqualTo(7);
    }

    [Test]
    public async Task Every_step_is_whole_in_the_narrowest_window()
    {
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
            },
            startPage: PipelinesFeature.PageKey,
            width: 900);

        await Assert.That(problems.Take(10)).IsEmpty();
        await Assert.That(checks).IsGreaterThan(60);
    }
}
