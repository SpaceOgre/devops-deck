using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Settings › About: what the app is, its version and its updates, its pages on GitHub and its licences, what leaves the
/// computer, and where it keeps its files.
/// </summary>
public sealed partial class AboutSettingsViewModel(AppServices services, INavigator navigator) : IDisposable
{
    /// <summary>The line under "Log folder".</summary>
    public const string LogNote =
        "Failed requests, refreshes and actions, by name and status. Never the token, a request or response body, a query string or comment text.";

    public UpdatesViewModel Updates { get; } = new(services);

    /// <summary>The build that runs: its version and commit.</summary>
    public AboutVersion Build { get; } = AppVersion.Build;

    public bool HasCommit => Build.Commit is not null;

    /// <summary>What "Copy version details" puts on the clipboard: the build and the system, nothing else.</summary>
    public string Details => VersionDetails.Text(
        $"{AboutWords.Name} for {(OperatingSystem.IsMacOS() ? "macOS" : "Windows")}", Build, RuntimeInformation.OSDescription);

    [RelayCommand]
    private Task<ActionOutcome> CopyDetailsAsync() =>
        services.Actions.RunAsync(ActionRequest.Copy("the version details", Details, AboutWords.Copied, services.Clipboard.SetTextAsync));

    [RelayCommand]
    private Task OpenWhatIsNewAsync() => OpenAsync(ProjectAddresses.WhatIsNew(Build.Version, AppVersion.IsRelease));

    [RelayCommand]
    private Task OpenSourceCodeAsync() => OpenAsync(ProjectAddresses.Repository);

    [RelayCommand]
    private Task OpenReportAsync() => OpenAsync(ProjectAddresses.NewIssue);

    /// <summary>Opens the licences beside the page, as a help topic opens.</summary>
    [RelayCommand]
    private void ShowLicences() => navigator.OpenBeside(LicencesTab.Ref);

    private async Task OpenAsync(Uri page)
    {
        if (!await services.Launcher.OpenAsync(page))
        {
            services.Actions.ReportFailure($"Could not open the browser. The page is {page}.");
        }
    }

    /// <summary>The data folder; in fixture mode a temporary one, which is not worth showing.</summary>
    public string DataDirectory => services.IsFixtureMode ? "a temporary folder (fixture mode)" : services.Paths.DataDirectory;

    /// <summary>The log folder; in fixture mode inside the temporary folder, which is not worth showing.</summary>
    public string LogDirectory => services.IsFixtureMode ? "logs in the temporary folder (fixture mode)" : services.Paths.LogDirectory;

    /// <summary>Fixture mode's <c>--action update:&lt;name&gt;</c>: shows an invented state (<see cref="UpdateExamples"/>).</summary>
    public bool StartAction(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var example = name[UpdateExamples.ActionPrefix.Length..];
        if (!services.IsFixtureMode || UpdateExamples.Find(example) is not { } state)
        {
            return false;
        }

        services.Updates.Show(state, isFound: UpdateExamples.IsElsewhere(example) || string.Equals(example, UpdateExamples.Message, StringComparison.OrdinalIgnoreCase));
        if (string.Equals(example, UpdateExamples.Restart, StringComparison.OrdinalIgnoreCase))
        {
            Updates.RestartCommand.Execute(null);
        }

        return true;
    }

    public void Dispose() => Updates.Dispose();

    /// <summary>Opens the log folder in the file manager (fixture mode prints which folder it would open).</summary>
    [RelayCommand]
    private Task OpenLogFolderAsync() => OpenLogAsync(services);

    internal static async Task OpenLogAsync(AppServices services)
    {
        if (!await services.Folders.OpenFolderAsync(services.Paths.LogDirectory))
        {
            services.Actions.ReportFailure($"Could not open the log folder. It is {services.Paths.LogDirectory}.");
        }
    }

    [RelayCommand]
    public void OpenHelp() => HelpFeature.Show(navigator, HelpTopics.WhatIsStoredId);
}
