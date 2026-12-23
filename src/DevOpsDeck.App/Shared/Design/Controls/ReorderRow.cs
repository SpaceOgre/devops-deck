using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// A row of a list the user orders (Settings › Team profile's environments): the row's fields as content, then Move up, Move
/// down and Remove as icon buttons with tooltips naming the item; Alt+Up and Alt+Down inside the row move it. Rows are
/// separated by a <c>Border.Subtle</c> rule. The commands come from the row's view model, which does the moving.
/// </summary>
public class ReorderRow : ContentControl
{
    public static readonly StyledProperty<ICommand?> MoveUpCommandProperty =
        AvaloniaProperty.Register<ReorderRow, ICommand?>(nameof(MoveUpCommand));

    public static readonly StyledProperty<ICommand?> MoveDownCommandProperty =
        AvaloniaProperty.Register<ReorderRow, ICommand?>(nameof(MoveDownCommand));

    public static readonly StyledProperty<ICommand?> RemoveCommandProperty =
        AvaloniaProperty.Register<ReorderRow, ICommand?>(nameof(RemoveCommand));

    public static readonly StyledProperty<bool> CanMoveUpProperty =
        AvaloniaProperty.Register<ReorderRow, bool>(nameof(CanMoveUp));

    public static readonly StyledProperty<bool> CanMoveDownProperty =
        AvaloniaProperty.Register<ReorderRow, bool>(nameof(CanMoveDown));

    public static readonly StyledProperty<bool> CanRemoveProperty =
        AvaloniaProperty.Register<ReorderRow, bool>(nameof(CanRemove), defaultValue: true);

    public static readonly StyledProperty<string?> ItemNameProperty =
        AvaloniaProperty.Register<ReorderRow, string?>(nameof(ItemName));

    public static readonly DirectProperty<ReorderRow, string> MoveUpTipProperty =
        AvaloniaProperty.RegisterDirect<ReorderRow, string>(nameof(MoveUpTip), o => o.MoveUpTip);

    public static readonly DirectProperty<ReorderRow, string> MoveDownTipProperty =
        AvaloniaProperty.RegisterDirect<ReorderRow, string>(nameof(MoveDownTip), o => o.MoveDownTip);

    public static readonly DirectProperty<ReorderRow, string> RemoveTipProperty =
        AvaloniaProperty.RegisterDirect<ReorderRow, string>(nameof(RemoveTip), o => o.RemoveTip);

    private string _moveUpTip = "Move up (Alt+Up)";
    private string _moveDownTip = "Move down (Alt+Down)";
    private string _removeTip = "Remove";

    public ICommand? MoveUpCommand
    {
        get => GetValue(MoveUpCommandProperty);
        set => SetValue(MoveUpCommandProperty, value);
    }

    public ICommand? MoveDownCommand
    {
        get => GetValue(MoveDownCommandProperty);
        set => SetValue(MoveDownCommandProperty, value);
    }

    public ICommand? RemoveCommand
    {
        get => GetValue(RemoveCommandProperty);
        set => SetValue(RemoveCommandProperty, value);
    }

    /// <summary>Whether Move up is on (not the first row).</summary>
    public bool CanMoveUp
    {
        get => GetValue(CanMoveUpProperty);
        set => SetValue(CanMoveUpProperty, value);
    }

    /// <summary>Whether Move down is on (not the last row).</summary>
    public bool CanMoveDown
    {
        get => GetValue(CanMoveDownProperty);
        set => SetValue(CanMoveDownProperty, value);
    }

    /// <summary>Whether the row has a Remove button (false for a list whose rows stay: Settings › Pages).</summary>
    public bool CanRemove
    {
        get => GetValue(CanRemoveProperty);
        set => SetValue(CanRemoveProperty, value);
    }

    /// <summary>The item in words, for the buttons' tooltips ("Move Test up").</summary>
    public string? ItemName
    {
        get => GetValue(ItemNameProperty);
        set => SetValue(ItemNameProperty, value);
    }

    public string MoveUpTip
    {
        get => _moveUpTip;
        private set => SetAndRaise(MoveUpTipProperty, ref _moveUpTip, value);
    }

    public string MoveDownTip
    {
        get => _moveDownTip;
        private set => SetAndRaise(MoveDownTipProperty, ref _moveDownTip, value);
    }

    public string RemoveTip
    {
        get => _removeTip;
        private set => SetAndRaise(RemoveTipProperty, ref _removeTip, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemNameProperty)
        {
            var name = string.IsNullOrWhiteSpace(ItemName) ? "this row" : ItemName;
            MoveUpTip = $"Move {name} up (Alt+Up)";
            MoveDownTip = $"Move {name} down (Alt+Down)";
            RemoveTip = $"Remove {name}";
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Up or Key.Down)
        {
            var command = e.Key == Key.Up ? MoveUpCommand : MoveDownCommand;
            var allowed = e.Key == Key.Up ? CanMoveUp : CanMoveDown;
            if (allowed && command?.CanExecute(null) == true)
            {
                command.Execute(null);
            }

            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }
}
