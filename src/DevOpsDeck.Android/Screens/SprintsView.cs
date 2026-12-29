using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The Sprints place: a sprint's stories with their tasks and bugs, or the backlog's.</summary>
internal sealed class SprintsView : ScreenView
{
    // About a row's height: a sprint can have hundreds, and only those near the screen are drawn.
    private const double RowHeight = 64;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly SprintsPage _page;
    private readonly Border _title = new();
    private readonly Border _choose = new();
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _body;
    private readonly ScrollViewer _scroll;
    private readonly RowsPanel<LazyPart> _rows;
    private object?[] _of = [];

    internal SprintsView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _page = session.Sprints;

        // The button is behind the title and its line, where they are in every place: a finger needs more height than a title has.
        var words = PlaceHeader.Words(_title, _line);
        words.IsHitTestVisible = false;
        var header = Ui.Column(0, PlaceHeader.Around(shell, new Panel { Children = { _choose, words } }), _says);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        (var whole, _body) = Scrolled(_page.RefreshAsync, _ => Story());
        _scroll = (ScrollViewer)_body.Parent!;
        _rows = LazyRows(_scroll, RowHeight);
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is PlaceScreen { Place: Place.Sprints };

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        // Another choice begins at its top; the same one, read again, stays where it is.
        object?[] of = [_page.Title, _page.Scope, _page.Filter];
        if (!of.SequenceEqual(_of))
        {
            (_of, _scroll.Offset) = (of, default);
        }

        var load = _page.Shown;
        _title.Child = Part("title", [_page.Title], () => PlaceHeader.Chosen(_page.Title));
        _choose.Child = Part("choose", [_page.Title], () => PlaceHeader.Choose($"{_page.Title}, choose another sprint", () => _shell.Navigation.Push(new SprintSheet())));
        _line.Line = _page.Line;
        var at = load.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        var trouble = load.IsReading && at is null ? null : _page.Trouble;
        Fill(_says, Says(load.IsSlow, trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind switch
        {
            TroubleKind.NoNetwork when at is not null => $"This list is from {at}.",
            TroubleKind.NoNetwork => "Pull down to try again.",
            TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.CannotBeRead or TroubleKind.AskedToWait or TroubleKind.Other => null,
        }))));

        List<Control> parts = [Part("scope", [_page.Scope, _page.Filter.IsEmpty], Scope)];
        if (!_page.Filter.IsEmpty)
        {
            parts.Add(Part("filter", [_page.Filter], Filter));
        }

        var rows = _page.Rows;
        if (load.Value is null)
        {
            parts.Add(Part("no value", [load.IsReading], () => Line(load.IsReading ? "Reading" : "Not read yet")));
        }
        else if (rows.Count == 0)
        {
            var none = !_page.Filter.IsEmpty ? "Nothing matches the filter."
                : !_page.IsBacklog && _page.Sprint is null ? "This team has no sprint with dates. Its backlog is in the list behind the title."
                : (_page.Scope, _page.IsBacklog) switch
                {
                    (SprintsScope.Mine, true) => "Nothing in the backlog is yours.",
                    (SprintsScope.Mine, false) => "Nothing in this sprint is yours.",
                    (SprintsScope.Everyone, true) => "The backlog is empty.",
                    (SprintsScope.Everyone, false) => "Nothing is in this sprint.",
                };
            parts.Add(Part("none", [none], () => Line(none)));
        }

        var scope = _page.Scope;
        _rows.Show([.. rows.Select(r => new LazyPart($"row {r.Item.Id}", [r, scope], () => ItemRows.Sprint(_shell, _session, r, withPerson: scope == SprintsScope.Everyone), r))]);
        parts.Add(_rows);
        if (_page.MayHaveMore)
        {
            parts.Add(Part("more", [], () => Line("There is more than this app reads at once. The browser shows all of it.")));
        }

        Fill(_body, parts);
    }

    // The title of the story, or of what stands alone, that the top of the screen is under.
    private string? Story()
    {
        var at = _rows.IndexAtTop();
        return at < 0 ? null : _rows.Rows.Take(at + 1).Select(r => (SprintRow)r.Of!).LastOrDefault(r => r.Kind != WorkItemRowKind.Child)?.Item.Title;
    }

    private Control Scope()
    {
        var filter = Ui.Flat(
            Ui.Row(6, Ui.Icon("Icon.Filter", colour: _page.Filter.IsEmpty ? "Text.Secondary" : "Text.Accent"), Ui.Text("Filter", colour: _page.Filter.IsEmpty ? "Text.Secondary" : "Text.Accent")),
            () => _shell.Navigation.Push(new SprintFilterSheet()), _page.Filter.IsEmpty ? "Filter" : "Filter, on");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(Ui.Tabs(["Everyone", "Mine"], (int)_page.Scope, i => _page.Show((SprintsScope)i)));
        grid.Children.Add(new Border { Child = filter, BorderThickness = new Thickness(0, 0, 0, 1) }.Token(Border.BorderBrushProperty, "Border.Subtle").At(column: 1));
        return grid;
    }

    // Each one with a tap to take it away.
    private Control Filter()
    {
        var chips = SprintFilterRules.Chips(_page.Filter).Select(c =>
        {
            var shape = new Border
            {
                Child = Ui.Row(6, Ui.Small(c.Label, "Text.Primary"), Ui.Icon("Icon.Close", Sizes.SmallIcon)),
                Padding = new Thickness(Sizes.IconGap, 6),
                CornerRadius = new CornerRadius(Sizes.Edge),
            }.Token(Border.BackgroundProperty, "Surface.Selected");
            var chip = Ui.Flat(shape, () => _page.Show(SprintFilterRules.Without(_page.Filter, c.Field)), $"{c.Label}, remove this filter");
            chip.Padding = new Thickness(0, Sizes.SmallGap);
            return (Control)chip;
        });
        return Ui.Padded(Ui.Wrapped([.. chips]), Sizes.SmallGap, 0);
    }
}
