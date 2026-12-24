using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>Registers the Wiki page, last on the rail, and its palette commands.</summary>
public static class WikiFeature
{
    /// <summary>The page's key: <c>--view wiki</c>.</summary>
    public const string PageKey = "wiki";

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            PageKey,
            "Wiki",
            KindIcons.Wiki,
            RailPlacement.Top,
            context => new WikiViewModel(context.Services.Connection.Primary!, context.Services, context.Panes))
        {
            RequiresConnection = true,
            Area = AccessArea.Wiki,
            ListsKinds = [WikiLink.ItemKind],
        });
        shell.AddView<WikiViewModel>(() => new WikiView());

        // A page beside the selection, or in the main area: from a link in any text, a pasted address or the search.
        shell.AddView<WikiPageViewModel>(() => new WikiPageView());
        shell.AddItemKind(new ItemKindDefinition(WikiLink.ItemKind, "wiki page", OpenItem)
        {
            Keys = WikiKeyboard.Kind,
            Area = AccessArea.Wiki,
            Address = ItemAddressKind.WikiPage,
            WebAddress = (connection, id) => WikiLink.OfItemId(id) is { Path: { } path } link ? WikiAddress.Page(connection, link.Wiki, path, link.Branch) : null,
            PartAction = address => address.Wiki?.Anchor is { } anchor ? WikiLink.GoToAction + anchor : null,
        });
        shell.AddSubjectCommands(SubjectCommands);
        shell.AddPageCommands(PageKey, PageCommands);
    }

    private static WikiPageItemTab? OpenItem(FeatureContext context, string id) =>
        WikiLink.OfItemId(id) is { } link && context.Connection is { } connection
            ? new WikiPageItemTab(link, connection, context.Services, context.Navigator)
            : null;

    internal static IEnumerable<PaletteCommand> SubjectCommands(FeatureContext context, object content) =>
        content is WikiPageViewModel { Shown: { } shown } page
            ? WikiActions.All.Select(a => new PaletteCommand(a.Title, () => page.StartAction(a.Name)) { Detail = shown.Page.Title, Shortcut = a.Shortcut }.For(a, page.CanStart(a.Name)))
            : [];

    internal static IEnumerable<PaletteCommand> PageCommands(FeatureContext context)
    {
        if (context.Navigator.CurrentPage is not WikiViewModel page)
        {
            yield break;
        }

        yield return new PaletteCommand("Wiki: find a page by its title", page.RequestFindFocus) { Shortcut = "/", Detail = "find", IconKey = "Icon.Search" };
        foreach (var place in page.Board.Places.Where(p => p != page.Board.Place))
        {
            yield return new PaletteCommand($"Wiki: show {place.Name}", () => page.Board.Place = place) { Detail = "wiki", IconKey = KindIcons.Wiki };
        }
    }
}
