using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Reading;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>A choice that comes up from the bottom. Back, or a tap beside it, closes it.</summary>
internal abstract class SheetView : ScreenView
{
    private readonly Border _sheet;

    protected SheetView(Shell shell, string title)
    {
        Shell = shell;
        RowDefinitions = [];
        var beside = new Border().Token(Border.BackgroundProperty, "Surface.Overlay");
        beside.AddHandler(PointerPressedEvent, (_, e) => e.Handled = true);
        beside.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            e.Handled = true;
            Close();
        });
        Children.Add(beside);

        var words = Ui.Text(NumberText.KeepTogether(title), TextSize.Large, bold: true);
        AutomationProperties.SetName(words, title);
        AutomationProperties.SetHeadingLevel(words, 1);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(Sizes.Edge, Sizes.Gap, Sizes.SmallGap, 0) };
        top.Children.Add(words);
        top.Children.Add(Ui.Flat(Ui.Icon("Icon.Close", Sizes.BarIcon), Close, "Close").At(column: 1));
        Rows = new StackPanel { Margin = new Thickness(0, 0, 0, Sizes.IconGap) };
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        content.Children.Add(top);
        content.Children.Add(Head.At(row: 1));
        content.Children.Add(new ScrollViewer { Content = Rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }.At(row: 2));
        content.Children.Add(Foot.At(row: 3));
        _sheet = new Border
        {
            Child = content,
            VerticalAlignment = VerticalAlignment.Bottom,
            MaxWidth = Sizes.Reading,
            CornerRadius = new CornerRadius(Sizes.Edge, Sizes.Edge, 0, 0),
            ClipToBounds = true,
        }.Token(Border.BackgroundProperty, "Surface.Raised");
        Children.Add(_sheet);
    }

    protected Shell Shell { get; }

    protected StackPanel Rows { get; }

    /// <summary>What stays under the title while the rows scroll.</summary>
    protected Border Head { get; } = new();

    /// <summary>It is as high as it can be, whatever is in it.</summary>
    protected virtual bool IsTall => false;

    /// <summary>What stays at the bottom while the rows scroll.</summary>
    protected Border Foot { get; } = new();

    internal override void Follow(double progress) => _sheet.RenderTransform = progress <= 0 ? null : new TranslateTransform(0, progress * 80);

    // What is under it stays in sight, so it is clear what the choice is for.
    protected override Size MeasureOverride(Size constraint)
    {
        _sheet.MaxHeight = double.IsInfinity(constraint.Height) ? double.PositiveInfinity : constraint.Height * 0.85;
        _sheet.MinHeight = IsTall && !double.IsInfinity(constraint.Height) ? _sheet.MaxHeight : 0;
        return base.MeasureOverride(constraint);
    }

    protected void Close() => Shell.Navigation.Back();

    /// <summary>
    /// One of the choices, with a mark at the one shown: before the name, or at the end of a row that has a
    /// <paramref name="sign"/> of its own.
    /// </summary>
    protected static Control Choice(string name, string? note, bool isShown, Action choose, Control? sign = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(sign is null ? "Auto,*" : "Auto,*,Auto"), ColumnSpacing = Sizes.IconGap };
        var mark = Ui.Icon("Icon.Check", colour: "Text.Accent");
        mark.Opacity = isShown ? 1 : 0;
        if (sign is not null)
        {
            grid.Children.Add(sign);
        }

        grid.Children.Add(mark.At(column: sign is null ? 0 : 2));

        // The note goes under the name when both do not fit beside each other.
        var words = new WrapPanel { ItemSpacing = Sizes.IconGap, Children = { Ui.Text(name, bold: isShown) } };
        if (note is not null)
        {
            words.Children.Add(Ui.Small(note));
        }

        words.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(words.At(column: 1));
        return Ui.RowOf(grid, $"{name}{(note is null ? null : $", {note}")}{(isShown ? ", shown" : null)}", choose);
    }
}

/// <summary>The sprints of the team: the current ones, the coming ones, the backlog, and the earlier ones when asked for.</summary>
internal sealed class SprintSheetView : SheetView
{
    private readonly SprintsPage _page;
    private bool _showsEarlier;

    internal SprintSheetView(Shell shell, Phone.Connection.PhoneSession session)
        : base(shell, $"Sprints of {session.Saved.Team}")
    {
        _page = session.Sprints;

        // The one shown may be an earlier one: then it is not hidden.
        _showsEarlier = _page.Sprint is { } shown && SprintWords.Earlier(_page.Sprints, _page.Today).Contains(shown);
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is SprintSheet;

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        var (sprints, today) = (_page.Sprints, _page.Today);
        List<Control> rows = [.. SprintWords.Current(sprints, today).Reverse().Select(s => Row(s.Sprint)), .. SprintWords.Coming(sprints, today).Select(Row)];
        if (sprints.Count == 0)
        {
            rows.Add(Line(_page.Shown.IsReading ? "Reading" : _page.Shown.Value is null ? "The sprints are not read yet." : "This team has no sprints."));
        }

        rows.Add(Choose("Backlog", _page.BacklogCount ?? "in no sprint", _page.IsBacklog, _page.ChooseBacklog));
        if (SprintWords.Earlier(sprints, today) is { Count: > 0 } earlier)
        {
            rows.Add(Ui.Setting("Earlier sprints", null, Ui.Icon(_showsEarlier ? "Icon.ChevronDown" : "Icon.ChevronRight"), $"Earlier sprints, {(_showsEarlier ? "shown" : "hidden")}", () =>
            {
                _showsEarlier = !_showsEarlier;
                Draw();
            }));
            if (_showsEarlier)
            {
                rows.AddRange(earlier.Select(Row));
            }
        }

        Fill(Rows, rows);
    }

    private Control Row(Sprint sprint) =>
        Choose(sprint.Name, SprintWords.Beside(sprint, _page.Today), sprint == _page.Sprint, () => _page.Choose(sprint));

    private Control Choose(string name, string note, bool isShown, Action choose) => Choice(name, note, isShown, () =>
    {
        choose();
        Close();
    });
}

/// <summary>State, person and type, of what the sprint has. A tap changes the list under it at once.</summary>
internal sealed class SprintFilterView : SheetView
{
    private readonly SprintsPage _page;

    internal SprintFilterView(Shell shell, Phone.Connection.PhoneSession session)
        : base(shell, "Filter")
    {
        _page = session.Sprints;
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is SprintFilterSheet;

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        var (choices, filter) = (_page.Choices, _page.Filter);
        Fill(Rows,
            Part("state", [string.Join('\n', choices.States), filter], () => Choice("State", choices.States, filter.State, s => filter with { State = s })),
            Part("person", [string.Join('\n', choices.Assignees), filter], () => Choice("Person", choices.Assignees, filter.Assignee, p => filter with { Assignee = p })),
            Part("type", [string.Join('\n', choices.Types), filter], () => Choice("Type", choices.Types, filter.Type, t => filter with { Type = t })));
        Foot.Child = Part("done", [filter.IsEmpty], () =>
            {
                // Always there: "Show" must not change places under the finger.
                var clear = Ui.Secondary("Remove the filter", () => _page.Show(SprintFilter.None), filter.IsEmpty ? "Text.Muted" : "Text.Primary");
                clear.IsEnabled = !filter.IsEmpty;
                clear.HorizontalAlignment = HorizontalAlignment.Stretch;
                return Ui.Padded(Ui.Column(Sizes.Gap, clear, Ui.Primary("Show", Close)), Sizes.IconGap, Sizes.IconGap);
            });
    }

    private Control Choice(string name, IReadOnlyList<string> values, string? chosen, Func<string?, SprintFilter> filter)
    {
        var chips = Ui.Wrapped(Ui.Chip("Any", chosen is null, () => _page.Show(filter(null))));
        chips.Children.AddRange(values.Select(v => Ui.Chip(v, string.Equals(v, chosen, StringComparison.OrdinalIgnoreCase), () => _page.Show(filter(v)))));
        var title = Ui.Small(name, "Text.Secondary", bold: true);
        AutomationProperties.SetHeadingLevel(title, 2);
        return Ui.Padded(Ui.Column(Sizes.SmallGap, title, chips), Sizes.SmallGap);
    }
}
