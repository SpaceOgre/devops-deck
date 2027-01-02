using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Pipelines;

public partial class PipelineRunDetailView : UserControl
{
    /// <summary>A coverage row's indent: its depth times the token given as the parameter (<c>Size.FileTree.Indent</c>).</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Indent =
        new Avalonia.Data.Converters.FuncValueConverter<int, object?, double>((depth, step) => step is double s ? Math.Max(0, depth) * s : 0d);

    private PipelineRunDetailViewModel? _model;

    // The row the cursor was last scrolled to, so a refresh that keeps it does not scroll the column again.
    private string? _cursorKey;

    // The row the keyboard was on in the steps column, so a change of the column that drops its focus gives it back.
    private string? _focusKey;

    // The keyboard was last in this pane. A row hidden or removed under the focus leaves no focused element at all, and
    // the bindings that hide it run before this view hears of the change, so the view asks this instead.
    private bool _focusInside;

    private TopLevel? _topLevel;

    public PipelineRunDetailView()
    {
        InitializeComponent();
        // Only a drag moves the divider: like every pane divider it takes no focus (GridSplitter.pane), so no key moves it.
        StepsSplitter.DragCompleted += (_, _) => SaveStepsWidth();
        StepsScroll.ScrollChanged += (_, _) => UpdateOverflow();
        OutlineList.GotFocus += (_, e) =>
        {
            // The user's (or this view's) move only: a container re-used for another row moves no key.
            if (e.NavigationMethod != NavigationMethod.Unspecified)
            {
                _focusKey = KeyOf((e.Source as Control)?.DataContext);
            }
        };
        LogArea.GotFocus += (_, _) => _focusKey = null;
        // A picture of the stages that arrives late waits while the user is at work in the list.
        StagesScroll.AddHandler(PointerPressedEvent, OnStagesTouched, RoutingStrategies.Tunnel, handledEventsToo: true);
        StagesScroll.AddHandler(PointerWheelChangedEvent, OnStagesTouched, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>
    /// The pane's width goes to the job log while measuring, before its grid is measured, so the first frame is laid out
    /// for it (a review finding: a 440 px side pane drew the column wide, then flipped).
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (_model?.JobLog is { } log && double.IsFinite(availableSize.Width) && availableSize.Width > 0 && availableSize.Width != log.PaneWidth)
        {
            log.PaneWidth = availableSize.Width;
        }

        if (_model is { } model && double.IsFinite(availableSize.Width) && availableSize.Width > 0)
        {
            model.Picture.Width = PictureWidth(availableSize.Width);
        }

        return base.MeasureOverride(availableSize);
    }

    // What the Stages tab has for the picture: the pane's content at most as wide as it reads, less its insets.
    private double PictureWidth(double pane) =>
        Math.Min(pane, Token("Size.PaneContent.Max", double.PositiveInfinity))
        - (this.TryFindResource("Inset.PaneBody", out var value) && value is Thickness inset ? inset.Left + inset.Right : 0);

    private void OnStagesTouched(object? sender, RoutedEventArgs e) => _model?.Picture.Touched();

    private void OnStageBoxClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: StageBoxItem box })
        {
            _model?.Picture.Choose(box.RefName);
        }
    }

    // The button asks for its lines when it opens: what the run is then.
    private void OnStageRerunAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ActionMenuButton button)
        {
            button.EntriesOnOpen = () => button.DataContext is StageRow row ? _model?.Reruns.EntriesFor(row.RefName) ?? [] : [];
        }
    }

    // A right click, or the menu key, on a stage's line or its box.
    private void OnStageMenuRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is Control control && OpenStageMenu(control, atPointer: e.TryGetPosition(control, out _)))
        {
            e.Handled = true;
        }
    }

    private bool OpenStageMenu(Control control, bool atPointer)
    {
        var refName = control.DataContext switch
        {
            StageRow row => row.RefName,
            StageBoxItem box => box.RefName,
            _ => null,
        };
        if (refName is null || _model is not { } model || model.Reruns.EntriesFor(refName) is not { Count: > 0 } entries)
        {
            return false;
        }

        var menu = new ContextMenu { Placement = atPointer ? PlacementMode.Pointer : PlacementMode.BottomEdgeAlignedLeft };
        foreach (var item in ActionMenu.Items(entries))
        {
            menu.Items.Add(item);
        }

        MenuKeys.Attach(menu, () => control);
        menu.Open(control);
        return true;
    }

    // stage-menu and stage-box-menu: the menu as a click opens it.
    private void OnStageMenuAsked(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_model is not { } model || model.Reruns.TakeMenuRequest() is not { } request)
                {
                    return;
                }

                // As when a person chose its box first. Its line comes into view before the menu opens, which stays where it is.
                if (model.Picture.ShowsBoxes && model.Picture.Chosen != request.RefName)
                {
                    model.Picture.Choose(request.RefName);
                }

                var button = StageList.GetVisualDescendants().OfType<ActionMenuButton>()
                    .FirstOrDefault(b => b.IsEffectivelyVisible && b.DataContext is StageRow row && row.RefName == request.RefName);
                button?.BringIntoView();
                Dispatcher.UIThread.Post(() => OpenAsked(request, button), DispatcherPriority.Background);
            },
            DispatcherPriority.Background);

    private void OpenAsked(StageMenuRequest request, ActionMenuButton? button)
    {
        if (!request.OnBox)
        {
            button?.Open();
        }
        else if (PictureSection.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is StageBoxItem box && box.RefName == request.RefName) is { } box)
        {
            _ = OpenStageMenu(box, atPointer: false);
        }
    }

    // A box chosen: the list goes to its stage.
    private void OnStageChosen(object? sender, string refName) =>
        Dispatcher.UIThread.Post(
            () =>
            {
                var index = _model?.Picture.Rows.Select((row, i) => (row, i)).Where(p => p.row.RefName == refName).Select(p => (int?)p.i).FirstOrDefault();
                if (index is { } i)
                {
                    StageList.ContainerFromIndex(i)?.BringIntoView();
                }
            },
            DispatcherPriority.Loaded);

    private void OnAnyGotFocus(object? sender, FocusChangedEventArgs e) =>
        _focusInside = e.Source is Visual visual && IsInPane(visual);

    // This view, what is in it, or the pane's frame around it (where the keyboard is after a navigation, #81).
    private bool IsInPane(Visual visual) =>
        visual == this || this.IsVisualAncestorOf(visual) || ReferenceEquals(visual, this.FindAncestorOfType<PaneFrame>());

    // Where the keyboard is: in this pane now, or in it until the element that had it was hidden or removed.
    private (Visual? Focused, bool Inside) FocusNow()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
        var lost = focused is null or TopLevel || !focused.IsAttachedToVisualTree() || !focused.IsEffectivelyVisible;
        return (focused, lost ? _focusInside : IsInPane(focused!));
    }

    private void SaveStepsWidth()
    {
        if (_model?.JobLog is { IsStepsBeside: true } log)
        {
            log.SaveStepsWidth(LogPane.ColumnDefinitions[0].ActualWidth);
        }
    }

    private static string? KeyOf(object? row) => row switch
    {
        ICursorRow cursorRow => cursorRow.Key,
        LogStageRow stage => stage.Key,
        _ => null,
    };

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Unhook();
        if (DataContext is PipelineRunDetailViewModel model && this.IsAttachedToVisualTree())
        {
            Hook(model);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _topLevel?.RemoveHandler(GotFocusEvent, OnAnyGotFocus);
        _topLevel = null;
        Unhook();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(GotFocusEvent, OnAnyGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        if (_model is null && DataContext is PipelineRunDetailViewModel model)
        {
            Hook(model);
        }
    }

    private void Hook(PipelineRunDetailViewModel model)
    {
        _model = model;
        StagesScroll.ScrollChanged += OnTabScrollChanged;
        TestsScroll.ScrollChanged += OnTabScrollChanged;
        CoverageScroll.ScrollChanged += OnTabScrollChanged;
        model.PropertyChanged += OnModelChanged;
        model.TestsRequested += OnTestsRequested;
        model.Picture.ScrollRequested += OnStageChosen;
        model.Reruns.MenuRequested += OnStageMenuAsked;
        OnStageMenuAsked(model, EventArgs.Empty);
        model.Picture.Sizes = new StageBoxSizes(
            Token("Size.StageBox.Min", StageBoxSizes.Standard.Min),
            Token("Size.StageBox.Max", StageBoxSizes.Standard.Max),
            Token("Size.StageBox.Gap", StageBoxSizes.Standard.Gap),
            Token("Size.StageBox.Height", StageBoxSizes.Standard.Height),
            Token("Size.StageBox.RowGap", StageBoxSizes.Standard.RowGap));
        if (Bounds.Width > 0)
        {
            model.Picture.Width = PictureWidth(Bounds.Width);
        }
        model.JobLog.FindRequested += OnFindRequested;
        model.JobLog.FocusSwitchRequested += OnFocusSwitchRequested;
        model.JobLog.PropertyChanged += OnJobLogChanged;
        model.JobLog.Steps.PropertyChanged += OnStepsCursorChanged;
        model.Jobs.PropertyChanged += OnCursorChanged;
        model.JobLog.Outline.CollectionChanged += OnOutlineChanged;
        model.JobLog.StepsLimits = new LogStepsLimits(
            Token("Size.LogSteps.Column", LogStepsLimits.Standard.Width),
            Token("Size.LogSteps.Column.Min", LogStepsLimits.Standard.Min),
            Token("Size.Log.WithSteps.Min", LogStepsLimits.Standard.LogMin),
            Token("Size.Splitter", LogStepsLimits.Standard.Splitter));
        if (Bounds.Width > 0)
        {
            model.JobLog.PaneWidth = Bounds.Width;
        }

        _cursorKey = KeyOf(model.JobLog.Steps.Current?.Value);
        LayOutSteps();

        // Another project's pane, whose selection was made before this view had it.
        RestoreScroll();

        // A stage chosen before this view had the run (the item moved between the side pane and the main area).
        if (model.Picture.Chosen is { } chosen)
        {
            OnStageChosen(model.Picture, chosen);
        }
    }

    private double Token(string key, double fallback) =>
        this.TryFindResource(key, out var value) && value is double d ? d : fallback;

    // The steps beside the log (a full-height column at its width, the divider, the log right of it) or above it (the
    // whole width, at most Size.LogSteps.Max high, or Size.LogSteps.Grown once grown), from JobLogLayout.
    private void LayOutSteps()
    {
        if (_model?.JobLog is not { } log)
        {
            return;
        }

        var column = LogPane.ColumnDefinitions[0];
        if (log.Column.Beside)
        {
            Grid.SetRowSpan(StepsHost, 2);
            Grid.SetColumnSpan(StepsHost, 1);
            Grid.SetRow(LogArea, 1);
            Grid.SetRowSpan(LogArea, 2);
            Grid.SetColumn(LogArea, 2);
            Grid.SetColumnSpan(LogArea, 1);
            var limits = log.StepsLimits;
            column.MinWidth = limits.Min;
            column.MaxWidth = Math.Max(limits.Min, log.Column.Max);
            column.Width = new GridLength(log.Column.Width);
            StepsScroll.MaxHeight = double.PositiveInfinity;
            Grid.SetRow(RunActions, 0);
            Grid.SetColumn(RunActions, 1);
            Grid.SetColumnSpan(RunActions, 1);
        }
        else
        {
            Grid.SetRowSpan(StepsHost, 1);
            Grid.SetColumnSpan(StepsHost, 3);
            Grid.SetRow(LogArea, 2);
            Grid.SetRowSpan(LogArea, 1);
            Grid.SetColumn(LogArea, 0);
            Grid.SetColumnSpan(LogArea, 3);
            column.MinWidth = 0;
            column.MaxWidth = double.PositiveInfinity;
            column.Width = new GridLength(0);
            StepsScroll.MaxHeight = Token(log.IsStepsGrown ? "Size.LogSteps.Grown" : "Size.LogSteps.Max", double.PositiveInfinity);
            UpdateOverflow();
            Grid.SetRow(RunActions, 1);
            Grid.SetColumn(RunActions, 0);
            Grid.SetColumnSpan(RunActions, 2);
        }

        BringIntoView(log.Step);
    }

    private void OnJobLogChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(JobLogViewModel.Column) or nameof(JobLogViewModel.IsStepsGrown) or nameof(JobLogViewModel.StepsLimits):
                LayOutSteps();
                break;
            // The lines arrived while the keyboard waited in the log's area: into them.
            case nameof(JobLogViewModel.Document) when _model?.JobLog.Document is not null:
                Dispatcher.UIThread.Post(
                    () =>
                    {
                        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() == LogArea)
                        {
                            Log.FocusLines();
                        }
                    },
                    DispatcherPriority.Loaded);
                break;

            // Only when the step shown changes (a refresh keeps the same row: the user's scroll stays).
            case nameof(JobLogViewModel.Step):
                BringIntoView(_model?.JobLog.Step);
                break;
        }
    }

    // The coverage rows are virtualised: the cursor's row (j/k, Right into a folder) is made and scrolled into view.
    private void OnCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Shared.Panes.LinkCursor.Current) && _model?.Jobs.Current?.Value is CoverageRow row)
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (_model?.Tests.CoverageTree.Rows.Contains(row) == true)
                    {
                        CoverageList.ScrollIntoView(row);
                    }
                },
                DispatcherPriority.Loaded);
        }
    }

    private void OnStepsCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Shared.Panes.LinkCursor.Current))
        {
            return;
        }

        // A refresh re-creates the cursor on the same row: scroll only when the cursor moved to another one.
        var current = _model?.JobLog.Steps.Current?.Value;
        var key = KeyOf(current);
        if (key != _cursorKey)
        {
            _cursorKey = key;
            BringIntoView(current);
        }
    }

    // A change of the column (a refresh, another job opened) that took the keyboard's row away gives the focus back to the
    // row of the same key, else to the cursor's row, else the open step, so j/k, F and Esc keep working.
    private void OnOutlineChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_focusKey is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                var (focused, inside) = FocusNow();
                if (_focusKey is null || _model?.JobLog is not { IsOpen: true } log || !inside)
                {
                    return;
                }

                // In the column on the same row (a container kept): nothing to do; on another row, or nowhere: back.
                var inColumn = focused is not null && StepsHost.IsVisualAncestorOf(focused) && focused.IsEffectivelyVisible;
                if (inColumn && KeyOf((focused as Control)?.DataContext) == _focusKey)
                {
                    return;
                }

                if (!inColumn && focused is not null && focused.IsAttachedToVisualTree() && focused.IsEffectivelyVisible && focused is not TopLevel && focused != this)
                {
                    return; // the keyboard is elsewhere in the pane (the log)
                }

                var row = log.Outline.FirstOrDefault(o => KeyOf(o) == _focusKey) ?? log.Steps.Current?.Value ?? log.Step;
                FocusRow(row);
            },
            DispatcherPriority.Loaded);
    }

    // The open step (or the cursor's row) scrolled into the steps' view, once it is laid out; the column is virtualised,
    // so the list realises the row first.
    private void BringIntoView(object? row)
    {
        if (row is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                if (_model?.JobLog.Outline is { } outline && outline.Contains(row))
                {
                    OutlineList.ScrollIntoView(row);
                }
            },
            DispatcherPriority.Loaded);
    }

    // Show more goes by what the list above the log cuts off (its scroll extent), not by a count of its rows.
    private void UpdateOverflow()
    {
        if (_model?.JobLog is { } log && !log.IsStepsGrown)
        {
            log.StepsOverflow = !log.IsStepsBeside && StepsScroll.Extent.Height > StepsScroll.Viewport.Height + 0.5;
        }
    }

    private void FocusRow(object? row)
    {
        if (row is null)
        {
            return;
        }

        OutlineList.ScrollIntoView(row);
        OutlineList.UpdateLayout();
        if (OutlineList.ContainerFromItem(row) is Control container
            && (container as Button ?? container.GetVisualDescendants().OfType<Button>().FirstOrDefault()) is { } button)
        {
            button.Focus(NavigationMethod.Directional);
        }
    }

    // F: the keyboard moves between the steps (the cursor's row, else the open step) and the log's lines.
    private void OnFocusSwitchRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_model?.JobLog is not { } log)
                {
                    return;
                }

                var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
                if (focused is not null && StepsHost.IsVisualAncestorOf(focused))
                {
                    // To the log's lines; with no log shown (a step without one, or loading), to the log's area, whose
                    // line says why (a review finding: F did nothing there, so the keyboard could not leave the column).
                    if (log.Document is not null)
                    {
                        Log.FocusLines();
                    }
                    else
                    {
                        _focusKey = null;
                        LogArea.Focus(NavigationMethod.Directional);
                    }

                    return;
                }

                if (log.Steps.Current is null && log.Step is { } step)
                {
                    log.Steps.MoveTo(step);
                }

                FocusRow(log.Steps.Current?.Value ?? log.Step);
            },
            DispatcherPriority.Input);

    private void Unhook()
    {
        if (_model is { } model)
        {
            StagesScroll.ScrollChanged -= OnTabScrollChanged;
            TestsScroll.ScrollChanged -= OnTabScrollChanged;
            CoverageScroll.ScrollChanged -= OnTabScrollChanged;
            model.PropertyChanged -= OnModelChanged;
            model.TestsRequested -= OnTestsRequested;
            model.Picture.ScrollRequested -= OnStageChosen;
            model.Reruns.MenuRequested -= OnStageMenuAsked;
            model.JobLog.FindRequested -= OnFindRequested;
            model.JobLog.FocusSwitchRequested -= OnFocusSwitchRequested;
            model.JobLog.PropertyChanged -= OnJobLogChanged;
            model.JobLog.Steps.PropertyChanged -= OnStepsCursorChanged;
            model.Jobs.PropertyChanged -= OnCursorChanged;
            model.JobLog.Outline.CollectionChanged -= OnOutlineChanged;
            _model = null;
        }
    }

    private void OnFindRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(Log.FocusFind, DispatcherPriority.Loaded);

    // When the log opens or closes while the keyboard is in this pane, the keyboard follows: into the log's lines, or
    // back to the pane (its frame takes it), so j/k, Esc and the log's own keys go where the user looks.
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PipelineRunDetailViewModel.Selected):
                foreach (var scroll in TabScrolls)
                {
                    SetOffset(scroll, 0);
                }

                RestoreScroll();
                return;
            case nameof(PipelineRunDetailViewModel.Tab):
                RestoreScroll();
                return;
        }

        if (e.PropertyName != nameof(PipelineRunDetailViewModel.IsLogOpen))
        {
            return;
        }

        if (!FocusNow().Inside)
        {
            return;
        }

        _focusKey = null;
        var open = _model?.IsLogOpen == true;
        Dispatcher.UIThread.Post(() =>
        {
            if (open && _model?.JobLog.Document is not null)
            {
                Log.FocusLines();
            }
            else if (open)
            {
                // The lines are still being read: the log's area holds the keys until they arrive (OnJobLogChanged).
                LogArea.Focus(NavigationMethod.Directional);
            }
            else
            {
                (this.FindAncestorOfType<PaneFrame>() as InputElement ?? this).Focus();
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnLinkClick(object? sender, RoutedEventArgs e)
    {
        if (_model is not null && sender is LinkButton { DataContext: ItemLinkRow link } button)
        {
            _ = _model.OpenLinkAsync(link, button.IsBrowserGesture);
        }
    }

    // show-tests: the Tests tab at its failed tests (or its top when none are listed), once it has been laid out.
    private void OnTestsRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(
            () =>
            {
                _pendingScroll = null;
                if (FailedTestsHeading.IsVisible)
                {
                    FailedTestsHeading.BringIntoView();
                }
                else
                {
                    SetOffset(TestsScroll, 0);
                }
            },
            DispatcherPriority.Background);

    // Each run shows each tab where it was left (the model's PaneMemory), at the top the first time; a refresh changes
    // nothing. A target the content cannot reach yet (still being read) is set again as the content grows.
    private (ScrollViewer Viewer, double Target)? _pendingScroll;
    private bool _settingOffset;

    private ScrollViewer[] TabScrolls => [StagesScroll, TestsScroll, CoverageScroll];

    private ScrollViewer ScrollOf(RunPaneTab tab) => tab switch
    {
        RunPaneTab.Tests => TestsScroll,
        RunPaneTab.Coverage => CoverageScroll,
        RunPaneTab.Stages => StagesScroll,
    };

    private void RestoreScroll()
    {
        _pendingScroll = null;
        if (_model?.Selected is not { } row)
        {
            return;
        }

        var viewer = ScrollOf(_model.Tab);
        var target = _model.PaneMemory.OffsetOf(row.Id, _model.Tab);
        SetOffset(viewer, target);

        // Kept until the user scrolls: a hidden tab's viewer still has its last extent, so the offset may take now and be
        // cut back once the content is read again and laid out.
        if (target > 0)
        {
            _pendingScroll = (viewer, target);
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

    private void OnTabScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_settingOffset || sender is not ScrollViewer viewer || _model is null)
        {
            return;
        }

        // The place being restored: set again whenever the layout changes (the content read again, the pane resized) or the
        // view sits at its end short of it; given up once the user scrolls elsewhere. ScrollChanged comes after layout, so
        // the event of an offset set here is told apart by where it sits, not by a flag.
        var laidOut = e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0;
        if (_pendingScroll is { } pending && ReferenceEquals(pending.Viewer, viewer))
        {
            var end = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
            if (laidOut || (viewer.Offset.Y >= end - 1 && viewer.Offset.Y < pending.Target - 1))
            {
                SetOffset(viewer, pending.Target);
                return;
            }

            if (Math.Abs(viewer.Offset.Y - pending.Target) < 1)
            {
                return;
            }

            _pendingScroll = null;
        }

        // Only the user's scrolling is remembered, never an offset the layout cut back.
        if (laidOut)
        {
            return;
        }

        if (_model.Selected is { } row && ReferenceEquals(viewer, ScrollOf(_model.Tab)) && viewer.IsEffectivelyVisible)
        {
            _model.PaneMemory.SetOffset(row.Id, _model.Tab, viewer.Offset.Y);
        }
    }

    // A failed test: a click folds or unfolds its stack, a Ctrl+click opens its test run in the browser.
    private void OnFailedTestClick(object? sender, RoutedEventArgs e)
    {
        if (_model is not null && sender is LinkButton { DataContext: FailedTestRow test } button)
        {
            if (button.IsBrowserGesture)
            {
                _ = _model.OpenTestInBrowserAsync(test);
            }
            else
            {
                test.IsStackOpen = !test.IsStackOpen;
            }
        }
    }

    // Ctrl+C with a failed test's row focused copies its name (the router's Ctrl+C would copy the run's id).
    private void OnFailedTestKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is not null && (e.Key, e.KeyModifiers) == (Key.C, KeyModifiers.Control) && sender is Control { DataContext: FailedTestRow test })
        {
            _model.CopyTestName(test);
            e.Handled = true;
        }
    }

    // Ctrl+C with a coverage row focused copies its path.
    private void OnCoverageRowKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is not null && (e.Key, e.KeyModifiers) == (Key.C, KeyModifiers.Control) && sender is Control { DataContext: CoverageRow row })
        {
            _model.CopyCoveragePath(row);
            e.Handled = true;
        }
    }

    private void OnJobClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: JobRow job })
        {
            _model?.OpenJobCommand.Execute(job);
        }
    }

    private void OnMoreJobsClick(object? sender, RoutedEventArgs e)
    {
        if (_model is not null && sender is Control { DataContext: StageRow { MoreJobs: { } more } })
        {
            _model.ToggleMoreJobsCommand.Execute(more);
        }
    }

    private void OnOutlineJobClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LogJobRow { IsOpen: false } job })
        {
            _model?.JobLog.OpenOutlineJobCommand.Execute(job);
        }
    }

    private void OnStepClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: StepRow step })
        {
            _model?.JobLog.ShowStepRowCommand.Execute(step);
        }
    }
}
