using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.PullRequests;

public partial class PullRequestDetailView : UserControl
{
    private PullRequestDetailViewModel? _detail;
    private bool _returnToTree;

    // A remembered offset not reached yet, because the tab's content was still shorter than it (threads load after the
    // selection): applied again as the content grows, until reached or the user scrolls.
    private (ScrollViewer Viewer, double Target)? _pending;
    private bool _settingOffset;

    // The thread kept in place on screen through an in-place update of the Comments tab's threads, and where it was: noted
    // before the update, held after it while the content's height still changes (a moved thread's new comment is laid
    // out later), until the reader scrolls or another pull request or tab is shown.
    private (ThreadRow Thread, double Top)? _anchor;
    private double _heldOffset;

    public PullRequestDetailView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        foreach (var scroll in Scrolls)
        {
            scroll.ScrollChanged += OnScrollChanged;
        }

        SizeChanged += (_, e) => _detail?.PaneWidth = e.NewSize.Width;
        TreeSplitter.DragCompleted += (_, _) => _detail?.SaveTreeWidth(DiffGrid.ColumnDefinitions[0].ActualWidth);
    }

    private ScrollViewer[] Scrolls => [OverviewScroll, CommentsScroll, BesideTree.ScrollViewer, CommitsScroll];

    private ScrollViewer ScrollOf(PullRequestTab tab) => tab switch
    {
        PullRequestTab.Comments => CommentsScroll,
        PullRequestTab.Files => BesideTree.ScrollViewer,
        PullRequestTab.Commits => CommitsScroll,
        PullRequestTab.Overview => OverviewScroll,
    };

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_detail is not null)
        {
            _detail.ExitFullPageDiff();
            _detail.PropertyChanged -= OnDetailChanged;
            _detail.Comments.ThreadMoved -= OnThreadMoved;
            _detail.Comments.Drafts.Revealed -= OnDraftRevealed;
            _detail.Comments.ThreadsReordering -= OnThreadsReordering;
            _detail.Comments.ThreadsReordered -= OnThreadsReordered;
            _detail.FileTreeFocusRequested -= OnFileTreeFocusRequested;
        }

        _detail = DataContext as PullRequestDetailViewModel;
        if (_detail is not null)
        {
            _detail.PropertyChanged += OnDetailChanged;
            _detail.Comments.ThreadMoved += OnThreadMoved;
            _detail.Comments.Drafts.Revealed += OnDraftRevealed;
            _detail.Comments.ThreadsReordering += OnThreadsReordering;
            _detail.Comments.ThreadsReordered += OnThreadsReordered;
            _detail.FileTreeFocusRequested += OnFileTreeFocusRequested;
            _detail.TreeLimits = new FileTreeLimits(
                Token("Size.FileTree", FileTreeLimits.Standard.Width),
                Token("Size.FileTree.Min", FileTreeLimits.Standard.Min),
                Token("Size.Diff.WithTree.Min", FileTreeLimits.Standard.DiffMin),
                Token("Size.Splitter", FileTreeLimits.Standard.Splitter),
                FileDiffViewModel.SideBySideMinWidth);
            if (Bounds.Width > 0)
            {
                _detail.PaneWidth = Bounds.Width;
            }

            LayOutTree();

            // Another project's pane, whose selection was made before this view had it.
            Restore();
        }
    }

    private double Token(string key, double fallback) =>
        this.TryFindResource(key, out var value) && value is double d ? d : fallback;

    // The tree's column beside the diff: its width from the rule (FileTreeLayout), at most what leaves the diff its minimum.
    private void LayOutTree()
    {
        if (_detail is null)
        {
            return;
        }

        var column = DiffGrid.ColumnDefinitions[0];
        var tree = _detail.TreeColumn;

        // Without a diff the tree has the whole width: no column for a diff beside it.
        DiffGrid.ColumnDefinitions[2].Width = _detail.IsDiffGridShown ? GridLength.Star : new GridLength(0);
        if (!_detail.IsDiffGridShown)
        {
            column.MinWidth = 0;
            column.MaxWidth = double.PositiveInfinity;
            column.Width = GridLength.Star;
            return;
        }

        if (!tree.Shown)
        {
            column.MinWidth = 0;
            column.MaxWidth = double.PositiveInfinity;
            column.Width = new GridLength(0);
            return;
        }

        var limits = _detail.TreeLimits;
        column.MinWidth = limits.Min;
        column.MaxWidth = double.IsNaN(_detail.PaneWidth) ? double.PositiveInfinity : Math.Max(limits.Min, _detail.PaneWidth - limits.Splitter - limits.DiffMin);
        column.Width = new GridLength(tree.Width);
    }

    // F (or Esc in the tree) moved the keys between the tree and the diff: the keyboard focus follows.
    private void OnFileTreeFocusRequested(object? sender, bool tree) =>
        Dispatcher.UIThread.Post(
            () =>
            {
                if (tree)
                {
                    BesideTree.FocusRows();
                }
                else
                {
                    DiffPane.FocusDiff();
                }
            },
            DispatcherPriority.Input);

    // The keyboard focus going into the tree beside the diff (a click, Tab) gives it the keys; into the diff, back.
    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (_detail is not { IsDiffGridShown: true } detail || e.Source is not Visual source)
        {
            return;
        }

        if (IsWithin(source, BesideTree))
        {
            detail.FollowFileTreeFocus(true);
        }
        else if (IsWithin(source, DiffPane))
        {
            detail.FollowFileTreeFocus(false);
        }
    }

    private static bool IsWithin(Visual element, Visual container) =>
        ReferenceEquals(element, container) || element.GetVisualAncestors().Any(a => ReferenceEquals(a, container));

    // Each pull request shows each tab where it was left (PaneMemory), at the top the first time; a refresh changes
    // nothing. A thread moved to with Shift+J / Shift+K is brought into view.
    private void OnDetailChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PullRequestDetailViewModel.Selected):
                EndFullPageWhenGone();
                _anchor = null;
                foreach (var scroll in Scrolls)
                {
                    SetOffset(scroll, 0);
                }

                Restore();
                break;
            case nameof(PullRequestDetailViewModel.Tab):
                _anchor = null;
                Restore();
                break;
            case nameof(PullRequestDetailViewModel.TreeColumn):
            case nameof(PullRequestDetailViewModel.PaneWidth):
            case nameof(PullRequestDetailViewModel.IsDiffGridShown):
                LayOutTree();
                break;
            case nameof(PullRequestDetailViewModel.IsDiffOpen):
                if (_detail is { IsDiffOpen: true } detail && IsEffectivelyVisible)
                {
                    var source = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
                    var keepTree = detail.IsFileTreeBeside && source is not null && IsWithin(source, BesideTree);
                    detail.FollowFileTreeFocus(keepTree);
                    if (!keepTree)
                    {
                        OnFileTreeFocusRequested(this, false);
                    }
                }

                break;
            case nameof(PullRequestDetailViewModel.IsFullPageDiff):
                ApplyFullPage();
                break;
        }
    }

    private void ApplyFullPage()
    {
        if (_detail is not { } detail)
        {
            return;
        }

        if (detail.IsFullPageDiff)
        {
            _returnToTree = detail.IsFileTreeFocused;
        }

        var restoreScroll = DiffPane.RememberScroll();
        RaiseEvent(new PaneExpansionEventArgs(detail.IsFullPageDiff ? detail.ExitFullPageDiff : null));
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(detail, _detail) || !IsEffectivelyVisible)
            {
                return;
            }

            if (!detail.IsFullPageDiff && _returnToTree && detail.IsFileTreeBeside)
            {
                BesideTree.FocusRows();
            }
            else if (detail.IsDiffOpen)
            {
                DiffPane.FocusDiff();
            }

            restoreScroll();
        }, DispatcherPriority.Loaded);
    }

    // A refresh may leave the selection empty for a moment: full page ends only when it is still empty once the refresh is
    // applied, so the user is never left on an empty full page.
    private void EndFullPageWhenGone()
    {
        if (_detail is not { IsFullPageDiff: true, HasSelection: false } detail)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                if (!detail.HasSelection)
                {
                    detail.ExitFullPageDiff();
                }
            },
            DispatcherPriority.Background);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _detail?.ExitFullPageDiff();
    }

    private void Restore()
    {
        _pending = null;
        if (_detail?.Selected is not { } row)
        {
            return;
        }

        var viewer = ScrollOf(_detail.Tab);
        var target = _detail.PaneMemory.OffsetOf(row.Id, _detail.Tab);
        SetOffset(viewer, target);
        if (Math.Abs(viewer.Offset.Y - target) >= 1)
        {
            _pending = (viewer, target);
        }
    }

    private void SetOffset(ScrollViewer viewer, double y)
    {
        _settingOffset = true;
        try
        {
            viewer.Offset = new Vector(viewer.Offset.X, y);
        }
        finally
        {
            _settingOffset = false;
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_settingOffset || sender is not ScrollViewer viewer || _detail is null)
        {
            return;
        }

        if (_anchor is not null && ReferenceEquals(viewer, CommentsScroll))
        {
            if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
            {
                Hold();
            }
            else if (Math.Abs(viewer.Offset.Y - _heldOffset) >= 0.5)
            {
                // The reader scrolled: their place now.
                _anchor = null;
            }
        }

        if (_pending is { } pending && ReferenceEquals(pending.Viewer, viewer))
        {
            if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
            {
                SetOffset(viewer, pending.Target);
                if (Math.Abs(viewer.Offset.Y - pending.Target) < 1)
                {
                    _pending = null;
                }

                return;
            }

            _pending = null;
        }

        if (_pending is null && viewer.IsEffectivelyVisible && _detail.Selected is { } row && ReferenceEquals(viewer, ScrollOf(_detail.Tab)))
        {
            _detail.PaneMemory.SetOffset(row.Id, _detail.Tab, viewer.Offset.Y);
        }
    }

    // New activity (a refresh, a reply just sent) or another order moves threads: the thread under the cursor stays where
    // it is on screen when it is in view, else the first thread in view does, so the list does not move under the reader.
    private void OnThreadsReordering(object? sender, EventArgs e)
    {
        _anchor = null;
        if (_detail is not { IsCommentsTab: true } detail || !CommentsScroll.IsEffectivelyVisible)
        {
            return;
        }

        var offset = CommentsScroll.Offset.Y;
        var shown = ShownThreads().ToList();
        var anchor = shown.FirstOrDefault(t => ReferenceEquals(t.Thread, detail.Comments.SelectedThread) && InView(t.Top - offset, t.Height));
        if (anchor.Thread is null)
        {
            anchor = shown.FirstOrDefault(t => InView(t.Top - offset, t.Height));
        }

        if (anchor.Thread is not null)
        {
            _anchor = (anchor.Thread, anchor.Top - offset);
        }
    }

    private void OnThreadsReordered(object? sender, EventArgs e)
    {
        if (_anchor is null)
        {
            return;
        }

        CommentsScroll.UpdateLayout();
        Hold();

        // The hold lasts for the layout pass that applies the new order, then lets go: a later change of the content's
        // height (an image loading, a group opened, a resize) or a wheel tick that comes with one is not pulled back to it.
        var era = ++_holdEra;
        void Release()
        {
            CommentsScroll.LayoutUpdated -= OnLaidOut;
            if (era == _holdEra && _anchor is not null)
            {
                Hold();
                _anchor = null;
            }
        }

        void OnLaidOut(object? s, EventArgs a) => Release();
        CommentsScroll.LayoutUpdated += OnLaidOut;
        Dispatcher.UIThread.Post(Release, DispatcherPriority.Background);
    }

    private int _holdEra;

    /// <summary>Whether the Comments tab still holds a thread in place after a reorder (for tests: only until laid out).</summary>
    internal bool IsHoldingPlace => _anchor is not null;

    // Scrolls so the anchored thread is where it was on screen (its place in the content less where it was in the view: an
    // absolute offset, so holding again changes nothing); forgets it when it is no longer shown.
    private void Hold()
    {
        if (_anchor is not { } anchor)
        {
            return;
        }

        var now = ShownThreads().FirstOrDefault(t => ReferenceEquals(t.Thread, anchor.Thread));
        if (now.Thread is null)
        {
            _anchor = null;
            return;
        }

        var target = Math.Max(0, now.Top - anchor.Top);
        _heldOffset = target;
        if (Math.Abs(CommentsScroll.Offset.Y - target) >= 0.5)
        {
            _pending = null;
            CommentsScroll.Offset = new Vector(CommentsScroll.Offset.X, target);
        }
    }

    // The Comments tab's threads that have a container, with their top in the scrolled content and their height.
    private IEnumerable<(ThreadRow Thread, double Top, double Height)> ShownThreads()
    {
        if (CommentsScroll.Content is not Visual content)
        {
            yield break;
        }

        foreach (var list in (ItemsControl[])[UnresolvedList, ResolvedList])
        {
            if (!list.IsEffectivelyVisible)
            {
                continue;
            }

            foreach (var container in list.GetRealizedContainers())
            {
                if (container.DataContext is ThreadRow row && container.TranslatePoint(default, content) is { } top)
                {
                    yield return (row, top.Y, container.Bounds.Height);
                }
            }
        }
    }

    private bool InView(double top, double height) => top + height > 0 && top < CommentsScroll.Viewport.Height;

    private void OnThreadMoved(object? sender, ThreadRow thread) =>
        Dispatcher.UIThread.Post(() => BringIntoView(thread), DispatcherPriority.Loaded);

    private void OnDraftRevealed(object? sender, DraftRow draft) =>
        Dispatcher.UIThread.Post(
            () => CommentsScroll.GetVisualDescendants().OfType<DraftCard>().FirstOrDefault(c => ReferenceEquals(c.DataContext, draft))?.BringIntoView(),
            DispatcherPriority.Loaded);

    private void BringIntoView(ThreadRow thread)
    {
        var container = UnresolvedList.ContainerFromItem(thread) ?? ResolvedList.ContainerFromItem(thread);
        container?.BringIntoView();
    }

    // A press anywhere on a thread (its text, a comment, the space around) makes it the selected thread, so R, E and
    // Shift+E act on it. Read while tunnelling: the comment text is selectable and handles the press itself.
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        // A thread on the Comments tab, or one in a file's diff.
        var thread = (e.Source as Visual)?.GetSelfAndVisualAncestors()
            .OfType<Border>()
            .FirstOrDefault(b => b.Classes.Contains("thread"))?.DataContext switch
        {
            ThreadRow row => row,
            DiffThreadItem item => item.Thread,
            _ => null,
        };
        if (thread is not null && DataContext is PullRequestDetailViewModel detail && !ReferenceEquals(detail.Comments.SelectedThread, thread))
        {
            detail.Comments.SelectThread(thread);
        }
    }

    private void OnWorkItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: CursorItem item } && DataContext is PullRequestDetailViewModel detail)
        {
            _ = sender is LinkButton { IsBrowserGesture: true }
                ? detail.OverviewCursor.OpenInBrowserAsync(item)
                : detail.OverviewCursor.OpenAsync(item);
        }
    }

    // A check that links (its run, a page): opened as Enter on it, Ctrl+click in the browser.
    private void OnNewerRunClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: CheckEntry { NewerLink: { } item } } && DataContext is PullRequestDetailViewModel detail)
        {
            _ = sender is LinkButton { IsBrowserGesture: true }
                ? detail.OverviewCursor.OpenInBrowserAsync(item)
                : detail.OverviewCursor.OpenAsync(item);
        }
    }

    private void OnCheckClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: CheckEntry { Link: { } item } } && DataContext is PullRequestDetailViewModel detail)
        {
            _ = sender is LinkButton { IsBrowserGesture: true }
                ? detail.OverviewCursor.OpenInBrowserAsync(item)
                : detail.OverviewCursor.OpenAsync(item);
        }
    }
}
