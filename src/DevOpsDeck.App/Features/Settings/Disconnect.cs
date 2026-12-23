using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Connection;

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
        + "are deleted from this computer, as is which pipeline runs you hid on My work. "
        + "Nothing changes in Azure DevOps: revoke the token there if you no longer need it.";

    /// <summary>Only with a connection.</summary>
    public static ActionAvailability Check(ConnectionService connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Current is null ? ActionAvailability.Unavailable("Not connected.") : ActionAvailability.Available;
    }

    /// <summary>Disconnect as an action: the dialog names what goes, and the send is <see cref="ConnectionService.DisconnectAsync"/>, then the files for Claude.</summary>
    public static ActionRequest Create(ConnectionService connection, ActiveConnection current, string? unsentPlan = null, HandoffFiles? handoff = null, KeptProfile? kept = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(current);
        var profile = kept?.InWords;
        var description = Description(connection.SecretStoreDescription, profile)
            + (kept?.HasUnapplied == true ? " Your changes to the team profile that are not applied go too." : string.Empty);
        return ActionRequest.ForLocalChoice(
            Title(current),
            unsentPlan is null
                ? description
                : $"{description} Your plan is dropped too ({unsentPlan}).",
            $"{current.Organization.Name} · {current.Project} · {current.Team}",
            "Disconnect",
            _ => SendAsync(connection, handoff),
            "Disconnecting…",
            $"Disconnected from {current.Organization.Name}.",
            $"Deleted from this computer:\n"
                + $"token {ConnectionService.SecretKey(current.Organization)}\n"
                + $"saved connection {current.Organization.Name} · {current.Project} · {current.Team}\n"
                + (profile is null ? string.Empty : $"{profile}\n")
                + $"stored lists of {current.Organization.Name}\n"
                + "files written for Send to Claude\n\n"
                + "Nothing is sent to Azure DevOps.") with
        {
            IsDestructive = true,
            StartsOnCancel = true,
            Offer = profile is null || kept is null ? null : new ActionOffer(KeptProfile.OfferText, kept.ExportAsync),
        };
    }

    // The token goes first (DisconnectAsync), the files for Claude last: what cannot be deleted keeps neither the token nor
    // the connection, and the notice says what is left.
    private static async Task SendAsync(ConnectionService connection, HandoffFiles? handoff)
    {
        Exception? failure = null;
        try
        {
            await connection.DisconnectAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && connection.Current is null)
        {
            failure = ex;
        }

        var filesDeleted = handoff?.DeleteAll() ?? true;
        if (failure is null && filesDeleted)
        {
            return;
        }

        var left = failure is null ? "the files written for Send to Claude could not all be"
            : filesDeleted ? "the stored lists could not be"
            : "the stored lists and the files written for Send to Claude could not all be";
        var message = $"Disconnected, and the token is deleted, but {left} deleted from this computer.";
        throw failure is null
            ? new ActionFailedException(message) { PartWay = true }
            : new ActionFailedException(message, failure) { PartWay = true };
    }
}
