using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The Sprints place: a sprint's stories with their tasks and bugs, or the backlog's.</summary>
internal sealed class SprintsView : ScreenView
{
    // Rows are drawn as far as they are scrolled to: a sprint can have hundreds.
    private const int Drawn = 60;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly SprintsPage _page;
    private readonly Border _title = new();
    private readonly TextBlock _line = Ui.Small(string.Empty, "Text.Secondary");
    private readonly TextBlock _status = Ui.Small(string.Empty);
    private readonly Border _trouble = new();
    private readonly StackPanel _body;
    private readonly ScrollViewer _scroll;
    private int _drawn = Drawn;
    private object?[] _of = [];

    internal SprintsView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _page = session.Sprints;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        var words = Ui.Column(2, _line, _status);
        words.Margin = new Thickness(Sizes.Edge, 0, 0, Sizes.Gap);
        var header = Ui.Column(0, PlaceHeader.Around(shell, Ui.Column(0, _title, words)), _trouble);
        header.MaxWidth = Sizes.Reading;
        Children.Add(header);
        (var whole, _body) = Scrolled(_page.RefreshAsync);
        _scroll = (ScrollViewer)_body.Parent!;
        _scroll.ScrollChanged += (_, _) =>
        {
            if (_drawn < _page.Rows.Count && _scroll.Offset.Y + (2 * _scroll.Viewport.Height) > _scroll.Extent.Height)
            {
                _drawn += Drawn;
                Draw();
            }
        };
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
            (_of, _drawn, _scroll.Offset) = (of, Drawn, default);
        }

        var load = _page.Shown;
        _title.Child = Part("title", [_page.Title], () => Title(_page.Title));
        _line.Text = _page.Sprint is { } sprint ? SprintWords.Line(sprint, _page.Today)
            : _page.IsBacklog ? _page.BacklogCount ?? "What is in no sprint" : string.Empty;
        _line.IsVisible = _line.Text.Length > 0;
        var at = load.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        _status.Text = load.IsSlow ? "Azure DevOps is slow to answer, still reading"
            : at is not null ? $"Updated {at}"
            : load.IsReading ? "Reading" : "Not read yet";
        var trouble = load.IsReading && at is null ? null : _page.Trouble;
        _trouble.Child = trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind switch
        {
            TroubleKind.NoNetwork when at is not null => $"This list is from {at}.",
            TroubleKind.NoNetwork => "Pull down to try again.",
            _ => null,
        }));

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
                    (_, true) => "The backlog is empty.",
                    _ => "Nothing is in this sprint.",
                };
            parts.Add(Part("none", [none], () => Line(none)));
        }

        parts.AddRange(rows.Take(_drawn).Select(r => Part($"row {r.Item.Id}", [r, _page.Scope], () => ItemRows.Sprint(_shell, _session, r, withPerson: _page.Scope == SprintsScope.Everyone))));
        if (_page.MayHaveMore && _drawn >= rows.Count)
        {
            parts.Add(Part("more", [], () => Line("There is more than this app reads at once. The browser shows all of it.")));
        }

        Fill(_body, parts);
    }

    private Control Title(string title)
    {
        // A long name gives way, on a second line and then cut: what is beside it never does.
        var words = Ui.Text(title, TextSize.Heading, bold: true);
        words.MaxLines = 2;
        words.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetHeadingLevel(words, 1);
        var name = new DockPanel { HorizontalSpacing = Sizes.Gap, Children = { Ui.Icon("Icon.ChevronDown"), words } };
        DockPanel.SetDock(name.Children[0], Dock.Right);
        var button = Ui.Flat(name, () => _shell.Navigation.Push(new SprintSheet()), $"{title}, choose another sprint");
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Padding = new Thickness(Sizes.Edge, Sizes.IconGap, Sizes.Gap, 2);
        return button;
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
