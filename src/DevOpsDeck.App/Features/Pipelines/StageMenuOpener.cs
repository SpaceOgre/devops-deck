using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The view's side of <see cref="StageRerunMenus"/> while the run pane shows one model: opens a stage's menu on its line or
/// box, also when an <c>--action</c> asks, and keeps the keyboard on a stage's Rerun button when a read makes the rows anew.
/// </summary>
internal sealed class StageMenuOpener
{
    private readonly PipelineRunDetailViewModel _model;
    private readonly ItemsControl _list;
    private readonly Control _boxes;
    private bool _isStopped;

    /// <param name="model">The pane's model.</param>
    /// <param name="list">The list of stages.</param>
    /// <param name="boxes">What holds the picture's boxes.</param>
    public StageMenuOpener(PipelineRunDetailViewModel model, ItemsControl list, Control boxes)
    {
        (_model, _list, _boxes) = (model, list, boxes);
        model.Picture.PropertyChanging += OnPictureChanging;
        model.Reruns.MenuRequested += OnStageMenuAsked;

        // One asked for before this view had the run.
        OnStageMenuAsked(model, EventArgs.Empty);
    }

    /// <summary>The pane shows another model, or is gone.</summary>
    public void Stop()
    {
        _isStopped = true;
        _model.Picture.PropertyChanging -= OnPictureChanging;
        _model.Reruns.MenuRequested -= OnStageMenuAsked;
    }

    /// <summary>Opens the menu of the stage whose line or box <paramref name="control"/> is; false when it has none.</summary>
    /// <param name="atPointer">At the pointer, else under the control.</param>
    public bool Open(Control control, bool atPointer)
    {
        var refName = control.DataContext switch
        {
            StageRow row => row.RefName,
            StageBoxItem box => box.RefName,
            _ => null,
        };
        if (refName is null || _model.Reruns.EntriesFor(refName) is not { Count: > 0 } entries)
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
                if (_isStopped || _model.Reruns.TakeMenuRequest() is not { } request)
                {
                    return;
                }

                // As when a person chose its box first. Its line comes into view before the menu opens, which stays where it is.
                if (_model.Picture.ShowsBoxes && _model.Picture.Chosen != request.RefName)
                {
                    _model.Picture.Choose(request.RefName);
                }

                var button = RerunButtons()
                    .FirstOrDefault(b => b.DataContext is StageRow row && row.RefName == request.RefName);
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
        else if (_boxes.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is StageBoxItem box && box.RefName == request.RefName) is { } box)
        {
            _ = Open(box, atPointer: false);
        }
    }

    // The rows are made anew when a read changed something: the keyboard goes back to the Rerun button that had it, or whose
    // menu was open.
    private void OnPictureChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (e.PropertyName != nameof(RunStagePicture.Rows)
            || RerunButtons().FirstOrDefault(b => b.IsOpen || b.IsKeyboardFocusWithin) is not { DataContext: StageRow { RefName: var refName } })
        {
            return;
        }

        Dispatcher.UIThread.Post(
            () =>
            {
                // A menu that closed with its row gave the keyboard to whatever came next. One whose row was kept is still open.
                if (!_isStopped && RerunButtons().FirstOrDefault(b => b.DataContext is StageRow row && row.RefName == refName) is { IsOpen: false } button)
                {
                    _ = button.FocusOpener();
                }
            },
            DispatcherPriority.Loaded);
    }

    private IEnumerable<ActionMenuButton> RerunButtons() =>
        _list.GetVisualDescendants().OfType<ActionMenuButton>().Where(b => b.IsEffectivelyVisible);
}
