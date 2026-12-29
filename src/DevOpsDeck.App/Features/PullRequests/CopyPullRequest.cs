using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Copy id (Ctrl+C with no text selected) and Copy link (Ctrl+Shift+C) on a pull request: the id as people write it in
/// a chat or a commit message (<c>4821</c>; the <c>!</c> is Azure DevOps's own mark, added where it is wanted) and its web
/// page. Nothing is sent to Azure DevOps.
/// </summary>
public static class CopyPullRequest
{
    public static ActionRequest Id(PullRequestSnapshot pr, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(pr);
        ArgumentNullException.ThrowIfNull(clipboard);
        var id = CopiedId.Of(pr.Id);
        return ActionRequest.Copy($"the id of !{id}", id, $"Copied {id}", clipboard.SetTextAsync);
    }

    public static ActionRequest Link(ActiveConnection connection, PullRequestSnapshot pr, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        var url = OpenInBrowser.Url(connection, pr).AbsoluteUri;
        return ActionRequest.Copy($"the link to !{pr.Id.ToString(CultureInfo.InvariantCulture)}", url, $"Copied the link to !{pr.Id.ToString(CultureInfo.InvariantCulture)}", clipboard.SetTextAsync);
    }
}
