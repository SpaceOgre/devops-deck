using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace DevOpsDeck.App.Shared.Design.Controls;

/// <summary>
/// Two or three choices as joined buttons, one of them chosen. As a <see cref="TabBar"/> the view model is the only
/// truth: each <see cref="ChoiceButton"/>'s <c>IsSelected</c> is bound one way and a click, Enter or Space runs its
/// command. Left and Right move between them. For more choices use a list.
/// </summary>
public class ChoiceButtons : TabBar
{
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new ChoiceButton();

    protected override AutomationPeer OnCreateAutomationPeer() => new TabBarAutomationPeer(this, AutomationControlType.Group);
}

/// <summary>One choice of <see cref="ChoiceButtons"/>: a radio button to a screen reader.</summary>
public class ChoiceButton : TabBarItem
{
    protected override AutomationPeer OnCreateAutomationPeer() => new TabBarItemAutomationPeer(this, AutomationControlType.RadioButton);
}
