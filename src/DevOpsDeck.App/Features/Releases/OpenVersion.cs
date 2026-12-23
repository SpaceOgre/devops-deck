using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// Open in browser, Copy id and Copy link on a version. The page is the repository's files at the tag
/// (<c>{organisation}/{project}/_git/{repository}?version=GTv2.8.0</c>), or at the next version's branch (<c>GBrelease/2.8</c>):
/// the web's own address form (not a documented API), built from names, never from a payload. The id is the tag's name;
/// a version not tagged yet has none to copy. Nothing is sent to Azure DevOps.
/// </summary>
public static class OpenVersion
{
    /// <summary>The page of <paramref name="row"/>'s tag, or of its branch while it is not tagged.</summary>
    public static Uri Url(ActiveConnection connection, ReleaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(row);
        var repository = connection.Profile.Versioning?.Repository
            ?? throw new InvalidOperationException("The connection's profile has no versioning section.");
        var version = row.Tag is { } tag ? "GT" + tag.Name : "GB" + row.Next!.Branch;
        return new Uri($"{connection.ProjectUrl}_git/{AdoPath.Segment(repository)}?version={Uri.EscapeDataString(version)}");
    }

    public static ActionRequest Open(ActiveConnection connection, ReleaseRowViewModel row, IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return ActionRequest.OpenInBrowser(row.Name, row.IsNext ? "the branch's files" : "the tag's files", Url(connection, row), launcher.OpenAsync);
    }

    /// <summary>Copy id applies to a tagged version only.</summary>
    public static ActionAvailability CheckCopyId(ReleaseRowViewModel row) =>
        (row ?? throw new ArgumentNullException(nameof(row))).IsNext
            ? ActionAvailability.Unavailable($"{row.Name} is not tagged yet, so it has no tag to copy.")
            : ActionAvailability.Available;

    public static ActionRequest CopyId(ReleaseRowViewModel row, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(clipboard);
        return ActionRequest.Copy($"the tag {row.Name}", row.Name, $"Copied {row.Name}", clipboard.SetTextAsync);
    }

    public static ActionRequest CopyLink(ActiveConnection connection, ReleaseRowViewModel row, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(clipboard);
        return ActionRequest.Copy($"the link to {row.Name}", Url(connection, row).AbsoluteUri, $"Copied the link to {row.Name}", clipboard.SetTextAsync);
    }
}
