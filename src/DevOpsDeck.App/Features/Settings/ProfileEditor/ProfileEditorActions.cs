using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// The <c>--action</c> names on Settings › Team profile: <c>profile:edit:&lt;section&gt;</c> (<c>environments</c>,
/// <c>versioning</c>, <c>merge-queue</c>, <c>pull-requests</c>; another section opens the JSON view there),
/// <c>profile:json</c>, <c>profile:back</c>, <c>profile:start-empty</c>, <c>profile:apply</c>, <c>profile:discard</c>,
/// <c>profile:export</c>, <c>profile:leave</c> (as leaving the tab), <c>profile:set:&lt;path&gt;=&lt;value&gt;</c> and
/// <c>profile:remove:&lt;path&gt;</c> (change the draft, for screenshots: <c>profile:set:environments[0].name=</c>),
/// <c>profile:rename-environment:&lt;from&gt;=&lt;to&gt;</c> (as typed in the Environments form: what names it follows),
/// <c>profile:deployments:targets|deploy|redeploy|app:&lt;name&gt;|mode:&lt;name&gt;</c> and <c>profile:pick:&lt;field&gt;</c> (see <see cref="Pick"/>).
/// </summary>
internal static class ProfileEditorActions
{
    public static bool Start(ProfileEditorViewModel editor, string name)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(name);
        if (string.Equals(name, ProfileEditorViewModel.ImportActionName, StringComparison.OrdinalIgnoreCase))
        {
            if (!editor.CanImport)
            {
                return false;
            }

            editor.ImportCommand.Execute(null);
            return true;
        }

        const string prefix = "profile:";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = name[prefix.Length..];
        if (rest.StartsWith("edit:", StringComparison.OrdinalIgnoreCase))
        {
            if (editor.Draft is null || ProfileSections.Parse(rest["edit:".Length..]) is not { } section)
            {
                return false;
            }

            editor.Edit(section);
            return true;
        }

        if (rest.StartsWith("deployments:", StringComparison.OrdinalIgnoreCase))
        {
            return DeploymentsAction(editor, rest["deployments:".Length..]);
        }

        if (rest.StartsWith("pick:", StringComparison.OrdinalIgnoreCase))
        {
            return Pick(editor, rest["pick:".Length..]);
        }

        if (rest.StartsWith("rename-environment:", StringComparison.OrdinalIgnoreCase))
        {
            return RenameEnvironment(editor, rest["rename-environment:".Length..]);
        }

        if (rest.StartsWith("set:", StringComparison.OrdinalIgnoreCase))
        {
            var assignment = rest["set:".Length..];
            var equals = assignment.IndexOf('=', StringComparison.Ordinal);
            return equals > 0 && editor.Draft is { } draft
                && draft.Edit(null, root => ProfileNodes.SetPath(root, assignment[..equals], assignment[(equals + 1)..]));
        }

        if (rest.StartsWith("remove:", StringComparison.OrdinalIgnoreCase))
        {
            var path = rest["remove:".Length..];
            return editor.Draft is { } draft && draft.Edit(null, root => ProfileNodes.RemovePath(root, path));
        }

        switch (rest.ToUpperInvariant())
        {
            case "JSON":
                editor.EditJson();
                return editor.Draft is not null;
            case "BACK":
                editor.Back();
                return true;
            case "START-EMPTY":
                editor.StartEmpty();
                return editor.Draft is not null;
            case "APPLY":
                editor.Apply();
                return true;
            case "DISCARD":
                editor.Discard();
                return true;
            case "EXPORT":
                _ = editor.ExportAsync();
                return true;
            case "LEAVE":
                editor.Left();
                return true;
            default:
                return false;
        }
    }

    // profile:rename-environment:<from>=<to>: renames an environment as typing in the Environments form would, so the
    // targets and deploy modes that name it follow (profile:set changes only the path it names).
    private static bool RenameEnvironment(ProfileEditorViewModel editor, string assignment)
    {
        var equals = assignment.IndexOf('=', StringComparison.Ordinal);
        if (equals <= 0 || editor.Draft is null)
        {
            return false;
        }

        editor.Edit(ProfileSection.Environments);
        var row = editor.Environments?.Rows.FirstOrDefault(r => string.Equals(r.Name, assignment[..equals], StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return false;
        }

        row.Name = assignment[(equals + 1)..];
        return true;
    }

    // profile:deployments:targets|deploy|redeploy|app:<name>|mode:<name>: the Deployments form at that page, app or mode.
    private static bool DeploymentsAction(ProfileEditorViewModel editor, string what)
    {
        if (editor.Draft is null || editor.Deployments is not { } form)
        {
            return false;
        }

        editor.Edit(ProfileSection.Deployments);
        if (what.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
        {
            return form.SelectApp(what["app:".Length..]);
        }

        if (what.StartsWith("mode:", StringComparison.OrdinalIgnoreCase))
        {
            return form.Deploy.SelectMode(what["mode:".Length..]);
        }

        switch (what.ToUpperInvariant())
        {
            case "TARGETS":
                form.Page = DeploymentsPage.Targets;
                return true;
            case "DEPLOY":
                form.Page = DeploymentsPage.Deploy;
                return true;
            case "REDEPLOY":
                form.Page = DeploymentsPage.Redeploy;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// <c>profile:pick:&lt;field&gt;</c>: opens a pick list's drop-down for a screenshot, on the form that shows it (opened
    /// when another is shown): <c>repository</c> (Versioning), <c>check</c> (Merge queue), <c>field</c> (the first environment's work item field),
    /// <c>pipeline</c> (the chosen app's first target's first pipeline), <c>stage</c> (its stage), <c>deploy-pipeline</c>
    /// and <c>redeploy-pipeline</c>.
    /// </summary>
    private static bool Pick(ProfileEditorViewModel editor, string field)
    {
        if (editor.Draft is null)
        {
            return false;
        }

        PickField? picker;
        switch (field.ToUpperInvariant())
        {
            case "REPOSITORY":
                editor.Edit(ProfileSection.Versioning);
                picker = editor.Versioning?.RepositoryField;
                break;
            case "CHECK":
                editor.Edit(ProfileSection.MergeQueue);
                picker = editor.MergeQueue?.StatusContextField;
                break;
            case "FIELD":
                editor.Edit(ProfileSection.Environments);
                picker = editor.Environments?.Rows.FirstOrDefault()?.Field;
                break;
            case "PIPELINE" or "STAGE":
                if (!editor.IsDeploymentsForm)
                {
                    editor.Edit(ProfileSection.Deployments);
                }

                editor.Deployments!.Page = DeploymentsPage.Targets;
                var target = editor.Deployments.Slots.Select(s => s.Target).FirstOrDefault(t => t is not null);
                picker = field.Equals("stage", StringComparison.OrdinalIgnoreCase) ? target?.Stage : target?.Pipelines.FirstOrDefault()?.Field;
                break;
            case "DEPLOY-PIPELINE":
                editor.Edit(ProfileSection.Deployments);
                editor.Deployments!.Page = DeploymentsPage.Deploy;
                picker = editor.Deployments.Deploy.Pipeline;
                break;
            case "REDEPLOY-PIPELINE":
                editor.Edit(ProfileSection.Deployments);
                editor.Deployments!.Page = DeploymentsPage.Redeploy;
                picker = editor.Deployments.Redeploy.Pipeline;
                break;
            default:
                return false;
        }

        picker?.Open();
        return picker is not null;
    }
}
