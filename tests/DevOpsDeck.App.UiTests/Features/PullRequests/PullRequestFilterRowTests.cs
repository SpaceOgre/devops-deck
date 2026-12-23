using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Features.PullRequests;

/// <summary>
/// The Pull requests page's view picker, filter box and buttons (<see cref="PullRequestFilterRow"/>) in a real
/// (headless) layout: one row when it fits, with the picker at its content's width within its limits, two rows when the
/// list pane is too narrow, and the keyboard order following what is shown.
/// </summary>
public class PullRequestFilterRowTests
{
    private const double PickerMin = 112;
    private const double PickerMax = 200;
    private const double SearchMin = 160;

    [Test]
    public async Task A_short_view_name_sits_on_one_row_at_the_pickers_minimum_and_the_filter_box_fills_the_rest()
    {
        var seen = await HeadlessApp.RunAsync(() => Task.FromResult(Lay("Mine", 536, savedView: false)));

        await Assert.That(seen.OneRow).IsTrue();
        await Assert.That(seen.Picker.Width).IsEqualTo(PickerMin);
        await Assert.That(seen.Search.X).IsEqualTo(seen.Picker.Right + 8);
        await Assert.That(seen.Search.Width).IsGreaterThan(SearchMin);
        await Assert.That(seen.Filters.X).IsEqualTo(seen.Search.Right + 8);
        await Assert.That(seen.Views.Right).IsEqualTo(536);
        await Assert.That(seen.Picker.Y).IsEqualTo(seen.Search.Y);
        await Assert.That(seen.Order).IsEqualTo("picker, search, filters, views");
    }

    [Test]
    public async Task A_long_view_name_is_capped_and_trims_on_one_row()
    {
        var seen = await HeadlessApp.RunAsync(() =>
            Task.FromResult(Lay("Billing reconciliation and receipts across every tenant", 900, savedView: false)));

        await Assert.That(seen.OneRow).IsTrue();
        await Assert.That(seen.Picker.Width).IsEqualTo(PickerMax);
    }

    [Test]
    public async Task Too_narrow_for_one_row_it_falls_back_to_two_rows_with_the_keyboard_order_row_by_row()
    {
        var seen = await HeadlessApp.RunAsync(() => Task.FromResult(Lay("Billing", 536, savedView: true)));

        await Assert.That(seen.OneRow).IsFalse();
        await Assert.That(seen.Picker.X).IsEqualTo(0);
        await Assert.That(seen.Views.Right).IsEqualTo(536);
        await Assert.That(seen.Picker.Right).IsLessThanOrEqualTo(seen.Views.X);
        await Assert.That(seen.Search.X).IsEqualTo(0);
        await Assert.That(seen.Search.Y).IsGreaterThan(seen.Picker.Bottom);
        await Assert.That(seen.Filters.Right).IsEqualTo(536);
        await Assert.That(seen.Order).IsEqualTo("picker, views, search, filters");
    }

    private static Seen Lay(string viewName, double width, bool savedView)
    {
        var picker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { viewName },
            SelectedIndex = 0,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((name, _) =>
                new TextBlock { Text = name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }),
        };
        var search = new TextBox();
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new Button { Content = "Filters" } } };
        var views = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new Button { Content = "Save view…" } } };
        if (savedView)
        {
            views.Children.Add(new Button { Content = "Rename…" });
            views.Children.Add(new Button { Content = "Delete…" });
        }

        PullRequestFilterRow.SetPart(picker, FilterRowPart.ViewPicker);
        PullRequestFilterRow.SetPart(search, FilterRowPart.Search);
        PullRequestFilterRow.SetPart(filters, FilterRowPart.FilterButtons);
        PullRequestFilterRow.SetPart(views, FilterRowPart.ViewButtons);
        var row = new PullRequestFilterRow
        {
            Spacing = 8,
            PickerMinWidth = PickerMin,
            PickerMaxWidth = PickerMax,
            SearchMinWidth = SearchMin,
            Children = { picker, search, filters, views },
        };

        var window = new Window { Width = width, Height = 400, Content = new Border { Child = row, VerticalAlignment = VerticalAlignment.Top } };
        window.Show();
        window.UpdateLayout();

        var names = new Dictionary<IInputElement, string>
        {
            [picker] = "picker",
            [search] = "search",
            [filters.Children[0]] = "filters",
            [views.Children[0]] = "views",
        };
        // Tab from the picker, as the keyboard does, noting the parts in the order the focus reaches them.
        var order = new List<string> { "picker" };
        picker.Focus();
        for (var i = 0; i < 8 && order.Count < 4; i++)
        {
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            if (window.FocusManager?.GetFocusedElement() is { } focused && names.TryGetValue(focused, out var name) && !order.Contains(name))
            {
                order.Add(name);
            }
        }

        var seen = new Seen(row.IsOneRow, picker.Bounds, search.Bounds, filters.Bounds, views.Bounds, string.Join(", ", order));
        window.Close();
        return seen;
    }

    private sealed record Seen(bool OneRow, Rect Picker, Rect Search, Rect Filters, Rect Views, string Order);
}
