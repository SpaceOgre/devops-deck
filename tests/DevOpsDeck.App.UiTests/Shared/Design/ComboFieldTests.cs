using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>
/// <see cref="ComboField"/>'s open list picks an option only on a release over that option: a release on the list's
/// padding or scroll bar keeps what was typed and the list open.
/// </summary>
public class ComboFieldTests
{
    [Test]
    public async Task A_release_off_the_options_keeps_the_typed_text_and_one_over_an_option_picks_it()
    {
        var (afterPadding, stillOpen, afterOption, closed) = await HeadlessApp.RunAsync(() =>
        {
            var combo = new ComboField
            {
                Width = 300,
                Text = "orders",
                ItemsSource = new[] { new PickOption("41", "orders-api CI"), new PickOption("51", "orders-api Deploy"), new PickOption("53", "orders-api Redeploy") },
            };
            var window = new Window { Width = 600, Height = 500, Content = new StackPanel { Children = { combo } } };
            window.Show();
            combo.IsDropDownOpen = true;
            window.UpdateLayout();
            var popup = combo.GetVisualDescendants().OfType<Popup>().Single();
            var list = (ListBox)popup.Child!.GetLogicalDescendants().OfType<ListBox>().Single(l => l.Name == ComboField.PartList);
            list.UpdateLayout();

            // An option highlighted with the arrows, then a release on the list itself (its padding, the scroll bar).
            list.SelectedIndex = 0;
            Release(list, list);
            var padding = (combo.Text, combo.IsDropDownOpen);

            var option = list.ContainerFromIndex(1)!;
            Release(list, option.GetVisualDescendants().OfType<TextBlock>().First());
            var result = (padding.Text, padding.IsDropDownOpen, combo.Text, !combo.IsDropDownOpen);
            window.Close();
            return Task.FromResult(result);
        });

        await Assert.That(afterPadding).IsEqualTo("orders");
        await Assert.That(stillOpen).IsTrue();
        await Assert.That(afterOption).IsEqualTo("51");
        await Assert.That(closed).IsTrue();
    }

    [Test]
    public async Task A_heading_is_passed_by_the_arrows_and_never_picked()
    {
        var seen = await HeadlessApp.RunAsync(() =>
        {
            var combo = new ComboField
            {
                Width = 300,
                Text = string.Empty,
                ItemsSource = new[]
                {
                    PickOption.Heading("Versions"), new PickOption("v2", "v2"),
                    PickOption.Heading("Branches"), new PickOption("main", "main") { EndDetail = "2h ago" }, PickOption.Heading("3 more"),
                },
            };
            var window = new Window { Width = 600, Height = 500, Content = new StackPanel { Children = { combo } } };
            window.Show();
            window.UpdateLayout();
            combo.GetVisualDescendants().OfType<TextBox>().First().Focus();
            combo.IsDropDownOpen = true;
            window.UpdateLayout();
            var popup = combo.GetVisualDescendants().OfType<Popup>().Single();
            var list = (ListBox)popup.Child!.GetLogicalDescendants().OfType<ListBox>().Single(l => l.Name == ComboField.PartList);
            list.UpdateLayout();
            var steps = new List<string>();
            void Press(Key key)
            {
                window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
                steps.Add((list.SelectedItem as PickOption)?.Label ?? "none");
            }

            Press(Key.Down);
            Press(Key.Down);
            Press(Key.Down);
            Press(Key.Up);
            Press(Key.Up);

            // A click on a heading, and Enter while one is highlighted (the pointer cannot, a caller could), pick nothing.
            Release(list, list.ContainerFromIndex(2)!.GetVisualDescendants().OfType<TextBlock>().First());
            steps.Add($"clicked: '{combo.Text}'");
            Press(Key.Down);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            steps.Add($"entered: '{combo.Text}'");
            window.Close();
            return Task.FromResult(string.Join(", ", steps));
        });

        await Assert.That(seen).IsEqualTo("v2, main, main, v2, v2, clicked: '', main, entered: 'main'");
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
