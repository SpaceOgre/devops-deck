using Avalonia;
using Avalonia.Controls;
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
    // Rows are drawn as far as they are scrolled to: a week can have hundreds.
    private const int Drawn = 50;

    private readonly Shell _shell;
    private readonly PhoneSession _session;
    private readonly TeamPages? _team;
    private readonly PipelinesPage _page;
    private readonly PlaceLineView _line = new();
    private readonly StackPanel _says = new();
    private readonly StackPanel _body;
    private readonly ScrollViewer _scroll;
    private int _drawn = Drawn;
    private object?[] _of = [];

    internal PipelinesView(Shell shell, PhoneSession session)
    {
        _shell = shell;
        _session = session;
        _team = session.Team;
        _page = session.Pipelines;
        Children.Add(PipelinesTop.Build(shell, session, _line, _says));
        (var whole, _body) = Scrolled(_page.RefreshAsync);
        _scroll = (ScrollViewer)_body.Parent!;
        _scroll.ScrollChanged += (_, _) =>
        {
            if (_drawn < _page.Running.Count + _page.Finished.Count && _scroll.Offset.Y + (2 * _scroll.Viewport.Height) > _scroll.Extent.Height)
            {
                _drawn += Drawn;
                Draw();
            }
        };
        Children.Add(whole.At(row: 1));
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => 
        screen is PlaceScreen { Place: Place.Pipelines } && PipelinesTop.IsShown(_session, _team, PipelinesTab.Runs);

    internal override void Opened() => _ = _page.OpenAsync();

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw()
    {
        // Another choice begins at its top; the same one, read again, stays where it is.
        object?[] of = [_page.Scope, _page.Pipeline?.Id];
        if (!of.SequenceEqual(_of))
        {
            (_of, _drawn, _scroll.Offset) = (of, Drawn, default);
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
            var (running, finished) = (_page.Running, _page.Finished);
            parts.Add(Part("choice", of, Choice));
            if (running.Count + finished.Count == 0)
            {
                parts.Add(Part("none", [_page.None], () => Line(_page.None)));
            }

            if (running.Count > 0)
            {
                parts.Add(Part("running", [running.Count], () => Ui.Section("Running", Ui.Count(running.Count))));
                parts.AddRange(running.Take(_drawn).Select(Row));
            }

            if (finished.Count > 0 && running.Count < _drawn)
            {
                parts.Add(Part("finished", [], () => Ui.Section("Finished")));
                parts.AddRange(finished.Take(_drawn - running.Count).Select(Row));
            }

            if (_page.Cut is { } cut && _drawn >= running.Count + finished.Count)
            {
                parts.Add(Part("cut", [cut], () => Line(cut)));
            }
        }

        Fill(_body, parts);
    }

    private Control Row(RunRow run) => Part($"run {run.Id}", [run], () => RunRows.Run(_shell, _session, run));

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

    internal RunPipelineSheetView(Shell shell, PhoneSession session)
        : base(shell, "Pipelines")
    {
        _page = session.Pipelines;
        _page.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is RunPipelineSheet;

    internal override void Closed() => _page.Changed -= Draw;

    private void Draw() => Fill(Rows, [Row("All pipelines", null, null), .. _page.Pipelines.Select(p => Row(p.Name, p.Runs == 1 ? "1 run" : $"{Ui.Count(p.Runs)} runs", p))]);

    private Control Row(string name, string? note, PipelineChoice? pipeline) =>
        Part($"pipeline {pipeline?.Id}", [name, note, _page.Pipeline?.Id], () => Choice(name, note, _page.Pipeline?.Id == pipeline?.Id, () =>
        {
            _page.Show(pipeline);
            Close();
        }));
}
