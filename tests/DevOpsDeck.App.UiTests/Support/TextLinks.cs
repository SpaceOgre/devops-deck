using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using MarkView.Avalonia;

namespace DevOpsDeck.App.UiTests.Support;

/// <summary>The links MarkView drew in a text: invoking one is the click, with all that MarkView does with it.</summary>
internal static class TextLinks
{
    public static IReadOnlyList<AutomationPeer> In(MarkdownViewer viewer)
    {
        var found = new List<AutomationPeer>();
        Collect(ControlAutomationPeer.CreatePeerForElement(viewer));
        return found;

        void Collect(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren())
            {
                if (child.GetAutomationControlType() == AutomationControlType.Hyperlink && child.GetProvider<IInvokeProvider>() is not null)
                {
                    found.Add(child);
                }

                Collect(child);
            }
        }
    }
}
