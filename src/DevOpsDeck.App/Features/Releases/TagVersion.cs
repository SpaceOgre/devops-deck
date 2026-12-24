using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>"Tag v2.9.0…" of a version that is not tagged yet, and "New tag…" of the page.</summary>
public static class TagVersion
{
    public static ActionAvailability Check(ReleaseRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Next is not { } next ? ActionAvailability.Unavailable($"{row.Name} is tagged already.")
            : next.Range is null ? ActionAvailability.Unavailable($"{next.After ?? "The version before it"} comes first: it is not tagged yet.")
            : ActionAvailability.Available;
    }

    /// <summary>
    /// The dialog, on <paramref name="next"/>'s branch with that version chosen, or on main with the next one there. It sends
    /// nothing and has read nothing yet: its reads start with it. <paramref name="done"/> is given the new tag's name, or null when
    /// none was created and the page has to be read again.
    /// </summary>
    public static async Task<ActionRequest?> CreateAsync(
        TagContext context, ActiveConnection connection, ReleaseLists? lists, NextVersion? next, Action<string?> done)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(done);
        if (connection.Profile.Versioning is not { } versioning || lists?.Value is not { } data)
        {
            context.Actions.ReportFailure("The versions are not read yet: try again once the page shows them.");
            return null;
        }

        var form = new VersionTagForm(
            await context.FormAsync(
                new TagReads(connection, versioning.Repository, data.RepositoryId),
                versioning.Repository,
                () => context.Current() is { } now && ReferenceEquals(now.Http, connection.Http) && now.ProjectId == connection.ProjectId && now.Profile.Versioning == versioning),
            versioning,
            data,
            lists.Contents,
            next?.Branch is { Length: > 0 } branch ? branch : versioning.MainBranchName,
            next is null ? null : VersionNames.TagName(versioning.Tag, next.Version));
        return TagContext.Request($"Tag a new version of {versioning.Repository}", form) with { Refresh = () => done(form.Created) };
    }
}
