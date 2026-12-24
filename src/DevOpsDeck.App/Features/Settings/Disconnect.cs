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

    /// <param name="secretStore">Where the token is.</param>
    /// <param name="profile">The team profile in words, or null without one.</param>
    public static string Description(string secretStore, string? profile = null) =>
        $"The token is removed from {secretStore}. The saved organisation, project and team, "
        + (profile is null ? string.Empty : $"{profile}, ")
        + "and this connection's stored lists (sprints and everything else the app keeps for offline use), and the files written for \"Send to Claude\", "
        + "are deleted from this computer, as is which pipeline runs you hid on My work and which wiki you chose. "
        + "Nothing changes in Azure DevOps: revoke the token there if you no longer need it.";

    /// <summary>Only with a connection.</summary>
    public static ActionAvailability Check(ConnectionService connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Primary is null ? ActionAvailability.Unavailable("Not connected.") : ActionAvailability.Available;
    }

    /// <summary>Disconnect as an action: the dialog names what goes, and the send is <see cref="ConnectionService.DisconnectAsync"/>, then the files for Claude.</summary>
    public static ActionRequest Create(ConnectionService connection, ActiveConnection current, UnsentDrafts? unsent = null, HandoffFiles? handoff = null, KeptProfile? kept = null, ConnectionDrafts? drafts = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(current);
        var profile = kept?.InWords;
        var description = Description(connection.SecretStoreDescription, profile)
            + (kept?.HasUnapplied == true ? " Your changes to the team profile that are not applied go too." : string.Empty)
            + (InWords(drafts) is { } comments ? $" {char.ToUpperInvariant(comments[0])}{comments[1..]} on pull requests, never published, go too: this computer has the only copy." : string.Empty);
        return ActionRequest.ForLocalChoice(
            Title(current),
            unsent is not { Any: true }
                ? description
                : $"{description} Your {unsent.Noun} {unsent.Is} dropped too ({unsent.Unsent}).",
            $"{current.Organization.Name} · {current.Project} · {current.Team}",
            "Disconnect",
            _ => SendAsync(connection, handoff, drafts),
            "Disconnecting…",
            $"Disconnected from {current.Organization.Name}.",
            $"Deleted from this computer:\n"
                + $"token {ConnectionService.SecretKey(current.Organization)}\n"
                + $"saved connection {current.Organization.Name} · {current.Project} · {current.Team}\n"
                + (profile is null ? string.Empty : $"{profile}\n")
                + $"stored lists of {current.Organization.Name}\n"
                + (InWords(drafts) is { } texts ? $"{texts}\n" : string.Empty)
                + "files written for Send to Claude\n\n"
                + "Nothing is sent to Azure DevOps.") with
        {
            IsDestructive = true,
            StartsOnCancel = true,
            Offer = profile is null || kept is null ? null : new ActionOffer(KeptProfile.OfferText, kept.ExportAsync),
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

    // The token goes first (DisconnectAsync), the files for Claude last: what cannot be deleted keeps neither the token nor
    // the connection, and the notice says what is left.
    private static async Task SendAsync(ConnectionService connection, HandoffFiles? handoff, ConnectionDrafts? drafts)
    {
        Exception? failure = null;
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
        if (failure is null && filesDeleted && draftsDeleted)
        {
            return;
        }

        var left = WordText.Join([
            .. failure is null ? Array.Empty<string>() : ["the stored lists"],
            .. filesDeleted ? Array.Empty<string>() : ["the files written for Send to Claude"],
            .. draftsDeleted ? Array.Empty<string>() : ["your draft comments"]]);
        var message = $"Disconnected, and the token is deleted, but {left} could not {(filesDeleted && draftsDeleted ? "be" : "all be")} deleted from this computer.";
        throw failure is null
            ? new ActionFailedException(message) { PartWay = true }
            : new ActionFailedException(message, failure) { PartWay = true };
    }
}
