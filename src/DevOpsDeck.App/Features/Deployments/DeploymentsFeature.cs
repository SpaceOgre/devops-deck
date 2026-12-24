using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// Registers the "Deployments" page (after Pipelines on the rail): the state of each deploy target of the profile, with
/// the approvals waiting for me first. The page exists only for a connection whose profile has deploy targets; without
/// them it is absent from the rail, the palette and <c>--view</c>. Also the palette commands on a selected target.
/// </summary>
public static class DeploymentsFeature
{
    /// <summary>The page's key: <c>--view deployments</c>.</summary>
    public const string PageKey = "deployments";

    /// <summary>Whether <paramref name="connection"/> has the page: its profile has at least one deploy target.</summary>
    public static bool IsAvailable(ActiveConnection? connection) => connection?.Profile.HasDeployments == true;

    /// <summary>
    /// Whether the deployments are left out, because Azure DevOps refused to show the runs and the user does not show this
    /// page anyway: nothing holds <see cref="DeploymentLists"/> then, on any page.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="project">The project; the first when left out.</param>
    public static bool IsLeftOut(AppSettings settings, ProjectKey? project = null) =>
        (project is null ? AccessSettings.Of(settings) : AccessSettings.Of(settings, project)).LeavesOut(AccessSettings.PageKey(PageKey), AccessArea.Runs);

    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            PageKey,
            "Deployments",
            KindIcons.Deployment,
            RailPlacement.Top,
            context => new DeploymentsViewModel(context.Services.Connection.Primary!, context.Services, context.Panes))
        {
            RequiresConnection = true,
            ListsKinds = [Pipelines.PipelinesFeature.ApprovalItemKind],
            Area = AccessArea.Runs,
            IsAvailable = IsAvailable,
            Needs = "a profile with a deployments section",
        });
        shell.AddView<DeploymentsViewModel>(() => new DeploymentsView());

        // The forms of the Deploy, Redeploy and Roll back dialogs, drawn inside the confirm dialog.
        shell.AddView<DeployForm>(() => new DeploymentFormView());
        shell.AddView<RedeployForm>(() => new DeploymentFormView());
        shell.AddView<RollBackForm>(() => new DeploymentFormView());
        shell.AddView<AppDeployForm>(() => new DeploymentFormView());
        shell.AddPageCommands(PageKey, Commands);
        shell.AddSubjectCommands(SubjectCommands);
    }

    // On this page only (AddPageCommands), which exists only with deploy targets: the same condition holds.
    private static IEnumerable<PaletteCommand> Commands(FeatureContext context)
    {
        if (context.Navigator.CurrentPage is not DeploymentsViewModel page || !IsAvailable(context.Services.Connection.Primary))
        {
            yield break;
        }

        if (page.Approvals is { HasOthers: true } approvals)
        {
            var open = approvals.IsOthersOpen;
            yield return new PaletteCommand(
                open ? "Deployments: hide approvals waiting for others" : "Deployments: show approvals waiting for others",
                () => page.StartAction(open ? ApprovalPanel.HideOthersAction : ApprovalPanel.ShowOthersAction))
            { Detail = "approvals", Shortcut = open ? "Left" : "Right", IconKey = open ? "Icon.ChevronDown" : "Icon.ChevronRight" };
        }

        yield return new PaletteCommand("Deployments: filter by app, environment or version", () => page.RequestFilterFocus()) { Shortcut = "/", Detail = "filter", IconKey = "Icon.Filter" };
        if (page.Targets.IsFiltered)
        {
            yield return new PaletteCommand("Deployments: clear the filter", () => page.StartAction(DeploymentsViewModel.ClearFiltersAction)) { Detail = "filter", IconKey = "Icon.Close" };
        }
    }

    /// <summary>
    /// The commands on a deploy target's detail pane (the page's selection): its actions and the runs and approvals its
    /// links open beside. Nothing for a content of another slice (an approval's commands are the Pipelines slice's).
    /// </summary>
    internal static IEnumerable<PaletteCommand> SubjectCommands(FeatureContext context, object content)
    {
        if (content is not DeploymentTargetDetailViewModel { Selected: { } target } detail)
        {
            yield break;
        }

        foreach (var action in DeploymentActions.All)
        {
            yield return new PaletteCommand(action.Title, () => detail.StartAction(action.Name)) { Detail = target.Name, Shortcut = action.Shortcut.Length > 0 ? action.Shortcut : null }
                .For(action, detail.CanStart(action.Name));
        }

        foreach (var link in detail.Links.Items.Select(i => i.Value).OfType<DeploymentLink>().Select(l => l.Link))
        {
            var item = link.Ref;
            var what = item.Kind == PipelinesFeature.ApprovalItemKind ? $"the approval of {link.Title}" : $"{link.Title} ({link.Label})";
            yield return new PaletteCommand($"Deploy target: open {what} beside", () => context.Navigator.OpenBeside(item)) { Detail = link.Note, IconKey = KindIcons.For(item.Kind) };
        }
    }
}
