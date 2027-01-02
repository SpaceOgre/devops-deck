using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>A stage whose menu opens: in the list, or on its box of the picture.</summary>
public sealed record StageMenuRequest(string RefName, bool OnBox);

/// <summary>One thing a stage can be asked, for the palette: the chosen stage's, or that of the button with the keyboard.</summary>
public sealed record StageRerunEntry(ActionDescriptor Action, string Title, string Detail, Action Start);

/// <summary>
/// The Rerun menu of each stage of the selected run: on its row, on its box, and for the chosen stage in the palette. What it
/// holds is worked out when it opens (<see cref="StageRerunRules"/>), and looked at again when an entry is chosen, so an open
/// menu never acts on a run that was read anew as something else.
/// </summary>
public sealed class StageRerunMenus
{
    /// <summary><c>stage-menu:Smoke tests</c>: opens the menu on that stage's row.</summary>
    public const string MenuAction = "stage-menu";

    /// <summary><c>stage-box-menu:Smoke tests</c>: opens it on the stage's box.</summary>
    public const string BoxMenuAction = "stage-box-menu";

    private sealed record Subject(PipelineRunSnapshot Run, StageSnapshot Stage);

    private readonly Func<PipelineRunSnapshot?> _run;
    private readonly RunStagePicture _picture;
    private readonly BoundActions<Subject> _bound;
    private Subject? _subject;
    private StageMenuRequest? _asked;

    /// <param name="run">The selected run.</param>
    /// <param name="picture">Which stage is chosen, and which waits for which.</param>
    /// <param name="actions">Asks and sends.</param>
    /// <param name="claim">Told when one starts: the selected run is the user's from then on.</param>
    /// <param name="connection">The run's connection.</param>
    /// <param name="prepare">Reads what the rerun deploys, then gives its request (null when stopped).</param>
    public StageRerunMenus(
        Func<PipelineRunSnapshot?> run,
        RunStagePicture picture,
        ActionPipeline actions,
        Action claim,
        Func<ActiveConnection> connection,
        Func<PipelineRunSnapshot, StagesRunAgain, StageRerunKind, Task<ActionRequest?>> prepare)
    {
        ArgumentNullException.ThrowIfNull(prepare);
        _run = run ?? throw new ArgumentNullException(nameof(run));
        _picture = picture ?? throw new ArgumentNullException(nameof(picture));
        _bound = new BoundActions<Subject>(actions, () => _subject, claim, connection);
        _bound.Add(PipelineActions.RerunStageFailed, s => Check(s, wholeStage: false), s => Prepare(s, wholeStage: false));
        _bound.Add(PipelineActions.RerunWholeStage, s => Check(s, wholeStage: true), s => Prepare(s, wholeStage: true));

        ActionAvailability Check(Subject subject, bool wholeStage) => KindOf(subject, wholeStage) is { } kind
            ? RerunStage.Check(subject.Run, subject.Stage.RefName, kind)
            : ActionAvailability.Unavailable("The stage cannot be run again like this.");

        Task<ActionRequest?> Prepare(Subject subject, bool wholeStage) =>
            prepare(subject.Run, StagesRunAgain.Of(subject.Stage, subject.Run.Stages!, _picture.Declared), KindOf(subject, wholeStage)!.Value);
    }

    /// <summary>The view opens a stage's menu (<see cref="MenuAction"/>, <see cref="BoxMenuAction"/>).</summary>
    public event EventHandler? MenuRequested;

    /// <summary>The menu asked for, once: a view that is made after the request opens it too.</summary>
    public StageMenuRequest? TakeMenuRequest()
    {
        var asked = _asked;
        _asked = null;
        return asked;
    }

    /// <summary>The menu's lines for a stage: none when it cannot be run again.</summary>
    public IReadOnlyList<MenuEntry> EntriesFor(string refName)
    {
        ArgumentNullException.ThrowIfNull(refName);
        return _run() is not { } run || StageRerunRules.Of(run, refName) is not StageRerunChoices choices
            ? []
            :
            [
                .. choices.Kinds.Select(kind => new MenuEntry(Label(kind), new RelayCommand(() => Start(run.Id, refName, kind), () => Now(run.Id, refName, kind) is not null))
                {
                    Name = ActionOf(kind).Name,
                    Note = StageRerunRules.Jobs(choices.Stage, kind),
                }),
            ];
    }

    /// <summary>
    /// The stage whose Rerun button has the keyboard, or had it last in this pane (the palette takes it), by its reference
    /// name: what the palette is about where no box can be chosen. Null for none.
    /// </summary>
    public string? Focused { get; set; }

    private string? About => _picture.Chosen ?? Focused;

    /// <summary>The palette's entries for the chosen stage, or the one whose button has the keyboard; none without one.</summary>
    public IReadOnlyList<StageRerunEntry> ForChosen() =>
        About is not { } chosen || _run() is not { } run || StageRerunRules.Of(run, chosen) is not StageRerunChoices choices
            ? []
            :
            [
                .. choices.Kinds.Select(kind => new StageRerunEntry(
                    ActionOf(kind),
                    kind switch
                    {
                        StageRerunKind.FailedJobs => $"Stage {choices.Stage.Name}: rerun failed jobs",
                        StageRerunKind.WholeStage => $"Stage {choices.Stage.Name}: rerun the whole stage",
                        StageRerunKind.Retry => $"Stage {choices.Stage.Name}: retry stage",
                    },
                    StageRerunRules.Jobs(choices.Stage, kind),
                    () => Start(run.Id, chosen, kind))),
            ];

    /// <summary>
    /// Starts one by name: <c>rerun-stage-failed:Smoke tests</c>, <c>rerun-stage:Smoke tests</c>, or opens a menu. Null for a
    /// name that is none of them; false when the stage is unknown or cannot be asked that.
    /// </summary>
    public bool? StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var (verb, argument) = name.Split(':', 2) is [var v, var a] ? (v, a.Trim()) : (name, null);
        var isMenu = Is(verb, MenuAction) || Is(verb, BoxMenuAction);
        var wholeStage = PipelineActions.RerunWholeStage.Is(verb);
        if (!isMenu && !wholeStage && !PipelineActions.RerunStageFailed.Is(verb))
        {
            return null;
        }

        if (_run() is not { Stages: { } stages } run
            || stages.FirstOrDefault(s => argument is null ? s.RefName == About : Is(s.Name, argument)) is not { } stage
            || StageRerunRules.Of(run, stage.RefName) is not StageRerunChoices)
        {
            return false;
        }

        if (isMenu)
        {
            _asked = new StageMenuRequest(stage.RefName, Is(verb, BoxMenuAction));
            MenuRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return KindOf(new Subject(run, stage), wholeStage) is { } kind && Start(run.Id, stage.RefName, kind);

        static bool Is(string text, string other) => string.Equals(text, other, StringComparison.OrdinalIgnoreCase);
    }

    private bool Start(int runId, string refName, StageRerunKind kind)
    {
        if (Now(runId, refName, kind) is not { } subject)
        {
            return false;
        }

        // Also while another is asked or sent: that one was given its own subject, and Start then only says that it is busy.
        _subject = subject;
        return _bound.Start(ActionOf(kind).Name);
    }

    // The run as it is now, when it is still the one the menu was opened on and its stage can still be asked that.
    private Subject? Now(int runId, string refName, StageRerunKind kind) =>
        _run() is { } run && run.Id == runId && StageRerunRules.Of(run, refName) is StageRerunChoices choices && choices.Kinds.Contains(kind)
            ? new Subject(run, choices.Stage)
            : null;

    private static StageRerunKind? KindOf(Subject subject, bool wholeStage) =>
        StageRerunRules.Of(subject.Run, subject.Stage.RefName) is StageRerunChoices choices
            ? choices.Kinds.Where(k => StageRerunRules.AllJobs(k) == wholeStage).Select(k => (StageRerunKind?)k).FirstOrDefault()
            : null;

    private static ActionDescriptor ActionOf(StageRerunKind kind) =>
        StageRerunRules.AllJobs(kind) ? PipelineActions.RerunWholeStage : PipelineActions.RerunStageFailed;

    private static string Label(StageRerunKind kind) => kind switch
    {
        StageRerunKind.FailedJobs => PipelineActions.RerunStageFailed.Label,
        StageRerunKind.WholeStage => PipelineActions.RerunWholeStage.Label,
        StageRerunKind.Retry => PipelineActions.RetryStage.Label,
    };
}
