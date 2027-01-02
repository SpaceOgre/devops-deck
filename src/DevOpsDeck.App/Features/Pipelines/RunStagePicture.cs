using System.Collections.Concurrent;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>How the pane shows which stage waits for which.</summary>
public enum StagePictureMode
{
    /// <summary>Not known, or not asked: the list as it is without it.</summary>
    None,

    /// <summary>Boxes in columns above the list.</summary>
    Boxes,

    /// <summary>Lines at the left of the list's rows, with the words.</summary>
    Lanes,

    /// <summary>The words alone: more lanes than fit.</summary>
    Words,
}

/// <summary>The sizes the boxes are laid out with (<c>Size.StageBox.*</c>).</summary>
public sealed record StageBoxSizes(double Min, double Max, double Gap, double Height, double RowGap)
{
    public static StageBoxSizes Standard { get; } = new(120, 180, 38, 46, 12);

    /// <summary>The most boxes in one column before the lanes are used.</summary>
    public const int MostInColumn = 8;

    /// <summary>Whether boxes of the smallest width fit in <paramref name="width"/>.</summary>
    public bool Fits(StageBoxes boxes, double width)
    {
        ArgumentNullException.ThrowIfNull(boxes);
        return boxes.Tallest <= MostInColumn && (boxes.Columns * Min) + ((boxes.Columns - 1) * Gap) <= width;
    }

    /// <summary>
    /// The box width for the room there is, a whole number: a broken one is rounded up at each box, and the last one's edge
    /// was then cut off.
    /// </summary>
    public double WidthFor(int columns, double width) => Math.Clamp(Math.Floor((width - ((columns - 1) * Gap)) / columns), Min, Max);
}

/// <summary>A box of the picture: what the list says of the stage, and whether the chosen one waits for it.</summary>
public sealed partial class StageBoxItem(string refName) : ObservableObject
{
    public string RefName { get; } = refName;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string State { get; set; } = string.Empty;

    [ObservableProperty]
    public partial StatusKind Status { get; set; }

    /// <summary>What a screen reader hears: <c>Deploy to Prod, not started, after Smoke tests and Deploy to Demo</c>.</summary>
    [ObservableProperty]
    public partial string Spoken { get; set; } = string.Empty;

    /// <summary>The whole name, its state and what it waits for.</summary>
    [ObservableProperty]
    public partial string Tip { get; set; } = string.Empty;

    /// <summary>This is the chosen stage.</summary>
    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    /// <summary>The chosen stage waits for this one.</summary>
    [ObservableProperty]
    public partial bool IsLit { get; set; }
}

/// <summary>
/// Which stage of the selected run waits for which, on the Stages tab: the picture's boxes, or the lanes and words of the
/// list's rows. What the run's YAML says is read only for a run that is selected and has two or more stages
/// (<see cref="StageLists"/>); it never delays the stages, and a failure says nothing.
/// </summary>
public sealed partial class RunStagePicture : ObservableObject, IDisposable
{
    private readonly Func<StageLists> _lists;
    private readonly SelectionLoad _read = new();
    private PipelineRunRowViewModel? _row;
    private DeclaredStages? _declared;
    private DeclaredStages? _held;
    private StageBoxes? _boxes;
    private StageLanes? _lanes;
    private string? _chosen;
    private bool _touched;
    private int? _readingFor;
    private IReadOnlyList<StageSnapshot>? _askedFor;
    private double _width;

    // One per stage for as long as the run is shown. Concurrent, as without a UI thread (a test) two reads may end at once.
    private readonly ConcurrentDictionary<string, StageHead> _heads = new(StringComparer.Ordinal);

    /// <summary><c>choose-stage:Deploy to Prod</c>: chooses that stage's box of the picture (and shows the Stages tab).</summary>
    public const string ChooseStageAction = "choose-stage";

    private readonly Action _rowsChanged;

    private readonly Func<DateTimeOffset> _now;

    public RunStagePicture(Func<StageLists> lists, Func<DateTimeOffset> now, Action rowsChanged)
    {
        _now = now ?? throw new ArgumentNullException(nameof(now));
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _rowsChanged = rowsChanged ?? throw new ArgumentNullException(nameof(rowsChanged));
    }

    partial void OnRowsChanged(IReadOnlyList<StageRow> value) => _rowsChanged();

    /// <summary>The stage rows as the list shows them: in the lanes' order, with their lines and words.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<StageRow> Rows { get; private set; } = [];

    /// <summary>The boxes, one per stage in the run's order.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<StageBoxItem> Items { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBoxes))]
    public partial StagePictureMode Mode { get; private set; }

    /// <summary>How the boxes stand; null while there is no picture.</summary>
    public StageBoxes? Boxes => _boxes;

    /// <summary>The graph behind it; null while there is no picture.</summary>
    public StageGraph? Graph { get; private set; }

    /// <summary>What the run's YAML says, also while it waits to be shown; null while it is not known.</summary>
    public DeclaredStages? Declared => _declared ?? _held;

    public bool ShowsBoxes => Mode == StagePictureMode.Boxes;

    public StageBoxSizes Sizes { get; set; } = StageBoxSizes.Standard;

    /// <summary>The chosen stage's reference name, or null.</summary>
    public string? Chosen => _chosen;

    /// <summary>Raised when a box is chosen: the view scrolls the list to the stage, named by its reference name.</summary>
    public event EventHandler<string>? ScrollRequested;

    /// <summary>The boxes or the lines changed: the drawing is made again.</summary>
    public event EventHandler? Redrawn;

    /// <summary>Completes once the read under way has ended (tests and screenshots wait for it).</summary>
    public Task Loaded => _read.Loaded;

    /// <summary>The YAML is read once the stages are known, so it is waited for after <paramref name="others"/>.</summary>
    public async Task LoadedAfter(Task others)
    {
        await others;
        await Loaded;
    }

    /// <summary>A tab of the pane is shown: with the Stages tab, what was held back shows.</summary>
    public void TabShown(RunPaneTab tab)
    {
        if (tab == RunPaneTab.Stages)
        {
            Release();
        }
    }

    /// <summary>Chooses the stage a <see cref="ChooseStageAction"/> names; false for another action or an unknown stage.</summary>
    public bool ChooseFor(string action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Split(':', 2) is not [var verb, var name] || !string.Equals(verb, ChooseStageAction, StringComparison.OrdinalIgnoreCase)
            || Items.FirstOrDefault(i => string.Equals(i.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } box)
        {
            return false;
        }

        Choose(box.RefName);
        return true;
    }

    /// <summary>The width the Stages tab has for the picture.</summary>
    public double Width
    {
        get => _width;
        set
        {
            if (value != _width)
            {
                _width = value;
                Arrange();
            }
        }
    }

    /// <summary>
    /// The user scrolled or clicked in the Stages tab: a picture that arrives now would move the list under the pointer, so
    /// it waits until the tab or the run is shown again.
    /// </summary>
    public void Touched() => _touched = true;

    /// <summary>The tab is shown again: what was held back shows.</summary>
    public void Release()
    {
        _touched = false;
        if (_held is { } held)
        {
            _held = null;
            Apply(held);
        }
    }

    /// <summary>
    /// The run was read again (a list's refresh, F5): a YAML that could not be read is asked for once more, and the times
    /// of what runs are those of now.
    /// </summary>
    public void Refreshed(PipelineRunRowViewModel? row)
    {
        // A run that goes on has its stages read with it, and their arrival asks.
        if (row?.Snapshot?.IsActive == false)
        {
            _askedFor = null;
        }

        Show(row);
    }

    /// <summary>Follows the selected run and its stages (again after each refresh).</summary>
    public void Show(PipelineRunRowViewModel? row)
    {
        if (!ReferenceEquals(row, _row))
        {
            var isSameRun = row is not null && row.Id == _row?.Id;
            _row = row;
            if (!isSameRun)
            {
                _read.Stop();
                _readingFor = null;
                _askedFor = null;
                _declared = _held = null;
                _chosen = null;
                _touched = false;
                _heads.Clear();
            }
        }

        if (_row?.Snapshot?.Stages is { } stages && StageGraph.CanHave(stages))
        {
            if (_declared is null && _held is null)
            {
                Read(_row);
            }
        }

        Build();
    }

    private void Read(PipelineRunRowViewModel row)
    {
        var lists = _lists();
        if (lists.IsKnown(row.Id, out var known))
        {
            _declared = _touched ? null : known;
            _held = _touched ? known : null;
            return;
        }

        // Once for the stages as read: after a failure the next refresh asks again, not the next notification of this one.
        if (_readingFor == row.Id || ReferenceEquals(_askedFor, row.Snapshot?.Stages))
        {
            return;
        }

        _readingFor = row.Id;
        _askedFor = row.Snapshot?.Stages;
        var finished = row.Snapshot?.IsActive == false;
        _read.Start(
            ct => lists.ReadAsync(row.Id, finished, ct),
            stages =>
            {
                _readingFor = null;
                if (stages is null)
                {
                    return;
                }

                if (_touched)
                {
                    _held = stages;
                    return;
                }

                Apply(stages);
            },
            "Could not load the run's YAML",
            _ => _readingFor = null);
    }

    private void Apply(DeclaredStages stages)
    {
        _declared = stages;
        Build();
    }

    // The graph, boxes and lanes of the stages as they are now; nothing when they do not fit what was read.
    private void Build()
    {
        var stages = _row?.Snapshot?.Stages;
        Graph = _declared is { } declared && stages is not null ? StageGraph.Match(declared, stages) : null;
        _boxes = Graph?.Boxes();
        _lanes = Kept(_lanes, Graph?.Lanes());
        // A run read again comes without its stages for a moment: the choice stays through that.
        if (_chosen is not null && stages is { Count: > 0 } && Graph is not null && !stages.Any(s => s.RefName == _chosen))
        {
            _chosen = null;
        }

        Items = Graph is null || stages is null ? [] : ItemsFor(stages);
        OnPropertyChanged(nameof(Boxes));
        Arrange();
        Redrawn?.Invoke(this, EventArgs.Empty);
    }

    // The lanes as they were when they are drawn the same, so that the rows that hold them are the same too.
    private static StageLanes? Kept(StageLanes? before, StageLanes? now)
    {
        return before is not null && now is not null && before.Count == now.Count && before.Rows.Count == now.Rows.Count
            && before.Rows.Zip(now.Rows).All(r => IsSame(r.First, r.Second))
            ? before
            : now;

        static bool IsSame(StageLaneRow a, StageLaneRow b) =>
            (a.Stage, a.Lane) == (b.Stage, b.Lane) && a.Through.SequenceEqual(b.Through) && a.In.SequenceEqual(b.In) && a.Out.SequenceEqual(b.Out);
    }

    private IReadOnlyList<StageBoxItem> ItemsFor(IReadOnlyList<StageSnapshot> stages)
    {
        var names = stages.Select(s => s.Name).ToList();
        var kept = Items.Count == stages.Count && Items.Select(i => i.RefName).SequenceEqual(stages.Select(s => s.RefName));
        var items = kept ? Items : [.. stages.Select(s => new StageBoxItem(s.RefName))];
        var chosen = IndexOfChosen(stages);
        var waited = chosen is { } c ? Graph!.WaitsFor(c) : [];
        for (var i = 0; i < stages.Count; i++)
        {
            var (item, stage) = (items[i], stages[i]);
            var time = StageTimes.StageTime(stage, _now());
            var state = time is null ? PipelineRunRules.StateText(stage) : $"{PipelineRunRules.StateText(stage)}, {time}";
            var after = Graph!.After(i, names);
            item.Name = stage.Name;
            item.State = StageTimes.StageBoxLine(stage, _now());
            item.Status = PipelineRunRules.Status(stage);
            item.Spoken = after is null ? $"{stage.Name}, {state}" : $"{stage.Name}, {state}, {after}";
            item.Tip = after is null ? $"{stage.Name}\n{state}" : $"{stage.Name}\n{state}\n{after}";
            item.IsChosen = i == chosen;
            item.IsLit = waited.Contains(i);
        }

        return items;
    }

    private int? IndexOfChosen(IReadOnlyList<StageSnapshot> stages)
    {
        for (var i = 0; i < stages.Count; i++)
        {
            if (stages[i].RefName == _chosen)
            {
                return i;
            }
        }

        return null;
    }

    // Which form, and the rows of the list in it.
    private void Arrange()
    {
        var run = _row?.Snapshot;
        IReadOnlyList<StageRow> rows =
        [
            .. (_row?.Stages ?? []).Select(row => row with
            {
                CanRerun = run is not null && StageRerunRules.Of(run, row.RefName) is StageRerunChoices,
                Head = HeadOf(row.RefName),
            }),
        ];
        var mode = StagePictureMode.None;
        if (Graph is not null && _lanes is not null && _row?.Snapshot?.Stages is { } stages && rows.Count == stages.Count)
        {
            mode = _boxes is not null && Sizes.Fits(_boxes, _width) ? StagePictureMode.Boxes : _lanes.Fits ? StagePictureMode.Lanes : StagePictureMode.Words;
            if (mode != StagePictureMode.Boxes)
            {
                var names = stages.Select(s => s.Name).ToList();
                rows = [.. _lanes.Rows.Select((lane, at) => rows[lane.Stage] with
                {
                    Lane = mode == StagePictureMode.Lanes ? lane : null,
                    Lanes = mode == StagePictureMode.Lanes ? _lanes.Count : 0,
                    // Without the lines, "waits for the row above" would look like "waits for nothing".
                    After = Graph.After(lane.Stage, at == 0 || mode == StagePictureMode.Words ? null : _lanes.Rows[at - 1].Stage, names),
                })];
            }
        }

        Mode = mode;

        // A choice without its boxes could not be seen, and would still take Esc.
        if (_chosen is not null && _width > 0 && mode is StagePictureMode.Lanes or StagePictureMode.Words)
        {
            _chosen = null;
            Light();
        }

        MarkHeads();

        if (!rows.SequenceEqual(Rows))
        {
            Rows = rows;
        }
    }

    /// <summary>A box was clicked: chooses the stage, lights what it waits for and goes to it in the list; again ends it.</summary>
    [RelayCommand]
    public void Choose(string? refName)
    {
        _chosen = refName == _chosen ? null : refName;
        Light();
        if (_chosen is { } chosen)
        {
            ScrollRequested?.Invoke(this, chosen);
        }
    }

    /// <summary>Ends the choice (Esc).</summary>
    [RelayCommand(CanExecute = nameof(HasChoice))]
    private void Unchoose() => Choose(_chosen);

    private bool HasChoice() => _chosen is not null;

    private StageHead HeadOf(string refName) => _heads.GetOrAdd(refName, static _ => new StageHead());

    private void MarkHeads()
    {
        foreach (var (refName, head) in _heads)
        {
            head.IsChosen = refName == _chosen;
        }
    }

    private void Light()
    {
        MarkHeads();
        UnchooseCommand.NotifyCanExecuteChanged();
        if (Graph is not null && _row?.Snapshot?.Stages is { } stages)
        {
            var chosen = IndexOfChosen(stages);
            var waited = chosen is { } c ? Graph.WaitsFor(c) : [];
            for (var i = 0; i < Items.Count; i++)
            {
                Items[i].IsChosen = i == chosen;
                Items[i].IsLit = waited.Contains(i);
            }

            Redrawn?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => _read.Dispose();
}
