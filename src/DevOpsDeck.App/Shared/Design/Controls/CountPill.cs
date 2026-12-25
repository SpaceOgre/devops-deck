using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// One of a few choices beside each other, each with how much waits in it (home's projects): its text, then the number in
/// the waiting colour, nothing when there is none, and a sign when the number is not complete. The chosen one has a fill and an outline.
/// </summary>
[PseudoClasses(":selected")]
public class CountPill : Button
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<CountPill, string?>(nameof(Text));

    public static readonly StyledProperty<string?> CountProperty =
        AvaloniaProperty.Register<CountPill, string?>(nameof(Count));

    public static readonly StyledProperty<bool> IsSelectedProperty =
        AvaloniaProperty.Register<CountPill, bool>(nameof(IsSelected));

    public static readonly StyledProperty<bool> IsIncompleteProperty =
        AvaloniaProperty.Register<CountPill, bool>(nameof(IsIncomplete));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The number, or a text in its place (<c>…</c>); null or empty for none.</summary>
    public string? Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    public bool IsSelected
    {
        get => GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    /// <summary>Whether something could not be counted: a sign after the number, also without one. The tooltip says what.</summary>
    public bool IsIncomplete
    {
        get => GetValue(IsIncompleteProperty);
        set => SetValue(IsIncompleteProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(CountPill);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSelectedProperty)
        {
            PseudoClasses.Set(":selected", IsSelected);
            ControlAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !IsSelected, IsSelected);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CountPillAutomationPeer(this);
}

/// <summary>A pill as a screen reader sees it: a radio button that says whether it is the one chosen.</summary>
internal sealed class CountPillAutomationPeer(CountPill owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
{
    public bool IsSelected => owner.IsSelected;

    public ISelectionProvider? SelectionContainer => null;

    public void Select() => Invoke();

    public void AddToSelection() => Select();

    // One of them is always chosen: it cannot be taken away.
    public void RemoveFromSelection()
    {
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.RadioButton;
}
