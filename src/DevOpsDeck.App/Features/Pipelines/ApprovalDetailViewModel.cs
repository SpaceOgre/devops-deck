using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The selected deploy approval and what can be done with it: part of the slice's public contract (the home page shows
/// <see cref="ApprovalDetailView"/>). Every answer goes through the app's <see cref="ActionPipeline"/> with a comment
/// field; an action that does not apply is disabled with its reason. After an answer the approvals and the runs refresh.
/// </summary>
public sealed partial class ApprovalDetailViewModel : ObservableObject, IDisposable
{
    private readonly IPipelineDetailHost _lists;
    private readonly ActionPipeline _actions;
    private readonly IUrlLauncher _launcher;
    private readonly ITextClipboard _clipboard;
    private readonly Action? _afterAnswer;
    private readonly BoundActions<ApprovalSnapshot> _bound;

    public ApprovalDetailViewModel(
        IPipelineDetailHost lists,
        ActionPipeline actions,
        IUrlLauncher launcher,
        ITextClipboard clipboard,
        Func<IReadOnlyList<ApprovalRowViewModel>> rows,
        Action? afterAnswer = null)
    {
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _afterAnswer = afterAnswer;
        Selection = new RowSelection<ApprovalRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Id);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;

        // StartAction (palette, keys, --action) reads them.
        _bound = new BoundActions<ApprovalSnapshot>(actions, () => Selected?.Snapshot, Selection.Claim);
        ApproveAction = _bound.Add(ApprovalActions.Approve, approval => WhileWaiting(ApproveDeployment.Check(approval)), approval => ApproveDeployment.Create(_lists.Connection, approval, AfterAnswer, DeployTargets));
        RejectAction = _bound.Add(ApprovalActions.Reject, approval => WhileWaiting(RejectDeployment.Check(approval)), approval => RejectDeployment.Create(_lists.Connection, approval, AfterAnswer));
        OpenAction = _bound.Add(ApprovalActions.Open, CheckOpenInBrowser, approval => approval.Run is { } run
            ? OpenPipelineRunInBrowser.Create(_lists.Connection, run, _launcher)
            : OpenPipelineRunInBrowser.Create(_lists.Connection, approval.RunId!.Value, approval.Pipeline, _launcher));
        CopyIdAction = _bound.Add(ApprovalActions.CopyId, CheckOpen, approval => CopyPipelineRun.Id(approval.Run!, _clipboard));
        CopyLinkAction = _bound.Add(ApprovalActions.CopyLink, CheckOpen, approval => CopyPipelineRun.Link(_lists.Connection, approval.Run!, _clipboard));
        Links = ItemLink.Cursor(() => _lists.Opener);
    }

    /// <summary>What the deploy targets run now, compared again when an approval is confirmed.</summary>
    public required IDeployTargetSource DeployTargets { get; init; }

    /// <summary>The selection, moved by j/k and kept when the list changes.</summary>
    public RowSelection<ApprovalRowViewModel> Selection { get; }

    /// <summary>The selected row.</summary>
    public ApprovalRowViewModel? Selected
    {
        get => Selection.Selected;
        set => Selection.Selected = value;
    }

    public bool HasSelection => Selection.HasSelection;

    /// <summary>
    /// The pane's links, walked by j/k and opened by Enter (beside) or Shift+Enter (the browser): the run waiting for the
    /// approval, then the newer run the warning names.
    /// </summary>
    public LinkCursor Links { get; }

    public BoundAction ApproveAction { get; }

    public BoundAction RejectAction { get; }

    /// <summary>Opens the approval's run; off when the approval does not say which run it is.</summary>
    public BoundAction OpenAction { get; }

    /// <summary>Copies the selected row's id (Ctrl+C with no text selected).</summary>
    public BoundAction CopyIdAction { get; }

    /// <summary>Copies the link to the selected row (Ctrl+Shift+C).</summary>
    public BoundAction CopyLinkAction { get; }

    /// <summary>Why Approve and Reject are disabled (the same reason for both: <see cref="AnswerApproval.Check"/>), or null.</summary>
    public string? UnavailableReason => ApproveAction.UnavailableReason;

    /// <summary>
    /// Starts the action named <paramref name="name"/> on the selected approval (an <see cref="ApprovalActions"/> name).
    /// False when the name is unknown or the action does not apply.
    /// </summary>
    public bool StartAction(string name) => _bound.Start(name);

    internal bool CanStart(string name) => _bound.CanRun(name);

    public void Dispose()
    {
        Selection.SelectionChanged -= OnSelectionChanged;
        Selection.SelectedRowChanged -= OnSelectedRowChanged;
        Selection.Dispose();
    }

    // A kept row left the list because it was answered or needs no answer: it can never be answered from there, also before
    // its own read has said so.
    private ActionAvailability WhileWaiting(ActionAvailability answer) => answer.CanRun && Selection.Kept is not null
        ? ActionAvailability.Unavailable("This approval no longer waits for you.")
        : answer;

    private void AfterAnswer()
    {
        _lists.RefreshNow();
        _afterAnswer?.Invoke();
    }

    private static ActionAvailability CheckOpen(ApprovalSnapshot approval) => approval.Run is null
        ? ActionAvailability.Unavailable("The approval does not say which run it belongs to.")
        : ActionAvailability.Available;

    // The page in the browser needs the run's id only, which the approval gives before the run is read.
    private static ActionAvailability CheckOpenInBrowser(ApprovalSnapshot approval) =>
        approval.RunId is null ? CheckOpen(approval) : ActionAvailability.Available;

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        Refresh();
        ShowLinks(keep: false);
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(HasSelection));
    }

    private void OnSelectedRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ApprovalRowViewModel.KeptReason))
        {
            Refresh();
        }

        if (e.PropertyName == nameof(ApprovalRowViewModel.Snapshot))
        {
            Refresh();
            ShowLinks(keep: true);
        }
    }

    private void ShowLinks(bool keep)
    {
        var links = new List<ItemLink>();
        if (Selected?.Snapshot is { } approval)
        {
            if (approval.Run is { } run)
            {
                links.Add(new ItemLink(
                    PipelineRunItemTab.RefOf(run.Id), KindIcons.PipelineRun, null, run.RunName, run.Pipeline, "the run waiting",
                    () => _actions.RunAsync(OpenPipelineRunInBrowser.Create(_lists.Connection, run, _launcher))));
            }

            if (approval.Newer is { } newer)
            {
                // Its name is the pipeline's and the run's: the row shows the run's alone beside the pipeline.
                var prefix = approval.Pipeline + " ";
                var runName = newer.Name.StartsWith(prefix, StringComparison.Ordinal) ? newer.Name[prefix.Length..] : newer.Name;
                links.Add(new ItemLink(
                    PipelineRunItemTab.RefOf(newer.Id), KindIcons.PipelineRun, null, runName, approval.Pipeline, newer.IsByVersion ? "newer run" : "run queued later",
                    () => _actions.RunAsync(OpenPipelineRunInBrowser.Create(_lists.Connection, newer.Id, newer.Name, _launcher))));
            }
        }

        Links.Reset(links, keep, (a, b) => a is ItemLink x && b is ItemLink y && x.Ref == y.Ref);
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(UnavailableReason));
        _bound.Refresh();
    }
}
