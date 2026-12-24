using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>
/// The people, work items or pull requests for the mark that is being typed, between the box and the keyboard. Nothing in it
/// takes the focus: the keyboard stays.
/// </summary>
internal sealed class SuggestionList : Border
{
    private readonly PhoneSession _session;
    private readonly CommentPage _page;
    private readonly Action<MentionRow> _choose;
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll;

    // Drawn, so that a screen reader says it, and not seen.
    private readonly TextBlock _offered = new() { Height = 1, Opacity = 0.01 };

    private (IReadOnlyList<MentionRow>? Rows, string? SearchFor, bool IsSearching, string? Note) _drawn;

    internal SuggestionList(PhoneSession session, CommentPage page, Action<MentionRow> choose)
    {
        (_session, _page, _choose) = (session, page, choose);
        _scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AutomationProperties.SetLiveSetting(_offered, AutomationLiveSetting.Polite);
        DockPanel.SetDock(_offered, Dock.Top);
        Child = new DockPanel { Children = { _offered, _scroll } };
        CornerRadius = new CornerRadius(Sizes.Radius);
        BorderThickness = new Thickness(1);
        ClipToBounds = true;
        this.Token(BorderBrushProperty, "Border.Strong").Token(BackgroundProperty, "Surface.Raised");
    }

    /// <summary>How high it is with every row in sight.</summary>
    internal double Whole => _rows.DesiredSize.Height + _offered.Height + 2;

    internal void Draw()
    {
        var list = _page.Suggestions;
        var now = (list.Rows, list.SearchFor, list.IsSearching, list.Note);
        if (_drawn == now)
        {
            // The page changed for another reason: a row under a finger stays, or its tap would be lost.
            return;
        }

        if (!ReferenceEquals(_drawn.Rows, list.Rows))
        {
            _scroll.Offset = default;
        }

        _drawn = now;

        _rows.Children.Clear();
        _rows.Children.AddRange(list.Rows.Select(Row));
        if (list.SearchFor is { } words)
        {
            _rows.Children.Add(Search(list, words));
        }

        if (list.Note is { } note)
        {
            var line = Ui.Small(note, "Text.Secondary");
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
            _rows.Children.Add(new Border { Child = line, Padding = new Thickness(Sizes.IconGap) });
        }

        _offered.Text = _page.Offered ?? string.Empty;
    }

    private Control Row(MentionRow row)
    {
        var title = Ui.Text(string.Empty);
        title.MaxLines = 2;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Inlines!.Add(row.Before);
        title.Inlines.Add(new Run(row.Match) { FontWeight = FontWeight.Bold });
        title.Inlines.Add(row.After);
        if (row.Person is { } person)
        {
            return Of(new Avatar(person.Person, _session.Pictures), null, title, row.Detail.Length > 0 ? row.Detail : null, null, $"{person.Name}, {row.Detail}", row);
        }

        var item = row.Item!.Shown;
        return item.Kind == MentionKind.PullRequest
            ? Of(Ui.Icon(item.IconKey), item.Written, title, row.Detail.Length > 0 ? row.Detail : null, null, $"Pull request {item.Id}, {item.Title}, {row.Detail}", row)
            : Of(
                Ui.Icon(item.IconKey, brush: item.IconColour is { } colour ? new SolidColorBrush(Color.FromRgb(colour.R, colour.G, colour.B)) : null),
                Ui.Count(item.Id), title, item.State, item.State is { } state ? Ui.Badge(state, item.StateStatus, wrap: false) : null, $"Work item {item.Id}, {item.Title}, {item.State}", row);
    }

    // The end stands beside the title, or under it when a large text makes it as wide as the title.
    private Control Of(Control icon, string? number, TextBlock title, string? end, Control? badge, string name, MentionRow row)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = Sizes.Gap, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(icon);
        if (number is not null)
        {
            grid.Children.Add(Ui.Small(number).At(column: 1));
        }

        if (end is null)
        {
            grid.Children.Add(title.At(column: 2));
        }
        else
        {
            var beside = badge ?? Ui.Small(end, "Text.Secondary");
            if (Ui.SmallWidth(end) > Sizes.Beside)
            {
                grid.Children.Add(Ui.Column(Sizes.SmallGap, title, beside).At(column: 2));
            }
            else
            {
                grid.Children.Add(title.At(column: 2));
                grid.Children.Add(beside.At(column: 3));
            }
        }

        return RowThat(grid, name.TrimEnd(',', ' '), () => _choose(row));
    }

    private static Control Search(MentionSuggestions list, string words)
    {
        var text = list.IsSearching ? "Searching all work items" : $"Search all work items for \"{words}\"";
        var line = Ui.Beside(Ui.Icon("Icon.Search", colour: "Text.Accent"), Ui.Text(text, colour: list.IsSearching ? "Text.Secondary" : "Text.Accent"));
        line.VerticalAlignment = VerticalAlignment.Center;
        return RowThat(line, text, () => _ = list.SearchAsync());
    }

    private static Control RowThat(Control content, string name, Action tap)
    {
        var row = Ui.RowOf(content, name, tap);
        row.Focusable = false;
        return row;
    }
}
