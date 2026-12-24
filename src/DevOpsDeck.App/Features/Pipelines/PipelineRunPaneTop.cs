using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// What a pipeline run's pane shows above its tabs (<see cref="PipelineRunDetailViewModel.Top"/>): what needs attention
/// first, what the row of buttons says, and More. The actions, their checks and requests are the pane's.
/// </summary>
public sealed partial class PipelineRunPaneTop : ObservableObject
{
    private readonly PipelineRunDetailViewModel _pane;

    internal PipelineRunPaneTop(PipelineRunDetailViewModel pane)
    {
        _pane = pane;
        pane.Tests.PropertyChanged += OnTestsChanged;
        pane.Selection.KeptRead.PropertyChanged += (_, _) => RefreshRead();
    }

    private PipelineRunSnapshot? Run => _pane.Selected?.Snapshot;

    /// <summary>What "New tag…" opens its dialog with; null: a pane built alone, which opens none.</summary>
    public TagContext? Tagging { get; set; }

    /// <summary>New tag…: the commit it built, on its branch.</summary>
    public BoundAction? NewTag { get; private set; }

    /// <summary>Adds "New tag…" to the pane's actions.</summary>
    internal void AddNewTag(BoundActions<PipelineRunSnapshot> actions, Func<ActiveConnection> connection) =>
        NewTag = actions.Add(PipelineActions.NewTag, TagPipelineRun.Check, async run =>
            Tagging is { } tagging ? await NewGitTag.CreateAsync(tagging, connection(), TagPipelineRun.StartOf(run)) : null);

    /// <summary>
    /// The latest read of the run, its list or its stages failed, or it is still going and much older than its list: the time
    /// in the header stands out. A finished run does not get old.
    /// </summary>
    public bool IsReadOld
    {
        get
        {
            if (_pane.Selected is not { } row)
            {
                return false;
            }

            var (at, failed) = _pane.LastRead;
            var kept = _pane.Selection.KeptRead;
            return failed || kept.Failed || _pane.Timeline.Failed
                || (_pane.IsActive && PaneAttention.IsMuchOlder(row.FetchedAt, at) && !kept.IsLoading);
        }
    }

    /// <summary>What needs attention first, or null.</summary>
    public RunAttention? Attention => Run is { } run
        ? RunAttention.Of(run, _pane.Tests.CurrentTests)
        : null;

    /// <summary>The commit it built; null when the run gives none.</summary>
    public string? Commit => _pane.Selected is { HasCommit: true } row ? row.CommitLine : null;

    /// <summary>How many stages the first tab holds, or jobs for a run without stages; null while they are not known.</summary>
    public string? StagesCount => _pane.Selected is { Stages.Count: > 0 } row ? row.SectionCount.ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>The pane's own lines of More.</summary>
    public IReadOnlyList<MenuEntry> More => Run is null ? [] :
    [
        .. _pane.CanSendToClaude ? [new MenuEntry("Send to Claude…", _pane.SendToClaudeCommand) { Name = PipelineRunDetailViewModel.SendToClaudeAction }] : Array.Empty<MenuEntry>(),
        MenuEntry.For(NewTag!),
        MenuEntry.For(_pane.CopyIdAction),
        MenuEntry.For(_pane.CopyLinkAction),
        MenuEntry.For(_pane.OpenAction),
    ];

    /// <summary>What is being read before a dialog opens, beside the buttons.</summary>
    public string? Note => Lines(_pane.RerunPreparing, _pane.RunNewPreparing);

    /// <summary>Why the first button is off, and Run new (a deploy pipeline's runs start on the Deployments page).</summary>
    public string? Reason => Lines(
        _pane.IsActive ? _pane.CancelAction.UnavailableReason : _pane.RerunFailedJobsAction.UnavailableReason, _pane.RunNewAction.UnavailableReason);

    /// <summary>The box's button: the failed tests, or the failed job.</summary>
    [RelayCommand]
    private void ShowCause()
    {
        if (Attention?.Action is { } action)
        {
            _pane.StartAction(action);
        }
    }

    /// <summary>A dialog's read began or ended.</summary>
    internal void RefreshNote() => OnPropertyChanged(nameof(Note));

    /// <summary>The run or its list was read again, or could not be.</summary>
    internal void RefreshRead() => OnPropertyChanged(nameof(IsReadOld));

    /// <summary>Another run, or what is known of it changed.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);

    private void OnTestsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunTestsViewModel.CurrentTests))
        {
            OnPropertyChanged(nameof(Attention));
        }
    }

    private static string? Lines(params string?[] lines)
    {
        var said = lines.Where(l => !string.IsNullOrEmpty(l)).ToList();
        return said.Count == 0 ? null : string.Join('\n', said);
    }
}
