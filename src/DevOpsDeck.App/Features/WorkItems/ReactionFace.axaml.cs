using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>The face and its box: opening puts the focus on the first of the six (or one of mine), the arrows move, Esc closes.</summary>
public sealed partial class ReactionFace : UserControl
{
    public ReactionFace()
    {
        InitializeComponent();
        FaceButton.Click += (_, _) =>
        {
            if (DataContext is WorkItemCommentRow row)
            {
                row.IsPickerOpen = !row.IsPickerOpen;
            }
        };
        Picker.Opened += (_, _) => Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Input);
        Picker.Closed += OnClosed;

        // The box sits in the overlay layer, outside this control's visual tree: its keys are caught on it.
        Picker.Child?.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    private List<Button> Choices() => [.. Picker.Child?.GetVisualDescendants().OfType<Button>() ?? []];

    private void FocusFirst()
    {
        var choices = Choices();
        (choices.FirstOrDefault(b => b.DataContext is ReactionChoice { IsMine: true }) ?? choices.FirstOrDefault())?.Focus(NavigationMethod.Tab);
    }

    // Closed by the pointer elsewhere the focus is where the click put it; else it must not be left in the closed box.
    private void OnClosed(object? sender, EventArgs e)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is null || (focused is Avalonia.Visual visual && Picker.Child is { } box && visual.GetSelfAndVisualAncestors().Contains(box)))
        {
            FaceButton.Focus(NavigationMethod.Tab);
        }
    }

    // A key that closes the box gives the face the focus first, with its ring: the popup would give it back without one,
    // and Enter on a face without a ring is the pane's.
    private void CloseByKey(WorkItemCommentRow row)
    {
        FaceButton.Focus(NavigationMethod.Tab);
        row.IsPickerOpen = false;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not WorkItemCommentRow row || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var step = e.Key switch
        {
            Key.Left or Key.Up => -1,
            Key.Right or Key.Down => 1,
            _ => 0,
        };
        if (e.Key == Key.Escape)
        {
            CloseByKey(row);
        }
        else if (e.Key is Key.Enter or Key.Space && Choices().FirstOrDefault(b => b.IsFocused)?.DataContext is ReactionChoice choice)
        {
            CloseByKey(row);
            choice.Choose.Execute(null);
        }
        else if (step != 0)
        {
            var choices = Choices();
            var at = choices.FindIndex(b => b.IsFocused);
            if (choices.Count > 0)
            {
                choices[((at < 0 ? 0 : at + step) + choices.Count) % choices.Count].Focus(NavigationMethod.Directional);
            }
        }
        else
        {
            return;
        }

        e.Handled = true;
    }
}
