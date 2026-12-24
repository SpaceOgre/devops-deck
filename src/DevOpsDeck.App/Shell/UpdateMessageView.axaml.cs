using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;

namespace DevOpsDeck.App.Shell;

public partial class UpdateMessageView : UserControl
{
    public UpdateMessageView()
    {
        InitializeComponent();
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new UpdateMessageAutomationPeer(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // It is made with its text, so no change would tell a screen reader of it; once it is in the tree, one does.
        Dispatcher.UIThread.Post(() =>
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(this);
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, null, peer.GetName());
        });
    }
}

/// <summary>The message as one piece of text, with its buttons as children.</summary>
internal sealed class UpdateMessageAutomationPeer(UpdateMessageView owner) : ContentControlAutomationPeer(owner)
{
    protected override string? GetNameCore() => (owner.DataContext as UpdateNews)?.Message is { } message ? $"{message.Title}. {message.Detail}" : null;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;
}
