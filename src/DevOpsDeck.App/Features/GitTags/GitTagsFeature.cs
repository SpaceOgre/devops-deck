using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>Registers the dialog that creates any tag and its palette command, one for each project the app works with.</summary>
public static class GitTagsFeature
{
    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddView<GitTagForm>(() => new GitTagFormView());
        shell.AddCommands(Commands);
    }

    // A tag is sent with its project's connection, so the project is chosen before the dialog opens.
    private static IEnumerable<PaletteCommand> Commands(FeatureContext context)
    {
        var services = context.Services;
        foreach (var project in services.Connection.Projects.Where(p => !services.Access.Of(p).IsRefused(AccessArea.Releases)))
        {
            yield return new PaletteCommand(
                ReferenceEquals(project, services.Connection.Primary) ? "New tag…" : $"New tag in {project.Project}…",
                () => _ = OpenAsync(services, project))
            { IconKey = KindIcons.Release, Keywords = "git tag create repository" };
        }
    }

    private static async Task OpenAsync(AppServices services, ActiveConnection project)
    {
        if (await NewGitTag.CreateAsync(TagContext.For(services, project), project, null) is { } request)
        {
            await services.Actions.RunAsync(request.On(project));
        }
    }
}
