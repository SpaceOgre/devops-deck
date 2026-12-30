using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Claude;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Deletes the current connection's cached data from this computer (the lists the app keeps for a fast start and
/// offline use, and the profile pictures, on disk and in memory) and loads everything again from Azure DevOps, through
/// the action pipeline. The token, the saved connection and the settings stay. Nothing is sent to Azure DevOps.
/// </summary>
public static class ClearCache
{
    /// <summary>The <c>--action</c> name on the Settings page.</summary>
    public const string ActionName = "clear-cache";

    /// <summary>The palette's title.</summary>
    public const string PaletteTitle = "Settings: clear stored lists";

    public static string Title(ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"Clear the stored lists of {connection.Organization.Name}?";
    }

    public static string Description(bool hasToken) =>
        "The lists the app keeps for this connection (pull requests, work items, sprints, pipeline runs, approvals)"
        + (hasToken ? ", what Settings has seen the token write" : string.Empty) + " and its profile pictures are deleted from this computer, as are the files written "
        + "for \"Send to Claude\", and everything loads again from Azure DevOps. The pipeline runs you hid on My work show again. "
        + (hasToken ? "The token, the connection" : "The connection, your sign-in") + " and your settings stay.";

    /// <summary>Only with a connection.</summary>
    public static ActionAvailability Check(ConnectionService connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Primary is null ? ActionAvailability.Unavailable("Not connected.") : ActionAvailability.Available;
    }

    /// <summary>
    /// Clear stored lists as an action: the dialog names what goes and what stays; the send is
    /// <see cref="ConnectionService.ClearCachedDataAsync"/> with the avatar memory cleared too.
    /// </summary>
    public static ActionRequest Create(ConnectionService connection, ActiveConnection current, IAvatarSource avatars, HandoffFiles? handoff = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(avatars);

        var hasToken = connection.CliSignIn is null;

        // Each project's lists go: with several, all of them are named.
        var projects = connection.Projects;
        var place = projects.Count > 1
            ? $"{current.Organization.Name} · {WordText.Join([.. projects.Select(p => p.Project)])}"
            : $"{current.Organization.Name} · {current.Project} · {current.Team}";
        return ActionRequest.ForLocalChoice(
            Title(current),
            Description(hasToken),
            place,
            "Clear stored lists",
            async _ =>
            {
                var deleted = handoff?.DeleteAll() ?? true;
                await connection.ClearCachedDataAsync(avatars.ClearAsync);
                if (!deleted)
                {
                    throw new ActionFailedException(
                        "Cleared the stored lists, but the files written for Send to Claude could not all be deleted from this computer.")
                    { PartWay = true };
                }
            },
            "Clearing the stored lists…",
            $"Cleared the stored lists of {current.Organization.Name}. Loading them again from Azure DevOps.",
            $"Deleted from this computer:\n"
                + $"stored lists of {(projects.Count > 1 ? place : current.Organization.Name)}\n"
                + $"profile pictures of {current.Organization.Name}\n"
                + (hasToken ? $"writes seen with the token on {current.Organization.Name}\n" : string.Empty)
                + "files written for Send to Claude\n\n"
                + "Kept: " + (hasToken ? $"token {ConnectionService.SecretKey(current.Organization)}, " : string.Empty)
                + $"connection {place}, settings\n\n"
                + "Nothing is sent to Azure DevOps; the pages read everything again.");
    }
}
