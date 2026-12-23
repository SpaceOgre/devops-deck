using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// <see cref="SearchPicker"/>'s open list picks an item only on a release over that item: a release on the list's padding
/// or scroll bar keeps the pick and the list open.
/// </summary>
public class SearchPickerReleaseTests
{
    private static readonly string[] _people = ["Alex Example", "Ivo Sample", "Robin Sample"];

    [Test]
    public async Task A_release_off_the_items_keeps_the_pick_and_one_over_an_item_picks_it()
    {
        var (afterPadding, stillOpen, afterOption, closed) = await HeadlessApp.RunAsync(() =>
        {
            var picker = new SearchPicker
            {
                Width = 300,
                ItemsSource = _people,
            };
            var window = new Window { Width = 600, Height = 500, Content = new StackPanel { Children = { picker } } };
            window.Show();
            picker.IsDropDownOpen = true;
            window.UpdateLayout();
            var popup = picker.GetVisualDescendants().OfType<Popup>().Single();
            var list = (ListBox)popup.Child!.GetLogicalDescendants().OfType<ListBox>().Single(l => l.Name == SearchPicker.PartList);
            list.UpdateLayout();

            // An option highlighted with the arrows, then a release on the list itself (its padding, the scroll bar).
            list.SelectedIndex = 0;
            Release(list, list);
            var padding = (picker.SelectedItem, picker.IsDropDownOpen);

            var option = list.ContainerFromIndex(1)!;
            Release(list, option.GetVisualDescendants().OfType<TextBlock>().First());
            var result = (padding.SelectedItem, padding.IsDropDownOpen, picker.SelectedItem, !picker.IsDropDownOpen);
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(afterPadding).IsNull();
        await Assert.That(stillOpen).IsTrue();
        await Assert.That(afterOption).IsEqualTo("Ivo Sample");
        await Assert.That(closed).IsTrue();
    }

    // A left button's release with source as the element under the pointer, bubbling as the input system raises it.
    private static void Release(ListBox list, Visual source)
    {
        var root = (Visual)TopLevel.GetTopLevel(list)!;
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
        var args = new PointerReleasedEventArgs(
            source, pointer, root, default, 0, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left)
        {
            RoutedEvent = InputElement.PointerReleasedEvent,
        };
        ((Interactive)source).RaiseEvent(args);
    }
}
