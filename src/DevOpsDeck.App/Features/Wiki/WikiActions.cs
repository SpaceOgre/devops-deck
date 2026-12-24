using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>What can be done with a wiki page, named once for the buttons, the keys and the palette. None sends anything to Azure DevOps.</summary>
public static class WikiActions
{
    /// <summary>O: the page in the browser.</summary>
    public static ActionDescriptor Open { get; } =
        new("open", "Wiki page: open in browser", "Open in browser", "O") { ToolTipLabel = "Open the page in the browser", Icon = "Icon.External" };

    /// <summary>Copies the page's path.</summary>
    public static ActionDescriptor CopyPath { get; } = CopyActions.Id("Wiki page", "the page's path") with { Title = "Wiki page: copy path", Label = "Copy path" };

    /// <summary>Copies the page's web address.</summary>
    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Wiki page", "the wiki") with { Main = 1 };

    /// <summary>Every action, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [Open, CopyLink, CopyPath];

    internal static ActionRequest OpenPage(ActiveConnection connection, WikiShown page, IUrlLauncher launcher) =>
        ActionRequest.OpenInBrowser(page.Page.Title, "the wiki", page.WebAddress(connection), launcher.OpenAsync);

    internal static ActionRequest CopyPagePath(WikiShown page, ITextClipboard clipboard) =>
        ActionRequest.Copy($"the path of {page.Page.Title}", page.Page.Path, $"Copied {page.Page.Path}", clipboard.SetTextAsync);

    internal static ActionRequest CopyPageLink(ActiveConnection connection, WikiShown page, ITextClipboard clipboard) =>
        ActionRequest.Copy($"the link to {page.Page.Title}", page.WebAddress(connection).AbsoluteUri, $"Copied the link to {page.Page.Title}", clipboard.SetTextAsync);
}

/// <summary>The page a pane shows, and the wiki it is in.</summary>
public sealed record WikiShown(WikiPlace Place, WikiPageRef Page)
{
    /// <summary>Its address on the web.</summary>
    public Uri WebAddress(ActiveConnection connection) =>
        WikiAddress.Page(connection, Place.Wiki.Name, Page.Path, Place.Wiki.IsCode ? Place.Branch : null)
        ?? WikiAddress.Page(connection, Place.Wiki.Id.ToString("D"), Page.Path, Place.Wiki.IsCode ? Place.Branch : null)!;
}
