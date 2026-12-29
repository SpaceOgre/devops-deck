using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Pipelines;
using DevOpsDeck.Phone.Team;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The Pipelines place, or its Runs tab: the runs of the last week, those that run first.</summary>
internal sealed class PipelinesView : ScreenView
{
    // About a row's height: a week can have hundreds, and only those near the screen are drawn.
    private const double RowHeight = 76;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly TeamPages? _team;
    private readonly PipelinesPage _page;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _body;
    private readonly ScrollViewer _scroll;
    private readonly RowsPanel<LazyPart> _running;
    private readonly RowsPanel<LazyPart> _finished;
    private object?[] _of = [];

    // Whether a profile was in use when it was made: the line about one, or its absence, comes of that. The line's own cross
    // takes it away in place, and the view stays where it was scrolled.
    private readonly bool _hadProfile;

    internal PipelinesView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _team = session.Team;
        _page = session.Pipelines;
        _hadProfile = session.HasProfile;
        Children.Add(PipelinesTop.Build(shell, session, _line, _says));
        (var whole, _body) = Scrolled(_page.RefreshAsync, ScrollWords.Heading);
        _scroll = (ScrollViewer)_body.Parent!;
        (_running, _finished) = (LazyRows(_scroll, RowHeight), LazyRows(_scroll, RowHeight));
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => 
        screen is PlaceScreen { Place: Place.Pipelines } && PipelinesTop.IsShown(_session, _team, PipelinesTab.Runs)
        && _session.HasProfile == _hadProfile;

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        // Another choice begins at its top; the same one, read again, stays where it is.
        object?[] of = [_page.Scope, _page.Pipeline?.Id];
        if (!of.SequenceEqual(_of))
        {
            (_of, _scroll.Offset) = (of, default);
        }

        var load = _page.Runs;
        _line.Line = _page.Line;
        var at = load.ReadAt is { } read ? Trouble.Clock(read, _session.Time) : null;
        var trouble = load.IsReading && at is null ? null : load.Trouble;
        Fill(_says, Says(load.IsSlow, trouble is null ? null : Part("trouble", [trouble, at], () => TroubleBanner(trouble, trouble.Kind switch
        {
            TroubleKind.NoNetwork when at is not null => $"This list is from {at}.",
            TroubleKind.NoNetwork => "Pull down to try again.",
            TroubleKind.TokenRefused or TroubleKind.MissingScope or TroubleKind.CannotBeRead or TroubleKind.AskedToWait or TroubleKind.Other => null,
        }))));

        List<Control> parts = [];
        // A list that is left out of the page is empty: it would go on drawing its rows while the page is scrolled.
        var (running, finished) = load.Value is null ? ([], []) : (_page.Running, _page.Finished);
        _running.Show([.. running.Select(Row)]);
        _finished.Show([.. finished.Select(Row)]);
        if (load.Value is null)
        {
            // Nothing to choose from; what is wrong is said above.
            if (trouble is null)
            {
                parts.Add(Part("no value", [load.IsReading], () => Line(load.IsReading ? "Reading" : "Not read yet")));
            }
        }
        else
        {
            parts.Add(Part("choice", of, Choice));
            if (_page.HiddenText is { } hidden)
            {
                parts.Add(Part("hidden", [hidden], () => HiddenLine(hidden)));
            }

            if (_page.HidingNote is { } note)
            {
                parts.Add(Part("hiding", [note], () => Line(note)));
            }

            if (running.Count + finished.Count == 0 && _page.None is { } none)
            {
                parts.Add(Part("none", [none], () => Line(none)));
            }

            if (running.Count > 0)
            {
                parts.Add(Part("running", [running.Count], () => Ui.Section("Running", Ui.Count(running.Count))));
                parts.Add(_running);
            }

            if (finished.Count > 0)
            {
                parts.Add(Part("finished", [], () => Ui.Section("Finished")));
                parts.Add(_finished);
            }

            if (_page.Cut is { } cut)
            {
                parts.Add(Part("cut", [cut], () => Line(cut)));
            }
        }

        Fill(_body, parts);
    }

    private LazyPart Row(RunRow run) => new($"run {run.Id}", [run], () => RunRows.Run(_shell, _session, run));

    // One quiet line: it says what is left out, and the sheet brings it back.
    private Control HiddenLine(string words)
    {
        var content = Ui.Row(Sizes.IconGap, Ui.Icon("Icon.EyeOff"), Ui.Small(words, "Text.Secondary"));
        content.HorizontalAlignment = HorizontalAlignment.Left;
        var line = Ui.Flat(content, () => _shell.Navigation.Push(new RunPipelineSheet()), $"{words}, choose which");
        line.HorizontalContentAlignment = HorizontalAlignment.Left;
        line.HorizontalAlignment = HorizontalAlignment.Stretch;
        line.Padding = new Thickness(Sizes.Edge, Sizes.Gap);
        return line;
    }

    private Control Choice() => Ui.Padded(
        Ui.Wrapped(
            Ui.Opener(ProjectPipelineRunRules.ScopeName(_page.Scope), "whose runs", () => _shell.Navigation.Push(new RunScopeSheet())),
            Ui.Opener(_page.Pipeline?.Name ?? "All pipelines", "which pipeline", () => _shell.Navigation.Push(new RunPipelineSheet()))),
        Sizes.SmallGap,
        0);
}

/// <summary>Whose runs are shown.</summary>
internal sealed class RunScopeSheetView : SheetView
{
    private readonly PipelinesPage _page;

    internal RunScopeSheetView(Shell shell, PhoneSession session)
        : base(shell, "Whose runs")
    {
        _page = session.Pipelines;
        Fill(Rows, Row(PipelineRunScope.Mine, "the ones you started"), Row(PipelineRunScope.Everyone, "all of the project"));
    }

    internal override bool IsOf(Screen screen) => screen is RunScopeSheet;

    private Control Row(PipelineRunScope scope, string note) => Choice(ProjectPipelineRunRules.ScopeName(scope), note, _page.Scope == scope, () =>
    {
        _page.Show(scope);
        Close();
    });
}

/// <summary>Which pipeline is shown: those that ran, and all.</summary>
internal sealed class RunPipelineSheetView : SheetView
{
    private readonly PipelinesPage _page;
    // Hiding moves the rows, and so does the read after it: a second tap in the same place is not for the next pipeline.
    private readonly MovedRows _moved;

    internal RunPipelineSheetView(Shell shell, PhoneSession session)
        : base(shell, "Pipelines")
    {
        _page = session.Pipelines;
        _moved = new MovedRows(session.Time);
        _page.Changed += Draw;
        Draw();
        _ = _page.NameHiddenAsync();
    }

    internal override bool IsOf(Screen screen) => screen is RunPipelineSheet;

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        var (shown, hidden) = (_page.Pipelines, _page.HiddenPipelines);
        _moved.Drawn([.. shown.Select(p => $"pipeline {p.Id}"), .. hidden.Select(p => $"hidden {p.Id}")]);
        List<Control> rows = [All(), .. shown.Select(Shown)];
        if (hidden.Count > 0)
        {
            rows.Add(Part("hidden", [], () => Ui.Section("Hidden")));
            rows.AddRange(hidden.Select(Hidden));
        }

        Fill(Rows, rows);
    }

    private Control All() => Part("all", [_page.Pipeline?.Id], () => Choice("All pipelines", null, _page.Pipeline is null, () =>
    {
        _page.Show((PipelineChoice?)null);
        Close();
    }));

    private Control Shown(PipelineChoice pipeline)
    {
        var note = pipeline.Runs is not { } runs ? "not read yet" : runs == 1 ? "1 run" : $"{Ui.Count(runs)} runs";
        var isShown = _page.Pipeline?.Id == pipeline.Id;
        return Part($"pipeline {pipeline.Id}", [pipeline.Name, note, isShown], () =>
        {
            var choose = Choice(pipeline.Name, note, isShown, () =>
            {
                _page.Show(pipeline);
                Close();
            });
            return WithEye(choose, "Icon.Eye", $"Hide {pipeline.Name}", () => _page.Hide(pipeline));
        });
    }

    private Control Hidden(PipelineChoice pipeline) => Part($"hidden {pipeline.Id}", [pipeline.Name], () =>
    {
        var name = Ui.Text(pipeline.Name, colour: "Text.Secondary");
        name.VerticalAlignment = VerticalAlignment.Center;
        // The names of all rows begin at one line.
        var mark = Ui.Icon("Icon.Check");
        mark.Opacity = 0;
        var words = new Border { Child = Ui.Row(Sizes.IconGap, mark, name), Padding = new Thickness(Sizes.Edge, Sizes.IconGap), MinHeight = Sizes.Touch, BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
        return WithEye(words, "Icon.EyeOff", $"Show {pipeline.Name}", () => _page.Unhide(pipeline));
    });

    // The row and its eye are two controls beside each other, so that each has its own name and its own tap.
    private Grid WithEye(Control row, string icon, string name, Action tap)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        // As high as the eye's cell, so that the two lines meet.
        if (row is Button button)
        {
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
        }

        grid.Children.Add(row);
        var eye = Ui.Flat(Ui.Icon(icon, Sizes.BarIcon), () =>
        {
            if (_moved.AreStill)
            {
                tap();
            }
        }, name);
        eye.Width = eye.Height = Sizes.Touch;
        eye.Padding = default;
        eye.VerticalAlignment = VerticalAlignment.Center;

        // The line under the row goes on under the eye.
        var end = new Border { Child = eye, Padding = new Thickness(0, 0, Sizes.SmallGap, 0), BorderThickness = new Thickness(0, 0, 0, 1) }
            .Token(Border.BorderBrushProperty, "Border.Subtle");
        grid.Children.Add(end.At(column: 1));
        return grid;
    }
}
