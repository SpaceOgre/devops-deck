using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The page whose list has an item, for "Show in Pull requests" on an item in the main area. Decided from the page's rows
/// as they are, with its filters: a page not opened yet has none, and nothing is read to find out. A page the connection
/// or the settings leave out is never offered.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="registry">The slices' pages and kinds.</param>
/// <param name="opened">A page's view model when it was opened (for the item's project, where it shows one at a time), else null.</param>
internal sealed class ItemListPages(MainWindowViewModel shell, FeatureRegistry registry, Func<PageDefinition, ActiveConnection, object?> opened)
{
    /// <summary>The page that lists <paramref name="item"/> now, or null.</summary>
    public ItemListPage? Find(ItemRef item) =>
        registry.Pages.FirstOrDefault(p => p.ListsKinds.Contains(item.Kind)) is { } page
        && shell.Services.Connection.Of(item) is { } project
        && registry.IsAvailable(page, project)
        && opened(page, project) is IItemListPage list && list.Lists(item)
            ? new ItemListPage(page.Title, () =>
            {
                shell.NavigateTo(page.Key, project);
                if (list.SelectItem(item))
                {
                    shell.Panes.FocusRows();
                }
            })
            : null;
}
