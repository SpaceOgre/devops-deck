using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
public sealed partial class ApprovalDetailViewModel : ObservableObject, IPaneRefresh, IDisposable
{
    /// <summary><c>--action</c> and palette name: lists the work items that are new in what the approval deploys.</summary>
    public const string ShowNewAction = "show-new-items";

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
        Top = new ApprovalPaneTop(this);
        _lists = lists ?? throw new ArgumentNullException(nameof(lists));
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _afterAnswer = afterAnswer;
        Selection = new RowSelection<ApprovalRowViewModel>(rows ?? throw new ArgumentNullException(nameof(rows)), row => row.Id);
        Selection.SelectionChanged += OnSelectionChanged;
        Selection.SelectedRowChanged += OnSelectedRowChanged;

        // StartAction (palette, keys, --action) reads them.
        _bound = new BoundActions<ApprovalSnapshot>(actions, () => Selected?.Snapshot, Selection.Claim, () => _lists.Connection);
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

    /// <summary>What is new in what the approval deploys, read once it has been selected for a moment.</summary>
    public required ApprovalNews News
    {
        get;
        init
        {
            field = value ?? throw new ArgumentNullException(nameof(value));
            field.Shown += OnNewsShown;
        }
    }

    /// <summary>What the pane shows above its sections.</summary>
    public ApprovalPaneTop Top { get; }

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
    /// approval, then the newer run the warning names, then the new work items while they are listed. The view shows each
    /// where it belongs.
    /// </summary>
    public LinkCursor Links { get; }

    /// <summary>The run waiting, as the pane's link; none when it is not known.</summary>
    public IReadOnlyList<CursorItem> RunLinks { get; private set; } = [];

    /// <summary>The newer run, as the attention box's button; null without one.</summary>
    public CursorItem? NewerLink { get; private set; }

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
    public bool StartAction(string name)
    {
        if (!string.Equals(name, ShowNewAction, StringComparison.OrdinalIgnoreCase))
        {
            return _bound.Start(name);
        }

        // They are in the card of the versions: without it there is nowhere to show them.
        if (!Top.HasTargets || !News.HasAny)
        {
            return false;
        }

        News.IsOpen = true;
        return true;
    }

    /// <summary>When the approval's list was last read, and whether that failed.</summary>
    internal (DateTimeOffset? At, bool Failed) LastRead => _lists.LastRead;

    internal bool CanStart(string name) => _bound.CanRun(name);

    /// <summary>F5: what is new is read again. The approval itself is the list's, or the tab's.</summary>
    public bool RefreshInPane(long since) => News.ReadAgain(since);

    /// <summary>Only this pane: the approvals are read again too, since what it shows comes with them.</summary>
    public bool RefreshFocused(long since)
    {
        _lists.RefreshNow();
        RefreshInPane(since);
        return true;
    }

    public Task WhenReadAsync() => News.WhenReadAsync();

    [RelayCommand]
    private Task OpenRunAsync() => RunLinks is [var run] ? Links.OpenAsync(run) : Task.CompletedTask;

    public void Dispose()
    {
        News.Shown -= OnNewsShown;
        News.Dispose();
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

    private void OnNewsShown(object? sender, EventArgs e)
    {
        ShowLinks(keep: true);
        Top.Refresh();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        News.Follow(Selected?.Snapshot);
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
            News.Follow(Selected?.Snapshot);
            Refresh();
            ShowLinks(keep: true);
        }
    }

    private void ShowLinks(bool keep)
    {
        var links = new List<ItemLink>();
        var (runs, newerRuns) = (0, 0);
        if (Selected?.Snapshot is { } approval)
        {
            if (approval.Run is { } run)
            {
                links.Add(new ItemLink(
                    PipelineRunItemTab.RefOf(run.Id, _lists.Connection.ItemProject), KindIcons.PipelineRun, null, run.RunName, run.Pipeline, "the run waiting",
                    () => _actions.RunAsync(OpenPipelineRunInBrowser.Create(_lists.Connection, run, _launcher))));
                runs = 1;
            }

            // The box says why while it can still deploy: without that there is no button either.
            if (approval.Newer is { } newer && ApprovalAttention.CanStillDeploy(approval))
            {
                // Its name is the pipeline's and the run's: the row shows the run's alone beside the pipeline.
                var prefix = approval.Pipeline + " ";
                var runName = newer.Name.StartsWith(prefix, StringComparison.Ordinal) ? newer.Name[prefix.Length..] : newer.Name;
                links.Add(new ItemLink(
                    PipelineRunItemTab.RefOf(newer.Id, _lists.Connection.ItemProject), KindIcons.PipelineRun, null, runName, approval.Pipeline, newer.IsByVersion ? "newer run" : "run queued later",
                    () => _actions.RunAsync(OpenPipelineRunInBrowser.Create(_lists.Connection, newer.Id, newer.Name, _launcher))));
                newerRuns = 1;
            }
        }

        // Only what can be seen: the card is gone while the targets are not read, as after my answer.
        var isListed = News.IsOpen && Top.HasTargets;
        var news = isListed ? News.Blocks : [];
        links.AddRange(news.SelectMany(b => b.Contents.Items).Select(LinkOf));
        Links.Reset(links, keep, (a, b) => a is ItemLink x && b is ItemLink y && x.Ref == y.Ref);

        // Each part of the pane shows its own.
        RunLinks = [.. Links.Items.Take(runs)];
        NewerLink = newerRuns > 0 ? Links.Items[runs] : null;
        var from = runs + newerRuns;
        foreach (var block in News.Blocks)
        {
            block.Links = isListed ? [.. Links.Items.Skip(from).Take(block.Contents.Items.Count)] : [];
            from += block.Links.Count;
        }

        OnPropertyChanged(nameof(RunLinks));
        OnPropertyChanged(nameof(NewerLink));
    }

    private ItemLink LinkOf(NewWorkItem item)
    {
        var id = item.Id.ToString(CultureInfo.InvariantCulture);
        var name = $"{item.Type} {id}";
        return new ItemLink(
            _lists.Connection.Item(ItemKinds.WorkItem, id), item.IconKey, item.Colour, name, item.Title,
            item.Under is { } under ? $"under {under}" : item.IsNew ? string.Empty : "no new commit of its own",
            () => _actions.RunAsync(ActionRequest.OpenInBrowser(name, "the work item's", item.Web, _launcher.OpenAsync)));
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(UnavailableReason));
        _bound.Refresh();
        Top.Refresh();
    }
}
