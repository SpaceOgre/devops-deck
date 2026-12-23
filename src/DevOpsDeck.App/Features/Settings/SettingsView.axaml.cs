using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.Design;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// The Settings page: one pane (no list), so the side pane's keys reach it (<see cref="ListKeyboard.AttachPage"/>) and
/// a narrow window draws the side pane over it. It folds its menu by its own width (<see cref="SettingsLayout"/>).
/// </summary>
public partial class SettingsView : UserControl
{
    private SettingsViewModel? _viewModel;

    public SettingsView()
    {
        InitializeComponent();
        ListKeyboard.AttachPage(this, () => DataContext as SettingsViewModel, PageFrame);
        MenuButton.Flyout!.Opened += (_, _) => Dispatcher.UIThread.Post(() => FoldedMenu.Selected?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
    }

    /// <summary>Whether the menu is folded into a button.</summary>
    public bool IsMenuFolded => Bar.IsVisible;

    /// <summary>The rule with the app's sizes.</summary>
    public static SettingsLayout LayoutFrom(Func<string, object?> resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        var margin = (Thickness)resource("Inset.6")!;
        return new SettingsLayout(
            (double)resource("Size.SideMenu")!,
            (double)resource("Size.DetailPane.Min")!,
            (double)resource("Size.PaneContent.Max")! + margin.Left + margin.Right);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _viewModel?.PropertyChanged -= OnViewModelChanged;
        _viewModel = DataContext as SettingsViewModel;
        _viewModel?.PropertyChanged += OnViewModelChanged;
        Fold();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Fold();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Fold();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.IsWidePage))
        {
            Fold();
        }
        else if (e.PropertyName is nameof(SettingsViewModel.Tab))
        {
            MenuButton.Flyout!.Hide();
        }
    }

    private void Fold()
    {
        // Left (another page is shown): the tokens are not found then, and it folds when it is laid out again.
        if (Bounds.Width <= 0 || TopLevel.GetTopLevel(this) is null)
        {
            return;
        }

        var folds = LayoutFrom(key => this.FindResource(key)).Folds(Bounds.Width, _viewModel?.IsWidePage == true);
        if (Bar.IsVisible == folds)
        {
            return;
        }

        // The focus follows the menu into its button, and back.
        var hadFocus = folds ? MenuColumn.IsKeyboardFocusWithin : MenuButton.IsKeyboardFocusWithin;
        (Bar.IsVisible, MenuColumn.IsVisible) = (folds, !folds);
        if (hadFocus)
        {
            Dispatcher.UIThread.Post(() => (folds ? MenuButton : (InputElement?)Menu.Selected)?.Focus(), DispatcherPriority.Loaded);
        }
    }
}
