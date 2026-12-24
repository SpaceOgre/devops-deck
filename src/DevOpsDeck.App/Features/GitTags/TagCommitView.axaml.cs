using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>The list a tag's commit is chosen from. Enter in the search box or on a row uses that commit; it creates nothing.</summary>
public partial class TagCommitView : UserControl
{
    public TagCommitView()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible)
        {
            Dispatcher.UIThread.Post(() => SearchBox.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not TagCommitPicker picker || e.Source is Button)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            Use(picker);
            e.Handled = true;
        }
        else if (e.Key is Key.Down or Key.Up && SearchBox.IsFocused && picker.Rows.Count > 0)
        {
            var at = picker.Highlighted is { } row ? picker.Rows.IndexOf(row) : -1;
            picker.Highlighted = picker.Rows[Math.Clamp(at + (e.Key == Key.Down ? 1 : -1), 0, picker.Rows.Count - 1)];
            CommitList.ScrollIntoView(picker.Highlighted);
            e.Handled = true;
        }
    }

    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is TagCommitPicker picker)
        {
            Use(picker);
        }
    }

    private static void Use(TagCommitPicker picker)
    {
        if (picker.UseCommand.CanExecute(null))
        {
            picker.UseCommand.Execute(null);
        }
    }
}
