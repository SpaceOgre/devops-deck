using System.Text.Json.Nodes;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>How a save ended. What is said of it in a notice names no variable and no value.</summary>
public closed record GroupSaved
{
    /// <summary>It is saved, and what is there is what was sent.</summary>
    public sealed record Done(string Words) : GroupSaved;

    /// <summary>It is saved, but what is there is not what was sent, or could not be read.</summary>
    public sealed record Unlike(string Words) : GroupSaved;

    /// <summary>Azure DevOps refused it: nothing is saved.</summary>
    public sealed record Refused(string Words, AdoApiException Error) : GroupSaved;

    /// <summary>No answer, and the group is as it was: it may still arrive.</summary>
    public sealed record NotThere(string Words, AdoApiException Error) : GroupSaved;

    /// <summary>No answer, and the group is neither as it was nor as it was sent.</summary>
    public sealed record Changed(GroupRead Now, AdoApiException Error) : GroupSaved;

    /// <summary>No answer, and it could not be read either.</summary>
    public sealed record NotKnown(string Words, AdoApiException Error) : GroupSaved;
}

/// <summary>
/// Edit on a variable group: the read its dialog is made from, and the save. Azure DevOps replaces the whole group and tests no
/// revision, so the group is read again right before, and what is there is compared after.
/// </summary>
public static class EditVariableGroup
{
    /// <summary>The name the log gives the save: it holds nothing of the group.</summary>
    public const string RequestName = "edit-variable-group";

    public const string KeyVaultReason = "Edit: its variables come from an Azure Key Vault, and are changed there.";

    public const string NotAllowedReason = "Edit: Azure DevOps says that you may not change this group.";

    /// <summary>Whether Edit applies. What is not known does not stop it: a refusal then says why.</summary>
    public static ActionAvailability Check(LibraryGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return group.IsKeyVault ? ActionAvailability.Unavailable(KeyVaultReason)
            : group.MayManage == false ? ActionAvailability.Unavailable(NotAllowedReason)
            : ActionAvailability.Available;
    }

    /// <summary>
    /// The group as Azure DevOps sends it now; null when it is not there. Throws <see cref="AdoApiException"/> when it cannot be read.
    /// </summary>
    public static async Task<JsonObject?> GetAsync(ActiveConnection connection, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            return await connection.VariableGroups.GetAsync(connection.Project, id, cancellationToken);
        }
        catch (AdoApiException ex) when (ex.Kind == AdoErrorKind.NotFound)
        {
            return null;
        }
    }

    /// <summary>The group as it is now, to edit.</summary>
    public static async Task<GroupRead> ReadAsync(ActiveConnection connection, int id, GroupProjects projects, CancellationToken cancellationToken) =>
        GroupState.Read(await GetAsync(connection, id, cancellationToken), id, GroupState.AreSecretsKept, projects);

    /// <summary>What a save of <paramref name="edits"/> leaves there, to compare with: it holds no secret's value.</summary>
    public static JsonObject Meant(ActiveConnection connection, GroupState group, GroupEdits edits)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(edits);
        return edits.On(group, connection.ProjectId, isShown: true);
    }

    /// <summary>Whether <paramref name="there"/> is what <paramref name="meant"/> says.</summary>
    public static bool IsThere(JsonObject meant, JsonObject there) => Differences(meant, there).Count == 0;

    /// <summary>What is sent for <paramref name="edits"/>, as the dialog shows it: a secret's new value is <c>***</c>.</summary>
    public static WriteRequest Shown(ActiveConnection connection, GroupState group, GroupEdits edits)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(group);
        return WriteRequest.Json(
            connection.Http, "PUT", VariableGroupsClient.GroupPath(group.Id), Meant(connection, group, edits), AzureDevOps.Json.AdoJsonContext.Default.JsonObject);
    }

    /// <summary>
    /// Sends <paramref name="edits"/> on <paramref name="group"/>, which was read just now, once, and looks at what is there.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="group">The group as read right before.</param>
    /// <param name="edits">What the person changed.</param>
    /// <param name="sent">Run as soon as the request is on its way or answered: the typed secrets are let go of.</param>
    /// <param name="cancellationToken">Stops the save itself, never the look after it.</param>
    public static async Task<GroupSaved> SaveAsync(ActiveConnection connection, GroupState group, GroupEdits edits, Action sent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(sent);
        var body = edits.On(group, connection.ProjectId);
        JsonObject? answer = null;
        AdoApiException? unanswered = null;
        try
        {
            var saving = connection.VariableGroups.UpdateAsync(group.Id, body, cancellationToken);
            sent();
            answer = await saving;
        }
        catch (AdoApiException ex) when (!ex.WriteMayHaveArrived)
        {
            return new GroupSaved.Refused(RefusedText(ex), ex);
        }
        catch (AdoApiException ex)
        {
            unanswered = ex.WriteWasAccepted ? null : ex;
        }

        var meant = Meant(connection, group, edits);
        if (answer is not null && Differences(meant, answer) is { Count: 0 })
        {
            return new GroupSaved.Done("Saved the variable group.");
        }

        JsonObject? there;
        try
        {
            there = await GetAsync(connection, group.Id, CancellationToken.None);
        }
        catch (AdoApiException)
        {
            return unanswered is null
                ? new GroupSaved.Unlike("The variable group was saved, but it could not be read again to check that everything in it is as it was sent. Look at it before a pipeline uses it.")
                : new GroupSaved.NotKnown("Azure DevOps did not answer, and the group could not be read after it: your changes may have been saved. Nothing is sent again by itself. Save reads the group first and shows what is there.", unanswered);
        }

        var wrong = there is null ? null : Differences(meant, there);
        if (unanswered is null)
        {
            return wrong is { Count: 0 }
                ? new GroupSaved.Done("Saved the variable group.")
                : new GroupSaved.Unlike(wrong is null
                    ? "The variable group was saved, but it is not there any more."
                    : $"The variable group was saved, but not everything is as it was sent: {WordText.Join(wrong)}. Somebody may have changed it right after, or Azure DevOps did. Look at it in the browser before a pipeline uses it.");
        }

        if (wrong is { Count: 0 })
        {
            return new GroupSaved.Done("Saved the variable group. Azure DevOps did not answer, but your changes are there." + UnseenSecretText(edits));
        }

        var now = GroupState.Read(there, group.Id, GroupState.AreSecretsKept, group.Projects);
        return now is GroupRead.Editable { Group: var read } && read.IsSameAs(group)
            ? new GroupSaved.NotThere("Azure DevOps did not answer, and your changes are not there yet. They may still arrive. Nothing is sent again by itself: Save reads the group first.", unanswered)
            : new GroupSaved.Changed(now, unanswered);
    }

    /// <summary>What cannot be told of a save that was only seen by reading the group: whose a secret's value is.</summary>
    public static string UnseenSecretText(GroupEdits edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        return edits.Variables.Any(e => e is VariableEdit.Add { IsSecret: true } or VariableEdit.Change { MakesSecret: true } or VariableEdit.Change { IsValueGone: true })
            ? " A secret of that name is there; whether it has your value cannot be read."
            : string.Empty;
    }

    // An answer in another form than a group's is no proof that it was saved as it was sent.
    private static IReadOnlyList<string> Differences(JsonObject sent, JsonObject there)
    {
        try
        {
            return GroupEditRules.NotAsSent(sent, there);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return ["the form it came in"];
        }
    }

    /// <summary>What a save needs of the token, and of the person: a 401 too, since the group was read with this token right before.</summary>
    public static string NeedsText(AdoSignIn signIn) => signIn.HasScopes
        ? $"Most likely the token lacks {TokenScopes.VariableGroupsManage.Label}, which is optional and far-reaching, or you may not change this group."
        : "Most likely you may not change this group.";

    /// <summary>Why the group could not be read, for a notice: Azure DevOps's own words may name it, so they are not in it.</summary>
    public static string UnreadText(AdoApiException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.ServerMessage is null ? $"Could not read the variable group for editing. {error.Message}" : "Azure DevOps refused to read the variable group for editing.";
    }

    // In the dialog only: Azure DevOps's own words may name a variable.
    private static string RefusedText(AdoApiException error) =>
        error.NothingWasSent || error.StatusCode is null ? $"Nothing was saved. {error.Message}"
        : error.Kind is AdoErrorKind.Forbidden or AdoErrorKind.Unauthorized
            ? $"Azure DevOps refused it, and nothing was saved. {NeedsText(error.SignIn)}"
            : $"Azure DevOps refused it, and nothing was saved. {error.Message}";

    /// <summary>The save as an action: the dialog draws <paramref name="form"/>.</summary>
    public static ActionRequest Request(EditGroupForm form, Action refresh)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(refresh);
        return ActionRequest.ForForm($"Edit {form.GroupName}", "Pipelines read the new values the next time they start.", form, "Save") with
        {
            Name = RequestName,
            SendingMessage = "Saving the variable group…",
            Refresh = refresh,
        };
    }

    /// <summary>The dialog in place of the form for a group only the browser may change: it says why, and its button opens it there.</summary>
    public static ActionRequest InBrowser(string name, string why) =>
        ActionRequest.ForQuestion($"Edit {name} in the browser?", why, string.Empty, "Open in browser") with { Name = $"{RequestName}-in-browser", Subject = null };
}

/// <summary>Edit from the Library's pane: reads the group, opens the dialog, or says why it is edited in the browser.</summary>
public sealed class GroupEditing(LibraryPanel panel, AppServices services)
{
    private CancellationTokenSource? _reading;

    /// <summary>Another group was chosen, or the view left: a dialog still being read for does not open.</summary>
    public void Stop() => _reading?.Cancel();

    /// <summary>Opens the dialog for <paramref name="group"/>. Always null: it runs its own request.</summary>
    public async Task<ActionRequest?> RunAsync(LibraryGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        services.DialogOpening = opening.Task;
        try
        {
            if (await OpenAsync(group) is { } request)
            {
                var running = services.Actions.RunAsync(request.On(panel.Connection));
                opening.TrySetResult();
                if (await running == ActionOutcome.Sent && request.IsQuestion)
                {
                    return LibraryActions.OpenGroup(panel.Connection, group, services.Launcher);
                }
            }

            return null;
        }
        finally
        {
            opening.TrySetResult();
        }
    }

    private async Task<ActionRequest?> OpenAsync(LibraryGroup group)
    {
        using var stop = new CancellationTokenSource();
        _reading = stop;
        try
        {
            var connection = panel.Connection;
            var read = await EditVariableGroup.ReadAsync(connection, group.Id, new GroupProjects(connection.ProjectId, group.Others), stop.Token);
            var wasRefused = (await services.Connection.TokenAccess.ReadWritesAsync(connection, stop.Token))
                .Any(w => w.Refused && w.Scope == TokenScopes.VariableGroupsManage.Scope);
            if (stop.IsCancellationRequested)
            {
                return null;
            }

            if (services.Actions.IsBusy)
            {
                services.Actions.ReportBusy();
                return null;
            }

            if (read is GroupRead.Gone)
            {
                services.Actions.ReportFailure("The variable group is not there any more, or you may not read it.");
                panel.Refresh();
            }

            return read switch
            {
                GroupRead.Editable { Group: var state } => EditVariableGroup.Request(
                    new EditGroupForm(connection, state, services.Clipboard, panel.Clock, wasRefused), panel.RefreshAfterWrite),
                GroupRead.BrowserOnly { Why: var why } => EditVariableGroup.InBrowser(group.Name, why),
                GroupRead.Gone => null,
            };
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;
        }
        catch (AdoApiException ex)
        {
            services.Actions.ReportFailure(EditVariableGroup.UnreadText(ex));
            return null;
        }
        finally
        {
            _reading = null;
        }
    }
}
