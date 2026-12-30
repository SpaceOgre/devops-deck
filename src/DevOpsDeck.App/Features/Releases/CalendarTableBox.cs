using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The table of a calendar row (<see cref="CalendarTables"/>): its title, the rows with their colour, and under a line
/// what has none; for an environment also what waits, deploys or failed there, which the row may have had no room for.
/// </summary>
internal sealed class CalendarTableBox : StackPanel
{
    private readonly CalendarTable _table;
    private readonly EnvironmentHeader? _environment;
    private readonly CalendarNote? _note;
    private int _left;

    public CalendarTableBox(CalendarTable table, EnvironmentHeader? environment, CalendarNote? note)
    {
        (_table, _environment, _note) = (table, environment, note);
        this[!SpacingProperty] = this.GetResourceObservable("Space.2").ToBinding();
        this[!MinWidthProperty] = this.GetResourceObservable("Size.Calendar.Table").ToBinding();
        Build();
    }

    /// <summary>Everything written in it, in order (for tests).</summary>
    internal IReadOnlyList<string> Words => [.. Texts(this)];

    /// <summary>Leaves out the oldest row still shown, saying how many are; false when only the newest is left.</summary>
    public bool LeaveOutOldest()
    {
        if (_table.Rows.Count - _left <= 1)
        {
            return false;
        }

        _left++;
        Build();
        return true;
    }

    private static IEnumerable<string> Texts(Control control) => control switch
    {
        TextBlock text => [text.Text ?? string.Empty],
        Badge badge => [badge.Text ?? string.Empty],
        Panel panel => panel.Children.SelectMany(Texts),
        Decorator { Child: { } child } => Texts(child),
        _ => [],
    };

    private void Build()
    {
        Children.Clear();
        Children.Add(Head());
        if (_table.Lead is { } lead)
        {
            Children.Add(Text(lead, "secondary"));
        }

        if (_note is { } note)
        {
            var words = Text(note.Text);
            Colour(words, TextBlock.ForegroundProperty, $"Status.{note.Status}.Foreground");
            Children.Add(words);
        }

        foreach (var row in _table.Rows.Take(_table.Rows.Count - _left))
        {
            Children.Add(RowOf(row));
        }

        if (_left > 0)
        {
            Children.Add(Text(_left == 1 ? "1 earlier one is not shown" : $"{_left} earlier ones are not shown", "muted"));
        }

        if (_table.Facts.Count == 0)
        {
            return;
        }

        var line = new Separator();
        Children.Add(line);
        foreach (var fact in _table.Facts)
        {
            var dock = new DockPanel();
            dock[!DockPanel.HorizontalSpacingProperty] = dock.GetResourceObservable("Space.3").ToBinding();
            if (fact.Right.Length > 0)
            {
                var right = Text(fact.Right, "muted");
                DockPanel.SetDock(right, Dock.Right);
                dock.Children.Add(right);
            }

            var name = Text(fact.Name, "secondary");
            DockPanel.SetDock(name, Dock.Left);
            dock.Children.Add(name);
            dock.Children.Add(Text(fact.Value));
            Children.Add(dock);
        }
    }

    private Control Head()
    {
        if (_environment is { } header)
        {
            return new Badge { Text = header.Name, Tone = header.Tone, HorizontalAlignment = HorizontalAlignment.Left };
        }

        var head = new WrapPanel();
        head[!WrapPanel.ItemSpacingProperty] = head.GetResourceObservable("Space.2").ToBinding();
        var title = Text(_table.Title);
        title.FontWeight = FontWeight.SemiBold;
        head.Children.Add(title);
        if (_table.Subtitle is { } subtitle)
        {
            head.Children.Add(Text(subtitle, "secondary"));
        }

        return head;
    }

    private static DockPanel RowOf(CalendarTableRow row)
    {
        var dock = new DockPanel();
        dock[!DockPanel.HorizontalSpacingProperty] = dock.GetResourceObservable("Space.2").ToBinding();
        var square = new Border { VerticalAlignment = VerticalAlignment.Top };
        square[!WidthProperty] = square.GetResourceObservable("Size.Calendar.Table.Square").ToBinding();
        square[!HeightProperty] = square.GetResourceObservable("Size.Calendar.Table.Square").ToBinding();
        square[!Border.CornerRadiusProperty] = square.GetResourceObservable("Radius.Small").ToBinding();
        square[!MarginProperty] = square.GetResourceObservable("Inset.CalendarSquare").ToBinding();
        Colour(square, Border.BackgroundProperty, row.Colour);
        DockPanel.SetDock(square, Dock.Left);
        dock.Children.Add(square);

        // "now" has its own room at the right, so the dates of all rows end at the same place.
        var now = Text(row.Right);
        now[!MinWidthProperty] = now.GetResourceObservable("Size.Calendar.Table.Right").ToBinding();
        now.TextAlignment = TextAlignment.Right;
        now.FontWeight = row.IsNow ? FontWeight.SemiBold : FontWeight.Normal;
        DockPanel.SetDock(now, Dock.Right);
        dock.Children.Add(now);
        var dates = Text(row.Dates, "secondary");
        DockPanel.SetDock(dates, Dock.Right);
        dock.Children.Add(dates);

        var words = new StackPanel();
        var name = Text(row.Name);
        name.FontWeight = row.IsNow ? FontWeight.SemiBold : FontWeight.Normal;
        words.Children.Add(name);
        if (row.Under is { } under)
        {
            words.Children.Add(Text(under, "muted"));
        }

        dock.Children.Add(words);
        return dock;
    }

    private static TextBlock Text(string text, string? classes = null)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        block.Classes.Add("small");
        if (classes is not null)
        {
            block.Classes.Add(classes);
        }

        return block;
    }

    private static void Colour(Control control, AvaloniaProperty<IBrush?> property, string key) =>
        control[!property] = control.GetResourceObservable(key).ToBinding();
}
