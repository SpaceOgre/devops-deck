using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DevOpsDeck.App.Features.MyWork;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.WorkItems;

/// <summary>
/// The face on a comment's author line and its box of six, in the app's window: shown under the pointer or the focus only
/// (hidden it takes no pointer), arrows move in the box, Esc closes it, Enter gives or takes back.
/// </summary>
public class ReactionWindowTests
{
    [Test]
    public async Task The_face_shows_under_the_pointer_or_focus_and_its_box_is_worked_with_the_keys()
    {
        var found = await ShellWindow.RunAsync(
            async (window, shell, test, found) =>
            {
                var panel = ((MyWorkViewModel)shell.CurrentPage!).WorkItems!;
                var detail = panel.Detail;
                detail.Selection.SelectRow(panel.VisibleRows().Single(r => r.Id == 4101));
                await detail.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                var view = window.GetVisualDescendants().OfType<WorkItemDetailView>().Single(v => v.IsEffectivelyVisible);
                detail.SelectedTab = WorkItemTab.Discussion;
                await Layouts.SettleAsync(window);

                var block = view.GetVisualDescendants().OfType<CommentBlock>().Single(b => (b.DataContext as WorkItemCommentRow)?.Id == 205);
                var row = (WorkItemCommentRow)block.DataContext!;
                var face = block.GetVisualDescendants().OfType<ReactionFace>().Single();
                var part = face.GetVisualAncestors().OfType<Control>().First(c => c.Name == "PART_Face");
                var button = face.GetVisualDescendants().OfType<Button>().First(b => b.Name == "FaceButton");
                if (part.Opacity != 0 || part.IsHitTestVisible)
                {
                    found.Add($"Hidden face: opacity {part.Opacity}, takes the pointer {part.IsHitTestVisible}");
                }

                window.MouseMove(Boxes.Of(block, window).Center);
                await Layouts.SettleAsync(window);
                if (part.Opacity != 1 || !part.IsHitTestVisible)
                {
                    found.Add($"Under the pointer: opacity {part.Opacity}, takes the pointer {part.IsHitTestVisible}");
                }

                window.MouseMove(default);
                button.Focus(NavigationMethod.Tab);
                await Layouts.SettleAsync(window);
                if (part.Opacity != 1)
                {
                    found.Add("With the focus the face is not shown");
                }

                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                string Focused() => (window.FocusManager!.GetFocusedElement() as Control)?.DataContext is ReactionChoice c ? c.Kind.ToString() : Keys.Describe(window.FocusManager!.GetFocusedElement());
                if (!row.IsPickerOpen || Focused() != "Like")
                {
                    found.Add($"Enter: open {row.IsPickerOpen}, focus {Focused()} (mine expected)");
                }

                Keys.Press(window, Key.Right, RawInputModifiers.None);
                Keys.Press(window, Key.Right, RawInputModifiers.None);
                if (Focused() != "Heart")
                {
                    found.Add($"Two to the right: {Focused()}");
                }

                Keys.Press(window, Key.Left, RawInputModifiers.None);
                if (Focused() != "Dislike" || detail.Selected!.Id != 4101)
                {
                    found.Add($"One to the left: {Focused()}, selected {detail.Selected!.Id}");
                }

                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (row.IsPickerOpen || !ReferenceEquals(window.FocusManager!.GetFocusedElement(), button))
                {
                    found.Add($"Esc: open {row.IsPickerOpen}, focus {Keys.Describe(window.FocusManager!.GetFocusedElement())}");
                }

                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                Keys.Press(window, Key.Right, RawInputModifiers.None);
                Keys.Press(window, Key.Right, RawInputModifiers.None);
                var before = Focused();
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await detail.WhenIdleAsync();
                await Layouts.SettleAsync(window);
                // Sent once, the box closed, the face has the keyboard again. The fixtures' next read answers as before, so the chips
                // are what WorkItemReactionTests looks at.
                if (row.IsPickerOpen || !ReferenceEquals(window.FocusManager!.GetFocusedElement(), button)
                    || test.Services.Actions.LastResult?.Message.StartsWith("Added Heart to ", StringComparison.Ordinal) != true)
                {
                    found.Add($"Enter on Heart: open {row.IsPickerOpen}, said {test.Services.Actions.LastResult?.Message}, focus {Keys.Describe(window.FocusManager!.GetFocusedElement())}");
                }

                // Enter on the face opens it again: it has its focus ring.
                Keys.Press(window, Key.Enter, RawInputModifiers.None);
                await Layouts.SettleAsync(window);
                if (!row.IsPickerOpen)
                {
                    found.Add("After a choice by Enter, Enter does not open the box");
                }

                Keys.Press(window, Key.Escape, RawInputModifiers.None);
                await Layouts.SettleAsync(window);

                var chips = block.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is ReactionChip && b.IsEffectivelyVisible).ToList();
                if (chips.Count != 2)
                {
                    found.Add($"Chips pressable: {chips.Count}");
                }
                else
                {
                    // Enter on a chip with the focus ring presses it.
                    chips[1].Focus(NavigationMethod.Tab);
                    Keys.Press(window, Key.Enter, RawInputModifiers.None);
                    await detail.WhenIdleAsync();
                    if (test.Services.Actions.LastResult?.Message.StartsWith("Added Party to ", StringComparison.Ordinal) != true)
                    {
                        found.Add($"Enter on a chip: {test.Services.Actions.LastResult?.Message}");
                    }
                }
            });

        await Assert.That(string.Join(" | ", found)).IsEqualTo(string.Empty);
    }
}
