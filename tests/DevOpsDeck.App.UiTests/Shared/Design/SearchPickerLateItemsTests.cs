using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.Design;

/// <summary>A <see cref="SearchPicker"/> whose items are read when it opens: the picked one is highlighted once they are there.</summary>
public class SearchPickerLateItemsTests
{
    private static readonly string[] _items = ["Alpha", "Beta", "Gamma"];

    [Test]
    public async Task Items_that_arrive_while_it_is_open_keep_the_picked_one_highlighted()
    {
        var (kept, moved) = await HeadlessApp.RunAsync(() =>
        {
            var items = new ObservableCollection<string> { "Beta" };
            var picker = new SearchPicker { Width = 300, ItemsSource = items, SelectedItem = "Beta" };
            var window = new Window { Width = 600, Height = 500, Content = new StackPanel { Children = { picker } } };
            window.Show();
            picker.GetVisualDescendants().OfType<TextBox>().First().Focus();
            picker.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();

            items.Clear();
            foreach (var item in _items)
            {
                items.Add(item);
            }

            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            var first = picker.SelectedItem;

            picker.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            var second = picker.SelectedItem;
            window.Close();
            return Task.FromResult((first, second));
        });

        await Assert.That(kept).IsEqualTo("Beta");
        await Assert.That(moved).IsEqualTo("Gamma");
    }
}
