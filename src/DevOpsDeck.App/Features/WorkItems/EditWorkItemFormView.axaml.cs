using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The content of the Edit dialog (<see cref="EditWorkItemForm"/>). Ctrl+Shift+P switches the text with the focus (else the
/// first) between Write and Preview, as in the message dialogs; the preview shows only images added here, and opens no links.
/// </summary>
public partial class EditWorkItemFormView : UserControl
{
    public EditWorkItemFormView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not EditWorkItemForm { IsChoosing: true } form || e.Key != Key.P || e.KeyModifiers != (KeyModifiers.Control | KeyModifiers.Shift))
        {
            return;
        }

        var focused = (e.Source as Control)?.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<EditedText>().FirstOrDefault();
        if ((focused is { CanType: true } ? focused : form.Texts.FirstOrDefault(t => t.CanType)) is { } text)
        {
            text.IsPreviewing = !text.IsPreviewing;
        }

        e.Handled = true;
    }
}
