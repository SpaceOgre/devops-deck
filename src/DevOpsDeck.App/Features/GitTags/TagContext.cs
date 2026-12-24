using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>What opening a tag dialog needs beside the repository.</summary>
/// <param name="Actions">The action pipeline.</param>
/// <param name="Launcher">Opens the new tag in the browser.</param>
/// <param name="Targets">What a pipeline that the tag starts would replace.</param>
/// <param name="Current">The project's connection as it is now, to see that it is still the dialog's; null when it is gone.</param>
/// <param name="Access">Which writes Azure DevOps refused before.</param>
/// <param name="Time">The clock.</param>
/// <param name="Opening">Told of a dialog on its way: done once it is open (<see cref="AppServices.DialogOpening"/>).</param>
public sealed record TagContext(
    ActionPipeline Actions, IUrlLauncher Launcher, IDeployTargetSource Targets, Func<ActiveConnection?> Current, TokenAccess Access, TimeProvider Time, Action<Task> Opening)
{
    /// <summary>For tags in <paramref name="connection"/>'s project.</summary>
    public static TagContext For(AppServices services, ActiveConnection connection)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new(services.Actions, services.Launcher, services.DeployTargets, () => services.Connection.Now(connection), services.Connection.TokenAccess, services.Sync.Time, opening => services.DialogOpening = opening);
    }

    /// <summary>What a dialog over <paramref name="reads"/> works with, that sends only while <paramref name="isSame"/>. No request.</summary>
    public async Task<TagFormContext> FormAsync(TagReads reads, string repositoryName, Func<bool> isSame)
    {
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(isSame);
        var reading = Access.ReadWritesAsync(reads.Connection);
        Opening(OpenedAsync(reading));
        var writes = await reading;
        return new TagFormContext(
            reads,
            repositoryName,
            () => isSame() ? null : "The connection or its profile changed since this dialog opened. Close it and start again.",
            Targets,
            Actions.ConfirmCommand,
            (repository, tag) => _ = Launcher.OpenAsync(TagAddress.Url(reads.Connection, repository, tag)),
            Time,
            writes.Any(w => w.Refused && w.Scope == TokenScopes.TagMessages.Scope));
    }

    private async Task OpenedAsync(Task reading)
    {
        await reading;

        // While another action is sent this dialog is refused: none is on its way, and a later one is not it.
        if (!Actions.IsSending)
        {
            await Actions.WhenConfirmingAsync();
        }
    }

    /// <summary>The dialog of <paramref name="form"/>, which sends nothing before its button is pressed.</summary>
    public static ActionRequest Request(string title, TagForm form) => ActionRequest.ForForm(
        title,
        "Creates one new tag. No tag that exists is moved or replaced, and the app cannot delete one.",
        form,
        "Create the tag") with
    {
        Name = CreateGitTag.ScopeKey,
        SendingMessage = "Creating the tag…",
    };
}
