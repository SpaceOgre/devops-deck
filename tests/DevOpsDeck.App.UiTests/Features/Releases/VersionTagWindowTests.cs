using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.UiTests.Features.Releases;

/// <summary>
/// The dialog of a new version in the window: all it says is read without scrolling, no key alone creates the tag, and
/// choosing a commit keeps the keyboard's place.
/// </summary>
public class VersionTagWindowTests
{
    [Test]
    public async Task No_key_alone_creates_a_tag_and_the_list_of_commits_gives_the_focus_back()
    {
        var found = await ShellWindow.RunAsync(
            async (window, shell, test, wrong) =>
            {
                var actions = shell.Services.Actions;
                var picked = shell.StartAction("select-version:v2.9.0") && shell.StartAction("tag-version");
                Check(picked, "the dialog opens");
                var form = (VersionTagForm)(await actions.WhenConfirmingAsync()).Form!;
                await form.WhenCheckedAsync();
                await form.WhenCheckedAsync();
                await Layouts.SettleAsync(window);

                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                foreach (var scroll in dialog.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.GetVisualDescendants().OfType<TagFormView>().Any()))
                {
                    Check(scroll.Extent.Height <= scroll.Viewport.Height + 0.5, $"all is seen without scrolling: {scroll.Extent.Height} in {scroll.Viewport.Height}");
                }

                // Enter in every box and on the button itself: nothing is sent, and the dialog stays.
                form.Fill("version:v2.9.1");
                await form.WhenCheckedAsync();
                await Layouts.SettleAsync(window);
                Check(actions.CanConfirm, $"it could be created: {form.Problem}");
                Control[] stops =
                [
                    .. dialog.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled),
                    dialog.GetVisualDescendants().OfType<Button>().Single(b => b is { Name: "PART_Primary" or "PART_Danger", IsEffectivelyVisible: true }),
                ];
                Check(stops.Length >= 4, $"the branch, the version, the message and the button, not {stops.Length}");
                foreach (var stop in stops)
                {
                    stop.Focus(NavigationMethod.Tab);
                    Keys.Press(window, Key.Enter, RawInputModifiers.None);
                    await Layouts.SettleAsync(window);
                    Check(actions.PendingForm == form && !actions.IsSending, $"Enter on {Keys.Describe(stop)} sends nothing");
                }

                // The list: its box has the focus, an arrow and Enter take a commit, and the focus is on its button again.
                var view = dialog.GetVisualDescendants().OfType<TagFormView>().Single();
                var button = view.FindControl<Button>("CommitButton")!;
                button.Focus(NavigationMethod.Tab);
                Keys.Press(window, Key.Space, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => window.FocusManager?.GetFocusedElement() is TextBox { Name: "SearchBox" });
                Keys.Press(window, Key.Down, RawInputModifiers.None);
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => button.IsFocused);
                Check(form.Commit is { IsOpen: false, IsNewest: false }, "the second commit was taken");

                // Esc closes the list first, then the dialog.
                Keys.Press(window, Key.Space, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => form.Commit.IsOpen);
                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => button.IsFocused);
                Check(!form.Commit.IsOpen && actions.PendingForm == form, "Esc goes back to the fields");
                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.UntilAsync(window, () => actions.Pending is null);

                void Check(bool holds, string rule)
                {
                    if (!holds)
                    {
                        wrong.Add(rule);
                    }
                }
            },
            startPage: "releases");
        await Assert.That(found).IsEmpty();
    }

    [Test]
    public async Task After_a_refused_message_the_box_has_the_focus_and_no_enter_sends_without_it()
    {
        var writes = 0;
        var found = await ShellWindow.RunAsync(
            async (window, shell, test, wrong) =>
            {
                var actions = shell.Services.Actions;
                shell.StartAction("select-version:v2.9.0");
                shell.StartAction("tag-version");
                var form = (VersionTagForm)(await actions.WhenConfirmingAsync()).Form!;
                await form.WhenCheckedAsync();
                await form.WhenCheckedAsync();
                actions.Confirm();
                await Layouts.UntilAsync(window, () => form.OffersWithoutMessage && actions.PendingForm == form && !actions.IsSending);
                await Layouts.SettleAsync(window);
                Check(writes == 1, $"the message was refused once, not {writes} times");

                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                var focused = window.FocusManager?.GetFocusedElement();
                Check(focused is TextBox { AcceptsReturn: true }, $"the message has the focus, not {Keys.Describe(focused as Control)}");

                // Enter on each button that sends, also a held one.
                var plain = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "WithoutMessageButton");
                var primary = dialog.GetVisualDescendants().OfType<Button>().Single(b => b is { Name: "PART_Primary" or "PART_Danger", IsEffectivelyVisible: true });
                Check(plain.IsEffectivelyEnabled, "it can be created without the message");
                foreach (var button in new[] { plain, primary })
                {
                    button.Focus(NavigationMethod.Tab);
                    for (var i = 0; i < 3; i++)
                    {
                        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    }

                    window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    await Layouts.SettleAsync(window);
                    Check(writes == 1 && actions.PendingForm == form && !actions.IsSending, $"Enter on {button.Name} sends nothing");
                }

                Check(form.Message == "Version 2.9.0", "the message is as it was");
                actions.Cancel();

                void Check(bool holds, string rule)
                {
                    if (!holds)
                    {
                        wrong.Add(rule);
                    }
                }
            },
            before: f =>
            {
                f.Capture.Status = (method, uri) =>
                {
                    if (method != "POST" || !uri.Contains("/annotatedtags", StringComparison.Ordinal))
                    {
                        return null;
                    }

                    writes++;
                    return HttpStatusCode.Forbidden;
                };
                f.Capture.AtOnce = uri => uri.Contains("filter=tags%2Fv2.9.0&", StringComparison.Ordinal) ? """{"count":0,"value":[]}""" : null;
            },
            startPage: "releases");
        await Assert.That(found).IsEmpty();
    }

    [Test]
    public async Task A_double_click_on_use_never_creates_the_tag_and_a_click_after_it_does()
    {
        // The time between two presses is the test's own; Avalonia counts the clicks by the machine's.
        var clock = new FakeTimeProvider();
        var found = await ShellWindow.RunAsync(
            async (window, shell, test, wrong) =>
            {
                CarefulPress.Clock = clock;
                window.Closed += (_, _) => CarefulPress.Clock = TimeProvider.System;
                var actions = shell.Services.Actions;
                shell.StartAction("select-version:v2.9.0");
                shell.StartAction("tag-version");
                var form = (VersionTagForm)(await actions.WhenConfirmingAsync()).Form!;
                form.Fill("version:v2.9.1");
                await form.WhenCheckedAsync();
                await form.WhenCheckedAsync();
                form.Fill("commits");

                // Low enough that the dialog fills it either way: Use and Create are in the same place then.
                window.Height = 480;
                await Layouts.SettleAsync(window);
                var dialog = window.GetVisualDescendants().OfType<ConfirmDialog>().Single(d => d.IsEffectivelyVisible);
                Button Primary() => dialog.GetVisualDescendants().OfType<Button>().Single(b => b is { Name: "PART_Primary" or "PART_Danger", IsEffectivelyVisible: true });
                Point Middle() => Boxes.Of(Primary(), window).Center;

                // A real double click, the second half where the first was or a few pixels beside: the first uses the commit,
                // the second lands on Create.
                foreach (var (first, beside) in new[] { (new Point(0, 0), new Point(0, 0)), (new Point(-30, 0), new Point(5, 3)) })
                {
                    OpenList();
                    var at = Middle() + first;
                    Press(at);
                    Release(at);
                    Layouts.Settle(window);
                    Check(!form.Commit.IsOpen && Says("Create"), $"it is Create after the first half: {Primary().Content}");
                    Check(Boxes.Of(Primary(), window).Contains(at + beside), "in the same place");
                    Press(at + beside);
                    Release(at + beside);
                    Layouts.Settle(window);
                    Check(NotSent(), $"the second half {beside} creates nothing");
                }

                // The second half counts for nothing by itself too, however long the button has been Create.
                clock.Advance(TimeSpan.FromMinutes(1));
                var second = new PointerPressedEventArgs(
                    Primary(), new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true), window, Middle(), 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, clickCount: 2);
                Primary().RaiseEvent(second);
                Check(second.Handled && !Primary().IsPressed, "the second half does not press the button");

                // A press that began while it said Use counts for nothing either, let go on Create much later.
                OpenList();
                Press(Middle() - new Point(20, 0));
                Check(Primary().IsPressed, "Use is pressed");
                form.Commit.UseCommand.Execute(null);
                clock.Advance(TimeSpan.FromMinutes(1));
                Layouts.Settle(window);
                Release(Middle());
                Layouts.Settle(window);
                Check(!form.Commit.IsOpen && NotSent(), "a press that began on Use creates nothing");

                // One click, made on Create, does create it.
                await form.WhenCheckedAsync();
                Layouts.Settle(window);
                Check(actions.CanConfirm, $"it can be created: {form.Problem}");
                var create = Middle() + new Point(20, 5);
                Press(create);
                Release(create);
                await Layouts.UntilAsync(window, () => actions.PendingForm is null || actions.IsSending);

                void OpenList()
                {
                    form.Fill("commits");
                    Layouts.Settle(window);
                    clock.Advance(TimeSpan.FromMinutes(1));
                    Check(Says("Use "), $"the button uses the commit: {Primary().Content}");
                }

                bool Says(string start) => Primary().Content?.ToString()?.StartsWith(start, StringComparison.Ordinal) == true;
                bool NotSent() => actions.PendingForm == form && !actions.IsSending;
                void Press(Point point) => window.MouseDown(point, MouseButton.Left);
                void Release(Point point) => window.MouseUp(point, MouseButton.Left);
                void Check(bool holds, string rule)
                {
                    if (!holds)
                    {
                        wrong.Add(rule);
                    }
                }
            },
            startPage: "releases");
        await Assert.That(found).IsEmpty();
    }
}
