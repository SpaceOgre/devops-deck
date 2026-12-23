using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One item open in the side pane, as a browser's tab: raised on its strip and rounded on top, the kind's icon (a work item
/// type in its colour), the id in mono, the state's dot, the title trimmed, and a close button. The active one takes the
/// pane's surface (it joins the pane under it) and a 2 px bar on top: <c>Accent</c> while the side pane has the focus,
/// <c>Border.Strong</c> otherwise. Unlike a <see cref="TabBarItem"/> (a section of one item: flat words with an underline),
/// it names an item. A click shows it (<see cref="Command"/>), the close button or a middle click closes it
/// (<see cref="CloseCommand"/>), a double click moves it to the main area (<see cref="MoveCommand"/>); Enter or Space show it, Delete closes it. <see cref="ItemTabStrip"/> sets
/// <see cref="IsCompact"/> (icon, id and state only, no close button) and hides the
/// tabs that do not fit. <see cref="IsPinned"/> (<c>:pinned</c>: no close button) is the list's selection as the narrow
/// stage's first tab, which has no <see cref="CloseCommand"/>, so a middle click and Delete do nothing either. Pseudo-classes: <c>:active</c>,
/// <c>:pane-focused</c>, <c>:compact</c>, <c>:pinned</c>; the focus ring on <c>:focus-visible</c>.
/// </summary>
[PseudoClasses(":active", ":pane-focused", ":compact", ":pinned")]
public class ItemTab : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> IconDataProperty =
        AvaloniaProperty.Register<ItemTab, Geometry?>(nameof(IconData));

    public static readonly StyledProperty<HexColour?> IconColourProperty =
        AvaloniaProperty.Register<ItemTab, HexColour?>(nameof(IconColour));

    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<ItemTab, string?>(nameof(Label));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<ItemTab, string?>(nameof(Title));

    public static readonly StyledProperty<StatusKind> StatusProperty =
        AvaloniaProperty.Register<ItemTab, StatusKind>(nameof(Status));

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<ItemTab, bool>(nameof(IsActive));

    public static readonly StyledProperty<bool> IsPaneFocusedProperty =
        AvaloniaProperty.Register<ItemTab, bool>(nameof(IsPaneFocused));

    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<ItemTab, bool>(nameof(IsCompact));

    public static readonly StyledProperty<bool> IsPinnedProperty =
        AvaloniaProperty.Register<ItemTab, bool>(nameof(IsPinned));

    public static readonly StyledProperty<string?> TipProperty =
        AvaloniaProperty.Register<ItemTab, string?>(nameof(Tip));

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<ItemTab, ICommand?>(nameof(Command));

    public static readonly StyledProperty<ICommand?> CloseCommandProperty =
        AvaloniaProperty.Register<ItemTab, ICommand?>(nameof(CloseCommand));

    public static readonly StyledProperty<ICommand?> MoveCommandProperty =
        AvaloniaProperty.Register<ItemTab, ICommand?>(nameof(MoveCommand));

    static ItemTab()
    {
        FocusableProperty.OverrideDefaultValue<ItemTab>(true);
        IsActiveProperty.Changed.AddClassHandler<ItemTab>((tab, _) =>
        {
            tab.UpdateState();

            // The strip keeps the active tab on it: a tab made active (from the overflow menu) lays the strip out again.
            (tab.GetVisualParent() as ItemTabStripPanel)?.InvalidateMeasure();
        });
        IsPaneFocusedProperty.Changed.AddClassHandler<ItemTab>((tab, _) => tab.UpdateState());
        IsCompactProperty.Changed.AddClassHandler<ItemTab>((tab, _) => tab.UpdateState());
        TipProperty.Changed.AddClassHandler<ItemTab>((tab, _) => tab.UpdateState());
        LabelProperty.Changed.AddClassHandler<ItemTab>((tab, _) => tab.UpdateState());
        TitleProperty.Changed.AddClassHandler<ItemTab>((tab, _) => tab.UpdateState());
        IsPinnedProperty.Changed.AddClassHandler<ItemTab>((tab, _) => tab.UpdateState());
    }

    public ItemTab() => UpdateState();

    /// <summary>The kind's icon (<c>Icon.Task</c>).</summary>
    public Geometry? IconData
    {
        get => GetValue(IconDataProperty);
        set => SetValue(IconDataProperty, value);
    }

    /// <summary>The icon's colour from data (a work item type's), or null for the neutral icon.</summary>
    public HexColour? IconColour
    {
        get => GetValue(IconColourProperty);
        set => SetValue(IconColourProperty, value);
    }

    /// <summary>The id as people write it (<c>4150</c>, <c>!4760</c>).</summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The item's title (or what stands for it while it loads); trimmed, left out on a compact tab.</summary>
    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The item's state, drawn as a status dot.</summary>
    public StatusKind Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>The tab shown in the pane.</summary>
    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>The side pane has the focus: the active tab's bar is in the accent.</summary>
    public bool IsPaneFocused
    {
        get => GetValue(IsPaneFocusedProperty);
        set => SetValue(IsPaneFocusedProperty, value);
    }

    /// <summary>Icon, id and state only (set by <see cref="ItemTabStrip"/> when titles do not fit).</summary>
    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>Pinned: drawn without a close button (the narrow stage's selection tab, which stays).</summary>
    public bool IsPinned
    {
        get => GetValue(IsPinnedProperty);
        set => SetValue(IsPinnedProperty, value);
    }

    /// <summary>The tooltip (<c>Task 4150 · Fix the retry budget</c>); else the label and title.</summary>
    public string? Tip
    {
        get => GetValue(TipProperty);
        set => SetValue(TipProperty, value);
    }

    /// <summary>Shows the tab: a click, Enter or Space.</summary>
    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    /// <summary>Closes the tab: the close button, a middle click, Delete.</summary>
    public ICommand? CloseCommand
    {
        get => GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }

    /// <summary>Moves the tab's item to the main area: a double click.</summary>
    public ICommand? MoveCommand
    {
        get => GetValue(MoveCommandProperty);
        set => SetValue(MoveCommandProperty, value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        if (e.Handled)
        {
            return;
        }

        var point = e.GetCurrentPoint(this).Properties;
        if (point.IsMiddleButtonPressed)
        {
            Run(CloseCommand);
            e.Handled = true;
        }
        else if (point.IsLeftButtonPressed)
        {
            Run(e.ClickCount == 2 && MoveCommand is not null ? MoveCommand : Command);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter or Key.Space:
                Run(Command);
                e.Handled = true;
                break;
            case Key.Delete:
                Run(CloseCommand);
                e.Handled = true;
                break;
        }
    }

    private static void Run(ICommand? command)
    {
        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
        }
    }

    private void UpdateState()
    {
        PseudoClasses.Set(":active", IsActive);
        PseudoClasses.Set(":pane-focused", IsPaneFocused);
        PseudoClasses.Set(":compact", IsCompact);
        PseudoClasses.Set(":pinned", IsPinned);
        var tip = Tip ?? (string.IsNullOrEmpty(Title) ? Label : $"{Label} · {Title}");
        ToolTip.SetTip(this, tip);
        Avalonia.Automation.AutomationProperties.SetName(this, tip);
    }
}
