using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Shell;

/// <summary>Tells an item this person may not see from one that could not be read: the first is explained, the second is an error.</summary>
internal sealed class ItemRefusals(FeatureRegistry registry, AppServices services)
{
    /// <summary>
    /// The explanation for <paramref name="tab"/>, or null while it has nothing to explain. A clear refusal (403) of an item
    /// never read is one. So is "not found" in a part of Azure DevOps that is refused as a whole, where it means the same.
    /// An item shown before keeps what it shows, with its error.
    /// </summary>
    /// <param name="tab">The item's tab.</param>
    /// <param name="inBrowser">Opens the link the item was opened by in the browser; null: the kind's address of its id.</param>
    public ItemRefusal? Explain(IItemTab tab, Func<Task>? inBrowser)
    {
        if (tab.LoadedAt is not null || tab.IsLoading || registry.FindItemKind(tab.Ref.Kind) is not { } kind)
        {
            return null;
        }

        var isAreaRefused = kind.Area is { } area && tab.Connection is { } of && AccessSettings.Of(services.Settings.Current, of.Key).IsRefused(area);
        if (tab.FailureKind != AdoErrorKind.Forbidden && !(isAreaRefused && tab.FailureKind == AdoErrorKind.NotFound))
        {
            return null;
        }

        var text = isAreaRefused
            ? $"{tab.Name} cannot be shown here: you have no access to {kind.Area!.Name} in this project."
            : $"{tab.Name} cannot be shown here: Azure DevOps says you have no access to it.";

        if (inBrowser is null && tab.Connection is { } connection && kind.WebAddress?.Invoke(connection, tab.Ref.Id) is { } address)
        {
            inBrowser = () => services.Launcher.OpenAsync(address);
        }

        return new ItemRefusal(text, inBrowser);
    }
}
