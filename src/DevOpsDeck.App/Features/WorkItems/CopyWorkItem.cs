using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// Copy id (Ctrl+C with no text selected) and Copy link (Ctrl+Shift+C) on a work item: its id as people write it
/// (<c>4102</c>) and its web page. Nothing is sent to Azure DevOps.
/// </summary>
public static class CopyWorkItem
{
    public static ActionRequest Id(WorkItemSnapshot item, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(clipboard);
        var id = CopiedId.Of(item.Id);
        return ActionRequest.Copy($"the id of {item.Name}", id, $"Copied {id}", clipboard.SetTextAsync);
    }

    public static ActionRequest Link(ActiveConnection connection, WorkItemSnapshot item, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(clipboard);
        return ActionRequest.Copy($"the link to {item.Name}", OpenWorkItemInBrowser.Url(connection, item).AbsoluteUri, $"Copied the link to {item.Name}", clipboard.SetTextAsync);
    }
}
