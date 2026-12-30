using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>
/// The table under the release calendar, of the row that was tapped (<see cref="CalendarTables"/>): its title with a cross,
/// its rows with their colour, and under a line what has none. A screen reader is told when one opens, and reads each row
/// as one sentence.
/// </summary>
internal sealed class CalendarTableView : StackPanel
{
    private const double Square = 12;

    /// <summary>The most of the width that the names' column takes; a longer name is wider by itself, and wraps.</summary>
    private const double MostForNames = 0.45;

    /// <summary>Bold words take about this much more than the plain ones that are measured.</summary>
    private const double BoldIsWider = 1.1;

    private readonly ReleaseCalendar _calendar;
    private readonly CalendarChoice _choice;
    private readonly Func<int, string> _colourOf;
    private readonly TextBlock _title = Ui.Text(string.Empty, TextSize.Large, bold: true);
    private readonly TextBlock _subtitle = Ui.Text(string.Empty, TextSize.Large, "Text.Secondary");
    private readonly StackPanel _rows = new();

    internal CalendarTableView(ReleaseCalendar calendar, CalendarChoice choice, Func<int, string> colourOf)
    {
        (_calendar, _choice, _colourOf) = (calendar, choice, colourOf);

        // Told when its words change: the table is open.
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        AutomationProperties.SetHeadingLevel(_title, 3);

        var cross = Ui.Flat(Ui.Icon("Icon.Close", Sizes.BarIcon), () =>
        {
            _choice.Close();
            Show();
        }, "Close the table");
        cross.Width = cross.Height = Sizes.Touch;
        cross.Padding = default;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
        var words = Ui.Wrapped(_title, _subtitle);
        words.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(words);
        head.Children.Add(cross.At(column: 1));
        Margin = new Thickness(0, Sizes.Gap, 0, 0);
        Children.Add(head);
        Children.Add(_rows);
        Show();

        // The names' column is a part of the width, which is known only once laid out.
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Show();
            }
        };
    }

    internal void Tap(CalendarRowKey row)
    {
        _choice.Tap(row);
        Show();
    }

    private void Show()
    {
        var table = _choice.TableOf(_calendar, _colourOf);
        IsVisible = table is not null;
        _rows.Children.Clear();
        if (table is null)
        {
            _title.Text = string.Empty;
            return;
        }

        _title.Text = table.Title;
        AutomationProperties.SetName(_title, $"{string.Join(' ', new[] { table.Title, table.Subtitle }.OfType<string>())}, table");
        _title.Token(TextBlock.ForegroundProperty, TitleColour());
        _subtitle.Text = table.Subtitle;
        _subtitle.IsVisible = table.Subtitle is not null;

        if (table.Lead is { } lead)
        {
            _rows.Children.Add(new Border { Child = Ui.Small(lead, "Text.Secondary"), Padding = new Thickness(0, Sizes.Gap) });
        }

        // The dates under each other where the names leave room.
        var names = table.Rows.Select(r => r.Name).Concat(table.Facts.Where(f => f.Right.Length > 0).Select(f => f.Name));
        var column = Math.Max(Sizes.DeployFactName, names.Select(n => Math.Ceiling(Ui.BaseWidth(n)) + Sizes.Gap).DefaultIfEmpty().Max());
        if (Bounds.Width > 0)
        {
            column = Math.Min(column, Bounds.Width * MostForNames);
        }
        foreach (var row in table.Rows)
        {
            _rows.Children.Add(RowOf(row, column, Bounds.Width));
        }

        if (table.Facts.Count > 0)
        {
            var facts = new StackPanel();
            foreach (var fact in table.Facts)
            {
                facts.Children.Add(FactOf(fact, column, Bounds.Width));
            }

            _rows.Children.Add(new Border { Child = facts, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, Sizes.SmallGap, 0, 0), Margin = new Thickness(0, Sizes.SmallGap, 0, 0) }
                .Token(Border.BorderBrushProperty, "Border.Subtle"));
        }
    }

    private string TitleColour()
    {
        for (var i = 0; _choice.Open is EnvironmentRowKey key && i < _calendar.Environments.Count; i++)
        {
            if (_calendar.Environments[i].Environment == key.Environment)
            {
                return $"{_colourOf(i)}.Foreground";
            }
        }

        return "Text.Primary";
    }

    private static Control RowOf(CalendarTableRow row, double column, double width)
    {
        var name = Ui.Text(row.Name, bold: row.IsNow);
        name.MinWidth = column;
        var words = Ui.Column(2, new WrapPanel { ItemSpacing = Sizes.Gap, LineSpacing = 2, Children = { name, Ui.Text(row.Dates, bold: row.IsNow) } });
        if (row.Under is { } under)
        {
            words.Children.Add(Ui.Small(under, "Text.Secondary"));
        }

        var square = new Border { Width = Square, Height = Square, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) }
            .Token(Border.BackgroundProperty, row.Colour);
        var line = Line(square, words, RightBeside(words, row.Name, row.Right, width), row.Said);

        // The one that is now has a ground of its own, beside its bold words.
        line.CornerRadius = new CornerRadius(Sizes.Radius);
        return row.IsNow ? line.Token(Border.BackgroundProperty, "Surface.Selected.Inactive") : line;
    }

    private static Border FactOf(CalendarFact fact, double column, double width)
    {
        var name = Ui.Text(fact.Name, colour: "Text.Secondary");
        name.MinWidth = column;
        var words = new WrapPanel { ItemSpacing = Sizes.Gap, LineSpacing = 2, Children = { name, Ui.Text(fact.Value) } };
        var all = Ui.Column(2, words);
        return Line(new Border { Width = Square }, all, RightBeside(all, fact.Name, fact.Right, width), fact.Said);
    }

    // The few words at the right go under the others where beside them a word of the name would be cut in two.
    private static string RightBeside(StackPanel words, string name, string right, double width)
    {
        if (right.Length == 0 || width <= 0)
        {
            return right;
        }

        var longest = name.Split(' ').Max(Ui.BaseWidth) * BoldIsWider;
        if (Square + longest + Ui.BaseWidth(right) + (2 * Sizes.IconGap) <= width)
        {
            return right;
        }

        words.Children.Add(Ui.Small(right));
        return string.Empty;
    }

    // A square or its room, the words, and at the right a few more, read as one.
    private static Border Line(Control square, Control words, string right, string said)
    {
        var line = new SpokenLine { HorizontalSpacing = Sizes.IconGap };
        DockPanel.SetDock(square, Dock.Left);
        line.Children.Add(square);
        if (right.Length > 0)
        {
            var at = Ui.Small(right);
            at.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(at, Dock.Right);
            line.Children.Add(at);
        }

        line.Children.Add(words);
        AutomationProperties.SetName(line, said);
        return new Border { Child = line, Padding = new Thickness(Sizes.Gap, Sizes.Gap), Margin = new Thickness(-Sizes.Gap, 0) };
    }
}
