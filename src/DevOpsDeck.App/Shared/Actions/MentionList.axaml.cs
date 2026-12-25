using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>The suggestion list's view: a press on a row chooses it, and one on the last row searches.</summary>
public partial class MentionList : UserControl
{
    public MentionList()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
    }

    /// <summary>A row was pressed; the list's selection is that row.</summary>
    public event EventHandler? Chosen;

    /// <summary>The row that searches all work items was pressed.</summary>
    public event EventHandler? SearchChosen;

    /// <summary>Scrolls the selected row into view.</summary>
    public void ShowSelected()
    {
        if (DataContext is MentionSuggestions { SelectedIndex: >= 0 and var index })
        {
            Items.ContainerFromIndex(index)?.BringIntoView();
        }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MentionSuggestions suggestions || e.Source is not Avalonia.Visual source)
        {
            return;
        }

        if (ReferenceEquals(source, SearchRow) || SearchRow.IsVisualAncestorOf(source))
        {
            e.Handled = true;
            SearchChosen?.Invoke(this, EventArgs.Empty);
            return;
        }

        var row = source.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<MentionRow>().FirstOrDefault();
        if (row is null)
        {
            // Anywhere else in the list but the scroll bar keeps the focus in the message.
            e.Handled = source.GetSelfAndVisualAncestors().OfType<Avalonia.Controls.Primitives.ScrollBar>().FirstOrDefault() is null;
            return;
        }

        e.Handled = true;
        suggestions.Select(suggestions.Rows.ToList().IndexOf(row));
        Chosen?.Invoke(this, EventArgs.Empty);
    }
}
