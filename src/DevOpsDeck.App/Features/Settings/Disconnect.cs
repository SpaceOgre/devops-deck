using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Removes the token from the OS credential store, and the saved connection and its cached snapshots from this
/// computer (its sync sources are stopped first), through the action pipeline as a destructive action. Nothing is
/// sent to Azure DevOps; the token itself stays valid until it expires or is revoked there.
/// </summary>
public static class Disconnect
{
    /// <summary>The <c>--action</c> name on the Settings page.</summary>
    public const string ActionName = "disconnect";

    public static string Title(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"Disconnect from {connection.Organization.Name}?";
    }

    /// <param name="secretStore">Where the token is; null when the person signed in with the Azure CLI, which has none stored.</param>
    /// <param name="profile">The team profiles in words, or null without one.</param>
    public static string Description(string? secretStore, string? profile = null) =>
        (secretStore is null ? string.Empty : $"The token is removed from {secretStore}. ") + "The saved organisation, project and team, "
        + (profile is null ? string.Empty : $"{profile}, ")
        + "and this connection's stored lists (sprints and everything else the app keeps for offline use), and the files written for \"Send to Claude\", "
        + "are deleted from this computer, as is which pipeline runs you hid on My work and which wiki you chose. "
        + (secretStore is null
            ? "Nothing changes in Azure DevOps, and the Azure CLI stays signed in on this computer."
            : "Nothing changes in Azure DevOps: revoke the token there if you no longer need it.");

    /// <summary>Only with a connection.</summary>
    public static ActionAvailability Check(ConnectionService connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Primary is null ? ActionAvailability.Unavailable("Not connected.") : ActionAvailability.Available;
    }

    /// <summary>Disconnect as an action: the dialog names what goes, and the send is <see cref="ConnectionService.DisconnectAsync"/>, then the files for Claude.</summary>
    public static ActionRequest Create(ConnectionService connection, ActiveConnection current, UnsentDrafts? unsent = null, HandoffFiles? handoff = null, KeptProfile? kept = null, ConnectionDrafts? drafts = null, ConnectionWikiDrafts? pages = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(current);
        var profile = kept?.AllInWords;
        var hasToken = connection.CliSignIn is null;
        var description = Description(hasToken ? connection.SecretStoreDescription : null, profile)
            + (kept?.UnappliedInWords is { } changes ? $" {WordText.Capital(changes)} go too." : string.Empty)
            + (InWords(drafts) is { } comments ? $" {char.ToUpperInvariant(comments[0])}{comments[1..]} on pull requests, never published, go too: this computer has the only copy." : string.Empty)
            + (InWords(pages) is { } texts ? $" {char.ToUpperInvariant(texts[0])}{texts[1..]}, never saved to the wiki, go too: this computer has the only copy." : string.Empty);
        return ActionRequest.ForLocalChoice(
            Title(current),
            unsent is not { Any: true }
                ? description
                : $"{description} Your {unsent.Noun} {unsent.Is} dropped too ({unsent.Unsent}).",
            $"{current.Organization.Name} · {current.Project} · {current.Team}",
            "Disconnect",
            _ => SendAsync(connection, handoff, drafts, pages),
            "Disconnecting…",
            $"Disconnected from {current.Organization.Name}.",
            $"Deleted from this computer:\n"
                + (hasToken ? $"token {ConnectionService.SecretKey(current.Organization)}\n" : string.Empty)
                + $"saved connection {current.Organization.Name} · {current.Project} · {current.Team}\n"
                + (profile is null ? string.Empty : $"{profile}\n")
                + $"stored lists of {current.Organization.Name}\n"
                + (InWords(drafts) is { } draftLine ? $"{draftLine}\n" : string.Empty)
                + (InWords(pages) is { } wikiLine ? $"{wikiLine}\n" : string.Empty)
                + "files written for Send to Claude\n\n"
                + "Nothing is sent to Azure DevOps.") with
        {
            IsDestructive = true,
            StartsOnCancel = true,
            Offer = profile is null || kept is null ? null : new ActionOffer(KeptProfile.OfferText, kept.ExportAllAsync),
        };
    }

    // "3 draft comments", also when only a file set aside is left; null when there is nothing of them.
    private static string? InWords(ConnectionDrafts? drafts) => drafts?.All.Count switch
    {
        null => null,
        0 => drafts.HasSetAside || drafts.Problem is not null ? "the draft comments that could not be read" : null,
        1 => "1 draft comment",
        { } count => $"{count.ToString(System.Globalization.CultureInfo.InvariantCulture)} draft comments",
    };

    private static string? InWords(ConnectionWikiDrafts? pages) => pages?.All.Count switch
    {
        null => null,
        0 => pages.HasSetAside || pages.Problem is not null ? "the wiki texts that could not be read" : null,
        { } count => WordText.Count(count, "wiki text"),
    };

    // The token goes first (DisconnectAsync), the files for Claude last: what cannot be deleted keeps neither the token nor
    // the connection, and the notice says what is left.
    private static async Task SendAsync(ConnectionService connection, HandoffFiles? handoff, ConnectionDrafts? drafts, ConnectionWikiDrafts? pages)
    {
        Exception? failure = null;
        var hadToken = connection.CliSignIn is null;
        try
        {
            await connection.DisconnectAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && connection.Primary is null)
        {
            failure = ex;
        }

        var filesDeleted = handoff?.DeleteAll() ?? true;
        var draftsDeleted = drafts?.DeleteAll() ?? true;
        var pagesDeleted = pages?.DeleteAll() ?? true;
        if (failure is null && filesDeleted && draftsDeleted && pagesDeleted)
        {
            return;
        }

        var left = WordText.Join([
            .. failure is null ? Array.Empty<string>() : ["the stored lists"],
            .. filesDeleted ? Array.Empty<string>() : ["the files written for Send to Claude"],
            .. draftsDeleted ? Array.Empty<string>() : ["your draft comments"],
            .. pagesDeleted ? Array.Empty<string>() : ["your wiki texts"]]);
        var message = $"Disconnected{(hadToken ? ", and the token is deleted" : string.Empty)}, but {left} could not {(filesDeleted && draftsDeleted && pagesDeleted ? "be" : "all be")} deleted from this computer.";
        throw failure is null
            ? new ActionFailedException(message) { PartWay = true }
            : new ActionFailedException(message, failure) { PartWay = true };
    }
}
