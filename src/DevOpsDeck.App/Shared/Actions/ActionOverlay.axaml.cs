using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// Draws <see cref="ActionPipeline"/>: the confirm dialog while an action waits, then the result. When the dialog
/// opens it takes the keyboard focus (Enter confirms, Esc cancels through the window's key binding), and gives it
/// back to where it was when it closes; when that is gone or hidden (the palette's box, for an action the palette
/// started), to <see cref="FocusFallback"/>.
/// </summary>
public partial class ActionOverlay : UserControl
{
    private ActionPipeline? _pipeline;
    private IInputElement? _focusBefore;
    private readonly MentionInput _mentions;
    private readonly DialogImageInput _images;
    private bool _reviewing;
    private EditConflict? _shownConflict;

    public ActionOverlay()
    {
        InitializeComponent();
        _mentions = new MentionInput(this, Dialog, MentionLayer, Mentions);
        _images = new DialogImageInput(Dialog);
    }

    // A form's review step starts on Back, never on Confirm (a key repeating from the choices creates nothing); back on the
    // choices, on the first of them.
    private void OnReviewChanged()
    {
        var reviewing = _pipeline?.PendingCanGoBack == true;
        if (reviewing == _reviewing || _pipeline?.IsConfirming != true)
        {
            _reviewing = reviewing;
            return;
        }

        _reviewing = reviewing;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (reviewing)
                {
                    Dialog.FocusBack();
                }
                else
                {
                    Dialog.FocusFirstChoice();
                }
            },
            DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Gives the keyboard focus a place when the dialog closes and what had it before is gone, hidden or was nothing (the
    /// window: what had it before the palette, else the page). Without it the focus is left as the dialog leaves it.
    /// </summary>
    public Action? FocusFallback { get; set; }

    /// <summary>Whether <paramref name="element"/> can take the keyboard focus back: still in a window and shown.</summary>
    public static bool CanTakeFocusBack(IInputElement? element) =>
        element is Visual visual && TopLevel.GetTopLevel(visual) is not null && visual.IsAttachedToVisualTree()
        && element is InputElement { IsEffectivelyVisible: true, IsEffectivelyEnabled: true };

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _pipeline?.PropertyChanged -= OnPipelineChanged;
        _pipeline?.ViewTakesEscape = null;
        _pipeline?.Editing.BoxAsked -= OnBoxAsked;
        _pipeline?.Editing.PropertyChanged -= OnEditingChanged;
        _pipeline = DataContext as ActionPipeline;
        _pipeline?.PropertyChanged += OnPipelineChanged;
        _pipeline?.ViewTakesEscape = () => _mentions.IsComposing() || CloseOpenList();
        _pipeline?.Editing.BoxAsked += OnBoxAsked;
        _pipeline?.Editing.PropertyChanged += OnEditingChanged;
        _mentions.SetPipeline(_pipeline);
        _images.SetPipeline(_pipeline);
    }

    // The button that had the focus is gone with the other text.
    private void OnBoxAsked(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => Dialog.CommentBox?.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);

    private void OnEditingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_pipeline?.Editing.Conflict != _shownConflict)
        {
            ShowConflict();
        }
    }

    // Save is off until the person has decided, so the way on has to be in sight: also in a low window, once the dialog has its size.
    private void ShowConflict()
    {
        if (_pipeline?.Editing.Conflict is not null)
        {
            Dispatcher.UIThread.Post(() => EditConflict.BringChoicesIntoView(), DispatcherPriority.Background);
        }

        _shownConflict = _pipeline?.Editing.Conflict;
    }

    // Esc is the window's key binding, which runs before the field with the list has the key.
    private bool CloseOpenList()
    {
        foreach (var control in Dialog.GetVisualDescendants())
        {
            switch (control)
            {
                case ComboBox { IsDropDownOpen: true } box:
                    box.IsDropDownOpen = false;
                    return true;
                case SearchPicker { IsDropDownOpen: true } picker:
                    picker.IsDropDownOpen = false;
                    return true;
                case ComboField { IsDropDownOpen: true } field:
                    field.IsDropDownOpen = false;
                    return true;
                case CheckListPicker { IsDropDownOpen: true } list:
                    list.IsDropDownOpen = false;
                    return true;
            }
        }

        return false;
    }

    private void OnPipelineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActionPipeline.PendingCanGoBack))
        {
            OnReviewChanged();
        }

        if (e.PropertyName != nameof(ActionPipeline.IsConfirming) || _pipeline is null)
        {
            return;
        }

        var top = TopLevel.GetTopLevel(this);
        var focus = top?.FocusManager;

        // While the dialog is open no person card opens (not even from a mention in its preview), and one open is
        // closed first, so the focus kept below is what had it before the card.
        if (top is not null)
        {
            PersonCard.SetIsHeld(top, _pipeline.IsConfirming);
        }

        if (_pipeline.IsConfirming)
        {
            _focusBefore = focus?.GetFocusedElement();

            // The dialog's template exists once it has been laid out: focus its primary button then. A two-phase action
            // (Deploy, Redeploy, Roll back) starts on its first choice instead, never on Confirm.
            var hasForm = _pipeline.PendingForm is not null;
            var onCancel = _pipeline.Pending?.StartsOnCancel == true;
            var isEdit = _pipeline.Editing.IsOpen;
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (onCancel)
                    {
                        Dialog.FocusCancel();
                        return;
                    }

                    // An edit starts in its text, after the last word: there is nothing to save yet.
                    if (isEdit && Dialog.CommentBox is { } box)
                    {
                        box.Focus(NavigationMethod.Tab);
                        box.CaretIndex = box.Text?.Length ?? 0;
                        ShowConflict(); // opened again with one: after the box, which scrolls to its caret
                        return;
                    }

                    // One that asks for a name (an older version onto production) starts in its box: Confirm is off.
                    if (hasForm ? !Dialog.FocusFirstChoice() : !Dialog.FocusTypedName())
                    {
                        Dialog.GetVisualDescendants().OfType<Button>().LastOrDefault(b => b.IsEffectivelyVisible)?.Focus(NavigationMethod.Tab);
                    }
                },
                DispatcherPriority.Loaded);
        }
        else
        {
            var previous = _focusBefore;
            _focusBefore = null;
            if (CanTakeFocusBack(previous))
            {
                previous!.Focus();
            }
            else
            {
                FocusFallback?.Invoke();
            }
        }
    }
}
