using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>Parts beside each other that a screen reader reads as one: the name it was given, and none of its parts.</summary>
internal sealed class SpokenPeer(Control owner) : ControlAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;

    protected override bool IsContentElementCore() => true;
}

/// <summary>A line of parts that is read as one; without a name, not at all.</summary>
internal sealed class SpokenLine : DockPanel
{
    protected override AutomationPeer OnCreateAutomationPeer() => new SpokenPeer(this);
}
