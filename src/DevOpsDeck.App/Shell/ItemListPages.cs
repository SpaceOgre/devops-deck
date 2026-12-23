using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The page whose list has an item, for "Show in Pull requests" on an item in the main area. Decided from the page's rows
/// as they are, with its filters: a page not opened yet has none, and nothing is read to find out. A page the connection
/// or the settings leave out is never offered.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="registry">The slices' pages and kinds.</param>
/// <param name="opened">A page's view model when it was opened, else null.</param>
internal sealed class ItemListPages(MainWindowViewModel shell, FeatureRegistry registry, Func<string, object?> opened)
{
    /// <summary>The page that lists <paramref name="item"/> now, or null.</summary>
    public ItemListPage? Find(ItemRef item) =>
        registry.Pages.FirstOrDefault(p => p.ListsKinds.Contains(item.Kind)) is { } page
        && registry.IsAvailable(page, shell.Services.Connection.Current)
        && opened(page.Key) is IItemListPage list && list.Lists(item)
            ? new ItemListPage(page.Title, () =>
            {
                shell.NavigateTo(page.Key);
                if (list.SelectItem(item))
                {
                    shell.Panes.FocusRows();
                }
            })
            : null;
}
