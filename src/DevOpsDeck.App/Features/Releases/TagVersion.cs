using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>What tagging a version needs beside the page's own data.</summary>
/// <param name="Actions">The action pipeline.</param>
/// <param name="Launcher">Opens the new tag in the browser.</param>
/// <param name="Targets">What a pipeline that the tag starts would replace.</param>
/// <param name="Current">The connection in use, to see that it is still the dialog's.</param>
/// <param name="Access">Which writes Azure DevOps refused before.</param>
/// <param name="Time">The clock.</param>
public sealed record TagVersionContext(
    ActionPipeline Actions, IUrlLauncher Launcher, IDeployTargetSource Targets, Func<ActiveConnection?> Current, TokenAccess Access, TimeProvider Time);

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
        TagVersionContext context, ActiveConnection connection, ReleaseLists? lists, NextVersion? next, Action<string?> done)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(done);
        if (connection.Profile.Versioning is not { } versioning || lists?.Value is not { } data)
        {
            context.Actions.ReportFailure("The versions are not read yet: try again once the page shows them.");
            return null;
        }

        var writes = await context.Access.ReadWritesAsync();
        var form = new VersionTagForm(
            new TagFormContext(
                new TagReads(connection, versioning.Repository, data.RepositoryId),
                versioning.Repository,
                () => context.Current() is { } now && ReferenceEquals(now.Http, connection.Http) && now.ProjectId == connection.ProjectId && now.Profile.Versioning == versioning
                    ? null
                    : "The connection or its profile changed since this dialog opened. Close it and start again.",
                context.Targets,
                context.Actions.ConfirmCommand,
                name => _ = context.Launcher.OpenAsync(VersionAddress.Url(connection, name)),
                context.Time,
                writes.Any(w => w.Refused && w.Scope == TokenScopes.TagMessages.Scope)),
            versioning,
            data,
            lists.Contents,
            next?.Branch is { Length: > 0 } branch ? branch : versioning.MainBranchName,
            next is null ? null : VersionNames.TagName(versioning.Tag, next.Version));
        return ActionRequest.ForForm(
            $"Tag a new version of {versioning.Repository}",
            "Creates one new tag. No tag that exists is moved or replaced, and the app cannot delete one.",
            form,
            "Create the tag") with
        {
            Name = CreateGitTag.ScopeKey,
            SendingMessage = "Creating the tag…",
            Refresh = () => done(form.Created),
        };
    }
}
