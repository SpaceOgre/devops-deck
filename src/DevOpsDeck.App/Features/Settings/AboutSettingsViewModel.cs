using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>Settings › About: the version and its updates, where the app keeps its files, and what the log holds.</summary>
public sealed partial class AboutSettingsViewModel(AppServices services, INavigator navigator) : IDisposable
{
    /// <summary>The line under "Log folder".</summary>
    public const string LogNote =
        "Failed requests, refreshes and actions, by name and status. Never the token, a request or response body, a query string or comment text.";

    public UpdatesViewModel Updates { get; } = new(services);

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
