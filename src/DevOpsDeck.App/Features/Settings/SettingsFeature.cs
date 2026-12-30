using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Registers the Settings page (bottom of the rail, Ctrl+,), a palette command per page of it that a connection has, the
/// theme commands, Clear stored lists and the profile's commands ("Settings: team profile", "Profile: export").
/// </summary>
public static class SettingsFeature
{
    public static void Register(ShellBuilder shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        shell.AddPage(new PageDefinition(
            MainWindowViewModel.SettingsPage,
            "Settings",
            KindIcons.Settings,
            RailPlacement.Bottom,
            context => new SettingsViewModel(context.Services, context.Navigator, context.Notifications, context.Panes, shell.Registry))
        { Shortcut = "Ctrl+," });
        shell.AddView<SettingsViewModel>(() => new SettingsView());
        shell.AddItemKind(new ItemKindDefinition(LicencesTab.ItemKind, "licences", LicencesTab.Open) { Keys = LicencesTab.Keys, IsLocal = true });
        shell.AddView<LicencesViewModel>(() => new LicencesView());
        shell.AddCommands(ThemeCommands);
        shell.AddCommands(CacheCommands);
        shell.AddCommands(TechnicalDetailsCommands);
        shell.AddCommands(ProfileCommands);
        shell.AddCommands(LocalFolderCommands);
        shell.AddCommands(TokenCommands);
    }

    /// <summary>The palette's "Settings: connection".</summary>
    public const string ConnectionCommandTitle = "Settings: connection";

    /// <summary>The palette's "Settings: your token": the same page, with every scope shown.</summary>
    public const string TokenCommandTitle = "Settings: your token";

    private static IEnumerable<PaletteCommand> TokenCommands(FeatureContext context)
    {
        var navigator = context.Navigator;
        if (context.Services.Connection.Primary is null)
        {
            yield break;
        }

        yield return new PaletteCommand(ConnectionCommandTitle, () => Open(navigator, $"{SettingsViewModel.TabActionPrefix}connection"))
        {
            Keywords = "organisation project team change switch replace token disconnect sign in azure cli",
        };
        if (context.Services.Connection.CliSignIn is not null)
        {
            // The Azure CLI's sign-in has no scopes to show.
            yield break;
        }

        yield return new PaletteCommand(TokenCommandTitle, () => Open(navigator, TokenTabViewModel.ScopesActionName))
        {
            Keywords = "token scopes permissions pat check refused",
        };
    }

    /// <summary>The palette's "Settings: team profile".</summary>
    public const string ProfileCommandTitle = "Settings: team profile";

    /// <summary>The palette's "Profile: edit deployments" (<c>profile:edit:deployments</c>).</summary>
    public const string DeploymentsCommandTitle = "Profile: edit deployments";

    /// <summary>The palette's "Profile: export".</summary>
    public const string ExportCommandTitle = "Profile: export";

    /// <summary>The palette's "Settings: folders and editor".</summary>
    public const string LocalFoldersCommandTitle = "Settings: folders and editor";

    /// <summary>The palette's "Settings: Claude".</summary>
    public const string ClaudeCommandTitle = "Settings: Claude";

    private static IEnumerable<PaletteCommand> LocalFolderCommands(FeatureContext context)
    {
        var navigator = context.Navigator;
        if (context.Services.Connection.Primary is null)
        {
            yield break;
        }

        yield return new PaletteCommand(LocalFoldersCommandTitle, () => Open(navigator, $"{SettingsViewModel.TabActionPrefix}localfolders"))
        {
            Keywords = "local folders clone checkout editor vs code folder link repository",
        };
        yield return new PaletteCommand(ClaudeCommandTitle, () => Open(navigator, $"{SettingsViewModel.TabActionPrefix}claude"))
        {
            Keywords = "send to claude prompt texts terminal desktop vs code",
        };
    }

    private static IEnumerable<PaletteCommand> ProfileCommands(FeatureContext context)
    {
        var services = context.Services;
        var navigator = context.Navigator;
        if (services.Connection.Primary is not { } current)
        {
            yield break;
        }

        const string tab = $"{SettingsViewModel.TabActionPrefix}profile";
        yield return new PaletteCommand(ProfileCommandTitle, () => Open(navigator, tab))
        {
            Keywords = "team profile environments deployments versioning merge queue json edit",
        };

        // The profile of the project the pages show: with several the commands name it, and the tab shows it first.
        var project = services.Shown.Connection ?? current;
        var of = services.Connection.Projects.Count > 1 ? project.Project : null;
        string[] first = of is null ? [] : [tab, MainWindowViewModel.HomeProjectAction + project.ProjectId];
        if (services.KeptProfile.IsKeptOf(project))
        {
            yield return new PaletteCommand(ExportCommandTitle, () => Open(navigator, [.. first, "profile:export"]))
            {
                Detail = of,
                Keywords = "team profile save file share",
            };
            yield return new PaletteCommand(DeploymentsCommandTitle, () => Open(navigator, [.. first, "profile:edit:deployments"]))
            {
                Detail = of,
                Keywords = "team profile deploy targets apps redeploy pipelines stages",
            };
        }
    }

    // One after the other, as far as they can be done: nothing is started on a project that could not be shown.
    private static void Open(INavigator navigator, params string[] actions)
    {
        navigator.NavigateTo(MainWindowViewModel.SettingsPage);
        _ = actions.All(navigator.StartAction);
    }

    private static IEnumerable<PaletteCommand> CacheCommands(FeatureContext context)
    {
        var services = context.Services;
        if (services.Connection.Primary is not { } current)
        {
            yield break;
        }

        yield return new PaletteCommand(
            ClearCache.PaletteTitle,
            () => _ = services.Actions.RunAsync(ClearCache.Create(services.Connection, current, services.Avatars, services.Claude.Files)))
        {
            Keywords = "clear cached data cache refresh reload pictures avatars",
        };
    }

    /// <summary>The palette's "Show technical details".</summary>
    public const string ShowTechnicalDetailsTitle = "Show technical details";

    /// <summary>The palette's "Hide technical details".</summary>
    public const string HideTechnicalDetailsTitle = "Hide technical details";

    private static IEnumerable<PaletteCommand> TechnicalDetailsCommands(FeatureContext context)
    {
        var settings = context.Services.Settings;
        var shown = settings.Current.ShowTechnicalDetails;
        yield return new PaletteCommand(
            shown ? HideTechnicalDetailsTitle : ShowTechnicalDetailsTitle,
            () => _ = settings.Update(s => s with { ShowTechnicalDetails = !shown }))
        {
            Keywords = "request confirm dialog method address json advanced",
        };
    }

    private static IEnumerable<PaletteCommand> ThemeCommands(FeatureContext context)
    {
        var services = context.Services;
        foreach (var preference in new[] { ThemePreference.System, ThemePreference.Dark, ThemePreference.Light })
        {
            yield return new PaletteCommand(
                $"Theme: {ChangeTheme.Describe(preference).ToLowerInvariant()}",
                () => ChangeTheme.Run(services.Settings, services.Theme, preference))
            {
                Detail = services.Theme.Current == preference ? "current" : null,
            };
        }
    }
}
