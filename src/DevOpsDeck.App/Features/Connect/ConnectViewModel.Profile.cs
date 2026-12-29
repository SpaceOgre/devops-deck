using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.Connect;

/// <summary>
/// "Use a profile file…": it fills in the organisation, project and team, so only the token is left to do, and is applied by
/// the last button. One for the organisation in use is applied at once, as Settings › Team profile does.
/// </summary>
public sealed partial class ConnectViewModel
{
    /// <summary>The <c>--action</c> that opens the file dialog, as the button does.</summary>
    public const string ImportProfileAction = "import-profile";

    private ImportedProfile? _import;

    [RelayCommand]
    public async Task PickProfileAsync()
    {
        var path = await _services.Dialogs.PickFileAsync(ImportProfile.DialogTitle, ImportProfile.FilterName, ImportProfile.Patterns);
        if (path is not null)
        {
            await UseProfileAsync(path);
        }
    }

    /// <summary>Uses the profile file at <paramref name="path"/>. One that cannot be read changes nothing, and the first step says why.</summary>
    public async Task UseProfileAsync(string path)
    {
        if (!ImportProfile.TryRead(path, out var profile, out var text, out var error)
            || !AdoOrganization.TryParse(profile!.OrganizationUrl, out var organization, out error))
        {
            Error = error;
            return;
        }

        var name = profile.Name ?? Path.GetFileName(path);
        if (_current is { } current && ConnectionService.IsSameOrganization(current.Organization, organization))
        {
            if (await _switcher.ImportAsync(profile, text, name, shown: null) is { } applied)
            {
                _navigator.NavigateTo(MainWindowViewModel.SettingsPage);
                if (_services.Connection.Projects.Count > 1)
                {
                    // Whose profile it is now is shown: it may be another project's than Team profile showed.
                    _ = _navigator.StartAction("tab:profile") && _navigator.StartAction(MainWindowViewModel.HomeProjectAction + applied.ProjectId);
                }
            }

            return;
        }

        Address = organization.BaseUri.AbsoluteUri.TrimEnd('/');
        Error = null;

        // The file says the project, not what was picked before it.
        ForgetSignIn();
        _import = new ImportedProfile(profile, text, name, organization);
        GoToToken(organization);
        string?[] fills = ["organisation", profile.Project is null ? null : "project", profile.Team is null ? null : "team"];
        Notice = $"{name} fills in the {WordText.Join([.. fills.OfType<string>()])}. It is applied in the last step.";
    }

    /// <summary>In the last step: why the file is not used, once another project than its own is picked.</summary>
    public string? ImportNotice => _import is { } import && UsedImport is null
        ? $"{import.Name} is made for {import.Profile.Project}, so it is not used."
        : null;

    // A profile is made for its project, so with another one the file is not applied.
    private ImportedProfile? UsedImport => _import is { Profile.Project: { } its } && SelectedProject is { } project
        && !string.Equals(project.Name, its, StringComparison.OrdinalIgnoreCase) ? null : _import;

    private sealed record ImportedProfile(Profile Profile, string? Text, string Name, AdoOrganization Organization);
}
