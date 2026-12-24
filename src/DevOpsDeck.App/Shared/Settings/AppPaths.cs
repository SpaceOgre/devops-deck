namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// Where the app keeps its files: <c>%APPDATA%/DevOpsDeck</c> on Windows,
/// <c>~/Library/Application Support/DevOpsDeck</c> on macOS, <c>$XDG_CONFIG_HOME/DevOpsDeck</c> elsewhere.
/// Fixture mode passes a temporary folder instead, so it never touches the user's files.
/// </summary>
public sealed class AppPaths
{
    public const string AppFolderName = "DevOpsDeck";

    /// <param name="dataDirectory">The per-user folder.</param>
    /// <param name="updatesDirectory">The updates' folder; null: one in the data folder.</param>
    public AppPaths(string dataDirectory, string? updatesDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        DataDirectory = dataDirectory;
        UpdatesDirectory = updatesDirectory ?? Path.Combine(dataDirectory, "updates");
    }

    /// <summary>The per-user folder for settings and the snapshot cache. Never holds a secret.</summary>
    public string DataDirectory { get; }

    /// <summary>The settings file: theme and the saved connection (no token).</summary>
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    /// <summary>The SQLite database with the last snapshot of every sync source.</summary>
    public string SnapshotDatabase => Path.Combine(DataDirectory, "snapshots.db");

    /// <summary>The comments written and not published, a file per connection: the user's own words, never cleared as a cache is.</summary>
    public string DraftsDirectory => Path.Combine(DataDirectory, "drafts");

    /// <summary>The folder of the log files (<c>devopsdeck.log</c> and the two before it).</summary>
    public string LogDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>
    /// The download of a new version. On Windows <c>%LOCALAPPDATA%/DevOpsDeck/updates</c>, outside the data folder: a roaming
    /// profile would carry it from computer to computer.
    /// </summary>
    public string UpdatesDirectory { get; }

    /// <summary>The folder for the current user on this OS.</summary>
    public static AppPaths ForCurrentUser()
    {
        var root = OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new AppPaths(
            Path.Combine(root, AppFolderName),
            OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName, "updates") : null);
    }
}
