using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>What can be done with a wiki page, named once for the buttons, the keys and the palette. Only <see cref="Save"/> sends something to Azure DevOps.</summary>
public static class WikiActions
{
    /// <summary>O: the page in the browser.</summary>
    public static ActionDescriptor Open { get; } =
        new("open", "Wiki page: open in browser", "Open in browser", "O") { ToolTipLabel = "Open the page in the browser", Icon = "Icon.External" };

    /// <summary>Copies the page's path.</summary>
    public static ActionDescriptor CopyPath { get; } = CopyActions.Id("Wiki page", "the page's path") with { Title = "Wiki page: copy path", Label = "Copy path" };

    /// <summary>Copies the page's web address.</summary>
    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Wiki page", "the wiki") with { Main = 1 };

    /// <summary>E: opens the page to be written in.</summary>
    public static ActionDescriptor Edit { get; } = new("edit-wiki-page", "Wiki page: edit", "Edit", "E") { ToolTipLabel = "Edit the page", Icon = "Icon.Draft", Main = 2 };

    /// <summary>N: asks for the title of a new page below this one.</summary>
    public static ActionDescriptor NewSubPage { get; } = new("new-wiki-subpage", "Wiki page: new subpage", "New subpage…", "N") { ToolTipLabel = "New page below this one", Icon = "Icon.Plus", Main = 3 };

    /// <summary>A new page of the first level, when no other place is chosen.</summary>
    public static ActionDescriptor NewPage { get; } = new("new-wiki-page", "Wiki: new page", "New page…", string.Empty) { Icon = "Icon.Plus" };

    /// <summary>Deletes the text kept on this computer.</summary>
    public static ActionDescriptor Discard { get; } = new("discard-wiki-text", "Wiki page: discard my text", "Discard my text…", string.Empty) { Icon = "Icon.Close" };

    /// <summary>Puts the text kept on this computer on another page than its own.</summary>
    public static ActionDescriptor PutElsewhere { get; } =
        new("put-wiki-text-elsewhere", "Wiki page: put my text on another page", "Put it on another page…", string.Empty) { Icon = "Icon.Wiki" };

    /// <summary>What the app does not do itself.</summary>
    public static ActionDescriptor Rearrange { get; } =
        new("rearrange-wiki-page", "Wiki page: rename, move or delete in browser", "Rename, move or delete in browser", string.Empty) { Icon = "Icon.External" };

    /// <summary><c>--action wiki-width</c>: W, the page at the pane's width or the readable one.</summary>
    public const string WidthName = "wiki-width";

    /// <summary><c>--action wiki-outline</c>: T, "On this page" hidden or shown.</summary>
    public const string OutlineName = "wiki-outline";

    /// <summary>What W does now, in the words of a page that is <paramref name="full"/> wide or not. Nothing is sent.</summary>
    public static ActionDescriptor Width(bool full) =>
        full ? new(WidthName, "Wiki page: readable width", "Readable width", "W") : new(WidthName, "Wiki page: full width", "Full width", "W");

    /// <summary>What T does now, with "On this page" <paramref name="hidden"/> or shown. Nothing is sent.</summary>
    public static ActionDescriptor Outline(bool hidden) =>
        hidden
            ? new(OutlineName, "Wiki page: show “On this page”", "Show “On this page”", "T")
            : new(OutlineName, "Wiki page: hide “On this page”", "Hide “On this page”", "T");

    /// <summary>Every action on a page being read, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [Edit, NewSubPage, Open, CopyLink, CopyPath, PutElsewhere, Discard, Rearrange];

    /// <summary>Ctrl+S in the editor.</summary>
    public static ActionDescriptor Save { get; } = new("save-wiki-page", "Wiki page: save", "Save…", "Ctrl+S") { Icon = "Icon.Wiki", Main = 1 };

    /// <summary>What a save would change.</summary>
    public static ActionDescriptor SeeChanges { get; } = new("see-wiki-changes", "Wiki page: see my changes", "See changes", string.Empty) { Icon = "Icon.Draft", Main = 2 };

    /// <summary>Esc in the editor.</summary>
    public static ActionDescriptor Close { get; } = new("close-wiki-editor", "Wiki page: close the editor", "Close", "Esc") { Icon = "Icon.Close", Main = 3 };

    /// <summary>Every action on a page being written.</summary>
    public static IReadOnlyList<ActionDescriptor> Editing { get; } = [Save, SeeChanges, Close];

    internal static ActionRequest OpenPage(ActiveConnection connection, WikiShown page, IUrlLauncher launcher) =>
        ActionRequest.OpenInBrowser(page.Page.Title, "the wiki", page.WebAddress(connection), launcher.OpenAsync);

    /// <summary>Asks, then deletes the text kept here for a page; nothing is sent.</summary>
    internal static ActionRequest DiscardText(ConnectionWikiDrafts drafts, WikiDraftKey page) =>
        ActionRequest.ForLocalChoice(
            "Discard your text?",
            "What you wrote and did not save is deleted from this computer. It cannot be brought back. The wiki stays as it is.",
            page.Path[(page.Path.LastIndexOf('/') + 1)..],
            "Discard my text",
            async _ =>
            {
                // Another window may be writing in it now.
                var hold = await drafts.OpenAsync(page);
                using var held = hold.Page ?? throw new ActionFailedException($"Your text was not discarded. {hold.Problem}");
                if (!drafts.Remove(page))
                {
                    throw new ActionFailedException("Your text is still on this computer: its file could not be deleted now. Try again in a moment.");
                }
            },
            "Discarding…",
            "Your text was discarded.") with
        { Name = Discard.Name, IsDestructive = true };

    internal static ActionRequest CopyPagePath(WikiShown page, ITextClipboard clipboard) =>
        ActionRequest.Copy($"the path of {page.Page.Title}", page.Page.Path, $"Copied {page.Page.Path}", clipboard.SetTextAsync);

    internal static ActionRequest CopyPageLink(ActiveConnection connection, WikiShown page, ITextClipboard clipboard) =>
        ActionRequest.Copy($"the link to {page.Page.Title}", page.WebAddress(connection).AbsoluteUri, $"Copied the link to {page.Page.Title}", clipboard.SetTextAsync);
}

/// <summary>The page a pane shows, and the wiki it is in.</summary>
public sealed record WikiShown(WikiPlace Place, WikiPageRef Page)
{
    /// <summary>Its address on the web.</summary>
    public Uri WebAddress(ActiveConnection connection) => WikiAddress.Of(connection, Place, Page.Path);
}
